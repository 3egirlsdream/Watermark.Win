using Watermark.Razor.Components.Mac.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMV3EditorConstraintsTests
{
    [Fact]
    public void RestoreLegacyHistory_KeepsSavedStateAndMigratesUndoSnapshots()
    {
        var original = new WMCanvas { LayoutSchemaVersion = WMLayoutMigration.V2SchemaVersion };
        var card = (WMContainer)WMControlTree.Add(original, typeof(WMContainer), null);
        var text = WMControlTree.Add(original, typeof(WMText), card.ID);
        var legacy = WMTemplateEditorState.Create(original, trackDefaultPrimary: false, upgradeLayoutToV3: false);
        legacy.Select(text.ID);
        legacy.Mutate("rename", () => legacy.Draft.Name = "edited");
        Assert.True(legacy.TryExportDraftState(out var persisted));

        var restored = WMTemplateEditorState.Restore(original, persisted!, upgradeLayoutToV3: true);
        Assert.Equal(WMLayoutMigration.V3SchemaVersion, restored.Draft.LayoutSchemaVersion);
        Assert.Equal(text.ID, restored.SelectedControlId);
        Assert.True(restored.IsDirty);
        Assert.All(restored.Draft.Children, node => Assert.Equal("0", node.PNode.PID));
        Assert.True(restored.Undo());
        Assert.Equal(WMLayoutMigration.V3SchemaVersion, restored.Draft.LayoutSchemaVersion);
        Assert.False(restored.IsDirty);
        Assert.True(restored.Redo());
        Assert.Equal("edited", restored.Draft.Name);
        Assert.Equal(WMLayoutMigration.V2SchemaVersion, original.LayoutSchemaVersion);
        Assert.Same(text, Assert.Single(card.Controls));
    }

    [Fact]
    public void BindAndDrag_KeepResponsiveReferencesAndExactGeometry()
    {
        var (canvas, target, follower) = CreatePair();
        follower.Style.Transform.OffsetXPercent = 2;
        var geometry = SolveBounds(canvas);
        var original = geometry.Single(node => node.ControlId == follower.ID);
        Assert.True(MacCanvasTransform.BindV3Anchor(canvas, follower, original, geometry,
            [target.ID], [target.ID], WMHorizontalAnchorMode.Stretch, WMVerticalAnchorMode.Baseline));
        var rebound = SolveBounds(canvas).Single(node => node.ControlId == follower.ID);
        Assert.Equal(original.X + 20, rebound.X, 9);
        Assert.Equal(original.Y, rebound.Y, 9);
        Assert.Equal(original.Width, rebound.Width, 9);
        Assert.Equal(original.Height, rebound.Height, 9);
        Assert.Equal(0, follower.Style.Transform.OffsetXPercent);

        MacCanvasTransform.ApplyV3Drag(canvas, follower, rebound, SolveBounds(canvas), 20, -15);
        var moved = SolveBounds(canvas).Single(node => node.ControlId == follower.ID);
        Assert.Equal(rebound.X + 20, moved.X, 9);
        Assert.Equal(rebound.Y - 15, moved.Y, 9);
        Assert.Equal(rebound.Width, moved.Width, 9);
        Assert.Equal([target.ID], follower.Style.Constraints!.Horizontal.TargetIds);
        Assert.Equal([target.ID], follower.Style.Constraints.Vertical.TargetIds);
    }

    [Fact]
    public void DeleteReferencedCard_FixesDependentGeometryAndClearsReferences()
    {
        var (canvas, target, follower) = CreatePair();
        var constraints = follower.Style.Constraints!;
        constraints.Horizontal = new() { TargetIds = [target.ID], Mode = WMHorizontalAnchorMode.RightOf, Offset = 4 };
        constraints.Vertical = new() { TargetIds = [target.ID], Mode = WMVerticalAnchorMode.Below, Offset = 7 };
        constraints.ClipTargetId = target.ID;
        var geometry = SolveBounds(canvas);
        var original = geometry.Single(item => item.ControlId == follower.ID);
        Assert.True(WMControlTree.Remove(canvas, target.ID, geometry));

        Assert.Empty(constraints.Horizontal.TargetIds);
        Assert.Empty(constraints.Vertical.TargetIds);
        Assert.Null(constraints.ClipTargetId);
        Assert.Equal(WMHorizontalAnchorMode.Left, constraints.Horizontal.Mode);
        Assert.Equal(WMVerticalAnchorMode.Top, constraints.Vertical.Mode);
        var remaining = Assert.Single(SolveBounds(canvas));
        Assert.Equal(original.X, remaining.X, 9);
        Assert.Equal(original.Y, remaining.Y, 9);
    }

    [Fact]
    public void Duplicate_UsesRelativeOffsetAndLeavesOriginalChainMembershipAlone()
    {
        var (canvas, target, follower) = CreatePair();
        var chain = new WMConstraintChain { Axis = Orientation.Horizontal, MemberIds = [target.ID, follower.ID] };
        canvas.LayoutChains.Add(chain);
        follower.Style.Constraints!.ChainId = chain.Id;
        follower.Style.Constraints.Vertical.TargetIds = [target.ID];
        var geometry = SolveBounds(canvas);
        var original = geometry.Single(item => item.ControlId == follower.ID);

        var copied = WMControlTree.Duplicate(canvas, follower.ID, geometry);
        var copiedBounds = SolveBounds(canvas).Single(item => item.ControlId == copied.ID);
        Assert.Null(copied.Style.Constraints!.ChainId);
        Assert.Equal([target.ID], copied.Style.Constraints.Vertical.TargetIds);
        Assert.Equal([target.ID, follower.ID], chain.MemberIds);
        Assert.Equal(original.X + 16, copiedBounds.X, 9);
        Assert.Equal(original.Y + 16, copiedBounds.Y, 9);
    }

    [Fact]
    public void ValidatorRejectsV3DanglingCyclesAndHierarchy_AndTreeFiltersDependents()
    {
        var (canvas, target, follower) = CreatePair();
        var third = WMControlTree.Add(canvas, typeof(WMText), target.ID);
        Assert.False(WMControlTree.CanMove(canvas, third.ID, target.ID, out _));
        Assert.Equal("0", third.PNode.PID);
        follower.Style.Constraints!.Horizontal.TargetIds = [target.ID];
        third.Style.Constraints!.Horizontal.TargetIds = [follower.ID];
        Assert.Empty(WMControlTree.GetValidAnchorTargets(canvas, target.ID));

        target.Style.Constraints!.Vertical.TargetIds = [third.ID];
        target.Style.Constraints.ClipTargetId = "missing";
        ((WMContainer)target).Controls.Add(new WMText { ID = "illegal-child", PNode = new(0, target.ID) });

        var errors = WMTemplateValidator.Validate(canvas, Path.GetTempPath());
        Assert.Contains(errors, error => error.Field == "Constraints" && error.Message.Contains("循环依赖"));
        Assert.Contains(errors, error => error.Field == "Constraints.ClipTargetId" && error.Message.Contains("不存在"));
        Assert.Contains(errors, error => error.Field == "Hierarchy" && error.Message.Contains("根级"));
    }

    private static (WMCanvas Canvas, IWMControl Target, IWMControl Follower) CreatePair()
    {
        var canvas = new WMCanvas { LayoutSchemaVersion = WMLayoutMigration.V3SchemaVersion };
        var target = WMControlTree.Add(canvas, typeof(WMContainer), null);
        var follower = WMControlTree.Add(canvas, typeof(WMText), null);
        target.Style.Width = WMStyleLength.Percent(22);
        target.Style.Height = WMStyleLength.Percent(18);
        target.Style.Constraints!.Horizontal.Offset = 40;
        target.Style.Constraints.Vertical.Offset = 20;
        follower.Style.Constraints!.Horizontal.Offset = 15;
        follower.Style.Constraints.Vertical.Offset = 10;
        return (canvas, target, follower);
    }

    private static IReadOnlyList<WMDesignBounds> SolveBounds(WMCanvas canvas)
    {
        const int width = 1000;
        const int height = 800;
        var layout = WMLayoutEngine.Arrange(canvas, width, height, _ => new WMMeasuredSize(90, 40, 28));
        return layout.Nodes.Select(box => new WMDesignBounds(box.ControlId, null, string.Empty, box.X, box.Y,
            box.Width, box.Height, width, height, WMControlTree.Find(canvas, box.ControlId)!.Style.Transform,
            false, true) { BaselineOffset = box.Baseline - box.Y }).ToArray();
    }
}
