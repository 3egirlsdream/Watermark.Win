using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

public sealed class WorkspaceRecoveryControls : Border
{
    private WMWorkspaceOpenResult? shown;
    private readonly StackPanel body;
    private readonly bool desktopStyle;
    public event Action<WMWorkspaceRecoveryRequest>? RecoveryRequested;
    public WorkspaceRecoveryControls() : this(false) { }

    public WorkspaceRecoveryControls(bool desktopStyle)
    {
        this.desktopStyle = desktopStyle;
        body = desktopStyle ? new DesktopRecoveryCopy { HorizontalAlignment = HorizontalAlignment.Left } : new StackPanel { Spacing = 8 };
        MaxWidth = 520; Padding = new Thickness(22); CornerRadius = new CornerRadius(16);
        Background = Brushes.White; BorderBrush = Brush("#29DC2626"); BorderThickness = new Thickness(1);
        BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 18, Blur = 44, Color = Color.Parse("#1F0F172A") });
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("48,*"), ColumnSpacing = 14 };
        var iconSize = desktopStyle ? 24 : 26;
        var iconForeground = Brush("#BE123C");
        var icon = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(14), Background = Brush("#FFF1F2"), VerticalAlignment = VerticalAlignment.Top,
            Child = new PhosphorIcon("clock-counter-clockwise") { Width = iconSize, Height = iconSize,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                DisabledForeground = desktopStyle ? iconForeground : null } };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(icon, iconForeground); content.Children.Add(icon);
        Grid.SetColumn(body, 1); content.Children.Add(body);
        if (desktopStyle)
        {
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            UseLayoutRounding = false;
            Child = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }
        else
        {
            Margin = new Thickness(20);
            HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Center;
            Child = new ScrollViewer { Content = content, MaxHeight = 600 };
        }
        AutomationProperties.SetName(this, "需要恢复工作台"); IsVisible = false;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var desired = base.MeasureOverride(availableSize);
        return desktopStyle && double.IsFinite(availableSize.Width) ? new Size(availableSize.Width, desired.Height) : desired;
    }

    public void Present(WMWorkspaceOpenResult? result, bool busy)
    {
        IsVisible = result is not null;
        if (ReferenceEquals(shown, result)) { IsEnabled = !busy; return; }
        shown = result; IsEnabled = !busy; body.Children.Clear();
        if (result is null) return;
        body.Children.Add(desktopStyle
            ? DesktopText("需要恢复工作台", 17, 25.5, FontWeight.Bold, Brush("#172033"), HorizontalAlignment.Left)
            : new TextBlock { Text = "需要恢复工作台", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = Brush("#172033") });
        foreach (var issue in result.Issues)
        {
            body.Children.Add(Message(issue.Message));
            var actions = new WrapPanel { Orientation = Orientation.Horizontal };
            if (desktopStyle) actions.LineSpacing = actions.ItemSpacing = 8;
            foreach (var action in issue.AvailableActions)
            {
                var button = ActionButton(action);
                button.Click += (_, _) =>
                {
                    if (ReferenceEquals(shown, result) && button.IsEffectivelyEnabled && button.IsEffectivelyVisible)
                        RecoveryRequested?.Invoke(new(action, issue.AffectedIds.ToArray()));
                };
                actions.Children.Add(button);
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
    private TextBlock Message(string message)
    {
        if (!desktopStyle)
            return new TextBlock { Text = message, Foreground = Brush("#687386"), TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
        var text = DesktopText(message, 16, 24.796875, FontWeight.Normal, Brush("#687386"));
        text.Margin = new Thickness(0, 7, 0, 13);
        return text;
    }

    private Button ActionButton(WMWorkspaceRecoveryAction action)
    {
        var danger = action == WMWorkspaceRecoveryAction.DiscardSession;
        var label = ActionLabel(action);
        var background = Brush(danger ? "#FFF1F2" : "#EFF6FF");
        var foreground = Brush(danger ? "#BE123C" : "#155FCF");
        var button = new Button
        {
            MinHeight = 44, Padding = new Thickness(14, 0), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Background = background, Foreground = foreground, BorderBrush = Brush(danger ? "#2EDC2626" : "#2E155FCF"),
            FontWeight = FontWeight.SemiBold, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        if (desktopStyle)
        {
            button.Content = DesktopText(label, 16, 24, (FontWeight)650, foreground);
            button.Classes.Add("color-action");
            button.Styles.Add(new Style(x => x.OfType<Button>().Class(":disabled")) { Setters = { new Setter(OpacityProperty, .55d) } });
        }
        else
        {
            button.Content = label;
            button.Margin = new Thickness(0, 0, 8, 8);
        }
        AutomationProperties.SetName(button, label);
        return button;
    }

    private static TextBlock DesktopText(string text, double size, double line, FontWeight weight, IBrush foreground,
        HorizontalAlignment alignment = HorizontalAlignment.Stretch) => new NativeCssTextBlock
        {
            Text = text, FontFamily = DesktopColorTypography.Family, FontSize = size, LineHeight = line,
            FontWeight = weight, Foreground = foreground, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = alignment
        };

    // CSS gives the recovery copy its natural width, capped at the space after the icon.
    private sealed class DesktopRecoveryCopy : StackPanel
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            var width = Math.Min(availableSize.Width, base.MeasureOverride(Size.Infinity).Width);
            var wrapped = base.MeasureOverride(new Size(width, availableSize.Height));
            return new Size(width, wrapped.Height);
        }
    }
    public static string ActionLabel(WMWorkspaceRecoveryAction action) => action switch
    {
        WMWorkspaceRecoveryAction.RestoreBackup => "恢复上次备份",
        WMWorkspaceRecoveryAction.RemoveAffectedMedia => "移除缺失素材并继续",
        WMWorkspaceRecoveryAction.RemoveTemplateOperation => "移除缺失模板效果并继续",
        WMWorkspaceRecoveryAction.DiscardSession => "放弃这个会话",
        _ => "继续"
    };
}
