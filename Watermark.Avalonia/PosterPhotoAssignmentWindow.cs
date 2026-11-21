using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Orders original picker sources; no photo is decoded or imported by this dialog.</summary>
public sealed class PosterPhotoAssignmentWindow : Window
{
    private readonly WMNativePhotoSelection selection;
    private readonly int slotCount;
    private readonly Func<Task<IReadOnlyList<IWMPhotoImportSource>>> pickReplacement;
    private readonly StackPanel rows = new() { Spacing = 8 };
    private readonly NativeToast toast = new();
    private readonly TextBlock count = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.SlateGray, FontSize = 12 };
    private int? dragIndex;
    private bool busy;

    public PosterPhotoAssignmentWindow(WMNativePhotoSelection selection, int slotCount,
        Func<Task<IReadOnlyList<IWMPhotoImportSource>>>? pickReplacement = null)
    {
        this.selection = selection; this.slotCount = slotCount;
        this.pickReplacement = pickReplacement ?? (() => NativePhotoPicker.PickAsync(StorageProvider, "替换照片", false));
        Title = "确认照片顺序"; Width = 560; Height = Math.Clamp(210 + slotCount * 62, 330, 640);
        MinWidth = 480; MinHeight = 300; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(24), RowSpacing = 18 };
        var heading = new StackPanel { Spacing = 7 };
        heading.Children.Add(new TextBlock { Text = "PHOTO SLOTS", FontSize = 10, LetterSpacing = 2, Foreground = Brushes.SlateGray });
        heading.Children.Add(new TextBlock { Text = Title, FontSize = 20, FontWeight = FontWeight.SemiBold });
        heading.Children.Add(new TextBlock { Text = "照片会按从上到下的顺序填入海报槽位。", FontSize = 12, Foreground = Brushes.SlateGray });
        root.Children.Add(heading);
        var scroll = new ScrollViewer { Content = rows, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
        footer.Children.Add(count);
        var cancel = new Button { Content = "取消" }; cancel.Click += (_, _) => { if (!busy) Close(false); };
        Grid.SetColumn(cancel, 1); footer.Children.Add(cancel);
        var confirm = new Button { Content = "生成海报", Background = Brush("#1769D2"), Foreground = Brushes.White };
        confirm.Click += (_, _) => { if (!busy) Close(true); };
        Grid.SetColumn(confirm, 2); footer.Children.Add(confirm); Grid.SetRow(footer, 2); root.Children.Add(footer);
        Content = new Grid { Children = { root, toast } };
        KeyDown += (_, args) => { if (args.Key == Key.Escape && !busy) { Close(false); args.Handled = true; } };
        Closing += (_, args) => args.Cancel = busy;
        Closed += (_, _) => toast.Dispose();
        Refresh();
    }
    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
    private void Refresh()
    {
        rows.Children.Clear();
        count.Text = $"已选择 {selection.Sources.Count} / {slotCount}";
        for (var i = 0; i < slotCount; i++)
        {
            var index = i; var filled = i < selection.Sources.Count;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("26,26,*,Auto"), Margin = new Thickness(10, 0) };
            var grip = new Border { Child = new PhosphorIcon("dots-six") { VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = new RotateTransform(90), RenderTransformOrigin = RelativePoint.Center }, Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.SizeAll), IsEnabled = filled && !busy };
            AutomationProperties.SetName(grip, $"拖动照片槽 {i + 1}");
            grip.PointerPressed += (_, args) =>
            {
                if (!args.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
                dragIndex = index; args.Pointer.Capture(grip); args.Handled = true;
            };
            grip.PointerReleased += (_, args) =>
            {
                var from = dragIndex; dragIndex = null; args.Pointer.Capture(null);
                if (from is not { } source) return;
                var position = args.GetPosition(rows);
                var target = rows.Children.Take(selection.Sources.Count).Select((item, n) => (item, n))
                    .FirstOrDefault(item => item.item.Bounds.Contains(position));
                if (target.item is not null && selection.Move(source, target.n)) Refresh();
                args.Handled = true;
            };
            grip.PointerCaptureLost += (_, _) => dragIndex = null;
            row.Children.Add(grip);
            var number = new TextBlock { Text = (i + 1).ToString(), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.SlateGray, FontSize = 12 };
            Grid.SetColumn(number, 1); row.Children.Add(number);
            var copy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            copy.Children.Add(new TextBlock { Text = $"照片槽 {i + 1}", FontWeight = FontWeight.SemiBold, FontSize = 12 });
            copy.Children.Add(new TextBlock { Text = filled ? selection.Sources[i].DisplayName : "保留模板默认素材或透明留空", FontSize = 11,
                Foreground = Brushes.SlateGray, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(copy, 2); row.Children.Add(copy);
            if (filled)
            {
                var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                actions.Children.Add(Action("caret-up", "上移照片", () => { if (selection.Move(index, index - 1)) Refresh(); return Task.CompletedTask; }, i > 0));
                actions.Children.Add(Action("caret-down", "下移照片", () => { if (selection.Move(index, index + 1)) Refresh(); return Task.CompletedTask; }, i + 1 < selection.Sources.Count));
                var replace = Action(null, "替换", () => ReplaceAsync(index), true); actions.Children.Add(replace);
                Grid.SetColumn(actions, 3); row.Children.Add(actions);
            }
            rows.Children.Add(new Border { Height = 54, Child = row, BorderBrush = Brush("#E3E8EF"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Background = Brushes.White });
        }
    }
    private Button Action(string? icon, string label, Func<Task> action, bool enabled)
    {
        var button = new Button { Content = icon is null ? label : new PhosphorIcon(icon), IsEnabled = enabled && !busy,
            MinHeight = 28, MinWidth = 28, Padding = new Thickness(5, 2), Background = Brushes.Transparent };
        AutomationProperties.SetName(button, label); ToolTip.SetTip(button, label);
        button.Click += async (_, _) => { try { await action(); } catch (Exception ex) { toast.Show(ex.Message, true); } };
        return button;
    }
    private async Task ReplaceAsync(int index)
    {
        if (busy) return; busy = true; Refresh();
        try
        {
            var picked = await pickReplacement();
            if (picked.Count == 0) return;
            try { await selection.ReplaceAsync(index, picked[0]); }
            finally { foreach (var extra in picked.Skip(1)) await extra.DisposeAsync(); }
        }
        finally { busy = false; Refresh(); }
    }
}
