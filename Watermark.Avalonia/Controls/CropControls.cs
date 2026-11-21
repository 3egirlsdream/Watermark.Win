using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public sealed class CropControls : UserControl
{
    private readonly Dictionary<string, Button> geometry = new();
    private readonly Dictionary<WMCropAspectPreset, Button> aspects = new();
    private readonly NumericUpDown angle = new() { Minimum = -45, Maximum = 45, Increment = .1m, Value = 0,
        FormatString = "0.0°", ShowButtonSpinner = false };
    private readonly Slider straighten = new() { Minimum = -45, Maximum = 45, TickFrequency = .1,
        IsSnapToTickEnabled = true, Classes = { "inspector-range" }, Margin = new Thickness(0, 0, 12, 0) };
    private readonly TextBlock dimensions = new() { Foreground = Brushes.SlateGray };
    private readonly StackPanel angleRow = new() { Spacing = 8, IsVisible = false };
    private WMCropSettings settings = WMCropSettings.Identity;
    private int sourceWidth = 1, sourceHeight = 1;
    private bool updating;
    public event Action<WMCropSettings>? SettingsChanged;
    public event Action? ApplyRequested;
    public event Action? CancelRequested;
    public event Action? ViewResetRequested;

    public CropControls()
    {
        var root = new StackPanel { Spacing = 14, Margin = new Thickness(16) };
        root.Children.Add(new TextBlock { Text = "裁切", FontWeight = FontWeight.SemiBold });
        var tools = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 7, RowSpacing = 7 };
        var items = new (string Key, string Label, string Icon, Action Action)[]
        {
            ("rotate", "旋转", "arrow-clockwise", () => Change(WMCropPlanner.RotateClockwise(settings, sourceWidth, sourceHeight))),
            ("horizontal", "水平翻转", "flip-horizontal", () => Change(settings with { FlipHorizontal = !settings.FlipHorizontal })),
            ("vertical", "垂直翻转", "flip-vertical", () => Change(settings with { FlipVertical = !settings.FlipVertical })),
            ("straighten", "拉直", "angle", () => { angleRow.IsVisible = !angleRow.IsVisible; Refresh(); }),
            ("reset", "重置", "arrow-counter-clockwise", () => { Change(WMCropSettings.Identity); ViewResetRequested?.Invoke(); })
        };
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i]; var tile = Tile(item.Label, new PhosphorIcon(item.Icon) { Width = 24, Height = 24 }, item.Action);
            geometry[item.Key] = tile; Grid.SetColumn(tile, i % 3); Grid.SetRow(tile, i / 3); tools.Children.Add(tile);
        }
        root.Children.Add(tools);
        angleRow.Children.Add(new TextBlock { Text = "拉直" });
        var angleInputs = new Grid { ColumnDefinitions = new ColumnDefinitions("*,76") };
        angleInputs.Children.Add(straighten); Grid.SetColumn(angle, 1); angleInputs.Children.Add(angle); angleRow.Children.Add(angleInputs);
        AutomationProperties.SetName(angle, "拉直角度"); AutomationProperties.SetName(straighten, "拉直角度滑条");
        angle.ValueChanged += (_, _) => { if (!updating) Straighten((double)(angle.Value ?? 0)); };
        straighten.ValueChanged += (_, _) => { if (!updating) Straighten(straighten.Value); };
        root.Children.Add(angleRow);
        root.Children.Add(new TextBlock { Text = "裁切比例", FontWeight = FontWeight.SemiBold });
        var ratios = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 7, RowSpacing = 7 };
        var presets = new (WMCropAspectPreset Value, string Label, double Width, double Height)[]
        { (WMCropAspectPreset.Free, "自由", 23, 23), (WMCropAspectPreset.Original, "原始", 26, 19),
          (WMCropAspectPreset.Square, "1:1", 23, 23), (WMCropAspectPreset.FourThree, "4:3", 26, 20),
          (WMCropAspectPreset.ThreeTwo, "3:2", 27, 18), (WMCropAspectPreset.SixteenNine, "16:9", 27, 15) };
        for (var i = 0; i < presets.Length; i++)
        {
            var item = presets[i];
            var symbol = new Border { Width = item.Width, Height = item.Height, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3) };
            var tile = Tile(item.Label, symbol, () => Change(WMCropPlanner.SelectAspect(settings, item.Value, sourceWidth, sourceHeight)));
            tile.MinHeight = 58; aspects[item.Value] = tile;
            Grid.SetColumn(tile, i % 3); Grid.SetRow(tile, i / 3); ratios.Children.Add(tile);
        }
        root.Children.Add(ratios); root.Children.Add(dimensions);
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        var cancel = new Button { Content = "取消", HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = Brushes.White, BorderBrush = Brush("#CFD6DF"), Classes = { "crop-action" } };
        var apply = new Button { Content = "应用裁切", HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brush("#2878E5"), Foreground = Brushes.White,
            Classes = { "crop-action" } };
        cancel.Click += (_, _) => CancelRequested?.Invoke(); apply.Click += (_, _) => ApplyRequested?.Invoke();
        actions.Children.Add(cancel); Grid.SetColumn(apply, 1); actions.Children.Add(apply); root.Children.Add(actions);
        root.Children.Add(new TextBlock { Text = "拖动边缘调整范围，滚轮缩放图片。\nEnter 应用 · Esc 取消 · F 适应画布", Foreground = Brushes.SlateGray,
            FontSize = 11, TextWrapping = TextWrapping.Wrap });
        Content = root; Refresh();
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private static Button Tile(string label, Control icon, Action command)
    {
        var content = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.HorizontalAlignment = HorizontalAlignment.Center; content.Children.Add(icon);
        content.Children.Add(new TextBlock { Text = label, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center });
        var button = new Button { Content = content, MinHeight = 66, HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(0), Padding = new Thickness(3, 6), Classes = { "crop-tile" } };
        AutomationProperties.SetName(button, label); button.Click += (_, _) => command(); return button;
    }

    public void Present(WMCropSettings value, int width, int height)
    {
        sourceWidth = Math.Max(1, width); sourceHeight = Math.Max(1, height);
        settings = WMCropPlanner.Normalize(value, sourceWidth, sourceHeight); Refresh();
    }

    private void Refresh()
    {
        updating = true;
        try { angle.Value = (decimal)settings.StraightenDegrees; straighten.Value = settings.StraightenDegrees; }
        finally { updating = false; }
        foreach (var (key, button) in geometry) StyleTile(button, key switch
        { "horizontal" => settings.FlipHorizontal, "vertical" => settings.FlipVertical,
            "straighten" => angleRow.IsVisible || Math.Abs(settings.StraightenDegrees) > .001, _ => false }, false);
        foreach (var (preset, button) in aspects) StyleTile(button, settings.AspectPreset == preset, true);
        var plan = WMCropPlanner.CreatePlan(settings, sourceWidth, sourceHeight);
        dimensions.Text = $"输出尺寸  {plan.OutputWidth} × {plan.OutputHeight}";
    }

    private static void StyleTile(Button button, bool active, bool aspect)
    {
        var foreground = active ? aspect ? Brushes.White : Brush("#8A6800") : Brush("#59677A");
        button.Background = active ? Brush(aspect ? "#2F81FF" : "#FFF6CF") : Brush("#F3F5F8");
        button.Foreground = foreground;
        if (button.Content is StackPanel content)
        {
            foreach (var child in content.Children)
            {
                child.SetValue(TextElement.ForegroundProperty, foreground);
                if (child is Border border) border.BorderBrush = foreground;
            }
        }
    }

    private void Straighten(double value) => Change(settings with { StraightenDegrees = Math.Abs(value) < .15 ? 0 : Math.Round(value, 1) });
    private void Change(WMCropSettings next)
    { settings = WMCropPlanner.Normalize(next, sourceWidth, sourceHeight); Refresh(); SettingsChanged?.Invoke(settings); }
}
