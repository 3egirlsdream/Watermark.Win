using System.Collections.Concurrent;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Export;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopStandaloneExportTests
{
    [AvaloniaFact]
    public async Task Menus_RemoveWorkspaceSessionEntriesAndStandaloneTemplateDesignerTriggers()
    {
        var root = TempDir("menus");
        var window = new PhotoWorkspaceWindow(workingRoot: root);
        try
        {
            window.Width = 1280;
            window.Height = 820;
            window.Show();
            await UntilAsync(() => IsInitialized(window));
            window.UpdateLayout();

            var fileBtn = ById<Button>(window, "desktop-titlebar-menu-file");
            var fileHeaders = fileBtn.ContextMenu!.Items.OfType<MenuItem>().Select(m => m.Header as string).ToArray();
            Assert.DoesNotContain("新建工作台", fileHeaders);
            Assert.DoesNotContain("最近工作台…", fileHeaders);
            Assert.Contains("导入图片…", fileHeaders);
            Assert.Contains("导出…", fileHeaders);

            var templateBtn = ById<Button>(window, "desktop-titlebar-menu-templates");
            var templateHeaders = templateBtn.ContextMenu!.Items.OfType<MenuItem>().Select(m => m.Header as string).ToArray();
            Assert.Contains("新建水印模板", templateHeaders);
            Assert.DoesNotContain("编辑当前模板", templateHeaders);
            Assert.Contains("导入模板…", templateHeaders);
            Assert.Contains("我的模板", templateHeaders);
            Assert.Contains("模板市场", templateHeaders);

            CreateSampleSource(root, "sidebar.png", SKColors.Gray);
            await window.EditGalleryPhotosAsync([Path.Combine(root, "sidebar.png")]);
            window.UpdateLayout();

            // Right template sidebar keeps search & list clean without duplicating menu action buttons
            var sidebar = Field<TemplateLibraryControls>(window, "templateSidebar");
            Assert.False(ById<Control>(sidebar, "template-sidebar-create").IsVisible);
            Assert.False(ById<Control>(sidebar, "template-sidebar-actions").IsVisible);
            Assert.True(ById<Control>(sidebar, "template-sidebar-search").IsVisible);

            var viewBtn = ById<Button>(window, "desktop-titlebar-menu-view");
            var viewHeaders = viewBtn.ContextMenu!.Items.OfType<MenuItem>().Select(m => m.Header as string).ToArray();
            Assert.DoesNotContain("返回工作台", viewHeaders);
            Assert.Contains("返回主界面", viewHeaders);

            var backBtn = ById<Button>(window, "desktop-titlebar-back");
            Assert.Equal("返回主界面", AutomationProperties.GetName(backBtn));
        }
        finally
        {
            await CloseAndCleanupAsync(window, root);
        }
    }

    [AvaloniaFact]
    [Trait("Platform", "Windows")]
    public async Task WindowsWorkbenchCaption_UsesSquareHoverSurfacesWithGaps()
    {
        if (!OperatingSystem.IsWindows()) return;

        var root = TempDir("caption-hover");
        var window = new PhotoWorkspaceWindow(workingRoot: root) { Width = 1280, Height = 820 };
        try
        {
            window.Show();
            await UntilAsync(() => IsInitialized(window));
            window.UpdateLayout();

            var controls = ById<Border>(window, "desktop-window-controls");
            var buttons = new[] { "minimize", "expand", "close" }
                .Select(id => ById<Button>(controls, $"desktop-window-{id}")).ToArray();
            var positions = buttons.Select(button => button.TranslatePoint(default, window)!.Value).ToArray();
            Assert.Equal(new Size(132, 32), controls.Bounds.Size);
            Assert.All(buttons, button => Assert.Equal(new Size(32, 32), button.Bounds.Size));
            Assert.Equal(44, positions[1].X - positions[0].X, 2);
            Assert.Equal(44, positions[2].X - positions[1].X, 2);

            for (var index = 0; index < buttons.Length; index++)
            {
                var button = buttons[index];
                window.MouseMove(positions[index] + new Vector(16, 16));
                Assert.True(button.IsPointerOver);
                var expected = index == 2 ? StudioTheme.Danger : StudioTheme.HoverSurface;
                Assert.Equal(((ISolidColorBrush)expected).Color, Assert.IsAssignableFrom<ISolidColorBrush>(button.Background).Color);
            }

            window.MouseMove(positions[1] + new Vector(38, 16));
            Assert.All(buttons, button => Assert.False(button.IsPointerOver));
        }
        finally
        {
            await CloseAndCleanupAsync(window, root);
        }
    }

    [AvaloniaFact]
    public async Task ExportButton_OpensBlockingWatermarkModalAndExportsViaCanonicalPipelineWithoutDuplicateRenders()
    {
        var root = TempDir("watermark-export");
        var sink = new RecordingExportSink();
        var window = new PhotoWorkspaceWindow(workingRoot: root, exportSink: sink) { Width = 1280, Height = 820 };
        try
        {
            window.Show();
            await UntilAsync(() => IsInitialized(window));
            var host = Host(window);
            CreateSampleSource(root, "photo-1.png", SKColors.CornflowerBlue);
            CreateSampleSource(root, "photo-2.png", SKColors.ForestGreen);
            await window.EditGalleryPhotosAsync([Path.Combine(root, "photo-1.png"), Path.Combine(root, "photo-2.png")]);
            await UntilAsync(() => host.Controller.State.Media.Count == 2 && host.Controller.State.PreviewUrl is not null);

            Click(ByName<Button>(window, "导出"));
            await UntilAsync(() => window.OwnedWindows.OfType<DesktopExportDialog>().Any(d => d.IsVisible));

            var dialog = Assert.Single(window.OwnedWindows.OfType<DesktopExportDialog>());
            dialog.UpdateLayout();
            Assert.IsAssignableFrom<DesktopDialogWindow>(dialog);
            Assert.Equal(WindowStartupLocation.CenterOwner, dialog.WindowStartupLocation);
            Assert.False(dialog.ShowInTaskbar);
            Assert.Equal("导出水印图片", dialog.Title);
            var titleBar = ById<FKDialogTitleBar>(dialog, "desktop-window-title-bar");
            Assert.Equal(dialog.Title, titleBar.Title);
            Assert.Equal(44, titleBar.Bounds.Height);
            if (OperatingSystem.IsWindows())
            {
                Assert.Same(titleBar.CloseButton, Assert.Single(titleBar.GetVisualDescendants().OfType<Button>()));
                Assert.Equal(new Size(28, 28), titleBar.CloseButton.Bounds.Size);
            }
            var repeatedOpen = window.OpenExportDialogAsync();
            Assert.Same(dialog, Assert.Single(window.OwnedWindows.OfType<DesktopExportDialog>()));
            Assert.False(repeatedOpen.IsCompleted);
            Assert.Equal("导出水印图片", dialog.View.CurrentTitle);
            Assert.NotNull(ById<ScrollViewer>(dialog, "export-queue-list"));

            var labels = dialog.View.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
            foreach (var choice in new[] { "JPEG", "PNG 16", "TIFF 16", "原尺寸", "1920", "3840", "自定义", "默认目录", "选择位置" })
                Assert.Contains(choice, labels);

            var beforeMetrics = host.Metrics.Snapshot().Calls;
            var exportBtn = ById<Button>(dialog, "export-primary-button");
            Assert.True(exportBtn.IsEnabled);
            Assert.Equal("导出 2 张水印图片", AutomationProperties.GetName(exportBtn));

            Click(exportBtn);
            await UntilAsync(() => sink.Saved.Count == 2 && !dialog.View.IsBusy);

            var afterMetrics = host.Metrics.Snapshot().Calls;
            var encodeDelta = afterMetrics.GetValueOrDefault(WMWorkspaceMetricStage.Encode)
                - beforeMetrics.GetValueOrDefault(WMWorkspaceMetricStage.Encode);
            Assert.InRange(encodeDelta, 0, 2);
            Assert.Equal(2, sink.Saved.Count);

            Assert.DoesNotContain(dialog.GetVisualDescendants().OfType<Button>(),
                b => AutomationProperties.GetAutomationId(b) == "export-close-button");
            var closeBounds = titleBar.CloseButton.Bounds;
            var closeCenter = titleBar.CloseButton.TranslatePoint(new Point(closeBounds.Width / 2, closeBounds.Height / 2), dialog);
            Assert.NotNull(closeCenter);
            dialog.MouseDown(closeCenter.Value, MouseButton.Left);
            dialog.MouseUp(closeCenter.Value, MouseButton.Left);
            await UntilAsync(() => !window.OwnedWindows.OfType<DesktopExportDialog>().Any());
            await repeatedOpen.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            await CloseAndCleanupAsync(window, root);
        }
    }

    [AvaloniaFact]
    public async Task GallerySingleGrade_ReusesHomeLayoutAndReturnsToTheScrolledGallery()
    {
        var root = TempDir("scrolled-gallery");
        var paths = Enumerable.Range(0, 120).Select(i => Path.Combine(root, $"frame-{i:000}.png")).ToArray();
        CreateSampleSource(root, Path.GetFileName(paths[0]), SKColors.SeaGreen);
        foreach (var path in paths.Skip(1)) File.Copy(paths[0], path);
        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        await catalog.UpdateAsync(_ => [PhotoGallery.Create("观测") with { Files = paths }]);
        var sink = new RecordingExportSink { OutputDirectory = Path.Combine(root, "out") };
        var window = new PhotoWorkspaceWindow(workingRoot: root, exportSink: sink) { Width = 1000, Height = 700 };
        try
        {
            window.Show();
            await UntilAsync(() => IsInitialized(window));
            await UntilAsync(() => window.GetVisualDescendants().OfType<Button>().Any(b =>
                b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "打开图库 观测"));
            Click(ByName<Button>(window, "打开图库 观测"));
            var gallery = Field<DesktopMediaStrip>(window, "mediaPane");
            await UntilAsync(() => gallery.VisibleRows.Count == paths.Length);
            var missingPhotoCommand = gallery.CreateMediaCommands!(Path.Combine(root, "not-indexed.png"))
                .OfType<MenuItem>().Single(item => Equals(item.Header, "照片调色…"));
            missingPhotoCommand.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Null(Field<DesktopGalleryImageTool?>(window, "imageTool"));
            window.UpdateLayout();
            gallery.Scroller.Offset = new Vector(0, 480);
            window.UpdateLayout();
            var offset = gallery.Scroller.Offset;
            Assert.True(offset.Y > 0);
            var photo = gallery.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetAutomationId(b) == "desktop-media-open");
            var name = AutomationProperties.GetName(photo)!;
            DesktopMenuTestAccess.GalleryPhotoCommand(photo, "照片调色…").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await UntilAsync(() => Field<DesktopGalleryImageTool?>(window, "imageTool")?.Ready == true);
            var tool = Field<DesktopGalleryImageTool>(window, "imageTool");
            var session = tool.Host.Controller;
            Assert.Equal(name, Assert.Single(session.State.Media).DisplayName);
            Assert.Single(tool.Inputs.VisibleRows);
            var sidebar = ById<Button>(window, "desktop-media-sidebar-toggle");
            Assert.True(sidebar.IsEffectivelyVisible);
            Click(sidebar);
            await UntilAsync(() => !tool.Inputs.IsEffectivelyVisible);
            Click(sidebar);
            await UntilAsync(() => tool.Inputs.IsEffectivelyVisible && tool.Inputs.Bounds.Width >= 180);
            var fileMenu = ById<Button>(window, "desktop-titlebar-menu-file").ContextMenu!;
            var exportItem = fileMenu.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "导出…"));
            var busy = ById<Border>(window, "desktop-preview-busy");
            var pendingRead = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var source = new WMPhotoImportSource("reference.png", token => pendingRead.Task.WaitAsync(token));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var import = session.ImportColorReferenceDraftAsync(source, timeout.Token);
            await UntilAsync(() => busy.IsVisible && !exportItem.IsEnabled);
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => import);
            Assert.False(timeout.IsCancellationRequested);
            Assert.Same(tool, Field<DesktopGalleryImageTool>(window, "imageTool"));
            await UntilAsync(() => !busy.IsVisible && exportItem.IsEnabled);

            var cursor = session.State.HistoryCursor;
            var numericText = ByName<NumericUpDown>(tool, "曝光").GetVisualDescendants().OfType<TextBox>().Single();
            numericText.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Assert.True(tool.Ready);
            var exposure = ByName<Slider>(tool, "曝光");
            exposure.Value = 1;
            await UntilAsync(() => ByName<Button>(tool, "撤销").IsEnabled);
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
            await UntilAsync(() => !session.State.HasTransientEdits && exposure.Value == 0);
            Assert.Equal(cursor, session.State.HistoryCursor);
            ByName<Slider>(tool, "曝光").Value = 1;
            await UntilAsync(() => session.State.HasTransientEdits);
            exportItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await UntilAsync(() => window.OwnedWindows.OfType<DesktopExportDialog>().Any(d => d.IsVisible));
            var dialog = Assert.Single(window.OwnedWindows.OfType<DesktopExportDialog>());
            Assert.Equal("导出调色图片", dialog.Title);
            Click(ById<Button>(dialog, "export-apply-pending"));
            var primary = ById<Button>(dialog, "export-primary-button");
            await UntilAsync(() => primary.IsEnabled && !dialog.View.IsBusy);
            Click(primary);
            await UntilAsync(() => sink.Saved.Count == 1 && !dialog.View.IsBusy);
            Click(ById<Button>(dialog, "desktop-window-close"));
            await UntilAsync(() => Field<DesktopExportDialog?>(window, "exportDialog") is null);
            Click(ById<Button>(window, "desktop-return-to-gallery"));
            await UntilAsync(() => Field<DesktopGalleryImageTool?>(window, "imageTool") is null);
            window.UpdateLayout();
            Assert.Equal(offset, gallery.Scroller.Offset);
            Assert.Equal(paths.Length + 1, gallery.VisibleRows.Count);
            Assert.Empty(gallery.SelectedVisibleRows);
            Assert.True(exportItem.IsEnabled);
            Assert.Equal(name, Path.GetFileName(Field<string>(window, "currentPath")));
        }
        finally { await CloseAndCleanupAsync(window, root); }
    }

    [AvaloniaFact]
    public async Task ExportModal_AdaptsToStarTrailAndColorGradeScenarios()
    {
        var root = TempDir("multi-scenario");
        var destination = Path.Combine(root, "output");
        var sink = new RecordingExportSink { OutputDirectory = destination };
        var names = new[] { "night-A.png", "night-B.png", "day.png" };
        var paths = names.Select(n => Path.Combine(root, n)).ToArray();
        for (var i = 0; i < names.Length; i++)
            CreateSampleSource(root, names[i], new SKColor((byte)(40 + i * 20), 50, 80));
        var originalBytes = paths.Select(File.ReadAllBytes).ToArray();
        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        await catalog.UpdateAsync(_ => [PhotoGallery.Create("夜空") with { Files = paths }]);
        var window = new PhotoWorkspaceWindow(workingRoot: root, exportSink: sink) { Width = 1280, Height = 820 };
        try
        {
            window.Show();
            await UntilAsync(() => IsInitialized(window));
            window.UpdateLayout();
            await UntilAsync(() => window.GetVisualDescendants().OfType<Button>().Any(b =>
                b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "打开图库 夜空"));
            Click(ByName<Button>(window, "打开图库 夜空"));
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            await UntilAsync(() => strip.VisibleRows.Count == 3);
            window.UpdateLayout();
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), button =>
                AutomationProperties.GetAutomationId(button) is "gallery-color-grade" or "gallery-star-trail");
            MenuItem PhotoCommand(string label) => DesktopMenuTestAccess.GalleryPhotoCommand(ByName<Button>(strip, names[0]), label);
            Assert.False(PhotoCommand("合成星轨…").IsEnabled);
            var menus = ById<Button>(window, "desktop-titlebar-menu-media").ContextMenu!;
            menus.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "全选素材")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await UntilAsync(() => strip.SelectedVisibleRows.Count() == 3);
            var dayTile = ByName<Button>(strip, "day.png").GetVisualAncestors().OfType<Control>()
                .First(c => AutomationProperties.GetAutomationId(c) == "desktop-media-tile");
            ById<CheckBox>(dayTile, "desktop-media-check").IsChecked = false;
            await UntilAsync(() => strip.SelectedVisibleRows.Count() == 2);
            MenuItem StackCommand(string path) => strip.CreateMediaCommands!(path).OfType<MenuItem>().Single(m => Equals(m.Header, "合成星轨…"));
            var uncheckedCommand = StackCommand(paths[2]);
            Assert.False(uncheckedCommand.IsEnabled);
            uncheckedCommand.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Null(Field<DesktopGalleryImageTool?>(window, "imageTool"));
            Assert.True(StackCommand(paths[0]).IsEnabled);
            ApplyFilter("night");
            await UntilAsync(() => strip.SelectedVisibleRows.Count() == 2);

            PhotoCommand("照片调色…").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var tool = await ToolAsync();
            var session = tool.Host.Controller;
            Assert.Equal(2, session.State.Media.Count);
            Assert.Empty(Host(window).Controller.State.Media);
            var baseline = session.State.HistoryCursor;
            var otherPhoto = session.State.Media.Single(m => m.Id != session.State.CurrentMediaId);
            Click(ByName<Button>(tool.Inputs, otherPhoto.DisplayName));
            await UntilAsync(() => session.State.CurrentMediaId == otherPhoto.Id);
            var exposure = ByName<Slider>(tool, "曝光");
            exposure.Value = .5;
            exposure.Value = 1;
            await UntilAsync(() => session.State.HasTransientEdits);
            Assert.Equal(baseline, session.State.HistoryCursor);
            Click(ByName<Button>(tool, "应用到当前照片"));
            await UntilAsync(() => session.State.HistoryCursor == baseline + 1 && !session.State.HasTransientEdits);
            await UntilAsync(() => tool.CanOpenExport && ByName<Button>(tool, "撤销").IsEffectivelyEnabled);
            exposure.Value = 2;
            await UntilAsync(() => session.State.HasTransientEdits);
            Click(ByName<Button>(tool, "撤销"));
            await UntilAsync(() => !session.State.HasTransientEdits && exposure.Value == 1);
            Assert.Equal(baseline + 1, session.State.HistoryCursor);
            Click(ByName<Button>(tool, "撤销"));
            await UntilAsync(() => session.State.HistoryCursor == baseline);
            Assert.False(session.HasAppliedColorGrade(session.State.CurrentMediaId!));
            await UntilAsync(() => ByName<Button>(tool, "重做").IsEffectivelyEnabled);
            Click(ByName<Button>(tool, "重做"));
            await UntilAsync(() => session.State.HistoryCursor == baseline + 1);
            var dialog = await ExportDialogAsync();
            Assert.Equal("导出调色图片", dialog.Title);
            var primary = ById<Button>(dialog, "export-primary-button");
            Assert.Equal("导出 1 张调色图片", AutomationProperties.GetName(primary));
            Click(primary);
            await UntilAsync(() => sink.Saved.Count == 1 && !dialog.View.IsBusy);
            var firstExport = (await catalog.ReadAsync()).Single();
            Assert.Equal(4, firstExport.Files.Length);
            using (var graded = SKBitmap.Decode(firstExport.Files.Last()))
            {
                var inputPath = session.State.CurrentMedia!.OriginalReference;
                using var original = SKBitmap.Decode(inputPath);
                Assert.True(graded.GetPixel(16, 16).Green > original.GetPixel(16, 16).Green);
            }
            var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            sink.BeforeSave = token => { writing.TrySetResult(); return Task.Delay(Timeout.Infinite, token); };
            Click(primary);
            await writing.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await UntilAsync(() => AutomationProperties.GetName(primary) == "取消导出");
            Click(primary);
            await UntilAsync(() => !dialog.View.IsBusy);
            Assert.Equal(firstExport.Files, (await catalog.ReadAsync()).Single().Files);
            sink.BeforeSave = null;
            await CloseExportAsync(dialog);
            Click(ByName<Button>(tool, "应用到已选 2 张"));
            await UntilAsync(() => session.State.HistoryCursor == baseline + 2);
            dialog = await ExportDialogAsync();
            primary = ById<Button>(dialog, "export-primary-button");
            Assert.Equal("导出 2 张调色图片", AutomationProperties.GetName(primary));
            Click(primary);
            await UntilAsync(() => sink.Saved.Count == 3 && !dialog.View.IsBusy);
            await CloseExportAsync(dialog);
            await BackAsync();

            Assert.Equal("night", strip.Filter.Query);
            Assert.Equal(2, strip.SelectedVisibleRows.Count());
            PhotoCommand("合成星轨…").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            tool = await ToolAsync();
            var stackHost = tool.Host;
            session = stackHost.Controller;
            Assert.Equal(2, session.State.MultiFrameTool.Draft.Roles.Count(p => p.Value == WMFrameRole.Light));
            Click(ById<Button>(tool, "multi-preview"));
            await UntilAsync(() => session.State.Message == "多帧预览已更新");
            dialog = await ExportDialogAsync();
            Assert.Equal("导出星轨图片", dialog.Title);
            primary = ById<Button>(dialog, "export-primary-button");
            Assert.True(primary.IsEnabled);
            Assert.Equal("导出 1 张星轨成片", AutomationProperties.GetName(primary));
            Assert.False(ById<Border>(dialog, "export-unapplied-banner").IsVisible);
            Assert.False(ById<Button>(dialog, "export-apply-pending").IsVisible);
            Assert.Contains(ById<ScrollViewer>(dialog, "export-queue-list").GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == "64 × 48 · 星轨合成");
            Assert.Null(session.GetGalleryStarTrailMasterId());
            Click(ByName<Button>(dialog, "JPEG"));
            Click(primary);
            await UntilAsync(() => sink.Saved.Count == 4 && !dialog.View.IsBusy);
            var master = session.State.CurrentMedia!.Artifact;
            Assert.Equal(WMImageOperationKind.MultiFrameStack, master.SourceOperation);
            var masterDir = Path.GetDirectoryName(master.FilePath)!;
            var masterPath = master.HighPrecision!.FilePath;
            Assert.True(File.Exists(masterPath));
            Assert.Single(Directory.GetFiles(masterDir, "*.stack.json"));
            var registered = (await catalog.ReadAsync()).Single().Files;
            Assert.Equal(7, registered.Length);
            var exportedMaster = registered.Last();
            Assert.Equal(".jpg", Path.GetExtension(exportedMaster));
            Assert.True(File.Exists(exportedMaster));
            Click(ByName<Button>(dialog, "PNG 16"));
            sink.BeforeSave = _ => throw new IOException("测试写入失败");
            Click(primary);
            await UntilAsync(() => ById<Button>(dialog, "export-retry-button").IsVisible && !dialog.View.IsBusy);
            Assert.Equal(7, (await catalog.ReadAsync()).Single().Files.Length);
            sink.BeforeSave = null;
            Click(ById<Button>(dialog, "export-retry-button"));
            await UntilAsync(() => sink.Saved.Count == 5 && !dialog.View.IsBusy);
            var exportedPng = (await catalog.ReadAsync()).Single().Files.Last();
            Assert.Equal(".png", Path.GetExtension(exportedPng));
            Assert.Equal(16, File.ReadAllBytes(exportedPng)[24]); // IHDR bit depth
            Assert.Single(Directory.GetFiles(masterDir, "*.stack.json"));
            Assert.Equal(masterPath, session.State.CurrentMedia!.Artifact.HighPrecision!.FilePath);
            await CloseExportAsync(dialog);

            // A preview started after a successful master still has its own cancellation.
            var escaped = false;
            void CancelPreview(WMWorkspaceState s)
            {
                if (escaped || !s.MultiFrameTool.IsBusy || !s.CanCancel) return;
                escaped = true;
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            }
            session.Changed += CancelPreview;
            try { Click(ById<Button>(tool, "multi-preview")); }
            finally { session.Changed -= CancelPreview; }
            Assert.True(escaped);
            await UntilAsync(() => tool.CanOpenExport && !session.State.CanCancel);
            Assert.Equal(master.Id, session.State.CurrentMedia!.Artifact.Id);
            Assert.Equal(WMWorkspaceJobStatus.Completed, session.State.ActiveJob.Status);

            var dark = ByName<Button>(tool, session.State.Media.Last().DisplayName + " 暗场");
            Click(dark);
            await UntilAsync(() => session.State.MultiFrameTool.Draft.Roles.Values.Contains(WMFrameRole.Dark));
            Assert.Null(session.GetGalleryStarTrailMasterId());
            dialog = await ExportDialogAsync();
            Assert.False(ById<Button>(dialog, "export-primary-button").IsEnabled);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(),
                text => text.IsEffectivelyVisible && text.Text?.Contains("至少两张亮场帧") == true);
            await CloseExportAsync(dialog);
            Click(ByName<Button>(tool, session.State.Media.Last().DisplayName + " 亮场"));
            await UntilAsync(() => session.GetGalleryStarTrailMasterId() is not null);
            Assert.True(session.State.HasTransientEdits);
            dialog = await ExportDialogAsync();
            Assert.True(ById<Button>(dialog, "export-primary-button").IsEnabled);
            Assert.False(ById<Button>(dialog, "export-apply-pending").IsVisible);
            Click(ById<Button>(dialog, "export-primary-button"));
            await UntilAsync(() => sink.Saved.Count == 6 && !dialog.View.IsBusy);
            Assert.Equal(master.Id, session.State.CurrentMedia!.Artifact.Id);
            Assert.True(session.State.HasTransientEdits);
            await CloseExportAsync(dialog);
            Assert.Single(Directory.GetFiles(masterDir, "*.stack.json"));
            Click(ById<Button>(tool, "multi-advanced-toggle"));
            var repair = ByName<CheckBox>(tool, "坏点修复");
            var originalRepair = repair.IsChecked;
            repair.IsChecked = !originalRepair;
            await UntilAsync(() => session.GetGalleryStarTrailMasterId() is null);
            dialog = await ExportDialogAsync();
            Click(ByName<Button>(dialog, "导出 1 张星轨成片"));
            await UntilAsync(() => sink.Saved.Count == 7 && !dialog.View.IsBusy);
            await CloseExportAsync(dialog);
            var changedMaster = session.State.CurrentMedia!.Artifact;
            Assert.NotEqual(master.Id, changedMaster.Id);
            Assert.Equal(master.ParentArtifactIds, changedMaster.ParentArtifactIds);
            Assert.Equal(2, Directory.GetFiles(masterDir, "*.stack.json").Length);
            repair.IsChecked = originalRepair;
            await UntilAsync(() => session.GetGalleryStarTrailMasterId() is null);
            dialog = await ExportDialogAsync();
            Assert.Equal(master.Id, session.GetGalleryStarTrailExportMedia().Media!.Artifact.Id);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(),
                text => text.IsEffectivelyVisible && text.Text?.Contains("会复用这份 16-bit 结果") == true);
            Click(ByName<Button>(dialog, "导出 1 张星轨成片"));
            await UntilAsync(() => sink.Saved.Count == 8 && !dialog.View.IsBusy);
            Assert.Equal(master.Id, session.State.CurrentMedia!.Artifact.Id);
            Assert.Equal(masterPath, session.State.CurrentMedia.Artifact.HighPrecision!.FilePath);
            Assert.Equal(2, Directory.GetFiles(masterDir, "*.stack.json").Length);
            await CloseExportAsync(dialog);
            await BackAsync();
            Assert.Empty(Host(window).Controller.State.Media);

            ApplyFilter("");
            await UntilAsync(() => strip.VisibleRows.Any(row => row.Id == exportedMaster));
            var edit = strip.CreateMediaCommands!(exportedMaster).OfType<MenuItem>().Single(m => Equals(m.Header, "水印编辑"));
            edit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var watermark = Host(window).Controller;
            await UntilAsync(() => watermark.State.CurrentMedia?.OriginalReference == exportedMaster
                && !Field<bool>(window, "openingGalleryPhotos"));
            Assert.Equal(WMImageOperationKind.Source, Assert.Single(watermark.State.Media).Artifact.SourceOperation);
            dialog = await ExportDialogAsync();
            Assert.Equal("导出水印图片", dialog.Title);
            Click(ById<Button>(dialog, "export-primary-button"));
            await UntilAsync(() => sink.Saved.Count == 9 && !dialog.View.IsBusy);
            await CloseExportAsync(dialog);
            for (var i = 0; i < paths.Length; i++) Assert.Equal(originalBytes[i], File.ReadAllBytes(paths[i]));

            void ApplyFilter(string query)
            {
                Click(ById<Button>(window, "desktop-media-filter"));
                window.UpdateLayout();
                var popup = (global::Avalonia.Controls.Primitives.Popup)typeof(DesktopMediaStrip)
                    .GetField("filterPopup", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(strip)!;
                var panel = popup.Child!;
                ByName<TextBox>(panel, "关键词").Text = query;
                Click(panel.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "应用筛选")));
            }

            async Task<DesktopGalleryImageTool> ToolAsync()
            {
                await UntilAsync(() => window.GetVisualDescendants().OfType<DesktopGalleryImageTool>().Any(t => t.Ready));
                window.UpdateLayout();
                var editor = window.GetVisualDescendants().OfType<DesktopGalleryImageTool>().Single();
                Assert.Same(Field<Grid>(window, "workspaceInspector"), editor.Parent);
                Assert.Same(editor.Inputs, Field<Border>(window, "mediaPaneHost").Child);
                Assert.Contains(Field<DesktopPreviewControls>(window, "previewPane"), editor.PreviewSurface.GetVisualAncestors());
                Assert.Equal(2, editor.Inputs.VisibleRows.Count);
                Assert.True(ById<Button>(window, "desktop-return-to-gallery").IsEffectivelyVisible);
                Assert.True(ById<Button>(window, "desktop-titlebar-menu-file").IsEffectivelyVisible);
                Assert.True(editor.Inputs.Bounds.Right > 0 && editor.Bounds.Width >= 240);
                return editor;
            }
            async Task<DesktopExportDialog> ExportDialogAsync()
            {
                await UntilAsync(() => window.GetVisualDescendants().OfType<Button>().Any(b =>
                    b.IsEffectivelyVisible && b.IsEffectivelyEnabled && AutomationProperties.GetName(b) == "导出")
                    && Field<DesktopGalleryImageTool?>(window, "imageTool")?.CanOpenExport != false);
                Click(ByName<Button>(window, "导出"));
                await UntilAsync(() => window.OwnedWindows.OfType<DesktopExportDialog>().Any(d => d.IsVisible));
                var current = window.OwnedWindows.OfType<DesktopExportDialog>().Single();
                current.UpdateLayout();
                return current;
            }
            async Task CloseExportAsync(DesktopExportDialog opened)
            {
                Click(ById<Button>(opened, "desktop-window-close"));
                await UntilAsync(() => Field<DesktopExportDialog?>(window, "exportDialog") is null);
            }
            async Task BackAsync()
            {
                Click(ById<Button>(window, "desktop-return-to-gallery"));
                await UntilAsync(() => Field<DesktopGalleryImageTool?>(window, "imageTool") is null);
                window.UpdateLayout();
            }
        }
        finally { await CloseAndCleanupAsync(window, root); }
    }

    [AvaloniaFact]
    public async Task StarTrailExport_CancelingDestinationSkipsStack_AndCancelingStackDiscardsPartialFiles()
    {
        var root = Directory.CreateTempSubdirectory();
        var sink = new RecordingExportSink { OutputDirectory = Path.Combine(root.FullName, "out") };
        var stager = new PauseOnSecondFrame();
        await using var tool = new DesktopGalleryImageTool(false, null, sink, () => Task.FromResult<WMNativePhotoSelection?>(null),
            () => Task.CompletedTask, action => action(), imageStackEngine: new WMMultiFrameStackEngine(stager));
        var picker = new CanceledFolderPicker();
        try
        {
            var names = new[] { "first.png", "second.png" };
            foreach (var name in names) CreateSampleSource(root.FullName, name, SKColors.MidnightBlue);
            await tool.InitializeAsync(names.Select(name => Path.Combine(root.FullName, name)).ToArray());
            var session = tool.Host.Controller;
            var adapter = tool.CreateExportAdapter(picker, _ => null);
            await using var dialog = new DesktopExportDialog(adapter);
            dialog.Show();
            try
            {
                var draft = adapter.Snapshot.Draft;
                using var pickTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                foreach (var needsDirectory in new[] { draft with { Destination = WMExportDestinationKind.SystemPicker },
                             draft with { Format = WMExportFormat.Tiff16 } })
                {
                    await adapter.UpdateDraftAsync(needsDirectory);
                    Assert.Empty(await adapter.StartExportAsync(false, pickTimeout.Token));
                }
                Assert.False(pickTimeout.IsCancellationRequested);
                Assert.Equal(2, picker.Picks);
                Assert.Equal(0, stager.Frames);
                Assert.Null(session.GetGalleryStarTrailMasterId());

                await adapter.UpdateDraftAsync(draft);
                await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.StartExportAsync(true, pickTimeout.Token));
                Assert.Equal(0, stager.Frames);
                var primary = ById<Button>(dialog, "export-primary-button");
                Click(primary);
                var stackDirectory = await stager.SecondFrame.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var progress = ById<Border>(dialog, "export-progress-panel");
                await UntilAsync(() => progress.IsVisible && progress.GetVisualDescendants().OfType<TextBlock>()
                    .Any(t => t.Text?.Contains("2/2") == true));
                Assert.True(adapter.Snapshot.IsBusy && dialog.View.IsBusy && session.State.MultiFrameTool.IsBusy);
                Assert.True(primary.IsEnabled);
                Assert.Equal("取消导出", AutomationProperties.GetName(primary));
                Click(primary);
                await UntilAsync(() => !dialog.View.IsBusy && tool.CanOpenExport);
                Assert.False(adapter.Snapshot.IsBusy);
                Assert.False(progress.IsVisible);
                Assert.Equal(WMWorkspaceJobStatus.Canceled, session.State.ActiveJob.Status);
                Assert.Null(session.GetGalleryStarTrailMasterId());
                Assert.Empty(Directory.GetFileSystemEntries(stackDirectory));
                Assert.Empty(sink.Saved);
                Assert.False(Directory.Exists(sink.OutputDirectory));

                Assert.True(primary.IsEnabled);
                Click(primary);
                await UntilAsync(() => sink.Saved.Count == 1 && !dialog.View.IsBusy);
                Assert.Single(Directory.GetFiles(stackDirectory, "*.stack.json"));
            }
            finally
            {
                stager.Resume.TrySetResult();
                await UntilAsync(() => !dialog.View.IsBusy);
                dialog.Close();
            }
        }
        finally { root.Delete(true); }
    }

    private sealed class PauseOnSecondFrame : IWMSourceStager
    {
        public int Frames;
        public TaskCompletionSource<string> SecondFrame { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<WMStagedSource> StageAsync(string source, string sessionDirectory, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref Frames) == 2)
            {
                SecondFrame.SetResult(Directory.GetParent(sessionDirectory)!.Parent!.FullName);
                await Resume.Task.WaitAsync(cancellationToken);
            }
            return new WMStagedSource(source, source, false);
        }
    }

    private sealed class CanceledFolderPicker : IWMExternalActionService
    {
        public int Picks { get; private set; }
        public Task<string?> PickFolderAsync() { Picks++; return Task.FromResult<string?>(null); }
        public Task OpenUrlAsync(string url) => throw new NotSupportedException();
        public Task CopyTextAsync(string text) => throw new NotSupportedException();
    }

    [AvaloniaFact]
    public async Task ExportModal_AllowsApplyingPendingTemplateEditsInPlaceAndThenExporting()
    {
        var root = TempDir("pending-template");
        var sink = new RecordingExportSink();
        var window = new PhotoWorkspaceWindow(workingRoot: root, exportSink: sink) { Width = 1280, Height = 820 };
        try
        {
            window.Show();
            await UntilAsync(() => IsInitialized(window));
            var host = Host(window);
            var img = CreateSampleSource(root, "pending.png", SKColors.SteelBlue);
            await host.Controller.ImportMediaAsync([img]);
            await UntilAsync(() => host.Controller.State.Media.Count == 1 && host.Controller.State.PreviewUrl is not null);

            var template = new WMCanvas
            {
                ID = "PENDING-EXPORT-TEMPLATE",
                Name = "待应用水印",
                LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion,
                CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary }
            };
            WMPosterAssetSlots.EnsurePrimary(template);
            await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(template), WMApplyScope.Current);
            await UntilAsync(() => host.Controller.State.HasTransientEdits && Field<WMNativeAppliedTemplateSession>(window, "appliedSession").Editor is not null);

            Click(ByName<Button>(window, "导出"));
            await UntilAsync(() => window.OwnedWindows.OfType<DesktopExportDialog>().Any(d => d.IsVisible));

            var dialog = Assert.Single(window.OwnedWindows.OfType<DesktopExportDialog>());
            dialog.UpdateLayout();
            var banner = ById<Border>(dialog, "export-unapplied-banner");
            var applyBtn = ById<Button>(dialog, "export-apply-pending");
            var primaryBtn = ById<Button>(dialog, "export-primary-button");
            Assert.True(banner.IsVisible);
            Assert.True(applyBtn.IsVisible);
            Assert.False(primaryBtn.IsEnabled);

            Click(applyBtn);
            await UntilAsync(() => !host.Controller.State.HasTransientEdits && !banner.IsVisible && primaryBtn.IsEnabled);

            Click(primaryBtn);
            await UntilAsync(() => sink.Saved.Count == 1 && !dialog.View.IsBusy);
            Assert.Single(sink.Saved);

            Click(ById<Button>(dialog, "desktop-window-close"));
            await UntilAsync(() => !window.OwnedWindows.OfType<DesktopExportDialog>().Any());
        }
        finally
        {
            await CloseAndCleanupAsync(window, root);
        }
    }

    [AvaloniaFact]
    public async Task ExportModal_ShowsAlwaysVisibleFooterProgressByCompletedFileCountWithoutDuplicateCloseButton()
    {
        var root = TempDir("per-file-progress");
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saveCall = 0;
        var sink = new RecordingExportSink
        {
            BeforeSave = async token =>
            {
                var current = Interlocked.Increment(ref saveCall);
                if (current == 1)
                {
                    firstEntered.TrySetResult();
                    await releaseFirst.Task.WaitAsync(token);
                }
                else if (current == 2)
                {
                    secondEntered.TrySetResult();
                    await releaseSecond.Task.WaitAsync(token);
                }
            }
        };
        var window = new PhotoWorkspaceWindow(workingRoot: root, exportSink: sink) { Width = 1040, Height = 640 };
        try
        {
            window.Show();
            await UntilAsync(() => IsInitialized(window));
            var host = Host(window);
            CreateSampleSource(root, "photo-a.png", SKColors.CadetBlue);
            CreateSampleSource(root, "photo-b.png", SKColors.DarkOrange);
            await window.EditGalleryPhotosAsync([Path.Combine(root, "photo-a.png"), Path.Combine(root, "photo-b.png")]);
            await UntilAsync(() => host.Controller.State.Media.Count == 2 && host.Controller.State.PreviewUrl is not null);

            Click(ByName<Button>(window, "导出"));
            await UntilAsync(() => window.OwnedWindows.OfType<DesktopExportDialog>().Any(d => d.IsVisible));

            var dialog = Assert.Single(window.OwnedWindows.OfType<DesktopExportDialog>());
            dialog.UpdateLayout();
            var frame = Assert.Single(dialog.GetVisualDescendants().OfType<Border>(), border => border.Name == "WindowFrame");
            var progressPanel = ById<Border>(dialog, "export-progress-panel");
            var progressBar = Assert.Single(progressPanel.GetVisualDescendants().OfType<ProgressBar>());

            // Footer must not duplicate the titlebar close button
            Assert.DoesNotContain(dialog.GetVisualDescendants().OfType<Button>(),
                b => AutomationProperties.GetAutomationId(b) == "export-close-button");
            var close = ById<Button>(dialog, "desktop-window-close");
            Assert.True(close.IsEnabled);

            // Progress panel lives outside any ScrollViewer so it is never scrolled out of view
            Assert.DoesNotContain(progressPanel.GetVisualAncestors(), a => a is ScrollViewer);

            Click(ById<Button>(dialog, "export-primary-button"));

            // File 1 in progress: 0/2 exported -> 0%
            await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await UntilAsync(() => progressPanel.IsVisible && progressBar.Value == 0);
            Assert.False(close.IsEnabled);
            dialog.Close();
            Assert.True(dialog.IsVisible);
            dialog.UpdateLayout();
            var panelTopLeft = progressPanel.TranslatePoint(new Point(0, 0), frame);
            Assert.NotNull(panelTopLeft);
            Assert.True(panelTopLeft.Value.Y >= 0 && panelTopLeft.Value.Y + progressPanel.Bounds.Height <= frame.Bounds.Height + 1,
                $"Progress panel must remain visible within the dialog frame (y={panelTopLeft.Value.Y}, h={progressPanel.Bounds.Height}, frameH={frame.Bounds.Height}).");
            Assert.Contains(progressPanel.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "0%");
            Assert.Contains(progressPanel.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("0/2") == true);

            // Release File 1 -> File 2 in progress: 1/2 exported -> 50% (never prematurely clamped to 100%)
            releaseFirst.TrySetResult();
            await secondEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await UntilAsync(() => Math.Abs(progressBar.Value - 0.5) < 0.001);
            dialog.UpdateLayout();
            Assert.Equal(50, host.Controller.State.ActiveJob.Progress);
            Assert.Contains(progressPanel.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "50%");
            Assert.Contains(progressPanel.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("1/2") == true);
            Assert.Single(host.Controller.State.ExportTool.Results, r => r.Status == WMExportItemStatus.Succeeded);

            // Release File 2 -> 2/2 exported -> completes immediately
            releaseSecond.TrySetResult();
            await UntilAsync(() => sink.Saved.Count == 2 && !dialog.View.IsBusy && !progressPanel.IsVisible);
            Assert.Equal(100, host.Controller.State.ActiveJob.Progress);
            var openFolderBtn = ById<Button>(dialog, "export-open-folder-button");
            Assert.True(openFolderBtn.IsVisible);
            dialog.UpdateLayout();
            Assert.True(close.IsEnabled);
            Assert.True(openFolderBtn.Bounds.Width < 200, $"Open folder button should remain compact, got width={openFolderBtn.Bounds.Width}.");

            Click(ById<Button>(dialog, "desktop-window-close"));
            await UntilAsync(() => !window.OwnedWindows.OfType<DesktopExportDialog>().Any());
        }
        finally
        {
            releaseFirst.TrySetResult();
            releaseSecond.TrySetResult();
            await CloseAndCleanupAsync(window, root);
        }
    }

    [AvaloniaFact]
    public async Task FocusedAccountTextBox_DoesNotClipTopFocusBorder()
    {
        var underlying = new Border { Background = global::Avalonia.Media.Brushes.White };
        var root = new Grid { Children = { underlying } };
        var window = new Window { Width = 600, Height = 500, Content = root };
        using var form = new DesktopAccountForm(new DummyAccounts(), (_, _) => Task.FromResult(false), _ => Task.CompletedTask, NativeAccountMode.Login);
        await using var modal = new DesktopAccountDialog(window, underlying, form);
        root.Children.Add(modal);
        window.Show();
        try
        {
            window.UpdateLayout();
            var email = form.GetVisualDescendants().OfType<TextBox>().First();
            email.Text = "xlz";
            email.Focus();
            window.UpdateLayout();

            Assert.False(email.ClipToBounds);
            var validation = Assert.Single(email.GetVisualDescendants().OfType<DataValidationErrors>());
            Assert.False(validation.ClipToBounds);
            var border = email.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_BorderElement");
            Assert.Equal(new Thickness(1.5), border.BorderThickness);
        }
        finally { window.Close(); }
    }

    private sealed class DummyAccounts : IWMAccountService
    {
        public WMAccountState State { get; } = new(false, null, "", null, null, false, 0, null);
        public event Action? Changed { add { } remove { } }
        public Task RefreshAsync(CancellationToken token = default) => Task.CompletedTask;
        public Task SignOutAsync() => Task.CompletedTask;
        public Task<WMAccountResult> LoginAsync(WMLoginRequest request, CancellationToken token) => Task.FromResult(new WMAccountResult(false));
        public Task<WMAccountResult> RegisterAsync(WMRegisterRequest request, CancellationToken token) => Task.FromResult(new WMAccountResult(false));
        public Task<WMAccountResult> RecoverPasswordAsync(WMRecoverPasswordRequest request, CancellationToken token) => Task.FromResult(new WMAccountResult(false));
        public Task<WMAccountResult> ChangePasswordAsync(WMChangePasswordRequest request, CancellationToken token) => Task.FromResult(new WMAccountResult(false));
        public Task<WMAccountResult> DeleteAccountAsync(WMDeleteAccountRequest request, CancellationToken token) => Task.FromResult(new WMAccountResult(false));
        public Task<WMAccountResult> SendVerificationCodeAsync(string email, CancellationToken token) => Task.FromResult(new WMAccountResult(false));
    }

    private static string TempDir(string name) =>
        Path.Combine(Path.GetTempPath(), $"wm-standalone-export-{name}", Guid.NewGuid().ToString("N"));

    private static IWMPhotoImportSource CreateSampleSource(string root, string fileName, SKColor color)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, fileName);
        using var bitmap = new SKBitmap(64, 48);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        using var stream = File.Create(path);
        data.SaveTo(stream);
        return new WMPhotoImportSource(fileName, _ => Task.FromResult<Stream>(File.OpenRead(path)), "image/png");
    }

    private static T Field<T>(PhotoWorkspaceWindow window, string name) =>
        (T)typeof(PhotoWorkspaceWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static WMNativeWorkspaceHost Host(PhotoWorkspaceWindow window) => Field<WMNativeWorkspaceHost>(window, "host");
    private static bool IsInitialized(PhotoWorkspaceWindow window) => Field<bool>(window, "initialized");

    private static T ById<T>(Control root, string id) where T : Control =>
        Assert.Single(root.GetVisualDescendants().OfType<T>(), c => AutomationProperties.GetAutomationId(c) == id);

    private static T ByName<T>(Control root, string name) where T : Control =>
        Assert.Single(root.GetVisualDescendants().OfType<T>(), c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == name);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task UntilAsync(Func<bool> predicate, int timeoutSeconds = 15)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (!predicate() && DateTime.UtcNow < deadline)
            await Task.Delay(15);
        Assert.True(predicate());
    }

    private static async Task CloseAndCleanupAsync(PhotoWorkspaceWindow window, string root)
    {
        if (Field<DesktopExportDialog?>(window, "exportDialog") is { IsVisible: true } openDialog)
        {
            if (openDialog.View.IsBusy)
            {
                var tool = Field<DesktopGalleryImageTool?>(window, "imageTool");
                await (tool?.Host ?? Host(window)).Controller.CancelActiveJobAsync();
                await UntilAsync(() => !openDialog.View.IsBusy);
            }
            openDialog.Close();
            await UntilAsync(() => !openDialog.IsVisible);
        }
        window.Close();
        await UntilAsync(() => !window.IsVisible);
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private sealed class RecordingExportSink : IWMExportSink
    {
        public ConcurrentBag<(string Name, string SourcePath)> Saved { get; } = [];
        public Func<CancellationToken, Task>? BeforeSave { get; set; }
        public string? OutputDirectory { get; init; }

        public Task<string> SaveAsync(
            string renderedPath,
            string suggestedFileName,
            WMExportFormat format,
            WMExportDestinationKind destination,
            CancellationToken cancellationToken = default) =>
            SaveAsync(renderedPath, suggestedFileName, format, destination, null, cancellationToken);

        public async Task<string> SaveAsync(
            string renderedPath,
            string suggestedFileName,
            WMExportFormat format,
            WMExportDestinationKind destination,
            string? destinationDirectory,
            CancellationToken cancellationToken = default)
        {
            if (BeforeSave is not null)
                await BeforeSave(cancellationToken).ConfigureAwait(false);
            if (OutputDirectory is not null)
            {
                var path = await new WMLocalExportSink().SaveAsync(renderedPath, suggestedFileName, format,
                    WMExportDestinationKind.SystemPicker, OutputDirectory, cancellationToken);
                Saved.Add((suggestedFileName, renderedPath));
                return path;
            }
            Saved.Add((suggestedFileName, renderedPath));
            var dir = destinationDirectory ?? Path.GetDirectoryName(renderedPath)!;
            return Path.Combine(dir, suggestedFileName);
        }
    }
}
