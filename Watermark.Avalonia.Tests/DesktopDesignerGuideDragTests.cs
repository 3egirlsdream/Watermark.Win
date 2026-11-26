using System.Collections;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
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

    private static JsonDocument Baseline() => JsonDocument.Parse(typeof(DesktopDesignerGuideDragTests).Assembly.GetManifestResourceStream(
        "Watermark.Avalonia.Tests.Fixtures.DesktopDesignerGuideDragBrowserBaseline.json")!);

    private sealed class Scene(MainWindow window, TemplateCanvas canvas) : IAsyncDisposable
    {
        public MainWindow Window { get; } = window;
        public TemplateCanvas Canvas { get; } = canvas;
        public WMTemplateEditorState Editor => Canvas.Editor!;
        public WMNativeDesignerSession Renderer => (WMNativeDesignerSession)NativeDesignerTestAccess.Field(Window.Designer, "renderer");

        public static async Task<Scene> OpenAsync()
        {
            var document = new WMCanvas
            {
                ID = "DESKTOP-GUIDE", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF",
                CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
                Children = [new WMLine { ID = "LINE", PNode = new(0, "0"), Thickness = 2, Style = new()
                { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(40), Width = WMStyleLength.Percent(40) } }]
            };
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
            var line = Assert.Single(Canvas.CurrentFrame!.Layers).Bounds;
            return Canvas.TranslatePoint(Canvas.ViewTransform.Transform(new Point(line.X + line.Width / 2, line.Y + line.Height / 2)), Window)!.Value;
        }

        public void AssertMovement(Vector expected)
        {
            var line = Assert.Single(Canvas.CurrentFrame!.Layers).Bounds;
            var transform = Assert.IsType<WMLine>(Editor.Draft.Children.Single()).Style.Transform;
            Assert.Equal(expected.X, transform.OffsetXPercent * line.ParentWidth * Canvas.Zoom / 100, 6);
            Assert.Equal(expected.Y, transform.OffsetYPercent * line.ParentHeight * Canvas.Zoom / 100, 6);
        }

        public (string Axis, double Offset)[] Guides()
        {
            var paper = Canvas.ViewTransform.Transform(default(Point));
            return ((IEnumerable)NativeDesignerTestAccess.Field(Canvas, "snapGuides")).Cast<object>().Select(guide =>
            {
                var candidate = guide.GetType().GetProperty("Candidate")!.GetValue(guide)!;
                var type = candidate.GetType();
                var vertical = (bool)type.GetProperty("Vertical")!.GetValue(candidate)!;
                var position = (double)type.GetProperty("Position")!.GetValue(candidate)!;
                return (vertical ? "x" : "y", position - (vertical ? paper.X : paper.Y));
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
