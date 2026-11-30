using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>
/// Connects the existing editor transactions to the existing workspace preview/commit pipeline.
/// This adapter never renders or decodes an image.
/// </summary>
public sealed class WMNativeAppliedTemplateSession(
    WMWorkspaceController controller,
    Func<bool>? holdsGesturePreview = null,
    bool deferPreviewUntilCommit = false) : IAsyncDisposable
{
    private readonly object gate = new();
    private readonly HashSet<Task> pending = [];
    private CancellationTokenSource? latest;
    private string? templateId;
    private string? libraryFolder;
    private string? requestedJson;
    private string? loadedJson;
    private string? submittedJson;
    private string? initialJson, initialPrimaryPath;
    private string? rejectedCanvasJson;
    private string? requestedPrimaryPath, loadedPrimaryPath, submittedPrimaryPath;
    private bool disposed, includeCommitted, discarding;
    private Owner? owner;
    private sealed record Owner(string? SessionId, long Generation, string? MediaId);
    private static Owner Identity(WMWorkspaceState state) => new(state.SessionId, state.SessionGeneration, state.CurrentMediaId);
    private bool Matches(Owner? expected) => !disposed && expected is not null && expected == Identity(controller.State) && controller.State.Mode == WMWorkspaceMode.Template;
    public WMTemplateEditorState? Editor { get; private set; }
    public bool IsCommitting { get; private set; }
    public bool IsBusy => IsCommitting || discarding;
    public bool HasEdits => Editor is { } editor && (editor.IsDirty || editor.CanUndo || editor.CanRedo || editor.IsTransactionActive);
    public event Action? Changed;
    public event Action<string>? Failed;

    public bool Present(WMWorkspaceState state, bool includeCommitted = false)
    {
        if (disposed) return false;
        this.includeCommitted = includeCommitted;
        var nextOwner = Identity(state);
        var active = nextOwner == Identity(controller.State) && state.Mode == WMWorkspaceMode.Template
            && (includeCommitted && !state.HasTransientEdits || state.HasTransientEdits && state.TransientEditMode == WMWorkspaceMode.Template)
            && state.TemplateEdit is { TemplateId.Length: > 0, CanvasJson.Length: > 0 };
        if (!active) { Detach(); return false; }
        var edit = state.TemplateEdit!;
        if (edit.CanvasJson == rejectedCanvasJson) return false;
        if (Editor is null || owner != nextOwner || !OwnsEdit(edit))
        {
            WMTemplateEditorState nextEditor;
            try
            {
                var canvas = Global.ReadConfig(edit.CanvasJson!);
                canvas.Path = edit.DefaultPrimaryPath ?? "";
                nextEditor = WMTemplateEditorState.Create(canvas);
            }
            catch (NotSupportedException ex)
            {
                Detach();
                rejectedCanvasJson = edit.CanvasJson;
                Failed?.Invoke(ex.Message);
                return false;
            }
            Detach(); owner = nextOwner; templateId = edit.TemplateId; loadedJson = requestedJson = initialJson = edit.CanvasJson;
            libraryFolder = edit.LibraryFolder;
            loadedPrimaryPath = requestedPrimaryPath = initialPrimaryPath = edit.DefaultPrimaryPath;
            Editor = nextEditor;
            Editor.DetailedChanged += OnEditorChanged;
            Changed?.Invoke();
        }
        else if (requestedJson == edit.CanvasJson && SamePrimaryPath(requestedPrimaryPath, edit.DefaultPrimaryPath))
        { loadedJson = edit.CanvasJson; loadedPrimaryPath = edit.DefaultPrimaryPath; }
        return true;
    }

    private void OnEditorChanged(WMTemplateChangeSet change)
    {
        if (disposed || IsBusy || Editor is null || templateId is null || !Matches(owner)) return;
        Changed?.Invoke();
        if (deferPreviewUntilCommit) return;
        if (change.Phase == WMTemplateChangePhase.Update && holdsGesturePreview?.Invoke() == true) return;
        var (json, primaryPath) = CurrentConfig(Editor);
        if (requestedJson == json && SamePrimaryPath(requestedPrimaryPath, primaryPath) && !change.Kind.HasFlag(WMTemplateChangeKind.Resource)) return;
        requestedJson = json; requestedPrimaryPath = primaryPath;
        latest?.Cancel(); latest?.Dispose(); latest = new CancellationTokenSource();
        var task = PreviewAsync(new(templateId, json, primaryPath) { LibraryFolder = libraryFolder }, owner!, latest.Token);
        lock (gate) pending.Add(task);
        _ = ObserveAsync(task);
    }

    private static bool SamePrimaryPath(string? left, string? right) =>
        string.Equals(left ?? string.Empty, right ?? string.Empty, StringComparison.Ordinal);

    private (string? Json, string? PrimaryPath) CurrentConfig(WMTemplateEditorState editor)
    {
        var edited = editor.SerializeChanges();
        return edited is null && SamePrimaryPath(initialPrimaryPath, editor.Draft.Path)
            ? (initialJson, initialPrimaryPath)
            : (edited ?? Global.CanvasSerialize(editor.Draft), editor.Draft.Path);
    }

    private async Task ObserveAsync(Task task)
    {
        try { await task.ConfigureAwait(false); }
        finally { lock (gate) pending.Remove(task); }
    }
    private async Task PreviewAsync(WMWorkspaceTemplateEdit edit, Owner expected, CancellationToken token)
    {
        try
        {
            await Task.Delay(100, token).ConfigureAwait(false);
            if (!Matches(expected) || (!includeCommitted && !controller.State.HasTransientEdits)
                || controller.State.HasTransientEdits && controller.State.TransientEditMode != WMWorkspaceMode.Template || controller.State.TemplateId != edit.TemplateId) return;
            submittedJson = edit.CanvasJson; submittedPrimaryPath = edit.DefaultPrimaryPath;
            await controller.PreviewTemplateAsync(edit, controller.State.ApplyScope, token, expected.Generation, expected.MediaId).ConfigureAwait(false);
            if (!disposed && templateId == edit.TemplateId && controller.State.TemplateEdit == edit)
            { loadedJson = edit.CanvasJson; loadedPrimaryPath = edit.DefaultPrimaryPath; }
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
    public void Reset() => Detach();

    public WMTemplateInstanceDesignerSession BeginInstanceDesign(WMTemplateEditorState expectedEditor)
    {
        var expected = owner;
        if (IsBusy || !ReferenceEquals(Editor, expectedEditor) || expectedEditor.IsTransactionActive)
            throw new OperationCanceledException("模板编辑会话已切换。");
        var preview = RequireOwnedPreview(expected, CancellationToken.None);
        return controller.BeginTemplateInstanceDesign(preview, expected!.Generation, expected.MediaId);
    }

    private WMWorkspaceTemplateEdit RequireOwnedPreview(Owner? expected, CancellationToken token)
    {
        var state = controller.State;
        if (!Matches(expected) || state.TemplateEdit is not { } edit || !OwnsEdit(edit)
            || (!includeCommitted && !state.HasTransientEdits)
            || (state.HasTransientEdits && state.TransientEditMode != WMWorkspaceMode.Template))
            throw new OperationCanceledException("模板编辑会话已切换。", token);
        return edit;
    }

    private bool OwnsEdit(WMWorkspaceTemplateEdit edit)
    {
        return edit.TemplateId == templateId && edit.LibraryFolder == libraryFolder && (MatchesEdit(loadedJson, loadedPrimaryPath)
            || MatchesEdit(requestedJson, requestedPrimaryPath) || MatchesEdit(submittedJson, submittedPrimaryPath));
        bool MatchesEdit(string? json, string? primaryPath) =>
            edit.CanvasJson == json && SamePrimaryPath(edit.DefaultPrimaryPath, primaryPath);
    }

    public async Task CommitAsync(CancellationToken token = default)
    {
        if (Editor is null || templateId is null || IsBusy || disposed) return;
        token.ThrowIfCancellationRequested();
        var expected = owner; var editor = Editor;
        latest?.Cancel();
        var preview = RequireOwnedPreview(expected, token);
        IsCommitting = true;
        try
        {
            if (editor.IsTransactionActive) editor.CommitTransaction();
            var (json, primaryPath) = CurrentConfig(editor);
            var edit = preview with { CanvasJson = json, DefaultPrimaryPath = primaryPath };
            var scope = controller.State.ApplyScope;
            Changed?.Invoke();
            await WaitForPreviewAsync();
            token.ThrowIfCancellationRequested();
            if (!Matches(expected) || !ReferenceEquals(Editor, editor))
                throw new OperationCanceledException("模板编辑会话已切换。", token);
            await controller.CommitAppliedTemplateAsync(edit, scope, preview, expected!.Generation, expected.MediaId, token);
            if (controller.State.ErrorMessage is { Length: > 0 } error) throw new InvalidOperationException(error);
            if (Matches(expected) && ReferenceEquals(Editor, editor)) { Detach(); editor.MarkSaved(); }
        }
        finally { IsCommitting = false; if (!disposed) Changed?.Invoke(); }
    }
    public async Task DiscardAsync(CancellationToken token = default)
    {
        if (IsBusy || disposed) return;
        token.ThrowIfCancellationRequested();
        var expected = owner; var editor = Editor;
        latest?.Cancel();
        var preview = RequireOwnedPreview(expected, token);
        discarding = true;
        try
        {
            Changed?.Invoke();
            await WaitForPreviewAsync();
            token.ThrowIfCancellationRequested();
            if (!Matches(expected) || !ReferenceEquals(Editor, editor))
                throw new OperationCanceledException("模板编辑会话已切换。", token);
            await controller.DiscardTransientEditsAsync(token, expected!.Generation, expected.MediaId, preview);
            if (ReferenceEquals(Editor, editor)) Detach();
        }
        finally { discarding = false; if (!disposed) Changed?.Invoke(); }
    }
    private void Detach()
    {
        latest?.Cancel(); latest?.Dispose(); latest = null;
        if (Editor is not null) Editor.DetailedChanged -= OnEditorChanged;
        Editor = null; owner = null; templateId = libraryFolder = requestedJson = loadedJson = submittedJson = initialJson = null;
        initialPrimaryPath = rejectedCanvasJson = null;
        requestedPrimaryPath = loadedPrimaryPath = submittedPrimaryPath = null;
    }
    public async ValueTask DisposeAsync()
    {
        if (disposed) return; disposed = true; Detach(); await WaitForPreviewAsync().ConfigureAwait(false);
    }
}
