using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

public sealed class DesktopLayerDeleteForm : StackPanel
{
    public string Heading { get; }
    public IReadOnlyList<Button> Commands { get; }
    public event Action<bool>? Completed;

    public DesktopLayerDeleteForm(string name, int descendants, bool fromInspector)
    {
        Heading = $"删除“{name}”？";
        var titleWeight = fromInspector ? FontWeight.Bold : (FontWeight)750;
        var heading = new NativeCssTextBlock
        {
            Text = Heading, FontSize = 14, LineHeight = 21, FontWeight = titleWeight,
            FontFamily = NativeCssSystemFonts.Resolve(DesktopColorTypography.Family, FontWeight.Bold),
            Foreground = Brush(fromInspector ? "#000000" : "#222E3D"), TextWrapping = TextWrapping.Wrap
        };
        var description = new NativeCssTextBlock
        {
            Text = fromInspector
                ? $"将同时删除 {descendants} 个子图层，此操作可以撤销。"
                : $"此容器包含 {descendants} 个子图层，删除后仍可通过撤销恢复。",
            FontSize = 12, LineHeight = 18, FontFamily = DesktopColorTypography.Family, Foreground = Brush("#687587"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 14)
        };
        var cancel = Command("取消", Brush("#5C5A85"), Brushes.White);
        var delete = Command("删除", Brushes.Transparent, Brushes.Black);
        Commands = [cancel, delete];
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 7, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancel, delete }
        };
        Children.Add(heading);
        Children.Add(description);
        Children.Add(actions);
        cancel.Click += (_, _) => Completed?.Invoke(false);
        delete.Click += (_, _) => Completed?.Invoke(true);
    }

    private static Button Command(string text, IBrush background, IBrush foreground)
    {
        var label = new NativeCssTextBlock
        {
            Text = text, FontFamily = DesktopColorTypography.Family, FontSize = 12, FontWeight = FontWeight.Medium,
            LineHeight = 16, LetterSpacing = 15d / 14, Padding = new Thickness(0, 0, 15d / 14, 0),
            Foreground = foreground, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
        var button = new Button
        {
            Content = label, Background = background, Foreground = foreground, Height = 28, MinHeight = 0, MinWidth = 50,
            BorderThickness = default, CornerRadius = new CornerRadius(4), Padding = new Thickness(12.4375, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "color-action" }
        };
        AutomationProperties.SetName(button, text);
        return button;
    }

    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
}
