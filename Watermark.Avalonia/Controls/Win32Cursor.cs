using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Input;

namespace Watermark.Avalonia.Controls;

internal static class Win32Cursor
{
    public static bool TryGetScreenPosition(out PixelPoint position)
    {
        if (OperatingSystem.IsWindows() && GetCursorPos(out var native))
        {
            position = new PixelPoint(native.X, native.Y);
            return true;
        }
        position = default;
        return false;
    }

    public static KeyModifiers GetDragModifiers()
    {
        const int shiftKey = 0x10, altKey = 0x12;
        var modifiers = GetKeyState(shiftKey) < 0 ? KeyModifiers.Shift : KeyModifiers.None;
        if (GetKeyState(altKey) < 0) modifiers |= KeyModifiers.Alt;
        return modifiers;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint { public int X, Y; }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out ScreenPoint point);
    [DllImport("user32.dll")] private static extern short GetKeyState(int key);
}
