using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>Defers application creation and the existing startup service until the local privacy choice is resolved.</summary>
public sealed class MobilePrivacyStartupGate : UserControl, IMobileSafeAreaAware, IMobileAsyncPage
{
    private readonly IWMAppSettingsService settings;
    private readonly IWMApplicationStartupService startup;
    private readonly IWMExternalActionService external;
    private readonly Func<Control> createApplication;
    private readonly bool requireConsent;
    private readonly MobilePrivacyOnboardingView onboarding = new();
    private readonly Border presenter = new();
    private readonly NativeToast toast = new();
    private readonly Image splash;
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<Task> pending = [];
    private readonly IDisposable backRegistration;
    private IInsetsManager? insets;
    private Thickness safe;
    private bool started, disposed, saving, opening, startupStarted;
    public Control? ApplicationContent { get; private set; }
    public bool IsResolved { get; private set; }
    public bool RequiresConsent => !disposed && IsResolved && ApplicationContent is null;
    public bool IsBusy => !disposed && (!IsResolved || saving);
    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public Task PendingAction { get; private set; } = Task.CompletedTask;
    public Task PendingStartup { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;

    public MobilePrivacyStartupGate(IWMAppSettingsService settings, IWMApplicationStartupService startup,
        IWMExternalActionService external, Func<Control> createApplication, IWMSystemBackDispatcher back, bool requireConsent = false)
    {
        this.requireConsent = requireConsent;
        this.settings = settings; this.startup = startup; this.external = external; this.createApplication = createApplication;
        Focusable = true; Background = MobileVisuals.Page; TopLevel.SetAutoSafeAreaPadding(this, false);
        splash = new() { Source = onboarding.AppIcon, Width = 58, Height = 58, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        presenter.Child = splash; var root = new Grid(); root.Children.Add(presenter); root.Children.Add(toast); Content = root;
        onboarding.ChoiceRequested += OnChoice; onboarding.LinkRequested += OnLink;
        backRegistration = back.Register(() =>
        {
            if (disposed || ApplicationContent is not null) return false;
            if (RequiresConsent) onboarding.Focus(); else Focus(); return true;
        });
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) e.Handled = back.TryDispatch(); };
    }
    public Task InitializeAsync()
    {
        if (disposed || started) return PendingLoad;
        started = true; return Track(LoadAsync, task => PendingLoad = task);
    }
    private async Task LoadAsync()
    {
        var accepted = false;
        try { accepted = (await settings.LoadAsync(lifetime.Token)).PrivacyAccepted; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return; }
        catch { /* The original gate falls back to the privacy page if local configuration cannot be read. */ }
        if (disposed || lifetime.IsCancellationRequested) return;
        IsResolved = true;
        if (accepted) await ShowApplicationAsync(true); else ShowOnboarding();
    }
    private void ShowOnboarding()
    {
        if (disposed) return;
        presenter.Child = onboarding; onboarding.ApplySafeArea(safe); onboarding.SetWorking(saving); QueueFocus(onboarding);
    }
    private void OnChoice(bool accepted) { _ = ChooseAsync(accepted); }
    public Task ChooseAsync(bool accepted)
    {
        if (disposed || !RequiresConsent || saving) return PendingAction;
        saving = true;
        return Track(async () =>
        {
            onboarding.SetWorking(true);
            try
            {
                await settings.SetPrivacyConsentAsync(accepted, lifetime.Token);
                if (disposed || lifetime.IsCancellationRequested) return;
                if (!accepted && requireConsent) { ShowOnboarding(); return; }
                await ShowApplicationAsync(accepted);
            }
            finally
            {
                saving = false;
                if (!disposed && ApplicationContent is null) { onboarding.SetWorking(false); QueueFocus(onboarding); }
            }
        }, task => PendingAction = task);
    }
    private async Task ShowApplicationAsync(bool accepted)
    {
        if (disposed || ApplicationContent is not null) return;
        Control next;
        try { next = createApplication() ?? throw new InvalidOperationException("未创建应用页面。"); }
        catch { ShowOnboarding(); throw; }
        if (disposed) { await ReleaseAsync(next); return; }
        ApplicationContent = next; presenter.Child = next;
        if (next is IMobileSafeAreaAware aware) aware.ApplySafeArea(safe); QueueFocus(next);
        if (accepted && !startupStarted)
        {
            startupStarted = true;
            _ = Track(async () =>
            {
                await Task.Yield(); if (disposed) return;
                try { await startup.InitializeAfterPrivacyConsentAsync(lifetime.Token); }
                catch { /* Account/resource startup remains best-effort, as in the original shared gate. */ }
            }, task => PendingStartup = task);
        }
    }
    private void OnLink(string url) { _ = OpenLinkAsync(url); }
    public Task OpenLinkAsync(string url)
    {
        if (disposed || !RequiresConsent || saving || opening) return PendingAction;
        if (url is not ("https://thankful.top/protocol" or "https://thankful.top/private")) return Task.CompletedTask;
        opening = true;
        return Track(async () => { try { await external.OpenUrlAsync(url); } finally { opening = false; } }, task => PendingAction = task);
    }
    private Task Track(Func<Task> work, Action<Task> registered)
    {
        if (disposed) return Task.CompletedTask;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); pending.Add(completion.Task); registered(completion.Task); _ = Execute(); return completion.Task;
        async Task Execute()
        {
            try { await work(); }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception ex) { if (!disposed && ApplicationContent is null) toast.Show(ex.Message, true); }
            finally { pending.Remove(completion.Task); completion.TrySetResult(); }
        }
    }
    private void QueueFocus(Control target) => Dispatcher.UIThread.Post(() =>
    {
        if (disposed || !ReferenceEquals(presenter.Child, target) || TopLevel.GetTopLevel(this) is null || target.IsKeyboardFocusWithin) return;
        target.Focusable = true; target.Focus();
    }, DispatcherPriority.Loaded);
    public void ApplySafeArea(Thickness padding)
    {
        safe = MobileSafeArea.Normalize(padding);
        onboarding.ApplySafeArea(safe); if (ApplicationContent is IMobileSafeAreaAware aware) aware.ApplySafeArea(safe);
        toast.Margin = new(16 + safe.Left, 0, 16 + safe.Right, 18 + safe.Bottom);
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e); if (disposed) return;
        insets = TopLevel.GetTopLevel(this)?.InsetsManager;
        if (insets is not null) { insets.DisplayEdgeToEdgePreference = true; insets.SafeAreaChanged += SafeAreaChanged; ApplySafeArea(insets.SafeAreaPadding); }
        PendingLoad = InitializeAsync();
    }
    private void SafeAreaChanged(object? sender, SafeAreaChangedArgs e) => ApplySafeArea(e.SafeAreaPadding);
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    { if (insets is not null) insets.SafeAreaChanged -= SafeAreaChanged; insets = null; base.OnDetachedFromVisualTree(e); }
    private static async Task ReleaseAsync(Control control)
    {
        if (control is IAsyncDisposable asyncOwner) await asyncOwner.DisposeAsync();
        else if (control is IMobileAsyncPage page)
        {
            page.Dispose();
            await page.PendingDisposal;
        }
        else if (control is IDisposable owner) owner.Dispose();
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true; lifetime.Cancel(); backRegistration.Dispose();
        if (insets is not null) insets.SafeAreaChanged -= SafeAreaChanged; insets = null;
        onboarding.ChoiceRequested -= OnChoice; onboarding.LinkRequested -= OnLink; presenter.Child = null; splash.Source = null; toast.Dispose();
        var application = ApplicationContent; ApplicationContent = null; PendingDisposal = DrainAsync();
        async Task DrainAsync()
        {
            try
            {
                var release = application is null ? Task.CompletedTask : ReleaseAsync(application);
                while (pending.Count > 0) { await Task.WhenAll(pending.ToArray()); await Task.Yield(); }
                await release;
            }
            finally { onboarding.Dispose(); lifetime.Dispose(); }
        }
    }
}
