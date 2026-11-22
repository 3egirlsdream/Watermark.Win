using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>
/// Connects the existing editor transactions to the existing workspace preview/commit pipeline.
/// This adapter never renders or decodes an image.
/// </summary>
public sealed class WMNativeAppliedTemplateSession(WMWorkspaceController controller) : IAsyncDisposable
{
    private readonly object gate = new();
    private readonly HashSet<Task> pending = [];
    private CancellationTokenSource? latest;
    private string? templateId;
    private string? requestedJson;
    private string? loadedJson;
    private string? submittedJson;
    private bool disposed;
    public WMTemplateEditorState? Editor { get; private set; }
    public bool IsCommitting { get; private set; }
    public event Action? Changed;
    public event Action<string>? Failed;

    public bool Present(WMWorkspaceState state)
    {
        if (disposed) return false;
        var active = state.Mode == WMWorkspaceMode.Template && state.HasTransientEdits
            && state.TransientEditMode == WMWorkspaceMode.Template
            && state.TemplateEdit is { TemplateId.Length: > 0, CanvasJson.Length: > 0 };
        if (!active) { Detach(); return false; }
        var edit = state.TemplateEdit!;
        if (Editor is null || templateId != edit.TemplateId
            || loadedJson != edit.CanvasJson && requestedJson != edit.CanvasJson && submittedJson != edit.CanvasJson)
        {
            Detach(); templateId = edit.TemplateId; loadedJson = requestedJson = edit.CanvasJson;
            Editor = WMTemplateEditorState.Create(Global.ReadConfig(edit.CanvasJson!));
            requestedJson = Global.CanvasSerialize(Editor.Draft);
            Editor.DetailedChanged += OnEditorChanged;
            Changed?.Invoke();
        }
        else if (requestedJson == edit.CanvasJson) loadedJson = edit.CanvasJson;
        return true;
    }

    private void OnEditorChanged(WMTemplateChangeSet change)
    {
        if (disposed || IsCommitting || Editor is null || templateId is null) return;
        Changed?.Invoke();
        var json = Global.CanvasSerialize(Editor.Draft);
        if (requestedJson == json && !change.Kind.HasFlag(WMTemplateChangeKind.Resource)) return;
        requestedJson = json;
        latest?.Cancel(); latest?.Dispose(); latest = new CancellationTokenSource();
        var task = PreviewAsync(new(templateId, json), controller.State.SessionId, latest.Token);
        lock (gate) pending.Add(task);
        _ = ObserveAsync(task);
    }
    private async Task ObserveAsync(Task task)
    {
        try { await task.ConfigureAwait(false); }
        finally { lock (gate) pending.Remove(task); }
    }
    private async Task PreviewAsync(WMWorkspaceTemplateEdit edit, string? sessionId, CancellationToken token)
    {
        try
        {
            await Task.Delay(100, token).ConfigureAwait(false);
            if (disposed || controller.State.SessionId != sessionId || !controller.State.HasTransientEdits
                || controller.State.TransientEditMode != WMWorkspaceMode.Template || controller.State.TemplateId != edit.TemplateId) return;
            submittedJson = edit.CanvasJson;
            await controller.PreviewTemplateAsync(edit, controller.State.ApplyScope, token).ConfigureAwait(false);
            if (!disposed && templateId == edit.TemplateId && controller.State.TemplateEdit?.CanvasJson == edit.CanvasJson)
                loadedJson = edit.CanvasJson;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!disposed && !token.IsCancellationRequested) Failed?.Invoke(ex.Message); }
    }
    public async Task WaitForPreviewAsync()
    {
        while (true)
        {
            Task[] tasks; lock (gate) { pending.RemoveWhere(task => task.IsCompleted); tasks = pending.ToArray(); }
            if (tasks.Length == 0) return;
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
    }
    public async Task StopPendingPreviewAsync()
    { latest?.Cancel(); await WaitForPreviewAsync(); }
    public async Task CommitAsync(CancellationToken token = default)
    {
        if (Editor is null || templateId is null || IsCommitting || disposed) return;
        IsCommitting = true; Changed?.Invoke(); latest?.Cancel();
        var editor = Editor;
        var edit = new WMWorkspaceTemplateEdit(templateId, Global.CanvasSerialize(editor.Draft));
        var scope = controller.State.ApplyScope;
        try
        {
            await WaitForPreviewAsync();
            await controller.CommitTemplateAsync(edit, scope, token);
            if (controller.State.ErrorMessage is { Length: > 0 } error) throw new InvalidOperationException(error);
            Detach(); editor.MarkSaved();
        }
        finally { IsCommitting = false; if (!disposed) Changed?.Invoke(); }
    }
    public async Task DiscardAsync(CancellationToken token = default)
    {
        if (IsCommitting || disposed) return;
        await StopPendingPreviewAsync();
        await controller.DiscardTransientEditsAsync(token);
    }
    private void Detach()
    {
        latest?.Cancel(); latest?.Dispose(); latest = null;
        if (Editor is not null) Editor.DetailedChanged -= OnEditorChanged;
        Editor = null; templateId = requestedJson = loadedJson = submittedJson = null;
    }
    public async ValueTask DisposeAsync()
    {
        if (disposed) return; disposed = true; Detach(); await WaitForPreviewAsync().ConfigureAwait(false);
    }
}
