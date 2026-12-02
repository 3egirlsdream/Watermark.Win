using Avalonia.Controls;
using Avalonia.Input;

namespace Watermark.Avalonia.Platforms.MacOS;

/// <summary>Migrated from FKFinder Platforms/MacOS/ApplicationMenu.cs for macOS native application menu.</summary>
internal static class ApplicationMenu
{
    internal static NativeMenu Create(Action showMainWindow, Action openPreferences)
    {
        var menu = new NativeMenu();
        var preferences = new NativeMenuItem
        {
            Header = "偏好设置…",
            Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta)
        };
        preferences.Click += (_, _) => openPreferences();
        menu.Add(preferences);
        menu.Add(new NativeMenuItemSeparator());
        var showWindow = new NativeMenuItem
        {
            Header = "显示主窗口",
            Gesture = new KeyGesture(Key.D0, KeyModifiers.Meta)
        };
        showWindow.Click += (_, _) => showMainWindow();
        menu.Add(showWindow);
        return menu;
    }
}
