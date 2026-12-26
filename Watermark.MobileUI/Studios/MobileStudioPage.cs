using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Gallery;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Studios;

public abstract partial class MobileStudioPage : UserControl, IMobileSafeAreaAware, IMobileAsyncPage, IMobileNavigationGuard, IMobileTransitionAware
{
    private readonly MobileTaskGroup work = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly Grid root = new() { RowDefinitions = new("Auto,*,Auto,Auto") };
    private readonly Grid workspace = new() { RowDefinitions = new("*,Auto"), ColumnDefinitions = new("*,0") };
    private readonly Border header = new();
    private readonly Border inspectorPanel = new();
    private readonly Grid panel = new();
    private readonly Border filmstripHost = new() { IsVisible = false };
    private readonly Border inset = new();
    private readonly Border tools = new();
    private readonly ContentControl panelBody = new();
    private readonly Grid panelBodyRoot = new() { ClipToBounds = false };
    private readonly Grid tabDeck = new() { ClipToBounds = false };
    private readonly ContentControl specialPanelHost = new() { IsVisible = false, ClipToBounds = false };
    private readonly Button fit, backButton;
    private readonly StackPanel tabs = new() { Orientation = Orientation.Horizontal };
    private readonly Border canvasActions = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new(8, 0, 8, 9), CornerRadius = new(22), Height = 44, IsVisible = false
    };
    private readonly Button undo, redo, export, collapse, stageAppearance;
    private readonly TextBlock exportText;
    private readonly string defaultExportName;
    private readonly bool mediaStudio;
    private readonly TextBlock zoom;
    private readonly TextBlock message = new()
    {
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
        Background = StudioTheme.OverlayScrim, Foreground = Brushes.White, Padding = new(10), IsHitTestVisible = false
    };
    private readonly Image placeholderPreview = new()
    {
        Stretch = Stretch.Uniform,
        IsVisible = false,
        IsHitTestVisible = false
    };
    private NativePreviewBitmapCache.Lease? placeholderLease;
    private bool placeholderActive, firstScenePresented;
    private readonly ProgressBar loading = new() { Height = 4, VerticalAlignment = VerticalAlignment.Top, IsIndeterminate = true, IsVisible = false };
    private readonly ComponentDesignHost design = new();
    private DesignerLayerTree? layers;
    private TemplateInspector? inspector;
    private MobileNudgePad? nudge;
    private readonly List<Button> tabButtons = [];
    private readonly List<Border> tabModifiedDots = [];
    private readonly List<(Border Pill, Control Icon, TextBlock Label)> tabVisuals = [];
    private Func<Control>[] sections = [];
    private Control?[] cachedTabs = [];
    private bool[] tabDirty = [];
    private int lastStyledTab = -1;
    private bool lastStyledNudging;
    private Border? collapsePill;
    private bool lastCollapseState;
    private Control? nudgeView;
    private Thickness safeArea;
    private bool darkStage;
    private bool wide, collapsed, nudging, disposing, ready, busy, transitionSettled = !MobileMotion.ShouldAnimatePages;
    private readonly TaskCompletionSource transitionSettledSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool wideInitialized;
    private int tab;
    private double reservedFilmstripHeight;
    private string? selectedId;
    private WMPreTemplateProxy? proxy;

    protected MobileStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, string exportName, IReadOnlyList<Control>? extraToolbar = null,
        bool mediaStudio = false, bool showHistory = true)
        : this(services, new GalleryStudioHost(gallery), preferences, exportName, extraToolbar, mediaStudio, showHistory,
            services.Haptic, services.Back, services.Marketplace, services.Templates, services.Resources)
    {
        galleryRef = gallery;
    }

    internal MobileStudioPage(MobileApplicationServices? services, IMobileStudioHost host,
        MobileExportPreferencesStore? preferences, string exportName, IReadOnlyList<Control>? extraToolbar = null,
        bool mediaStudio = false, bool showHistory = true, IWMHapticFeedback? haptic = null,
        IWMSystemBackDispatcher? back = null, IWMTemplateMarketplaceService? marketplace = null,
        WMNativeTemplateLibraryHost? templateLibrary = null, IWMResourceLibraryService? resources = null)
    {
        this.mediaStudio = mediaStudio;
        defaultExportName = exportName;
        ServicesOpt = services;
        StudioHost = host;
        PreferencesOpt = preferences;
        Haptic = haptic ?? services?.Haptic;
        BackDispatcher = back ?? services?.Back;
        MarketplaceService = marketplace ?? services?.Marketplace;
        LibraryHost = templateLibrary ?? services?.Templates;
        ResourceService = resources ?? services?.Resources;
        TopLevel.SetAutoSafeAreaPadding(this, false);

        // Minimalist Flat Frosted Top Action Bar: (×/<) [↶|↷]  ...  [extra] [导出/保存]
        var heading = new Grid { ColumnDefinitions = new("Auto,*,Auto"), Height = 52, Margin = new(14, 0, 14, 0), ClipToBounds = false };
        backButton = FloatingTopCircle("返回", "x", () => StudioHost.PopPageAsync(), circleSize: 34, iconSize: 17);
        var leftCommands = Row(8, backButton);
        leftCommands.VerticalAlignment = VerticalAlignment.Center;
        leftCommands.ClipToBounds = false;
        undo = CapsuleHistoryButton("撤销", "arrow-counter-clockwise", () => MoveHistoryAsync(false));
        redo = CapsuleHistoryButton("重做", "arrow-clockwise", () => MoveHistoryAsync(true));
        if (showHistory)
        {
            var undoSep = new Border
            {
                Width = 1, Height = 14, Margin = new(2, 0),
                VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
                Opacity = 0.5
            };
            MobileGalleryUi.Token(undoSep, Border.BackgroundProperty, "WorkspaceDividerBrush");
            var undoRow = Row(0, undo, undoSep, redo);
            undoRow.VerticalAlignment = VerticalAlignment.Center;
            var undoCapsule = MobileGalleryUi.FrostedSurface(
                undoRow,
                new CornerRadius(17),
                FrostedGlassTone.Button,
                FrostedShadowLevel.Floating,
                liveBlur: true,
                blurSigma: 14,
                padding: new Thickness(4, 0));
            undoCapsule.Height = 34;
            undoCapsule.VerticalAlignment = VerticalAlignment.Center;
            leftCommands.Children.Add(undoCapsule);
        }
        heading.Children.Add(leftCommands);

        Heading.Margin = new Thickness(8, 0, 8, 0);
        Heading.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(Heading, 1);
        heading.Children.Add(Heading);

        var rightCommands = Row(8);
        rightCommands.VerticalAlignment = VerticalAlignment.Center;
        rightCommands.ClipToBounds = false;
        if (extraToolbar is not null)
            foreach (var command in extraToolbar) rightCommands.Children.Add(command);

        export = MobileMotion.CapsuleButton(ActionButton("导出", PrimaryActionAsync, exportName, primary: false));
        export.Background = Brushes.Transparent;
        export.Padding = new(0);
        export.Height = export.MinHeight = 34;
        export.MinWidth = 58;
        export.ClipToBounds = false;
        exportText = MobileVisuals.Text("导出", 13, weight: FontWeight.SemiBold);
        MobileVisuals.BindToken(exportText, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
        exportText.HorizontalAlignment = HorizontalAlignment.Center;
        var exportCapsule = MobileGalleryUi.FrostedSurface(
            exportText,
            new CornerRadius(17),
            FrostedGlassTone.PrimaryCta,
            FrostedShadowLevel.Primary,
            liveBlur: false,
            padding: new Thickness(16, 0));
        exportCapsule.Height = 34;
        exportCapsule.VerticalAlignment = VerticalAlignment.Center;
        export.Content = exportCapsule;
        rightCommands.Children.Add(export);
        Grid.SetColumn(rightCommands, 2);
        heading.Children.Add(rightCommands);
        header.Child = heading;
        header.BorderThickness = new(0);
        header.ClipToBounds = false;
        header.ZIndex = 2;
        root.Children.Add(header);

        placeholderPreview.Margin = mediaStudio ? new Thickness(14, 8) : new Thickness(18);
        Stage.Children.Add(placeholderPreview);
        if (!mediaStudio)
        {
            Canvas.IsVisible = true;
            Stage.Children.Add(Canvas);
        }
        else
        {
            Canvas.IsVisible = false;
        }
        zoom = MobileVisuals.Text("100%", 11.5, weight: FontWeight.SemiBold);
        zoom.FontFamily = StudioTheme.MonoFont;
        var zoomPill = MobileGalleryUi.FrostedSurface(
            zoom,
            new CornerRadius(15),
            FrostedGlassTone.Floating,
            FrostedShadowLevel.Floating,
            liveBlur: true,
            blurSigma: 14,
            padding: new Thickness(11, 0));
        zoomPill.Height = 30;
        zoomPill.VerticalAlignment = VerticalAlignment.Center;
        fit = MobileMotion.CapsuleButton(MobileVisuals.Button("画布归位", zoomPill));
        fit.HorizontalAlignment = HorizontalAlignment.Left;
        fit.VerticalAlignment = VerticalAlignment.Top;
        fit.Padding = new(0);
        fit.Margin = new(14);
        fit.ClipToBounds = false;
        fit.MinHeight = fit.MinWidth = 44;
        fit.Click += (_, _) => Fit();
        Canvas.ZoomChanged += value => zoom.Text = $"{value:P0}";
        Canvas.Snapped += () => Haptic?.Perform();
        design.Presented += OnDesignScenePresented;
        design.Failed += error =>
        {
            ReleasePlaceholder();
            StudioHost.ShowToast(error, true);
        };
        fit.IsVisible = !mediaStudio;
        Stage.Children.Add(fit);
        stageAppearance = FloatingTopCircle("切换舞台明暗", "moon", () =>
        {
            darkStage = !darkStage;
            PresentTheme();
            return Task.CompletedTask;
        }, circleSize: 36, iconSize: 17);
        stageAppearance.HorizontalAlignment = HorizontalAlignment.Right;
        stageAppearance.VerticalAlignment = VerticalAlignment.Bottom;
        stageAppearance.Margin = new(14);
        stageAppearance.IsVisible = !mediaStudio;
        Stage.Children.Add(stageAppearance);
        canvasActions.BoxShadow = MobileGalleryUi.FloatingDockShadow;
        canvasActions.BorderThickness = new(0);
        canvasActions.Padding = new(6, 0);
        canvasActions.Margin = new(16, 12, 16, 14);
        Stage.Children.Add(canvasActions);
        Stage.Children.Add(message);
        WireStageBlankDismiss();
        workspace.Children.Add(Stage);

        collapse = MobileMotion.CapsuleButton(IconButton("收起检查器", "caret-down", () =>
        {
            CloseInputs();
            if (collapsed)
            {
                collapsed = false;
                RefreshPanel();
            }
            else if (panelExpanded)
            {
                AnimateSheetHeightTo(expanded: false, ExpandedBodyHeight(Bounds.Height));
            }
            else
            {
                CollapsePanelSmoothly();
            }
            return Task.CompletedTask;
        }));
        collapse.Width = 30;
        collapse.Height = collapse.MinWidth = collapse.MinHeight = 30;
        collapse.CornerRadius = new(15);
        collapse.Margin = new(6, 6, 6, 8);
        collapse.VerticalAlignment = VerticalAlignment.Center;
        collapse.ClipToBounds = false;
        tabs.Spacing = 2;
        tabs.Margin = new Thickness(6, 6, 6, 8);
        tabs.ClipToBounds = false;
        var tabScroll = Horizontal(tabs);
        tabScroll.Padding = new(0);
        tabScroll.HorizontalAlignment = HorizontalAlignment.Center;
        var rail = new Grid { ColumnDefinitions = new("*,Auto"), ClipToBounds = false };
        rail.Children.Add(tabScroll);
        Grid.SetColumn(collapse, 1);
        rail.Children.Add(collapse);
        tools.Child = rail;
        tools.BorderThickness = new(0);
        tools.Padding = new(0, 2, 0, 0);
        tools.Margin = new(0, 2, 0, 2);
        tools.ClipToBounds = false;
        panel.ClipToBounds = false;
        panelBody.ClipToBounds = false;
        panelBodyRoot.Children.Add(tabDeck);
        panelBodyRoot.Children.Add(specialPanelHost);
        panelBody.Content = panelBodyRoot;
        inspectorPanel.ClipToBounds = false;
        inspectorPanel.BorderThickness = new(0);
        inspectorPanel.ZIndex = 1;
        inspectorPanel.RenderTransform = sheetTranslate;
        var sheetBackdrop = new FrostedGlassBackdrop
        {
            CornerRadius = new(22, 22, 0, 0),
            Tone = FrostedGlassTone.Sheet,
            Shadow = FrostedShadowLevel.Sheet,
            LiveBlur = false,
            BlurSigma = 18
        };
        var sheetGrabber = MobileGalleryUi.Grabber();
        var sheetLayout = new Grid { RowDefinitions = new("Auto,*"), ClipToBounds = false };
        sheetLayout.Children.Add(sheetGrabber);
        Grid.SetRow(panel, 1);
        sheetLayout.Children.Add(panel);
        var sheetHost = new Grid { ClipToBounds = false };
        sheetHost.Children.Add(sheetBackdrop);
        sheetHost.Children.Add(sheetLayout);
        inspectorPanel.Child = sheetHost;
        WireSheetGrabberDrag(sheetGrabber);
        Grid.SetRow(inspectorPanel, 1);
        workspace.Children.Add(inspectorPanel);
        Grid.SetRow(workspace, 1);
        root.Children.Add(workspace);
        Grid.SetRow(filmstripHost, 2);
        root.Children.Add(filmstripHost);
        Grid.SetRow(inset, 3);
        root.Children.Add(inset);
        Content = root;
        if (transitionSettled) transitionSettledSignal.TrySetResult();

        if (!mediaStudio) EnsureDesignerControls();
        SizeChanged += (_, _) => ArrangeStudio();
        ActualThemeVariantChanged += (_, _) => PresentTheme();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !e.Handled)
            {
                e.Handled = true;
                if (!TryHandleBack() && !StudioHost.TryHandleBack()) _ = StudioHost.PopPageAsync();
            }
        };
        PresentTheme();
        ArrangeStudio();
        RefreshCommands();
    }

    private readonly MobileGalleryShell? galleryRef;
    internal IMobileStudioHost StudioHost { get; }
    protected MobileApplicationServices? ServicesOpt { get; }
    protected MobileApplicationServices Services => ServicesOpt ?? throw new InvalidOperationException("当前模板设计会话未绑定应用服务上下文。");
    protected MobileGalleryShell Gallery => galleryRef ?? throw new InvalidOperationException("当前模板设计会话未绑定图库宿主。");
    protected MobileExportPreferencesStore? PreferencesOpt { get; }
    protected MobileExportPreferencesStore Preferences => PreferencesOpt ?? throw new InvalidOperationException("当前模板设计会话未绑定导出偏好。");
    protected IWMHapticFeedback? Haptic { get; }
    protected IWMSystemBackDispatcher? BackDispatcher { get; }
    protected IWMTemplateMarketplaceService? MarketplaceService { get; }
    protected WMNativeTemplateLibraryHost? LibraryHost { get; }
    protected IWMResourceLibraryService? ResourceService { get; }
    protected CancellationToken Token => lifetime.Token;
    protected bool Ready => ready && !disposing;
    protected bool Disposing => disposing;
    protected int ActiveTab => tab;
    protected Border Heading { get; } = new();
    protected Grid Stage { get; } = new() { ClipToBounds = true };
    private void EnsureDesignerControls()
    {
        if (inspector is not null) return;
        layers = new(true);
        inspector = new()
        {
            MobileStyle = true,
            NumericFactory = request => MobileDesignerFields.Create(request, Haptic, BackDispatcher),
            GetFrame = CurrentDesignFrame,
            ReportError = error => ShowNotice(error, true),
            DeleteRequested = id => Run(() => Layers.DeleteAsync(id)),
            DuplicateRequested = id => Layers.Duplicate(id),
            EditTextContentRequested = EditTextAsync,
            PickResourceAsync = kind => templateDesign is not null
                ? PickForInspectorAsync(kind, primary: false)
                : PickFileAsync(kind == InspectorResourceKind.Font ? "选择字体" : "选择图片",
                    kind == InspectorResourceKind.Font ? ["*.ttf", "*.otf"] : ["*.png", "*.jpg", "*.jpeg", "*.webp"])
        };
        layers.GetFrame = CurrentDesignFrame;
        layers.AddRequested = AddAsync;
        layers.ConfirmDeleteAsync = (name, count) => StudioHost.Dialogs.ConfirmAsync("删除图层",
            count == 0 ? $"删除“{name}”？" : $"删除“{name}”及其 {count} 个子图层？", "删除", Token);
        layers.Failed += error => ShowNotice(error, true);
        nudge = new(() => Editor, CurrentDesignFrame, Haptic);
    }

    private void UpdatePrimaryActionChrome()
    {
        if (templateDesign is null)
        {
            exportText.Text = "导出";
            global::Avalonia.Automation.AutomationProperties.SetName(export, defaultExportName);
            return;
        }
        var label = applyInstance is null ? "保存" : "完成";
        exportText.Text = label;
        global::Avalonia.Automation.AutomationProperties.SetName(export, applyInstance is null ? "保存模板" : "完成实例编辑");
        if (backButton.Content is Border circle && MobileGalleryUi.GetFrostedContentHost(circle) is { } host)
            host.Child = MobileVisuals.Icon("caret-left", 17);
    }

    private Task PrimaryActionAsync() => templateDesign is not null ? SaveTemplateAsync() : ExportAsync();

    protected DesignerLayerTree Layers { get { EnsureDesignerControls(); return layers!; } }
    protected TemplateInspector Inspector { get { EnsureDesignerControls(); return inspector!; } }
    private MobileNudgePad Nudge { get { EnsureDesignerControls(); return nudge!; } }
    protected WMPreTemplateProxy? Proxy => proxy;
    protected NativePreviewBitmapCache Bitmaps { get; } = new();
    private readonly Dictionary<string, NativePreviewBitmapCache.Lease> thumbs = new(StringComparer.Ordinal);
    public TemplateCanvas Canvas { get; } = new() { MobileStyle = true, ViewportInset = 18 };
    public WMTemplateEditorState? Editor { get; private set; }
    public MobileEphemeralWorkspace? Session { get; private set; }
    public Task Initialization { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public bool IsBusy => !ready || busy;
    protected IWMControl? Selected => Editor is { SelectedControlId: { } id } editor ? WMControlTree.Find(editor.Draft, id) : null;
    protected virtual bool DesignMode => !mediaStudio;
    protected virtual bool CanMoveHistory(bool forward) => DesignMode && (forward ? Editor?.CanRedo : Editor?.CanUndo) == true;
    protected virtual Task MoveHistoryAsync(bool forward)
    {
        if (forward) Redo(); else Undo();
        return Task.CompletedTask;
    }
    protected virtual bool CanExport => true;

    protected virtual double PreferredCompactPanelHeight(double viewportHeight, double filmstripHeight) =>
        mediaStudio ? Math.Clamp(viewportHeight * .34 - filmstripHeight * .5, 168, 224)
        : DesignMode ? Math.Clamp(viewportHeight * .39 - filmstripHeight * .35, 240, 290)
        : Math.Min(282, Math.Max(0, viewportHeight * .38 + 72));

    protected virtual double InitialCompactPanelHeight(double viewportHeight, double filmstripHeight) =>
        PreferredCompactPanelHeight(viewportHeight, filmstripHeight);

    protected virtual bool AdaptiveCompactPanelHeight => false;

    protected virtual double MaxCompactPanelHeight(double viewportHeight, double filmstripHeight) =>
        Math.Clamp(viewportHeight * .44 - filmstripHeight * .4, 220, 320);

    private double FilmstripHeight =>
        filmstripHost.IsVisible && !double.IsNaN(filmstripHost.Height) ? filmstripHost.Height : reservedFilmstripHeight;

    protected void ReserveFilmstrip(double height)
    {
        if (height <= 0) return;
        reservedFilmstripHeight = height;
        filmstripHost.Height = height;
        filmstripHost.IsVisible = true;
        ArrangePanel();
    }

    public void OnPageTransitionSettled()
    {
        if (disposing || transitionSettled) return;
        transitionSettled = true;
        transitionSettledSignal.TrySetResult();
    }

    protected global::Avalonia.Media.Imaging.Bitmap? PlaceholderBitmap => placeholderLease?.Bitmap;
    protected void SetOuterPlaceholderVisible(bool visible) => placeholderPreview.IsVisible = visible && placeholderActive;
    protected void ReleasePlaceholder()
    {
        if (!placeholderActive && placeholderLease is null) return;
        placeholderActive = false;
        placeholderPreview.IsVisible = false;
        placeholderPreview.Source = null;
        placeholderLease?.Dispose();
        placeholderLease = null;
        if (!mediaStudio) Canvas.Opacity = 1;
    }

    private void OnDesignScenePresented(WMDesignSceneFrame _)
    {
        if (disposing || firstScenePresented) return;
        firstScenePresented = true;
        Canvas.Opacity = 1;
        if (TopLevel.GetTopLevel(this) is { } top)
            top.RequestAnimationFrame(_ => { if (!disposing) ReleasePlaceholder(); });
        else
            ReleasePlaceholder();
    }

    private void ApplyPlaceholderLease(NativePreviewBitmapCache.Lease lease)
    {
        if (disposing || firstScenePresented || ready)
        {
            lease.Dispose();
            return;
        }
        placeholderLease?.Dispose();
        placeholderLease = lease;
        placeholderActive = true;
        placeholderPreview.Source = lease.Bitmap;
        placeholderPreview.IsVisible = true;
        if (!mediaStudio) Canvas.Opacity = 0;
    }

    protected void Start(string cacheDir, string featureTag, MobileStudioLaunchContext context, bool watermarkOnly,
        CancellationToken launchCancellation, WMWorkspaceMode mode = WMWorkspaceMode.Template)
    {
        // Reuse the cached gallery thumbnail on frame 0 so entering the editor shows the photo
        // immediately at matching aspect ratio with zero blank frames, zero progress bar, and zero layout jump.
        // Skip single-photo placeholder for multi-photo collage grids to avoid jumping from 1 photo to a grid.
        var usePlaceholder = featureTag != "collage" || context.Entries.Count == 1;
        var firstEntry = usePlaceholder ? context.Entries.FirstOrDefault() : null;
        if (firstEntry is not null && galleryRef?.TryAcquireCachedThumbnail(firstEntry) is { } lease)
            ApplyPlaceholderLease(lease);
        SetLoading(null, animate: false);

        if (disposing) return;
        Initialization = work.Run(async () =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(Token, launchCancellation);
            var ct = linked.Token;
            if (!placeholderActive && firstEntry is not null && galleryRef is { } galleryForThumb)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var fast = await galleryForThumb.GetFastCachedThumbnailAsync(firstEntry, ct).ConfigureAwait(false);
                        if (fast is null) return;
                        if (disposing || ct.IsCancellationRequested || firstScenePresented || ready)
                        {
                            fast.Dispose();
                            return;
                        }
                        global::Avalonia.Threading.Dispatcher.UIThread.Post(() => ApplyPlaceholderLease(fast));
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception) { }
                }, ct);
            }

            try
            {
                // Stage files and open the workspace in the background immediately (even while the page
                // transition is running), then wait for transition settle before committing UI tree updates.
                var session = await MobileEphemeralWorkspace.CreateAsync(cacheDir, featureTag, context.Entries,
                    Services.Storage!, Services.ExportSink, watermarkOnly, progress: null, ct,
                    externalTemplatePreview: !mediaStudio, mode, context.Template);
                if (!transitionSettled)
                {
                    try { await transitionSettledSignal.Task.WaitAsync(ct); }
                    catch
                    {
                        await session.DisposeAsync();
                        throw;
                    }
                }
                ct.ThrowIfCancellationRequested();
                Session = session;
                await InitializeEditorAsync(ct);
                ct.ThrowIfCancellationRequested();
                ready = true;
                PresentSelection();
                if (placeholderActive)
                {
                    // For non-media studios without a presented scene yet, wait for OnDesignScenePresented
                    // before dropping the cached thumbnail so there is zero blank gap.
                    if (!mediaStudio && design.HasPresentedScene)
                    {
                        Canvas.Opacity = 1;
                        if (TopLevel.GetTopLevel(this) is { } top)
                            top.RequestAnimationFrame(_ => { if (!disposing) ReleasePlaceholder(); });
                        else
                            ReleasePlaceholder();
                    }
                }
                SetLoading(null, animate: false);
                RefreshPanel();
            }
            catch (OperationCanceledException)
            {
                ReleasePlaceholder();
                SetLoading("照片导入已取消", false);
            }
            catch (Exception ex)
            {
                ReleasePlaceholder();
                SetLoading("照片导入失败", false);
                if (!disposing) Gallery.ShowToast(ex.Message, true);
            }
            finally { if (!disposing) RefreshCommands(); }
        });
    }

    protected abstract Task InitializeEditorAsync(CancellationToken ct);
    protected abstract Task<IMobileExportAdapter?> PrepareExportAsync();

    public Task WaitForCanvasAsync() => design.WaitForIdleAsync(Token);

    protected async Task AcquireProxyAsync(CancellationToken ct)
    {
        var next = await Session!.Host.Controller.AcquireTemplateDesignSourceAsync(ct);
        proxy?.Dispose();
        proxy = next;
    }

    protected void PresentEditor(WMTemplateEditorState editor)
    {
        if (!ReferenceEquals(Editor, editor))
        {
            if (Editor is not null) Editor.Changed -= OnEditorChanged;
            Editor = editor;
            Canvas.Editor = editor;
            editor.Changed += OnEditorChanged;
            Layers.Present(editor);
            Inspector.Display(editor);
        }
        design.Attach(editor, Canvas, proxy);
        selectedId = editor.SelectedControlId;
        PresentSelection();
        RefreshCommands();
    }

    protected void SetTabs(params (string Label, string Icon, Func<Control> Content)[] choices)
    {
        sections = choices.Select(choice => choice.Content).ToArray();
        cachedTabs = new Control?[choices.Length];
        tabDirty = new bool[choices.Length];
        Array.Fill(tabDirty, true);
        tabDeck.Children.Clear();
        lastStyledTab = -1;
        lastStyledNudging = false;
        tabs.Children.Clear();
        tabButtons.Clear();
        tabModifiedDots.Clear();
        tabVisuals.Clear();
        tabs.Spacing = 2;
        var minTabWidth = choices.Length <= 5 ? 66 : 56;
        for (var i = 0; i < choices.Length; i++)
        {
            var index = i;
            var (label, icon, _) = choices[i];
            var iconGlyph = MobileVisuals.Icon(icon, 17);
            var iconHost = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
            iconHost.Children.Add(iconGlyph);
            var modDot = new Border
            {
                Width = 4, Height = 4, CornerRadius = new(2),
                Background = MobileVisuals.Primary,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -1, -5, 0),
                IsVisible = false,
                IsHitTestVisible = false
            };
            iconHost.Children.Add(modDot);
            var labelText = new TextBlock { Text = label, FontSize = 10.5, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center };
            var content = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(iconHost);
            content.Children.Add(labelText);
            var pill = new Border
            {
                Height = 42,
                MinWidth = minTabWidth,
                CornerRadius = new(12),
                Padding = new Thickness(8, 0),
                ClipToBounds = false,
                Child = content
            };
            var button = MobileMotion.CapsuleButton(MobileVisuals.Button(label, pill));
            button.MinWidth = minTabWidth;
            button.Height = button.MinHeight = 42;
            button.Padding = new(0);
            button.ClipToBounds = false;
            button.Click += (_, _) => SelectTab(index);
            tabs.Children.Add(button);
            tabButtons.Add(button);
            tabModifiedDots.Add(modDot);
            tabVisuals.Add((pill, iconGlyph, labelText));
        }
        UpdateTabBarVisuals(force: true);
        RefreshPanel();
    }

    protected void InvalidateTab(int index, bool refreshIfActive = true)
    {
        if (index < 0 || index >= tabDirty.Length) return;
        tabDirty[index] = true;
        if (refreshIfActive && !disposing && Ready && index == tab && (DesignMode || mediaStudio))
            RefreshPanel();
    }

    protected void InvalidateAllTabs(bool refreshActive = true)
    {
        for (var i = 0; i < tabDirty.Length; i++) tabDirty[i] = true;
        if (refreshActive && !disposing && Ready) RefreshPanel();
    }

    protected void ResetCachedTab(int index)
    {
        if (index < 0 || index >= cachedTabs.Length) return;
        if (cachedTabs[index] is { } previous)
        {
            tabDeck.Children.Remove(previous);
            cachedTabs[index] = null;
        }
        tabDirty[index] = true;
    }

    protected void SetTabModified(int index, bool modified)
    {
        if (index >= 0 && index < tabModifiedDots.Count)
            tabModifiedDots[index].IsVisible = modified;
    }

    protected void SelectTab(int index) => SelectTab(index, preserveInspectorFilter: false);

    private void SelectTab(int index, bool preserveInspectorFilter)
    {
        CloseInputs();
        CancelAsset();
        CloseText();
        if (index == 2 && !preserveInspectorFilter && inspector is not null)
            inspector.SectionFilter = null;
        tab = index;
        nudging = collapsed = false;
        sheetDragHeightOverride = double.NaN;
        sheetTranslate.Y = 0;
        Panel = index switch
        {
            1 or 2 => WMPosterMobilePanel.Properties,
            3 => WMPosterMobilePanel.Layers,
            4 => WMPosterMobilePanel.Add,
            _ => WMPosterMobilePanel.None
        };
        OnTabSelected(index);
        RefreshPanel();
        PresentSelection();
    }

    protected virtual void OnTabSelected(int index) { }
    protected virtual bool ShouldShowSelectionActions => true;
    public bool IsSelectionToolbarVisible => canvasActions.IsVisible;

    protected void ShowFilmstrip(Control filmstrip)
    {
        if (!double.IsNaN(filmstrip.Height) && filmstrip.Height > 0)
            reservedFilmstripHeight = filmstrip.Height;
        filmstripHost.Child = filmstrip;
        filmstripHost.Height = reservedFilmstripHeight > 0 ? reservedFilmstripHeight : filmstrip.Height;
        filmstripHost.IsVisible = true;
        ArrangePanel();
    }

    protected void SetLoading(string? label, bool animate = true)
    {
        message.Text = label;
        message.IsVisible = label is not null;
        loading.IsVisible = false;
    }

    protected void SetDesignMode(bool enabled)
    {
        Canvas.IsVisible = enabled;
        fit.IsVisible = stageAppearance.IsVisible = enabled;
        RefreshPanel();
        PresentSelection();
        RefreshCommands();
    }

    private void ArrangeStudio()
    {
        var nextWide = Bounds.Width >= 720;
        var wideChanged = wideInitialized && nextWide != wide;
        wide = nextWide;
        wideInitialized = true;
        if (wideChanged && templateTabLocalView is not null) InvalidateTab(0, refreshIfActive: true);
        root.Margin = new(safeArea.Left, 0, safeArea.Right, 0);
        header.Padding = new(0, safeArea.Top, 0, 0);
        inset.Height = Math.Max(safeArea.Bottom, 14);
        workspace.ColumnDefinitions[1].Width = new(wide ? 320 : 0);
        Grid.SetColumn(inspectorPanel, wide ? 1 : 0);
        Grid.SetRow(inspectorPanel, wide ? 0 : 1);
        inspectorPanel.BorderThickness = new(0);
        inspectorPanel.CornerRadius = wide ? new(0) : new(22, 22, 0, 0);
        inspectorPanel.Padding = new(0);
        panel.Margin = wide ? new(8, 8, 8, 0) : new(8, 2, 8, 0);
        inspectorPanel.BoxShadow = default;
        if (MobileGalleryUi.GetFrostedBackdrop(inspectorPanel) is { } sheetGlass)
        {
            sheetGlass.CornerRadius = wide ? new(0) : new(22, 22, 0, 0);
            sheetGlass.Shadow = wide ? FrostedShadowLevel.None : FrostedShadowLevel.Sheet;
        }
        if (assetCropActive) AssetCropTools?.SetLayout(wide, 0);
        Canvas.IsVisible = !mediaStudio && !assetCropActive;
        AssetCrop.IsVisible = assetCropActive;
        ArrangePanel();
    }

    private void ArrangePanel()
    {
        var railFirst = wide || !DesignMode && !mediaStudio;
        if (panel.Children.Count == 0)
        {
            panel.Children.Add(panelBody);
            panel.Children.Add(tools);
        }
        if (panel.RowDefinitions.Count == 0 || (panel.RowDefinitions[0].Height.IsAuto != railFirst))
            panel.RowDefinitions = railFirst ? new("Auto,*") : new("*,Auto");
        Grid.SetRow(tools, railFirst ? 0 : 1);
        Grid.SetRow(panelBody, railFirst ? 1 : 0);
        tools.IsVisible = (DesignMode || mediaStudio) && assetBrowser is null && !assetCropActive && textContent is null;
        collapse.IsVisible = false;
        var isCollapsed = !wide && collapsed && (DesignMode || mediaStudio) && assetBrowser is null && !assetCropActive && textContent is null;
        tools.Margin = isCollapsed ? new(0, 0, 0, 2) : new(0, 2, 0, 2);
        tools.Padding = isCollapsed ? new(0) : new(0, 2, 0, 0);
        tools.BorderThickness = new(0);
        panelBody.IsVisible = !isCollapsed;
        if (wide)
        {
            panelBody.Height = double.NaN;
            panelBody.MinHeight = 0;
            panelBody.MaxHeight = double.PositiveInfinity;
        }
        else if (isCollapsed)
        {
            panelBody.Height = 0;
            panelBody.MinHeight = 0;
            panelBody.MaxHeight = 0;
        }
        else if (!double.IsNaN(sheetDragHeightOverride))
        {
            panelBody.Height = sheetDragHeightOverride;
            panelBody.MinHeight = sheetDragHeightOverride;
            panelBody.MaxHeight = sheetDragHeightOverride;
        }
        else if (panelExpanded)
        {
            var expanded = ExpandedBodyHeight(Bounds.Height);
            panelBody.Height = expanded;
            panelBody.MinHeight = expanded;
            panelBody.MaxHeight = expanded;
        }
        else if (!Ready)
        {
            var initial = InitialCompactPanelHeight(Bounds.Height, FilmstripHeight);
            if (double.IsNaN(initial))
            {
                var fallback = Math.Clamp(Bounds.Height * .22, 148, 180);
                panelBody.Height = fallback;
                panelBody.MinHeight = fallback;
                panelBody.MaxHeight = fallback;
            }
            else
            {
                panelBody.Height = initial;
                panelBody.MinHeight = initial;
                panelBody.MaxHeight = initial;
            }
        }
        else if (AdaptiveCompactPanelHeight)
        {
            var preferred = PreferredCompactPanelHeight(Bounds.Height, FilmstripHeight);
            if (double.IsNaN(preferred))
            {
                panelBody.Height = double.NaN;
                panelBody.MinHeight = 0;
                panelBody.MaxHeight = MaxCompactPanelHeight(Bounds.Height, FilmstripHeight);
            }
            else
            {
                panelBody.Height = preferred;
                panelBody.MinHeight = preferred;
                panelBody.MaxHeight = preferred;
            }
        }
        else
        {
            var targetBodyHeight = PreferredCompactPanelHeight(Bounds.Height, FilmstripHeight);
            panelBody.Height = targetBodyHeight;
            panelBody.MinHeight = double.IsNaN(targetBodyHeight) ? 0 : targetBodyHeight;
            panelBody.MaxHeight = double.IsNaN(targetBodyHeight) ? double.PositiveInfinity : targetBodyHeight;
        }
    }

    private void UpdateTabBarVisuals(bool force = false)
    {
        var activeIdx = nudging ? -1 : tab;
        if (!force && activeIdx == lastStyledTab && nudging == lastStyledNudging) return;

        if (force)
        {
            for (var i = 0; i < tabVisuals.Count; i++) ApplyTabVisual(i, i == activeIdx);
        }
        else
        {
            if (lastStyledTab >= 0 && lastStyledTab < tabVisuals.Count && lastStyledTab != activeIdx)
                ApplyTabVisual(lastStyledTab, selected: false);
            if (activeIdx >= 0 && activeIdx < tabVisuals.Count)
                ApplyTabVisual(activeIdx, selected: true);
        }
        lastStyledTab = activeIdx;
        lastStyledNudging = nudging;
    }

    private void ApplyTabVisual(int index, bool selected)
    {
        var (pill, iconControl, labelText) = tabVisuals[index];
        pill.BorderThickness = new(0);
        if (selected)
        {
            MobileGalleryUi.Surface(pill, "MobileGlassSelectedBrush");
            pill.BorderBrush = Brushes.Transparent;
            pill.BoxShadow = MobileGalleryUi.SelectedCardGlow;
            MobileVisuals.BindToken(iconControl, global::Avalonia.Controls.Documents.TextElement.ForegroundProperty, "AccentTextBrush");
            MobileVisuals.BindToken(labelText, TextBlock.ForegroundProperty, "AccentTextBrush");
        }
        else
        {
            pill.Background = Brushes.Transparent;
            pill.BorderBrush = Brushes.Transparent;
            pill.BoxShadow = default;
            iconControl.ClearValue(global::Avalonia.Controls.Documents.TextElement.ForegroundProperty);
            labelText.ClearValue(TextBlock.ForegroundProperty);
            global::Avalonia.Controls.Documents.TextElement.SetForeground(iconControl, CurrentSecondaryInk);
            labelText.Foreground = CurrentSecondaryInk;
        }
        labelText.FontWeight = FontWeight.SemiBold;
    }

    protected virtual void OnTabActivated(int index) { }

    protected void RefreshPanel()
    {
        if (disposing) return;
        UpdateTabBarVisuals();
        if (collapsePill is null || lastCollapseState != collapsed)
        {
            lastCollapseState = collapsed;
            if (collapsePill is null)
            {
                collapsePill = MobileGalleryUi.FrostedSurface(
                    MobileVisuals.Icon(collapsed ? "caret-up" : "caret-down", 15, CurrentSecondaryInk),
                    new CornerRadius(15),
                    FrostedGlassTone.Button,
                    FrostedShadowLevel.Button,
                    liveBlur: false);
                collapsePill.Width = 30;
                collapsePill.Height = 30;
                collapsePill.HorizontalAlignment = HorizontalAlignment.Center;
                collapsePill.VerticalAlignment = VerticalAlignment.Center;
                collapse.Content = collapsePill;
            }
            else if (MobileGalleryUi.GetFrostedContentHost(collapsePill) is { } host)
            {
                host.Child = MobileVisuals.Icon(collapsed ? "caret-up" : "caret-down", 15, CurrentSecondaryInk);
            }
            global::Avalonia.Automation.AutomationProperties.SetName(collapse, collapsed ? "展开检查器" : "收起检查器");
        }
        if (assetBrowser is null && !assetCropActive && textContent is null)
        {
            if (!ReferenceEquals(panelBody.Content, panelBodyRoot))
                panelBody.Content = panelBodyRoot;

            if (!Ready)
            {
                tabDeck.IsVisible = false;
                specialPanelHost.IsVisible = false;
                specialPanelHost.Content = null;
            }
            else if (!DesignMode && !mediaStudio)
            {
                tabDeck.IsVisible = false;
                specialPanelHost.Content = AlternatePanel();
                specialPanelHost.IsVisible = true;
            }
            else if (collapsed && !wide)
            {
                // Keep tabDeck retained in memory so re-expanding the sheet is instant.
                specialPanelHost.IsVisible = false;
            }
            else if (nudging)
            {
                tabDeck.IsVisible = false;
                nudgeView ??= Vertical(Nudge);
                specialPanelHost.Content = nudgeView;
                specialPanelHost.IsVisible = true;
            }
            else if (tab < sections.Length)
            {
                specialPanelHost.IsVisible = false;
                specialPanelHost.Content = null;
                tabDeck.IsVisible = true;
                var rebuilt = false;
                if (cachedTabs[tab] is null || tabDirty[tab])
                {
                    var oldView = cachedTabs[tab];
                    var nextView = sections[tab]();
                    if (oldView is not null && !ReferenceEquals(oldView, nextView))
                        tabDeck.Children.Remove(oldView);
                    if (!tabDeck.Children.Contains(nextView))
                        tabDeck.Children.Add(nextView);
                    cachedTabs[tab] = nextView;
                    tabDirty[tab] = false;
                    rebuilt = true;
                }
                for (var i = 0; i < cachedTabs.Length; i++)
                {
                    if (cachedTabs[i] is { } view)
                        view.IsVisible = i == tab;
                }
                if (!rebuilt) OnTabActivated(tab);
            }
            else
            {
                tabDeck.IsVisible = false;
                specialPanelHost.IsVisible = false;
            }
        }
        ArrangePanel();
    }

    protected virtual Control? AlternatePanel() => null;

    private void OnEditorChanged()
    {
        if (disposing) return;
        if (selectedId != Editor!.SelectedControlId)
        {
            selectedId = Editor.SelectedControlId;
            CancelAsset();
            CloseText();
            if (nudging) { nudging = false; RefreshPanel(); }
            SelectionChanged();
        }
        PresentSelection();
        RefreshCommands();
        EditorChanged();
        if (templateDesign is not null) UpdateDesignHeading();
    }

    protected virtual void SelectionChanged() { }
    protected virtual void EditorChanged() { }
    protected virtual Control? SelectionActions() => DecorationActions();

    protected void PresentSelection()
    {
        if (!Ready || !DesignMode || !ShouldShowSelectionActions)
        {
            actionsKey = default;
            canvasActions.IsVisible = false;
            canvasActions.Child = null;
            stageAppearance.Margin = new(14);
            return;
        }
        // Keep controls mounted while a continuous edit changes the geometry.
        var key = Selected is { } selected ? (selected.ID, selected.IsLocked, ActionState(selected)) : default;
        if (key == actionsKey && canvasActions.IsVisible) return;
        actionsKey = key;
        canvasActions.Child = SelectionActions();
        canvasActions.IsVisible = canvasActions.Child is not null;
        stageAppearance.Margin = new(14, 14, 14, canvasActions.IsVisible ? 64 : 14);
    }

    private (string? Id, bool Locked, string? State) actionsKey;
    protected virtual string? ActionState(IWMControl control) => null;

    private Control? DecorationActions()
    {
        if (Selected is not { IsLocked: false } selected) return null;
        var row = Row(2);
        if (selected is WMText) row.Children.Add(Compact("改字", "pencil-simple", () => EditTextAsync(selected.ID)));
        if (selected is WMLogo) row.Children.Add(Compact("换图", "image", () =>
        {
            if (templateDesign is not null) { OpenAssets(selected); return Task.CompletedTask; }
            return ReplaceLogoAsync(selected.ID);
        }));
        row.Children.Add(Compact("微调", "arrows-out-cardinal", () => { OpenNudge(); return Task.CompletedTask; }));
        row.Children.Add(Compact("复制", "copy", () => { Layers.Duplicate(selected.ID); return Task.CompletedTask; }));
        row.Children.Add(Compact("锁定", "lock-simple", () =>
        {
            var editor = Editor!;
            if (WMControlTree.Find(editor.Draft, selected.ID) is { IsLocked: false } current)
                editor.Mutate("锁定图层", () => current.IsLocked = true, WMTemplateChangeKind.Paint, [current.ID]);
            return Task.CompletedTask;
        }));
        row.Children.Add(Compact("删除", "trash", () => Run(() => Layers.DeleteAsync(selected.ID))));
        return Horizontal(row);
    }

    public void OpenNudge()
    {
        if (Selected is not { IsLocked: false } || Canvas.IsInteracting) return;
        CloseInputs();
        nudging = true;
        collapsed = false;
        RefreshPanel();
    }

    protected Control AddElements(bool shapes)
    {
        var entries = new (Type Type, string Label, string Icon, IBrush Bg, IBrush Fg)[]
        {
            (typeof(WMText), "文字", "text-t", MobileVisuals.GreenSoft, MobileVisuals.Green),
            (typeof(WMLogo), "Logo/图片", "image", MobileVisuals.PrimarySoft, MobileVisuals.PrimaryText),
            (typeof(WMContainer), "容器/形状", "square", MobileVisuals.IndigoSoft, MobileVisuals.Indigo),
            (typeof(WMLine), "分割线", "minus", MobileVisuals.PurpleSoft, MobileVisuals.Purple)
        };
        return CardGrid(entries.Where(item => shapes || item.Type != typeof(WMContainer)).Select(item =>
        {
            var badge = MobileGalleryUi.IconBadge(item.Icon, item.Bg, item.Fg, size: 34, iconSize: 18, radius: 10);
            var row = Row(10, badge, MobileVisuals.Text(item.Label, 14, CurrentInk, FontWeight.Medium));
            row.VerticalAlignment = VerticalAlignment.Center;
            var btn = MobileMotion.SurfaceButton(MobileVisuals.Button(item.Label, row));
            btn.MinHeight = 56;
            btn.Padding = new(14, 10);
            btn.CornerRadius = new(15);
            btn.HorizontalContentAlignment = HorizontalAlignment.Left;
            btn.BorderThickness = new(0);
            btn.Bind(TemplatedControl.BackgroundProperty, new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("MobileToolTileBrush"));
            btn.Click += async (_, _) => await AddAsync(item.Type, null);
            return btn;
        }));
    }

    private Grid? elementInspectorHost;
    private Border? elementInspectorHint;

    protected void UpdateElementInspectorHost()
    {
        if (elementInspectorHost is null || elementInspectorHint is null) return;
        var hasSelection = Selected is not null;
        elementInspectorHint.IsVisible = !hasSelection;
        if (hasSelection)
        {
            if (Inspector.Parent is Panel oldPanel && !ReferenceEquals(oldPanel, elementInspectorHost))
                oldPanel.Children.Remove(Inspector);
            else if (Inspector.Parent is ContentControl oldContent)
                oldContent.Content = null;
            if (!elementInspectorHost.Children.Contains(Inspector))
                elementInspectorHost.Children.Add(Inspector);
        }
        if (inspector is not null) inspector.IsVisible = hasSelection;
    }

    protected Control ElementInspector()
    {
        if (elementInspectorHost is null)
        {
            elementInspectorHint = new Border
            {
                Background = MobileVisuals.PrimarySoft, CornerRadius = new(15), Padding = new(14, 12),
                VerticalAlignment = VerticalAlignment.Top,
                Child = Row(10, MobileVisuals.Icon("hand-tap", 18, MobileVisuals.PrimaryText),
                    new TextBlock { Text = "轻点画布上的文字、Logo、容器或线条即可编辑", TextWrapping = TextWrapping.Wrap,
                        Foreground = MobileVisuals.PrimaryText, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center })
            };
            elementInspectorHost = new Grid { Children = { elementInspectorHint } };
        }
        UpdateElementInspectorHost();
        return elementInspectorHost;
    }

    public Task AddAsync(Type type, string? parent = null) => Run(async () =>
    {
        if (Editor is not { IsTransactionActive: false } editor || Canvas.IsInteracting) return;
        string? font = null;
        if (type == typeof(WMText))
        {
            if (templateDesign is not null && fontForNewText is not null)
            {
                font = await fontForNewText(Token);
            }
            else if (!Global.TryGetFont(Global.DefaultFont, out _))
            {
                var resourceService = ResourceService ?? new WMResourceLibraryService(new APIHelper());
                var result = await resourceService.DownloadFontAsync(Global.DefaultFont, Token);
                if (result.Succeeded) font = Global.DefaultFont;
            }
            else font = Global.DefaultFont;
        }
        Token.ThrowIfCancellationRequested();
        IWMControl? added = null;
        editor.Mutate("添加图层", () =>
        {
            added = WMControlTree.Add(editor.Draft, type, parent);
            if (templateDesign is not null)
                added.Name = type == typeof(WMText) ? "新文字" : type == typeof(WMLogo) ? "新图标" : type == typeof(WMContainer) ? "新容器" : "新分割线";
            if (parent is null)
            {
                added.Style.Left = WMStyleLength.Percent(40);
                added.Style.Top = WMStyleLength.Percent(46);
            }
            if (added is WMText text && font is not null) text.FontFamily = font;
        }, WMTemplateChangeKind.Layout | WMTemplateChangeKind.Order | WMTemplateChangeKind.Paint);
        editor.Select(added!.ID);
        OnElementAdded();
        Haptic?.Perform();
    }, exclusive: true);

    protected virtual void OnElementAdded() { }

    public Task EditTextAsync(string id)
    {
        if (templateDesign is not null)
        {
            OpenDesignTextEditor(id);
            return Task.CompletedTask;
        }
        return Run(async () =>
        {
            if (Editor is not { IsTransactionActive: false } editor || WMControlTree.Find(editor.Draft, id) is not WMText { IsLocked: false } text)
                return;
            var sheet = new MobileTextEditSheet(text, Proxy?.Exif);
            var dialog = StudioHost.ShowSheet<IReadOnlyList<WMExifConfigInfo>>(sheet);
            sheet.Completed += items => dialog.Close(items);
            sheet.Cancelled += () => dialog.Close();
            var value = await dialog.Result.WaitAsync(Token);
            if (value is null || !ReferenceEquals(editor, Editor) || WMControlTree.Find(editor.Draft, id) is not WMText { IsLocked: false } current)
                return;
            editor.Mutate("修改文字内容", () => current.Exifs = value.ToList(),
                WMTemplateChangeKind.Resource | WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint, [id]);
        });
    }

    private Task ReplaceLogoAsync(string id) => Run(async () =>
    {
        if (Editor is not { } editor) return;
        var path = await PickFileAsync("选择 Logo", ["*.png", "*.jpg", "*.jpeg", "*.webp"]);
        if (path is null || !ReferenceEquals(editor, Editor) || WMControlTree.Find(editor.Draft, id) is not WMLogo { IsLocked: false } logo) return;
        editor.Mutate("更换 Logo", () => { logo.Path = path; logo.AutoSetLogo = false; },
            WMTemplateChangeKind.Resource | WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint, [id]);
    });

    protected async Task<string?> PickFileAsync(string title, string[] patterns, bool useLocalPath = false)
    {
        var provider = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (provider?.CanOpen != true) return null;
        var picked = await provider.OpenFilePickerAsync(new() { Title = title, FileTypeFilter = [new(title) { Patterns = patterns }] });
        Token.ThrowIfCancellationRequested();
        if (picked.FirstOrDefault() is not { } file) return null;
        if (useLocalPath && file.TryGetLocalPath() is { } localPath && File.Exists(localPath)) return localPath;
        var baseDir = Session?.DirectoryPath ?? templateDesign?.Library.TemplatesRoot ?? Path.GetTempPath();
        var directory = Path.Combine(baseDir, "assets", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, Path.GetFileName(file.Name));
        await using var input = await file.OpenReadAsync();
        await using var output = File.Create(path);
        await input.CopyToAsync(output, Token);
        return path;
    }

    protected async Task<string?> ReadTemplateNameAsync(string title, string initial, string fieldName = "模板名称")
    {
        var name = new TextBox { Text = initial, Watermark = fieldName, MaxLength = 80 };
        global::Avalonia.Automation.AutomationProperties.SetName(name, fieldName);
        var body = Column(new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeight.SemiBold }, name);
        body.Margin = new(16);
        var dialog = StudioHost.ShowSheet<string>(body);
        body.Children.Add(Row(6, ActionButton("取消", () => { dialog.Close(); return Task.CompletedTask; }),
            ActionButton("保存", () =>
            {
                if (!string.IsNullOrWhiteSpace(name.Text)) dialog.Close(name.Text.Trim());
                return Task.CompletedTask;
            }, primary: true)));
        return await dialog.Result.WaitAsync(Token);
    }

    private void SetTemplateMarketVisible(bool showMarket)
    {
        if (ShowingTemplateMarket == showMarket) return;
        ShowingTemplateMarket = showMarket;
        SetPanelExpanded(showMarket);
        if (templateTabLocalBtn is not null && templateTabMarketBtn is not null)
        {
            StyleTemplateSubTab(templateTabLocalBtn, !showMarket);
            StyleTemplateSubTab(templateTabMarketBtn, showMarket);
        }
        if (templateTabLocalView is not null) templateTabLocalView.IsVisible = !showMarket;
        if (templateTabMarketHost is not null)
        {
            templateTabMarketHost.IsVisible = showMarket;
            if (showMarket)
            {
                if (templateTabMarketHost.Content is null && LibraryHost is { } lib && MarketplaceService is { } market && templateTabKind.HasValue && templateTabOnUse is not null)
                {
                    embeddedMarket ??= CreateEmbeddedMarket(lib, market, templateTabKind.Value, templateTabOnUse);
                    if (embeddedMarket.Parent is Panel oldParent) oldParent.Children.Remove(embeddedMarket);
                    else if (embeddedMarket.Parent is ContentControl oldContent) oldContent.Content = null;
                    templateTabMarketHost.Content = embeddedMarket;
                }
                embeddedMarket?.EnsureLoaded();
            }
        }
        if (!showMarket && templateLocalDirty)
        {
            templateLocalDirty = false;
            InvalidateTab(0, refreshIfActive: ActiveTab == 0);
            return;
        }
        ArrangePanel();
    }

    private static void StyleTemplateSubTab(Button button, bool selected)
    {
        if (button.Content is Border pill && pill.Child is TextBlock tb)
        {
            tb.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
            if (selected)
            {
                MobileGalleryUi.Surface(pill, "MobileToolTileBrush");
                MobileVisuals.BindToken(tb, TextBlock.ForegroundProperty, "TextPrimaryBrush");
            }
            else
            {
                pill.Background = Brushes.Transparent;
                MobileVisuals.BindToken(tb, TextBlock.ForegroundProperty, "TextMutedBrush");
            }
        }
    }

    private Button? templateTabLocalBtn, templateTabMarketBtn;
    private Control? templateTabLocalView;
    private ContentControl? templateTabMarketHost;
    private WMTemplateKind? templateTabKind;
    private Func<WMTemplateList, Task>? templateTabOnUse;
    private bool templateLocalDirty;

    protected void SyncTemplateMarketVisibility(bool showMarket) => SetTemplateMarketVisible(showMarket);

    protected void MarkLocalTemplatesDirty()
    {
        if (ShowingTemplateMarket) { templateLocalDirty = true; return; }
        templateLocalDirty = false;
        InvalidateTab(0, refreshIfActive: ActiveTab == 0);
    }

    protected bool ShowingTemplateMarket { get; set; }
    private MobileTemplateMarketBrowser? embeddedMarket;
    private string localTemplateSearch = "";

    protected int LocalTemplateCount(WMTemplateKind kind) => LibraryHost is { } lib
        ? lib.Library.Templates.Count(item => (item.Canvas?.PosterManifest.Kind ?? WMTemplateKind.Watermark) == kind)
        : 0;

    internal Control BuildRichTemplateTab(
        WMTemplateKind kind,
        Func<WMTemplateList, Task> onUseLocal,
        int? photoCount = null,
        string? selectedTemplateId = null,
        IEnumerable<Control>? leadingCards = null,
        Control? extraSectionBelow = null,
        IEnumerable<Control>? headerActions = null)
    {
        templateTabKind = kind;
        templateTabOnUse = onUseLocal;
        var count = LocalTemplateCount(kind);
        var localLabel = count > 0 ? $"已下载 {count}" : "已下载";
        var localBtn = MobileGalleryUi.SubTabButton(localLabel, !ShowingTemplateMarket, () => SetTemplateMarketVisible(false), pillWhenSelected: true);
        global::Avalonia.Automation.AutomationProperties.SetName(localBtn, "已下载");
        templateTabLocalBtn = localBtn;

        var marketBtn = MobileGalleryUi.SubTabButton("模板市场", ShowingTemplateMarket, () => SetTemplateMarketVisible(true), pillWhenSelected: true);
        templateTabMarketBtn = marketBtn;

        var leftSeg = Row(4, localBtn, marketBtn);
        var headerBar = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Margin = new(2, 0, 2, 0) };
        headerBar.Children.Add(Horizontal(leftSeg));
        if (headerActions is not null)
        {
            var actions = Row(4);
            actions.VerticalAlignment = VerticalAlignment.Center;
            foreach (var action in headerActions) actions.Children.Add(action);
            Grid.SetColumn(actions, 1);
            headerBar.Children.Add(actions);
        }

        var shell = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 6, Margin = new(8, 2, 8, 4) };
        shell.Children.Add(headerBar);

        var bodyHost = new Grid();
        Grid.SetRow(bodyHost, 1);
        shell.Children.Add(bodyHost);

        var marketHost = new ContentControl { IsVisible = ShowingTemplateMarket };
        templateTabMarketHost = marketHost;
        if (LibraryHost is { } lib && MarketplaceService is { } market)
        {
            if (ShowingTemplateMarket)
            {
                embeddedMarket ??= CreateEmbeddedMarket(lib, market, kind, onUseLocal);
                if (embeddedMarket.Parent is Panel oldParent) oldParent.Children.Remove(embeddedMarket);
                else if (embeddedMarket.Parent is ContentControl oldContent) oldContent.Content = null;
                marketHost.Content = embeddedMarket;
                embeddedMarket.EnsureLoaded();
            }
        }
        else
        {
            marketHost.Content = new TextBlock
            {
                Text = "当前会话未配置模板市场服务",
                Foreground = MobileVisuals.Muted,
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        var body = new StackPanel { Spacing = 10, Margin = new(0, 0, 0, 10) };

        if (count >= 3 || !string.IsNullOrEmpty(localTemplateSearch))
        {
            var searchBox = new TextBox
            {
                Text = localTemplateSearch,
                Watermark = kind == WMTemplateKind.Collage ? "搜索已下载拼图" : "搜索已下载模板",
                FontSize = 13,
                MinHeight = 34,
                BorderThickness = new(0),
                Background = Brushes.Transparent,
                Padding = new(0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Classes = { "mobile-search" }
            };
            global::Avalonia.Automation.AutomationProperties.SetName(searchBox, searchBox.Watermark);
            searchBox.TextChanged += (_, _) =>
            {
                var next = searchBox.Text ?? "";
                if (localTemplateSearch == next) return;
                localTemplateSearch = next;
                InvalidateTab(0);
            };
            var searchRow = new Grid { ColumnDefinitions = new("18,*"), ColumnSpacing = 6 };
            searchRow.Children.Add(MobileVisuals.Icon("magnifying-glass", 14, MobileVisuals.Muted));
            Grid.SetColumn(searchBox, 1);
            searchRow.Children.Add(searchBox);
            var searchFrame = new Border { Child = searchRow, CornerRadius = new(17), Padding = new(11, 0), MinHeight = 34 };
            MobileGalleryUi.Surface(searchFrame, "SurfaceMutedBrush");
            body.Children.Add(searchFrame);
        }

        var items = LibraryHost is { } libHost
            ? libHost.Library.Templates
                .Where(item => (item.Canvas?.PosterManifest.Kind ?? WMTemplateKind.Watermark) == kind)
                .Where(item => string.IsNullOrWhiteSpace(localTemplateSearch) ||
                    (item.Canvas?.Name ?? item.ID).Contains(localTemplateSearch.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToArray()
            : [];
        if (kind == WMTemplateKind.Collage && photoCount is { } pc)
            items = items.OrderBy(item => WMCollageTemplate.Frames(item.Canvas).Count != pc).ToArray();

        var columns = wide ? 3 : 2;
        var cardList = new List<Control>();
        if (leadingCards is not null) cardList.AddRange(leadingCards);
        foreach (var item in items)
        {
            LibraryHost!.Library.RequestPreview(item.Path);
            var isSelected = !string.IsNullOrEmpty(selectedTemplateId) && (selectedTemplateId == item.ID || selectedTemplateId == item.Canvas?.ID);
            cardList.Add(RichLocalTemplateCard(item, () => Run(() => onUseLocal(item), exclusive: true), isSelected));
        }

        if (cardList.Count > 0)
        {
            var grid = new UniformGrid { Columns = columns, ColumnSpacing = 8, RowSpacing = 8 };
            foreach (var card in cardList) grid.Children.Add(card);
            body.Children.Add(grid);
        }
        else
        {
            var emptyText = string.IsNullOrWhiteSpace(localTemplateSearch)
                ? (kind == WMTemplateKind.Collage ? "还没有已下载拼图模板" : "还没有已下载水印模板")
                : "没有找到匹配的模板";
            body.Children.Add(new Border
            {
                CornerRadius = new(14),
                Padding = new(14, 16),
                Background = MobileVisuals.Brush("#10000000"),
                Child = new TextBlock
                {
                    Text = emptyText,
                    Foreground = MobileVisuals.Muted,
                    FontSize = 12.5,
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            });
        }

        if (extraSectionBelow is not null)
            body.Children.Add(extraSectionBelow);

        if (MarketplaceService is not null)
        {
            var browseRow = Row(6,
                MobileVisuals.Icon("storefront", 16, MobileVisuals.PrimaryText),
                MobileVisuals.Text(kind == WMTemplateKind.Collage ? "去模板市场发现更多拼图" : "去模板市场逛逛", 12.5, MobileVisuals.PrimaryText, FontWeight.SemiBold),
                MobileVisuals.Icon("caret-right", 13, MobileVisuals.PrimaryText));
            browseRow.HorizontalAlignment = HorizontalAlignment.Center;
            browseRow.VerticalAlignment = VerticalAlignment.Center;
            var browseBtn = MobileMotion.SurfaceButton(MobileVisuals.Button("去模板市场逛逛", browseRow));
            browseBtn.MinHeight = 40;
            browseBtn.CornerRadius = new(14);
            browseBtn.Background = MobileVisuals.PrimarySoft;
            browseBtn.HorizontalContentAlignment = HorizontalAlignment.Center;
            browseBtn.Click += (_, _) => SetTemplateMarketVisible(true);
            body.Children.Add(browseBtn);
        }

        var scroller = Vertical(body);
        scroller.IsVisible = !ShowingTemplateMarket;
        templateTabLocalView = scroller;
        bodyHost.Children.Add(scroller);
        bodyHost.Children.Add(marketHost);
        return shell;
    }

    private MobileTemplateMarketBrowser CreateEmbeddedMarket(
        WMNativeTemplateLibraryHost lib,
        IWMTemplateMarketplaceService market,
        WMTemplateKind kind,
        Func<WMTemplateList, Task> onUseLocal)
    {
        var browser = new MobileTemplateMarketBrowser(lib, market, StudioHost, kind);
        browser.TemplateDownloaded += _ =>
        {
            if (disposing) return;
            OnEmbeddedTemplateDownloaded();
        };
        browser.TemplateSelected += local =>
        {
            if (disposed) return;
            SetTemplateMarketVisible(false);
            _ = Run(() => onUseLocal(local), exclusive: true);
        };
        return browser;
    }

    private bool disposed => disposing;

    protected virtual void OnEmbeddedTemplateDownloaded()
    {
        InvalidateTab(0, refreshIfActive: ActiveTab == 0 && !ShowingTemplateMarket);
    }

    protected void RefreshMarketBadges() => embeddedMarket?.RefreshDownloadedStatus();

    protected void DisposeEmbeddedMarket()
    {
        if (embeddedMarket is null) return;
        if (embeddedMarket.Parent is Panel p) p.Children.Remove(embeddedMarket);
        else if (embeddedMarket.Parent is ContentControl c) c.Content = null;
        embeddedMarket.Dispose();
        embeddedMarket = null;
    }

    protected Button RichLocalTemplateCard(WMTemplateList item, Func<Task> use, bool selected)
    {
        var name = string.IsNullOrWhiteSpace(item.Canvas?.Name) ? item.ID : item.Canvas.Name;
        var slots = item.Canvas is not null ? WMPosterAssetSlots.OrderedPhotoSlots(item.Canvas).Count : 0;
        var sizing = item.Canvas?.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary ? "跟随主图" : "固定画布";
        var picture = new Image { Stretch = Stretch.Uniform };
        var placeholder = MobileVisuals.Icon("image", 22, MobileVisuals.Muted);
        placeholder.Opacity = 0.42;
        if (!string.IsNullOrWhiteSpace(item.Src))
        {
            picture.Source = CachedThumbnail(item.Src, () => LibraryHost?.Surfaces.OpenRead(item.Src) ?? ServicesOpt?.OpenAssetPreview(item.Src) ?? templateDesign?.OpenAssetPreview(item.Src), 300);
            placeholder.IsVisible = picture.Source is null;
        }
        var previewLayers = new Grid { Children = { placeholder, picture } };
        if (selected)
        {
            previewLayers.Children.Add(new Border
            {
                Width = 20, Height = 20, CornerRadius = new(10),
                Background = MobileVisuals.Primary,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new(0, 5, 5, 0),
                IsHitTestVisible = false,
                Child = MobileVisuals.Icon("check", 11, Brushes.White)
            });
        }
        var thumbFrame = new Border
        {
            Height = 76,
            CornerRadius = new(10),
            ClipToBounds = true,
            Padding = new(4),
            Child = previewLayers
        };
        MobileGalleryUi.Surface(thumbFrame, "SurfaceMutedBrush");

        var titleText = new TextBlock
        {
            Text = name,
            FontSize = 12,
            FontWeight = selected ? FontWeight.Bold : FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        if (selected) MobileVisuals.BindToken(titleText, TextBlock.ForegroundProperty, "AccentTextBrush");
        else titleText.Foreground = CurrentInk;

        var metaText = new TextBlock
        {
            Text = $"{sizing} · {slots} 槽",
            FontSize = 10,
            Foreground = MobileVisuals.Muted,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var cardBody = new StackPanel
        {
            Spacing = 4,
            Children = { thumbFrame, titleText, metaText }
        };
        var frame = new Border
        {
            CornerRadius = new(14),
            Padding = new(6),
            BorderThickness = new(selected ? 1.5 : 1),
            Child = cardBody
        };
        MobileGalleryUi.Surface(frame, "SurfaceBrush");
        frame.BorderBrush = selected ? MobileVisuals.Primary : MobileVisuals.Brush("#14000000");

        var button = MobileMotion.CapsuleButton(MobileVisuals.Button(name, frame));
        button.Padding = new(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Click += async (_, _) => await use();
        return button;
    }

    protected Button RichActionTemplateCard(string name, string subtitle, Control visual, Func<Task> action, bool selected)
    {
        var visualFrame = new Border
        {
            Height = 76,
            CornerRadius = new(10),
            ClipToBounds = true,
            Padding = new(4),
            Child = visual
        };
        MobileGalleryUi.Surface(visualFrame, "SurfaceMutedBrush");

        var titleText = new TextBlock
        {
            Text = name,
            FontSize = 12,
            FontWeight = selected ? FontWeight.Bold : FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        if (selected) MobileVisuals.BindToken(titleText, TextBlock.ForegroundProperty, "AccentTextBrush");
        else titleText.Foreground = CurrentInk;

        var metaText = new TextBlock
        {
            Text = subtitle,
            FontSize = 10,
            Foreground = MobileVisuals.Muted,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var frame = new Border
        {
            CornerRadius = new(14),
            Padding = new(6),
            BorderThickness = new(selected ? 1.5 : 1),
            Child = new StackPanel { Spacing = 4, Children = { visualFrame, titleText, metaText } }
        };
        MobileGalleryUi.Surface(frame, "SurfaceBrush");
        frame.BorderBrush = selected ? MobileVisuals.Primary : MobileVisuals.Brush("#14000000");

        var button = MobileMotion.CapsuleButton(MobileVisuals.Button(name, frame));
        button.Padding = new(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Click += async (_, _) => await action();
        return button;
    }

    protected Control LocalTemplates(WMTemplateKind kind, Func<WMTemplateList, Task> use, int? photoCount = null,
        string? selectedTemplateId = null, IEnumerable<Control>? leadingCards = null, IEnumerable<Control>? trailingCards = null)
    {
        var items = LibraryHost is { } lib
            ? lib.Library.Templates.Where(item => (item.Canvas?.PosterManifest.Kind ?? WMTemplateKind.Watermark) == kind).ToArray()
            : [];
        if (kind == WMTemplateKind.Collage && photoCount is { } count)
            items = items.OrderBy(item => WMCollageTemplate.Frames(item.Canvas).Count != count).ToArray();
        var row = Row(8);
        if (leadingCards is not null)
            foreach (var card in leadingCards) row.Children.Add(card);
        foreach (var item in items)
        {
            LibraryHost!.Library.RequestPreview(item.Path);
            var isSelected = !string.IsNullOrEmpty(selectedTemplateId) && (selectedTemplateId == item.ID || selectedTemplateId == item.Canvas?.ID);
            row.Children.Add(TemplateCard(item.Canvas?.Name ?? item.ID, item.Src, () => use(item), selected: isSelected));
        }
        if (trailingCards is not null)
            foreach (var card in trailingCards) row.Children.Add(card);
        return row.Children.Count == 0
            ? new TextBlock { Text = "暂无本地模板", Foreground = MobileVisuals.Muted, FontSize = 12.5, Margin = new(6, 12) }
            : Horizontal(row);
    }

    protected Button TemplateCard(string name, string? src, Func<Task> use, NativeMarketImageCache? market = null,
        bool selected = false, bool showDownloadBadge = false)
    {
        var picture = new Image { Stretch = Stretch.Uniform };
        var placeholder = MobileVisuals.Icon("image", 20, MobileVisuals.Muted);
        placeholder.Opacity = 0.45;
        if (!string.IsNullOrWhiteSpace(src))
        {
            if (market is null)
            {
                picture.Source = CachedThumbnail(src, () => LibraryHost?.Surfaces.OpenRead(src) ?? ServicesOpt?.OpenAssetPreview(src) ?? templateDesign?.OpenAssetPreview(src), 220);
                placeholder.IsVisible = picture.Source is null;
            }
            else
            {
                picture.AttachedToVisualTree += (_, _) => _ = Track(async () =>
                {
                    try
                    {
                        var bitmap = await market.GetAsync(src, Token);
                        if (!disposing && TopLevel.GetTopLevel(picture) is not null)
                        {
                            picture.Source = bitmap;
                            placeholder.IsVisible = bitmap is null;
                        }
                    }
                    catch (OperationCanceledException) { }
                    catch (HttpRequestException) { }
                    catch (InvalidOperationException) { }
                    catch (ArgumentException) { }
                    catch (FormatException) { }
                });
                picture.DetachedFromVisualTree += (_, _) => { picture.Source = null; placeholder.IsVisible = true; };
            }
        }
        var previewLayers = new Grid { Children = { placeholder, picture } };
        if (showDownloadBadge)
        {
            previewLayers.Children.Add(new Border
            {
                Width = 18, Height = 18, CornerRadius = new(9),
                Background = MobileVisuals.Brush("#99000000"),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 3, 3, 0),
                IsHitTestVisible = false,
                Child = MobileVisuals.Icon("arrow-down", 10, Brushes.White)
            });
        }
        var thumbFrame = new Border
        {
            Width = 74, Height = 64,
            CornerRadius = new(10),
            ClipToBounds = true,
            Padding = new Thickness(2),
            Child = previewLayers
        };
        MobileGalleryUi.Surface(thumbFrame, "SurfaceBrush");

        var label = new TextBlock
        {
            Text = name, FontSize = 11, FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 76
        };
        if (selected) MobileVisuals.BindToken(label, TextBlock.ForegroundProperty, "AccentTextBrush");
        else label.Foreground = CurrentInk;
        var body = new StackPanel
        {
            Spacing = 5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { thumbFrame, label }
        };
        var frameLayers = new Grid { Children = { body } };
        if (selected)
        {
            var dot = new Border
            {
                Width = 6, Height = 6, CornerRadius = new(3),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 1, 0),
                IsHitTestVisible = false
            };
            MobileVisuals.BindToken(dot, Border.BackgroundProperty, "AccentBrush");
            frameLayers.Children.Add(dot);
        }
        var frame = MobileGalleryUi.FrostedSurface(
            frameLayers,
            new CornerRadius(14),
            selected ? FrostedGlassTone.Selected : FrostedGlassTone.Button,
            selected ? FrostedShadowLevel.Selected : FrostedShadowLevel.Button,
            liveBlur: false,
            padding: new Thickness(5));
        frame.Width = 86;
        frame.Height = 96;

        var button = MobileMotion.CapsuleButton(MobileVisuals.Button(name, frame));
        button.MinWidth = 86;
        button.MinHeight = 96;
        button.Padding = new(0);
        button.ClipToBounds = false;
        button.Click += async (_, _) => await use();
        return button;
    }

    protected IImage? MediaThumbnail(WMWorkspaceMedia media)
    {
        var path = media.Artifact.PreviewPath ?? media.Artifact.FilePath;
        return CachedThumbnail(path, () => File.OpenRead(path), 160);
    }

    private IImage? CachedThumbnail(string key, Func<Stream?> open, int edge)
    {
        if (thumbs.TryGetValue(key, out var cached)) return cached.Bitmap;
        try
        {
            if (Bitmaps.AcquirePhotoThumbnail(key, open, edge) is not { } lease) return null;
            thumbs.Add(key, lease);
            return lease.Bitmap;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException) { return null; }
    }

    public void Undo()
    {
        if (!Ready || busy || !DesignMode || !CloseInputs() || Editor?.Undo() != true) return;
        Haptic?.Perform();
    }

    public void Redo()
    {
        if (!Ready || busy || !DesignMode || !CloseInputs() || Editor?.Redo() != true) return;
        Haptic?.Perform();
    }

    public async Task ExportAsync()
    {
        var leave = false;
        await Run(async () =>
        {
            if (!CloseInputs() || !CanExport) return;
            if (await PrepareExportAsync() is { } adapter)
                await MobileExportSheet.ShowAsync(StudioHost.Dialogs, adapter, Services.Share, BackDispatcher, Haptic, (msg, err) => StudioHost.ShowToast(msg, err),
                    cancelOnBackConfirmed: mediaStudio ? () => leave = true : null, longOperation: Services.LongOperation);
        }, exclusive: true);
        if (leave && !disposing) await StudioHost.PopPageAsync();
    }

    protected bool CloseInputs()
    {
        nudge?.Finish();
        layers?.CommitPendingRename();
        var valid = inspector?.CommitPendingInputs() ?? true;
        inspector?.CloseEditors();
        return valid && CommitFeatureInputs() && Editor?.IsTransactionActive != true && !Canvas.IsInteracting;
    }

    protected virtual bool CommitFeatureInputs() => true;

    public virtual Task<bool> OpenToolAsync(string id)
    {
        if (disposing || busy || Editor is null || Editor.IsTransactionActive && assetSelection is null)
            return Task.FromResult(false);
        var tool = WMPosterEditorPresentationState.ToolsFor(Selected).FirstOrDefault(item => item.Id == id);
        if (tool is null) return Task.FromResult(false);
        if (Selected?.IsLocked == true && tool.Panel is WMPosterMobilePanel.AssetLibrary or WMPosterMobilePanel.TextContent)
        {
            ShowNotice("图层已锁定，解锁后再编辑。", true);
            return Task.FromResult(false);
        }
        CloseInputs();
        CancelAsset();
        CloseText();
        collapsed = false;
        nudging = false;
        panelExpanded = false;
        ActiveToolId = tool.Id;
        switch (tool.Panel)
        {
            case WMPosterMobilePanel.Layers:
                Panel = WMPosterMobilePanel.Layers;
                SelectTab(3);
                break;
            case WMPosterMobilePanel.Add:
                Panel = WMPosterMobilePanel.Add;
                SelectTab(4);
                break;
            case WMPosterMobilePanel.TextContent:
                if (Selected is not null) _ = EditTextAsync(Selected.ID);
                break;
            case WMPosterMobilePanel.AssetLibrary:
                if (Selected is not null) OpenAssets(Selected);
                break;
            case WMPosterMobilePanel.Properties:
                Panel = WMPosterMobilePanel.Properties;
                if (Selected is null)
                {
                    SelectTab(1);
                }
                else
                {
                    Inspector.SectionFilter = tool.InspectorSection;
                    SelectTab(2, preserveInspectorFilter: true);
                }
                break;
        }
        ActiveToolId = tool.Id;
        Haptic?.Perform();
        return Task.FromResult(true);
    }

    protected Task Run(Func<Task> action, bool exclusive = false)
    {
        if (!Ready || busy) return Task.CompletedTask;
        return work.Run(async () =>
        {
            if (exclusive) { busy = true; RefreshCommands(); }
            try { await action(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!disposing) StudioHost.ShowToast(ex.Message, true); }
            finally { if (exclusive) { busy = false; if (!disposing) RefreshCommands(); } }
        });
    }

    protected Task Track(Func<Task> action) => work.Run(action);
    protected Task WaitForWorkAsync() => work.DrainAsync();

    protected void RefreshCommands()
    {
        undo.IsEnabled = Ready && !busy && CanMoveHistory(false);
        redo.IsEnabled = Ready && !busy && CanMoveHistory(true);
        export.IsEnabled = Ready && !busy && (templateDesign is not null ? Editor?.IsTransactionActive != true : CanExport);
        inspectorPanel.IsEnabled = Ready && !busy;
        Canvas.IsEnabled = Ready && !busy;
        canvasActions.IsEnabled = !busy;
        if (templateDesign is not null) loading.IsVisible = designRendering;
    }

    private void Fit()
    {
        Canvas.Fit();
        Haptic?.Perform();
    }

    protected IBrush CurrentInk => ActualThemeVariant == ThemeVariant.Dark ? MobileVisuals.Brush("#F3F4F6") : MobileVisuals.Ink;
    protected IBrush CurrentSecondaryInk => ActualThemeVariant == ThemeVariant.Dark ? MobileVisuals.Brush("#9CA3AF") : MobileVisuals.Secondary;

    private void PresentTheme()
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var studioBg = MobileVisuals.Brush(dark ? "#0E1014" : "#F2F3F6");
        var sheetBg = MobileVisuals.Brush(dark ? "#EB161920" : "#F0F7F9FC");
        var floatingSurface = MobileVisuals.Brush(dark ? "#D61E222A" : "#D9F7F9FC");
        Background = studioBg;
        header.Background = studioBg;
        inspectorPanel.Background = Brushes.Transparent;
        inset.Background = sheetBg;
        canvasActions.Background = floatingSurface;
        header.BorderBrush = inspectorPanel.BorderBrush = canvasActions.BorderBrush = tools.BorderBrush = Brushes.Transparent;
        var stageBg = dark || darkStage ? MobileVisuals.Brush("#0E1014") : studioBg;
        Canvas.StageBackground = Stage.Background = workspace.Background = stageBg;
        if (stageAppearance.Content is Border appearanceCircle)
        {
            var host = MobileGalleryUi.GetFrostedContentHost(appearanceCircle) ?? appearanceCircle;
            host.Child = MobileVisuals.Icon(darkStage ? "sun" : "moon", 17, CurrentInk);
        }
        if (tabVisuals.Count > 0) UpdateTabBarVisuals(force: true);
    }

    private Button CapsuleHistoryButton(string name, string icon, Func<Task> action)
    {
        var button = MobileMotion.CapsuleButton(MobileVisuals.Button(name, MobileVisuals.Icon(icon, 16)));
        button.Width = button.MinWidth = 30;
        button.Height = button.MinHeight = 28;
        button.CornerRadius = new(14);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Padding = new(0);
        button.Click += async (_, _) => await action();
        return button;
    }

    protected Button FloatingTopCircle(string name, string icon, Func<Task> action, double circleSize = 34, double iconSize = 17) =>
        MobileGalleryUi.FloatingCircleButton(name, icon, () => _ = action(), circleSize, iconSize);

    public void ApplySafeArea(Thickness padding) { safeArea = MobileSafeArea.Normalize(padding); ArrangeStudio(); }

    public async Task<bool> CanLeaveAsync()
    {
        if (StudioHost.Dialogs.Count > 0)
        {
            StudioHost.Dialogs.TryHandleBack();
            return false;
        }
        if (nudging)
        {
            nudge?.Finish();
            nudging = false;
            RefreshPanel();
            return false;
        }
        if (CloseFeatureOverlay()) return false;
        if (templateDesign is not null)
        {
            if (busy) return false;
            if (assetCropActive) { BackToAssets(); return false; }
            if (assetBrowser is not null || textContent is not null) { ClosePanel(); return false; }
            if (!await ConfirmDesignLeaveAsync()) return false;
        }
        else if ((!mediaStudio && busy) || !await ConfirmLeaveAsync()) return false;
        Dispose();
        await PendingDisposal;
        return true;
    }

    protected virtual Task<bool> ConfirmLeaveAsync() => Task.FromResult(true);
    protected virtual bool CloseFeatureOverlay() => false;

    public void Dispose()
    {
        if (disposing) return;
        disposing = true;
        transitionSettledSignal.TrySetCanceled();
        CancelSheetMotion();
        lifetime.Cancel();
        if (Editor is not null) Editor.Changed -= OnEditorChanged;
        ReleaseDesignModeResources();
        DisposeEmbeddedMarket();
        ReleaseFeatureControls();
        tabDeck.Children.Clear();
        specialPanelHost.Content = null;
        elementInspectorHost?.Children.Clear();
        elementInspectorHost = null;
        elementInspectorHint = null;
        nudgeView = null;
        nudge?.Dispose();
        inspector?.Dispose();
        layers?.Dispose();
        design.Presented -= OnDesignScenePresented;
        ReleasePlaceholder();
        var rendering = design.WaitForIdleAsync();
        design.Dispose();
        Canvas.Dispose();
        proxy?.Dispose();
        PendingDisposal = ReleaseAsync(rendering);
    }

    protected virtual void ReleaseFeatureControls() { }

    private async Task ReleaseAsync(Task rendering)
    {
        try
        {
            try { await Task.WhenAll(rendering, work.DrainAsync()); }
            finally
            {
                try { await DisposeDesignModeAsync(); }
                finally { if (Session is not null) await Session.DisposeAsync(); }
            }
        }
        finally
        {
            foreach (var lease in thumbs.Values) lease.Dispose();
            Bitmaps.Dispose();
            lifetime.Dispose();
        }
    }

    protected Button ActionButton(string label, Func<Task> action, string? automation = null, bool primary = false,
        string? icon = null, double height = 44)
    {
        var text = MobileVisuals.Text(label, 13.5, color: null, primary ? FontWeight.SemiBold : FontWeight.Medium);
        if (primary) MobileVisuals.BindToken(text, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
        Control content;
        if (icon is null) content = text;
        else
        {
            var glyph = MobileVisuals.Icon(icon, 17);
            if (primary) MobileVisuals.BindToken(glyph, global::Avalonia.Controls.Documents.TextElement.ForegroundProperty, "MobilePrimaryCtaFgBrush");
            content = Row(6, glyph, text);
        }
        var pillHeight = Math.Max(36, height);
        var button = MobileMotion.SurfaceButton(MobileVisuals.Button(automation ?? label, content));
        button.Padding = new(14, 0);
        button.MinHeight = pillHeight;
        button.MinWidth = 44;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.CornerRadius = new(pillHeight / 2);
        button.BorderThickness = new(0);
        button.Classes.Add("mobile-shadow");
        button.Bind(TemplatedControl.BackgroundProperty, new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(
            primary ? "MobilePrimaryCtaBgBrush" : "MobileGlassButtonBrush"));
        button.Click += async (_, _) => await action();
        return button;
    }

    protected Button IconButton(string name, string icon, Func<Task> action)
    {
        var button = MobileMotion.ChromeButton(MobileVisuals.Button(name, MobileVisuals.Icon(icon, 20, CurrentInk)));
        button.Width = button.Height = button.MinHeight = 44;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.CornerRadius = new(22);
        button.Click += async (_, _) => await action();
        return button;
    }

    protected Button Compact(string label, string icon, Func<Task> action)
    {
        var button = ActionButton(label, action, icon: icon, height: 40);
        button.Padding = new(5, 0);
        return button;
    }

    protected static StackPanel Row(double space = 0, params Control[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = space };
        row.Children.AddRange(children);
        return row;
    }

    protected static StackPanel Column(params Control[] children)
    {
        var column = new StackPanel { Spacing = 8 };
        foreach (var child in children)
        {
            if (child.Parent is StackPanel former) former.Children.Remove(child);
            else if (child.Parent is ContentControl presenter) presenter.Content = null;
            column.Children.Add(child);
        }
        return column;
    }
    protected static ScrollViewer Horizontal(Control content)
    {
        if (content.Margin == default) content.Margin = new Thickness(6, 6, 6, 8);
        return new()
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
    }
    protected static ScrollViewer Vertical(Control content) => MobileScrollPhysics.Attach(new ScrollViewer { Content = content,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
    protected static ScrollViewer PanelContent(params Control[] children)
    {
        var body = Column(children);
        body.Margin = new Thickness(6, 4, 6, 8);
        body.ClipToBounds = false;
        return Vertical(body);
    }

    private static Control CardGrid(IEnumerable<Button> buttons)
    {
        var grid = new UniformGrid { Columns = 2, ColumnSpacing = 6, RowSpacing = 5 };
        foreach (var button in buttons) grid.Children.Add(button);
        return grid;
    }
}
