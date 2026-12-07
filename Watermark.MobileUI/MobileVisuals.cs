using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.MobileUI;

internal static class MobileVisuals
{
    // Warm Neutral Studio + Amber Gold semantic palette (static fallbacks + dynamic theme tokens via MobileMotion.axaml)
    public static readonly IBrush Page = Brush("#F5F5F5"),
        Surface = Brush("#FFFFFF"),
        ToolTile = Brush("#EAEAEA"),
        Ink = Brush("#1A1A1A"),
        Muted = Brush("#8E8E93"),
        Secondary = Brush("#666666"),
        Primary = Brush("#F5B324"),
        PrimaryText = Brush("#B87A00"),
        PrimarySoft = Brush("#2BF5B324"),
        PrimaryInk = Brush("#1A1A1A"),
        CtaDark = Brush("#1A1A1A"),
        Green = Brush("#2EB85C"),
        GreenSoft = Brush("#1E2EB85C"),
        Orange = Brush("#F59E0B"),
        OrangeSoft = Brush("#24F59E0B"),
        Red = Brush("#E5484D"),
        RedSoft = Brush("#1EE5484D"),
        Indigo = Brush("#5E6AD2"),
        IndigoSoft = Brush("#1E5E6AD2"),
        Purple = Brush("#9B6BDF"),
        PurpleSoft = Brush("#1E9B6BDF"),
        Divider = Brush("#14000000");

    public static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));

    public static void BindToken<T>(StyledElement owner, StyledProperty<T> property, string key) =>
        owner.Bind(property, new DynamicResourceExtension(key));

    public static TextBlock Text(string text, double size, IBrush? color = null, FontWeight? weight = null)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = weight ?? FontWeight.Normal,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (color is null) BindToken(label, TextBlock.ForegroundProperty, "TextPrimaryBrush");
        else label.Foreground = color;
        return label;
    }

    public static PhosphorIcon Icon(string name, double size = 20, IBrush? color = null, string weight = "regular")
    {
        var icon = new PhosphorIcon(name, weight)
        {
            Width = size,
            Height = size,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (color is null) BindToken(icon, TextElement.ForegroundProperty, "TextPrimaryBrush");
        else TextElement.SetForeground(icon, color);
        return icon;
    }

    public static Button Button(string name, Control content)
    {
        var button = new Button
        {
            Content = content,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = 44,
            Classes = { "tool" }
        };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        return button;
    }
}
