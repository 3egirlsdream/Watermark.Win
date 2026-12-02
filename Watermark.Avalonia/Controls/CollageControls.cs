using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>Edits the shared collage draft; the controller alone generates and persists images.</summary>
public sealed class CollageControls : UserControl
{
    private static readonly IBrush Outline = Brush("#DFE4EA");
    private static readonly IBrush SelectedOutline = Brush("#2878E5");
    private static readonly IBrush SelectedBackground = Brush("#EEF4FF");
    private static readonly IBrush SelectedText = Brush("#155FCF");
    private static readonly IBrush CommandText = Brush("#263247");
    private readonly StackPanel rows = new() { Spacing = 4 };
    private readonly TextBlock count = new() { Foreground = Brushes.SlateGray, FontSize = 11 };
    private readonly Button horizontal, vertical, run, save, discard, export;
    private readonly PhosphorIcon generateIcon = new("squares-four"), cancelIcon = new("stop-circle");
    private WMCollageDraft draft = new([], WMCollageDirection.Horizontal);
    public event Action<WMCollageDraft>? DraftChanged;
    public event Action? RunRequested, SaveRequested, DiscardRequested, ExportRequested;

    public CollageControls()
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(12, 14), RowSpacing = 14 };
        var heading = new StackPanel { Spacing = 8 };
        heading.Children.Add(new TextBlock { Text = "拼接图片", FontSize = 16, FontWeight = FontWeight.SemiBold });
        heading.Children.Add(new TextBlock { Text = "排序后横向或纵向合成为一张新素材", FontSize = 11, Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap });
        heading.Children.Add(count);
        var directions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8 };
        horizontal = Command("arrows-out-line-horizontal", "横向", () => DraftChanged?.Invoke(draft with { Direction = WMCollageDirection.Horizontal }));
        vertical = Command("arrows-out-line-vertical", "纵向", () => DraftChanged?.Invoke(draft with { Direction = WMCollageDirection.Vertical }));
        directions.Children.Add(horizontal); Grid.SetColumn(vertical, 1); directions.Children.Add(vertical); heading.Children.Add(directions); root.Children.Add(heading);
        var list = new ScrollViewer { Content = rows, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(list, "拼图素材顺序"); Grid.SetRow(list, 1); root.Children.Add(list);
        var footer = new StackPanel { Spacing = 8 };
        footer.Children.Add(new TextBlock { Text = "照片间距为 0，透明区域使用白色背景。生成后可继续套用模板、调色和导出。", FontSize = 11, Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap });
        run = Command("squares-four", "生成拼图", () => RunRequested?.Invoke());
        run.Background = SelectedText;
        run.Foreground = Brushes.White;
        run.BorderThickness = new Thickness(0);
        footer.Children.Add(run);
        save = Command("floppy-disk", "保存拼图配置", () => SaveRequested?.Invoke()); footer.Children.Add(save);
        discard = Command("x", "取消未保存配置", () => DiscardRequested?.Invoke()); footer.Children.Add(discard);
        export = Command("export", "导出成片", () => ExportRequested?.Invoke()); footer.Children.Add(export);
        Grid.SetRow(footer, 2); root.Children.Add(footer); Content = root;
    }
    public void Present(WMWorkspaceState state, Func<WMWorkspaceMedia, Bitmap?> thumbnail, bool launching = false)
    {
        draft = state.CollageTool.Draft;
        var busy = launching || state.CollageTool.IsBusy;
        count.Text = $"已加入 {draft.OrderedMediaIds.Count} 张";
        horizontal.IsEnabled = vertical.IsEnabled = save.IsEnabled = discard.IsEnabled = export.IsEnabled = !busy;
        PresentDirection(horizontal, draft.Direction == WMCollageDirection.Horizontal);
        PresentDirection(vertical, draft.Direction == WMCollageDirection.Vertical);
        run.IsEnabled = busy || draft.OrderedMediaIds.Count >= 2;
        var runContent = (StackPanel)run.Content!;
        var icon = busy ? cancelIcon : generateIcon;
        if (runContent.Children[0] != icon) runContent.Children[0] = icon;
        ((TextBlock)runContent.Children[1]).Text = busy ? "取消生成" : "生成拼图";
        rows.Children.Clear();
        var byId = state.Media.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var ordered = draft.OrderedMediaIds.Where(byId.ContainsKey).Select(id => byId[id]).ToArray();
        foreach (var media in ordered.Concat(state.Media.Where(item => !draft.OrderedMediaIds.Contains(item.Id))))
        {
            var index = Array.FindIndex(ordered, item => item.Id == media.Id);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("46,*,Auto"), ColumnSpacing = 7, Margin = new Thickness(7) };
            var photo = new Image { Source = thumbnail(media), Width = 46, Height = 46, Stretch = Stretch.UniformToFill };
            row.Children.Add(new Border { Child = photo, CornerRadius = new CornerRadius(8), ClipToBounds = true });
            var copy = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            copy.Children.Add(new TextBlock { Text = (index >= 0 ? $"{index + 1}. " : "") + media.DisplayName, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            copy.Children.Add(new TextBlock { Text = index >= 0 ? "已加入拼图" : "未加入", FontSize = 10, Foreground = Brushes.SlateGray });
            Grid.SetColumn(copy, 1); row.Children.Add(copy);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            if (index >= 0)
            {
                actions.Children.Add(Icon("caret-up", "上移 " + media.DisplayName, () => Move(media.Id, -1), !busy && index > 0));
                actions.Children.Add(Icon("caret-down", "下移 " + media.DisplayName, () => Move(media.Id, 1), !busy && index + 1 < ordered.Length));
            }
            actions.Children.Add(Icon(index >= 0 ? "x" : "plus", (index >= 0 ? "移除 " : "加入 ") + media.DisplayName, () => Toggle(media.Id), !busy));
            Grid.SetColumn(actions, 2); row.Children.Add(actions);
            rows.Children.Add(new Border { Child = row, Background = Brushes.White, BorderBrush = Outline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) });
        }
    }
    private void Toggle(string id)
    { var ids = draft.OrderedMediaIds.ToList(); if (!ids.Remove(id)) ids.Add(id); DraftChanged?.Invoke(draft with { OrderedMediaIds = ids }); }
    private void Move(string id, int delta)
    {
        var ids = draft.OrderedMediaIds.ToList(); var from = ids.IndexOf(id); var to = from + delta;
        if (from < 0 || to < 0 || to >= ids.Count) return;
        (ids[from], ids[to]) = (ids[to], ids[from]); DraftChanged?.Invoke(draft with { OrderedMediaIds = ids });
    }
    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
    private static void PresentDirection(Button button, bool selected)
    {
        button.Background = selected ? SelectedBackground : Brushes.White;
        button.BorderBrush = selected ? SelectedOutline : Outline;
        button.Foreground = selected ? SelectedText : CommandText;
    }
    private static Button Icon(string icon, string label, Action action, bool enabled)
    {
        var button = new Button
        {
            Content = new PhosphorIcon(icon) { Width = 14, Height = 14 },
            Width = 24, Height = 30, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
            IsEnabled = enabled, Background = Brushes.Transparent, Foreground = CommandText, CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center, Classes = { "color-action" }
        };
        AutomationProperties.SetName(button, label); ToolTip.SetTip(button, label); button.Click += (_, _) => action(); return button;
    }
    private static Button Command(string icon, string label, Action action)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new PhosphorIcon(icon)); content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = content, MinHeight = 34, Padding = new Thickness(6, 3), CornerRadius = new CornerRadius(6),
            Background = Brushes.White, Foreground = CommandText, BorderBrush = Outline, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center, Classes = { "color-action" }
        };
        AutomationProperties.SetName(button, label); button.Click += (_, _) => action(); return button;
    }
}
