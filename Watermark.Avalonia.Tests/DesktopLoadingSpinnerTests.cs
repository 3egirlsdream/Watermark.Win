using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopLoadingSpinnerTests
{
    public static IEnumerable<object[]> Frames => new[] { 0, 175, 350, 525, 700, 875, 1050, 1225, 1399, 1400, 1575, 2800 }
        .SelectMany(time => new[] { new object[] { time, 1 }, new object[] { time, 2 } });

    [AvaloniaTheory]
    [MemberData(nameof(Frames))]
    public void Circle_MatchesOriginalBrowserVectorRasterAtPinnedAnimationTime(int milliseconds, int scale)
    {
        using var json = JsonDocument.Parse(typeof(DesktopLoadingSpinnerTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopSpinnerBrowserBaseline.json")!);
        var sample = json.RootElement.GetProperty("cases").EnumerateArray().Single(s => s.GetProperty("milliseconds").GetInt32() == milliseconds);
        using var expected = SKBitmap.Decode(Convert.FromBase64String(sample.GetProperty("rasters").GetProperty(scale.ToString()).GetString()!));
        var spinner = new DesktopLoadingSpinner { Elapsed = TimeSpan.FromMilliseconds(milliseconds) };
        var window = new Window { Content = spinner, Width = 24, Height = 24 }; window.Show(); window.UpdateLayout();
        try
        {
            Assert.Equal(sample.GetProperty("width").GetDouble(), spinner.Bounds.Width); Assert.Equal(sample.GetProperty("height").GetDouble(), spinner.Bounds.Height);
            static double[] Numbers(string value) => Regex.Matches(value, @"[-+]?(?:\d*\.)?\d+(?:e[-+]?\d+)?").Select(m => double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var frame = spinner.Frame; var transform = Numbers(sample.GetProperty("transform").GetString()!); var radians = frame.RotationDegrees * Math.PI / 180;
            Assert.InRange(Math.Abs(Math.Cos(radians) - transform[0]), 0, .00001); Assert.InRange(Math.Abs(Math.Sin(radians) - transform[1]), 0, .00001);
            Assert.InRange(Math.Abs(frame.DashLength - Numbers(sample.GetProperty("dashArray").GetString()!)[0]), 0, .01);
            Assert.InRange(Math.Abs(frame.DashOffset - Numbers(sample.GetProperty("dashOffset").GetString()!)[0]), 0, .01);
            var stroke = Numbers(sample.GetProperty("stroke").GetString()!);
            using var target = new RenderTargetBitmap(new PixelSize(24 * scale, 24 * scale), new Vector(96 * scale, 96 * scale)); target.Render(spinner);
            using var bytes = new MemoryStream(); target.Save(bytes); using var actual = SKBitmap.Decode(bytes.ToArray());
            Assert.Equal(expected.Info.Size, actual.Info.Size);
            var errors = new List<int>(); var maximumAlphaDelta = 0;
            var actualMask = new List<(int X, int Y)>(); var expectedMask = new List<(int X, int Y)>();
            static int Premul(byte value, byte alpha) => (value * alpha + 127) / 255;
            for (var y = 0; y < actual.Height; y++) for (var x = 0; x < actual.Width; x++)
            {
                var a = actual.GetPixel(x, y); var e = expected.GetPixel(x, y); var alpha = Math.Abs(a.Alpha - e.Alpha); maximumAlphaDelta = Math.Max(maximumAlphaDelta, alpha);
                errors.AddRange([Math.Abs(Premul(a.Red, a.Alpha) - Premul(e.Red, e.Alpha)), Math.Abs(Premul(a.Green, a.Alpha) - Premul(e.Green, e.Alpha)), Math.Abs(Premul(a.Blue, a.Alpha) - Premul(e.Blue, e.Alpha)), alpha]);
                if (a.Alpha >= 128) actualMask.Add((x, y)); if (e.Alpha >= 128) expectedMask.Add((x, y));
                if (a.Alpha >= 240) { Assert.InRange(Math.Abs(a.Red - stroke[0]), 0, 1); Assert.InRange(Math.Abs(a.Green - stroke[1]), 0, 1); Assert.InRange(Math.Abs(a.Blue - stroke[2]), 0, 1); }
            }
            Assert.NotEmpty(actualMask); Assert.NotEmpty(expectedMask);
            static double DirectedDistance(List<(int X, int Y)> from, List<(int X, int Y)> to) => from.Max(p => to.Min(q => Math.Sqrt(Math.Pow(p.X - q.X, 2) + Math.Pow(p.Y - q.Y, 2))));
            var maskDistance = Math.Max(DirectedDistance(actualMask, expectedMask), DirectedDistance(expectedMask, actualMask));
            var mean = errors.Average(); var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../.."));
            File.WriteAllText(Path.Combine(root, $"artifacts/test-results/native-spinner-{milliseconds}-{scale}.json"), JsonSerializer.Serialize(new { milliseconds, scale, frame, meanPremultipliedError = mean, maximumAlphaDelta, maskDistancePhysicalPixels = maskDistance }));
            File.WriteAllBytes(Path.Combine(root, $"artifacts/test-results/native-spinner-{milliseconds}-{scale}.png"), bytes.ToArray());
            // Edge and pinned Skia 88 differ in antialias coverage. Exact CSS values
            // are checked above; raster masks may differ by at most one physical pixel.
            Assert.True(maskDistance <= 1 && mean <= 4, $"t={milliseconds}, scale={scale}: mask distance={maskDistance}, max alpha={maximumAlphaDelta}, mean premultiplied error={mean:F5}");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task BusyClock_PausesOnHideContinuesAcrossMediaUpdatesAndRestartsAfterIdleOrDetach()
    {
        using var view = new DesktopPreviewControls(new Image(), new Control { IsVisible = false }, new Control { IsVisible = false });
        view.Present("one", true, "模板预览", true, false, true);
        var parent = new Grid { Children = { view } }; var window = new Window { Content = parent, Width = 660, Height = 650 }; window.Show(); window.UpdateLayout();
        var spinner = view.GetVisualDescendants().OfType<DesktopLoadingSpinner>().Single();
        void Tick() { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); }
        try
        {
            Tick(); await Task.Delay(30); Tick(); Assert.True(spinner.Elapsed > TimeSpan.Zero);
            var elapsed = spinner.Elapsed; view.Present("two", true, "调色预览", true, false, true); Assert.Equal(elapsed, spinner.Elapsed);
            parent.IsVisible = false; Tick(); var paused = spinner.Elapsed; await Task.Delay(80); Tick(); Assert.Equal(paused, spinner.Elapsed);
            parent.IsVisible = true; Assert.Equal(paused, spinner.Elapsed); Tick();
            var resumed = spinner.Elapsed; Assert.InRange(resumed - paused, TimeSpan.Zero, TimeSpan.FromMilliseconds(80));
            await Task.Delay(30); Tick(); Assert.True(spinner.Elapsed > resumed);
            view.Present("two", true, "调色预览", false, false, true); Assert.Equal(TimeSpan.Zero, spinner.Elapsed); Tick(); Assert.Equal(TimeSpan.Zero, spinner.Elapsed);
            view.Present("two", true, "调色预览", true, false, true); Assert.Equal(TimeSpan.Zero, spinner.Elapsed); Tick(); await Task.Delay(30); Tick(); Assert.True(spinner.Elapsed > TimeSpan.Zero);
            parent.Children.Clear(); Assert.Equal(TimeSpan.Zero, spinner.Elapsed); parent.Children.Add(view); Tick(); await Task.Delay(30); Tick(); Assert.True(spinner.Elapsed > TimeSpan.Zero);
            view.Dispose(); parent.Children.Clear(); parent.Children.Add(view); Tick(); await Task.Delay(30); Tick(); Assert.Equal(TimeSpan.Zero, spinner.Elapsed);
        }
        finally { window.Close(); }
    }
}
