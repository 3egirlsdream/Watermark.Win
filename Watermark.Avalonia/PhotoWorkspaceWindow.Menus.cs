using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Platforms.MacOS;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private static readonly FontFamily WindowsTitleBarMenuFont = new("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");

    private readonly List<(Button Trigger, ContextMenu Menu)> titleBarMenus = [];
    private readonly List<Control> titleBarMenuButtons = [];
    private Grid? titleBarMenuRoot;
    private StackPanel? titleBarMenusPanel;
    private StackPanel? titleBarBackStrip;
    private Button? titleBarBackButton;
    private Button? collageExitButton;
    private TextBlock? collageExitLabel;
    private Button? sidebarToggleButton;
    private Border? sidebarTogglePaneFill;
    private Border? sidebarTogglePaneDivider;
    private TextBlock? titleBarPageTitle;
    private Button? primaryMenuFocusTarget;
    private ContextMenu? openTitleBarMenu;
    private Button? openTitleBarMenuButton;
    private MenuItem? toggleMediaPaneMenuItem;
    private MenuItem? returnToMainMenuItem;
    private MenuItem fileExportCommand = null!;
    private readonly Func<string, CancellationToken, Task<Bitmap?>>? commonImageLoader;
    private readonly HashSet<DesktopCommonImageDialog> commonImageDialogs = [];
    private DesktopCommonImageDialog? commonImageDialog;
    private DesktopAboutDialog? aboutDialog;

    internal void OpenPreferencesFromMenu() => RunFromMenu(ShowPreferencesAsync);
    internal void ShowAboutFromMenu()
    {
        if (closed || closing) return;
        RestoreAndActivateFromMenu();
        if (aboutDialog is { IsOpen: true } existing) { existing.KeepFocus(); return; }
        if (IsCaptionBlocked) return;
        _ = RunAsync(ShowAboutAsync);
    }

    internal void RestoreAndActivateFromMenu()
    {
        if (closed || closing) return;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    internal MacMainMenuActions CreateMacMenuActions(Action bringAllToFront) => new(
        CreateGallery: () => RunFromMenu(CreateGalleryAsync),
        ManageGalleries: () => RunFromMenu(() => ManageGalleriesAsync()),
        ImportPhotos: () => RunFromMenu(ImportAsync),
        ExportPhotos: () => RunFromMenu(() => OpenExportDialogAsync(), allowTool: true),
        CloseWindow: () => RunSyncFromMenu(Close),
        NewTemplate: () => RunFromMenu(StartNewTemplateFlowAsync),
        NewCollageTemplate: () => RunFromMenu(() => OpenCollageDesignerAsync(null, use: false)),
        ImportTemplate: () => RunFromMenu(ImportTemplateAsync),
        ShowMyTemplates: () => RunFromMenu(() => { ShowLibrary(true); return Task.CompletedTask; }),
        ShowTemplateMarket: () => RunFromMenu(ShowMarketAsync),
        ShowFavoriteTemplates: () => RunFromMenu(ShowMarketFavoritesAsync),
        ShowResourceLibrary: () => RunFromMenu(ShowResourcesAsync),
        ShowPhotoMetadata: () => RunFromMenu(() => galleryMode
            ? currentPath is { } path ? ShowFileMetadataAsync(path) : Task.CompletedTask
            : ShowPhotoMetadataAsync()),
        SelectAllMedia: () => RunFromMenu(() => SetAllMediaSelectionAsync(true)),
        ClearMediaSelection: () => RunFromMenu(() => SetAllMediaSelectionAsync(false)),
        ToggleMediaPane: () => RunSyncFromMenu(ToggleMediaPane),
        ResetWorkspaceLayout: () => RunSyncFromMenu(ResetWorkspaceLayout),
        ReturnToMainWorkspace: () => RunFromMenu(async () =>
        {
            if (photoViewerOverlay.IsVisible) photoViewerOverlay.Close();
            else if (imageTool is not null) await LeaveImageToolAsync();
            else if (libraryPage.IsVisible) ShowLibrary(false);
        }, allowTool: true),
        ToggleFullScreen: () => RunSyncFromMenu(ToggleFullScreen),
        MinimizeWindow: () =>
        {
            if (!closed && !closing && CanMinimize)
                WindowState = WindowState.Minimized;
        },
        ZoomWindow: () => RunSyncFromMenu(ToggleMaximize),
        ShowMainWindow: RestoreAndActivateFromMenu,
        BringAllToFront: () =>
        {
            RestoreAndActivateFromMenu();
            bringAllToFront();
        },
        ShowDiagnostics: () => RunFromMenu(ShowDiagnosticsAsync),
        OpenWebsite: () => RunFromMenu(application.External.OpenWebsiteAsync),
        OpenFeedback: () => RunFromMenu(() => application.External.OpenUrlAsync("https://github.com/3egirlsdream/Watermark.Win/issues")),
        ShowAndroidApp: () => RunFromMenu(ShowAndroidQrAsync),
        CopyCommunityGroup: () => RunFromMenu(async () =>
        {
            if (Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync("836325187");
                ShowToast("已复制交流群号：836325187");
            }
        }),
        ExportEnabled: fileExportCommand.GetObservable(IsEnabledProperty));

    private void RunFromMenu(Func<Task> action, bool allowTool = false)
    {
        if (closed || closing || IsCaptionBlocked || imageTool is not null && !allowTool) return;
        RestoreAndActivateFromMenu();
        _ = RunAsync(action);
    }

    private void RunSyncFromMenu(Action action)
    {
        if (closed || closing || IsCaptionBlocked) return;
        RestoreAndActivateFromMenu();
        action();
    }

    private MenuItem MoreCommand(string label, string icon, Func<Task>? command = null, KeyGesture? gesture = null)
    {
        var symbol = new PhosphorIcon(icon) { Width = 15, Height = 15 };
        TextElement.SetForeground(symbol, StudioTheme.InkSecondary);
        return MoreCommand(label, symbol, command, gesture);
    }

    private MenuItem MoreCommand(string label, Control symbol, Func<Task>? command, KeyGesture? gesture = null)
    {
        var item = new MenuItem
        {
            Header = label,
            Icon = symbol,
            InputGesture = gesture
        };
        AutomationProperties.SetName(item, label);
        if (command is not null) item.Click += async (_, _) => await RunAsync(command);
        return item;
    }

    private Control CreateTitleBarMenuBar(Control trailingActions)
    {
        titleBarMenus.Clear();
        titleBarMenuButtons.Clear();

        var menusPanel = titleBarMenusPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center
        };

        sidebarToggleButton = CreateSidebarToggleButton();
        var collageExitIcon = new PhosphorIcon("arrow-left") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(collageExitIcon, StudioTheme.InkPrimary);
        collageExitLabel = new TextBlock { Text = "退出编辑", FontSize = 12, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
        collageExitButton = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Children = { collageExitIcon, collageExitLabel } },
            Classes = { "titlebar-back-button" },
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false
        };
        AutomationProperties.SetAutomationId(collageExitButton, "desktop-collage-exit");
        AutomationProperties.SetName(collageExitButton, "退出编辑");
        ToolTip.SetTip(collageExitButton, "退出拼图");
        collageExitButton.Click += async (_, _) => await RunAsync(ExitDirectTemplateAsync);
        var refresh = GalleryIconButton("arrows-clockwise", "刷新", "desktop-gallery-refresh", RefreshGalleryBrowserAsync, 28);
        refresh[!IsVisibleProperty] = galleryToolbar[!IsVisibleProperty];
        refresh[!IsEnabledProperty] = galleryToolbar[!IsEnabledProperty];
        menusPanel.Children.Add(collageExitButton);
        menusPanel.Children.Add(refresh);
        menusPanel.Children.Add(sidebarToggleButton);
        menusPanel.Children.Add(new Border
        {
            Width = 1,
            Height = 14,
            Margin = new Thickness(6, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = StudioTheme.Border,
            IsHitTestVisible = false
        });

        // 1. 文件 (File)
        var fileMenu = CreateDropdownMenu("desktop-menu-file");
        Control[] galleryCommands = [
            MoreCommand("新建图库", "plus", CreateGalleryAsync),
            MoreCommand("管理图库", "folders", () => ManageGalleriesAsync()),
            new Separator()
        ];
        foreach (var item in galleryCommands)
        {
            item[!IsVisibleProperty] = galleryToolbar[!IsVisibleProperty];
            item[!IsEnabledProperty] = galleryToolbar[!IsEnabledProperty];
            fileMenu.Items.Add(item);
        }
        fileMenu.Items.Add(fileImportCommand = MoreCommand("导入图片…", "image-square", ImportAsync, new KeyGesture(Key.O, KeyModifiers.Meta)));
        fileMenu.Items.Add(fileExportCommand = MoreCommand("导出…", "export", () => OpenExportDialogAsync(), new KeyGesture(Key.E, KeyModifiers.Meta)));
        fileMenu.Items.Add(new Separator());
        fileMenu.Items.Add(MoreCommand("关闭窗口", "x", () => { Close(); return Task.CompletedTask; }, new KeyGesture(Key.W, KeyModifiers.Meta)));
        var fileButton = AddTitleBarMenu(menusPanel, "文件", "desktop-titlebar-menu-file", fileMenu);
        primaryMenuFocusTarget = fileButton;

        // 2. 模板 (Templates)
        var templateMenu = CreateDropdownMenu("desktop-menu-templates");
        templateMenu.Items.Add(MoreCommand("新建水印模板", ICONS.Pencil, StartNewTemplateFlowAsync));
        templateMenu.Items.Add(MoreCommand("新建拼图模板", "squares-four", () => OpenCollageDesignerAsync(null, use: false)));
        templateMenu.Items.Add(MoreCommand("导入模板…", "file-arrow-down", ImportTemplateAsync));
        templateMenu.Items.Add(new Separator());
        templateMenu.Items.Add(MoreCommand("我的模板", ICONS.Star, () => { ShowLibrary(true); return Task.CompletedTask; }));
        templateMenu.Items.Add(MoreCommand("模板市场", ICONS.Market, ShowMarketAsync));
        templateMenu.Items.Add(MoreCommand("模板收藏", "heart", ShowMarketFavoritesAsync));
        templateMenu.Items.Add(MoreCommand("图标库", ICONS.ImageStore, ShowResourcesAsync));
        AddTitleBarMenu(menusPanel, "模板", "desktop-titlebar-menu-templates", templateMenu);

        // 3. 图片 (Image / Media)
        var mediaMenu = CreateDropdownMenu("desktop-menu-media");
        mediaMenu.Items.Add(compare);
        mediaMenu.Items.Add(MoreCommand("查看 EXIF 信息", "info", () => galleryMode ?
            currentPath is { } path ? ShowFileMetadataAsync(path) : Task.CompletedTask : ShowPhotoMetadataAsync()));
        mediaMenu.Items.Add(new Separator());
        mediaMenu.Items.Add(MoreCommand("全选素材", "check-square", () => SetAllMediaSelectionAsync(true)));
        mediaMenu.Items.Add(MoreCommand("取消勾选", "x", () => SetAllMediaSelectionAsync(false)));
        mediaMenu.Items.Add(removeMedia);
        AddTitleBarMenu(menusPanel, "图片", "desktop-titlebar-menu-media", mediaMenu);

        // 4. 视图 (View / Layout)
        var viewMenu = CreateDropdownMenu("desktop-menu-view");
        toggleMediaPaneMenuItem = MoreCommand("收起素材库", "layout", () =>
        {
            ToggleMediaPane();
            return Task.CompletedTask;
        }, new KeyGesture(Key.OemBackslash, KeyModifiers.Meta));
        UpdateSidebarToggleVisual();
        viewMenu.Items.Add(toggleMediaPaneMenuItem);
        viewMenu.Items.Add(MoreCommand("重置面板宽度", "columns", () =>
        {
            ResetWorkspaceLayout();
            return Task.CompletedTask;
        }));
        viewMenu.Items.Add(new Separator());
        returnToMainMenuItem = MoreCommand("返回主界面", "arrow-left", async () =>
        {
            if (photoViewerOverlay.IsVisible) photoViewerOverlay.Close();
            else if (imageTool is not null) await LeaveImageToolAsync();
            else ShowLibrary(false);
        });
        viewMenu.Items.Add(returnToMainMenuItem);
        viewMenu.Opening += (_, _) =>
        {
            if (returnToMainMenuItem is not null)
                returnToMainMenuItem.IsEnabled = photoViewerOverlay.IsVisible || libraryPage.IsVisible || imageTool is not null;
        };
        AddTitleBarMenu(menusPanel, "视图", "desktop-titlebar-menu-view", viewMenu);

        // 5. 管理 (Account & Preferences)
        var manageMenu = CreateDropdownMenu("desktop-menu-manage");
        manageMenu.Items.Add(MoreCommand("会员与权益", "crown", OpenMembershipAsync));
        manageMenu.Items.Add(MoreCommand("注册账号", ICONS.AccountAdd, () => OpenAccountAsync(NativeAccountMode.Register)));
        manageMenu.Items.Add(MoreCommand("注销账号", ICONS.Logout, () => OpenAccountAsync(NativeAccountMode.Delete)));
        manageMenu.Items.Add(new Separator());
        manageMenu.Items.Add(MoreCommand("偏好设置…", ICONS.Setting, ShowPreferencesAsync, new KeyGesture(Key.OemComma, KeyModifiers.Meta)));
        manageMenu.Items.Add(adminMenu);
        manageMenu.Items.Add(MoreCommand("诊断与日志", "pulse", ShowDiagnosticsAsync));
        AddTitleBarMenu(menusPanel, "管理", "desktop-titlebar-menu-manage", manageMenu);

        // 6. 帮助 (Help)
        var helpMenu = CreateDropdownMenu("desktop-menu-help");
        helpMenu.Items.Add(MoreCommand("官方网站", ICONS.Web, application.External.OpenWebsiteAsync));
        helpMenu.Items.Add(MoreCommand("提交反馈", ICONS.Feedback, () => application.External.OpenUrlAsync("https://github.com/3egirlsdream/Watermark.Win/issues")));
        helpMenu.Items.Add(MoreCommand("安卓版", ICONS.Android, ShowAndroidQrAsync));
        helpMenu.Items.Add(new Separator());
        helpMenu.Items.Add(MoreCommand("交流群：836325187", ICONS.QQ, async () =>
        {
            if (Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync("836325187");
                ShowToast("已复制交流群号：836325187");
            }
        }));
        AddTitleBarMenu(menusPanel, "帮助", "desktop-titlebar-menu-help", helpMenu);

        // Unified back navigation strip placed immediately to the right of window traffic lights in full-screen modes.
        var backIcon = new PhosphorIcon("arrow-left") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(backIcon, StudioTheme.InkPrimary);
        var backLabel = new TextBlock { Text = "返回", FontSize = 12, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
        var backBtn = titleBarBackButton = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Children = { backIcon, backLabel } },
            Classes = { "titlebar-back-button" },
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(backBtn, "返回主界面");
        AutomationProperties.SetAutomationId(backBtn, "desktop-titlebar-back");
        ToolTip.SetTip(backBtn, "返回主界面");
        backBtn.Click += (_, _) => HandleTitleBarBack();

        var backDivider = new Border
        {
            Width = 1,
            Height = 14,
            Background = StudioTheme.DialogDivider,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };

        var pageTitle = titleBarPageTitle = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkPrimary,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false
        };
        AutomationProperties.SetAutomationId(pageTitle, "desktop-titlebar-page-title");

        var backStrip = titleBarBackStrip = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
            Children = { backBtn, backDivider, pageTitle }
        };
        AutomationProperties.SetAutomationId(backStrip, "desktop-titlebar-back-strip");

        var leadingHost = new Grid
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { menusPanel, backStrip }
        };

        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        Grid.SetColumn(leadingHost, 0);
        Grid.SetColumn(trailingActions, 2);
        root.Children.Add(leadingHost);
        root.Children.Add(trailingActions);
        AutomationProperties.SetAutomationId(root, "desktop-workspace-toolbar");
        titleBarMenuRoot = root;
        return root;
    }

    private void HandleTitleBarBack()
    {
        if (closed || closing) return;
        if (photoViewerOverlay.IsVisible)
        {
            photoViewerOverlay.Close();
            return;
        }
        if (libraryPage.IsVisible) ShowLibrary(false);
    }

    private void UpdateTitleBarNavigation()
    {
        var viewingPhoto = photoViewerOverlay.IsVisible;
        var fullScreenMode = libraryPage.IsVisible || viewingPhoto;
        var editingCollage = IsEditingCollage;
        if (titleBarMenusPanel is not null) titleBarMenusPanel.IsVisible = !fullScreenMode;
        if (titleBarBackStrip is not null) titleBarBackStrip.IsVisible = fullScreenMode;
        if (titleBarPageTitle is not null) titleBarPageTitle.Text = viewingPhoto ? "图片预览" : libraryPage.CurrentTitle;
        if (titleBarBackButton is not null)
        {
            AutomationProperties.SetName(titleBarBackButton, viewingPhoto ? "退出看图" : "返回主界面");
            ToolTip.SetTip(titleBarBackButton, viewingPhoto ? "返回 (Esc)" : "返回主界面");
        }
        if (collageExitButton is not null && collageExitLabel is not null)
        {
            collageExitButton.IsVisible = editingCollage && !fullScreenMode;
            var exitText = previewCollage ? "退出预览" : "退出编辑";
            collageExitLabel.Text = exitText;
            AutomationProperties.SetName(collageExitButton, editingCollage ? exitText : "退出拼图");
            ToolTip.SetTip(collageExitButton, exitText);
        }
        if (imageTool is not null)
        {
            accountButton.IsEnabled = false;
            updateAvailableFrame.IsEnabled = false;
            foreach (var (button, _) in titleBarMenus)
                button.IsEnabled = button == primaryMenuFocusTarget || AutomationProperties.GetAutomationId(button) == "desktop-titlebar-menu-view";
        }
        galleryReturn.IsVisible = !editingCollage && (!galleryMode || imageTool is not null) && !fullScreenMode;
        exportFrame.IsVisible = editingCollage && !fullScreenMode || galleryReturn.IsVisible || !fullScreenMode && activeTab is not null && galleryMode && galleryLutExportAvailable;
        if (imageTool is { } tool) exportFrame.IsEnabled = tool.CanOpenExport;
        else if (galleryMode) exportFrame.IsEnabled = galleryLutExportAvailable;
        fileExportCommand.IsEnabled = imageTool?.CanOpenExport ?? true;
        if (fullScreenMode)
            cancel.IsVisible = false;
        else
            cancel.IsVisible = cancel.IsEnabled;
    }

    private Button CreateSidebarToggleButton()
    {
        var ink = StudioTheme.Brush("#3F444E");
        sidebarTogglePaneFill = new Border
        {
            Width = 5,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            Background = ink,
            CornerRadius = new CornerRadius(1.2, 0, 0, 1.2),
            IsHitTestVisible = false
        };
        sidebarTogglePaneDivider = new Border
        {
            Width = 1.25,
            Margin = new Thickness(4.5, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            Background = ink,
            IsHitTestVisible = false
        };
        var iconFrame = new Border
        {
            Width = 16,
            Height = 13,
            CornerRadius = new CornerRadius(2.5),
            BorderBrush = ink,
            BorderThickness = new Thickness(1.35),
            Background = Brushes.Transparent,
            ClipToBounds = true,
            IsHitTestVisible = false,
            Child = new Grid { Children = { sidebarTogglePaneFill, sidebarTogglePaneDivider } }
        };

        var button = new Button
        {
            Content = iconFrame,
            Width = 28,
            Height = 28,
            MinWidth = 28,
            MinHeight = 28,
            Padding = default,
            Classes = { "title-nav-button" }
        };
        AutomationProperties.SetAutomationId(button, "desktop-media-sidebar-toggle");
        button.Click += (_, _) => ToggleMediaPane();
        return button;
    }

    private void UpdateSidebarToggleVisual()
    {
        if (sidebarTogglePaneFill is not null)
            sidebarTogglePaneFill.IsVisible = mediaPaneVisible;
        if (sidebarTogglePaneDivider is not null)
            sidebarTogglePaneDivider.IsVisible = !mediaPaneVisible;
        var label = mediaPaneVisible ? "收起素材库" : "展开素材库";
        if (toggleMediaPaneMenuItem is not null)
        {
            var menuLabel = galleryMode && imageTool is null ? "进入水印工作台" : label;
            toggleMediaPaneMenuItem.Header = menuLabel;
            AutomationProperties.SetName(toggleMediaPaneMenuItem, menuLabel);
        }
        if (sidebarToggleButton is not null)
        {
            sidebarToggleButton.IsVisible = (!galleryMode || imageTool is not null) && !IsEditingCollage;
            AutomationProperties.SetName(sidebarToggleButton, label);
            ToolTip.SetTip(sidebarToggleButton, label);
        }
    }

    private ContextMenu CreateDropdownMenu(string automationId)
    {
        var menu = new ContextMenu
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            HorizontalOffset = -12,
            VerticalOffset = -8
        };
        AutomationProperties.SetAutomationId(menu, automationId);
        return menu;
    }

    private Button AddTitleBarMenu(StackPanel parent, string label, string automationId, ContextMenu menu)
    {
        var button = new Button
        {
            Content = label,
            Classes = { "title-menu-button" },
            ContextMenu = menu
        };
        if (OperatingSystem.IsWindows())
        {
            // Use a Windows CJK face consistently when a menu highlight reshapes its label.
            button.FontFamily = WindowsTitleBarMenuFont;
            button.FontWeight = FontWeight.Normal;
        }
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetAutomationId(button, automationId);

        menu.Opened += (_, _) =>
        {
            openTitleBarMenu = menu;
            openTitleBarMenuButton = button;
            button.Classes.Set("menu-open", true);
        };
        menu.Closed += (_, _) =>
        {
            button.Classes.Set("menu-open", false);
            if (ReferenceEquals(openTitleBarMenu, menu))
            {
                openTitleBarMenu = null;
                openTitleBarMenuButton = null;
            }
        };

        button.Click += (_, _) =>
        {
            if (ReferenceEquals(openTitleBarMenu, menu))
            {
                menu.Close();
                return;
            }
            CloseTitleBarMenus();
            accountButton.Close();
            menu.Open(button);
        };

        button.PointerEntered += (_, _) =>
        {
            if (openTitleBarMenu is not null && !ReferenceEquals(openTitleBarMenu, menu) && button.IsEffectivelyEnabled)
            {
                openTitleBarMenu.Close();
                menu.Open(button);
            }
        };

        titleBarMenus.Add((button, menu));
        titleBarMenuButtons.Add(button);
        parent.Children.Add(button);
        return button;
    }

    private void CloseTitleBarMenus()
    {
        foreach (var (_, menu) in titleBarMenus)
            if (menu.IsOpen) menu.Close();
        openTitleBarMenu = null;
        openTitleBarMenuButton = null;
    }

    private void FocusDefaultTitleBarAction()
    {
        if (primaryMenuFocusTarget is { IsEffectivelyEnabled: true, IsEffectivelyVisible: true })
            primaryMenuFocusTarget.Focus();
    }

    private async Task ShowAndroidQrAsync()
    {
        if (commonImageDialog is { IsOpen: true } existing) { existing.KeepFocus(); return; }
        CloseTitleBarMenus();
        FocusDefaultTitleBarAction();
        previewPane.EndComparison();
        var modalHost = ModalOverlayHost;
        var dialog = new DesktopCommonImageDialog(this, applicationContent, "安卓版", "https://cdn.thankful.top/andorid.png", commonImageLoader);
        commonImageDialog = dialog;
        commonImageDialogs.Add(dialog);
        modalHost.Children.Add(dialog);
        try { await dialog.Result; }
        finally
        {
            modalHost.Children.Remove(dialog);
            try { await dialog.DisposeAsync(); }
            finally
            {
                commonImageDialogs.Remove(dialog);
                if (ReferenceEquals(commonImageDialog, dialog)) commonImageDialog = null;
            }
        }
    }

    private async Task ShowAboutAsync()
    {
        if (aboutDialog is { IsOpen: true } existing) { existing.KeepFocus(); return; }
        CloseTitleBarMenus();
        FocusDefaultTitleBarAction();
        previewPane.EndComparison();
        var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        var modalHost = ModalOverlayHost;
        var dialog = new DesktopAboutDialog(this, applicationContent, version);
        aboutDialog = dialog;
        modalHost.Children.Add(dialog);
        try { await dialog.Result; }
        finally
        {
            modalHost.Children.Remove(dialog);
            try { await dialog.DisposeAsync(); }
            finally
            {
                if (ReferenceEquals(aboutDialog, dialog)) aboutDialog = null;
            }
        }
    }
}
