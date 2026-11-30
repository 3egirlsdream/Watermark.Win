using Avalonia;
using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeV3ConstraintCanvasTests
{
    [AvaloniaFact]
    public async Task SnapOffersExplicitBindingAndBindingDoesNotMoveTheLayer()
    {
        var document = CreateCanvas();
        var moving = AddCard(document, "移动卡片", 20, 36);
        var target = AddCard(document, "目标卡片", 65, 8);
        var window = new MainWindow(document) { Width = 1340, Height = 760 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        TemplateAnchorOffer? badge = null;
        canvas.AnchorOfferChanged += offer => badge = offer;
        try
        {
            await SettleAsync(window);
            canvas.SetZoom(1);
            editor.Select(moving.ID);
            var first = Bounds(canvas, moving.ID);
            var targetBounds = Bounds(canvas, target.ID);
            var center = Center(window, canvas, first);
            var endpoint = center + new Vector(targetBounds.X - first.X - first.Width - 2, 0);
            window.MouseDown(center, MouseButton.Left);
            window.MouseMove(endpoint, RawInputModifiers.LeftMouseButton);
            window.MouseUp(endpoint, MouseButton.Left);
            await SettleAsync(window);

            var dragged = WMControlTree.Find(editor.Draft, moving.ID)!;
            var afterDrag = Bounds(canvas, moving.ID);
            Assert.Empty(dragged.Style.Constraints!.Horizontal.TargetIds);
            Assert.Equal(targetBounds.X - first.Width, afterDrag.X, 6);
            Assert.Equal(2, editor.HistoryCount);

            var offered = Assert.IsType<TemplateAnchorOffer>(badge);
            Assert.Equal(target.Name, offered.TargetName);
            offered.Bind();
            await SettleAsync(window);

            var afterBind = Bounds(canvas, moving.ID);
            Assert.Equal([target.ID], dragged.Style.Constraints.Horizontal.TargetIds);
            Assert.Equal(WMHorizontalAnchorMode.LeftOf, dragged.Style.Constraints.Horizontal.Mode);
            Assert.Equal(afterDrag.X, afterBind.X, 6);
            Assert.Equal(afterDrag.Y, afterBind.Y, 6);
            Assert.Equal(3, editor.HistoryCount);
            Assert.Null(badge);
        }
        finally { await CloseAsync(window); }
    }

    [AvaloniaFact]
    public async Task DragPresentsDependentBoundsThroughTheExistingSceneAndCommitsOneHistoryEntry()
    {
        var document = CreateCanvas();
        var moving = AddCard(document, "移动卡片", 20, 36);
        var follower = AddCard(document, "跟随卡片", 0, 36);
        follower.Style.Constraints!.Horizontal = new()
        {
            Mode = WMHorizontalAnchorMode.RightOf,
            Offset = 12,
            TargetIds = [moving.ID]
        };
        var window = new MainWindow(document) { Width = 1340, Height = 760 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await SettleAsync(window);
            canvas.SetZoom(1);
            canvas.SnappingEnabled = false;
            editor.Select(moving.ID);
            var first = Bounds(canvas, follower.ID);
            var center = Center(window, canvas, Bounds(canvas, moving.ID));
            var endpoint = center + new Vector(70, 40);
            var initial = window.Designer.DesignEngine.GetMetrics();
            window.MouseDown(center, MouseButton.Left);
            window.MouseMove(endpoint, RawInputModifiers.LeftMouseButton);
            await SettleAsync(window);

            Assert.True(editor.IsTransactionActive);
            Assert.Equal(first.X + 70, Bounds(canvas, follower.ID).X, 6);
            var during = window.Designer.DesignEngine.GetMetrics();
            Assert.Equal(initial.BaseBuildCount, during.BaseBuildCount);
            Assert.Equal(initial.NodeRasterCount, during.NodeRasterCount);
            Assert.Equal(initial.LayoutPassCount + 1, during.LayoutPassCount);

            window.MouseUp(endpoint, MouseButton.Left);
            await SettleAsync(window);
            var settled = window.Designer.DesignEngine.GetMetrics();
            Assert.Equal(2, editor.HistoryCount);
            Assert.Equal(during.BaseBuildCount, settled.BaseBuildCount);
            Assert.Equal(during.LayoutPassCount, settled.LayoutPassCount);
            Assert.Equal(during.NodeRasterCount, settled.NodeRasterCount);
            Assert.Equal(first.X + 70, Bounds(canvas, follower.ID).X, 6);
        }
        finally { await CloseAsync(window); }
    }

    [AvaloniaFact]
    public async Task ContinuousAnchorInputReusesItsLastRenderedLayoutOnCommit()
    {
        var document = CreateCanvas();
        var moving = AddCard(document, "移动卡片", 20, 36);
        var window = new MainWindow(document) { Width = 1340, Height = 760 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await SettleAsync(window);
            editor.Select(moving.ID);
            var overlay = Assert.Single(window.GetVisualDescendants().OfType<TemplateLayoutOverlay>());
            overlay.Open();
            window.UpdateLayout();
            var offset = Assert.Single(overlay.GetVisualDescendants().OfType<InspectorNumericField>(),
                field => AutomationProperties.GetName(field.Track) == "水平距离");
            var first = Bounds(canvas, moving.ID);
            var initial = window.Designer.DesignEngine.GetMetrics();
            offset.Number.Value = 27;
            offset.Number.Value = 29;
            await SettleAsync(window);
            Assert.True(editor.IsTransactionActive);
            Assert.Equal(.29 * first.ParentWidth, Bounds(canvas, moving.ID).X, 6);
            var during = window.Designer.DesignEngine.GetMetrics();
            Assert.Equal(initial.LayoutPassCount + 2, during.LayoutPassCount);

            offset.CloseEditor();
            await SettleAsync(window);
            var settled = window.Designer.DesignEngine.GetMetrics();
            Assert.Equal(2, editor.HistoryCount);
            Assert.Equal(during.LayoutPassCount, settled.LayoutPassCount);
            Assert.Equal(initial.BaseBuildCount, settled.BaseBuildCount);
            Assert.Equal(initial.NodeRasterCount, settled.NodeRasterCount);
        }
        finally { await CloseAsync(window); }
    }

    private static WMCanvas CreateCanvas()
    {
        var canvas = new WMCanvas
        {
            LayoutSchemaVersion = WMLayoutMigration.V3SchemaVersion,
            ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1000, ReferenceHeight = 600 }
        };
        WMPosterAssetSlots.SetPrimaryEnabled(canvas, false);
        return canvas;
    }

    private static WMContainer AddCard(WMCanvas canvas, string name, double x, double y)
    {
        var card = (WMContainer)WMControlTree.Add(canvas, typeof(WMContainer), null);
        card.Name = name;
        card.BackgroundColor = "#2978AB";
        card.Style.Width = WMStyleLength.Percent(10);
        card.Style.Height = WMStyleLength.Percent(15);
        card.Style.Constraints!.Horizontal.Offset = x;
        card.Style.Constraints.Vertical.Offset = y;
        return card;
    }

    private static WMDesignBounds Bounds(TemplateCanvas canvas, string id) =>
        Assert.Single(canvas.CurrentFrame!.Layers, layer => layer.NodeId == id).Bounds;

    private static Point Center(MainWindow window, TemplateCanvas canvas, WMDesignBounds bounds) =>
        canvas.TranslatePoint(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2)
            .Transform(canvas.ViewTransform), window)!.Value;

    private static Task SettleAsync(MainWindow window) =>
        ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));

    private static async Task CloseAsync(MainWindow window)
    {
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        canvas.CancelGesture();
        canvas.Editor!.MarkSaved();
        Assert.True(await window.RequestCloseAsync());
    }
}
