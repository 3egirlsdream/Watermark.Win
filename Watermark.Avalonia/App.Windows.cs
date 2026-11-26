using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Watermark.Avalonia;

public sealed partial class App
{
    [SupportedOSPlatform("windows")]
    private static void ConfigureWindowsWorkbench(PhotoWorkspaceWindow window)
    {
        window.Title = "轻影 Litograph";
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        using var icon = AssetLoader.Open(new Uri("avares://Watermark.Avalonia/Assets/app.ico"));
        window.Icon = new WindowIcon(icon);

        // The original WPF dimensions describe the decorated window. Avalonia
        // uses client dimensions for its initial size and resize constraints.
        var frame = GetWindowsFrameInsets(window);
        window.Width -= frame.Width;
        window.Height -= frame.Height;
        window.MinWidth -= frame.Width;
        window.MinHeight -= frame.Height;
    }

    [SupportedOSPlatform("windows")]
    private static (double Width, double Height) GetWindowsFrameInsets(Window window)
    {
        if (window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: var hwnd }) return default;
        const int styleIndex = -16;
        const int extendedStyleIndex = -20;
        const double defaultDpi = 96;
        var scale = (window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary)?.Scaling ?? window.RenderScaling;
        var dpi = (uint)Math.Round(scale * defaultDpi);
        var frame = new NativeRect();
        if (dpi == 0 || !AdjustWindowRectForDpi(ref frame, GetWindowLong(hwnd, styleIndex), GetWindowLong(hwnd, extendedStyleIndex), dpi))
            return default;
        return ((frame.Right - frame.Left) / scale, (frame.Bottom - frame.Top) / scale);
    }

    private static bool AdjustWindowRectForDpi(ref NativeRect frame, uint style, uint extendedStyle, uint dpi) =>
        OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393)
            ? AdjustWindowRectExForDpi(ref frame, style, false, extendedStyle, dpi)
            : AdjustWindowRectEx(ref frame, style, false, extendedStyle);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
    private static extern uint GetWindowLong(nint window, int index);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustWindowRectExForDpi(ref NativeRect frame, uint style, [MarshalAs(UnmanagedType.Bool)] bool hasMenu, uint extendedStyle, uint dpi);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustWindowRectEx(ref NativeRect frame, uint style, [MarshalAs(UnmanagedType.Bool)] bool hasMenu, uint extendedStyle);
}
