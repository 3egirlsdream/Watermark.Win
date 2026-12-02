using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public enum DesktopAuxiliarySection { Templates, Market, Favorites, Resources, Settings, Admin, Diagnostics }

public sealed class DesktopAuxiliaryShell : Grid
{
    private static readonly (DesktopAuxiliarySection Section, string Title, string Subtitle, string Icon, string Group)[] Routes =
    [
        (DesktopAuxiliarySection.Templates, "我的模板", "管理和编辑本地模板", "grid-four", "资源"),
        (DesktopAuxiliarySection.Market, "模板市场", "发现和下载模板", "shopping-bag", "资源"),
        (DesktopAuxiliarySection.Favorites, "模板收藏", "查看和管理收藏的模板", "heart", "资源"),
        (DesktopAuxiliarySection.Resources, "图标与字体", "管理桌面设计资源", "images", "资源"),
        (DesktopAuxiliarySection.Settings, "设置", "桌面偏好与账号", "gear", "系统"),
        (DesktopAuxiliarySection.Admin, "运营看板", "数据概览与运营分析", "squares-four", "系统")
    ];

    private readonly Grid body = new() { ColumnDefinitions = new("208,1,*"), Background = StudioTheme.WindowBackground };
    private readonly Grid sidebar = new() { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 6 };
    private readonly Border sidebarFrame;
    private readonly Border sessionNote;
    private bool userResizedSidebar;
    private readonly TextBlock title = Text(13, 18, "#1D1D1F", 600);
    private readonly TextBlock subtitle = Text(11, 15, "#59606B");
    private readonly TextBlock account = Text(11, 16.5, "#FFFFFF", 600);
    private readonly Border accountBadge;
    private readonly Dictionary<DesktopAuxiliarySection, Button> routes = [];
    private DesktopAuxiliarySection selected;
    private readonly Border toolbar;

    public Button Back { get; } = Command("返回主界面", new PhosphorIcon("arrow-left") { Width = 16, Height = 16 }, "auxiliary-back");
    public Grid Pages { get; } = new() { Background = StudioTheme.CardSurface, ClipToBounds = true };
    public string CurrentTitle { get; private set; } = "我的模板";
    public string CurrentSubtitle { get; private set; } = "管理和编辑本地模板";

    public DesktopAuxiliaryShell(Action returnToWorkspace, Action<DesktopAuxiliarySection> navigate, bool showEmbeddedToolbar = true)
    {
        UseLayoutRounding = false;
        global::Avalonia.Controls.Documents.TextElement.SetFontFamily(this, StudioTheme.UiFont);
        body.ColumnDefinitions[0].MinWidth = 156;
        body.ColumnDefinitions[0].MaxWidth = 320;
        body.ColumnDefinitions[2].MinWidth = 320;
        RowDefinitions = new("Auto,*");
        var header = new Grid { ColumnDefinitions = new("30,Auto,*,26"), ColumnSpacing = 10 };
        Back.Width = Back.Height = 30;
        Back.VerticalAlignment = VerticalAlignment.Center;
        Back.Click += (_, _) => returnToWorkspace();
        ToolTip.SetTip(Back, "返回主界面");
        header.Children.Add(Back);
        var copy = new StackPanel { Spacing = 1 };
        copy.Children.Add(title); copy.Children.Add(subtitle);
        var pageTitle = new Border
        {
            Child = copy, Padding = new Thickness(11, 0, 0, 0), BorderThickness = new Thickness(1, 0, 0, 0),
            BorderBrush = StudioTheme.Border, VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(pageTitle, 1); header.Children.Add(pageTitle);
        accountBadge = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = StudioTheme.Accent,
            VerticalAlignment = VerticalAlignment.Center, Child = account
        };
        account.HorizontalAlignment = HorizontalAlignment.Center; account.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(accountBadge, 3); header.Children.Add(accountBadge);
        toolbar = new Border
        {
            Child = header, Height = 44, Padding = new Thickness(12, 0), Background = StudioTheme.CardSurface,
            BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = StudioTheme.Border,
            IsVisible = showEmbeddedToolbar
        };
        Children.Add(toolbar);

        var menu = new StackPanel { Spacing = 3 };
        var heading = new StackPanel { Spacing = 2, Margin = new Thickness(10, 2, 10, 14) };
        var kicker = Text(10, 14, "#8A92A0", 600); kicker.Text = "LITOGRAPH"; kicker.LetterSpacing = 1.1;
        var menuTitle = Text(15, 21, "#1D1D1F", 600); menuTitle.Text = "功能中心";
        heading.Children.Add(kicker); heading.Children.Add(menuTitle); menu.Children.Add(heading);

        string? currentGroup = null;
        foreach (var route in Routes)
        {
            if (route.Group != currentGroup)
            {
                if (currentGroup is not null)
                    menu.Children.Add(new Border { Height = 1, Background = Brush("#ECEEF2"), Margin = new Thickness(10, 8, 10, 6) });
                var groupLabel = Text(11, 15, "#8A92A0", 500);
                groupLabel.Text = route.Group;
                groupLabel.Margin = new Thickness(10, 0, 10, 4);
                menu.Children.Add(groupLabel);
                currentGroup = route.Group;
            }

            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            var routeIcon = new PhosphorIcon(route.Icon) { Width = 17, Height = 17, VerticalAlignment = VerticalAlignment.Center, Classes = { "auxiliary-route-icon" } };
            row.Children.Add(routeIcon);
            row.Children.Add(new NativeCssTextBlock { Text = route.Title, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var button = Command(route.Title, row, "auxiliary-route");
            button.Height = 36; button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Click += (_, _) => navigate(route.Section);
            routes.Add(route.Section, button); menu.Children.Add(button);
        }
        sidebar.Children.Add(menu);

        var statusDot = new Border
        {
            Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = Brush("#2223784D"),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = StudioTheme.Success, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        var note = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8 };
        note.Children.Add(statusDot);
        var noteText = Text(11, 15, "#59606B", 500);
        noteText.Text = "返回时保留当前编辑状态";
        noteText.VerticalAlignment = VerticalAlignment.Center;
        noteText.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(noteText, 1);
        note.Children.Add(noteText);
        sessionNote = new Border
        {
            Child = note, Background = Brush("#F3F4F6"), BorderBrush = Brush("#E6E8ED"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 9), Margin = new Thickness(2, 6, 2, 0)
        };
        Grid.SetRow(sessionNote, 2); sidebar.Children.Add(sessionNote);
        sidebarFrame = new Border { Child = sidebar, Background = Brush("#FAFAFB") };
        var splitter = new GridSplitter
        {
            ResizeDirection = GridResizeDirection.Columns,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            Classes = { "fk-splitter" }
        };
        splitter.DragCompleted += (_, _) => userResizedSidebar = true;
        Identify(splitter, "auxiliary-sidebar-splitter");
        body.Children.Add(sidebarFrame);
        Grid.SetColumn(splitter, 1); body.Children.Add(splitter);
        Grid.SetColumn(Pages, 2); body.Children.Add(Pages);
        Grid.SetRow(body, 1); Children.Add(body);
        MeasureNavigation(false);
        SizeChanged += (_, e) => MeasureNavigation(e.NewSize.Width <= 960);
        Present(DesktopAuxiliarySection.Templates);

        Identify(this, "desktop-auxiliary-shell"); Identify(toolbar, "auxiliary-toolbar"); Identify(Back, "auxiliary-back");
        Identify(pageTitle, "auxiliary-title"); Identify(title, "auxiliary-title-text"); Identify(subtitle, "auxiliary-subtitle");
        Identify(accountBadge, "auxiliary-account"); Identify(Pages, "auxiliary-main"); Identify(sidebarFrame, "auxiliary-sidebar");
        Identify(heading, "auxiliary-heading"); Identify(sessionNote, "auxiliary-session-note");
    }

    public void Present(DesktopAuxiliarySection section)
    {
        selected = section == DesktopAuxiliarySection.Diagnostics ? DesktopAuxiliarySection.Settings : section;
        var route = Routes.Single(item => item.Section == selected);
        CurrentTitle = title.Text = section == DesktopAuxiliarySection.Diagnostics ? "诊断与日志" : route.Title;
        CurrentSubtitle = subtitle.Text = section == DesktopAuxiliarySection.Diagnostics ? "本机能力与工作台诊断" : route.Subtitle;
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
        if (!userResizedSidebar)
            body.ColumnDefinitions[0].Width = new GridLength(compact ? 186 : 208);
        sidebarFrame.Padding = new Thickness(compact ? 8 : 12, 16, compact ? 8 : 12, 14);
        sessionNote.Padding = new Thickness(compact ? 8 : 10, compact ? 8 : 9);
        foreach (var button in routes.Values)
        {
            button.Padding = new Thickness(compact ? 12 : 14, 0, compact ? 8 : 10, 0);
            button.FontSize = compact ? 12 : 13;
            if (button.Content is StackPanel { Children: [_, TextBlock label] }) label.LineHeight = button.FontSize * 1.45;
        }
    }

    private static TextBlock Text(double size, double lineHeight, string color, int weight = 400) => new NativeCssTextBlock
    { FontSize = size, LineHeight = lineHeight, Foreground = Brush(color), FontWeight = (FontWeight)weight };

    private static Button Command(string name, Control content, string style)
    {
        var button = new Button { Content = content, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
            ClipToBounds = false, CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "auxiliary-command", style } };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static void Identify(Control view, string name) => AutomationProperties.SetAutomationId(view, name);
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}
