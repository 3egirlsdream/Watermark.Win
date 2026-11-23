using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly TextBlock modeSubtitle = new() { Text = "统一海报模板", FontSize = 11, LineHeight = 12.1, Foreground = Brush("#7B8492") };
    private readonly Button history;
    private readonly ContextMenu historyMenu = new() { MinWidth = 220, Placement = PlacementMode.BottomEdgeAlignedLeft };
    private WMWorkspaceState? historySnapshot;

    private Button ToolbarCommand(string icon, string label, Func<Task> command, bool iconOnly = false)
    {
        var button = Command(icon, label, command);
        button.Height = button.MinHeight = 30; button.MinWidth = 0;
        button.Padding = new(9, 0); button.CornerRadius = new(7);
        button.FontSize = 12; button.FontWeight = (FontWeight)680; button.Foreground = Brush("#334155");
        button.VerticalAlignment = VerticalAlignment.Center;
        var symbol = new PhosphorIcon(icon) { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        if (iconOnly) { button.Content = symbol; ToolTip.SetTip(button, label); }
        else
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(symbol); content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }); button.Content = content;
        }
        return button;
    }

    private bool CanSelectHistory(WMWorkspaceState state) => initialized && !closed && !closing && !recovering && !editingApplied
        && state.Recovery is null && state.History.Count > 0 && state.Activity != WMWorkspaceActivity.Loading
        && state.TransientEditMode != WMWorkspaceMode.Crop && !appliedSession.IsCommitting
        && !state.MultiFrameTool.IsBusy && !state.CollageTool.IsBusy && !state.ExportTool.IsBusy;

    private void RefreshHistory(WMWorkspaceState state)
    {
        history.IsEnabled = CanSelectHistory(state);
        if (historyMenu.IsOpen && (!history.IsEnabled || historySnapshot is not { } snapshot || snapshot.SessionGeneration != state.SessionGeneration
            || !snapshot.History.SequenceEqual(state.History))) historyMenu.Close();
    }

    private Task ShowHistoryAsync()
    {
        if (BuildHistoryMenu()) historyMenu.Open(history);
        return Task.CompletedTask;
    }

    private bool BuildHistoryMenu()
    {
        var state = host.Controller.State;
        if (!CanSelectHistory(state)) return false;
        historySnapshot = state; historyMenu.Items.Clear();
        historyMenu.FontFamily = FontFamily; historyMenu.Foreground = Brush("#334155");
        foreach (var entry in state.History.Reverse())
        {
            var copy = new StackPanel { Spacing = 2 };
            copy.Children.Add(new TextBlock { Text = entry.Label, FontSize = 12 });
            copy.Children.Add(new TextBlock { Text = entry.IsApplied ? entry.CreatedAtUtc.ToLocalTime().ToString("HH:mm:ss") : "已撤销", FontSize = 11, Foreground = Brush("#7B8492") });
            var item = new MenuItem { Header = copy, Icon = new PhosphorIcon(entry.IsApplied ? "check-circle" : "clock-counter-clockwise") { Width = 18, Height = 18 } };
            AutomationProperties.SetName(item, entry.Label);
            item.Click += async (_, _) => await RunAsync(() => SelectHistoryAsync(state, entry));
            historyMenu.Items.Add(item);
        }
        return true;
    }

    private async Task SelectHistoryAsync(WMWorkspaceState snapshot, WMWorkspaceHistoryItem entry)
    {
        bool Current()
        {
            var state = host.Controller.State;
            return CanSelectHistory(state) && state.SessionGeneration == snapshot.SessionGeneration && state.SessionId == snapshot.SessionId
                && state.History.Any(value => value.TransactionId == entry.TransactionId && value.Cursor == entry.Cursor);
        }
        if (!Current()) return;
        // Drain the same inline editor preview before moving the durable cursor;
        // a late template draft must never overwrite the selected history state.
        await appliedSession.StopPendingPreviewAsync();
        if (!Current()) return;
        appliedSession.Reset();
        await host.Controller.SetHistoryCursorAsync(entry.Cursor);
    }
}
