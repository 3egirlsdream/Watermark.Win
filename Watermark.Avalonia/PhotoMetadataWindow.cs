using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Reads the imported artifact's metadata snapshot; never opens or decodes the photo.</summary>
public sealed class PhotoMetadataWindow : Window
{
    public PhotoMetadataWindow(WMWorkspaceMedia media)
    {
        Title = "照片信息 · " + media.DisplayName; Width = 640; Height = 580; MinWidth = 360; MinHeight = 260;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Background = Brushes.White };
        var title = new TextBlock { Text = media.DisplayName, FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new Thickness(20, 16), TextTrimming = TextTrimming.CharacterEllipsis };
        root.Children.Add(title);
        var fields = new StackPanel { Spacing = 12, Margin = new Thickness(20, 0, 20, 16) };
        var values = new Dictionary<string, string>(media.Artifact.Exif, StringComparer.Ordinal);
        if (values.Count == 0 && media.Artifact.Metadata is { } metadata) values = metadata.ToExifDictionary();
        foreach (var (key, value) in values.OrderBy(pair => pair.Key, StringComparer.CurrentCulture))
        {
            var entry = new StackPanel { Spacing = 4 }; entry.Children.Add(new TextBlock { Text = key, FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#64748B")) });
            var field = new TextBox { Text = value, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontSize = 12, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 4), Background = Brushes.Transparent };
            AutomationProperties.SetName(field, key); entry.Children.Add(field); fields.Children.Add(entry);
        }
        if (values.Count == 0) fields.Children.Add(new TextBlock { Text = "这张照片没有可用的 EXIF 信息", FontSize = 12, Foreground = Brushes.SlateGray, Margin = new Thickness(0, 18) });
        var scroll = new ScrollViewer { Content = fields, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }; Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        var close = new Button { Content = "关闭", Width = 76, Height = 32, MinHeight = 32, Margin = new Thickness(16, 10), HorizontalAlignment = HorizontalAlignment.Right, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        close.Click += (_, _) => Close(); AutomationProperties.SetName(close, "关闭照片信息"); Grid.SetRow(close, 2); root.Children.Add(close);
        Content = root; KeyDown += (_, args) => { if (args.Key == Key.Escape) { args.Handled = true; Close(); } }; Opened += (_, _) => close.Focus();
    }
}
