using System.Collections.Concurrent;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class DesktopExportPanelTests
{
    [AvaloniaFact]
    public async Task CropDraft_OpensExportSettingsAndDisablesSavingUntilTheDraftIsResolved()
    {
        await using var fixture = await ExportFixture.CreateAsync();
        var window = fixture.Window;
        var controller = fixture.Host.Controller;
        var toolbarExport = ByName(window, "导出");
        Click(ByName(fixture.View, "关闭导出设置"));
        await Until(() => !fixture.View.IsEffectivelyVisible);

        Click(ByName(window, "工作模式 裁切"));
        await Until(() => controller.State.HasTransientEdits && Visible("旋转"));
        Click(ByName(window, "旋转"));
        await Until(() => controller.State.CropTool.Draft.QuarterTurns == 1);
        var draft = controller.State.CropTool.Draft;
        var metrics = fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).ToArray();
        var preview = controller.State.PreviewUrl;

        Assert.True(toolbarExport.IsEffectivelyEnabled);
        PointerClick(toolbarExport);
        await Until(() => fixture.View.IsEffectivelyVisible);
        var note = fixture.View.GetVisualDescendants().OfType<Border>().Single(control =>
            AutomationProperties.GetAutomationId(control) == "desktop-export-pending");
        var run = ByName(fixture.View, "导出选中图片");
        Assert.True(note.IsEffectivelyVisible);
        Assert.False(run.IsEffectivelyEnabled);
        PointerClick(run);
        Assert.Empty(fixture.Sink.Attempts);
        Assert.Equal(draft, controller.State.CropTool.Draft);

        PointerClick(toolbarExport);
        await Until(() => !fixture.View.IsEffectivelyVisible && Visible("取消"));
        Click(ByName(window, "取消"));
        await Until(() => !controller.State.HasTransientEdits);
        PointerClick(toolbarExport);
        await Until(() => fixture.View.IsEffectivelyVisible && run.IsEffectivelyEnabled);
        Assert.False(note.IsEffectivelyVisible);
        Assert.Equal(preview, controller.State.PreviewUrl);
        Assert.Empty(fixture.Sink.Attempts);
        Assert.Equal(metrics, fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));

        bool Visible(string name) => window.GetVisualDescendants().OfType<Button>().Any(button =>
            button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);
        void PointerClick(Button button)
        {
            window.UpdateLayout();
            var target = Bounds(button, window).Center;
            window.MouseDown(target, MouseButton.Left);
            window.MouseUp(target, MouseButton.Left);
        }
    }

    [AvaloniaTheory]
    [InlineData(false, 1, false, true)]
    [InlineData(false, 1, true, true)]
    [InlineData(false, 2, false, false)]
    [InlineData(true, 0, false, true)]
    [InlineData(true, 0, true, true)]
    public async Task TemplateDraft_KeepsItsInspectorAndRestoresTheRequestedExportPanel(
        bool exportOpenBeforePreview, int exportTogglesDuringPreview, bool applyTemplate, bool exportOpenAfterPreview)
    {
        await using var fixture = await ExportFixture.CreateAsync();
        var window = fixture.Window;
        var controller = fixture.Host.Controller;
        var toolbarExport = ByName(window, "导出");
        if (!exportOpenBeforePreview) Click(ByName(fixture.View, "关闭导出设置"));

        T Field<T>(string name) => (T)typeof(PhotoWorkspaceWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        var templateLibrary = Field<WMNativeTemplateLibraryHost>("templateLibrary");
        var document = new WMCanvas
        {
            ID = "WORKSPACE-EXPORT-TEMPLATE", Name = "交接预览", LayoutSchemaVersion = 2,
            Path = Path.Combine(fixture.Root, "source-0.png"), ImageProperties = new() { Show = true },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary }
        };
        WMPosterAssetSlots.EnsurePrimary(document);
        await templateLibrary.Store.SaveAsync(document, templateLibrary.TemplatesRoot);
        await templateLibrary.Library.RefreshChangedAsync();
        var sidebar = Field<TemplateLibraryControls>("templateSidebar");
        await Until(() => sidebar.GetVisualDescendants().OfType<Button>().Any(button => button.IsEffectivelyVisible && Matches(button, "应用模板 交接预览")));
        Click(ByName(sidebar, "应用模板 交接预览"));
        var overlay = Field<Border>("appliedSettings");
        var canvas = Field<TemplateCanvas>("appliedCanvas");
        await Until(() => overlay.IsEffectivelyVisible && canvas.CurrentFrame is not null && controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        Assert.False(fixture.View.IsEffectivelyVisible);

        var preview = controller.State;
        var draft = Field<WMNativeAppliedTemplateSession>("appliedSession").Editor;
        var bitmap = canvas.CurrentFrame;
        var metrics = fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).ToArray();
        var bitmapCache = Field<NativePreviewBitmapCache>("previewPixels");
        var imageReads = bitmapCache.DecodeCount;
        window.UpdateLayout();
        var inspector = Bounds(overlay, window);
        for (var i = 0; i < exportTogglesDuringPreview; i++)
        {
            Assert.True(toolbarExport.Focus(NavigationMethod.Tab));
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.True(toolbarExport.IsFocused);
            Assert.True(overlay.IsEffectivelyVisible);
            Assert.False(fixture.View.IsEffectivelyVisible);
            Assert.True(ByName(overlay, "完整编辑").IsEffectivelyEnabled);
        }

        Assert.Equal(inspector, Bounds(overlay, window));
        Assert.Same(preview, controller.State);
        Assert.Same(draft, Field<WMNativeAppliedTemplateSession>("appliedSession").Editor);
        Assert.Same(bitmap, canvas.CurrentFrame);
        Assert.Equal(imageReads, bitmapCache.DecodeCount);
        Assert.Equal(metrics, fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
        Assert.Empty(fixture.Sink.Attempts);

        Click(ByName(overlay, applyTemplate ? "应用模板" : "取消预览"));
        await Until(() => !controller.State.HasTransientEdits && !overlay.IsEffectivelyVisible
            && fixture.View.IsEffectivelyVisible == exportOpenAfterPreview);
        Assert.Equal(preview.History.Count + (applyTemplate ? 1 : 0), controller.State.History.Count);
        if (exportOpenAfterPreview)
        {
            var save = ByName(fixture.View, "导出选中图片");
            Assert.True(save.IsEffectivelyEnabled);
            Assert.Empty(fixture.Sink.Attempts);
        }
    }

    [AvaloniaTheory]
    [InlineData(280, 600)]
    [InlineData(300, 740)]
    [InlineData(320, 900)]
    [InlineData(420, 1000)]
    public void DesktopPanel_MatchesOriginalCardsAndKeepsItsCenteredActionInsideTheViewport(int width, int height)
    {
        using var view = new DesktopExportControls(); view.Present(State(), true, true);
        var window = new Window { Width = width, Height = height, Content = view }; window.Show(); window.UpdateLayout();
        try
        {
            foreach (var name in new[] { "JPEG", "PNG 16", "TIFF 16" }) { var button = ByName(view, name); Assert.Equal(93, button.MinHeight); Assert.Equal(13, button.CornerRadius.TopLeft); var rect = Bounds(button, view); Assert.True(rect.Left >= 12 && rect.Right <= width - 12 + .5); }
            Assert.Equal(60, view.Quality.Track.Minimum); Assert.Equal(100, view.Quality.Track.Maximum); Assert.Equal(1, view.Quality.Track.TickFrequency);
            Assert.Equal(320, view.CustomSize.Minimum); Assert.Equal(16384, view.CustomSize.Maximum); Assert.Equal(1, view.CustomSize.Increment);
            var run = ByName(view, "导出 1 张照片"); Assert.Equal(54, run.Bounds.Height); Assert.Equal(15, run.CornerRadius.TopLeft);
            var rectRun = Bounds(run, view); Assert.True(rectRun.Bottom <= height - 22 + .5);
            // Original: 1px inspector border, 14/12px asymmetric scroll padding,
            // 1px panel border and 10px body padding. Center the label in the button.
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(control => AutomationProperties.GetAutomationId(control) == "desktop-export-scroll");
            Assert.InRange(Math.Abs(rectRun.Left - 26), 0, .5);
            Assert.InRange(Math.Abs(rectRun.Width - (scroll.Viewport.Width - 48)), 0, .5);
            var label = run.GetVisualDescendants().OfType<TextBlock>().Single(); Assert.InRange(Math.Abs(Bounds(label, view).Center.X - rectRun.Center.X), 0, .5); Assert.InRange(Math.Abs(Bounds(label, view).Center.Y - rectRun.Center.Y), 0, .5);
            Assert.Equal(2, run.GetVisualDescendants().OfType<PhosphorIcon>().Count());
            Assert.All(view.GetVisualDescendants().OfType<Button>(), button => Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment));
            Assert.All(view.GetVisualDescendants().OfType<NumericUpDown>(), number => Assert.Equal(VerticalAlignment.Center, number.VerticalContentAlignment));
            Assert.Empty(view.GetVisualDescendants().OfType<ComboBox>());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DraftAndCapabilities_FollowOriginalChoicesWithoutEventsOnPresentation()
    {
        using var view = new DesktopExportControls(); var state = State(); var changes = new List<WMExportDraft>();
        view.DraftChanged += draft => { changes.Add(draft); state = state with { ExportTool = state.ExportTool with { Draft = draft } }; view.Present(state, true, false); };
        var destinations = new List<WMExportDestinationKind>(); view.DestinationRequested += destinations.Add;
        view.Present(state, true, false); var window = new Window { Width = 320, Height = 900, Content = view }; window.Show();
        try
        {
            Assert.Empty(changes); Assert.False(ByName(view, "TIFF 16").IsEnabled); Click(ByName(view, "TIFF 16")); Assert.Empty(changes);
            Click(ByName(view, "PNG 16")); Assert.Equal(WMExportFormat.Png16, state.ExportTool.Draft.Format); Assert.False(view.Quality.IsEffectivelyVisible);
            Click(ByName(view, "自定义")); Assert.Equal(-1, state.ExportTool.Draft.MaximumLongEdge); Assert.True(view.CustomSize.IsEffectivelyVisible);
            view.CustomSize.Value = 5001; Assert.Equal(5001, state.ExportTool.Draft.CustomMaximumLongEdge);
            window.UpdateLayout(); var suffix = view.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "px");
            Assert.InRange(Bounds(suffix, view).Left - Bounds(view.CustomSize, view).Right, 7.5, 8.5);
            Click(ByName(view, "1920")); Assert.Equal(1920, state.ExportTool.Draft.MaximumLongEdge);
            Click(ByName(view, "原尺寸")); Assert.Null(state.ExportTool.Draft.MaximumLongEdge);
            Click(ByName(view, "JPEG")); view.Quality.Number.Value = 88; Assert.Equal(88, state.ExportTool.Draft.Quality); Assert.Equal(7, changes.Count);
            Click(ByName(view, "选择位置")); Click(ByName(view, "默认目录")); Assert.Equal(new[] { WMExportDestinationKind.SystemPicker, WMExportDestinationKind.PlatformDefault }, destinations);
            view.Present(state with { ExportTool = state.ExportTool with { Draft = state.ExportTool.Draft with { Quality = 99, CustomMaximumLongEdge = 7000 } } }, true, false);
            Assert.Equal(99, view.Quality.Number.Value); Assert.Equal(7000, view.CustomSize.Value); Assert.Equal(7, changes.Count);
            view.Present(state with { HasTransientEdits = true }, true, false); Assert.False(ByName(view, "导出 1 张照片").IsEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void BusyPresentation_KeepsCancelAndOriginalCloseAvailableAndShowsResultDetails()
    {
        using var view = new DesktopExportControls(); var state = State(); var run = 0; var retries = 0; var closed = 0;
        view.RunOrCancelRequested += () => run++; view.RetryRequested += () => retries++; view.CloseRequested += () => closed++;
        var results = new[] { new WMExportItemResult("one", WMExportItemStatus.Succeeded, null, "one.jpg", "saved", null), new WMExportItemResult("two", WMExportItemStatus.Failed, null, "two.jpg", null, "磁盘已满") };
        state = state with { Media = [state.Media[0] with { Id = "one" }, state.Media[0] with { Id = "two", IsSelected = false }] };
        view.Present(state with { ExportTool = state.ExportTool with { Results = results, IsBusy = true } }, true, true);
        var window = new Window { Width = 320, Height = 750, Content = view }; window.Show(); window.UpdateLayout();
        try
        {
            Click(ByName(view, "取消导出")); Click(ByName(view, "关闭导出设置")); Click(ByName(view, "仅重试失败的 1 张"));
            Assert.Equal(1, run); Assert.Equal(1, closed); Assert.Equal(0, retries); Assert.True(ByName(view, "JPEG").IsEnabled);
            Assert.Single(ByName(view, "取消导出").GetVisualDescendants().OfType<PhosphorIcon>());
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "磁盘已满");
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "已保存");
            view.Present(state with { ExportTool = state.ExportTool with { Results = results } }, true, true);
            Click(ByName(view, "仅重试失败的 1 张")); Assert.Equal(1, retries);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DesktopResults_ShowThePublishedFileNameIncludingItsCollisionSuffix()
    {
        using var view = new DesktopExportControls();
        var state = State();
        var saved = Path.Combine(Path.GetTempPath(), "output", "photo (3).jpg");
        view.Present(state with { ExportTool = state.ExportTool with
        {
            Results = [new WMExportItemResult("photo", WMExportItemStatus.Succeeded, null, "photo.jpg", saved, null)]
        } }, true, true);
        var window = new Window { Width = 320, Height = 750, Content = view };
        window.Show();
        try
        {
            var row = view.GetVisualDescendants().OfType<Border>()
                .Single(control => AutomationProperties.GetAutomationId(control) == "desktop-export-result-0");
            Assert.Contains(row.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == "photo (3).jpg");
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(WMExportFormat.Jpeg8)]
    [InlineData(WMExportFormat.Png16)]
    [InlineData(WMExportFormat.Tiff16)]
    public async Task RealWorkbench_UsesChosenDestinationAndReusesTheCanonicalArtifactForRepeatExport(WMExportFormat format)
    {
        await using var fixture = await ExportFixture.CreateAsync();
        Assert.True(format == WMExportFormat.Jpeg8 || fixture.Host.Capabilities.Probe(format == WMExportFormat.Png16 ? WMImagingFeature.Png16 : WMImagingFeature.Tiff16).IsAvailable);
        Click(ByName(fixture.View, format == WMExportFormat.Png16 ? "PNG 16" : format == WMExportFormat.Tiff16 ? "TIFF 16" : "JPEG"));
        fixture.External.Directory = Path.Combine(fixture.Root, "chosen"); Click(ByName(fixture.View, "选择位置"));
        await Until(() => fixture.Host.Controller.State.ExportTool.Draft.DestinationDirectory == fixture.External.Directory);
        Click(ByName(fixture.View, "导出 1 张照片")); await fixture.ExportedAsync(1);
        Assert.Equal(1, fixture.External.Picks); var first = Assert.Single(fixture.Sink.Saved);
        Assert.Equal(format, first.Format); Assert.Equal(WMExportDestinationKind.SystemPicker, first.Destination); Assert.Equal(fixture.External.Directory, first.Directory);
        var bytes = await File.ReadAllBytesAsync(first.Path);
        if (format == WMExportFormat.Jpeg8) Assert.Equal(new byte[] { 0xff, 0xd8 }, bytes[..2]);
        else if (format == WMExportFormat.Png16) { Assert.Equal(new byte[] { 137, 80, 78, 71 }, bytes[..4]); Assert.Equal(16, bytes[24]); }
        else Assert.Equal(new byte[] { 73, 73, 42, 0 }, bytes[..4]);
        var before = fixture.Host.Metrics.Snapshot(); Click(ByName(fixture.View, "导出 1 张照片")); await fixture.ExportedAsync(2);
        Assert.Equal(1, fixture.External.Picks); Assert.Equal(bytes, await File.ReadAllBytesAsync(fixture.Sink.Saved.Last().Path));
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Scale, WMWorkspaceMetricStage.Encode })
            Assert.Equal(before.Calls.GetValueOrDefault(stage), fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
        var open = fixture.Window.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "打开目录"); Click(open);
        await Until(() => fixture.External.Revealed.Count == 1); Assert.Equal(Path.GetDirectoryName(fixture.Sink.Saved.Last().Path), fixture.External.Revealed.Single());
    }

    [AvaloniaFact]
    public async Task DefaultDirectory_DoesNotOpenAPickerAndRetryOnlyResendsTheFailedItem()
    {
        await using var fixture = await ExportFixture.CreateAsync(2); fixture.Sink.FailOnce = "source-1";
        Click(ByName(fixture.View, "导出 2 张照片")); await fixture.ExportedAsync(2);
        Assert.Equal(0, fixture.External.Picks); Assert.Single(fixture.Host.Controller.State.ExportTool.FailedMediaIds);
        Assert.All(fixture.Sink.Attempts, call => Assert.Equal(WMExportDestinationKind.PlatformDefault, call.Destination));
        var before = fixture.Host.Metrics.Snapshot();
        await Until(() => fixture.View.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "仅重试失败的 1 张" && button.IsEffectivelyVisible));
        Click(ByName(fixture.View, "仅重试失败的 1 张")); await fixture.ExportedAsync(3);
        Assert.Equal(0, fixture.External.Picks); Assert.Contains("source-1", fixture.Sink.Attempts.Last().Name); Assert.Equal(2, fixture.Sink.Saved.Count);
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }) Assert.Equal(before.Calls.GetValueOrDefault(stage), fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
    }

    [AvaloniaFact]
    public async Task BatchProgress_TracksSavedShareAndCancelKeepsTheSuccessfulFileAndRow()
    {
        await using var fixture = await ExportFixture.CreateAsync(2);
        var controller = fixture.Host.Controller;
        var secondSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var media = controller.State.Media.ToArray();
        fixture.Sink.BeforeSave = async token =>
        {
            if (fixture.Sink.Attempts.Count != 2) return;
            secondSave.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        };

        Click(ByName(fixture.View, "导出 2 张照片"));
        await secondSave.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var progressArea = fixture.View.GetVisualDescendants().OfType<Border>()
            .Single(border => AutomationProperties.GetAutomationId(border) == "desktop-export-progress");
        var progress = progressArea.GetVisualDescendants().OfType<ProgressBar>().Single();
        await Until(() => progressArea.IsEffectivelyVisible && progress.Value == .5);
        Assert.Equal(50, controller.State.ActiveJob.Progress);
        Assert.Contains(progressArea.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == .5.ToString("P0"));
        var output = Assert.Single(fixture.Sink.Saved);
        Assert.Contains("source-0", output.Name);
        var savedBytes = await File.ReadAllBytesAsync(output.Path);
        var beforeCancel = fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).ToArray();

        Click(ByName(fixture.View, "取消导出"));
        await WaitForCancellationToastAsync(fixture);
        var result = Assert.Single(controller.State.ExportTool.Results);
        Assert.Equal(media[0].Id, result.MediaId);
        Assert.Equal(WMExportItemStatus.Succeeded, result.Status);
        Assert.Equal(output.Path, result.DestinationHandle);
        Assert.Equal(savedBytes, await File.ReadAllBytesAsync(output.Path));
        Assert.Single(fixture.Sink.Saved);
        Assert.Equal(beforeCancel, fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
        var checkpoint = (await fixture.Host.Sessions.OpenAsync(controller.State.SessionId!)).Session!.ActiveJobCheckpoint;
        Assert.NotNull(checkpoint);
        Assert.Equal(WMWorkspaceJobStatus.Canceled, checkpoint.Status);
        Assert.Equal(new[] { media[0].Id }, checkpoint.StableArtifactIds);
        Assert.Empty(controller.State.GetRetryableExportMediaIds());
        Assert.True(ByName(fixture.View, "导出 2 张照片").IsEnabled);
    }

    [AvaloniaFact]
    public async Task CanceledRetry_KeepsUnattemptedFailuresAndDoesNotWriteSuccessfulPhotosAgain()
    {
        await using var fixture = await ExportFixture.CreateAsync(3);
        var controller = fixture.Host.Controller;
        var media = controller.State.Media.ToArray();
        fixture.Sink.BeforeSave = _ => fixture.Sink.Attempts.Count == 1
            ? Task.CompletedTask : Task.FromException(new IOException("Synthetic save failure"));
        Click(ByName(fixture.View, "导出 3 张照片"));
        await fixture.ExportedAsync(3);
        var previous = controller.State.ExportTool.Results.ToArray();
        Assert.Equal(new[] { media[1].Id, media[2].Id }, controller.State.GetRetryableExportMediaIds());
        await controller.ToggleMediaSelectionAsync(media[1].Id);
        await controller.ToggleMediaSelectionAsync(media[2].Id);
        Assert.Equal(media[0].Id, Assert.Single(controller.State.Media, item => item.IsSelected).Id);
        var beforeRetry = fixture.Host.Metrics.Snapshot();
        var secondRetrySave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sink.BeforeSave = async token =>
        {
            if (fixture.Sink.Attempts.Count != 5) return;
            secondRetrySave.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        };
        Click(ByName(fixture.View, "仅重试失败的 2 张"));
        await secondRetrySave.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await Until(() => fixture.View.IsShowingCancel);
        var queue = (WMDurableCommandQueue)typeof(WMWorkspaceController)
            .GetField("durableCommands", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller)!;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holding = queue.RunAsync(() => release.Task);
        try
        {
            Click(ByName(fixture.View, "取消导出"));
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!(await fixture.Host.Traces.ReadLatestAsync(100, deadline.Token)).Any(trace => trace.EventName == "export-canceled"))
                await Task.Delay(10, deadline.Token);
            Assert.True(controller.State.ExportTool.IsBusy);
            Assert.Equal(WMWorkspaceJobStatus.Running, controller.State.ActiveJob.Status);
            Assert.Equal(WMExportItemStatus.Succeeded, controller.State.ExportTool.Results[1].Status);
            fixture.View.Present(controller.State, true, true);
            Assert.False(ByName(fixture.View, "取消导出").IsEnabled);
            Assert.False(ByName(fixture.View, "仅重试失败的 1 张").IsEnabled);
        }
        finally
        {
            release.TrySetResult();
            await holding;
        }
        await WaitForCancellationToastAsync(fixture);

        var interrupted = controller.State.ExportTool.Results;
        Assert.Equal(new[] { media[0].Id, media[1].Id, media[2].Id }, interrupted.Select(result => result.MediaId));
        Assert.Equal(previous[0], interrupted[0]);
        Assert.Equal(WMExportItemStatus.Succeeded, interrupted[1].Status);
        Assert.Equal(previous[2], interrupted[2]);
        var checkpoint = (await fixture.Host.Sessions.OpenAsync(controller.State.SessionId!)).Session!.ActiveJobCheckpoint;
        Assert.Equal(new[] { media[1].Id }, checkpoint!.StableArtifactIds);
        Assert.Equal(WMWorkspaceJobStatus.Canceled, checkpoint.Status);
        Assert.Equal(new[] { media[2].Id }, controller.State.GetRetryableExportMediaIds());

        fixture.Sink.BeforeSave = null;
        Click(ByName(fixture.View, "仅重试失败的 1 张"));
        await fixture.ExportedAsync(6);
        Assert.Equal(new[] { "source-0.jpg", "source-1.jpg", "source-2.jpg", "source-1.jpg", "source-2.jpg", "source-2.jpg" },
            fixture.Sink.Attempts.Select(attempt => attempt.Name));
        Assert.Equal(new[] { "source-0.jpg", "source-1.jpg", "source-2.jpg" }, fixture.Sink.Saved.Select(saved => saved.Name));
        Assert.Empty(controller.State.GetRetryableExportMediaIds());
        Assert.Equal(new[] { media[0].Id, media[1].Id, media[2].Id }, controller.State.ExportTool.Results.Select(row => row.MediaId));
        Assert.Equal(interrupted.Take(2), controller.State.ExportTool.Results.Take(2));
        Assert.All(controller.State.ExportTool.Results, row => Assert.Equal(WMExportItemStatus.Succeeded, row.Status));
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(beforeRetry.Calls.GetValueOrDefault(stage), fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
    }

    [AvaloniaFact]
    public async Task CompletedRetry_KeepsExistingRowsDuringTheAttemptAndRevealsTheNewDestination()
    {
        await using var fixture = await ExportFixture.CreateAsync(2);
        var controller = fixture.Host.Controller;
        var media = controller.State.Media.ToArray();
        fixture.Sink.FailOnce = "source-1";
        fixture.Sink.SaveToRequestedDirectory = true;
        var firstDirectory = Path.Combine(fixture.Root, "first");
        var retryDirectory = Path.Combine(fixture.Root, "retry");
        await controller.UpdateExportDraftAsync(controller.State.ExportTool.Draft with
        { Destination = WMExportDestinationKind.SystemPicker, DestinationDirectory = firstDirectory });
        Click(ByName(fixture.View, "导出 2 张照片"));
        await fixture.ExportedAsync(2);
        var previous = controller.State.ExportTool.Results.ToArray();
        var original = Assert.Single(fixture.Sink.Saved);
        var originalBytes = await File.ReadAllBytesAsync(original.Path);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sink.BeforeSave = async token => { started.TrySetResult(); await release.Task.WaitAsync(token); };
        var before = fixture.Host.Metrics.Snapshot();
        await controller.UpdateExportDraftAsync(controller.State.ExportTool.Draft with { DestinationDirectory = retryDirectory });
        await Until(() => fixture.View.GetVisualDescendants().OfType<Button>().Any(button =>
            button.IsEffectivelyVisible && button.IsEffectivelyEnabled && Matches(button, "仅重试失败的 1 张")));
        Click(ByName(fixture.View, "仅重试失败的 1 张"));
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(previous, controller.State.ExportTool.Results);
            Assert.Equal(3, fixture.Sink.Attempts.Count);
        }
        finally { release.TrySetResult(); }

        await Until(() => fixture.Window.GetVisualDescendants().OfType<TextBlock>()
            .Any(text => text.IsEffectivelyVisible && text.Text == "已导出 1 张图片。"));
        var results = controller.State.ExportTool.Results;
        Assert.Equal(new[] { media[0].Id, media[1].Id }, results.Select(row => row.MediaId));
        Assert.Equal(previous[0], results[0]);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(original.Path));
        Assert.Equal(retryDirectory, Path.GetDirectoryName(results[1].DestinationHandle));
        Assert.Equal(WMExportItemStatus.Succeeded, results[1].Status);
        Click(ByName(fixture.Window, "打开目录"));
        await Until(() => fixture.External.Revealed.Count == 1);
        Assert.Equal(retryDirectory, Assert.Single(fixture.External.Revealed));
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(before.Calls.GetValueOrDefault(stage), fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
    }

    [AvaloniaFact]
    public async Task ClosingDuringTheSecondWritePersistsCancellationAndTheFirstSavedPhoto()
    {
        await using var fixture = await ExportFixture.CreateAsync(2);
        var controller = fixture.Host.Controller;
        var sessionId = controller.State.SessionId!;
        var media = controller.State.Media.ToArray();
        var savingSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sink.BeforeSave = async token =>
        {
            if (fixture.Sink.Attempts.Count != 2) return;
            using var registration = token.Register(() => canceled.TrySetResult());
            savingSecond.TrySetResult();
            await release.Task;
            token.ThrowIfCancellationRequested();
        };
        Click(ByName(fixture.View, "导出 2 张照片"));
        try
        {
            await savingSecond.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var saved = Assert.Single(fixture.Sink.Saved);
            var bytes = await File.ReadAllBytesAsync(saved.Path);
            fixture.Window.Close();
            await canceled.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.True(fixture.Window.IsVisible);
            release.SetResult();
            await Until(() => !fixture.Window.IsVisible);

            var restored = await fixture.Host.Sessions.OpenAsync(sessionId);
            Assert.Equal(WMWorkspaceOpenStatus.Opened, restored.Status);
            var checkpoint = Assert.IsType<WMWorkspaceJobCheckpoint>(restored.Session!.ActiveJobCheckpoint);
            Assert.Equal(WMWorkspaceJobStatus.Canceled, checkpoint.Status);
            Assert.Equal(new[] { media[0].Id }, checkpoint.StableArtifactIds);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(saved.Path));
            Assert.Single(fixture.Sink.Saved);
        }
        finally { release.TrySetResult(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SwitchingDuringExport_PersistsCancellationAndKeepsTheFirstOutput(bool openRecent)
    {
        await using var fixture = await ExportFixture.CreateAsync(2);
        var controller = fixture.Host.Controller;
        var previous = controller.State;
        var targetId = openRecent ? await fixture.Host.Sessions.CreateEmptyAsync() : null;
        var savingSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sink.BeforeSave = async token =>
        {
            if (fixture.Sink.Attempts.Count != 2) return;
            using var registration = token.Register(() => canceled.TrySetResult());
            savingSecond.SetResult();
            await release.Task;
            token.ThrowIfCancellationRequested();
        };

        Click(ByName(fixture.View, "导出 2 张照片"));
        try
        {
            await savingSecond.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var saved = Assert.Single(fixture.Sink.Saved);
            var bytes = await File.ReadAllBytesAsync(saved.Path);
            if (openRecent)
            {
                var choosing = await OpenRecentsAsync(fixture);
                Click(Assert.Single(choosing.GetVisualDescendants().OfType<Button>(), button => button.Content as string == "取消"));
                await Until(() => !fixture.Switching && !fixture.Window.OwnedWindows.Any() && ByName(fixture.Window, "更多").IsFocused);
                Assert.Equal(previous.SessionGeneration, controller.State.SessionGeneration);
                Assert.True(controller.State.ExportTool.IsBusy);
                Assert.False(canceled.Task.IsCompleted);

                choosing = await OpenRecentsAsync(fixture);
                var list = Assert.Single(choosing.GetVisualDescendants().OfType<ListBox>());
                list.SelectedItem = Assert.Single(list.Items.OfType<ListBoxItem>(), item => item.Tag as string == targetId);
                Click(Assert.Single(choosing.GetVisualDescendants().OfType<Button>(), button => button.Content as string == "打开"));
            }
            else InvokeWorkspaceMenu(fixture.Window, "新建工作台");

            await canceled.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(previous.SessionId, controller.State.SessionId);
            release.SetResult();
            await Until(() => controller.State.SessionId is { } current && current != previous.SessionId
                && controller.State.Activity != WMWorkspaceActivity.Loading && !fixture.Switching);
            if (openRecent) Assert.Equal(targetId, controller.State.SessionId);
            Assert.Empty(controller.State.ExportTool.Results);
            Assert.Empty(controller.State.Media);
            Assert.Single(fixture.Sink.Saved);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(saved.Path));

            var reopened = await fixture.Host.Sessions.OpenAsync(previous.SessionId!);
            Assert.Equal(WMWorkspaceOpenStatus.Opened, reopened.Status);
            var checkpoint = Assert.IsType<WMWorkspaceJobCheckpoint>(reopened.Session!.ActiveJobCheckpoint);
            Assert.Equal(WMWorkspaceJobStatus.Canceled, checkpoint.Status);
            Assert.Equal(new[] { previous.Media[0].Id }, checkpoint.StableArtifactIds);
        }
        finally
        {
            release.TrySetResult();
            foreach (var dialog in fixture.Window.OwnedWindows.ToArray()) dialog.Close();
        }
    }

    [AvaloniaFact]
    public async Task OpeningCurrentHealthyWorkspaceFromRecentsKeepsTheActiveExportAndItsResults()
    {
        await using var fixture = await ExportFixture.CreateAsync(2);
        var controller = fixture.Host.Controller;
        var initial = controller.State;
        var secondWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sink.BeforeSave = async token =>
        {
            if (fixture.Sink.Attempts.Count != 2) return;
            using var registration = token.Register(() => canceled.TrySetResult());
            secondWrite.TrySetResult();
            await release.Task;
            token.ThrowIfCancellationRequested();
        };

        Click(ByName(fixture.View, "导出 2 张照片"));
        try
        {
            await secondWrite.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var first = Assert.Single(fixture.Sink.Saved);
            var bytes = await File.ReadAllBytesAsync(first.Path);
            var dialog = await OpenRecentsAsync(fixture);
            var list = Assert.Single(dialog.GetVisualDescendants().OfType<ListBox>());
            list.SelectedItem = Assert.Single(list.Items.OfType<ListBoxItem>(), item => Equals(item.Tag, initial.SessionId));
            Click(Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), button => button.Content as string == "打开"));
            await Until(() => canceled.Task.IsCompleted || !fixture.Switching && !fixture.Window.OwnedWindows.Any());

            Assert.False(canceled.Task.IsCompleted);
            Assert.True(ByName(fixture.Window, "更多").IsFocused);
            Assert.True(fixture.View.IsEffectivelyVisible);
            Assert.Equal(initial.SessionId, controller.State.SessionId);
            Assert.Equal(initial.SessionGeneration, controller.State.SessionGeneration);
            Assert.Equal(initial.PreviewUrl, controller.State.PreviewUrl);
            Assert.True(controller.State.ExportTool.IsBusy);

            release.SetResult();
            await fixture.ExportedAsync(2);
            Assert.All(controller.State.ExportTool.Results, result => Assert.Equal(WMExportItemStatus.Succeeded, result.Status));
            Assert.Equal(2, fixture.Sink.Attempts.Count);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(first.Path));
        }
        finally
        {
            release.TrySetResult();
            foreach (var dialog in fixture.Window.OwnedWindows.ToArray()) dialog.Close();
        }
    }

    private static async Task<WorkspaceSessionsWindow> OpenRecentsAsync(ExportFixture fixture)
    {
        InvokeWorkspaceMenu(fixture.Window, "最近工作台");
        await Until(() => fixture.Window.OwnedWindows.Any(window => window.IsVisible));
        var dialog = Assert.IsType<WorkspaceSessionsWindow>(Assert.Single(fixture.Window.OwnedWindows));
        dialog.UpdateLayout();
        return dialog;
    }

    [AvaloniaFact]
    public async Task RemovedFailedPhoto_RetryIsUnavailableUntilThePhotoIsRestored()
    {
        await using var fixture = await ExportFixture.CreateAsync(2);
        var controller = fixture.Host.Controller;
        fixture.Sink.FailOnce = "source-1";
        Click(ByName(fixture.View, "导出 2 张照片"));
        await fixture.ExportedAsync(2);
        await Until(() => fixture.View.GetVisualDescendants().OfType<Button>().Any(button =>
            button.IsEffectivelyVisible && button.IsEffectivelyEnabled && Matches(button, "仅重试失败的 1 张")));
        var retry = ByName(fixture.View, "仅重试失败的 1 张");
        var failed = Assert.Single(controller.State.GetRetryableExportMediaIds());
        await controller.RemoveMediaAsync([failed]);
        await Until(() => !retry.IsEffectivelyVisible);
        Assert.Empty(controller.State.GetRetryableExportMediaIds());
        var oldJobId = controller.State.ActiveJob.Id;
        Click(retry);
        await controller.RetryFailedExportAsync();
        Assert.Equal(oldJobId, controller.State.ActiveJob.Id);
        Assert.Equal(2, fixture.Sink.Attempts.Count);
        Assert.Single(fixture.Sink.Saved);

        await controller.UndoAsync();
        await Until(() => retry.IsEffectivelyVisible);
        Assert.Equal(failed, Assert.Single(controller.State.GetRetryableExportMediaIds()));
        Click(retry);
        await fixture.ExportedAsync(3);
        Assert.Contains("source-1", fixture.Sink.Attempts.Last().Name);
        Assert.Equal(2, fixture.Sink.Saved.Count);
    }

    private static Task WaitForCancellationToastAsync(ExportFixture fixture) => Until(() =>
        fixture.Window.GetVisualDescendants().OfType<TextBlock>()
            .Any(text => text.IsEffectivelyVisible && text.Text == "已取消导出。"));

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelButton_CancelsTheOwnedJobAndAllowsAnotherExport(bool fromToolbar)
    {
        await using var fixture = await ExportFixture.CreateAsync(); var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sink.BeforeSave = async token => { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); };
        Click(ByName(fixture.View, "导出 1 张照片")); await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await Until(() => fixture.View.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "取消导出"));
        var toolbarCancel = fixture.Window.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == "取消任务");
        await Until(() => toolbarCancel.IsEffectivelyVisible && toolbarCancel.IsEnabled);
        Click(fromToolbar ? toolbarCancel : ByName(fixture.View, "取消导出"));
        await Until(() => !fixture.Host.Controller.State.ExportTool.IsBusy && !toolbarCancel.IsVisible);
        Assert.Empty(fixture.Sink.Saved); fixture.Sink.BeforeSave = null;
        await Until(() => fixture.View.GetVisualDescendants().OfType<Button>().Any(button => Matches(button, "导出 1 张照片")));
        Click(ByName(fixture.View, "导出 1 张照片")); await fixture.ExportedAsync(2); Assert.Single(fixture.Sink.Saved);
    }

    [AvaloniaFact]
    public async Task RunButton_ReservesOneExportWhileDurableCommandsAreQueued()
    {
        await using var fixture = await ExportFixture.CreateAsync();
        var controller = fixture.Host.Controller;
        var queue = (WMDurableCommandQueue)typeof(WMWorkspaceController)
            .GetField("durableCommands", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller)!;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holding = queue.RunAsync(() => release.Task);
        var started = new ConcurrentDictionary<string, byte>();
        controller.Changed += Track;
        try
        {
            var export = ByName(fixture.View, "导出 1 张照片");
            Click(export);
            Click(export);
            Assert.False(controller.State.ExportTool.IsBusy);
            Assert.Empty(fixture.Sink.Attempts);
            var drain = queue.DrainAsync();
            release.SetResult();
            await drain.WaitAsync(TimeSpan.FromSeconds(15));
            await fixture.ExportedAsync(1);
            Assert.Single(started);
            Assert.Single(fixture.Sink.Saved);
        }
        finally
        {
            controller.Changed -= Track;
            release.TrySetResult();
            await holding;
        }

        void Track(WMWorkspaceState state)
        {
            if (state.ActiveJob is { Kind: WMWorkspaceJobKind.Export, Status: WMWorkspaceJobStatus.Running, Id: { } id })
                started.TryAdd(id, 0);
        }
    }

    [AvaloniaTheory]
    [InlineData("crop")]
    [InlineData("template")]
    [InlineData("removed")]
    public async Task QueuedExport_DoesNotReplaceResultsWhenTheRequestIsNoLongerValid(string change)
    {
        await using var fixture = await ExportFixture.CreateAsync();
        var controller = fixture.Host.Controller;
        Click(ByName(fixture.View, "导出 1 张照片"));
        await fixture.ExportedAsync(1);
        await Until(() => fixture.PendingExport is null);
        var before = controller.State;
        var photo = Assert.Single(before.Media);
        var queue = (WMDurableCommandQueue)typeof(WMWorkspaceController)
            .GetField("durableCommands", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller)!;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holding = queue.RunAsync(() => release.Task);
        Task? removing = null;
        try
        {
            if (change == "removed") removing = controller.RemoveMediaAsync([photo.Id]);
            Click(ByName(fixture.View, "导出 1 张照片"));
            var export = Assert.IsAssignableFrom<Task>(fixture.PendingExport);
            if (change == "crop")
            {
                await controller.BeginCropEditAsync();
                await controller.UpdateCropDraftAsync(WMCropSettings.Identity with { QuarterTurns = 1 });
            }
            else if (change == "template")
            {
                var template = new WMCanvas { ID = "EXPORT-PENDING-TEMPLATE", Name = "未应用模板", LayoutSchemaVersion = 2,
                    CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 320, ReferenceHeight = 200 } };
                await controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(template), WMApplyScope.Current);
            }
            Assert.False(export.IsCompleted);
            var metrics = fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).ToArray();
            release.TrySetResult();
            if (removing is not null) await removing;
            await export.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Single(fixture.Sink.Attempts);
            Assert.Equal(before.ActiveJob, controller.State.ActiveJob);
            Assert.Equal(before.ExportTool.Results, controller.State.ExportTool.Results);
            foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
                Assert.Equal(metrics.FirstOrDefault(pair => pair.Key == stage).Value, fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
            var persisted = await fixture.Host.Sessions.OpenAsync(before.SessionId!);
            Assert.Equal(before.ActiveJob.Id, persisted.Session?.ActiveJobCheckpoint?.Id);
            Assert.Equal(WMWorkspaceJobStatus.Completed, persisted.Session?.ActiveJobCheckpoint?.Status);
            Assert.Equal(change != "removed", controller.State.HasTransientEdits);
        }
        finally
        {
            release.TrySetResult();
            await holding;
            if (removing is not null) await removing;
        }
    }

    [AvaloniaFact]
    public async Task ClaimedExport_UsesTheAcceptedPhotoEvenIfItIsRemovedDuringPreparation()
    {
        await using var fixture = await ExportFixture.CreateAsync();
        var controller = fixture.Host.Controller;
        var photo = Assert.Single(controller.State.Media);
        var gate = new ExportClaimBarrier(fixture.Host.Traces);
        var trace = typeof(WMWorkspaceController).GetField("traceStore", BindingFlags.Instance | BindingFlags.NonPublic)!;
        trace.SetValue(controller, gate);
        var exporting = Task.Run(() => controller.StartExportAsync([photo.Id]));
        try
        {
            await gate.Accepted.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(WMWorkspaceJobStatus.Running, controller.State.ActiveJob.Status);
            await controller.RemoveMediaAsync([photo.Id]);
            Assert.Empty(controller.State.Media);
            Assert.Empty(fixture.Sink.Attempts);
            gate.Continue.TrySetResult();
            await exporting.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(photo.Id, Assert.Single(controller.State.ExportTool.Results).MediaId);
            Assert.Equal(Path.ChangeExtension(photo.DisplayName, ".jpg"), Assert.Single(fixture.Sink.Saved).Name);
            Assert.Equal(WMWorkspaceJobStatus.Completed, controller.State.ActiveJob.Status);
            Assert.Empty(controller.State.Media);
        }
        finally
        {
            gate.Continue.TrySetResult();
            try { await exporting; }
            finally { trace.SetValue(controller, fixture.Host.Traces); }
        }
    }

    [AvaloniaFact]
    public async Task CancelActiveJobBeforeRendering_CancelsTheClaimedExport()
    {
        await using var fixture = await ExportFixture.CreateAsync();
        var controller = fixture.Host.Controller;
        var photo = Assert.Single(controller.State.Media);
        var barrier = new ExportClaimBarrier(fixture.Host.Traces);
        var trace = typeof(WMWorkspaceController).GetField("traceStore", BindingFlags.Instance | BindingFlags.NonPublic)!;
        trace.SetValue(controller, barrier);
        var exporting = Task.Run(() => controller.StartExportAsync([photo.Id]));
        try
        {
            await barrier.Accepted.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await controller.CancelActiveJobAsync();
            barrier.Continue.TrySetResult();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exporting.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.Empty(fixture.Sink.Attempts);
            Assert.False(controller.State.ExportTool.IsBusy);
            Assert.Equal(WMWorkspaceJobStatus.Canceled, controller.State.ActiveJob.Status);
            var persisted = await fixture.Host.Sessions.OpenAsync(controller.State.SessionId!);
            var checkpoint = Assert.IsType<WMWorkspaceJobCheckpoint>(persisted.Session?.ActiveJobCheckpoint);
            Assert.Equal(WMWorkspaceJobStatus.Canceled, checkpoint.Status);
            Assert.Empty(checkpoint.StableArtifactIds);
        }
        finally
        {
            barrier.Continue.TrySetResult();
            try { await exporting; }
            catch (OperationCanceledException) { }
            finally { trace.SetValue(controller, fixture.Host.Traces); }
        }
    }

    [AvaloniaFact]
    public async Task CancelBeforeRendering_PersistsCanceledCheckpointWithoutSavingAndAllowsAnotherExport()
    {
        await using var fixture = await ExportFixture.CreateAsync();
        var controller = fixture.Host.Controller;
        var before = fixture.Host.Metrics.Snapshot().Calls;
        var canceledBeforeRendering = false;
        controller.Changed += CancelWhenCheckpointAppears;
        try
        {
            Click(ByName(fixture.View, "导出 1 张照片"));
            await Until(() => fixture.Window.GetVisualDescendants().OfType<TextBlock>()
                .Any(text => text.IsEffectivelyVisible && text.Text == "已取消导出。"));
            Assert.True(canceledBeforeRendering);
            Assert.False(controller.State.ExportTool.IsBusy);
            Assert.Empty(fixture.Sink.Attempts);
            var saved = await fixture.Host.Sessions.OpenAsync(controller.State.SessionId!);
            Assert.Equal(WMWorkspaceJobStatus.Canceled, saved.Session?.ActiveJobCheckpoint?.Status);
            Assert.Equal(before.OrderBy(pair => pair.Key), fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
        }
        finally { controller.Changed -= CancelWhenCheckpointAppears; }
        Click(ByName(fixture.View, "导出 1 张照片"));
        await fixture.ExportedAsync(1);
        Assert.Single(fixture.Sink.Saved);

        void CancelWhenCheckpointAppears(WMWorkspaceState state)
        {
            if (canceledBeforeRendering || !state.ExportTool.IsBusy || state.Activity == WMWorkspaceActivity.Exporting) return;
            canceledBeforeRendering = true;
            fixture.View.Present(state, true, true);
            Click(ByName(fixture.View, "取消导出"));
        }
    }

    [AvaloniaFact]
    public async Task FolderPickerErrorAfterSessionReplacement_DoesNotShowAnErrorInTheNewWorkspace()
    {
        await using var fixture = await ExportFixture.CreateAsync();
        var response = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.External.Pick = () => response.Task;
        try
        {
            Click(ByName(fixture.View, "选择位置"));
            await fixture.Host.CreateAsync();
            response.SetException(new IOException("stale-folder-error"));
            await Until(() => !fixture.Choosing);
            Assert.DoesNotContain(fixture.Window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.IsEffectivelyVisible && text.Text?.Contains("stale-folder-error", StringComparison.Ordinal) == true);
            Assert.Empty(fixture.Sink.Attempts);
        }
        finally { response.TrySetResult(null); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingFolderPicker_IsSingleAndPreservesLatestDraftOrCancellation(bool cancel)
    {
        await using var fixture = await ExportFixture.CreateAsync(); var pick = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously); fixture.External.Pick = () => pick.Task;
        try
        {
            Click(ByName(fixture.View, "选择位置")); Click(ByName(fixture.View, "选择位置")); Assert.Equal(1, fixture.External.Picks);
            fixture.View.Quality.Number.Value = 87;
            var directory = Path.Combine(fixture.Root, "picked"); pick.SetResult(cancel ? null : directory);
            await Until(() => !fixture.Choosing);
            var draft = fixture.Host.Controller.State.ExportTool.Draft; Assert.Equal(87, draft.Quality);
            Assert.Equal(cancel ? WMExportDestinationKind.PlatformDefault : WMExportDestinationKind.SystemPicker, draft.Destination);
            Assert.Equal(cancel ? null : directory, draft.DestinationDirectory); Assert.Empty(fixture.Sink.Attempts);
        }
        finally { pick.TrySetResult(null); }
    }

    [AvaloniaFact]
    public async Task ExportFolderPicker_UsesTheLatestCheckedPhotosAndQuality()
    {
        await using var fixture = await ExportFixture.CreateAsync(2);
        var controller = fixture.Host.Controller;
        var photos = controller.State.Media.ToArray();
        var response = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.External.Pick = () => response.Task;
        var directory = Path.Combine(fixture.Root, "chosen");
        try
        {
            await controller.ToggleMediaSelectionAsync(photos[1].Id);
            await controller.UpdateExportDraftAsync(controller.State.ExportTool.Draft with { Destination = WMExportDestinationKind.SystemPicker });
            await Until(() => fixture.View.GetVisualDescendants().OfType<Button>().Any(button => Matches(button, "导出 1 张照片")));
            Click(ByName(fixture.View, "导出 1 张照片"));
            await Until(() => fixture.Choosing);
            await controller.ToggleMediaSelectionAsync(photos[0].Id);
            await controller.ToggleMediaSelectionAsync(photos[1].Id);
            fixture.View.Quality.Number.Value = 84;
            response.TrySetResult(directory);
            await fixture.ExportedAsync(1);
            var result = Assert.Single(controller.State.ExportTool.Results);
            Assert.Equal(photos[1].Id, result.MediaId);
            Assert.Equal(Path.ChangeExtension(photos[1].DisplayName, ".jpg"), Assert.Single(fixture.Sink.Saved).Name);
            Assert.Equal(directory, Assert.Single(fixture.Sink.Saved).Directory);
            Assert.Equal(84, controller.State.ExportTool.Draft.Quality);
        }
        finally { response.TrySetResult(null); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateFolderSelection_CannotOverrideDefaultChoiceOrANewSession(bool newSession)
    {
        await using var fixture = await ExportFixture.CreateAsync(); var pick = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously); fixture.External.Pick = () => pick.Task;
        try
        {
            Click(ByName(fixture.View, "选择位置"));
            if (newSession) await fixture.Host.CreateAsync(); else Click(ByName(fixture.View, "默认目录"));
            pick.SetResult(Path.Combine(fixture.Root, "late")); await Until(() => !fixture.Choosing);
            Assert.Equal(WMExportDestinationKind.PlatformDefault, fixture.Host.Controller.State.ExportTool.Draft.Destination); Assert.Null(fixture.Host.Controller.State.ExportTool.Draft.DestinationDirectory); Assert.Empty(fixture.Sink.Attempts);
        }
        finally { pick.TrySetResult(null); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingWorkbench_RejectsALatePickerResultWithoutSaving(bool triggeredByExport)
    {
        await using var fixture = await ExportFixture.CreateAsync(); var pick = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously); fixture.External.Pick = () => pick.Task;
        try
        {
            if (triggeredByExport)
            {
                var draft = fixture.Host.Controller.State.ExportTool.Draft;
                await fixture.Host.Controller.UpdateExportDraftAsync(draft with { Destination = WMExportDestinationKind.SystemPicker });
            }
            Click(ByName(fixture.View, triggeredByExport ? "导出 1 张照片" : "选择位置"));
            await Until(() => fixture.External.Picks == 1);
            fixture.Window.Close(); await Until(() => !fixture.Window.IsVisible);
            pick.SetResult(Path.Combine(fixture.Root, "late")); await Until(() => !fixture.Choosing); Assert.Empty(fixture.Sink.Attempts);
        }
        finally { pick.TrySetResult(null); }
    }

    [AvaloniaFact]
    public async Task NewWorkspace_DoesNotWaitForAnExportFolderPickerOrUseItsLateResult()
    {
        await using var fixture = await ExportFixture.CreateAsync();
        var controller = fixture.Host.Controller;
        var original = controller.State.SessionId;
        var pick = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.External.Pick = () => pick.Task;
        try
        {
            await controller.UpdateExportDraftAsync(controller.State.ExportTool.Draft with { Destination = WMExportDestinationKind.SystemPicker });
            Click(ByName(fixture.View, "导出 1 张照片"));
            await Until(() => fixture.Choosing);
            InvokeWorkspaceMenu(fixture.Window, "新建工作台");
            await Until(() => controller.State.SessionId is { } id && id != original && !fixture.Switching);
            Assert.True(fixture.Choosing);

            pick.SetResult(Path.Combine(fixture.Root, "late"));
            await Until(() => !fixture.Choosing);
            Assert.Null(controller.State.ExportTool.Draft.DestinationDirectory);
            Assert.Empty(fixture.Sink.Attempts);
        }
        finally { pick.TrySetResult(null); }
    }

    private static void InvokeWorkspaceMenu(PhotoWorkspaceWindow window, string label)
    {
        var menu = ByName(window, "更多").ContextMenu!;
        Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Header as string == label)
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    private static WMWorkspaceState State() => new() { Media = [new WMWorkspaceMedia { Id = "photo", DisplayName = "photo.jpg", OriginalReference = "photo.jpg", Artifact = new WMImageArtifact { Id = "source", FilePath = "photo.jpg" } }] };
    private static Rect Bounds(Visual control, Visual root) => new(control.TranslatePoint(default, root)!.Value, control.Bounds.Size);
    private static bool Matches(Button button, string label) => AutomationProperties.GetName(button) == label
        || AutomationProperties.GetName(button) == "导出选中图片" && button.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == label);
    private static Button ByName(Control root, string label) { root.UpdateLayout(); return root.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && Matches(button, label)); }
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Until(Func<bool> condition) { var deadline = DateTime.UtcNow.AddSeconds(15); while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10); Assert.True(condition()); }

    private sealed class ExportFixture : IAsyncDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "watermark-desktop-export-workflow", Guid.NewGuid().ToString("N"));
        public PhotoWorkspaceWindow Window { get; private set; } = null!;
        public WMNativeWorkspaceHost Host { get; private set; } = null!;
        public DesktopExportControls View { get; private set; } = null!;
        public External External { get; } = new();
        public Sink Sink { get; private set; } = null!;
        public bool Choosing => (bool)typeof(PhotoWorkspaceWindow).GetField("choosingExportDirectory", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Window)!;
        public bool Switching => (bool)typeof(PhotoWorkspaceWindow).GetField("switchingWorkspace", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Window)!;
        public Task? PendingExport => (typeof(PhotoWorkspaceWindow).GetField("exportCompletion", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Window) as TaskCompletionSource)?.Task;
        public static async Task<ExportFixture> CreateAsync(int count = 1)
        {
            var fixture = new ExportFixture(); fixture.Sink = new Sink(Path.Combine(fixture.Root, "outputs"));
            var accounts = new Accounts();
            var services = NativeApplicationServices.Create(new Window(), accounts, DispatchProxy.Create<IWMWorkspaceSessionStore, UnusedSessions>()) with { External = fixture.External };
            fixture.Window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(fixture.Root, "sessions"), accounts: accounts, applicationServices: services, exportSink: fixture.Sink); fixture.Window.Show();
            T Field<T>(string name) => (T)typeof(PhotoWorkspaceWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Window)!;
            await Until(() => Field<bool>("initialized")); fixture.Host = Field<WMNativeWorkspaceHost>("host"); fixture.View = Field<DesktopExportControls>("exportSettings");
            var sources = new List<IWMPhotoImportSource>(); Directory.CreateDirectory(fixture.Root);
            for (var index = 0; index < count; index++)
            {
                var path = Path.Combine(fixture.Root, $"source-{index}.png"); using var bitmap = new SKBitmap(240, 160); bitmap.Erase(index == 0 ? SKColors.Coral : SKColors.RoyalBlue); using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); await File.WriteAllBytesAsync(path, data.ToArray()); sources.Add(new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path))));
            }
            await fixture.Host.Controller.ImportMediaAsync(sources); Click(ByName(fixture.Window, "导出")); await Until(() => fixture.View.IsEffectivelyVisible); fixture.Window.UpdateLayout();
            await Until(() => fixture.View.GetVisualDescendants().OfType<Button>().Any(button => Matches(button, $"导出 {count} 张照片"))); return fixture;
        }
        public async Task ExportedAsync(int attempts)
        {
            await Until(() => Sink.Attempts.Count >= attempts && !Host.Controller.State.ExportTool.IsBusy);
            await Until(() => View.GetVisualDescendants().OfType<Button>().Any(button => Matches(button, $"导出 {Host.Controller.State.Media.Count(media => media.IsSelected)} 张照片")));
            await Until(() => Window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.IsEffectivelyVisible && (text.Text?.StartsWith("已导出 ") == true || text.Text?.StartsWith("导出失败") == true)));
            Window.UpdateLayout();
        }
        public async ValueTask DisposeAsync() { if (Window is not null && Window.IsVisible) { Window.Close(); await Until(() => !Window.IsVisible); } if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }
    private sealed class External : IWMExternalActionService
    {
        public int Picks; public string? Directory; public Func<Task<string?>>? Pick; public List<string> Revealed { get; } = [];
        public Task<string?> PickFolderAsync() { Picks++; return Pick?.Invoke() ?? Task.FromResult(Directory); }
        public string? ResolveContainingFolder(string? path) => path is null ? null : Path.GetDirectoryName(path);
        public Task<bool> RevealFolderAsync(string path) { Revealed.Add(path); return Task.FromResult(true); }
        public Task OpenUrlAsync(string url) => throw new InvalidOperationException("Unexpected external navigation");
        public Task CopyTextAsync(string text) => throw new InvalidOperationException("Unexpected clipboard request");
    }

    private sealed class ExportClaimBarrier(IWMWorkspaceTraceStore inner) : IWMWorkspaceTraceStore
    {
        public TaskCompletionSource Accepted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task RecordLogAsync(WMDiagnosticLogEvent log, CancellationToken token = default)
        {
            if (log.EventName == "workspace-command-completed" && log.Properties?.GetValueOrDefault("command") == "RunExportJobAsync")
            {
                // The checkpoint is persisted and the durable queue is free, but rendering has not begun.
                Accepted.TrySetResult();
                Continue.Task.Wait(TimeSpan.FromSeconds(20));
            }
            return inner.RecordLogAsync(log, token);
        }

        public Task RecordAsync(WMWorkspaceTraceEvent trace, CancellationToken token = default) => inner.RecordAsync(trace, token);
        public Task<IReadOnlyList<WMWorkspaceTraceEvent>> ReadLatestAsync(int take = 100, CancellationToken token = default) => inner.ReadLatestAsync(take, token);
        public Task<IReadOnlyList<WMDiagnosticLogEvent>> ReadLatestLogsAsync(int take = 200, CancellationToken token = default) => inner.ReadLatestLogsAsync(take, token);
        public Task<string> CreateReportAsync(WMImagingDiagnosticSnapshot? imaging = null, CancellationToken token = default) => inner.CreateReportAsync(imaging, token);
        public Task ClearAsync(CancellationToken token = default) => inner.ClearAsync(token);
    }
    private sealed class Accounts : IWMAccountService
    {
        public WMAccountState State { get; } = new(false, null, "", "", null, false, 0, null);
        public event Action? Changed { add { } remove { } }
        public Task RefreshAsync(CancellationToken token = default) => Task.CompletedTask;
        public Task SignOutAsync() => Unexpected();
        public Task<WMAccountResult> LoginAsync(WMLoginRequest request, CancellationToken token) => Unexpected();
        public Task<WMAccountResult> RegisterAsync(WMRegisterRequest request, CancellationToken token) => Unexpected();
        public Task<WMAccountResult> RecoverPasswordAsync(WMRecoverPasswordRequest request, CancellationToken token) => Unexpected();
        public Task<WMAccountResult> ChangePasswordAsync(WMChangePasswordRequest request, CancellationToken token) => Unexpected();
        public Task<WMAccountResult> DeleteAccountAsync(WMDeleteAccountRequest request, CancellationToken token) => Unexpected();
        public Task<WMAccountResult> SendVerificationCodeAsync(string email, CancellationToken token) => Unexpected();
        private static Task<WMAccountResult> Unexpected() => throw new InvalidOperationException("Unexpected account operation");
    }
    private sealed record Saved(string Name, string Path, WMExportFormat Format, WMExportDestinationKind Destination, string? Directory);
    private sealed class Sink(string root) : IWMExportSink
    {
        public ConcurrentQueue<Saved> Attempts { get; } = new(); public ConcurrentQueue<Saved> Saved { get; } = new(); public string? FailOnce; public Func<CancellationToken, Task>? BeforeSave;
        public bool SaveToRequestedDirectory;
        public Task<string> SaveAsync(string renderedPath, string name, WMExportFormat format, WMExportDestinationKind destination, CancellationToken token = default) => SaveAsync(renderedPath, name, format, destination, null, token);
        public async Task<string> SaveAsync(string renderedPath, string name, WMExportFormat format, WMExportDestinationKind destination, string? directory, CancellationToken token = default)
        {
            var targetRoot = SaveToRequestedDirectory && directory is not null ? directory : root;
            var saved = new Saved(name, Path.Combine(targetRoot, Guid.NewGuid().ToString("N") + "-" + name), format, destination, directory); Attempts.Enqueue(saved);
            if (BeforeSave is { } wait) await wait(token);
            if (FailOnce is { } fail && name.Contains(fail, StringComparison.Ordinal)) { FailOnce = null; throw new IOException("Synthetic save failure"); }
            Directory.CreateDirectory(targetRoot); await using var source = File.OpenRead(renderedPath); await using var output = File.Create(saved.Path); await source.CopyToAsync(output, token); Saved.Enqueue(saved); return saved.Path;
        }
    }
    public class UnusedSessions : DispatchProxy { protected override object? Invoke(MethodInfo? method, object?[]? args) => throw new InvalidOperationException("Unexpected settings/cache operation"); }
}
