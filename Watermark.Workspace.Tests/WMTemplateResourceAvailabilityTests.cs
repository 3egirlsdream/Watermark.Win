using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMTemplateResourceAvailabilityTests
{
    [Fact]
    public void AvailableResource_NotifiesTheExistingPipelineWithoutChangingTemplateHistory()
    {
        var canvas = new WMCanvas { LayoutSchemaVersion = 2 };
        WMControlTree.Add(canvas, new WMText { ID = "TEXT" }, null);
        var editor = WMTemplateEditorState.Create(canvas); var id = editor.Draft.Children[0].ID;
        var json = Global.CanvasSerialize(editor.Draft); var history = editor.HistoryCount; var revision = editor.CurrentRevision;
        var changes = new List<WMTemplateChangeSet>(); editor.DetailedChanged += changes.Add;
        editor.NotifyResourceAvailable(id);
        var change = Assert.Single(changes); Assert.Equal(WMTemplateChangePhase.Commit, change.Phase);
        Assert.True(change.Kind.HasFlag(WMTemplateChangeKind.Resource)); Assert.Equal(id, Assert.Single(change.NodeIds));
        Assert.True(editor.CurrentRevision > revision); Assert.Equal(history, editor.HistoryCount); Assert.False(editor.IsDirty);
        Assert.Equal(json, Global.CanvasSerialize(editor.Draft));
    }

    [Fact]
    public void RemovedResourceTarget_DoesNotPublishAChange()
    {
        var editor = WMTemplateEditorState.Create(new WMCanvas { LayoutSchemaVersion = 2 });
        var revision = editor.CurrentRevision; var changes = new List<WMTemplateChangeSet>(); editor.DetailedChanged += changes.Add;
        editor.NotifyResourceAvailable("REMOVED"); Assert.Empty(changes); Assert.Equal(revision, editor.CurrentRevision);
    }
}
