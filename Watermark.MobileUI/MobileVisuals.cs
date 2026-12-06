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
    // Apple HIG semantic palette (static fallbacks + dynamic theme tokens via MobileMotion.axaml)
    public static readonly IBrush Page = Brush("#F2F2F7"),
        Surface = Brush("#FFFFFF"),
        Ink = Brush("#1C1C1E"),
        Muted = Brush("#8E8E93"),
        Secondary = Brush("#636366"),
        Primary = Brush("#007AFF"),
        PrimarySoft = Brush("#1A007AFF"),
        Green = Brush("#34C759"),
        GreenSoft = Brush("#1A34C759"),
        Orange = Brush("#FF9500"),
        OrangeSoft = Brush("#1AFF9500"),
        Red = Brush("#FF3B30"),
        RedSoft = Brush("#1AFF3B30"),
        Indigo = Brush("#5856D6"),
        IndigoSoft = Brush("#1A5856D6"),
        Purple = Brush("#AF52DE"),
        PurpleSoft = Brush("#1AAF52DE"),
        Divider = Brush("#1F3C3C43");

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
