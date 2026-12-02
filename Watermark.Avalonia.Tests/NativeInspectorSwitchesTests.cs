using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using System.Reflection;
using Watermark.Editor;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class NativeInspectorSwitchesTests
{
    [AvaloniaFact]
    public async Task MainWindowSwitch_UsesCanonicalPixelsOneRenderAndExactUndo()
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
            await Settled(); canvas.Editor!.Select("NODE"); NativeDesignerTestAccess.OpenFullProperties(window); Pump(); var beforeJson = Global.CanvasSerialize(canvas.Editor.Draft);
            var engine = window.Designer.DesignEngine;
            var before = engine.GetMetrics();
            var toggle = Toggle(window, "自动换行"); toggle.BringIntoView(); Pump(); var p = toggle.TranslatePoint(Center(toggle), window)!.Value;
            window.MouseDown(p, MouseButton.Left); window.MouseUp(p, MouseButton.Left); await Settled(); Assert.True(Assert.IsType<WMText>(canvas.Editor.Draft.Children[0]).TextWrap);
            var ready = engine.GetMetrics();
            Assert.Equal(before.BaseBuildCount, ready.BaseBuildCount);
            Assert.Equal(before.LayoutPassCount + 1, ready.LayoutPassCount);
            Assert.Equal(before.NodeRasterCount + 1, ready.NodeRasterCount);
            var destination = Path.Combine(Path.GetTempPath(), $"wm-inspector-{Guid.NewGuid():N}.jpg");
            try
            {
                await DesktopDesignerPreviewExportTests.ExportToAsync(window.Designer, destination);
                var canonical = await new WMTemplateRenderer(new WatermarkHelper()).RenderAsync(
                    new WMTemplateRenderRequest(canvas.Editor.Draft, Format: SKEncodedImageFormat.Jpeg, Quality: Global.Quality));
                Assert.Equal(canonical, await File.ReadAllBytesAsync(destination));
            }
            finally { File.Delete(destination); }
            await Settled();
            Assert.Equal(ready, engine.GetMetrics());
            Assert.True(canvas.Editor.Undo());
            await Settled();
            Assert.Equal(beforeJson, Global.CanvasSerialize(canvas.Editor.Draft));
        }
        finally { window.Close(); Pump(); }
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public void LogoSwitchGrid_PreservesOriginalOrderAndFullLabels(bool mobile)
    {
        var editor = Editor("logo"); using var inspector = new TemplateInspector { MobileStyle = mobile }; inspector.Display(editor);
        var window = new Window { Width = 300, Height = 1000, Content = inspector }; window.Show(); Pump();
        try
        {
            var grid = SwitchGrid(inspector, "图片操作"); CheckCards(grid, mobile);
            Assert.Equal(new[] { "允许作为可替换图片槽", "白色转透明", "自动识别品牌 Logo" }, grid.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text));
            Assert.All(grid.Children, card => Assert.True(card.Bounds.Height >= 42)); var before = Global.CanvasSerialize(editor.Draft);
            Toggle(grid, "可替换图片槽").IsChecked = true; Pump(); Assert.NotNull(WMPosterAssetSlots.Find(editor.Draft, editor.Draft.Children[0])); Assert.Equal(2, editor.HistoryCount);
            Assert.True(editor.Undo()); Pump(); Assert.Equal(before, Global.CanvasSerialize(editor.Draft));
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public void SwitchThumbDrag_UsesNativeToggleGestureOnce(bool initiallyChecked)
    {
        var field = new InspectorSwitchField("开关", initiallyChecked); var window = new Window { Width = 200, Height = 100, Content = field }; window.Show(); Pump();
        try
        {
            Assert.Equal(initiallyChecked ? Color.Parse("#1976D2") : Colors.White, Assert.IsAssignableFrom<ISolidColorBrush>(Thumb(field.Toggle).Background).Color);
            var count = 0; field.Toggle.IsCheckedChanged += (_, _) => count++; var p = Thumb(field.Toggle).TranslatePoint(Center(Thumb(field.Toggle)), window)!.Value;
            window.MouseDown(p, MouseButton.Left); window.MouseMove(p + new Vector(initiallyChecked ? -20 : 20, 0), RawInputModifiers.LeftMouseButton); window.MouseUp(p + new Vector(initiallyChecked ? -20 : 20, 0), MouseButton.Left); Pump();
            Assert.Equal(!initiallyChecked, field.Toggle.IsChecked); Assert.Equal(1, count); Assert.Equal(initiallyChecked ? Colors.White : Color.Parse("#1976D2"), Assert.IsAssignableFrom<ISolidColorBrush>(Thumb(field.Toggle).Background).Color);
            Assert.Equal(initiallyChecked ? 12 : 32, Thumb(field.Toggle).TranslatePoint(Center(Thumb(field.Toggle)), Track(field.Toggle))!.Value.X, 3);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void MobileSwitches_IgnoreRepeatedSyncDisposedAndUnpresentedEditorsWithoutHaptics()
    {
        var first = Editor("canvas"); var owner = first; var haptic = new Haptic(); using var controls = new MobileCanvasControls(() => owner, () => true, haptic); controls.Present();
        var view = controls.Views[WMMobileEditorTool.TemplateCanvasFrame]; var window = new Window { Width = 320, Height = 900, Content = view }; window.Show(); Pump();
        try
        {
            var toggle = Toggle(view, "启用外框"); toggle.IsChecked = true; Assert.Equal(1, haptic.Calls); Assert.Equal(2, first.HistoryCount);
            toggle.IsChecked = true; controls.Present(); Assert.Equal(1, haptic.Calls); var next = Editor("canvas"); owner = next; var before = Global.CanvasSerialize(next.Draft);
            toggle.IsChecked = false; toggle.IsChecked = true; Assert.Equal(before, Global.CanvasSerialize(next.Draft)); Assert.Equal(1, haptic.Calls);
            controls.Present(); controls.Dispose(); toggle.IsChecked = true; Assert.Equal(before, Global.CanvasSerialize(next.Draft)); Assert.Equal(1, haptic.Calls);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("canvas", "外框操作", false)] [InlineData("canvas", "外框操作", true)]
    [InlineData("canvas", "图片操作", false)] [InlineData("canvas", "图片操作", true)]
    [InlineData("container", "容器图片操作", false)] [InlineData("container", "容器图片操作", true)]
    public void EffectSwitches_KeepOriginalTwoColumnCardsBeforeParameters(string kind, string name, bool mobile)
    {
        var editor = Editor(kind); using var inspector = new TemplateInspector { MobileStyle = mobile }; inspector.Display(editor);
        var window = new Window { Width = mobile ? 280 : 300, Height = 1000, Content = inspector }; window.Show(); Pump();
        try
        {
            var grid = SwitchGrid(inspector, name); var labels = name switch { "外框操作" => mobile ? new[] { "启用外框", "背景透明", "圆角", "阴影", "背景模糊" }
                : new[] { "背景透明", "圆角", "阴影", "背景模糊" }, "图片操作" => new[] { "显示图片", "圆角", "阴影", "高斯模糊" }, _ => new[] { "显示图片", "裁切图片", "圆角", "阴影", "背景模糊" } };
            Assert.Equal(labels, grid.Children.SelectMany(card => card.GetVisualDescendants().OfType<TextBlock>()).Select(text => text.Text));
            CheckCards(grid, mobile); Assert.All(grid.Children, child => Assert.Equal(42, child.Bounds.Height));
            if (name == "外框操作") Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<TextBox>(), input => AutomationProperties.GetName(input) == "外层画幅比例");
            var parameters = ((Control)grid.Parent!).GetVisualDescendants().OfType<InspectorNumericField>().Where(field => field.IsEffectivelyVisible).ToArray();
            Assert.All(parameters, field => Assert.True(field.TranslatePoint(default, inspector)!.Value.Y >= grid.TranslatePoint(default, inspector)!.Value.Y + grid.Bounds.Height));
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public void Switches_KeepInsetGeometryKeyboardHistoryAndStaleProtection(bool mobile)
    {
        var editor = Editor("text"); using var inspector = new TemplateInspector { MobileStyle = mobile }; inspector.Display(editor);
        var window = new Window { Width = 300, Height = 1000, Content = inspector }; window.Show(); Pump();
        try
        {
            var toggle = Toggle(inspector, "自动换行"); var row = Assert.IsAssignableFrom<Border>(toggle.GetVisualAncestors().First(control => control.Classes.Contains("inspector-switch")));
            Assert.Equal(30, row.MinHeight); var caption = Assert.Single(row.GetVisualDescendants().OfType<TextBlock>()); Assert.Equal(11, caption.FontSize); Assert.Equal(FontWeight.Bold, caption.FontWeight);
            Assert.Equal("#ff4a5768", caption.Foreground!.ToString()); Assert.Equal(new Size(44, 22), Track(toggle).Bounds.Size); Assert.Equal(new Size(18, 18), Thumb(toggle).Bounds.Size);
            Assert.InRange(Math.Abs(Track(toggle).Bounds.Height / 2 - Thumb(toggle).TranslatePoint(Center(Thumb(toggle)), Track(toggle))!.Value.Y), 0, .5);
            var before = Global.CanvasSerialize(editor.Draft); toggle.BringIntoView(); Pump(); Assert.True(toggle.Focus()); window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None); window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None); Pump();
            Assert.True(Assert.IsType<WMText>(editor.Draft.Children[0]).TextWrap); Assert.Equal(2, editor.HistoryCount); Assert.False(editor.IsTransactionActive);
            Assert.True(editor.Undo()); Pump(); Assert.Equal(before, Global.CanvasSerialize(editor.Draft)); toggle.IsChecked = false; toggle.IsChecked = true; Pump(); Assert.Equal(before, Global.CanvasSerialize(editor.Draft));
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public void LockedSwitches_CannotMutateTemplate(bool mobile)
    {
        var editor = Editor("container"); editor.Draft.Children[0].IsLocked = true; using var inspector = new TemplateInspector { MobileStyle = mobile }; inspector.Display(editor);
        var window = new Window { Width = 300, Height = 1000, Content = inspector }; window.Show(); Pump();
        try
        {
            var before = Global.CanvasSerialize(editor.Draft); var grid = SwitchGrid(inspector, "容器图片操作");
            foreach (var toggle in grid.GetVisualDescendants().OfType<ToggleSwitch>()) { Assert.False(toggle.IsEffectivelyEnabled); toggle.IsChecked = !toggle.IsChecked; }
            Pump(); Assert.Equal(before, Global.CanvasSerialize(editor.Draft)); Assert.Equal(1, editor.HistoryCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(320, true)] [InlineData(393, true)] [InlineData(320, false)] [InlineData(393, false)]
    public void MobileCanvasSwitchGrids_ReuseOriginalCardsAndCanonicalUndo(int width, bool frame)
    {
        var editor = Editor("canvas"); using var controls = new MobileCanvasControls(() => editor, () => true); controls.Present();
        var view = controls.Views[frame ? WMMobileEditorTool.TemplateCanvasFrame : WMMobileEditorTool.TemplateCanvasImage];
        var window = new Window { Width = width, Height = 900, Content = new Border { Padding = new Thickness(12), Child = view } }; window.Show(); Pump();
        try
        {
            var grid = SwitchGrid(view, frame ? "外框操作" : "图片操作"); CheckCards(grid, true); Assert.Equal(frame ? 5 : 4, grid.Children.Count);
            var before = Global.CanvasSerialize(editor.Draft); var toggle = grid.GetVisualDescendants().OfType<ToggleSwitch>().First();
            var p = toggle.TranslatePoint(new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2), window)!.Value; window.MouseDown(p, MouseButton.Left); window.MouseUp(p, MouseButton.Left); Pump();
            Assert.Equal(2, editor.HistoryCount); Assert.True(editor.Undo()); controls.Present(); Pump(); Assert.Equal(before, Global.CanvasSerialize(editor.Draft));
        }
        finally { window.Close(); }
    }

    private static void CheckCards(Grid grid, bool mobile)
    {
        Assert.Equal(mobile ? 6 : 7, grid.ColumnSpacing); Assert.Equal(mobile ? 6 : 7, grid.RowSpacing); Assert.Equal(2, grid.ColumnDefinitions.Count);
        var cards = grid.Children.Cast<Border>().ToArray(); Assert.All(cards, card => { Assert.Equal(cards[0].Bounds.Width, card.Bounds.Width, 4); Assert.Equal(new CornerRadius(9), card.CornerRadius); Assert.Equal("#fff1f3f6", card.Background!.ToString()); Assert.Equal(new Thickness(1), card.BorderThickness); Assert.Equal(mobile ? new Thickness(10, 6, 8, 6) : new Thickness(9, 5, 7, 5), card.Padding);
            var toggle = Assert.Single(card.GetVisualDescendants().OfType<ToggleSwitch>()); var caption = Assert.Single(card.GetVisualDescendants().OfType<TextBlock>()); Assert.Equal(10, caption.FontSize); Assert.Equal(FontWeight.Bold, caption.FontWeight); Assert.True(toggle.Bounds.Width >= 44); Assert.True(caption.Bounds.Width > 20);
            Assert.InRange(Math.Abs(caption.TranslatePoint(Center(caption), card)!.Value.Y - toggle.TranslatePoint(Center(toggle), card)!.Value.Y), 0, .5); });
    }
    private static Point Center(Control control) => new(control.Bounds.Width / 2, control.Bounds.Height / 2);
    private static Grid SwitchGrid(Control root, string name) => Assert.Single(root.GetVisualDescendants().OfType<Grid>(), grid => AutomationProperties.GetName(grid) == name);
    private static ToggleSwitch Toggle(Control root, string name) => Assert.Single(root.GetVisualDescendants().OfType<ToggleSwitch>(), toggle => AutomationProperties.GetName(toggle) == name);
    private static Border Track(ToggleSwitch toggle) => Assert.Single(toggle.GetVisualDescendants().OfType<Border>(), b => b.Name == "SwitchTrack");
    private static Border Thumb(ToggleSwitch toggle) => Assert.Single(toggle.GetVisualDescendants().OfType<Border>(), b => b.Name == "SwitchThumb");
    private static WMTemplateEditorState Editor(string kind)
    {
        var canvas = new WMCanvas { LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 600, ReferenceHeight = 400 }, FrameProperties = new() { Enabled = false, EnableRadius = true, EnableShadow = true, EnableGaussianBlur = true }, ImageProperties = new() { Show = true, EnableRadius = true, EnableShadow = true, EnableGaussianBlur = true } };
        WMPosterAssetSlots.EnsurePrimary(canvas); IWMControl node = kind switch { "text" => new WMText { ID = "NODE", TextWrap = false, FontFamily = "Arial", Exifs = [new() { Prefix = "Watermark" }] }, "logo" => new WMLogo { ID = "NODE" }, _ => new WMContainer { ID = "NODE", ContainerProperties = new() { EnableRadius = true, EnableShadow = true, EnableGaussianBlur = true } } };
        node.Style = new() { Position = WMPosition.Absolute }; if (kind != "canvas") canvas.Children.Add(node); var editor = WMTemplateEditorState.Create(canvas); if (kind != "canvas") editor.Select("NODE"); return editor;
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private sealed class Haptic : IWMHapticFeedback { public int Calls; public void Perform() => Calls++; }
}
