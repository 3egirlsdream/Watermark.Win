namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private async Task HoldComparisonAsync(bool active)
    {
        if (active)
        {
            if (closing || closed || editingApplied || appliedCanvas.IsInteracting || appliedSession.Editor?.IsTransactionActive == true) return;
            var state = host.Controller.State;
            if (state.CurrentMediaId is null || heldComparison is not null) return;
            heldComparison = (state.SessionId, state.SessionGeneration, state.CurrentMediaId, state.IsComparingOriginal);
            await RunAsync(() => host.Controller.SetCompareOriginalAsync(true));
        }
        else if (heldComparison is { } held)
        {
            heldComparison = null; var current = host.Controller.State;
            var restore = held.Session == current.SessionId && held.Generation == current.SessionGeneration && held.Media == current.CurrentMediaId && held.Restore;
            await RunAsync(() => host.Controller.SetCompareOriginalAsync(restore));
        }
    }
}
