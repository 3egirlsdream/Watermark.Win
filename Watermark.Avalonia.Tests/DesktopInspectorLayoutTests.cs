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
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopInspectorLayoutTests
{
    [AvaloniaTheory]
    [InlineData("container", "percent", 340, 430, false)]
    [InlineData("container", "auto", 470, 500, false)]
    [InlineData("container", "anchored", 550, 820, false)]
    [InlineData("container", "flow", 570, 540, false)]
    [InlineData("logo", "percent", 620, 760, false)]
    [InlineData("text", "percent", 480, 520, false)]
    [InlineData("line", "percent", 350, 550, false)]
    [InlineData("container", "percent", 540, 550, true)]
    public void OverlayTriggerStaysCenteredAndFloatingPanelFitsInsideTheCanvas(
        string kind, string mode, double width, double height, bool locked)
    {
        var editor = Editor(kind, mode, locked);
        var original = Global.CanvasSerialize(editor.Draft);
        using var canvas = new TemplateCanvas { Editor = editor };
        using var overlay = new TemplateLayoutOverlay(canvas);
        overlay.Display(editor);
        var host = new Grid { Children = { canvas, overlay } };
        var window = new Window { Width = width, Height = height, Content = host };
        window.Show();
        try
        {
            Pump(window);
            var trigger = Assert.Single(overlay.GetVisualDescendants().OfType<Button>(),
                button => AutomationProperties.GetAutomationId(button) == "template-layout-toggle");
            var center = trigger.TranslatePoint(new Point(trigger.Bounds.Width / 2, 0), overlay)!.Value.X;
            Assert.InRange(Math.Abs(center - overlay.Bounds.Width / 2), 0, .5);
            Assert.False(overlay.IsOpen);
            Tap(trigger);
            Pump(window);

            var floating = Assert.Single(overlay.GetVisualDescendants().OfType<Border>(),
                border => AutomationProperties.GetAutomationId(border) == "template-layout-floating");
            var position = floating.TranslatePoint(default, overlay)!.Value;
            var triggerBottom = trigger.TranslatePoint(new Point(0, trigger.Bounds.Height), overlay)!.Value.Y;
            Assert.True(overlay.IsOpen);
            Assert.True(canvas.IsEffectivelyEnabled);
            Assert.True(canvas.IsEffectivelyVisible);
            Assert.InRange(floating.Bounds.Width, 200, 340);
            Assert.True(position.X >= 8);
            Assert.True(position.Y >= triggerBottom);
            Assert.True(position.X + floating.Bounds.Width <= overlay.Bounds.Width);
            Assert.True(position.Y + floating.Bounds.Height <= overlay.Bounds.Height);
            var scroll = Assert.Single(floating.GetVisualDescendants().OfType<ScrollViewer>(), scroll => scroll.Content is TemplateLayoutPanel);
            var advanced = Advanced(Assert.IsType<TemplateLayoutPanel>(scroll.Content));
            Assert.False(advanced.IsExpanded);
            advanced.IsExpanded = true;
            Pump(window);
            if (mode == "flow")
                Assert.DoesNotContain(floating.GetVisualDescendants().OfType<Button>(),
                    button => AutomationProperties.GetName(button) == "重置变换");
            else
                Assert.Equal(!locked, Reset(floating).IsEffectivelyEnabled);

            Tap(trigger);
            Pump(window);
            Assert.False(overlay.IsOpen);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(1, editor.HistoryCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("container", "auto", false)]
    [InlineData("container", "percent", false)]
    [InlineData("container", "percent", true)]
    [InlineData("logo", "auto", false)]
    [InlineData("logo", "percent", false)]
    public void SizeAndTransformCardsUseCenteredNativeNumericRows(string kind, string mode, bool locked)
    {
        var editor = Editor(kind, mode, locked);
        using var panel = new TemplateLayoutPanel();
        var window = Show(panel, editor);
        try
        {
            var size = (StackPanel)Section(panel, "尺寸与定位").Child!;
            var transform = Assert.IsType<StackPanel>(Advanced(panel).Content);
            var choices = size.GetVisualDescendants().OfType<InspectorOptionGroup<WMStyleUnit>>().ToArray();
            Assert.Equal(new[] { "宽度", "高度" }, choices.Select(AutomationProperties.GetName));
            Assert.Equal(mode == "auto" ? 0 : 2, size.GetVisualDescendants().OfType<InspectorNumericField>().Count());
            string[] transformLabels = ["层叠顺序", "水平坐标", "垂直坐标", "旋转", "水平缩放", "垂直缩放"];
            Assert.Equal(transformLabels, transform.GetVisualDescendants().OfType<InspectorNumericField>()
                .Select(field => AutomationProperties.GetName(field.Number)).Where(transformLabels.Contains));
            Assert.Equal(!locked, Reset(transform).IsEffectivelyEnabled);

            var heading = Assert.IsAssignableFrom<TextBlock>(size.Children[0]);
            Assert.Equal(11, heading.FontSize);
            Assert.Equal(16.5, heading.LineHeight);
            Assert.Contains(transform.Children.OfType<TextBlock>(), field => field.Text == "变换" && field.FontSize == 11);
            foreach (var stack in new[] { size, transform })
            {
                Assert.Equal(!locked, stack.IsEffectivelyEnabled);
                foreach (var field in stack.GetVisualDescendants().OfType<InspectorNumericField>())
                {
                    var readout = field.Children.OfType<Grid>().Single(grid => grid.Classes.Contains("inspector-readout"));
                    Assert.Equal(30, readout.Bounds.Height);
                    var center = field.Number.TranslatePoint(new Point(0, field.Number.Bounds.Height / 2), field)!.Value.Y;
                    var trackCenter = field.Track.TranslatePoint(new Point(0, field.Track.Bounds.Height / 2), field)!.Value.Y;
                    var rail = field.Track.GetVisualDescendants().OfType<Border>().Single(control => control.Name == "PART_ContinuousRail");
                    var thumb = field.Track.GetVisualDescendants().OfType<Border>().Single(control => control.Name == "PART_ThumbSurface");
                    Assert.InRange(Math.Abs(center - trackCenter), 0, .5);
                    var railCenter = rail.TranslatePoint(new Point(0, rail.Bounds.Height / 2), field)!.Value.Y;
                    var thumbCenter = thumb.TranslatePoint(new Point(0, thumb.Bounds.Height / 2), field)!.Value.Y;
                    Assert.InRange(Math.Abs(center - railCenter), 0, 1);
                    Assert.InRange(Math.Abs(center - thumbCenter), 0, 1);
                    Assert.InRange(Math.Abs(railCenter - thumbCenter), 0, .5);
                }
            }
            Assert.False(editor.IsDirty);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("container", "auto")][InlineData("container", "percent")][InlineData("container", "anchored")][InlineData("container", "flow")]
    [InlineData("logo", "percent")][InlineData("text", "percent")][InlineData("line", "percent")]
    public void LayoutCardsFollowSelectionWhileContentInspectorAndDraftStayIndependent(string kind, string mode)
    {
        var editor = Editor(kind, mode);
        var original = Global.CanvasSerialize(editor.Draft);
        using var inspector = new TemplateInspector();
        using var panel = new TemplateLayoutPanel();
        inspector.Display(editor);
        panel.Display(editor);
        var host = new Grid { ColumnDefinitions = new("*,*") };
        var scroll = new ScrollViewer { Content = panel };
        Grid.SetColumn(inspector, 1);
        host.Children.Add(scroll);
        host.Children.Add(inspector);
        var window = new Window { Width = 680, Height = 900, Content = host };
        window.Show();
        try
        {
            Pump(window);
            var sections = panel.Children.OfType<Border>().Select(border => border.Child)
                .OfType<StackPanel>().Select(stack => Assert.IsAssignableFrom<TextBlock>(stack.Children[0]).Text).ToArray();
            Assert.Contains("尺寸与定位", sections);
            Assert.Equal(kind == "container", sections.Contains("连续布局"));
            Assert.Equal(mode != "flow", sections.Contains("快捷对齐与锚定"));
            Assert.False(Advanced(panel).IsExpanded);
            Assert.Contains("画布全局布局", sections);
            var inspectorNames = inspector.GetVisualDescendants().OfType<Control>().Select(AutomationProperties.GetName).ToArray();
            Assert.DoesNotContain(inspectorNames, name => name is
                "尺寸策略" or "水平坐标" or "定位方式" or "层叠顺序" or "所属容器" or "重置变换");
            if (kind == "line")
            {
                Assert.Contains("粗细", inspectorNames);
                Assert.Contains("长度", inspectorNames);
            }

            editor.Select(null);
            Pump(window);
            Assert.NotNull(Section(panel, "画布全局布局"));
            Assert.Contains(panel.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == "点击画布中的组件即可调整尺寸和布局");
            Assert.DoesNotContain(panel.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "重置变换");
            editor.Select("NODE");
            Pump(window);
            Advanced(panel).IsExpanded = true;
            Pump(window);
            var resetButtons = panel.GetVisualDescendants().OfType<Button>()
                .Where(button => AutomationProperties.GetName(button) == "重置变换");
            Assert.Equal(mode == "flow" ? 0 : 1, resetButtons.Count());
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(1, editor.HistoryCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("locked")][InlineData("hidden")][InlineData("disposed")][InlineData("selection")]
    public void ResetButtonRejectsUnavailableAndRetiredControls(string state)
    {
        var editor = Editor("container", "percent", state == "locked");
        using var panel = new TemplateLayoutPanel();
        var window = Show(panel, editor);
        var button = Reset(panel);
        try
        {
            if (state == "hidden") panel.IsVisible = false;
            if (state == "disposed") panel.Dispose();
            if (state == "selection") editor.Select(null);
            Pump(window);

            var original = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;
            Tap(button);
            Pump(window);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ResetCommitsOneUndoAndKeepsSizesAndInsets()
    {
        var editor = Editor("container", "anchored");
        using var panel = new TemplateLayoutPanel();
        var window = Show(panel, editor);
        var original = Global.CanvasSerialize(editor.Draft);
        try
        {
            var retired = Reset(panel);
            Tap(retired);
            Pump(window);
            var style = Assert.Single(editor.Draft.Children).Style;
            Assert.Equal(0, style.Transform.OffsetXPercent);
            Assert.Equal(0, style.Transform.OffsetYPercent);
            Assert.Equal(1, style.Transform.ScaleX);
            Assert.Equal(1, style.Transform.ScaleY);
            Assert.Equal(0, style.Transform.Rotation);
            Assert.Equal(7, style.Left!.Value, 8);
            Assert.Equal(4, style.Top!.Value, 8);
            Assert.Null(style.Right);
            Assert.Null(style.Bottom);
            Assert.Equal(40, style.Width.Value);
            Assert.Equal(2, editor.HistoryCount);
            Tap(retired);
            Tap(Reset(panel));
            Pump(window);
            Assert.Equal(2, editor.HistoryCount);

            Assert.True(editor.Undo());
            Pump(window);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.True(editor.Redo());
            Pump(window);
            Assert.Equal(0, editor.Draft.Children[0].Style.Transform.Rotation);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DesignerResetReusesTheBaseAndRasterAndMatchesCanonicalPixels()
    {
        var document = Editor("container", "anchored").Draft;
        var window = new MainWindow(document) { Width = 1060, Height = 850 };
        window.Show();
        var canvas = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
        var engine = window.Designer.DesignEngine;
        try
        {
            await Settled();
            var editor = canvas.Editor!;
            editor.Select("NODE");
            var overlay = window.GetVisualDescendants().OfType<TemplateLayoutOverlay>().Single();
            overlay.Open();
            Pump(window);
            Advanced(Assert.Single(overlay.GetVisualDescendants().OfType<TemplateLayoutPanel>())).IsExpanded = true;
            Pump(window);
            var button = Reset(overlay);
            button.BringIntoView();
            Pump(window);
            var before = engine.GetMetrics();
            var revision = engine.Revision;
            var original = Global.CanvasSerialize(editor.Draft);

            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            await Settled();
            var after = engine.GetMetrics();
            Assert.Equal(2, editor.HistoryCount);
            Assert.Equal(before.BaseBuildCount, after.BaseBuildCount);
            Assert.Equal(before.MeasureCount, after.MeasureCount);
            Assert.Equal(before.NodeRasterCount, after.NodeRasterCount);
            Assert.Equal(before.LayoutPassCount + 1, after.LayoutPassCount);
            Assert.Equal(revision + 1, engine.Revision);

            Tap(Reset(overlay));
            await Settled();
            Assert.Equal(after, engine.GetMetrics());
            Assert.Equal(revision + 1, engine.Revision);
            Assert.Equal(2, editor.HistoryCount);

            await using var canonical = await new WMDesignSceneRenderer(new WatermarkHelper()).OpenSessionAsync(
                editor.Draft, null, WMDesignSceneSessionOptions.Default with { DirectNativeSurfaces = true });
            using var expected = await Assert.IsAssignableFrom<IWMDesignSceneSurfaceSession>(canonical).CopySurfaceAsync();
            using var actual = engine.CompositeToBitmap();
            Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
            Assert.Equal(expected.Pixels, actual.Pixels);
            await canonical.FlushAsync();
            var flushed = canonical.Metrics;
            await canonical.FlushAsync();
            Assert.Equal(flushed, canonical.Metrics);
            Assert.True(editor.Undo());
            await Settled();
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally
        {
            canvas.Editor!.MarkSaved();
            window.Close();
        }

        async Task Settled()
        {
            await ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(TimeSpan.FromSeconds(10));
            Pump(window);
            Assert.NotNull(canvas.CurrentFrame);
        }
    }

    private static Expander Advanced(TemplateLayoutPanel panel) =>
        Assert.Single(panel.Children.OfType<Border>().Select(card => card.Child).OfType<Expander>());

    private static Button Reset(Control root) => Assert.Single(root.GetVisualDescendants().OfType<Button>(),
        button => AutomationProperties.GetName(button) == "重置变换");

    private static Border Section(TemplateLayoutPanel panel, string title) => Assert.Single(panel.Children.OfType<Border>(),
        border => border.Child is StackPanel stack && stack.Children.FirstOrDefault() is TextBlock heading && heading.Text == title);

    private static WMTemplateEditorState Editor(string kind, string mode, bool locked = false)
    {
        IWMControl node = kind switch
        {
            "logo" => new WMLogo(),
            "text" => new WMText { Exifs = [new() { Prefix = "TEST" }] },
            "line" => new WMLine(),
            _ => new WMContainer { BackgroundColor = "#2468ACFF" }
        };
        node.ID = "NODE";
        node.Name = "参照节点";
        node.IsLocked = locked;
        node.Style = new WMStyle
        {
            Position = mode == "flow" ? WMPosition.Static : WMPosition.Absolute,
            Width = mode == "auto" ? WMStyleLength.Auto() : WMStyleLength.Percent(40),
            Height = mode == "auto" ? WMStyleLength.Auto() : WMStyleLength.Percent(30),
            Margin = new WMThickness(1, 2, 3, 4),
            Padding = new WMThickness(2),
            Transform = new WMTransform { OffsetXPercent = 2, OffsetYPercent = 3, ScaleX = 1.2, ScaleY = 1.1, Rotation = 15 }
        };
        if (mode == "anchored")
        {
            node.Style.Top = WMStyleLength.Percent(4);
            node.Style.Left = WMStyleLength.Percent(7);
        }
        var doc = new WMCanvas
        {
            Name = "布局验收",
            LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 600, ReferenceHeight = 400 },
            ImageProperties = new WMImage { Show = false }
        };
        if (mode == "flow")
        {
            var parent = new WMContainer { ID = "PARENT", Style = new WMStyle { Position = WMPosition.Absolute } };
            parent.Controls.Add(node);
            doc.Children.Add(parent);
        }
        else doc.Children.Add(node);
        var editor = WMTemplateEditorState.Create(doc, trackDefaultPrimary: false);
        editor.Select("NODE");
        return editor;
    }

    private static Window Show(TemplateLayoutPanel panel, WMTemplateEditorState editor)
    {
        panel.Display(editor);
        Advanced(panel).IsExpanded = true;
        var window = new Window { Width = 340, Height = 900, Content = new ScrollViewer { Content = panel }, UseLayoutRounding = false };
        window.Show();
        Pump(window);
        return window;
    }

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static void Tap(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
