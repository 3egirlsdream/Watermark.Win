using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class TemplateCanvasComponentDropTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void PannedAndZoomedCanvas_DropsAtContentCoordinatesInOneUndoableChange(bool photoFrame)
    {
        var editor = WMTemplateEditorState.Create(photoFrame ? WMCollageTemplate.Create() : new WMCanvas { LayoutSchemaVersion = 2 });
        using var bitmap = new RenderTargetBitmap(new PixelSize(480, 360));
        using var canvas = new TemplateCanvas
        {
            Editor = editor, DesktopDesignerViewport = true,
            ComponentDropRequested = (type, point) => TemplateLayerCommands.AddAsync(editor, type, null, () => true, point)
        };
        var content = new WMDesignViewport(40, 36, 400, 280);
        canvas.PresentPreview(bitmap, new WMTemplateLayoutSnapshot(480, 360, content, []), 1);
        var window = new Window { Width = 620, Height = 510, Content = canvas };
        window.Show();
        try
        {
            canvas.SetZoom(.75);
            window.MouseWheel(new Point(310, 255), new Vector(.22, -.15));
            var paperPosition = new Point(content.X + content.Width * .31, content.Y + content.Height * .64);
            var target = canvas.TranslatePoint(paperPosition.Transform(canvas.ViewTransform), window)!.Value;
            using var drag = TemplateComponentDrag.Create(photoFrame ? typeof(WMCollageTemplate) : typeof(WMLine));
            var observed = DragDropEffects.None;
            canvas.AddHandler(DragDrop.DropEvent, (_, e) => observed = e.DragEffects, handledEventsToo: true);

            Drop(new Point(5, 5), DragDropEffects.Copy);
            Assert.Equal(DragDropEffects.None, observed);
            Drop(target, DragDropEffects.Move);
            Assert.Equal(DragDropEffects.None, observed);
            Assert.Empty(editor.Draft.Children);

            Drop(target, DragDropEffects.Copy);
            Assert.Equal(DragDropEffects.Copy, observed);
            var layer = Assert.Single(editor.Draft.Children);
            if (photoFrame)
            {
                Assert.True(WMCollageTemplate.IsFrame(editor.Draft, layer));
                Assert.Equal(44, layer.Style.Width.Value);
            }
            else Assert.IsType<WMLine>(layer);
            Assert.Equal(WMPosition.Absolute, layer.Style.Position);
            Assert.Equal(31, layer.Style.Left!.Value, 7);
            Assert.Equal(photoFrame ? 56 : 64, layer.Style.Top!.Value, 7);
            Assert.Equal(layer.ID, editor.SelectedControlId);
            Assert.Equal(2, editor.HistoryCount);
            Assert.True(editor.Undo());
            Assert.Empty(editor.Draft.Children);

            void Drop(Point point, DragDropEffects allowed)
            {
                window.DragDrop(point, RawDragEventType.DragEnter, drag, allowed);
                window.DragDrop(point, RawDragEventType.Drop, drag, allowed);
            }
        }
        finally { window.Close(); }
    }
}
