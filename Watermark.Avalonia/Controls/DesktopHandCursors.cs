using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Watermark.Avalonia.Controls;

/// <summary>Owns the open and closed grab cursors for a desktop editing surface.</summary>
internal sealed class DesktopHandCursors : IDisposable
{
    private const int AssetSize = 32;
    private readonly Dictionary<(int Size, bool Grabbing), Cursor> cursors = [];

    public Cursor Get(Control owner, bool grabbing)
    {
        var window = TopLevel.GetTopLevel(owner);
        var size = OperatingSystem.IsWindows()
            ? Math.Max(1, (int)Math.Round(AssetSize * (window?.RenderScaling ?? 1)))
            : HasAppKitWindow(window) ? AssetSize : 0;
        var key = (size, grabbing);
        if (!cursors.TryGetValue(key, out var cursor))
        {
            cursor = size > 0
                ? Load(grabbing, size)
                : new Cursor(grabbing ? StandardCursorType.SizeAll : StandardCursorType.Hand);
            cursors.Add(key, cursor);
        }
        return cursor;
    }

    internal static bool HasAppKitWindow(TopLevel? window) =>
        OperatingSystem.IsMacOS() && window?.TryGetPlatformHandle()?.HandleDescriptor is "NSWindow" or "NSView";

    private static Cursor Load(bool grabbing, int size)
    {
        var asset = grabbing ? "hand_grabbing" : "hand_grab";
        using var stream = AssetLoader.Open(new Uri($"avares://Watermark.NativeUI/Assets/Cursors/{asset}.png"));
        using var bitmap = new Bitmap(stream);
        if (size == AssetSize) return new Cursor(bitmap, new PixelPoint(13, 13));

        // The Windows WebView scales the original cursor pixels without filtering.
        using var scaled = bitmap.CreateScaledBitmap(new PixelSize(size, size), BitmapInterpolationMode.None);
        var hotspot = (int)Math.Round(13d * size / AssetSize);
        return new Cursor(scaled, new PixelPoint(hotspot, hotspot));
    }

    public void Dispose()
    {
        foreach (var cursor in cursors.Values) cursor.Dispose();
        cursors.Clear();
    }
}
