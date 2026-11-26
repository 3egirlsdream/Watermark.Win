using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeTextContentTests
{
    [AvaloniaFact]
    public void Composer_SearchInsertFormatReorderAndRemove_AreDetachedFromTheTemplate()
    {
        var source = new WMText { Exifs = [new() { Prefix = "SHOT ON", SeparatorAfter = " " }] };
        using var view = new TextContentEditor(source, fontNames: []); var window = Show(view);
        try
        {
            var literal = Field(view, "自定义文字"); literal.Focus(); literal.SelectAll(); window.KeyTextInput("CAMERA");
            Assert.Equal("CAMERA", Field(view, "文字").Text);
            Click(view, "全部"); Field(view, "搜索照片信息").Focus(); window.KeyTextInput("Model");
            Click(view, "插入 " + WMTextContentFields.Name("Model"));
            Assert.Equal(2, view.Entries.Count); Assert.Equal("Model", view.Entries[1].Key);
            Field(view, "前缀").Text = "["; Field(view, "后缀").Text = "]";
            Choose(view, "大小写", "全部小写"); Assert.True(view.Entries[1].ToLower); Assert.False(view.Entries[1].ToUpper);
            Choose(view, "无数据时", "显示替代文字"); Field(view, "替代文字").Text = "UNKNOWN";
            Choose(view, "片段后", "换行");
            Assert.Equal(WMTextContentPreview.Resolve(view.Entries), view.PreviewText);
            Click(view, "上移片段"); Assert.Equal("Model", view.Entries[0].Key);
            Click(view, "下移片段"); Click(view, "删除片段"); Assert.Single(view.Entries);
            Assert.Equal("CAMERA", view.Entries[0].Prefix); Assert.Equal("SHOT ON", source.Exifs[0].Prefix); Assert.Single(source.Exifs);
            var copy = view.CopyEntries(); copy[0].Prefix = "independent"; Assert.Equal("CAMERA", view.Entries[0].Prefix);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void StylesDatesAndSources_RoundTripWithoutChangingUneditedValues()
    {
        var source = new WMText { BindedContainerId = "B", Exifs = [new() { Key = "DateTimeOriginal", SeparatorAfter = " · ", ValueStyle = new() { FontSize = 2.7, FontColor = "#00000080" } }] };
        using var view = new TextContentEditor(source, new Dictionary<string, string> { ["A"] = "第一张照片", ["B"] = "第二张照片" }, ["test.ttf"]); var window = Show(view);
        try
        {
            Assert.Equal(" · ", view.Entries[0].SeparatorAfter); Choose(view, "日期格式", "2026.07.25");
            Choose(view, "照片来源", "第一张照片"); Assert.Equal("A", view.BoundContainerId); Assert.Equal("B", source.BindedContainerId);
            Click(view, "片段样式覆盖"); Toggle(view, "字段值样式覆盖").IsChecked = true;
            Toggle(view, "字段值粗体").IsChecked = true; Toggle(view, "字段值斜体").IsChecked = true;
            Choose(view, "字段值字体", "test");
            // Original CompactFontStyleEditor preserves imported size and alpha;
            // its visible color control chooses RGB, rather than editing RGBA text.
            Assert.Empty(view.GetVisualDescendants().OfType<InspectorNumericField>());
            var color = Assert.Single(view.GetVisualDescendants().OfType<DesktopFontStyleEditor>(), card => AutomationProperties.GetName(card.EnabledToggle) == "字段值样式覆盖");
            Click(view, "字段值颜色"); global::Avalonia.Threading.Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            color.Palette.Color = global::Avalonia.Media.Color.FromRgb(0x12, 0x34, 0x56); color.CommitPendingInputs();
            var entry = view.CopyEntries()[0]; Assert.Equal("yyyy.MM.dd", entry.DateTimeFormat); Assert.True(entry.ValueStyle.IsBold); Assert.True(entry.ValueStyle.IsItalic);
            Assert.Equal("test.ttf", entry.ValueStyle.FontFamily); Assert.Equal("#12345680", entry.ValueStyle.FontColor); Assert.Equal(2.7, entry.ValueStyle.FontSize);
            Assert.False(source.Exifs[0].ValueStyle.Enabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(980)]
    [InlineData(420)]
    public void ResponsiveLayout_KeepsFieldScrollingBoundedAndControlsCentered(int width)
    {
        using var view = new TextContentEditor(new(), fontNames: []); var window = Show(view, width);
        try
        {
            Click(view, "自定义文字"); Click(view, "换行"); Assert.Equal("文字 \n", view.PreviewText); // Preserve the original automatic separator before a break token.
            Click(view, "插入照片信息"); Click(view, "全部"); window.UpdateLayout();
            var scroller = Assert.Single(view.GetVisualDescendants().OfType<ScrollViewer>(), item => AutomationProperties.GetName(item) == "照片信息字段");
            Assert.True(scroller.Bounds.Height > 100); Assert.True(scroller.Viewport.Height < scroller.Extent.Height);
            Assert.All(view.GetVisualDescendants().OfType<Button>(), button => Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment));
            Assert.All(view.GetVisualDescendants().OfType<TextBox>(), input => Assert.Equal(VerticalAlignment.Center, input.VerticalContentAlignment));
            if (width < 720)
            {
                Click(view, "返回内容编辑"); window.UpdateLayout(); Assert.False(scroller.IsEffectivelyVisible);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task DesignerModal_CancelIsFreeAndCompleteCommitsOneCanonicalRender(bool complete, bool addTrailingBreaks)
    {
        var document = new WMCanvas { Name = "内容编辑验收", LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }, BackgroundColor = "#FFFFFFFF", ImageProperties = new() { Show = false } };
        document.Children.Add(new WMText { ID = "TEXT", FontSize = 4, Exifs = [new() { Prefix = "BEFORE", SeparatorAfter = "" }], Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(80) } });
        var window = new MainWindow(document); window.Show();
        try
        {
            var surface = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>()); await Until(() => surface.CurrentFrame is not null);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            await Settled(window); var editor = surface.Editor!; editor.Select("TEXT");
            NativeDesignerTestAccess.OpenFullProperties(window);
            await Until(() => window.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "编辑文字内容"));
            var before = renderer.Metrics!; var history = editor.HistoryCount; window.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="编辑文字内容").Focus(); Click(window, "编辑文字内容");
            await Until(() => window.GetVisualDescendants().OfType<DesktopTextContentDialog>().Any()); var dialog = Assert.Single(window.GetVisualDescendants().OfType<DesktopTextContentDialog>());
            Assert.Empty(window.OwnedWindows);
            window.UpdateLayout(); var view = dialog.Form; var literal = Field(view, "自定义文字");
            literal.Focus(); literal.SelectAll(); window.KeyTextInput("AFTER");
            if (addTrailingBreaks)
            {
                var commands = view.GetVisualDescendants().OfType<Control>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == "text-composer-actions");
                Click(commands, "换行");
                Click(commands, "换行");
            }
            var expectedDraft = addTrailingBreaks ? "AFTER\n\n" : "AFTER";
            Assert.Equal(expectedDraft, view.PreviewText);
            Assert.Equal(before, renderer.Metrics); Assert.Equal(history, editor.HistoryCount); Assert.False(await window.RequestCloseAsync());
            Click(view, complete ? "完成" : "取消"); await Until(() => !dialog.IsVisible && !(bool)NativeDesignerTestAccess.Field(window,"editingContent")); await Settled(window);
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();window.UpdateLayout();
            Assert.True(window.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="编辑文字内容").IsFocused);
            var persisted = Assert.IsType<WMText>(editor.Draft.Children[0]);
            Assert.Equal(complete ? "AFTER" : "BEFORE", persisted.Exifs[0].Prefix);
            Assert.Equal(complete ? expectedDraft : "BEFORE", WMTextContentPreview.Resolve(persisted.Exifs));
            Assert.Equal(history + (complete ? 1 : 0), editor.HistoryCount); Assert.False(editor.IsTransactionActive);
            Assert.Equal(before.DecodeCount, renderer.Metrics!.DecodeCount); Assert.Equal(before.CompositeCount + (complete ? 1 : 0), renderer.Metrics.CompositeCount);
            Assert.Equal(before.EncodeCount, renderer.Metrics.EncodeCount);
            if (complete)
            {
                var actual = await renderer.FlushAsync(); var expected = await new WatermarkHelper().GenerationDesignPreviewAsync(editor.Draft, null);
                using var a = SKBitmap.Decode(actual!.ImageBytes); using var b = SKBitmap.Decode(expected.ImageBytes); Assert.Equal(b.Pixels, a.Pixels);
                editor.Undo(); Assert.Equal("BEFORE", Assert.IsType<WMText>(editor.Draft.Children[0]).Exifs[0].Prefix);
            }
        }
        finally { if (window.GetVisualDescendants().OfType<DesktopTextContentDialog>().FirstOrDefault() is { } dialog) await dialog.DisposeAsync(); await Until(() => !(bool)NativeDesignerTestAccess.Field(window, "editingContent")); var editor = window.GetVisualDescendants().OfType<TemplateCanvas>().Single().Editor!; editor.MarkSaved(); window.Close(); await Until(() => !window.IsVisible); }
    }

    private static Window Show(TextContentEditor view, int width = 980) { var window = new Window { Width = width, Height = 760, Content = view }; window.Show(); window.UpdateLayout(); return window; }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesignerPhotoSource_PopupSelectionUsesBoundMetadataOnlyOnCompletion(bool complete)
    {
        var document = new WMCanvas
        {
            LayoutSchemaVersion = 2, BackgroundColor = "#FFFFFFFF", ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }
        };
        foreach (var (id, name, model) in new[] { ("A", "第一张照片", "CAMERA A"), ("B", "第二张照片", "LONG CAMERA MODEL B") })
        {
            var photo = new WMContainer { ID = id, Name = name, Style = new() { Position = WMPosition.Absolute } };
            document.Children.Add(photo);
            WMPosterAssetSlots.Ensure(document, photo).Purpose = WMPosterAssetPurpose.Photo;
            document.Exif[id] = new() { ["Model"] = model };
        }
        document.Children.Add(new WMText
        {
            ID = "TEXT", BindedContainerId = "A", FontSize = 5, Exifs = [new() { Key = "Model", SeparatorAfter = "" }],
            Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(90) }
        });
        var window = new MainWindow(document);
        window.Show();
        try
        {
            var canvas = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            await Until(() => canvas.CurrentFrame is not null);
            var editor = canvas.Editor!;
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            editor.Select("TEXT");
            NativeDesignerTestAccess.OpenFullProperties(window);
            await Until(() => window.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "编辑文字内容"));
            await Settled(window);
            var incoming = await renderer.FlushAsync();
            using var initial = SKBitmap.Decode(incoming!.ImageBytes);
            var before = renderer.Metrics!;
            var history = editor.HistoryCount;
            var config = Global.CanvasSerialize(editor.Draft);

            Click(window, "编辑文字内容");
            var dialog = window.GetVisualDescendants().OfType<DesktopTextContentDialog>().Single();
            Pump();
            var choice = dialog.Form.GetVisualDescendants().OfType<NativeSelect>().Single(c => AutomationProperties.GetName(c) == "照片来源");
            var trigger = choice.GetVisualDescendants().OfType<Button>().Single();
            Assert.True(trigger.Focus(NavigationMethod.Tab));
            Press(PhysicalKey.Enter);
            Assert.True(choice.IsDropDownOpen);
            var popup = choice.GetVisualDescendants().OfType<global::Avalonia.Controls.Primitives.Popup>().Single();
            var option = popup.Child!.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "第二张照片");
            Press(PhysicalKey.End);
            Assert.True(option.IsFocused);
            Press(PhysicalKey.Escape);
            Assert.False(choice.IsDropDownOpen);
            Assert.True(trigger.IsFocused);
            Assert.True(dialog.IsOpen);
            Assert.Equal("A", dialog.Form.BoundContainerId);

            Tap(trigger);
            Assert.True(choice.IsDropDownOpen);
            Tap(option);
            Assert.False(choice.IsDropDownOpen);
            Assert.Equal("B", dialog.Form.BoundContainerId);
            Assert.Equal(config, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(before, renderer.Metrics);

            Click(dialog.Form, complete ? "完成" : "取消");
            await Until(() => !(bool)NativeDesignerTestAccess.Field(window, "editingContent"));
            await Settled(window);
            Assert.Equal(history + (complete ? 1 : 0), editor.HistoryCount);
            Assert.Equal(complete ? "B" : "A", Assert.IsType<WMText>(WMControlTree.Find(editor.Draft, "TEXT")).BindedContainerId);
            Assert.Equal(before.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(before.CompositeCount + (complete ? 1 : 0), renderer.Metrics.CompositeCount);
            Assert.Equal(before.EncodeCount, renderer.Metrics.EncodeCount);
            if (!complete) return;

            var output = await renderer.FlushAsync();
            var canonical = await new WatermarkHelper().GenerationDesignPreviewAsync(editor.Draft, null);
            using var actual = SKBitmap.Decode(output!.ImageBytes);
            using var expected = SKBitmap.Decode(canonical.ImageBytes);
            Assert.False(initial.Pixels.SequenceEqual(actual.Pixels));
            Assert.Equal(expected.Pixels, actual.Pixels);
            Assert.True(editor.Undo());
            Assert.Equal(config, Global.CanvasSerialize(editor.Draft));

            void Tap(Control control)
            {
                var center = new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
                var inWindow = control.TranslatePoint(center, window)!.Value;
                window.MouseDown(inWindow, MouseButton.Left);
                window.MouseUp(inWindow, MouseButton.Left);
                Pump();
            }

            void Press(PhysicalKey key)
            {
                window.KeyPressQwerty(key, RawInputModifiers.None);
                window.KeyReleaseQwerty(key, RawInputModifiers.None);
                Pump();
            }

            void Pump()
            {
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
        }
        finally
        {
            foreach (var dialog in window.GetVisualDescendants().OfType<DesktopTextContentDialog>().ToArray())
                await dialog.DisposeAsync();
            await Until(() => !(bool)NativeDesignerTestAccess.Field(window, "editingContent"));
            window.GetVisualDescendants().OfType<TemplateCanvas>().Single().Editor!.MarkSaved();
            window.Close();
            await Until(() => !window.IsVisible);
        }
    }
    private static TextBox Field(Control view, string name) => Assert.Single(view.GetVisualDescendants().OfType<TextBox>(), input => AutomationProperties.GetName(input) == name);
    private static global::Avalonia.Controls.Primitives.ToggleButton Toggle(Control view, string name) => Assert.Single(view.GetVisualDescendants().OfType<global::Avalonia.Controls.Primitives.ToggleButton>(), input => AutomationProperties.GetName(input) == name);
    private static void Click(Control view, string name) => view.GetVisualDescendants().OfType<Button>().First(button => AutomationProperties.GetName(button) == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Choose(Control view, string name, string label)
    { var box = Assert.Single(view.GetVisualDescendants().OfType<ComboBox>(), input => AutomationProperties.GetName(input) == name); box.SelectedItem = box.Items.Cast<object>().First(item => item.ToString() == label); }
    private static async Task Settled(MainWindow window) => await Until(() => ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).IsCompleted);
    private static async Task Until(Func<bool> condition) { var end = DateTime.UtcNow.AddSeconds(10); while (!condition() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(condition()); }
}
