using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Only selects a durable session; the shared controller owns opening and recovery.</summary>
public sealed class WorkspaceSessionsWindow : Window
{
    private readonly IReadOnlyList<WMWorkspaceRecentEntry> sessions;
    private readonly string? currentSessionId;
    private readonly SessionDialog overlay;

    public WorkspaceSessionsWindow(IReadOnlyList<WMWorkspaceSession> sessions, string? currentSessionId)
        : this(sessions.Select(session => WMWorkspaceRecentEntry.FromResult(session.Id, WMWorkspaceOpenResult.Opened(session), session.UpdatedAtUtc)).ToArray(), currentSessionId)
    {
    }

    public WorkspaceSessionsWindow(IReadOnlyList<WMWorkspaceRecentEntry> sessions, string? currentSessionId)
    {
        this.sessions = sessions;
        this.currentSessionId = currentSessionId;
        Title = "最近工作台";
        Width = 620;
        Height = 450;
        NativeDialogs.ConfigureClientOverlay(this);
        var background = new Grid();
        overlay = new SessionDialog(this, background, sessions, currentSessionId, id => Close(id));
        Content = new Grid { Children = { background, overlay } };
    }

    internal Task<string?> ShowInWorkbenchAsync(Window owner)
    {
        if (owner is DesktopChromeWindow { WindowOverlayHost: { } host } && owner.Content is Control background)
            return NativeDialogs.ShowInHostAsync(owner, host, background,
                (o, bg) => new SessionDialog(o, bg, sessions, currentSessionId));
        return NativeDialogs.ShowOverClientAsync(owner, this, overlay);
    }

    private sealed class SessionDialog : DesktopModalDialog<string>
    {
        public SessionDialog(Window owner, Control background, IReadOnlyList<WMWorkspaceRecentEntry> sessions,
            string? currentSessionId, Action<string?>? onCompleted = null)
            : this(owner, background, Build(sessions, currentSessionId), onCompleted)
        {
        }

        private SessionDialog(Window owner, Control background,
            (Grid Content, ListBox List, Button? Open) form, Action<string?>? onCompleted)
            : base(owner, background, form.Content, 500, "desktop-recent-sessions", "最近工作台", false,
                () => { }, () => Task.CompletedTask,
                requestClose: onCompleted is null ? null : () => onCompleted(null))
        {
            void Finish(string? id)
            {
                if (!IsOpen) return;
                if (onCompleted is not null) onCompleted(id);
                else Complete(id);
            }

            void OpenSelected()
            {
                if (IsOpen && form.List.SelectedItem is ListBoxItem { Tag: string id })
                    Finish(id);
            }

            if (form.Open is not null)
                form.Open.Click += (_, _) => OpenSelected();

            form.List.KeyDown += (_, args) =>
            {
                if (args.Key == Key.Enter && args.KeyModifiers == KeyModifiers.None)
                {
                    args.Handled = true;
                    OpenSelected();
                }
            };
            form.List.SelectionChanged += (_, _) =>
            {
                if (form.Open is not null) form.Open.IsEnabled = form.List.SelectedItem is not null;
            };
            foreach (var item in form.List.Items.OfType<ListBoxItem>())
            {
                item.DoubleTapped += (_, args) =>
                {
                    if (!item.IsSelected) return;
                    args.Handled = true;
                    OpenSelected();
                };
            }
        }

        protected override Size? FrameSizeForViewport(Size viewport) => new Size(
            Math.Min(500, Math.Max(320, viewport.Width - 48)),
            Math.Min(440, Math.Max(260, viewport.Height - 72)));

        private static (Grid Content, ListBox List, Button? Open) Build(
            IReadOnlyList<WMWorkspaceRecentEntry> sessions, string? currentSessionId)
        {
            var list = new ListBox
            {
                Background = Brushes.Transparent,
                Foreground = StudioTheme.InkPrimary,
                BorderThickness = default,
                Padding = new Thickness(4),
                IsVisible = sessions.Count != 0
            };
            AutomationProperties.SetName(list, "最近工作台列表");
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
            foreach (var session in sessions) list.Items.Add(SessionRow(session, session.Id == currentSessionId));
            if (list.Items.Count > 0) list.SelectedIndex = 0;

            var empty = new TextBlock
            {
                Text = "暂无最近工作台",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = StudioTheme.InkMuted,
                FontSize = 13
            };

            var content = new Border
            {
                Margin = new Thickness(16, 14),
                Classes = { "settings-group" },
                Child = sessions.Count == 0 ? empty : list
            };

            var root = new Grid
            {
                RowDefinitions = sessions.Count == 0 ? new RowDefinitions("*") : new RowDefinitions("*,Auto")
            };
            root.Children.Add(content);

            Button? open = null;
            if (sessions.Count > 0)
            {
                open = FKDialogChrome.CreateActionButton("打开", "primary", isDefault: true);
                open.IsEnabled = list.SelectedItem is not null;
                var footer = FKDialogChrome.CreateFooter(open);
                Grid.SetRow(footer, 1);
                root.Children.Add(footer);
            }

            return (root, list, open);
        }

        private static ListBoxItem SessionRow(WMWorkspaceRecentEntry session, bool current)
        {
            var metadata = $"{session.MediaCount} 张图片 · {session.UpdatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}" +
                (current ? " · 当前工作台" : "");
            var status = session.RequiresRecovery ? session.Status switch
            {
                WMWorkspaceOpenStatus.MissingMedia => "需要恢复 · 部分素材或稳定产物缺失",
                WMWorkspaceOpenStatus.MissingTemplateResource => "需要恢复 · 模板资源快照缺失",
                WMWorkspaceOpenStatus.UnsupportedVersion => "需要升级应用后打开",
                WMWorkspaceOpenStatus.CorruptManifest => "需要恢复 · 会话清单损坏",
                _ => "已从备份恢复"
            } : null;

            var labels = new StackPanel
            {
                Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = session.DisplayName, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkPrimary, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = metadata, FontSize = 11, Foreground = StudioTheme.InkMuted, TextWrapping = TextWrapping.Wrap }
                }
            };
            if (status is not null)
                labels.Children.Add(new TextBlock { Text = status, Foreground = StudioTheme.Danger, FontSize = 11, TextWrapping = TextWrapping.Wrap });

            var icon = new PhosphorIcon("image") { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center };
            global::Avalonia.Controls.Documents.TextElement.SetForeground(icon, StudioTheme.InkSecondary);
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("24,*"), ColumnSpacing = 8,
                Children = { icon, labels }
            };
            Grid.SetColumn(labels, 1);
            var item = new ListBoxItem
            {
                Content = row, Tag = session.Id, MinHeight = 42, Padding = new Thickness(10, 7),
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(item, $"{session.DisplayName}，{metadata}" + (status is null ? "" : $"，{status}"));
            return item;
        }
    }
}
