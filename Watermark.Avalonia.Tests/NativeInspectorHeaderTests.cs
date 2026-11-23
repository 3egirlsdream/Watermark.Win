using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Reflection;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeInspectorHeaderTests
{
    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public void HeaderActionHover_UsesOriginalSurfaceAndIconColor(bool mobile)
    {
        var editor = Editor("text"); using var inspector = new TemplateInspector { MobileStyle = mobile }; inspector.Display(editor);
        var window = new Window { Width = 300, Height = 850, Content = inspector }; window.Show(); Pump();
        try
        {
            var heading = Name(inspector).GetVisualAncestors().OfType<StackPanel>().First(); var copy = ByName<Button>(heading, "复制");
            window.MouseMove(copy.TranslatePoint(new Point(copy.Bounds.Width / 2, copy.Bounds.Height / 2), window)!.Value); Pump();
            var surface = copy.GetVisualDescendants().OfType<ContentPresenter>().Single(control => control.Name == "PART_ContentPresenter");
            Assert.Equal("#ffe9edf2", surface.Background!.ToString());
            Assert.Equal("#ff263241", global::Avalonia.Controls.Documents.TextElement.GetForeground(Assert.IsType<PhosphorIcon>(copy.Content)).ToString());
            Assert.Equal(1, editor.HistoryCount); Assert.False(editor.IsDirty);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("canvas")] [InlineData("logo")]
    public void UnchangedExistingNameWhitespace_IsNotNormalizedByFocusEnterOrSave(string kind)
    {
        var document = Editor(kind).Draft; if (kind == "canvas") document.Name = "  原始名称  "; else WMControlTree.Find(document, "NODE")!.Name = "  原始名称  ";
        var editor = WMTemplateEditorState.Create(document); if (kind != "canvas") editor.Select("NODE");
        using var inspector = new TemplateInspector(); inspector.Display(editor); var window = new Window { Width = 300, Height = 850, Content = inspector }; window.Show(); Pump();
        try
        {
            var original = Global.CanvasSerialize(editor.Draft); var input = Name(inspector); input.Focus();
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter }); inspector.CommitPendingInputs();
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft)); Assert.Equal(1, editor.HistoryCount); Assert.False(editor.IsDirty);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public void CloseAction_IsMobileOnlyAndCommitsValidNameBeforeClosing(bool mobile)
    {
        var editor = Editor("text"); var closed = 0;
        using var inspector = new TemplateInspector { MobileStyle = mobile, CloseRequested = () => closed++ }; inspector.Display(editor);
        var window = new Window { Width = 280, Height = 850, Content = inspector }; window.Show(); Pump();
        try
        {
            var close = inspector.GetVisualDescendants().OfType<Button>().SingleOrDefault(button => AutomationProperties.GetName(button) == "关闭属性面板");
            if (!mobile) { Assert.Null(close); return; }
            Assert.NotNull(close); Assert.Equal(new Size(36, 36), close.Bounds.Size); Assert.Equal(new Size(24, 24), Assert.IsType<PhosphorIcon>(close.Content).Bounds.Size);
            Name(inspector).Text = "  完成改名  "; close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Assert.Equal(1, closed); Assert.Equal("完成改名", WMControlTree.Find(editor.Draft, "NODE")!.Name); Assert.Equal(2, editor.HistoryCount);
            window.Content = null; close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.Equal(1, closed);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task AsyncHeaderDeleteFailure_UsesTheExistingHostNoticeAndDoesNotModifyTheDraft()
    {
        var editor = Editor("text"); var errors = new List<string>();
        using var inspector = new TemplateInspector { DeleteRequested = async _ => { await Task.Yield(); throw new IOException("删除失败"); }, ReportError = errors.Add };
        inspector.Display(editor); var window = new Window { Width = 300, Height = 850, Content = inspector }; window.Show(); Pump();
        try
        {
            var before = Global.CanvasSerialize(editor.Draft); var header = Name(inspector).GetVisualAncestors().OfType<StackPanel>().First();
            ByName<Button>(header, "删除").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var limit = DateTime.UtcNow.AddSeconds(5); while (errors.Count == 0 && DateTime.UtcNow < limit) await Task.Delay(10);
            Assert.Equal(new[] { "删除失败" }, errors); Assert.Equal(before, Global.CanvasSerialize(editor.Draft)); Assert.Equal(1, editor.HistoryCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public void NameFocus_UsesOriginalBorderWithoutShiftingTheHeader(bool mobile)
    {
        var editor = Editor("text"); using var inspector = new TemplateInspector { MobileStyle = mobile }; inspector.Display(editor);
        var window = new Window { Width = 300, Height = 850, Content = inspector }; window.Show(); Pump();
        try
        {
            var input = Name(inspector); var bounds = input.Bounds; var history = editor.HistoryCount; Assert.True(input.Focus()); Pump();
            var surface = input.GetVisualDescendants().OfType<Border>().MaxBy(border => border.Bounds.Width * border.Bounds.Height)!;
            var evidence = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../artifacts/test-results/inspector-header-images")); Directory.CreateDirectory(evidence);
            File.WriteAllText(Path.Combine(evidence, $"focus-{mobile}.json"), System.Text.Json.JsonSerializer.Serialize(new { surface.Name, surface.BorderThickness,
                border = surface.BorderBrush?.ToString(), background = surface.Background?.ToString(), bounds = input.Bounds.ToString() }));
            Assert.Equal(Colors.White, Assert.IsAssignableFrom<ISolidColorBrush>(surface.Background).Color); Assert.Equal("#ffb9c4d2", surface.BorderBrush!.ToString());
            Assert.Equal(new Thickness(1), surface.BorderThickness); Assert.Equal(bounds, input.Bounds); Assert.Equal(history, editor.HistoryCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task MainWindowRename_UsesMetadataHistoryAndDoesNotRenderTheImageAgain()
    {
        var window = new MainWindow(Editor("text").Draft); window.Show(); var canvas = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
        async Task Settled()
        {
            var limit = DateTime.UtcNow.AddSeconds(10);
            while ((canvas.CurrentFrame is null || !((Task)typeof(MainWindow).GetField("renderTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!).IsCompleted) && DateTime.UtcNow < limit) await Task.Delay(10);
            Assert.NotNull(canvas.CurrentFrame); Assert.True(((Task)typeof(MainWindow).GetField("renderTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!).IsCompleted); Pump();
        }
        try
        {
            await Settled(); var editor = canvas.Editor!; editor.Select("NODE"); Pump();
            var inspector = window.GetVisualDescendants().OfType<TemplateInspector>().Single(); var renderer = (WMNativeDesignerSession)typeof(MainWindow).GetField("renderer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var before = renderer.Metrics!; var original = Global.CanvasSerialize(editor.Draft); var history = editor.HistoryCount;
            canvas.Focus(); window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); Pump();
            var input = Name(inspector); Assert.True(input.IsKeyboardFocusWithin); input.Text = "  实际窗口改名  "; window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); await Settled();
            Assert.Equal("实际窗口改名", WMControlTree.Find(editor.Draft, "NODE")!.Name); Assert.Equal("模板 / 信息条 / 实际窗口改名", ByName<TextBlock>(inspector, "图层路径").Text);
            Assert.Equal(before, renderer.Metrics); Assert.Equal(history + 1, editor.HistoryCount); Assert.False(editor.IsTransactionActive);
            canvas.Focus(); window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control); await Settled(); Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally { canvas.Editor!.MarkSaved(); window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("canvas", false)] [InlineData("container", false)] [InlineData("text", false)] [InlineData("logo", false)] [InlineData("line", false)]
    [InlineData("canvas", true)] [InlineData("container", true)] [InlineData("text", true)] [InlineData("logo", true)] [InlineData("line", true)]
    public void Header_MatchesOriginalTypeBadgePathAndCenteredInputAndActions(string kind, bool mobile)
    {
        var editor = Editor(kind); using var inspector = new TemplateInspector { MobileStyle = mobile }; inspector.Display(editor);
        var window = new Window { Width = 300, Height = 850, Content = inspector }; window.Show(); Pump();
        try
        {
            var name = Name(inspector); var type = ByName<Border>(inspector, "类型"); var breadcrumb = ByName<TextBlock>(inspector, "图层路径");
            Assert.Equal(kind == "canvas" ? "海报模板" : "底部信息", name.Text); Assert.Equal(kind == "canvas" ? "画布" : kind == "logo" ? "图标" : kind == "text" ? "文字" : kind == "line" ? "分割线" : "容器", Assert.IsType<TextBlock>(type.Child).Text);
            Assert.Equal(new CornerRadius(4), type.CornerRadius); Assert.Equal(new Thickness(5, 3), type.Padding); Assert.Equal("#ffe7ecf2", type.Background!.ToString());
            Assert.Equal(mobile ? 38 : 28, name.Bounds.Height); Assert.Equal(new Thickness(6, 0), name.Padding); Assert.Equal(VerticalAlignment.Center, name.VerticalContentAlignment);
            var presenter = Assert.Single(name.GetVisualDescendants().OfType<TextPresenter>());
            Assert.InRange(Math.Abs(presenter.TranslatePoint(new Point(0, presenter.Bounds.Height / 2), name)!.Value.Y - name.Bounds.Height / 2), 0, .5);
            Assert.Equal(kind == "canvas" ? "模板 / 画布" : "模板 / 信息条 / 底部信息", breadcrumb.Text); Assert.Equal(!mobile, breadcrumb.IsEffectivelyVisible);
            Assert.Equal(breadcrumb.Text, ToolTip.GetTip(breadcrumb));
            var heading = name.GetVisualAncestors().OfType<StackPanel>().First(); Assert.Equal(mobile ? new Thickness(10, 7, 10, 6) : new Thickness(12, 10, 12, 9), heading.Margin);
            var buttons = heading.GetVisualDescendants().OfType<Button>().Where(button => button.Content is PhosphorIcon).ToArray(); Assert.Equal(kind == "canvas" ? 0 : 4, buttons.Length);
            foreach (var button in buttons)
            {
                Assert.Equal(new Size(mobile ? 34 : 28, mobile ? 34 : 26), button.Bounds.Size); var icon = Assert.IsType<PhosphorIcon>(button.Content); Assert.Equal(new Size(15, 15), icon.Bounds.Size);
                var center = icon.TranslatePoint(new Point(7.5, 7.5), button)!.Value;
                Assert.InRange(Math.Abs(center.X - button.Bounds.Width / 2), 0, .5); Assert.InRange(Math.Abs(center.Y - button.Bounds.Height / 2), 0, .5);
            }
            var badgeLeft = type.TranslatePoint(new Point(), inspector)!.Value.X; var nameRight = name.TranslatePoint(new Point(name.Bounds.Width, 0), inspector)!.Value.X;
            Assert.Equal(7, badgeLeft - nameRight, 4); Assert.False(editor.IsDirty); Assert.Equal(1, editor.HistoryCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("canvas")] [InlineData("text")] [InlineData("logo")]
    public void Rename_TrimsIgnoresBlankAndCommitsEnterWithOneUndo(string kind)
    {
        var editor = Editor(kind); using var inspector = new TemplateInspector(); inspector.Display(editor);
        var window = new Window { Width = 300, Height = 850, Content = inspector }; window.Show(); Pump();
        try
        {
            var original = Global.CanvasSerialize(editor.Draft); var input = Name(inspector); input.Focus();
            input.Text = "   新名称   "; input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter }); Pump();
            Assert.Equal("新名称", kind == "canvas" ? editor.Draft.Name : WMControlTree.Find(editor.Draft, "NODE")!.Name); Assert.Equal("新名称", Name(inspector).Text);
            Assert.Equal(kind == "canvas" ? "模板 / 画布" : "模板 / 信息条 / 新名称", ByName<TextBlock>(inspector, "图层路径").Text);
            Assert.Equal(2, editor.HistoryCount); Assert.False(editor.IsTransactionActive);
            Name(inspector).Text = "   "; inspector.CommitPendingInputs(); Assert.Equal(2, editor.HistoryCount);
            Assert.Equal("新名称", kind == "canvas" ? editor.Draft.Name : WMControlTree.Find(editor.Draft, "NODE")!.Name);
            Assert.True(editor.Undo()); Pump(); Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            input.Text = "旧控件"; input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent)); Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void LongNamesAndParentChanges_KeepTheTypeVisibleAndRefreshThePathWithoutChangingHistory()
    {
        var editor = Editor("text"); WMControlTree.Find(editor.Draft, "NODE")!.Name = new string('长', 100);
        using var inspector = new TemplateInspector(); inspector.Display(editor); var window = new Window { Width = 280, Height = 850, Content = inspector }; window.Show(); Pump();
        try
        {
            var badge = ByName<Border>(inspector, "类型"); Assert.True(badge.Bounds.Width > 20); Assert.True(Name(inspector).Bounds.Width > 100);
            var originalHistory = editor.HistoryCount; var path = ByName<TextBlock>(inspector, "图层路径");
            editor.Mutate("父级改名", () => editor.Draft.Children[0].Name = "新父级", WMTemplateChangeKind.Selection); Pump();
            Assert.StartsWith("模板 / 新父级 / ", ByName<TextBlock>(inspector, "图层路径").Text); Assert.Equal(originalHistory + 1, editor.HistoryCount);
            var headingY = Name(inspector).TranslatePoint(new Point(), inspector)!.Value.Y;
            var scroll = inspector.Children.OfType<ScrollViewer>().Single(); scroll.Offset = new Vector(0, 400); Pump();
            Assert.Equal(headingY, Name(inspector).TranslatePoint(new Point(), inspector)!.Value.Y); Assert.Equal(originalHistory + 1, editor.HistoryCount);
            Assert.NotSame(path, ByName<TextBlock>(inspector, "图层路径"));
        }
        finally { window.Close(); }
    }

    private static T ByName<T>(Control root, string name) where T : Control => Assert.Single(root.GetVisualDescendants().OfType<T>(), control => AutomationProperties.GetName(control) == name);
    private static TextBox Name(Control root) => ByName<TextBox>(root, "名称");
    private static WMTemplateEditorState Editor(string kind)
    {
        var doc = new WMCanvas { Name = "海报模板", LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 600, ReferenceHeight = 400 }, ImageProperties = new() { Show = false } };
        if (kind == "canvas") return WMTemplateEditorState.Create(doc);
        IWMControl node = kind switch { "text" => new WMText(), "logo" => new WMLogo(), "line" => new WMLine(), _ => new WMContainer() };
        node.ID = "NODE"; node.Name = "底部信息"; var parent = new WMContainer { ID = "PARENT", Name = "信息条", Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(80), Height = WMStyleLength.Percent(50) } };
        parent.Controls.Add(node); doc.Children.Add(parent); var editor = WMTemplateEditorState.Create(doc); editor.Select("NODE"); return editor;
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
}
