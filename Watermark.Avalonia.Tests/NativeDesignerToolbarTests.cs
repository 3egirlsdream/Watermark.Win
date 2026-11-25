using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeDesignerToolbarTests
{
    [AvaloniaTheory]
    // Windows WebView2 at 200% on /designer-canvas, measured after the first fit.
    [InlineData(1100, 850, 1600, 1200, .450, 32, 218.75, 486, 364.5)]
    [InlineData(982, 625, 1200, 1800, .475, 45, 32, 342, 513)]
    [InlineData(1014, 640, 400, 300, .370, 32.203125, 146.15234375, 399.59375, 299.6953125)]
    public async Task DesktopCanvas_FitsAtTheMeasuredWebViewScale(int windowWidth, int windowHeight, int width, int height,
        double zoom, double x, double y, double paperWidth, double paperHeight)
    {
        var document = Document();
        document.CanvasSizing.ReferenceWidth = width;
        document.CanvasSizing.ReferenceHeight = height;
        var window = new MainWindow(document) { MinWidth = 0, MinHeight = 0, Width = windowWidth, Height = windowHeight };
        window.Show();
        try
        {
            var canvas = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            await Until(() => canvas.CurrentFrame is not null);
            window.UpdateLayout();
            Assert.Equal(zoom, canvas.Zoom);
            Assert.Contains(window.GetVisualDescendants().OfType<DesignerToolbar>().Single().GetVisualDescendants().OfType<TextBlock>(),
                label => label.Text == $"{Math.Round(zoom * 100):0}%");
            var box = Paper(canvas);
            Assert.InRange(box.X, x - .01, x + .01);
            Assert.InRange(box.Y, y - .01, y + .01);
            Assert.InRange(box.Width, paperWidth - .01, paperWidth + .01);
            Assert.InRange(box.Height, paperHeight - .01, paperHeight + .01);
        }
        finally { window.Close(); await Until(() => !window.IsVisible); }
    }

    [AvaloniaFact]
    public async Task DesktopCanvas_WheelPanZoomResizeAndFitReuseThePublishedPreview()
    {
        var window = new MainWindow(Document()) { Width = 1100, Height = 850 };
        window.Show();
        try
        {
            var canvas = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            await Until(() => canvas.CurrentFrame is not null);
            window.UpdateLayout();
            var editor = canvas.Editor!;
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var original = Global.CanvasSerialize(editor.Draft);
            var metrics = renderer.Metrics;
            var frame = canvas.CurrentFrame;
            var history = editor.HistoryCount;
            var fit = Paper(canvas);
            var position = canvas.TranslatePoint(new Point(200, 200), window)!.Value;
            window.MouseWheel(position, new Vector(0, -1));
            window.MouseWheel(position, new Vector(-1, 0));
            Assert.Equal(.45, canvas.Zoom);
            Assert.Equal(fit.Translate(new Vector(-100, -100)), Paper(canvas));
            Click(Command(window, "放大"));
            Assert.Equal(.55, canvas.Zoom);
            Assert.Equal(78.25, Paper(canvas).Y, 6);
            Assert.Equal(-122, Paper(canvas).X, 6);
            Assert.Equal(594, Paper(canvas).Width, 6);
            Assert.Equal(445.5, Paper(canvas).Height, 6);
            window.MouseWheel(position, new Vector(0, 1), RawInputModifiers.Control);
            Assert.Equal(.658, canvas.Zoom);

            window.Width = 1208;
            await Until(() => canvas.Bounds.Width == 658);
            window.UpdateLayout();
            Assert.Equal(.658, canvas.Zoom);
            Assert.Equal(1080 * .658, Paper(canvas).Width, 6);
            Click(Command(window, "适合窗口"));
            Assert.Equal(.55, canvas.Zoom);
            Assert.Equal(32, Paper(canvas).X, 6);
            Assert.Equal(178.25, Paper(canvas).Y, 6);
            Assert.Equal(594, Paper(canvas).Width, 6);
            Assert.Equal(445.5, Paper(canvas).Height, 6);
            Assert.Equal(metrics, renderer.Metrics);
            Assert.Same(frame, canvas.CurrentFrame);
            Assert.Equal(history, editor.HistoryCount);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally { window.Close(); await Until(() => !window.IsVisible); }
    }

    [AvaloniaFact]
    public async Task Toolbar_MatchesTheExistingLayoutAndChangesOnlyTheView()
    {
        // A 1080 px design preview fits at 100% with the original 64 DIP allowance.
        var window = new MainWindow(Document()) { Width = 1694, Height = 940 }; window.Show();
        try
        {
            var surface = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            await Until(() => surface.CurrentFrame is not null);
            var toolbar = window.GetVisualDescendants().OfType<DesignerToolbar>().Single();
            var inspector = window.GetVisualDescendants().OfType<TemplateInspector>().Single();
            Assert.Equal(48, toolbar.Bounds.Height); Assert.Equal(300, inspector.Bounds.Width);
            Assert.Equal(249, surface.TranslatePoint(default, window)!.Value.X);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = renderer.Metrics; var history = surface.Editor!.HistoryCount;
            Assert.False(Command(window, "撤销").IsEnabled); Assert.False(Command(window, "重做").IsEnabled);
            Click(Command(window, "放大")); Assert.Equal(1.1, surface.Zoom, 6);
            Assert.Contains(toolbar.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == "110%");
            window.MouseWheel(surface.TranslatePoint(new Point(120, 120), window)!.Value, new Vector(0, .53), RawInputModifiers.Control);
            Assert.Equal(1.21, surface.Zoom, 6);
            surface.Editor.Select("LINE"); Assert.Equal(1.21, surface.Zoom, 6);
            surface.SetZoom(100); Assert.Equal(4, surface.Zoom); Assert.False(Command(window, "放大").IsEnabled);
            surface.SetZoom(0); Assert.Equal(.1, surface.Zoom); Assert.False(Command(window, "缩小").IsEnabled);
            surface.SetZoom(double.NaN); Assert.Equal(.1, surface.Zoom);
            Click(Command(window, "适合窗口")); Assert.Equal(1, surface.Zoom);
            Assert.Equal(history, surface.Editor.HistoryCount); Assert.Equal(metrics, renderer.Metrics);
            Assert.Equal(4, toolbar.MoreMenu.Items.Count);
        }
        finally { window.Close(); await Until(() => !window.IsVisible); }
    }

    [AvaloniaFact]
    public async Task SavingInstance_PreventsDuplicateApplyEditingAndPrematureClose()
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var calls = 0;
        var window = new MainWindow(Document(), applyInstance: _ => { calls++; return pending.Task; }); window.Show();
        try
        {
            var save = Command(window, "应用到工作台"); Click(save);
            Assert.Equal(1, calls); Assert.False(save.IsEnabled);
            Assert.False(window.GetVisualDescendants().OfType<TemplateCanvas>().Single().IsEffectivelyEnabled);
            Click(save); Assert.Equal(1, calls);
            Assert.False(await window.RequestCloseAsync()); window.Close(); Assert.True(window.IsVisible);
            pending.SetResult(); await Until(() => !window.IsVisible);
        }
        finally { pending.TrySetResult(); if (window.IsVisible) { window.Close(); await Until(() => !window.IsVisible); } }
    }

    private static Button Command(Window window, string label) => Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == label);
    private static Rect Paper(TemplateCanvas canvas)
    {
        var frame = canvas.CurrentFrame!;
        return new Rect(new Size(frame.CanvasWidth, frame.CanvasHeight)).TransformToAABB(canvas.ViewTransform);
    }
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Until(Func<bool> ready)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        while (!ready() && DateTime.UtcNow < end) await Task.Delay(10);
        Assert.True(ready());
    }
    private static WMCanvas Document()
    {
        var canvas = new WMCanvas { Name = "工具栏与缩放", LayoutSchemaVersion = 2,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 },
            ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF" };
        canvas.Children.Add(new WMLine { ID = "LINE", Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(60) } });
        return canvas;
    }
}
