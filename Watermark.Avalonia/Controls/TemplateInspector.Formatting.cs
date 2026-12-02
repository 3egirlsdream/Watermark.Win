using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateInspector
{
    private void TextStyleButtons(WMText text)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8, UseLayoutRounding = false };
        var current = CurrentContext();
        Add("粗体", "text-b", text.IsBold, value => text.IsBold = value, 0);
        Add("斜体", "text-italic", text.IsItalic, value => text.IsItalic = value, 1);
        AddField(row, "文字样式");
        void Add(string label, string icon, bool value, Action<bool> set, int column)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = MobileStyle ? 7 : 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(new PhosphorIcon(icon) { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            var button = new ToggleButton { Content = content, IsChecked = value, MinWidth = 0, Height = MobileStyle ? 40 : 34, MinHeight = MobileStyle ? 40 : 34,
                Padding = new Thickness(MobileStyle ? 10 : 8, 0), CornerRadius = new CornerRadius(MobileStyle ? 9 : 8), FontSize = MobileStyle ? 13 : 12, FontWeight = (FontWeight)720,
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { "inspector-text-style" } };
            AutomationProperties.SetName(button, label); ToolTip.SetTip(button, label); Grid.SetColumn(button, column); row.Children.Add(button);
            button.IsCheckedChanged += (_, _) => { if (current()) Write(label, () => set(button.IsChecked == true), refresh: true); };
        }
    }
}
