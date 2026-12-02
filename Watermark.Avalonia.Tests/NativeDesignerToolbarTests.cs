using System.Reflection;
using System.Text.Json;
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
            var initialZoom = canvas.Zoom;
            var originalViewport = canvas.Bounds.Width;
            var position = canvas.TranslatePoint(new Point(200, 200), window)!.Value;
            window.MouseWheel(position, new Vector(0, -1));
            window.MouseWheel(position, new Vector(-1, 0));
            Assert.Equal(initialZoom, canvas.Zoom);
            Assert.Equal(fit.Translate(new Vector(-100, -100)), Paper(canvas));
            Click(Command(window, "放大"));
            Assert.True(canvas.Zoom > initialZoom);
            var enlarged = canvas.Zoom;
            Assert.Equal(1080 * enlarged, Paper(canvas).Width, 6);
            window.MouseWheel(position, new Vector(0, 1), RawInputModifiers.Control);
            Assert.True(canvas.Zoom > enlarged);
            var wheelZoom = canvas.Zoom;

            window.Width = 1208;
            await Until(() => canvas.Bounds.Width > originalViewport);
            window.UpdateLayout();
            Assert.Equal(wheelZoom, canvas.Zoom);
            Assert.Equal(1080 * wheelZoom, Paper(canvas).Width, 6);
            Click(Command(window, "适合窗口"));
            var fitted = Paper(canvas);
            Assert.True(fitted.Width > fit.Width);
            Assert.InRange(fitted.X, 0, canvas.Bounds.Width - fitted.Width + 1);
            Assert.InRange(fitted.Y, 0, canvas.Bounds.Height - fitted.Height + 1);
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
            Assert.True(toolbar.Bounds.Height > 0);
            Assert.True(inspector.Bounds.Width > 0);
            Assert.True(surface.TranslatePoint(default, window)!.Value.X > 0);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = renderer.Metrics; var history = surface.Editor!.HistoryCount;
            Assert.False(Command(window, "撤销").IsEnabled); Assert.False(Command(window, "重做").IsEnabled);
            var fit = surface.Zoom;
            Click(Command(window, "放大"));
            Assert.True(surface.Zoom > fit);
            var enlarged = surface.Zoom;
            Assert.Contains(toolbar.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == $"{enlarged:P0}".Replace(" ", ""));
            window.MouseWheel(surface.TranslatePoint(new Point(120, 120), window)!.Value, new Vector(0, .53), RawInputModifiers.Control);
            var wheelZoom = surface.Zoom;
            Assert.True(wheelZoom > enlarged);
            surface.Editor.Select("LINE"); Assert.Equal(wheelZoom, surface.Zoom);
            surface.SetZoom(100); Assert.Equal(4, surface.Zoom); Assert.False(Command(window, "放大").IsEnabled);
            surface.SetZoom(0); Assert.Equal(.1, surface.Zoom); Assert.False(Command(window, "缩小").IsEnabled);
            surface.SetZoom(double.NaN); Assert.Equal(.1, surface.Zoom);
            Click(Command(window, "适合窗口")); Assert.Equal(fit, surface.Zoom);
            Assert.Equal(history, surface.Editor.HistoryCount); Assert.Equal(metrics, renderer.Metrics);
            Assert.Contains(toolbar.MoreMenu.Items.OfType<MenuItem>(), item => Equals(item.Header, "导出当前预览"));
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

    private static Button Command(Window window, string label) => Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button)?.Split(" (")[0] == label);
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
