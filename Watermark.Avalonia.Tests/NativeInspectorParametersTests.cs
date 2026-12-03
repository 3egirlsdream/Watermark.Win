using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using System.Reflection;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeInspectorParametersTests
{
    [AvaloniaTheory]
    [InlineData("粗体")] [InlineData("斜体")]
    public async Task TextStyleButtons_ReuseTheSharedSceneAndExactCanonicalPixels(string label)
    {
        var window = new MainWindow(Editor("text").Draft); window.Show(); var canvas = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
        async Task Settled()
        {
            var limit = DateTime.UtcNow.AddSeconds(10);
            while ((canvas.CurrentFrame is null || !((Task)NativeDesignerTestAccess.Field(window, "renderTask")).IsCompleted) && DateTime.UtcNow < limit) await Task.Delay(10);
            Assert.NotNull(canvas.CurrentFrame); Assert.True(((Task)NativeDesignerTestAccess.Field(window, "renderTask")).IsCompleted); Pump();
        }
        try
        {
            await Settled(); var editor = canvas.Editor!; editor.Select("NODE"); NativeDesignerTestAccess.OpenFullProperties(window); Pump(); var original = Global.CanvasSerialize(editor.Draft);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer"); var before = renderer.Metrics!;
            var button = window.GetVisualDescendants().OfType<ToggleButton>().Single(control => AutomationProperties.GetName(control) == label); button.BringIntoView(); Pump();
            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left); await Settled();
            var text = Assert.IsType<WMText>(editor.Draft.Children[0]); Assert.True(label == "粗体" ? text.IsBold : text.IsItalic); Assert.Equal(2, editor.HistoryCount);
            var ready = renderer.Metrics!; Assert.Equal(before.DecodeCount, ready.DecodeCount); Assert.Equal(before.EncodeCount, ready.EncodeCount);
            Assert.Equal(before.LayoutCount + 1, ready.LayoutCount); Assert.Equal(before.LayerRasterCount + 1, ready.LayerRasterCount); Assert.Equal(before.CompositeCount + 1, ready.CompositeCount);
            await using var canonical = await new WMDesignSceneRenderer(new WatermarkHelper()).OpenSessionAsync(
                editor.Draft, null, WMDesignSceneSessionOptions.Default with { DirectNativeSurfaces = true });
            using var actual = window.Designer.DesignEngine.CompositeToBitmap();
            using var expected = await Assert.IsAssignableFrom<IWMDesignSceneSurfaceSession>(canonical).CopySurfaceAsync();
            Assert.Equal(expected.Pixels, actual.Pixels);
            await canonical.FlushAsync();
            var flushed = canonical.Metrics;
            await canonical.FlushAsync();
            Assert.Equal(flushed, canonical.Metrics);
            Assert.True(editor.Undo()); await Settled(); Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally { canvas.Editor!.MarkSaved(); window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("text", "字号", "% 短边", .1)] [InlineData("text", "字距", "% 短边", .05)]
    [InlineData("line", "粗细", "像素", 1)] [InlineData("line", "长度", "%", 1)]
    [InlineData("logo", "尺寸", "% 短边", .1)] [InlineData("container", "水平坐标", "%", .1)]
    [InlineData("container", "水平缩放", "×", .01)] [InlineData("container", "旋转", "°", .1)]
    [InlineData("container", "统一间距", "%", .1)]
    public void NumericRows_KeepOriginalUnitsPrecisionAndCenteredReadouts(string kind, string label, string unit, double step)
    {
        var editor = Editor(kind);
        using var inspector = new TemplateInspector();
        using var panel = new TemplateLayoutPanel();
        Control content;
        if (kind == "container") { panel.Display(editor); content = ScrollLayout(panel); }
        else { inspector.Display(editor); content = inspector; }
        var window = new Window { Width = 340, Height = 900, Content = content }; window.Show(); Pump();
        try
        {
            var field = Number(content, label); Assert.Equal((decimal)step, field.Number.Increment); Assert.Equal(step, field.Track.TickFrequency);
            var suffix = Assert.Single(field.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == unit); Assert.Equal(11, suffix.FontSize);
            var readout = Assert.Single(field.GetVisualDescendants().OfType<Grid>(), grid => grid.Classes.Contains("inspector-readout"));
            Assert.Equal(unit.Length > 2 ? 94 : 76, readout.Bounds.Width); Assert.Equal(30, readout.Bounds.Height);
            var center = suffix.TranslatePoint(new Point(0, suffix.Bounds.Height / 2), readout)!.Value.Y; Assert.InRange(Math.Abs(center - 15), 0, .5);
            var value = field.Number.GetVisualDescendants().OfType<TextPresenter>().Single();
            Assert.False(string.IsNullOrWhiteSpace(value.Text)); Assert.True(value.Bounds.Width > 5);
            Assert.InRange(Math.Abs(value.TranslatePoint(new Point(0, value.Bounds.Height / 2), readout)!.Value.Y - 15), 0, .5);
            var gap = suffix.TranslatePoint(new Point(), readout)!.Value.X - value.TranslatePoint(new Point(value.Bounds.Width, 0), readout)!.Value.X;
            var evidence = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../artifacts/test-results/inspector-parameters-values")); Directory.CreateDirectory(evidence);
            File.WriteAllText(Path.Combine(evidence, label + ".json"), System.Text.Json.JsonSerializer.Serialize(new { gap, value.Text,
                controls = field.Number.GetVisualDescendants().OfType<Control>().Select(control => new { type = control.GetType().Name, control.Name, bounds = control.Bounds.ToString(),
                    margin = control.Margin.ToString(), width = control.Width.ToString(), minWidth = control.MinWidth.ToString() }) }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            Assert.InRange(gap, 1.5, 2.5);
            Assert.Equal(30, field.Number.Bounds.Height); Assert.Equal(30, field.Track.Bounds.Height); Assert.False(editor.IsDirty);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void SizeRows_DoNotRepeatTheUnitSelectorCaptionAndUseOriginalThumbGeometry()
    {
        var editor = Editor("container"); using var panel = new TemplateLayoutPanel(); panel.Display(editor);
        var window = new Window { Width = 340, Height = 900, Content = ScrollLayout(panel) }; window.Show(); Pump();
        try
        {
            foreach (var label in new[] { "宽度", "高度" })
            {
                var field = Number(panel, label + "百分比"); Assert.DoesNotContain(field.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == label && text.IsEffectivelyVisible);
                var thumb = field.Track.GetVisualDescendants().OfType<Thumb>().Single(); Assert.Equal(new Size(15, 15), thumb.Bounds.Size);
                var surface = thumb.GetVisualDescendants().OfType<Border>().Single(); Assert.Equal(Colors.White, Assert.IsAssignableFrom<ISolidColorBrush>(surface.Background).Color);
                Assert.Equal(new Thickness(2), surface.BorderThickness); Assert.Equal("#ff2878e5", surface.BorderBrush!.ToString());
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DesktopRange_UsesBrowserStepsAndOneUndoPerKeyOrPointerGesture()
    {
        var editor = Editor("container");
        using var panel = new TemplateLayoutPanel();
        panel.Display(editor);
        var window = new Window { Width = 340, Height = 900, Content = ScrollLayout(panel) };
        window.Show();
        try
        {
            var original = Global.CanvasSerialize(editor.Draft);
            var field = Number(panel, "旋转");
            field.Track.BringIntoView();
            Pump();
            Assert.True(field.Track.Focus(NavigationMethod.Tab));

            Press(PhysicalKey.ArrowRight);
            Assert.Equal(.1, Rotation());
            Assert.Equal(2, editor.HistoryCount);
            Press(PhysicalKey.PageUp);
            Assert.Equal(36.1, Rotation());
            Assert.Equal(3, editor.HistoryCount);
            Press(PhysicalKey.PageDown);
            Assert.Equal(.1, Rotation());
            Assert.Equal(4, editor.HistoryCount);
            Assert.True(editor.Undo());
            Assert.True(editor.Undo());
            Assert.True(editor.Undo());
            Pump();
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));

            field = Number(panel, "旋转");
            field.Track.BringIntoView();
            Pump();
            var thumb = field.Track.GetVisualDescendants().OfType<Thumb>().Single();
            var start = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Vector(24, 0));
            window.MouseMove(start + new Vector(48, 0));
            Assert.True(editor.IsTransactionActive);
            Assert.True(Rotation() > .1);
            Assert.Equal(4, editor.HistoryCount);
            window.MouseUp(start + new Vector(48, 0), MouseButton.Left);
            Pump();
            Assert.False(editor.IsTransactionActive);
            Assert.Equal(2, editor.HistoryCount);
            Assert.True(editor.Undo());
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally { window.Close(); }

        double Rotation() => editor.Draft.Children[0].Style.Transform.Rotation;
        void Press(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Pump();
        }
    }

    [AvaloniaFact]
    public void DesktopReadout_RoundsToTheAdvertisedStepAndEscapeRestoresTheDraft()
    {
        var editor = Editor("container");
        using var panel = new TemplateLayoutPanel();
        panel.Display(editor);
        var window = new Window { Width = 340, Height = 900, Content = ScrollLayout(panel) };
        window.Show();
        try
        {
            var original = Global.CanvasSerialize(editor.Draft);
            var field = Number(panel, "水平缩放");
            var input = field.Number.GetVisualDescendants().OfType<TextBox>().Single();
            Assert.Equal(28, input.Bounds.Height);
            Assert.Equal(18, input.LineHeight);
            field.Number.Value = 1.237m;
            Assert.Equal(1.24, editor.Draft.Children[0].Style.Transform.ScaleX);
            Assert.Equal(1.24, field.Track.Value);
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Pump();
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(1, editor.HistoryCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void DesktopNumericField_ContinuesReceivingKeysAfterEscapeOrUndo(bool fromRange)
    {
        var editor = Editor("text");
        using var inspector = new TemplateInspector();
        inspector.Display(editor);
        var window = new Window { Width = 300, Height = 900, Content = inspector };
        window.Show();
        try
        {
            Pump();
            var original = Global.CanvasSerialize(editor.Draft);
            var field = Number(inspector, "字距");
            var input = field.Number.GetVisualDescendants().OfType<TextBox>().Single();
            var initial = field.Track.Value;
            if (fromRange)
            {
                Assert.True(field.Track.Focus(NavigationMethod.Tab));
                Press(PhysicalKey.ArrowRight);
                Assert.Equal(initial + .05, field.Track.Value, 8);
                Assert.True(editor.Undo());
            }
            else
            {
                Assert.True(input.Focus(NavigationMethod.Tab));
                field.Number.Value = 1.77m;
                Assert.True(editor.IsTransactionActive);
                Press(PhysicalKey.Escape);
            }

            Pump();
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.False(editor.IsTransactionActive);
            field = Number(inspector, "字距");
            Assert.Equal(initial, field.Track.Value, 8);
            if (fromRange)
            {
                Assert.True(field.Track.IsFocused);
                Press(PhysicalKey.ArrowRight);
            }
            else
            {
                input = field.Number.GetVisualDescendants().OfType<TextBox>().Single();
                Assert.True(input.IsFocused);
                Press(PhysicalKey.ArrowUp);
                Press(PhysicalKey.Enter);
            }

            Assert.Equal(initial + .05, Assert.IsType<WMText>(editor.Draft.Children[0]).LetterSpacing, 8);
            Assert.Equal(2, editor.HistoryCount);
            Assert.False(editor.IsTransactionActive);
        }
        finally { window.Close(); }

        void Press(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Pump();
        }
    }

    [AvaloniaTheory]
    [InlineData(.1, 4, .01, 1.2, 1.59, 3.99, 3.59)]
    [InlineData(-100, 100, .1, 2, 22, 99.9, 79.8)]
    [InlineData(.1, 25, .1, 2, 4.5, 24.9, 22.3)]
    [InlineData(-1, 3, .05, 0, .4, 2.95, 2.5)]
    [InlineData(-180, 179.9, .1, 0, 36, 179.8, 143.7)]
    [InlineData(1, 100, 1, 40, 50, 100, 89)]
    [InlineData(0, 1, .25, .5, .75, 1, .5)]
    [Trait("Platform", "Windows")]
    public void WindowsInspectorRange_KeepsWebViewKeyboardStepsAndFullNumericMaximum(
        double minimum, double maximum, double step, double initial, double pageUp, double end, double pageDownFromEnd)
    {
        if (!OperatingSystem.IsWindows()) return;

        var values = new List<double>();
        var ended = 0;
        var field = new InspectorNumericField("数值", initial, minimum, maximum, step, values.Add,
            () => { }, () => ended++, () => { }, desktopInspector: true);
        var window = new Window { Width = 300, Height = 180, Content = field };
        window.Show();
        try
        {
            Pump();
            Assert.True(field.Track.Focus(NavigationMethod.Tab));
            Press(PhysicalKey.PageUp, pageUp);
            Press(PhysicalKey.PageDown, initial);
            Press(PhysicalKey.Home, minimum);
            Press(PhysicalKey.ArrowRight, minimum + step);
            Press(PhysicalKey.End, end);
            Assert.Equal(5, ended);
            Press(PhysicalKey.ArrowRight, end);
            Press(PhysicalKey.End, end);
            Assert.Equal(5, values.Count);
            Assert.Equal(5, ended);
            Press(PhysicalKey.ArrowLeft, end - step);
            Press(PhysicalKey.PageDown, pageDownFromEnd);
            Press(PhysicalKey.PageUp, end - step);
            Assert.Equal(8, values.Count);
            Assert.Equal(8, ended);

            field.Number.Value = (decimal)maximum;
            Assert.Equal(maximum, values[^1], 8);
            Assert.Equal(end, field.Track.Value, 8);
            Assert.Equal((decimal)maximum, field.Number.Value);
            var gradient = Assert.IsType<LinearGradientBrush>(field.Track.Background);
            Assert.Equal(1, gradient.GradientStops[1].Offset);

            Press(PhysicalKey.ArrowRight, end, expectedNumber: maximum);
            Assert.Equal(9, values.Count);
            Press(PhysicalKey.ArrowLeft, end - step);
            Assert.Equal(10, values.Count);
        }
        finally { window.Close(); }

        void Press(PhysicalKey key, double expected, double? expectedNumber = null)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Pump();
            Assert.True(field.Track.IsFocused);
            Assert.Equal(expected, field.Track.Value, 8);
            Assert.Equal(expectedNumber ?? expected, (double)field.Number.Value!.Value, 8);
        }
    }

    [AvaloniaTheory]
    [InlineData(0, 100, .1, 21.237, 21.2, "21.2", 21.3, 71.136, 71.1, "71.1", 71)]
    [InlineData(-100, 100, .1, -5.187, -5.2, "-5.2", -5.1, -12.375, -12.4, "-12.4", -12.5)]
    [InlineData(.1, 4, .01, 1.235, 1.24, "1.24", 1.25, 3.998, 3.99, "4", 3.98)]
    [InlineData(.1, 4, .01, .104, .1, "0.1", .11, .099, .1, "0.1", .099)]
    [InlineData(-180, 179.9, .1, 179.876, 179.8, "179.9", 179.876, 181.12, 179.8, "181.1", 179.7)]
    [InlineData(-1, 3, .05, -.975, -.95, "-0.98", -.9, 2.927, 2.95, "2.93", 2.9)]
    [InlineData(0, 1, .25, .125, .25, "0.13", .5, .375, .5, "0.38", .25)]
    [InlineData(.1, 25, .1, 3.05, 3, "3.1", 3.1, 1.35, 1.3, "1.4", 1.2)]
    [InlineData(1, 100, 1, 43.5, 44, "44", 45, 99.49, 99, "99", 98)]
    [InlineData(.1, 4, .01, 4.125, 3.99, "4.13", 4.125, 1.005, 1, "1", .99)]
    [Trait("Platform", "Windows")]
    public void WindowsInspectorRange_ProjectsStoredAndRefilledValuesWithoutEditingThem(
        double min, double max, double step, double imported, double importedTick, string importedDisplay,
        double afterRight, double refilled, double refilledTick, string refilledDisplay, double afterLeft)
    {
        if (!OperatingSystem.IsWindows()) return;

        var model = imported;
        var updates = 0;
        var field = new InspectorNumericField("数值", imported, min, max, step,
            value => { model = value; updates++; }, () => { }, () => { }, () => { }, desktopInspector: true);
        var window = new Window { Width = 300, Height = 180, Content = field };
        window.Show();
        try
        {
            Pump();
            var input = field.Number.GetVisualDescendants().OfType<TextBox>().Single();
            Assert.True(field.Track.Focus(NavigationMethod.Tab));
            AssertPresentation(imported, importedTick, importedDisplay);
            Assert.Equal(0, updates);

            Press(PhysicalKey.ArrowRight);
            Assert.Equal(afterRight, model, 8);
            var beforeRefill = afterRight == imported ? 0 : 1;
            Assert.Equal(beforeRefill, updates);

            model = refilled;
            field.SetValue(refilled);
            Pump();
            AssertPresentation(refilled, refilledTick, refilledDisplay);
            Assert.Equal(beforeRefill, updates);

            // Tabbing through this numeric field must not normalize an imported value.
            Assert.True(input.Focus(NavigationMethod.Tab));
            Assert.True(field.Track.Focus(NavigationMethod.Tab));
            AssertPresentation(refilled, refilledTick, refilledDisplay);
            Assert.Equal(beforeRefill, updates);

            Press(PhysicalKey.ArrowLeft);
            Assert.Equal(afterLeft, model, 8);
            Assert.Equal(beforeRefill + (afterLeft == refilled ? 0 : 1), updates);

            void AssertPresentation(double expected, double expectedTick, string expectedText)
            {
                Assert.Equal(expected, model, 8);
                Assert.Equal(expectedTick, field.Track.Value, 8);
                Assert.Equal(expectedText, input.Text);
                var rail = Assert.IsType<LinearGradientBrush>(field.Track.Background);
                Assert.Equal(Math.Clamp((expected - min) / (max - min), 0, 1), rail.GradientStops[1].Offset, 10);
            }
        }
        finally { window.Close(); }

        void Press(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Pump();
            Assert.True(field.Track.IsFocused);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public void TextFormatting_UsesOriginalIndependentIconButtonsAndOneUndo(bool mobile)
    {
        var editor = Editor("text"); using var inspector = new TemplateInspector { MobileStyle = mobile }; inspector.Display(editor);
        var window = new Window { Width = 300, Height = 900, Content = inspector }; window.Show(); Pump();
        try
        {
            var buttons = inspector.GetVisualDescendants().OfType<ToggleButton>().Where(button => button.Classes.Contains("inspector-text-style")).ToArray();
            Assert.Equal(new[] { "粗体", "斜体" }, buttons.Select(AutomationProperties.GetName)); Assert.Contains(inspector.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "排版");
            Assert.All(buttons, button => { Assert.Equal(mobile ? 40 : 34, button.Bounds.Height); Assert.Equal(buttons[0].Bounds.Width, button.Bounds.Width, 4);
                Assert.Equal(new Size(16, 16), Assert.Single(button.GetVisualDescendants().OfType<PhosphorIcon>()).Bounds.Size); Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment); });
            var original = Global.CanvasSerialize(editor.Draft); buttons[0].IsChecked = true; Pump(); Assert.True(Assert.IsType<WMText>(editor.Draft.Children[0]).IsBold); Assert.Equal(2, editor.HistoryCount);
            var italic = inspector.GetVisualDescendants().OfType<ToggleButton>().Single(button => AutomationProperties.GetName(button) == "斜体"); italic.IsChecked = true; Pump();
            var text = Assert.IsType<WMText>(editor.Draft.Children[0]); Assert.True(text.IsBold); Assert.True(text.IsItalic); Assert.Equal(3, editor.HistoryCount);
            Assert.True(editor.Undo()); Assert.True(editor.Undo()); Pump(); Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            buttons[0].IsChecked = false; buttons[0].IsChecked = true; Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally { window.Close(); }
    }

    private static ScrollViewer ScrollLayout(TemplateLayoutPanel panel)
    {
        if (panel.Children.OfType<Border>().Select(card => card.Child).OfType<Expander>().SingleOrDefault() is { } advanced)
            advanced.IsExpanded = true;
        return new ScrollViewer
        {
            Content = panel,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }

    private static InspectorNumericField Number(Control root, string label) => Assert.Single(root.GetVisualDescendants().OfType<InspectorNumericField>(), field => AutomationProperties.GetName(field.Number) == label);
    private static WMTemplateEditorState Editor(string kind)
    {
        IWMControl node = kind switch { "text" => new WMText { FontFamily = "Arial", FontSize = 2, Exifs = [new() { Prefix = "Watermark" }] }, "logo" => new WMLogo(), "line" => new WMLine { Thickness = 3 }, _ => new WMContainer { BackgroundColor = "#E53D45FF" } };
        node.ID = "NODE"; node.Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(40), Height = WMStyleLength.Percent(30) };
        var editor = WMTemplateEditorState.Create(new WMCanvas { LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 600, ReferenceHeight = 400 }, ImageProperties = new() { Show = false }, Children = [node] }, trackDefaultPrimary: false); editor.Select("NODE"); return editor;
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
}
