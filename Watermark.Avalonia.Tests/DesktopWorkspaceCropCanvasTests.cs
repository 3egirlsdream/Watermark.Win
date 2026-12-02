using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopWorkspaceCropCanvasTests
{
    [AvaloniaFact]
    public void CropEdgeHitAreaAndDoubleClickWorkAwayFromThePaintedHandles()
    {
        var size = new Size(414, 340);
        var settings = WMCropSettings.Identity with { CenterX = .6, CenterY = .46, VisibleWidth = .64, VisibleHeight = .5, AspectPreset = WMCropAspectPreset.Free };
        using var canvas = CreateCanvas(settings);
        var window = new Window { Width = size.Width, Height = size.Height, Content = canvas };
        window.Show();
        try
        {
            var expected = canvas.SelectionBounds;
            Assert.True(expected.Width > 0 && expected.Height > 0);
            var input = new Point(expected.Left + expected.Width * .25, expected.Top - 15);
            var delta = new Vector(0, 18);
            var published = settings;
            canvas.SettingsChanged += value => { published = value; canvas.SetSettings(value); };
            window.MouseDown(input, MouseButton.Left);
            window.MouseMove(input + delta);
            window.MouseUp(input + delta, MouseButton.Left);
            Assert.Equal(expected.Top + delta.Y, canvas.SelectionBounds.Top, 1);
            Assert.Equal(expected.Bottom, canvas.SelectionBounds.Bottom, 1);
            Assert.True(published.VisibleHeight < settings.VisibleHeight);
            Assert.Equal(settings.VisibleWidth, published.VisibleWidth, 7);

            var center = canvas.SelectionBounds.Center;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Assert.Equal(WMCropSettings.Identity with { AspectPreset = WMCropAspectPreset.Free }, published);
            Assert.True(canvas.SelectionBounds.Height > expected.Height);
            Assert.Equal(4d / 3, canvas.SelectionBounds.Width / canvas.SelectionBounds.Height, 4);
            Assert.Equal(1, canvas.SourceDecodeCount);
        }
        finally { window.Close(); }
    }

    private static CropCanvas CreateCanvas(WMCropSettings value)
    {
        var canvas = new CropCanvas { DesktopWorkspaceStyle = true };
        using var bitmap = new SKBitmap(480, 360);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var bytes = data.AsStream();
        canvas.SetSource("crop-reference", bytes, bitmap.Width, bitmap.Height);
        canvas.SetSettings(value);
        return canvas;
    }
}
