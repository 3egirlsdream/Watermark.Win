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
    private Panel? titleBarMenuRoot;
    private StackPanel? titleBarMenusPanel;
    private StackPanel? titleBarBackStrip;
    private Button? titleBarBackButton;
    private Button? titleBarNavBackButton;
    private Button? galleryRefreshButton;
    private Button? sidebarToggleButton;
    private Border? sidebarTogglePaneFill;
    private Border? sidebarTogglePaneDivider;
    private Border? titleBarLeadingSeparator;
    private TextBlock? titleBarCenterBrand;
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
            else if (activeSubAlbum is not null) ExitSubAlbum();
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

        titleBarNavBackButton = CreateTitleBarBackButton("desktop-titlebar-nav-back", "");
        titleBarNavBackButton.IsVisible = false;
        titleBarNavBackButton.Click += async (_, _) => await RunAsync(HandleTitleBarNavBackAsync);
        galleryToolbar.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsEnabledProperty)
                UpdateTitleBarNavBack();
        };

        var refresh = galleryRefreshButton = new Button
        {
            Content = new PhosphorIcon("arrows-clockwise") { Width = 16, Height = 16 },
            Classes = { "title-nav-button" }
        };
        AutomationProperties.SetName(refresh, "刷新");
        AutomationProperties.SetAutomationId(refresh, "desktop-gallery-refresh");
        ToolTip.SetTip(refresh, "刷新");
        refresh.Click += async (_, _) => await RunAsync(RefreshGalleryBrowserAsync);
        refresh[!IsVisibleProperty] = galleryToolbar[!IsVisibleProperty];
        refresh[!IsEnabledProperty] = galleryToolbar[!IsEnabledProperty];

        sidebarToggleButton = CreateSidebarToggleButton();
        menusPanel.Children.Add(titleBarNavBackButton);
        menusPanel.Children.Add(refresh);
        menusPanel.Children.Add(sidebarToggleButton);
        titleBarLeadingSeparator = new Border
        {
            Width = 1,
            Height = 13,
            Margin = new Thickness(5, 0, 3, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = StudioTheme.Brush("#140F172A"),
            IsHitTestVisible = false
        };
        menusPanel.Children.Add(titleBarLeadingSeparator);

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
        var backBtn = titleBarBackButton = CreateTitleBarBackButton("desktop-titlebar-back", "返回主界面");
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

        titleBarCenterBrand = new TextBlock
        {
            Text = "LITOGRAPH · 轻影",
            FontFamily = StudioTheme.MonoFont,
            FontSize = 11,
            FontWeight = FontWeight.Medium,
            LetterSpacing = 1.6,
            Foreground = StudioTheme.Brush("#8C475569"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            IsVisible = false
        };
        AutomationProperties.SetAutomationId(titleBarCenterBrand, "desktop-titlebar-center-brand");

        var root = new CenteredTitleBarPanel(leadingHost, titleBarCenterBrand, trailingActions)
        {
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        AutomationProperties.SetAutomationId(root, "desktop-workspace-toolbar");
        titleBarMenuRoot = root;
        return root;
    }

    private sealed class CenteredTitleBarPanel : Panel
    {
        private readonly Control leading;
        private readonly Control center;
        private readonly Control trailing;

        public CenteredTitleBarPanel(Control leading, Control center, Control trailing)
        {
            this.leading = leading;
            this.center = center;
            this.trailing = trailing;
            Children.Add(leading);
            Children.Add(center);
            Children.Add(trailing);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            leading.Measure(availableSize);
            trailing.Measure(availableSize);
            center.Measure(availableSize);
            var height = Math.Max(Math.Max(leading.DesiredSize.Height, trailing.DesiredSize.Height), center.DesiredSize.Height);
            var width = double.IsFinite(availableSize.Width)
                ? availableSize.Width
                : leading.DesiredSize.Width + center.DesiredSize.Width + trailing.DesiredSize.Width;
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var leadingWidth = Math.Min(leading.DesiredSize.Width, finalSize.Width);
            var trailingWidth = Math.Min(trailing.DesiredSize.Width, Math.Max(0, finalSize.Width - leadingWidth));
            leading.Arrange(new Rect(0, 0, leadingWidth, finalSize.Height));
            trailing.Arrange(new Rect(finalSize.Width - trailingWidth, 0, trailingWidth, finalSize.Height));

            if (!center.IsVisible)
            {
                center.Arrange(default);
                return finalSize;
            }

            var centerWidth = center.DesiredSize.Width;
            const double gap = 12;
            var minX = leadingWidth + gap;
            var maxX = finalSize.Width - trailingWidth - gap - centerWidth;
            if (maxX < minX)
            {
                center.Arrange(default);
                return finalSize;
            }

            var insets = DesktopWindowTitleBar.ContentInsets;
            var windowCenterX = (finalSize.Width + insets.Left + insets.Right) * 0.5 - insets.Left;
            var x = Math.Clamp(windowCenterX - centerWidth * 0.5, minX, maxX);
            center.Arrange(new Rect(x, 0, centerWidth, finalSize.Height));
            return finalSize;
        }
    }

    private static Button CreateTitleBarBackButton(string automationId, string accessibleName)
    {
        var icon = new PhosphorIcon("arrow-left") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(icon, StudioTheme.InkPrimary);
        var label = new TextBlock { Text = "返回", FontSize = 12, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
        var button = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { icon, label }
            },
            Classes = { "titlebar-back-button" },
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, accessibleName);
        ToolTip.SetTip(button, string.IsNullOrEmpty(accessibleName) ? null : accessibleName);
        return button;
    }

    private enum TitleBarNavBackMode
    {
        None,
        GalleryHome,
        ExitSubAlbum,
        ReturnToGallery,
        ExitCollage,
        ExitTemplate
    }

    private TitleBarNavBackMode CurrentTitleBarNavBackMode()
    {
        if (libraryPage?.IsVisible == true || photoViewerOverlay.IsVisible)
            return TitleBarNavBackMode.None;
        if (IsEditingCollage)
            return TitleBarNavBackMode.ExitCollage;
        if (IsEditingLibraryTemplate)
            return TitleBarNavBackMode.ExitTemplate;
        if (!galleryMode || imageTool is not null)
            return TitleBarNavBackMode.ReturnToGallery;
        if (activeSubAlbum is not null)
            return TitleBarNavBackMode.ExitSubAlbum;
        if (galleryToolbar.IsVisible && activeTab is not null)
            return TitleBarNavBackMode.GalleryHome;
        return TitleBarNavBackMode.None;
    }

    private async Task HandleTitleBarNavBackAsync()
    {
        if (closed || closing) return;
        switch (CurrentTitleBarNavBackMode())
        {
            case TitleBarNavBackMode.ExitCollage:
            case TitleBarNavBackMode.ExitTemplate:
                await ExitDirectTemplateAsync();
                break;
            case TitleBarNavBackMode.ReturnToGallery:
                await ReturnToGalleryAsync();
                break;
            case TitleBarNavBackMode.ExitSubAlbum:
                ExitSubAlbum();
                break;
            case TitleBarNavBackMode.GalleryHome:
                SetGalleryOptions(galleries, null);
                break;
        }
    }

    private void UpdateTitleBarNavBack()
    {
        if (titleBarNavBackButton is null) return;
        var mode = CurrentTitleBarNavBackMode();
        var label = mode switch
        {
            TitleBarNavBackMode.ExitCollage => previewCollage ? "退出预览" : "退出编辑",
            TitleBarNavBackMode.ExitTemplate => "退出模板编辑",
            TitleBarNavBackMode.ReturnToGallery => "返回图库",
            TitleBarNavBackMode.ExitSubAlbum => "返回上一级",
            TitleBarNavBackMode.GalleryHome => "返回图库首页",
            _ => ""
        };
        titleBarNavBackButton.IsVisible = mode != TitleBarNavBackMode.None;
        titleBarNavBackButton.IsEnabled = mode != TitleBarNavBackMode.GalleryHome || galleryToolbar.IsEnabled;
        AutomationProperties.SetName(titleBarNavBackButton, label);
        ToolTip.SetTip(titleBarNavBackButton, string.IsNullOrEmpty(label) ? null : label);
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
        UpdateTitleBarNavBack();
        if (imageTool is not null)
        {
            accountButton.IsEnabled = false;
            updateAvailableFrame.IsEnabled = false;
            foreach (var (button, _) in titleBarMenus)
                button.IsEnabled = button == primaryMenuFocusTarget || AutomationProperties.GetAutomationId(button) == "desktop-titlebar-menu-view";
        }
        var inWorkspaceOrTool = !galleryMode || imageTool is not null;
        exportFrame.IsVisible = !fullScreenMode && (editingCollage || inWorkspaceOrTool || activeTab is not null && galleryMode && galleryLutExportAvailable);
        if (imageTool is { } tool) exportFrame.IsEnabled = tool.CanOpenExport;
        else if (galleryMode) exportFrame.IsEnabled = galleryLutExportAvailable;
        fileExportCommand.IsEnabled = imageTool?.CanOpenExport ?? true;
        if (titleBarCenterBrand is not null)
            titleBarCenterBrand.IsVisible = !fullScreenMode && galleryOverview.IsVisible;
        UpdateTitleBarLeadingSeparator();
        if (fullScreenMode)
            cancel.IsVisible = false;
        else
            cancel.IsVisible = cancel.IsEnabled;
    }

    private void UpdateTitleBarLeadingSeparator()
    {
        if (titleBarLeadingSeparator is null) return;
        var hasLeading = (titleBarNavBackButton?.IsVisible ?? false)
            || (galleryRefreshButton?.IsVisible ?? galleryToolbar.IsVisible)
            || (sidebarToggleButton?.IsVisible ?? false);
        titleBarLeadingSeparator.IsVisible = hasLeading;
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
        UpdateTitleBarLeadingSeparator();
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
