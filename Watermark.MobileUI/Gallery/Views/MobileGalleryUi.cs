using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.MobileUI.Gallery;

internal static class MobileGalleryUi
{
    public static readonly IBrush Immersive = StudioTheme.Brush("#101216");
    public static readonly IBrush PhotoScrim = StudioTheme.Brush("#B316181D");
    public static readonly IBrush DrawerScrim = StudioTheme.Brush("#5C0F1218");

    public static void Surface(Border border, string key = "SurfaceBrush") => Token(border, Border.BackgroundProperty, key);
    public static void Token<T>(StyledElement owner, StyledProperty<T> property, string key) =>
        owner.Bind(property, new DynamicResourceExtension(key));

    public static TextBlock Text(string? text, double size = 14, bool bold = false, IBrush? ink = null)
    {
        var label = new TextBlock
        {
            Text = text, FontSize = size,
            FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        if (ink is null) Token(label, TextBlock.ForegroundProperty, "TextPrimaryBrush");
        else label.Foreground = ink;
        return label;
    }

    public static PhosphorIcon Icon(string icon, double size = 20, IBrush? ink = null)
    {
        var value = new PhosphorIcon(icon) { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        if (ink is null) Token(value, TextElement.ForegroundProperty, "TextPrimaryBrush");
        else TextElement.SetForeground(value, ink);
        return value;
    }

    public static Button Button(string name, Action click, string? icon = null, string? text = null, bool primary = false, IBrush? ink = null)
    {
        var color = primary ? Brushes.White : ink;
        var button = new Button
        {
            MinWidth = 44, MinHeight = 44, Padding = new Thickness(text is not null || icon is null ? 9 : 0, 0),
            BorderThickness = new(0), CornerRadius = new(18), HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = primary ? StudioTheme.Accent : Brushes.Transparent,
            Content = icon is null ? Text(text ?? name, 13, primary, color) :
                text is null ? Icon(icon, 20, color) : Row(6, Icon(icon, 18, color), Text(text, 13, primary, color))
        };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    public static StackPanel Row(double spacing, params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        row.Children.AddRange(controls);
        return row;
    }

    public static StackPanel Column(double spacing, params Control[] controls)
    {
        var column = new StackPanel { Spacing = spacing };
        column.Children.AddRange(controls);
        return column;
    }

    public static ScrollViewer Scroll(Control content) => new()
    {
        Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };

    public static Grid Bar(Control left, Control middle, Control right, double height)
    {
        var bar = new Grid { Height = height, ColumnDefinitions = new("Auto,*,Auto") };
        bar.Children.Add(left);
        Grid.SetColumn(middle, 1); bar.Children.Add(middle);
        Grid.SetColumn(right, 2); bar.Children.Add(right);
        return bar;
    }

    public static NativeSelect Select(string name, IEnumerable<string> values, int index = 0)
    {
        var select = new NativeSelect
        {
            TouchStyle = true, Height = 44, MinHeight = 44, MinWidth = 44,
            ItemsSource = values.ToArray(), SelectedIndex = index
        };
        select.ActualThemeVariantChanged += (_, _) => select.Dark = select.ActualThemeVariant == global::Avalonia.Styling.ThemeVariant.Dark;
        AutomationProperties.SetName(select, name);
        return select;
    }

    public static Border Dot(bool online) => new()
    {
        Width = 7, Height = 7, CornerRadius = new(4), VerticalAlignment = VerticalAlignment.Center,
        Background = online ? StudioTheme.Success : StudioTheme.BorderStrong
    };

    public static Border CheckMark(int index)
    {
        var mark = new Border
        {
            Width = 22, Height = 22, CornerRadius = new(11), BorderThickness = new(index > 0 ? 0 : 1.5),
            BorderBrush = Brushes.White, Background = index > 0 ? StudioTheme.Accent : PhotoScrim
        };
        if (index > 0)
        {
            var label = Text(index.ToString(), 11, true, Brushes.White);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            mark.Child = label;
        }
        return mark;
    }

    public static StackPanel Sheet(string title, params Control[] controls)
    {
        var panel = Column(10, Text(title, 19, true));
        panel.Margin = new Thickness(16);
        panel.Children.AddRange(controls);
        return panel;
    }
}
