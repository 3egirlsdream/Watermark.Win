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
public sealed class TemplateLibraryControls : UserControl
{
    private readonly bool sidebar;
    private readonly TextBox search = new() { Watermark = "搜索模板", MinWidth = 100 };
    private readonly Panel cards;
    private readonly TextBlock empty = new() { Text = "还没有本地模板", Foreground = Brush("#8792A2"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(12, 30) };
    private readonly TextBlock count = new() { Foreground = Brush("#7B8492"), FontSize = 11 };
    private readonly Button undo;
    private Grid? pageHeading;
    private Grid? pageActions;
    private Border? pageSearch;
    private readonly StackPanel emptyState = new() { Spacing = 8, MinHeight = 360, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top };
    private IReadOnlyList<WMTemplateList> templates = [];
    private Func<string, Bitmap?> image = _ => null;
    private string? selectedId;
    private string? signature;
    private bool mutationBusy;
    private readonly List<Button> headingMutations = [];
    private readonly List<Button> cardMutations = [];
    public event Action? CreateRequested;
    public event Action? ImportRequested;
    public event Action? RefreshRequested;
    public event Action? OpenLibraryRequested;
    public event Action? UndoDeleteRequested;
    public event Action<WMTemplateList>? ApplyRequested;
    public event Action<WMTemplateList>? EditRequested;
    public event Action<WMTemplateList>? DeleteRequested;
    public event Action<WMTemplateList>? UploadRequested;

    public TemplateLibraryControls(bool sidebar = false)
    {
        this.sidebar = sidebar;
        cards = sidebar ? new WrapPanel { Orientation = Orientation.Horizontal } : new Grid { ColumnSpacing = 14, RowSpacing = 14 };
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = Brush("#F7F8FA") };
        var header = new StackPanel { Spacing = 8, Margin = new Thickness(sidebar ? 12 : 24, sidebar ? 16 : 22, sidebar ? 12 : 24, sidebar ? 10 : 18) };
        var copy = new StackPanel { Spacing = 3 };
        copy.Children.Add(new TextBlock { Text = "TEMPLATES", Foreground = Brush("#7B8492"), FontSize = sidebar ? 11 : 9, LineHeight = 14 });
        copy.Children.Add(new TextBlock { Text = sidebar ? "预设" : "我的模板", FontSize = sidebar ? 16 : 21, FontWeight = FontWeight.SemiBold });
        if (!sidebar) copy.Children.Add(new TextBlock { Text = "管理本机模板，编辑后会立即同步到桌面工作台。", Foreground = Brush("#778397"), FontSize = 11, LineHeight = 16 });
        var first = Command(sidebar ? "squares-four" : "arrows-clockwise", sidebar ? "我的模板" : "刷新", () => { if (sidebar) OpenLibraryRequested?.Invoke(); else RefreshRequested?.Invoke(); });
        var create = Command("plus", "新建模板", () => CreateRequested?.Invoke());
        var import = Command("folder-open", "导入模板", () => ImportRequested?.Invoke());
        undo = sidebar ? Command("arrow-counter-clockwise", "撤销删除", () => UndoDeleteRequested?.Invoke()) : PageCommand("arrow-counter-clockwise", "撤销删除", () => UndoDeleteRequested?.Invoke(), true); undo.IsVisible = false;
        Mutation(import, true); Mutation(undo, true);
        AutomationProperties.SetName(search, sidebar ? "搜索侧栏模板" : "搜索我的模板");
        if (sidebar)
        {
            header.Children.Add(copy);
            var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8 };
            actions.Children.Add(first); Grid.SetColumn(create, 1); actions.Children.Add(create); header.Children.Add(actions); header.Children.Add(search);
            var commands = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            commands.Children.Add(import); Grid.SetColumn(undo, 1); commands.Children.Add(undo); header.Children.Add(commands);
        }
        if (sidebar) { header.Children.Add(count); root.Children.Add(header); }
        else root.Children.Add(CreatePageHeading());
        var body = new StackPanel();
        if (sidebar) body.Children.Add(empty);
        else
        {
            empty.Margin = new Thickness(0); empty.FontSize = 14; empty.FontWeight = FontWeight.SemiBold; empty.Foreground = Brush("#526174");
            var emptyCopy = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            emptyCopy.Children.Add(Icon("images-square", 42, "#8792A2"));
            emptyCopy.Children.Add(empty);
            emptyCopy.Children.Add(new TextBlock { Text = "创建模板后，可在工作台中直接应用到照片。", FontSize = 11, Foreground = Brush("#8792A2"), HorizontalAlignment = HorizontalAlignment.Center });
            // A grid centers the empty-state copy within the original 360px content area.
            var emptyGrid = new Grid { MinHeight = 360 }; emptyGrid.Children.Add(emptyCopy); emptyState.Children.Add(emptyGrid); body.Children.Add(emptyState);
        }
        body.Children.Add(cards);
        var scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Margin = sidebar ? new Thickness(8, 0, 8, 10) : new Thickness(24, 20, 24, 28) };
        Grid.SetRow(scroll, 1); root.Children.Add(scroll); Content = root;
        search.TextChanged += (_, _) => Rebuild(); SizeChanged += (_, _) => ResizeCards(); cards.SizeChanged += (_, _) => ResizeCards();
    }

    private Border CreatePageHeading()
    {
        var copy = new StackPanel { MinWidth = 220 };
        copy.Children.Add(new TextBlock { Text = "TEMPLATES", Foreground = Brush("#8B96A6"), FontSize = 9, FontWeight = FontWeight.Bold, LetterSpacing = 1.08, LineHeight = 13.5 });
        copy.Children.Add(new TextBlock { Text = "我的模板", FontSize = 21, FontWeight = FontWeight.Bold, LineHeight = 25.2, Margin = new Thickness(0, 3, 0, 0) });
        copy.Children.Add(new TextBlock { Text = "管理本机模板，编辑后会立即同步到桌面工作台。", FontSize = 11, Foreground = Brush("#778397"), LineHeight = 16.5, Margin = new Thickness(0, 5, 0, 0) });
        search.Width = double.NaN; search.MinWidth = 0; search.MinHeight = 0; search.Height = 32; search.FontSize = 12;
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
        Mutation(refresh, true);
        var create = PageCommand("plus", "新建模板", () => CreateRequested?.Invoke(), true);
        create.Background = Brush("#1769D2"); create.BorderBrush = Brush("#1769D2"); create.Foreground = Brushes.White;
        Grid.SetColumn(refresh, 1); pageActions.Children.Add(refresh); Grid.SetColumn(create, 2); pageActions.Children.Add(create);
        Grid.SetColumn(undo, 3); pageActions.Children.Add(undo);
        pageHeading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 24 };
        pageHeading.Children.Add(copy); Grid.SetColumn(pageActions, 1); pageHeading.Children.Add(pageActions);
        return new Border { Child = pageHeading, Background = Brushes.White, BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(26, 22, 26, 18) };
    }

    public void Present(IReadOnlyList<WMTemplateList> items, string? selected, Func<string, Bitmap?> imageProvider, bool canUndoDelete = false)
    {
        var next = selected + ":" + string.Join('|', items.Select(item => item.ID + ":" + item.Canvas.Name + ":" + item.Src));
        templates = items; selectedId = selected; image = imageProvider; undo.IsVisible = canUndoDelete;
        if (pageActions is not null && pageActions.ColumnDefinitions.Count != (canUndoDelete ? 4 : 3))
            pageActions.ColumnDefinitions = new ColumnDefinitions(canUndoDelete ? "*,Auto,Auto,Auto" : "*,Auto,Auto");
        if (signature == next) return;
        signature = next; Rebuild();
    }

    public void SetMutationBusy(bool busy)
    {
        mutationBusy = busy;
        foreach (var button in headingMutations.Concat(cardMutations)) button.IsEnabled = !busy;
    }

    private void Mutation(Button button, bool heading = false)
    {
        (heading ? headingMutations : cardMutations).Add(button); button.IsEnabled = !mutationBusy;
    }

    private void Rebuild()
    {
        cards.Children.Clear();
        cardMutations.Clear();
        var filtered = templates.Where(item => string.IsNullOrWhiteSpace(search.Text) || (item.Canvas.Name ?? "").Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        empty.IsVisible = filtered.Length == 0; emptyState.IsVisible = filtered.Length == 0; empty.Text = string.IsNullOrWhiteSpace(search.Text) ? "还没有本地模板" : "没有匹配的模板";
        count.Text = $"海报模板 · {filtered.Length}";
        foreach (var item in filtered)
        {
            if (!sidebar) { cards.Children.Add(CreatePageCard(item)); continue; }
            var body = new StackPanel { Spacing = 5 };
            var photo = new Border { Background = Brush("#EDF0F4"), Height = sidebar ? 76 : 135, CornerRadius = new CornerRadius(6), ClipToBounds = true };
            if (image(item.Src) is { } bitmap) photo.Child = new Image { Source = bitmap, Stretch = Stretch.Uniform };
            else photo.Child = new PhosphorIcon("image") { Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            body.Children.Add(photo);
            body.Children.Add(new TextBlock { Text = item.Canvas.Name, FontSize = 12, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            var slots = WMPosterAssetSlots.OrderedPhotoSlots(item.Canvas).Count;
            body.Children.Add(new TextBlock { Text = (item.Canvas.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary ? "跟随主图" : "固定画布") + $" · {slots} 个照片槽", Foreground = Brush("#8A95A5"), FontSize = 9, LineHeight = 14, MinHeight = 14, TextTrimming = TextTrimming.CharacterEllipsis });
            var choose = Command(null, "应用模板 " + item.Canvas.Name, () => ApplyRequested?.Invoke(item)); choose.Content = body; choose.Background = Brushes.Transparent; choose.Padding = new Thickness(0); choose.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var panel = new StackPanel { Spacing = 6 }; panel.Children.Add(choose);
            var actions = new Grid { ColumnDefinitions = new ColumnDefinitions(sidebar ? "*,28" : "*,28,28"), ColumnSpacing = 4 };
            var edit = Command("pencil", "编辑", () => EditRequested?.Invoke(item)); AutomationProperties.SetName(edit, "编辑模板 " + item.Canvas.Name); edit.Background = Brush("#EDF4FD"); edit.Foreground = Brush("#1769D2");
            var delete = Command("trash", "", () => DeleteRequested?.Invoke(item)); AutomationProperties.SetName(delete, "删除模板 " + item.Canvas.Name); delete.Padding = new Thickness(0); ToolTip.SetTip(delete, "删除模板");
            Mutation(delete);
            actions.Children.Add(edit); Grid.SetColumn(delete, sidebar ? 1 : 2); actions.Children.Add(delete);
            if (!sidebar) { var upload = Command("export", "", () => UploadRequested?.Invoke(item)); upload.Padding = new Thickness(0); AutomationProperties.SetName(upload, "上传模板 " + item.Canvas.Name); ToolTip.SetTip(upload, "上传到市场"); Grid.SetColumn(upload, 1); actions.Children.Add(upload); }
            panel.Children.Add(actions);
            var card = new Border { Child = panel, Padding = new Thickness(sidebar ? 7 : 10), Margin = new Thickness(sidebar ? 4 : 7), Background = Brushes.White, BorderBrush = Brush(item.ID == selectedId ? "#3B82F6" : "#DFE4EA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };
            cards.Children.Add(card);
        }
        ResizeCards();
    }

    private Border CreatePageCard(WMTemplateList item)
    {
        var preview = new Grid { Background = Brush("#EDF0F4"), ClipToBounds = true };
        if (image(item.Src) is { } bitmap) preview.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform });
        else preview.Children.Add(Icon("image", 34, "#98A2B3"));
        var kind = item.Canvas.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary ? "跟随主图" : "固定画布";
        preview.Children.Add(new Border { Child = new TextBlock { Text = kind, FontSize = 9, Foreground = Brushes.White }, Background = Brush("#B81F2937"), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 3), Margin = new Thickness(7), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom });
        var choose = PageCommand(null, "应用模板 " + item.Canvas.Name, () => ApplyRequested?.Invoke(item));
        choose.Content = preview; choose.Height = double.NaN; choose.Padding = new Thickness(0); choose.Background = Brushes.Transparent;
        choose.HorizontalContentAlignment = HorizontalAlignment.Stretch; choose.VerticalAlignment = VerticalAlignment.Top;
        choose.SizeChanged += (_, change) => preview.Height = change.NewSize.Width * 3 / 4;
        var copy = new StackPanel { Spacing = 3, Margin = new Thickness(11, 10, 11, 8) };
        var name = new TextBlock { Text = item.Canvas.Name, FontSize = 12, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(name, item.Canvas.Name); copy.Children.Add(name);
        var slots = WMPosterAssetSlots.OrderedPhotoSlots(item.Canvas).Count;
        copy.Children.Add(new TextBlock { Text = slots == 0 ? "纯文字 / 图形海报" : $"{slots} 个照片素材槽", FontSize = 9, Foreground = Brush("#8A95A5"), TextTrimming = TextTrimming.CharacterEllipsis });
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,34") };
        var upload = PageCommand("cloud-arrow-up", "上传", () => UploadRequested?.Invoke(item)); AutomationProperties.SetName(upload, "上传模板 " + item.Canvas.Name); upload.Foreground = Brush("#477088");
        var edit = PageCommand("pencil", "编辑", () => EditRequested?.Invoke(item)); AutomationProperties.SetName(edit, "编辑模板 " + item.Canvas.Name); edit.Background = Brush("#EDF4FD"); edit.Foreground = Brush("#1769D2");
        var delete = PageCommand("trash", "", () => DeleteRequested?.Invoke(item)); AutomationProperties.SetName(delete, "删除模板 " + item.Canvas.Name); ToolTip.SetTip(delete, "删除 " + item.Canvas.Name);
        Mutation(upload); Mutation(delete);
        actions.Children.Add(upload); Grid.SetColumn(edit, 1); actions.Children.Add(edit); Grid.SetColumn(delete, 2); actions.Children.Add(delete);
        Hover(upload, "#EEF6F9", "#21617F"); Hover(delete, "#FFF0EE", "#B14435");
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
        layout.Children.Add(choose); Grid.SetRow(copy, 1); layout.Children.Add(copy);
        var actionBorder = new Border { Child = actions, Padding = new Thickness(6), BorderBrush = Brush("#EDF0F3"), BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(actionBorder, 2); layout.Children.Add(actionBorder);
        var card = new Border { Child = layout, Background = Brushes.White, BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), ClipToBounds = true, BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 2, Blur = 7, Color = Color.FromArgb(10, 31, 41, 55) }) };
        card.PointerEntered += (_, _) => { card.BorderBrush = Brush("#AECBF3"); card.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 8, Blur = 22, Color = Color.FromArgb(26, 46, 78, 118) }); card.RenderTransform = new TranslateTransform(0, -1); };
        card.PointerExited += (_, _) => { card.BorderBrush = Brush("#DFE4EA"); card.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 2, Blur = 7, Color = Color.FromArgb(10, 31, 41, 55) }); card.RenderTransform = null; };
        return card;
    }

    private void ResizeCards()
    {
        if (!sidebar && pageHeading is not null && pageActions is not null && pageSearch is not null)
        {
            var compact = Bounds.Width <= 980;
            pageHeading.RowSpacing = compact ? 24 : 0;
            Grid.SetRow(pageActions, compact ? 1 : 0); Grid.SetColumn(pageActions, compact ? 0 : 1); Grid.SetColumnSpan(pageActions, compact ? 2 : 1);
            pageSearch.Width = compact ? double.NaN : 230;
            pageActions.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        }
        var available = Math.Max(150, Bounds.Width - (sidebar ? 16 : 36));
        var columns = sidebar ? 2 : Bounds.Width <= 980 ? 3 : Bounds.Width <= 1240 ? 4 : 5;
        var width = Math.Max(sidebar ? 96 : 140, available / columns - (sidebar ? 8 : 14));
        if (cards is Grid grid)
        {
            if (grid.ColumnDefinitions.Count != columns) grid.ColumnDefinitions = new ColumnDefinitions(string.Join(',', Enumerable.Repeat("*", columns)));
            var rows = (cards.Children.Count + columns - 1) / columns;
            if (grid.RowDefinitions.Count != rows) grid.RowDefinitions = new RowDefinitions(string.Join(',', Enumerable.Repeat("Auto", rows)));
        }
        var index = 0;
        foreach (var child in cards.Children)
        {
            child.Width = sidebar ? width : double.NaN;
            if (!sidebar) { Grid.SetColumn(child, index % columns); Grid.SetRow(child, index / columns); index++; }
            if (child is Border { Child: StackPanel panel } && panel.Children[0] is Button { Content: StackPanel body } && body.Children[0] is Border photo)
                photo.Height = Math.Max(40, width - (sidebar ? 14 : 20)) / (sidebar ? 1.45 : 4d / 3d);
        }
    }
    private static Button PageCommand(string? icon, string label, Action action, bool heading = false)
    {
        var button = Command(icon, label, action); button.MinHeight = 0; button.Height = heading ? 34 : 28;
        button.CornerRadius = new CornerRadius(heading ? 7 : 5); button.Padding = new Thickness(heading ? 12 : 0, 0);
        button.FontSize = heading ? 11 : 10; button.FontWeight = heading ? FontWeight.SemiBold : FontWeight.Normal;
        button.Background = heading ? Brushes.White : Brushes.Transparent; button.Foreground = Brush(heading ? "#526174" : "#657286");
        button.BorderThickness = new Thickness(heading ? 1 : 0); button.BorderBrush = Brush("#D8DEE7");
        if (button.Content is StackPanel row)
        {
            row.Spacing = heading ? 6 : 5;
            foreach (var image in row.Children.OfType<PhosphorIcon>()) image.Width = image.Height = 16;
        }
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
}
