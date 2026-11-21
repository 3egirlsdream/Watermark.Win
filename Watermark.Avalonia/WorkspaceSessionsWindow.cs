using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Only selects a durable session; the shared controller owns opening and recovery.</summary>
public sealed class WorkspaceSessionsWindow : Window
{
    public WorkspaceSessionsWindow(IReadOnlyList<WMWorkspaceSession> sessions, string? currentSessionId)
        : this(sessions.Select(session => WMWorkspaceRecentEntry.FromResult(session.Id, WMWorkspaceOpenResult.Opened(session), session.UpdatedAtUtc)).ToArray(), currentSessionId) { }

    public WorkspaceSessionsWindow(IReadOnlyList<WMWorkspaceRecentEntry> sessions, string? currentSessionId)
    {
        Title = "最近工作台"; Width = 620; Height = 450; MinWidth = 480; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(20), RowSpacing = 16 };
        root.Children.Add(new TextBlock { Text = "最近工作台", FontSize = 18, FontWeight = FontWeight.SemiBold });
        var list = new ListBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(list, "最近工作台列表");
        foreach (var session in sessions)
        {
            var title = session.DisplayName;
            var content = new StackPanel { Spacing = 6, Margin = new Thickness(8) };
            content.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            content.Children.Add(new TextBlock { Text = $"{session.MediaCount} 张图片 · {session.UpdatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}" +
                (session.Id == currentSessionId ? " · 当前工作台" : ""), Foreground = Brushes.SlateGray });
            if (session.RequiresRecovery) content.Children.Add(new TextBlock { Text = session.Status switch
            {
                WMWorkspaceOpenStatus.MissingMedia => "需要恢复 · 部分素材或稳定产物缺失",
                WMWorkspaceOpenStatus.MissingTemplateResource => "需要恢复 · 模板资源快照缺失",
                WMWorkspaceOpenStatus.UnsupportedVersion => "需要升级应用后打开",
                WMWorkspaceOpenStatus.CorruptManifest => "需要恢复 · 会话清单损坏",
                _ => "已从备份恢复"
            }, Foreground = Brushes.Firebrick, FontSize = 11 });
            var item = new ListBoxItem { Content = content, Tag = session.Id, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(item, title); list.Items.Add(item);
        }
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        Grid.SetRow(list, 1); root.Children.Add(list);
        if (sessions.Count == 0)
        {
            var empty = new TextBlock { Text = "暂无最近工作台", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.SlateGray };
            Grid.SetRow(empty, 1); root.Children.Add(empty);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var cancel = new Button { Content = "取消" }; cancel.Click += (_, _) => Close((string?)null);
        var open = new Button { Content = "打开", IsEnabled = list.SelectedItem is not null };
        void OpenSelected() { if (list.SelectedItem is ListBoxItem { Tag: string id }) Close(id); }
        list.SelectionChanged += (_, _) => open.IsEnabled = list.SelectedItem is not null;
        list.DoubleTapped += (_, _) => OpenSelected();
        open.Click += (_, _) => OpenSelected();
        buttons.Children.Add(cancel); buttons.Children.Add(open); Grid.SetRow(buttons, 2); root.Children.Add(buttons);
        KeyDown += (_, e) => { if (e.Key == global::Avalonia.Input.Key.Escape) { Close((string?)null); e.Handled = true; } };
        Content = root;
    }
}
