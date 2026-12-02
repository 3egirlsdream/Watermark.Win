using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed class GalleryNameDialog : DesktopModalDialog<string>
{
    public GalleryNameDialog(Window owner, Control background, string title, string initial, Control? folders = null)
        : this(owner, background, title, new StackPanel { Margin = new Thickness(16), Spacing = 14 }, initial, folders) { }

    private GalleryNameDialog(Window owner, Control background, string title, StackPanel form, string initial, Control? folders)
        : base(owner, background, form, folders is null ? 390 : 500, "gallery-name", title, false, () => { }, () => Task.CompletedTask)
    {
        var label = new TextBlock
        {
            Text = "名称",
            FontSize = 12,
            FontWeight = global::Avalonia.Media.FontWeight.Medium,
            Foreground = StudioTheme.InkSecondary
        };
        var name = new TextBox { Text = initial, Watermark = "输入名称…" };
        AutomationProperties.SetName(name, "名称");
        var cancel = FKDialogChrome.CreateActionButton("取消", "secondary", RequestClose);
        var save = FKDialogChrome.CreateActionButton("确定", "primary", Save);
        form.Children.Add(new StackPanel { Spacing = 6, Children = { label, name } });
        if (folders is not null) form.Children.Add(folders);
        form.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, save } });
        name.TextChanged += (_, _) => save.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
        save.IsEnabled = !string.IsNullOrWhiteSpace(initial);
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter && save.IsEnabled) { e.Handled = true; Save(); } };
        name.AttachedToVisualTree += (_, _) => global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        { if (IsOpen) { name.Focus(); name.SelectAll(); } });
        if (folders is null) CycleFocus(() => [name, cancel, save]);
        void Save() { if (!string.IsNullOrWhiteSpace(name.Text)) Complete(name.Text.Trim()); }
    }
}
