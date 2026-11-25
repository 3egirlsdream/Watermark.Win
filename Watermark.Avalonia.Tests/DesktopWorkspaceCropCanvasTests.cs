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
    [AvaloniaTheory]
    [InlineData("standard")]
    [InlineData("narrow")]
    [InlineData("wide")]
    [InlineData("short")]
    public void DesktopCropFitsTheOriginalViewportAndSelection(string scenario)
    {
        var (size, expected, settings) = ReadCase(scenario);
        using var canvas = CreateCanvas(settings);
        var window = new Window { Width = size.Width, Height = size.Height, Content = canvas };
        window.Show();
        try
        {
            CheckBounds(expected, canvas.SelectionBounds);
            Assert.Equal(1, canvas.SourceDecodeCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CropEdgeHitAreaAndDoubleClickWorkAwayFromThePaintedHandles()
    {
        var (size, expected, settings) = ReadCase("short");
        using var canvas = CreateCanvas(settings);
        var window = new Window { Width = size.Width, Height = size.Height, Content = canvas };
        window.Show();
        try
        {
            CheckBounds(expected, canvas.SelectionBounds);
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
            var (_, fullSelection, _) = ReadCase("standard");
            CheckBounds(fullSelection.WithY((size.Height - fullSelection.Height) / 2), canvas.SelectionBounds);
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

    private static (Size Size, Rect Selection, WMCropSettings Settings) ReadCase(string scenario)
    {
        using var stream = typeof(DesktopWorkspaceCropCanvasTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopWorkspaceCropCanvasBrowserBaseline.json");
        using var source = JsonDocument.Parse(stream!);
        var sample = source.RootElement.GetProperty("cases").GetProperty(scenario);
        var size = sample.GetProperty("client");
        var rect = sample.GetProperty("selection");
        return (new Size(size[0].GetDouble(), size[1].GetDouble()),
            new Rect(rect[0].GetDouble(), rect[1].GetDouble(), rect[2].GetDouble(), rect[3].GetDouble()),
            sample.GetProperty("settings").Deserialize<WMCropSettings>()!);
    }

    private static void CheckBounds(Rect expected, Rect actual)
    {
        Assert.InRange(actual.X, expected.X - .025, expected.X + .025);
        Assert.InRange(actual.Y, expected.Y - .025, expected.Y + .025);
        Assert.InRange(actual.Width, expected.Width - .025, expected.Width + .025);
        Assert.InRange(actual.Height, expected.Height - .025, expected.Height + .025);
    }
}
