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
using Watermark.Avalonia.Export;
using Watermark.Avalonia.Galleries;
using Watermark.Avalonia.Rendering;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia;

/// <summary>A native presentation of the canonical workspace controller.</summary>
public sealed partial class PhotoWorkspaceWindow : DesktopChromeWindow
{
    private readonly WMNativeWorkspaceHost host;
    private readonly Func<WMCanvas>? getTemplate;
    private readonly WMNativeTemplateLibraryHost templateLibrary;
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
    private readonly NativePreviewBitmapCache templateBitmaps = new(16L * 1024 * 1024, maxEntries: 64);
    private readonly HashSet<string> installedTemplateIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string,bool,IWMPhotoPicker> photoPickers;
    private readonly Func<Task<string[]>> pickGalleryFolders;
    private bool pickingPhotoFiles;
    private bool importingTemplate;
    private Task? templateImport;
    private bool importingDroppedPhotos;
    private bool openingDesigner;
    private const double DefaultMediaPaneWidth = 260;
    private const double CompactMediaPaneWidth = 228;
    private const double MinMediaPaneWidth = 180;
    private const double MaxMediaPaneWidth = 520;
    private readonly Grid workspacePage;
    private readonly Border mediaPaneHost;
    private readonly GridSplitter mediaSplitter;
    private readonly GridSplitter inspectorSplitter;
    private bool mediaPaneVisible = true;
    private double lastExpandedMediaWidth = DefaultMediaPaneWidth;
    private long mediaPaneAnimationGeneration;
    private bool mediaPaneAnimating;
    private bool userResizedMediaColumn;
    private double? resizedInspectorWidth;
    private readonly Grid applicationContent;
    private readonly Grid overlayRoot;
    private DesktopPosterPhotoAssignmentDialog? posterAssignmentDialog;
    private readonly DesktopAuxiliaryShell libraryPage;
    private readonly DesktopMediaStrip mediaPane = new();
    private readonly Grid workspaceInspector;
    private readonly WorkspaceRecoveryControls recoveryControls = new(desktopStyle: true);
    private readonly List<Control> blockedForRecovery = [];
    private bool recovering;
    private bool closeAfterRecovery;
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
    private (string? Session, long Generation, string? Media, bool Restore)? heldComparison;
    private readonly NativeToast toast = new();
    private readonly DesktopImportProgressOverlay importProgressOverlay = new();
    private readonly NativeSelect scope = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button cancel;
    private readonly MenuItem compare;
    private readonly MenuItem removeMedia;
    private readonly TemplateCanvas appliedCanvas = new()
    {
        IsVisible = false, DesktopDesignerViewport = true,
        StageBackground = Brushes.Transparent, ShowStageGrid = false, ShowEmptyContainerWireframes = false
    };
    private readonly TemplateInspector appliedInspector = new() { EditDefaultPrimary = false, WatermarkToolsOnly = true, CanvasImageActions = true };
    private readonly DesignerLayerTree appliedLayers = new(showAddMenu: false);
    private readonly TemplateComponentPalette appliedComponents;
    private readonly DesktopCollageSidebar collageSidebar = new() { IsVisible = false };
    private readonly Border collageSidebarHost = new();
    private readonly TemplateLayoutPanel appliedLayout;
    private readonly WMNativeAppliedTemplateSession appliedSession;
    private readonly ComponentDesignHost appliedDesignHost = new();
    private WMTemplateEditorState? appliedDesignPresentedEditor;
    private CancellationTokenSource? appliedProxyCts;
    private WMPreTemplateProxy? appliedProxy;
    private string? appliedProxyKey;
    public WMComponentDesignEngine AppliedDesignEngine => appliedDesignHost.Engine;
    private readonly Border appliedSettings;
    private readonly Border directTemplateHeader;
    private readonly TextBlock directTemplateTitle;
    private readonly Button directTemplateBack;
    private readonly DesktopAppliedTemplateFooter appliedFooter;
    private bool appliedLayoutActive;
    private bool syncingWorkspaceScope;
    private bool editingApplied;
    private readonly Border watermarkActions;
    private readonly Border exportFrame;
    private DesktopExportDialog? exportDialog;
    private readonly Button emptyPreview;
    private readonly List<Control> blockedWhileApplying = [];
    private readonly NativePreviewBitmapCache thumbnails = new(24L * 1024 * 1024, maxEntries: 192);
    private long previewSessionGeneration = -1;
    private readonly NativePreviewBitmapCache previewPixels = new();
    private NativePreviewBitmapCache.Lease? displayedPixels;
    private Bitmap? displayed;
    private string? displayedUrl;
    private string? mediaSignature;
    private string? lastError;
    private int refreshQueued;
    private bool initialized;
    private readonly bool ephemeralSession;
    private bool closing;
    private bool closed;

    private sealed record Option<T>(T Value, string Label) { public override string ToString() => Label; }

    public PhotoWorkspaceWindow(Func<WMCanvas>? getTemplate = null, string? workingRoot = null, string? libraryRoot = null,
        IWMAccountService? accounts = null, IWMTemplateMarketplaceService? marketplace = null,
        NativeApplicationServices? applicationServices = null, NativeDiagnosticsServices? diagnosticsServices = null,
        IWMAdminDashboardService? adminDashboard = null, Func<string, CancellationToken, Task<Bitmap?>>? commonImageLoader = null,
        IWMExportSink? exportSink = null,
        Func<string,bool,IWMPhotoPicker>? photoPickerFactory = null, Func<Task<string[]>>? galleryFolderPicker = null,
        IExternalStorageService? externalStorage = null, Func<string?, string, Task<string?>>? externalFolderPicker = null,
        Func<string?, string, Task<string[]>>? externalFoldersPicker = null)
    {
        imageToolExportSink = exportSink;
        var galleriesRoot = Path.Combine(workingRoot ?? NativeApplicationPaths.DataRoot, "Galleries");
        this.externalFolderPicker = externalFolderPicker;
        this.externalFoldersPicker = externalFoldersPicker;
        this.externalStorage = externalStorage ?? new ExternalStorageService();
        volumeTimer.Tick += async (_, _) => await RunAsync(() => RefreshVolumesAsync(), allowWhileEditing: true);
        galleryCatalog = new(galleriesRoot);
        var galleryCache = Path.Combine(workingRoot ?? NativeApplicationPaths.DataRoot, "Cache", WMCacheMaintenanceService.GalleryThumbnailsFolder);
        galleryThumbnailStore = new(galleryCache);
        photoMetadata = new(Path.Combine(galleryCache, "metadata-v1.json"));
        browserStore = new(galleriesRoot);
        ephemeralSession = workingRoot is null;
        pickGalleryFolders = galleryFolderPicker ?? PickGalleryFoldersAsync;
        photoPickers=photoPickerFactory??((title,multiple)=>NativePhotoPicker.ForWindow(this,title,multiple));
        this.commonImageLoader = commonImageLoader;
        this.getTemplate = getTemplate;
        // Child editors close asynchronously after their save/discard decision. Own the
        // sequence here instead of Avalonia's synchronous child-first close traversal.
        ClosingBehavior = WindowClosingBehavior.OwnerWindowOnly;
        host = new WMNativeWorkspaceHost(workingRoot ?? Path.Combine(NativeApplicationPaths.DataRoot, "workspaces"),
            exportSink: exportSink,
            watermarkOnly: true,
            traceStore: workingRoot is null ? new WMWorkspaceTraceStore(Path.Combine(NativeApplicationPaths.DataRoot, "Cache", "diagnostics")) : null);
        diagnosticsPage = new DiagnosticsControls(diagnosticsServices ?? new(host.Diagnostics, host.Traces, new NativeDiagnosticReportExporter(this)), showBackButton: false);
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
            var wasReady = HasCurrentAppliedDesign;
            appliedDesignPresentedEditor = appliedCanvas.Editor;
            UpdateAppliedGeometryAvailability();
            appliedCanvas.InvalidateVisual();
            if (!wasReady && HasCurrentAppliedDesign) Refresh();
        };
        appliedDesignHost.Failed += error => Dispatcher.UIThread.Post(() =>
        {
            if (closed || closing) return;
            appliedCanvas.EndFailedPresentation();
            ShowToast(error, true);
        });
        templateLibrary = new WMNativeTemplateLibraryHost(libraryRoot ?? (workingRoot is null ? NativeApplicationPaths.DataRoot : Path.Combine(workingRoot, "native-resources")),
            previewsOnDemand: true);
        this.accounts = accounts ?? new WMAccountService(new APIHelper(), NativeDesktopIdentity.Key);
        var adminService = adminDashboard ?? new WMAdminDashboardService(new APIHelper(), this.accounts);
        adminPage = new AdminDashboardControls(adminService, showClose: false) { LayoutViewportWidth = () => Math.Max(0, ClientSize.Width) };
        adminDashboardOwner = DashboardOwner(this.accounts.State);
        adminDashboardPermission = adminPage.Session.IsAuthorized ? 1 : 0;
        adminPage.Notice += ShowToast; adminPage.ReturnRequested += () => { ShowLibrary(false); return Task.CompletedTask; };
        adminMenu = MoreCommand("运营看板", "squares-four", ShowAdminAsync);
        application = applicationServices ?? NativeApplicationServices.Create(this, this.accounts, host.Sessions,
            () => exportDialog is { IsVisible: true } dialog ? dialog : this);
        if (application.Membership is WMAppleStoreMembership store && this.accounts is WMAccountService storeAccount)
        {
            store.BindAccount(storeAccount);
            Activated += (_, _) => store.ScheduleRefresh();
            store.ScheduleRefresh();
        }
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
        marketPage.FavoritesRequested += ShowMarketFavoritesAsync;
        marketPage.BrowseMarketRequested += ShowMarketAsync;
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
        Title = OperatingSystem.IsWindows() ? "Litograph" : "轻影 / Watermark";
        Width = 1280; Height = 850; MinWidth = 900; MinHeight = 600;
        var root = applicationContent = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("260,1,*")
        };
        root.ColumnDefinitions[0].MinWidth = MinMediaPaneWidth;
        root.ColumnDefinitions[0].MaxWidth = MaxMediaPaneWidth;
        root.ColumnDefinitions[2].MinWidth = 420;

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        compare = MoreCommand("对比原图", "images", TogglePinnedComparisonAsync);
        compare.ToggleType = MenuItemToggleType.CheckBox;
        removeMedia = MoreCommand("移除选中图片", "trash", RemoveSelectedMediaAsync);
        cancel = ToolbarCommand("stop-circle", "取消任务", CancelWorkspaceJobAsync);
        cancel.IsVisible = false;
        galleryReturn = ToolbarCommand("images", "返回图库", ReturnToGalleryAsync);
        AutomationProperties.SetAutomationId(galleryReturn, "desktop-return-to-gallery");
        galleryReturn.IsVisible = false;
        actions.Children.Add(galleryReturn);
        actions.Children.Add(cancel);

        var exportButton = ToolbarCommand("export", "导出", () => OpenExportDialogAsync(), primary: true);
        exportFrame = new Border
        {
            Child = exportButton, CornerRadius = StudioTheme.RadiusInteraction, Background = Brushes.Transparent,
            Classes = { "workspace-toolbar-export" }
        };
        actions.Children.Add(exportFrame);
        blockedForRecovery.Add(exportFrame);

        actions.Children.Add(CreateUpdateAvailableControl());
        blockedForRecovery.Add(updateAvailableFrame);
        blockedWhileApplying.Add(updateAvailableFrame);
        application.Updates.Changed += OnUpdateStateChanged;
        SyncUpdateIndicator();

        accountButton = new DesktopAccountMenu(commonImageLoader)
        {
            Margin = new Thickness(2, 0, 0, 0),
            Execute = (action, snapshot) => RunAsync(() => ExecuteAccountActionAsync(action, snapshot))
        };
        actions.Children.Add(accountButton);
        this.accounts.Changed += OnAccountChanged;

        TitleBarContent = CreateTitleBarMenuBar(actions);
        blockedForRecovery.AddRange(titleBarMenuButtons);
        blockedWhileApplying.AddRange(titleBarMenuButtons);
        blockedWhileApplying.Add(accountButton);

        workspacePage = new Grid { ColumnDefinitions = new ColumnDefinitions("*,0,0"), ClipToBounds = true };
        workspacePage.ColumnDefinitions[0].MinWidth = 300;
        workspacePage.ColumnDefinitions[2].MaxWidth = 520;
        AutomationProperties.SetAutomationId(workspacePage, "desktop-workspace");

        mediaPaneHost = new Border { ClipToBounds = true, Child = galleryPane = CreateGalleryPane() };
        root.Children.Add(mediaPaneHost);
        mediaSplitter = CreateLayoutSplitter("workspace-media-splitter", () =>
        {
            userResizedMediaColumn = true;
            if (applicationContent.ColumnDefinitions[0].Width.Value >= MinMediaPaneWidth)
                lastExpandedMediaWidth = applicationContent.ColumnDefinitions[0].Width.Value;
        });
        root.Children.Add(At(mediaSplitter, 1));

        ConfigurePhotoBrowser();
        ConfigurePhotoViewerAndGallery();
        mediaPane.ImportRequested += async () => await RunAsync(ImportAsync);
        mediaPane.Selected += async id => await RunAsync(() => SelectAssetAsync(id));
        mediaPane.Toggled += async id => await RunAsync(() => ToggleAssetAsync(id));
        mediaPane.BoxSelected += async ids => await RunAsync(() => SetVisiblePhotoSelectionAsync(ids));
        mediaPane.SelectAllRequested += async () => await RunAsync(() => SetAllMediaSelectionAsync(true));
        mediaPane.ClearSelectionRequested += async () => await RunAsync(() => SetAllMediaSelectionAsync(false));
        mediaPane.RemoveSelectedRequested += async () => await RunAsync(RemoveSelectedMediaAsync);
        mediaPane.Activated += id => OpenPhotoViewer(id);
        mediaPane.CreateMediaCommands = id => ShowingGalleryFiles ? CreateGalleryCommands(id) : CreateAssetCommands(id);
        mediaPane.MenuClosed += HideAssetHover;
        var stage = workspaceStage = new Grid { Background = StudioTheme.WorkspaceStage, ClipToBounds = true };
        appliedLayout = new TemplateLayoutPanel(workbench: true)
        {
            GetFrame = () => appliedCanvas.CurrentFrame,
            ReportError = message => ShowToast(message, true)
        };
        previewPane = new DesktopPreviewControls(preview, null, appliedCanvas); emptyPreview = previewPane.EmptyImportButton; caption = previewPane.EmptyCaption;
        previewPane.ImportRequested += async () => await RunAsync(ImportAsync);
        previewPane.ComparisonRequested += async active => await HoldComparisonAsync(active);
        previewPane.ExifRequested += async () => await RunAsync(ShowPhotoMetadataAsync);
        previewPane.DesignTemplateRequested += async () => await RunAsync(EditCurrentPhotoTemplateAsync);
        stage.Children.Add(previewPane);
        collagePhotos = new CollagePhotoPicker(() => ActiveTemplateEditor, () => CanEditApplied, photoPickers,
            busy => { editingApplied = busy; if (!closed) Refresh(); }, ShowToast);
        appliedComponents = new TemplateComponentPalette(appliedLayers, appliedLayout) { IsVisible = false };
        appliedComponents.AddRequested = type => RunAsync(() => AddAppliedLayerAsync(type, parent: null));
        appliedComponents.Expanded += () =>
        {
            appliedLayers.Present(ActiveTemplateEditor);
            appliedLayout.Display(ActiveTemplateEditor);
            if (tourOverlay.IsActive) DismissTour();
        };
        appliedComponents.Collapsed += () =>
        {
            appliedLayout.CloseEditors();
            appliedLayout.Display(null);
        };
        appliedComponents.ReportError = message => ShowToast(message, true);
        collageSidebar.AddRequested = type => RunAsync(() => AddAppliedLayerAsync(type, parent: null));
        collageSidebar.PresetRequested = preset => RunAsync(() => ApplyCollagePresetAsync(preset));
        collageSidebar.BatchPickRequested = () => RunAsync(() => collagePhotos.PickAsync());
        collageSidebar.ReportError = message => ShowToast(message, true);
        canvasPhotoActionsBar = CreateCanvasPhotoActionsBar(out canvasPhotoActions);
        stage.Children.Add(canvasPhotoActionsBar);
        stage.Children.Add(appliedComponents);
        stage.Children.Add(recoveryControls);
        recoveryControls.RecoveryRequested += async request => await RunAsync(() => RecoverWorkspaceAsync(request));
        var stageHost = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ClipToBounds = true };
        stageHost.Children.Add(collageSidebarHost);
        stageHost.Children.Add(At(stage, 1));
        workspacePage.Children.Add(stageHost);
        inspectorSplitter = CreateLayoutSplitter("workspace-inspector-splitter",
            () => resizedInspectorWidth = workspacePage.ColumnDefinitions[2].Width.Value);
        workspacePage.Children.Add(At(inspectorSplitter, 1));
        var work = workspaceInspector = new Grid { Background = StudioTheme.CardSurface }; workspacePage.Children.Add(At(work, 2));
        root.Children.Add(At(workspacePage, 2));
        libraryPage = new DesktopAuxiliaryShell(() => ShowLibrary(false), section => _ = RunAsync(() => NavigateAuxiliaryAsync(section)), showEmbeddedToolbar: false) { IsVisible = false };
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
        Grid.SetColumn(libraryPage, 0);
        Grid.SetColumnSpan(libraryPage, 3);
        root.Children.Add(libraryPage);
        assetHoverPanel = CreateAssetHoverPanel();
        root.Children.Add(At(assetHoverLayer, 2));
        RefreshAccount();
        ConfigureLibrary(templatePage);
        ConfigureTemplateDrop();
        var templateOptions = new StackPanel { Spacing = 8 };
        scope.ItemsSource = new[] { new Option<WMApplyScope>(WMApplyScope.Selected, "选中图片"), new Option<WMApplyScope>(WMApplyScope.Current, "当前图片") };
        scope.SelectedIndex = 0; AutomationProperties.SetName(scope, "应用范围"); templateOptions.Children.Add(scope);
        scope.SelectionChanged += (_, _) => { if (!syncingWorkspaceScope) host.Controller.SetApplyScope(ApplyScope); };
        var templateCommands = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        templateCommands.Children.Add(Command("pencil", "应用编辑器模板", ApplyTemplateAsync));
        templateCommands.Children.Add(At(Command("x", "移除水印", () => host.Controller.CommitTemplateAsync(new(null, null), ApplyScope)), 1));
        templateOptions.Children.Add(templateCommands);
        watermarkActions = new Border
        {
            Padding = new Thickness(12), Background = StudioTheme.PanelSurface, BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 1, 0, 0), Child = templateOptions,
            VerticalAlignment = VerticalAlignment.Bottom, IsVisible = false
        };
        work.Children.Add(watermarkActions);
        appliedFooter = new DesktopAppliedTemplateFooter();

        var directIcon = new PhosphorIcon("pencil") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(directIcon, StudioTheme.InkSecondary);
        directTemplateTitle = new TextBlock
        {
            Text = "模板源文件编辑",
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkPrimary,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var directBack = directTemplateBack = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 3,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new PhosphorIcon("arrow-left") { Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = "返回", FontSize = 11, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center }
                }
            },
            Height = 24,
            MinHeight = 24,
            MinWidth = 46,
            Padding = new Thickness(7, 0),
            CornerRadius = StudioTheme.RadiusSm,
            Classes = { "ghost" },
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(directBack, "direct-template-exit-top");
        AutomationProperties.SetName(directBack, "退出模板编辑");
        directBack.Click += async (_, _) => await RunAsync(ExitDirectTemplateAsync);
        var directHeaderGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 7 };
        directHeaderGrid.Children.Add(directIcon);
        Grid.SetColumn(directTemplateTitle, 1);
        directHeaderGrid.Children.Add(directTemplateTitle);
        Grid.SetColumn(directBack, 2);
        directHeaderGrid.Children.Add(directBack);
        directTemplateHeader = new Border
        {
            Margin = new Thickness(0),
            Padding = new Thickness(12, 8),
            Background = StudioTheme.SubtleSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            IsVisible = false,
            Child = directHeaderGrid
        };
        AutomationProperties.SetAutomationId(directTemplateHeader, "direct-template-header");

        Grid.SetRow(appliedInspector, 1);
        Grid.SetRow(appliedFooter, 2);
        appliedSettings = new Border
        {
            Background = StudioTheme.CardSurface, BorderThickness = default,
            IsVisible = false, ClipToBounds = true,
            Child = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { directTemplateHeader, appliedInspector, appliedFooter } }
        };
        AutomationProperties.SetAutomationId(appliedSettings, "applied-inspector");
        work.Children.Add(appliedSettings);
        appliedFooter.ScopeChanged += host.Controller.SetApplyScope;
        appliedFooter.CancelRequested += async () => await RunAsync(() => IsEditingLibraryTemplate ? ExitDirectTemplateAsync() : appliedSession.DiscardAsync());
        appliedFooter.SaveTemplateRequested += async () => await RunAsync(() => IsEditingLibraryTemplate ? SaveDirectTemplateAsCopyAsync() : SaveCurrentPhotoTemplateAsync());
        appliedFooter.ApplyRequested += async () => await RunAsync(SaveActiveTemplateAsync);
        appliedInspector.PrimarySourceSize = () => directTemplateEditor is null && host.Controller.State.CurrentMedia?.Artifact is { } source ? (source.Width, source.Height) : null;
        appliedLayout.PrimarySourceSize = appliedInspector.PrimarySourceSize;
        appliedInspector.GetFrame = () => appliedCanvas.CurrentFrame; appliedInspector.ReportError = error => ShowToast(error, true);
        appliedInspector.PickResourceAsync = PickInspectorResourceAsync;
        appliedInspector.DuplicateRequested = DuplicateAppliedLayer;
        appliedInspector.DeleteRequested = id => RunAsync(() => DeleteAppliedLayerAsync(id));
        appliedInspector.EditTextContentRequested = id => RunAsync(() => EditAppliedTextAsync(id));
        appliedInspector.EditAssetRequested = OpenAppliedAssetEditor;
        appliedInspector.PickCollagePhotoRequested = id => RunAsync(() => collagePhotos.PickAsync(id));
        appliedLayers.PickCollagePhotosRequested = collagePhotos.PickAsync;
        appliedLayers.AddRequested = (type, parent) => AddAppliedLayerAsync(type, parent);
        appliedLayers.ComponentDropRequested = (type, parent, index) => RunAsync(() => AddAppliedLayerAsync(type, parent, insertionIndex: index));
        appliedCanvas.ComponentDropRequested = (type, position) => RunAsync(() => AddAppliedLayerAsync(type, parent: null, canvasPositionPercent: position));
        appliedLayers.GetFrame = () => appliedCanvas.CurrentFrame;
        appliedLayers.Failed += message => ShowToast(message, true);
        appliedLayers.BusyChanged += Refresh;
        appliedCanvas.CanvasContextRequested += (_, _) =>
        {
            if (appliedComponents.IsEffectivelyVisible && appliedLayout.IsEffectivelyEnabled) appliedComponents.ExpandPinned();
        };
        appliedCanvas.PickCollagePhotoRequested += id => _ = collagePhotos.PickAsync(id);
        appliedCanvas.EditTextRequested += async id => await RunAsync(() => EditAppliedTextAsync(id));
        appliedCanvas.EditAssetRequested += id =>
        {
            if (ActiveTemplateEditor is { } editor && WMControlTree.Find(editor.Draft, id) is { } node)
                OpenAppliedAssetEditor(node);
        };
        appliedCanvas.RenameRequested += _ => appliedInspector.FocusName();
        appliedCanvas.DeleteRequested += async id => await RunAsync(() => DeleteAppliedLayerAsync(id));
        appliedCanvas.SaveRequested += async () => await RunAsync(SaveActiveTemplateAsync);
        overlayRoot = new Grid(); overlayRoot.Children.Add(root);
        overlayRoot.Children.Add(photoViewerOverlay);
        overlayRoot.Children.Add(quickLookOverlay);
        overlayRoot.Children.Add(importProgressOverlay);
        overlayRoot.Children.Add(tourOverlay);
        overlayRoot.Children.Add(toast); Content = overlayRoot;
        AttachToast(toast);
        appliedLayers.ConfirmDeleteAsync = (name, count) =>
            DesktopLayerDeleteDialog.ConfirmAsync(this, ModalOverlayHost, applicationContent, name, count, fromInspector: false);
        host.Controller.Changed += OnStateChanged;
        Deactivated += (_, _) => { previewPane.EndComparison(); HideAssetHover(); };
        workspacePage.PropertyChanged += (_, args) =>
        {
            if (args.Property != IsVisibleProperty || workspacePage.IsVisible) return;
            previewPane.EndComparison();
            appliedComponents.Reset();
        };
        KeyDown += HandleWorkspaceShortcut;
        templateLibrary.Library.Changed += OnLibraryChanged;
        SizeChanged += (_, _) => UpdateWorkspaceColumns(Bounds.Width);
        ApplyGalleryLayout();
        Opened += async (_, _) => await RunAsync(() => InitializeWorkbenchAsync(workingRoot is null));
        Closing += async (_, e) =>
        {
            preferencesPage.CancelUpdateDownload();
            CloseTitleBarMenus();
            StopMediaPaneAnimation();
            mediaPane.CloseMenus();
            HideAssetHover();
            accountButton.Close();
            if (closed) return;
            e.Cancel = true;
            if (closing || editingApplied) return;
            if (externalDialog is not null || galleryNameOpen || galleryManager is { IsOpen: true } || choosingImportGallery || confirmationDialog is { IsOpen: true }) return;
            if (OwnedWindows.FirstOrDefault(dialog => dialog.IsVisible &&
                dialog is NativeDialogs.DesktopConfirmationWindow) is { } nativeModal)
            {
                nativeModal.Activate();
                return;
            }
            if (recovering)
            {
                closeAfterRecovery = true;
                return;
            }
            if (exportDialog is { IsVisible: true } activeExport)
            {
                activeExport.Activate();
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
            if (directTemplateExitDialog is { IsOpen: true } activeDirectExit)
            {
                activeDirectExit.KeepFocus();
                return;
            }
            if (directTemplateEditor is not null && !await ConfirmCloseDirectTemplateEditorAsync()) return;
            DismissTour();
            closing = true;
            try
            {
                await LeaveImageToolAsync();
                await CancelAndSettleWorkspaceJobsAsync();
                if(posterAssignmentDialog is{} assigning)await assigning.DisposeAsync();
                if (membershipDialog is { } membershipEnding) await membershipEnding.DisposeAsync();
                if (OwnedWindows.FirstOrDefault(dialog => dialog is not MainWindow && dialog.IsVisible) is { } childDialog) { childDialog.Activate(); return; }
                foreach (var commonImage in commonImageDialogs.ToArray()) await commonImage.DisposeAsync();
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
                CloseAppliedAssetEditor();
                await appliedAssetDisposal;
                templatePage.ClearCards();
                enrichment?.Cancel(); detailsLoad?.Cancel();
                details.Clear(); detailsPixels?.Dispose(); detailsPixels = null;
                volumeTimer.Stop();
                externalCopy?.Cancel();
                await browserSave;
                ClosePhotoOverlays();
                galleryLoad?.Cancel();
                ClearGalleryOverviewPreviews();
                mediaPane.ClearThumbnails();
                galleryThumbnails.Dispose();
                Content = null;
                importProgressOverlay.Dispose();
                previewPane.Dispose();
                await diagnosticsPage.DisposeAsync();
                await adminPage.DisposeAsync();
                collagePhotos.ReleaseFiles(); appliedLayout.Dispose(); await appliedSession.DisposeAsync(); appliedLayers.Dispose(); appliedInspector.Dispose(); appliedCanvas.Dispose();
                this.accounts.Changed -= OnAccountChanged; application.Updates.Changed -= OnUpdateStateChanged; StopPeriodicUpdateCheck(); await marketPage.DisposeAsync();
                if (ephemeralSession)
                {
                    try { await host.Controller.DiscardAsync(); }
                    catch { }
                }
                await host.DisposeAsync();
                templateLibrary.Library.Changed -= OnLibraryChanged;
                await templateLibrary.DisposeAsync();
                templateBitmaps.Dispose();
                host.Controller.Changed -= OnStateChanged;
                DetachAppliedDesignHost(clearCanvas: false);
                appliedDesignHost.Dispose();
                displayedPixels?.Dispose(); displayedPixels = null; displayed = null; previewPixels.Dispose();
                thumbnails.Dispose();
                toast.Dispose(); closed = true; Dispatcher.UIThread.Post(Close);
            }
            finally { closing = false; }
        };
        DragDrop.SetAllowDrop(stage, true);
        stage.AddHandler(DragDrop.DragEnterEvent, UpdatePhotoDropEffect);
        stage.AddHandler(DragDrop.DragOverEvent, UpdatePhotoDropEffect);
        stage.AddHandler(DragDrop.DropEvent, OnPhotoDrop);
        DragDrop.SetAllowDrop(mediaPane, true);
        mediaPane.AddHandler(DragDrop.DragEnterEvent, UpdatePhotoDropEffect);
        mediaPane.AddHandler(DragDrop.DragOverEvent, UpdatePhotoDropEffect);
        mediaPane.AddHandler(DragDrop.DropEvent, OnPhotoDrop);
    }

    private Grid ModalOverlayHost => GetModalOverlayHost(overlayRoot);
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

    private async Task SelectWorkspacePhotoAsync(string id)
    {
        var state = host.Controller.State;
        if (!CanUseAssetCommands(state) || !state.Media.Any(item => item.Id == id)) return;
        if (IsEditingLibraryTemplate && !await ConfirmCloseDirectTemplateEditorAsync()) return;
        state = host.Controller.State;
        if (!CanUseAssetCommands(state) || !state.Media.Any(item => item.Id == id)) return;
        if (state.CurrentMediaId != id && appliedSession.HasEdits
            && !await ConfirmAsync("切换素材", "当前水印有未应用的调整。切换图片并放弃这些调整？", warning: true)) return;
        var current = host.Controller.State;
        if (!IsWorkspaceContextCurrent(state) || !CanUseAssetCommands(current) || current.CurrentMediaId != state.CurrentMediaId
            || !current.Media.Any(item => item.Id == id)) return;

        HideAssetHover();
        if (libraryPage.IsVisible) ShowLibrary(false);
        if (state.CurrentMediaId == id)
        {
            NotifyTourPhotoSelected();
            return;
        }
        templateApplicationVersion++;
        await host.Controller.SelectMediaAsync(id);
        NotifyTourPhotoSelected();
    }

    private void ConfigureLibrary(TemplateLibraryControls control)
    {
        control.OpenLibraryRequested += () => ShowLibrary(true);
        control.OpenMarketRequested += async () => await RunAsync(ShowMarketAsync);
        control.RefreshRequested += async () => await RunAsync(() => templateLibrary.Library.RefreshChangedAsync());
        control.CreateRequested += async () => await RunAsync(control.Category == WMTemplateKind.Collage
            ? () => OpenCollageDesignerAsync(null, use: false) : StartNewTemplateFlowAsync);
        control.PickCollagePhotosRequested += async item => await RunAsync(() => OpenCollageDesignerAsync(item, use: true, pickFirst: true));
        control.EditRequested += async item => await RunAsync(() => item.Canvas.PosterManifest.Kind == WMTemplateKind.Collage
            ? OpenCollageDesignerAsync(item, use: false) : OpenLibraryTemplateEditorAsync(item.ID, item.Path));
        control.DeleteRequested += async item => await RunAsync(() => DeleteTemplateAsync(item));
        control.UploadRequested += async item => await RunAsync(() => UploadTemplateAsync(item));
        control.UndoDeleteRequested += async () => await RunAsync(UndoDeleteTemplateAsync);
        control.ApplyRequested += async item => await RunAsync(async () =>
        {
            if (item.Canvas.PosterManifest.Kind == WMTemplateKind.Collage)
            {
                await OpenCollageDesignerAsync(item, use: true);
                return;
            }
            if (libraryPage.IsVisible) ShowLibrary(false);
            await ApplyTemplateCoreAsync(fromTemplateCard: true, requested: item);
        });
    }

    private async Task OpenMembershipAsync()
    {
        if (closed || closing) return;
        if (application.Membership is not IWMStoreMembership && !accounts.State.IsAuthenticated)
        {
            await OpenAccountAsync(NativeAccountMode.Login);
            if (!accounts.State.IsAuthenticated) return;
        }
        if (closed || closing) return;
        if (membershipDialog is { } existing)
        {
            existing.KeepFocus();
            return;
        }
        CloseTitleBarMenus();
        accountButton.Close();
        previewPane.EndComparison();
        var form = new DesktopMembershipForm(application.Membership, accounts, application.External);
        var dialog = new DesktopMembershipDialog(this, applicationContent, form);
        membershipDialog = dialog;
        var loginRequested = false;
        form.LoginRequested += () => loginRequested = true;
        form.Notice += ShowToast;
        var modalHost = ModalOverlayHost;
        var toastOrder = toast.ZIndex;
        toast.ZIndex = Math.Max(1, toast.ZIndex);
        modalHost.Children.Add(dialog);
        try { await dialog.Result; }
        finally
        {
            modalHost.Children.Remove(dialog);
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
            case DesktopAccountAction.Refresh:
                await accounts.RefreshAsync();
                if (!closed && !closing && accounts.State.IsAuthenticated && accounts.State.UserId == snapshot.UserId)
                    ShowToast("账户信息已刷新");
                break;
            case DesktopAccountAction.ChangePassword: await OpenAccountAsync(NativeAccountMode.ChangePassword); break;
            case DesktopAccountAction.Settings: await ShowPreferencesAsync(); break;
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
        CloseTitleBarMenus();
        accountButton.Close();
        previewPane.EndComparison();
        var form = new DesktopAccountForm(accounts, ConfirmWarningOnUiAsync, application.External.OpenUrlAsync, mode);
        var dialog = new DesktopAccountDialog(this, applicationContent, form);
        accountDialog = dialog;
        form.Notice += ShowToast;
        var modalHost = ModalOverlayHost;
        var toastOrder = toast.ZIndex;
        toast.ZIndex = Math.Max(1, toast.ZIndex);
        modalHost.Children.Add(dialog);
        try { await dialog.Result; }
        finally
        {
            modalHost.Children.Remove(dialog);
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
        CloseTitleBarMenus();
        accountButton.Close();
        previewPane.EndComparison();
        var form = new DesktopTemplateUploadForm(marketplace, item);
        var dialog = new DesktopTemplateUploadDialog(this, applicationContent, form);
        templateUploadDialog = dialog;
        form.Notice += ShowToast;
        var modalHost = ModalOverlayHost;
        var toastOrder = toast.ZIndex;
        toast.ZIndex = Math.Max(1, toast.ZIndex);
        modalHost.Children.Add(dialog);
        try { await dialog.Result; }
        finally
        {
            modalHost.Children.Remove(dialog);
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

    public async Task OpenExportDialogAsync(IDesktopExportAdapter? adapterOverride = null)
    {
        if (closed || closing || !initialized || recovering || host.Controller.State.Recovery is not null) return;
        var tool = imageTool;
        if (tool is not null && !tool.CanOpenExport) return;
        if (tool is null && galleryMode && adapterOverride is null)
        {
            var photos = SelectedGalleryPaths();
            if (photos.Length == 0) { ShowToast("请先选择要导出的图片。"); return; }
            var graded = photos.Where(p => GalleryRecipe(p) is not null).ToArray();
            if (graded.Length > 0)
            {
                await OpenImageToolAsync(true, pathsOverride: graded);
                tool = imageTool;
                if (tool?.CanOpenExport != true) return;
            }
            else
            {
                await EditGalleryPhotosAsync(photos);
                if (galleryMode) return;
            }
        }
        if (exportDialog is { } existing)
        {
            if (existing.IsVisible) existing.Activate();
            await existing.Presentation;
            return;
        }
        if (adapterOverride is null && directTemplateEditor is { } designer && designer.Draft.PosterManifest.Kind == WMTemplateKind.Collage)
        {
            if (!CommitAppliedInputs()) return;
            if (!WMCollageTemplate.Frames(designer.Draft).Any(frame => !string.IsNullOrEmpty(frame.Path)))
            { ShowToast("请先为占位框选择照片。"); return; }
            var snapshot = Global.ReadConfig(Global.CanvasSerialize(designer.Draft));
            snapshot.Exif = designer.Draft.Exif.ToDictionary(pair => pair.Key, pair => new Dictionary<string, string>(pair.Value));
            adapterOverride = new CollageDesktopExportAdapter(host, application.External, snapshot);
        }
        else if (IsEditingLibraryTemplate && !await ConfirmCloseDirectTemplateEditorAsync()) return;
        if (closed || closing) return;

        DismissTour();
        CloseTitleBarMenus();
        accountButton.Close();
        previewPane.EndComparison();
        HideAssetHover();
        if (libraryPage.IsVisible) ShowLibrary(false);

        var leases = new Dictionary<string, (string Url, NativePreviewBitmapCache.Lease Lease)>(StringComparer.Ordinal);
        var adapter = adapterOverride ?? tool?.CreateExportAdapter(application.External,
            media => ExportThumbnail(tool.Host, media, leases, useArtifact: !tool.IsColor)) ?? CreateWatermarkExportAdapter(leases);
        try
        {
            await using var dialog = exportDialog = new DesktopExportDialog(adapter);
            dialog.Closed += (_, _) => { if (ReferenceEquals(exportDialog, dialog)) exportDialog = null; };
            if (tool?.GalleryId is { } galleryId) dialog.View.RegisterOutputsAsync = results => RegisterToolOutputsAsync(galleryId, results);
            await dialog.ShowForAsync(this);
        }
        finally
        {
            exportDialog = null;
            foreach (var entry in leases.Values) entry.Lease.Dispose();
            leases.Clear();
            if (!closed && !closing) Refresh();
        }
    }

    private IImage? ExportThumbnail(WMNativeWorkspaceHost source, WMWorkspaceMedia media,
        Dictionary<string, (string Url, NativePreviewBitmapCache.Lease Lease)> leases, bool useArtifact = false)
    {
        if (closing || closed) return null;
        // A cached star trail can differ from the artifact currently published for this media ID.
        var url = useArtifact ? media.Artifact.PreviewPath ?? media.Artifact.FilePath : source.Controller.GetMediaPreviewUrl(media.Id);
        if (string.IsNullOrEmpty(url)) return null;
        if (leases.TryGetValue(media.Id, out var cached) && string.Equals(cached.Url, url, StringComparison.Ordinal))
            return cached.Lease.Bitmap;
        var lease = thumbnails.AcquirePhotoThumbnail(url, () => useArtifact ? File.OpenRead(url) : source.Surfaces.OpenRead(url), mediaPane.ThumbnailPixels);
        if (lease is null) return null;
        if (leases.TryGetValue(media.Id, out var previous)) previous.Lease.Dispose();
        leases[media.Id] = (url, lease);
        return lease.Bitmap;
    }

    private WatermarkDesktopExportAdapter CreateWatermarkExportAdapter(
        Dictionary<string, (string Url, NativePreviewBitmapCache.Lease Lease)> leases) =>
        new(
            host,
            application.External,
            thumbnailProvider: media => ExportThumbnail(host, media, leases),
            hasPendingTemplateEdits: () => appliedSession.HasEdits,
            commitPendingTemplateEditsAsync: async () =>
            {
                if (appliedSession.Editor is null) return false;
                if (!CommitAppliedInputs()) return false;
                await appliedSession.CommitAsync();
                return true;
            });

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
        if (templatePage.IsVisible)
            templatePage.Present(items, null, _ => null, canUndoDelete: undoDeleteToken is not null, thumbnailProvider: Thumbnail,
                previewRequested: templateLibrary.Library.RequestPreview);

        var active = items.Select(item => item.Src).Where(url => !string.IsNullOrEmpty(url)).ToHashSet(StringComparer.Ordinal);
        templateBitmaps.ClearUnused(active.Contains);

        NativePreviewBitmapCache.Lease? Thumbnail(string url) =>
            closing || closed ? null : templateBitmaps.AcquireThumbnail(url, () => templateLibrary.Surfaces.OpenRead(url), 320);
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
            if (cancelled && origin is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && origin.IsAttachedToVisualTree())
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
        templatePage.SetMutationBusy(busy);
    }

    private Task<bool> ConfirmAsync(string title, string text, bool warning = false) =>
        OwnedWindows.LastOrDefault(dialog => dialog is not MainWindow && dialog.IsVisible) is { } owner
            ? NativeDialogs.ConfirmAsync(owner, title, text, warning)
            : PresentConfirmationAsync(title, text, warning);

    private async Task<bool> PresentConfirmationAsync(string title, string text, bool warning)
    {
        if (closing || closed || confirmationDialog is { IsOpen: true }) return false;
        DesktopConfirmDialog? shown = null;
        DesktopConfirmDialog Create(Control background)
        {
            shown = new DesktopConfirmDialog(this, background, title, text, warning);
            confirmationDialog = shown;
            return shown;
        }
        DesktopModalDialog<bool>? parent = templateUploadDialog is { IsOpen: true } upload ? upload
            : accountDialog is { IsOpen: true } account ? account : null;
        try
        {
            if (parent is not null) return await parent.ShowNestedAsync(Create);
            var modalHost = ModalOverlayHost;
            await using var dialog = Create(applicationContent);
            modalHost.Children.Add(dialog);
            try { return await dialog.Result; }
            finally { modalHost.Children.Remove(dialog); }
        }
        finally
        {
            if (ReferenceEquals(confirmationDialog, shown)) confirmationDialog = null;
        }
    }

    private Task SetAllMediaSelectionAsync(bool selected)
    {
        if (!ShowingGalleryFiles && mediaPane.Filter == PhotoFilter.All)
        {
            var state = host.Controller.State;
            return CanUseMediaCommands(state) ? host.Controller.SetAllMediaSelectionAsync(selected, state.SessionGeneration) : Task.CompletedTask;
        }
        return SetVisiblePhotoSelectionAsync(selected ? mediaPane.VisibleRows.Select(row => row.Id).ToArray() : []);
    }

    private Task SetVisiblePhotoSelectionAsync(string[] ids)
    {
        if (ShowingGalleryFiles)
        {
            if (openingGalleryPhotos || !CanUseAssetCommands(host.Controller.State)) return Task.CompletedTask;
            var visible = mediaPane.VisibleRows;
            var selection = checkedPaths.Where(path => !mediaPane.InFilter(path)).ToHashSet(PhotoGalleryCatalog.Paths);
            selection.UnionWith(ids);
            if (!galleryMode && visible.Count > 0)
            {
                var first = currentPath is not null && mediaPane.InFilter(currentPath) ? currentPath : visible[0].Id;
                return EditGalleryPhotosAsync([first], selection: selection.ToArray());
            }
            checkedPaths.Clear();
            checkedPaths.UnionWith(selection);
            PresentGalleryFiles();
            return RememberChecksAsync();
        }
        var state = host.Controller.State;
        if (!CanUseMediaCommands(state)) return Task.CompletedTask;
        var hidden = state.Media.Where(m => m.IsSelected && !mediaPane.InFilter(m.Id)).Select(m => m.Id);
        return host.Controller.SetMediaSelectionAsync(ids.Concat(hidden).ToArray(), state.SessionGeneration);
    }

    private void OnStateChanged(WMWorkspaceState state)
    {
        if (Interlocked.Exchange(ref refreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref refreshQueued, 0); if (!closed) Refresh(); });
    }

    private void Refresh()
    {
        applicationContent.IsEnabled = !editingApplied;
        if (imageTool is not null) { UpdateTitleBarNavigation(); return; }
        var state = host.Controller.State;
        if (galleryMode && !enteredEditor && !openingGalleryPhotos && (state.CurrentMediaId is not null || state.Recovery is not null))
            EnterWatermarkWorkspace(refresh: false);
        if (state.Recovery is null && state.ErrorMessage is { Length: > 0 } error && error != lastError) ShowToast(error, true);
        lastError = state.ErrorMessage;
        syncingWorkspaceScope = true;
        scope.SelectedItem = scope.Items.OfType<Option<WMApplyScope>>().First(item => item.Value == state.ApplyScope);
        syncingWorkspaceScope = false;
        compare.IsChecked = state.IsComparingOriginal;
        compare.IsEnabled = !galleryMode && CanUseMediaCommands(state);
        removeMedia.IsEnabled = ShowingGalleryFiles ? !IsExternal && checkedPaths.Any(mediaPane.InFilter) : compare.IsEnabled && state.Media.Any(media => media.IsSelected && mediaPane.InFilter(media.Id));
        cancel.IsEnabled = state.CanCancel;
        cancel.IsVisible = cancel.IsEnabled && !libraryPage.IsVisible && !photoViewerOverlay.IsVisible;
        exportFrame.IsEnabled = !appliedSession.IsBusy;
        foreach (var control in blockedWhileApplying) control.IsEnabled = !appliedSession.IsBusy && !appliedLayers.IsBusy && appliedAssetEditor is null;
        caption.IsVisible = state.PreviewUrl is null && !IsEditingLibraryTemplate;
        emptyPreview.IsVisible = caption.IsVisible;
        var replacedPreview = !string.Equals(displayedUrl, state.PreviewUrl, StringComparison.Ordinal);
        NativePreviewBitmapCache.Lease? previousPreview = null;
        if (replacedPreview)
        {
            var next = previewPixels.AcquirePublished(host,state);
            previousPreview = displayedPixels; displayedPixels = next; preview.Source = displayed = next?.Bitmap; displayedUrl = state.PreviewUrl;
        }
        if (displayedPixels is not null) previewPixels.AssociatePublished(displayedPixels,host,state);
        // The editing canvas borrows this bitmap. Repoint it before releasing the old preview.
        try { RefreshAppliedTemplate(state, replacedPreview); }
        finally { previousPreview?.Dispose(); }
        if (previewSessionGeneration != state.SessionGeneration || state.Media.Count == 0)
        {
            previewSessionGeneration = state.SessionGeneration;
            previewPixels.ClearUnused();
        }
        RefreshRecovery(state);
        previewPane.IsVisible = state.Recovery is null && !recovering;
        if (directTemplateEditor is { } direct)
        {
            var isCollageDoc = direct.Draft.PosterManifest.Kind == WMTemplateKind.Collage;
            var mode = previewCollage ? "拼图预览" : isCollageDoc ? "拼图设计" : "模板编辑";
            var label = string.IsNullOrWhiteSpace(direct.Draft.Name) ? mode : $"{mode} · {direct.Draft.Name}";
            previewPane.Present($"library-template:{directTemplateConfigPath ?? direct.Draft.ID}",
                hasPreview: true,
                label: label,
                busy: false,
                original: false,
                enableCompare: false,
                applyingTemplate: true,
                appliedReady: HasCurrentAppliedDesign,
                updatingApplied: false,
                hasAppliedTemplate: false,
                isLibraryTemplateMode: true,
                hasTopRuler: isCollageDoc);
        }
        else
        {
            previewPane.Present($"{state.SessionId}:{state.SessionGeneration}:{state.CurrentMediaId}",
                state.PreviewUrl is not null || state.PreviewPresentation.BaseUrl is not null || state.PreviewPresentation.StableUrl is not null,
                "模板预览",
                state.Activity is WMWorkspaceActivity.Previewing or WMWorkspaceActivity.Exporting,
                state.IsComparingOriginal,
                previewPane.IsVisible && !appliedSession.IsBusy && !editingApplied && appliedAssetEditor is null && state.CurrentMediaId is not null,
                appliedLayoutActive,
                !appliedLayoutActive || HasCurrentAppliedDesign || state.TemplateLayout is not null && displayed is not null,
                state.Activity == WMWorkspaceActivity.Previewing,
                hasAppliedTemplate: state.TemplateId is not null,
                isLibraryTemplateMode: false);
        }
        galleryToolbar.IsEnabled = mediaPane.IsEnabled = !openingGalleryPhotos && CanUseAssetCommands(state);
        if (assetHoverSnapshot is { } hover && (!mediaPane.IsEnabled || !IsAssetHoverCurrent(hover))) HideAssetHover();
        var watermarked = new HashSet<string>(StringComparer.Ordinal);
        var previewUrls = new Dictionary<string, string?>(state.Media.Count, StringComparer.Ordinal);
        var signature = $"{state.SessionGeneration}:{state.CurrentMediaId}:" + string.Join('|', state.Media.Select(media =>
        {
            var hasWatermark = host.Controller.GetMediaTemplateId(media.Id) is not null;
            if (hasWatermark) watermarked.Add(media.Id);
            var url = host.Controller.GetMediaPreviewUrl(media.Id);
            previewUrls[media.Id] = url;
            return $"{media.Id}:{media.IsSelected}:{url}:{hasWatermark}";
        }));
        if (ShowingGalleryFiles && signature != mediaSignature)
        {
            mediaSignature = signature;
            PresentGalleryFiles();
        }
        else if (!ShowingGalleryFiles && signature != mediaSignature)
        {
            SyncPhotoListPreferences();
            var active = previewUrls.Values.OfType<string>().ToHashSet(StringComparer.Ordinal);
            mediaPane.PresentWorkspace(state.Media, state.CurrentMediaId, previewUrls, watermarked.Contains,
                (row, token) => row.ThumbnailKey is { } url && !closing && !closed
                    ? LoadWorkspaceThumbnailAsync(url, token)
                    : Task.FromResult<NativePreviewBitmapCache.Lease?>(null),
                row => row.ThumbnailKey is { } url ? thumbnails.TryAcquireCachedPhoto(url, mediaPane.ThumbnailPixels) : null);
            thumbnails.ClearUnused(active.Contains);
            mediaSignature = signature;
            if (enrichment is null && NeedsMetadata(mediaPane.Options) && state.Media.Any(media =>
                NeedsOriginalMetadata(media) && photoMetadata.Cached(WorkspaceFile(media)) is null))
                _ = RunAsync(EnrichGalleryAsync);
        }
        SyncPhotoDetails();
        importProgressOverlay.Present(state.MediaImport, state.SessionGeneration);
        SyncTourWithWorkspaceState();
    }

    private void RefreshRecovery(WMWorkspaceState state)
    {
        var needsRecovery = state.Recovery is not null;
        recoveryControls.Present(state.Recovery, recovering);
        workspaceInspector.IsEnabled = !needsRecovery && !recovering;
        foreach (var control in blockedForRecovery) control.IsEnabled &= !needsRecovery && !recovering;
        if (!needsRecovery && !recovering) return;
        preview.IsVisible = appliedCanvas.IsVisible = appliedComponents.IsVisible = collageSidebar.IsVisible = canvasPhotoActionsBar.IsVisible = emptyPreview.IsVisible = false;
        appliedComponents.Reset();
        compare.IsEnabled = false;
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
                    && focus is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && focus.IsAttachedToVisualTree())
                    focus.Focus();
            }
            if (closeAfterRecovery)
            {
                closeAfterRecovery = false;
                Dispatcher.UIThread.Post(Close);
            }
        }
    }

    private void ThrowWorkspaceError()
    { if (host.Controller.State.ErrorMessage is { Length: > 0 } error) throw new InvalidOperationException(error); }

    private async Task<string?> PickInspectorResourceAsync(InspectorResourceKind kind)
    {
        if (!CanEditApplied) return null;
        editingApplied = true; Refresh();
        try { return await NativeResourcePicker.PickAsync(this, kind, application.Resources); }
        finally { editingApplied = false; if (!closed) Refresh(); }
    }

    private bool CanEditApplied => !closed && !closing && !editingApplied && !appliedSession.IsBusy && !appliedLayers.IsBusy && appliedAssetEditor is null
        && ActiveTemplateEditor is { IsTransactionActive: false };

    private bool HasCurrentAppliedDesign => appliedDesignPresentedEditor is not null
        && ReferenceEquals(appliedDesignPresentedEditor, ActiveTemplateEditor);

    private void UpdateAppliedGeometryAvailability()
    {
        var enabled = HasCurrentAppliedDesign && !editingApplied && !appliedSession.IsBusy && !appliedLayers.IsBusy && appliedAssetEditor is null;
        appliedCanvas.IsHitTestVisible = appliedLayout.IsEnabled = enabled;
        // Keep the tree enabled while its own confirmation dialog settles.
        var toolsEnabled = HasCurrentAppliedDesign && !editingApplied && !appliedSession.IsBusy && appliedAssetEditor is null;
        appliedComponents.IsEnabled = toolsEnabled;
        collageSidebar.IsEnabled = toolsEnabled;
        if (directTemplateEditor is not null) RefreshDirectTemplateChrome();
    }

    private void DuplicateAppliedLayer(string id)
    {
        if (!CanEditApplied || !HasCurrentAppliedDesign) return;
        try { TemplateLayerCommands.Duplicate(ActiveTemplateEditor!, id); }
        catch (Exception ex) { ShowToast(ex.Message, true); }
    }

    private async Task DeleteAppliedLayerAsync(string id)
    {
        if (!CanEditApplied || !HasCurrentAppliedDesign) return;
        var origin = ActiveTemplateEditor!;
        var focus = FocusManager?.GetFocusedElement() as Control;
        editingApplied = true; Refresh();
        try
        {
            await TemplateLayerCommands.DeleteAsync(origin, id,
                (name, count) => DesktopLayerDeleteDialog.ConfirmAsync(this, ModalOverlayHost, applicationContent, name, count, fromInspector: true),
                () => !closed && !closing && !appliedSession.IsBusy && ReferenceEquals(ActiveTemplateEditor, origin));
        }
        finally
        {
            editingApplied = false;
            if (!closed)
            {
                Refresh();
                if (ReferenceEquals(ActiveTemplateEditor, origin) && origin.SelectedControlId == id
                    && focus is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && focus.IsAttachedToVisualTree())
                    focus.Focus();
            }
        }
    }

    private async Task EditAppliedTextAsync(string id)
    {
        if (!CanEditApplied) return;
        var origin = ActiveTemplateEditor!;
        editingApplied = true; Refresh();
        try
        {
            await NativeTextContentDialog.EditAsync(this, ModalOverlayHost, applicationContent, origin, id,
                () => !closed && !closing && !appliedSession.IsBusy && ReferenceEquals(ActiveTemplateEditor, origin));
        }
        finally
        {
            editingApplied = false;
            if (!closed) { Refresh(); if (ReferenceEquals(ActiveTemplateEditor, origin)) appliedInspector.FocusTextContent(id); }
        }
    }

    private async void HandleWorkspaceShortcut(object? sender, KeyEventArgs e)
    {
        if (e.Handled || IsPhotoOverlayOpen) return;
        if (externalDialog is not null || galleryNameOpen || galleryManager is not null || choosingImportGallery || closed || closing || libraryPage.IsVisible || editingApplied || appliedSession.IsBusy || appliedLayers.IsBusy
            || exportDialog is { IsVisible: true }
            || directTemplateExitDialog is { IsOpen: true } || posterAssignmentDialog is { IsOpen: true }
            || accountDialog is { IsOpen: true } || membershipDialog is { IsOpen: true } || templateUploadDialog is { IsOpen: true }
            || confirmationDialog is { IsOpen: true } || commonImageDialog is { IsOpen: true }) return;
        if (imageTool is { } tool) { await HandleImageToolKeyAsync(e, tool); return; }
        if (e.Key == Key.Escape && tourOverlay.IsActive)
        {
            DismissTour();
            e.Handled = true;
            return;
        }
        if (appliedAssetEditor is { } assets)
        {
            if (e.Key == Key.Escape) { assets.Back(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.Escape && appliedLayers.TryHandleBack())
        { e.Handled = true; appliedCanvas.Focus(); return; }
        if (e.Key == Key.Escape && !appliedCanvas.IsInteracting && appliedComponents.TryClose())
        { e.Handled = true; return; }
        if (e.Source is Control source && (source is TextBox or NumericUpDown
            || source.GetVisualAncestors().Any(control => control is TextBox or NumericUpDown))) return;
        if (galleryMode && activeTab is not null && CanUseAssetCommands(host.Controller.State) && e.KeyModifiers == KeyModifiers.None
            && e.Key is Key.P or Key.X or Key.U or Key.F or (>= Key.D0 and <= Key.D5) or (>= Key.NumPad0 and <= Key.NumPad5))
        {
            if (e.Source is Control editable && editable.GetSelfAndVisualAncestors().Any(v => v is ComboBox or Slider or global::Avalonia.Controls.Primitives.RangeBase)) return;
            e.Handled = true;
            await RunAsync(() => ApplyCullKeyAsync(e.Key));
            return;
        }
        var command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (galleryMode && !IsExternal && command && e.Key == Key.V)
        { e.Handled = true; await RunAsync(PasteGalleryFilesAsync); }
        else if (galleryMode && !ExternalOffline && command && e.Key == Key.C && SelectedGalleryPaths() is { Length: > 0 } paths)
        { e.Handled = true; await RunAsync(() => CopyOriginalFilesAsync(paths)); }
        else if (galleryMode && e.Key == Key.Enter && currentPath is not null && mediaPane.InFilter(currentPath) && e.Source is Control target &&
            target.GetVisualAncestors().Contains(mediaPane.MediaViewport))
        { e.Handled = true; await RunAsync(() => EditGalleryPhotosAsync(SelectedGalleryPaths())); }
        else if (command && e.Key == Key.OemBackslash && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        { e.Handled = true; ToggleMediaPane(); }
        else if (command && e.Key == Key.O && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        { e.Handled = true; await RunAsync(ImportAsync); }
        else if (command && e.Key == Key.E && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        { e.Handled = true; await RunAsync(() => OpenExportDialogAsync()); }
        else if (command && e.Key == Key.OemComma && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        { e.Handled = true; await RunAsync(ShowPreferencesAsync); }
        else if (command && e.Key == Key.S && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && ActiveTemplateEditor is { IsTransactionActive: false })
        {
            e.Handled = true;
            await RunAsync(SaveActiveTemplateAsync);
        }
        else if (command && (e.Key is Key.Z or Key.Y) && ActiveTemplateEditor is { IsTransactionActive: false } editor)
        {
            e.Handled = true;
            if (e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift)) editor.Redo();
            else editor.Undo();
        }
        else if (e.Key == Key.Escape && ActiveTemplateEditor?.IsTransactionActive == true)
        { e.Handled = true; appliedCanvas.CancelGesture(); }
        else if (e.Key == Key.Delete && ActiveTemplateEditor?.SelectedControlId is { } id)
        { e.Handled = true; await RunAsync(() => DeleteAppliedLayerAsync(id)); }
    }

    private async Task CommitAppliedTemplateAsync()
    {
        if (!CommitAppliedInputs()) return;
        await appliedSession.CommitAsync();
        ShowToast("模板已应用");
    }

    private void RefreshAppliedTemplate(WMWorkspaceState state, bool replacedPreview)
    {
        var direct = directTemplateEditor;
        var active = direct is not null || appliedSession.Present(state);
        appliedLayoutActive = active;
        var editor = direct ?? appliedSession.Editor;
        if (!ReferenceEquals(appliedCanvas.Editor, editor))
        {
            CloseAppliedAssetEditor();
            appliedComponents.Reset();
            DetachAppliedDesignHost(clearCanvas: true);
            appliedInspector.EditDefaultPrimary = direct is not null;
            if (appliedCanvas.Editor is { } previous) previous.DetailedChanged -= OnCanvasPhotoActionsChanged;
            if (editor is not null) editor.DetailedChanged += OnCanvasPhotoActionsChanged;
            appliedCanvas.ShowEmptyContainerWireframes = editor?.Draft.PosterManifest.Kind == WMTemplateKind.Collage;
            appliedCanvas.CollagePhotoPreview = previewCollage;
            appliedInspector.CollagePhotoPreview = previewCollage;
            appliedCanvas.Editor = editor;
            RefreshCanvasPhotoActions();
            appliedLayers.ReorderPhotoAssignments = previewCollage;
            appliedLayers.Present(editor);
            if (editor is null) appliedInspector.Clear(); else appliedInspector.Display(editor);
        }
        if (!active) DetachAppliedDesignHost(clearCanvas: true);
        var isDirect = direct is not null;
        var isCollage = editor?.Draft.PosterManifest.Kind == WMTemplateKind.Collage;
        appliedCanvas.IsVisible = active && (isDirect || !state.IsComparingOriginal) && appliedAssetEditor?.CropView.IsVisible != true;
        appliedCanvas.ViewportInset = isCollage ? 52 : 40;
        if (isCollage)
        {
            appliedComponents.Reset();
            appliedComponents.DetachLayers();
            workspaceStage.Children.Remove(appliedComponents);
            collageSidebar.AttachLayers(appliedLayers);
            collageSidebarHost.Child = collageSidebar;
        }
        else
        {
            collageSidebarHost.Child = null;
            collageSidebar.DetachLayers(appliedLayers);
            appliedComponents.AttachLayers();
            if (!workspaceStage.Children.Contains(appliedComponents))
                workspaceStage.Children.Insert(workspaceStage.Children.IndexOf(recoveryControls), appliedComponents);
        }
        collageSidebar.IsVisible = isCollage && appliedCanvas.IsVisible && appliedAssetEditor is null;
        appliedComponents.IsVisible = !isCollage && appliedCanvas.IsVisible && appliedAssetEditor is null;
        canvasPhotoActionsBar.IsVisible = (appliedComponents.IsVisible || collageSidebar.IsVisible) && canvasPhotoActions.Children.Count > 0;
        canvasPhotoActions.IsVisible = canvasPhotoActionsBar.IsVisible;
        canvasPhotoActionsBar.IsEnabled = !editingApplied && !appliedLayers.IsBusy && !appliedSession.IsBusy;
        if (!appliedComponents.IsVisible) appliedComponents.Reset();
        UpdateAppliedGeometryAvailability();
        appliedSettings.IsEnabled = !editingApplied;
        appliedInspector.IsEnabled = !appliedSession.IsBusy && !appliedLayers.IsBusy;
        appliedLayers.IsEnabled = !appliedSession.IsBusy;
        if (collageSidebar.IsVisible) collageSidebar.Present(editor, previewCollage);
        if ((appliedComponents.IsExpanded || collageSidebar.IsVisible) && editor is { IsTransactionActive: false }) appliedLayers.Present(editor);
        appliedSettings.IsVisible = active && appliedAssetEditor is null;
        directTemplateHeader.IsVisible = active && isDirect;
        directTemplateBack.IsVisible = !isCollage;
        UpdateSidebarToggleVisual();
        UpdateTitleBarNavigation();
        watermarkActions.IsVisible = !active && getTemplate is not null;
        UpdateWorkspaceInspectorColumns(Bounds.Width);
        preview.IsVisible = !active || !isDirect && state.IsComparingOriginal;
        if (active)
        {
            emptyPreview.IsVisible = false;
            if (isDirect && direct is not null)
            {
                appliedDesignHost.Attach(direct, appliedCanvas, preTemplateProxy: null);
                appliedCanvas.InvalidateVisual();
                RefreshDirectTemplateChrome();
            }
            else
            {
                if (!state.IsComparingOriginal && editor is not null)
                {
                    EnsureAppliedDesignAttached(state, editor);
                    // Only show the workspace flat bitmap as a brief initial placeholder before
                    // the live per-component design engine finishes its first base build.
                    if (!HasCurrentAppliedDesign && displayed is not null && state.TemplateLayout is { } layout)
                    {
                        var scenePresentation = host.Controller.TryAcquireTemplateScenePresentation(host.Controller.CurrentPreviewArtifact?.Fingerprint);
                        appliedCanvas.PresentPreview(displayed, layout, state.PreviewVersion, scenePresentation);
                    }
                }
                else if (state.Activity is WMWorkspaceActivity.Idle or WMWorkspaceActivity.Failed && !state.CanCancel && !HasCurrentAppliedDesign)
                {
                    appliedCanvas.EndFailedPresentation();
                }
                appliedCanvas.InvalidateVisual();
                appliedFooter.Present(state.ApplyScope, state.Media.Count(media => media.IsSelected), editor is not null,
                    editingApplied || appliedSession.IsBusy || appliedLayers.IsBusy, allowScopeChangeWhileBusy: true);
            }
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
        appliedDesignPresentedEditor = null;
        appliedProxyCts?.Cancel();
        appliedProxyCts?.Dispose();
        appliedProxyCts = null;
        appliedProxyKey = null;
        appliedDesignHost.Detach(clearCanvas);
        appliedProxy?.Dispose();
        appliedProxy = null;
    }

    private GridSplitter CreateLayoutSplitter(string automationId, Action onResized)
    {
        var splitter = new GridSplitter
        {
            ResizeDirection = GridResizeDirection.Columns,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            Classes = { "fk-splitter" }
        };
        AutomationProperties.SetAutomationId(splitter, automationId);
        splitter.DragCompleted += (_, _) => onResized();
        return splitter;
    }

    private void StopMediaPaneAnimation()
    {
        mediaPaneAnimationGeneration++;
        if (!mediaPaneAnimating) return;
        mediaPaneAnimating = false;
        if (!mediaSplitter.IsEnabled) ApplyGalleryLayout();
        mediaPane.Width = double.NaN;
        mediaPane.HorizontalAlignment = HorizontalAlignment.Stretch;
        mediaPane.Opacity = 1;
    }

    private void ToggleMediaPane()
    {
        if (galleryMode && imageTool is null)
        {
            var paths = SelectedGalleryPaths();
            if (paths.Length > 0) _ = RunAsync(() => EditGalleryPhotosAsync(paths));
            else EnterWatermarkWorkspace();
            return;
        }
        var strip = imageTool?.Inputs ?? mediaPane;
        var startWidth = applicationContent.ColumnDefinitions[0].Width.Value;
        var wasAnimating = mediaPaneAnimating;
        StopMediaPaneAnimation();
        if (mediaPaneVisible && !wasAnimating && startWidth >= MinMediaPaneWidth)
            lastExpandedMediaWidth = startWidth;

        mediaPaneVisible = !mediaPaneVisible;
        UpdateSidebarToggleVisual();
        if (!mediaPaneVisible) HideAssetHover();

        var expandedWidth = Math.Clamp(
            userResizedMediaColumn ? lastExpandedMediaWidth : (Bounds.Width <= 1120 ? CompactMediaPaneWidth : DefaultMediaPaneWidth),
            MinMediaPaneWidth, MaxMediaPaneWidth);
        var targetWidth = mediaPaneVisible ? expandedWidth : 0d;

        var hasRealMacWindow = TryGetPlatformHandle() is global::Avalonia.Platform.IMacOSTopLevelPlatformHandle { NSView: not 0 };
        var canAnimate = OperatingSystem.IsMacOS()
            && hasRealMacWindow
            && !Platforms.MacOS.MacWindowChrome.PrefersReducedMotion
            && IsVisible
            && !libraryPage.IsVisible;

        if (!canAnimate)
        {
            var showMedia = mediaPaneVisible && !libraryPage.IsVisible;
            strip.IsVisible = showMedia;
            mediaPaneHost.IsVisible = showMedia;
            mediaSplitter.IsVisible = showMedia;
            applicationContent.ColumnDefinitions[0].MinWidth = mediaPaneVisible ? MinMediaPaneWidth : 0;
            applicationContent.ColumnDefinitions[0].Width = new GridLength(targetWidth);
            applicationContent.ColumnDefinitions[1].Width = new GridLength(mediaPaneVisible ? 1 : 0);
            return;
        }

        // Lock mediaPane at its full expanded width and right-align inside the clipping host
        // so it glides smoothly in/out like a native macOS sidebar drawer without squishing content.
        var expanding = mediaPaneVisible;
        var generation = ++mediaPaneAnimationGeneration;
        mediaPaneAnimating = true;
        mediaPaneHost.IsVisible = true;
        strip.IsVisible = true;
        strip.Width = expandedWidth;
        strip.HorizontalAlignment = HorizontalAlignment.Right;
        mediaSplitter.IsVisible = true;
        applicationContent.ColumnDefinitions[0].MinWidth = 0;
        applicationContent.ColumnDefinitions[1].Width = new GridLength(1);

        var startTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        const double durationMs = 220;

        void Step(TimeSpan _)
        {
            if (closed || closing || generation != mediaPaneAnimationGeneration) return;
            var elapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            var t = Math.Clamp(elapsedMs / durationMs, 0, 1);
            var eased = 1 - Math.Pow(1 - t, 3);
            var width = startWidth + (targetWidth - startWidth) * eased;
            applicationContent.ColumnDefinitions[0].Width = new GridLength(Math.Max(0, width));
            strip.Opacity = expandedWidth > 0 ? Math.Clamp(0.25 + 0.75 * (width / expandedWidth), 0, 1) : 1;

            if (t >= 1)
            {
                mediaPaneAnimating = false;
                strip.Width = double.NaN;
                strip.HorizontalAlignment = HorizontalAlignment.Stretch;
                strip.Opacity = 1;
                var showMedia = expanding && !libraryPage.IsVisible;
                strip.IsVisible = showMedia;
                mediaPaneHost.IsVisible = showMedia;
                mediaSplitter.IsVisible = showMedia;
                applicationContent.ColumnDefinitions[0].MinWidth = expanding ? MinMediaPaneWidth : 0;
                applicationContent.ColumnDefinitions[0].Width = new GridLength(expanding ? targetWidth : 0);
                applicationContent.ColumnDefinitions[1].Width = new GridLength(expanding ? 1 : 0);
                return;
            }

            RequestAnimationFrame(Step);
        }

        RequestAnimationFrame(Step);
    }

    private void ResetWorkspaceLayout()
    {
        if (galleryMode && imageTool is null) return;
        StopMediaPaneAnimation();
        mediaPaneVisible = true;
        lastExpandedMediaWidth = DefaultMediaPaneWidth;
        UpdateSidebarToggleVisual();
        var showMedia = !libraryPage.IsVisible;
        (imageTool?.Inputs ?? mediaPane).IsVisible = showMedia;
        mediaPaneHost.IsVisible = showMedia;
        mediaSplitter.IsVisible = showMedia;
        applicationContent.ColumnDefinitions[0].MinWidth = MinMediaPaneWidth;
        applicationContent.ColumnDefinitions[1].Width = new GridLength(1);
        userResizedMediaColumn = false;
        resizedInspectorWidth = null;
        UpdateWorkspaceColumns(Bounds.Width);
    }

    private void UpdateWorkspaceColumns(double width)
    {
        if (galleryMode && imageTool is null || mediaPaneAnimating) return;
        var compact = width <= 1120;
        if (mediaPaneVisible)
        {
            if (!userResizedMediaColumn)
            {
                applicationContent.ColumnDefinitions[0].Width = new GridLength(compact ? CompactMediaPaneWidth : DefaultMediaPaneWidth);
            }
            else if (width > 0)
            {
                var maxLeft = Math.Max(MinMediaPaneWidth, Math.Min(MaxMediaPaneWidth, width - 560));
                var current = applicationContent.ColumnDefinitions[0].Width.Value;
                if (current > maxLeft) applicationContent.ColumnDefinitions[0].Width = new GridLength(maxLeft);
                lastExpandedMediaWidth = applicationContent.ColumnDefinitions[0].Width.Value;
            }
        }

        UpdateWorkspaceInspectorColumns(width);
    }

    private void UpdateWorkspaceInspectorColumns(double width)
    {
        var showDetails = imageTool is null && !galleryMode && browser.InfoOpen;
        var showInspector = imageTool is not null || !galleryMode && !showDetails &&
            (appliedSettings.IsVisible || watermarkActions.IsVisible || appliedAssetEditor is not null);
        var showRightPane = showDetails || showInspector;
        workspaceInspector.IsVisible = showInspector;
        inspectorSplitter.IsVisible = showRightPane;
        workspacePage.ColumnDefinitions[1].Width = new GridLength(showRightPane ? 1 : 0);

        var inspectorColumn = workspacePage.ColumnDefinitions[2];
        inspectorColumn.MinWidth = showRightPane ? 240 : 0;
        if (!showRightPane)
        {
            inspectorColumn.Width = new GridLength(0);
            return;
        }

        var inspectorWidth = resizedInspectorWidth ?? (width <= 1120 ? 288 : 320);
        if (resizedInspectorWidth is not null && width > 0)
        {
            var leftWidth = mediaPaneVisible ? applicationContent.ColumnDefinitions[0].Width.Value + 1 : 0;
            inspectorWidth = Math.Min(inspectorWidth, Math.Max(240, Math.Min(520, width - leftWidth - 310)));
        }
        inspectorColumn.Width = new GridLength(inspectorWidth);
    }

    private async Task ImportAsync()
    {
        if (!initialized || recovering || host.Controller.State.Recovery is not null) return;
        var expected=host.Controller.State;
        var browse = galleryMode;
        var destination = browse ? await ChooseImportGalleryAsync() : null;
        if (browse && destination is null) return;
        await using var selection=await PickWorkspacePhotosAsync("导入图片",true);
        if(selection is null||selection.Sources.Count==0||!IsWorkspaceContextCurrent(expected))return;
        if (browse)
        {
            if (galleryMode && destination is not null) await ImportIntoGalleryAsync(destination, selection.Sources);
        }
        else await ImportIntoEditorAsync(selection.Sources);
    }

    private bool CanAcceptPhotoDrop()
    {
        var state = host.Controller.State;
        return imageTool is null && !IsExternal && initialized && !closed && !closing && !recovering && !editingApplied
            && !appliedSession.IsBusy && galleryManager is null && !choosingImportGallery && !galleryNameOpen && !pickingPhotoFiles && !importingDroppedPhotos
            && state.SessionId is not null && state.Recovery is null && state.Activity != WMWorkspaceActivity.Loading
            && !state.ExportTool.IsBusy;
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
            if (galleryMode)
            {
                var gallery = await ChooseImportGalleryAsync();
                if (gallery is not null) await ImportIntoGalleryAsync(gallery, selection.Sources);
            }
            else await ImportIntoEditorAsync(selection.Sources);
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
        return !closed && !closing && !recovering && current.Recovery is null
            && current.SessionId == expected.SessionId && current.SessionGeneration == expected.SessionGeneration;
    }

    private WMTemplateList? FindTemplatePackage(WMWorkspaceState state) =>
        templateLibrary.Library.FindPackage(state.TemplateId, state.TemplateEdit?.LibraryFolder);

    private Task ApplyTemplateAsync() => ApplyTemplateCoreAsync(fromTemplateCard: false);

    private async Task ApplyTemplateCoreAsync(bool fromTemplateCard, WMTemplateList? requested = null)
    {
        if (IsEditingLibraryTemplate && !await ConfirmCloseDirectTemplateEditorAsync()) return;
        EnterWatermarkWorkspace();
        var initial = host.Controller.State;
        if (!initialized || recovering || initial.Recovery is not null || appliedLayers.IsBusy || appliedAssetEditor is not null || posterRun is { IsCompleted: false }) return;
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
        await host.Controller.SetModeAsync(WMWorkspaceMode.Template);
        if (!IsCurrentApplication(WMWorkspaceMode.Template)) return;
        var currentState = host.Controller.State;
        var edit = CreateWorkspaceTemplateEdit(template, libraryFolder, includePhoto: currentState.CurrentMediaId is not null);
        if (currentState.CurrentMediaId is not null)
        {
            var applyScope = fromTemplateCard ? WMApplyScope.Current : currentState.ApplyScope;
            if (!currentState.Media.Any(media => applyScope == WMApplyScope.Current
                    ? media.Id == currentState.CurrentMediaId : media.IsSelected))
            { ShowToast("请先选择图片"); return; }
            await PreviewWorkspaceTemplateAsync(edit, applyScope, initial, () => IsCurrentApplication(WMWorkspaceMode.Template), fromTemplateCard);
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
        ThrowWorkspaceError(); Refresh();
        if (!host.Controller.State.HasTransientEdits) ShowToast("海报已生成");
    }

    private static WMWorkspaceTemplateEdit CreateWorkspaceTemplateEdit(WMCanvas template, string? libraryFolder, bool includePhoto)
    {
        var edit = WMWorkspaceTemplateEdit.FromCanvas(template, template.Path) with { LibraryFolder = libraryFolder };
        if (!includePhoto || template.HasPrimaryImage) return edit;

        var canvasJson = edit.CanvasJson!;
        var instance = Global.ReadConfig(canvasJson);
        var primary = WMPosterAssetSlots.EnsurePrimary(instance);
        // Keep repeated applications of the same template on the same render fingerprint.
        primary.Id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canvasJson)).AsSpan(0, 16));
        primary.Fit = WMPosterAssetFit.Contain;
        instance.PosterManifest.PrimaryAssetSlotId = primary.Id;
        instance.ImageProperties.Show = true;
        return edit with { CanvasJson = Global.CanvasSerialize(instance) };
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
        previewPane.EndComparison();CloseTitleBarMenus();accountButton.Close();
        var modalHost = ModalOverlayHost;
        var dialog=new DesktopPosterPhotoAssignmentDialog(this,applicationContent,selection,slots,photoPickers("替换照片",false));posterAssignmentDialog=dialog;dialog.Form.Notice+=ShowToast;modalHost.Children.Add(dialog);
        try{return await dialog.Result&&!closed&&!closing;}
        finally{modalHost.Children.Remove(dialog);dialog.Form.Notice-=ShowToast;await dialog.DisposeAsync();if(ReferenceEquals(posterAssignmentDialog,dialog))posterAssignmentDialog=null;}
    }

    private Task CancelWorkspaceJobAsync()
    {
        var state = host.Controller.State;
        if (!state.CanCancel && !state.ActiveJob.CanCancel)
            return Task.CompletedTask;
        if (state.ActiveJob.Kind == WMWorkspaceJobKind.DerivedMedia && posterCancellation is { } poster)
        {
            if (state.ActiveJob.CanCancel) poster.Cancel();
            return Task.CompletedTask;
        }
        return host.Controller.CancelActiveJobAsync();
    }

    private async Task CancelAndSettleWorkspaceJobsAsync()
    {
        posterCancellation?.Cancel();
        host.Controller.CancelCurrentOperation();
        if (posterRun is { } pendingPoster)
            await ((Task)pendingPoster).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private void ShowToast(string text, bool error = false)
    {
        if (closing || closed) return;
        if (exportDialog is { IsVisible: true } dialog)
        {
            dialog.ShowToast(text, error);
            return;
        }
        toast.Show(text, error);
    }
}
