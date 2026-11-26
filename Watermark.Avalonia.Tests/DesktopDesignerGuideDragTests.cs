using System.Collections;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerGuideDragTests
{
    [Fact]
    public void BrowserDragBaseline_UsesTheOriginalCanvasAndMoveableSources()
    {
        using var baseline = Baseline();
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Watermark.sln"))) directory = directory.Parent;
        Assert.NotNull(directory);
        foreach (var source in baseline.RootElement.GetProperty("sourceSha256").EnumerateObject())
            Assert.Equal(source.Value.GetString(), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(directory.FullName, source.Name)))).ToLowerInvariant());
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task DesktopDrag_GuidesMatchWebViewWithoutMovingTheLineAwayFromThePointer(int sampleIndex)
    {
        using var baseline = Baseline();
        var sample = baseline.RootElement.GetProperty("scenarios")[sampleIndex];
        await using var scene = await Scene.OpenAsync();
        Assert.Equal(baseline.RootElement.GetProperty("zoom").GetDouble(), scene.Canvas.Zoom);
        var samplePointer = sample.GetProperty("pointerDelta");
        var move = new Vector(samplePointer[0].GetDouble(), samplePointer[1].GetDouble());
        var sampleLayer = sample.GetProperty("layerDelta");
        var expected = new Vector(sampleLayer[0].GetDouble(), sampleLayer[1].GetDouble());
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics!;
        var start = scene.LineCenter();

        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(start + move);
        await scene.SettleAsync();
        scene.AssertMovement(expected);
        Assert.Equal(1, scene.Editor.HistoryCount);
        var guides = scene.Guides();
        var expectedGuides = sample.GetProperty("guides");
        Assert.Equal(expectedGuides.GetArrayLength(), guides.Length);
        if (guides.Length != 0)
        {
            var guide = Assert.Single(guides);
            Assert.Equal(expectedGuides[0].GetProperty("axis").GetString(), guide.Axis);
            Assert.InRange(Math.Abs(expectedGuides[0].GetProperty("offset").GetDouble() - guide.Offset), 0, .01);
        }

        if (guides.Length > 0)
        {
            scene.Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.Alt);
            Assert.Empty(scene.Guides());
            scene.AssertMovement(expected);
            scene.Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
            scene.Window.MouseMove(start + move);
            Assert.Single(scene.Guides());
        }
        scene.Window.MouseUp(start + move, MouseButton.Left);
        await scene.SettleAsync();
        scene.AssertMovement(expected);
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.Empty(scene.Guides());
        var after = scene.Renderer.Metrics!;
        Assert.Equal(metrics.DecodeCount, after.DecodeCount);
        Assert.Equal(metrics.LayerRasterCount, after.LayerRasterCount);
        Assert.Equal(metrics.CompositeCount + 1, after.CompositeCount);
        Assert.Equal(metrics.EncodeCount, after.EncodeCount);
        Assert.True(scene.Editor.Undo());
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData(5, 40)]
    [InlineData(65, 35)]
    public async Task DesktopDrag_UsesTheReleasePositionWithinTheOriginalTravelLimit(double lastTravel, double expectedX)
    {
        await using var scene = await Scene.OpenAsync();
        var start = scene.LineCenter();
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(start + new Vector(35, 26));
        scene.Window.MouseUp(start + new Vector(35 + lastTravel, 26), MouseButton.Left);
        await scene.SettleAsync();
        scene.AssertMovement(new Vector(expectedX, 26));
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.False(scene.Editor.IsTransactionActive);
        Assert.Empty(scene.Guides());
    }

    [AvaloniaFact]
    public async Task DesktopDrag_UsesTheReleaseWhenThereIsNoIntermediateMove()
    {
        await using var scene = await Scene.OpenAsync();
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics!;
        var start = scene.LineCenter();

        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseUp(start, MouseButton.Left);
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(1, scene.Editor.HistoryCount);
        Assert.Equal(metrics.CompositeCount, scene.Renderer.Metrics!.CompositeCount);

        using var baseline = Baseline();
        var release = baseline.RootElement.GetProperty("releaseOnly");
        var pointerDelta = release.GetProperty("pointerDelta");
        var layerDelta = release.GetProperty("layerDelta");
        var movement = new Vector(pointerDelta[0].GetDouble(), pointerDelta[1].GetDouble());
        var expected = new Vector(layerDelta[0].GetDouble(), layerDelta[1].GetDouble());
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseUp(start + movement, MouseButton.Left);
        await scene.SettleAsync();

        scene.AssertMovement(expected);
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.False(scene.Editor.IsTransactionActive);
        Assert.False(scene.Canvas.IsInteracting);
        Assert.Empty(scene.Guides());
        var after = scene.Renderer.Metrics!;
        Assert.Equal(metrics.CompositeCount + 1, after.CompositeCount);
        Assert.Equal(metrics.DecodeCount, after.DecodeCount);
        Assert.Equal(metrics.LayerRasterCount, after.LayerRasterCount);
        Assert.Equal(metrics.EncodeCount, after.EncodeCount);
        Assert.True(scene.Editor.Undo());
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
    }

    [AvaloniaFact]
    public async Task DesktopDrag_PreservesTheBetweenLayersSpacingGuideWithoutAttractingTheLayer()
    {
        await using var scene = await Scene.OpenAsync(configure: document =>
        {
            var line = Assert.IsType<WMLine>(document.Children.Single());
            line.Style.Top = WMStyleLength.Percent(45);
            line.LengthPercent = 10;
            foreach (var (id, left) in new[] { ("A", 7), ("B", 51) })
                document.Children.Add(new WMContainer
                {
                    ID = id, PNode = new(document.Children.Count, "0"), Style = new()
                    {
                        Position = WMPosition.Absolute, Left = WMStyleLength.Percent(left), Top = WMStyleLength.Percent(40),
                        Width = WMStyleLength.Percent(8), Height = WMStyleLength.Percent(10)
                    }
                });
        });
        var start = scene.LineCenter();
        var width = scene.Canvas.CurrentFrame!.CanvasWidth * scene.Canvas.Zoom;
        var move = new Vector(width * .08 + .5, 0);
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(start + move);
        await scene.SettleAsync();
        var spacing = Assert.Single(scene.Guides().Where(guide => guide.IsGap));
        Assert.Equal("x", spacing.Axis);
        Assert.Equal(width * .33, spacing.Offset, 6);
        scene.AssertMovement(move);
        scene.Window.MouseUp(start + move, MouseButton.Left);
        await scene.SettleAsync();
        scene.AssertMovement(move);
        Assert.Empty(scene.Guides());
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task DesktopDrag_DrawsThePaperGuideAndBoldSelectionEdges(int index)
    {
        using var baseline = Baseline();
        var style = baseline.RootElement.GetProperty("guideStyle");
        var sample = style.GetProperty("scenarios")[index];
        var vertical = sample.GetProperty("vertical").GetBoolean();
        var scale = style.GetProperty("displayScale").GetInt32();
        Assert.True(SKColor.TryParse(style.GetProperty("color").GetString(), out var color));
        await using var scene = await Scene.OpenAsync(vertical);
        var start = scene.LineCenter();
        var delta = sample.GetProperty("pointerDelta");
        var move = new Vector(delta[0].GetDouble(), delta[1].GetDouble());
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(start + move);
        await scene.SettleAsync();

        var paper = scene.Canvas.ViewTransform.Transform(default(Point));
        var main = RectFrom(sample.GetProperty("paperLine"));
        var selection = sample.GetProperty("selectionEdges");
        var first = RectFrom(selection[0]);
        var last = RectFrom(selection[1]);
        var mainCross = vertical ? main.Center.X : main.Center.Y;
        var mainSpan = vertical ? main.Height : main.Width;
        var markStart = vertical ? first.Top : first.Left;
        var markLength = vertical ? first.Height : first.Width;
        var firstCross = vertical ? first.Left : first.Top;
        var lastCross = vertical ? last.Right : last.Bottom;
        using var held = RenderCanvas();
        Assert.Single(scene.Guides());
        AssertRed(held, 15, mainCross);
        AssertRed(held, mainSpan - 12, mainCross);
        AssertOther(held, 15, mainCross + 1.2);
        // The first stripe is partially covered by the next stripe's white halo.
        AssertRed(held, markStart + markLength / 4, firstCross + .25, tolerance: 95);
        AssertRed(held, markStart + markLength / 4, lastCross - .65);
        AssertOther(held, markStart + markLength / 4, lastCross + 1.2);
        // The grip remains white where it covers the red selection edges.
        var grip = Pixel(held, markStart, mainCross);
        Assert.True(grip.Red > 220 && grip.Green > 220 && grip.Blue > 220, $"Expected a white grip, actual {grip}");

        scene.Window.MouseUp(start + move, MouseButton.Left);
        await scene.SettleAsync();
        using var released = RenderCanvas();
        AssertOther(released, 15, mainCross);
        AssertOther(released, markStart + markLength / 4, firstCross + .25);
        AssertOther(released, markStart + markLength / 4, lastCross - .65);

        static Rect RectFrom(JsonElement value) => new(value[0].GetDouble(), value[1].GetDouble(), value[2].GetDouble(), value[3].GetDouble());
        SKBitmap RenderCanvas()
        {
            using var target = new RenderTargetBitmap(PixelSize.FromSize(scene.Canvas.Bounds.Size, scale));
            using (var context = target.CreateDrawingContext())
            using (context.PushTransform(Matrix.CreateScale(scale, scale)))
                scene.Canvas.Render(context);
            using var buffer = new MemoryStream();
            target.Save(buffer);
            return SKBitmap.Decode(buffer.ToArray());
        }
        SKColor Pixel(SKBitmap pixels, double along, double cross)
        {
            var point = vertical ? new Point(cross, along) : new Point(along, cross);
            return pixels.GetPixel((int)((paper.X + point.X) * scale), (int)((paper.Y + point.Y) * scale));
        }
        void AssertRed(SKBitmap pixels, double along, double cross, int tolerance = 22)
        {
            var actual = Pixel(pixels, along, cross);
            Assert.True(actual.Red == color.Red && Math.Abs(actual.Green - color.Green) <= tolerance && Math.Abs(actual.Blue - color.Blue) <= tolerance,
                $"Guide sample ({along}, {cross}) expected {color}, actual {actual}");
        }
        void AssertOther(SKBitmap pixels, double along, double cross)
        {
            var actual = Pixel(pixels, along, cross);
            Assert.True(actual.Green > 130 || actual.Red < 220, $"Unexpected guide color at ({along}, {cross}): {actual}");
        }
    }

    private static JsonDocument Baseline() => JsonDocument.Parse(typeof(DesktopDesignerGuideDragTests).Assembly.GetManifestResourceStream(
        "Watermark.Avalonia.Tests.Fixtures.DesktopDesignerGuideDragBrowserBaseline.json")!);

    private sealed class Scene(MainWindow window, TemplateCanvas canvas) : IAsyncDisposable
    {
        public MainWindow Window { get; } = window;
        public TemplateCanvas Canvas { get; } = canvas;
        public WMTemplateEditorState Editor => Canvas.Editor!;
        public WMNativeDesignerSession Renderer => (WMNativeDesignerSession)NativeDesignerTestAccess.Field(Window.Designer, "renderer");

        public static async Task<Scene> OpenAsync(bool vertical = false, Action<WMCanvas>? configure = null)
        {
            var document = new WMCanvas
            {
                ID = "DESKTOP-GUIDE", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF",
                CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
                Children = [new WMLine { ID = "LINE", PNode = new(0, "0"), Thickness = 2,
                    Orientation = vertical ? Watermark.Shared.Enums.Orientation.Vertical : Watermark.Shared.Enums.Orientation.Horizontal,
                    Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(40) }, LengthPercent = 40 }]
            };
            configure?.Invoke(document);
            var window = new MainWindow(document) { MinWidth = 900, Width = 900, Height = 640 };
            window.Show();
            window.UpdateLayout();
            var scene = new Scene(window, Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>()));
            await scene.SettleAsync();
            scene.Editor.Select("LINE");
            return scene;
        }

        public Task SettleAsync() => ((Task)NativeDesignerTestAccess.Field(Window.Designer, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));

        public Point LineCenter()
        {
            var line = Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "LINE").Bounds;
            return Canvas.TranslatePoint(Canvas.ViewTransform.Transform(new Point(line.X + line.Width / 2, line.Y + line.Height / 2)), Window)!.Value;
        }

        public void AssertMovement(Vector expected)
        {
            var line = Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "LINE").Bounds;
            var transform = Assert.IsType<WMLine>(WMControlTree.Find(Editor.Draft, "LINE")).Style.Transform;
            Assert.Equal(expected.X, transform.OffsetXPercent * line.ParentWidth * Canvas.Zoom / 100, 6);
            Assert.Equal(expected.Y, transform.OffsetYPercent * line.ParentHeight * Canvas.Zoom / 100, 6);
        }

        public (string Axis, double Offset, bool IsGap)[] Guides()
        {
            var paper = Canvas.ViewTransform.Transform(default(Point));
            return ((IEnumerable)NativeDesignerTestAccess.Field(Canvas, "snapGuides")).Cast<object>().Select(guide =>
            {
                var candidate = guide.GetType().GetProperty("Candidate")!.GetValue(guide)!;
                var type = candidate.GetType();
                var vertical = (bool)type.GetProperty("Vertical")!.GetValue(candidate)!;
                var position = (double)type.GetProperty("Position")!.GetValue(candidate)!;
                return (vertical ? "x" : "y", position - (vertical ? paper.X : paper.Y), type.GetProperty("Gap")!.GetValue(candidate) is not null);
            }).ToArray();
        }

        public async ValueTask DisposeAsync()
        {
            Canvas.CancelGesture();
            Editor.MarkSaved();
            await Window.RequestCloseAsync();
        }
    }
}
