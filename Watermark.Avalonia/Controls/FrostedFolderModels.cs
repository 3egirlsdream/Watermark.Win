using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Watermark.Avalonia.Controls;

public enum FrostedFolderTheme
{
    Warm,
    Light,
    Dark
}

public enum FrostedFolderViewMode
{
    Flat,
    Tilted
}

/// <summary>Represents one preview card displayed inside a frosted PP folder.</summary>
public sealed class FrostedFolderCard
{
    public string Title { get; init; } = string.Empty;

    /// <summary>Optional Skia raster image for real photo thumbnails.</summary>
    public SKImage? Image { get; init; }

    /// <summary>Optional Avalonia bitmap sourced from shared preview caches without re-decoding.</summary>
    public Bitmap? Bitmap { get; init; }

    /// <summary>Optional custom Skia vector renderer operating in the card's inner rectangle.</summary>
    public Action<SKCanvas, SKRect>? VectorRenderer { get; init; }

    /// <summary>Creates a subtle warm archival mount card for empty or loading preview slots.</summary>
    public static FrostedFolderCard CreateArchivalPlaceholder(int slotIndex) => new()
    {
        Title = string.Empty,
        VectorRenderer = (canvas, dest) => DrawArchivalPlaceholder(canvas, dest, slotIndex, coolNeutral: false)
    };

    /// <summary>Creates a cool-white neutral archival mount card matching the Light translucent studio palette.</summary>
    public static FrostedFolderCard CreateCoolArchivalPlaceholder(int slotIndex) => new()
    {
        Title = string.Empty,
        VectorRenderer = (canvas, dest) => DrawArchivalPlaceholder(canvas, dest, slotIndex, coolNeutral: true)
    };

    private static void DrawArchivalPlaceholder(SKCanvas canvas, SKRect dest, int slotIndex, bool coolNeutral)
    {
        var (top, bottom, accent) = coolNeutral
            ? (slotIndex % 3) switch
            {
                0 => (SKColor.Parse("#F7F9FC"), SKColor.Parse("#E9EEF5"), SKColor.Parse("#CDD7E4")),
                1 => (SKColor.Parse("#F2F5FA"), SKColor.Parse("#E2E8F0"), SKColor.Parse("#C0CCDC")),
                _ => (SKColor.Parse("#EDF1F7"), SKColor.Parse("#DAE2EE"), SKColor.Parse("#B4C2D4"))
            }
            : (slotIndex % 3) switch
            {
                0 => (SKColor.Parse("#F5F2EB"), SKColor.Parse("#E7E2D7"), SKColor.Parse("#D5CFC2")),
                1 => (SKColor.Parse("#EFECE4"), SKColor.Parse("#DFD9CC"), SKColor.Parse("#C9C2B3")),
                _ => (SKColor.Parse("#E9E5DC"), SKColor.Parse("#D7D0C2"), SKColor.Parse("#BEB6A6"))
            };

        using (var bg = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(dest.Left, dest.Top),
                new SKPoint(dest.Right, dest.Bottom),
                [top, bottom],
                SKShaderTileMode.Clamp)
        })
        {
            canvas.DrawRect(dest, bg);
        }

        // Minimal editorial photo-mount frame hint
        var insetX = dest.Width * 0.14f;
        var insetY = dest.Height * 0.16f;
        var inner = new SKRect(dest.Left + insetX, dest.Top + insetY, dest.Right - insetX, dest.Bottom - insetY * 1.45f);
        if (inner.Width > 8 && inner.Height > 8)
        {
            using var frame = new SKPaint
            {
                Color = accent.WithAlpha(90),
                IsAntialias = true,
                Style = SKPaintStyle.Fill
            };
            canvas.DrawRoundRect(inner, 3f, 3f, frame);

            using var line = new SKPaint
            {
                Color = accent.WithAlpha(120),
                IsAntialias = true,
                Style = SKPaintStyle.Fill
            };
            var barY = inner.Bottom + Math.Max(6f, dest.Height * 0.06f);
            canvas.DrawRoundRect(new SKRect(inner.Left, barY, inner.Left + inner.Width * 0.62f, barY + 3.5f), 1.75f, 1.75f, line);
            canvas.DrawRoundRect(new SKRect(inner.Left, barY + 7f, inner.Left + inner.Width * 0.38f, barY + 9.5f), 1.25f, 1.25f, line);
        }
    }
}

/// <summary>Data model describing a single frosted PP folder item and its preview stack.</summary>
public sealed class FrostedFolderItem
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Subtitle { get; init; }
    public required string Code { get; init; }
    public string? StatusText { get; init; }
    public Color? StatusForeground { get; init; }
    public Color? StatusBackground { get; init; }
    public IReadOnlyList<FrostedFolderCard> Cards { get; init; } = [];
}

public readonly record struct FrostedShadowSpec(float OffsetX, float OffsetY, float BlurRadius, float Spread, SKColor Color);

/// <summary>Exact visual design tokens for each of the three showcase themes.</summary>
public sealed class FrostedFolderPalette
{
    public required Color CanvasBackground { get; init; }
    public required Color ToolbarBackground { get; init; }
    public required Color ToolbarBorder { get; init; }
    public required Color TextPrimary { get; init; }
    public required Color TextSecondary { get; init; }
    public required Color ChipBackground { get; init; }
    public required Color ChipActiveBackground { get; init; }
    public required Color ChipActiveText { get; init; }
    public required Color ActiveRing { get; init; }

    public required FrostedShadowSpec BackShadowMainRest { get; init; }
    public required FrostedShadowSpec BackShadowContactRest { get; init; }
    public required FrostedShadowSpec BackShadowMainHover { get; init; }
    public required FrostedShadowSpec BackShadowContactHover { get; init; }

    public required SKColor BackGradientStart { get; init; }
    public required SKColor BackGradientEnd { get; init; }
    public required SKColor BackBorder { get; init; }

    public required SKColor FlapGradientStart { get; init; }
    public required SKColor FlapGradientMid { get; init; }
    public required float FlapGradientMidOffset { get; init; }
    public required SKColor FlapGradientEnd { get; init; }
    public required SKColor FlapLabelColor { get; init; }
    public required SKColor FlapRimColor { get; init; }
    public required bool IsDark { get; init; }

    public static FrostedFolderPalette Warm { get; } = new()
    {
        CanvasBackground = Color.Parse("#ECEAE4"),
        ToolbarBackground = Color.FromArgb(199, 255, 255, 255),
        ToolbarBorder = Color.FromArgb(20, 24, 24, 27),
        TextPrimary = Color.Parse("#1F1F1D"),
        TextSecondary = Color.Parse("#6B6860"),
        ChipBackground = Color.FromArgb(15, 24, 24, 27),
        ChipActiveBackground = Color.Parse("#1F1F1D"),
        ChipActiveText = Colors.White,
        ActiveRing = Color.FromArgb(46, 31, 31, 29),
        BackShadowMainRest = new(0, 16, 32, -12, new SKColor(42, 38, 30, 56)),
        BackShadowContactRest = new(0, 4, 10, -2, new SKColor(42, 38, 30, 20)),
        BackShadowMainHover = new(0, 26, 46, -14, new SKColor(42, 38, 30, 71)),
        BackShadowContactHover = new(0, 8, 18, -4, new SKColor(42, 38, 30, 31)),
        BackGradientStart = new SKColor(247, 246, 242, 219),
        BackGradientEnd = new SKColor(226, 223, 215, 184),
        BackBorder = new SKColor(255, 255, 255, 217),
        FlapGradientStart = new SKColor(255, 255, 255, 194),
        FlapGradientMid = new SKColor(244, 243, 239, 143),
        FlapGradientMidOffset = 0.52f,
        FlapGradientEnd = new SKColor(232, 230, 224, 122),
        FlapLabelColor = new SKColor(60, 60, 58, 115),
        FlapRimColor = new SKColor(255, 255, 255, 184),
        IsDark = false
    };

    public static FrostedFolderPalette Light { get; } = new()
    {
        CanvasBackground = Color.Parse("#F5F7FA"),
        ToolbarBackground = Color.FromArgb(224, 255, 255, 255),
        ToolbarBorder = Color.FromArgb(18, 15, 23, 42),
        TextPrimary = Color.Parse("#161E2E"),
        TextSecondary = Color.Parse("#64748B"),
        ChipBackground = Color.FromArgb(14, 15, 23, 42),
        ChipActiveBackground = Color.Parse("#1E293B"),
        ChipActiveText = Colors.White,
        ActiveRing = Color.FromArgb(36, 15, 23, 42),
        BackShadowMainRest = new(0, 14, 28, -10, new SKColor(15, 23, 42, 34)),
        BackShadowContactRest = new(0, 3, 9, -2, new SKColor(15, 23, 42, 16)),
        BackShadowMainHover = new(0, 22, 42, -12, new SKColor(15, 23, 42, 48)),
        BackShadowContactHover = new(0, 7, 16, -4, new SKColor(15, 23, 42, 22)),
        BackGradientStart = new SKColor(248, 250, 252, 240),
        BackGradientEnd = new SKColor(232, 238, 246, 206),
        BackBorder = new SKColor(255, 255, 255, 246),
        FlapGradientStart = new SKColor(255, 255, 255, 214),
        FlapGradientMid = new SKColor(244, 248, 252, 162),
        FlapGradientMidOffset = 0.55f,
        FlapGradientEnd = new SKColor(229, 236, 245, 134),
        FlapLabelColor = new SKColor(51, 65, 85, 128),
        FlapRimColor = new SKColor(255, 255, 255, 224),
        IsDark = false
    };

    public static FrostedFolderPalette Dark { get; } = new()
    {
        CanvasBackground = Color.Parse("#16171A"),
        ToolbarBackground = Color.FromArgb(209, 30, 32, 38),
        ToolbarBorder = Color.FromArgb(23, 255, 255, 255),
        TextPrimary = Color.Parse("#F3F4F6"),
        TextSecondary = Color.Parse("#9CA3AF"),
        ChipBackground = Color.FromArgb(18, 255, 255, 255),
        ChipActiveBackground = Color.Parse("#F3F4F6"),
        ChipActiveText = Color.Parse("#16171A"),
        ActiveRing = Color.FromArgb(56, 255, 255, 255),
        BackShadowMainRest = new(0, 18, 36, -10, new SKColor(0, 0, 0, 148)),
        BackShadowContactRest = new(0, 4, 12, -2, new SKColor(0, 0, 0, 92)),
        BackShadowMainHover = new(0, 28, 54, -12, new SKColor(0, 0, 0, 184)),
        BackShadowContactHover = new(0, 10, 22, -4, new SKColor(0, 0, 0, 115)),
        BackGradientStart = new SKColor(255, 255, 255, 36),
        BackGradientEnd = new SKColor(255, 255, 255, 15),
        BackBorder = new SKColor(255, 255, 255, 56),
        FlapGradientStart = new SKColor(255, 255, 255, 61),
        FlapGradientMid = new SKColor(255, 255, 255, 33),
        FlapGradientMidOffset = 0.55f,
        FlapGradientEnd = new SKColor(255, 255, 255, 20),
        FlapLabelColor = new SKColor(255, 255, 255, 107),
        FlapRimColor = new SKColor(255, 255, 255, 128),
        IsDark = true
    };

    public static FrostedFolderPalette ForTheme(FrostedFolderTheme theme) => theme switch
    {
        FrostedFolderTheme.Light => Light,
        FrostedFolderTheme.Dark => Dark,
        _ => Warm
    };
}
