using System.Text.Json;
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
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTextResponsiveTests
{
    [AvaloniaFact]
    public async Task CompactLibraryKeepsDraftAndFooterScopedDuringResizeAndSelection()
    {
        await using var scene = new Scene(760, 780);
        var input = scene.Named<TextBox>("自定义文字");
        input.Text = "保留草稿";
        scene.Click("插入照片信息");
        Assert.True(scene.Form.IsFieldLibraryOpen);
        var search = scene.Named<TextBox>("搜索照片信息");
        Assert.True(search.IsFocused);
        var searchBorder = search.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_BorderElement");
        Assert.Equal(new Thickness(0), searchBorder.BorderThickness);
        Assert.False(scene.WithId("text-content-compose").IsHitTestVisible);
        Assert.False(scene.WithId("text-content-footer").IsHitTestVisible);
        var compose = scene.WithId("text-content-compose");
        var footer = scene.WithId("text-content-footer");
        for (var i = 0; i < 24; ++i)
        {
            scene.Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            scene.Window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            scene.Pump();
            var focused = Assert.IsAssignableFrom<Visual>(scene.Window.FocusManager!.GetFocusedElement());
            Assert.DoesNotContain(compose, focused.GetVisualAncestors());
            Assert.DoesNotContain(footer, focused.GetVisualAncestors());
        }

        scene.Window.Width = 900;
        scene.Pump();
        Assert.False(scene.WithId("text-content-footer").IsEffectivelyVisible);
        Assert.True(scene.WithId("text-content-compose").IsHitTestVisible);
        scene.Window.Width = 740;
        scene.Pump();
        Assert.True(scene.Form.IsFieldLibraryOpen);
        scene.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        scene.Window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        scene.Pump();
        Assert.False(scene.Form.IsFieldLibraryOpen);
        Assert.True(scene.Named<Button>("插入照片信息").IsFocused);
        Assert.True(scene.Dialog.IsOpen);

        scene.Click("插入照片信息");
        var insert = scene.WithId("text-field-row-Make").GetVisualDescendants().OfType<Button>().Single(b => b.Content is PhosphorIcon);
        scene.Click(insert);
        Assert.True(scene.Form.IsFieldLibraryOpen);
        Assert.Equal(new[] { "", "Make", "Model" }, scene.Form.Entries.Select(e => e.Key ?? ""));
        scene.Click("返回内容编辑");
        Assert.False(scene.Form.IsFieldLibraryOpen);
        var first = scene.AllWithId("text-compact-segment").First();
        scene.Click(first.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "下移"));
        Assert.Equal(new[] { "Make", "", "Model" }, scene.Form.Entries.Select(e => e.Key ?? ""));
        Assert.Equal("保留草稿", scene.Form.Entries[1].Prefix);
        scene.Click((Button)scene.WithId("text-content-footer-complete"));
        Assert.True(await scene.Dialog.Result);
    }

    private sealed class Scene : IAsyncDisposable
    {
        public Window Window { get; }
        public DesktopTextContentDialog Dialog { get; }
        public TextContentEditor Form => Dialog.Form;

        public Scene(int width, int height)
        {
            var background = new Panel();
            var root = new Grid { Children = { background } };
            Window = new Window { Width = width, Height = height, Content = root, UseLayoutRounding = false };
            Window.Show();
            var text = new WMText { Exifs = [new() { Prefix = "文字参照", SeparatorAfter = " " }, new() { Key = "Model", Value = "CAMERA", SeparatorAfter = "" }] };
            Dialog = new DesktopTextContentDialog(Window, background, new TextContentEditor(text, fontNames: []));
            root.Children.Add(Dialog);
            Pump();
        }

        public Control WithId(string id) => Assert.Single(AllWithId(id));
        public IEnumerable<Control> AllWithId(string id) => Form.GetVisualDescendants().OfType<Control>().Where(c => AutomationProperties.GetAutomationId(c) == id);
        public T Named<T>(string name) where T : Control => Assert.Single(Form.GetVisualDescendants().OfType<T>(), c => AutomationProperties.GetName(c) == name);
        public void Click(string name) => Click(Named<Button>(name));
        public void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
        public void Pump() { Dispatcher.UIThread.RunJobs(); Window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); Window.UpdateLayout(); }
        public async ValueTask DisposeAsync() { await Dialog.DisposeAsync(); Window.Close(); }
    }
}
