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
                var sample = await Measure(weight);
                samples.Add(sample);
                Assert.Equal(400, sample.RootElement.GetProperty("declaredWeight").GetInt32());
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

    [Fact]
    public async Task DesktopToolbarSubtitle_KeepsTheRegularGlyphRasterAfterBoldTextWasLoaded()
    {
        using var regular = await Measure(400, "toolbar-raster");
        using var bold = await Measure(700, "toolbar-raster");
        var expected = regular.RootElement;
        var actual = bold.RootElement;
        Assert.Equal(400, actual.GetProperty("declaredWeight").GetInt32());
        Assert.Equal(expected.GetProperty("renderedFamily").GetString(), actual.GetProperty("renderedFamily").GetString());
        Assert.Equal(expected.GetProperty("advance").GetDouble(), actual.GetProperty("advance").GetDouble());
        Assert.Equal(expected.GetProperty("rasterHash").GetString(), actual.GetProperty("rasterHash").GetString());
    }

    [Fact]
    public async Task DesktopTextEditor_UsesStableOriginalTextAdvancesAndFacesAcrossFirstUseWeights()
    {
        using var normal = await Measure(400, "text-content");
        using var medium = await Measure(500, "text-content");
        using var bold = await Measure(700, "text-content");
        foreach (var group in new[] { "typography", "inputs" })
        {
            var expected = normal.RootElement.GetProperty(group).GetRawText();
            Assert.Equal(expected, medium.RootElement.GetProperty(group).GetRawText());
            Assert.Equal(expected, bold.RootElement.GetProperty(group).GetRawText());
        }

        using var stream = typeof(NativeCssFontMetricsTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopTextTypographyBrowserBaseline.json")!;
        using var original = JsonDocument.Parse(stream);
        var labels = normal.RootElement.GetProperty("typography");
        var inputs = normal.RootElement.GetProperty("inputs");
        var matchesReferenceFont = labels.GetProperty("LIVE PREVIEW").GetProperty("runs")[0].GetProperty("family").GetString() == "MiSans";
        foreach (var item in original.RootElement.GetProperty("typography").EnumerateObject())
        {
            var itemInput = item.Name switch { ".literal-input" => "自定义文字", ".field-control input" => "文字", ".field-search input" => "搜索照片信息", _ => null };
            var measured = itemInput is null ? labels.GetProperty(item.Value.GetProperty("text").GetString()!) : inputs.GetProperty(itemInput);
            Assert.Equal(CssPixels(item.Value, "fontSize"), measured.GetProperty("fontSize").GetDouble());
            Assert.Equal(CssPixels(item.Value, "letterSpacing"), measured.GetProperty("letterSpacing").GetDouble());
            if (item.Name != ".field-search input") Assert.Equal(CssPixels(item.Value, "lineHeight"), measured.GetProperty("lineHeight").GetDouble(), 3);
            if (matchesReferenceFont)
                Assert.InRange(Math.Abs(item.Value.GetProperty("advance").GetDouble() - measured.GetProperty("advance").GetDouble()), 0, .015);
        }

        static double CssPixels(JsonElement json, string property) => double.Parse(json.GetProperty(property).GetString()![..^2], System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<JsonDocument> Measure(int weight, string? scenario = null)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "font-metrics-probe");
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(directory, "Watermark.FontMetrics.Probe.dll"));
        start.ArgumentList.Add(weight.ToString());
        if (scenario is not null) start.ArgumentList.Add(scenario);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        finally { if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); } }
        var output = await stdout;
        var error = await stderr;
        Assert.True(process.ExitCode == 0, output + error);
        var directoryOut = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../artifacts/test-results/font-metrics"));
        Directory.CreateDirectory(directoryOut);
        File.WriteAllText(Path.Combine(directoryOut, scenario is null ? $"first-{weight}.json" : $"{scenario}-first-{weight}.json"), output);
        return JsonDocument.Parse(output);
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
