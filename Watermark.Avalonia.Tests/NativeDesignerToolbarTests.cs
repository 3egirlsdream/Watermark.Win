using System.Reflection;
using System.Security.Cryptography;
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
    [Fact]
    public void ResponsiveBrowserBaseline_UsesOriginalDesignerAndCanvasSources()
    {
        using var baseline = ResponsiveBaseline();
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Watermark.sln"))) root = root.Parent;
        Assert.NotNull(root);
        foreach (var source in baseline.RootElement.GetProperty("sourceSha256").EnumerateObject())
            Assert.Equal(source.Value.GetString(), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root.FullName, source.Name)))).ToLowerInvariant());
    }

    [AvaloniaTheory]
    [InlineData(1280)] [InlineData(1100)] [InlineData(1041)] [InlineData(1040)] [InlineData(1014)]
    [InlineData(1000)] [InlineData(982)] [InlineData(900)] [InlineData(887)]
    public async Task DesktopCanvas_FitsAtTheMeasuredWebViewScale(int windowWidth)
    {
        using var baseline = ResponsiveBaseline();
        var sample = baseline.RootElement.GetProperty("cases").GetProperty(windowWidth.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var document = Document();
        document.CanvasSizing.ReferenceWidth = sample.GetProperty("document")[0].GetInt32();
        document.CanvasSizing.ReferenceHeight = sample.GetProperty("document")[1].GetInt32();
        var window = new MainWindow(document) { MinWidth = 0, MinHeight = 0, Width = windowWidth, Height = sample.GetProperty("client")[1].GetInt32() };
        window.Show();
        try
        {
            var canvas = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            await Until(() => canvas.CurrentFrame is not null);
            window.UpdateLayout();
            Assert.Equal(sample.GetProperty("zoom").GetDouble(), canvas.Zoom);
            Assert.Equal(sample.GetProperty("preview")[0].GetInt32(), canvas.CurrentFrame!.CanvasWidth);
            Assert.Equal(sample.GetProperty("preview")[1].GetInt32(), canvas.CurrentFrame.CanvasHeight);
            var toolbar = window.GetVisualDescendants().OfType<DesignerToolbar>().Single();
            Assert.Contains(toolbar.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == $"{Math.Round(canvas.Zoom * 100):0}%");
            CheckBounds(toolbar, sample.GetProperty("toolbar"));
            CheckBounds(window.GetVisualDescendants().OfType<DesignerLayerTree>().Single(), sample.GetProperty("layer"));
            CheckBounds(window.GetVisualDescendants().OfType<TemplateInspector>().Single(), sample.GetProperty("inspector"));
            CheckBounds(canvas, sample.GetProperty("canvas"));
            var box = Paper(canvas);
            Near(box, sample.GetProperty("paper"));

            void CheckBounds(Control control, JsonElement bounds) => Near(new Rect(control.TranslatePoint(default, window)!.Value, control.Bounds.Size), bounds);
        }
        finally { window.Close(); await Until(() => !window.IsVisible); }
    }

    private static JsonDocument ResponsiveBaseline() => JsonDocument.Parse(typeof(NativeDesignerToolbarTests).Assembly.GetManifestResourceStream(
        "Watermark.Avalonia.Tests.Fixtures.DesktopDesignerResponsiveBrowserBaseline.json")!);

    private static void Near(Rect rect, JsonElement expected)
    {
        foreach (var (index, actual) in new[] { rect.X, rect.Y, rect.Width, rect.Height }.Index())
            Assert.InRange(actual, expected[index].GetDouble() - .01, expected[index].GetDouble() + .01);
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
