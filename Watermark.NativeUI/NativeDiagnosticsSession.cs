using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>One owned diagnostics lifecycle, shared by the desktop and single-view mobile presentations.</summary>
public sealed class NativeDiagnosticsSession(NativeDiagnosticsServices services) : IAsyncDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly object gate = new();
    private readonly HashSet<Task> pending = [];
    private CancellationTokenSource? refreshCancellation, operationCancellation;
    private bool active, disposed, refreshAfterOperation;
    private Task? disposal;
    public WMImagingDiagnosticSnapshot? Snapshot { get; private set; }
    public IReadOnlyList<WMWorkspaceTraceEvent> Traces { get; private set; } = [];
    public IReadOnlyList<WMDiagnosticLogEvent> Logs { get; private set; } = [];
    public bool IsRefreshing { get; private set; }
    public bool IsBusy { get; private set; }
    public string? Operation { get; private set; }
    public event Action? Changed;
    public event Action<string, bool>? Notice;

    public Task ActivateAsync()
    {
        if (disposed) return Task.CompletedTask;
        active = true;
        // A canceled save picker may still be closing when the page is opened again.
        if (operationCancellation?.IsCancellationRequested == true)
        {
            refreshAfterOperation = true;
            return Task.CompletedTask;
        }
        return RefreshAsync();
    }
    public void Deactivate()
    {
        active = false;
        refreshAfterOperation = false;
        refreshCancellation?.Cancel(); operationCancellation?.Cancel();
    }
    public Task RefreshAsync()
    {
        if (disposed || !active || IsBusy || IsRefreshing && refreshCancellation?.IsCancellationRequested != true) return Task.CompletedTask;
        refreshCancellation?.Cancel();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        refreshCancellation = cancellation;
        return Track(async () =>
        {
            IsRefreshing = true; Changed?.Invoke();
            try
            {
                cancellation.Token.ThrowIfCancellationRequested();
                var capability = services.Capabilities.CaptureAsync(cancellation.Token);
                var trace = services.Traces.ReadLatestAsync(25, cancellation.Token);
                var log = services.Traces.ReadLatestLogsAsync(100, cancellation.Token);
                await Task.WhenAll(capability, trace, log);
                if (!Current(cancellation, refreshCancellation)) return;
                Snapshot = await capability; Traces = await trace; Logs = await log;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception ex) { if (Current(cancellation, refreshCancellation)) Report(ex.Message, true); }
            finally
            {
                if (ReferenceEquals(refreshCancellation, cancellation))
                { refreshCancellation = null; IsRefreshing = false; if (!disposed) Changed?.Invoke(); }
                cancellation.Dispose();
            }
        });
    }
    public Task ExportAsync() => StartOperation("export", async token =>
    {
        await TryLogAsync("diagnostic-export-started", "用户开始导出诊断日志。", WMDiagnosticLogLevel.Information, token);
        token.ThrowIfCancellationRequested();
        var current = Snapshot ?? await services.Capabilities.CaptureAsync(token);
        token.ThrowIfCancellationRequested();
        var path = await services.Traces.CreateReportAsync(current, token);
        token.ThrowIfCancellationRequested();
        var result = await services.Reports.ExportAsync(path, $"litograph-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.json", token);
        token.ThrowIfCancellationRequested();
        await TryLogAsync(result.Succeeded ? "diagnostic-export-completed" : "diagnostic-export-failed",
            result.Succeeded ? "诊断日志已导出。" : result.ErrorMessage,
            result.Succeeded ? WMDiagnosticLogLevel.Information : WMDiagnosticLogLevel.Warning, token);
        token.ThrowIfCancellationRequested();
        Report(result.Succeeded ? "诊断日志已导出，可以发送给开发人员分析。" : result.ErrorMessage ?? "诊断日志导出失败。", !result.Succeeded);
    });
    public Task ClearAsync() => StartOperation("clear", async token =>
    {
        await services.Traces.ClearAsync(token); token.ThrowIfCancellationRequested();
        Traces = []; Logs = []; Report("本地诊断日志已清除。");
    });
    private Task StartOperation(string name, Func<CancellationToken, Task> action)
    {
        if (disposed || !active || IsBusy || IsRefreshing) return Task.CompletedTask;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        operationCancellation = cancellation;
        return Track(async () =>
        {
            IsBusy = true; Operation = name; Changed?.Invoke();
            try { cancellation.Token.ThrowIfCancellationRequested(); await action(cancellation.Token); }
            catch (OperationCanceledException) { if (Current(cancellation, operationCancellation)) Report(name == "export" ? "已取消导出。" : "已取消清除。"); }
            catch (Exception ex)
            {
                if (Current(cancellation, operationCancellation)) Report(ex.Message, true);
                await TryLogAsync(name == "export" ? "diagnostic-export-failed" : "diagnostic-operation-failed", ex.Message, WMDiagnosticLogLevel.Error, cancellation.Token, ex);
            }
            finally
            {
                operationCancellation = null; IsBusy = false; Operation = null;
                cancellation.Dispose();
                var refresh = refreshAfterOperation;
                refreshAfterOperation = false;
                if (refresh) await RefreshAsync();
                else if (!disposed) Changed?.Invoke();
            }
        });
    }
    private bool Current(CancellationTokenSource source, CancellationTokenSource? expected) =>
        !disposed && active && !source.IsCancellationRequested && ReferenceEquals(source, expected);
    private async Task TryLogAsync(string name, string? message, WMDiagnosticLogLevel level, CancellationToken token, Exception? error = null)
    {
        if (token.IsCancellationRequested) return;
        try { await services.Traces.RecordLogAsync(new(DateTime.UtcNow, level, "Diagnostics.Page", name, message, error?.GetType().FullName, error is null ? null : $"0x{error.HResult:X8}", StackTrace: error?.StackTrace), token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch { /* Optional logging must not prevent a report from being saved. */ }
    }
    private void Report(string text, bool error = false) { if (!disposed && active) Notice?.Invoke(text, error); }
    private Task Track(Func<Task> work)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) { if (disposed) return Task.CompletedTask; pending.Add(completion.Task); }
        _ = ExecuteAsync(); return completion.Task;
        async Task ExecuteAsync()
        {
            try { await work(); completion.TrySetResult(); }
            catch (Exception ex) { completion.TrySetException(ex); }
            finally { lock (gate) pending.Remove(completion.Task); }
        }
    }
    public ValueTask DisposeAsync()
    {
        lock (gate)
        {
            if (disposal is not null) return new(disposal);
            disposed = true; Deactivate(); lifetime.Cancel();
            return new(disposal = DrainAsync(pending.ToArray()));
        }
        async Task DrainAsync(Task[] tasks)
        { try { await Task.WhenAll(tasks).ConfigureAwait(false); } finally { lifetime.Dispose(); } }
    }
}
