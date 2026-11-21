using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Editor;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public sealed class InspectorColorField : StackPanel
{
    public ColorView Palette { get; }
    public TextBox Hex { get; }
    public Button Swatch { get; }
    private bool syncing;

    public InspectorColorField(string label, string? value, Action<string> changed, Action begin, Action end,
        Action cancel, Action<string> error)
    {
        Spacing = 5;
        Children.Add(new TextBlock { Text = label, FontSize = 11 });
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("30,*"), ColumnSpacing = 6 };
        var initial = WMTemplateColor.TryParse(value, out var parsed) ? FromSkia(parsed) : Colors.Transparent;
        Palette = new ColorView { Color = initial, IsAlphaEnabled = true, IsAlphaVisible = true,
            IsColorPaletteVisible = true, HexInputAlphaPosition = AlphaComponentPosition.Trailing,
            MaxWidth = 320 };
        // The stock color view includes its own tab glyphs. Keep the same
        // Phosphor Regular icon system as the rest of the application.
        Palette.TemplateApplied += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            var names = new[] { "eyedropper", "palette", "sliders-horizontal" };
            foreach (var tabs in Palette.GetVisualDescendants().OfType<TabControl>())
                foreach (var (tab, index) in tabs.Items.OfType<TabItem>().Select((tab, index) => (tab, index)))
                    if (index < names.Length) tab.Header = new PhosphorIcon(names[index]);
        }, DispatcherPriority.Loaded);
        var fill = new Border { Background = new SolidColorBrush(initial), Width = 22, Height = 22, CornerRadius = new CornerRadius(3),
            BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1) };
        Swatch = new Button { Content = fill, Padding = new Thickness(3), Width = 30, Height = 30 };
        AutomationProperties.SetName(Swatch, "打开" + label + "色盘");
        Hex = new TextBox { Text = value ?? "", MinHeight = 30, FontSize = 12 };
        AutomationProperties.SetName(Hex, label);
        Grid.SetColumn(Hex, 1); row.Children.Add(Swatch); row.Children.Add(Hex); Children.Add(row);
        var flyout = new Flyout { Content = Palette };
        Swatch.Click += (_, _) => flyout.ShowAt(Swatch);
        flyout.Opened += (_, _) => begin();
        flyout.Closed += (_, _) => end();
        Palette.ColorChanged += (_, e) =>
        {
            if (syncing) return;
            fill.Background = new SolidColorBrush(e.NewColor);
            Hex.Text = ToRgba(e.NewColor);
            begin();
            changed(Hex.Text);
        };
        Palette.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            cancel(); flyout.Hide(); e.Handled = true;
        };
        void Commit()
        {
            if (!WMTemplateColor.TryParse(Hex.Text, out var next)) { error("请输入有效的十六进制颜色。"); return; }
            var color = FromSkia(next);
            if (color == Palette.Color) return;
            syncing = true;
            try { Palette.Color = color; fill.Background = new SolidColorBrush(color); }
            finally { syncing = false; }
            changed(ToRgba(color));
        }
        Hex.LostFocus += (_, _) => Commit();
        Hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
    }

    private static Color FromSkia(SKColor color) => Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
    private static string ToRgba(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}";
}
