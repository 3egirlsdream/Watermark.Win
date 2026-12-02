using SkiaSharp;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeLineRenderingTests
{
    [AvaloniaFact]
    public async Task RootLine_AfterCloningAndWithSiblingContent_RemainsVisibleInTheCanvasControl()
    {
        var document = new WMCanvas { LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }, ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF" };
        var container = new WMContainer { ID = "BOX", BackgroundColor = "#E5EAF3FF", Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(10), Top = WMStyleLength.Percent(10), Width = WMStyleLength.Percent(70), Height = WMStyleLength.Percent(60) } };
        container.Controls.Add(new WMText { ID = "TEXT", Exifs = [new() { Prefix = "Litograph / 2026" }] }); document.Children.Add(container);
        document.Children.Add(new WMLine { ID = "LINE", Thickness = 2, Color = "#4318FFFF", Style = new() { Position = WMPosition.Absolute, Top = WMStyleLength.Percent(85), Left = WMStyleLength.Percent(10), Width = WMStyleLength.Percent(70) } });
        var editor = WMTemplateEditorState.Create(document);
        await using var renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        using var frame = await renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial());
        Assert.NotNull(frame);
        Assert.Contains(Assert.IsType<SKBitmap>(frame.Surface).Pixels, Purple);
        using var canvas = new TemplateCanvas { Editor = editor }; canvas.Present(frame);
        var window = new Window { Width = 487, Height = 760, Content = canvas }; window.Show(); window.UpdateLayout();
        try
        {
            using var raster = new RenderTargetBitmap(new PixelSize(487, 760)); raster.Render(canvas);
            using var png = new MemoryStream(); raster.Save(png); png.Position = 0; using var pixels = SKBitmap.Decode(png);
            Assert.Contains(pixels.Pixels, Purple);
        }
        finally { window.Close(); }
    }

    private static bool Purple(SKColor pixel) => pixel.Blue > pixel.Red + 20 && pixel.Blue > pixel.Green + 20;

    [Theory]
    [InlineData(0, 2)]
    [InlineData(70, 2)]
    [InlineData(0, 4)]
    [InlineData(70, 4)]
    public async Task RootLine_WithExplicitStyleLength_ProducesVisiblePixelsAndMatchesSharedRenderer(double legacyPercent, int thickness)
    {
        var canvas = new WMCanvas
        {
            LayoutSchemaVersion = 2,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 },
            ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF"
        };
        canvas.Children.Add(new WMLine
        {
            ID = "LINE", Percent = legacyPercent, Thickness = thickness, Color = "#4318FFFF",
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(10), Top = WMStyleLength.Percent(85), Width = WMStyleLength.Percent(70) }
        });
        await using var renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        using var frame = await renderer.RenderAsync(canvas, WMTemplateChangeSet.Initial());
        Assert.NotNull(frame);
        var bounds = Assert.Single(frame.Frame.Layers).Bounds;
        var surface = Assert.IsType<SKBitmap>(frame.Surface);
        var colored = surface.Pixels.Count(pixel => pixel.Blue > pixel.Red + 20 && pixel.Blue > pixel.Green + 20);
        Assert.True(colored > 0, $"No purple line pixels: thickness={thickness}; legacy={legacyPercent}; bounds={bounds}; output={surface.Width}x{surface.Height}.");
        var exported = await renderer.FlushAsync();
        var canonical = await new WatermarkHelper().GenerationDesignPreviewAsync(canvas, null);
        using var actual = SKBitmap.Decode(exported!.ImageBytes); using var expected = SKBitmap.Decode(canonical.ImageBytes);
        Assert.Equal(expected.Pixels, actual.Pixels);
    }
}
