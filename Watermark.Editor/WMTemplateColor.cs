using System.Globalization;
using SkiaSharp;

namespace Watermark.Editor;

/// <summary>Template colors place alpha last (#RRGGBBAA), unlike Avalonia/Skia's ARGB parser.</summary>
public static class WMTemplateColor
{
    public static bool TryParse(string? value, out SKColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var hex = value.Trim().TrimStart('#');
        if (hex.Length is not (6 or 8)
            || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgba)) return false;
        if (hex.Length == 6) rgba = (rgba << 8) | 0xff;
        color = new SKColor((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba);
        return true;
    }
}
