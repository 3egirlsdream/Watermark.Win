using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using SkiaSharp;
using Avalonia.VisualTree;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopWorkspaceLayoutTests
{
    [AvaloniaTheory]
    [InlineData(900)]
    [InlineData(1000)]
    [InlineData(1119)]
    [InlineData(1120)]
    [InlineData(1121)]
    [InlineData(1280)]
    [InlineData(1360)]
    [InlineData(1920)]
    public async Task Workspace_KeepsMaterialsLeftOfThePreviewAndToolbarInBounds(int width)
    {
        await WithWindow(async window =>
        {
            window.Width = width; window.Height = 600; window.UpdateLayout();
            await Task.Delay(20); window.UpdateLayout();
            Assert.Equal(width, window.ClientSize.Width);
            Assert.Equal(600, window.ClientSize.Height);
            AssertColumns(window);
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
            window.UpdateLayout();
            foreach (var width in new[] { 900, 1120, 1121, 1360, 1121, 1120, 900 })
            {
                window.Width = width; window.UpdateLayout();
                await Task.Delay(20); window.UpdateLayout();
                AssertColumns(window);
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

    private static void AssertColumns(PhotoWorkspaceWindow window)
    {
        Control Find(string id) => window.GetVisualDescendants().OfType<Control>()
            .Single(control => AutomationProperties.GetAutomationId(control) == id);
        var media = Find("desktop-media-strip");
        var mediaSplitter = Find("workspace-media-splitter");
        var workspace = Assert.IsType<Grid>(Find("desktop-workspace"));
        var mediaOrigin = media.TranslatePoint(default, window)!.Value;
        var workspaceOrigin = workspace.TranslatePoint(default, window)!.Value;
        Assert.InRange(mediaOrigin.X, 0, 1);
        Assert.True(media.Bounds.Width > 0);
        Assert.True(mediaSplitter.Bounds.Width > 0);
        Assert.InRange(Math.Abs(workspaceOrigin.X - mediaOrigin.X - media.Bounds.Width - 1), 0, 0.5);
        Assert.InRange(Math.Abs(workspaceOrigin.Y - mediaOrigin.Y), 0, 1);
        Assert.InRange(Math.Abs(workspaceOrigin.X + workspace.Bounds.Width - window.ClientSize.Width), 0, 1);
        var stage = Assert.Single(workspace.Children.OfType<Grid>(), child => Grid.GetColumn(child) == 0 && Grid.GetColumnSpan(child) == 1);
        var inspectorSplitter = Assert.IsType<GridSplitter>(Find("workspace-inspector-splitter"));
        var inspector = Assert.Single(workspace.Children.OfType<Grid>(), child => Grid.GetColumn(child) == 2 && Grid.GetColumnSpan(child) == 1);
        Assert.True(stage.Bounds.Width > 0);
        Assert.False(inspectorSplitter.IsVisible);
        Assert.False(inspector.IsVisible);
        Assert.Equal(0, workspace.ColumnDefinitions[1].ActualWidth);
        Assert.Equal(0, workspace.ColumnDefinitions[2].ActualWidth);
        Assert.InRange(Math.Abs(stage.Bounds.Right - workspace.Bounds.Width), 0, 0.5);
        Assert.True(stage.ClipToBounds);
    }

    private static async Task WithWindow(Func<PhotoWorkspaceWindow, Task> verify)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-desktop-layout", Guid.NewGuid().ToString("N"));
        var window = new PhotoWorkspaceWindow(workingRoot: root);
        try
        {
            window.Show();
            var timeout = DateTime.UtcNow.AddSeconds(15);
            while (NativeDesignerTestAccess.Field(window, "initialized") is false && DateTime.UtcNow < timeout)
                await Task.Delay(10);
            var path = Path.Combine(root, "photo.png");
            using var bitmap = new SKBitmap(16, 12);
            bitmap.Erase(SKColors.White);
            using var bytes = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(path, bytes.ToArray());
            await window.EditGalleryPhotosAsync([path]);
            while (NativeDesignerTestAccess.Field(window, "mediaPaneAnimating") is true && DateTime.UtcNow < timeout)
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                await Task.Delay(10);
            }
            await verify(window);
        }
        finally
        {
            window.Close(); var deadline = DateTime.UtcNow.AddSeconds(15);
            while (window.IsVisible && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.False(window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
