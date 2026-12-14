using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private Button ToolbarCommand(string icon, string label, Func<Task> command, bool primary = false)
    {
        var button = Command(icon, label, command);
        button.Classes.Clear();
        button.Classes.Add(primary ? "primary" : "ghost");
        button.Classes.Add("compact");
        button.Height = button.MinHeight = 28;
        button.MinWidth = primary ? 64 : 54;
        button.Padding = new Thickness(10, 0);
        button.CornerRadius = StudioTheme.RadiusInteraction;
        button.FontSize = 12;
        button.FontWeight = primary ? FontWeight.SemiBold : FontWeight.Medium;
        button.VerticalAlignment = VerticalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;

        var symbol = new PhosphorIcon(icon)
        {
            Width = 14,
            Height = 14,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (primary) TextElement.SetForeground(symbol, Brushes.White);

        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(symbol);
        content.Children.Add(new TextBlock { Text = label, LineHeight = 16, VerticalAlignment = VerticalAlignment.Center });
        button.Content = content;
        AutomationProperties.SetName(button, label);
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
        if (ShowingGalleryFiles) return RemoveGalleryFilesAsync(checkedPaths.Where(mediaPane.InFilter).ToArray());
        var state = host.Controller.State;
        return CanUseMediaCommands(state)
            ? host.Controller.RemoveMediaAsync(state.Media.Where(media => media.IsSelected && mediaPane.InFilter(media.Id)).Select(media => media.Id).ToArray())
            : Task.CompletedTask;
    }
}
