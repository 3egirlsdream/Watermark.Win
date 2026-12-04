using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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

public sealed class DesktopLayerComponentDropTests
{
    [AvaloniaFact]
    public void PaletteDrop_InsertsAtTheRootSlotAndValidatesContainerTargets()
    {
        var document = new WMCanvas
        {
            LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 600, ReferenceHeight = 400 }
        };
        var root = WMControlTree.Add(document, typeof(WMContainer), null);
        var nested = WMControlTree.Add(document, typeof(WMContainer), root.ID);
        var locked = WMControlTree.Add(document, typeof(WMContainer), null);
        locked.IsLocked = true;
        var editor = WMTemplateEditorState.Create(document);
        using var tree = new DesignerLayerTree(showAddMenu: false)
        {
            ComponentDropRequested = (type, parent, index) =>
                TemplateLayerCommands.AddAsync(editor, type, parent, () => true, insertionIndex: index)
        };
        tree.Present(editor);
        var window = new Window { Content = tree, Width = 320, Height = 620 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var rootSlot = BorderWithId("layer-drop-slot-root-0");
            Assert.Equal(DragDropEffects.None, Drag(DragDrop.DropEvent, rootSlot, typeof(WMCollageTemplate)));
            var insertionLine = Assert.IsType<Border>(rootSlot.Child);
            Assert.Equal(DragDropEffects.Copy, Drag(DragDrop.DragOverEvent, rootSlot, typeof(WMLine)));
            Assert.NotNull(insertionLine.Background);
            Drag(DragDrop.DragLeaveEvent, rootSlot, typeof(WMLine));
            Assert.Null(insertionLine.Background);
            Assert.Equal(DragDropEffects.Copy, Drag(DragDrop.DropEvent, rootSlot, typeof(WMLine)));
            var first = Assert.IsType<WMLine>(editor.Draft.Children[0]);
            Assert.Equal(0, first.PNode.SEQ);
            Assert.Equal(first.ID, editor.SelectedControlId);
            Assert.Equal(2, editor.HistoryCount);
            Assert.False(WMControlTree.CanAdd(editor.Draft, typeof(WMLine), null, -1));
            Assert.False(WMControlTree.CanAdd(editor.Draft, typeof(WMLine), null, editor.Draft.Children.Count + 1));

            Dispatcher.UIThread.RunJobs();
            var lockedRow = BorderWithId($"layer-row-{locked.ID}");
            Assert.Equal(DragDropEffects.None, Drag(DragDrop.DropEvent, lockedRow, typeof(WMLine)));
            var nestedRow = BorderWithId($"layer-row-{nested.ID}");
            Assert.Equal(DragDropEffects.None, Drag(DragDrop.DropEvent, nestedRow, typeof(WMContainer)));
            Assert.Equal(2, editor.HistoryCount);

            Assert.Equal(DragDropEffects.Copy, Drag(DragDrop.DropEvent, nestedRow, typeof(WMLine)));
            var target = Assert.IsType<WMContainer>(WMControlTree.Find(editor.Draft, nested.ID));
            var child = Assert.IsType<WMLine>(Assert.Single(target.Controls));
            Assert.Equal(target.ID, child.PNode.PID);
            Assert.Equal(WMPosition.Static, child.Style.Position);
            Assert.Equal(child.ID, editor.SelectedControlId);
            Assert.Equal(3, editor.HistoryCount);
            Assert.True(editor.Undo());
            Assert.Empty(Assert.IsType<WMContainer>(WMControlTree.Find(editor.Draft, nested.ID)).Controls);
        }
        finally { window.Close(); }

        Border BorderWithId(string id) => Assert.Single(tree.GetVisualDescendants().OfType<Border>(),
            item => AutomationProperties.GetAutomationId(item) == id);

        DragDropEffects Drag(RoutedEvent<DragEventArgs> route, Control target, Type type)
        {
            var position = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), tree)!.Value;
            using var data = TemplateComponentDrag.Create(type);
            var args = new DragEventArgs(route, data, tree, position, KeyModifiers.None) { DragEffects = DragDropEffects.Copy };
            tree.RaiseEvent(args);
            return args.DragEffects;
        }
    }
}
