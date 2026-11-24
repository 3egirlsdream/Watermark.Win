using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Watermark.Avalonia.Controls;

/// <summary>The desktop inspector's original resource caption and two Masa text buttons.</summary>
public sealed class InspectorResourceField : Grid
{
    private static readonly FontFamily Families = new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    public TextBlock Caption { get; }
    public TextBlock Detail { get; }
    public Button Choose { get; }
    public Button Clear { get; }

    public InspectorResourceField(string caption, string? path, string chooseLabel, string automationLabel)
    {
        UseLayoutRounding = false;
        ColumnDefinitions = new("*,Auto,Auto"); ColumnSpacing = 5;
        var copy = new StackPanel { Spacing = 2, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        Caption = Text(caption, 10, 15, "#657284", 700);
        Detail = Text(string.IsNullOrWhiteSpace(path) ? "未选择" : Path.GetFileName(path), 10, 15, "#8A95A3");
        Detail.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(Detail, Detail.Text);
        copy.Children.Add(Caption); copy.Children.Add(Detail); Children.Add(copy);
        Choose = Command(chooseLabel, "选择" + automationLabel);
        Clear = Command("清除", "清除" + automationLabel); Clear.IsEnabled = !string.IsNullOrWhiteSpace(path);
        Grid.SetColumn(Choose, 1); Children.Add(Choose); Grid.SetColumn(Clear, 2); Children.Add(Clear);
    }

    private static NativeCssTextBlock Text(string value, double size, double line, string color, int weight = 400) => new()
    {
        Text = value, FontSize = size, LineHeight = line, FontWeight = (FontWeight)weight,
        FontFamily = weight == 700 ? NativeCssSystemFonts.Resolve(Families, FontWeight.Bold) : Families,
        Foreground = Brush(color), UseLayoutRounding = false
    };

    private static Button Command(string label, string name)
    {
        // The original scoped resource-field button rules do not cross the MButton
        // component boundary: its active presentation is Masa Text Small, not a bordered 29px button.
        var content = Text(label, 12, 16, "#263241", 500); content.LetterSpacing = 15d / 14;
        // CSS letter-spacing includes the final glyph's advance; Avalonia applies
        // it between glyphs. Keep that final advance inside the centered line box.
        content.Padding = new(0, 0, content.LetterSpacing, 0);
        var button = new Button
        {
            Content = content, MinHeight = 0, Height = 28, MinWidth = 50, Padding = new(112d / 9, 0),
            BorderThickness = new(0), CornerRadius = new(4),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = false, Classes = { "color-action" }
        };
        button.Styles.Add(new Style(s => s.OfType<Button>()) { Setters = { new Setter(BackgroundProperty, Brushes.Transparent) } });
        button.Styles.Add(new Style(s => s.OfType<Button>().Class(":disabled")) { Setters = { new Setter(OpacityProperty, .38d) } });
        button.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover").Not(s => s.Class(":disabled"))) { Setters = { new Setter(BackgroundProperty, Brush("#14263241")) } });
        button.Styles.Add(new Style(s => s.OfType<Button>().Class(":pressed")) { Setters = { new Setter(OpacityProperty, .8d) } });
        AutomationProperties.SetName(button, name); return button;
    }

    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
}
