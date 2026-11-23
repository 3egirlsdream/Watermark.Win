using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopWorkspaceLayoutTests
{
    // MainViewOSX.razor.css uses these columns at its inclusive 1120px breakpoint.
    [AvaloniaTheory]
    [InlineData(900, 56, 260, 310)]
    [InlineData(1000, 56, 260, 310)]
    [InlineData(1119, 56, 260, 310)]
    [InlineData(1120, 56, 260, 310)]
    [InlineData(1121, 60, 300, 340)]
    [InlineData(1280, 60, 300, 340)]
    [InlineData(1360, 60, 300, 340)]
    [InlineData(1920, 60, 300, 340)]
    public async Task Workspace_PreservesOriginalColumnsAndToolbarAtSupportedWindowWidths(int width, int rail, int library, int inspector)
    {
        await WithWindow(async window =>
        {
            window.Width = width; window.Height = 600; window.Show(); window.UpdateLayout();
            await Task.Delay(20); window.UpdateLayout();
            Assert.Equal(width, window.ClientSize.Width);
            Assert.Equal(600, window.ClientSize.Height);
            AssertColumns(window, rail, library, inspector);
            var toolbar = window.GetVisualDescendants().Single(control => AutomationProperties.GetAutomationId(control) == "desktop-workspace-toolbar");
            foreach (var button in toolbar.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible))
            {
                var left = button.TranslatePoint(default, window)!.Value.X;
                var right = button.TranslatePoint(new Point(button.Bounds.Width, 0), window)!.Value.X;
                Assert.True(left >= 0 && right <= width + .5, $"Toolbar action {AutomationProperties.GetName(button)} extends beyond {width}: {left}–{right}.");
            }
        });
    }

    [AvaloniaFact]
    public async Task Workspace_ReevaluatesTheInclusiveBreakpointWhenResizingInBothDirections()
    {
        await WithWindow(async window =>
        {
            window.Show(); window.UpdateLayout();
            foreach (var width in new[] { 900, 1120, 1121, 1360, 1121, 1120, 900 })
            {
                window.Width = width; window.UpdateLayout();
                await Task.Delay(20); window.UpdateLayout();
                AssertColumns(window, width <= 1120 ? 56 : 60, width <= 1120 ? 260 : 300, width <= 1120 ? 310 : 340);
            }
        });
    }

    [AvaloniaFact]
    public async Task Workspace_PreservesOriginalWindowsHostDefaultAndMinimumSizes()
    {
        await WithWindow(window =>
        {
            Assert.Equal(1280, window.Width); Assert.Equal(850, window.Height);
            Assert.Equal(900, window.MinWidth); Assert.Equal(600, window.MinHeight);
            return Task.CompletedTask;
        });
    }

    private static void AssertColumns(PhotoWorkspaceWindow window, int rail, int library, int inspector)
    {
        var workspace = Assert.IsType<Grid>(window.GetVisualDescendants().Single(control => AutomationProperties.GetAutomationId(control) == "desktop-workspace"));
        var expected = new[] { (double)rail, library, window.ClientSize.Width - rail - library - inspector, inspector };
        Assert.Equal(4, workspace.Children.Count);
        double x = 0;
        for (var column = 0; column < expected.Length; column++)
        {
            var child = Assert.Single(workspace.Children, child => Grid.GetColumn(child) == column);
            Assert.InRange(Math.Abs(child.Bounds.X - x), 0, .01);
            Assert.InRange(Math.Abs(child.Bounds.Width - expected[column]), 0, .01);
            x += expected[column];
        }
        Assert.InRange(Math.Abs(x - workspace.Bounds.Width), 0, .01);
        var previewColumn = Assert.IsType<Grid>(Assert.Single(workspace.Children, child => Grid.GetColumn(child) == 2));
        var stage = Assert.IsType<Grid>(Assert.Single(previewColumn.Children, child => Grid.GetRow(child) == 0));
        Assert.True(stage.ClipToBounds);
    }

    private static async Task WithWindow(Func<PhotoWorkspaceWindow, Task> verify)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-desktop-layout", Guid.NewGuid().ToString("N"));
        var window = new PhotoWorkspaceWindow(workingRoot: root);
        try { await verify(window); }
        finally
        {
            window.Close(); var deadline = DateTime.UtcNow.AddSeconds(15);
            while (window.IsVisible && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.False(window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
