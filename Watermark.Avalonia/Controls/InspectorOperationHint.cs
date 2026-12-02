using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

public sealed class InspectorOperationHint : Border
{
    public InspectorOperationHint(string message)
    {
        Classes.Add("inspector-operation-hint"); Background = new SolidColorBrush(Color.Parse("#F1F3F6"));
        CornerRadius = new CornerRadius(8); Padding = new Thickness(10, 9);
        Child = new TextBlock { Text = message, FontSize = 11, LineHeight = 15.95, Foreground = new SolidColorBrush(Color.Parse("#6E7A89")), TextWrapping = TextWrapping.Wrap };
    }
}
