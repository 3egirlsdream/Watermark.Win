using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>Two-column workbench cards and the full library share the same indexed templates.</summary>
public sealed partial class TemplateLibraryControls : UserControl
{
    private const int MinimumRealizedCards = 12;
    private readonly bool sidebar;
    private readonly bool showSidebarActions;
    private readonly TextBox search = new() { Watermark = "搜索模板", MinWidth = 100 };
    private readonly Grid cards;
    private readonly TextBlock empty = new() { Text = "还没有本地模板", Foreground = Brush("#8792A2"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(12, 30) };
    private readonly TextBlock count = new NativeCssTextBlock { Foreground = Brush("#7B8492"), FontSize = 11 };
    private readonly Button undo;
    private Grid? pageHeading;
    private Grid? pageActions;
    private Border? pageSearch;
    private double desktopViewportWidth;
    private readonly StackPanel emptyState = new() { Spacing = 8, MinHeight = 360, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top };
    private IReadOnlyList<WMTemplateList> templates = [];
    private WMTemplateList[] filteredTemplates = [];
    private Func<string, Bitmap?> image = _ => null;
    private Func<string, NativePreviewBitmapCache.Lease?>? acquireThumbnail;
    private Action<string>? requestPreview;
    private Rect? cardViewport;
    private double cardRowHeight;
    private bool presentationActive = true;
    private bool mutationBusy;
    private readonly List<Button> headingMutations = [];
    private readonly Dictionary<(string Id, string Path), PageCard> pageCards = [];
    public WMTemplateKind Category { get; private set; } = WMTemplateKind.Watermark;
    public event Action<WMTemplateList>? PickCollagePhotosRequested;
    public event Action? CreateRequested;
    public event Action? RefreshRequested;
    public event Action? OpenLibraryRequested;
    public event Action? OpenMarketRequested;
    public event Action? UndoDeleteRequested;
    public event Action<WMTemplateList>? ApplyRequested;
    public event Action<WMTemplateList>? EditRequested;
    public event Action<WMTemplateList>? DeleteRequested;
    public event Action<WMTemplateList>? UploadRequested;

    public TemplateLibraryControls(bool sidebar = false, bool showSidebarActions = true)
    {
        this.sidebar = sidebar;
        this.showSidebarActions = showSidebarActions;
        cards = new Grid { ColumnSpacing = sidebar ? 9 : 14, RowSpacing = sidebar ? 9 : 14 };
        cards.EffectiveViewportChanged += (_, e) =>
        {
            cardViewport = e.EffectiveViewport;
            RealizeCards();
        };
        AttachedToVisualTree += (_, _) => RealizeCards();
        DetachedFromVisualTree += (_, _) => ReleaseThumbnails();
        undo = sidebar ? Command("arrow-counter-clockwise", "撤销删除", () => UndoDeleteRequested?.Invoke()) : PageCommand("arrow-counter-clockwise", "撤销删除", () => UndoDeleteRequested?.Invoke(), true); undo.IsVisible = false;
        AddHeadingMutation(undo);
        AutomationProperties.SetName(search, sidebar ? "搜索侧栏模板" : "搜索我的模板");
        if (sidebar) { CreateSidebar(); return; }
        UseLayoutRounding = false;
        FontFamily = new FontFamily("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = Brush("#F7F8FA") };
        root.Children.Add(CreatePageHeading());
        var body = new StackPanel();
        empty.Margin = new Thickness(0); empty.FontSize = 14; empty.LineHeight = 21; empty.FontWeight = FontWeight.Bold; empty.Foreground = Brush("#526174");
        var emptyCopy = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        emptyCopy.Children.Add(Icon("images-square", 42, "#8792A2"));
        emptyCopy.Children.Add(empty);
        emptyCopy.Children.Add(new NativeCssTextBlock { Text = "创建模板后，可在工作台中直接应用到照片。", FontSize = 11, LineHeight = 16.5, Foreground = Brush("#8792A2"), HorizontalAlignment = HorizontalAlignment.Center });
        // A grid centers the empty-state copy within the original 360px content area.
        var emptyGrid = new Grid { MinHeight = 360 }; emptyGrid.Children.Add(emptyCopy); emptyState.Children.Add(emptyGrid); body.Children.Add(emptyState);
        body.Children.Add(cards);
        var scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Margin = new Thickness(24, 20, 24, 28) };
        Grid.SetRow(scroll, 1); root.Children.Add(scroll); Content = root;
        search.TextChanged += (_, _) => Rebuild(); SizeChanged += (_, _) => ResizeCards(); cards.SizeChanged += (_, _) => ResizeCards();
    }

    private Border CreatePageHeading()
    {
        search.Width = double.NaN; search.MinWidth = 0; search.MinHeight = 0; search.Height = 32; search.FontSize = 12; search.LineHeight = 18;
        search.Classes.Add("template-library-search"); search.FocusAdorner = null;
        search.Padding = new Thickness(0); search.BorderThickness = new Thickness(0); search.Background = Brushes.Transparent;
        search.Foreground = StudioTheme.InkPrimary; search.VerticalContentAlignment = VerticalAlignment.Center;
        var searchContent = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 7 };
        searchContent.Children.Add(Icon("magnifying-glass", 15, "#64748B"));
        Grid.SetColumn(search, 1); searchContent.Children.Add(search);
        pageSearch = new Border { Child = searchContent, MinWidth = 220, MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 0), Background = StudioTheme.PanelSurface, BorderBrush = StudioTheme.BorderStrong, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };
        var createWatermark = CreateButton("新建水印模板");
        var createCollage = CreateButton("新建拼图模板");
        createCollage.IsVisible = false;
        Button watermark = null!, collage = null!;
        watermark = SegmentCommand("image", "水印模板", () => SelectCategory(WMTemplateKind.Watermark));
        collage = SegmentCommand("grid-four", "拼图模板", () => SelectCategory(WMTemplateKind.Collage));
        var segmentTrack = new Border
        {
            Background = Brush("#E7ECF2"),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(3),
            Height = 34,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Children = { watermark, collage }
            }
        };
        var leftBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Children = { segmentTrack, pageSearch } };
        void StyleSegment(Button button, bool active)
        {
            button.Background = active ? Brushes.White : Brushes.Transparent;
            button.Foreground = active ? StudioTheme.InkPrimary : Brush("#5E6B7E");
            button.FontWeight = active ? FontWeight.SemiBold : FontWeight.Medium;
            button.BorderThickness = new Thickness(0);
            button.Classes.Set("active", active);
        }
        void SelectCategory(WMTemplateKind kind)
        {
            Category = kind;
            createWatermark.IsVisible = kind == WMTemplateKind.Watermark;
            createCollage.IsVisible = kind == WMTemplateKind.Collage;
            StyleSegment(watermark, kind == WMTemplateKind.Watermark);
            StyleSegment(collage, kind == WMTemplateKind.Collage);
            Rebuild();
        }
        StyleSegment(watermark, true);
        StyleSegment(collage, false);
        pageActions = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto"), ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var refresh = PageCommand("arrows-clockwise", "刷新", () => RefreshRequested?.Invoke(), true);
        AddHeadingMutation(refresh);
        pageActions.Children.Add(refresh);
        pageActions.Children.Add(createWatermark);
        pageActions.Children.Add(createCollage);

        Button CreateButton(string title)
        {
            var button = PageCommand("plus", title, () => CreateRequested?.Invoke(), true);
            button.Background = StudioTheme.Accent;
            button.BorderBrush = StudioTheme.Accent;
            button.Foreground = Brushes.White;
            Grid.SetColumn(button, 1);
            return button;
        }
        Grid.SetColumn(undo, 2); pageActions.Children.Add(undo);
        pageHeading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto"), ColumnSpacing = 16 };
        pageHeading.Children.Add(leftBar); Grid.SetColumn(pageActions, 1); pageHeading.Children.Add(pageActions);
        return new Border { Child = pageHeading, Background = StudioTheme.ChromeSurface, BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(24, 10) };
    }

    public void Present(IReadOnlyList<WMTemplateList> items, string? selected, Func<string, Bitmap?> imageProvider, bool canUndoDelete = false,
        string? selectedConfigPath = null, Func<string, NativePreviewBitmapCache.Lease?>? thumbnailProvider = null,
        Action<string>? previewRequested = null)
    {
        templates = sidebar ? items.Where(item => item.Canvas.PosterManifest.Kind != WMTemplateKind.Collage).ToArray() : items;
        image = imageProvider;
        acquireThumbnail = thumbnailProvider;
        requestPreview = previewRequested;
        undo.IsVisible = canUndoDelete;
        if (sidebar) { selectedSidebarKey = SidebarKeyForSelection(selected, selectedConfigPath); RefreshSidebar(); return; }
        Rebuild();
    }

    public void SetMutationBusy(bool busy)
    {
        mutationBusy = busy;
        foreach (var button in headingMutations) button.IsEnabled = !busy;
        foreach (var card in pageCards.Values)
            card.Upload.IsEnabled = card.Delete.IsEnabled = !busy;
    }

    public void SetDesktopViewportWidth(double width)
    {
        if (sidebar || desktopViewportWidth == width) return;
        desktopViewportWidth = width;
        ResizeCards();
    }

    private void AddHeadingMutation(Button button)
    {
        headingMutations.Add(button);
    }

    private void Rebuild()
    {
        var keyword = search.Text?.Trim();
        filteredTemplates = templates.Where(item => (item.Canvas.PosterManifest.Kind ?? WMTemplateKind.Watermark) == Category)
            .Where(item => string.IsNullOrEmpty(keyword) || (item.Canvas.Name ?? "").Contains(keyword, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        empty.IsVisible = emptyState.IsVisible = filteredTemplates.Length == 0;
        empty.Text = string.IsNullOrEmpty(keyword) ? "还没有本地模板" : "没有匹配的模板";
        ResizeCards();
    }

    public void SetPresentationActive(bool active)
    {
        if (presentationActive == active) return;
        presentationActive = active;
        if (active) RealizeCards();
        else ClearCards();
    }

    private void ReleaseThumbnails()
    {
        cardViewport = null;
        foreach (var card in pageCards.Values) card.Thumbnail.Clear();
        foreach (var card in sidebarCards.Values) card.Thumbnail.Clear();
    }

    public void ClearCards()
    {
        ReleaseThumbnails();
        pageCards.Clear();
        sidebarCards.Clear();
        cards.Children.Clear();
    }

    private void UpdateCardRows(int columns, double height)
    {
        var rows = (filteredTemplates.Length + columns - 1) / columns;
        if (cards.RowDefinitions.Count != rows || Math.Abs(cardRowHeight - height) > 0.01)
        {
            var definitions = new RowDefinitions();
            for (var row = 0; row < rows; row++) definitions.Add(new RowDefinition(height, GridUnitType.Pixel));
            cards.RowDefinitions = definitions;
            cardRowHeight = height;
        }
        RealizeCards();
    }

    private void RealizeCards()
    {
        var columns = cards.ColumnDefinitions.Count;
        if (!presentationActive || !IsEffectivelyVisible || !this.IsAttachedToVisualTree() || columns == 0) return;

        var rowStride = cardRowHeight + cards.RowSpacing;
        var first = 0;
        var end = Math.Min(columns * 2, filteredTemplates.Length);
        if (cardViewport is { } viewport && double.IsFinite(viewport.Top) && double.IsFinite(viewport.Bottom) && rowStride > 0)
        {
            // Keep one extra row available for keyboard focus and wheel scrolling.
            first = Math.Clamp(((int)Math.Floor(viewport.Top / rowStride) - 1) * columns, 0, filteredTemplates.Length);
            end = Math.Clamp(((int)Math.Ceiling(viewport.Bottom / rowStride) + 1) * columns, first, filteredTemplates.Length);
        }
        // Realize a small buffer even in short windows so arrow and tab navigation
        // can move past the current viewport without rebuilding the whole library.
        if (end - first < MinimumRealizedCards)
        {
            end = Math.Min(filteredTemplates.Length, first + MinimumRealizedCards);
            first = Math.Max(0, end - MinimumRealizedCards);
        }
        if (sidebar) RealizeSidebarCards(first, end);
        else RealizePageCards(first, end, columns);
    }

    private void RealizePageCards(int first, int end, int columns)
    {
        var visible = filteredTemplates[first..end].Select(item => (item.ID, item.Path)).ToHashSet();
        foreach (var key in pageCards.Keys.Where(key => !visible.Contains(key)).ToArray())
        {
            var card = pageCards[key];
            card.Thumbnail.Clear();
            cards.Children.Remove(card.Root);
            pageCards.Remove(key);
        }
        for (var i = first; i < end; i++)
        {
            var item = filteredTemplates[i];
            var key = (item.ID, item.Path);
            if (!pageCards.TryGetValue(key, out var card))
            {
                card = CreatePageCard(key);
                pageCards.Add(key, card);
                cards.Children.Insert(i - first, card.Root);
            }
            PositionCard(card.Root, i, first, columns);
            UpdatePageCard(card, item);
        }
    }

    private void PositionCard(Control card, int index, int first, int columns)
    {
        if (!ReferenceEquals(cards.Children[index - first], card))
            cards.Children.Move(cards.Children.IndexOf(card), index - first);
        Grid.SetColumn(card, index % columns);
        Grid.SetRow(card, index / columns);
    }

    private PageCard CreatePageCard((string Id, string Path) key)
    {
        var isCollage = Category == WMTemplateKind.Collage;
        var preview = new Grid { Background = Brush("#EDF0F4"), ClipToBounds = true };
        AutomationProperties.SetAutomationId(preview, "template-library-preview");
        var photo = new Image { Stretch = Stretch.Uniform, IsVisible = false };
        var placeholder = Icon(isCollage ? "grid-four" : "image", 34, "#98A2B3");
        preview.Children.Add(photo);
        preview.Children.Add(placeholder);
        var kind = new NativeCssTextBlock { FontSize = 9, LineHeight = 13.5, Foreground = Brushes.White };
        preview.Children.Add(new Border
        {
            Child = kind,
            Background = Brush(isCollage ? "#A818202C" : "#B81F2937"),
            CornerRadius = new CornerRadius(isCollage ? 5 : 4),
            Padding = new Thickness(6, 3),
            Margin = new Thickness(isCollage ? 8 : 7),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = isCollage ? VerticalAlignment.Top : VerticalAlignment.Bottom
        });
        preview.SizeChanged += (_, change) => preview.Height = change.NewSize.Width * 3 / 4;
        var copy = new StackPanel { Spacing = 3, Margin = new Thickness(11, 10, 11, 8) };
        var name = new NativeCssTextBlock { FontSize = 12, LineHeight = 18, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
        var description = new NativeCssTextBlock { FontSize = 9, LineHeight = 13.5, Foreground = Brush("#8A95A5"), TextTrimming = TextTrimming.CharacterEllipsis };
        copy.Children.Add(name);
        copy.Children.Add(description);
        var layout = new Grid { RowDefinitions = new RowDefinitions(isCollage ? "Auto,Auto,Auto,Auto" : "Auto,Auto,Auto") };
        var card = new Border { Child = layout, Background = Brushes.White, BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), ClipToBounds = true, BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 2, Blur = 7, Color = Color.FromArgb(10, 31, 41, 55) }) };
        void Dispatch(Action<WMTemplateList>? action, bool mutation = false)
        {
            if ((!mutation || !mutationBusy) && card.IsEffectivelyVisible && pageCards.TryGetValue(key, out var current)
                && ReferenceEquals(card, current.Root) && current.Item is { } item)
                action?.Invoke(item);
        }
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,34") };
        var upload = PageCommand("cloud-arrow-up", "上传", () => Dispatch(UploadRequested, mutation: true)); upload.Foreground = Brush("#477088");
        var edit = PageCommand("pencil", "编辑", () => Dispatch(EditRequested));
        edit.Background = isCollage ? Brushes.Transparent : Brush("#EDF4FD");
        edit.Foreground = isCollage ? Brush("#4B5B70") : Brush("#1769D2");
        if (isCollage) Hover(edit, "#F0F4F9", "#1769D2");
        var delete = PageCommand("trash", "", () => Dispatch(DeleteRequested, mutation: true));
        upload.IsEnabled = delete.IsEnabled = !mutationBusy;
        actions.Children.Add(upload); Grid.SetColumn(edit, 1); actions.Children.Add(edit); Grid.SetColumn(delete, 2); actions.Children.Add(delete);
        Hover(upload, "#EEF6F9", "#21617F"); Hover(delete, "#FFF0EE", "#B14435");
        layout.Children.Add(preview); Grid.SetRow(copy, 1); layout.Children.Add(copy);
        if (isCollage)
        {
            var primaryActions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 6, Margin = new Thickness(10, 0, 10, 8) };
            var pickUse = CollageCardCommand("images", "选图使用", primary: true, () => Dispatch(PickCollagePhotosRequested));
            var directEnter = CollageCardCommand("frame-corners", "直接进入", primary: false, () => Dispatch(ApplyRequested));
            primaryActions.Children.Add(pickUse);
            Grid.SetColumn(directEnter, 1);
            primaryActions.Children.Add(directEnter);
            Grid.SetRow(primaryActions, 2);
            layout.Children.Add(primaryActions);
        }
        var actionBorder = new Border { Child = actions, Padding = new Thickness(6), BorderBrush = Brush("#EDF0F3"), BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(actionBorder, isCollage ? 3 : 2); layout.Children.Add(actionBorder);
        card.PointerEntered += (_, _) => { card.BorderBrush = Brush("#AECBF3"); card.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 8, Blur = 22, Color = Color.FromArgb(26, 46, 78, 118) }); card.RenderTransform = new TranslateTransform(0, -1); };
        card.PointerExited += (_, _) => { card.BorderBrush = Brush("#DFE4EA"); card.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 2, Blur = 7, Color = Color.FromArgb(10, 31, 41, 55) }); card.RenderTransform = null; };
        return new PageCard(card, new CardThumbnail(photo, placeholder), kind, name, description, upload, edit, delete);
    }

    private void UpdatePageCard(PageCard card, WMTemplateList item)
    {
        if (!ReferenceEquals(card.Item?.Canvas, item.Canvas))
        {
            card.Name.Text = item.Canvas.Name;
            ToolTip.SetTip(card.Name, item.Canvas.Name);
            var isCollage = item.Canvas.PosterManifest.Kind == WMTemplateKind.Collage;
            var aspect = isCollage ? WMCollageTemplate.AspectLabel(item.Canvas.CanvasSizing) : null;
            card.Kind.Text = isCollage ? $"拼图 · {aspect}" : item.Canvas.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary ? "跟随主图" : "固定画布";
            var slots = WMPosterAssetSlots.OrderedPhotoSlots(item.Canvas).Count;
            card.Description.Text = isCollage
                ? (slots == 0 ? "空白拼图模板" : $"{slots} 个照片框 · {aspect}")
                : (slots == 0 ? "纯文字 / 图形海报" : $"{slots} 个照片素材槽");
            AutomationProperties.SetName(card.Upload, "上传模板 " + item.Canvas.Name);
            AutomationProperties.SetName(card.Edit, "编辑模板 " + item.Canvas.Name);
            AutomationProperties.SetName(card.Delete, "删除模板 " + item.Canvas.Name);
            ToolTip.SetTip(card.Delete, "删除 " + item.Canvas.Name);
        }
        card.Item = item;
        PresentThumbnail(card.Thumbnail, item);
    }

    private void PresentThumbnail(CardThumbnail thumbnail, WMTemplateList item)
    {
        thumbnail.Present(item.Src, image, acquireThumbnail);
        if (string.IsNullOrEmpty(item.Src)) requestPreview?.Invoke(item.Path);
    }

    private void ResizeCards()
    {
        var viewportWidth = desktopViewportWidth > 0 ? desktopViewportWidth : Bounds.Width;
        if (pageHeading is not null && pageActions is not null && pageSearch is not null)
        {
            var compact = viewportWidth <= 980;
            pageHeading.RowSpacing = compact ? 24 : 0;
            Grid.SetRow(pageActions, compact ? 1 : 0); Grid.SetColumn(pageActions, compact ? 0 : 1); Grid.SetColumnSpan(pageActions, compact ? 2 : 1);
            pageSearch.Width = compact ? double.NaN : 230;
            pageActions.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        }
        var columns = viewportWidth <= 980 ? 3 : viewportWidth <= 1240 ? 4 : 5;
        if (cards.ColumnDefinitions.Count != columns) cards.ColumnDefinitions = new ColumnDefinitions(string.Join(',', Enumerable.Repeat("*", columns)));
        var gridWidth = cards.Bounds.Width > 0 ? cards.Bounds.Width : Math.Max(0, viewportWidth - 48);
        var previewWidth = Math.Max(0, (gridWidth - (columns - 1) * cards.ColumnSpacing) / columns - 2);
        // Preview, single-line title and description, optional collage primary action row, and the fixed action row.
        UpdateCardRows(columns, previewWidth * 3 / 4 + (Category == WMTemplateKind.Collage ? 131.5 : 95.5));
    }

    private static Button SegmentCommand(string icon, string label, Action action)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new PhosphorIcon(icon) { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new NativeCssTextBlock { Text = label, LineHeight = 16, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = row,
            Height = 28,
            MinHeight = 0,
            MinWidth = 0,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(12, 0),
            FontSize = 11,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
            Classes = { "template-library-command" }
        };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    private static Button CollageCardCommand(string icon, string label, bool primary, Action action)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(new PhosphorIcon(icon) { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new NativeCssTextBlock { Text = label, LineHeight = 15, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = row,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Height = 28,
            MinHeight = 0,
            MinWidth = 0,
            Padding = new Thickness(6, 0),
            FontSize = 11,
            FontWeight = primary ? FontWeight.SemiBold : FontWeight.Medium,
            Background = primary ? StudioTheme.AccentSoft : StudioTheme.SubtleSurface,
            Foreground = primary ? StudioTheme.Accent : StudioTheme.InkPrimary,
            BorderBrush = primary ? StudioTheme.AccentBorder : StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
            Classes = { "color-action" }
        };
        Hover(button, primary ? "#D8E6FA" : "#ECEEF2", primary ? "#1F56BA" : "#1D1D1F");
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }
    private static Button PageCommand(string icon, string label, Action action, bool heading = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = heading ? 6 : 5, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new PhosphorIcon(icon) { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center });
        if (label.Length > 0)
            row.Children.Add(new NativeCssTextBlock { Text = label, LineHeight = heading ? 16.5 : 15, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 0, Height = heading ? 34 : 28,
            CornerRadius = new CornerRadius(heading ? 7 : 5), Padding = new Thickness(heading ? 12 : 0, 0),
            FontSize = heading ? 11 : 10, FontWeight = heading ? (FontWeight)720 : FontWeight.Normal,
            Background = heading ? Brushes.White : Brushes.Transparent, Foreground = Brush(heading ? "#526174" : "#657286"),
            BorderThickness = new Thickness(heading ? 1 : 0), BorderBrush = Brush("#D8DEE7"),
            Classes = { "template-library-command" }
        };
        if (heading) button.Classes.Add("template-library-heading-command");
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }
    private static PhosphorIcon Icon(string name, double size, string color)
    {
        var icon = new PhosphorIcon(name) { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(icon, Brush(color)); return icon;
    }
    private static void Hover(Button button, string background, string foreground)
    {
        var originalBackground = button.Background; var originalForeground = button.Foreground;
        button.PointerEntered += (_, _) => { button.Background = Brush(background); button.Foreground = Brush(foreground); };
        button.PointerExited += (_, _) => { button.Background = originalBackground; button.Foreground = originalForeground; };
    }
    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
    private static Button Command(string? icon, string label, Action action)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null) row.Children.Add(new PhosphorIcon(icon) { Width = 15, Height = 15 });
        if (label.Length > 0) row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "color-action" }, Background = Brush("#EEF1F5"), BorderThickness = new Thickness(0) };
        AutomationProperties.SetName(button, label); button.Click += (_, _) => action(); return button;
    }

    private sealed class CardThumbnail(Image photo, Control placeholder, Border? singleChildPreview = null)
    {
        private NativePreviewBitmapCache.Lease? pixels;
        private string? url;

        public void Present(string? source, Func<string, Bitmap?> imageProvider,
            Func<string, NativePreviewBitmapCache.Lease?>? thumbnailProvider)
        {
            if (source == url && pixels is not null) return;
            var next = string.IsNullOrEmpty(source) ? null : thumbnailProvider?.Invoke(source);
            var bitmap = next?.Bitmap ?? (string.IsNullOrEmpty(source) ? null : imageProvider(source));
            Replace(next, bitmap);
            url = source;
        }

        public void Clear()
        {
            // Detachment may be traversing the existing children.
            photo.Source = null;
            pixels?.Dispose();
            pixels = null;
            url = null;
        }

        private void Replace(NativePreviewBitmapCache.Lease? next, Bitmap? bitmap)
        {
            var previous = pixels;
            pixels = next;
            photo.Source = bitmap;
            photo.IsVisible = bitmap is not null;
            placeholder.IsVisible = bitmap is null;
            if (singleChildPreview is not null) singleChildPreview.Child = bitmap is null ? placeholder : photo;
            previous?.Dispose();
        }
    }

    private sealed record PageCard(Border Root, CardThumbnail Thumbnail, TextBlock Kind,
        TextBlock Name, TextBlock Description, Button Upload, Button Edit, Button Delete)
    {
        public WMTemplateList? Item { get; set; }
    }
}
