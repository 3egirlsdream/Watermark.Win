using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Platforms.MacOS;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class FKFinderMacMigrationTests
{
    [AvaloniaFact]
    public async Task TitleBarHostsCategorizedMenusAndDraggableSplitters()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-fkfinder-migration", Guid.NewGuid().ToString("N"));
        var window = new PhotoWorkspaceWindow(workingRoot: root);
        try
        {
            window.Width = 1280;
            window.Height = 820;
            window.Show();
            window.UpdateLayout();
            await Task.Delay(30);
            window.UpdateLayout();

            // 1. TitleBar hosts the menu bar directly inside DesktopWindowTitleBar
            var titleBar = Assert.Single(window.GetVisualDescendants().OfType<Control>(),
                c => AutomationProperties.GetAutomationId(c) == "desktop-window-title-bar");
            var menuRoot = Assert.Single(titleBar.GetVisualDescendants().OfType<Control>(),
                c => AutomationProperties.GetAutomationId(c) == "desktop-workspace-toolbar");
            Assert.NotNull(window.TitleBarContent);
            if (OperatingSystem.IsWindows())
            {
                Assert.True(window.ExtendClientAreaToDecorationsHint);
                Assert.Equal(WindowDecorations.BorderOnly, window.WindowDecorations);
            }

            var expectedMenus = new[]
            {
                ("desktop-titlebar-menu-file", "文件"),
                ("desktop-titlebar-menu-templates", "模板"),
                ("desktop-titlebar-menu-media", "图片"),
                ("desktop-titlebar-menu-view", "视图"),
                ("desktop-titlebar-menu-manage", "管理"),
                ("desktop-titlebar-menu-help", "帮助")
            };

            foreach (var (id, label) in expectedMenus)
            {
                var btn = Assert.Single(menuRoot.GetVisualDescendants().OfType<Button>(),
                    b => AutomationProperties.GetAutomationId(b) == id);
                Assert.Equal(label, AutomationProperties.GetName(btn));
                Assert.NotNull(btn.ContextMenu);
                Assert.NotEmpty(btn.ContextMenu!.Items);
                if (OperatingSystem.IsWindows())
                    Assert.Equal(FontWeight.Normal, btn.FontWeight);
            }

            // The leading title-bar action follows the current workspace.
            var sidebarToggle = Assert.Single(menuRoot.GetVisualDescendants().OfType<Button>(),
                b => AutomationProperties.GetAutomationId(b) == "desktop-media-sidebar-toggle");
            var mediaStrip = Assert.Single(window.GetVisualDescendants().OfType<DesktopMediaStrip>());
            Assert.True(mediaStrip.IsVisible);
            var refresh = Assert.Single(menuRoot.GetVisualDescendants().OfType<Button>(),
                b => AutomationProperties.GetAutomationId(b) == "desktop-gallery-refresh");
            var navBack = Assert.Single(menuRoot.GetVisualDescendants().OfType<Button>(),
                b => AutomationProperties.GetAutomationId(b) == "desktop-titlebar-nav-back");
            // On the gallery home overview, both refresh and back navigation stay hidden.
            Assert.False(refresh.IsEffectivelyVisible);
            Assert.False(navBack.IsEffectivelyVisible);
            Assert.False(sidebarToggle.IsEffectivelyVisible);
            Assert.InRange(mediaStrip.Bounds.Width, window.ClientSize.Width - 3, window.ClientSize.Width);

            // The center brand label is centered across the entire window width (accounting for asymmetric caption insets).
            var centerBrand = Assert.Single(menuRoot.GetVisualDescendants().OfType<TextBlock>(),
                t => AutomationProperties.GetAutomationId(t) == "desktop-titlebar-center-brand");
            Assert.True(centerBrand.IsEffectivelyVisible);
            var brandOrigin = centerBrand.TranslatePoint(default, window)!.Value;
            var brandCenterX = brandOrigin.X + centerBrand.Bounds.Width * 0.5;
            Assert.InRange(Math.Abs(brandCenterX - window.ClientSize.Width * 0.5), 0, 1.0);

            // Opening a gallery tab reveals both the unified titlebar back button and refresh action.
            var openDefaultGallery = window.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "打开图库 我的图库");
            openDefaultGallery.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(50);
            window.UpdateLayout();
            Assert.True(refresh.IsEffectivelyVisible);
            Assert.True(navBack.IsEffectivelyVisible);
            Assert.Equal("返回图库首页", AutomationProperties.GetName(navBack));
            Assert.False(sidebarToggle.IsEffectivelyVisible);

            // Clicking the unified titlebar back button returns to the gallery home overview.
            navBack.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.False(refresh.IsEffectivelyVisible);
            Assert.False(navBack.IsEffectivelyVisible);

            var view = menuRoot.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "视图");
            view.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            var enterWorkspace = view.ContextMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "进入水印工作台"));
            enterWorkspace.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            window.UpdateLayout();
            Assert.False(refresh.IsEffectivelyVisible);
            Assert.True(navBack.IsEffectivelyVisible);
            Assert.Equal("返回图库", AutomationProperties.GetName(navBack));
            Assert.True(sidebarToggle.IsEffectivelyVisible);
            Assert.Equal("收起素材库", AutomationProperties.GetName(sidebarToggle));
            sidebarToggle.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.False(mediaStrip.IsVisible);
            Assert.Equal("展开素材库", AutomationProperties.GetName(sidebarToggle));
            sidebarToggle.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.True(mediaStrip.IsVisible);
            Assert.Equal("收起素材库", AutomationProperties.GetName(sidebarToggle));

            // 2. The right splitter is hidden until a right pane opens.
            var mediaSplitter = Assert.Single(window.GetVisualDescendants().OfType<GridSplitter>(),
                s => AutomationProperties.GetAutomationId(s) == "workspace-media-splitter");
            var inspectorSplitter = Assert.Single(window.GetVisualDescendants().OfType<GridSplitter>(),
                s => AutomationProperties.GetAutomationId(s) == "workspace-inspector-splitter");
            Assert.True(mediaSplitter.IsVisible);
            Assert.False(inspectorSplitter.IsVisible);
            Assert.Contains("fk-splitter", mediaSplitter.Classes);
            Assert.Contains("fk-splitter", inspectorSplitter.Classes);

            // 3. Auxiliary shell also has a draggable sidebar splitter
            var auxShell = Assert.Single(window.GetVisualDescendants().OfType<DesktopAuxiliaryShell>());
            var auxSplitter = Assert.Single(auxShell.GetVisualDescendants().OfType<GridSplitter>(),
                s => AutomationProperties.GetAutomationId(s) == "auxiliary-sidebar-splitter");
            Assert.Contains("fk-splitter", auxSplitter.Classes);
        }
        finally
        {
            window.Close();
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (window.IsVisible && DateTime.UtcNow < deadline) await Task.Delay(10);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    public async Task MediaStripSwitchesBetweenGridAndListViewAndAdaptsToResizedWidth()
    {
        using var pixels = CreateSampleBitmap();
        var media = Enumerable.Range(0, 6).Select(i => new WMWorkspaceMedia
        {
            Id = $"item-{i}",
            DisplayName = $"DSC_000{i}.JPG",
            OriginalReference = $"DSC_000{i}.JPG",
            Artifact = new WMImageArtifact { Id = $"art-{i}", FilePath = $"DSC_000{i}.JPG" },
            IsSelected = i % 2 == 0
        }).ToArray();

        var strip = new DesktopMediaStrip();
        strip.Present(media, "item-0", _ => pixels, id => id == "item-0");

        var window = new Window { Width = 220, Height = 460, Content = strip };
        window.Show();
        try
        {
            async Task ResizeTo(double width)
            {
                window.Width = width;
                window.UpdateLayout();
                await Task.Delay(20);
                window.UpdateLayout();
            }

            await ResizeTo(220);
            Assert.False(strip.IsListView);

            // Switch to FKFinder detail list view and verify row height remains constant across width drags
            const double expectedTileSize = 90;
            const double expectedListRowHeight = 36;
            strip.IsListView = true;
            await ResizeTo(220);
            Assert.True(strip.IsListView);
            var listTilesNarrow = strip.GetVisualDescendants().OfType<Control>()
                .Where(c => AutomationProperties.GetAutomationId(c) == "desktop-media-open").ToArray();
            Assert.NotEmpty(listTilesNarrow);
            Assert.All(listTilesNarrow, t => Assert.Equal(expectedListRowHeight, t.Bounds.Height, 1));
            await ResizeTo(360);
            var listTilesWide = strip.GetVisualDescendants().OfType<Control>()
                .Where(c => AutomationProperties.GetAutomationId(c) == "desktop-media-open").ToArray();
            Assert.All(listTilesWide, t => Assert.Equal(expectedListRowHeight, t.Bounds.Height, 1));

            // Switch back to Grid view and verify thumbnail tiles keep exact constant size across width drags
            strip.IsListView = false;
            await ResizeTo(220);
            var gridTilesNarrow = strip.GetVisualDescendants().OfType<Control>()
                .Where(c => AutomationProperties.GetAutomationId(c) == "desktop-media-open")
                .Select(c => new Rect(c.TranslatePoint(default, strip)!.Value, c.Bounds.Size))
                .ToArray();
            Assert.True(gridTilesNarrow.Length >= 2);
            Assert.All(gridTilesNarrow, r =>
            {
                Assert.Equal(expectedTileSize, r.Width, 1);
                Assert.Equal(expectedTileSize, r.Height, 1);
            });

            // Drag panel wider (still 2 columns at 260px): tile X positions & sizes do not budge at all
            await ResizeTo(260);
            var gridTilesMid = strip.GetVisualDescendants().OfType<Control>()
                .Where(c => AutomationProperties.GetAutomationId(c) == "desktop-media-open")
                .Select(c => new Rect(c.TranslatePoint(default, strip)!.Value, c.Bounds.Size))
                .ToArray();
            Assert.Equal(gridTilesNarrow[0].X, gridTilesMid[0].X, 0.5);
            Assert.Equal(gridTilesNarrow[1].X, gridTilesMid[1].X, 0.5);
            Assert.Equal(expectedTileSize, gridTilesMid[0].Width, 1);

            // Drag panel wider to 340px: 3 tiles fit side-by-side while retaining exact same tile size
            await ResizeTo(340);
            var tiles = strip.GetVisualDescendants().OfType<Control>()
                .Where(c => AutomationProperties.GetAutomationId(c) == "desktop-media-open")
                .Select(c => new Rect(c.TranslatePoint(default, strip)!.Value, c.Bounds.Size))
                .ToArray();
            Assert.True(tiles.Length >= 3);
            Assert.Equal(tiles[0].Y, tiles[1].Y, 1);
            Assert.Equal(tiles[0].Y, tiles[2].Y, 1);
            Assert.All(tiles, r =>
            {
                Assert.Equal(expectedTileSize, r.Width, 1);
                Assert.Equal(expectedTileSize, r.Height, 1);
            });
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void FKFinderDialogToastAndSelectRenderWithMigratedThemeTokens()
    {
        var backdrop = new Grid();
        var toast = new NativeToast();
        var select = new NativeSelect { ItemsSource = new[] { "选中图片", "当前图片" }, SelectedIndex = 0 };
        var host = new Grid { Children = { backdrop, select, toast } };
        var window = new Window { Width = 640, Height = 480, Content = host };
        window.Show();
        try
        {
            var dialog = new DesktopCommonImageDialog(window, backdrop, "安卓版", "https://example.invalid/qr.png",
                (_, _) => Task.FromResult<Bitmap?>(null));
            host.Children.Add(dialog);
            toast.Show("已应用 FKFinder 样式");
            window.UpdateLayout();

            Assert.True(toast.IsVisible);
            Assert.Equal(StudioTheme.RadiusXl, toast.CornerRadius);
            Assert.True(dialog.IsOpen);
            var frame = Assert.Single(dialog.GetVisualDescendants().OfType<Border>(),
                b => AutomationProperties.GetAutomationId(b) == "desktop-common-image-frame");
            Assert.Equal(StudioTheme.RadiusXl, frame.CornerRadius);

            dialog.RequestClose();
            host.Children.Remove(dialog);
        }
        finally
        {
            toast.Dispose();
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ModalOverlayCoversEntireWindowIncludingTitleBarWithoutCoveringTrafficLights()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-fkfinder-scrim", Guid.NewGuid().ToString("N"));
        var window = new PhotoWorkspaceWindow(workingRoot: root);
        try
        {
            window.Width = 1280;
            window.Height = 820;
            window.Show();
            window.UpdateLayout();
            await Task.Delay(30);
            window.UpdateLayout();

            var overlayHost = Assert.Single(window.GetVisualDescendants().OfType<Grid>(),
                g => g.Name == "PART_WindowOverlayHost");
            Assert.Equal(0, Grid.GetRow(overlayHost));
            Assert.Equal(2, Grid.GetRowSpan(overlayHost));

            var windowControls = Assert.Single(window.GetVisualDescendants().OfType<Control>(),
                c => AutomationProperties.GetAutomationId(c) == "desktop-window-controls");
            var parentGrid = Assert.IsType<Grid>(overlayHost.Parent);
            Assert.Same(parentGrid, windowControls.Parent);
            // Window traffic lights must sit ABOVE the full-window modal overlay host.
            Assert.True(parentGrid.Children.IndexOf(windowControls) > parentGrid.Children.IndexOf(overlayHost));

            using var form = new DesktopAccountForm(new MockAccountService(), (_, _) => Task.FromResult(false), _ => Task.CompletedTask, NativeAccountMode.Register);
            var appContent = (Control)window.Content!;
            await using var dialog = new DesktopAccountDialog(window, appContent, form);
            overlayHost.Children.Add(dialog);
            window.UpdateLayout();

            try
            {
                Assert.Contains(":modal-blocked", window.Classes);
                Assert.Contains("fk-modal-scrim", dialog.Classes);
                var lightScrim = Assert.IsAssignableFrom<ISolidColorBrush>(dialog.Background);
                Assert.Equal(Colors.Black, lightScrim.Color);
                Assert.Equal(0.32, lightScrim.Opacity, 2);

                window.RequestedThemeVariant = ThemeVariant.Dark;
                window.UpdateLayout();
                var darkScrim = Assert.IsAssignableFrom<ISolidColorBrush>(dialog.Background);
                Assert.Equal(Colors.Black, darkScrim.Color);
                Assert.Equal(0.46, darkScrim.Opacity, 2);

                window.RequestedThemeVariant = ThemeVariant.Light;
                window.UpdateLayout();

                var dialogBounds = new Rect(dialog.TranslatePoint(default, window)!.Value, dialog.Bounds.Size);
                Assert.Equal(0, dialogBounds.Y, 1);
                Assert.Equal(window.ClientSize.Height, dialogBounds.Height, 1);
                Assert.Equal(window.ClientSize.Width, dialogBounds.Width, 1);

                var cardFrame = Assert.Single(dialog.GetVisualDescendants().OfType<Border>(),
                    b => AutomationProperties.GetAutomationId(b) == "desktop-account-dialog-frame");
                Assert.Contains("fk-dialog-card", cardFrame.Classes);

                // Traffic light controls stay visible and enabled (not covered or disabled by scrim).
                Assert.True(windowControls.IsEffectivelyVisible);
                Assert.True(windowControls.IsEffectivelyEnabled);
                var closeLight = Assert.Single(windowControls.GetVisualDescendants().OfType<Button>(),
                    b => AutomationProperties.GetAutomationId(b) == "desktop-window-close");
                Assert.True(closeLight.IsEffectivelyEnabled);
            }
            finally
            {
                overlayHost.Children.Remove(dialog);
            }
            Assert.DoesNotContain(":modal-blocked", window.Classes);
        }
        finally
        {
            window.Close();
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (window.IsVisible && DateTime.UtcNow < deadline) await Task.Delay(10);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    public async Task SystemPagesDisplayFullScreenWithUnifiedTitleBarBackButton()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-fkfinder-fullscreen", Guid.NewGuid().ToString("N"));
        var window = new PhotoWorkspaceWindow(workingRoot: root);
        try
        {
            window.Width = 1280;
            window.Height = 820;
            window.Show();
            window.UpdateLayout();
            await Task.Delay(30);
            window.UpdateLayout();

            var mediaPane = Assert.Single(window.GetVisualDescendants().OfType<DesktopMediaStrip>());
            var auxShell = Assert.Single(window.GetVisualDescendants().OfType<DesktopAuxiliaryShell>());
            var backButton = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
                b => AutomationProperties.GetAutomationId(b) == "desktop-titlebar-back");
            var backStrip = Assert.Single(window.GetVisualDescendants().OfType<Control>(),
                c => AutomationProperties.GetAutomationId(c) == "desktop-titlebar-back-strip");
            var pageTitle = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
                t => AutomationProperties.GetAutomationId(t) == "desktop-titlebar-page-title");
            var fileMenu = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
                b => AutomationProperties.GetAutomationId(b) == "desktop-titlebar-menu-file");

            // Normal workspace mode: menus visible, back strip hidden, media pane visible
            Assert.True(fileMenu.IsEffectivelyVisible);
            Assert.False(backStrip.IsVisible);
            Assert.True(mediaPane.IsVisible);
            Assert.False(auxShell.IsVisible);

            // Navigate to Settings via menu entry
            var manageMenu = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
                b => AutomationProperties.GetAutomationId(b) == "desktop-titlebar-menu-manage");
            var settingsItem = Assert.Single(manageMenu.ContextMenu!.Items.OfType<MenuItem>(),
                m => AutomationProperties.GetName(m) == "偏好设置…");
            settingsItem.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            await Task.Delay(60);
            window.UpdateLayout();

            Assert.True(auxShell.IsVisible);
            Assert.False(mediaPane.IsVisible);
            Assert.Equal(window.ClientSize.Width, auxShell.Bounds.Width, 1);

            // Embedded duplicate auxiliary toolbar is hidden; unified back button sits in titlebar
            var embeddedToolbar = Assert.Single(auxShell.GetVisualDescendants().OfType<Control>(),
                c => AutomationProperties.GetAutomationId(c) == "auxiliary-toolbar");
            Assert.False(embeddedToolbar.IsVisible);
            Assert.True(backStrip.IsVisible);
            Assert.True(backButton.IsEffectivelyVisible);
            Assert.False(fileMenu.IsEffectivelyVisible);
            Assert.Equal("设置", pageTitle.Text);

            // Click unified titlebar back button -> returns to workspace cleanly
            backButton.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();

            Assert.False(auxShell.IsVisible);
            Assert.True(mediaPane.IsVisible);
            Assert.False(backStrip.IsVisible);
            Assert.True(fileMenu.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (window.IsVisible && DateTime.UtcNow < deadline) await Task.Delay(10);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    public void DialogsFollowFKFinderStyleAndOmitRedundantButtons()
    {
        // 1. Account dialog omits "返回登录" footer on ChangePassword & Delete modes
        using var changeForm = new DesktopAccountForm(new MockAccountService(), (_, _) => Task.FromResult(false), _ => Task.CompletedTask, NativeAccountMode.ChangePassword);
        using var deleteForm = new DesktopAccountForm(new MockAccountService(), (_, _) => Task.FromResult(false), _ => Task.CompletedTask, NativeAccountMode.Delete);
        using var registerForm = new DesktopAccountForm(new MockAccountService(), (_, _) => Task.FromResult(false), _ => Task.CompletedTask, NativeAccountMode.Register);
        var host = new Window { Width = 500, Height = 700, Content = new StackPanel { Children = { changeForm, deleteForm, registerForm } } };
        host.Show();
        try
        {
            host.UpdateLayout();
            Assert.DoesNotContain(changeForm.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "返回登录");
            Assert.DoesNotContain(deleteForm.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "返回登录");
            Assert.DoesNotContain(registerForm.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "返回登录");
            Assert.Contains(registerForm.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "已有账号？去登录");

            // 2. Layer delete dialog uses FKFinder secondary cancel + danger delete
            var layerDelete = new DesktopLayerDeleteForm("主容器", 3, fromInspector: true);
            Assert.Contains("secondary", layerDelete.Commands[0].Classes);
            Assert.Contains("danger", layerDelete.Commands[1].Classes);

            // 3. Designer exit dialog uses FKFinder primary/secondary/ghost buttons
            var exitForm = new DesktopDesignerExitForm(() => Task.FromResult(true));
            Assert.Contains("primary", exitForm.Commands[0].Classes);
            Assert.Contains("secondary", exitForm.Commands[1].Classes);
            Assert.Contains("ghost", exitForm.Commands[2].Classes);
        }
        finally { host.Close(); }
    }

    [AvaloniaFact]
    public async Task ModalDialogsUseMacExplorer44pxTitleBarAndStandaloneWindowsUseDesktopDialogWindow()
    {
        var backdrop = new Grid();
        var host = new Grid { Children = { backdrop } };
        var window = new Window { Width = 900, Height = 680, Content = host };
        window.Show();
        try
        {
            using var form = new DesktopAccountForm(new MockAccountService(), (_, _) => Task.FromResult(false), _ => Task.CompletedTask, NativeAccountMode.Login);
            await using var dialog = new DesktopAccountDialog(window, backdrop, form);
            host.Children.Add(dialog);
            window.UpdateLayout();

            // 1. In-window modal renders MacExplorer's 44px FKDialogTitleBar with centered title & close control
            var titleBar = Assert.Single(dialog.GetVisualDescendants().OfType<FKDialogTitleBar>());
            Assert.Equal(44, titleBar.Bounds.Height);
            Assert.Equal("登录", titleBar.Title);
            Assert.True(titleBar.CloseButton.IsEffectivelyEnabled);

            // Dynamic mode switch updates the MacExplorer titlebar title cleanly
            form.SetMode(NativeAccountMode.Register);
            window.UpdateLayout();
            Assert.Equal("注册账号", titleBar.Title);

            // Clicking the blank scrim outside the dialog card must NOT dismiss the dialog
            var outside = new Point(12, 12);
            window.MouseDown(outside, MouseButton.Left);
            window.MouseUp(outside, MouseButton.Left);
            window.UpdateLayout();
            Assert.True(dialog.IsOpen);

            // Clicking the MacExplorer titlebar close button dismisses the dialog
            titleBar.CloseButton.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.False(await dialog.Result.WaitAsync(TimeSpan.FromSeconds(3)));
            host.Children.Remove(dialog);

            // 2. Standalone dialog windows inherit DesktopDialogWindow (MacExplorer DialogWindow adaptation)
            Assert.True(typeof(AccountWindow).IsSubclassOf(typeof(DesktopDialogWindow)));
            Assert.True(typeof(MembershipWindow).IsSubclassOf(typeof(DesktopDialogWindow)));
            Assert.True(typeof(NewTemplateWindow).IsSubclassOf(typeof(DesktopDialogWindow)));
            Assert.True(typeof(PosterPhotoAssignmentWindow).IsSubclassOf(typeof(DesktopDialogWindow)));
            Assert.True(typeof(TemplateUploadWindow).IsSubclassOf(typeof(DesktopDialogWindow)));
            Assert.True(typeof(NativeImageWindow).IsSubclassOf(typeof(DesktopDialogWindow)));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DesktopApplicationDefinesDisplayNameAndResolvesMacIconUnderCurrentAssemblyName()
    {
        var app = new App();
        app.Initialize();

        Assert.Equal("Litograph", app.Name);
        var assemblyName = typeof(App).Assembly.GetName().Name;
        if (OperatingSystem.IsMacOS())
            Assert.Equal("Litograph", assemblyName);
        else if (OperatingSystem.IsWindows())
            Assert.Equal("Watermark.Win", assemblyName);

        using var icon = AssetLoader.Open(new Uri($"avares://{assemblyName}/Assets/app-macos.icns"));
        Assert.True(icon.Length > 0);
    }

    [AvaloniaFact]
    public async Task MacNativeApplicationAndMainMenuProvideAppStoreCompliantItemsWithoutFrameworkDefaults()
    {
        var invoked = new List<string>();
        var appMenu = ApplicationMenu.Create(new MacApplicationMenuActions(
            ShowAbout: () => invoked.Add("about"),
            OpenPreferences: () => invoked.Add("preferences"),
            HideApplication: () => invoked.Add("hide"),
            HideOtherApplications: () => invoked.Add("hide-others"),
            ShowAllApplications: () => invoked.Add("show-all"),
            QuitApplication: () => invoked.Add("quit")));

        static string[] Headers(NativeMenu menu) => menu.Items
            .OfType<NativeMenuItem>()
            .Where(i => i is not NativeMenuItemSeparator)
            .Select(i => i.Header ?? "")
            .ToArray();

        var appHeaders = Headers(appMenu);
        Assert.Equal(["关于 Litograph", "偏好设置…", "隐藏 Litograph", "隐藏其他", "全部显示", "退出 Litograph"], appHeaders);
        Assert.DoesNotContain(appHeaders, h => h.Contains("Avalonia", StringComparison.OrdinalIgnoreCase));

        // Ensure App registers its macOS application menu before Avalonia exports it post-Initialize().
        if (OperatingSystem.IsMacOS())
        {
            var app = new App();
            app.EnsureMacApplicationMenu();
            var initializedAppMenu = Assert.IsType<NativeMenu>(NativeMenu.GetMenu(app));
            Assert.Equal(appHeaders, Headers(initializedAppMenu));
        }

        static MacMainMenuActions EmptyMainActions() => new(
            () => { }, () => { }, () => { }, () => { }, () => { },
            () => { }, () => { }, () => { }, () => { }, () => { }, () => { },
            () => { }, () => { }, () => { },
            () => { }, () => { }, () => { }, () => { },
            () => { }, () => { }, () => { }, () => { },
            () => { }, () => { }, () => { }, () => { }, () => { });

        var storeMenu = ApplicationMenu.CreateMainMenu(EmptyMainActions(), isStoreBuild: true);
        var topHeaders = Headers(storeMenu);
        Assert.Equal(["文件", "模板", "图片", "视图", "窗口", "帮助"], topHeaders);
        var storeHelp = Headers(storeMenu.Items.OfType<NativeMenuItem>().Single(i => i.Header == "帮助").Menu!);
        Assert.Equal(["官方网站", "提交反馈", "诊断与日志"], storeHelp);
        Assert.DoesNotContain("安卓版", storeHelp);

        var windowMenu = Headers(storeMenu.Items.OfType<NativeMenuItem>().Single(i => i.Header == "窗口").Menu!);
        Assert.Equal(["最小化", "缩放", "显示主窗口", "前置全部窗口"], windowMenu);

        var directMenu = ApplicationMenu.CreateMainMenu(EmptyMainActions(), isStoreBuild: false);
        var directHelp = Headers(directMenu.Items.OfType<NativeMenuItem>().Single(i => i.Header == "帮助").Menu!);
        Assert.Contains("安卓版", directHelp);

        var backdrop = new Grid();
        var host = new Grid { Children = { backdrop } };
        var window = new Window { Width = 640, Height = 480, Content = host };
        window.Show();
        try
        {
            await using var about = new DesktopAboutDialog(window, backdrop, "2.0.1");
            host.Children.Add(about);
            window.UpdateLayout();

            var version = Assert.Single(about.GetVisualDescendants().OfType<TextBlock>(),
                t => AutomationProperties.GetAutomationId(t) == "desktop-about-version");
            Assert.Equal("版本 2.0.1", version.Text);
            var close = Assert.Single(about.GetVisualDescendants().OfType<Button>(),
                b => AutomationProperties.GetAutomationId(b) == "desktop-about-close");
            close.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.True(await about.Result.WaitAsync(TimeSpan.FromSeconds(3)));
            host.Children.Remove(about);
        }
        finally { window.Close(); }
    }

    private sealed class MockAccountService : IWMAccountService
    {
        public WMAccountState State { get; } = new(false, null, "轻影用户", null, null, false, 0, null);
        public event Action? Changed { add { } remove { } }
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<WMAccountResult> LoginAsync(WMLoginRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new WMAccountResult(true));
        public Task<WMAccountResult> RegisterAsync(WMRegisterRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new WMAccountResult(true));
        public Task<WMAccountResult> SendVerificationCodeAsync(string email, CancellationToken cancellationToken = default) => Task.FromResult(new WMAccountResult(true));
        public Task<WMAccountResult> RecoverPasswordAsync(WMRecoverPasswordRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new WMAccountResult(true));
        public Task<WMAccountResult> ChangePasswordAsync(WMChangePasswordRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new WMAccountResult(true));
        public Task<WMAccountResult> DeleteAccountAsync(WMDeleteAccountRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new WMAccountResult(true));
        public Task SignOutAsync() => Task.CompletedTask;
    }

    private static Bitmap CreateSampleBitmap()
    {
        using var bitmap = new SKBitmap(120, 90);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = new MemoryStream(encoded.ToArray());
        return new Bitmap(stream);
    }
}
