using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

internal sealed class DesktopAboutDialog : DesktopModalDialog<bool>
{
    public DesktopAboutDialog(Window owner, Control background, string version)
        : this(owner, background, Build(version))
    {
    }

    private DesktopAboutDialog(Window owner, Control background, (Control Content, Button Close) form)
        : base(owner, background, form.Content, 360, "desktop-about", "关于 Litograph", true, () => { }, () => Task.CompletedTask)
    {
        form.Close.Click += (_, _) => Complete(true);
        CycleButtonFocus([form.Close]);
    }

    public void KeepFocus()
    {
        if (IsOpen && !IsKeyboardFocusWithin) Frame.Focus();
    }

    private static (Control Content, Button Close) Build(string version)
    {
        var title = new TextBlock
        {
            Text = "Litograph",
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkPrimary,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var subtitle = new TextBlock
        {
            Text = OperatingSystem.IsWindows() ? "水印模板设计与批量影像工作台" : "轻影 · 水印模板设计与批量影像工作台",
            FontSize = 12.5,
            Foreground = StudioTheme.InkSecondary,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center
        };
        var versionLabel = new TextBlock
        {
            Text = $"版本 {version}",
            FontSize = 12,
            Foreground = StudioTheme.InkSecondary,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        AutomationProperties.SetAutomationId(versionLabel, "desktop-about-version");

        var copyright = new TextBlock
        {
            Text = OperatingSystem.IsWindows() ? "Litograph © 2024" : "轻影 Litograph © 2024",
            FontSize = 11.5,
            Foreground = StudioTheme.InkMuted,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var close = FKDialogChrome.CreateActionButton("确定", "primary", isDefault: true, isCancel: true);
        AutomationProperties.SetAutomationId(close, "desktop-about-close");

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
            Children = { close }
        };

        var card = new StackPanel
        {
            Margin = new Thickness(20, 18, 20, 18),
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Children = { title, subtitle, versionLabel, copyright, footer }
        };

        return (card, close);
    }
}
