using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed class GalleryNameDialog : DesktopModalDialog<string>
{
    public GalleryNameDialog(Window owner, Control background, string title, string initial)
        : this(owner, background, title, new StackPanel { Margin = new Thickness(16), Spacing = 14 }, initial) { }

    private GalleryNameDialog(Window owner, Control background, string title, StackPanel form, string initial)
        : base(owner, background, form, 390, "gallery-name", title, false, () => { }, () => Task.CompletedTask)
    {
        var name = new TextBox { Text = initial, Watermark = "名称" };
        AutomationProperties.SetName(name, "名称");
        var cancel = FKDialogChrome.CreateActionButton("取消", "secondary", RequestClose);
        var save = FKDialogChrome.CreateActionButton("确定", "primary", Save);
        form.Children.Add(name);
        form.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, save } });
        name.TextChanged += (_, _) => save.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
        save.IsEnabled = !string.IsNullOrWhiteSpace(initial);
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter && save.IsEnabled) { e.Handled = true; Save(); } };
        name.AttachedToVisualTree += (_, _) => global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        { if (IsOpen) { name.Focus(); name.SelectAll(); } });
        CycleFocus(() => [name, cancel, save]);
        void Save() { if (!string.IsNullOrWhiteSpace(name.Text)) Complete(name.Text.Trim()); }
    }
}
