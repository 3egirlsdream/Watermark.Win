using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeCssFontMetricsTests
{
    [Fact]
    public async Task DesktopNormalText_IsIndependentOfWhichWeightWasRequestedFirst()
    {
        var samples = new List<JsonDocument>();
        try
        {
            foreach (var weight in new[] { 400, 500, 700 })
            {
                var directory = Path.Combine(AppContext.BaseDirectory, "font-metrics-probe");
                var start = new ProcessStartInfo("dotnet") { WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                start.ArgumentList.Add(Path.Combine(directory, "Watermark.FontMetrics.Probe.dll")); start.ArgumentList.Add(weight.ToString());
                using var process = Process.Start(start)!; var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                try { await process.WaitForExitAsync(timeout.Token); }
                finally { if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); } }
                var output = await stdout; var error = await stderr; Assert.True(process.ExitCode == 0, output + error);
                var directoryOut = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../artifacts/test-results/font-metrics")); Directory.CreateDirectory(directoryOut);
                File.WriteAllText(Path.Combine(directoryOut, $"first-{weight}.json"), output);
                var sample = JsonDocument.Parse(output); samples.Add(sample); Assert.Equal(400, sample.RootElement.GetProperty("declaredWeight").GetInt32());
            }
            var regular = samples[0].RootElement;
            foreach (var sample in samples.Skip(1))
            {
                Assert.Equal(regular.GetProperty("runs").GetRawText(), sample.RootElement.GetProperty("runs").GetRawText());
                Assert.Equal(regular.GetProperty("width").GetDouble(), sample.RootElement.GetProperty("width").GetDouble());
                Assert.Equal(regular.GetProperty("height").GetDouble(), sample.RootElement.GetProperty("height").GetDouble());
            }
        }
        finally { foreach (var sample in samples) sample.Dispose(); }
    }

    [AvaloniaTheory]
    [InlineData("plain")][InlineData("wrap")][InlineData("ellipsis")][InlineData("rtl")][InlineData("spacing")][InlineData("bold")]
    public void CssTextLayout_PreservesNativeParagraphBehaviorAndDeclaredWeight(string scenario)
    {
        var actual = (TextBlock)Activator.CreateInstance(typeof(DesktopMediaStrip).Assembly.GetType("Watermark.Avalonia.Controls.NativeCssTextBlock", true)!, true)!;
        var family = new FontFamily("MiSans, Arial, sans-serif");
        actual.Text = "4 张 · Photo 123 abc 中文 / العربية"; actual.FontFamily = family; actual.FontSize = 11; actual.LineHeight = 16; actual.Foreground = Brushes.Black;
        if (scenario == "wrap") actual.TextWrapping = TextWrapping.Wrap;
        if (scenario == "ellipsis") actual.TextTrimming = TextTrimming.CharacterEllipsis;
        if (scenario == "rtl") actual.FlowDirection = FlowDirection.RightToLeft;
        if (scenario == "spacing") { actual.LetterSpacing = .3; actual.LineSpacing = 3; actual.Text = "4 张\n第二行 123"; }
        if (scenario == "bold") actual.FontWeight = (FontWeight)720;
        var resolved = scenario == "bold" ? new Typeface(family, FontStyle.Normal, (FontWeight)720) : NativeCssFontWeight.SystemTypeface(family, FontWeight.Normal);
        var expected = new TextBlock { Text = actual.Text, FontFamily = resolved.FontFamily, FontWeight = resolved.Weight, FontSize = actual.FontSize, LineHeight = actual.LineHeight, LineSpacing = actual.LineSpacing, LetterSpacing = actual.LetterSpacing, Foreground = actual.Foreground, FlowDirection = actual.FlowDirection, TextWrapping = actual.TextWrapping, TextTrimming = actual.TextTrimming };
        var constraint = new Size(scenario == "plain" ? 800 : 95, 200); actual.Measure(constraint); expected.Measure(constraint); actual.Arrange(new Rect(constraint)); expected.Arrange(new Rect(constraint));
        Assert.Equal(scenario == "bold" ? (FontWeight)720 : FontWeight.Normal, actual.FontWeight);
        Assert.Equal(expected.TextLayout.TextLines.Count, actual.TextLayout.TextLines.Count);
        Assert.Equal(expected.TextLayout.Height, actual.TextLayout.Height);
        Assert.Equal(expected.TextLayout.WidthIncludingTrailingWhitespace, actual.TextLayout.WidthIncludingTrailingWhitespace);
        Assert.Equal(expected.TextLayout.TextLines.Select(line => line.Width), actual.TextLayout.TextLines.Select(line => line.Width));
    }
}
