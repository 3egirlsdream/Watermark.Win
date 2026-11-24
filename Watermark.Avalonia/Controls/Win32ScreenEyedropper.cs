using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Watermark.Avalonia.Controls;

/// <summary>Samples one display pixel after a user starts the Windows eyedropper.</summary>
internal sealed class Win32ScreenEyedropper : IDisposable
{
    private const uint SetCursorMessage = 0x0020;
    private const uint ActivateApp = 0x001C;
    private const uint CancelMode = 0x001F;
    private const uint KeyDown = 0x0100;
    private const uint LeftDown = 0x0201;
    private const uint LeftUp = 0x0202;
    private const uint RightDown = 0x0204;
    private const uint RightUp = 0x0205;
    private const uint CaptureChanged = 0x0215;
    private const int EscapeKey = 0x1B;
    private const int CrossCursor = 32515;
    private readonly TopLevel window;
    private readonly nint handle;
    private readonly Action<Color?> completed;
    private readonly nint cursor, previousCursor;
    private bool disposed;

    private Win32ScreenEyedropper(TopLevel window, nint handle, Action<Color?> completed)
    {
        this.window = window;
        this.handle = handle;
        this.completed = completed;
        cursor = LoadCursorW(0, CrossCursor);
        previousCursor = GetCursor();
        Win32Properties.AddWndProcHookCallback(window, HandleMessage);
    }

    public static bool CanStart(TopLevel? window) => OperatingSystem.IsWindows() && window?.TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: not 0 };

    public static Win32ScreenEyedropper? TryStart(TopLevel? window, Action<Color?> completed)
    {
        if (!CanStart(window) || GetCapture() != 0) return null;
        var handle = window!.TryGetPlatformHandle()!.Handle;
        var picker = new Win32ScreenEyedropper(window, handle, completed);
        SetCapture(handle);
        if (GetCapture() == handle)
        {
            SetCursor(picker.cursor);
            return picker;
        }
        picker.Dispose();
        return null;
    }

    private nint HandleMessage(nint hwnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        if (disposed) return 0;
        switch (msg)
        {
            case SetCursorMessage:
                SetCursor(cursor);
                handled = true;
                return 1;
            case LeftDown:
            case RightDown:
                handled = true;
                break;
            case LeftUp:
                handled = true;
                Finish(ReadPixel());
                break;
            case RightUp:
            case KeyDown when wParam == EscapeKey:
                handled = true;
                Finish(null);
                break;
            case CancelMode:
            case CaptureChanged:
            case ActivateApp when wParam == 0:
                Finish(null);
                break;
        }
        return 0;
    }

    private static Color? ReadPixel()
    {
        if (!GetCursorPos(out var point)) return null;
        var dc = GetDC(0);
        if (dc == 0) return null;
        try
        {
            var pixel = GetPixel(dc, point.X, point.Y);
            return pixel == uint.MaxValue ? null : Color.FromRgb((byte)pixel, (byte)(pixel >> 8), (byte)(pixel >> 16));
        }
        finally { ReleaseDC(0, dc); }
    }

    private void Finish(Color? result)
    {
        Dispose();
        Dispatcher.UIThread.Post(() => completed(result));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Win32Properties.RemoveWndProcHookCallback(window, HandleMessage);
        if (GetCapture() == handle) ReleaseCapture();
        if (GetCursor() == cursor) SetCursor(previousCursor);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint { public int X, Y; }

    [DllImport("user32.dll")] private static extern nint SetCapture(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetCapture();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint instance, nint cursor);
    [DllImport("user32.dll")] private static extern nint SetCursor(nint cursor);
    [DllImport("user32.dll")] private static extern nint GetCursor();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out ScreenPoint point);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(nint dc, int x, int y);
}
