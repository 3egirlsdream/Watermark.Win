using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed class GalleryDestinationDialog : DesktopModalDialog<PhotoGallery>
{
    public GalleryDestinationDialog(Window owner, Control background, PhotoGallery[] galleries)
        : this(owner, background, galleries, new StackPanel { Margin = new Thickness(16), Spacing = 14 }) { }

    private GalleryDestinationDialog(Window owner, Control background, PhotoGallery[] galleries, StackPanel form)
        : base(owner, background, form, 390, "gallery-destination", "选择导入图库", false, () => { }, () => Task.CompletedTask)
    {
        var label = new TextBlock
        {
            Text = "选择要导入的目标图库",
            FontSize = 12,
            FontWeight = global::Avalonia.Media.FontWeight.Medium,
            Foreground = StudioTheme.InkSecondary
        };
        var choice = new NativeSelect { ItemsSource = galleries, PlaceholderText = "选择图库…" };
        AutomationProperties.SetName(choice, "目标图库");
        var cancel = FKDialogChrome.CreateActionButton("取消", "secondary", RequestClose);
        var select = FKDialogChrome.CreateActionButton("选择", "primary", () => Complete(choice.SelectedItem as PhotoGallery));
        select.IsEnabled = false;
        choice.SelectionChanged += (_, _) => select.IsEnabled = choice.SelectedItem is PhotoGallery;
        form.Children.Add(new StackPanel { Spacing = 6, Children = { label, choice } });
        form.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Children = { cancel, select } });
    }
}
