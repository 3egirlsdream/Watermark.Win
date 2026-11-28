using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeDiagnosticsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-native-diagnostics", Guid.NewGuid().ToString("N"));
    [Fact]
    public async Task Shutdown_DrainsBackgroundLogsAndTheClosingMessageBeforeReturning()
    {
        var traces = new DelayedTraces(Path.Combine(root, "logs")); var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"), traceStore: traces);
        try
        {
            await host.CreateAsync(); traces.Hold = true;
            await host.Controller.RecordColorPreviewPerformanceAsync(new("frame", 1, Backend: WMInteractivePreviewBackend.NativeOpenGl));
            await traces.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var closing = host.DisposeAsync().AsTask(); Assert.False(closing.IsCompleted);
            traces.Release.TrySetResult(); await traces.ClosingStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)); Assert.False(closing.IsCompleted);
            traces.ReleaseClosing.TrySetResult(); await closing.WaitAsync(TimeSpan.FromSeconds(5));
            var logs = await traces.ReadLatestLogsAsync(); Assert.Contains(logs, log => log.EventName == "workspace-closed"); Assert.Contains(logs, log => log.EventName == "workspace-color-preview-performance");
            using var exclusive = new FileStream(Path.Combine(root, "logs", "application-log.jsonl"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(exclusive.Length > 0);
        }
        finally { traces.Release.TrySetResult(); traces.ReleaseClosing.TrySetResult(); await host.DisposeAsync(); }
    }
    [Fact]
    public async Task UnwritableDiagnostics_DoNotBreakCanonicalImportPreviewOrExport()
    {
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"), traceStore: new UnwritableTraces());
        await host.CreateAsync(); var photo = Photo();
        await host.Controller.ImportMediaAsync([new WMPhotoImportSource("source.png", _ => Task.FromResult<Stream>(File.OpenRead(photo)))]);
        Assert.NotNull(host.Controller.State.PreviewUrl); Assert.Null(host.Controller.State.ErrorMessage);
        var result = await host.Controller.ExportAsync(new([host.Controller.State.CurrentMediaId!], WMExportFormat.Jpeg8, null, 92, WMExportDestinationKind.SystemPicker) { DestinationDirectory = Path.Combine(root, "export") });
        Assert.True(result.IsSuccess); Assert.True(File.Exists(Assert.Single(result.Items).DestinationHandle));
    }
    [Fact]
    public async Task NativeHost_ReportsTheActualAbiPolicyAndCanonicalPipelineMetricsWithoutRenderingAgain()
    {
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions")); await host.CreateAsync();
        var photo = Photo(); await host.Controller.ImportMediaAsync([new WMPhotoImportSource("source.png", _ => Task.FromResult<Stream>(File.OpenRead(photo)))]);
        await host.Controller.ExportAsync(new([host.Controller.State.CurrentMediaId!], WMExportFormat.Jpeg8, null, 92, WMExportDestinationKind.SystemPicker) { DestinationDirectory = Path.Combine(root, "export") });
        var before = host.Metrics.Snapshot(); var snapshot = await host.Diagnostics.CaptureAsync();
        var native = new WMNativeImagingCapabilities().Diagnostics;
        Assert.Equal(native.IsLoaded, snapshot.NativeBackendLoaded); Assert.Equal(native.AbiVersion, snapshot.NativeAbiVersion);
        Assert.Equal(native.CapabilityBits, snapshot.CapabilityBits); Assert.Equal(native.BackendVersion, snapshot.BackendVersion);
        foreach (var feature in snapshot.Features) Assert.Equal(host.Capabilities.Probe(feature.Feature).IsAvailable, feature.IsAvailable);
        Assert.True(snapshot.AvailableMemoryBytes > 0); Assert.True(snapshot.AvailableDiskBytes > 0);
        Assert.Equal(before.Calls, host.Metrics.Snapshot().Calls);
        var events = await host.Traces.ReadLatestAsync(); Assert.Contains(events, item => item.EventName.Contains("preview", StringComparison.Ordinal));
        Assert.Contains(events, item => item.EventName.Contains("export", StringComparison.Ordinal));
        Assert.Contains(events, item => item.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode) > 0);
        var report = await host.Traces.CreateReportAsync(snapshot); using var document = JsonDocument.Parse(await File.ReadAllTextAsync(report));
        Assert.Equal(snapshot.NativeAbiVersion, document.RootElement.GetProperty("imaging").GetProperty("nativeAbiVersion").GetInt32());
        Assert.True(document.RootElement.GetProperty("workspaceEvents").GetArrayLength() > 0);
        Assert.DoesNotContain(photo, await File.ReadAllTextAsync(report), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(host.Controller.State.SessionId!, await File.ReadAllTextAsync(report));
        await host.Traces.ClearAsync(); Assert.Empty(await host.Traces.ReadLatestAsync()); Assert.Empty(await host.Traces.ReadLatestLogsAsync());
        Assert.Equal(before.Calls, host.Metrics.Snapshot().Calls);
    }
    [Fact]
    public async Task LocalReportPublication_IsCompleteAndKeepsTheExistingDestinationOnCancellationOrFailure()
    {
        Directory.CreateDirectory(root); var source = Path.Combine(root, "report.json"); var destination = Path.Combine(root, "saved.json");
        var bytes = System.Text.Encoding.UTF8.GetBytes("{\"message\":\"诊断报告\"}"); await File.WriteAllBytesAsync(source, bytes);
        await File.WriteAllTextAsync(destination, "existing"); using var canceled = new CancellationTokenSource(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NativeDiagnosticReportExporter.CopyLocalReportAsync(source, destination, canceled.Token));
        Assert.Equal("existing", await File.ReadAllTextAsync(destination));
        await Assert.ThrowsAsync<FileNotFoundException>(() => NativeDiagnosticReportExporter.CopyLocalReportAsync(Path.Combine(root, "missing.json"), destination));
        Assert.Equal("existing", await File.ReadAllTextAsync(destination)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        await NativeDiagnosticReportExporter.CopyLocalReportAsync(source, destination); Assert.Equal(bytes, await File.ReadAllBytesAsync(destination));
        await NativeDiagnosticReportExporter.CopyLocalReportAsync(source, source); Assert.Equal(bytes, await File.ReadAllBytesAsync(source));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
    }
    [AvaloniaFact]
    public async Task Page_ExportsOnceThroughTheSharedReportAndClearsOnlyLocalDiagnosticsWithCenteredButtons()
    {
        var store = new WMWorkspaceTraceStore(root); await store.RecordLogAsync(new(DateTime.UtcNow, WMDiagnosticLogLevel.Error, "test", "decode-failed", "Cannot read /Users/person/photo.jpg token=private user@example.com"));
        var exporter = new Reports(); await using var page = new DiagnosticsControls(new(new Capabilities(), store, exporter));
        var notices = new List<(string Text, bool Error)>(); page.Notice += (message, error) => notices.Add((message, error));
        var window = new Window { Width = 780, Height = 900, Content = page }; window.Show();
        try
        {
            await page.ActivateAsync(); window.UpdateLayout();
            var texts = page.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
            Assert.Contains("原生后端已加载", texts); Assert.Contains("RAW 单图", texts); Assert.Contains("16 位 PNG", texts); Assert.Contains("工作台诊断", texts);
            Assert.NotEmpty(page.GetVisualDescendants().OfType<PhosphorIcon>());
            Assert.All(page.GetVisualDescendants().OfType<Button>(), button => Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment));
            var exporting = page.ExportAsync(); await UntilAsync(() => exporter.Paths.Count == 1); Assert.False(Button(page, "重新检测").IsEnabled);
            await page.ExportAsync(); Assert.Single(exporter.Paths);
            var reportText = await File.ReadAllTextAsync(exporter.Paths[0]); Assert.Contains("decode-failed", reportText); Assert.DoesNotContain("user@example.com", reportText); Assert.DoesNotContain("token=private", reportText); Assert.DoesNotContain("/Users/person", reportText);
            exporter.Complete.SetResult(new(true, "saved.json")); await exporting;
            Assert.Contains(notices, notice => notice.Text.Contains("已导出") && !notice.Error);
            await page.ClearAsync(); Assert.Empty(await store.ReadLatestLogsAsync()); Assert.False(File.Exists(exporter.Paths[0]));
            Assert.Contains(notices, notice => notice.Text.Contains("已清除") && !notice.Error);
            await page.RefreshAsync(); window.UpdateLayout();
            Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), text => text.Text?.StartsWith("还没有工作台性能记录") == true);
        }
        finally { window.Close(); }
    }
    [AvaloniaFact]
    public async Task Page_RejectsLateRefreshAfterNavigationAndShutdownWaitsForCanceledReport()
    {
        var capabilities = new BlockingCapabilities(); var exporter = new Reports(); var store = new WMWorkspaceTraceStore(root);
        var page = new DiagnosticsControls(new(capabilities, store, exporter)); var window = new Window { Content = page }; window.Show();
        var notices = new List<string>(); page.Notice += (message, _) => notices.Add(message);
        try
        {
            var stale = page.ActivateAsync(); Assert.Single(capabilities.Calls); page.Deactivate(); Assert.True(capabilities.Tokens[0].IsCancellationRequested);
            var latest = page.ActivateAsync(); Assert.Equal(2, capabilities.Calls.Count);
            capabilities.Calls[1].SetResult(Snapshot("latest")); await latest;
            capabilities.Calls[0].SetResult(Snapshot("stale")); await stale; window.UpdateLayout();
            Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "latest");
            Assert.DoesNotContain(page.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "stale");
            var export = page.ExportAsync(); await UntilAsync(() => exporter.Paths.Count == 1);
            var closing = page.DisposeAsync().AsTask(); Assert.True(exporter.Token.IsCancellationRequested); Assert.False(closing.IsCompleted);
            exporter.Complete.SetResult(new(true, "late")); await closing; await export;
            Assert.Empty(notices);
        }
        finally { window.Close(); await page.DisposeAsync(); }
    }
    [AvaloniaFact]
    public async Task ReopeningDiagnosticsRefreshesAfterTheCanceledReportFinishes()
    {
        var capabilities = new BlockingCapabilities();
        var exporter = new Reports();
        await using var page = new DiagnosticsControls(new(capabilities, new WMWorkspaceTraceStore(root), exporter));
        var notices = new List<string>();
        page.Notice += (message, _) => notices.Add(message);
        var window = new Window { Content = page };
        window.Show();
        try
        {
            var first = page.ActivateAsync();
            Assert.Single(capabilities.Calls).SetResult(Snapshot("previous visit"));
            await first;
            var exporting = page.ExportAsync();
            await UntilAsync(() => exporter.Paths.Count == 1);

            page.Deactivate();
            Assert.True(exporter.Token.IsCancellationRequested);
            var reopened = page.ActivateAsync();
            Assert.Single(capabilities.Calls);
            Assert.False(Button(page, "导出诊断日志").IsEnabled);

            exporter.Complete.SetResult(new(true, "canceled-visit.json"));
            await UntilAsync(() => capabilities.Calls.Count == 2);
            Assert.False(Button(page, "导出诊断日志").IsEnabled);
            capabilities.Calls[1].SetResult(Snapshot("current visit"));
            await Task.WhenAll(exporting, reopened);
            window.UpdateLayout();
            Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "current visit");
            Assert.DoesNotContain(page.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "previous visit");
            Assert.True(Button(page, "重新检测").IsEnabled);
            Assert.Empty(notices);
        }
        finally
        {
            foreach (var capture in capabilities.Calls) capture.TrySetResult(Snapshot());
            exporter.Complete.TrySetResult(new(false, null));
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task FailedRefresh_CanRetryWithoutLeavingAStuckSpinnerOrExportingOverTheFailure()
    {
        var capabilities = new Capabilities { Failure = true }; var exporter = new Reports(); await using var page = new DiagnosticsControls(new(capabilities, new WMWorkspaceTraceStore(root), exporter));
        var notices = new List<(string, bool)>(); page.Notice += (message, error) => notices.Add((message, error));
        var window = new Window { Content = page }; window.Show();
        try
        {
            await page.ActivateAsync(); Assert.Contains(notices, notice => notice.Item2); Assert.True(Button(page, "重新检测").IsEnabled);
            capabilities.Failure = false; await page.RefreshAsync(); window.UpdateLayout();
            Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "test-native");
        }
        finally { window.Close(); }
    }
    private static Button Button(Control root, string name) => Assert.Single(root.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name);
    private static async Task UntilAsync(Func<bool> condition)
    { var deadline = DateTime.UtcNow.AddSeconds(10); while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10); Assert.True(condition()); }
    private static WMImagingDiagnosticSnapshot Snapshot(string name = "test-native") => new("Windows", "X64", 2, true, name, 3, 4L << 30, 20L << 30,
        Enum.GetValues<WMImagingFeature>().Select(feature => new WMImagingCapabilityStatus(feature, true, true, true, 4L << 30, 20L << 30, null)).ToArray(), DateTime.UtcNow);
    private sealed class Capabilities : IWMImagingDiagnosticsService
    {
        public bool Failure;
        public Task<WMImagingDiagnosticSnapshot> CaptureAsync(CancellationToken cancellationToken = default) => Failure ? Task.FromException<WMImagingDiagnosticSnapshot>(new IOException("诊断失败")) : Task.FromResult(Snapshot());
    }
    private sealed class BlockingCapabilities : IWMImagingDiagnosticsService
    {
        public readonly List<TaskCompletionSource<WMImagingDiagnosticSnapshot>> Calls = [];
        public readonly List<CancellationToken> Tokens = [];
        public Task<WMImagingDiagnosticSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
        { Tokens.Add(cancellationToken); var task = new TaskCompletionSource<WMImagingDiagnosticSnapshot>(); Calls.Add(task); return task.Task; }
    }
    private sealed class Reports : IWMDiagnosticReportExporter
    {
        public readonly List<string> Paths = []; public CancellationToken Token;
        public readonly TaskCompletionSource<WMDiagnosticExportResult> Complete = new();
        public Task<WMDiagnosticExportResult> ExportAsync(string reportPath, string suggestedFileName, CancellationToken cancellationToken = default)
        { Paths.Add(reportPath); Token = cancellationToken; return Complete.Task; }
    }
    private sealed class DelayedTraces(string directory) : IWMWorkspaceTraceStore
    {
        private readonly WMWorkspaceTraceStore inner = new(directory);
        public volatile bool Hold;
        public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously), Release = new(TaskCreationOptions.RunContinuationsAsynchronously),
            ClosingStarted = new(TaskCreationOptions.RunContinuationsAsynchronously), ReleaseClosing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task RecordLogAsync(WMDiagnosticLogEvent entry, CancellationToken token = default)
        {
            if (Hold)
            {
                if (entry.EventName == "workspace-closed") { ClosingStarted.TrySetResult(); await ReleaseClosing.Task; }
                else { Started.TrySetResult(); await Release.Task; }
            }
            await inner.RecordLogAsync(entry, token);
        }
        public Task RecordAsync(WMWorkspaceTraceEvent entry, CancellationToken token = default) => inner.RecordAsync(entry, token);
        public Task<IReadOnlyList<WMWorkspaceTraceEvent>> ReadLatestAsync(int take = 100, CancellationToken token = default) => inner.ReadLatestAsync(take, token);
        public Task<IReadOnlyList<WMDiagnosticLogEvent>> ReadLatestLogsAsync(int take = 200, CancellationToken token = default) => inner.ReadLatestLogsAsync(take, token);
        public Task<string> CreateReportAsync(WMImagingDiagnosticSnapshot? imaging = null, CancellationToken token = default) => inner.CreateReportAsync(imaging, token);
        public Task ClearAsync(CancellationToken token = default) => inner.ClearAsync(token);
    }
    private sealed class UnwritableTraces : IWMWorkspaceTraceStore
    {
        public Task RecordAsync(WMWorkspaceTraceEvent traceEvent, CancellationToken cancellationToken = default) => Task.FromException(new IOException("日志目录不可写"));
        public Task RecordLogAsync(WMDiagnosticLogEvent logEvent, CancellationToken cancellationToken = default) => Task.FromException(new IOException("日志目录不可写"));
        public Task<IReadOnlyList<WMWorkspaceTraceEvent>> ReadLatestAsync(int take = 100, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<WMWorkspaceTraceEvent>>([]);
        public Task<IReadOnlyList<WMDiagnosticLogEvent>> ReadLatestLogsAsync(int take = 200, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<WMDiagnosticLogEvent>>([]);
        public Task<string> CreateReportAsync(WMImagingDiagnosticSnapshot? imaging = null, CancellationToken cancellationToken = default) => Task.FromException<string>(new IOException("日志目录不可写"));
        public Task ClearAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private string Photo()
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, "private-image.png"); using var bitmap = new SKBitmap(120, 80); bitmap.Erase(SKColors.Coral);
        using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, data.ToArray()); return path;
    }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
