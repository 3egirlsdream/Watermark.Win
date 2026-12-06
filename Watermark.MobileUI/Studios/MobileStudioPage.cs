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

public abstract class MobileStudioPage : UserControl, IMobileSafeAreaAware, IMobileAsyncPage, IMobileNavigationGuard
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
    private readonly DesignerLayerTree layers = new(true);
    private readonly TemplateInspector inspector;
    private readonly MobileNudgePad nudge;
    private readonly List<Button> tabButtons = [];
    private readonly List<WMZipedTemplate> marketTemplates = [];
    private NativeMarketImageCache? marketPreviews;
    private int marketStart;
    private bool marketHasMore = true;
    private Func<Control>[] sections = [];
    private Thickness safeArea;
    private bool darkStage = true;
    private bool wide, collapsed, nudging, disposing, ready, busy;
    private int tab, lastAnimatedTab = -1;
    private bool lastAnimatedNudging;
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

        var heading = new Grid { ColumnDefinitions = new("44,*,Auto"), Height = 52, Margin = new(4, 0, 10, 0) };
        heading.Children.Add(IconButton("返回", "caret-left", () => Gallery.PopPageAsync()));
        Heading.Margin = new Thickness(4, 0, 8, 0);
        Grid.SetColumn(Heading, 1);
        heading.Children.Add(Heading);
        var commands = Row(2);
        undo = IconButton("撤销", "arrow-counter-clockwise", () => MoveHistoryAsync(false));
        redo = IconButton("重做", "arrow-clockwise", () => MoveHistoryAsync(true));
        if (showHistory) commands.Children.AddRange([undo, redo]);
        if (extraToolbar is not null)
            foreach (var command in extraToolbar) commands.Children.Add(command);
        export = MobileMotion.CapsuleButton(ActionButton("导出", ExportAsync, exportName, primary: true));
        export.Background = Brushes.Transparent;
        export.Padding = new(0);
        export.Height = export.MinHeight = 44;
        export.MinWidth = 66;
        export.Content = new Border
        {
            Height = 34, CornerRadius = new(17), Background = MobileVisuals.Primary,
            BoxShadow = MobileGalleryUi.ApplePrimaryShadow,
            Padding = new Thickness(15, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = MobileVisuals.Text("导出", 13.5, Brushes.White, FontWeight.SemiBold)
        };
        commands.Children.Add(export);
        Grid.SetColumn(commands, 2);
        heading.Children.Add(commands);
        header.Child = heading;
        header.BorderThickness = new(0, 0, 0, 0.8);
        root.Children.Add(header);

        Canvas.IsVisible = !mediaStudio;
        Stage.Children.Add(Canvas);
        zoom = MobileVisuals.Text("100%", 12, Brushes.White, FontWeight.SemiBold);
        zoom.FontFamily = StudioTheme.MonoFont;
        var zoomPill = new Border
        {
            Height = 32, CornerRadius = new(16), Background = MobileGalleryUi.PhotoGlass,
            BorderBrush = MobileGalleryUi.PhotoGlassRim, BorderThickness = new(0.6),
            Padding = new(12, 0), VerticalAlignment = VerticalAlignment.Center, Child = zoom
        };
        fit = MobileMotion.CapsuleButton(MobileVisuals.Button("画布归位", zoomPill));
        fit.HorizontalAlignment = HorizontalAlignment.Left;
        fit.VerticalAlignment = VerticalAlignment.Top;
        fit.Padding = new(0);
        fit.Margin = new(12);
        fit.MinHeight = fit.MinWidth = 44;
        fit.Click += (_, _) => Fit();
        Canvas.ZoomChanged += value => zoom.Text = $"{value:P0}";
        Canvas.Snapped += () => Services.Haptic?.Perform();
        design.Failed += error => Gallery.ShowToast(error, true);
        fit.IsVisible = !mediaStudio;
        Stage.Children.Add(fit);
        stageAppearance = MobileMotion.SurfaceButton(IconButton("切换舞台明暗", "moon", () =>
        {
            darkStage = !darkStage;
            PresentTheme();
            return Task.CompletedTask;
        }));
        stageAppearance.HorizontalAlignment = HorizontalAlignment.Right;
        stageAppearance.VerticalAlignment = VerticalAlignment.Bottom;
        stageAppearance.Margin = new(12);
        stageAppearance.Width = stageAppearance.Height = 40;
        stageAppearance.Background = MobileGalleryUi.PhotoGlass;
        stageAppearance.BorderBrush = MobileGalleryUi.PhotoGlassRim;
        stageAppearance.BorderThickness = new(0.6);
        stageAppearance.CornerRadius = new(20);
        stageAppearance.IsVisible = !mediaStudio;
        Stage.Children.Add(stageAppearance);
        canvasActions.BoxShadow = MobileGalleryUi.AppleDialogShadow;
        canvasActions.BorderThickness = new(0.8);
        canvasActions.Padding = new(6, 0);
        Stage.Children.Add(canvasActions);
        Stage.Children.Add(message);
        Stage.Children.Add(loading);
        workspace.Children.Add(Stage);

        collapse = MobileMotion.ChromeButton(IconButton("收起检查器", "caret-down", () =>
        {
            CloseInputs();
            collapsed = !collapsed;
            nudging = false;
            RefreshPanel();
            return Task.CompletedTask;
        }));
        collapse.Width = 52;
        collapse.Height = collapse.MinHeight = 52;
        collapse.CornerRadius = new(14);
        collapse.Margin = new(0, 4, 6, 4);
        var tabScroll = Horizontal(tabs);
        tabs.Spacing = 4;
        tabs.Margin = new Thickness(8, 2, 4, 2);
        var rail = new Grid { ColumnDefinitions = new("*,Auto"), Height = 60 };
        rail.Children.Add(tabScroll);
        Grid.SetColumn(collapse, 1);
        rail.Children.Add(collapse);
        tools.Child = rail;
        tools.BorderThickness = new(0, 1, 0, 0);
        inspectorPanel.ClipToBounds = true;
        inspectorPanel.Child = panel;
        Grid.SetRow(inspectorPanel, 1);
        workspace.Children.Add(inspectorPanel);
        Grid.SetRow(workspace, 1);
        root.Children.Add(workspace);
        Grid.SetRow(inset, 3);
        root.Children.Add(inset);
        Content = root;

        inspector = new()
        {
            MobileStyle = true,
            NumericFactory = request => MobileDesignerFields.Create(request, Services.Haptic, Services.Back),
            GetFrame = () => Canvas.CurrentFrame,
            ReportError = error => Gallery.ShowToast(error, true),
            DeleteRequested = id => Run(() => layers.DeleteAsync(id)),
            DuplicateRequested = layers.Duplicate,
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
    protected DesignerLayerTree Layers => layers;
    protected TemplateInspector Inspector => inspector;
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

    protected void Start(string cacheDir, string featureTag, MobileStudioLaunchContext context, bool watermarkOnly,
        CancellationToken launchCancellation, WMWorkspaceMode mode = WMWorkspaceMode.Template)
    {
        SetLoading("正在准备照片…");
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
            layers.Present(editor);
            inspector.Display(editor);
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
        tabs.Spacing = choices.Length <= 3 ? 6 : choices.Length <= 5 ? 2 : 4;
        var minTabWidth = choices.Length <= 3 ? 84 : choices.Length <= 5 ? 54 : 60;
        var tabPadding = choices.Length <= 3 ? new Thickness(10, 4) : choices.Length <= 5 ? new Thickness(6, 4) : new Thickness(8, 4);
        for (var i = 0; i < choices.Length; i++)
        {
            var index = i;
            var (label, icon, _) = choices[i];
            var content = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(MobileVisuals.Icon(icon, 20));
            content.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeight.Medium, TextAlignment = TextAlignment.Center });
            var button = MobileMotion.SurfaceButton(MobileVisuals.Button(label, content));
            button.MinWidth = minTabWidth;
            button.Height = button.MinHeight = 50;
            button.Padding = tabPadding;
            button.CornerRadius = new(14);
            button.Click += (_, _) => SelectTab(index);
            tabs.Children.Add(button);
            tabButtons.Add(button);
        }
        RefreshPanel();
    }

    protected void SelectTab(int index)
    {
        CloseInputs();
        tab = index;
        nudging = collapsed = false;
        RefreshPanel();
    }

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
        inset.Height = safeArea.Bottom;
        workspace.ColumnDefinitions[1].Width = new(wide ? 320 : 0);
        Grid.SetColumn(inspectorPanel, wide ? 1 : 0);
        Grid.SetRow(inspectorPanel, wide ? 0 : 1);
        inspectorPanel.BorderThickness = wide ? new(0.8, 0, 0, 0) : new(0, 0.8, 0, 0);
        inspectorPanel.CornerRadius = wide ? new(0) : new(22, 22, 0, 0);
        inspectorPanel.BoxShadow = wide ? default : BoxShadows.Parse("0 -6 22 -6 #20000000");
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
        panelBody.Height = wide ? double.NaN : collapsed && (DesignMode || mediaStudio) ? 0
            : mediaStudio ? Math.Clamp(Bounds.Height * .45 - 106 - (appliedFilmstrip?.Height ?? 0) - safeArea.Top - safeArea.Bottom, 0, 240)
            : Math.Min(220, Math.Max(0, Bounds.Height * .42));
    }

    protected void RefreshPanel()
    {
        if (disposing) return;
        foreach (var (button, index) in tabButtons.Select((button, index) => (button, index)))
        {
            var isSelected = index == tab && !nudging;
            button.Background = isSelected ? MobileVisuals.PrimarySoft : Brushes.Transparent;
            if (button.Content is StackPanel content)
            {
                var ink = isSelected ? MobileVisuals.Primary : MobileVisuals.Muted;
                global::Avalonia.Controls.Documents.TextElement.SetForeground(content.Children[0], ink);
                ((TextBlock)content.Children[1]).Foreground = ink;
                ((TextBlock)content.Children[1]).FontWeight = isSelected ? FontWeight.SemiBold : FontWeight.Medium;
            }
        }
        collapse.Content = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Spacing = 2, Children =
            {
                MobileVisuals.Icon(collapsed ? "caret-up" : "caret-down", 16, CurrentInk),
                MobileVisuals.Text(collapsed ? "展开" : "收起", 10, CurrentInk)
            }
        };
        global::Avalonia.Automation.AutomationProperties.SetName(collapse, collapsed ? "展开检查器" : "收起检查器");
        panelBody.Content = !Ready ? null : !DesignMode && !mediaStudio ? AlternatePanel()
            : collapsed && !wide ? null : nudging ? Vertical(nudge)
            : tab < sections.Length ? sections[tab]() : null;
        if (panelBody.Content is Control nextContent && (lastAnimatedTab != tab || lastAnimatedNudging != nudging))
        {
            lastAnimatedTab = tab;
            lastAnimatedNudging = nudging;
            MobileMotion.AnimateEnter(nextContent, offsetY: 10, startOpacity: 0.35, duration: MobileMotion.Fast);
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
        if (!Ready || !DesignMode)
        {
            canvasActions.IsVisible = false;
            stageAppearance.Margin = new(8);
            return;
        }
        // Keep controls mounted while a continuous edit changes the geometry.
        var key = Selected is { } selected ? (selected.ID, selected.IsLocked, ActionState(selected)) : default;
        if (key == actionsKey && canvasActions.IsVisible) return;
        actionsKey = key;
        var wasVisible = canvasActions.IsVisible;
        canvasActions.Child = SelectionActions();
        canvasActions.IsVisible = canvasActions.Child is not null;
        if (canvasActions.IsVisible && !wasVisible)
            MobileMotion.AnimateZoomEnter(canvasActions, startScale: 0.92, startOpacity: 0, duration: MobileMotion.Fast);
        stageAppearance.Margin = new(8, 8, 8, canvasActions.IsVisible ? 58 : 8);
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
        row.Children.Add(Compact("复制", "copy", () => { layers.Duplicate(selected.ID); return Task.CompletedTask; }));
        row.Children.Add(Compact("锁定", "lock-simple", () =>
        {
            var editor = Editor!;
            if (WMControlTree.Find(editor.Draft, selected.ID) is { IsLocked: false } current)
                editor.Mutate("锁定图层", () => current.IsLocked = true, WMTemplateChangeKind.Paint, [current.ID]);
            return Task.CompletedTask;
        }));
        row.Children.Add(Compact("删除", "trash", () => Run(() => layers.DeleteAsync(selected.ID))));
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
        var entries = new (Type Type, string Label, string Icon, IBrush Fill)[]
        {
            (typeof(WMText), "文字", "text-t", MobileVisuals.Green),
            (typeof(WMLogo), "Logo/图片", "image", MobileVisuals.Orange),
            (typeof(WMContainer), "容器/形状", "square", MobileVisuals.Primary),
            (typeof(WMLine), "分割线", "minus", MobileVisuals.Purple)
        };
        return CardGrid(entries.Where(item => shapes || item.Type != typeof(WMContainer)).Select(item =>
        {
            var badge = MobileGalleryUi.AppleIconTile(item.Icon, item.Fill, size: 32, iconSize: 17, radius: 8.5);
            var row = Row(10, badge, MobileVisuals.Text(item.Label, 14, CurrentInk, FontWeight.SemiBold));
            row.VerticalAlignment = VerticalAlignment.Center;
            var btn = MobileMotion.SurfaceButton(MobileVisuals.Button(item.Label, row));
            btn.MinHeight = 56;
            btn.Padding = new(14, 10);
            btn.CornerRadius = new(14);
            btn.HorizontalContentAlignment = HorizontalAlignment.Left;
            btn.BorderThickness = new(0);
            btn.Bind(TemplatedControl.BackgroundProperty, new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("SurfaceMutedBrush"));
            btn.Click += async (_, _) => await AddAsync(item.Type, null);
            return btn;
        }));
    }

    protected Control ElementInspector()
    {
        if (Selected is null)
            return new Border
            {
                Background = MobileVisuals.PrimarySoft, CornerRadius = new(14), Padding = new(14, 12),
                Child = Row(10, MobileVisuals.Icon("hand-tap", 18, MobileVisuals.Primary),
                    new TextBlock { Text = "轻点画布上的文字、Logo、容器或线条即可编辑", TextWrapping = TextWrapping.Wrap,
                        Foreground = MobileVisuals.Primary, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center })
            };

        var styleSection = Selected switch
        {
            WMText => WMTemplateMobileInspectorSection.TextFormat,
            WMLogo => WMTemplateMobileInspectorSection.Logo,
            WMLine => WMTemplateMobileInspectorSection.Line,
            _ => WMTemplateMobileInspectorSection.Container
        };
        var row = Row(6);
        row.Children.Add(SectionChip("样式", inspector.SectionFilter == styleSection, () => { inspector.SectionFilter = styleSection; RefreshPanel(); }));
        row.Children.Add(SectionChip("布局", inspector.SectionFilter == WMTemplateMobileInspectorSection.Position, () => { inspector.SectionFilter = WMTemplateMobileInspectorSection.Position; RefreshPanel(); }));
        if (Selected is WMText)
            row.Children.Add(SectionChip("排版", inspector.SectionFilter == WMTemplateMobileInspectorSection.TextTypography, () => { inspector.SectionFilter = WMTemplateMobileInspectorSection.TextTypography; RefreshPanel(); }));
        row.Children.Add(SectionChip("全部", inspector.SectionFilter is null, () => { inspector.SectionFilter = null; RefreshPanel(); }));
        return Column(Horizontal(row), inspector);

        Button SectionChip(string label, bool active, Action click)
        {
            var btn = ActionButton(label, () => { click(); return Task.CompletedTask; }, primary: active, height: 36);
            btn.CornerRadius = new(18);
            if (!active)
                btn.Bind(TemplatedControl.BackgroundProperty, new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("SurfaceMutedBrush"));
            return btn;
        }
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

    protected Control MarketTemplates(WMTemplateMarketCategory category, Func<WMTemplateList, Task> use)
    {
        marketPreviews ??= new(null, decodeWidth: 180);
        var cards = CardGrid(marketTemplates.Select(item => TemplateCard(item.Name ?? "未命名模板", item.Src,
            () => DownloadMarketTemplateAsync(item, use), marketPreviews)));
        var more = ActionButton(marketTemplates.Count == 0 ? "加载模板" : "加载更多",
            () => Run(() => LoadMarketTemplatesAsync(category), exclusive: true));
        more.IsVisible = marketHasMore;
        return Column(cards, more, new TextBlock { Text = "暂无市场模板", Foreground = CurrentInk,
            IsVisible = !marketHasMore && marketTemplates.Count == 0, Margin = new(4) });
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

    protected Control LocalTemplates(WMTemplateKind kind, Func<WMTemplateList, Task> use, int? photoCount = null)
    {
        var items = Services.Templates.Library.Templates.Where(item => (item.Canvas?.PosterManifest.Kind ?? WMTemplateKind.Watermark) == kind).ToArray();
        if (kind == WMTemplateKind.Collage && photoCount is { } count)
            items = items.OrderBy(item => WMCollageTemplate.Frames(item.Canvas).Count != count).ToArray();
        return items.Length == 0 ? new TextBlock { Text = "暂无本地模板", Foreground = CurrentInk, Margin = new(4) }
            : CardGrid(items.Select(item =>
            {
                Services.Templates.Library.RequestPreview(item.Path);
                return TemplateCard(item.Canvas?.Name ?? item.ID, item.Src, () => use(item));
            }));
    }

    protected Button TemplateCard(string name, string? src, Func<Task> use, NativeMarketImageCache? market = null)
    {
        var picture = new Image { Height = 66, Stretch = Stretch.UniformToFill };
        if (!string.IsNullOrWhiteSpace(src))
        {
            if (market is null)
                picture.Source = CachedThumbnail(src, () => Services.Templates.Surfaces.OpenRead(src) ?? Services.OpenAssetPreview(src), 180);
            else
            {
                picture.AttachedToVisualTree += (_, _) => _ = Track(async () =>
                {
                    try
                    {
                        var bitmap = await market.GetAsync(src, Token);
                        if (!disposing && TopLevel.GetTopLevel(picture) is not null) picture.Source = bitmap;
                    }
                    catch (OperationCanceledException) { }
                    catch (HttpRequestException) { }
                    catch (InvalidOperationException) { }
                    catch (ArgumentException) { }
                    catch (FormatException) { }
                });
                picture.DetachedFromVisualTree += (_, _) => picture.Source = null;
            }
        }
        var card = Column(new Border { Child = picture, Background = StudioTheme.AccentSoft, ClipToBounds = true, CornerRadius = new(10) },
            new TextBlock { Text = name, FontSize = 12, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = CurrentInk });
        var button = MobileMotion.SurfaceButton(MobileVisuals.Button(name, card));
        button.Padding = new(8, 8, 8, 10);
        button.CornerRadius = new(14);
        button.BorderThickness = new(0);
        button.Bind(TemplatedControl.BackgroundProperty, new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("SurfaceMutedBrush"));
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
        nudge.Finish();
        layers.CommitPendingRename();
        var valid = inspector.CommitPendingInputs();
        inspector.CloseEditors();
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

    protected IBrush CurrentInk => ActualThemeVariant == ThemeVariant.Dark ? Brushes.White : StudioTheme.InkPrimary;
    private void PresentTheme()
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var surface = MobileVisuals.Brush(dark ? "#1C1C1E" : "#FFFFFF");
        var divider = MobileVisuals.Brush(dark ? "#47545458" : "#1F3C3C43");
        header.Background = inspectorPanel.Background = inset.Background = canvasActions.Background = surface;
        header.BorderBrush = inspectorPanel.BorderBrush = tools.BorderBrush = canvasActions.BorderBrush = divider;
        foreach (var icon in header.GetVisualDescendants().OfType<PhosphorIcon>())
            global::Avalonia.Controls.Documents.TextElement.SetForeground(icon, CurrentInk);
        Canvas.StageBackground = Stage.Background = workspace.Background = MobileVisuals.Brush(mediaStudio ? "#0A0A0D" : darkStage ? "#0A0A0D" : "#F2F2F7");
        stageAppearance.Content = MobileVisuals.Icon(darkStage ? "sun" : "moon", 18, Brushes.White);
    }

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
            nudge.Finish();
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
        nudge.Dispose();
        inspector.Dispose();
        layers.Dispose();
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
        var ink = primary ? Brushes.White : CurrentInk;
        var text = MobileVisuals.Text(label, 13, ink, FontWeight.SemiBold);
        var button = MobileMotion.SurfaceButton(MobileVisuals.Button(automation ?? label, icon is null ? text : Row(6, MobileVisuals.Icon(icon, 17, ink), text)));
        button.Padding = new(14, 0);
        button.MinHeight = Math.Max(44, height);
        button.MinWidth = 44;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.CornerRadius = new(12);
        button.Background = primary ? MobileVisuals.Primary : Brushes.Transparent;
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
    protected static ScrollViewer Horizontal(Control content) => new() { Content = content,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    protected static ScrollViewer Vertical(Control content) => new() { Content = content,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
    protected static ScrollViewer PanelContent(params Control[] children)
    {
        var body = Column(children);
        body.Margin = new(10, 6);
        return Vertical(body);
    }

    private static Control CardGrid(IEnumerable<Button> buttons)
    {
        var grid = new UniformGrid { Columns = 2, ColumnSpacing = 6, RowSpacing = 5 };
        foreach (var button in buttons) grid.Children.Add(button);
        return grid;
    }
}
