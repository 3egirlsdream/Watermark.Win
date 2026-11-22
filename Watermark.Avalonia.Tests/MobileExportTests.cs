using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using MetadataExtractor;
using SkiaSharp;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Directory = System.IO.Directory;

namespace Watermark.Avalonia.Tests;

public sealed class MobileExportTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-mobile-export-" + Guid.NewGuid().ToString("N"));

    [AvaloniaTheory]
    [InlineData(320)]
    [InlineData(430)]
    [InlineData(1000)]
    public void Drawer_UsesOriginalFormatsCenteredActionsAndUnifiedNumericFields(int width)
    {
        using var controls = new MobileExportControls(); var state = State(); controls.Present(state, true, true);
        var window = new Window { Width = width, Height = 850, Content = controls }; window.Show(); window.UpdateLayout();
        try
        {
            foreach (var name in new[] { "JPEG", "PNG 16", "TIFF 16" })
            {
                var button = ByName(controls, name); Assert.True(button.Bounds.Width > 60); Assert.True(button.Bounds.Right <= width);
                Assert.Equal(93, button.MinHeight); Assert.Equal(13, button.CornerRadius.TopLeft);
            }
            Assert.Equal(78, controls.GetVisualDescendants().OfType<Grid>().First(grid => grid.RowDefinitions.Count == 2 && grid.RowDefinitions[0].Height.Value == 78).RowDefinitions[0].ActualHeight);
            var action = ByName(controls, "导出 1 张照片"); Assert.True(action.IsEnabled); Assert.Equal(VerticalAlignment.Center, action.VerticalContentAlignment);
            var content = Assert.IsType<StackPanel>(action.Content); Assert.Equal(HorizontalAlignment.Center, content.HorizontalAlignment);
            Assert.Equal(40, controls.Quality.Trigger.Bounds.Height); Assert.False(controls.Quality.ShowLabel);
            var subtitle = Assert.Single(controls.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "选择兼容性或高精度工作流");
            Assert.Equal(2, Assert.IsType<StackPanel>(subtitle.Parent).Spacing);
            Assert.Empty(controls.GetVisualDescendants().OfType<Slider>()); Assert.Empty(controls.GetVisualDescendants().OfType<NumericUpDown>());
            Assert.All(controls.GetVisualDescendants().OfType<Button>(), button => Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void FormatCapabilityAndDraftBinding_AreSilentUntilUserChangesAValue()
    {
        var haptic = new Haptic(); using var controls = new MobileExportControls(haptic); var state = State(); var changes = 0;
        controls.DraftChanged += draft => { changes++; state = state with { ExportTool = state.ExportTool with { Draft = draft } }; controls.Present(state, true, false); };
        controls.Present(state, true, false); var window = new Window { Width = 390, Height = 850, Content = controls }; window.Show();
        try
        {
            Assert.False(ByName(controls, "TIFF 16").IsEnabled); Click(ByName(controls, "PNG 16")); Assert.Equal(WMExportFormat.Png16, state.ExportTool.Draft.Format);
            Click(ByName(controls, "自定义")); Assert.Equal(-1, state.ExportTool.Draft.MaximumLongEdge); Assert.True(controls.CustomSize.IsVisible);
            Click(ByName(controls, "选择位置")); Assert.Equal(WMExportDestinationKind.SystemPicker, state.ExportTool.Draft.Destination);
            Assert.Equal(3, changes); Assert.Equal(0, haptic.Calls);
            state = state with { ExportTool = state.ExportTool with { Draft = state.ExportTool.Draft with { CustomMaximumLongEdge = 5000 } } };
            controls.Present(state, true, false); Assert.Equal(5000, controls.CustomSize.Value); Assert.Equal(3, changes); Assert.Equal(0, haptic.Calls);
            controls.CustomSize.Trigger.Focus(); window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None); window.KeyReleaseQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
            Assert.Equal(5001, state.ExportTool.Draft.CustomMaximumLongEdge); Assert.Equal(4, changes); Assert.Equal(1, haptic.Calls);
            controls.Present(state with { HasTransientEdits = true }, true, false); Assert.False(ByName(controls, "导出 1 张照片").IsEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void BusyDrawer_ProtectsSettingsAndClose_AndKeepsCancellationAvailable()
    {
        using var controls = new MobileExportControls(); var state = State(); var commands = 0; var close = 0;
        controls.RunOrCancelRequested += () => commands++; controls.CloseRequested += () => close++;
        controls.Present(state with { ExportTool = state.ExportTool with { IsBusy = true } }, true, true);
        var window = new Window { Width = 390, Height = 850, Content = controls }; window.Show();
        try
        {
            Assert.False(controls.CanDismiss); Assert.False(ByName(controls, "关闭导出设置").IsEnabled);
            Assert.False(ByName(controls, "JPEG").IsEffectivelyEnabled); Click(ByName(controls, "关闭导出设置")); Assert.Equal(0, close);
            Click(ByName(controls, "取消导出")); Assert.Equal(1, commands);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task SessionDrawer_ReopensSameControls_AndRestoresOneLogicalOwner()
    {
        var sink = new Sink(root); await using var host = await HostAsync(sink);
        using var shell = new MobileShell(_ => new Border()); using var export = new MobileExportSession(host, shell.Dialogs, () => Task.CompletedTask);
        var window = Show(shell);
        try
        {
            var first = export.ShowAsync(new Size(390, 844)); Assert.True(export.IsOpen); Assert.Equal(1, shell.Dialogs.Count);
            var frame = Assert.IsType<Border>(export.Controls.Parent); Assert.Equal(26, frame.CornerRadius.TopLeft);
            export.Resize(new Size(1000, 900)); Assert.Equal(VerticalAlignment.Center, frame.VerticalAlignment); Assert.Equal(16, frame.CornerRadius.TopLeft); Assert.Equal(720, export.Controls.MaxHeight);
            export.Resize(new Size(390, 844)); Assert.Equal(VerticalAlignment.Bottom, frame.VerticalAlignment); Assert.Equal(26, frame.CornerRadius.TopLeft);
            Assert.False(first.IsCompleted); Assert.Same(frame, export.Controls.Parent); Assert.Equal(1, shell.Dialogs.Count);
            Assert.False(await export.ShowAsync(new Size(390, 844))); Click(ByName(shell.Dialogs, "关闭导出设置")); Assert.False(await first);
            Assert.Null(export.Controls.Parent); var second = export.ShowAsync(new Size(1000, 900)); window.UpdateLayout();
            Assert.Equal(520, export.Controls.Width); Assert.Equal(1, shell.Dialogs.Count);
            Click(ByName(shell.Dialogs, "关闭导出设置")); Assert.False(await second); Assert.Null(export.Controls.Parent);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(WMExportFormat.Jpeg8)]
    [InlineData(WMExportFormat.Png16)]
    [InlineData(WMExportFormat.Tiff16)]
    public async Task RealSession_ExportsThroughCanonicalPipeline_AndRepeatExportUsesSameArtifact(WMExportFormat format)
    {
        var sink = new Sink(root); await using var host = await HostAsync(sink);
        if (format == WMExportFormat.Tiff16 && !host.Capabilities.Probe(WMImagingFeature.Tiff16).IsAvailable)
        { Assert.False(host.Capabilities.Current.CanEncodeTiff16); return; }
        using var shell = new MobileShell(_ => new Border()); using var export = new MobileExportSession(host, shell.Dialogs, () => Task.CompletedTask);
        var window = Show(shell);
        try
        {
            await host.Controller.BeginCropEditAsync();
            await host.Controller.UpdateCropDraftAsync(new WMCropSettings { VisibleWidth = .9, VisibleHeight = .9 });
            await host.Controller.CommitCropDraftAsync();
            await host.Controller.UpdateExportDraftAsync(host.Controller.State.ExportTool.Draft with { Format = format });
            var showing = export.ShowAsync(new Size(390, 844)); var before = host.Metrics.Snapshot();
            var run = export.RunOrCancelAsync(); await Until(() => Find(shell.Dialogs, "继续编辑") is not null);
            Assert.Equal(1, sink.Calls); Assert.Single(host.Controller.State.ExportTool.Results); Assert.Equal(WMExportItemStatus.Succeeded, host.Controller.State.ExportTool.Results[0].Status);
            Assert.Equal(format, Assert.Single(sink.Formats)); Assert.True(File.Exists(Assert.Single(sink.Saved)));
            if (format == WMExportFormat.Png16) Assert.Equal(16, (await File.ReadAllBytesAsync(sink.Saved[0]))[24]);
            if (format == WMExportFormat.Tiff16)
            {
                var metadata = MetadataExtractor.ImageMetadataReader.ReadMetadata(sink.Saved[0]);
                var depths = Assert.Single(metadata.OfType<MetadataExtractor.Formats.Exif.ExifIfd0Directory>()).GetInt32Array(MetadataExtractor.Formats.Exif.ExifDirectoryBase.TagBitsPerSample);
                Assert.NotNull(depths); Assert.All(depths, depth => Assert.Equal(16, depth));
            }
            Click(ByName(shell.Dialogs, "继续编辑")); Assert.True(await run); Assert.False(await showing);
            var after = host.Metrics.Snapshot(); AssertStages(before, after, 1);
            showing = export.ShowAsync(new Size(390, 844)); run = export.RunOrCancelAsync(); await Until(() => Find(shell.Dialogs, "继续编辑") is not null);
            Click(ByName(shell.Dialogs, "继续编辑")); Assert.True(await run); Assert.False(await showing);
            Assert.Equal(2, sink.Calls); AssertStages(after, host.Metrics.Snapshot(), 0);
            Assert.NotNull(host.Controller.State.SessionId); Assert.Single(host.Controller.State.Media);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task FailureRetry_OnlySavesFailedPhoto_AndDoesNotRenderItAgain()
    {
        var sink = new Sink(root) { FailCall = 2 }; await using var host = await HostAsync(sink, 2);
        using var shell = new MobileShell(_ => new Border()); using var export = new MobileExportSession(host, shell.Dialogs, () => Task.CompletedTask);
        var window = Show(shell);
        try
        {
            var showing = export.ShowAsync(new Size(390, 844)); Assert.False(await export.RunOrCancelAsync());
            Assert.Equal(2, sink.Calls); Assert.Single(host.Controller.State.ExportTool.FailedMediaIds); Assert.True(export.IsOpen);
            foreach (var media in host.Controller.State.Media.Where(item => item.IsSelected)) await host.Controller.ToggleMediaSelectionAsync(media.Id);
            Assert.All(host.Controller.State.Media, media => Assert.False(media.IsSelected));
            var before = host.Metrics.Snapshot(); var retry = export.RunOrCancelAsync(true); await Until(() => Find(shell.Dialogs, "继续编辑") is not null);
            Click(ByName(shell.Dialogs, "继续编辑")); Assert.True(await retry); Assert.False(await showing);
            Assert.Equal(3, sink.Calls); Assert.Empty(host.Controller.State.ExportTool.FailedMediaIds); AssertStages(before, host.Metrics.Snapshot(), 0);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CancelDuringSave_ProtectsBusyDialogAndRejectsCompletionAfterDisposal()
    {
        var sink = new Sink(root) { Block = true }; await using var host = await HostAsync(sink);
        using var shell = new MobileShell(_ => new Border()); using var export = new MobileExportSession(host, shell.Dialogs, () => Task.CompletedTask);
        var window = Show(shell);
        try
        {
            var showing = export.ShowAsync(new Size(390, 844)); var run = export.RunOrCancelAsync(); await sink.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(export.IsBusy); Assert.True(shell.Dialogs.TryHandleBack()); Assert.Equal(1, shell.Dialogs.Count);
            Assert.False(await export.RunOrCancelAsync()); Assert.False(await run); Assert.False(export.IsBusy); Assert.Null(Find(shell.Dialogs, "继续编辑"));
            export.Dispose(); Assert.False(await showing); Assert.Equal(0, shell.Dialogs.Count);
        }
        finally { sink.Release.TrySetResult(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task OpeningDrawerForExistingControllerJob_CanCancelTheRunningExport()
    {
        var sink = new Sink(root) { Block = true }; await using var host = await HostAsync(sink);
        using var shell = new MobileShell(_ => new Border()); using var export = new MobileExportSession(host, shell.Dialogs, () => Task.CompletedTask);
        var window = Show(shell);
        try
        {
            var existingJob = host.Controller.StartExportAsync(); await sink.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var showing = export.ShowAsync(new Size(390, 844)); Assert.False(export.Controls.CanDismiss);
            Assert.False(await export.RunOrCancelAsync()); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => existingJob);
            export.Dispose(); Assert.False(await showing); Assert.Equal(0, shell.Dialogs.Count); Assert.Null(Find(shell.Dialogs, "继续编辑"));
        }
        finally { sink.Release.TrySetResult(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task ForeignSessionAndTransientDraft_CannotStartAnOldExport()
    {
        var sink = new Sink(root); await using var host = await HostAsync(sink);
        using var shell = new MobileShell(_ => new Border()); using var export = new MobileExportSession(host, shell.Dialogs, () => Task.CompletedTask);
        var window = Show(shell);
        try
        {
            await host.Controller.BeginCropEditAsync(); Assert.False(await export.ShowAsync(new Size(390, 844))); Assert.Equal(0, shell.Dialogs.Count);
            await host.Controller.DiscardTransientEditsAsync(); var showing = export.ShowAsync(new Size(390, 844));
            await host.CreateAsync(); Assert.False(await export.RunOrCancelAsync()); await Until(() => shell.Dialogs.Count == 0);
            Assert.False(await showing); Assert.Equal(0, sink.Calls);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CompletionExit_RemovesOnlyTemporarySession_AndKeepsSourceAndExportedPhoto()
    {
        var sink = new Sink(root); await using var host = await HostAsync(sink); var session = host.Controller.State.SessionId!; var exits = 0;
        using var shell = new MobileShell(_ => new Border()); using var export = new MobileExportSession(host, shell.Dialogs, () => { exits++; return Task.CompletedTask; });
        var window = Show(shell);
        try
        {
            var showing = export.ShowAsync(new Size(390, 844)); var run = export.RunOrCancelAsync(); await Until(() => Find(shell.Dialogs, "完成并退出") is not null);
            Click(ByName(shell.Dialogs, "完成并退出")); Assert.True(await run); Assert.False(await showing); Assert.Equal(1, exits);
            Assert.False(Directory.Exists(host.Sessions.GetSessionDirectory(session))); Assert.True(File.Exists(Path.Combine(root, "source-0.png"))); Assert.True(File.Exists(Assert.Single(sink.Saved)));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task OriginalComparison_RealSurfaceBackendReusesBytesWithoutDecodeReplayOrEncode()
    {
        var sink = new Sink(root); await using var host = await HostAsync(sink); var controller = host.Controller; var initial = host.Metrics.Snapshot();
        await controller.SetCompareOriginalAsync(true); var original = controller.State.PreviewUrl!; Assert.True(host.Surfaces.TryGet(original, out var bytes));
        for (var index = 0; index < 40; index++)
        {
            await controller.SetCompareOriginalAsync(false); Assert.True(host.Surfaces.TryGet(original, out _));
            await controller.SetCompareOriginalAsync(true); Assert.Equal(original, controller.State.PreviewUrl);
        }
        AssertStages(initial, host.Metrics.Snapshot(), 0);
        Assert.Equal(1, host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.BlobCreate) - initial.Calls.GetValueOrDefault(WMWorkspaceMetricStage.BlobCreate));
        using var image = SKBitmap.Decode(bytes.ToArray()); Assert.Equal(240, image.Width); Assert.Equal(160, image.Height);
        await controller.CloseAsync(); Assert.Equal(0, host.Surfaces.Count);
    }

    private async Task<WMNativeWorkspaceHost> HostAsync(IWMExportSink sink, int count = 1)
    {
        Directory.CreateDirectory(root); var sources = new List<IWMPhotoImportSource>();
        for (var index = 0; index < count; index++)
        {
            var path = Path.Combine(root, $"source-{index}.png"); using var bitmap = new SKBitmap(240, 160); bitmap.Erase(index == 0 ? SKColors.Coral : SKColors.RoyalBlue);
            using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); await File.WriteAllBytesAsync(path, data.ToArray());
            sources.Add(new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path))));
        }
        var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"), exportSink: sink); await host.CreateAsync(); await host.Controller.ImportMediaAsync(sources); return host;
    }
    private static WMWorkspaceState State() => new() { Media = [new WMWorkspaceMedia { Id = "photo", DisplayName = "photo.jpg", OriginalReference = "photo.jpg", IsSelected = true, Artifact = new WMImageArtifact { Id = "image", FilePath = "photo.jpg" } }] };
    private static Window Show(Control content) { var window = new Window { Width = 390, Height = 844, Content = content }; window.Show(); return window; }
    private static Button? Find(Control owner, string name) { owner.UpdateLayout(); return owner.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => AutomationProperties.GetName(button) == name); }
    private static Button ByName(Control owner, string name) => Assert.IsType<Button>(Find(owner, name));
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Until(Func<bool> ready) { var end = DateTime.UtcNow.AddSeconds(15); while (!ready() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(ready()); }
    private static void AssertStages(WMWorkspaceMetricSnapshot before, WMWorkspaceMetricSnapshot after, int delta)
    { foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }) Assert.Equal(delta, after.Calls.GetValueOrDefault(stage) - before.Calls.GetValueOrDefault(stage)); }
    private sealed class Haptic : IWMHapticFeedback { public int Calls; public void Perform() => Calls++; }
    private sealed class Sink(string root) : IWMExportSink
    {
        public int Calls; public int FailCall; public bool Block;
        public List<string> Saved { get; } = [];
        public List<WMExportFormat> Formats { get; } = [];
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<string> SaveAsync(string renderedPath, string name, WMExportFormat format, WMExportDestinationKind destination, CancellationToken token = default)
        {
            var call = Interlocked.Increment(ref Calls); if (Block) { Entered.TrySetResult(); await Release.Task.WaitAsync(token); }
            token.ThrowIfCancellationRequested(); if (call == FailCall) throw new IOException("保存失败");
            var directory = Path.Combine(root, "exports"); Directory.CreateDirectory(directory); var path = Path.Combine(directory, call + "-" + Path.GetFileName(name));
            File.Copy(renderedPath, path); Saved.Add(path); Formats.Add(format); return path;
        }
    }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
