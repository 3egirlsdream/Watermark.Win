using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

/// <summary>Migrated from MacExplorer/FKFinder Views/Dialogs/ConfirmDialog.cs with 44px dialog titlebar.</summary>
internal sealed class DesktopConfirmDialog : DesktopModalDialog<bool>
{
    public DesktopConfirmDialog(Window owner, Control background, string title, string message, bool warning)
        : this(owner, background, title, Build(message, warning))
    {
    }

    private DesktopConfirmDialog(Window owner, Control background, string title, (ScrollViewer Content, Button Cancel, Button Confirm) form)
        : base(owner, background, form.Content, 420, "desktop-confirm", title, true, () => { }, () => Task.CompletedTask)
    {
        form.Cancel.Click += (_, _) => Complete(false);
        form.Confirm.Click += (_, _) => Complete(true);
        CycleButtonFocus([form.Cancel, form.Confirm]);
    }

    private static (ScrollViewer Content, Button Cancel, Button Confirm) Build(string message, bool warning)
    {
        var body = WithId(new TextBlock
        {
            Text = message,
            Classes = { "settings-description" },
            FontSize = 13,
            LineHeight = 20,
            Foreground = StudioTheme.InkSecondary,
            TextWrapping = TextWrapping.Wrap
        }, "message");

        var cancel = WithId(FKDialogChrome.CreateActionButton("取消", "secondary", isCancel: true), "cancel");
        var confirm = WithId(FKDialogChrome.CreateActionButton("确定", warning ? "danger" : "primary", isDefault: true), "accept");

        var footer = WithId(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancel, confirm }
        }, "actions");

        var card = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 16,
            Children = { body, footer }
        };

        var scroll = new ScrollViewer
        {
            Padding = default,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = card
        };
        return (scroll, cancel, confirm);
    }

    private static T WithId<T>(T control, string id) where T : Control
    {
        AutomationProperties.SetAutomationId(control, "desktop-confirm-" + id);
        return control;
    }
}
