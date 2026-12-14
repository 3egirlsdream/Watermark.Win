using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Interactivity;
using Watermark.Avalonia.Galleries;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopImportProgressTests
{
    [Fact]
    public void SmoothProgressAnimator_IsFrameRateIndependentAcross60Hz120HzAnd144Hz()
    {
        static double[] RunSchedule(int hz)
        {
            var animator = new SmoothProgressAnimator();
            var dt = 1.0 / hz;
            var samples = new List<double>();
            animator.Update(new WMMediaImportState(true, 0, 4, 0, WMOperationStage.Staging, "准备导入", 1), 1);

            // Simulate 4 backend milestones spaced 150ms apart (total 0.6s)
            var totalFrames = (int)Math.Round(0.6 * hz);
            var previous = 0.0;
            for (var frame = 1; frame <= totalFrames; frame++)
            {
                var elapsed = frame * dt;
                if (elapsed >= 0.45)
                    animator.Update(new WMMediaImportState(true, 3, 4, 88, WMOperationStage.Encoding, "编码中", 1), 1);
                else if (elapsed >= 0.30)
                    animator.Update(new WMMediaImportState(true, 2, 4, 62, WMOperationStage.Processing, "处理中", 1), 1);
                else if (elapsed >= 0.15)
                    animator.Update(new WMMediaImportState(true, 1, 4, 34, WMOperationStage.Decoding, "解码中", 1), 1);

                Assert.True(animator.Step(dt));
                Assert.True(animator.DisplayedProgress >= previous - 1e-9,
                    $"DisplayedProgress regressed at {hz}Hz frame {frame}: {previous} -> {animator.DisplayedProgress}");
                // Bound single-frame jump so transitions stay visually smooth instead of teleporting.
                Assert.True(animator.DisplayedProgress - previous < 0.12,
                    $"Single-frame jump too large at {hz}Hz: {animator.DisplayedProgress - previous}");
                previous = animator.DisplayedProgress;

                if (Math.Abs(elapsed - 0.15) < dt * 0.6
                    || Math.Abs(elapsed - 0.30) < dt * 0.6
                    || Math.Abs(elapsed - 0.45) < dt * 0.6
                    || frame == totalFrames)
                {
                    samples.Add(animator.DisplayedProgress);
                }
            }

            return [.. samples];
        }

        var hz60 = RunSchedule(60);
        var hz120 = RunSchedule(120);
        var hz144 = RunSchedule(144);

        Assert.True(hz60[^1] > 0.70 && hz60[^1] <= 0.94);
        Assert.InRange(Math.Abs(hz60[^1] - hz120[^1]), 0, 0.015);
        Assert.InRange(Math.Abs(hz60[^1] - hz144[^1]), 0, 0.015);
        Assert.InRange(Math.Abs(hz120[^1] - hz144[^1]), 0, 0.01);
    }

    [Fact]
    public void SmoothProgressAnimator_GentleCreepStaysBelow100ThenCompletesAndFadesOutCleanly()
    {
        var animator = new SmoothProgressAnimator();
        animator.Update(new WMMediaImportState(true, 0, 1, 25, WMOperationStage.Decoding, "正在解码大尺寸图片", 7), 2);

        // Stall for 2 seconds at 60Hz while backend stays at 25%
        var previous = 0.0;
        for (var i = 0; i < 120; i++)
        {
            Assert.True(animator.Step(1.0 / 60.0));
            Assert.True(animator.DisplayedProgress >= previous);
            previous = animator.DisplayedProgress;
        }

        Assert.True(animator.DisplayedProgress > 0.25);
        Assert.True(animator.DisplayedProgress < 0.95);
        Assert.Equal(SmoothProgressPhase.Active, animator.Phase);

        // Backend finishes -> smooth sweep to 100%, brief hold, smooth fade-out, then Hidden
        animator.Update(new WMMediaImportState(false, 1, 1, 100, WMOperationStage.Completed, "已导入 1 张素材", 7), 2);
        Assert.Equal(SmoothProgressPhase.Completing, animator.Phase);

        var reachedFull = false;
        var sawFadeOut = false;
        for (var i = 0; i < 180 && animator.NeedsAnimationFrame; i++)
        {
            animator.Step(1.0 / 60.0);
            if (animator.DisplayedProgress >= 0.9995) reachedFull = true;
            if (animator.Phase == SmoothProgressPhase.FadingOut) sawFadeOut = true;
        }

        Assert.True(reachedFull);
        Assert.True(sawFadeOut);
        Assert.Equal(SmoothProgressPhase.Hidden, animator.Phase);
        Assert.False(animator.IsVisible);
        Assert.False(animator.NeedsAnimationFrame);

        // Re-receiving the same completed state must not re-show the overlay
        animator.Update(new WMMediaImportState(false, 1, 1, 100, WMOperationStage.Completed, "已导入 1 张素材", 7), 2);
        Assert.Equal(SmoothProgressPhase.Hidden, animator.Phase);
    }

    [Fact]
    public void SmoothProgressAnimator_ResetsImmediatelyOnFailureOrSessionChange()
    {
        var animator = new SmoothProgressAnimator();
        animator.Update(new WMMediaImportState(true, 0, 2, 30, WMOperationStage.Decoding, "正在解码", 3), 1);
        animator.Step(1.0 / 60.0);
        Assert.True(animator.IsVisible);

        // Failure / cancellation resets to Idle
        animator.Update(WMMediaImportState.Idle, 1);
        Assert.False(animator.IsVisible);
        Assert.False(animator.NeedsAnimationFrame);

        // Session change resets an active completion fade-out
        animator.Update(new WMMediaImportState(false, 1, 1, 100, WMOperationStage.Completed, "完成", 4), 1);
        Assert.True(animator.IsVisible);
        animator.Update(WMMediaImportState.Idle, 2);
        Assert.False(animator.IsVisible);
        Assert.False(animator.NeedsAnimationFrame);
    }

    [AvaloniaFact]
    public void SmoothProgressBar_RendersCleanlyAcrossActiveAndCompletedStates()
    {
        var bar = new SmoothProgressBar { Width = 280, Height = 6 };
        bar.Measure(new Size(280, 6));
        bar.Arrange(new Rect(0, 0, 280, 6));

        foreach (var (progress, shimmer) in new[] { (0.0, true), (0.35, true), (0.82, true), (1.0, false) })
        {
            bar.Progress = progress;
            bar.ShimmerPhase = 0.4;
            bar.ShowShimmer = shimmer;

            using var target = new RenderTargetBitmap(new PixelSize(280, 6), new Vector(96, 96));
            target.Render(bar);
        }
    }

    [AvaloniaFact]
    public void DesktopImportProgressOverlay_DoesNotClipFloatingShadow()
    {
        var overlay = new DesktopImportProgressOverlay();
        var host = new Grid
        {
            Width = 520,
            Height = 220,
            Background = global::Avalonia.Media.Brushes.White,
            Children = { overlay }
        };
        var window = new Window
        {
            Width = 520,
            Height = 220,
            Content = host
        };
        try
        {
            window.Show();
            overlay.Present(new WMMediaImportState(true, 0, 1, 34, WMOperationStage.Decoding, "正在解码 Fujifilm X-T3 - 2784.RAF", 1), 1);
            for (var i = 0; i < 20; i++) overlay.Animator.Step(1.0 / 60.0);
            typeof(DesktopImportProgressOverlay)
                .GetMethod("ApplyVisualState", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(overlay, null);
            window.UpdateLayout();

            var card = Field<Border>(overlay, "card");
            var cardOrigin = card.TranslatePoint(new Point(0, 0), host)!.Value;
            var cardRect = new Rect(cardOrigin, card.Bounds.Size);

            var chain = card.GetSelfAndVisualAncestors()
                .Select(v => $"{v.GetType().Name}(Clip={v.ClipToBounds},Bounds={v.Bounds},Opacity={v.Opacity})")
                .ToArray();

            using var target = new RenderTargetBitmap(new PixelSize(520, 220), new Vector(96, 96));
            target.Render(host);
            using var ms = new MemoryStream();
            target.Save(ms);
            using var sk = SKBitmap.Decode(ms.ToArray());

            var centerX = (int)Math.Round(cardRect.Center.X);
            var belowY = (int)Math.Round(cardRect.Bottom + 6);
            var leftX = (int)Math.Round(cardRect.Left - 5);
            var rightX = (int)Math.Round(cardRect.Right + 5);
            var midY = (int)Math.Round(cardRect.Center.Y);
            var belowPx = sk.GetPixel(centerX, belowY);
            var leftPx = sk.GetPixel(leftX, midY);
            var rightPx = sk.GetPixel(rightX, midY);

            Assert.True(belowPx.Red < 252 || belowPx.Green < 252 || belowPx.Blue < 252,
                $"Shadow below card was clipped! belowPx={belowPx}, cardRect={cardRect}, chain={string.Join(" -> ", chain)}");
            Assert.True(leftPx.Red < 254 || leftPx.Green < 254 || leftPx.Blue < 254,
                $"Shadow left of card was clipped! leftPx={leftPx}, cardRect={cardRect}, chain={string.Join(" -> ", chain)}");
            Assert.True(rightPx.Red < 254 || rightPx.Green < 254 || rightPx.Blue < 254,
                $"Shadow right of card was clipped! rightPx={rightPx}, cardRect={cardRect}, chain={string.Join(" -> ", chain)}");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task PhotoWorkspaceWindow_ShowsImportProgressOverlayDuringImportAndClearsOnFailure()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-import-progress-ui", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var photoBytes = CreatePhotoBytes(SKColors.CornflowerBlue);
        var window = new PhotoWorkspaceWindow(workingRoot: root);
        try
        {
            window.Show();
            await UntilAsync(() => Field<bool>(window, "initialized"));
            var host = Field<WMNativeWorkspaceHost>(window, "host");
            var overlay = Field<DesktopImportProgressOverlay>(window, "importProgressOverlay");

            Assert.False(overlay.IsVisible);

            var gateFirst = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstOpened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var observedProgress = new List<WMMediaImportState>();
            void Capture(WMWorkspaceState state)
            {
                if (state.MediaImport.OperationId != 0)
                    lock (observedProgress) observedProgress.Add(state.MediaImport);
            }
            host.Controller.Changed += Capture;

            var beforeMetrics = host.Metrics.Snapshot();
            var importing = host.Controller.ImportMediaAsync(
            [
                new WMPhotoImportSource("one.png", _ =>
                {
                    firstOpened.TrySetResult();
                    return gateFirst.Task;
                }),
                new WMPhotoImportSource("two.png", _ => Task.FromResult<Stream>(new MemoryStream(photoBytes, writable: false)))
            ]);

            try
            {
                await firstOpened.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await UntilAsync(() => overlay.IsVisible && overlay.Animator.Phase == SmoothProgressPhase.Active);

                var progressNode = window.GetVisualDescendants()
                    .OfType<Control>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == "desktop-import-progress");
                Assert.True(progressNode.IsVisible);

                gateFirst.SetResult(new MemoryStream(photoBytes, writable: false));
                await importing;
            }
            finally
            {
                gateFirst.TrySetCanceled();
                host.Controller.Changed -= Capture;
            }

            Assert.Equal(2, host.Controller.State.Media.Count);
            Assert.Equal(WMOperationStage.Completed, host.Controller.State.MediaImport.Stage);
            Assert.Equal(100, host.Controller.State.MediaImport.Progress);
            Assert.False(host.Controller.State.MediaImport.IsBusy);

            lock (observedProgress)
            {
                Assert.Contains(observedProgress, item => item.IsBusy && item.Progress > 0 && item.Progress < 100);
                for (var i = 1; i < observedProgress.Count; i++)
                    Assert.True(observedProgress[i].Progress >= observedProgress[i - 1].Progress - 0.0001);
            }

            // Verify zero extra decodes/encodes were introduced by progress tracking
            var afterMetrics = host.Metrics.Snapshot();
            Assert.Equal(2, afterMetrics.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode)
                - beforeMetrics.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
            Assert.Equal(2, afterMetrics.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode)
                - beforeMetrics.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));

            // A failed import must immediately clear busy state and hide the overlay
            var failGate = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
            var failOpened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var failing = host.Controller.ImportMediaAsync(
            [
                new WMPhotoImportSource("broken.png", _ =>
                {
                    failOpened.TrySetResult();
                    return failGate.Task;
                })
            ]);

            await failOpened.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await UntilAsync(() => overlay.IsVisible && overlay.Animator.Phase == SmoothProgressPhase.Active);
            failGate.SetResult(new MemoryStream([1, 2, 3]));
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing);

            Assert.Equal(WMMediaImportState.Idle, host.Controller.State.MediaImport);
            await UntilAsync(() => !overlay.IsVisible && !overlay.Animator.NeedsAnimationFrame);
        }
        finally
        {
            window.Close();
            await UntilAsync(() => !window.IsVisible);
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    [AvaloniaFact]
    public async Task GalleryStarTrail_ShowsProgressFromClickThroughBatchImportAndVirtualizesFrames()
    {
        var directory = Directory.CreateTempSubdirectory("wm-gallery-stack-progress-");
        var paths = Enumerable.Range(0, 240).Select(i => Path.Combine(directory.FullName, $"frame-{i:D3}.png")).ToArray();
        var pixels = CreatePhotoBytes(SKColors.MidnightBlue);
        foreach (var path in paths) File.WriteAllBytes(path, pixels);
        var catalog = new PhotoGalleryCatalog(Path.Combine(directory.FullName, "Galleries"));
        await catalog.UpdateAsync(_ => [PhotoGallery.Create("星轨") with { Files = paths }]);
        var window = new PhotoWorkspaceWindow(workingRoot: directory.FullName) { Width = 1280, Height = 800 };
        Button ById(string id) => window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == id);
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Exception? testFailure = null;
        try
        {
            window.Show();
            await UntilAsync(() => window.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "打开图库 星轨" && b.IsEffectivelyVisible));
            Click(window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "打开图库 星轨"));
            var strip = Field<DesktopMediaStrip>(window, "mediaPane");
            await UntilAsync(() => strip.VisibleRows.Count == paths.Length);
            ById("desktop-titlebar-menu-media").ContextMenu!.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "全选素材"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await UntilAsync(() => strip.SelectedVisibleRows.Count() == paths.Length);

            var overlay = Field<DesktopImportProgressOverlay>(window, "importProgressOverlay");
            void OpenStarTrail()
            {
                window.UpdateLayout();
                var photo = Assert.Single(strip.GetVisualDescendants().OfType<Button>(), button =>
                    AutomationProperties.GetAutomationId(button) == "desktop-media-open"
                    && AutomationProperties.GetName(button) == Path.GetFileName(paths[0]));
                var command = DesktopMenuTestAccess.GalleryPhotoCommand(photo, "合成星轨…");
                Assert.True(command.IsEnabled);
                command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            OpenStarTrail();
            var tool = Field<DesktopGalleryImageTool>(window, "imageTool");
            Assert.True(overlay.IsVisible);
            Assert.Equal(SmoothProgressPhase.Active, overlay.Animator.Phase);
            Assert.Equal("正在导入 240 张图片", Field<TextBlock>(overlay, "titleText").Text);
            await UntilAsync(() => tool.Host.Controller.State.MediaImport is { IsBusy: true, CompletedCount: > 0 and < 240 }
                && overlay.Animator is { Phase: SmoothProgressPhase.Active, TargetProgress: > 0 and < 1 });
            Assert.False(tool.Ready);
            await UntilAsync(() => tool.Ready);
            window.UpdateLayout();
            Assert.Equal(paths.Length, tool.Host.Controller.State.Media.Count);
            Assert.Equal(1d, overlay.Animator.TargetProgress);
            var inspector = tool.GetVisualDescendants().OfType<MultiFrameControls>().Single();
            Border[] Rows() => inspector.GetVisualDescendants().OfType<Border>().Where(b => AutomationProperties.GetAutomationId(b) == "multi-frame-row").ToArray();
            Assert.InRange(Rows().Length, 1, 32);
            var scroller = inspector.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Classes.Contains("frame-list-scroll"));
            scroller.ScrollToEnd();
            await UntilAsync(() => { window.UpdateLayout(); return Rows().Any(r => Equals(r.DataContext, tool.Host.Controller.State.Media[^1])); });
            Assert.InRange(Rows().Length, 1, 32);
            var lastFrame = tool.Host.Controller.State.Media[^1];
            Click(Rows().SelectMany(r => r.GetVisualDescendants().OfType<Button>()).Single(b => AutomationProperties.GetName(b) == lastFrame.DisplayName + " 暗场"));
            await UntilAsync(() => tool.Host.Controller.State.MultiFrameTool.Draft.Roles.GetValueOrDefault(lastFrame.Id) == WMFrameRole.Dark);

            var panel = inspector.GetVisualDescendants().OfType<Border>().Single(b => AutomationProperties.GetAutomationId(b) == "multi-progress");
            Assert.False(panel.IsVisible);
            var sawPreviewProgress = false;
            void ObservePreviewProgress(object? sender, AvaloniaPropertyChangedEventArgs change)
            {
                if (change.Property == Visual.IsVisibleProperty && panel.IsVisible) sawPreviewProgress = true;
            }
            panel.PropertyChanged += ObservePreviewProgress;
            try
            {
                Click(ById("multi-preview"));
                await UntilAsync(() => tool.Host.Controller.State.Message == "多帧预览已更新", timeoutSeconds: 60);
                Assert.True(sawPreviewProgress);
            }
            finally
            {
                panel.PropertyChanged -= ObservePreviewProgress;
            }
            Assert.DoesNotContain(panel.GetVisualAncestors(), ancestor => ancestor is ScrollViewer);

            var controller = tool.Host.Controller;
            var exportDirectory = Path.Combine(directory.FullName, "export");
            Assert.True(controller.TrySetExportDirectory(exportDirectory, controller.State.SessionGeneration));
            Assert.Null(controller.GetGalleryStarTrailMasterId());
            Click(window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "导出"));
            await UntilAsync(() => window.OwnedWindows.OfType<DesktopExportDialog>().Any(d => d.IsVisible));
            var dialog = window.OwnedWindows.OfType<DesktopExportDialog>().Single();
            dialog.UpdateLayout();
            var primary = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), button =>
                AutomationProperties.GetAutomationId(button) == "export-primary-button");
            Assert.Equal("导出 1 张星轨成片", AutomationProperties.GetName(primary));
            Assert.True(primary.IsEffectivelyEnabled);
            var exportProgress = Assert.Single(dialog.GetVisualDescendants().OfType<Border>(), control =>
                AutomationProperties.GetAutomationId(control) == "export-progress-panel");
            Assert.False(exportProgress.IsVisible);
            Click(primary);
            await UntilAsync(() => exportProgress.IsEffectivelyVisible && controller.GetGalleryStarTrailMasterId() is null);
            await UntilAsync(() => !dialog.View.IsBusy, timeoutSeconds: 60);
            Assert.False(exportProgress.IsVisible);
            Assert.NotNull(controller.GetGalleryStarTrailMasterId());
            var result = Assert.Single(controller.State.ExportTool.Results);
            Assert.Equal(WMExportItemStatus.Succeeded, result.Status);
            var outputPath = Assert.IsType<string>(result.DestinationHandle);
            Assert.Equal(exportDirectory, Path.GetDirectoryName(outputPath));
            Assert.True(File.Exists(outputPath));
            dialog.Close();
            await UntilAsync(() => Field<DesktopExportDialog?>(window, "exportDialog") is null);
            Click(ById("desktop-titlebar-nav-back"));
            await UntilAsync(() => Field<DesktopGalleryImageTool?>(window, "imageTool") is null);
            Assert.False(overlay.IsVisible);
            File.Delete(paths[^1]);
            OpenStarTrail();
            Assert.True(overlay.IsVisible);
            await UntilAsync(() => Field<DesktopGalleryImageTool?>(window, "imageTool") is null);
            Assert.False(overlay.IsVisible);
        }
        catch (Exception error)
        {
            testFailure = error;
            throw;
        }
        finally
        {
            try
            {
                if (Field<DesktopExportDialog?>(window, "exportDialog") is { } dialog)
                {
                    if (dialog.View.IsBusy)
                    {
                        dialog.View.RequestClose();
                        await UntilAsync(() => !dialog.View.IsBusy);
                    }
                    dialog.Close();
                    await UntilAsync(() => Field<DesktopExportDialog?>(window, "exportDialog") is null);
                }
                window.Close();
                await UntilAsync(() => !window.IsVisible);
                directory.Delete(recursive: true);
            }
            catch (Exception cleanupFailure) when (testFailure is not null)
            {
                throw new AggregateException(testFailure, cleanupFailure);
            }
        }
    }

    private static byte[] CreatePhotoBytes(SKColor color)
    {
        using var bitmap = new SKBitmap(64, 48);
        bitmap.Erase(color);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static async Task UntilAsync(Func<bool> condition, int timeoutSeconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.True(condition());
    }
}
