using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerNestedResizeTests
{
    [AvaloniaTheory]
    [InlineData("container")]
    [InlineData("logo")]
    [InlineData("horizontal-line")]
    [InlineData("vertical-line")]
    [InlineData("text-width")]
    public async Task ResizeBeyondParentEdge_ReusesTheDraftAndFrame(string kind)
    {
        var imagePath = kind == "logo" ? CreateLogo() : null;
        var node = CreateNode(kind, imagePath);
        var document = CreateDesign(node);
        var vertical = kind == "vertical-line";
        var corner = kind is "container" or "logo";
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            if (kind == "logo") Assert.True(editor.IsLogoAspectRatioLocked("NODE"));
            var before = FindBounds(canvas, "NODE");
            var parent = FindBounds(canvas, "PARENT");
            var original = Global.CanvasSerialize(editor.Draft);
            var x = before.X + before.Width * (vertical ? .5 : 1);
            var y = before.Y + before.Height * (vertical || corner ? 1 : .5);
            var start = canvas.TranslatePoint(new Point(parent.X + x, parent.Y + y).Transform(canvas.ViewTransform), window)!.Value;
            var direction = vertical ? new Vector(0, 1) : new Vector(1, 0);
            var cross = corner ? default : vertical ? new Vector(3, 0) : new Vector(0, 3);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + direction * 34 + cross);
            await Settled(window);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = renderer.Metrics!;
            var frame = canvas.CurrentFrame;
            var clamped = Global.CanvasSerialize(editor.Draft);
            Assert.NotEqual(original, clamped);

            foreach (var distance in new[] { 48, 60, 72, 48 })
            {
                window.MouseMove(start + direction * distance + cross);
                await Settled(window);
                Assert.Same(frame, canvas.CurrentFrame);
                Assert.Equal(clamped, Global.CanvasSerialize(editor.Draft));
            }
            window.MouseUp(start + direction * 48 + cross, MouseButton.Left);
            await Settled(window);

            var updated = FindBounds(canvas, "NODE");
            var resized = WMControlTree.Find(editor.Draft, "NODE")!;
            var updatedParent = FindBounds(canvas, "PARENT");
            Assert.Equal((parent.X, parent.Y, parent.Width, parent.Height), (updatedParent.X, updatedParent.Y, updatedParent.Width, updatedParent.Height));
            Assert.Equal("PARENT", resized.PNode!.PID);
            Assert.Equal(clamped, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(metrics.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(metrics.LayoutCount, renderer.Metrics.LayoutCount);
            Assert.Equal(metrics.LayerRasterCount, renderer.Metrics.LayerRasterCount);
            Assert.Equal(metrics.CompositeCount, renderer.Metrics.CompositeCount);
            Assert.Equal(metrics.EncodeCount, renderer.Metrics.EncodeCount);
            Assert.Equal(2, editor.HistoryCount);
            Assert.Equal(before.X, updated.X, 3);
            Assert.Equal(before.Y, updated.Y, 3);
            if (vertical) Assert.Equal(parent.Height, updated.Y + updated.Height, 3);
            else Assert.Equal(parent.Width, updated.X + updated.Width, 3);
            if (kind == "container") Assert.Equal(before.Height, updated.Height, 6);
            if (kind == "logo") Assert.Equal(before.Width / before.Height, updated.Width / updated.Height, 6);
            if (resized is WMLine line)
            {
                Assert.Equal(3, line.Thickness);
                Assert.Equal(vertical ? before.Width : before.Height, vertical ? updated.Width : updated.Height, 6);
            }
            if (resized is WMText text)
            {
                Assert.Equal(4, text.FontSize);
                Assert.True(text.Style.Height.IsAuto);
            }
            Assert.True(editor.Undo());
            await Settled(window);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
            if (imagePath is not null) File.Delete(imagePath);
        }
    }

    private static string CreateLogo()
    {
        var path = Path.Combine(Path.GetTempPath(), $"watermark-boundary-{Guid.NewGuid():N}.png");
        using var image = new SKBitmap(24, 16);
        image.Erase(SKColors.Blue);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static IWMControl CreateNode(string kind, string? imagePath)
    {
        IWMControl node = kind switch
        {
            "container" => new WMContainer { BackgroundColor = "#FFABCDEF" },
            "logo" => new WMLogo { Path = imagePath! },
            "horizontal-line" => new WMLine { Thickness = 3, Color = "#FF234567" },
            "vertical-line" => new WMLine { Thickness = 3, Color = "#FF234567", Orientation = Orientation.Vertical },
            "text-width" => new WMText { FontSize = 4, Exifs = [new() { Prefix = "Watermark V2" }] },
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        node.ID = "NODE";
        node.PNode = new(0, "PARENT");
        node.Style = new WMStyle
        {
            Position = WMPosition.Absolute, Left = WMStyleLength.Percent(15d / 340 * 100), Top = WMStyleLength.Percent(25d / 210 * 100),
            Width = kind == "vertical-line" ? WMStyleLength.Auto() : WMStyleLength.Percent(288d / 340 * 100),
            Height = kind switch
            {
                "horizontal-line" or "text-width" => WMStyleLength.Auto(),
                "vertical-line" => WMStyleLength.Percent(172d / 210 * 100),
                _ => WMStyleLength.Percent(52.432 / 210 * 100)
            }
        };
        return node;
    }

    private static WMCanvas CreateDesign(IWMControl node) => new()
    {
        Name = "嵌套节点边界", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF",
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
        Children = [new WMContainer
        {
            ID = "PARENT", PNode = new(0, "0"), Controls = [node],
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(24), Top = WMStyleLength.Percent(31),
                Width = WMStyleLength.Percent(340d / 1080 * 100), Height = WMStyleLength.Percent(210d / 810 * 100) }
        }]
    };

    private static WMDesignBounds FindBounds(TemplateCanvas canvas, string id) => canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == id).Bounds;
    private static Task Settled(MainWindow window) => ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));
}
