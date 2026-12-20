using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateInspector
{
    private TextBox? nameInput;
    public Action? CloseRequested { get; set; }

    private void BuildHeader(IWMControl? node)
    {
        header.Margin = MobileStyle ? new Thickness(10, 4, 10, 6) : new Thickness(12, 10, 12, 9);
        header.Spacing = MobileStyle ? 2 : 5;
        if (!MobileStyle)
        {
            header.UseLayoutRounding = false;
            TextElement.SetFontFamily(header, DesktopColorTypography.Family);
        }
        // Mobile sheets use the unified grabber drag + tap-blank dismissal instead of a standalone X button,
        // and pack the name, type badge, and layer actions into a single compact row.
        var compactMobileActions = MobileStyle && node is not null;
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(compactMobileActions ? "*,Auto,Auto" : "*,Auto"),
            ColumnSpacing = MobileStyle ? 5 : 7
        };
        var name = new TextBox { Text = node is null ? editor.Draft.Name : HeaderControlName(node), FontSize = 13, FontWeight = (FontWeight)750,
            Height = MobileStyle ? 32 : 28, MinHeight = 0, MinWidth = 0, Padding = new Thickness(MobileStyle ? 8 : 6, 0), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(MobileStyle ? 8 : 5), VerticalContentAlignment = VerticalAlignment.Center, IsEnabled = node?.IsLocked != true,
            Classes = { "inspector-name" } };
        if (!MobileStyle)
        {
            name.Foreground = Brush("#202C3A");
            name.LineHeight = 19.5;
        }
        AutomationProperties.SetName(name, "名称"); nameInput = name; row.Children.Add(name);
        var badgeTint = node switch
        {
            WMContainer => StudioTheme.ContainerTint,
            WMText => StudioTheme.TextTint,
            WMLogo => StudioTheme.LogoTint,
            WMLine => StudioTheme.LineTint,
            _ => StudioTheme.InkSecondary
        };
        var badgeBg = node switch
        {
            WMContainer => Brush("#EFF6FF"),
            WMText => Brush("#ECFDF5"),
            WMLogo => Brush("#FFFBEB"),
            WMLine => Brush("#F5F3FF"),
            _ => Brush("#F1F5F9")
        };
        var badge = new Border { Background = badgeBg, CornerRadius = new CornerRadius(5), Padding = new Thickness(MobileStyle ? 6 : 7, MobileStyle ? 2 : 3), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = node is null ? "画布" : HeaderTypeName(node), FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = badgeTint } };
        if (!MobileStyle && badge.Child is TextBlock type)
        {
            type.Height = type.LineHeight = 15;
            type.VerticalAlignment = VerticalAlignment.Center;
        }
        AutomationProperties.SetName(badge, "类型");
        Grid.SetColumn(badge, 1); row.Children.Add(badge); header.Children.Add(row);
        var breadcrumb = new TextBlock { Text = HeaderBreadcrumb(node), FontSize = 10, Foreground = Brush("#8994A2"),
            TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = !MobileStyle, Height = 15, LineHeight = 15 };
        AutomationProperties.SetName(breadcrumb, "图层路径"); ToolTip.SetTip(breadcrumb, breadcrumb.Text); header.Children.Add(breadcrumb);
        var previous = name.Text; var current = CurrentContext();
        void CommitName()
        {
            if (building || !current() || previous == name.Text) return;
            var next = name.Text?.Trim();
            if (string.IsNullOrWhiteSpace(next) || previous == next) return;
            Write(node is null ? "重命名模板" : "重命名图层", () => { if (node is null) editor.Draft.Name = next; else node.Name = next; }, WMTemplateChangeKind.Selection);
            if (!current()) return;
            previous = node is null ? editor.Draft.Name : node.Name; name.Text = previous;
            breadcrumb.Text = HeaderBreadcrumb(node); ToolTip.SetTip(breadcrumb, breadcrumb.Text);
        }
        inputCommits.Add(CommitName); name.LostFocus += (_, _) => CommitName();
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitName(); e.Handled = true; } };
        if (node is null) return;
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = MobileStyle ? 1 : 3, VerticalAlignment = VerticalAlignment.Center };
        HeaderButton(commands, node.Enabled ? "eye" : "eye-slash", "显示或隐藏", () => Write("切换可见性", () => node.Enabled = !node.Enabled, LayoutPaint, true, true));
        HeaderButton(commands, node.IsLocked ? "lock" : "lock-open", "锁定或解锁", () => Write("锁定图层", () => node.IsLocked = !node.IsLocked, WMTemplateChangeKind.Selection, true, true));
        HeaderButton(commands, "copy", "复制", () => DuplicateRequested?.Invoke(node.ID));
        var delete = CreateHeaderButton(commands, "trash", "删除");
        delete.Click += async (_, _) =>
        {
            if (!current() || node.IsLocked || DeleteRequested is null) return;
            try { await DeleteRequested(node.ID); } catch (Exception ex) { ReportError(ex.Message); }
        };
        if (compactMobileActions) { Grid.SetColumn(commands, 2); row.Children.Add(commands); }
        else header.Children.Add(commands);
    }

    private string HeaderBreadcrumb(IWMControl? node) => node is null ? "模板 / 画布" : $"模板 / {HeaderControlName(node)}";
    private string HeaderControlName(IWMControl node) => string.IsNullOrWhiteSpace(node.Name) ? HeaderTypeName(node) : node.Name;
    private string HeaderTypeName(IWMControl node) => node switch
    {
        WMContainer when WMCollageTemplate.IsFrame(editor.Draft, node) => "照片框",
        WMContainer when MobileStyle => "容器",
        WMContainer when WMPosterAssetSlots.Find(editor.Draft, node) is not null => "图片槽",
        WMContainer => "容器",
        WMText => "文字",
        WMLogo => "图标",
        WMLine => "分割线",
        _ => "图层"
    };

    private Button CreateHeaderButton(StackPanel panel, string icon, string label)
    {
        var size = MobileStyle ? 30 : 28;
        var iconSize = MobileStyle ? 15.5 : 24;
        var button = new Button { Content = new PhosphorIcon(icon) { Width = iconSize, Height = iconSize, VerticalAlignment = VerticalAlignment.Center },
            Width = size, Height = size, MinHeight = size, Padding = new Thickness(0), CornerRadius = new CornerRadius(MobileStyle ? 7 : 14),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { "tool", "inspector-header-action" } };
        if (!MobileStyle) button.Classes.Add("desktop-inspector-action");
        AutomationProperties.SetName(button, label); ToolTip.SetTip(button, label); panel.Children.Add(button); return button;
    }
    private void HeaderButton(StackPanel panel, string icon, string label, Action action)
    {
        var button = CreateHeaderButton(panel, icon, label); var current = CurrentContext();
        button.Click += (_, _) => { if (current()) action(); };
    }
}
