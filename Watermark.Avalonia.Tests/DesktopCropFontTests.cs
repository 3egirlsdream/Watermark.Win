using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopCropFontTests
{
    [Theory]
    [InlineData(400)]
    [InlineData(500)]
    [InlineData(700)]
    public async Task CropBoldReadout_UsesTheRequestedStyleWithoutChangingGlobalFaces(int firstWeight)
    {
        using var json = await NativeCssFontMetricsTests.Measure(firstWeight, "crop");
        var sample = json.RootElement;
        Assert.Equal("17.2°", sample.GetProperty("text").GetString());
        Assert.Equal(700, sample.GetProperty("declaredWeight").GetInt32());
        var runs = sample.GetProperty("runs").EnumerateArray().ToArray();
        Assert.NotEmpty(runs);
        Assert.All(runs, run => Assert.Equal(700, run.GetProperty("weight").GetInt32()));
        if (OperatingSystem.IsWindows())
        {
            Assert.All(runs, run => Assert.Equal("MiSans", run.GetProperty("family").GetString()));
            // Chromium with the bundled MiSans Bold face at 9 DIP and tabular numerals.
            Assert.InRange(Math.Abs(sample.GetProperty("width").GetDouble() - 25.28125), 0, .01);
        }
        Assert.True(sample.GetProperty("globalFaceUnchanged").GetBoolean());
        Assert.True(sample.GetProperty("globalFaceUsableAfterRemoval").GetBoolean());
    }
}
