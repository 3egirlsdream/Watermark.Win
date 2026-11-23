using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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
    private readonly MenuItem adminMenu;
    private readonly Button adminNavigation;
    private readonly DesktopAccountMenu accountButton;
    private readonly HashSet<Window> accountDialogs = [];
    private bool marketInitialized;
    private readonly StackPanel modeSidebar = new() { Spacing = 10, Margin = new Thickness(12, 16) };
    private readonly ScrollViewer modeSidebarScroll;
    private string? modeSidebarSignature;
    private readonly Dictionary<WMWorkspaceMode, Button> modeButtons = new();
    private readonly Dictionary<string, Bitmap> templateBitmaps = new(StringComparer.Ordinal);
    private readonly HashSet<MainWindow> designers = [];
    private readonly Grid workspacePage;
    private readonly Grid applicationContent;
    private readonly Grid libraryPage;
    private readonly Grid previewColumn;
    private readonly Grid mediaPane;
    private readonly Grid workspaceInspector;
    private readonly WorkspaceRecoveryControls recoveryControls = new();
    private readonly List<Control> blockedForRecovery = [];
    private bool recovering;
    private readonly GridSplitter mediaSplitter;
    private readonly Border mediaGrip;
    private readonly TextBlock modeTitle = new() { Text = "模板预设", FontWeight = (FontWeight)760, FontSize = 13, LineHeight = 14.3 };
    private WMTemplateList? selectedTemplate;
    private string? undoDeleteToken;
    private bool deletingTemplate;
    private readonly HashSet<string> restoringTemplates = new(StringComparer.Ordinal);
    private bool showingLibrary;
    private int libraryRefreshQueued;
    private readonly WrapPanel mediaList = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(6) };
    private readonly Image preview = new() { Stretch = Stretch.Uniform, Margin = new Thickness(32) };
    private readonly TextBlock caption = new() { Text = "导入照片开始处理", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.SlateGray };
    private readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0) };
    private readonly NativeToast toast = new();
    private readonly ComboBox format = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox scope = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown quality = new() { Minimum = 60, Maximum = 100, Increment = 1, Value = 92, ShowButtonSpinner = false };
    private readonly NumericUpDown maximumEdge = new() { Minimum = 0, Maximum = 16384, Increment = 100, Value = 0, ShowButtonSpinner = false };
    private readonly Button undo;
    private readonly Button redo;
    private readonly Button cancel;
    private readonly ToggleButton compare;
    private readonly CropCanvas cropCanvas = new() { IsVisible = false };
    private readonly TemplateCanvas appliedCanvas = new() { IsVisible = false };
    private readonly TemplateInspector appliedInspector = new();
    private readonly WMNativeAppliedTemplateSession appliedSession;
    private readonly Grid appliedSettings;
    private readonly CheckBox appliedScope = new() { FontSize = 11 };
    private readonly Button appliedCommit;
    private bool syncingAppliedScope;
    private bool editingApplied;
    private readonly CropControls cropControls = new();
    private readonly ScrollViewer cropSettings;
    private readonly ScrollViewer normalSettings;
    private readonly ScrollViewer exportSettings;
    private readonly TextBlock templateName = new() { FontWeight = FontWeight.SemiBold, FontSize = 15 };
    private readonly StackPanel templateOptions = new() { Spacing = 12 };
    private readonly StackPanel exportResults = new() { Spacing = 6 };
    private readonly TextBlock exportPending = new() { Text = "先应用或取消正在编辑的效果，再导出稳定版本。", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SlateGray };
    private readonly Button exportRun;
    private readonly Button exportRetry;
    private bool showingExport;
    private bool syncingExport;
    private readonly Button emptyPreview;
    private readonly ScrollViewer mediaScroll;
    private readonly ColorGradeControls colorControls = new();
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
    private bool closing;
    private bool closed;
    private bool updatingCompare;

    private sealed record Option<T>(T Value, string Label) { public override string ToString() => Label; }

    public PhotoWorkspaceWindow(Func<WMCanvas>? getTemplate = null, string? workingRoot = null, string? libraryRoot = null,
        IWMAccountService? accounts = null, IWMTemplateMarketplaceService? marketplace = null,
        NativeApplicationServices? applicationServices = null, NativeDiagnosticsServices? diagnosticsServices = null,
        IWMAdminDashboardService? adminDashboard = null, Func<string, CancellationToken, Task<Bitmap?>>? commonImageLoader = null)
    {
        this.commonImageLoader = commonImageLoader;
        this.getTemplate = getTemplate;
        // Child editors close asynchronously after their save/discard decision. Own the
        // sequence here instead of Avalonia's synchronous child-first close traversal.
        ClosingBehavior = WindowClosingBehavior.OwnerWindowOnly;
        host = new WMNativeWorkspaceHost(workingRoot ?? Path.Combine(NativeApplicationPaths.DataRoot, "workspaces"),
            traceStore: workingRoot is null ? new WMWorkspaceTraceStore(Path.Combine(NativeApplicationPaths.DataRoot, "Cache", "diagnostics")) : null);
        gpuPreview = new NativeColorPreview(host.ColorEngine) { Margin = new Thickness(32), IsVisible = false };
        gpuPreview.CapabilityChanged += async capability =>
        {
            if (closed || closing || host.Controller.State.Activity == WMWorkspaceActivity.Loading) return;
            gpuCapabilityGeneration = host.Controller.State.SessionGeneration;
            await RunAsync(() => host.Controller.SetColorPreviewCapabilityAsync(capability), allowWhileEditing: true);
        };
        gpuPreview.PerformanceMeasured += async sample => { if (!closed && !closing) await host.Controller.RecordColorPreviewPerformanceAsync(sample); };
        gpuPreview.FrameChanged += () => { if (!closed && !closing) Refresh(); };
        diagnosticsPage = new DiagnosticsControls(diagnosticsServices ?? new(host.Diagnostics, host.Traces, new NativeDiagnosticReportExporter(this)));
        diagnosticsPage.Notice += ShowToast; diagnosticsPage.ReturnRequested += ShowPreferencesAsync;
        appliedSession = new WMNativeAppliedTemplateSession(host.Controller);
        appliedSession.Changed += () => OnStateChanged(host.Controller.State);
        appliedSession.Failed += error => Dispatcher.UIThread.Post(() => ShowToast(error, true));
        templateLibrary = new WMNativeTemplateLibraryHost(libraryRoot ?? (workingRoot is null ? NativeApplicationPaths.DataRoot : Path.Combine(workingRoot, "native-resources")));
        this.accounts = accounts ?? new WMAccountService(new APIHelper(), NativeDesktopIdentity.Key);
        adminPage = new AdminDashboardControls(adminDashboard ?? new WMAdminDashboardService(new APIHelper(), this.accounts));
        adminPage.Notice += ShowToast; adminPage.ReturnRequested += () => { ShowLibrary(false); return Task.CompletedTask; };
        adminMenu = MoreCommand("运营看板", "squares-four", ShowAdminAsync);
        adminNavigation = Command("chart-line", "管理面板", ShowAdminAsync);
        application = applicationServices ?? NativeApplicationServices.Create(this, this.accounts, host.Sessions);
        preferencesPage = new PreferencesControls(this.accounts, application.Settings, application.Cache, application.Updates, application.External, ConfirmOnUiAsync);
        preferencesPage.Notice += ShowToast; preferencesPage.OpenAccount += OpenAccountAsync; preferencesPage.OpenMembership += OpenMembershipAsync; preferencesPage.OpenResources += ShowResourcesAsync;
        preferencesPage.OpenDiagnostics += ShowDiagnosticsAsync;
        resourcesPage = new ResourceLibraryControls(application.Resources, ConfirmOnUiAsync);
        resourcesPage.Notice += ShowToast; resourcesPage.AssetsChanged += async () => { await templateLibrary.Library.ForceReloadAsync(); RefreshLibrary(); };
        this.marketplace = marketplace ?? new WMTemplateMarketplaceService(new APIHelper(), templateLibrary.Store, templateLibrary.Library,
            this.accounts, ConfirmOnUiAsync, () => this.accounts.RefreshAsync());
        marketPage = new TemplateMarketControls(this.marketplace, id => templateLibrary.Library.Templates.Any(item => string.Equals(item.ID, id, StringComparison.OrdinalIgnoreCase)),
            () => this.accounts.State.IsAuthenticated && AdminAccessPolicy.IsAdmin(Global.CurrentUser));
        marketPage.Notice += ShowToast; marketPage.LoginRequested += async () => await RunAsync(() => OpenAccountAsync(NativeAccountMode.Login));
        marketPage.Downloaded += async () => { await templateLibrary.Library.RefreshChangedAsync(); RefreshLibrary(); };
        preferencesPage.CacheCleared += async area =>
        {
            if (area == WMCacheArea.MarketPreviews) marketPage.ResetPreviewCache();
            else { if (area == WMCacheArea.LogoLibrary) resourcesPage.ResetPreviewCache(); await templateLibrary.Library.ForceReloadAsync(); RefreshLibrary(); }
        };
        Title = "轻影 / Watermark"; Width = 1360; Height = 860; MinWidth = 1000; MinHeight = 640;
        var root = applicationContent = new Grid { RowDefinitions = new RowDefinitions("44,*") };
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Background = Brush("#EBFFFFFF") };
        var leading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        leading.Children.Add(ToolbarCommand("image-square", "导入图片", ImportAsync)); blockedForRecovery.Add(leading); toolbar.Children.Add(leading);
        var modeCopy = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        modeCopy.Children.Add(modeTitle); modeCopy.Children.Add(modeSubtitle);
        toolbar.Children.Add(At(new Border { Child = modeCopy, BorderBrush = Brush("#3864748B"), BorderThickness = new(1, 0, 0, 0), Padding = new(10, 0, 0, 0), Margin = new(8, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center }, 1));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        undo = ToolbarCommand("arrow-counter-clockwise", "撤销", () => MoveHistoryAsync(false), iconOnly: true); actions.Children.Add(undo);
        redo = ToolbarCommand("arrow-clockwise", "重做", () => MoveHistoryAsync(true), iconOnly: true); actions.Children.Add(redo);
        history = ToolbarCommand("clock-counter-clockwise", "历史", ShowHistoryAsync); history.IsEnabled = false; history.ContextMenu = historyMenu;
        historyMenu.Opening += (_, e) => { if (!BuildHistoryMenu()) e.Cancel = true; }; actions.Children.Add(history);
        compare = new ToggleButton { Content = "对比原图", MinHeight = 30, FontSize = 12,
            VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
            Classes = { "compare" } };
        compare.IsCheckedChanged += async (_, _) =>
        { if (!updatingCompare) await RunAsync(() => host.Controller.SetCompareOriginalAsync(compare.IsChecked == true)); };
        actions.Children.Add(compare);
        cancel = ToolbarCommand("stop-circle", "取消任务", () => host.Controller.CancelActiveJobAsync()); actions.Children.Add(cancel);
        var remove = ToolbarCommand("trash", "移除选中图片", () => host.Controller.RemoveMediaAsync(
            host.Controller.State.Media.Where(media => media.IsSelected).Select(media => media.Id).ToArray()));
        actions.Children.Add(remove); blockedForRecovery.Add(remove);
        var exportButton = ToolbarCommand("export", "导出", () => { ToggleExport(); return Task.CompletedTask; });
        exportButton.Classes.Add("color-action"); exportButton.Background = Brush("#1769D2"); exportButton.Foreground = Brushes.White; actions.Children.Add(exportButton);
        blockedForRecovery.Add(exportButton);
        var more = ToolbarCommand(ICONS.Setting, "更多", () => Task.CompletedTask);
        moreMenu = CreateMoreMenu(); more.ContextMenu = moreMenu;
        more.Click += (_, _) => { PrepareMoreMenu(); moreMenu.Open(more); }; actions.Children.Add(more);
        accountButton = new DesktopAccountMenu(commonImageLoader) { Execute = (action, snapshot) => RunAsync(() => ExecuteAccountActionAsync(action, snapshot)) }; actions.Children.Add(accountButton);
        this.accounts.Changed += OnAccountChanged; RefreshAccount();
        toolbar.Children.Add(At(actions, 2));
        var toolbarFrame = new Border { Child = toolbar, BoxShadow = new(new BoxShadow { IsInset = true, OffsetY = -1, Color = Color.Parse("#1A1F2937") }) };
        AutomationProperties.SetAutomationId(toolbarFrame, "desktop-workspace-toolbar"); root.Children.Add(toolbarFrame);
        blockedWhileCropping.AddRange(actions.Children.Where(control => control != cancel)); blockedWhileCropping.Add(leading);
        workspacePage = new Grid { ColumnDefinitions = new ColumnDefinitions("60,280,*,320") };
        var rail = new StackPanel { Spacing = 6, Margin = new Thickness(7, 9) };
        foreach (var item in new[] { (WMWorkspaceMode.Crop, "crop", "裁切"), (WMWorkspaceMode.Template, "swatches", "预设"), (WMWorkspaceMode.ColorGrade, "sliders-horizontal", "调色"), (WMWorkspaceMode.MultiFrame, "moon-stars", "多帧") })
        {
            var body = new StackPanel { Spacing = 1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            body.Children.Add(new PhosphorIcon(item.Item2) { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Center });
            body.Children.Add(new TextBlock { Text = item.Item3, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
            var button = new Button { Content = body, Width = 42, Height = 42, Padding = new Thickness(0), Classes = { "color-action" } };
            AutomationProperties.SetName(button, "工作模式 " + item.Item3);
            button.Click += async (_, _) => await RunAsync(() => ChangeModeAsync(item.Item1)); rail.Children.Add(button); modeButtons[item.Item1] = button;
        }
        workspacePage.Children.Add(new Border { Child = rail, Background = Brush("#EEF1F5"), BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(0, 0, 1, 0) });
        var sidebar = new Grid { Background = Brush("#F7F8FA") }; sidebar.Children.Add(templateSidebar);
        modeSidebarScroll = new ScrollViewer { Content = modeSidebar, IsVisible = false }; sidebar.Children.Add(modeSidebarScroll);
        workspacePage.Children.Add(At(sidebar, 1));
        mediaScroll = new ScrollViewer { Content = mediaList, Background = Brush("#F7F8FA"), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        mediaPane = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = Brush("#F7F8FA") };
        mediaPane.Children.Add(status); Grid.SetRow(mediaScroll, 1); mediaPane.Children.Add(mediaScroll);
        var stage = new Grid { Background = Brush("#EDF0F4") }; stage.Children.Add(preview); stage.Children.Add(gpuPreview);
        var emptyContent = new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        var emptyIcon = new PhosphorIcon("image-square") { Width = 58, Height = 58, HorizontalAlignment = HorizontalAlignment.Center };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(emptyIcon, Brush("#CDD3DD")); emptyContent.Children.Add(emptyIcon);
        emptyContent.Children.Add(caption);
        emptyPreview = new Button { Content = emptyContent, Width = 280, Height = 150, Background = Brush("#FAFBFD"), BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Classes = { "color-action" } };
        emptyPreview.Click += async (_, _) => await RunAsync(ImportAsync); AutomationProperties.SetName(emptyPreview, "导入照片开始处理");
        stage.Children.Add(emptyPreview); stage.Children.Add(cropCanvas); stage.Children.Add(appliedCanvas);
        stage.Children.Add(recoveryControls);
        recoveryControls.RecoveryRequested += async request => await RunAsync(() => RecoverWorkspaceAsync(request));
        previewColumn = new Grid { RowDefinitions = new RowDefinitions("*,6,160") }; previewColumn.Children.Add(stage);
        mediaSplitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brush("#F7F8FA"), Height = 6 };
        Grid.SetRow(mediaSplitter, 1); previewColumn.Children.Add(mediaSplitter); Grid.SetRow(mediaPane, 2); previewColumn.Children.Add(mediaPane);
        mediaGrip = new Border { Width = 44, Height = 1, Background = Brush("#AAB2BF"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        Grid.SetRow(mediaGrip, 1); previewColumn.Children.Add(mediaGrip);
        workspacePage.Children.Add(At(previewColumn, 2));
        var work = workspaceInspector = new Grid(); workspacePage.Children.Add(At(work, 3));
        var pages = new Grid(); pages.Children.Add(workspacePage);
        libraryPage = new Grid { RowDefinitions = new RowDefinitions("40,*"), IsVisible = false };
        var libraryNavigation = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.White, Spacing = 8 };
        libraryNavigation.Children.Add(Command("arrow-left", "返回工作台", () => { ShowLibrary(false); return Task.CompletedTask; }));
        libraryNavigation.Children.Add(Command("squares-four", "我的模板", () => { ShowLibrary(true); return Task.CompletedTask; }));
        libraryNavigation.Children.Add(Command("storefront", "模板市场", ShowMarketAsync)); libraryPage.Children.Add(libraryNavigation);
        libraryNavigation.Children.Add(Command("gear", "设置", ShowPreferencesAsync));
        libraryNavigation.Children.Add(adminNavigation);
        Grid.SetRow(templatePage, 1); libraryPage.Children.Add(templatePage); Grid.SetRow(marketPage, 1); marketPage.IsVisible = false; libraryPage.Children.Add(marketPage);
        Grid.SetRow(preferencesPage, 1); preferencesPage.IsVisible = false; libraryPage.Children.Add(preferencesPage);
        Grid.SetRow(resourcesPage, 1); resourcesPage.IsVisible = false; resourcesPage.Deactivate(); libraryPage.Children.Add(resourcesPage);
        Grid.SetRow(diagnosticsPage, 1); diagnosticsPage.IsVisible = false; libraryPage.Children.Add(diagnosticsPage);
        Grid.SetRow(adminPage, 1); adminPage.IsVisible = false; libraryPage.Children.Add(adminPage);
        pages.Children.Add(libraryPage); Grid.SetRow(pages, 1); root.Children.Add(pages);
        ConfigureLibrary(templateSidebar); ConfigureLibrary(templatePage);
        var settings = new StackPanel { Spacing = 12, Margin = new Thickness(16) };
        settings.Children.Add(new TextBlock { Text = "TEMPLATE", FontSize = 9, LineHeight = 14, Foreground = Brushes.SlateGray });
        settings.Children.Add(templateName);
        settings.Children.Add(templateOptions);
        scope.ItemsSource = new[] { new Option<WMApplyScope>(WMApplyScope.Selected, "选中图片"), new Option<WMApplyScope>(WMApplyScope.Current, "当前图片") };
        scope.SelectedIndex = 0; AutomationProperties.SetName(scope, "应用范围"); templateOptions.Children.Add(scope);
        scope.SelectionChanged += (_, _) => { if (!syncingAppliedScope) host.Controller.SetApplyScope(ApplyScope); };
        templateOptions.Children.Add(Command("frame-corners", getTemplate is null ? "应用所选模板" : "应用编辑器当前模板", ApplyTemplateAsync));
        templateOptions.Children.Add(Command("x", "移除模板", () => host.Controller.CommitTemplateAsync(new(null, null), ApplyScope)));
        var exportPanel = new StackPanel { Spacing = 12, Margin = new Thickness(16) };
        exportPanel.Children.Add(Command("arrow-left", "返回参数", () => { ToggleExport(); return Task.CompletedTask; }));
        exportPanel.Children.Add(new TextBlock { Text = "导出成片", FontSize = 15, FontWeight = FontWeight.SemiBold }); exportPanel.Children.Add(exportPending);
        var formats = new List<Option<WMExportFormat>> { new(WMExportFormat.Jpeg8, "JPEG 8-bit") };
        if (host.Capabilities.Probe(WMImagingFeature.Png16).IsAvailable) formats.Add(new(WMExportFormat.Png16, "PNG 16-bit"));
        if (host.Capabilities.Probe(WMImagingFeature.Tiff16).IsAvailable) formats.Add(new(WMExportFormat.Tiff16, "TIFF 16-bit"));
        format.ItemsSource = formats; format.SelectedIndex = 0; AutomationProperties.SetName(format, "导出格式");
        exportPanel.Children.Add(format);
        exportPanel.Children.Add(new TextBlock { Text = "JPEG 质量" }); exportPanel.Children.Add(quality);
        exportPanel.Children.Add(new TextBlock { Text = "最长边（0 为原始分辨率）" }); exportPanel.Children.Add(maximumEdge);
        exportRun = Command("export", "导出选中图片", ExportAsync); exportPanel.Children.Add(exportRun);
        exportRun.Classes.Add("color-action"); exportRun.Background = Brush("#1769D2"); exportRun.Foreground = Brushes.White;
        exportRetry = Command("arrows-clockwise", "重试失败项", () => host.Controller.RetryFailedExportAsync()); exportPanel.Children.Add(exportRetry); exportPanel.Children.Add(exportResults);
        format.SelectionChanged += async (_, _) => await UpdateExportParametersAsync();
        quality.ValueChanged += async (_, _) => await UpdateExportParametersAsync(); maximumEdge.ValueChanged += async (_, _) => await UpdateExportParametersAsync();
        exportSettings = new ScrollViewer { Content = exportPanel, Background = Brush("#F7F8FA"), IsVisible = false };
        normalSettings = new ScrollViewer { Content = settings, Background = Brush("#FBFBFC") };
        cropSettings = new ScrollViewer { Content = cropControls, Background = Brush("#FBFBFC"), IsVisible = false };
        work.Children.Add(normalSettings); work.Children.Add(cropSettings); work.Children.Add(exportSettings);
        appliedSettings = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Background = Brush("#FBFBFC"), IsVisible = false };
        appliedSettings.Children.Add(appliedInspector);
        var appliedFooter = new StackPanel { Margin = new Thickness(12), Spacing = 8 };
        appliedFooter.Children.Add(appliedScope);
        var appliedActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        appliedActions.Children.Add(Command("x", "取消预览", () => appliedSession.DiscardAsync()));
        appliedActions.Children.Add(Command("pencil", "完整编辑", OpenAppliedDesignerAsync)); appliedFooter.Children.Add(appliedActions);
        appliedCommit = Command("check", "应用模板", async () => { await appliedSession.CommitAsync(); ShowToast("模板已应用"); });
        appliedCommit.Classes.Add("color-action"); appliedCommit.Background = Brush("#1769D2"); appliedCommit.Foreground = Brushes.White; appliedFooter.Children.Add(appliedCommit);
        Grid.SetRow(appliedFooter, 1); appliedSettings.Children.Add(appliedFooter); work.Children.Add(appliedSettings);
        appliedScope.IsCheckedChanged += (_, _) => { if (!syncingAppliedScope) host.Controller.SetApplyScope(appliedScope.IsChecked == true ? WMApplyScope.Selected : WMApplyScope.Current); };
        appliedInspector.PrimarySourceSize = () => host.Controller.State.CurrentMedia?.Artifact is { } source ? (source.Width, source.Height) : null;
        appliedInspector.GetFrame = () => appliedCanvas.CurrentFrame; appliedInspector.ReportError = error => ShowToast(error, true);
        appliedInspector.PickResourceAsync = PickInspectorResourceAsync;
        appliedInspector.DuplicateRequested = DuplicateAppliedLayer;
        appliedInspector.DeleteRequested = id => RunAsync(() => DeleteAppliedLayerAsync(id));
        appliedInspector.EditTextContentRequested = id => RunAsync(() => EditAppliedTextAsync(id));
        work.Children.Add(colorControls); colorControls.IsVisible = false;
        work.Children.Add(multiFrameControls); multiFrameControls.IsVisible = false;
        work.Children.Add(collageControls); collageControls.IsVisible = false;
        collageControls.DraftChanged += async draft => await RunAsync(() => host.Controller.UpdateCollageDraftAsync(draft));
        collageControls.SaveRequested += async () => await RunAsync(async () => { await host.Controller.CommitCollageDraftAsync(); ThrowWorkspaceError(); ShowToast("拼图配置已保存"); });
        collageControls.DiscardRequested += async () => await RunAsync(() => host.Controller.DiscardTransientEditsAsync());
        collageControls.ExportRequested += ToggleExport;
        collageControls.RunRequested += async () => await RunAsync(async () =>
        {
            if (host.Controller.State.CollageTool.IsBusy) { await host.Controller.CancelActiveJobAsync(); return; }
            await host.Controller.CommitCollageDraftAsync(); await host.Controller.ExecuteCollageAsync(); ThrowWorkspaceError(); ShowToast("拼图已生成");
        });
        multiFrameControls.DraftChanged += async draft => await RunAsync(() => host.Controller.UpdateMultiFrameDraftAsync(draft));
        multiFrameControls.PreviewRequested += async () => await RunAsync(() => host.Controller.PreviewMultiFrameAsync());
        multiFrameControls.ApplyRequested += async () => await RunAsync(async () =>
        {
            await host.Controller.CommitMultiFrameDraftAsync();
            await host.Controller.ExecuteMultiFrameAsync(); ThrowWorkspaceError(); ShowToast("多帧合成已应用");
        });
        multiFrameControls.SaveRequested += async () => await RunAsync(async () =>
        { await host.Controller.CommitMultiFrameDraftAsync(); ThrowWorkspaceError(); ShowToast("多帧配置已保存"); });
        multiFrameControls.DiscardRequested += async () => await RunAsync(() => host.Controller.DiscardTransientEditsAsync());
        multiFrameControls.CancelRequested += async () => await RunAsync(() => host.Controller.CancelActiveJobAsync());
        multiFrameControls.ExportRequested += ToggleExport;
        colorControls.RecipeChanged += async recipe => await RunAsync(() => host.Controller.UpdateColorDraftAsync(recipe));
        colorControls.ScopeChanged += value => host.Controller.SetApplyScope(value);
        colorControls.ApplyRequested += async () => await RunAsync(async () =>
        { await host.Controller.CommitColorDraftAsync(host.Controller.State.ApplyScope); ThrowWorkspaceError(); ShowToast("调色已应用"); });
        colorControls.CancelRequested += async () => await RunAsync(() => host.Controller.DiscardTransientEditsAsync());
        colorControls.ChooseReferenceRequested += async () => await RunAsync(ChooseColorReferenceAsync);
        colorControls.ClearReferenceRequested += async () => await RunAsync(() => host.Controller.ClearColorReferenceAsync());
        colorControls.SavePresetRequested += async name => await RunAsync(async () =>
        { await host.Controller.SaveColorPresetAsync(name); ShowToast("调色风格已保存"); });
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
        status.Margin = new Thickness(10, 7); status.FontSize = 11;
        var overlay = new Grid(); overlay.Children.Add(root);
        overlay.Children.Add(toast); Content = overlay;
        host.Controller.Changed += OnStateChanged;
        KeyDown += HandleWorkspaceShortcut;
        templateLibrary.Library.Changed += OnLibraryChanged;
        SizeChanged += (_, _) => { workspacePage.ColumnDefinitions[0].Width = new GridLength(Bounds.Width <= 1120 ? 56 : 60); workspacePage.ColumnDefinitions[1].Width = new GridLength(Bounds.Width <= 1120 ? 240 : 280); workspacePage.ColumnDefinitions[3].Width = new GridLength(Bounds.Width <= 1120 ? 300 : 320); };
        Opened += async (_, _) => await RunAsync(async () => { if (workingRoot is null) await application.Settings.LoadAsync(); await host.CreateAsync(); initialized = true; Refresh(); await templateLibrary.Library.RefreshChangedAsync(); RefreshLibrary(); if (workingRoot is null) _ = RefreshStoredAccountAsync(); });
        Closing += async (_, e) =>
        {
            moreMenu.Close();
            historyMenu.Close();
            accountButton.Close();
            if (closed) return;
            e.Cancel = true;
            if (closing || editingApplied) return;
            closing = true;
            host.Controller.CancelCurrentOperation();
            try
            {
                if (OwnedWindows.FirstOrDefault(dialog => dialog is not MainWindow && dialog.IsVisible) is { } accountDialog) { accountDialog.Activate(); return; }
                foreach (var commonImage in commonImageWindows.ToArray()) await commonImage.DisposeAsync();
                foreach (var designer in designers.ToArray())
                    if (!await designer.RequestCloseAsync()) return;
                await accountButton.DisposeAsync();
                // Cancel navigation targets before draining settings commands which
                // can be awaiting those targets. Keep the workspace alive meanwhile.
                diagnosticsPage.Deactivate(); preferencesPage.Dispose(); resourcesPage.Dispose();
                await Task.WhenAll(preferencesPage.PendingDisposal, resourcesPage.PendingDisposal);
                // Remove image consumers before releasing their owned bitmaps. Closing is
                // asynchronous, so the compositor can still render this window until Close.
                Content = null;
                gpuPreview.Dispose();
                await diagnosticsPage.DisposeAsync();
                await adminPage.DisposeAsync();
                await appliedSession.DisposeAsync(); appliedInspector.Dispose(); appliedCanvas.Dispose();
                this.accounts.Changed -= OnAccountChanged; await marketPage.DisposeAsync();
                await host.DisposeAsync();
                templateLibrary.Library.Changed -= OnLibraryChanged;
                await templateLibrary.DisposeAsync();
                foreach (var bitmap in templateBitmaps.Values) bitmap.Dispose(); templateBitmaps.Clear();
                host.Controller.Changed -= OnStateChanged;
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
        stage.AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = !wasCropping && !host.Controller.State.MultiFrameTool.IsBusy && e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None);
        stage.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            var files = e.Data.GetFiles()?.OfType<IStorageFile>().ToArray();
            if (wasCropping || host.Controller.State.MultiFrameTool.IsBusy || files is not { Length: > 0 }) return;
            await RunAsync(() => ImportFilesAsync(files));
        });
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
        catch (Exception ex) { ShowToast(ex.Message, true); }
    }

    private async Task ChangeModeAsync(WMWorkspaceMode mode)
    {
        if (!initialized || recovering || host.Controller.State.Recovery is not null || appliedSession.IsCommitting || host.Controller.State.MultiFrameTool.IsBusy || host.Controller.State.CollageTool.IsBusy) return;
        if (mode == WMWorkspaceMode.Crop)
        {
            if (host.Controller.State.HasTransientEdits) { ShowToast("请先应用、保存或取消当前调整"); return; }
            await host.Controller.BeginCropEditAsync(); cropCanvas.Focus(); return;
        }
        if (host.Controller.State.TransientEditMode == WMWorkspaceMode.Crop)
        { ShowToast("请先应用或取消裁切"); return; }
        if (host.Controller.State.TransientEditMode == WMWorkspaceMode.Template)
        { ShowToast("请先应用或取消模板预览"); return; }
        if (host.Controller.State.TransientEditMode == WMWorkspaceMode.MultiFrame) await host.Controller.CommitMultiFrameDraftAsync();
        if (host.Controller.State.TransientEditMode == WMWorkspaceMode.Collage) await host.Controller.CommitCollageDraftAsync();
        await host.Controller.SetModeAsync(mode);
        if (mode == WMWorkspaceMode.ColorGrade) host.Controller.SetApplyScope(WMApplyScope.Current);
        ShowLibrary(false);
    }

    private void ConfigureLibrary(TemplateLibraryControls control)
    {
        control.OpenLibraryRequested += () => ShowLibrary(true);
        control.RefreshRequested += async () => await RunAsync(() => templateLibrary.Library.RefreshChangedAsync());
        control.CreateRequested += async () => await RunAsync(CreateTemplateAsync);
        control.ImportRequested += async () => await RunAsync(ImportTemplateAsync);
        control.EditRequested += async item => await RunAsync(() => EditTemplateAsync(item.ID));
        control.DeleteRequested += async item => await RunAsync(() => DeleteTemplateAsync(item));
        control.UploadRequested += async item => await RunAsync(() => UploadTemplateAsync(item));
        control.UndoDeleteRequested += async () => await RunAsync(UndoDeleteTemplateAsync);
        control.ApplyRequested += async item => await RunAsync(async () =>
        {
            selectedTemplate = item; ShowLibrary(false); RefreshLibrary();
            await ApplyTemplateAsync();
        });
    }

    private void ShowLibrary(bool visible)
    {
        preferencesPage.Deactivate();
        HideAdmin();
        diagnosticsPage.Deactivate(); diagnosticsPage.IsVisible = false; resourcesPage.Deactivate();
        showingLibrary = visible; workspacePage.IsVisible = !visible; libraryPage.IsVisible = visible;
        if (visible) { templatePage.IsVisible = true; marketPage.IsVisible = preferencesPage.IsVisible = resourcesPage.IsVisible = false; }
        RefreshLibrary();
    }

    private async Task ShowMarketAsync()
    {
        preferencesPage.Deactivate();
        HideAdmin();
        diagnosticsPage.Deactivate(); diagnosticsPage.IsVisible = false;
        showingLibrary = true; workspacePage.IsVisible = false; libraryPage.IsVisible = true; templatePage.IsVisible = preferencesPage.IsVisible = resourcesPage.IsVisible = false; resourcesPage.Deactivate(); marketPage.IsVisible = true;
        marketPage.RefreshDownloads();
        if (!marketInitialized) { marketInitialized = true; await marketPage.ActivateAsync(WMTemplateMarketCategory.Recommended, ""); }
    }

    private async Task ShowPreferencesAsync()
    {
        HideAdmin();
        diagnosticsPage.Deactivate(); diagnosticsPage.IsVisible = false;
        showingLibrary = true; workspacePage.IsVisible = false; libraryPage.IsVisible = true;
        templatePage.IsVisible = marketPage.IsVisible = resourcesPage.IsVisible = false; resourcesPage.Deactivate(); preferencesPage.IsVisible = true;
        await preferencesPage.LoadAsync();
    }
    private async Task ShowResourcesAsync()
    {
        preferencesPage.Deactivate();
        HideAdmin();
        diagnosticsPage.Deactivate(); diagnosticsPage.IsVisible = false;
        showingLibrary = true; workspacePage.IsVisible = false; libraryPage.IsVisible = true;
        templatePage.IsVisible = marketPage.IsVisible = preferencesPage.IsVisible = false; resourcesPage.IsVisible = true;
        await resourcesPage.ActivateAsync();
    }
    private async Task ShowDiagnosticsAsync()
    {
        preferencesPage.Deactivate();
        HideAdmin();
        showingLibrary = true; workspacePage.IsVisible = false; libraryPage.IsVisible = true;
        templatePage.IsVisible = marketPage.IsVisible = preferencesPage.IsVisible = resourcesPage.IsVisible = false; resourcesPage.Deactivate();
        diagnosticsPage.IsVisible = true; await diagnosticsPage.ActivateAsync();
    }
    private void HideAdmin() { adminPage.Deactivate(); adminPage.IsVisible = false; }
    private async Task ShowAdminAsync()
    {
        adminPage.RefreshAuthorization();
        if (!adminPage.Session.IsAuthorized) { ShowToast("当前账号没有管理员权限。", true); return; }
        preferencesPage.Deactivate();
        diagnosticsPage.Deactivate(); diagnosticsPage.IsVisible = false;
        showingLibrary = true; workspacePage.IsVisible = false; libraryPage.IsVisible = true;
        templatePage.IsVisible = marketPage.IsVisible = preferencesPage.IsVisible = resourcesPage.IsVisible = false; resourcesPage.Deactivate();
        adminPage.IsVisible = true; await adminPage.ActivateAsync();
    }
    private async Task OpenMembershipAsync()
    {
        if (!accounts.State.IsAuthenticated) { await OpenAccountAsync(NativeAccountMode.Login); if (!accounts.State.IsAuthenticated) return; }
        var dialog = new MembershipWindow(application.Membership, accounts, application.External); dialog.Notice += ShowToast;
        await dialog.ShowDialog<bool>(this);
    }

    private async Task RefreshStoredAccountAsync()
    {
        try { await accounts.RefreshAsync(); }
        catch (Exception ex) { if (!closed) ShowToast(ex.Message, true); }
    }
    private void OnAccountChanged() => Dispatcher.UIThread.Post(() => { if (!closed) { RefreshAccount(); marketPage.RefreshAccount(); } });
    private void RefreshAccount()
    {
        adminPage.RefreshAuthorization();
        adminMenu.IsVisible = adminNavigation.IsVisible = adminPage.Session.IsAuthorized;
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
        if (accountDialogs.FirstOrDefault(dialog => dialog.IsVisible) is { } existing) { existing.Activate(); return; }
        AccountWindow? dialog = null;
        dialog = new AccountWindow(accounts, (title, text) => NativeDialogs.ConfirmAsync(dialog!, title, text), application.External.OpenUrlAsync, mode);
        dialog.Notice += ShowToast; accountDialogs.Add(dialog);
        try { await dialog.ShowDialog<bool>(this); } finally { accountDialogs.Remove(dialog); RefreshAccount(); }
    }
    private async Task UploadTemplateAsync(WMTemplateList item)
    {
        if (!accounts.State.IsAuthenticated) { await OpenAccountAsync(NativeAccountMode.Login); if (!accounts.State.IsAuthenticated) return; }
        var dialog = new TemplateUploadWindow(marketplace, item); dialog.Notice += ShowToast;
        await dialog.ShowDialog<bool>(this);
    }
    private async Task<bool> ConfirmOnUiAsync(string title, string text)
    {
        if (Dispatcher.UIThread.CheckAccess()) return await ConfirmAsync(title, text);
        return await Dispatcher.UIThread.InvokeAsync(() => ConfirmAsync(title, text));
    }

    private void ToggleExport()
    { showingExport = !showingExport; ShowLibrary(false); Refresh(); }

    private Task UpdateExportParametersAsync()
    {
        if (!initialized || syncingExport) return Task.CompletedTask;
        var draft = host.Controller.State.ExportTool.Draft;
        return RunAsync(() => host.Controller.UpdateExportDraftAsync(draft with
        {
            Format = format.SelectedItem is Option<WMExportFormat> option ? option.Value : WMExportFormat.Jpeg8,
            Quality = (int)(quality.Value ?? 92), MaximumLongEdge = maximumEdge.Value is > 0 ? (int?)maximumEdge.Value : null
        }));
    }

    private void OnLibraryChanged()
    {
        if (Interlocked.Exchange(ref libraryRefreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref libraryRefreshQueued, 0); if (!closed && !closing) RefreshLibrary(); });
    }

    private void RefreshLibrary()
    {
        var items = templateLibrary.Library.Templates;
        if (selectedTemplate is not null) selectedTemplate = items.FirstOrDefault(item => item.ID == selectedTemplate.ID);
        var active = items.Select(item => item.Src).Where(url => !string.IsNullOrEmpty(url)).ToHashSet(StringComparer.Ordinal);
        foreach (var url in templateBitmaps.Keys.Where(url => !active.Contains(url)).ToArray()) { templateBitmaps[url].Dispose(); templateBitmaps.Remove(url); }
        templateSidebar.Present(items, selectedTemplate?.ID ?? host.Controller.State.TemplateId, Image, undoDeleteToken is not null);
        // The original full library exposes recovery in the bottom toast. The
        // workbench sidebar retains its existing fallback for a dismissed notice.
        if (showingLibrary) templatePage.Present(items, selectedTemplate?.ID, Image);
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
        var id = await new NewTemplateWindow(templateLibrary).ShowDialog<string?>(this);
        if (id is null) return;
        await templateLibrary.Library.RefreshChangedAsync(); await EditTemplateAsync(id);
    }

    private async Task EditTemplateAsync(string id)
    {
        var path = templateLibrary.ConfigPath(id);
        var document = await Watermark.Editor.WMTemplateDocument.LoadAsync(path);
        OpenDesigner(new MainWindow(document, path, templateLibrary.TemplatesRoot, resources: application.Resources,
            saveTemplate: (draft, root) => Path.GetRelativePath(templateLibrary.TemplatesRoot, Path.GetFullPath(root)) == "."
                ? templateLibrary.SaveAsync(draft)
                : new WMTemplateStore().SaveAsync(draft, root)));
    }

    private void OpenDesigner(MainWindow designer, bool modal = false)
    {
        designers.Add(designer); designer.Closed += (_, _) => designers.Remove(designer);
        // Library-owned saves already refreshed the entry. Rescan external save roots
        // without invalidating and publishing the same fingerprint a second time.
        designer.TemplateSaved += saved => { _ = RunAsync(() => templateLibrary.Library.RefreshChangedAsync()); };
        if (modal) _ = designer.ShowDialog(this); else designer.Show(this);
    }

    private async Task ImportTemplateAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "导入模板 config.json", FileTypeFilter = [new FilePickerFileType("模板") { Patterns = ["*.json"] }] });
        var path = files.FirstOrDefault()?.TryGetLocalPath(); if (path is null) return;
        var document = await Watermark.Editor.WMTemplateDocument.LoadAsync(path);
        var replace = File.Exists(templateLibrary.ConfigPath(document.ID));
        if (replace && !await ConfirmAsync("替换模板", $"替换本机“{document.Name}”？")) return;
        await templateLibrary.ImportAsync(path, replace); RefreshLibrary(); ShowToast("模板已导入");
    }

    private async Task DeleteTemplateAsync(WMTemplateList item)
    {
        if (deletingTemplate || restoringTemplates.Count > 0) return;
        deletingTemplate = true;
        SetTemplateLibraryBusy();
        try
        {
            if (!await ConfirmAsync("删除模板", $"将“{item.Canvas.Name}”移到回收区？")) return;
            var result = await templateLibrary.Local.DeleteLocalAsync(item.ID);
            if (!result.IsSuccess) throw new IOException(result.Message);
            var token = undoDeleteToken = result.UndoToken;
            await templateLibrary.Library.RefreshChangedAsync(); RefreshLibrary();
            if (closing || closed) return;
            toast.Show("模板已移到回收区。", false, string.IsNullOrWhiteSpace(token) ? null : "撤销删除",
                string.IsNullOrWhiteSpace(token) ? null : () => { _ = RunAsync(() => UndoDeleteTemplateAsync(token)); });
        }
        finally { deletingTemplate = false; SetTemplateLibraryBusy(); }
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

    private Task<bool> ConfirmAsync(string title, string text) => NativeDialogs.ConfirmAsync(
        OwnedWindows.LastOrDefault(dialog => dialog is not MainWindow && dialog.IsVisible) ?? this, title, text);

    private void RefreshModeSidebar(WMWorkspaceState state)
    {
        var mode = state.TransientEditMode == WMWorkspaceMode.Crop ? WMWorkspaceMode.Crop : state.Mode;
        foreach (var (kind, button) in modeButtons)
        {
            button.Background = mode == kind ? Brushes.White : Brushes.Transparent; button.Foreground = Brush(mode == kind ? "#155FCF" : "#5D6674");
            button.BorderBrush = Brush(mode == kind ? "#B5CBEA" : "#00000000"); button.BorderThickness = new Thickness(mode == kind ? 1 : 0);
            button.IsEnabled = !appliedSession.IsCommitting && !state.MultiFrameTool.IsBusy && !state.CollageTool.IsBusy && (kind != WMWorkspaceMode.ColorGrade || host.ColorEngine.Capability.IsAvailable);
        }
        modeTitle.Text = mode switch { WMWorkspaceMode.ColorGrade => "调色工作台", WMWorkspaceMode.MultiFrame => "多帧合成", WMWorkspaceMode.Crop => "裁切与几何", WMWorkspaceMode.Collage => "拼接图片", _ => "模板预设" };
        modeSubtitle.Text = mode switch { WMWorkspaceMode.ColorGrade => "参考风格与精细调色", WMWorkspaceMode.MultiFrame => "星轨 · 降噪 · 静态星空", WMWorkspaceMode.Crop => "裁切 · 旋转 · 拉直", WMWorkspaceMode.Collage => "照片排序与横纵拼接", _ => "统一海报模板" };
        templateSidebar.IsVisible = mode == WMWorkspaceMode.Template; modeSidebarScroll.IsVisible = !templateSidebar.IsVisible;
        var signature = mode + ":" + state.CurrentMediaId + ":" + string.Join('|', state.ColorGradeTool.Presets.Select(item => item.Id + item.Name)) + ":" + string.Join('|', state.MultiFrameTool.Draft.Roles.Select(pair => pair.Key + pair.Value));
        if (signature == modeSidebarSignature) return;
        modeSidebarSignature = signature; modeSidebar.Children.Clear();
        modeSidebar.Children.Add(new TextBlock { Text = mode == WMWorkspaceMode.Crop ? "Crop & Geometry" : mode == WMWorkspaceMode.ColorGrade ? "Color Studio" : mode == WMWorkspaceMode.Collage ? "Photo Collage" : "Multi-frame Stack", Foreground = Brushes.SlateGray, FontSize = 11 });
        modeSidebar.Children.Add(new TextBlock { Text = modeTitle.Text, FontSize = 16, FontWeight = FontWeight.SemiBold });
        if (mode == WMWorkspaceMode.Crop)
            modeSidebar.Children.Add(new TextBlock { Text = "在中央画布拖动图片或裁切框。\n\n滚轮  缩放\n方向键  微调\nShift  加速\nEnter  应用\nEsc  取消", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SlateGray });
        else if (mode == WMWorkspaceMode.ColorGrade)
        {
            modeSidebar.Children.Add(Command("image-square", "选择调色参考图", ChooseColorReferenceAsync));
            foreach (var preset in state.ColorGradeTool.Presets) modeSidebar.Children.Add(Command("palette", preset.Name, () => host.Controller.ApplyColorPresetAsync(preset.Id)));
        }
        else if (mode == WMWorkspaceMode.MultiFrame)
            foreach (var media in state.Media)
                modeSidebar.Children.Add(Command("image", media.DisplayName + (state.MultiFrameTool.Draft.Roles.GetValueOrDefault(media.Id) switch { WMFrameRole.Light => " · Light", WMFrameRole.Dark => " · Dark", _ => " · 排除" }), () =>
                {
                    var draft = host.Controller.State.MultiFrameTool.Draft;
                    return host.Controller.UpdateMultiFrameDraftAsync(draft with { Roles = new Dictionary<string, WMFrameRole?>(draft.Roles) { [media.Id] = draft.Roles.GetValueOrDefault(media.Id) == WMFrameRole.Light ? null : WMFrameRole.Light } });
                }));
    }

    private void OnStateChanged(WMWorkspaceState state)
    {
        if (Interlocked.Exchange(ref refreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref refreshQueued, 0); if (!closed) Refresh(); });
    }

    private void Refresh()
    {
        applicationContent.IsEnabled = !editingApplied;
        var state = host.Controller.State;
        if (state.Activity != WMWorkspaceActivity.Loading && state.SessionId is not null
            && gpuCapabilityGeneration != state.SessionGeneration && gpuPreview.Capability is { } capability)
        {
            gpuCapabilityGeneration = state.SessionGeneration;
            _ = RunAsync(() => host.Controller.SetColorPreviewCapabilityAsync(capability), allowWhileEditing: true);
        }
        if (state.Recovery is null && state.ErrorMessage is { Length: > 0 } error && error != lastError) ShowToast(error, true);
        lastError = state.ErrorMessage;
        var cropping = state.TransientEditMode == WMWorkspaceMode.Crop;
        RefreshModeSidebar(state);
        mediaPane.IsVisible = mediaSplitter.IsVisible = mediaGrip.IsVisible = !cropping;
        if (cropping) { previewColumn.RowDefinitions[1].Height = new GridLength(0); previewColumn.RowDefinitions[2].Height = new GridLength(0); }
        else if (wasCropping) { previewColumn.RowDefinitions[1].Height = new GridLength(6); previewColumn.RowDefinitions[2].Height = new GridLength(160); }
        var coloring = !cropping && state.Mode == WMWorkspaceMode.ColorGrade;
        var stacking = !cropping && state.Mode == WMWorkspaceMode.MultiFrame;
        var collaging = !cropping && state.Mode == WMWorkspaceMode.Collage;
        normalSettings.IsVisible = !showingExport && !cropping && !coloring && !stacking && !collaging;
        collageControls.IsVisible = !showingExport && collaging;
        cropSettings.IsVisible = !showingExport && cropping; colorControls.IsVisible = !showingExport && coloring; multiFrameControls.IsVisible = !showingExport && stacking;
        exportSettings.IsVisible = showingExport;
        templateName.Text = selectedTemplate?.Canvas.Name ?? templateLibrary.Library.Templates.FirstOrDefault(item => item.ID == state.TemplateId)?.Canvas.Name ?? (state.TemplateId is null ? "未选择模板" : "已应用模板");
        templateOptions.IsVisible = selectedTemplate is not null || getTemplate is not null || state.TemplateId is not null;
        syncingAppliedScope = true;
        scope.SelectedItem = scope.Items.OfType<Option<WMApplyScope>>().First(item => item.Value == state.ApplyScope);
        syncingAppliedScope = false;
        syncingExport = true;
        try
        {
            format.SelectedItem = format.Items.OfType<Option<WMExportFormat>>().FirstOrDefault(item => item.Value == state.ExportTool.Draft.Format) ?? format.Items[0];
            quality.Value = state.ExportTool.Draft.Quality;
            maximumEdge.Value = state.ExportTool.Draft.MaximumLongEdge == -1 ? state.ExportTool.Draft.CustomMaximumLongEdge : state.ExportTool.Draft.MaximumLongEdge ?? 0;
        }
        finally { syncingExport = false; }
        exportPending.IsVisible = state.HasTransientEdits;
        exportRun.IsEnabled = state.ExportTool.IsBusy || !state.HasTransientEdits && state.Media.Any(media => media.IsSelected);
        if (exportRun.Content is StackPanel exportLabel && exportLabel.Children.OfType<TextBlock>().FirstOrDefault() is { } text)
            text.Text = state.ExportTool.IsBusy ? "取消导出" : "导出选中图片";
        exportRetry.IsVisible = state.ExportTool.FailedMediaIds.Count > 0; exportRetry.IsEnabled = !state.ExportTool.IsBusy && !state.HasTransientEdits;
        quality.IsEnabled = state.ExportTool.Draft.Format == WMExportFormat.Jpeg8 && !state.ExportTool.IsBusy;
        format.IsEnabled = maximumEdge.IsEnabled = !state.ExportTool.IsBusy;
        exportResults.Children.Clear();
        if (state.ExportTool.IsBusy) exportResults.Children.Add(new TextBlock { Text = state.Message, TextWrapping = TextWrapping.Wrap });
        foreach (var result in state.ExportTool.Results) exportResults.Children.Add(new TextBlock { Text = result.SuggestedFileName + (result.Status == WMExportItemStatus.Succeeded ? " · 完成" : " · " + result.ErrorMessage), TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = result.Status == WMExportItemStatus.Succeeded ? Brushes.SlateGray : Brushes.Firebrick });
        if (state.ColorGradeTool.Reference.PreviewUrl != referenceUrl)
        {
            using var stream = state.ColorGradeTool.Reference.PreviewUrl is { } url ? host.Surfaces.OpenRead(url) : null;
            var bitmap = stream is null ? null : Bitmap.DecodeToWidth(stream, 256);
            referenceBitmap?.Dispose(); referenceBitmap = bitmap; referenceUrl = state.ColorGradeTool.Reference.PreviewUrl;
        }
        colorControls.Present(state, host.ColorEngine.Capability.IsAvailable, referenceBitmap);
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
            if (!wasCropping) { cropCanvas.FitView(); cropCanvas.Focus(); }
            cropCanvas.SetSettings(state.CropTool.Draft);
            cropControls.Present(state.CropTool.Draft, cropMedia.Artifact.Width, cropMedia.Artifact.Height);
        }
        wasCropping = cropping;
        updatingCompare = true;
        try { compare.IsChecked = state.IsComparingOriginal; }
        finally { updatingCompare = false; }
        undo.IsEnabled = !cropping && state.CanUndo; redo.IsEnabled = !cropping && state.CanRedo; cancel.IsEnabled = state.CanCancel;
        RefreshHistory(state);
        if (appliedSession.IsCommitting || state.MultiFrameTool.IsBusy || state.CollageTool.IsBusy)
        {
            foreach (var control in blockedWhileCropping) control.IsEnabled = false;
            undo.IsEnabled = redo.IsEnabled = false; compare.IsEnabled = false; mediaScroll.IsEnabled = false;
        }
        cancel.IsEnabled |= state.MultiFrameTool.IsBusy || state.CollageTool.IsBusy;
        status.Text = state.CanCancel ? state.Message + $"  {state.Progress:0}%" : $"{state.Media.Count} 张图片 · 已选 {state.Media.Count(media => media.IsSelected)} 张";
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
        var signature = state.SessionId + string.Join('|', state.Media.Select(media =>
            $"{media.Id}:{media.IsSelected}:{host.Controller.GetMediaPreviewUrl(media.Id)}")) + state.CurrentMediaId;
        if (signature == mediaSignature) { collageControls.Present(state, MediaThumbnail); return; }
        mediaSignature = signature; mediaList.Children.Clear();
        if (state.Media.Count == 0) mediaList.Children.Add(new Border { Child = new TextBlock { Text = "导入图片后，素材会显示在这里", FontSize = 11, Foreground = Brushes.SlateGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16) }, Height = 54, BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Margin = new Thickness(4) });
        var activeIds = state.Media.Select(media => media.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var removed in thumbnails.Keys.Where(id => !activeIds.Contains(id)).ToArray())
        { thumbnails[removed].Bitmap.Dispose(); thumbnails.Remove(removed); }
        foreach (var media in state.Media)
        {
            var row = new Grid { Width = 108, Height = 76, Margin = new Thickness(4), ClipToBounds = true };
            var selected = new CheckBox { IsChecked = media.IsSelected, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(selected, "选择 " + media.DisplayName);
            selected.IsCheckedChanged += async (_, _) => await RunAsync(() => host.Controller.ToggleMediaSelectionAsync(media.Id));
            var content = new StackPanel { Spacing = 5 };
            if (MediaThumbnail(media) is { } thumbnail)
                content.Children.Add(new Image { Source = thumbnail, Height = 76, Width = 108, Stretch = Stretch.UniformToFill });

            var button = new Button { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0), BorderThickness = new Thickness(1), BorderBrush = state.CurrentMediaId == media.Id ? Brush("#2F81FF") : Brush("#DFE4EA"), Background = Brushes.White };
            AutomationProperties.SetName(button, media.DisplayName);
            ToolTip.SetTip(button, media.DisplayName);
            button.Click += async (_, _) => await RunAsync(() => host.Controller.SelectMediaAsync(media.Id));
            selected.HorizontalAlignment = HorizontalAlignment.Left; selected.VerticalAlignment = VerticalAlignment.Top; selected.Margin = new Thickness(5); selected.MinWidth = 0;
            row.Children.Add(button); row.Children.Add(selected); mediaList.Children.Add(row);
        }
        collageControls.Present(state, MediaThumbnail);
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
        workspaceInspector.IsEnabled = templateSidebar.IsEnabled = modeSidebarScroll.IsEnabled = !needsRecovery && !recovering;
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
        recovering = true; Refresh();
        try
        {
            if (request.Action == WMWorkspaceRecoveryAction.DiscardSession
                && !await ConfirmAsync("放弃这个会话", "将删除此工作台的暂存素材和编辑记录，原始照片与模板库不受影响。继续吗？")) return;
            if (!ReferenceEquals(recovery, host.Controller.State.Recovery)) return;
            await appliedSession.StopPendingPreviewAsync();
            var opened = await host.RecoverAsync(request);
            if (request.Action == WMWorkspaceRecoveryAction.DiscardSession) { await host.CreateAsync(); ShowToast("已放弃该会话"); }
            else if (opened) ShowToast("工作台已恢复");
            else if (host.Controller.State.Recovery is null) ShowToast(host.Controller.State.ErrorMessage ?? "恢复未完成", true);
        }
        finally { recovering = false; if (!closed && !closing) Refresh(); }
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
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        { Title = "选择调色参考图", AllowMultiple = false, FileTypeFilter = [FilePickerFileTypes.ImageAll] });
        if (files.FirstOrDefault() is not { } file) return;
        await using var source = new WMPhotoImportSource(file.Name, async token =>
        { token.ThrowIfCancellationRequested(); return await file.OpenReadAsync(); });
        await host.Controller.ImportColorReferenceAsync(source); ThrowWorkspaceError(); ShowToast("参考风格已匹配");
    }

    private async Task<string?> PickInspectorResourceAsync(InspectorResourceKind kind)
    {
        if (!CanEditApplied) return null;
        editingApplied = true; Refresh();
        try { return await NativeResourcePicker.PickAsync(this, kind, application.Resources); }
        finally { editingApplied = false; if (!closed) Refresh(); }
    }

    private bool CanEditApplied => !closed && !closing && !editingApplied && !appliedSession.IsCommitting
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
        editingApplied = true; Refresh();
        try
        {
            await TemplateLayerCommands.DeleteAsync(origin, id,
                (name, count) => ConfirmAsync("删除图层", $"删除“{name}”及其 {count} 个子图层？删除后仍可通过撤销恢复。"),
                () => !closed && !closing && !appliedSession.IsCommitting && ReferenceEquals(appliedSession.Editor, origin));
        }
        finally { editingApplied = false; if (!closed) Refresh(); }
    }

    private async Task EditAppliedTextAsync(string id)
    {
        if (!CanEditApplied) return;
        var origin = appliedSession.Editor!;
        editingApplied = true; Refresh();
        try
        {
            await NativeTextContentDialog.EditAsync(this, origin, id,
                () => !closed && !closing && !appliedSession.IsCommitting && ReferenceEquals(appliedSession.Editor, origin));
        }
        finally { editingApplied = false; if (!closed) Refresh(); }
    }

    private Task MoveHistoryAsync(bool forward)
    {
        if (closed || closing || editingApplied || appliedSession.IsCommitting) return Task.CompletedTask;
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
        if (closed || closing || editingApplied || appliedSession.IsCommitting) return;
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
        if (!CanEditApplied) return;
        var expectedEditor = appliedSession.Editor;
        await appliedSession.WaitForPreviewAsync();
        if (!CanEditApplied || appliedSession.Editor is not { } editor || !ReferenceEquals(expectedEditor,editor)) return;
        var instance = new NativeTemplateInstancePresenter(host.Controller.BeginTemplateInstanceDesign(),previewPixels);
        try
        {
            OpenDesigner(new MainWindow(WMTemplateEditorState.Create(editor.Draft).Draft, applyInstance: async draft =>
            { await instance.CommitAsync(draft); ThrowWorkspaceError(); ShowToast("当前图片模板已应用"); }, resources: application.Resources, instancePreview: instance), modal: true);
        }
        catch { await instance.DisposeAsync(); throw; }
    }

    private void RefreshAppliedTemplate(WMWorkspaceState state, bool replacedPreview)
    {
        var active = appliedSession.Present(state);
        var editor = appliedSession.Editor;
        if (!ReferenceEquals(appliedCanvas.Editor, editor))
        {
            appliedCanvas.ClearPreview(); appliedCanvas.Editor = editor;
            if (editor is null) appliedInspector.Clear(); else appliedInspector.Display(editor);
        }
        appliedCanvas.IsVisible = active && !state.IsComparingOriginal;
        appliedCanvas.IsHitTestVisible = !editingApplied && !appliedSession.IsCommitting && (state.TemplateLayout is not null || editor?.IsTransactionActive == true);
        appliedSettings.IsEnabled = !editingApplied && !appliedSession.IsCommitting;
        appliedSettings.IsVisible = active && !showingExport;
        if (active)
        {
            undo.IsEnabled = !editingApplied && !appliedSession.IsCommitting && editor is { IsTransactionActive: false, CanUndo: true };
            redo.IsEnabled = !editingApplied && !appliedSession.IsCommitting && editor is { IsTransactionActive: false, CanRedo: true };
            normalSettings.IsVisible = false;
            preview.IsVisible = state.IsComparingOriginal;
            emptyPreview.IsVisible = false;
            if (state.IsComparingOriginal || replacedPreview && state.TemplateLayout is null) appliedCanvas.ClearPreview();
            else if (displayed is not null && state.TemplateLayout is { } layout)
                appliedCanvas.PresentPreview(displayed, layout, state.PreviewVersion);
            appliedCanvas.InvalidateVisual();
            syncingAppliedScope = true;
            appliedScope.IsChecked = state.ApplyScope == WMApplyScope.Selected;
            appliedScope.Content = $"同时应用到已选 {state.Media.Count(media => media.IsSelected)} 张图片";
            syncingAppliedScope = false;
            appliedScope.IsEnabled = appliedCommit.IsEnabled = !appliedSession.IsCommitting;
            if (appliedCommit.Content is StackPanel body && body.Children.OfType<TextBlock>().LastOrDefault() is { } text)
                text.Text = state.ApplyScope == WMApplyScope.Selected ? $"应用模板到 {state.Media.Count(media => media.IsSelected)} 张图片" : "应用模板到当前图片";
        }
    }

    private async Task DeleteColorPresetAsync(string id)
    {
        var preset = host.Controller.State.ColorGradeTool.Presets.FirstOrDefault(item => item.Id == id);
        if (preset is null) return;
        var dialog = new Window { Title = "删除调色风格", Width = 400, Height = 180, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var content = new StackPanel { Margin = new Thickness(20), Spacing = 20 };
        content.Children.Add(new TextBlock { Text = $"删除“{preset.Name}”？", TextWrapping = TextWrapping.Wrap });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        var no = new Button { Content = "取消" }; no.Click += (_, _) => dialog.Close(false);
        var yes = new Button { Content = "删除" }; yes.Click += (_, _) => dialog.Close(true);
        actions.Children.Add(no); actions.Children.Add(yes); content.Children.Add(actions); dialog.Content = content;
        if (await dialog.ShowDialog<bool>(this)) { await host.Controller.DeleteColorPresetAsync(id); ShowToast("调色风格已删除"); }
    }

    private async Task OpenRecentAsync()
    {
        if (!initialized) return;
        var sessions = await host.Sessions.ListRecentEntriesAsync(20);
        var selection = await new WorkspaceSessionsWindow(sessions, host.Controller.State.SessionId).ShowDialog<string?>(this);
        if (selection is null || closing || closed) return;
        await appliedSession.StopPendingPreviewAsync();
        showingExport = false; ShowLibrary(false);
        if (!await host.OpenAsync(selection) && host.Controller.State.Recovery is null)
            ShowToast(host.Controller.State.ErrorMessage ?? "无法打开工作台", true);
    }

    private async Task CreateWorkspaceAsync()
    {
        if (!initialized || recovering) return;
        await appliedSession.StopPendingPreviewAsync(); await host.CreateAsync();
        showingExport = false; ShowLibrary(false); Refresh();
    }

    private async Task ImportAsync()
    {
        if (!initialized || recovering || host.Controller.State.Recovery is not null) return;
        await host.Controller.ImportMediaAsync(await NativePhotoPicker.PickAsync(StorageProvider));
    }

    private Task ImportFilesAsync(IReadOnlyList<IStorageFile> files) => recovering || host.Controller.State.Recovery is not null
        ? Task.CompletedTask : host.Controller.ImportMediaAsync(NativePhotoPicker.FromFiles(files));

    private async Task ApplyTemplateAsync()
    {
        if (!initialized || recovering || host.Controller.State.Recovery is not null) return;
        var template = selectedTemplate?.Canvas ?? getTemplate?.Invoke();
        if (template is null) { ShowToast("请先选择模板"); return; }
        await appliedSession.StopPendingPreviewAsync();
        var edit = WMWorkspaceTemplateEdit.FromCanvas(template, template.Path);
        await host.Controller.SetModeAsync(WMWorkspaceMode.Template);
        if (host.Controller.State.Media.Count > 0)
        {
            if (template.HasPrimaryImage)
            {
                if (!host.Controller.State.Media.Any(media => ApplyScope == WMApplyScope.Current
                        ? media.Id == host.Controller.State.CurrentMediaId : media.IsSelected))
                { ShowToast("请先选择图片"); return; }
                showingExport = false;
                await host.Controller.PreviewTemplateAsync(edit, ApplyScope);
            }
            else
            {
                await host.Controller.ApplyPosterAsync(edit, [], imagesFirst: true);
                showingExport = true;
            }
        }
        else
        {
            var slots = WMPosterAssetSlots.OrderedPhotoSlots(template).Count;
            await using var selection = new WMNativePhotoSelection(slots > 0
                ? await NativePhotoPicker.PickAsync(StorageProvider, "选择海报照片") : []);
            if (slots > 1 && selection.Sources.Count > slots)
            { ShowToast($"该海报最多选择 {slots} 张照片。", true); return; }
            if (slots > 1 && selection.Sources.Count > 0
                && !await new PosterPhotoAssignmentWindow(selection, slots).ShowDialog<bool>(this)) return;
            await host.Controller.ApplyPosterAsync(edit, selection.Sources, imagesFirst: false);
            showingExport = true;
        }
        ThrowWorkspaceError(); Refresh();
        if (!host.Controller.State.HasTransientEdits) ShowToast("海报已生成");
    }

    private async Task ExportAsync()
    {
        if (!initialized) return;
        if (host.Controller.State.ExportTool.IsBusy) { await host.Controller.CancelActiveJobAsync(); return; }
        if (host.Controller.State.HasTransientEdits) { ShowToast("请先应用或取消当前调整再导出"); return; }
        var selected = host.Controller.State.Media.Where(media => media.IsSelected).Select(media => media.Id).ToArray();
        if (selected.Length == 0) { ShowToast("请先选择要导出的图片"); return; }
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "选择导出文件夹" });
        var directory = folders.FirstOrDefault()?.TryGetLocalPath();
        if (directory is null) return;
        await host.Controller.UpdateExportDraftAsync(host.Controller.State.ExportTool.Draft with { Destination = WMExportDestinationKind.SystemPicker, DestinationDirectory = directory });
        await host.Controller.StartExportAsync(selected);
        var result = host.Controller.State.ExportTool.Results;
        var completed = result.Count(item => item.Status == WMExportItemStatus.Succeeded);
        ShowToast($"已导出 {completed}/{result.Count} 张图片", completed != result.Count);
    }

    private void ShowToast(string text, bool error = false)
    {
        if (closing || closed) return;
        toast.Show(text, error);
    }
}
