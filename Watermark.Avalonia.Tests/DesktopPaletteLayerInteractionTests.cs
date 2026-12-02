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
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPaletteLayerInteractionTests
{
    [AvaloniaFact]
    public async Task HoverPopover_ClipsLayerTreeToRoundedBottomCorners()
    {
        var document = CreateDocument();
        var editor = WMTemplateEditorState.Create(document);
        await using var renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        using var rendered = await renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial());
        using var layers = new DesignerLayerTree(showAddMenu: false) { GetFrame = () => rendered?.Frame };
        layers.Present(editor);
        var palette = new TemplateComponentPalette(layers);
        var stage = new Grid { Background = new SolidColorBrush(Color.Parse("#112233")), Children = { palette } };
        var window = new Window { Content = stage, Width = 360, Height = 420 };
        try
        {
            window.Show();
            Drain(window);

            var toggle = ById<Button>(palette, "template-components-toggle");
            window.MouseMove(Center(toggle, window));
            Drain(window);
            Assert.True(palette.IsExpanded);

            var panel = ById<Border>(palette, "template-components-panel");
            var inner = Assert.IsType<Border>(panel.Child);
            Assert.Equal(new CornerRadius(10), panel.CornerRadius);
            Assert.Equal(new CornerRadius(9), inner.CornerRadius);
            Assert.True(inner.ClipToBounds);

            using var frame = window.CaptureRenderedFrame()!;
            using var stream = new MemoryStream();
            frame.Save(stream);
            using var bitmap = SKBitmap.Decode(stream.ToArray());

            var origin = panel.TranslatePoint(default, window)!.Value;
            var left = (int)Math.Round(origin.X);
            var top = (int)Math.Round(origin.Y);
            var right = (int)Math.Round(origin.X + panel.Bounds.Width) - 1;
            var bottom = (int)Math.Round(origin.Y + panel.Bounds.Height) - 1;

            // Every outer corner pixel of the rounded panel must NOT be filled with DesignerLayerTree's #F8F9FB background.
            var layerTreeBg = new SKColor(0xF8, 0xF9, 0xFB, 0xFF);
            var topLeft = bitmap.GetPixel(left + 1, top + 1);
            var topRight = bitmap.GetPixel(right - 1, top + 1);
            var bottomLeft = bitmap.GetPixel(left + 1, bottom - 1);
            var bottomRight = bitmap.GetPixel(right - 1, bottom - 1);

            Assert.NotEqual(layerTreeBg, bottomLeft);
            Assert.NotEqual(layerTreeBg, bottomRight);
            // Bottom corners should match the dark stage tone (with subtle drop shadow) just like the top corners.
            Assert.True(bottomLeft.Red < 80 && bottomLeft.Green < 95 && bottomLeft.Blue < 110,
                $"Bottom-left corner pixel was {bottomLeft}, expected rounded dark stage corner (top-left was {topLeft}).");
            Assert.True(bottomRight.Red < 80 && bottomRight.Green < 95 && bottomRight.Blue < 110,
                $"Bottom-right corner pixel was {bottomRight}, expected rounded dark stage corner (top-right was {topRight}).");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task HoverPopover_RowDragReordersChangesHierarchyAndStaysOpenDuringDrag()
    {
        var document = CreateDocument();
        var container = Assert.IsType<WMContainer>(WMControlTree.Add(document, typeof(WMContainer), null));
        container.Name = "新容器";
        var childText = Assert.IsType<WMText>(WMControlTree.Add(document, typeof(WMText), container.ID));
        childText.Name = "新文字";
        var rootLine = Assert.IsType<WMLine>(WMControlTree.Add(document, typeof(WMLine), null));
        rootLine.Name = "根分割线";

        var editor = WMTemplateEditorState.Create(document);
        await using var renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        using var rendered = await renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial());
        using var layers = new DesignerLayerTree(showAddMenu: false) { GetFrame = () => rendered?.Frame };
        layers.Present(editor);
        var palette = new TemplateComponentPalette(layers);
        var stage = new Grid { Background = Brushes.White, Children = { palette } };
        var window = new Window { Content = stage, Width = 420, Height = 460 };
        try
        {
            window.Show();
            Drain(window);

            // Open via hover (not pinned)
            var toggle = ById<Button>(palette, "template-components-toggle");
            window.MouseMove(Center(toggle, window));
            Drain(window);
            Assert.True(palette.IsExpanded);

            // 1) Drag rootLine by its row body (not just the grip) into container (root -> child)
            var rootLineRow = ById<Border>(layers, $"layer-row-{rootLine.ID}");
            var containerRow = ById<Border>(layers, $"layer-row-{container.ID}");
            var startOnBody = RowBodyPoint(rootLineRow, window);
            var containerMiddle = containerRow.TranslatePoint(new Point(containerRow.Bounds.Width * 0.5, containerRow.Bounds.Height * 0.5), window)!.Value;

            window.MouseDown(startOnBody, MouseButton.Left);
            window.MouseMove(containerMiddle);
            Drain(window);
            Assert.True(layers.IsDragging);

            // Moving pointer outside palette during drag must NOT dismiss the hover popover
            window.MouseMove(new Point(390, 200));
            await Task.Delay(240);
            Drain(window);
            Assert.True(palette.IsExpanded);
            Assert.True(layers.IsDragging);

            window.MouseMove(containerMiddle);
            Drain(window);
            window.MouseUp(containerMiddle, MouseButton.Left);
            Drain(window);

            var updatedContainer = Assert.IsType<WMContainer>(WMControlTree.Find(editor.Draft, container.ID));
            Assert.Equal(new[] { childText.ID, rootLine.ID }, updatedContainer.Controls.Select(c => c.ID));

            // 2) Reorder siblings inside container: drag rootLine above childText
            var childTextRow = ById<Border>(layers, $"layer-row-{childText.ID}");
            rootLineRow = ById<Border>(layers, $"layer-row-{rootLine.ID}");
            var aboveChildText = childTextRow.TranslatePoint(new Point(childTextRow.Bounds.Width * 0.5, 4), window)!.Value;

            window.MouseDown(RowBodyPoint(rootLineRow, window), MouseButton.Left);
            window.MouseMove(aboveChildText);
            Drain(window);
            window.MouseUp(aboveChildText, MouseButton.Left);
            Drain(window);

            updatedContainer = Assert.IsType<WMContainer>(WMControlTree.Find(editor.Draft, container.ID));
            Assert.Equal(new[] { rootLine.ID, childText.ID }, updatedContainer.Controls.Select(c => c.ID));

            // 3) Drag childText OUT of container into empty space below the list (child -> root tail)
            childTextRow = ById<Border>(layers, $"layer-row-{childText.ID}");
            var panel = ById<Border>(palette, "template-components-panel");
            var emptyBottom = panel.TranslatePoint(new Point(panel.Bounds.Width * 0.5, panel.Bounds.Height - 24), window)!.Value;

            window.MouseDown(RowBodyPoint(childTextRow, window), MouseButton.Left);
            window.MouseMove(emptyBottom);
            Drain(window);
            window.MouseUp(emptyBottom, MouseButton.Left);
            Drain(window);

            Assert.Equal(new[] { container.ID, childText.ID }, editor.Draft.Children.Select(c => c.ID));
            Assert.Null(WMControlTree.FindParent(editor.Draft, childText.ID));

            // 4) Reorder root items: drag childText above container
            childTextRow = ById<Border>(layers, $"layer-row-{childText.ID}");
            containerRow = ById<Border>(layers, $"layer-row-{container.ID}");
            var aboveContainer = containerRow.TranslatePoint(new Point(containerRow.Bounds.Width * 0.5, 4), window)!.Value;

            window.MouseDown(RowBodyPoint(childTextRow, window), MouseButton.Left);
            window.MouseMove(aboveContainer);
            Drain(window);
            window.MouseUp(aboveContainer, MouseButton.Left);
            Drain(window);

            Assert.Equal(new[] { childText.ID, container.ID }, editor.Draft.Children.Select(c => c.ID));

            // Undo restores previous order cleanly
            Assert.True(editor.Undo());
            Assert.Equal(new[] { container.ID, childText.ID }, editor.Draft.Children.Select(c => c.ID));
        }
        finally { window.Close(); }
    }

    private static WMCanvas CreateDocument() => new()
    {
        LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion,
        ImageProperties = new() { Show = false },
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 600, ReferenceHeight = 400 }
    };

    private static T ById<T>(Control root, string id) where T : Control =>
        Assert.Single(root.GetVisualDescendants().OfType<T>(), c => AutomationProperties.GetAutomationId(c) == id);

    private static Point Center(Control control, Control relativeTo) =>
        control.TranslatePoint(new Point(control.Bounds.Width * 0.5, control.Bounds.Height * 0.5), relativeTo)!.Value;

    private static Point RowBodyPoint(Border row, Control relativeTo) =>
        row.TranslatePoint(new Point(row.Bounds.Width * 0.45, row.Bounds.Height * 0.5), relativeTo)!.Value;

    private static void Drain(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }
}
