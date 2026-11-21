using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

public sealed class WorkspaceRecoveryControls : Border
{
    private WMWorkspaceOpenResult? shown;
    private readonly StackPanel body = new() { Spacing = 8 };
    public event Action<WMWorkspaceRecoveryRequest>? RecoveryRequested;
    public WorkspaceRecoveryControls()
    {
        MaxWidth = 520; Margin = new Thickness(20); Padding = new Thickness(22); CornerRadius = new CornerRadius(16);
        HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Center;
        Background = Brushes.White; BorderBrush = Brush("#29DC2626"); BorderThickness = new Thickness(1);
        BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 18, Blur = 44, Color = Color.Parse("#1F0F172A") });
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("48,*"), ColumnSpacing = 14 };
        var icon = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(14), Background = Brush("#FFF1F2"), VerticalAlignment = VerticalAlignment.Top,
            Child = new PhosphorIcon("clock-counter-clockwise") { Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(icon, Brush("#BE123C")); content.Children.Add(icon);
        Grid.SetColumn(body, 1); content.Children.Add(body); Child = new ScrollViewer { Content = content, MaxHeight = 600 };
        AutomationProperties.SetName(this, "需要恢复工作台"); IsVisible = false;
    }
    public void Present(WMWorkspaceOpenResult? result, bool busy)
    {
        IsVisible = result is not null;
        if (ReferenceEquals(shown, result)) { IsEnabled = !busy; return; }
        shown = result; IsEnabled = !busy; body.Children.Clear();
        if (result is null) return;
        body.Children.Add(new TextBlock { Text = "需要恢复工作台", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = Brush("#172033") });
        foreach (var issue in result.Issues)
        {
            body.Children.Add(Message(issue.Message));
            var actions = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var action in issue.AvailableActions)
            {
                var danger = action == WMWorkspaceRecoveryAction.DiscardSession;
                var button = new Button { Content = ActionLabel(action), MinHeight = 44, Padding = new Thickness(14, 0), Margin = new Thickness(0, 0, 8, 8),
                    Background = Brush(danger ? "#FFF1F2" : "#EFF6FF"), Foreground = Brush(danger ? "#BE123C" : "#155FCF"),
                    BorderBrush = Brush(danger ? "#2EDC2626" : "#2E155FCF"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                    FontWeight = FontWeight.SemiBold, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(button, ActionLabel(action));
                button.Click += (_, _) => RecoveryRequested?.Invoke(new(action, issue.AffectedIds.ToArray())); actions.Children.Add(button);
            }
            body.Children.Add(actions);
        }
        if (result.Issues.Count == 0) body.Children.Add(Message(result.Status switch
        {
            WMWorkspaceOpenStatus.Missing => "会话已过期或不存在。",
            WMWorkspaceOpenStatus.UnsupportedVersion => "该会话由更新版本创建，请升级应用后再打开。",
            WMWorkspaceOpenStatus.CorruptManifest => "会话清单已损坏，且没有可用备份。",
            _ => "当前会话无法自动恢复。"
        }));
    }
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private static TextBlock Message(string message) => new() { Text = message, Foreground = Brush("#687386"), TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
    public static string ActionLabel(WMWorkspaceRecoveryAction action) => action switch
    {
        WMWorkspaceRecoveryAction.RestoreBackup => "恢复上次备份",
        WMWorkspaceRecoveryAction.RemoveAffectedMedia => "移除缺失素材并继续",
        WMWorkspaceRecoveryAction.RemoveTemplateOperation => "移除缺失模板效果并继续",
        WMWorkspaceRecoveryAction.DiscardSession => "放弃这个会话",
        _ => "继续"
    };
}
