using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.MobileUI;

internal static class MobileVisuals
{
    public static readonly IBrush Page = Brush("#F4F6F8"), Ink = Brush("#172033"), Muted = Brush("#687386"),
        Primary = Brush("#155FCF"), Divider = Brush("#1A1E293B");
    public static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    public static TextBlock Text(string text, double size, IBrush? color = null, FontWeight? weight = null) => new()
    { Text = text, FontSize = size, Foreground = color ?? Ink, FontWeight = weight ?? FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };
    public static PhosphorIcon Icon(string name, double size = 20, IBrush? color = null, string weight = "regular")
    {
        var icon = new PhosphorIcon(name, weight) { Width = size, Height = size,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(icon, color ?? Ink); return icon;
    }
    public static Button Button(string name, Control content)
    {
        var button = new Button { Content = content, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = 44, Classes = { "tool" } };
        AutomationProperties.SetName(button, name); ToolTip.SetTip(button, name); return button;
    }
}
