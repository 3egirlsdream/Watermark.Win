using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

/// <summary>FKFinder-styled update notification dialog window.</summary>
internal sealed class DesktopStartupUpdateWindow : DesktopDialogWindow
{
    public DesktopStartupUpdateWindow(string version, string releaseNotes)
    {
        Title = "软件更新";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        MinWidth = 340;
        MaxHeight = 520;

        var heading = new TextBlock
        {
            Text = $"发现新版本 V{version}",
            Classes = { "heading" }
        };
        AutomationProperties.SetAutomationId(heading, "startup-update-version");

        var copy = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(releaseNotes) ? "包含体验优化与问题修复。" : releaseNotes,
            Classes = { "body" },
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(copy, "startup-update-notes");

        var scroll = new ScrollViewer
        {
            Content = copy,
            MaxHeight = 240,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetAutomationId(scroll, "startup-update-scroll");

        var notesBox = new Border
        {
            Classes = { "settings-group" },
            Padding = new Thickness(14, 12),
            Child = scroll
        };

        var defer = FKDialogChrome.CreateActionButton("下次再说", "secondary", () => Close(false), isCancel: true);
        var accept = FKDialogChrome.CreateActionButton("立即查看", "primary", () => Close(true), isDefault: true);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { defer, accept }
        };

        var root = new StackPanel
        {
            Margin = new Thickness(18, 10, 18, 18),
            Spacing = 12,
            Children = { heading, notesBox, actions }
        };
        AutomationProperties.SetAutomationId(root, "startup-update-frame");
        Content = root;
        Opened += (_, _) => accept.Focus();
    }
}
