using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>Numeric crop edits migrate legacy input once and retain the shared planner's normalized settings.</summary>
public static class WMPosterCropEditor
{
    public static double ReadAspect(WMPosterAssetCrop crop, int width, int height)
    {
        if (crop.Settings is null) return crop.AspectRatio;
        var settings = crop.ResolveSettings(width, height);
        var sourceAspect = settings.QuarterTurns % 2 == 0 ? width / (double)height : height / (double)width;
        var aspect = settings.VisibleWidth * sourceAspect / settings.VisibleHeight;
        return Math.Abs(aspect - sourceAspect) < .000001 ? 0 : aspect;
    }

    public static void SetAspect(WMPosterAssetCrop crop, int width, int height, double value)
    {
        var prior = crop.ResolveSettings(width, height);
        var plane = prior.QuarterTurns % 2 == 0 ? (width, height) : (height, width);
        var requested = new WMPosterAssetCrop { AspectRatio = value }.ResolveSettings(plane.Item1, plane.Item2);
        crop.SetSettings(requested with { CenterX = prior.CenterX, CenterY = prior.CenterY, QuarterTurns = prior.QuarterTurns,
            FlipHorizontal = prior.FlipHorizontal, FlipVertical = prior.FlipVertical, StraightenDegrees = prior.StraightenDegrees }, width, height);
    }

    public static void SetRotation(WMPosterAssetCrop crop, int width, int height, double value) =>
        crop.SetSettings(crop.ResolveSettings(width, height) with { StraightenDegrees = value }, width, height);
}
