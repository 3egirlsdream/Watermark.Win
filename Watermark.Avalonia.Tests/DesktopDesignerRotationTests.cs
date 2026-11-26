using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerRotationTests
{
    // WebView2 at 200% system scaling, with a 900 × 640 DIP client area.
    [AvaloniaTheory]
    [InlineData(false, .319, 374.055084, 272.808594, 28, 15, false, 40.1805)]
    [InlineData(false, .319, 374.055084, 272.808594, -24, 12, true, -30)]
    [InlineData(false, .22, 389.970642, 281.902344, -26, 13, false, -38.5215)]
    [InlineData(true, .319, 382.662735, 267.908340, 28, 15, false, 20.5379)]
    [InlineData(true, .319, 382.662735, 267.908340, -24, 12, true, -45)]
    [InlineData(true, .22, 398.548660, 279.042374, -26, 13, false, -57.5839)]
    public async Task Rotation_UsesTheOriginalScreenHandleAndPointerAngle(
        bool transformed, double zoom, double gripX, double gripY, int dx, int dy, bool shift, double expected)
    {
        var window = new MainWindow(Design(transformed)) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            canvas.SetZoom(zoom);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var initial = renderer.Metrics!;
            var original = Global.CanvasSerialize(editor.Draft);
            var grip = new Point(gripX, gripY);
            AssertGripColor(canvas, grip, window);

            var start = new Point(Math.Round(grip.X), Math.Round(grip.Y));
            var end = start + new Vector(dx, dy);
            var modifiers = shift ? RawInputModifiers.Shift : RawInputModifiers.None;
            window.MouseDown(start, MouseButton.Left, modifiers);
            window.MouseMove(end, modifiers);
            await Settled(window);
            var rotated = Global.CanvasSerialize(editor.Draft);
            var drawing = canvas.CurrentFrame;
            if (shift)
            {
                end += new Vector(.02, .02);
                window.MouseMove(end, modifiers);
                await Settled(window);
                Assert.Same(drawing, canvas.CurrentFrame);
                Assert.Equal(rotated, Global.CanvasSerialize(editor.Draft));
            }
            window.MouseUp(end, MouseButton.Left, modifiers);
            await Settled(window);

            var parent = Assert.IsType<WMContainer>(Assert.Single(editor.Draft.Children));
            var node = Assert.IsType<WMContainer>(Assert.Single(parent.Controls));
            Assert.InRange(Math.Abs(node.Style.Transform.Rotation - expected), 0, .02);
            Assert.Equal((transformed ? .88 : 1, transformed ? 1.12 : 1),
                (node.Style.Transform.ScaleX, node.Style.Transform.ScaleY));
            Assert.Equal((0d, 0d), (node.Style.Transform.OffsetXPercent, node.Style.Transform.OffsetYPercent));
            Assert.Equal(transformed ? 24 : 0, parent.Style.Transform.Rotation);
            Assert.Equal("PARENT", node.PNode!.PID);
            Assert.Equal(rotated, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(2, editor.HistoryCount);
            Assert.True(canvas.CurrentFrame!.IsExact);
            Assert.Equal(initial.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(initial.LayoutCount, renderer.Metrics.LayoutCount);
            Assert.Equal(initial.EncodeCount, renderer.Metrics.EncodeCount);
            Assert.True(editor.Undo());
            await Settled(window);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.True(editor.Redo());
            await Settled(window);
            Assert.Equal(rotated, Global.CanvasSerialize(editor.Draft));
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    private static void AssertGripColor(TemplateCanvas canvas, Point clientGrip, MainWindow window)
    {
        var grip = window.TranslatePoint(clientGrip, canvas)!.Value;
        const double scale = 2;
        using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, scale));
        using (var context = bitmap.CreateDrawingContext())
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            canvas.Render(context);
        using var data = new MemoryStream();
        bitmap.Save(data);
        data.Position = 0;
        using var pixels = SKBitmap.Decode(data);
        Assert.Equal(new SKColor(23, 105, 224), pixels.GetPixel((int)(grip.X * scale), (int)(grip.Y * scale)));
    }

    private static WMCanvas Design(bool transformed) => new()
    {
        Name = "旋转手柄验收", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF",
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
        Children = [new WMContainer
        {
            ID = "PARENT", PNode = new(0, "0"),
            Style = new()
            {
                Position = WMPosition.Absolute, Left = WMStyleLength.Percent(24), Top = WMStyleLength.Percent(31),
                Width = WMStyleLength.Percent(340d / 1080 * 100), Height = WMStyleLength.Percent(210d / 810 * 100),
                Transform = transformed ? new() { Rotation = 24, ScaleX = 1.2, ScaleY = .82 } : new()
            },
            Controls = [new WMContainer
            {
                ID = "NODE", PNode = new(0, "PARENT"), BackgroundColor = "#FFABCDEF",
                Style = new()
                {
                    Position = WMPosition.Absolute, Left = WMStyleLength.Percent(45d / 340 * 100),
                    Top = WMStyleLength.Percent(55d / 210 * 100), Width = WMStyleLength.Percent(152.432 / 340 * 100),
                    Height = WMStyleLength.Percent(52.432 / 210 * 100),
                    Transform = transformed ? new() { Rotation = -18, ScaleX = .88, ScaleY = 1.12 } : new()
                }
            }]
        }]
    };

    private static Task Settled(MainWindow window) =>
        ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));
}
