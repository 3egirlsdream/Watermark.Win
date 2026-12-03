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
            Assert.Contains("新建模板", templateHeaders);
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
    public async Task ExportModal_AdaptsToStarTrailAndColorGradeScenarios()
    {
        var root = TempDir("multi-scenario");
        var sink = new RecordingExportSink();
        var window = new PhotoWorkspaceWindow(workingRoot: root, exportSink: sink) { Width = 1280, Height = 820 };
        try
        {
            window.Show();
            await UntilAsync(() => IsInitialized(window));
            var host = Host(window);
            var external = Field<NativeApplicationServices>(window, "application").External;
            var img = CreateSampleSource(root, "stack-master.png", SKColors.MidnightBlue);
            await host.Controller.ImportMediaAsync([img]);
            await UntilAsync(() => host.Controller.State.Media.Count == 1);

            // 1. StarTrail scenario
            var starAdapter = new StarTrailDesktopExportAdapter(host, external, host.Controller.State.Media[0].Id, stackTitle: "星轨");
            var openStar = window.OpenExportDialogAsync(starAdapter);
            await UntilAsync(() => window.OwnedWindows.OfType<DesktopExportDialog>().Any(d => d.IsVisible));
            var starDialog = Assert.Single(window.OwnedWindows.OfType<DesktopExportDialog>());
            starDialog.UpdateLayout();
            Assert.Equal("导出星轨图片", starDialog.Title);
            Assert.NotNull(ById<ScrollViewer>(starDialog, "export-queue-list"));
            Assert.True(ById<Border>(starDialog, "export-hint-banner").IsVisible);
            var starPrimary = ById<Button>(starDialog, "export-primary-button");
            Assert.Equal("导出星轨图片", AutomationProperties.GetName(starPrimary));
            Click(starPrimary);
            await UntilAsync(() => sink.Saved.Count == 1 && !starDialog.View.IsBusy);
            Click(ById<Button>(starDialog, "desktop-window-close"));
            await openStar.WaitAsync(TimeSpan.FromSeconds(10));

            // 2. ColorGrade scenario
            var gradeAdapter = new ColorGradeDesktopExportAdapter(host, external);
            var openGrade = window.OpenExportDialogAsync(gradeAdapter);
            await UntilAsync(() => window.OwnedWindows.OfType<DesktopExportDialog>().Any(d => d.IsVisible));
            var gradeDialog = Assert.Single(window.OwnedWindows.OfType<DesktopExportDialog>());
            gradeDialog.UpdateLayout();
            Assert.Equal("导出调色图片", gradeDialog.Title);
            Assert.NotNull(ById<ScrollViewer>(gradeDialog, "export-queue-list"));
            var gradePrimary = ById<Button>(gradeDialog, "export-primary-button");
            Assert.Equal("导出 1 张调色图片", AutomationProperties.GetName(gradePrimary));
            Click(gradePrimary);
            await UntilAsync(() => sink.Saved.Count == 2 && !gradeDialog.View.IsBusy);
            gradeDialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await openGrade.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            await CloseAndCleanupAsync(window, root);
        }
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
            openDialog.Close();
            await Task.Delay(50);
        }
        window.Close();
        await UntilAsync(() => !window.IsVisible);
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private sealed class RecordingExportSink : IWMExportSink
    {
        public ConcurrentBag<(string Name, string SourcePath)> Saved { get; } = [];
        public Func<CancellationToken, Task>? BeforeSave { get; set; }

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
            Saved.Add((suggestedFileName, renderedPath));
            var dir = destinationDirectory ?? Path.GetDirectoryName(renderedPath)!;
            return Path.Combine(dir, suggestedFileName);
        }
    }
}
