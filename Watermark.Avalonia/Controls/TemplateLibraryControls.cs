using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>Two-column workbench cards and the full library share the same indexed templates.</summary>
public sealed partial class TemplateLibraryControls : UserControl
{
    private readonly bool sidebar;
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
    private Func<string, Bitmap?> image = _ => null;
    private bool mutationBusy;
    private readonly List<Button> headingMutations = [];
    private readonly Dictionary<(string Id, string Path), PageCard> pageCards = [];
    public event Action? CreateRequested;
    public event Action? RefreshRequested;
    public event Action? OpenLibraryRequested;
    public event Action? OpenMarketRequested;
    public event Action? UndoDeleteRequested;
    public event Action<WMTemplateList>? ApplyRequested;
    public event Action<WMTemplateList>? EditRequested;
    public event Action<WMTemplateList>? DeleteRequested;
    public event Action<WMTemplateList>? UploadRequested;

    public TemplateLibraryControls(bool sidebar = false)
    {
        this.sidebar = sidebar;
        cards = new Grid { ColumnSpacing = sidebar ? 9 : 14, RowSpacing = sidebar ? 9 : 14 };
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
        var copy = new StackPanel { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
        // The inline kicker sits in the heading's inherited 24px line box.
        var kickerLine = new Grid { Height = 24 };
        kickerLine.Children.Add(new NativeCssTextBlock
        {
            Text = "TEMPLATES", Foreground = Brush("#8B96A6"), FontSize = 9, FontWeight = (FontWeight)780,
            LetterSpacing = 1.08, LineHeight = 13.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 0)
        });
        copy.Children.Add(kickerLine);
        copy.Children.Add(new NativeCssTextBlock { Text = "我的模板", FontSize = 21, FontWeight = FontWeight.Bold, LetterSpacing = -.42, LineHeight = 25.2, Margin = new Thickness(0, 3, 0, 0) });
        copy.Children.Add(new NativeCssTextBlock { Text = "管理本机模板，编辑后会立即同步到桌面工作台。", FontSize = 11, Foreground = Brush("#778397"), LineHeight = 16.5, Margin = new Thickness(0, 5, 0, 0) });
        search.Width = double.NaN; search.MinWidth = 0; search.MinHeight = 0; search.Height = 32; search.FontSize = 12; search.LineHeight = 18;
        search.Classes.Add("template-library-search"); search.FocusAdorner = null;
        search.Padding = new Thickness(0); search.BorderThickness = new Thickness(0); search.Background = Brushes.Transparent;
        search.Foreground = Brush("#344054"); search.VerticalContentAlignment = VerticalAlignment.Center;
        var searchContent = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 7 };
        searchContent.Children.Add(Icon("magnifying-glass", 16, "#778397"));
        Grid.SetColumn(search, 1); searchContent.Children.Add(search);
        pageSearch = new Border { Child = searchContent, Padding = new Thickness(10, 0), Background = Brush("#F5F7F9"), BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7) };
        pageActions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center };
        pageActions.Children.Add(pageSearch);
        var refresh = PageCommand("arrows-clockwise", "刷新", () => RefreshRequested?.Invoke(), true);
        AddHeadingMutation(refresh);
        var create = PageCommand("plus", "新建模板", () => CreateRequested?.Invoke(), true);
        create.Background = Brush("#1769D2"); create.BorderBrush = Brush("#1769D2"); create.Foreground = Brushes.White;
        Grid.SetColumn(refresh, 1); pageActions.Children.Add(refresh); Grid.SetColumn(create, 2); pageActions.Children.Add(create);
        Grid.SetColumn(undo, 3); pageActions.Children.Add(undo);
        pageHeading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 24 };
        pageHeading.Children.Add(copy); Grid.SetColumn(pageActions, 1); pageHeading.Children.Add(pageActions);
        return new Border { Child = pageHeading, Background = Brushes.White, BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(26, 22, 26, 18) };
    }

    public void Present(IReadOnlyList<WMTemplateList> items, string? selected, Func<string, Bitmap?> imageProvider, bool canUndoDelete = false,
        string? selectedConfigPath = null)
    {
        templates = items; image = imageProvider; undo.IsVisible = canUndoDelete;
        if (sidebar) { selectedSidebarKey = SidebarKeyForSelection(selected, selectedConfigPath); RefreshSidebar(); return; }
        if (pageActions is not null && pageActions.ColumnDefinitions.Count != (canUndoDelete ? 4 : 3))
            pageActions.ColumnDefinitions = new ColumnDefinitions(canUndoDelete ? "*,Auto,Auto,Auto" : "*,Auto,Auto");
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
        var filtered = templates.Where(item => string.IsNullOrEmpty(keyword) || (item.Canvas.Name ?? "").Contains(keyword, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        empty.IsVisible = emptyState.IsVisible = filtered.Length == 0;
        empty.Text = string.IsNullOrEmpty(keyword) ? "还没有本地模板" : "没有匹配的模板";
        var visible = filtered.Select(item => (item.ID, item.Path)).ToHashSet();
        foreach (var key in pageCards.Keys.Where(key => !visible.Contains(key)).ToArray())
        {
            cards.Children.Remove(pageCards[key].Root);
            pageCards.Remove(key);
        }
        for (var i = 0; i < filtered.Length; i++)
        {
            var item = filtered[i];
            var key = (item.ID, item.Path);
            if (!pageCards.TryGetValue(key, out var card))
            {
                card = CreatePageCard(key);
                pageCards.Add(key, card);
                cards.Children.Insert(i, card.Root);
            }
            if (!ReferenceEquals(cards.Children[i], card.Root))
                cards.Children.Move(cards.Children.IndexOf(card.Root), i);
            UpdatePageCard(card, item);
        }
        ResizeCards();
    }

    private PageCard CreatePageCard((string Id, string Path) key)
    {
        var preview = new Grid { Background = Brush("#EDF0F4"), ClipToBounds = true };
        AutomationProperties.SetAutomationId(preview, "template-library-preview");
        var photo = new Image { Stretch = Stretch.Uniform, IsVisible = false };
        var placeholder = Icon("image", 34, "#98A2B3");
        preview.Children.Add(photo);
        preview.Children.Add(placeholder);
        var kind = new NativeCssTextBlock { FontSize = 9, LineHeight = 13.5, Foreground = Brushes.White };
        preview.Children.Add(new Border { Child = kind, Background = Brush("#B81F2937"), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 3), Margin = new Thickness(7), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom });
        preview.SizeChanged += (_, change) => preview.Height = change.NewSize.Width * 3 / 4;
        var copy = new StackPanel { Spacing = 3, Margin = new Thickness(11, 10, 11, 8) };
        var name = new NativeCssTextBlock { FontSize = 12, LineHeight = 18, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
        var description = new NativeCssTextBlock { FontSize = 9, LineHeight = 13.5, Foreground = Brush("#8A95A5"), TextTrimming = TextTrimming.CharacterEllipsis };
        copy.Children.Add(name);
        copy.Children.Add(description);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
        var card = new Border { Child = layout, Background = Brushes.White, BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), ClipToBounds = true, BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 2, Blur = 7, Color = Color.FromArgb(10, 31, 41, 55) }) };
        void Dispatch(Action<WMTemplateList>? action, bool mutation = false)
        {
            if ((!mutation || !mutationBusy) && card.IsEffectivelyVisible && pageCards.TryGetValue(key, out var current)
                && ReferenceEquals(card, current.Root) && current.Item is { } item)
                action?.Invoke(item);
        }
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,34") };
        var upload = PageCommand("cloud-arrow-up", "上传", () => Dispatch(UploadRequested, mutation: true)); upload.Foreground = Brush("#477088");
        var edit = PageCommand("pencil", "编辑", () => Dispatch(EditRequested)); edit.Background = Brush("#EDF4FD"); edit.Foreground = Brush("#1769D2");
        var delete = PageCommand("trash", "", () => Dispatch(DeleteRequested, mutation: true));
        upload.IsEnabled = delete.IsEnabled = !mutationBusy;
        actions.Children.Add(upload); Grid.SetColumn(edit, 1); actions.Children.Add(edit); Grid.SetColumn(delete, 2); actions.Children.Add(delete);
        Hover(upload, "#EEF6F9", "#21617F"); Hover(delete, "#FFF0EE", "#B14435");
        layout.Children.Add(preview); Grid.SetRow(copy, 1); layout.Children.Add(copy);
        var actionBorder = new Border { Child = actions, Padding = new Thickness(6), BorderBrush = Brush("#EDF0F3"), BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(actionBorder, 2); layout.Children.Add(actionBorder);
        card.PointerEntered += (_, _) => { card.BorderBrush = Brush("#AECBF3"); card.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 8, Blur = 22, Color = Color.FromArgb(26, 46, 78, 118) }); card.RenderTransform = new TranslateTransform(0, -1); };
        card.PointerExited += (_, _) => { card.BorderBrush = Brush("#DFE4EA"); card.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 2, Blur = 7, Color = Color.FromArgb(10, 31, 41, 55) }); card.RenderTransform = null; };
        return new PageCard(card, photo, placeholder, kind, name, description, upload, edit, delete);
    }

    private void UpdatePageCard(PageCard card, WMTemplateList item)
    {
        if (!ReferenceEquals(card.Item?.Canvas, item.Canvas))
        {
            card.Name.Text = item.Canvas.Name;
            ToolTip.SetTip(card.Name, item.Canvas.Name);
            card.Kind.Text = item.Canvas.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary ? "跟随主图" : "固定画布";
            var slots = WMPosterAssetSlots.OrderedPhotoSlots(item.Canvas).Count;
            card.Description.Text = slots == 0 ? "纯文字 / 图形海报" : $"{slots} 个照片素材槽";
            AutomationProperties.SetName(card.Upload, "上传模板 " + item.Canvas.Name);
            AutomationProperties.SetName(card.Edit, "编辑模板 " + item.Canvas.Name);
            AutomationProperties.SetName(card.Delete, "删除模板 " + item.Canvas.Name);
            ToolTip.SetTip(card.Delete, "删除 " + item.Canvas.Name);
        }
        card.Item = item;
        var bitmap = image(item.Src);
        card.Photo.Source = bitmap;
        card.Photo.IsVisible = bitmap is not null;
        card.Placeholder.IsVisible = bitmap is null;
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
        var rows = (cards.Children.Count + columns - 1) / columns;
        if (cards.RowDefinitions.Count != rows) cards.RowDefinitions = new RowDefinitions(string.Join(',', Enumerable.Repeat("Auto", rows)));
        for (var i = 0; i < cards.Children.Count; i++)
        {
            Grid.SetColumn(cards.Children[i], i % columns);
            Grid.SetRow(cards.Children[i], i / columns);
        }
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

    private sealed record PageCard(Border Root, Image Photo, PhosphorIcon Placeholder, TextBlock Kind,
        TextBlock Name, TextBlock Description, Button Upload, Button Edit, Button Delete)
    {
        public WMTemplateList? Item { get; set; }
    }
}
