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

public abstract class MobileStudioPage : UserControl, IMobileSafeAreaAware, IMobileAsyncPage, IMobileNavigationGuard, IMobileTransitionAware
{
    private readonly MobileTaskGroup work = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly Grid root = new() { RowDefinitions = new("Auto,*,Auto,Auto") };
    private readonly Grid workspace = new() { RowDefinitions = new("*,Auto"), ColumnDefinitions = new("*,0") };
    private readonly Border header = new();
    private readonly Border inspectorPanel = new();
    private readonly Grid panel = new();
    private readonly Border inset = new();
    private readonly Border tools = new();
    private readonly ContentControl panelBody = new();
    private readonly Button fit;
    private readonly StackPanel tabs = new() { Orientation = Orientation.Horizontal };
    private readonly Border canvasActions = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new(8, 0, 8, 9), CornerRadius = new(22), Height = 44, IsVisible = false
    };
    private readonly Button undo, redo, export, collapse, stageAppearance;
    private readonly bool mediaStudio;
    private readonly TextBlock zoom;
    private readonly TextBlock message = new()
    {
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
        Background = StudioTheme.OverlayScrim, Foreground = Brushes.White, Padding = new(10), IsHitTestVisible = false
    };
    private readonly ProgressBar loading = new() { Height = 4, VerticalAlignment = VerticalAlignment.Top, IsIndeterminate = true };
    private readonly ComponentDesignHost design = new();
    private DesignerLayerTree? layers;
    private TemplateInspector? inspector;
    private MobileNudgePad? nudge;
    private readonly List<Button> tabButtons = [];
    private readonly List<Border> tabModifiedDots = [];
    private readonly List<WMZipedTemplate> marketTemplates = [];
    private NativeMarketImageCache? marketPreviews;
    private int marketStart;
    private bool marketHasMore = true;
    private Func<Control>[] sections = [];
    private Thickness safeArea;
    private bool darkStage;
    private bool wide, collapsed, nudging, disposing, ready, busy, transitionSettled = !MobileMotion.ShouldAnimatePages;
    private Action? pendingStart;
    private int tab;
    private Control? appliedFilmstrip;
    private string? selectedId;
    private WMPreTemplateProxy? proxy;

    protected MobileStudioPage(MobileApplicationServices services, MobileGalleryShell gallery,
        MobileExportPreferencesStore preferences, string exportName, IReadOnlyList<Control>? extraToolbar = null,
        bool mediaStudio = false, bool showHistory = true)
    {
        this.mediaStudio = mediaStudio;
        Services = services;
        Gallery = gallery;
        Preferences = preferences;
        TopLevel.SetAutoSafeAreaPadding(this, false);

        // Minimalist Flat Frosted Top Action Bar: (×) [↶|↷]  ...  [extra] [导出]
        var heading = new Grid { ColumnDefinitions = new("Auto,*,Auto"), Height = 52, Margin = new(14, 0, 14, 0), ClipToBounds = false };
        var leftCommands = Row(8, FloatingTopCircle("返回", "x", () => Gallery.PopPageAsync(), circleSize: 34, iconSize: 17));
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

        export = MobileMotion.CapsuleButton(ActionButton("导出", ExportAsync, exportName, primary: false));
        export.Background = Brushes.Transparent;
        export.Padding = new(0);
        export.Height = export.MinHeight = 34;
        export.MinWidth = 58;
        export.ClipToBounds = false;
        var exportText = MobileVisuals.Text("导出", 13, weight: FontWeight.SemiBold);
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
        Canvas.Snapped += () => Services.Haptic?.Perform();
        design.Failed += error => Gallery.ShowToast(error, true);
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
        Stage.Children.Add(loading);
        workspace.Children.Add(Stage);

        collapse = MobileMotion.CapsuleButton(IconButton("收起检查器", "caret-down", () =>
        {
            CloseInputs();
            collapsed = !collapsed;
            nudging = false;
            RefreshPanel();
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
        inspectorPanel.ClipToBounds = false;
        inspectorPanel.BorderThickness = new(0);
        inspectorPanel.ZIndex = 1;
        var sheetBackdrop = new FrostedGlassBackdrop
        {
            CornerRadius = new(22, 22, 0, 0),
            Tone = FrostedGlassTone.Sheet,
            Shadow = FrostedShadowLevel.Sheet,
            LiveBlur = false,
            BlurSigma = 18
        };
        var sheetHost = new Grid { ClipToBounds = false };
        sheetHost.Children.Add(sheetBackdrop);
        sheetHost.Children.Add(panel);
        inspectorPanel.Child = sheetHost;
        Grid.SetRow(inspectorPanel, 1);
        workspace.Children.Add(inspectorPanel);
        Grid.SetRow(workspace, 1);
        root.Children.Add(workspace);
        Grid.SetRow(inset, 3);
        root.Children.Add(inset);
        Content = root;

        if (!mediaStudio) EnsureDesignerControls();
        SizeChanged += (_, _) => ArrangeStudio();
        ActualThemeVariantChanged += (_, _) => PresentTheme();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !e.Handled)
            {
                e.Handled = true;
                if (!Gallery.TryHandleBack()) _ = Gallery.PopPageAsync();
            }
        };
        PresentTheme();
        ArrangeStudio();
        RefreshCommands();
    }

    protected MobileApplicationServices Services { get; }
    protected MobileGalleryShell Gallery { get; }
    protected MobileExportPreferencesStore Preferences { get; }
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
            NumericFactory = request => MobileDesignerFields.Create(request, Services.Haptic, Services.Back),
            GetFrame = () => Canvas.CurrentFrame,
            ReportError = error => Gallery.ShowToast(error, true),
            DeleteRequested = id => Run(() => Layers.DeleteAsync(id)),
            DuplicateRequested = id => Layers.Duplicate(id),
            EditTextContentRequested = EditTextAsync,
            PickResourceAsync = kind => PickFileAsync(kind == InspectorResourceKind.Font ? "选择字体" : "选择图片",
                kind == InspectorResourceKind.Font ? ["*.ttf", "*.otf"] : ["*.png", "*.jpg", "*.jpeg", "*.webp"])
        };
        layers.GetFrame = () => Canvas.CurrentFrame;
        layers.AddRequested = AddAsync;
        layers.ConfirmDeleteAsync = (name, count) => Gallery.Dialogs.ConfirmAsync("删除图层",
            count == 0 ? $"删除“{name}”？" : $"删除“{name}”及其 {count} 个子图层？", "删除", Token);
        layers.Failed += error => Gallery.ShowToast(error, true);
        nudge = new(() => Editor, () => Canvas.CurrentFrame, Services.Haptic);
    }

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
        : DesignMode ? Math.Min(210, Math.Max(0, viewportHeight * .38))
        : Math.Min(282, Math.Max(0, viewportHeight * .38 + 72));

    protected virtual bool AdaptiveCompactPanelHeight => false;

    protected virtual double MaxCompactPanelHeight(double viewportHeight, double filmstripHeight) =>
        Math.Clamp(viewportHeight * .44 - filmstripHeight * .4, 220, 320);

    public void OnPageTransitionSettled()
    {
        if (disposing || transitionSettled) return;
        transitionSettled = true;
        var launch = pendingStart;
        pendingStart = null;
        launch?.Invoke();
    }

    protected void Start(string cacheDir, string featureTag, MobileStudioLaunchContext context, bool watermarkOnly,
        CancellationToken launchCancellation, WMWorkspaceMode mode = WMWorkspaceMode.Template)
    {
        SetLoading("正在准备照片…");
        void Begin()
        {
            if (disposing) return;
            Initialization = work.Run(async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(Token, launchCancellation);
                try
                {
                    Session = await MobileEphemeralWorkspace.CreateAsync(cacheDir, featureTag, context.Entries,
                        Services.Storage!, Services.ExportSink, watermarkOnly, new Progress<(int, int)>(value =>
                        {
                            if (!disposing && !ready)
                                message.Text = value.Item1 < value.Item2 ? $"读取照片 {value.Item1 + 1} / {value.Item2}" : "正在导入照片…";
                        }), linked.Token, externalTemplatePreview: !mediaStudio, mode, context.Template);
                    linked.Token.ThrowIfCancellationRequested();
                    await InitializeEditorAsync(linked.Token);
                    linked.Token.ThrowIfCancellationRequested();
                    ready = true;
                    PresentSelection();
                    SetLoading(null);
                    RefreshPanel();
                }
                catch (OperationCanceledException) { SetLoading("照片导入已取消", false); }
                catch (Exception ex)
                {
                    SetLoading("照片导入失败", false);
                    if (!disposing) Gallery.ShowToast(ex.Message, true);
                }
                finally { if (!disposing) RefreshCommands(); }
            });
        }

        if (transitionSettled) Begin();
        else pendingStart = Begin;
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
        tabs.Children.Clear();
        tabButtons.Clear();
        tabModifiedDots.Clear();
        tabs.Spacing = 2;
        var minTabWidth = choices.Length <= 5 ? 62 : 56;
        for (var i = 0; i < choices.Length; i++)
        {
            var index = i;
            var (label, icon, _) = choices[i];
            var iconHost = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
            iconHost.Children.Add(MobileVisuals.Icon(icon, 17));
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
            var content = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(iconHost);
            content.Children.Add(new TextBlock { Text = label, FontSize = 10.5, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center });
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
        }
        RefreshPanel();
    }

    protected void SetTabModified(int index, bool modified)
    {
        if (index >= 0 && index < tabModifiedDots.Count)
            tabModifiedDots[index].IsVisible = modified;
    }

    protected void SelectTab(int index)
    {
        CloseInputs();
        tab = index;
        nudging = collapsed = false;
        OnTabSelected(index);
        RefreshPanel();
        PresentSelection();
    }

    protected virtual void OnTabSelected(int index) { }
    protected virtual bool ShouldShowSelectionActions => true;
    public bool IsSelectionToolbarVisible => canvasActions.IsVisible;

    protected void ShowFilmstrip(Control filmstrip)
    {
        appliedFilmstrip = filmstrip;
        Grid.SetRow(filmstrip, 2);
        root.Children.Add(filmstrip);
    }

    protected void SetLoading(string? label, bool animate = true)
    {
        message.Text = label;
        message.IsVisible = label is not null;
        loading.IsVisible = message.IsVisible && animate;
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
        wide = Bounds.Width >= 720;
        root.Margin = new(safeArea.Left, 0, safeArea.Right, 0);
        header.Padding = new(0, safeArea.Top, 0, 0);
        inset.Height = Math.Max(safeArea.Bottom, 14);
        workspace.ColumnDefinitions[1].Width = new(wide ? 320 : 0);
        Grid.SetColumn(inspectorPanel, wide ? 1 : 0);
        Grid.SetRow(inspectorPanel, wide ? 0 : 1);
        inspectorPanel.BorderThickness = new(0);
        inspectorPanel.CornerRadius = wide ? new(0) : new(22, 22, 0, 0);
        inspectorPanel.Padding = new(0);
        panel.Margin = wide ? new(8, 8, 8, 0) : new(10, 10, 10, 0);
        inspectorPanel.BoxShadow = default;
        if (MobileGalleryUi.GetFrostedBackdrop(inspectorPanel) is { } sheetGlass)
        {
            sheetGlass.CornerRadius = wide ? new(0) : new(22, 22, 0, 0);
            sheetGlass.Shadow = wide ? FrostedShadowLevel.None : FrostedShadowLevel.Sheet;
        }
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
        tools.IsVisible = DesignMode || mediaStudio;
        collapse.IsVisible = !wide;
        var isCollapsed = !wide && collapsed && (DesignMode || mediaStudio);
        tools.Margin = isCollapsed ? new(0, 0, 0, 2) : new(0, 2, 0, 2);
        tools.Padding = isCollapsed ? new(0) : new(0, 2, 0, 0);
        tools.BorderThickness = new(0);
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
        else if (AdaptiveCompactPanelHeight)
        {
            var preferred = PreferredCompactPanelHeight(Bounds.Height, appliedFilmstrip?.Height ?? 0);
            if (double.IsNaN(preferred))
            {
                panelBody.Height = double.NaN;
                panelBody.MinHeight = 0;
                panelBody.MaxHeight = MaxCompactPanelHeight(Bounds.Height, appliedFilmstrip?.Height ?? 0);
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
            var targetBodyHeight = PreferredCompactPanelHeight(Bounds.Height, appliedFilmstrip?.Height ?? 0);
            panelBody.Height = targetBodyHeight;
            panelBody.MinHeight = double.IsNaN(targetBodyHeight) ? 0 : targetBodyHeight;
            panelBody.MaxHeight = double.IsNaN(targetBodyHeight) ? double.PositiveInfinity : targetBodyHeight;
        }
    }

    protected void RefreshPanel()
    {
        if (disposing) return;
        foreach (var (button, index) in tabButtons.Select((button, index) => (button, index)))
        {
            var isSelected = index == tab && !nudging;
            if (button.Content is Border pill && pill.Child is StackPanel content)
            {
                pill.BorderThickness = new(0);
                if (isSelected)
                {
                    MobileGalleryUi.Surface(pill, "MobileGlassSelectedBrush");
                    pill.BorderBrush = Brushes.Transparent;
                    pill.BoxShadow = MobileGalleryUi.SelectedCardGlow;
                }
                else
                {
                    pill.Background = Brushes.Transparent;
                    pill.BorderBrush = Brushes.Transparent;
                    pill.BoxShadow = default;
                }
                var iconControl = content.Children[0] is Grid g && g.Children.Count > 0 ? g.Children[0] : content.Children[0];
                var labelText = (TextBlock)content.Children[1];
                if (isSelected)
                {
                    MobileVisuals.BindToken(iconControl, global::Avalonia.Controls.Documents.TextElement.ForegroundProperty, "AccentTextBrush");
                    MobileVisuals.BindToken(labelText, TextBlock.ForegroundProperty, "AccentTextBrush");
                }
                else
                {
                    global::Avalonia.Controls.Documents.TextElement.SetForeground(iconControl, CurrentSecondaryInk);
                    labelText.Foreground = CurrentSecondaryInk;
                }
                labelText.FontWeight = FontWeight.SemiBold;
            }
        }
        var collapsePill = MobileGalleryUi.FrostedSurface(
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
        global::Avalonia.Automation.AutomationProperties.SetName(collapse, collapsed ? "展开检查器" : "收起检查器");
        panelBody.Content = !Ready ? null : !DesignMode && !mediaStudio ? AlternatePanel()
            : collapsed && !wide ? null : nudging ? Vertical(Nudge)
            : tab < sections.Length ? sections[tab]() : null;
        ArrangePanel();
    }

    protected virtual Control? AlternatePanel() => null;

    private void OnEditorChanged()
    {
        if (disposing) return;
        if (selectedId != Editor!.SelectedControlId)
        {
            selectedId = Editor.SelectedControlId;
            if (nudging) { nudging = false; RefreshPanel(); }
            SelectionChanged();
        }
        PresentSelection();
        RefreshCommands();
        EditorChanged();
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
        if (selected is WMLogo) row.Children.Add(Compact("换图", "image", () => ReplaceLogoAsync(selected.ID)));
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

    protected Control ElementInspector()
    {
        if (Selected is null)
            return new Border
            {
                Background = MobileVisuals.PrimarySoft, CornerRadius = new(15), Padding = new(14, 12),
                Child = Row(10, MobileVisuals.Icon("hand-tap", 18, MobileVisuals.PrimaryText),
                    new TextBlock { Text = "轻点画布上的文字、Logo、容器或线条即可编辑", TextWrapping = TextWrapping.Wrap,
                        Foreground = MobileVisuals.PrimaryText, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center })
            };

        var styleSection = Selected switch
        {
            WMText => WMTemplateMobileInspectorSection.TextFormat,
            WMLogo => WMTemplateMobileInspectorSection.Logo,
            WMLine => WMTemplateMobileInspectorSection.Line,
            _ => WMTemplateMobileInspectorSection.Container
        };
        var row = Row(4);
        row.Children.Add(SectionChip("样式", Inspector.SectionFilter == styleSection, () => { Inspector.SectionFilter = styleSection; RefreshPanel(); }));
        row.Children.Add(SectionChip("布局", Inspector.SectionFilter == WMTemplateMobileInspectorSection.Position, () => { Inspector.SectionFilter = WMTemplateMobileInspectorSection.Position; RefreshPanel(); }));
        if (Selected is WMText)
            row.Children.Add(SectionChip("排版", Inspector.SectionFilter == WMTemplateMobileInspectorSection.TextTypography, () => { Inspector.SectionFilter = WMTemplateMobileInspectorSection.TextTypography; RefreshPanel(); }));
        row.Children.Add(SectionChip("全部", Inspector.SectionFilter is null, () => { Inspector.SectionFilter = null; RefreshPanel(); }));
        return Column(Horizontal(row), Inspector);

        Button SectionChip(string label, bool active, Action click) =>
            MobileGalleryUi.SubTabButton(label, active, click, pillWhenSelected: true);
    }

    public Task AddAsync(Type type, string? parent = null) => Run(async () =>
    {
        if (Editor is not { IsTransactionActive: false } editor || Canvas.IsInteracting) return;
        string? font = null;
        if (type == typeof(WMText))
        {
            if (!Global.TryGetFont(Global.DefaultFont, out _))
            {
                var result = await Services.Resources.DownloadFontAsync(Global.DefaultFont, Token);
                if (result.Succeeded) font = Global.DefaultFont;
            }
            else font = Global.DefaultFont;
        }
        Token.ThrowIfCancellationRequested();
        IWMControl? added = null;
        editor.Mutate("添加图层", () =>
        {
            added = WMControlTree.Add(editor.Draft, type, parent);
            if (parent is null)
            {
                added.Style.Left = WMStyleLength.Percent(40);
                added.Style.Top = WMStyleLength.Percent(46);
            }
            if (added is WMText text && font is not null) text.FontFamily = font;
        }, WMTemplateChangeKind.Layout | WMTemplateChangeKind.Order | WMTemplateChangeKind.Paint);
        editor.Select(added!.ID);
        OnElementAdded();
        Services.Haptic?.Perform();
    });

    protected virtual void OnElementAdded() { }

    public Task EditTextAsync(string id) => Run(async () =>
    {
        if (Editor is not { IsTransactionActive: false } editor || WMControlTree.Find(editor.Draft, id) is not WMText { IsLocked: false } text)
            return;
        var sheet = new MobileTextEditSheet(text, Proxy?.Exif);
        var dialog = Gallery.ShowSheet<IReadOnlyList<WMExifConfigInfo>>(sheet);
        sheet.Completed += items => dialog.Close(items);
        sheet.Cancelled += () => dialog.Close();
        var value = await dialog.Result.WaitAsync(Token);
        if (value is null || !ReferenceEquals(editor, Editor) || WMControlTree.Find(editor.Draft, id) is not WMText { IsLocked: false } current)
            return;
        editor.Mutate("修改文字内容", () => current.Exifs = value.ToList(),
            WMTemplateChangeKind.Resource | WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint, [id]);
    });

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
        var directory = Path.Combine(Session!.DirectoryPath, "assets", Guid.NewGuid().ToString("N"));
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
        var dialog = Gallery.ShowSheet<string>(body);
        body.Children.Add(Row(6, ActionButton("取消", () => { dialog.Close(); return Task.CompletedTask; }),
            ActionButton("保存", () =>
            {
                if (!string.IsNullOrWhiteSpace(name.Text)) dialog.Close(name.Text.Trim());
                return Task.CompletedTask;
            }, primary: true)));
        return await dialog.Result.WaitAsync(Token);
    }

    protected bool ShowingTemplateMarket { get; private set; }

    protected Button LocalTemplateButton() => ActionButton("本地模板", () =>
    {
        ShowingTemplateMarket = false;
        RefreshPanel();
        return Task.CompletedTask;
    }, primary: !ShowingTemplateMarket);

    protected Button MarketTemplateButton(WMTemplateMarketCategory category) => ActionButton("模板市场", () => Run(async () =>
    {
        ShowingTemplateMarket = true;
        RefreshPanel();
        if (marketTemplates.Count == 0) await LoadMarketTemplatesAsync(category);
    }, exclusive: true), primary: ShowingTemplateMarket);

    protected Control MarketTemplates(WMTemplateMarketCategory category, Func<WMTemplateList, Task> use, string? selectedTemplateId = null)
    {
        marketPreviews ??= new(null, decodeWidth: 220);
        var row = Row(8);
        foreach (var item in marketTemplates)
        {
            var downloaded = Services.Templates.Library.FindPackage(item.WatermarkId, null) is not null;
            var isSelected = !string.IsNullOrEmpty(selectedTemplateId) && selectedTemplateId == item.WatermarkId;
            row.Children.Add(TemplateCard(item.Name ?? "未命名模板", item.Src,
                () => DownloadMarketTemplateAsync(item, use), marketPreviews, selected: isSelected, showDownloadBadge: !downloaded));
        }
        if (marketHasMore)
        {
            var moreLabel = marketTemplates.Count == 0 ? "加载模板" : "加载更多";
            var moreCard = MobileGalleryUi.StudioToolCard(moreLabel, moreLabel,
                MobileVisuals.Icon("cloud-arrow-down", 22, CurrentInk), false,
                () => _ = Run(() => LoadMarketTemplatesAsync(category), exclusive: true), width: 84, height: 96);
            row.Children.Add(moreCard);
        }
        if (row.Children.Count == 0)
            return new TextBlock { Text = "暂无市场模板", Foreground = MobileVisuals.Muted, FontSize = 12.5, Margin = new(6, 12) };
        return Horizontal(row);
    }

    private async Task LoadMarketTemplatesAsync(WMTemplateMarketCategory category)
    {
        if (!marketHasMore) return;
        var page = await Services.Marketplace.SearchAsync(new(category, "", marketStart), Token);
        if (!page.IsSuccess) throw new IOException(page.Message ?? "无法读取模板市场。");
        foreach (var item in page.Items)
        {
            if (!marketTemplates.Any(existing => existing.WatermarkId == item.WatermarkId))
                marketTemplates.Add(item);
        }
        marketHasMore = page.HasMore && page.NextStart > marketStart;
        marketStart = page.NextStart;
        if (ShowingTemplateMarket && ActiveTab == 0) RefreshPanel();
    }

    protected Task DownloadMarketTemplateAsync(WMZipedTemplate item, Func<WMTemplateList, Task> use) => Run(async () =>
    {
        var local = Services.Templates.Library.FindPackage(item.WatermarkId, null);
        if (local is null)
        {
            var result = await Services.Marketplace.DownloadAsync(item, Token);
            if (!result.IsSuccess) throw new IOException(result.Message ?? "无法下载模板。");
            await Services.Templates.Library.RefreshChangedAsync(Token);
            local = Services.Templates.Library.FindPackage(item.WatermarkId, null);
        }
        if (local?.Canvas is null) throw new IOException("已下载的模板无法读取。");
        await use(local);
    }, exclusive: true);

    protected Control LocalTemplates(WMTemplateKind kind, Func<WMTemplateList, Task> use, int? photoCount = null,
        string? selectedTemplateId = null, IEnumerable<Control>? leadingCards = null, IEnumerable<Control>? trailingCards = null)
    {
        var items = Services.Templates.Library.Templates.Where(item => (item.Canvas?.PosterManifest.Kind ?? WMTemplateKind.Watermark) == kind).ToArray();
        if (kind == WMTemplateKind.Collage && photoCount is { } count)
            items = items.OrderBy(item => WMCollageTemplate.Frames(item.Canvas).Count != count).ToArray();
        var row = Row(8);
        if (leadingCards is not null)
            foreach (var card in leadingCards) row.Children.Add(card);
        foreach (var item in items)
        {
            Services.Templates.Library.RequestPreview(item.Path);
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
                picture.Source = CachedThumbnail(src, () => Services.Templates.Surfaces.OpenRead(src) ?? Services.OpenAssetPreview(src), 220);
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
        Services.Haptic?.Perform();
    }

    public void Redo()
    {
        if (!Ready || busy || !DesignMode || !CloseInputs() || Editor?.Redo() != true) return;
        Services.Haptic?.Perform();
    }

    public async Task ExportAsync()
    {
        var leave = false;
        await Run(async () =>
        {
            if (!CloseInputs() || !CanExport) return;
            if (await PrepareExportAsync() is { } adapter)
                await MobileExportSheet.ShowAsync(Gallery.Dialogs, adapter, Services.Share, Services.Back, Services.Haptic, Gallery.ShowToast,
                    cancelOnBackConfirmed: mediaStudio ? () => leave = true : null, longOperation: Services.LongOperation);
        }, exclusive: true);
        if (leave && !disposing) await Gallery.PopPageAsync();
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

    protected Task Run(Func<Task> action, bool exclusive = false)
    {
        if (!Ready || busy) return Task.CompletedTask;
        return work.Run(async () =>
        {
            if (exclusive) { busy = true; RefreshCommands(); }
            try { await action(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!disposing) Gallery.ShowToast(ex.Message, true); }
            finally { if (exclusive) { busy = false; if (!disposing) RefreshCommands(); } }
        });
    }

    protected Task Track(Func<Task> action) => work.Run(action);
    protected Task WaitForWorkAsync() => work.DrainAsync();

    protected void RefreshCommands()
    {
        undo.IsEnabled = Ready && !busy && CanMoveHistory(false);
        redo.IsEnabled = Ready && !busy && CanMoveHistory(true);
        export.IsEnabled = Ready && !busy && CanExport;
        inspectorPanel.IsEnabled = Ready && !busy;
        Canvas.IsEnabled = Ready && !busy;
        canvasActions.IsEnabled = !busy;
    }

    private void Fit()
    {
        Canvas.Fit();
        Services.Haptic?.Perform();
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
        if (Gallery.Dialogs.Count > 0)
        {
            Gallery.Dialogs.TryHandleBack();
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
        if ((!mediaStudio && busy) || !await ConfirmLeaveAsync()) return false;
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
        lifetime.Cancel();
        if (Editor is not null) Editor.Changed -= OnEditorChanged;
        ReleaseFeatureControls();
        nudge?.Dispose();
        inspector?.Dispose();
        layers?.Dispose();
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
            finally { if (Session is not null) await Session.DisposeAsync(); }
        }
        finally
        {
            marketPreviews?.Dispose();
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
