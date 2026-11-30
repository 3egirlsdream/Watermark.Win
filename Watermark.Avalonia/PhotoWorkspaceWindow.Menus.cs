using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private const double MoreMenuWidth = 192.6328125;
    private const double ToolbarMenuTop = 36;
    private const double ToolbarMenuListPadding = 8;
    private static readonly Thickness ToolbarMenuShadowInsets = new(16, 12, 12, 20);
    private readonly ContextMenu moreMenu;
    private readonly Button moreButton;
    private readonly Func<string, CancellationToken, Task<Bitmap?>>? commonImageLoader;
    private readonly HashSet<DesktopCommonImageDialog> commonImageDialogs = [];
    private DesktopCommonImageDialog? commonImageDialog;

    private MenuItem MoreCommand(string label, string icon, Func<Task>? command = null)
    {
        var item = new MenuItem { Header = label, Icon = new PhosphorIcon(icon) { Width = 24, Height = 24 }, MinHeight = 40,
            FontSize = 13, FontWeight = FontWeight.Medium, Padding = new(16, 0) };
        AutomationProperties.SetName(item, label);
        if (command is not null) item.Click += async (_, _) => await RunAsync(command);
        return item;
    }

    private ContextMenu CreateMoreMenu()
    {
        var width = MoreMenuWidth + ToolbarMenuShadowInsets.Left + ToolbarMenuShadowInsets.Right;
        var menu = new ContextMenu
        {
            Width = width, MinWidth = width, Placement = PlacementMode.BottomEdgeAlignedRight, UseLayoutRounding = false,
            Template = new FuncControlTemplate<ContextMenu>((control, names) => BuildToolbarMenuPanel(control, names, "desktop-more-menu-panel"))
        };
        menu.Resources["MenuFlyoutPresenterBackground"] = Brushes.White;
        menu.Resources["MenuFlyoutPresenterBorderThemeThickness"] = new Thickness(0);
        menu.Resources["OverlayCornerRadius"] = new CornerRadius(4);
        menu.Resources["MenuFlyoutScrollerMargin"] = new Thickness(0, 8);
        menu.Resources["MenuIconPresenterMargin"] = new Thickness(0, 0, 12, 0);
        menu.Styles.Add(new Style(selector => selector.OfType<MenuItem>().Template().OfType<ContentControl>().Name("PART_IconPresenter"))
        { Setters = { new Setter(WidthProperty, 24d), new Setter(HeightProperty, 24d) } });
        void Add(string label, string icon, Func<Task>? command = null) => menu.Items.Add(MoreCommand(label, icon, command));
        void Divider() => menu.Items.Add(new Separator { Height = 1, MinHeight = 1, Margin = default, Background = Brush("#1F000000") });
        Add("新建模板", ICONS.Pencil, CreateTemplateAsync);
        Add("我的模板", ICONS.Star, () => { ShowLibrary(true); return Task.CompletedTask; });
        Add("模板市场", ICONS.Market, ShowMarketAsync); Add("图标库", ICONS.ImageStore, ShowResourcesAsync);
        Divider(); Add("注册账号", ICONS.AccountAdd, () => OpenAccountAsync(NativeAccountMode.Register));
        Add("注销账号", ICONS.Logout, () => OpenAccountAsync(NativeAccountMode.Delete));
        Divider(); Add("设置", ICONS.Setting, ShowPreferencesAsync); menu.Items.Add(adminMenu);
        Add("官网", ICONS.Web, application.External.OpenWebsiteAsync);
        Add("提交反馈", ICONS.Feedback, () => application.External.OpenUrlAsync("https://github.com/3egirlsdream/Watermark.Win/issues"));
        Add("安卓版", ICONS.Android, ShowAndroidQrAsync);
        Divider(); Add("交流群：836325187", ICONS.QQ);
        // Keep existing native workspace commands, including the directly
        // addressable recent-session recovery entry, alongside the original menu.
        Divider(); Add("新建工作台", "plus-square", CreateWorkspaceAsync); Add("最近工作台", "clock-counter-clockwise", OpenRecentAsync);
        var workspace = MoreCommand("工作台", "squares-four");
        workspace.TemplateApplied += (_, args) =>
        {
            // Fluent fixes this placement in its template; an ordinary style
            // cannot override it. Keep the trailing submenu inside this window.
            if (args.NameScope.Find<Popup>("PART_Popup") is { } popup)
            { popup.Placement = PlacementMode.LeftEdgeAlignedBottom; popup.HorizontalOffset = 4; }
        };
        workspace.Items.Add(MoreCommand("导入模板", "file-arrow-down", ImportTemplateAsync));
        workspace.Items.Add(MoreCommand("模板收藏", "heart", ShowMarketFavoritesAsync));
        workspace.Items.Add(MoreCommand("空白模板编辑器", "pencil", () =>
        {
            OpenDesigner(new DesktopTemplateDesigner(defaultTemplatesRoot: templateLibrary.TemplatesRoot, resources: application.Resources,
                templateLibrary: templateLibrary));
            return Task.CompletedTask;
        }));
        var standalone = MoreCommand("单独打开当前模板编辑器", "frame-corners", OpenAppliedDesignerAsync);
        workspace.Items.Add(standalone);
        workspace.SubmenuOpened += (_, _) => standalone.IsVisible = appliedSession.Editor is not null;
        workspace.Items.Add(MoreCommand("会员与权益", "crown", OpenMembershipAsync));
        workspace.Items.Add(MoreCommand("诊断与日志", "pulse", ShowDiagnosticsAsync));
        workspace.Items.Add(new Separator());
        workspace.Items.Add(compare);
        workspace.Items.Add(removeMedia);
        menu.Items.Add(workspace);
        foreach (var item in menu.Items.OfType<MenuItem>()) item.TemplateApplied += ArrangeMoreMenuItem;
        menu.Opening += (_, _) => PrepareMoreMenu(); return menu;
    }

    private static Control BuildToolbarMenuPanel(ContextMenu menu, INameScope names, string panelId)
    {
        var items = new ItemsPresenter { Name = "PART_ItemsPresenter", ItemsPanel = menu.ItemsPanel, Margin = new Thickness(0, ToolbarMenuListPadding) };
        names.Register(items.Name, items);
        Grid.SetIsSharedSizeScope(items, true);
        KeyboardNavigation.SetTabNavigation(items, KeyboardNavigationMode.Continue);
        var scroll = new ScrollViewer
        {
            Content = items, Padding = default, AllowAutoHide = false, Classes = { "desktop-webview-scroll" },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var panel = new Border
        {
            Child = scroll, Background = Brushes.White, CornerRadius = new CornerRadius(4), Margin = ToolbarMenuShadowInsets,
            BoxShadow = BoxShadows.Parse("0 5 5 -3 #33000000, 0 8 10 1 #24000000, 0 3 14 2 #1F000000")
        };
        AutomationProperties.SetAutomationId(panel, panelId);
        // The windowed popup needs its own space for the shadow.
        var surface = new Panel { Background = Brushes.Transparent, Children = { panel } };
        surface.PointerPressed += (_, args) =>
        {
            // Descendant popups can bubble input from outside this panel.
            if (!ReferenceEquals(args.Source, surface)) return;
            args.Handled = true;
            menu.Close();
        };
        return surface;
    }

    private static void ArrangeMoreMenuItem(object? sender, TemplateAppliedEventArgs args)
    {
        if (args.NameScope.Find<Border>("PART_LayoutRoot") is not { Child: Grid row }
            || args.NameScope.Find<ContentControl>("PART_IconPresenter") is not { } icon
            || args.NameScope.Find<ContentPresenter>("PART_HeaderPresenter") is not { } caption) return;
        // Retain Fluent's MenuItem selection, access keys and submenu machinery.
        row.ColumnDefinitions[1].Width = GridLength.Star;
        row.ColumnDefinitions[1].SharedSizeGroup = null;
        row.ColumnDefinitions[2].Width = GridLength.Auto;
        row.ColumnDefinitions[3].SharedSizeGroup = null;
        row.ColumnDefinitions[4].SharedSizeGroup = null;
        Grid.SetColumn(caption, 1);
        Grid.SetColumn(icon, 2);
        icon.Margin = default;
        if (sender is MenuItem { InputGesture: null } && args.NameScope.Find<TextBlock>("PART_InputGestureText") is { } gesture)
            gesture.IsVisible = false;
    }

    private void PrepareMoreMenu()
    {
        moreMenu.FontFamily = FontFamily; moreMenu.Foreground = Brush("#DE000000");
        var rows = moreMenu.Items.OfType<Control>().Where(item => item.IsVisible).Sum(item => item.MinHeight);
        SizeToolbarMenu(moreMenu, MoreMenuWidth, rows);
        if (moreButton.TranslatePoint(new Point(moreButton.Bounds.Width, moreButton.Bounds.Height), this) is { } bottomRight)
        {
            // WebView2 places this trailing menu 216 DIP from the client right edge.
            moreMenu.HorizontalOffset = ClientSize.Width - 216 + moreMenu.Width - ToolbarMenuShadowInsets.Left - bottomRight.X;
            moreMenu.VerticalOffset = ToolbarMenuTop - bottomRight.Y - ToolbarMenuShadowInsets.Top;
        }
    }

    private void SizeToolbarMenu(ContextMenu menu, double contentWidth, double rowsHeight)
    {
        var available = Math.Max(0, ClientSize.Height - ToolbarMenuTop);
        // The WebView2 scrollbar reserves 11 DIP without moving the captions or icons.
        var scrollbar = rowsHeight + 2 * ToolbarMenuListPadding > available ? 11 : 0;
        menu.Width = menu.MinWidth = contentWidth + scrollbar + ToolbarMenuShadowInsets.Left + ToolbarMenuShadowInsets.Right;
        menu.MaxHeight = available + ToolbarMenuShadowInsets.Top + ToolbarMenuShadowInsets.Bottom;
    }

    private async Task ShowAndroidQrAsync()
    {
        if (commonImageDialog is { IsOpen: true } existing) { existing.KeepFocus(); return; }
        moreMenu.Close();
        moreButton.Focus();
        previewPane.EndComparison();
        var dialog = new DesktopCommonImageDialog(this, applicationContent, "安卓版", "https://cdn.thankful.top/andorid.png", commonImageLoader);
        commonImageDialog = dialog;
        commonImageDialogs.Add(dialog);
        overlayRoot.Children.Add(dialog);
        try { await dialog.Result; }
        finally
        {
            overlayRoot.Children.Remove(dialog);
            try { await dialog.DisposeAsync(); }
            finally
            {
                commonImageDialogs.Remove(dialog);
                if (ReferenceEquals(commonImageDialog, dialog)) commonImageDialog = null;
            }
        }
    }
}
