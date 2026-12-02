using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed partial class WMWorkspaceControllerTests
{
    [Fact]
    public async Task CropCommit_ImmediatelyMarksTheCommittedHistoryAsPendingUntilItsSinglePreviewFinishes()
    {
        await File.WriteAllBytesAsync(previewPath,[1,2,3]);var store=new RecordingSessionStore(Session("pending-crop","media-1"));var renderer=new StrictlyIncreasingRenderCoordinator(previewPath);
        var controller=new WMWorkspaceController(store,renderer,new NoopObjectUrlRegistry(),CreatePreviewService(),null!,null!);
        try
        {
            Assert.True(await controller.OpenAsync("pending-crop"));await controller.BeginCropEditAsync();await controller.UpdateCropDraftAsync(WMCropSettings.Identity with{FlipHorizontal=true});var before=renderer.RequestedVersions.Count;var publications=new List<WMWorkspaceState>();
            void Changed(WMWorkspaceState state){if(state.History.Count>0&&!state.HasTransientEdits)publications.Add(state);}
            controller.Changed+=Changed;await controller.CommitCropDraftAsync();controller.Changed-=Changed;
            Assert.NotEmpty(publications);Assert.Equal(WMWorkspaceActivity.Previewing,publications[0].Activity);Assert.Equal(WMWorkspaceActivity.PreviewReady,controller.State.Activity);Assert.Equal(before+1,renderer.RequestedVersions.Count);Assert.Single(controller.State.History);
        }
        finally{await controller.CloseAsync();}
    }
}
