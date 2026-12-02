using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopAppliedViewportBrowserTests
{
    [AvaloniaTheory]
    [InlineData("standard")]
    [InlineData("narrow")]
    [InlineData("wide")]
    public async Task AppliedViewportMatchesWebViewFitWheelAndResize(string scenario)
    {
        using var source = GetType().Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopAppliedViewportBrowserBaseline.json");
        using var baseline = JsonDocument.Parse(source!);
        var cases = baseline.RootElement.GetProperty("cases").GetProperty(scenario);
        var fit = cases.GetProperty("fit").GetProperty("viewport");
        var editor = WMTemplateEditorState.Create(new WMCanvas
        {
            ID = "APPLIED-VIEW-FIT", LayoutSchemaVersion = 2,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 480, ReferenceHeight = 360 }
        });
        using var bitmap = new RenderTargetBitmap(new PixelSize(480, 360), new Vector(96, 96));
        using var canvas = new TemplateCanvas { DesktopDesignerViewport = true, AllowViewportPan = false, Editor = editor };
        var layout = new WMTemplateLayoutSnapshot(480, 360, new(0, 0, 480, 360), []);
        canvas.PresentPreview(bitmap, layout, 1);
        var initialFrame = canvas.CurrentFrame;
        var document = Global.CanvasSerialize(editor.Draft);
        var window = new Window { Width = fit[2].GetDouble(), Height = fit[3].GetDouble(), Content = canvas };
        window.Show();
        try
        {
            Check("fit");
            var center = new Point(window.Width / 2, window.Height / 2);
            window.MouseWheel(center, new Vector(0, 1));
            window.MouseWheel(center, new Vector(-1, 0));
            Check("plain-wheel");
            window.MouseWheel(center, new Vector(0, 1), RawInputModifiers.Control);
            Check("ctrl-wheel");
            window.MouseWheel(center, new Vector(0, -2), RawInputModifiers.Meta);
            Check("meta-wheel");

            var movedCenter = center + new Vector(32, 17);
            window.MouseDown(center, MouseButton.Middle);
            window.MouseMove(movedCenter);
            window.MouseUp(movedCenter, MouseButton.Middle);
            Assert.True(canvas.Focus());
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.MouseDown(center, MouseButton.Left);
            window.MouseMove(movedCenter);
            window.MouseUp(movedCenter, MouseButton.Left);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Check("meta-wheel");

            var resized = cases.GetProperty("resized").GetProperty("viewport");
            window.Width = resized[2].GetDouble();
            window.Height = resized[3].GetDouble();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (canvas.Bounds.Width != window.Width && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.Equal(window.Width, canvas.Bounds.Width);
            Check("resized");
            window.KeyPressQwerty(PhysicalKey.Digit0, RawInputModifiers.Control);
            Check("fit-reset");
            Assert.False(editor.IsTransactionActive);
            Assert.Equal(1, editor.HistoryCount);
            Assert.Equal(document, Global.CanvasSerialize(editor.Draft));
            Assert.Same(initialFrame, canvas.CurrentFrame);
        }
        finally { window.Close(); }

        void Check(string name)
        {
            window.UpdateLayout();
            var sample = cases.GetProperty(name);
            var viewport = sample.GetProperty("viewport");
            var expected = sample.GetProperty("paper");
            var paper = new Rect(0, 0, 480, 360).TransformToAABB(canvas.ViewTransform);
            double[] actual = [paper.X + viewport[0].GetDouble(), paper.Y + viewport[1].GetDouble(), paper.Width, paper.Height];
            for (var axis = 0; axis < actual.Length; axis++)
            {
                var browser = expected[axis].GetDouble();
                Assert.True(Math.Abs(actual[axis] - browser) <= .025, $"{scenario}/{name}[{axis}]: WebView2 {browser} DIP, Avalonia {actual[axis]} DIP.");
            }
        }
    }
}
