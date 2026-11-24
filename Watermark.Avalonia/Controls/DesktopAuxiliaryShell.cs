using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public enum DesktopAuxiliarySection { Templates, Market, Resources, Settings, Admin, Diagnostics }

public sealed class DesktopAuxiliaryShell : Grid
{
    private static readonly (DesktopAuxiliarySection Section, string Title, string Subtitle, string Icon)[] Routes =
    [
        (DesktopAuxiliarySection.Templates, "我的模板", "管理和编辑本地模板", "grid-four"),
        (DesktopAuxiliarySection.Market, "模板市场", "发现和下载模板", "shopping-bag"),
        (DesktopAuxiliarySection.Resources, "图标与字体", "管理桌面设计资源", "images"),
        (DesktopAuxiliarySection.Settings, "设置", "桌面偏好与账号", "gear"),
        (DesktopAuxiliarySection.Admin, "运营看板", "数据概览与运营分析", "squares-four")
    ];

    private readonly Grid body = new() { ColumnDefinitions = new("184,*"), Background = Brush("#EDF0F4") };
    private readonly Grid sidebar = new() { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 4 };
    private readonly Border sidebarFrame;
    private readonly TextBlock title = Text(13, 14.3, "#1F2937", 760);
    private readonly TextBlock subtitle = Text(10, 11, "#7B8492");
    private readonly TextBlock account = Text(11, 16.5, "#FFFFFF", 760);
    private readonly Border accountBadge;
    private readonly Dictionary<DesktopAuxiliarySection, Button> routes = [];
    private DesktopAuxiliarySection selected;

    public Button Back { get; } = Command("返回工作台", new PhosphorIcon("arrow-left") { Width = 16, Height = 16 }, "auxiliary-back");
    public Grid Pages { get; } = new() { Background = Brush("#F2F4F7"), ClipToBounds = true };

    public DesktopAuxiliaryShell(Action returnToWorkspace, Action<DesktopAuxiliarySection> navigate)
    {
        UseLayoutRounding = false;
        global::Avalonia.Controls.Documents.TextElement.SetFontFamily(this,
            new FontFamily("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif"));
        RowDefinitions = new("44,*");
        var header = new Grid { ColumnDefinitions = new("30,Auto,*,26"), ColumnSpacing = 10 };
        Back.Width = Back.Height = 30;
        Back.VerticalAlignment = VerticalAlignment.Center;
        Back.Click += (_, _) => returnToWorkspace();
        ToolTip.SetTip(Back, "返回工作台");
        header.Children.Add(Back);
        var copy = new StackPanel { Spacing = 1 };
        copy.Children.Add(title); copy.Children.Add(subtitle);
        var pageTitle = new Border
        {
            Child = copy, Padding = new Thickness(11, 0, 0, 0), BorderThickness = new Thickness(1, 0, 0, 0),
            BorderBrush = Brush("#DFE4EA"), VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(pageTitle, 1); header.Children.Add(pageTitle);
        accountBadge = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Brush("#1769D2"),
            VerticalAlignment = VerticalAlignment.Center, Child = account
        };
        account.HorizontalAlignment = HorizontalAlignment.Center; account.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(accountBadge, 3); header.Children.Add(accountBadge);
        var toolbar = new Border
        {
            Child = header, Padding = new Thickness(10, 0), Background = Brush("#F5FFFFFF"),
            BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Brush("#1A1F2937")
        };
        Children.Add(toolbar);

        var menu = new StackPanel { Spacing = 4 };
        var heading = new StackPanel { Spacing = 4, Margin = new Thickness(9, 2, 9, 13) };
        var kicker = Text(8, 12, "#99A3B1", 760); kicker.Text = "DESKTOP"; kicker.LetterSpacing = .96;
        var menuTitle = Text(14, 21, "#344054", 700); menuTitle.Text = "功能中心";
        heading.Children.Add(kicker); heading.Children.Add(menuTitle); menu.Children.Add(heading);
        foreach (var route in Routes)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new PhosphorIcon(route.Icon) { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new NativeCssTextBlock { Text = route.Title, VerticalAlignment = VerticalAlignment.Center });
            var button = Command(route.Title, row, "auxiliary-route");
            button.Height = 36; button.CornerRadius = new CornerRadius(7); button.FontWeight = (FontWeight)650;
            button.BorderThickness = new Thickness(1); button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Click += (_, _) => navigate(route.Section);
            routes.Add(route.Section, button); menu.Children.Add(button);
        }
        sidebar.Children.Add(menu);

        var note = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        note.Children.Add(new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = Brush("#35A36F"), VerticalAlignment = VerticalAlignment.Center });
        var noteText = Text(8, 10.8, "#8A94A4"); noteText.Text = "返回时继续当前工作会话";
        note.Children.Add(noteText);
        var session = new Border
        {
            Child = note, BorderBrush = Brush("#E2E6EC"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(4, 12, 4, 2), Margin = new Thickness(5, 0)
        };
        Grid.SetRow(session, 2); sidebar.Children.Add(session);
        sidebarFrame = new Border { Child = sidebar, Background = Brush("#F7F8FA"), BorderBrush = Brush("#1A1F2937"), BorderThickness = new Thickness(0, 0, 1, 0) };
        body.Children.Add(sidebarFrame); Grid.SetColumn(Pages, 1); body.Children.Add(Pages);
        Grid.SetRow(body, 1); Children.Add(body);
        MeasureNavigation(false);
        SizeChanged += (_, e) => MeasureNavigation(e.NewSize.Width <= 960);
        Present(DesktopAuxiliarySection.Templates);

        Identify(this, "desktop-auxiliary-shell"); Identify(toolbar, "auxiliary-toolbar"); Identify(Back, "auxiliary-back");
        Identify(pageTitle, "auxiliary-title"); Identify(title, "auxiliary-title-text"); Identify(subtitle, "auxiliary-subtitle");
        Identify(accountBadge, "auxiliary-account"); Identify(Pages, "auxiliary-main"); Identify(sidebarFrame, "auxiliary-sidebar");
        Identify(heading, "auxiliary-heading"); Identify(session, "auxiliary-session-note");
    }

    public void Present(DesktopAuxiliarySection section)
    {
        selected = section == DesktopAuxiliarySection.Diagnostics ? DesktopAuxiliarySection.Settings : section;
        var route = Routes.Single(item => item.Section == selected);
        title.Text = section == DesktopAuxiliarySection.Diagnostics ? "诊断与日志" : route.Title;
        subtitle.Text = route.Subtitle;
        foreach (var (candidate, button) in routes) button.Classes.Set("active", candidate == selected);
    }

    public void PresentAccount(WMAccountState value, bool canOpenAdmin)
    {
        account.Text = value.DisplayName.Length == 0 ? "" : value.DisplayName.EnumerateRunes().FirstOrDefault().ToString();
        ToolTip.SetTip(accountBadge, value.DisplayName);
        routes[DesktopAuxiliarySection.Admin].IsVisible = canOpenAdmin;
    }

    public void FocusNavigation()
    {
        var button = routes[selected];
        if (!button.IsEffectivelyVisible || !button.Focus()) Back.Focus();
    }

    private void MeasureNavigation(bool compact)
    {
        body.ColumnDefinitions[0].Width = new GridLength(compact ? 154 : 184);
        sidebarFrame.Padding = new Thickness(compact ? 8 : 10, 15, compact ? 8 : 10, 12);
        foreach (var button in routes.Values)
        {
            button.Padding = new Thickness(compact ? 8 : 10, 0);
            button.FontSize = compact ? 11 : 12;
            if (button.Content is StackPanel { Children: [_, TextBlock label] }) label.LineHeight = button.FontSize * 1.5;
        }
    }

    private static TextBlock Text(double size, double lineHeight, string color, int weight = 400) => new NativeCssTextBlock
    { FontSize = size, LineHeight = lineHeight, Foreground = Brush(color), FontWeight = (FontWeight)weight };

    private static Button Command(string name, Control content, string style)
    {
        var button = new Button { Content = content, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
            ClipToBounds = false, CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "auxiliary-command", style } };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static void Identify(Control view, string name) => AutomationProperties.SetAutomationId(view, name);
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}
