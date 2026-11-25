using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Only selects a durable session; the shared controller owns opening and recovery.</summary>
public sealed class WorkspaceSessionsWindow : Window
{
    private readonly SessionDialog overlay;

    public WorkspaceSessionsWindow(IReadOnlyList<WMWorkspaceSession> sessions, string? currentSessionId)
        : this(sessions.Select(session => WMWorkspaceRecentEntry.FromResult(session.Id, WMWorkspaceOpenResult.Opened(session), session.UpdatedAtUtc)).ToArray(), currentSessionId)
    {
    }

    public WorkspaceSessionsWindow(IReadOnlyList<WMWorkspaceRecentEntry> sessions, string? currentSessionId)
    {
        Title = "最近工作台";
        Width = 620;
        Height = 450;
        NativeDialogs.ConfigureClientOverlay(this);
        var background = new Grid();
        overlay = new SessionDialog(this, background, sessions, currentSessionId);
        Content = new Grid { Children = { background, overlay } };
    }

    internal Task<string?> ShowInWorkbenchAsync(Window owner) => NativeDialogs.ShowOverClientAsync(owner, this, overlay);

    private sealed class SessionDialog : DesktopModalDialog<string>
    {
        private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#DE000000"));
        private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#687587"));
        private static readonly IBrush Warning = new SolidColorBrush(Color.Parse("#A6352B"));
        private static readonly IBrush Primary = new SolidColorBrush(Color.Parse("#4318FF"));

        public SessionDialog(Window owner, Control background, IReadOnlyList<WMWorkspaceRecentEntry> sessions, string? currentSessionId)
            : this(owner, background, Build(sessions, currentSessionId))
        {
        }

        private SessionDialog(Window owner, Control background, (Grid Content, ListBox List, Button Cancel, Button Open) form)
            : base(owner, background, form.Content, 520, "desktop-recent-sessions", owner.Title!, false,
                () => { }, () => Task.CompletedTask, requestClose: () => owner.Close((string?)null))
        {
            Frame.Background = Brushes.White;
            Frame.CornerRadius = new CornerRadius(4);
            Frame.BoxShadow = NativeDialogs.DesktopDialogShadow;
            owner.Opened += (_, _) =>
            {
                if (form.List.SelectedItem is ListBoxItem selected) selected.Focus();
                else form.Cancel.Focus();
            };
            form.Cancel.Click += (_, _) => RequestClose();
            form.Open.Click += (_, _) => OpenSelected();
            form.List.KeyDown += (_, args) =>
            {
                if (args.Key == Key.Enter && args.KeyModifiers == KeyModifiers.None)
                {
                    args.Handled = true;
                    OpenSelected();
                }
            };
            form.List.SelectionChanged += (_, _) => form.Open.IsEnabled = form.List.SelectedItem is not null;
            foreach (var item in form.List.Items.OfType<ListBoxItem>())
            {
                item.DoubleTapped += (_, args) =>
                {
                    if (!item.IsSelected) return;
                    args.Handled = true;
                    OpenSelected();
                };
            }

            void OpenSelected()
            {
                if (IsOpen && form.List.SelectedItem is ListBoxItem { Tag: string id }) owner.Close(id);
            }
        }

        protected override Size? FrameSizeForViewport(Size viewport) => new Size(
            Math.Min(520, Math.Max(0, viewport.Width - 48)),
            Math.Min(420, viewport.Height * .9));

        private static (Grid Content, ListBox List, Button Cancel, Button Open) Build(
            IReadOnlyList<WMWorkspaceRecentEntry> sessions, string? currentSessionId)
        {
            var header = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(24, 16, 24, 10),
                Children =
                {
                    new PhosphorIcon("clock-counter-clockwise") { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = "最近工作台", FontSize = 20, LineHeight = 32, FontWeight = FontWeight.Medium, Foreground = Ink }
                }
            };
            var list = new ListBox
            {
                Background = Brushes.White, Foreground = Ink, BorderThickness = default, Padding = default,
                IsVisible = sessions.Count != 0
            };
            AutomationProperties.SetName(list, "最近工作台列表");
            list.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>().Class(":pointerover")
                .Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
            {
                Setters = { new Setter(BackgroundProperty, new SolidColorBrush(Color.Parse("#F4F6F9"))) }
            });
            list.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>().Class(":selected")
                .Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
            {
                Setters = { new Setter(BackgroundProperty, new SolidColorBrush(Color.Parse("#EDE8FF"))) }
            });
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
            ScrollViewer.SetAllowAutoHide(list, false);
            list.TemplateApplied += (_, args) =>
            {
                if (args.NameScope.Find<ScrollViewer>("PART_ScrollViewer") is { } scroll)
                    scroll.Classes.Add("desktop-webview-scroll");
            };
            foreach (var session in sessions) list.Items.Add(SessionRow(session, session.Id == currentSessionId));
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            var empty = new TextBlock
            {
                Text = "暂无最近工作台", HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, Foreground = Muted
            };
            var content = new Border
            {
                Margin = new Thickness(24, 0),
                Child = sessions.Count == 0 ? empty : list,
                BorderBrush = new SolidColorBrush(Color.Parse("#1F000000")), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4)
            };
            var cancel = Action("取消", false);
            var open = Action("打开", true);
            open.IsEnabled = list.SelectedItem is not null;
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8, Margin = new Thickness(16, 8),
                Children = { cancel, open }
            };
            var root = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*,Auto"),
                Children = { header, content, buttons }
            };
            Grid.SetRow(content, 1);
            Grid.SetRow(buttons, 2);
            return (root, list, cancel, open);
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
                    new TextBlock { Text = session.DisplayName, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = metadata, FontSize = 12, Foreground = Muted, TextWrapping = TextWrapping.Wrap }
                }
            };
            if (status is not null)
                labels.Children.Add(new TextBlock { Text = status, Foreground = Warning, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("24,*"), ColumnSpacing = 8,
                Children =
                {
                    new PhosphorIcon("image") { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center },
                    labels
                }
            };
            Grid.SetColumn(labels, 1);
            var item = new ListBoxItem
            {
                Content = row, Tag = session.Id, MinHeight = 40, Padding = new Thickness(8, 6),
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(item, $"{session.DisplayName}，{metadata}" + (status is null ? "" : $"，{status}"));
            return item;
        }

        private static Button Action(string label, bool primary) => new()
        {
            Content = label, Width = 64, Height = 36, MinHeight = 0, Padding = default,
            Background = primary ? Primary : Brushes.Transparent,
            Foreground = primary ? Brushes.White : Ink,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            BorderThickness = default, CornerRadius = new CornerRadius(4), FontSize = 14, FontWeight = FontWeight.Medium,
            ContentTemplate = new FuncDataTemplate<string>((text, _) => new TextBlock
            {
                Text = text, FontSize = 14, LineHeight = 18.5, FontWeight = FontWeight.Medium,
                TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }),
            Classes = { "desktop-confirm-action" }
        };
    }
}
