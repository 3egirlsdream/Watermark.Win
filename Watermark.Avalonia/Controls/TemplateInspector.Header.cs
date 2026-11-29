using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateInspector
{
    private TextBox? nameInput;
    private Button? propertiesToggle;
    public Action? CloseRequested { get; set; }

    private void BuildHeader(IWMControl? node)
    {
        header.Margin = MobileStyle ? new Thickness(10, 7, 10, 6) : new Thickness(12, 10, 12, 9);
        header.Spacing = MobileStyle ? 3 : 5;
        if (!MobileStyle)
        {
            header.UseLayoutRounding = false;
            TextElement.SetFontFamily(header, DesktopColorTypography.Family);
        }
        var hasClose = MobileStyle && CloseRequested is not null;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions(hasClose ? "*,Auto,Auto" : "*,Auto"), ColumnSpacing = 7 };
        var name = new TextBox { Text = node is null ? editor.Draft.Name : HeaderControlName(node), FontSize = 13, FontWeight = (FontWeight)750,
            Height = MobileStyle ? 38 : 28, MinHeight = 0, MinWidth = 0, Padding = new Thickness(6, 0), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5), VerticalContentAlignment = VerticalAlignment.Center, IsEnabled = node?.IsLocked != true,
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
        var badge = new Border { Background = badgeBg, CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 3), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = node is null ? "画布" : HeaderTypeName(node), FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = badgeTint } };
        if (!MobileStyle && badge.Child is TextBlock type)
        {
            type.Height = type.LineHeight = 15;
            type.VerticalAlignment = VerticalAlignment.Center;
        }
        AutomationProperties.SetName(badge, "类型");
        propertiesToggle = UsesCompactLayerProperties(node) ? CreatePropertiesToggle(node!, badge) : null;
        Control typeControl = propertiesToggle is { } toggle ? toggle : badge;
        Grid.SetColumn(typeControl, 1); row.Children.Add(typeControl); header.Children.Add(row);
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
        if (hasClose)
        {
            var close = new Button { Content = new PhosphorIcon("x") { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center },
                Width = 36, Height = 36, MinHeight = 36, Padding = new Thickness(0), CornerRadius = new CornerRadius(7),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { "tool", "inspector-close" } };
            AutomationProperties.SetName(close, "关闭属性面板"); ToolTip.SetTip(close, "关闭属性面板"); Grid.SetColumn(close, 2); row.Children.Add(close);
            close.Click += (_, _) =>
            {
                if (!current() || TopLevel.GetTopLevel(close) is null || !CommitPendingInputs() || !current()) return;
                CloseEditors(); CloseRequested?.Invoke();
            };
        }
        if (node is null) return;
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        HeaderButton(commands, node.Enabled ? "eye" : "eye-slash", "显示或隐藏", () => Write("切换可见性", () => node.Enabled = !node.Enabled, LayoutPaint, true, true));
        HeaderButton(commands, node.IsLocked ? "lock" : "lock-open", "锁定或解锁", () => Write("锁定图层", () => node.IsLocked = !node.IsLocked, WMTemplateChangeKind.Selection, true, true));
        HeaderButton(commands, "copy", "复制", () => DuplicateRequested?.Invoke(node.ID));
        var delete = CreateHeaderButton(commands, "trash", "删除");
        delete.Click += async (_, _) =>
        {
            if (!current() || node.IsLocked || DeleteRequested is null) return;
            try { await DeleteRequested(node.ID); } catch (Exception ex) { ReportError(ex.Message); }
        };
        header.Children.Add(commands);
    }

    private Button CreatePropertiesToggle(IWMControl node, Border badge)
    {
        var expanded = expandedPropertiesId == node.ID;
        var command = expanded ? "显示基础属性" : "显示完整属性";
        var button = new Button
        {
            Content = badge, MinWidth = 0, MinHeight = 0, Padding = default,
            VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Hand),
            Template = new FuncControlTemplate<Button>((owner, _) => new ContentPresenter { Content = owner.Content }),
            FocusAdorner = new FuncTemplate<Control>(() => new Border
            {
                BorderBrush = Brush("#61176FD1"), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(6),
                Margin = new Thickness(-2), IsHitTestVisible = false
            })
        };
        var layerType = node switch { WMContainer => "container", WMText => "text", WMLogo => "logo", _ => "line" };
        AutomationProperties.SetName(button, $"{HeaderTypeName(node)}，{command}");
        AutomationProperties.SetAutomationId(button, $"desktop-{layerType}-properties-toggle");
        ToolTip.SetTip(button, command);
        var current = CurrentContext();
        button.Click += (_, _) =>
        {
            if (!current() || TopLevel.GetTopLevel(button) is null || !CommitPendingInputs() || !current()) return;
            var navigation = button.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Pointer;
            CloseEditors();
            expandedPropertiesId = expanded ? null : node.ID;
            Refresh();
            contentScroll.Offset = default;
            propertiesToggle?.Focus(navigation);
        };
        return button;
    }

    private string HeaderBreadcrumb(IWMControl? node) => node is null ? "模板 / 画布"
        : $"模板 / {(WMControlTree.FindParent(editor.Draft, node.ID) is { } parent ? HeaderControlName(parent) + " / " : "")}{HeaderControlName(node)}";
    private static string HeaderControlName(IWMControl node) => string.IsNullOrWhiteSpace(node.Name) ? HeaderTypeName(node) : node.Name;
    private static string HeaderTypeName(IWMControl node) => node switch { WMContainer => "容器", WMText => "文字", WMLogo => "图标", WMLine => "分割线", _ => "图层" };

    private Button CreateHeaderButton(StackPanel panel, string icon, string label)
    {
        var size = MobileStyle ? 34 : 28;
        var iconSize = MobileStyle ? 15 : 24;
        var button = new Button { Content = new PhosphorIcon(icon) { Width = iconSize, Height = iconSize, VerticalAlignment = VerticalAlignment.Center },
            Width = size, Height = size, MinHeight = size, Padding = new Thickness(0), CornerRadius = new CornerRadius(MobileStyle ? 5 : 14),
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
