using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

internal sealed class DesktopConfirmDialog : DesktopModalDialog<bool>
{
    private static readonly FontFamily Typeface = new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#DE000000"));
    private static readonly BoxShadows DialogShadow = BoxShadows.Parse("0 11 15 -7 #33000000, 0 24 38 3 #24000000, 0 9 46 8 #1F000000");
    private static readonly BoxShadows ButtonShadow = BoxShadows.Parse("0 3 1 -2 #33000000, 0 2 2 0 #24000000, 0 1 5 0 #1F000000");

    public DesktopConfirmDialog(Window owner, Control background, string title, string message, bool warning)
        : this(owner, background, title, Build(title, message, warning))
    {
    }

    private DesktopConfirmDialog(Window owner, Control background, string title, (ScrollViewer Content, Button Cancel, Button Confirm) form)
        : base(owner, background, form.Content, 420, "desktop-confirm", title, true, () => { }, () => Task.CompletedTask)
    {
        Frame.Background = Brushes.White;
        Frame.CornerRadius = new CornerRadius(4);
        Frame.BoxShadow = DialogShadow;
        form.Cancel.Click += (_, _) => Complete(false);
        form.Confirm.Click += (_, _) => Complete(true);
        CycleButtonFocus([form.Cancel, form.Confirm]);
    }

    private static (ScrollViewer Content, Button Cancel, Button Confirm) Build(string title, string message, bool warning)
    {
        var accent = new SolidColorBrush(Color.Parse(warning ? "#FB8C00" : "#2196F3"));
        var icon = WithId(new PhosphorIcon(warning ? "warning-circle" : "info")
        {
            Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center
        }, "icon");
        TextElement.SetForeground(icon, accent);
        var heading = WithId(Text(title, 20, 32, FontWeight.Medium, Ink), "title");
        heading.LetterSpacing = .25;
        heading.TextWrapping = TextWrapping.Wrap;
        var header = WithId(new Grid
        {
            ColumnDefinitions = new("24,*"), ColumnSpacing = 8,
            Margin = new Thickness(24, 16, 24, 10), Children = { icon, heading }
        }, "header");
        Grid.SetColumn(heading, 1);

        var body = WithId(Text(message, 14, 22, FontWeight.Normal, Ink), "message");
        body.Margin = new Thickness(24, 0);
        body.TextWrapping = TextWrapping.Wrap;
        var cancel = Action("取消", "cancel", Brushes.Transparent, Ink);
        var confirm = Action("确定", "accept", accent, Brushes.White);
        var footer = WithId(new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Margin = new Thickness(16, 8),
            Children = { cancel, new Border { CornerRadius = new CornerRadius(4), BoxShadow = ButtonShadow, Child = confirm } }
        }, "actions");
        var scroll = new ScrollViewer
        {
            Padding = default, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Children = { header, body, footer } }
        };
        return (scroll, cancel, confirm);
    }

    private static Button Action(string name, string id, IBrush background, IBrush foreground)
    {
        var action = WithId(new Button
        {
            Width = 64, Height = 36, MinWidth = 0, MinHeight = 0, Padding = default,
            BorderThickness = default, CornerRadius = new CornerRadius(4),
            Background = background, Foreground = foreground, Content = name,
            ContentTemplate = new FuncDataTemplate<string>((label, _) =>
            {
                var copy = WithId(Text(label ?? "", 14, 18.5, FontWeight.Medium, foreground), id + "-label");
                copy.Width = 48;
                copy.Height = 18.5;
                copy.TextAlignment = TextAlignment.Center;
                copy.LetterSpacing = 1.25;
                return copy;
            }),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "desktop-confirm-action" }
        }, id);
        AutomationProperties.SetName(action, name);
        return action;
    }

    private static TextBlock Text(string value, double size, double lineHeight, FontWeight weight, IBrush foreground) =>
        new TextBlock
        {
            Text = value, FontFamily = Typeface, FontSize = size, LineHeight = lineHeight,
            FontWeight = weight, Foreground = foreground
        };

    private static T WithId<T>(T control, string id) where T : Control
    {
        AutomationProperties.SetAutomationId(control, "desktop-confirm-" + id);
        return control;
    }
}
