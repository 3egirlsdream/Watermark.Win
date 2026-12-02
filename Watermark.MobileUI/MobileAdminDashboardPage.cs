using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>Single-view mobile entry for the shared, read-only operations dashboard.</summary>
public sealed class MobileAdminDashboardPage : UserControl, IMobileSafeAreaAware, IMobileNavigationGuard, IMobileAsyncPage, IMobileAppShellPage
{
    public MobileNavigationItem? NavigationItem => null;

    private readonly IWMAccountService accounts;
    private readonly MobileShell shell;
    private readonly CancellationTokenSource lifetime = new();
    private readonly AdminDashboardControls dashboard;
    private string? owner;
    private int authorized;
    private long accountVersion;
    private bool attached, disposed;
    public WMAdminDashboardSession Session => dashboard.Session;
    public bool IsBusy => false;
    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;

    public MobileAdminDashboardPage(IWMAdminDashboardService service, IWMAccountService accounts, MobileShell shell, Func<DateTime>? today = null)
    {
        this.accounts = accounts; this.shell = shell; owner = Owner();
        Focusable = true; TopLevel.SetAutoSafeAreaPadding(this, false);
        dashboard = new(service, today, mobilePresentation: true) { LayoutViewportWidth = () => MobileViewport.Width(this) }; Content = dashboard;
        authorized = Session.IsAuthorized ? 1 : 0;
        dashboard.ReturnRequested += ReturnAsync; dashboard.Notice += Report; Session.Changed += SessionChanged;
        accounts.Changed += AccountChanged;
        AttachedToVisualTree += (_, _) => { if (!disposed) { attached = true; PendingLoad = dashboard.ActivateAsync(); } };
        DetachedFromVisualTree += (_, _) => { attached = false; dashboard.Deactivate(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape && dashboard.CloseDatePickers()) { e.Handled = true; Focus(); } };
    }
    private string? Owner() { var state = accounts.State; return state.IsAuthenticated ? state.UserId ?? "user:" + state.UserName : null; }
    private Task ReturnAsync() => shell.BackAsync();
    private void Report(string message, bool error) { if (!disposed && attached) shell.ShowToast(message, error); }
    private void AccountChanged()
    {
        if (disposed) return;
        var next = Owner(); var changed = !string.Equals(Interlocked.Exchange(ref owner, next), next, StringComparison.Ordinal);
        var allowed = Session.IsAuthorized; var permissionChanged = Interlocked.Exchange(ref authorized, allowed ? 1 : 0) != (allowed ? 1 : 0);
        // Cancel synchronously: an old administrator's response must never publish while the UI callback is queued.
        if (changed) Session.ResetAuthorizationContext(); else Session.RefreshAuthorization();
        if (!changed && !permissionChanged) return;
        var request = Interlocked.Increment(ref accountVersion);
        Dispatcher.UIThread.Post(() =>
        {
            if (disposed || request != Volatile.Read(ref accountVersion)) return;
            dashboard.CloseDatePickers(); dashboard.RefreshAuthorization();
            if (attached && Session.IsAuthorized) PendingLoad = Session.LoadAsync();
            MobileApplicationForms.RestoreFocus(this, shell, lifetime.Token);
        });
    }
    private void SessionChanged() => MobileApplicationForms.RestoreFocus(this, shell, lifetime.Token);
    public Task<bool> CanLeaveAsync() => Task.FromResult(!dashboard.CloseDatePickers());
    public void ApplySafeArea(Thickness padding) => Padding = padding;
    public void Dispose()
    {
        if (disposed) return; disposed = true; attached = false;
        accounts.Changed -= AccountChanged; Session.Changed -= SessionChanged; dashboard.Notice -= Report; dashboard.ReturnRequested -= ReturnAsync;
        lifetime.Cancel(); dashboard.Deactivate(); PendingDisposal = DrainAsync();
        async Task DrainAsync() { try { await dashboard.DisposeAsync(); } finally { lifetime.Dispose(); } }
    }
}
