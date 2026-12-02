using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Shared resource commands and owned asynchronous work; storage and font rasterization remain canonical.</summary>
public sealed class NativeResourceLibrarySession(IWMResourceLibraryService resources) : IAsyncDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<Task> pending = [];
    private readonly object gate = new();
    private CancellationTokenSource? loading, mutation;
    private long version;
    private bool active = true, disposed, reloadWhenIdle;
    private Task? disposal;
    public WMResourceKind Kind { get; private set; }
    public IReadOnlyList<WMResourceItem> Items { get; private set; } = [];
    public bool IsBusy { get; private set; }
    public bool IsLoading { get; private set; }
    public string? LoadError { get; private set; }
    public string Summary => Kind == WMResourceKind.Logo ? $"已保存 {Items.Count(x => x.Installed)} 个 · 支持 PNG、JPEG" : Items.Any(x => !x.Installed) ? $"本地 {Items.Count(x => x.Installed)} 款 · 云端可下载 {Items.Count(x => !x.Installed)} 款" : $"本地 {Items.Count(x => x.Installed)} 款 · 支持 TTF、OTF";
    public event Action? Changed;
    public event Action<string, bool>? Notice;
    public event Func<Task>? AssetsChanged;
    public Task ActivateAsync() { if (disposed) return Task.CompletedTask; active = true; if (IsBusy) { reloadWhenIdle = true; return Task.CompletedTask; } return ReloadAsync(); }
    public void Deactivate() { active = false; loading?.Cancel(); mutation?.Cancel(); }
    public Task SelectKindAsync(WMResourceKind selected)
    {
        if (disposed || IsBusy || !active) return Task.CompletedTask;
        if (Kind != selected) Items = []; Kind = selected; return ReloadAsync();
    }
    public Task ReloadAsync() => ReloadAsync(false);
    private Task ReloadAsync(bool duringMutation)
    {
        if (disposed || !active || IsBusy && !duringMutation) return Task.CompletedTask;
        loading?.Cancel(); var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); loading = cancellation;
        var request = ++version; var kind = Kind;
        return Track(async () =>
        {
            IsLoading = true; LoadError = null; Changed?.Invoke();
            try
            {
                cancellation.Token.ThrowIfCancellationRequested(); var items = await resources.ListAsync(kind, cancellation.Token);
                if (Current(cancellation) && request == version) Items = items;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception ex) { if (Current(cancellation) && request == version) { LoadError = ex.Message; Report(ex.Message, true); } }
            finally
            {
                if (ReferenceEquals(loading, cancellation)) { loading = null; IsLoading = false; if (!disposed) Changed?.Invoke(); }
                cancellation.Dispose();
            }
        });
    }
    public Task ImportAsync(Func<WMResourceKind, CancellationToken, Task<NativeResourceImportFile?>> picker) => MutateAsync(async (kind, token) =>
    {
        using var file = await picker(kind, token); token.ThrowIfCancellationRequested(); if (file is null) return null;
        await using var source = await file.OpenReadAsync(token); token.ThrowIfCancellationRequested();
        using var bytes = await NativeResourceImport.ReadAsync(source, token);
        return await resources.ImportAsync(kind, file.Name, bytes, token);
    });
    public Task DownloadAsync(WMResourceItem item)
    {
        if (!CanUse(item) || item.Kind != WMResourceKind.Font || item.Installed) return Task.CompletedTask;
        return MutateAsync((_, token) => resources.DownloadFontAsync(item.Name, token)!);
    }
    public Task DeleteAsync(WMResourceItem item, Func<string, string, CancellationToken, Task<bool>> confirm)
    {
        if (!CanUse(item) || !item.Installed) return Task.CompletedTask;
        return MutateAsync(async (_, token) =>
        {
            if (!await confirm("删除资源", $"确定删除“{item.Name}”吗？使用该资源的旧模板可能无法完整显示。", token)) return null;
            token.ThrowIfCancellationRequested(); if (!CanUse(item)) return null;
            return await resources.DeleteAsync(item.Kind, item.Id, token);
        });
    }
    private bool CanUse(WMResourceItem item) => !disposed && active && item.Kind == Kind && Items.Contains(item);
    private bool Current(CancellationTokenSource source) => !disposed && active && !source.IsCancellationRequested;
    private Task MutateAsync(Func<WMResourceKind, CancellationToken, Task<WMResourceResult?>> work)
    {
        if (disposed || !active || IsBusy) return Task.CompletedTask;
        // Selection and confirmation can end without writing. A successful
        // mutation supersedes the current list when it requests the reload below.
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        mutation = cancellation;
        var kind = Kind;
        return Track(async () =>
        {
            IsBusy = true; Changed?.Invoke();
            try
            {
                cancellation.Token.ThrowIfCancellationRequested(); var result = await work(kind, cancellation.Token);
                if (result is null) return;
                if (Current(cancellation)) { Report(result.Message, !result.Succeeded); if (result.Succeeded) await ReloadAsync(true); }
                if (result.Succeeded && !disposed && AssetsChanged is { } changed) await changed();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (Current(cancellation)) Report(ex.Message, true); }
            finally
            {
                mutation = null; cancellation.Dispose(); IsBusy = false;
                if (!disposed) { Changed?.Invoke(); if (active && reloadWhenIdle) { reloadWhenIdle = false; await ReloadAsync(); } }
            }
        });
    }
    public void Reset()
    { if (disposed) return; version++; loading?.Cancel(); mutation?.Cancel(); Items = []; LoadError = null; IsLoading = false; Changed?.Invoke(); }
    private void Report(string message, bool error = false) { if (!disposed && active) Notice?.Invoke(message, error); }
    private Task Track(Func<Task> work)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) { if (disposed) return Task.CompletedTask; pending.Add(completion.Task); }
        _ = ExecuteAsync(); return completion.Task;
        async Task ExecuteAsync() { try { await work(); completion.TrySetResult(); } catch (Exception ex) { completion.TrySetException(ex); } finally { lock (gate) pending.Remove(completion.Task); } }
    }
    public ValueTask DisposeAsync()
    {
        lock (gate)
        {
            if (disposal is not null) return new(disposal);
            disposed = true; Deactivate(); lifetime.Cancel(); return new(disposal = DrainAsync(pending.ToArray()));
        }
        async Task DrainAsync(Task[] tasks) { try { await Task.WhenAll(tasks).ConfigureAwait(false); } finally { lifetime.Dispose(); } }
    }
}
