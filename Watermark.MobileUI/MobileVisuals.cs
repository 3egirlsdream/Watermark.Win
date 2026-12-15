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
    // Minimalist Flat Frosted Glass semantic palette (static fallbacks + dynamic theme tokens via MobileMotion.axaml)
    public static readonly IBrush Page = Brush("#F5F6F8"),
        EditorPage = Brush("#F2F3F6"),
        Surface = Brush("#FFFFFF"),
        ToolTile = Brush("#0A000000"),
        Ink = Brush("#14161A"),
        Muted = Brush("#9AA1AE"),
        Secondary = Brush("#6E7582"),
        Primary = Brush("#2563EB"),
        PrimaryText = Brush("#2563EB"),
        PrimarySoft = Brush("#142563EB"),
        PrimaryInk = Brush("#FFFFFF"),
        CtaDark = Brush("#14161A"),
        Green = Brush("#22C55E"),
        GreenSoft = Brush("#1E22C55E"),
        Orange = Brush("#F59E0B"),
        OrangeSoft = Brush("#24F59E0B"),
        Red = Brush("#EF4444"),
        RedSoft = Brush("#1EEF4444"),
        Indigo = Brush("#3B82F6"),
        IndigoSoft = Brush("#1E3B82F6"),
        Purple = Brush("#8B5CF6"),
        PurpleSoft = Brush("#1E8B5CF6"),
        Divider = Brush("#0F000000");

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
