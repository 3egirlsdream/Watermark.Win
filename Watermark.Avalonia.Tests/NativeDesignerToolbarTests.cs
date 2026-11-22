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
    [AvaloniaFact]
    public async Task Toolbar_MatchesTheExistingLayoutAndChangesOnlyTheView()
    {
        var window = new MainWindow(Document()); window.Show();
        try
        {
            var surface = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            await Until(() => surface.CurrentFrame is not null);
            var toolbar = window.GetVisualDescendants().OfType<DesignerToolbar>().Single();
            var inspector = window.GetVisualDescendants().OfType<TemplateInspector>().Single();
            Assert.Equal(48, toolbar.Bounds.Height); Assert.Equal(300, inspector.Bounds.Width);
            Assert.Equal(248, surface.TranslatePoint(default, window)!.Value.X);
            var renderer = (WMNativeDesignerSession)typeof(MainWindow).GetField("renderer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var metrics = renderer.Metrics; var history = surface.Editor!.HistoryCount;
            Assert.False(Command(window, "撤销").IsEnabled); Assert.False(Command(window, "重做").IsEnabled);
            Click(Command(window, "放大")); Assert.Equal(1.1, surface.Zoom, 6);
            Assert.Contains(toolbar.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == "110%");
            window.MouseWheel(surface.TranslatePoint(new Point(120, 120), window)!.Value, new Vector(0, 1));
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
