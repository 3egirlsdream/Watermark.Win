using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly TextBlock modeTitle = new NativeCssTextBlock { Text = "水印模板", FontWeight = FontWeight.SemiBold, FontSize = 13,
        LineHeight = 16, Foreground = StudioTheme.InkPrimary };
    private readonly TextBlock modeSubtitle = new NativeCssTextBlock { Text = "照片水印与海报", FontSize = 10,
        LineHeight = 13, Foreground = StudioTheme.InkMuted };

    private Button ToolbarCommand(string icon, string label, Func<Task> command, bool primary = false)
    {
        var button = Command(icon, label, command);
        button.Classes.Add("workspace-toolbar-button");
        button.Height = button.MinHeight = 30;
        button.MinWidth = 54;
        button.Padding = new(11, 0);
        button.CornerRadius = new(7);
        button.FontSize = 12;
        button.FontWeight = primary ? FontWeight.SemiBold : FontWeight.Medium;
        button.Foreground = primary ? Brushes.White : StudioTheme.InkPrimary;
        button.Background = primary ? StudioTheme.Accent : Brushes.Transparent;
        button.VerticalAlignment = VerticalAlignment.Center;
        if (!primary) button.Classes.Add("workspace-toolbar-plain");
        var symbol = new PhosphorIcon(icon)
        {
            Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, DisabledForeground = button.Foreground
        };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(symbol);
        var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(caption);
        button.Content = content;
        return button;
    }

    private bool CanUseMediaCommands(WMWorkspaceState state) =>
        initialized && !closed && !closing && !recovering && !editingApplied && state.Recovery is null
        && state.CurrentMediaId is not null
        && !appliedSession.IsBusy && !appliedLayers.IsBusy && appliedAssetEditor is null;

    private async Task TogglePinnedComparisonAsync()
    {
        var state = host.Controller.State;
        if (!CanUseMediaCommands(state)) return;
        var requested = !state.IsComparingOriginal;
        previewPane.EndComparison();
        await host.Controller.SetCompareOriginalAsync(requested);
    }

    private Task RemoveSelectedMediaAsync()
    {
        var state = host.Controller.State;
        return CanUseMediaCommands(state)
            ? host.Controller.RemoveMediaAsync(state.Media.Where(media => media.IsSelected).Select(media => media.Id).ToArray())
            : Task.CompletedTask;
    }
}
