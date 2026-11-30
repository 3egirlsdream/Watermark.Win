using Watermark.Editor;
using Watermark.Shared.Models;
using System.Text.Json;

namespace Watermark.Razor.Workspace;

/// <summary>Owns the canonical editor draft and its existing workspace manifest, without rendering or encoding.</summary>
public sealed class WMNativeTemplateDraftSession : IAsyncDisposable
{
    private readonly WMWorkspaceController controller;
    private readonly WMNativeWorkspaceHost host;
    private readonly string templateId;
    private string? id;
    private long generation;
    private readonly HashSet<Task> pending = [];
    private readonly HashSet<Task> commands = [];
    private readonly SemaphoreSlim writes = new(1, 1);
    private readonly SemaphoreSlim commandGate = new(1, 1);
    private CancellationTokenSource? debounce;
    private WMTemplateEditorDraftState? stable;
    private string originalJson;
    private string savedPrimaryPath;
    private bool changed, paused, stopping, discarded;
    private long version;
    private Task? disposal;
    public WMCanvas Document { get; }
    public WMTemplateEditorState Editor { get; }
    public bool IsDirty => Editor.IsDirty || Editor.Draft.Path != savedPrimaryPath;
    public string? SessionId => id;
    public long SessionGeneration => generation;
    public bool IsCurrent => id is null ? controller.SessionGeneration == generation : controller.IsSessionOpen(id, generation);
    public event Action<string>? Failed;

    private WMNativeTemplateDraftSession(WMNativeWorkspaceHost host, WMWorkspaceState? state, WMCanvas document,
        WMWorkspaceTemplateDraft? draft, bool upgradeLayoutToV3)
    {
        this.host = host; controller = host.Controller; id = state?.SessionId; generation = state?.SessionGeneration ?? controller.SessionGeneration; templateId = document.ID;
        Document = document; savedPrimaryPath = document.Path; originalJson = draft?.OriginalCanvasJson ?? Global.CanvasSerialize(document);
        Editor = draft is null
            ? WMTemplateEditorState.Create(document, trackDefaultPrimary: false, upgradeLayoutToV3)
            : WMTemplateEditorState.Restore(document, draft.EditorState, upgradeLayoutToV3);
        Editor.TryExportDraftState(out stable); Editor.Changed += Changed; Publish();
    }

    /// <summary>Opening a clean library document remains session-free. Its first edit creates the same durable draft format.</summary>
    public static WMNativeTemplateDraftSession Create(WMNativeWorkspaceHost host, WMCanvas document, bool upgradeLayoutToV3 = false) =>
        new(host, null, document, null, upgradeLayoutToV3);

    public static async Task<WMNativeTemplateDraftSession> OpenAsync(WMNativeWorkspaceHost host, WMNativeTemplateLibraryHost library,
        CancellationToken token = default, bool upgradeLayoutToV3 = false)
    {
        var controller = host.Controller; var state = controller.State;
        if (state.Mode != WMWorkspaceMode.TemplateDesign || state.SessionId is null || state.TemplateId is null || !controller.IsSessionOpen(state.SessionId, state.SessionGeneration))
            throw new InvalidOperationException("当前会话不是模板设计模式，或缺少模板标识。");
        var path = library.ConfigPath(state.TemplateId); var persisted = controller.TemplateDraft;
        try
        {
            if (persisted is not null)
            {
                if (persisted.TemplateId != state.TemplateId || Read(persisted.OriginalCanvasJson).ID != state.TemplateId || persisted.EditorState.History.Count == 0)
                    throw new InvalidDataException("模板草稿与当前会话不一致。");
                foreach (var snapshot in persisted.EditorState.History)
                {
                    using var json = JsonDocument.Parse(snapshot.Json);
                    var identity = json.RootElement.EnumerateObject().FirstOrDefault(property => property.Name.Equals("ID", StringComparison.OrdinalIgnoreCase));
                    if (identity.Value.ValueKind != JsonValueKind.String || identity.Value.GetString() != state.TemplateId)
                        throw new InvalidDataException("模板草稿包含其他模板的编辑历史。");
                }
            }
            var document = File.Exists(path) ? await WMTemplateDocument.LoadAsync(path, token) : persisted is not null ? Read(persisted.OriginalCanvasJson) : throw new FileNotFoundException("会话使用的模板已不存在。", path);
            if (document.ID != state.TemplateId) throw new InvalidDataException("模板配置与会话标识不一致。");
            if (!File.Exists(path) && persisted is not null) document.Path = persisted.EditorState.History[0].Path;
            token.ThrowIfCancellationRequested();
            if (!controller.IsSessionOpen(state.SessionId, state.SessionGeneration)) throw new OperationCanceledException("模板设计会话已更换。");
            return new(host, state, document, persisted, upgradeLayoutToV3);
        }
        catch (OperationCanceledException) { throw; }
        catch (FileNotFoundException) { throw; }
        catch (Exception ex) when (persisted is not null && ex is not IOException)
        { throw new InvalidDataException("模板草稿无法恢复，请保留草稿并重新打开已保存模板，或稍后重试。", ex); }

        static WMCanvas Read(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("模板草稿内容为空。");
            return Global.ReadConfig(json);
        }
    }

    private void Publish() { if (id is not null) controller.TryUpdateTemplateDesignState(generation, new(Editor.SelectedControlId, IsDirty, Editor.IsTransactionActive, Editor.HistoryCursor, Editor.HistoryCount)); }
    private void Changed()
    {
        if (stopping || !IsCurrent) return; Publish();
        if (Editor.TryExportDraftState(out var snapshot)) { stable = snapshot; changed = true; }
        if (paused) return;
        CancelDebounce(); var cancellation = new CancellationTokenSource(); debounce = cancellation; var token = cancellation.Token; var revision = ++version;
        Track(async () =>
        {
            try { await Task.Delay(450, token); await WriteAsync(revision, token); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!stopping && IsCurrent && revision == version) Failed?.Invoke("草稿保存失败：" + ex.Message); }
        });
    }
    private void CancelDebounce() { version++; debounce?.Cancel(); debounce?.Dispose(); debounce = null; }
    private Task Track(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); pending.Add(completion.Task); _ = Run(); return completion.Task;
        async Task Run()
        {
            try { await action(); completion.TrySetResult(); }
            catch (Exception ex) { completion.TrySetException(ex); }
            finally { pending.Remove(completion.Task); }
        }
    }
    private async Task DrainAsync() { while (pending.Count > 0) await Task.WhenAll(pending.ToArray()); }
    private Task CommandAsync(Func<Task> action, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(stopping, this);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); commands.Add(completion.Task); _ = Run(); return completion.Task;
        async Task Run()
        {
            try
            {
                await commandGate.WaitAsync(token);
                try { await action(); } finally { commandGate.Release(); }
                completion.TrySetResult();
            }
            catch (OperationCanceledException ex) { completion.TrySetCanceled(ex.CancellationToken); }
            catch (Exception ex) { completion.TrySetException(ex); }
            finally { commands.Remove(completion.Task); }
        }
    }
    private async Task WriteAsync(long revision, CancellationToken token)
    {
        if (!changed || stable is null || discarded || !IsCurrent) return;
        var snapshot = stable; var original = originalJson;
        await writes.WaitAsync(token);
        try
        {
            if (revision != version || discarded || !IsCurrent) return;
            if (id is null)
            {
                var created = await host.Sessions.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.TemplateDesign, [], templateId, "/mobile/templates"), token);
                var acquired = false;
                try
                {
                    if (!await controller.OpenIfCurrentAsync(created, generation, token)) return;
                    id = created; generation = controller.State.SessionGeneration; acquired = true; Publish();
                }
                finally
                {
                    if (!acquired)
                    {
                        var current = controller.State;
                        if (current.SessionId == created) await controller.CloseIfCurrentAsync(created, current.SessionGeneration);
                        await host.Sessions.DeleteAsync(created);
                    }
                }
            }
            if (await controller.TrySetTemplateDraftAsync(id, generation, new(templateId, original, snapshot, DateTime.UtcNow), token) && revision == version) changed = false;
        }
        catch (InvalidOperationException) when (!IsCurrent) { }
        finally { writes.Release(); }
    }
    public Task FlushAsync(CancellationToken token = default) => CommandAsync(async () =>
    {
        CancelDebounce(); await DrainAsync(); await WriteAsync(version, token);
    }, token);

    /// <summary>Serialize the template save with autosave so a late draft cannot reappear after success.</summary>
    public Task SaveAsync(Func<Task> save, CancellationToken token = default) => CommandAsync(async () =>
    {
        paused = true; CancelDebounce();
        try
        {
            await DrainAsync(); token.ThrowIfCancellationRequested();
            if (!IsCurrent) throw new InvalidOperationException("模板设计会话已更换。");
            await save(); token.ThrowIfCancellationRequested();
            if (id is not null && !await controller.TrySetTemplateDraftAsync(id, generation, null, token)) throw new InvalidOperationException("模板设计会话已更换。");
            originalJson = Global.CanvasSerialize(Editor.Draft); savedPrimaryPath = Editor.Draft.Path; Editor.MarkSaved(); Editor.TryExportDraftState(out stable); changed = false;
        }
        finally { paused = false; if (!stopping && changed) Changed(); }
    }, token);
    public Task DiscardAsync(CancellationToken token = default) => CommandAsync(async () =>
    {
        paused = true; CancelDebounce();
        try { await DrainAsync(); if (id is not null) await controller.TrySetTemplateDraftAsync(id, generation, null, token); discarded = true; changed = false; }
        finally { paused = false; if (!discarded && !stopping) Changed(); }
    }, token);
    public ValueTask DisposeAsync()
    {
        if (disposal is not null) return new(disposal);
        stopping = true; Editor.Changed -= Changed; CancelDebounce();
        return new(disposal = CloseAsync());
        async Task CloseAsync()
        {
            try
            {
                while (commands.Count > 0) { try { await Task.WhenAll(commands.ToArray()); } catch { /* Command callers own their errors; still preserve the stable draft. */ } }
                await DrainAsync(); await WriteAsync(version, CancellationToken.None);
            }
            finally { try { if (id is not null) await controller.CloseIfCurrentAsync(id, generation); } finally { writes.Dispose(); commandGate.Dispose(); } }
        }
    }
}
