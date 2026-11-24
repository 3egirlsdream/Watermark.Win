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
    [AvaloniaTheory]
    [InlineData("wide", 761, 600)]
    [InlineData("boundary", 760, 600)]
    [InlineData("narrow", 640, 500)]
    [InlineData("library", 640, 500)]
    public async Task GeometryMatchesWebViewAcrossViewportBreakpoint(string scenario, int width, int height)
    {
        await using var scene = new Scene(width, height);
        if (scenario == "library") scene.Click("插入照片信息");
        using var fixture = JsonDocument.Parse(typeof(DesktopTextResponsiveTests).Assembly
            .GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopTextResponsiveBrowserBaseline.json")!);
        var original = fixture.RootElement.GetProperty("cases").EnumerateArray()
            .Single(c => c.GetProperty("name").GetString() == "responsive-" + scenario);
        var elements = original.GetProperty("responsive");
        var form = scene.Form;
        var differences = new List<string>();
        foreach (var (key, id) in new[] { ("header", "text-content-header"), ("compose", "text-content-compose"),
                     ("library", "text-content-library"), ("preview", "text-content-preview") })
        {
            var expected = original.GetProperty(key).GetProperty("rect");
            var control = scene.WithId(id);
            Assert.Equal(expected.GetProperty("width").GetDouble() > 0, control.IsEffectivelyVisible);
            if (control.IsEffectivelyVisible) Compare(key, control, expected);
        }

        var header = scene.WithId("text-content-header");
        var toolbar = scene.WithId("text-composer-actions");
        var settings = scene.WithId("text-segment-card");
        var addFields = form.GetVisualDescendants().OfType<Button>().Where(b => b.Content is PhosphorIcon && AutomationProperties.GetName(b)?.StartsWith("插入 ") == true).ToArray();
        var match = new Dictionary<string, IEnumerable<Control>>
        {
            [".header-command"] = header.GetVisualDescendants().OfType<Button>(),
            [".header-title strong"] = header.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Text == "编辑文字内容"),
            [".header-title span"] = header.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Text?.EndsWith("个内容片段") == true),
            [".mobile-footer"] = [scene.WithId("text-content-footer")],
            [".mobile-footer button"] = [scene.WithId("text-content-footer-complete")],
            [".composer-surface"] = [scene.WithId("text-composer")],
            [".literal-input"] = [scene.Named<TextBox>("自定义文字")],
            [".content-token"] = scene.AllWithId("text-composer-token"),
            [".composer-toolbar"] = [toolbar],
            [".secondary-command"] = toolbar.GetVisualDescendants().OfType<Button>(),
            [".segment-settings"] = [settings],
            [".settings-grid"] = [scene.WithId("text-segment-fields")],
            [".field-control input"] = settings.GetVisualDescendants().OfType<TextBox>(),
            [".mobile-segments"] = [scene.WithId("text-compact-segments")],
            [".segment-row"] = scene.AllWithId("text-compact-segment"),
            [".segment-row-actions button"] = scene.AllWithId("text-compact-segment").SelectMany(row => row.GetVisualDescendants().OfType<Button>()).Where(b => AutomationProperties.GetName(b) is "上移" or "下移"),
            [".field-library-header"] = [scene.WithId("text-field-library-header")],
            [".field-library-back"] = [scene.Named<Button>("返回内容编辑")],
            [".field-library-close"] = [scene.Named<Button>("关闭照片信息")],
            [".field-search"] = [scene.WithId("text-field-search")],
            [".field-search input"] = [scene.Named<TextBox>("搜索照片信息")],
            [".field-categories button"] = scene.WithId("text-field-categories").GetVisualDescendants().OfType<Button>(),
            [".field-row"] = form.GetVisualDescendants().OfType<Border>().Where(c => AutomationProperties.GetAutomationId(c)?.StartsWith("text-field-row-") == true),
            [".field-add"] = addFields,
            [".field-add .wm-icon"] = addFields.SelectMany(b => b.GetVisualDescendants().OfType<PhosphorIcon>()),
            [".field-used"] = scene.AllWithId("text-field-used")
        };
        foreach (var (selector, native) in match)
        {
            var rects = elements.GetProperty(selector).EnumerateArray().ToArray();
            var controls = native.Where(c => c.IsEffectivelyVisible).ToArray();
            Assert.True(rects.Length == controls.Length, $"{selector} count: {controls.Length} / {rects.Length}");
            for (var i = 0; i < controls.Length; ++i) Compare($"{selector}[{i}]", controls[i], rects[i]);
        }
        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));

        void Compare(string id, Control control, JsonElement expected)
        {
            var origin = control.TranslatePoint(default, scene.Window)!.Value;
            foreach (var (axis, value) in new[] { ("x", origin.X), ("y", origin.Y), ("width", control.Bounds.Width), ("height", control.Bounds.Height) })
            {
                var baseline = expected.GetProperty(axis).GetDouble();
                if (Math.Abs(value - baseline) > .65) differences.Add($"{id}.{axis}: {value:F3} / {baseline:F3}");
            }
        }
    }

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
