using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

public interface IMobileAsyncPage : IDisposable
{
    Task PendingDisposal { get; }
}

public interface IMobileNavigationGuard
{
    bool IsBusy { get; }
    Task<bool> CanLeaveAsync();
}
public interface IMobileSafeAreaAware
{
    void ApplySafeArea(Thickness padding);
}

/// <summary>Owns the nested management page stack and its modal overlays.</summary>
public sealed class MobilePageNavigator : UserControl, IMobileAsyncPage, IAsyncDisposable, IMobileSafeAreaAware
{
    private readonly MobileTaskGroup disposal = new();
    private readonly List<Exception> disposalErrors = [];
    private readonly IDisposable backRegistration;
    private readonly Control menu;
    private readonly List<Page> pages = [];
    private readonly MobilePageStage pageHost = new();
    private readonly NativeToast toast = new();
    private Thickness safeArea;
    private bool navigating, disposed;

    public MobileOverlayHost Dialogs { get; } = new();
    public Control CurrentPage => pages.Count == 0 ? menu : pages[^1].Content;
    public int NavigationDepth => pages.Count;
    public bool IsNavigating => navigating;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public event Action? Changed;

    public MobilePageNavigator(Control menu, IWMSystemBackDispatcher? systemBack = null)
    {
        this.menu = menu;
        var back = systemBack ?? new WMSystemBackDispatcher();
        MobileVisuals.BindToken(this, BackgroundProperty, "WindowBackgroundBrush");
        MobileVisuals.BindToken(this, ForegroundProperty, "TextPrimaryBrush");
        FontSize = 15;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        Content = new Grid { Children = { pageHost, Dialogs, toast } };
        Dialogs.Changed += RefreshInteraction;
        backRegistration = back.Register(TryHandleBack);
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) e.Handled = back.TryDispatch(); };
        Refresh();
    }

    public bool Push(Control page, Func<Task<bool>>? canLeave = null, bool handlesBottomSafeArea = false)
    {
        if (disposed || navigating || Dialogs.Count > 0) return false;
        if (ReferenceEquals(menu, page) || pages.Any(entry => ReferenceEquals(entry.Content, page))) throw new ArgumentException("页面已经在导航栈中。", nameof(page));
        pages.Add(new(page, canLeave, handlesBottomSafeArea, TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control)); Refresh(direction: 1); return true;
    }

    public async Task<bool> BackAsync()
    {
        if (disposed || navigating) return false;
        if (Dialogs.TryHandleBack()) return true;
        if (pages.Count == 0) return false;
        navigating = true; RefreshInteraction();
        try
        {
            var page = pages[^1];
            if (!await CanLeaveAsync(page) || disposed) return false;
            pages.RemoveAt(pages.Count - 1);
            Refresh(direction: -1, onOutgoingFinished: DisposePage);
            QueuePageFocus(page.PreviousFocus);
            return true;
        }
        catch (Exception ex) { if (!disposed) ShowToast(ex.Message, true); return false; }
        finally { navigating = false; if (!disposed) RefreshInteraction(); }
    }

    public bool TryHandleBack()
    {
        if (disposed) return false;
        if (Dialogs.TryHandleBack() || navigating) return true;
        if (pages.Count == 0) return CurrentPage is IMobileNavigationGuard { IsBusy: true };
        _ = BackAsync(); return true;
    }
    public void ShowToast(string message, bool error = false, string? actionLabel = null, Action? action = null) { if (!disposed) toast.Show(message, error, actionLabel, action); }

    public void ApplySafeArea(Thickness padding)
    {
        if (disposed) return;
        safeArea = MobileSafeArea.Normalize(padding);
        pageHost.SetActivePadding(ComputePagePadding(CurrentPage));
        Dialogs.Margin = new Thickness(safeArea.Left, safeArea.Top, safeArea.Right, 0); Dialogs.BottomSafeArea = safeArea.Bottom;
        toast.Margin = new Thickness(16 + safeArea.Left, 0, 16 + safeArea.Right, 18 + safeArea.Bottom);
    }

    private Thickness ComputePagePadding(Control page)
    {
        if (page is IMobileSafeAreaAware aware)
        {
            aware.ApplySafeArea(safeArea);
            return default;
        }
        return new Thickness(safeArea.Left, safeArea.Top, safeArea.Right,
            pages.Count > 0 && pages[^1].HandlesBottomSafeArea ? 0 : safeArea.Bottom);
    }

    private void Refresh(int direction = 0, Action<Control>? onOutgoingFinished = null)
    {
        var changed = !ReferenceEquals(pageHost.ActiveChild, CurrentPage);
        var padding = ComputePagePadding(CurrentPage);
        pageHost.Show(CurrentPage, direction, padding, onOutgoingFinished);
        if (changed) QueuePageFocus();
        Dialogs.Margin = new Thickness(safeArea.Left, safeArea.Top, safeArea.Right, 0); Dialogs.BottomSafeArea = safeArea.Bottom;
        toast.Margin = new Thickness(16 + safeArea.Left, 0, 16 + safeArea.Right, 18 + safeArea.Bottom);
        RefreshInteraction();
        Changed?.Invoke();
    }

    private void QueuePageFocus(Control? previous = null)
    {
        var target=CurrentPage;
        Dispatcher.UIThread.Post(() =>
        {
            if(disposed || !ReferenceEquals(CurrentPage,target) || Dialogs.Count>0 || !target.IsEffectivelyVisible || !target.IsEffectivelyEnabled) return;
            if(previous is { IsEffectivelyVisible:true, IsEffectivelyEnabled:true } && ReferenceEquals(TopLevel.GetTopLevel(previous), TopLevel.GetTopLevel(this))) { previous.Focus(); return; }
            if(!target.IsKeyboardFocusWithin) { target.Focusable=true; target.Focus(); }
        },DispatcherPriority.Loaded);
    }
    private void RefreshInteraction() => pageHost.IsEnabled = !navigating && Dialogs.Count == 0;
    private static Task<bool> CanLeaveAsync(Page page) => page.CanLeave?.Invoke()
        ?? (page.Content is IMobileNavigationGuard guard ? guard.CanLeaveAsync() : Task.FromResult(true));
    private void DisposePage(Control page) { if (!ReferenceEquals(menu, page)) ReleasePage(page); }
    private void ReleasePage(Control page)
    {
        _ = disposal.Run(async () =>
        {
            try
            {
                if (page is IMobileAsyncPage asyncPage) { try { asyncPage.Dispose(); } finally { await asyncPage.PendingDisposal; } }
                else if (page is IAsyncDisposable asyncOwner) await asyncOwner.DisposeAsync();
                else if (page is IDisposable owner) owner.Dispose();
            }
            catch (Exception ex) { disposalErrors.Add(ex); }
        });
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        QueuePageFocus();
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true; backRegistration.Dispose();
        Dialogs.Dispose(); toast.Dispose(); pageHost.Clear();
        foreach (var page in pages) DisposePage(page.Content); pages.Clear();
        ReleasePage(menu);
        PendingDisposal = DrainAsync();
        async Task DrainAsync()
        {
            await disposal.DrainAsync();
            if (disposalErrors.Count > 0) throw new AggregateException(disposalErrors);
        }
    }
    public ValueTask DisposeAsync() { Dispose(); return new(PendingDisposal); }
    private sealed record Page(Control Content, Func<Task<bool>>? CanLeave, bool HandlesBottomSafeArea, Control? PreviousFocus);
}
