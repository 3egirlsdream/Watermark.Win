using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly TextBlock modeSubtitle = new() { Text = "统一海报模板", FontSize = 11, LineHeight = 12.1, Foreground = Brush("#7B8492") };
    private readonly Button history;
    private readonly ContextMenu historyMenu = CreateHistoryMenu();
    private WMWorkspaceState? historySnapshot;
    private const double HistoryMenuWidth = 220;
    private const double HistoryRowHeight = 50;

    private static ContextMenu CreateHistoryMenu()
    {
        var menu = new ContextMenu
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft, UseLayoutRounding = false,
            WindowManagerAddShadowHint = false,
            Template = new FuncControlTemplate<ContextMenu>((control, names) => BuildToolbarMenuPanel(control, names, "desktop-history-menu-panel"))
        };
        menu.Resources["MenuFlyoutItemBackgroundPointerOver"] = Brush("#0A000000");
        menu.Resources["MenuIconPresenterMargin"] = new Thickness(0, 8, 32, 0);
        menu.Resources["MenuInputGestureTextMargin"] = default(Thickness);
        menu.Styles.Add(new Style(selector => selector.OfType<MenuItem>().Template().OfType<ContentControl>().Name("PART_IconPresenter"))
        {
            Setters =
            {
                new Setter(WidthProperty, 24d),
                new Setter(HeightProperty, 24d),
                new Setter(VerticalAlignmentProperty, VerticalAlignment.Top)
            }
        });
        return menu;
    }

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
        historyMenu.FontFamily = FontFamily;
        SizeToolbarMenu(historyMenu, HistoryMenuWidth, state.History.Count * HistoryRowHeight);
        if (history.TranslatePoint(new Point(0, history.Bounds.Height), this) is { } bottomLeft)
        {
            historyMenu.HorizontalOffset = -ToolbarMenuShadowInsets.Left;
            historyMenu.VerticalOffset = ToolbarMenuTop - bottomLeft.Y - ToolbarMenuShadowInsets.Top;
        }
        foreach (var entry in state.History.Reverse())
        {
            var copy = new StackPanel { Spacing = 2 };
            copy.Children.Add(HistoryText(entry.Label, .87));
            copy.Children.Add(HistoryText(entry.IsApplied ? entry.CreatedAtUtc.ToLocalTime().ToString("HH:mm:ss") : "已撤销", .87 * .6));
            var icon = new PhosphorIcon(entry.IsApplied ? "check-circle" : "clock-counter-clockwise") { Width = 24, Height = 24 };
            TextElement.SetForeground(icon, Brush("#DE000000"));
            var item = new MenuItem
            {
                Header = copy, Icon = icon, Height = HistoryRowHeight, Padding = new Thickness(16, 0), CornerRadius = default
            };
            AutomationProperties.SetName(item, entry.Label);
            item.Click += async (_, _) => await RunAsync(() => SelectHistoryAsync(state, entry));
            historyMenu.Items.Add(item);
        }
        return true;
    }

    private static TextBlock HistoryText(string text, double opacity) =>
        new() { Text = text, FontSize = 13, FontWeight = FontWeight.Medium, LineHeight = 16, Height = 16,
            Foreground = Brushes.Black, Opacity = opacity, TextTrimming = TextTrimming.CharacterEllipsis };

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
