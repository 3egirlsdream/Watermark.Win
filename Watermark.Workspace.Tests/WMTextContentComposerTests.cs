using SkiaSharp;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMTextContentComposerTests
{
    [Fact]
    public void Preview_MixesLiteralMetadataAndExplicitLineBreak()
    {
        var entries = new[]
        {
            new WMExifConfigInfo { Prefix = "SHOT ON", SeparatorAfter = " " },
            new WMExifConfigInfo { Key = "Make", SeparatorAfter = " " },
            new WMExifConfigInfo { Key = "Model", SeparatorAfter = "\n" },
            new WMExifConfigInfo
            {
                Key = "DateTimeOriginal",
                DateTimeFormat = "yyyy.MM.dd",
                SeparatorAfter = string.Empty
            }
        };

        var result = WMTextContentPreview.Resolve(entries);

        Assert.Equal("SHOT ON FUJIFILM X-T5\n2024.04.04", result);
    }

    [Fact]
    public void Preview_UsesFallbackOnlyWhenRuntimeMetadataIsMissing()
    {
        var entry = new WMExifConfigInfo
        {
            Key = "Model",
            Value = "X-T5",
            Prefix = "[",
            Suffix = "]",
            EmptyValueFallback = "—"
        };

        var result = WMTextContentPreview.Resolve(
            [entry],
            new Dictionary<string, string>());

        Assert.Equal("[—]", result);
    }

    [Fact]
    public void Preview_LegacyNullSeparatorStillUsesSingleSpace()
    {
        var result = WMTextContentPreview.Resolve(
        [
            new WMExifConfigInfo { Prefix = "A" },
            new WMExifConfigInfo { Prefix = "B" }
        ]);

        Assert.Equal("A B", result);
    }

    [Fact]
    public void Renderer_RespectsExplicitSeparator()
    {
        var canvas = new WMCanvas
        {
            LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion,
            ImageProperties = new WMImage { Show = true }
        };
        var text = new WMText
        {
            FontSize = 5,
            Exifs =
            [
                new WMExifConfigInfo { Prefix = "A", SeparatorAfter = string.Empty },
                new WMExifConfigInfo { Prefix = "B", SeparatorAfter = string.Empty }
            ]
        };
        var root = new WMContainer
        {
            BackgroundColor = "#00000000",
            Style = new WMStyle
            {
                Position = WMPosition.Absolute,
                Width = WMStyleLength.Percent(80),
                Height = WMStyleLength.Percent(30),
                Left = WMStyleLength.Percent(10),
                Top = WMStyleLength.Percent(10),
                FlexDirection = Orientation.Horizontal,
                JustifyContent = WMJustifyContent.Start,
                AlignItems = WMAlignItems.Center
            },
            Controls = [text]
        };
        canvas.Children.Add(root);
        canvas.Exif[canvas.ID] = new Dictionary<string, string>();

        using var source = new SKBitmap(1080, 720, SKColorType.Bgra8888, SKAlphaType.Premul);
        source.Erase(SKColors.White);
        var helper = new WatermarkHelper();

        using var compact = helper.RenderSrgbSurfaceWithLayout(canvas, source).Bitmap;
        var compactWidth = text.Width;

        text.Exifs[0].SeparatorAfter = " ";
        using var spaced = helper.RenderSrgbSurfaceWithLayout(canvas, source).Bitmap;

        Assert.True(text.Width > compactWidth);
    }
}
