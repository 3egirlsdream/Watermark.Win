using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Watermark.MobileUI;

public interface IMobileApplicationRoot : IMobileAsyncPage, IAsyncDisposable, IMobileSafeAreaAware
{
    Control View { get; }
    MobilePrivacyStartupGate Privacy { get; }
    Task SuspendAsync(CancellationToken token = default);
}

/// <summary>Native single-view host. A temporary detach preserves the application; final disposal drains creation and its application scope.</summary>
public sealed class MobileApplicationHost : UserControl, IMobileAsyncPage, IAsyncDisposable, IMobileSafeAreaAware
{
    private readonly Func<CancellationToken, Task<IMobileApplicationRoot>> create;
    private readonly Action? systemBack;
    private TopLevel? backOwner;
    private readonly CancellationTokenSource lifetime = new();
    private readonly MobileTaskGroup work = new();
    private readonly Bitmap icon;
    private readonly Image splash;
    private readonly TextBlock error = MobileVisuals.Text("", 12, MobileVisuals.Muted);
    private readonly Button retry;
    private readonly Border presenter = new();
    private readonly StackPanel loading = new() { Spacing = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 360, Margin = new(24) };
    private Thickness safe;
    private bool started, disposed, busy;
    public MobileV2ApplicationView? ApplicationView => ApplicationRoot as MobileV2ApplicationView;
    public IMobileApplicationRoot? ApplicationRoot { get; private set; }
    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public TopLevel RequireTopLevel() => TopLevel.GetTopLevel(this) ?? throw new InvalidOperationException("当前页面尚未连接到系统窗口。");

    public MobileApplicationHost(Func<CancellationToken, Task<MobileV2ApplicationView>> create, Action? systemBack = null)
        : this(new Func<CancellationToken, Task<IMobileApplicationRoot>>(async token => await create(token)), systemBack) { }

    public static MobileApplicationHost ForRoot(Func<CancellationToken, Task<IMobileApplicationRoot>> create, Action? systemBack = null) =>
        new(create, systemBack);

    private MobileApplicationHost(Func<CancellationToken, Task<IMobileApplicationRoot>> create, Action? systemBack)
    {
        this.create = create; this.systemBack = systemBack; Background = MobileVisuals.Page; TopLevel.SetAutoSafeAreaPadding(this, false);
        using var resource = AssetLoader.Open(new Uri("avares://Watermark.MobileUI/Assets/app-icon.png")); icon = Bitmap.DecodeToWidth(resource, 232);
        splash = new() { Source = icon, Width = 58, Height = 58, HorizontalAlignment = HorizontalAlignment.Center }; loading.Children.Add(splash);
        error.TextWrapping = TextWrapping.Wrap; error.TextAlignment = TextAlignment.Center; error.IsVisible = false; loading.Children.Add(error);
        retry = MobileApplicationForms.Action("重试启动", "重试", MobileVisuals.Primary, Brushes.White); retry.MinHeight = 44; retry.HorizontalAlignment = HorizontalAlignment.Center; retry.IsVisible = false;
        retry.Click += (_, _) => PendingLoad = InitializeAsync(); loading.Children.Add(retry); presenter.Child = loading; Content = presenter;
    }
    public Task InitializeAsync()
    {
        if (disposed || busy || ApplicationRoot is not null) return PendingLoad;
        busy = true; started = true; error.IsVisible = retry.IsVisible = false;
        return PendingLoad = work.Run(async () =>
        {
            IMobileApplicationRoot? next = null;
            try
            {
                // Android can attach the host during Avalonia setup. Finish that tree traversal
                // before installing a new subtree so its privacy gate receives attachment too.
                await Task.Yield();
                if (disposed || lifetime.IsCancellationRequested) return;
                next = await create(lifetime.Token);
                if (disposed || lifetime.IsCancellationRequested) { await next.DisposeAsync(); return; }
                next.ApplySafeArea(safe);
                // Keep the host splash until the privacy gate has resolved. The gate used to
                // paint the same logo for a frame or two after this panel disappeared, which
                // looked like a second startup animation.
                await next.Privacy.InitializeAsync();
                if (disposed || lifetime.IsCancellationRequested) { await next.DisposeAsync(); return; }
                ApplicationRoot = next; presenter.Child = next.View;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (next is not null && !ReferenceEquals(next, ApplicationRoot)) await next.DisposeAsync();
                if (!disposed) { error.Text = "启动失败：" + ex.Message; error.IsVisible = retry.IsVisible = true; }
            }
            finally { busy = false; }
        });
    }
    public void ApplySafeArea(Thickness padding) { safe = padding; ApplicationRoot?.ApplySafeArea(padding); }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e); if (disposed) return;
        if (systemBack is not null && (backOwner = TopLevel.GetTopLevel(this)) is not null) backOwner.BackRequested += OnSystemBack;
        if (!started) PendingLoad = InitializeAsync();
    }
    private void OnSystemBack(object? sender, RoutedEventArgs e) { if (disposed || systemBack is null || e.Handled) return; e.Handled = true; systemBack(); }
    private void DetachBack() { if (backOwner is not null) backOwner.BackRequested -= OnSystemBack; backOwner = null; }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { DetachBack(); base.OnDetachedFromVisualTree(e); }
    public void Dispose()
    {
        if (disposed) return; disposed = true; DetachBack(); lifetime.Cancel();
        var app = ApplicationRoot; ApplicationRoot = null; presenter.Child = null; splash.Source = null; app?.Dispose();
        PendingDisposal = DrainAsync();
        async Task DrainAsync()
        { try { await Task.WhenAll(work.DrainAsync(), app?.PendingDisposal ?? Task.CompletedTask); } finally { icon.Dispose(); lifetime.Dispose(); } }
    }
    public ValueTask DisposeAsync() { Dispose(); return new(PendingDisposal); }
}
