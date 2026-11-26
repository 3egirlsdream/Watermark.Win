using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private bool CanUseModeSidebar(WMWorkspaceMode mode)
    {
        var state = host.Controller.State;
        return initialized && !closing && !closed && !leavingWorkspace && !recovering && state.Recovery is null && state.Mode == mode
            && !appliedSession.IsCommitting && multiFrameCancellation is null && collageCancellation is null
            && !state.MultiFrameTool.IsBusy && !state.CollageTool.IsBusy
            && (mode != WMWorkspaceMode.ColorGrade || host.ColorEngine.Capability.IsAvailable);
    }

    private Task ToggleSidebarFrameAsync(string id)
    {
        if (!CanUseModeSidebar(WMWorkspaceMode.MultiFrame)) return Task.CompletedTask;
        var state = host.Controller.State;
        if (!state.Media.Any(media => media.Id == id)) return Task.CompletedTask;
        var draft = state.MultiFrameTool.Draft;
        var roles = new Dictionary<string, WMFrameRole?>(draft.Roles, StringComparer.Ordinal);
        // The original sidebar treats every non-null role as selected, including Dark.
        roles[id] = roles.GetValueOrDefault(id) is not null ? null : WMFrameRole.Light;
        return host.Controller.UpdateMultiFrameDraftAsync(draft with { Roles = roles });
    }
}
