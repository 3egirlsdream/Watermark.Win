using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopExportBrowserGeometryTests
{
    [AvaloniaFact]
    public void DesktopExport_HoverUsesOriginalBordersBackgroundsAndButtonLiftWithoutChangingTheDraft()
    {
        using var view = new DesktopExportControls(); var state = State("default"); var edits = 0; view.DraftChanged += _ => edits++;
        view.Present(state, true, true); var window = new Window { Width = 420, Height = 1000, Content = view }; window.Show(); window.UpdateLayout();
        try
        {
            Button Button(string name) => view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == name);
            void Hover(Button button) => window.MouseMove(button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value);
            var png = Button("PNG 16"); Hover(png);
            Assert.True(png.IsPointerOver); Assert.Equal(Color.Parse("#571769E0"), ((ISolidColorBrush)png.BorderBrush!).Color);
            Assert.Equal(-1, ((TranslateTransform)((Border)png.Parent!).RenderTransform!).Y);
            var jpeg = Button("JPEG"); Hover(jpeg); Assert.Equal(Color.Parse("#9E1769E0"), ((ISolidColorBrush)jpeg.BorderBrush!).Color);
            Assert.Equal(0, ((TranslateTransform)((Border)png.Parent!).RenderTransform!).Y);
            var size = Button("1920"); Hover(size); Assert.Equal(Color.Parse("#9EFFFFFF"), ((ISolidColorBrush)size.Background!).Color);
            Hover(Button("原尺寸")); Assert.Equal(Colors.Transparent, ((ISolidColorBrush)size.Background!).Color);
            var destination = Button("选择位置"); Hover(destination); Assert.Equal(Color.Parse("#471769E0"), ((ISolidColorBrush)destination.BorderBrush!).Color);
            var run = Button("导出选中图片"); Hover(run); Assert.Equal(Color.Parse("#0E57C5"), ((ISolidColorBrush)run.Background!).Color);
            var frame = Assert.IsType<Border>(run.Parent); Assert.Equal(-1, ((TranslateTransform)frame.RenderTransform!).Y); Assert.Equal(11, frame.BoxShadow[0].OffsetY);
            window.MouseMove(new Point(-10, -10)); Assert.Equal(Color.Parse("#1769E0"), ((ISolidColorBrush)run.Background!).Color); Assert.Equal(0, ((TranslateTransform)frame.RenderTransform!).Y);
            Assert.Equal(0, edits); Assert.Equal(WMExportDraft.Default, state.ExportTool.Draft);
            view.Present(state with { HasTransientEdits = true }, true, false); Hover(png); Assert.True(png.IsEnabled);
            Assert.False(Button("TIFF 16").IsEnabled); Assert.False(run.IsEnabled); Hover(run); Assert.Equal(0, ((TranslateTransform)frame.RenderTransform!).Y);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("default-340-1000")]
    [InlineData("default-340-820")]
    [InlineData("default-310-740")]
    [InlineData("custom-340-820")]
    [InlineData("png-340-820")]
    [InlineData("directory-340-820")]
    [InlineData("busy-340-820")]
    [InlineData("results-340-820")]
    [InlineData("pending-340-820")]
    [InlineData("default-420-1000")]
    [InlineData("scrolled-340-820")]
    [InlineData("scrolled-310-600")]
    public async Task DesktopExport_MatchesTheActualOriginalBrowserGeometry(string name)
    {
        using var stream = typeof(DesktopExportBrowserGeometryTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopExportBrowserBaseline.json")!;
        using var baseline = await JsonDocument.ParseAsync(stream);
        var sample = baseline.RootElement.GetProperty("cases").EnumerateArray().Single(item => item.GetProperty("name").GetString() == name);
        using var view = new DesktopExportControls(); view.Present(State(sample.GetProperty("scenario").GetString()!), true, true);
        var window = new Window { Width = sample.GetProperty("width").GetInt32(), Height = sample.GetProperty("height").GetInt32(), Content = view }; window.Show(); window.UpdateLayout();
        await Task.Delay(30); window.UpdateLayout();
        var primaryScroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(control => AutomationProperties.GetAutomationId(control) == "desktop-export-scroll");
        if (sample.GetProperty("scenario").GetString() == "scrolled")
        {
            primaryScroll.Offset = new Vector(0, primaryScroll.Extent.Height - primaryScroll.Viewport.Height);
            window.UpdateLayout(); await Task.Delay(20); window.UpdateLayout();
        }
        try
        {
            var failures = new List<string>(); var actual = new Dictionary<string, Rect[]>();
            void Compare(string selector, IEnumerable<Control> controls)
            {
                var rects = controls.Select(control => new Rect(control.TranslatePoint(default, view)!.Value, control.Bounds.Size)).ToArray(); actual[selector] = rects;
                var expected = sample.GetProperty("rects").GetProperty(selector).EnumerateArray().ToArray();
                if (expected.Length != rects.Length) { failures.Add($"{selector}: expected {expected.Length} elements, actual {rects.Length}"); return; }
                for (var i = 0; i < rects.Length; i++)
                {
                    var e = expected[i]; var a = rects[i];
                    foreach (var (axis, value) in new[] { ("x", a.X), ("y", a.Y), ("width", a.Width), ("height", a.Height) })
                        if (Math.Abs(value - e.GetProperty(axis).GetDouble()) > .6) failures.Add($"{selector}[{i}].{axis}: expected {e.GetProperty(axis)}, actual {value:F3}");
                }
            }
            Control Id(string id) => view.GetVisualDescendants().OfType<Control>().Single(control => AutomationProperties.GetAutomationId(control) == id);
            Button Button(string label) => view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == label);
            Compare(".export-block-heading", [Id("desktop-export-heading")]);
            Compare(".ghost-button", [Button("关闭导出设置")]);
            Compare(".pending-export-note", Id("desktop-export-pending").IsVisible ? [Id("desktop-export-pending")] : []);
            Compare(".wm-export-panel", [Id("desktop-export-panel")]);
            Compare(".wm-export-overview", [Id("desktop-export-overview")]);
            Compare(".wm-export-section", new[] { "文件格式", "图片质量", "输出尺寸", "保存位置" }.Select(title => Id("desktop-export-" + title)).Where(control => control.IsVisible));
            Compare(".wm-export-choice", new[] { "JPEG", "PNG 16", "TIFF 16" }.Select(Button));
            Compare(".wm-export-choice-mark", new[] { "JPG", "PNG", "TIF" }.Select(mark => view.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == mark).Parent!).Cast<Control>());
            Compare(".wm-export-resolution", new[] { "原尺寸", "1920", "3840", "自定义" }.Select(Button));
            Compare(".wm-export-destination", new[] { "默认目录", "选择位置" }.Select(Button));
            Compare(".wm-export-number-input", view.CustomSize.IsEffectivelyVisible ? [Id("desktop-export-custom-number")] : []);
            Compare(".wm-export-selected-directory", Id("desktop-export-directory").IsVisible ? [Id("desktop-export-directory")] : []);
            Compare(".wm-retry", view.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button)?.StartsWith("仅重试失败的", StringComparison.Ordinal) == true));
            Compare(".wm-export-progress", Id("desktop-export-progress").IsVisible ? [Id("desktop-export-progress")] : []);
            Compare(".wm-export-results li", view.GetVisualDescendants().OfType<Control>().Where(control => AutomationProperties.GetAutomationId(control)?.StartsWith("desktop-export-result-", StringComparison.Ordinal) == true));
            Compare(".wm-export-actions", [Id("desktop-export-actions")]);
            Compare(".wm-export-run", [Button(name.StartsWith("busy", StringComparison.Ordinal) ? "取消导出" : "导出选中图片")]);
            var panel = Assert.IsType<Border>(Id("desktop-export-panel")); Assert.Equal(20, panel.CornerRadius.TopLeft); Assert.Equal(new Thickness(1), panel.BorderThickness);
            var scroll = Assert.IsType<ScrollViewer>(Id("desktop-export-scroll"));
            Assert.InRange(Math.Abs(scroll.Offset.Y - sample.GetProperty("scroll").GetProperty("offset").GetDouble()), 0, .6);
            Assert.InRange(Math.Abs(scroll.Viewport.Width - sample.GetProperty("scroll").GetProperty("width").GetDouble()), 0, .6);
            var output = Path.Combine(FindRepository(), "artifacts/test-results/native-export-geometry-" + name + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.WriteAllText(output, JsonSerializer.Serialize(new { name, actual, failures, viewport = scroll.Viewport, extent = scroll.Extent }, new JsonSerializerOptions { WriteIndented = true }));
            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        }
        finally { window.Close(); }
    }

    internal static WMWorkspaceState State(string scenario)
    {
        var results = scenario == "results" ? new[] { new WMExportItemResult("one", WMExportItemStatus.Succeeded, null, "one.jpg", "saved", null), new WMExportItemResult("two", WMExportItemStatus.Failed, null, "two.jpg", null, "磁盘已满") } : [];
        var media = new WMWorkspaceMedia { Id = "fixture", DisplayName = "fixture.jpg", OriginalReference = "fixture.jpg", Artifact = new WMImageArtifact { Id = "fixture", FilePath = "fixture.jpg" } };
        return new WMWorkspaceState
        {
            HasTransientEdits = scenario == "pending",
            ActiveJob = WMWorkspaceJobState.Idle with { Progress = scenario == "busy" ? 40 : 0 },
            Media = scenario == "results" ? [media with { Id = "one" }, media with { Id = "two", IsSelected = false }] : [media],
            ExportTool = new WMExportToolState(WMExportDraft.Default with { Format = scenario == "png" ? WMExportFormat.Png16 : WMExportFormat.Jpeg8, MaximumLongEdge = scenario == "custom" ? -1 : null,
                Destination = scenario == "directory" ? WMExportDestinationKind.SystemPicker : WMExportDestinationKind.PlatformDefault, DestinationDirectory = scenario == "directory" ? "C:/Synthetic/Export" : null }, results, scenario == "busy")
        };
    }
    private static string FindRepository()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Watermark.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException();
    }
}
