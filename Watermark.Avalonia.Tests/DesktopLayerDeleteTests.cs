using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopLayerDeleteTests
{
    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task DeleteConfirmation_PreservesFocusAndUndo(bool fromInspector, bool longName)
    {
        const string id = "DIALOG-GROUP";
        var group = new WMContainer { ID = id,
            Name = longName ? "需要保留原始排版的长名称容器用于核对标题自然换行位置" : "目标容器",
            Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(40), Height = WMStyleLength.Percent(40) } };
        group.Controls.Add(new WMLine { ID = "DIALOG-LINE", Name = "子图层", Thickness = 2 });
        var window = new MainWindow(new WMCanvas { Name = "图层删除", LayoutSchemaVersion = 2, Children = [group] });
        try
        {
            window.Show();
            var editor = (WMTemplateEditorState)NativeDesignerTestAccess.Field(window, "editor");
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            editor.Select(id);
            await Settled();
            var original = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;
            var before = renderer.Metrics!;
            var trigger = window.Designer.GetVisualDescendants().OfType<Button>().Single(button => fromInspector
                ? AutomationProperties.GetName(button) == "删除"
                : AutomationProperties.GetAutomationId(button) == "delete-" + id);
            Assert.True(trigger.Focus());
            Click(trigger);
            Pump();
            Assert.Empty(window.OwnedWindows);
            Assert.False(await window.Designer.RequestCloseAsync());
            var frame = Assert.Single(window.GetVisualDescendants().OfType<Border>(),
                border => AutomationProperties.GetAutomationId(border) == "desktop-layer-delete-frame");
            var form = FindForm();
            var outside = new Point(frame.Bounds.X - 6, frame.Bounds.Y + 30);
            window.MouseDown(outside, MouseButton.Left);
            window.MouseUp(outside, MouseButton.Left);
            Press(PhysicalKey.Escape);
            Assert.Same(form, FindForm());
            Press(PhysicalKey.Tab);
            Assert.Same(form.Commands[0], window.FocusManager!.GetFocusedElement());
            Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.Same(form.Commands[1], window.FocusManager!.GetFocusedElement());
            Click(form.Commands[0]);
            await UntilDismissed();
            Assert.True(trigger.IsFocused);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount);
            Assert.Equal(before.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(before.CompositeCount, renderer.Metrics.CompositeCount);
            Assert.Equal(before.EncodeCount, renderer.Metrics.EncodeCount);

            Click(trigger);
            Pump();
            Click(FindForm().Commands[1]);
            await UntilDismissed();
            await Settled();
            Assert.Null(WMControlTree.Find(editor.Draft, id));
            Assert.Null(WMControlTree.Find(editor.Draft, "DIALOG-LINE"));
            Assert.Equal(history + 1, editor.HistoryCount);
            Assert.Equal(before.CompositeCount + 1, renderer.Metrics!.CompositeCount);
            Assert.Equal(before.DecodeCount, renderer.Metrics.DecodeCount);
            Assert.Equal(before.EncodeCount, renderer.Metrics.EncodeCount);
            Assert.True(editor.Undo());
            await Settled();
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally { await window.Designer.DisposeAsync(); }

        DesktopLayerDeleteForm FindForm() => Assert.Single(window.GetVisualDescendants().OfType<DesktopLayerDeleteForm>());
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Pump() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
        async Task Settled()
        {
            await ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(TimeSpan.FromSeconds(10));
            Pump();
        }
        async Task UntilDismissed()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (window.GetVisualDescendants().OfType<DesktopLayerDeleteForm>().Any()) await Task.Delay(10, timeout.Token);
            Pump();
        }
        void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, modifiers);
            window.KeyReleaseQwerty(key, modifiers);
            Pump();
        }
    }
}
