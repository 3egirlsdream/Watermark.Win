using Avalonia;
using Avalonia.Controls;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>Single-view access to the existing recovery choices, with the same confirmation and session operations.</summary>
internal sealed class MobileWorkspaceRecoveryPage : UserControl, IMobileNavigationGuard, IMobileSafeAreaAware, IMobileAsyncPage
{
    private readonly WorkspaceRecoveryControls recovery = new();
    private readonly Grid root = new() { RowDefinitions = new("Auto,*") };
    private readonly MobileTaskGroup operations = new();
    private readonly Func<Task> close;
    private bool disposed;
    public bool IsBusy { get; private set; }
    public bool AllowReplacement { get; set; }
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public MobileWorkspaceRecoveryPage(WMWorkspaceOpenResult result, MobileShell shell,
        Func<MobileWorkspaceRecoveryPage, WMWorkspaceRecoveryRequest, Task> recover, Func<Task> close)
    {
        this.close = close; Background = MobileVisuals.Page; TopLevel.SetAutoSafeAreaPadding(this, false);
        root.Children.Add(MobileApplicationForms.Header(shell, "恢复工作台", "WORKSPACE"));
        Grid.SetRow(recovery, 1); root.Children.Add(recovery); Content = root; recovery.Present(result, false);
        recovery.RecoveryRequested += request => { if (!disposed && !IsBusy) _ = operations.Run(() => recover(this, request)); };
    }
    public void Present(WMWorkspaceOpenResult? result) { if (!disposed && result is not null) recovery.Present(result, IsBusy); }
    public void SetBusy(bool busy) { if (!disposed) { IsBusy = busy; recovery.IsEnabled = !busy; } }
    public async Task<bool> CanLeaveAsync()
    {
        if (disposed || AllowReplacement) return true;
        if (IsBusy) return false;
        await close(); return !disposed;
    }
    public void ApplySafeArea(Thickness padding) => root.Margin = padding;
    public void Dispose() { if (disposed) return; disposed = true; Content = null; PendingDisposal = operations.DrainAsync(); }
}
