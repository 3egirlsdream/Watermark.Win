using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Editor;
using Watermark.Shared.Models;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(Watermark.Avalonia.Tests.TestApp))]

namespace Watermark.Avalonia.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .UseSkia();
}

public sealed class NativeEditorTests
{
    [AvaloniaFact]
    public void Window_UsesPhosphorIconsAndCenteredFormControls()
    {
        var window = new MainWindow();
        window.Show();
        Assert.NotEmpty(window.GetVisualDescendants().OfType<Controls.PhosphorIcon>());
        Assert.All(window.GetVisualDescendants().OfType<Button>(), button =>
            Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment));
        Assert.All(window.GetVisualDescendants().OfType<TextBox>(), input =>
            Assert.Equal(VerticalAlignment.Center, input.VerticalContentAlignment));
        window.Close();
    }

    [Fact]
    public async Task NativePreview_AndFlushShareTheSameRevisionAndEncoding()
    {
        var canvas = CreateCanvas();
        await using var session = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        using var frame = await session.RenderAsync(canvas, WMTemplateChangeSet.Initial());
        Assert.NotNull(frame);
        Assert.Equal(0, session.Metrics!.EncodeCount);
        using var image = SKImage.FromBitmap(frame.Surface);
        using var expected = image.Encode(SKEncodedImageFormat.Jpeg, Global.Quality);
        var export = await session.FlushAsync();
        Assert.Equal(expected.ToArray(), export!.ImageBytes);
        var metrics = session.Metrics;
        await session.FlushAsync();
        Assert.Equal(metrics, session.Metrics);
        Assert.Equal(1, metrics!.DecodeCount);
        Assert.Equal(1, metrics.EncodeCount);
    }

    [Fact]
    public async Task ConcurrentEdits_PublishOnlyLatestAndRetainItsSnapshot()
    {
        var canvas = CreateCanvas();
        await using var session = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        var requests = new List<Task<WMNativeDesignFrame?>>();
        for (var i = 0; i < 20; i++)
        {
            canvas.BackgroundColor = i == 19 ? "#FF0000FF" : "#FFFFFFFF";
            requests.Add(session.RenderAsync(canvas, WMTemplateChangeSet.Initial(i)));
        }
        var frames = await Task.WhenAll(requests);
        try
        {
            var latest = Assert.IsType<WMNativeDesignFrame>(frames[^1]);
            Assert.Equal(20, latest.Version);
            Assert.Equal(SKColors.Red, latest.Surface.GetPixel(0, 0));
            Assert.Equal(0, session.Metrics!.EncodeCount);
        }
        finally { foreach (var frame in frames) frame?.Dispose(); }
    }

    [AvaloniaFact]
    public async Task CanvasDrag_CommitsOneUndoTransactionAndRetainsTheOriginalSize()
    {
        var original = CreateCanvas();
        original.Children.Add(new WMLine
        {
            ID = "LINE", Thickness = 4, Color = "#FF0000FF",
            Style = new WMStyle
            {
                Position = WMPosition.Absolute, Left = WMStyleLength.Percent(10), Top = WMStyleLength.Percent(20),
                Width = WMStyleLength.Percent(40)
            }
        });
        var editor = Watermark.Razor.Workspace.WMTemplateEditorState.Create(original);
        await using var session = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        using var frame = await session.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial());
        Assert.NotNull(frame);
        var surface = new Controls.TemplateCanvas { Editor = editor };
        surface.Present(frame);
        var window = new Window { Width = 800, Height = 600, Content = surface };
        window.Show();
        var bounds = Assert.Single(frame.Frame.Layers).Bounds;
        var scale = Math.Min((surface.Bounds.Width - 80) / frame.Frame.CanvasWidth,
            (surface.Bounds.Height - 80) / frame.Frame.CanvasHeight);
        var origin = new Point((surface.Bounds.Width - frame.Frame.CanvasWidth * scale) / 2,
            (surface.Bounds.Height - frame.Frame.CanvasHeight * scale) / 2);
        var start = origin + new Vector((bounds.X + bounds.Width / 2) * scale, (bounds.Y + bounds.Height / 2) * scale);
        var before = editor.HistoryCount;
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start + new Vector(30, 20));
        window.MouseMove(start + new Vector(60, 40));
        window.MouseUp(start + new Vector(60, 40), MouseButton.Left);
        Assert.Equal(before + 1, editor.HistoryCount);
        Assert.False(editor.IsTransactionActive);
        var moved = Assert.IsType<WMLine>(Assert.Single(editor.Draft.Children));
        Assert.Equal(40, moved.Style.Width.Value);
        Assert.NotEqual(10, moved.Style.Constraints!.Horizontal.Offset);
        Assert.Equal(0, moved.Style.Transform.OffsetXPercent);
        Assert.True(editor.Undo());
        Assert.Equal(10, editor.Draft.Children[0].Style.Constraints!.Horizontal.Offset);
        surface.Dispose();
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TextCornerResize_DoesNotCompoundFontSizeAcrossPointerUpdates(bool border)
    {
        var original = CreateCanvas();
        original.Children.Add(new WMText
        {
            ID = "TEXT", FontSize = 2, EnableBorder = border, BorderWidth = 2, BorderPadding = 4, Exifs = [new WMExifConfigInfo { Prefix = "Hello" }],
            Style = new WMStyle { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(20) }
        });
        var editor = Watermark.Razor.Workspace.WMTemplateEditorState.Create(original);
        editor.Select("TEXT");
        await using var session = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        using var frame = await session.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial());
        Assert.NotNull(frame);
        var surface = new Controls.TemplateCanvas { Editor = editor };
        surface.Present(frame);
        var window = new Window { Width = 800, Height = 600, Content = surface };
        window.Show();
        var b = Assert.Single(frame.Frame.Layers).Bounds;
        var scale = Math.Min((surface.Bounds.Width - 80) / frame.Frame.CanvasWidth, (surface.Bounds.Height - 80) / frame.Frame.CanvasHeight);
        var start = new Point((surface.Bounds.Width - frame.Frame.CanvasWidth * scale) / 2 + (b.X + b.Width) * scale,
            (surface.Bounds.Height - frame.Frame.CanvasHeight * scale) / 2 + (b.Y + b.Height) * scale);
        var inset = border ? 12d * frame.Frame.CanvasWidth / 1080d : 0;
        var delta = new Vector((b.Width - inset) * scale, (b.Height - inset) * scale);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start + delta / 2);
        window.MouseMove(start + delta);
        window.MouseUp(start + delta, MouseButton.Left);
        var text = Assert.IsType<WMText>(Assert.Single(editor.Draft.Children));
        // Headless pointer coordinates are transported as floats.
        Assert.Equal(4, text.FontSize, 4);
        Assert.True(text.Style.Height.IsAuto);
        Assert.Equal(1, text.Style.Transform.ScaleX);
        surface.Dispose();
        window.Close();
    }

    private static WMCanvas CreateCanvas() => new()
    {
        Name = "原生测试", LayoutSchemaVersion = 2,
        CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 },
        BackgroundColor = "#FFFFFFFF", ImageProperties = new WMImage { Show = false }
    };
}
