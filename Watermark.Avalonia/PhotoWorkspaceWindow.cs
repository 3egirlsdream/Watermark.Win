using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Rendering;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia;

/// <summary>A native presentation of the canonical workspace controller.</summary>
public sealed partial class PhotoWorkspaceWindow : Window
{
    private readonly WMNativeWorkspaceHost host;
    private readonly Func<WMCanvas>? getTemplate;
    private readonly WMNativeTemplateLibraryHost templateLibrary;
    private readonly TemplateLibraryControls templateSidebar = new(true);
    private readonly TemplateLibraryControls templatePage = new();
    private readonly IWMAccountService accounts;
    private readonly IWMTemplateMarketplaceService marketplace;
    private readonly TemplateMarketControls marketPage;
    private readonly NativeApplicationServices application;
    private readonly PreferencesControls preferencesPage;
    private readonly ResourceLibraryControls resourcesPage;
    private readonly DiagnosticsControls diagnosticsPage;
    private readonly AdminDashboardControls adminPage;
    private string? adminDashboardOwner;
    private int adminDashboardPermission;
    private long adminAccountVersion;
    private readonly MenuItem adminMenu;
    private readonly DesktopAccountMenu accountButton;
    private DesktopAccountDialog? accountDialog;
    private DesktopMembershipDialog? membershipDialog;
    private DesktopTemplateUploadDialog? templateUploadDialog;
    private DesktopConfirmDialog? confirmationDialog;
    private readonly DesktopModeSidebar modeSidebar = new();
    private readonly DesktopFeatureRail featureRail = new();
    private IReadOnlyDictionary<WMWorkspaceMode, Button> modeButtons => featureRail.ModeButtons;
    private readonly Dictionary<string, Bitmap> templateBitmaps = new(StringComparer.Ordinal);
    private readonly HashSet<string> installedTemplateIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string,bool,IWMPhotoPicker> photoPickers;
    private bool pickingPhotoFiles;
    private bool importingTemplate;
    private Task? templateImport;
    private bool importingDroppedPhotos;
    private DesktopTemplateDesignerDialog? designerDialog;
    private bool openingDesigner;
    private readonly Grid workspacePage;
    private readonly Border workspaceToolbar;
    private readonly Grid applicationContent;
    private readonly Grid overlayRoot;
    private DesktopNewTemplateDialog? newTemplateDialog;
    private DesktopPosterPhotoAssignmentDialog? posterAssignmentDialog;
    private readonly DesktopAuxiliaryShell libraryPage;
    private readonly Grid previewColumn;
    private readonly DesktopMediaStrip mediaPane = new();
    private double mediaStripHeight = 112;
    private bool mediaStripCollapsed;
    private bool cropLayoutActive;
    private readonly Border cropShortcutBar;
    private readonly Grid workspaceInspector;
    private readonly WorkspaceRecoveryControls recoveryControls = new(desktopStyle: true);
    private readonly List<Control> blockedForRecovery = [];
    private bool recovering;
    private bool closeAfterRecovery;
    private readonly GridSplitter mediaSplitter;
    private readonly Border mediaGrip;
    private readonly Border mediaDivider;
    private WMTemplateList? selectedTemplate;
    private long templateApplicationVersion;
    private CancellationTokenSource? posterCancellation;
    private Task<bool>? posterRun;
    private string? undoDeleteToken;
    private bool deletingTemplate;
    private readonly HashSet<string> restoringTemplates = new(StringComparer.Ordinal);
    private int libraryRefreshQueued;
    private readonly Image preview = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock caption;
    private readonly DesktopPreviewControls previewPane;
    private PhotoMetadataWindow? metadataWindow;
    private (string? Session, long Generation, string? Media, bool Restore)? heldComparison;
    private readonly NativeToast toast = new();
    private readonly NativeSelect scope = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button undo;
    private readonly Button redo;
    private readonly Button cancel;
    private readonly MenuItem compare;
    private readonly MenuItem removeMedia;
    private readonly CropCanvas cropCanvas = new() { IsVisible = false, DesktopWorkspaceStyle = true };
    private readonly TemplateCanvas appliedCanvas = new()
    {
        IsVisible = false, DesktopDesignerViewport = true, AllowViewportPan = false,
        StageBackground = Brushes.Transparent, ShowStageGrid = false, ShowEmptyContainerWireframes = false
    };
    private readonly TemplateInspector appliedInspector = new() { WorkspaceQuickMode = true };
    private readonly WMNativeAppliedTemplateSession appliedSession;
    private readonly ComponentDesignHost appliedDesignHost = new();
    private CancellationTokenSource? appliedProxyCts;
    private WMPreTemplateProxy? appliedProxy;
    private string? appliedProxyKey;
    public WMComponentDesignEngine AppliedDesignEngine => appliedDesignHost.Engine;
    private readonly Border appliedSettings;
    private readonly DesktopAppliedTemplateFooter appliedFooter;
    private bool appliedLayoutActive;
    private bool syncingWorkspaceScope;
    private bool editingApplied;
    private readonly CropControls cropControls = new();
    private readonly Border cropSettings;
    private readonly DesktopTemplateOverview normalSettings;
    private readonly Border exportFrame;
    private readonly DesktopExportControls exportSettings;
    private bool showingExport;
    private bool choosingExportDirectory;
    private long exportDirectoryRequest;
    private CancellationTokenSource? exportCancellation;
    private TaskCompletionSource? exportCompletion;
    private Task? exportRun;
    private CancellationTokenSource? multiFrameCancellation;
    private Task? multiFrameRun;
    private CancellationTokenSource? collageCancellation;
    private Task? collageRun;
    private readonly Button emptyPreview;
    private readonly ScrollViewer mediaScroll;
    private readonly ColorGradeControls colorControls = new();
    private bool colorPresetMutation;
    private readonly NativeColorPreview gpuPreview;
    private long gpuCapabilityGeneration = -1;
    private readonly MultiFrameControls multiFrameControls = new();
    private readonly CollageControls collageControls = new();
    private string? referenceUrl;
    private Bitmap? referenceBitmap;
    private readonly List<Control> blockedWhileCropping = [];
    private string? cropSourceUrl;
    private bool wasCropping;
    private readonly Dictionary<string, (string Url, Bitmap Bitmap)> thumbnails = new(StringComparer.Ordinal);
    private readonly NativePreviewBitmapCache previewPixels = new();
    private NativePreviewBitmapCache.Lease? displayedPixels;
    private Bitmap? displayed;
    private string? displayedUrl;
    private string? mediaSignature;
    private string? lastError;
    private int refreshQueued;
    private bool initialized;
    private bool switchingWorkspace;
    private (WorkspaceSessionsWindow Window, Task Completion)? recentSessionDialog;
    private bool leavingWorkspace;
    private bool closing;
    private bool closed;

    private sealed record Option<T>(T Value, string Label) { public override string ToString() => Label; }

    public PhotoWorkspaceWindow(Func<WMCanvas>? getTemplate = null, string? workingRoot = null, string? libraryRoot = null,
        IWMAccountService? accounts = null, IWMTemplateMarketplaceService? marketplace = null,
        NativeApplicationServices? applicationServices = null, NativeDiagnosticsServices? diagnosticsServices = null,
        IWMAdminDashboardService? adminDashboard = null, Func<string, CancellationToken, Task<Bitmap?>>? commonImageLoader = null,
        IWMExportSink? exportSink = null, IWMColorPresetLibrary? colorPresetLibrary = null,
        Func<string,bool,IWMPhotoPicker>? photoPickerFactory = null, bool resumeRecentOnStartup = false)
    {
        photoPickers=photoPickerFactory??((title,multiple)=>NativePhotoPicker.ForWindow(this,title,multiple));
        this.commonImageLoader = commonImageLoader;
        this.getTemplate = getTemplate;
        // Child editors close asynchronously after their save/discard decision. Own the
        // sequence here instead of Avalonia's synchronous child-first close traversal.
        ClosingBehavior = WindowClosingBehavior.OwnerWindowOnly;
        host = new WMNativeWorkspaceHost(workingRoot ?? Path.Combine(NativeApplicationPaths.DataRoot, "workspaces"),
            exportSink: exportSink,
            colorPresetLibrary: colorPresetLibrary,
            traceStore: workingRoot is null ? new WMWorkspaceTraceStore(Path.Combine(NativeApplicationPaths.DataRoot, "Cache", "diagnostics")) : null);
        gpuPreview = new NativeColorPreview(host.ColorEngine) { Margin = new Thickness(32), IsVisible = false };
        gpuPreview.CapabilityChanged += async capability =>
        {
            if (closed || closing || leavingWorkspace || host.Controller.State.Activity == WMWorkspaceActivity.Loading) return;
            gpuCapabilityGeneration = host.Controller.State.SessionGeneration;
            await RunAsync(() => host.Controller.SetColorPreviewCapabilityAsync(capability), allowWhileEditing: true);
        };
        gpuPreview.PerformanceMeasured += async sample => { if (!closed && !closing) await host.Controller.RecordColorPreviewPerformanceAsync(sample); };
        gpuPreview.FrameChanged += () => { if (!closed && !closing) Refresh(); };
        diagnosticsPage = new DiagnosticsControls(diagnosticsServices ?? new(host.Diagnostics, host.Traces, new NativeDiagnosticReportExporter(this)));
        diagnosticsPage.Notice += ShowToast; diagnosticsPage.ReturnRequested += ShowPreferencesAsync;
        appliedSession = new WMNativeAppliedTemplateSession(
            host.Controller,
            () => appliedCanvas.HoldsWorkspaceGesturePreview || appliedCanvas.DefersLayerTransformRender,
            deferPreviewUntilCommit: true);
        appliedSession.Changed += () => OnStateChanged(host.Controller.State);
        appliedSession.Failed += error => Dispatcher.UIThread.Post(() =>
        {
            appliedCanvas.EndFailedPresentation();
            ShowToast(error, true);
        });
        appliedDesignHost.Presented += _ =>
        {
            if (closed || closing) return;
            appliedCanvas.IsHitTestVisible = !editingApplied && !appliedSession.IsBusy;
            appliedCanvas.InvalidateVisual();
        };
        appliedDesignHost.Failed += error => Dispatcher.UIThread.Post(() =>
        {
            if (closed || closing) return;
            appliedCanvas.EndFailedPresentation();
            ShowToast(error, true);
        });
        templateLibrary = new WMNativeTemplateLibraryHost(libraryRoot ?? (workingRoot is null ? NativeApplicationPaths.DataRoot : Path.Combine(workingRoot, "native-resources")));
        this.accounts = accounts ?? new WMAccountService(new APIHelper(), NativeDesktopIdentity.Key);
        var adminService = adminDashboard ?? new WMAdminDashboardService(new APIHelper(), this.accounts);
        adminPage = new AdminDashboardControls(adminService, showClose: false) { LayoutViewportWidth = () => ClientSize.Width };
        adminDashboardOwner = DashboardOwner(this.accounts.State);
        adminDashboardPermission = adminPage.Session.IsAuthorized ? 1 : 0;
        adminPage.Notice += ShowToast; adminPage.ReturnRequested += () => { ShowLibrary(false); return Task.CompletedTask; };
        adminMenu = MoreCommand("运营看板", "squares-four", ShowAdminAsync);
        application = applicationServices ?? NativeApplicationServices.Create(this, this.accounts, host.Sessions);
        preferencesPage = new PreferencesControls(this.accounts, application.Settings, application.Cache, application.Updates, application.External, ConfirmWarningOnUiAsync);
        preferencesPage.Notice += ShowToast; preferencesPage.OpenAccount += OpenAccountAsync; preferencesPage.OpenMembership += OpenMembershipAsync; preferencesPage.OpenResources += ShowResourcesAsync;
        resourcesPage = new ResourceLibraryControls(application.Resources, ConfirmWarningOnUiAsync);
        resourcesPage.Notice += ShowToast;
        resourcesPage.AssetsChanged += async kind =>
        {
            if (kind == WMResourceKind.Logo) await templateLibrary.Library.RefreshChangedAsync();
            else await templateLibrary.Library.ForceReloadAsync();
            RefreshLibrary();
        };
        this.marketplace = marketplace ?? new WMTemplateMarketplaceService(new APIHelper(), templateLibrary.Store, templateLibrary.Library,
            this.accounts, ConfirmOnUiAsync, () => this.accounts.RefreshAsync());
        marketPage = new TemplateMarketControls(this.marketplace, installedTemplateIds.Contains, () => adminService.IsAuthorized);
        marketPage.Notice += ShowToast; marketPage.LoginRequested += async () => await RunAsync(() => OpenAccountAsync(NativeAccountMode.Login));
        marketPage.Downloaded += async () =>
        {
            if (marketplace is not null)
                await templateLibrary.Library.RefreshChangedAsync();
            RefreshLibrary();
        };
        preferencesPage.CacheCleared += async area =>
        {
            if (area == WMCacheArea.MarketPreviews)
            {
                marketPage.ResetPreviewCache();
                return;
            }
            if (area == WMCacheArea.LogoLibrary)
            {
                await resourcesPage.RefreshLogosAsync();
                await templateLibrary.Library.RefreshChangedAsync();
            }
            else await templateLibrary.Library.ForceReloadAsync();
            RefreshLibrary();
        };
        Title = "轻影 / Watermark"; Width = 1280; Height = 850; MinWidth = 900; MinHeight = 600;
        var root = applicationContent = new Grid { RowDefinitions = new RowDefinitions("48,*") };
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Background = StudioTheme.ChromeSurface, UseLayoutRounding = false };
        TextElement.SetFontFamily(toolbar, StudioTheme.UiFont);
        var leading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var importBtn = ToolbarCommand("image-square", "导入图片", ImportAsync);
        importBtn.Background = StudioTheme.SubtleSurface;
        importBtn.BorderBrush = StudioTheme.Border;
        importBtn.BorderThickness = new Thickness(1);
        var designerEntryBtn = ToolbarCommand("frame-corners", "模板设计器", CreateTemplateAsync);
        designerEntryBtn.Background = StudioTheme.ChromeSurface;
        designerEntryBtn.Foreground = StudioTheme.InkPrimary;
        designerEntryBtn.BorderBrush = StudioTheme.BorderStrong;
        designerEntryBtn.BorderThickness = new Thickness(1);
        leading.Children.Add(importBtn);
        leading.Children.Add(designerEntryBtn);
        blockedForRecovery.Add(leading); toolbar.Children.Add(leading);
        var modeCopy = new StackPanel { Spacing = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        modeTitle.HorizontalAlignment = modeSubtitle.HorizontalAlignment = HorizontalAlignment.Left;
        modeCopy.Children.Add(modeTitle); modeCopy.Children.Add(modeSubtitle);
        toolbar.Children.Add(At(new Border { Child = modeCopy, BorderBrush = StudioTheme.Border, BorderThickness = new(1, 0, 0, 0),
            Padding = new(12, 0, 0, 0), Margin = new(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left }, 1));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        undo = ToolbarCommand("arrow-counter-clockwise", "撤销", () => MoveHistoryAsync(false), iconOnly: true); actions.Children.Add(undo);
        redo = ToolbarCommand("arrow-clockwise", "重做", () => MoveHistoryAsync(true), iconOnly: true); actions.Children.Add(redo);
        history = ToolbarCommand("clock-counter-clockwise", "历史", ShowHistoryAsync); history.IsEnabled = false; history.ContextMenu = historyMenu;
        historyMenu.Opening += (_, e) => { if (!BuildHistoryMenu()) e.Cancel = true; }; actions.Children.Add(history);
        compare = MoreCommand("对比原图", "images", TogglePinnedComparisonAsync);
        compare.ToggleType = MenuItemToggleType.CheckBox;
        removeMedia = MoreCommand("移除选中图片", "trash", RemoveSelectedMediaAsync);
        cancel = ToolbarCommand("stop-circle", "取消任务", CancelWorkspaceJobAsync);
        cancel.IsVisible = false;
        cancel.HorizontalAlignment = HorizontalAlignment.Right;
        cancel.Margin = new Thickness(0, 0, 12, 0);
        toolbar.Children.Add(At(cancel, 1));
        var exportButton = ToolbarCommand("export", "导出", () => { ToggleExport(); return Task.CompletedTask; }, primary: true);
        exportFrame = new Border
        {
            Child = exportButton, CornerRadius = new CornerRadius(7), Background = Brushes.Transparent,
            Classes = { "workspace-toolbar-export" },
            BoxShadow = StudioTheme.PrimaryButtonShadow
        };
        actions.Children.Add(exportFrame);
        blockedForRecovery.Add(exportFrame);
        moreButton = ToolbarCommand(ICONS.Setting, "更多", () => Task.CompletedTask);
        moreMenu = CreateMoreMenu(); moreButton.ContextMenu = moreMenu;
        moreButton.Click += (_, _) => { PrepareMoreMenu(); moreMenu.Open(moreButton); }; actions.Children.Add(moreButton);
        accountButton = new DesktopAccountMenu(commonImageLoader) { Margin = new Thickness(6, 0, 0, 0),
            Execute = (action, snapshot) => RunAsync(() => ExecuteAccountActionAsync(action, snapshot)) }; actions.Children.Add(accountButton);
        this.accounts.Changed += OnAccountChanged;
        toolbar.Children.Add(At(actions, 2));
        workspaceToolbar = new Border { Child = toolbar, Background = StudioTheme.ChromeSurface, BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(0, 0, 0, 1), UseLayoutRounding = false };
        AutomationProperties.SetAutomationId(workspaceToolbar, "desktop-workspace-toolbar"); root.Children.Add(workspaceToolbar);
        blockedWhileCropping.AddRange(actions.Children.Where(control => control != exportFrame));
        blockedWhileCropping.Add(leading);
        workspacePage = new Grid { ColumnDefinitions = new ColumnDefinitions("60,300,*,340"), ClipToBounds = true };
        AutomationProperties.SetAutomationId(workspacePage, "desktop-workspace");
        featureRail.ModeRequested += async mode => await RunAsync(() => ChangeModeAsync(mode));
        workspacePage.Children.Add(featureRail);
        var sidebar = new Grid { Background = Brush("#F7F8FA") }; sidebar.Children.Add(templateSidebar);
        modeSidebar.IsVisible = false; sidebar.Children.Add(modeSidebar);
        modeSidebar.ChooseReferenceRequested += async () => await RunAsync(async () => { if (CanUseModeSidebar(WMWorkspaceMode.ColorGrade)) await ChooseColorReferenceAsync(); });
        modeSidebar.ResetColorRequested += async () => await RunAsync(() => CanUseModeSidebar(WMWorkspaceMode.ColorGrade) ? host.Controller.UpdateColorDraftAsync(new WMColorRecipe { Name = "桌面调整" }) : Task.CompletedTask);
        modeSidebar.PresetRequested += async id => await RunAsync(() => CanUseModeSidebar(WMWorkspaceMode.ColorGrade) ? host.Controller.ApplyColorPresetAsync(id) : Task.CompletedTask);
        modeSidebar.FrameToggled += async id => await RunAsync(() => ToggleSidebarFrameAsync(id));
        workspacePage.Children.Add(At(sidebar, 1));
        mediaScroll = mediaPane.Scroller;
        mediaPane.Selected += async id => await RunAsync(() => SelectWorkspacePhotoAsync(id));
        mediaPane.Toggled += async id => await RunAsync(() => host.Controller.ToggleMediaSelectionAsync(id));
        mediaPane.SelectAllRequested += async () => await RunAsync(() => SetAllMediaSelectionAsync(true));
        mediaPane.ClearSelectionRequested += async () => await RunAsync(() => SetAllMediaSelectionAsync(false));
        mediaPane.RemoveSelectedRequested += async () => await RunAsync(RemoveSelectedMediaAsync);
        mediaPane.CollapseToggled += collapsed => { mediaStripCollapsed = collapsed; ApplyMediaStripLayout(host.Controller.State.TransientEditMode == WMWorkspaceMode.Crop || host.Controller.State.Mode == WMWorkspaceMode.MultiFrame); };
        var stage = new Grid { Background = Brush("#EDF0F4"), ClipToBounds = true };
        previewPane = new DesktopPreviewControls(preview, gpuPreview, appliedCanvas); emptyPreview = previewPane.EmptyImportButton; caption = previewPane.EmptyCaption;
        previewPane.ImportRequested += async () => await RunAsync(ImportAsync);
        previewPane.ComparisonRequested += async active => await HoldComparisonAsync(active);
        previewPane.ExifRequested += async () => await RunAsync(ShowPhotoMetadataAsync);
        var cropHintsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (k, d) in new[] { ("滚轮", "缩放"), ("方向键", "微调"), ("Shift", "加速"), ("Enter", "应用"), ("Esc", "取消") })
        {
            var chip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            chip.Children.Add(new Border
            {
                Child = new TextBlock { Text = k, FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center },
                Background = Brush("#29FFFFFF"), BorderBrush = Brush("#38FFFFFF"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 2)
            });
            chip.Children.Add(new TextBlock { Text = d, FontSize = 11, Foreground = Brush("#CBD5E1"), VerticalAlignment = VerticalAlignment.Center });
            cropHintsRow.Children.Add(chip);
        }
        cropShortcutBar = new Border
        {
            Child = cropHintsRow, Background = Brush("#CC0F172A"), BorderBrush = Brush("#26FFFFFF"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(999), Padding = new Thickness(14, 6), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 14), IsVisible = false, IsHitTestVisible = false
        };
        stage.Children.Add(previewPane); stage.Children.Add(cropCanvas); stage.Children.Add(cropShortcutBar);
        stage.Children.Add(recoveryControls);
        recoveryControls.RecoveryRequested += async request => await RunAsync(() => RecoverWorkspaceAsync(request));
        previewColumn = new Grid { RowDefinitions = new RowDefinitions("*,7,112") }; previewColumn.Children.Add(stage);
        previewColumn.RowDefinitions[2].MinHeight = 104; previewColumn.RowDefinitions[2].MaxHeight = 160;
        mediaSplitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brush("#F7F8FA"), Height = 7, Focusable = false };
        Grid.SetRow(mediaSplitter, 1); previewColumn.Children.Add(mediaSplitter); Grid.SetRow(mediaPane, 2); previewColumn.Children.Add(mediaPane);
        mediaDivider = new Border
        {
            Height = 1, VerticalAlignment = VerticalAlignment.Top, Background = Brush("#141F2937"),
            IsHitTestVisible = false
        };
        Grid.SetRow(mediaDivider, 1); previewColumn.Children.Add(mediaDivider);
        var idleGrip = Brush("#5C64748B");
        var hoverGrip = Brush("#C72F81FF");
        mediaGrip = new Border
        {
            Width = 44, Height = 1, Margin = new Thickness(0, 1, 0, 0), CornerRadius = new CornerRadius(.5),
            Background = idleGrip, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false, UseLayoutRounding = false
        };
        Grid.SetRow(mediaGrip, 1); previewColumn.Children.Add(mediaGrip);
        mediaSplitter.PointerEntered += (_, _) => mediaGrip.Background = hoverGrip;
        mediaSplitter.PointerExited += (_, _) => mediaGrip.Background = idleGrip;
        workspacePage.Children.Add(At(previewColumn, 2));
        var work = workspaceInspector = new Grid(); workspacePage.Children.Add(At(work, 3));
        Grid.SetRow(workspacePage, 1); root.Children.Add(workspacePage);
        libraryPage = new DesktopAuxiliaryShell(() => ShowLibrary(false), section => _ = RunAsync(() => NavigateAuxiliaryAsync(section))) { IsVisible = false };
        foreach (var page in new Control[] { templatePage, marketPage, preferencesPage, resourcesPage, diagnosticsPage, adminPage })
        {
            page.IsVisible = false;
            libraryPage.Pages.Children.Add(page);
        }
        libraryPage.SizeChanged += (_, e) =>
        {
            templatePage.SetDesktopViewportWidth(e.NewSize.Width);
            resourcesPage.SetDesktopViewportWidth(e.NewSize.Width);
            marketPage.SetDesktopViewportWidth(e.NewSize.Width);
        };
        Grid.SetRowSpan(libraryPage, 2); root.Children.Add(libraryPage);
        RefreshAccount();
        ConfigureLibrary(templateSidebar); ConfigureLibrary(templatePage);
        if (OperatingSystem.IsWindows()) ConfigureTemplateDrop();
        var templateOptions = new StackPanel { Spacing = 12 };
        scope.ItemsSource = new[] { new Option<WMApplyScope>(WMApplyScope.Selected, "选中图片"), new Option<WMApplyScope>(WMApplyScope.Current, "当前图片") };
        scope.SelectedIndex = 0; AutomationProperties.SetName(scope, "应用范围"); templateOptions.Children.Add(scope);
        scope.SelectionChanged += (_, _) => { if (!syncingWorkspaceScope) host.Controller.SetApplyScope(ApplyScope); };
        templateOptions.Children.Add(Command("frame-corners", getTemplate is null ? "应用所选模板" : "应用编辑器当前模板", ApplyTemplateAsync));
        templateOptions.Children.Add(Command("x", "移除模板", () => host.Controller.CommitTemplateAsync(new(null, null), ApplyScope)));
        exportSettings = new DesktopExportControls { IsVisible = false };
        exportSettings.CloseRequested += ToggleExport;
        exportSettings.DraftChanged += async draft => await RunAsync(() => host.Controller.UpdateExportDraftAsync(draft));
        exportSettings.DestinationRequested += async destination => await RunAsync(() => SetExportDestinationAsync(destination));
        exportSettings.RunOrCancelRequested += async () => await RunAsync(() => ExportAsync());
        exportSettings.RetryRequested += async () => await RunAsync(() => ExportAsync(retry: true));
        normalSettings = new DesktopTemplateOverview(templateOptions);
        normalSettings.ExifRequested += async () => await RunAsync(ShowPhotoMetadataAsync);
        cropSettings = new Border { Child = cropControls, IsVisible = false };
        work.Children.Add(normalSettings); work.Children.Add(cropSettings); work.Children.Add(exportSettings);
        appliedFooter = new DesktopAppliedTemplateFooter();
        Grid.SetRow(appliedFooter, 1);
        appliedSettings = new Border
        {
            Background = Brushes.White, BorderBrush = Brush("#D7DDE6"), BorderThickness = new Thickness(1, 0, 0, 0),
            IsVisible = false, ClipToBounds = true,
            Child = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { appliedInspector, appliedFooter } }
        };
        AutomationProperties.SetAutomationId(appliedSettings, "applied-inspector");
        work.Children.Add(appliedSettings);
        appliedFooter.ScopeChanged += host.Controller.SetApplyScope;
        appliedFooter.CancelRequested += async () => await RunAsync(() => appliedSession.DiscardAsync());
        appliedFooter.FullEditorRequested += async () => await RunAsync(OpenAppliedDesignerAsync);
        appliedFooter.ApplyRequested += async () => await RunAsync(CommitAppliedTemplateAsync);
        appliedInspector.PrimarySourceSize = () => host.Controller.State.CurrentMedia?.Artifact is { } source ? (source.Width, source.Height) : null;
        appliedInspector.GetFrame = () => appliedCanvas.CurrentFrame; appliedInspector.ReportError = error => ShowToast(error, true);
        appliedInspector.PickResourceAsync = PickInspectorResourceAsync;
        appliedInspector.DuplicateRequested = DuplicateAppliedLayer;
        appliedInspector.DeleteRequested = id => RunAsync(() => DeleteAppliedLayerAsync(id));
        appliedInspector.EditTextContentRequested = id => RunAsync(() => EditAppliedTextAsync(id));
        appliedCanvas.RenameRequested += _ => appliedInspector.FocusName();
        appliedCanvas.DeleteRequested += async id => await RunAsync(() => DeleteAppliedLayerAsync(id));
        appliedCanvas.SaveRequested += async () => await RunAsync(CommitAppliedTemplateAsync);
        work.Children.Add(colorControls); colorControls.IsVisible = false;
        work.Children.Add(multiFrameControls); multiFrameControls.IsVisible = false;
        work.Children.Add(collageControls); collageControls.IsVisible = false;
        collageControls.DraftChanged += async draft => await RunAsync(() => CanUseModeSidebar(WMWorkspaceMode.Collage)
            ? host.Controller.UpdateCollageDraftAsync(draft) : Task.CompletedTask);
        collageControls.SaveRequested += async () => await RunAsync(async () => { await host.Controller.CommitCollageDraftAsync(); ThrowWorkspaceError(); ShowToast("拼图配置已保存"); });
        collageControls.DiscardRequested += async () => await RunAsync(() => host.Controller.DiscardTransientEditsAsync());
        collageControls.ExportRequested += ToggleExport;
        collageControls.RunRequested += async () => await RunAsync(RunOrCancelCollageAsync);
        multiFrameControls.DraftChanged += async draft => await RunAsync(() => CanUseModeSidebar(WMWorkspaceMode.MultiFrame)
            ? host.Controller.UpdateMultiFrameDraftAsync(draft) : Task.CompletedTask);
        multiFrameControls.PreviewRequested += async () => await RunAsync(() => StartMultiFrameAsync(previewOnly: true));
        multiFrameControls.ApplyRequested += async () => await RunAsync(() => StartMultiFrameAsync(previewOnly: false));
        multiFrameControls.SaveRequested += async () => await RunAsync(async () =>
        { await host.Controller.CommitMultiFrameDraftAsync(); ThrowWorkspaceError(); ShowToast("多帧配置已保存"); });
        multiFrameControls.DiscardRequested += async () => await RunAsync(() => host.Controller.DiscardTransientEditsAsync());
        multiFrameControls.CancelRequested += async () => await RunAsync(CancelWorkspaceJobAsync);
        multiFrameControls.ExportRequested += ToggleExport;
        colorControls.RecipeChanged += async recipe => await RunAsync(() => host.Controller.UpdateColorDraftAsync(recipe));
        colorControls.ScopeChanged += value => host.Controller.SetApplyScope(value);
        colorControls.ApplyRequested += async () => await RunAsync(async () =>
        { await host.Controller.CommitColorDraftAsync(host.Controller.State.ApplyScope); ThrowWorkspaceError(); ShowToast("调色已应用"); });
        colorControls.CancelRequested += async () => await RunAsync(() => host.Controller.DiscardTransientEditsAsync());
        colorControls.ChooseReferenceRequested += async () => await RunAsync(ChooseColorReferenceAsync);
        colorControls.ClearReferenceRequested += async () => await RunAsync(() => host.Controller.ClearColorReferenceAsync());
        colorControls.SavePresetRequested += async name => await RunAsync(() => SaveColorPresetAsync(name));
        colorControls.PresetSelected += async id => await RunAsync(() => host.Controller.ApplyColorPresetAsync(id));
        colorControls.DeletePresetRequested += async id => await RunAsync(() => DeleteColorPresetAsync(id));
        colorControls.ExportRequested += ToggleExport;
        cropCanvas.SettingsChanged += async value => await RunAsync(() => host.Controller.UpdateCropDraftAsync(value));
        cropControls.SettingsChanged += async value => await RunAsync(() => host.Controller.UpdateCropDraftAsync(value));
        cropCanvas.ApplyRequested += async () => await RunAsync(ApplyCropAsync);
        cropControls.ApplyRequested += async () => await RunAsync(ApplyCropAsync);
        cropCanvas.CancelRequested += async () => await RunAsync(() => host.Controller.DiscardTransientEditsAsync());
        cropControls.CancelRequested += async () => await RunAsync(() => host.Controller.DiscardTransientEditsAsync());
        cropControls.ViewResetRequested += () => cropCanvas.FitView();
        overlayRoot = new Grid(); overlayRoot.Children.Add(root);
        overlayRoot.Children.Add(toast); Content = overlayRoot;
        host.Controller.Changed += OnStateChanged;
        Deactivated += (_, _) => previewPane.EndComparison();
        workspacePage.PropertyChanged += (_, args) => { if (args.Property == IsVisibleProperty && !workspacePage.IsVisible) previewPane.EndComparison(); };
        KeyDown += HandleWorkspaceShortcut;
        templateLibrary.Library.Changed += OnLibraryChanged;
        SizeChanged += (_, _) => { UpdateWorkspaceColumns(Bounds.Width); featureRail.SetViewportWidth(Bounds.Width); };
        Opened += async (_, _) => await RunAsync(() => InitializeWorkbenchAsync(workingRoot is null, resumeRecentOnStartup));
        Closing += async (_, e) =>
        {
            moreMenu.Close();
            historyMenu.Close();
            accountButton.Close();
            if (closed) return;
            e.Cancel = true;
            if (closing || editingApplied) return;
            if (confirmationDialog is { IsOpen: true }) return;
            if (metadataWindow is { IsVisible: true } activeMetadata)
            {
                activeMetadata.Activate();
                return;
            }
            if (OwnedWindows.FirstOrDefault(dialog => dialog.IsVisible &&
                dialog is NativeDialogs.DesktopConfirmationWindow or WorkspaceSessionsWindow or DesktopStartupUpdateWindow) is { } nativeModal)
            {
                nativeModal.Activate();
                return;
            }
            if (recovering)
            {
                closeAfterRecovery = true;
                return;
            }
            if (accountDialog is { IsOpen: true } activeAccount)
            {
                activeAccount.KeepFocus();
                return;
            }
            if (membershipDialog is { IsOpen: true } activeMembership)
            {
                activeMembership.KeepFocus();
                return;
            }
            if (templateUploadDialog is { IsOpen: true } activeUpload)
            {
                activeUpload.KeepFocus();
                return;
            }
            if (commonImageDialog is { IsOpen: true } activeImage)
            {
                activeImage.KeepFocus();
                return;
            }
            closing = true;
            try
            {
                await CancelAndSettleWorkspaceJobsAsync();
                if(newTemplateDialog is{} creating)await creating.DisposeAsync();
                if(posterAssignmentDialog is{} assigning)await assigning.DisposeAsync();
                if (membershipDialog is { } membershipEnding) await membershipEnding.DisposeAsync();
                if (OwnedWindows.FirstOrDefault(dialog => dialog is not MainWindow && dialog.IsVisible) is { } childDialog) { childDialog.Activate(); return; }
                foreach (var commonImage in commonImageDialogs.ToArray()) await commonImage.DisposeAsync();
                if (designerDialog is { } activeDesigner
                    && !await activeDesigner.Designer.RequestCloseAsync(waitForSave: true)) return;
                if (templateImport is { } pendingImport) await pendingImport;
                startupWorkspaceLoad?.Cancel();
                await accountButton.DisposeAsync();
                // Cancel navigation targets before draining settings commands which
                // can be awaiting those targets. Keep the workspace alive meanwhile.
                diagnosticsPage.Deactivate(); preferencesPage.Dispose(); resourcesPage.Dispose();
                await Task.WhenAll(preferencesPage.PendingDisposal, resourcesPage.PendingDisposal);
                // Remove image consumers before releasing their owned bitmaps. Closing is
                // asynchronous, so the compositor can still render this window until Close.
                if(Content is Control closingContent)
                    foreach(var image in closingContent.GetVisualDescendants().OfType<Image>())image.Source=null;
                Content = null;
                previewPane.Dispose(); gpuPreview.Dispose();
                await diagnosticsPage.DisposeAsync();
                await adminPage.DisposeAsync();
                await appliedSession.DisposeAsync(); appliedInspector.Dispose(); appliedCanvas.Dispose(); exportSettings.Dispose();
                this.accounts.Changed -= OnAccountChanged; await marketPage.DisposeAsync();
                await host.DisposeAsync();
                templateLibrary.Library.Changed -= OnLibraryChanged;
                await templateLibrary.DisposeAsync();
                foreach (var bitmap in templateBitmaps.Values) bitmap.Dispose(); templateBitmaps.Clear();
                host.Controller.Changed -= OnStateChanged;
                DetachAppliedDesignHost(clearCanvas: false);
                appliedDesignHost.Dispose();
                displayedPixels?.Dispose(); displayedPixels = null; displayed = null; previewPixels.Dispose();
                foreach (var thumbnail in thumbnails.Values) thumbnail.Bitmap.Dispose();
                thumbnails.Clear();
                cropCanvas.Dispose();
                referenceBitmap?.Dispose(); referenceBitmap = null;
                toast.Dispose(); closed = true; Dispatcher.UIThread.Post(Close);
            }
            finally { closing = false; }
        };
        DragDrop.SetAllowDrop(stage, true);
        stage.AddHandler(DragDrop.DragEnterEvent, UpdatePhotoDropEffect);
        stage.AddHandler(DragDrop.DragOverEvent, UpdatePhotoDropEffect);
        stage.AddHandler(DragDrop.DropEvent, OnPhotoDrop);
    }

    private WMApplyScope ApplyScope => scope.SelectedItem is Option<WMApplyScope> option ? option.Value : WMApplyScope.Selected;
    private static T At<T>(T control, int column) where T : Control { Grid.SetColumn(control, column); return control; }
    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

    private Button Command(string icon, string label, Func<Task> command)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new PhosphorIcon(icon)); content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content, Classes = { "tool" } };
        AutomationProperties.SetName(button, label);
        button.Click += async (_, _) => await RunAsync(command); return button;
    }

    private async Task RunAsync(Func<Task> command, bool allowWhileEditing = false)
    {
        if (closed || closing || editingApplied && !allowWhileEditing) return;
        try { await command(); }
        catch (OperationCanceledException) { ShowToast("已取消"); }
        catch (Exception ex)
        {
            try
            {
                var logDir = Path.Combine(NativeApplicationPaths.DataRoot, "Cache", "diagnostics");
                Directory.CreateDirectory(logDir);
                File.AppendAllText(Path.Combine(logDir, "runtime-errors.log"), $"[{DateTimeOffset.Now:O}] {ex}{Environment.NewLine}");
            }
            catch { }
            ShowToast(ex.Message, true);
        }
    }

    private async Task ChangeModeAsync(WMWorkspaceMode mode)
    {
        if (!initialized || recovering || host.Controller.State.Recovery is not null || appliedSession.IsBusy
            || multiFrameCancellation is not null || collageCancellation is not null
            || host.Controller.State.MultiFrameTool.IsBusy || host.Controller.State.CollageTool.IsBusy) return;
        if (mode == WMWorkspaceMode.Crop)
        {
            if (host.Controller.State.HasTransientEdits) { ShowToast("请先应用、保存或取消当前调整"); return; }
            templateApplicationVersion++;
            await host.Controller.BeginCropEditAsync(); cropCanvas.Focus(); return;
        }
        if (host.Controller.State.TransientEditMode == WMWorkspaceMode.Crop)
        { ShowToast("请先应用或取消裁切"); return; }
        if (host.Controller.State.TransientEditMode == WMWorkspaceMode.Template)
        { ShowToast("请先应用或取消模板预览"); return; }
        if (host.Controller.State.Mode != mode) templateApplicationVersion++;
        if (host.Controller.State.TransientEditMode == WMWorkspaceMode.MultiFrame) await host.Controller.CommitMultiFrameDraftAsync();
        if (host.Controller.State.TransientEditMode == WMWorkspaceMode.Collage) await host.Controller.CommitCollageDraftAsync();
        await host.Controller.SetDesktopModeAsync(mode);
        if (mode == WMWorkspaceMode.ColorGrade) host.Controller.SetApplyScope(WMApplyScope.Current);
        ShowLibrary(false);
    }

    private Task SelectWorkspacePhotoAsync(string id)
    {
        if (host.Controller.State.CurrentMediaId != id) templateApplicationVersion++;
        return host.Controller.SelectMediaAsync(id);
    }

    private void ConfigureLibrary(TemplateLibraryControls control)
    {
        control.OpenLibraryRequested += () => ShowLibrary(true);
        control.OpenMarketRequested += async () => await RunAsync(ShowMarketAsync);
        control.RefreshRequested += async () => await RunAsync(() => templateLibrary.Library.RefreshChangedAsync());
        control.CreateRequested += async () => await RunAsync(CreateTemplateAsync);
        control.EditRequested += async item => await RunAsync(() => EditTemplateAsync(item.ID, item.Path));
        control.DeleteRequested += async item => await RunAsync(() => DeleteTemplateAsync(item));
        control.UploadRequested += async item => await RunAsync(() => UploadTemplateAsync(item));
        control.UndoDeleteRequested += async () => await RunAsync(UndoDeleteTemplateAsync);
        control.ApplyRequested += async item => await RunAsync(async () =>
        {
            if (libraryPage.IsVisible) ShowLibrary(false);
            selectedTemplate = item;
            await ApplyTemplateCoreAsync(fromTemplateCard: true);
        });
    }

    private async Task OpenMembershipAsync()
    {
        if (closed || closing) return;
        if (!accounts.State.IsAuthenticated) await OpenAccountAsync(NativeAccountMode.Login);
        if (closed || closing || !accounts.State.IsAuthenticated) return;
        if (membershipDialog is { } existing)
        {
            existing.KeepFocus();
            return;
        }
        moreMenu.Close();
        historyMenu.Close();
        accountButton.Close();
        previewPane.EndComparison();
        var form = new DesktopMembershipForm(application.Membership, accounts, application.External);
        var dialog = new DesktopMembershipDialog(this, applicationContent, form);
        membershipDialog = dialog;
        var loginRequested = false;
        form.LoginRequested += () => loginRequested = true;
        form.Notice += ShowToast;
        var toastOrder = toast.ZIndex;
        toast.ZIndex = Math.Max(1, toast.ZIndex);
        overlayRoot.Children.Add(dialog);
        try { await dialog.Result; }
        finally
        {
            overlayRoot.Children.Remove(dialog);
            form.Notice -= ShowToast;
            await dialog.DisposeAsync();
            toast.ZIndex = toastOrder;
            membershipDialog = null;
        }
        if (loginRequested && !closed && !closing) await OpenAccountAsync(NativeAccountMode.Login);
    }

    private async Task RefreshStoredAccountAsync()
    {
        try { await accounts.RefreshAsync(); }
        catch (Exception ex) { if (!closed) ShowToast(ex.Message, true); }
    }
    private void OnAccountChanged()
    {
        var owner = DashboardOwner(accounts.State);
        var changedOwner = !string.Equals(Interlocked.Exchange(ref adminDashboardOwner, owner), owner, StringComparison.Ordinal);
        var permission = adminPage.Session.IsAuthorized ? 1 : 0;
        var changedPermission = Interlocked.Exchange(ref adminDashboardPermission, permission) != permission;
        if (changedOwner) adminPage.Session.ResetAuthorizationContext();
        else if (permission == 0) adminPage.Session.RefreshAuthorization();

        var refreshAdmin = changedOwner || changedPermission;
        var version = refreshAdmin ? Interlocked.Increment(ref adminAccountVersion) : 0;
        Dispatcher.UIThread.Post(() =>
        {
            if (closed || closing) return;
            RefreshAccount();
            marketPage.RefreshAccount();
            if (!refreshAdmin || version != Volatile.Read(ref adminAccountVersion) || !adminPage.IsVisible) return;
            adminPage.CloseDatePickers();
            if (adminPage.Session.IsAuthorized) _ = adminPage.ActivateAsync();
        });
    }

    private static string? DashboardOwner(WMAccountState state) =>
        state.IsAuthenticated ? state.UserId ?? "user:" + state.UserName : null;
    private void RefreshAccount()
    {
        adminPage.RefreshAuthorization();
        adminMenu.IsVisible = adminPage.Session.IsAuthorized;
        libraryPage.PresentAccount(accounts.State, adminMenu.IsVisible);
        accountButton.Refresh(accounts.State);
        accountButton.Trigger.ContextMenu?.Close();
        accountButton.Trigger.ContextMenu = CreateAccountCommands();
    }
    private ContextMenu? CreateAccountCommands()
    {
        if (!accounts.State.IsAuthenticated) return null;
        var identity = accounts.State.UserId;
        var menu = new ContextMenu();
        var summary = new MenuItem { Header = $"{accounts.State.DisplayName} · {(accounts.State.IsVip ? "会员" : "普通用户")} · {accounts.State.Coins} 影币", IsEnabled = false }; menu.Items.Add(summary);
        void Item(string label, Func<Task> command) { var item = new MenuItem { Header = label }; item.Click += async (_, _) => { if (accounts.State.IsAuthenticated && accounts.State.UserId == identity) await RunAsync(command); }; menu.Items.Add(item); }
        Item("会员与权益", OpenMembershipAsync); Item("设置", ShowPreferencesAsync);
        if (adminPage.Session.IsAuthorized) Item("管理面板", ShowAdminAsync);
        Item("刷新账户", () => accounts.RefreshAsync()); Item("修改密码", () => OpenAccountAsync(NativeAccountMode.ChangePassword)); Item("注销账号", () => OpenAccountAsync(NativeAccountMode.Delete));
        Item("退出登录", async () => { if (await ConfirmAsync("退出登录", "确认退出当前账号？") && accounts.State.IsAuthenticated && accounts.State.UserId == identity) { await accounts.SignOutAsync(); ShowToast("已退出登录"); } });
        return menu;
    }
    private async Task ExecuteAccountActionAsync(DesktopAccountAction action, WMAccountState snapshot)
    {
        if (snapshot.IsAuthenticated != accounts.State.IsAuthenticated || snapshot.UserId != accounts.State.UserId) return;
        switch (action)
        {
            case DesktopAccountAction.Login: await OpenAccountAsync(NativeAccountMode.Login); break;
            case DesktopAccountAction.Register: await OpenAccountAsync(NativeAccountMode.Register); break;
            case DesktopAccountAction.Membership: await OpenMembershipAsync(); break;
            case DesktopAccountAction.SignOut: await accounts.SignOutAsync(); ShowToast("已退出登录"); break;
        }
    }
    private async Task OpenAccountAsync(NativeAccountMode mode)
    {
        if (closed || closing) return;
        if (accountDialog is { } existing)
        {
            existing.KeepFocus();
            await existing.Result;
            return;
        }
        moreMenu.Close();
        historyMenu.Close();
        accountButton.Close();
        previewPane.EndComparison();
        var form = new DesktopAccountForm(accounts, ConfirmWarningOnUiAsync, application.External.OpenUrlAsync, mode);
        var dialog = new DesktopAccountDialog(this, applicationContent, form);
        accountDialog = dialog;
        form.Notice += ShowToast;
        var toastOrder = toast.ZIndex;
        toast.ZIndex = Math.Max(1, toast.ZIndex);
        overlayRoot.Children.Add(dialog);
        try { await dialog.Result; }
        finally
        {
            overlayRoot.Children.Remove(dialog);
            form.Notice -= ShowToast;
            await dialog.DisposeAsync();
            toast.ZIndex = toastOrder;
            accountDialog = null;
            if (!closed && !closing) RefreshAccount();
        }
    }
    private async Task UploadTemplateAsync(WMTemplateList item)
    {
        if (closed || closing) return;
        if (!accounts.State.IsAuthenticated)
        {
            await OpenAccountAsync(NativeAccountMode.Login);
            if (!accounts.State.IsAuthenticated || closed || closing) return;
        }
        if (templateUploadDialog is { } existing)
        {
            existing.KeepFocus();
            await existing.Result;
            return;
        }
        moreMenu.Close();
        historyMenu.Close();
        accountButton.Close();
        previewPane.EndComparison();
        var form = new DesktopTemplateUploadForm(marketplace, item);
        var dialog = new DesktopTemplateUploadDialog(this, applicationContent, form);
        templateUploadDialog = dialog;
        form.Notice += ShowToast;
        var toastOrder = toast.ZIndex;
        toast.ZIndex = Math.Max(1, toast.ZIndex);
        overlayRoot.Children.Add(dialog);
        try { await dialog.Result; }
        finally
        {
            overlayRoot.Children.Remove(dialog);
            form.Notice -= ShowToast;
            await dialog.DisposeAsync();
            toast.ZIndex = toastOrder;
            templateUploadDialog = null;
        }
    }
    private Task<bool> ConfirmOnUiAsync(string title, string text) => DispatchConfirmationAsync(title, text, title == "删除模板");

    private Task<bool> ConfirmWarningOnUiAsync(string title, string text) => DispatchConfirmationAsync(title, text, warning: true);

    private async Task<bool> DispatchConfirmationAsync(string title, string text, bool warning)
    {
        if (Dispatcher.UIThread.CheckAccess()) return await PresentConfirmationAsync(title, text, warning);
        return await Dispatcher.UIThread.InvokeAsync(() => PresentConfirmationAsync(title, text, warning));
    }

    private void ToggleExport()
    { showingExport = !showingExport; ShowLibrary(false); Refresh(); }

    private Task SetExportDestinationAsync(WMExportDestinationKind destination)
    {
        if (destination == WMExportDestinationKind.SystemPicker) return SelectExportDirectoryAsync();
        exportDirectoryRequest++;
        return host.Controller.UpdateExportDraftAsync(host.Controller.State.ExportTool.Draft with { Destination = destination, DestinationDirectory = null });
    }

    private async Task<bool> SelectExportDirectoryAsync()
    {
        if (choosingExportDirectory || closing || closed) return false;
        choosingExportDirectory = true;
        var request = ++exportDirectoryRequest;
        var state = host.Controller.State;
        try
        {
            var directory = await application.External.PickFolderAsync();
            if (request != exportDirectoryRequest || !IsWorkspaceContextCurrent(state) || string.IsNullOrWhiteSpace(directory)) return false;
            await host.Controller.UpdateExportDraftAsync(host.Controller.State.ExportTool.Draft with { Destination = WMExportDestinationKind.SystemPicker, DestinationDirectory = directory });
            return true;
        }
        catch (Exception error)
        {
            if (request == exportDirectoryRequest && IsWorkspaceContextCurrent(state))
                ShowToast($"无法选择导出目录：{error.Message}", true);
            return false;
        }
        finally { choosingExportDirectory = false; }
    }

    private void OnLibraryChanged()
    {
        if (Interlocked.Exchange(ref libraryRefreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref libraryRefreshQueued, 0); if (!closed && !closing) RefreshLibrary(); });
    }

    private void RefreshLibrary()
    {
        var items = templateLibrary.Library.Templates;
        var ids = items.Select(item => item.ID);
        if (!installedTemplateIds.SetEquals(ids))
        {
            installedTemplateIds.Clear();
            installedTemplateIds.UnionWith(ids);
            marketPage.RefreshDownloads();
        }
        var active = items.Select(item => item.Src).Where(url => !string.IsNullOrEmpty(url)).ToHashSet(StringComparer.Ordinal);
        var retired=templateBitmaps.Where(pair=>!active.Contains(pair.Key)).ToArray();
        if(retired.Length>0)
        {
            var bitmaps=retired.Select(pair=>pair.Value).ToHashSet();
            // Hidden library cards remain attached and may have a pending compositor update.
            // Detach every borrower before releasing the cached bitmap, not just visible cards.
            foreach(var image in applicationContent.GetVisualDescendants().OfType<Image>())
                if(image.Source is Bitmap bitmap&&bitmaps.Contains(bitmap))image.Source=null;
            foreach(var pair in retired){templateBitmaps.Remove(pair.Key);pair.Value.Dispose();}
        }
        var selectedPackage = FindTemplatePackage(host.Controller.State);
        templateSidebar.Present(items, selectedPackage?.ID, Image, undoDeleteToken is not null, selectedPackage?.Path);
        // The original full library exposes recovery in the bottom toast. The
        // workbench sidebar retains its existing fallback for a dismissed notice.
        if (templatePage.IsVisible) templatePage.Present(items, null, Image);
        Bitmap? Image(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            if (templateBitmaps.TryGetValue(url, out var cached)) return cached;
            using var stream = templateLibrary.Surfaces.OpenRead(url);
            if (stream is null) return null;
            var bitmap = Bitmap.DecodeToWidth(stream, 320); templateBitmaps[url] = bitmap; return bitmap;
        }
    }

    private async Task CreateTemplateAsync()
    {
        if(newTemplateDialog is not null||closed||closing)return;
        previewPane.EndComparison();moreMenu.Close();historyMenu.Close();accountButton.Close();
        await using var dialog=new DesktopNewTemplateDialog(this,applicationContent,templateLibrary,photoPickers("选择默认主图",true));newTemplateDialog=dialog;overlayRoot.Children.Add(dialog);string? id;
        try{id=await dialog.Result;}
        finally{overlayRoot.Children.Remove(dialog);await dialog.DisposeAsync();if(ReferenceEquals(newTemplateDialog,dialog))newTemplateDialog=null;}
        if (id is null||closed||closing) return;
        await templateLibrary.Library.RefreshChangedAsync(); await EditTemplateAsync(id);
    }

    private async Task EditTemplateAsync(string id, string? configPath = null)
    {
        if (openingDesigner || designerDialog is { IsOpen: true } || closing || closed) return;
        openingDesigner = true;
        try
        {
            var path = configPath ?? templateLibrary.ConfigPath(id);
            var document = await Watermark.Editor.WMTemplateDocument.LoadAsync(path);
            if (closing || closed) return;
            if (!string.Equals(document.ID, id, StringComparison.Ordinal))
                throw new IOException("这个文件夹中的模板已更换，请刷新模板库后重试。");
            OpenDesigner(new DesktopTemplateDesigner(document, path, templateLibrary.TemplatesRoot, resources: application.Resources,
                templateLibrary: templateLibrary));
        }
        finally { openingDesigner = false; }
    }

    private void OpenDesigner(DesktopTemplateDesigner designer)
    {
        if (closed || closing || designerDialog is { IsOpen: true })
        { _ = RunAsync(async () => await designer.DisposeAsync()); return; }
        previewPane.EndComparison(); moreMenu.Close(); historyMenu.Close(); accountButton.Close();
        // Library-owned saves already refreshed the entry. Rescan external save roots
        // without invalidating and publishing the same fingerprint a second time.
        designer.TemplateSaved += saved => { _ = RunAsync(() => templateLibrary.Library.RefreshChangedAsync()); };
        var dialog = new DesktopTemplateDesignerDialog(this, applicationContent, designer);
        designerDialog = dialog; overlayRoot.Children.Add(dialog);
        _ = RunAsync(() => ObserveDesignerAsync(dialog));
    }

    private async Task ObserveDesignerAsync(DesktopTemplateDesignerDialog dialog)
    {
        try { await dialog.Result; }
        finally
        {
            overlayRoot.Children.Remove(dialog); await dialog.DisposeAsync();
            if (ReferenceEquals(designerDialog, dialog)) designerDialog = null;
        }
    }

    private async Task DeleteTemplateAsync(WMTemplateList item)
    {
        if (deletingTemplate || restoringTemplates.Count > 0) return;
        var origin = FocusManager?.GetFocusedElement() as Control;
        var cancelled = false;
        deletingTemplate = true;
        SetTemplateLibraryBusy();
        try
        {
            cancelled = !await ConfirmAsync("删除模板", $"确定删除“{item.Canvas.Name}”？可在当前页面撤销。", warning: true);
            if (cancelled) return;
            var result = await templateLibrary.Local.DeleteLocalAsync(item);
            if (!result.IsSuccess) throw new IOException(result.Message);
            var token = undoDeleteToken = result.UndoToken;
            await templateLibrary.Library.RefreshChangedAsync(); RefreshLibrary();
            if (closing || closed) return;
            toast.Show("模板已移到回收区。", false, string.IsNullOrWhiteSpace(token) ? null : "撤销删除",
                string.IsNullOrWhiteSpace(token) ? null : () => { _ = RunAsync(() => UndoDeleteTemplateAsync(token)); });
        }
        finally
        {
            deletingTemplate = false;
            SetTemplateLibraryBusy();
            if (cancelled && origin is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && origin.GetVisualRoot() is not null)
                origin.Focus();
        }
    }

    private Task UndoDeleteTemplateAsync() => undoDeleteToken is { } token ? UndoDeleteTemplateAsync(token) : Task.CompletedTask;

    private async Task UndoDeleteTemplateAsync(string token)
    {
        if (deletingTemplate || !restoringTemplates.Add(token)) return;
        SetTemplateLibraryBusy();
        try
        {
            var result = await templateLibrary.Local.UndoDeleteLocalAsync(token);
            if (!result.IsSuccess) throw new IOException(result.Message);
            if (undoDeleteToken == token) undoDeleteToken = null;
            await templateLibrary.Library.RefreshChangedAsync(); RefreshLibrary(); ShowToast("模板已恢复");
        }
        finally { restoringTemplates.Remove(token); SetTemplateLibraryBusy(); }
    }

    private void SetTemplateLibraryBusy()
    {
        var busy = deletingTemplate || restoringTemplates.Count > 0;
        templateSidebar.SetMutationBusy(busy); templatePage.SetMutationBusy(busy);
    }

    private Task<bool> ConfirmAsync(string title, string text, bool warning = false) => NativeDialogs.ConfirmAsync(
        OwnedWindows.LastOrDefault(dialog => dialog is not MainWindow && dialog.IsVisible) ?? this, title, text, warning);

    private async Task<bool> PresentConfirmationAsync(string title, string text, bool warning)
    {
        if (closing || closed || confirmationDialog is not null) return false;
        DesktopConfirmDialog Create(Control background) =>
            confirmationDialog = new DesktopConfirmDialog(this, background, title, text, warning);
        DesktopModalDialog<bool>? parent = templateUploadDialog is { IsOpen: true } upload ? upload
            : accountDialog is { IsOpen: true } account ? account : null;
        try
        {
            if (parent is not null) return await parent.ShowNestedAsync(Create);
            await using var dialog = Create(applicationContent);
            overlayRoot.Children.Add(dialog);
            try { return await dialog.Result; }
            finally { overlayRoot.Children.Remove(dialog); }
        }
        finally { confirmationDialog = null; }
    }

    private void RefreshModeSidebar(WMWorkspaceState state)
    {
        var mode = state.TransientEditMode == WMWorkspaceMode.Crop ? WMWorkspaceMode.Crop : state.Mode;
        featureRail.Present(mode, host.ColorEngine.Capability.IsAvailable, !appliedSession.IsBusy && !state.MultiFrameTool.IsBusy && !state.CollageTool.IsBusy);
        modeTitle.Text = mode switch { WMWorkspaceMode.Crop => "裁切与几何", WMWorkspaceMode.ColorGrade => "调色工作台", WMWorkspaceMode.MultiFrame => "多帧合成", WMWorkspaceMode.Collage => "拼接图片", _ => "模板预设" };
        modeSubtitle.Text = mode switch { WMWorkspaceMode.Crop => "画幅比例 · 旋转 · 水平拉直", WMWorkspaceMode.ColorGrade => "参考风格与精细调色", WMWorkspaceMode.MultiFrame => "星轨 · 降噪 · 静态星空", WMWorkspaceMode.Collage => "照片排序与横纵拼接", _ => "统一海报模板" };
        var nextCropLayout = mode == WMWorkspaceMode.Crop;
        if (cropLayoutActive != nextCropLayout)
        {
            cropLayoutActive = nextCropLayout;
            UpdateWorkspaceColumns(Bounds.Width);
        }
        templateSidebar.IsVisible = mode == WMWorkspaceMode.Template;
        modeSidebar.IsVisible = !templateSidebar.IsVisible && !nextCropLayout;
    }

    private void ApplyMediaStripLayout(bool hidden)
    {
        mediaPane.IsVisible = !hidden;
        mediaSplitter.IsVisible = mediaGrip.IsVisible = mediaDivider.IsVisible = !hidden && !mediaStripCollapsed;
        if (hidden)
        {
            if (previewColumn.RowDefinitions[2].ActualHeight >= 104)
                mediaStripHeight = Math.Clamp(previewColumn.RowDefinitions[2].ActualHeight, 104, 160);
            previewColumn.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
            previewColumn.RowDefinitions[1].Height = new GridLength(0);
            previewColumn.RowDefinitions[2].MinHeight = previewColumn.RowDefinitions[2].MaxHeight = 0;
            previewColumn.RowDefinitions[2].Height = new GridLength(0);
        }
        else if (mediaStripCollapsed)
        {
            if (previewColumn.RowDefinitions[2].ActualHeight >= 104)
                mediaStripHeight = Math.Clamp(previewColumn.RowDefinitions[2].ActualHeight, 104, 160);
            previewColumn.RowDefinitions[1].Height = new GridLength(1);
            previewColumn.RowDefinitions[2].MinHeight = 36;
            previewColumn.RowDefinitions[2].MaxHeight = 36;
            previewColumn.RowDefinitions[2].Height = new GridLength(36);
        }
        else
        {
            previewColumn.RowDefinitions[1].Height = new GridLength(7);
            previewColumn.RowDefinitions[2].MinHeight = 104;
            previewColumn.RowDefinitions[2].MaxHeight = 160;
            previewColumn.RowDefinitions[2].Height = new GridLength(Math.Clamp(mediaStripHeight, 104, 160));
        }
    }

    private async Task SetAllMediaSelectionAsync(bool selected)
    {
        var state = host.Controller.State;
        if (!CanUseMediaCommands(state)) return;
        foreach (var item in state.Media.Where(m => m.IsSelected != selected).Select(m => m.Id).ToArray())
            await host.Controller.ToggleMediaSelectionAsync(item);
    }

    private void OnStateChanged(WMWorkspaceState state)
    {
        if (Interlocked.Exchange(ref refreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref refreshQueued, 0); if (!closed) Refresh(); });
    }

    private void Refresh()
    {
        applicationContent.IsEnabled = !editingApplied && !leavingWorkspace;
        var state = host.Controller.State;
        if (!leavingWorkspace && state.Activity != WMWorkspaceActivity.Loading && state.SessionId is not null
            && gpuCapabilityGeneration != state.SessionGeneration && gpuPreview.Capability is { } capability)
        {
            gpuCapabilityGeneration = state.SessionGeneration;
            _ = RunAsync(() => host.Controller.SetColorPreviewCapabilityAsync(capability), allowWhileEditing: true);
        }
        if (!leavingWorkspace)
        {
            if (state.Recovery is null && state.ErrorMessage is { Length: > 0 } error && error != lastError) ShowToast(error, true);
            lastError = state.ErrorMessage;
        }
        var cropping = state.TransientEditMode == WMWorkspaceMode.Crop;
        RefreshModeSidebar(state);
        cropShortcutBar.IsVisible = cropping;
        ApplyMediaStripLayout(cropping || state.Mode == WMWorkspaceMode.MultiFrame);
        var coloring = !cropping && state.Mode == WMWorkspaceMode.ColorGrade;
        var stacking = !cropping && state.Mode == WMWorkspaceMode.MultiFrame;
        var collaging = !cropping && state.Mode == WMWorkspaceMode.Collage;
        normalSettings.IsVisible = !showingExport && !cropping && !coloring && !stacking && !collaging;
        collageControls.IsVisible = !showingExport && collaging;
        cropSettings.IsVisible = !showingExport && cropping; colorControls.IsVisible = !showingExport && coloring; multiFrameControls.IsVisible = !showingExport && stacking;
        var selectedPackage = FindTemplatePackage(state);
        templateSidebar.UpdateSidebarSelection(selectedPackage?.ID, selectedPackage?.Path);
        normalSettings.Present(selectedPackage?.Canvas.Name
            ?? (state.TemplateId is null ? null : "已应用模板"), getTemplate is not null || state.TemplateId is not null, state.CurrentMedia);
        syncingWorkspaceScope = true;
        scope.SelectedItem = scope.Items.OfType<Option<WMApplyScope>>().First(item => item.Value == state.ApplyScope);
        syncingWorkspaceScope = false;
        PresentExportSettings(state);
        // Publish an imported reference together with its completed preview. An
        // intermediate import can otherwise expose the new thumbnail before the
        // final preview bitmap is acquired, and decode a superseded reference.
        if (state.ColorGradeTool.Reference.PreviewUrl != referenceUrl
            && (!state.ColorGradeTool.ReferenceImportPending || state.ColorGradeTool.Reference.PreviewUrl is null))
        {
            using var stream = state.ColorGradeTool.Reference.PreviewUrl is { } url ? host.Surfaces.OpenRead(url) : null;
            var bitmap = stream is null ? null : Bitmap.DecodeToWidth(stream, 256);
            referenceBitmap?.Dispose(); referenceBitmap = bitmap; referenceUrl = state.ColorGradeTool.Reference.PreviewUrl;
        }
        colorControls.Present(state, host.ColorEngine.Capability.IsAvailable, referenceBitmap);
        modeSidebar.Present(state, referenceBitmap, MediaThumbnail, initialized && !closing && !closed && !recovering && state.Recovery is null && !appliedSession.IsBusy && !state.MultiFrameTool.IsBusy && !state.CollageTool.IsBusy && (state.Mode != WMWorkspaceMode.ColorGrade || host.ColorEngine.Capability.IsAvailable));
        multiFrameControls.Present(state);
        preview.IsVisible = !cropping; cropCanvas.IsVisible = cropping; mediaScroll.IsEnabled = !cropping;
        foreach (var control in blockedWhileCropping) control.IsEnabled = !cropping;
        if (cropping && state.CurrentMedia is { } cropMedia)
        {
            var sourceUrl = host.Controller.GetMediaPreviewUrl(cropMedia.Id);
            if (sourceUrl != cropSourceUrl)
            {
                using var content = sourceUrl is null ? null : host.Surfaces.OpenRead(sourceUrl);
                cropCanvas.SetSource(sourceUrl, content, cropMedia.Artifact.Width, cropMedia.Artifact.Height);
                cropSourceUrl = sourceUrl;
            }
            if (!wasCropping) { cropControls.ResetPresentation(); cropCanvas.FitView(); cropCanvas.Focus(); }
            cropCanvas.SetSettings(state.CropTool.Draft);
            cropControls.Present(state.CropTool.Draft, cropMedia.Artifact.Width, cropMedia.Artifact.Height);
        }
        wasCropping = cropping;
        compare.IsChecked = state.IsComparingOriginal;
        compare.IsEnabled = CanUseMediaCommands(state);
        removeMedia.IsEnabled = compare.IsEnabled && state.Media.Any(media => media.IsSelected);
        undo.IsEnabled = !cropping && state.CanUndo; redo.IsEnabled = !cropping && state.CanRedo; cancel.IsEnabled = state.CanCancel;
        RefreshHistory(state);
        var processing = appliedSession.IsBusy || state.MultiFrameTool.IsBusy || state.CollageTool.IsBusy;
        // Crop drafts can open export settings to explain why exporting is unavailable.
        exportFrame.IsEnabled = !processing;
        if (processing)
        {
            foreach (var control in blockedWhileCropping) control.IsEnabled = false;
            undo.IsEnabled = redo.IsEnabled = false; compare.IsEnabled = false; mediaScroll.IsEnabled = false;
        }
        cancel.IsEnabled |= state.MultiFrameTool.IsBusy || state.CollageTool.IsBusy;
        cancel.IsVisible = cancel.IsEnabled;
        caption.IsVisible = !cropping && state.PreviewUrl is null;
        emptyPreview.IsVisible = caption.IsVisible;
        var replacedPreview = !string.Equals(displayedUrl, state.PreviewUrl, StringComparison.Ordinal);
        NativePreviewBitmapCache.Lease? previousPreview = null;
        if (replacedPreview)
        {
            var next = previewPixels.AcquirePublished(host,state);
            previousPreview = displayedPixels; displayedPixels = next; preview.Source = displayed = next?.Bitmap; displayedUrl = state.PreviewUrl;
        }
        if (displayedPixels is not null) previewPixels.AssociatePublished(displayedPixels,host,state);
        gpuPreview.IsVisible = coloring && !state.IsComparingOriginal && state.CurrentMediaId is not null;
        gpuPreview.Present(coloring ? state.PreviewPresentation : null, url =>
        {
            if (url == displayedUrl && displayed is not null) return NativeColorSource.Capture(url, displayed);
            using var stream = host.Surfaces.OpenRead(url); if (stream is null) return null;
            using var bitmap = new Bitmap(stream); return NativeColorSource.Capture(url, bitmap);
        });
        preview.IsVisible = !cropping && (!gpuPreview.IsVisible || !gpuPreview.HasFrame);
        // The editing canvas borrows this bitmap. Repoint it before releasing the old preview.
        try { RefreshAppliedTemplate(state, replacedPreview); }
        finally { previousPreview?.Dispose(); }
        RefreshRecovery(state);
        previewPane.IsVisible = !cropping && state.Recovery is null && !recovering;
        previewPane.Present($"{state.SessionId}:{state.SessionGeneration}:{state.CurrentMediaId}", state.PreviewUrl is not null || state.PreviewPresentation.BaseUrl is not null || state.PreviewPresentation.StableUrl is not null,
            state.Mode switch { WMWorkspaceMode.Crop => "裁切", WMWorkspaceMode.ColorGrade => "调色预览", WMWorkspaceMode.MultiFrame => "星轨预览", WMWorkspaceMode.Collage => "拼图预览", _ => "模板预览" },
            state.Activity is WMWorkspaceActivity.Previewing or WMWorkspaceActivity.Exporting || state.MultiFrameTool.IsBusy || state.CollageTool.IsBusy,
            state.IsComparingOriginal, previewPane.IsVisible && !appliedSession.IsBusy && !editingApplied && state.CurrentMediaId is not null,
            appliedLayoutActive, !appliedLayoutActive || state.TemplateLayout is not null && displayed is not null,
            state.Activity == WMWorkspaceActivity.Previewing);
        var signature = state.SessionId + ":" + appliedLayoutActive + ":" + state.Mode + string.Join('|', state.Media.Select(media =>
            $"{media.Id}:{media.IsSelected}:{host.Controller.GetMediaPreviewUrl(media.Id)}:{state.MultiFrameTool.Draft.Roles.GetValueOrDefault(media.Id)}")) + state.CurrentMediaId;
        if (signature != mediaSignature)
        {
            mediaSignature = signature;
            var activeIds = state.Media.Select(media => media.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var removed in thumbnails.Keys.Where(id => !activeIds.Contains(id)).ToArray())
            { thumbnails[removed].Bitmap.Dispose(); thumbnails.Remove(removed); }
            var starMarkers = !appliedLayoutActive && state.Mode == WMWorkspaceMode.MultiFrame
                ? state.Media
                    .Where(item => state.MultiFrameTool.Draft.Roles.GetValueOrDefault(item.Id) is not null)
                    .Select(item => item.Id).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>();
            mediaPane.Present(state.Media, state.CurrentMediaId, starMarkers, MediaThumbnail);
        }
        if (collageControls.IsVisible)
            collageControls.Present(state, MediaThumbnail, collageCancellation is not null);
    }

    private Bitmap? MediaThumbnail(WMWorkspaceMedia media)
    {
        var url = host.Controller.GetMediaPreviewUrl(media.Id);
        thumbnails.TryGetValue(media.Id, out var cached);
        if (url != cached.Url)
        {
            using var stream = url is null ? null : host.Surfaces.OpenRead(url);
            var next = stream is null ? null : Bitmap.DecodeToWidth(stream, 160);
            cached.Bitmap?.Dispose(); thumbnails.Remove(media.Id);
            if (next is not null && url is not null) thumbnails[media.Id] = (url, next);
        }
        return thumbnails.TryGetValue(media.Id, out var thumbnail) ? thumbnail.Bitmap : null;
    }

    private void RefreshRecovery(WMWorkspaceState state)
    {
        var needsRecovery = state.Recovery is not null;
        recoveryControls.Present(state.Recovery, recovering);
        workspaceInspector.IsEnabled = templateSidebar.IsEnabled = modeSidebar.IsEnabled = !needsRecovery && !recovering;
        foreach (var control in blockedForRecovery) control.IsEnabled &= !needsRecovery && !recovering;
        if (!needsRecovery && !recovering) return;
        preview.IsVisible = cropCanvas.IsVisible = appliedCanvas.IsVisible = emptyPreview.IsVisible = false;
        undo.IsEnabled = redo.IsEnabled = compare.IsEnabled = mediaScroll.IsEnabled = false;
        foreach (var button in modeButtons.Values) button.IsEnabled = false;
    }

    private async Task RecoverWorkspaceAsync(WMWorkspaceRecoveryRequest request)
    {
        if (recovering || closed || closing || host.Controller.State.Recovery is not { } recovery) return;
        if (!recovery.Issues.Any(issue => issue.AvailableActions.Contains(request.Action)
            && issue.AffectedIds.SequenceEqual(request.AffectedIds))) return;
        var focus = FocusManager?.GetFocusedElement() as Control;
        recovering = true; Refresh();
        try
        {
            if (request.Action == WMWorkspaceRecoveryAction.DiscardSession
                && !await ConfirmAsync("放弃这个会话", "将删除此工作台的暂存素材和编辑记录，原始照片与模板库不受影响。继续吗？", warning: true)) return;
            if (!ReferenceEquals(recovery, host.Controller.State.Recovery)) return;
            await appliedSession.StopPendingPreviewAsync();
            var opened = await host.RecoverIfCurrentAsync(request, recovery);
            if (opened is null) return;
            if (request.Action == WMWorkspaceRecoveryAction.DiscardSession) { await host.CreateAsync(); ShowToast("已放弃该会话"); }
            else if (opened == true) ShowToast("工作台已恢复");
            else if (host.Controller.State.Recovery is null) ShowToast(host.Controller.State.ErrorMessage ?? "恢复未完成", true);
        }
        finally
        {
            recovering = false;
            if (!closed && !closing)
            {
                Refresh();
                if (ReferenceEquals(recovery, host.Controller.State.Recovery)
                    && focus is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && focus.GetVisualRoot() is not null)
                    focus.Focus();
            }
            if (closeAfterRecovery)
            {
                closeAfterRecovery = false;
                Dispatcher.UIThread.Post(Close);
            }
        }
    }

    private async Task ApplyCropAsync()
    {
        await host.Controller.CommitCropDraftAsync();
        if (host.Controller.State.ErrorMessage is { Length: > 0 } error) throw new InvalidOperationException(error);
        ShowToast("裁切已应用");
    }

    private void ThrowWorkspaceError()
    { if (host.Controller.State.ErrorMessage is { Length: > 0 } error) throw new InvalidOperationException(error); }

    private async Task ChooseColorReferenceAsync()
    {
        var expected=host.Controller.State;
        await using var selection=await PickWorkspacePhotosAsync("选择调色参考图",false);
        if(selection is null||selection.Sources.Count==0||!IsWorkspaceContextCurrent(expected))return;
        await host.Controller.ImportColorReferenceAsync(selection.Sources[0]);ThrowWorkspaceError();ShowToast("参考风格已匹配");
    }

    private async Task<string?> PickInspectorResourceAsync(InspectorResourceKind kind)
    {
        if (!CanEditApplied) return null;
        editingApplied = true; Refresh();
        try { return await NativeResourcePicker.PickAsync(this, kind, application.Resources); }
        finally { editingApplied = false; if (!closed) Refresh(); }
    }

    private bool CanEditApplied => !closed && !closing && !editingApplied && !appliedSession.IsBusy
        && appliedSession.Editor is { IsTransactionActive: false };

    private void DuplicateAppliedLayer(string id)
    {
        if (!CanEditApplied) return;
        try { TemplateLayerCommands.Duplicate(appliedSession.Editor!, id); }
        catch (Exception ex) { ShowToast(ex.Message, true); }
    }

    private async Task DeleteAppliedLayerAsync(string id)
    {
        if (!CanEditApplied) return;
        var origin = appliedSession.Editor!;
        var focus = FocusManager?.GetFocusedElement() as Control;
        editingApplied = true; Refresh();
        try
        {
            await TemplateLayerCommands.DeleteAsync(origin, id,
                (name, count) => DesktopLayerDeleteDialog.ConfirmAsync(this, overlayRoot, applicationContent, name, count, fromInspector: true),
                () => !closed && !closing && !appliedSession.IsBusy && ReferenceEquals(appliedSession.Editor, origin));
        }
        finally
        {
            editingApplied = false;
            if (!closed)
            {
                Refresh();
                if (ReferenceEquals(appliedSession.Editor, origin) && origin.SelectedControlId == id
                    && focus is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && focus.GetVisualRoot() is not null)
                    focus.Focus();
            }
        }
    }

    private async Task EditAppliedTextAsync(string id)
    {
        if (!CanEditApplied) return;
        var origin = appliedSession.Editor!;
        editingApplied = true; Refresh();
        try
        {
            await NativeTextContentDialog.EditAsync(this, overlayRoot, applicationContent, origin, id,
                () => !closed && !closing && !appliedSession.IsBusy && ReferenceEquals(appliedSession.Editor, origin));
        }
        finally
        {
            editingApplied = false;
            if (!closed) { Refresh(); if (ReferenceEquals(appliedSession.Editor, origin)) appliedInspector.FocusTextContent(id); }
        }
    }

    private Task MoveHistoryAsync(bool forward)
    {
        if (closed || closing || editingApplied || appliedSession.IsBusy) return Task.CompletedTask;
        if (appliedSession.Editor is { } editor)
        {
            if (!editor.IsTransactionActive) { if (forward) editor.Redo(); else editor.Undo(); }
            return Task.CompletedTask;
        }
        return forward ? host.Controller.RedoAsync() : host.Controller.UndoAsync();
    }

    private async void HandleWorkspaceShortcut(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Source is Control source && (source is TextBox or NumericUpDown
            || source.GetVisualAncestors().Any(control => control is TextBox or NumericUpDown))) return;
        if (closed || closing || libraryPage.IsVisible || editingApplied || appliedSession.IsBusy
            || designerDialog is { IsOpen: true } || newTemplateDialog is { IsOpen: true } || posterAssignmentDialog is { IsOpen: true }
            || accountDialog is { IsOpen: true } || membershipDialog is { IsOpen: true } || templateUploadDialog is { IsOpen: true }
            || confirmationDialog is { IsOpen: true } || commonImageDialog is { IsOpen: true }) return;
        var command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (command && e.Key is Key.Z or Key.Y)
        { e.Handled = true; await RunAsync(() => MoveHistoryAsync(e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift))); }
        else if (e.Key == Key.Escape && appliedSession.Editor?.IsTransactionActive == true)
        { e.Handled = true; appliedCanvas.CancelGesture(); }
        else if (e.Key == Key.Delete && appliedSession.Editor?.SelectedControlId is { } id)
        { e.Handled = true; await RunAsync(() => DeleteAppliedLayerAsync(id)); }
    }
    private async Task OpenAppliedDesignerAsync()
    {
        if (closed || closing || !CanEditApplied || openingDesigner || designerDialog is { IsOpen: true }) return;
        openingDesigner = true;
        try
        {
            var expectedEditor = appliedSession.Editor;
            await appliedSession.WaitForPreviewAsync();
            if (closed || closing || !CanEditApplied || appliedSession.Editor is not { } editor || !ReferenceEquals(expectedEditor,editor)) return;
            var instance = new NativeTemplateInstancePresenter(appliedSession.BeginInstanceDesign(editor), previewPixels);
            try
            {
                var configPath = FindTemplatePackage(host.Controller.State)?.Path;
                OpenDesigner(new DesktopTemplateDesigner(WMTemplateEditorState.Create(editor.Draft).Draft, configPath: configPath, applyInstance: async draft =>
                { await instance.CommitDirectAsync(draft); ThrowWorkspaceError(); ShowToast("当前图片模板已应用"); }, resources: application.Resources, instancePreview: instance));
            }
            catch { await instance.DisposeAsync(); throw; }
        }
        finally { openingDesigner = false; }
    }

    private async Task CommitAppliedTemplateAsync()
    {
        if (appliedSession.Editor is null || appliedSession.IsBusy) return;
        await appliedSession.CommitAsync();
        ShowToast("模板已应用");
    }

    private void RefreshAppliedTemplate(WMWorkspaceState state, bool replacedPreview)
    {
        var active = appliedSession.Present(state);
        if (appliedLayoutActive != active)
        {
            appliedLayoutActive = active;
            UpdateWorkspaceColumns(Bounds.Width);
        }
        var editor = appliedSession.Editor;
        if (!ReferenceEquals(appliedCanvas.Editor, editor))
        {
            DetachAppliedDesignHost(clearCanvas: true);
            appliedCanvas.Editor = editor;
            if (editor is null) appliedInspector.Clear(); else appliedInspector.Display(editor);
        }
        if (!active)
        {
            DetachAppliedDesignHost(clearCanvas: true);
        }
        appliedCanvas.IsVisible = active && !state.IsComparingOriginal;
        appliedCanvas.IsHitTestVisible = !editingApplied && !appliedSession.IsBusy
            && (appliedDesignHost.HasPresentedScene || state.TemplateLayout is not null || editor?.IsTransactionActive == true);
        appliedSettings.IsEnabled = !editingApplied;
        appliedInspector.IsEnabled = !appliedSession.IsBusy;
        appliedSettings.IsVisible = active;
        // The original workbench keeps the requested export panel behind the applied-template editor.
        exportSettings.IsVisible = showingExport && !active;
        if (active)
        {
            undo.IsEnabled = !editingApplied && !appliedSession.IsBusy && editor is { IsTransactionActive: false, CanUndo: true };
            redo.IsEnabled = !editingApplied && !appliedSession.IsBusy && editor is { IsTransactionActive: false, CanRedo: true };
            normalSettings.IsVisible = false;
            preview.IsVisible = state.IsComparingOriginal;
            emptyPreview.IsVisible = false;
            if (!state.IsComparingOriginal && editor is not null)
            {
                EnsureAppliedDesignAttached(state, editor);
                // Only show the workspace flat bitmap as a brief initial placeholder before
                // the live per-component design engine finishes its first base build.
                if (!appliedDesignHost.HasPresentedScene && displayed is not null && state.TemplateLayout is { } layout)
                {
                    var scenePresentation = host.Controller.TryAcquireTemplateScenePresentation(host.Controller.CurrentPreviewArtifact?.Fingerprint);
                    appliedCanvas.PresentPreview(displayed, layout, state.PreviewVersion, scenePresentation);
                }
            }
            else if (state.Activity is WMWorkspaceActivity.Idle or WMWorkspaceActivity.Failed && !state.CanCancel && !appliedDesignHost.HasPresentedScene)
            {
                appliedCanvas.EndFailedPresentation();
            }
            appliedCanvas.InvalidateVisual();
            appliedFooter.Present(state.ApplyScope, state.Media.Count(media => media.IsSelected), editor is not null,
                editingApplied || appliedSession.IsBusy, allowScopeChangeWhileBusy: true);
        }
    }

    private void EnsureAppliedDesignAttached(WMWorkspaceState state, WMTemplateEditorState editor)
    {
        var mediaKey = $"{state.SessionId}|{state.SessionGeneration}|{state.CurrentMediaId}|{state.CurrentMedia?.Artifact.FilePath}|{state.CurrentMedia?.Artifact.PreviewPath}";
        if (appliedProxy is not null && string.Equals(appliedProxyKey, mediaKey, StringComparison.Ordinal))
        {
            appliedDesignHost.Attach(editor, appliedCanvas, appliedProxy);
            return;
        }

        if (appliedProxyCts is not null && string.Equals(appliedProxyKey, mediaKey, StringComparison.Ordinal))
            return;

        appliedProxyCts?.Cancel();
        appliedProxyCts?.Dispose();
        var cts = appliedProxyCts = new CancellationTokenSource();
        appliedProxyKey = mediaKey;
        _ = AttachAppliedProxyAsync(mediaKey, editor, cts.Token);
    }

    private async Task AttachAppliedProxyAsync(string mediaKey, WMTemplateEditorState expectedEditor, CancellationToken token)
    {
        WMPreTemplateProxy? fetched = null;
        try
        {
            fetched = await host.Controller.AcquireTemplateDesignSourceAsync(token);
            if (closed || closing || token.IsCancellationRequested
                || !string.Equals(appliedProxyKey, mediaKey, StringComparison.Ordinal)
                || !ReferenceEquals(appliedSession.Editor, expectedEditor))
            {
                fetched.Dispose();
                return;
            }
            appliedProxy?.Dispose();
            appliedProxy = fetched;
            fetched = null;
            appliedDesignHost.Attach(expectedEditor, appliedCanvas, appliedProxy);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            fetched?.Dispose();
        }
        catch (Exception ex)
        {
            fetched?.Dispose();
            if (!closed && !closing && !token.IsCancellationRequested)
                ShowToast(ex.Message, true);
        }
    }

    private void DetachAppliedDesignHost(bool clearCanvas)
    {
        appliedProxyCts?.Cancel();
        appliedProxyCts?.Dispose();
        appliedProxyCts = null;
        appliedProxyKey = null;
        appliedDesignHost.Detach(clearCanvas);
        appliedProxy?.Dispose();
        appliedProxy = null;
    }

    private void UpdateWorkspaceColumns(double width)
    {
        var compact = width <= 1120;
        var rail = compact ? 56 : 60;
        var sidebar = cropLayoutActive ? 0 : (compact ? 260 : 300);
        var previewMinimum = compact ? 320 : 360;
        var inspectorMinimum = compact ? 290 : 310;
        var inspectorMaximum = compact ? 310 : 340;
        var columns = workspacePage.ColumnDefinitions;
        columns[0].Width = new GridLength(rail);
        columns[1].Width = new GridLength(sidebar);
        columns[2].MinWidth = appliedLayoutActive ? previewMinimum : 0;
        columns[3].Width = new GridLength(appliedLayoutActive
            ? Math.Clamp(width - rail - sidebar - previewMinimum, inspectorMinimum, inspectorMaximum)
            : inspectorMaximum);
    }

    private Task SaveColorPresetAsync(string name) => MutateColorPresetsAsync(async expected =>
    {
        try { await host.Controller.SaveColorPresetAsync(name); }
        catch (OperationCanceledException) when (!IsWorkspaceContextCurrent(expected)) { return; }
        if (IsWorkspaceContextCurrent(expected)) ShowToast("调色风格已保存");
    });

    private Task DeleteColorPresetAsync(string id) => MutateColorPresetsAsync(async expected =>
    {
        var preset = expected.ColorGradeTool.Presets.FirstOrDefault(item => item.Id == id);
        if (preset is null) return;
        if (!await PresentConfirmationAsync("删除调色风格", $"确定删除“{preset.Name}”？", warning: true)
            || !IsWorkspaceContextCurrent(expected)
            || !host.Controller.State.ColorGradeTool.Presets.Any(item => item.Id == id)) return;
        await host.Controller.DeleteColorPresetAsync(id);
        if (IsWorkspaceContextCurrent(expected)) ShowToast("调色风格已删除");
    });

    private async Task MutateColorPresetsAsync(Func<WMWorkspaceState, Task> action)
    {
        if (colorPresetMutation || !CanUseModeSidebar(WMWorkspaceMode.ColorGrade) || host.Controller.State.ColorGradeTool.IsBusy) return;
        colorPresetMutation = true;
        colorControls.SetPresetMutationBusy(true);
        try { await action(host.Controller.State); }
        finally
        {
            colorPresetMutation = false;
            colorControls.SetPresetMutationBusy(false);
        }
    }

    private async Task OpenRecentAsync()
    {
        // The owner may receive another command while the dismissed overlay is still being cleaned up.
        if (recentSessionDialog is { } dismissed && !dismissed.Window.IsVisible)
        {
            var generation = host.Controller.State.SessionGeneration;
            await dismissed.Completion;
            if (!IsWorkspaceSwitchCurrent(generation)) return;
        }
        if (!CanSwitchWorkspace()) return;
        switchingWorkspace = true;
        var initial = host.Controller.State;
        TaskCompletionSource? dialogCompletion = null;
        try
        {
            moreMenu.Close();
            moreButton.Focus();
            var sessions = await host.Sessions.ListRecentEntriesAsync(20);
            if (!IsWorkspaceSwitchCurrent(initial.SessionGeneration)) return;
            var dialog = new WorkspaceSessionsWindow(sessions, initial.SessionId);
            dialogCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            recentSessionDialog = (dialog, dialogCompletion.Task);
            var selection = await dialog.ShowInWorkbenchAsync(this);
            if (!IsWorkspaceSwitchCurrent(initial.SessionGeneration)) return;
            if (selection is null)
            {
                moreButton.Focus();
                return;
            }
            // Returning to the open workbench keeps its live edits and jobs.
            if (selection == initial.SessionId && host.Controller.State.Recovery is null
                && sessions.Any(entry => entry.Id == selection && !entry.RequiresRecovery))
            {
                ShowLibrary(false);
                moreButton.Focus();
                return;
            }
            await SettleWorkspaceBeforeSwitchAsync();
            if (!IsWorkspaceSwitchCurrent(initial.SessionGeneration)) return;
            showingExport = false;
            ShowLibrary(false);
            if (!await host.OpenAsync(selection) && !closing && !closed && host.Controller.State.Recovery is null)
                ShowToast(host.Controller.State.ErrorMessage ?? "无法打开工作台", true);
        }
        finally
        {
            recentSessionDialog = null;
            try { FinishWorkspaceSwitch(); }
            finally { dialogCompletion?.SetResult(); }
        }
    }

    private async Task CreateWorkspaceAsync()
    {
        if (!CanSwitchWorkspace()) return;
        switchingWorkspace = true;
        var generation = host.Controller.State.SessionGeneration;
        try
        {
            moreMenu.Close();
            await SettleWorkspaceBeforeSwitchAsync();
            if (!IsWorkspaceSwitchCurrent(generation)) return;
            await host.CreateAsync();
            if (!closing && !closed) { showingExport = false; ShowLibrary(false); }
        }
        finally { FinishWorkspaceSwitch(); }
    }

    private bool CanSwitchWorkspace() => initialized && !switchingWorkspace && !recovering && !closing && !closed && !editingApplied;

    private bool IsWorkspaceSwitchCurrent(long generation) => !recovering && !closing && !closed && !editingApplied
        && host.Controller.State.SessionGeneration == generation;

    private Task SettleWorkspaceBeforeSwitchAsync()
    {
        leavingWorkspace = true;
        applicationContent.IsEnabled = false;
        exportDirectoryRequest++;
        return Task.WhenAll(appliedSession.StopPendingPreviewAsync(), CancelAndSettleWorkspaceJobsAsync());
    }

    private void FinishWorkspaceSwitch()
    {
        switchingWorkspace = false;
        if (!leavingWorkspace) return;
        leavingWorkspace = false;
        if (!closing && !closed) Refresh();
    }

    private async Task ImportAsync()
    {
        if (!initialized || recovering || host.Controller.State.Recovery is not null) return;
        var expected=host.Controller.State;
        await using var selection=await PickWorkspacePhotosAsync("导入图片",true);
        if(selection is null||selection.Sources.Count==0||!IsWorkspaceContextCurrent(expected))return;
        await host.Controller.ImportMediaAsync(selection.Sources);
    }

    private bool CanAcceptPhotoDrop()
    {
        var state = host.Controller.State;
        return initialized && !closed && !closing && !leavingWorkspace && !recovering && !editingApplied
            && !appliedSession.IsBusy && !pickingPhotoFiles && !importingDroppedPhotos && multiFrameCancellation is null && collageCancellation is null
            && state.SessionId is not null && state.Recovery is null && state.Activity != WMWorkspaceActivity.Loading
            && state.TransientEditMode != WMWorkspaceMode.Crop
            && !state.ExportTool.IsBusy && !state.MultiFrameTool.IsBusy && !state.CollageTool.IsBusy;
    }

    private void UpdatePhotoDropEffect(object? sender, DragEventArgs e)
    {
        e.DragEffects = (e.DragEffects & DragDropEffects.Copy) != 0 && CanAcceptPhotoDrop()
            && e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private async void OnPhotoDrop(object? sender, DragEventArgs e)
    {
        UpdatePhotoDropEffect(sender, e);
        if (e.DragEffects == DragDropEffects.None) return;
        e.DragEffects = DragDropEffects.None;
        await RunAsync(async () =>
        {
            // The native data transfer expires when this routed event returns.
            var items = e.DataTransfer.TryGetFiles();
            if (items is not { Length: > 0 }) return;
            if (items.Any(item => item is IStorageFile)) e.DragEffects = DragDropEffects.Copy;
            await ImportFilesAsync(items);
        });
    }

    private async Task ImportFilesAsync(IReadOnlyList<IStorageItem> items)
    {
        await using var selection = new WMNativePhotoSelection(NativePhotoPicker.FromDroppedItems(items));
        if (selection.Sources.Count == 0 || !CanAcceptPhotoDrop()) return;
        importingDroppedPhotos = true;
        try
        {
            await host.Controller.ImportMediaAsync(selection.Sources);
        }
        finally { importingDroppedPhotos = false; }
    }
    private async Task<WMNativePhotoSelection?> PickWorkspacePhotosAsync(string title,bool multiple)
    {
        if(pickingPhotoFiles||closed||closing||!initialized||recovering||host.Controller.State.Recovery is not null)return null;
        pickingPhotoFiles=true;
        try{return new(await photoPickers(title,multiple).PickMultipleAsync());}
        finally{pickingPhotoFiles=false;}
    }
    private bool IsWorkspaceContextCurrent(WMWorkspaceState expected)
    {
        var current = host.Controller.State;
        return !closed && !closing && !leavingWorkspace && !recovering && current.Recovery is null
            && current.SessionId == expected.SessionId && current.SessionGeneration == expected.SessionGeneration;
    }

    private WMTemplateList? FindTemplatePackage(WMWorkspaceState state) =>
        templateLibrary.Library.FindPackage(state.TemplateId, state.TemplateEdit?.LibraryFolder);

    private Task ApplyTemplateAsync() => ApplyTemplateCoreAsync(fromTemplateCard: false);

    private async Task ApplyTemplateCoreAsync(bool fromTemplateCard)
    {
        var requested = selectedTemplate;
        selectedTemplate = null;
        var initial = host.Controller.State;
        if (!initialized || recovering || initial.Recovery is not null || posterRun is { IsCompleted: false }) return;
        var version = ++templateApplicationVersion;
        bool IsCurrentApplication(WMWorkspaceMode mode, bool requireSamePhoto = true)
        {
            var current = host.Controller.State;
            return version == templateApplicationVersion && IsWorkspaceContextCurrent(initial) && current.Mode == mode
                && (!requireSamePhoto || current.CurrentMediaId == initial.CurrentMediaId);
        }
        if (requested is not null)
        {
            var refreshed = await templateLibrary.Library.RefreshTemplateAsync(requested.Path);
            if (!IsCurrentApplication(initial.Mode)) return;
            if (refreshed is null || !string.Equals(refreshed.ID, requested.ID, StringComparison.Ordinal))
            {
                ShowToast("模板已更换或无法读取，请重新选择。", true);
                return;
            }
            requested = refreshed;
        }
        var libraryFolder = requested is null ? null : Path.GetFileName(Path.GetDirectoryName(requested.Path));
        var template = requested?.Canvas ?? getTemplate?.Invoke();
        if (template is null && initial.TemplateEdit is { CanvasJson.Length: > 0 } current)
        {
            template = Global.ReadConfig(current.CanvasJson);
            template.Path = current.DefaultPrimaryPath ?? "";
            libraryFolder = current.LibraryFolder;
        }
        if (template is null && FindTemplatePackage(initial) is { } package)
        {
            template = package.Canvas;
            libraryFolder = Path.GetFileName(Path.GetDirectoryName(package.Path));
        }
        if (template is null) { ShowToast("请先选择模板"); return; }
        await appliedSession.StopPendingPreviewAsync();
        if (!IsCurrentApplication(initial.Mode)) return;
        var edit = WMWorkspaceTemplateEdit.FromCanvas(template, template.Path) with { LibraryFolder = libraryFolder };
        await host.Controller.SetModeAsync(WMWorkspaceMode.Template);
        if (!IsCurrentApplication(WMWorkspaceMode.Template)) return;
        var currentState = host.Controller.State;
        if (currentState.CurrentMediaId is not null)
        {
            var applyScope = fromTemplateCard ? WMApplyScope.Current : currentState.ApplyScope;
            if (!currentState.Media.Any(media => applyScope == WMApplyScope.Current
                    ? media.Id == currentState.CurrentMediaId : media.IsSelected))
            { ShowToast("请先选择图片"); return; }

            if (!template.HasPrimaryImage)
            {
                var canvasJson = edit.CanvasJson!;
                var instance = Global.ReadConfig(canvasJson);
                var primary = WMPosterAssetSlots.EnsurePrimary(instance);
                // Keep repeated applications of the same template on the same render fingerprint.
                primary.Id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canvasJson)).AsSpan(0, 16));
                primary.Fit = WMPosterAssetFit.Contain;
                instance.PosterManifest.PrimaryAssetSlotId = primary.Id;
                instance.ImageProperties.Show = true;
                edit = edit with { CanvasJson = Global.CanvasSerialize(instance) };
            }

            if (fromTemplateCard) host.Controller.SetApplyScope(applyScope);
            await host.Controller.PreviewTemplateAsync(edit, applyScope,
                requiredGeneration: initial.SessionGeneration, requiredMediaId: initial.CurrentMediaId);
            if (!IsCurrentApplication(WMWorkspaceMode.Template) || !ReferenceEquals(host.Controller.State.TemplateEdit, edit)) return;
            ThrowWorkspaceError(); Refresh();
            return;
        }

        var slots = WMPosterAssetSlots.OrderedPhotoSlots(template).Count;
        await using var selection = slots > 0 ? await PickWorkspacePhotosAsync("选择海报照片", true) : new WMNativePhotoSelection([]);
        if (selection is null || !IsCurrentApplication(WMWorkspaceMode.Template) || slots > 0 && selection.Sources.Count == 0) return;
        if (slots > 1 && selection.Sources.Count > slots)
        { ShowToast($"该海报最多选择 {slots} 张照片。", true); return; }
        if (slots > 1 && selection.Sources.Count > 0
            && !await ConfirmPosterPhotoOrderAsync(selection, slots)) return;
        if (!IsCurrentApplication(WMWorkspaceMode.Template)) return;
        if (!await StartPosterAsync(edit, selection.Sources)) return;
        // A successful poster changes the current photo to the generated output.
        if (!IsCurrentApplication(WMWorkspaceMode.Template, requireSamePhoto: false)) return;
        showingExport = true;
        ThrowWorkspaceError(); Refresh();
        if (!host.Controller.State.HasTransientEdits) ShowToast("海报已生成");
    }

    private Task<bool> StartPosterAsync(WMWorkspaceTemplateEdit edit, IReadOnlyList<IWMPhotoImportSource> sources)
    {
        if (posterRun is { IsCompleted: false }) return Task.FromResult(false);
        return posterRun = GeneratePosterAsync(edit, sources, host.Controller.State);
    }

    private async Task<bool> GeneratePosterAsync(WMWorkspaceTemplateEdit edit, IReadOnlyList<IWMPhotoImportSource> sources,
        WMWorkspaceState expected)
    {
        using var cancellation = new CancellationTokenSource();
        posterCancellation = cancellation;
        try
        {
            var results = await host.Controller.ApplyPosterAsync(edit, sources, imagesFirst: false, cancellation.Token);
            return results.Count > 0 && IsWorkspaceContextCurrent(expected);
        }
        catch (OperationCanceledException)
        {
            if (IsWorkspaceContextCurrent(expected)) ShowToast("海报生成已取消");
            return false;
        }
        catch (Exception) when (!IsWorkspaceContextCurrent(expected)) { return false; }
        finally { posterCancellation = null; }
    }

    private async Task<bool> ConfirmPosterPhotoOrderAsync(WMNativePhotoSelection selection,int slots)
    {
        if(closed||closing||posterAssignmentDialog is not null)return false;
        previewPane.EndComparison();moreMenu.Close();historyMenu.Close();accountButton.Close();
        var dialog=new DesktopPosterPhotoAssignmentDialog(this,applicationContent,selection,slots,photoPickers("替换照片",false));posterAssignmentDialog=dialog;dialog.Form.Notice+=ShowToast;overlayRoot.Children.Add(dialog);
        try{return await dialog.Result&&!closed&&!closing;}
        finally{overlayRoot.Children.Remove(dialog);dialog.Form.Notice-=ShowToast;await dialog.DisposeAsync();if(ReferenceEquals(posterAssignmentDialog,dialog))posterAssignmentDialog=null;}
    }

    private Task CancelWorkspaceJobAsync()
    {
        var state = host.Controller.State;
        if (!state.CanCancel && !state.ActiveJob.CanCancel && !state.MultiFrameTool.IsBusy && !state.CollageTool.IsBusy)
            return Task.CompletedTask;
        if (state.ActiveJob.Kind == WMWorkspaceJobKind.DerivedMedia && posterCancellation is { } poster)
        {
            if (state.ActiveJob.CanCancel) poster.Cancel();
            return Task.CompletedTask;
        }
        var owned = state.CollageTool.IsBusy ? collageCancellation :
            state.MultiFrameTool.IsBusy ? multiFrameCancellation :
            state.ActiveJob.Kind == WMWorkspaceJobKind.Export ? exportCancellation : null;
        if (owned is null) return host.Controller.CancelActiveJobAsync();
        owned.Cancel();
        return Task.CompletedTask;
    }

    private async Task CancelAndSettleWorkspaceJobsAsync()
    {
        // The export reservation may still be in a system picker. Only wait for work
        // that reached the controller, so its terminal checkpoint can use this session.
        var pending = new Task?[] { exportRun, multiFrameRun, collageRun, posterRun };
        exportCancellation?.Cancel();
        multiFrameCancellation?.Cancel();
        collageCancellation?.Cancel();
        posterCancellation?.Cancel();
        host.Controller.CancelCurrentOperation();
        // Each command's event handler owns error reporting.
        await Task.WhenAll(pending.OfType<Task>()).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private Task RunOrCancelCollageAsync()
    {
        if (collageCancellation is { } active)
        {
            active.Cancel();
            return Task.CompletedTask;
        }
        var expected = host.Controller.State;
        if (!CanUseModeSidebar(WMWorkspaceMode.Collage) || expected.ExportTool.IsBusy
            || expected.CollageTool.Draft.OrderedMediaIds.Count < 2) return Task.CompletedTask;
        return collageRun = GenerateCollageAsync(expected);
    }

    private async Task GenerateCollageAsync(WMWorkspaceState expected)
    {
        using var cancellation = new CancellationTokenSource();
        collageCancellation = cancellation;
        try
        {
            Refresh();
            if (expected.TransientEditMode == WMWorkspaceMode.Collage)
                await host.Controller.CommitCollageDraftAsync(cancellation.Token);
            if (!IsWorkspaceContextCurrent(expected)) return;
            await host.Controller.ExecuteCollageAsync(cancellation.Token);
            if (!IsWorkspaceContextCurrent(expected)) return;
            ThrowWorkspaceError();
            ShowToast("拼图已生成");
        }
        catch (OperationCanceledException)
        {
            if (IsWorkspaceContextCurrent(expected)) ShowToast("已取消拼图生成");
        }
        catch (Exception) when (!IsWorkspaceContextCurrent(expected)) { }
        finally
        {
            collageCancellation = null;
            if (!closed && !closing) Refresh();
        }
    }

    private Task StartMultiFrameAsync(bool previewOnly)
    {
        var expected = host.Controller.State;
        if (!CanUseModeSidebar(WMWorkspaceMode.MultiFrame) || expected.ExportTool.IsBusy) return Task.CompletedTask;
        return multiFrameRun = RunMultiFrameAsync(previewOnly, expected);
    }

    private async Task RunMultiFrameAsync(bool previewOnly, WMWorkspaceState expected)
    {
        using var cancellation = new CancellationTokenSource();
        multiFrameCancellation = cancellation;
        try
        {
            if (previewOnly)
            {
                await host.Controller.PreviewMultiFrameAsync(cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                return;
            }

            if (expected.TransientEditMode == WMWorkspaceMode.MultiFrame)
                await host.Controller.CommitMultiFrameDraftAsync(cancellation.Token);
            if (!IsWorkspaceContextCurrent(expected)) return;
            await host.Controller.ExecuteMultiFrameAsync(cancellation.Token);
            if (!IsWorkspaceContextCurrent(expected)) return;
            ThrowWorkspaceError();
            ShowToast("多帧合成已应用");
        }
        catch (OperationCanceledException)
        {
            if (IsWorkspaceContextCurrent(expected))
                ShowToast(previewOnly ? "已取消多帧预览。" : "已取消多帧合成。");
        }
        catch (Exception) when (!IsWorkspaceContextCurrent(expected)) { }
        finally { multiFrameCancellation = null; }
    }

    private async Task ExportAsync(bool retry = false)
    {
        var expected = host.Controller.State;
        if (!initialized || choosingExportDirectory || collageCancellation is not null || !IsWorkspaceContextCurrent(expected)) return;
        if (!retry && exportSettings.IsShowingCancel)
        {
            if (expected.ExportTool.IsBusy) await CancelWorkspaceJobAsync();
            return;
        }
        if (expected.ExportTool.IsBusy || exportCancellation is { IsCancellationRequested: false }) return;
        if (retry && expected.GetRetryableExportMediaIds().Count == 0) return;

        var previous = exportCompletion;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        exportCompletion = completion;
        exportCancellation = cancellation;
        try
        {
            // A retry after cancellation waits for the previous checkpoint to settle.
            if (previous is not null) await previous.Task;
            if (!IsWorkspaceContextCurrent(expected) || cancellation.IsCancellationRequested) return;
            if (host.Controller.State.HasTransientEdits) { ShowToast("请先应用或取消当前调整再导出"); return; }
            var draft = host.Controller.State.ExportTool.Draft;
            if ((draft.Destination == WMExportDestinationKind.SystemPicker || draft.Format == WMExportFormat.Tiff16)
                && string.IsNullOrWhiteSpace(draft.DestinationDirectory) && !await SelectExportDirectoryAsync()) return;
            if (!IsWorkspaceContextCurrent(expected) || cancellation.IsCancellationRequested) return;
            var current = host.Controller.State;
            if (current.HasTransientEdits) { ShowToast("请先应用或取消当前调整再导出"); return; }
            var targets = retry
                ? current.GetRetryableExportMediaIds()
                : current.Media.Where(media => media.IsSelected).Select(media => media.Id).ToArray();
            if (targets.Count == 0)
            {
                if (!retry) ShowToast("请先选择要导出的图片");
                return;
            }
            // Only controller operations must settle before leaving the workspace.
            exportRun = completion.Task;
            if (retry) await host.Controller.RetryFailedExportAsync(cancellation.Token);
            else await host.Controller.StartExportAsync(targets, cancellation.Token);
            if (IsWorkspaceContextCurrent(expected) && !cancellation.IsCancellationRequested
                && host.Controller.State.ErrorMessage is null)
            {
                var results = host.Controller.State.ExportTool.Results;
                if (retry)
                {
                    var attempted = targets.ToHashSet(StringComparer.Ordinal);
                    results = results.Where(result => attempted.Contains(result.MediaId)).ToArray();
                }
                ShowExportCompletion(results);
            }
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(exportCompletion, completion) && IsWorkspaceContextCurrent(expected))
            {
                PresentExportSettings(host.Controller.State);
                ShowToast("已取消导出。");
            }
        }
        catch (Exception error)
        {
            if (IsWorkspaceContextCurrent(expected)) ShowToast(error.Message, true);
        }
        finally
        {
            if (ReferenceEquals(exportRun, completion.Task)) exportRun = null;
            if (ReferenceEquals(exportCompletion, completion))
            {
                exportCancellation = null;
                exportCompletion = null;
            }
            completion.SetResult();
        }
    }

    private void PresentExportSettings(WMWorkspaceState state) => exportSettings.Present(state,
        host.Capabilities.Probe(WMImagingFeature.Png16).IsAvailable,
        host.Capabilities.Probe(WMImagingFeature.Tiff16).IsAvailable);

    private void ShowExportCompletion(IReadOnlyList<WMExportItemResult> result)
    {
        var completed = result.Count(item => item.Status == WMExportItemStatus.Succeeded);
        var failed = result.Count(item => item.Status == WMExportItemStatus.Failed);
        if (completed == 0) { ShowToast(failed > 0 ? $"导出失败，共 {failed} 张未能保存。" : "没有生成可保存的图片。", true); return; }
        var message = failed == 0 ? $"已导出 {completed} 张图片。" : $"已导出 {completed} 张，失败 {failed} 张。";
        if (closing || closed) return;
        var directory = result.Where(item => item.Status == WMExportItemStatus.Succeeded).Select(item => application.External.ResolveContainingFolder(item.DestinationHandle)).FirstOrDefault(path => !string.IsNullOrWhiteSpace(path));
        if (directory is null) ShowToast(message);
        else toast.Show(message, false, "打开目录", () => { _ = RunAsync(async () => { if (!await application.External.RevealFolderAsync(directory)) ShowToast("无法打开导出目录。", true); }); });
    }

    private void ShowToast(string text, bool error = false)
    {
        if (closing || closed) return;
        toast.Show(text, error);
    }
}
