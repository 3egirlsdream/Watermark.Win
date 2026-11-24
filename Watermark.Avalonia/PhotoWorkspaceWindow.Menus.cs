using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly ContextMenu moreMenu;
    private readonly Func<string, CancellationToken, Task<Bitmap?>>? commonImageLoader;
    private readonly HashSet<NativeImageWindow> commonImageWindows = [];
    private NativeImageWindow? commonImageWindow;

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
        var menu = new ContextMenu { MinWidth = 220, Placement = PlacementMode.BottomEdgeAlignedRight, Background = Brushes.White, BorderThickness = new(0), CornerRadius = new(0), Padding = new(0) };
        menu.Resources["MenuFlyoutPresenterBackground"] = Brushes.White;
        menu.Resources["MenuFlyoutPresenterBorderThemeThickness"] = new Thickness(0);
        menu.Resources["OverlayCornerRadius"] = new CornerRadius(0);
        menu.Resources["MenuFlyoutScrollerMargin"] = new Thickness(0, 8);
        // Fluent wraps menu icons in a 16px Viewbox. Match the original 24px
        // Phosphor icon and 32px trailing gap without changing other menus.
        menu.Resources["MenuIconPresenterMargin"] = new Thickness(0, 0, 32, 0);
        menu.Styles.Add(new Style(selector => selector.OfType<MenuItem>().Template().OfType<ContentControl>().Name("PART_IconPresenter"))
        { Setters = { new Setter(WidthProperty, 24d), new Setter(HeightProperty, 24d) } });
        void Add(string label, string icon, Func<Task>? command = null) => menu.Items.Add(MoreCommand(label, icon, command));
        void Divider() => menu.Items.Add(new Separator { Height = 1, MinHeight = 1, Margin = new(0) });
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
        workspace.Items.Add(MoreCommand("拼接图片", "images", () => ChangeModeAsync(WMWorkspaceMode.Collage)));
        workspace.Items.Add(MoreCommand("导入模板", "file-arrow-down", ImportTemplateAsync));
        workspace.Items.Add(MoreCommand("模板收藏", "heart", ShowMarketFavoritesAsync));
        workspace.Items.Add(MoreCommand("空白模板编辑器", "pencil", () => { OpenDesigner(new DesktopTemplateDesigner(defaultTemplatesRoot: templateLibrary.TemplatesRoot, resources: application.Resources)); return Task.CompletedTask; }));
        workspace.Items.Add(MoreCommand("会员与权益", "crown", OpenMembershipAsync));
        workspace.Items.Add(MoreCommand("诊断与日志", "pulse", ShowDiagnosticsAsync)); menu.Items.Add(workspace);
        foreach (var item in menu.Items.OfType<MenuItem>().SkipLast(1)) item.Margin = new(0, 0, 0, 4);
        menu.Opening += (_, _) => PrepareMoreMenu(); return menu;
    }

    private void PrepareMoreMenu()
    {
        moreMenu.FontFamily = FontFamily; moreMenu.Foreground = Brush("#DE000000");
        moreMenu.MaxHeight = Math.Max(180, Bounds.Height - 44);
    }

    private async Task ShowAndroidQrAsync()
    {
        if (commonImageWindow is { IsVisible: true } existing) { existing.Activate(); return; }
        var dialog = new NativeImageWindow("安卓版", "https://cdn.thankful.top/andorid.png", commonImageLoader);
        commonImageWindow = dialog; commonImageWindows.Add(dialog);
        try { await dialog.ShowDialog<bool>(this); }
        finally
        {
            try { await dialog.DisposeAsync(); }
            finally { commonImageWindows.Remove(dialog); if (ReferenceEquals(commonImageWindow, dialog)) commonImageWindow = null; }
        }
    }
}
