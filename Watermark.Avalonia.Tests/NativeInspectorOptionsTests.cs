using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using System.Reflection;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class NativeInspectorOptionsTests
{
    [AvaloniaTheory]
    [InlineData("canvas", "尺寸策略", "跟随主图|固定画布", 2)]
    [InlineData("container", "宽度", "自动|百分比", 0)]
    [InlineData("container", "高度", "自动|百分比", 0)]
    [InlineData("container", "定位方式", "流式布局|自由定位", 0)]
    [InlineData("container", "溢出内容", "裁切|显示", 0)]
    [InlineData("container", "排列方向", "横向|纵向", 2)]
    [InlineData("container", "主轴对齐", "开始|居中|末尾", 0)]
    [InlineData("container", "交叉轴对齐", "开始|居中|末尾|文字基线", 0)]
    [InlineData("flow", "伸缩方式", "固定尺寸|允许收缩|填充剩余", 0)]
    [InlineData("line", "方向", "横向|纵向", 2)]
    [InlineData("asset", "素材用途", "照片|图形", 2)]
    [InlineData("primary", "主图填充", "覆盖|包含|拉伸", 3)]
    public void LayoutAndContentOptions_AreCenteredEqualWidthSegmentsWithPhosphorIcons(string kind, string name, string labels, int icons)
    {
        var inLayoutPanel = name is "尺寸策略" or "宽度" or "高度";
        var legacyMobile = name is "定位方式" or "溢出内容" or "排列方向" or "主轴对齐" or "交叉轴对齐" or "伸缩方式";
        var editor = Editor(kind, upgradeLayoutToV3: inLayoutPanel);
        using var inspector = new TemplateInspector { MobileStyle = legacyMobile };
        using var panel = new TemplateLayoutPanel();
        if (inLayoutPanel) panel.Display(editor);
        else inspector.Display(editor);
        Control content = inLayoutPanel ? panel : inspector;
        var window = new Window { Width = 340, Height = 850, Content = new ScrollViewer { Content = content } }; window.Show(); Pump();
        try
        {
            Assert.DoesNotContain(content.GetVisualDescendants().OfType<ComboBox>(), field => AutomationProperties.GetName(field) == name);
            var group = Group(content, name); var radios = group.GetVisualDescendants().OfType<RadioButton>().ToArray();
            Assert.Equal(labels.Split('|'), radios.Select(AutomationProperties.GetName)); Assert.Single(radios, radio => radio.IsChecked == true);
            Assert.Equal(icons, group.GetVisualDescendants().OfType<PhosphorIcon>().Count());
            Assert.All(radios, radio =>
            {
                Assert.Equal(30, radio.Bounds.Height); Assert.Equal(radios[0].Bounds.Width, radio.Bounds.Width, 4);
                Assert.Equal(HorizontalAlignment.Center, radio.HorizontalContentAlignment); Assert.Equal(VerticalAlignment.Center, radio.VerticalContentAlignment);
                var parts = Assert.IsType<StackPanel>(radio.Content);
                var center = parts.TranslatePoint(new Point(parts.Bounds.Width / 2, parts.Bounds.Height / 2), radio)!.Value;
                Assert.InRange(Math.Abs(center.X - radio.Bounds.Width / 2), 0, .25); Assert.InRange(Math.Abs(center.Y - radio.Bounds.Height / 2), 0, .25);
            });
            foreach (var icon in group.GetVisualDescendants().OfType<PhosphorIcon>()) Assert.Equal(new Size(16, 16), icon.Bounds.Size);
            Assert.False(editor.IsDirty); Assert.Equal(1, editor.HistoryCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task MainWindowSegments_UseOneSharedRenderAndPreserveExactCanonicalPixelsAndUndo()
    {
        var document = Editor("container", upgradeLayoutToV3: true).Draft;
        var window = new MainWindow(document) { Width = 1060, Height = 860 }; window.Show();
        var canvas = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
        async Task Settled()
        {
            var limit = DateTime.UtcNow.AddSeconds(10);
            while ((canvas.CurrentFrame is null || !((Task)NativeDesignerTestAccess.Field(window, "renderTask")).IsCompleted) && DateTime.UtcNow < limit) await Task.Delay(10);
            Assert.NotNull(canvas.CurrentFrame); Assert.True(((Task)NativeDesignerTestAccess.Field(window, "renderTask")).IsCompleted); Pump();
        }
        try
        {
            await Settled(); var editor = canvas.Editor!; editor.Select("NODE");
            var overlay = window.GetVisualDescendants().OfType<TemplateLayoutOverlay>().Single();
            overlay.Open(); Pump(); window.UpdateLayout();
            var panel = overlay.GetVisualDescendants().OfType<TemplateLayoutPanel>().Single();
            var group = Group(panel, "宽度");
            group.BringIntoView(); Pump(); window.UpdateLayout(); var button = group.GetVisualDescendants().OfType<RadioButton>().First();
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var before = renderer.Metrics!; var original = Global.CanvasSerialize(editor.Draft); var history = editor.HistoryCount;
            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left); await Settled();
            Assert.True(editor.Draft.Children[0].Style.Width.IsAuto); Assert.Equal(history + 1, editor.HistoryCount);
            var ready = renderer.Metrics!; Assert.Equal(before.DecodeCount, ready.DecodeCount); Assert.Equal(before.EncodeCount, ready.EncodeCount);
            Assert.Equal(before.LayoutCount + 1, ready.LayoutCount); Assert.Equal(before.CompositeCount + 1, ready.CompositeCount);
            Group(panel, "宽度").GetVisualDescendants().OfType<RadioButton>().First().IsChecked = true; await Settled(); Assert.Equal(ready, renderer.Metrics);
            var exported = await renderer.FlushAsync(); var canonical = await new WatermarkHelper().GenerationDesignPreviewAsync(editor.Draft, null);
            using var expected = SKBitmap.Decode(canonical.ImageBytes); using var actual = SKBitmap.Decode(exported!.ImageBytes); Assert.Equal(expected.Pixels, actual.Pixels);
            Assert.True(editor.Undo()); await Settled(); Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally { canvas.Editor!.MarkSaved(); window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(280)] [InlineData(300)]
    public void OriginalSegments_RenderSelectedHoverFocusAndDisabledWithoutClipping(int width)
    {
        var groups = new StackPanel { Spacing = 16, Margin = new Thickness(12) };
        var direction = new InspectorOptionGroup<int>("排列方向", 0, [new(0, "横向", "rows"), new(1, "纵向", "columns")], _ => { });
        var alignment = new InspectorOptionGroup<int>("交叉轴对齐", 1, [new(0, "开始"), new(1, "居中"), new(2, "末尾"), new(3, "文字基线")], _ => { });
        var fit = new InspectorOptionGroup<int>("图片填充", 0, [new(0, "覆盖", "crop"), new(1, "包含", "corners-out"), new(2, "拉伸", "resize")], _ => { });
        var disabled = new InspectorOptionGroup<int>("素材用途（锁定）", 1, [new(0, "照片", "image"), new(1, "图形", "shapes")], _ => { }) { IsEnabled = false };
        groups.Children.Add(direction); groups.Children.Add(alignment); groups.Children.Add(fit); groups.Children.Add(disabled);
        var background = new Border { Background = new SolidColorBrush(Color.Parse("#FBFBFC")), Child = groups };
        var window = new Window { Width = width, Height = 360, Content = background }; window.Show(); Pump();
        try
        {
            alignment.GetVisualDescendants().OfType<RadioButton>().Last().Focus(); window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Shift); Pump();
            var hover = fit.GetVisualDescendants().OfType<RadioButton>().ElementAt(1);
            window.MouseMove(hover.TranslatePoint(new Point(hover.Bounds.Width / 2, hover.Bounds.Height / 2), window)!.Value); Pump();
            var all = groups.GetVisualDescendants().OfType<RadioButton>().ToArray();
            Assert.All(all, button => Assert.True(button.Bounds.Width >= 45));
            var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../artifacts/test-results/inspector-options-images")); Directory.CreateDirectory(output);
            using var raster = new RenderTargetBitmap(new PixelSize(width, 360)); raster.Render(background); raster.Save(Path.Combine(output, $"segments-{width}.png"));
            foreach (var group in groups.Children.OfType<StackPanel>())
                Assert.Single(group.GetVisualDescendants().OfType<RadioButton>(), radio => radio.IsChecked == true);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void SegmentPointerAndKeyboard_UseTheOriginalHistoryAndRejectStaleInputsAfterUndo()
    {
        var editor = Editor("line"); using var inspector = new TemplateInspector(); inspector.Display(editor);
        var window = new Window { Width = 300, Height = 850, Content = inspector }; window.Show(); Pump();
        try
        {
            var original = Global.CanvasSerialize(editor.Draft); var group = Group(inspector, "方向"); var radios = group.GetVisualDescendants().OfType<RadioButton>().ToArray();
            group.BringIntoView(); Pump(); var click = radios[1].TranslatePoint(new Point(radios[1].Bounds.Width / 2, radios[1].Bounds.Height / 2), window)!.Value;
            window.MouseDown(click, MouseButton.Left); window.MouseUp(click, MouseButton.Left); Pump();
            Assert.Equal(Watermark.Shared.Enums.Orientation.Vertical, Assert.IsType<WMLine>(editor.Draft.Children[0]).Orientation); Assert.Equal(2, editor.HistoryCount);
            Assert.False(editor.IsTransactionActive); Assert.True(editor.Undo()); Pump(); Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            radios[0].IsChecked = true; radios[1].IsChecked = true; Pump(); Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            var current = Group(inspector, "方向").GetVisualDescendants().OfType<RadioButton>().First(); current.Focus();
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None); Pump();
            Assert.Equal(Watermark.Shared.Enums.Orientation.Vertical, Assert.IsType<WMLine>(editor.Draft.Children[0]).Orientation); Assert.Equal(2, editor.HistoryCount);
            Assert.True(editor.Undo()); Pump(); Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<ComboBox>(), box => AutomationProperties.GetName(box) == "父容器");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void FixedSegments_AreInteractiveButKeepTheCanonicalSelection()
    {
        var editor = Editor("container");
        var group = new InspectorOptionGroup<WMPosition>("定位方式", WMPosition.Absolute,
            [new(WMPosition.Static, "流式布局"), new(WMPosition.Absolute, "自由定位")],
            value => editor.Mutate("定位方式", () => editor.Draft.Children[0].Style.Position = value),
            desktopTypography: true, fixedSelection: true);
        var window = new Window { Width = 300, Height = 140, Content = group };
        window.Show();
        try
        {
            group.BringIntoView(); Pump(); window.UpdateLayout();
            var buttons = group.GetVisualDescendants().OfType<RadioButton>().ToArray();
            var flow = buttons[0]; var absolute = buttons[1];
            Assert.True(flow.IsEffectivelyEnabled);
            Assert.True(absolute.IsEffectivelyEnabled);
            var original = Global.CanvasSerialize(editor.Draft);
            var point = flow.TranslatePoint(new Point(flow.Bounds.Width / 2, flow.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left); Pump();
            CheckPosition();

            absolute.Focus(NavigationMethod.Tab);
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None); Pump();
            Assert.True(flow.IsFocused);
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None); Pump();
            CheckPosition();

            void CheckPosition()
            {
                Assert.Same(flow, group.GetVisualDescendants().OfType<RadioButton>().First());
                Assert.False(flow.IsChecked);
                Assert.True(absolute.IsChecked);
                Assert.Equal(WMPosition.Absolute, editor.Draft.Children[0].Style.Position);
                Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
                Assert.Equal(1, editor.HistoryCount);
                Assert.False(editor.IsDirty);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DesktopLineDirection_PreservesKeyboardFocusWhenThePropertyRowsChange()
    {
        var editor = Editor("line");
        using var inspector = new TemplateInspector();
        inspector.Display(editor);
        var window = new Window { Width = 300, Height = 850, Content = inspector };
        window.Show();
        try
        {
            var original = Global.CanvasSerialize(editor.Draft);
            var group = Group(inspector, "方向");
            group.BringIntoView(); Pump(); window.UpdateLayout();
            var current = Group(inspector, "方向").GetVisualDescendants().OfType<RadioButton>().ToArray();
            Assert.True(current[0].Focus(NavigationMethod.Tab));

            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None); Pump(); window.UpdateLayout();
            current = Group(inspector, "方向").GetVisualDescendants().OfType<RadioButton>().ToArray();
            Assert.True(current[1].IsChecked);
            Assert.True(current[1].IsFocused);
            Assert.Equal(Watermark.Shared.Enums.Orientation.Vertical, Assert.IsType<WMLine>(WMControlTree.Find(editor.Draft, "NODE")).Orientation);
            Assert.Equal(2, editor.HistoryCount);
            Assert.True(editor.Undo()); Pump(); window.UpdateLayout();
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            current = Group(inspector, "方向").GetVisualDescendants().OfType<RadioButton>().ToArray();
            Assert.True(current[0].IsChecked);
            Assert.True(current[1].IsFocused);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(265)] [InlineData(300)]
    public void DesktopSegmentFocus_UsesAnOutsideOutlineAndDoesNotMoveTheContent(int width)
    {
        var group = new InspectorOptionGroup<int>("排列方向", 0,
            [new(0, "横向", "rows"), new(1, "纵向", "columns")], _ => { }, desktopTypography: true);
        var window = new Window { Width = width, Height = 140, Content = new Border { Padding = new(12), Child = group } };
        window.Show();
        try
        {
            Pump(); window.UpdateLayout();
            var buttons = group.GetVisualDescendants().OfType<RadioButton>().ToArray();
            foreach (var button in buttons)
            {
                var content = Assert.IsType<StackPanel>(button.Content);
                var before = new Rect(content.TranslatePoint(default, button)!.Value, content.Bounds.Size);
                Assert.True(button.Focus(NavigationMethod.Tab)); Pump(); window.UpdateLayout();
                var outline = Assert.Single(button.GetVisualDescendants().OfType<Border>(), part => part.Name == "PART_KeyboardOutline");
                Assert.True(outline.IsVisible);
                Assert.Equal(new Thickness(2), outline.BorderThickness);
                Assert.Equal(Color.Parse("#4C82C6"), Assert.IsAssignableFrom<ISolidColorBrush>(outline.BorderBrush).Color);
                Assert.Equal(new Rect(-4, -4, button.Bounds.Width + 8, button.Bounds.Height + 8),
                    new Rect(outline.TranslatePoint(default, button)!.Value, outline.Bounds.Size));
                Assert.Equal(before, new Rect(content.TranslatePoint(default, button)!.Value, content.Bounds.Size));
                Assert.Equal(new Size(16, 16), content.Children.OfType<PhosphorIcon>().Single().Bounds.Size);
                var label = content.Children.OfType<TextBlock>().Single();
                Assert.Equal(16.5, label.Bounds.Height);
                Assert.Equal(6.75, label.TranslatePoint(default, button)!.Value.Y);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Pump();
                using var frame = window.CaptureRenderedFrame()!;
                using var bytes = new MemoryStream(); frame.Save(bytes);
                using var bitmap = SKBitmap.Decode(bytes.ToArray());
                CheckOutlinePixel(1);
                CheckOutlinePixel(outline.Bounds.Height - 1);

                void CheckOutlinePixel(double y)
                {
                    var point = outline.TranslatePoint(new Point(outline.Bounds.Width / 2, y), window)!.Value;
                    Assert.Equal(new SKColor(76, 130, 198), bitmap.GetPixel((int)point.X, (int)point.Y));
                }
            }
            Assert.False(buttons[0].GetVisualDescendants().OfType<Border>().Single(part => part.Name == "PART_KeyboardOutline").IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public void Segments_KeepTheOriginalSelectionColorsAndDisabledStateAtNarrowWidths(bool mobile)
    {
        var editor = Editor("container", upgradeLayoutToV3: !mobile); editor.Draft.Children[0].IsLocked = true;
        using var inspector = new TemplateInspector { MobileStyle = mobile }; inspector.Display(editor);
        using var panel = new TemplateLayoutPanel(); panel.Display(editor);
        Control content = mobile ? inspector : panel;
        var window = new Window { Width = mobile ? 280 : 300, Height = 850, Content = new ScrollViewer { Content = content } }; window.Show(); Pump();
        try
        {
            var group = Group(content, mobile ? "交叉轴对齐" : "宽度"); var radios = group.GetVisualDescendants().OfType<RadioButton>().ToArray();
            var background = Assert.Single(group.GetVisualDescendants().OfType<Border>(), border => border.Child is Grid);
            Assert.Equal("#ffefeff0", background.Background!.ToString()); Assert.Equal(new CornerRadius(13), background.CornerRadius);
            Assert.Equal(new Thickness(3), background.Padding); Assert.All(radios, radio => Assert.False(radio.IsEffectivelyEnabled));
            Assert.All(radios, radio => Assert.True(radio.Bounds.Width > 45));
            var before = Global.CanvasSerialize(editor.Draft); radios[^1].IsChecked = true; Pump(); Assert.Equal(before, Global.CanvasSerialize(editor.Draft));
        }
        finally { window.Close(); }
    }

    private static Control Group(Control inspector, string name) => Assert.Single(inspector.GetVisualDescendants().OfType<Control>(),
        control => AutomationProperties.GetName(control) == name && control.GetVisualDescendants().OfType<RadioButton>().Any());
    private static WMTemplateEditorState Editor(string kind, bool upgradeLayoutToV3 = false)
    {
        var doc = new WMCanvas { LayoutSchemaVersion = 2, Name = "分段选项验收", CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 600, ReferenceHeight = 400 }, ImageProperties = new() { Show = false } };
        IWMControl node = kind == "line" ? new WMLine { ID = "NODE" } : new WMContainer { ID = "NODE", BackgroundColor = "#E53D45FF" };
        node.Style = new() { Position = kind == "flow" ? WMPosition.Static : WMPosition.Absolute, Width = WMStyleLength.Percent(40), Height = WMStyleLength.Percent(30) };
        if (kind is not "canvas" and not "primary") doc.Children.Add(node);
        if (kind == "primary") WMPosterAssetSlots.EnsurePrimary(doc);
        if (kind == "flow") { doc.Children.Clear(); var parent = new WMContainer { ID = "PARENT", Style = new() { Position = WMPosition.Absolute } }; parent.Controls.Add(node); doc.Children.Add(parent); }
        if (kind == "asset") WMPosterAssetSlots.SetReplaceable(doc, node, true);
        var editor = WMTemplateEditorState.Create(doc, trackDefaultPrimary: false, upgradeLayoutToV3);
        if (kind is not "canvas" and not "primary") editor.Select("NODE");
        return editor;
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
}
