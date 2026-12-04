using Avalonia.Controls;
using Avalonia.Input;

namespace Watermark.Avalonia.Platforms.MacOS;

internal sealed record MacApplicationMenuActions(
    Action ShowAbout,
    Action OpenPreferences,
    Action HideApplication,
    Action HideOtherApplications,
    Action ShowAllApplications,
    Action QuitApplication);

internal sealed record MacMainMenuActions(
    Action CreateGallery,
    Action ManageGalleries,
    Action ImportPhotos,
    Action ExportPhotos,
    Action CloseWindow,
    Action NewTemplate,
    Action NewCollageTemplate,
    Action ImportTemplate,
    Action ShowMyTemplates,
    Action ShowTemplateMarket,
    Action ShowFavoriteTemplates,
    Action ShowResourceLibrary,
    Action ShowPhotoMetadata,
    Action SelectAllMedia,
    Action ClearMediaSelection,
    Action ToggleMediaPane,
    Action ResetWorkspaceLayout,
    Action ReturnToMainWorkspace,
    Action ToggleFullScreen,
    Action MinimizeWindow,
    Action ZoomWindow,
    Action ShowMainWindow,
    Action BringAllToFront,
    Action ShowDiagnostics,
    Action OpenWebsite,
    Action OpenFeedback,
    Action? ShowAndroidApp = null,
    Action? CopyCommunityGroup = null,
    IObservable<bool>? ExportEnabled = null);

/// <summary>Native macOS application menu and top-level menu bar compliant with Mac App Store guidelines.</summary>
internal static class ApplicationMenu
{
    internal static NativeMenu Create(MacApplicationMenuActions actions)
    {
        var menu = new NativeMenu();
        menu.Add(Item("关于 Litograph", actions.ShowAbout));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("偏好设置…", actions.OpenPreferences, new KeyGesture(Key.OemComma, KeyModifiers.Meta)));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("隐藏 Litograph", actions.HideApplication, new KeyGesture(Key.H, KeyModifiers.Meta)));
        menu.Add(Item("隐藏其他", actions.HideOtherApplications, new KeyGesture(Key.H, KeyModifiers.Alt | KeyModifiers.Meta)));
        menu.Add(Item("全部显示", actions.ShowAllApplications));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("退出 Litograph", actions.QuitApplication, new KeyGesture(Key.Q, KeyModifiers.Meta)));
        return menu;
    }

    internal static NativeMenu CreateMainMenu(MacMainMenuActions actions, bool isStoreBuild)
    {
        var bar = new NativeMenu();
        var export = Item("导出…", actions.ExportPhotos, new KeyGesture(Key.E, KeyModifiers.Meta));
        if (actions.ExportEnabled is { } enabled) export.Bind(NativeMenuItem.IsEnabledProperty, enabled);

        bar.Add(Submenu("文件",
            Item("新建图库", actions.CreateGallery),
            Item("管理图库", actions.ManageGalleries),
            new NativeMenuItemSeparator(),
            Item("导入图片…", actions.ImportPhotos, new KeyGesture(Key.O, KeyModifiers.Meta)),
            export,
            new NativeMenuItemSeparator(),
            Item("关闭窗口", actions.CloseWindow, new KeyGesture(Key.W, KeyModifiers.Meta))));

        bar.Add(Submenu("模板",
            Item("新建水印模板", actions.NewTemplate),
            Item("新建拼图模板", actions.NewCollageTemplate),
            Item("导入模板…", actions.ImportTemplate),
            new NativeMenuItemSeparator(),
            Item("我的模板", actions.ShowMyTemplates),
            Item("模板市场", actions.ShowTemplateMarket),
            Item("模板收藏", actions.ShowFavoriteTemplates),
            Item("图标库", actions.ShowResourceLibrary)));

        bar.Add(Submenu("图片",
            Item("查看 EXIF 信息", actions.ShowPhotoMetadata),
            new NativeMenuItemSeparator(),
            Item("全选素材", actions.SelectAllMedia),
            Item("取消勾选", actions.ClearMediaSelection)));

        bar.Add(Submenu("视图",
            Item("切换素材库侧栏", actions.ToggleMediaPane, new KeyGesture(Key.OemBackslash, KeyModifiers.Meta)),
            Item("重置面板宽度", actions.ResetWorkspaceLayout),
            Item("返回主界面", actions.ReturnToMainWorkspace),
            new NativeMenuItemSeparator(),
            Item("进入/退出全屏", actions.ToggleFullScreen, new KeyGesture(Key.F, KeyModifiers.Control | KeyModifiers.Meta))));

        bar.Add(Submenu("窗口",
            Item("最小化", actions.MinimizeWindow, new KeyGesture(Key.M, KeyModifiers.Meta)),
            Item("缩放", actions.ZoomWindow),
            new NativeMenuItemSeparator(),
            Item("显示主窗口", actions.ShowMainWindow, new KeyGesture(Key.D0, KeyModifiers.Meta)),
            Item("前置全部窗口", actions.BringAllToFront)));

        var helpItems = new List<NativeMenuItemBase>
        {
            Item("官方网站", actions.OpenWebsite),
            Item("提交反馈", actions.OpenFeedback),
            new NativeMenuItemSeparator(),
            Item("诊断与日志", actions.ShowDiagnostics)
        };
        if (!isStoreBuild && (actions.ShowAndroidApp is not null || actions.CopyCommunityGroup is not null))
        {
            helpItems.Add(new NativeMenuItemSeparator());
            if (actions.ShowAndroidApp is not null)
                helpItems.Add(Item("安卓版", actions.ShowAndroidApp));
            if (actions.CopyCommunityGroup is not null)
                helpItems.Add(Item("复制交流群号：836325187", actions.CopyCommunityGroup));
        }
        bar.Add(Submenu("帮助", helpItems.ToArray()));

        return bar;
    }

    private static NativeMenuItem Submenu(string header, params NativeMenuItemBase[] items)
    {
        var submenu = new NativeMenu();
        foreach (var item in items)
            submenu.Add(item);
        return new NativeMenuItem
        {
            Header = header,
            Menu = submenu
        };
    }

    private static NativeMenuItem Item(string header, Action action, KeyGesture? gesture = null)
    {
        var item = new NativeMenuItem
        {
            Header = header,
            Gesture = gesture
        };
        item.Click += (_, _) => action();
        return item;
    }
}
