using Avalonia;

namespace Watermark.Avalonia.Controls;

/// <summary>Shared metadata and formatting helpers for Gallery View, Built-in Viewer, and Spacebar QuickLook.</summary>
public static class PhotoPreviewMetadataFormatter
{
    public static string BuildBarMeta(DesktopAssetRow row, PixelSize? displayedPixels, int rotationDegrees, double zoomFactor = 1.0)
    {
        var parts = new List<string>(4);
        var width = row.Facts?.Photo?.Width ?? displayedPixels?.Width;
        var height = row.Facts?.Photo?.Height ?? displayedPixels?.Height;
        if (width is > 0 && height is > 0)
            parts.Add($"{width} × {height}");
        if (row.Facts?.Bytes is > 0 and var bytes)
            parts.Add(FormatBytes(bytes));
        if (zoomFactor > 1.01)
            parts.Add($"{Math.Round(zoomFactor * 100):0}%");
        if (rotationDegrees != 0)
            parts.Add($"{rotationDegrees}°");
        return string.Join(" · ", parts);
    }

    public static string BuildExifSubtitle(DesktopAssetRow row, PixelSize? displayedPixels)
    {
        var parts = new List<string>(6);
        var photo = row.Facts?.Photo;
        var width = photo?.Width ?? displayedPixels?.Width;
        var height = photo?.Height ?? displayedPixels?.Height;
        if (width is > 0 && height is > 0)
            parts.Add($"{width} × {height}");
        if (row.Facts?.Bytes is > 0 and var bytes)
            parts.Add(FormatBytes(bytes));
        if (photo?.FocalLengthMm is > 0 and var focal)
            parts.Add($"{focal:0.##}mm");
        if (photo?.FNumber is > 0 and var fNumber)
            parts.Add($"f/{fNumber:0.#}");
        if (photo?.ExposureSeconds is > 0 and var exposure)
            parts.Add(exposure < 1 ? $"1/{Math.Round(1.0 / exposure):0}s" : $"{exposure:0.##}s");
        if (photo?.Iso is > 0 and var iso)
            parts.Add($"ISO {iso}");
        return string.Join(" · ", parts);
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double value = bytes / 1024.0;
        if (value < 1024) return $"{value:0.##} KB";
        value /= 1024.0;
        if (value < 1024) return $"{value:0.##} MB";
        value /= 1024.0;
        return $"{value:0.##} GB";
    }
}

public sealed record PhotoPreviewHostCapabilities
{
    public bool CanEditWatermark { get; init; }
    public bool CanColorGrade { get; init; }
    public bool CanFavorite { get; init; }
    public bool CanTag { get; init; }
    public bool CanDelete { get; init; }
    public bool CanReveal { get; init; }
    public bool CanOpenDefault { get; init; }
    public bool CanCopyPath { get; init; }
    public bool CanCopyImage { get; init; }
    public bool InfoVisible { get; init; }
}
