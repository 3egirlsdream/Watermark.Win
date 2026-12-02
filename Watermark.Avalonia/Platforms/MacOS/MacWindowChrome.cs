using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;

namespace Watermark.Avalonia.Platforms.MacOS;

/// <summary>Migrated from FKFinder Platforms/MacOS/MacWindowChrome.cs for ARM macOS borderless rounded chrome and shadows.</summary>
internal static class MacWindowChrome
{
    private const string NativeChromeLibrary = "libWatermarkMacChrome";
    private const string LibObjC = "/usr/lib/libobjc.A.dylib";
    private const nint NsVisualEffectMaterialHudWindow = 13;
    private const nint NsVisualEffectBlendingModeBehindWindow = 0;
    private const nuint NsWindowStyleTitled = 1;
    private const nuint NsWindowStyleTexturedBackground = 1 << 8;
    private const nuint NsWindowStyleFullScreen = 1 << 14;
    private const nuint NsViewWidthSizable = 2;
    private const nuint NsViewHeightSizable = 16;

    private static readonly Dictionary<IntPtr, IntPtr> VisualEffectViews = [];
    private static readonly object VisualEffectViewsLock = new();

    internal static bool PrefersReducedMotion => OperatingSystem.IsMacOS() && objc_msgSend_getBool(
        SendIntPtr(GetClass("NSWorkspace"), "sharedWorkspace"), GetSelector("accessibilityDisplayShouldReduceMotion"));

    public static void PrepareToShow(TopLevel topLevel)
    {
        if (!OperatingSystem.IsMacOS()) return;
        var nsView = GetNSView(topLevel);
        if (nsView == IntPtr.Zero) return;
        try
        {
            me_window_chrome_prepare(nsView);
            ApplyDialogBackground(topLevel, nsView);
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    public static void MakeTransparent(TopLevel topLevel)
    {
        if (!OperatingSystem.IsMacOS()) return;
        var nsView = GetNSView(topLevel);
        if (nsView == IntPtr.Zero) return;

        try
        {
            var nsWindow = SendIntPtr(nsView, "window");
            if (nsWindow == IntPtr.Zero) return;

            if (topLevel is DesktopChromeWindow window)
            {
                me_window_chrome_prepare(nsView);
                var styleMask = (nuint)SendIntPtr(nsWindow, "styleMask");
                if ((styleMask & NsWindowStyleFullScreen) == 0 && (styleMask & NsWindowStyleTitled) != 0)
                    SendUnsignedInteger(nsWindow, "setStyleMask:",
                        styleMask & ~(NsWindowStyleTitled | NsWindowStyleTexturedBackground));
                SendBool(nsWindow, "setHasShadow:", false);
                var radius = topLevel.TryFindResource("RadiusXl", out var value) && value is CornerRadius corners
                    ? corners.TopLeft : 14;
                me_window_shadow_update(nsView, radius,
                    window.IsVisible && window.WindowState is WindowState.Normal or WindowState.Maximized);
            }

            var clearColor = SendIntPtr(GetClass("NSColor"), "clearColor");
            var clearCgColor = clearColor == IntPtr.Zero ? IntPtr.Zero : SendIntPtr(clearColor, "CGColor");

            SendBool(nsWindow, "setOpaque:", false);
            SendIntPtrArg(nsWindow, "setBackgroundColor:", clearColor);
            ApplyClearLayer(nsView, clearCgColor);

            var contentView = SendIntPtr(nsWindow, "contentView");
            if (contentView != IntPtr.Zero && contentView != nsView)
                ApplyClearLayer(contentView, clearCgColor);

            ApplyDialogBackground(topLevel, nsView);
            SendVoid(nsWindow, "invalidateShadow");

            if (topLevel is DesktopChromeWindow { IsActive: true }
                && SendIntPtr(nsWindow, "firstResponder") == nsWindow)
                objc_msgSend_getBool_intptr(nsWindow, GetSelector("makeFirstResponder:"), nsView);
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    private static void ApplyDialogBackground(TopLevel topLevel, IntPtr nsView)
    {
        if (topLevel is not DesktopDialogWindow window) return;
        var brushKey = window.ExtendContentToTop ? "DialogContentBrush" : "WindowBackgroundBrush";
        if (!window.TryFindResource(brushKey, window.ActualThemeVariant, out var brush)
            || brush is not ISolidColorBrush solid) return;
        var radius = window.WindowState != WindowState.FullScreen
            && window.TryFindResource("RadiusXl", out var value) && value is CornerRadius corners
                ? corners.TopLeft : 0;
        var color = solid.Color;
        me_window_background_update(nsView, color.R / 255d, color.G / 255d, color.B / 255d,
            color.A / 255d * solid.Opacity, radius);
    }

    public static bool IsCurrentMouseDoubleClick()
    {
        if (!OperatingSystem.IsMacOS()) return false;
        try { return me_current_left_mouse_click_count() == 2; }
        catch (DllNotFoundException) { return false; }
        catch (EntryPointNotFoundException) { return false; }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ZoomCompletionCallback(IntPtr context,
        [MarshalAs(UnmanagedType.I1)] bool completed,
        [MarshalAs(UnmanagedType.I1)] bool maximized);

    private static readonly ZoomCompletionCallback OnZoomCompletedCallback = OnNativeZoomCompleted;

    private static void OnNativeZoomCompleted(IntPtr context, bool completed, bool maximized)
    {
        if (context == IntPtr.Zero) return;
        var handle = GCHandle.FromIntPtr(context);
        try
        {
            if (completed && handle.Target is Action<bool> action)
                action(maximized);
        }
        finally { handle.Free(); }
    }

    public static bool TryToggleZoom(DesktopChromeWindow window, Action<bool> onCompleted)
    {
        if (!OperatingSystem.IsMacOS() || window.WindowState == WindowState.FullScreen)
            return false;

        var nsView = GetNSView(window);
        if (nsView == IntPtr.Zero) return false;

        var handle = GCHandle.Alloc(onCompleted);
        try
        {
            var currentlyMaximized = window.WindowState == WindowState.Maximized;
            var started = me_window_toggle_zoom(nsView, currentlyMaximized,
                !PrefersReducedMotion, OnZoomCompletedCallback, GCHandle.ToIntPtr(handle));
            if (!started)
            {
                handle.Free();
                return false;
            }
            if (!currentlyMaximized && !PrefersReducedMotion)
            {
                window.RequestAnimationFrame(_ =>
                {
                    if (!window.IsVisible) return;
                    var currentView = GetNSView(window);
                    if (currentView != IntPtr.Zero) me_window_zoom_commit_expand(currentView);
                });
            }
            return true;
        }
        catch (DllNotFoundException) { handle.Free(); return false; }
        catch (EntryPointNotFoundException) { handle.Free(); return false; }
    }

    public static void RemoveVibrancy(TopLevel topLevel)
    {
        if (!OperatingSystem.IsMacOS()) return;
        var nsView = GetNSView(topLevel);
        if (nsView == IntPtr.Zero) return;
        IntPtr effectView;
        lock (VisualEffectViewsLock)
        {
            if (!VisualEffectViews.Remove(nsView, out effectView)) return;
        }
        try { SendVoid(effectView, "removeFromSuperview"); }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    private static void ApplyClearLayer(IntPtr nsView, IntPtr clearCgColor)
    {
        SendBool(nsView, "setWantsLayer:", true);
        var layer = SendIntPtr(nsView, "layer");
        if (layer == IntPtr.Zero) return;
        SendBool(layer, "setOpaque:", false);
        if (clearCgColor != IntPtr.Zero)
            SendIntPtrArg(layer, "setBackgroundColor:", clearCgColor);
    }

    private static IntPtr GetNSView(TopLevel topLevel)
    {
        var handle = topLevel.TryGetPlatformHandle();
        if (handle is IMacOSTopLevelPlatformHandle macHandle)
            return macHandle.NSView;

        return handle != null && string.Equals(handle.HandleDescriptor, "NSView", StringComparison.Ordinal)
            ? handle.Handle
            : IntPtr.Zero;
    }

    private static IntPtr GetClass(string name) => objc_getClass(name);
    private static IntPtr GetSelector(string name) => sel_registerName(name);
    private static IntPtr SendIntPtr(IntPtr receiver, string selector) => receiver == IntPtr.Zero ? IntPtr.Zero : objc_msgSend(receiver, GetSelector(selector));
    private static void SendVoid(IntPtr receiver, string selector) { if (receiver != IntPtr.Zero) objc_msgSend_void(receiver, GetSelector(selector)); }
    private static void SendBool(IntPtr receiver, string selector, bool value) { if (receiver != IntPtr.Zero) objc_msgSend_bool(receiver, GetSelector(selector), value); }
    private static void SendIntPtrArg(IntPtr receiver, string selector, IntPtr value) { if (receiver != IntPtr.Zero && value != IntPtr.Zero) objc_msgSend_intptr(receiver, GetSelector(selector), value); }
    private static void SendUnsignedInteger(IntPtr receiver, string selector, nuint value) { if (receiver != IntPtr.Zero) objc_msgSend_nuint(receiver, GetSelector(selector), value); }

    [DllImport(LibObjC)]
    private static extern IntPtr objc_getClass(string name);

    [DllImport(LibObjC)]
    private static extern IntPtr sel_registerName(string name);

    [DllImport(NativeChromeLibrary)]
    private static extern int me_current_left_mouse_click_count();

    [DllImport(NativeChromeLibrary)]
    private static extern void me_window_chrome_prepare(IntPtr nsView);

    [DllImport(NativeChromeLibrary)]
    private static extern void me_window_background_update(IntPtr nsView, double red, double green,
        double blue, double alpha, double cornerRadius);

    [DllImport(NativeChromeLibrary)]
    private static extern void me_window_shadow_update(IntPtr nsView, double cornerRadius,
        [MarshalAs(UnmanagedType.I1)] bool enabled);

    [DllImport(NativeChromeLibrary)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool me_window_toggle_zoom(IntPtr nsView,
        [MarshalAs(UnmanagedType.I1)] bool currentlyMaximized,
        [MarshalAs(UnmanagedType.I1)] bool animate,
        ZoomCompletionCallback completion,
        IntPtr context);

    [DllImport(NativeChromeLibrary)]
    private static extern void me_window_zoom_commit_expand(IntPtr nsView);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool objc_msgSend_getBool(IntPtr receiver, IntPtr selector);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool objc_msgSend_getBool_intptr(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_void(IntPtr receiver, IntPtr selector);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_bool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool value);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_intptr(IntPtr receiver, IntPtr selector, IntPtr value);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_nuint(IntPtr receiver, IntPtr selector, nuint value);
}
