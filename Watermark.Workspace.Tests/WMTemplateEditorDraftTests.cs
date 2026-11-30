using System.Text.Json;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMTemplateEditorDraftTests
{
    [Fact]
    public void DraftState_RoundTripsHistoryCursorSelectionAndRuntimeGeometry()
    {
        var original = CreateCanvas();
        var state = WMTemplateEditorState.Create(original);
        state.Select("TEXT");
        state.Mutate("first", () => state.Draft.Name = "first");
        state.BeginTransaction("gesture");
        var text = Assert.IsType<WMText>(WMControlTree.Find(state.Draft, "TEXT"));
        text.Width = 88;
        text.DesignX = 33;
        Assert.True(state.CommitTransaction());
        Assert.True(state.Undo());

        Assert.True(state.TryExportDraftState(out var exported));
        var json = JsonSerializer.Serialize(exported);
        var persisted = JsonSerializer.Deserialize<WMTemplateEditorDraftState>(json);
        var restored = WMTemplateEditorState.Restore(original, Assert.IsType<WMTemplateEditorDraftState>(persisted));

        Assert.Equal("first", restored.Draft.Name);
        Assert.Equal("TEXT", restored.SelectedControlId);
        Assert.True(restored.CanUndo);
        Assert.True(restored.CanRedo);
        Assert.True(restored.IsDirty);
        Assert.True(restored.Redo());
        var restoredText = Assert.IsType<WMText>(WMControlTree.Find(restored.Draft, "TEXT"));
        Assert.Equal(88, restoredText.Width);
        Assert.Equal(33, restoredText.DesignX);
    }

    [Fact]
    public void DraftState_IsNotPublishedDuringActiveGesture()
    {
        var state = WMTemplateEditorState.Create(CreateCanvas());
        state.BeginTransaction("gesture");
        state.Draft.Name = "moving";

        Assert.False(state.TryExportDraftState(out var active));
        Assert.Null(active);
        Assert.True(state.CommitTransaction());
        Assert.True(state.TryExportDraftState(out var committed));
        Assert.NotNull(committed);
    }

    [Fact]
    public void Restore_OldV1SnapshotsBecomeV2WithoutFlatteningOrMarkingDirty()
    {
        var original = CreateCanvas();
        var json = Global.CanvasSerialize(original);
        var initial = new WMTemplateEditorSnapshotState(json, original.Path, original.Exif,
            [new("TEXT", 42, 20, 5, 7)]);
        var edited = Global.ReadConfig(json);
        edited.Name = "edited";
        var persisted = new WMTemplateEditorDraftState(
            [initial, initial with { Json = Global.CanvasSerialize(edited) }], 1, json, "TEXT");

        var restored = WMTemplateEditorState.Restore(original, persisted);

        Assert.True(restored.IsDirty);
        Assert.Equal("edited", restored.Draft.Name);
        Assert.Equal("CONTAINER", WMControlTree.FindParent(restored.Draft, "TEXT")!.ID);
        Assert.Equal(WMLayoutMigration.V2SchemaVersion, restored.Draft.LayoutSchemaVersion);
        Assert.True(restored.Undo());
        Assert.False(restored.IsDirty);
        Assert.Equal("TEXT", restored.SelectedControlId);
        Assert.Equal(WMLayoutMigration.V2SchemaVersion, restored.Draft.LayoutSchemaVersion);
        Assert.Equal(WMPosition.Static, WMControlTree.Find(restored.Draft, "TEXT")!.Style.Position);
    }

    [Fact]
    public void Restore_ExistingV3HistoryKeepsFlatAnchorsAtEveryCursor()
    {
        var original = new WMCanvas { LayoutSchemaVersion = WMLayoutMigration.V3SchemaVersion };
        var card = WMControlTree.Add(original, typeof(WMContainer), null);
        var text = WMControlTree.Add(original, typeof(WMText), null);
        text.Style.Constraints!.Horizontal.TargetIds = [card.ID];
        var editor = WMTemplateEditorState.Create(original);
        var newOffset = 23d;
        editor.Mutate("offset", () => WMControlTree.Find(editor.Draft, text.ID)!.Style.Constraints!.Horizontal.Offset = newOffset);
        Assert.True(editor.TryExportDraftState(out var persisted));

        var restored = WMTemplateEditorState.Restore(original, persisted!);
        Assert.True(restored.IsDirty);
        Assert.Equal(newOffset, WMControlTree.Find(restored.Draft, text.ID)!.Style.Constraints!.Horizontal.Offset);
        Assert.True(restored.Undo());
        Assert.False(restored.IsDirty);
        Assert.Equal(WMLayoutMigration.V3SchemaVersion, restored.Draft.LayoutSchemaVersion);
        Assert.Equal([card.ID], WMControlTree.Find(restored.Draft, text.ID)!.Style.Constraints!.Horizontal.TargetIds);
        Assert.Null(WMControlTree.FindParent(restored.Draft, text.ID));
    }

    private static WMCanvas CreateCanvas()
    {
        var canvas = new WMCanvas { ID = "CANVAS", Name = "original", Path = "default.jpg" };
        canvas.Exif["camera"] = new Dictionary<string, string> { ["model"] = "demo" };
        var container = new WMContainer { ID = "CONTAINER" };
        container.Controls.Add(new WMText
        {
            ID = "TEXT",
            Width = 42,
            Height = 20,
            DesignX = 5,
            DesignY = 7
        });
        canvas.Children.Add(container);
        return canvas;
    }
}

