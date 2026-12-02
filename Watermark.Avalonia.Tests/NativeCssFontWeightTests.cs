using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeCssFontWeightTests
{
    [Theory]
    [InlineData(750, new[] { 400, 700 }, 700)]
    [InlineData(780, new[] { 400, 700 }, 700)]
    [InlineData(820, new[] { 400, 700 }, 700)]
    [InlineData(680, new[] { 400, 700 }, 700)]
    [InlineData(750, new[] { 100, 400, 600, 800, 900 }, 800)]
    [InlineData(450, new[] { 300, 400, 500, 600 }, 500)]
    [InlineData(500, new[] { 400, 600 }, 400)]
    [InlineData(350, new[] { 300, 400 }, 300)]
    public void CssFallback_UsesTheAvailableFaceInTheBrowserWeightSearchOrder(int requested, int[] available, int expected)
    { Assert.Equal((FontWeight)expected, NativeCssFontWeight.Match(available.Select(x => (FontWeight)x), (FontWeight)requested)); }
}
