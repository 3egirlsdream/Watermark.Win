using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Watermark.Avalonia.Controls;

/// <summary>The desktop inspector's original resource caption and two Masa text buttons.</summary>
public abstract class InspectorResourceRow : Grid
{
    private static readonly FontFamily Families = new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    public TextBlock Caption { get; }
    public TextBlock Detail { get; }
    public Button Choose { get; }
    public Button Clear { get; }

    protected InspectorResourceRow(string caption, string detail, Button choose, Button clear)
    {
        UseLayoutRounding = false;
        ColumnDefinitions = new("*,Auto,Auto"); ColumnSpacing = 5;
        var (copy, title, summary) = CreateCaption(caption, detail);
        Caption = title; Detail = summary; Children.Add(copy);
        Choose = choose; Clear = clear;
        Grid.SetColumn(Choose, 1); Children.Add(Choose); Grid.SetColumn(Clear, 2); Children.Add(Clear);
    }

    internal static (StackPanel View, TextBlock Title, TextBlock Summary) CreateCaption(string caption, string detail)
    {
        var copy = new StackPanel { Spacing = 2, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        var title = FieldLabel(caption);
        var summary = Text(detail, 10, 15, "#8A95A3");
        summary.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(summary, summary.Text);
        copy.Children.Add(title); copy.Children.Add(summary);
        return (copy, title, summary);
    }

    internal static NativeCssTextBlock FieldLabel(string caption) => Text(caption, 10, 15, "#657284", 700);

    private static NativeCssTextBlock Text(string value, double size, double line, string color, int weight = 400) => new()
    {
        Text = value, FontSize = size, LineHeight = line, FontWeight = (FontWeight)weight,
        FontFamily = weight == 700 ? NativeCssSystemFonts.Resolve(Families, FontWeight.Bold) : Families,
        Foreground = Brush(color), UseLayoutRounding = false
    };

    protected internal static Button Command(string label, string name, bool useInteractionTint = false)
    {
        // The original scoped resource-field button rules do not cross the MButton
        // component boundary: its active presentation is Masa Text Small, not a bordered 29px button.
        var content = Text(label, 12, 16, "#263241", 500); content.LetterSpacing = 15d / 14;
        // CSS letter-spacing includes the final glyph's advance; Avalonia applies
        // it between glyphs. Keep that final advance inside the centered line box.
        content.Padding = new(0, 0, content.LetterSpacing, 0);
        return Command(content, name, useInteractionTint);
    }

    internal static Button Command(Control content, string name, bool useInteractionTint = false)
    {
        var button = new Button
        {
            Content = content, Foreground = Brush("#263241"), MinHeight = 0, Height = 28, MinWidth = 50, Padding = new(112d / 9, 0),
            BorderThickness = new(0), CornerRadius = new(4),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = false,
            Classes = { useInteractionTint ? "workspace-toolbar-button" : "color-action" }
        };
        button.Styles.Add(new Style(s => s.OfType<Button>()) { Setters = { new Setter(BackgroundProperty, Brushes.Transparent) } });
        button.Styles.Add(new Style(s => s.OfType<Button>().Class(":disabled")) { Setters = { new Setter(OpacityProperty, .38d) } });
        if (!useInteractionTint)
        {
            button.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover").Not(s => s.Class(":disabled"))) { Setters = { new Setter(BackgroundProperty, Brush("#14263241")) } });
            button.Styles.Add(new Style(s => s.OfType<Button>().Class(":pressed")) { Setters = { new Setter(OpacityProperty, .8d) } });
        }
        AutomationProperties.SetName(button, name); return button;
    }

    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
}

public sealed class InspectorResourceField : InspectorResourceRow
{
    public InspectorResourceField(string caption, string? path, string chooseLabel, string automationLabel)
        : base(caption, string.IsNullOrWhiteSpace(path) ? "未选择" : Path.GetFileName(path),
            Command(chooseLabel, "选择" + automationLabel), Command("清除", "清除" + automationLabel))
    { Clear.IsEnabled = !string.IsNullOrWhiteSpace(path); }
}

/// <summary>The original resource row with two centered, icon-only ordering commands.</summary>
public sealed class InspectorAssetOrderField : InspectorResourceRow
{
    public Button Up => Choose;
    public Button Down => Clear;
    public InspectorAssetOrderField(bool logo, bool canMoveUp, bool canMoveDown)
        : base("自动填充顺序", logo ? "图形槽不会被照片覆盖" : "照片槽按清单顺序填充",
            Command(new PhosphorIcon("arrow-up") { Width = 24, Height = 24 }, "自动填充顺序上移"),
            Command(new PhosphorIcon("arrow-down") { Width = 24, Height = 24 }, "自动填充顺序下移"))
    { Up.IsEnabled = canMoveUp; Down.IsEnabled = canMoveDown; }
}
