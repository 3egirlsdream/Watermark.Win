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
    private readonly WrapPanel cards = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock empty = new() { Text = "还没有本地模板", Foreground = Brush("#8792A2"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(12, 30) };
    private readonly TextBlock count = new() { Foreground = Brush("#7B8492"), FontSize = 11 };
    private readonly Button undo;
    private IReadOnlyList<WMTemplateList> templates = [];
    private Func<string, Bitmap?> image = _ => null;
    private string? selectedId;
    private string? signature;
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
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = Brush("#F7F8FA") };
        var header = new StackPanel { Spacing = 8, Margin = new Thickness(sidebar ? 12 : 24, sidebar ? 16 : 22, sidebar ? 12 : 24, sidebar ? 10 : 18) };
        var copy = new StackPanel { Spacing = 3 };
        copy.Children.Add(new TextBlock { Text = "TEMPLATES", Foreground = Brush("#7B8492"), FontSize = sidebar ? 11 : 9, LineHeight = 14 });
        copy.Children.Add(new TextBlock { Text = sidebar ? "预设" : "我的模板", FontSize = sidebar ? 16 : 21, FontWeight = FontWeight.SemiBold });
        if (!sidebar) copy.Children.Add(new TextBlock { Text = "管理本机模板，编辑后会立即同步到桌面工作台。", Foreground = Brush("#778397"), FontSize = 11, LineHeight = 16 });
        var first = Command(sidebar ? "squares-four" : "arrows-clockwise", sidebar ? "我的模板" : "刷新", () => { if (sidebar) OpenLibraryRequested?.Invoke(); else RefreshRequested?.Invoke(); });
        var create = Command("plus", "新建模板", () => CreateRequested?.Invoke());
        var import = Command("folder-open", "导入模板", () => ImportRequested?.Invoke());
        undo = Command("arrow-counter-clockwise", "撤销删除", () => UndoDeleteRequested?.Invoke()); undo.IsVisible = false;
        AutomationProperties.SetName(search, sidebar ? "搜索侧栏模板" : "搜索我的模板");
        if (sidebar)
        {
            header.Children.Add(copy);
            var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8 };
            actions.Children.Add(first); Grid.SetColumn(create, 1); actions.Children.Add(create); header.Children.Add(actions); header.Children.Add(search);
            var commands = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            commands.Children.Add(import); Grid.SetColumn(undo, 1); commands.Children.Add(undo); header.Children.Add(commands);
        }
        else
        {
            var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 20 };
            heading.Children.Add(copy);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            search.Width = 230; actions.Children.Add(search); actions.Children.Add(first); actions.Children.Add(import); actions.Children.Add(undo); actions.Children.Add(create);
            create.Background = Brush("#1769D2"); create.Foreground = Brushes.White;
            Grid.SetColumn(actions, 1); heading.Children.Add(actions); header.Children.Add(heading);
        }
        header.Children.Add(count); root.Children.Add(header);
        var body = new StackPanel(); body.Children.Add(empty); body.Children.Add(cards);
        var scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Margin = new Thickness(sidebar ? 8 : 18, 0, sidebar ? 8 : 18, 10) };
        Grid.SetRow(scroll, 1); root.Children.Add(scroll); Content = root;
        search.TextChanged += (_, _) => Rebuild(); SizeChanged += (_, _) => ResizeCards();
    }

    public void Present(IReadOnlyList<WMTemplateList> items, string? selected, Func<string, Bitmap?> imageProvider, bool canUndoDelete = false)
    {
        var next = selected + ":" + string.Join('|', items.Select(item => item.ID + ":" + item.Canvas.Name + ":" + item.Src));
        templates = items; selectedId = selected; image = imageProvider; undo.IsVisible = canUndoDelete;
        if (signature == next) return;
        signature = next; Rebuild();
    }

    private void Rebuild()
    {
        cards.Children.Clear();
        var filtered = templates.Where(item => string.IsNullOrWhiteSpace(search.Text) || (item.Canvas.Name ?? "").Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        empty.IsVisible = filtered.Length == 0; empty.Text = string.IsNullOrWhiteSpace(search.Text) ? "还没有本地模板" : "没有匹配的模板";
        count.Text = $"海报模板 · {filtered.Length}";
        foreach (var item in filtered)
        {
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
            actions.Children.Add(edit); Grid.SetColumn(delete, sidebar ? 1 : 2); actions.Children.Add(delete);
            if (!sidebar) { var upload = Command("export", "", () => UploadRequested?.Invoke(item)); upload.Padding = new Thickness(0); AutomationProperties.SetName(upload, "上传模板 " + item.Canvas.Name); ToolTip.SetTip(upload, "上传到市场"); Grid.SetColumn(upload, 1); actions.Children.Add(upload); }
            panel.Children.Add(actions);
            var card = new Border { Child = panel, Padding = new Thickness(sidebar ? 7 : 10), Margin = new Thickness(sidebar ? 4 : 7), Background = Brushes.White, BorderBrush = Brush(item.ID == selectedId ? "#3B82F6" : "#DFE4EA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };
            cards.Children.Add(card);
        }
        ResizeCards();
    }

    private void ResizeCards()
    {
        var available = Math.Max(150, Bounds.Width - (sidebar ? 16 : 36));
        var columns = sidebar ? 2 : Bounds.Width <= 980 ? 3 : Bounds.Width <= 1240 ? 4 : 5;
        var width = Math.Max(sidebar ? 96 : 140, available / columns - (sidebar ? 8 : 14));
        foreach (var child in cards.Children)
        {
            child.Width = width;
            if (child is Border { Child: StackPanel panel } && panel.Children[0] is Button { Content: StackPanel body } && body.Children[0] is Border photo)
                photo.Height = Math.Max(40, width - (sidebar ? 14 : 20)) / (sidebar ? 1.45 : 4d / 3d);
        }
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
