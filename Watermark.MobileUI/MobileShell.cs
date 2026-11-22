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

public enum MobileSection { Create, Templates, Profile }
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

/// <summary>The original mobile three-tab shell, with retained roots and single-view navigation.</summary>
public sealed class MobileShell : UserControl, IMobileAsyncPage, IAsyncDisposable, IMobileSafeAreaAware
{
    private readonly Func<MobileSection, Control> createRoot;
    private readonly MobileTaskGroup disposal = new();
    private readonly List<Exception> disposalErrors = [];
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    private readonly IWMSystemBackDispatcher systemBack;
    private readonly IDisposable backRegistration;
    private readonly Dictionary<MobileSection, Control> roots = [];
    private readonly List<Page> pages = [];
    private readonly Dictionary<MobileSection, Button> tabs = [];
    private readonly Grid body = new() { RowDefinitions = new RowDefinitions("*,Auto") };
    private readonly Border pageHost = new();
    private readonly Border navigation;
    private readonly NativeToast toast = new();
    private IInsetsManager? insets;
    private Thickness safeArea;
    private bool navigating, disposed;
    public MobileOverlayHost Dialogs { get; } = new();
    public MobileSection Section { get; private set; }
    public Control CurrentPage => pages.Count == 0 ? roots[Section] : pages[^1].Content;
    public int NavigationDepth => pages.Count;
    public bool IsNavigating => navigating;
    public event Action? Changed;

    public MobileShell(Func<MobileSection, Control> createRoot, IWMSystemBackDispatcher? systemBack = null)
    {
        this.createRoot = createRoot; this.systemBack = systemBack ?? new WMSystemBackDispatcher();
        Background = MobileVisuals.Page; Foreground = MobileVisuals.Ink;
        FontFamily = new FontFamily("Microsoft YaHei UI, PingFang SC, sans-serif"); FontSize = 14;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        body.Children.Add(pageHost);
        var buttons = new UniformGrid { Columns = 3 };
        foreach (var section in Enum.GetValues<MobileSection>())
        {
            var button = MobileVisuals.Button(Label(section), new Border()); button.MinHeight = 70;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Click += async (_, _) => await NavigateAsync(section); tabs[section] = button; buttons.Children.Add(button);
        }
        navigation = new Border { Child = buttons, Background = MobileVisuals.Brush("#FAFBFD"),
            BorderBrush = MobileVisuals.Divider, BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(navigation, 1); body.Children.Add(navigation);
        var root = new Grid(); root.Children.Add(body); root.Children.Add(Dialogs); root.Children.Add(toast); Content = root;
        Dialogs.Changed += RefreshInteraction;
        roots[MobileSection.Create] = createRoot(MobileSection.Create); Refresh();
        backRegistration = this.systemBack.Register(TryHandleBack);
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) e.Handled = this.systemBack.TryDispatch(); };
    }

    public async Task<bool> NavigateAsync(MobileSection section)
    {
        if (disposed || navigating || Dialogs.Count > 0 || pages.Count == 0 && Section == section) return false;
        navigating = true; RefreshInteraction();
        try
        {
            foreach (var page in pages.AsEnumerable().Reverse())
                if (!await CanLeaveAsync(page)) return false;
            if (roots[Section] is IMobileNavigationGuard rootGuard && !await rootGuard.CanLeaveAsync()) return false;
            if (disposed) return false;
            if (!roots.TryGetValue(section, out var next)) roots[section] = next = createRoot(section);
            pageHost.Child = null;
            foreach (var page in pages) DisposePage(page.Content); pages.Clear();
            Section = section; Refresh(); return true;
        }
        catch (Exception ex) { if (!disposed) ShowToast(ex.Message, true); return false; }
        finally { navigating = false; if (!disposed) RefreshInteraction(); }
    }

    public bool Push(Control page, Func<Task<bool>>? canLeave = null, bool handlesBottomSafeArea = false)
    {
        if (disposed || navigating || Dialogs.Count > 0) return false;
        if (roots.Values.Contains(page) || pages.Any(entry => ReferenceEquals(entry.Content, page))) throw new ArgumentException("页面已经在导航栈中。", nameof(page));
        pages.Add(new(page, canLeave, handlesBottomSafeArea, TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control)); Refresh(); return true;
    }

    public async Task<bool> BackAsync()
    {
        if (disposed || navigating) return false;
        if (Dialogs.TryHandleBack()) return true;
        if (pages.Count == 0) return Section != MobileSection.Create && await NavigateAsync(MobileSection.Create);
        navigating = true; RefreshInteraction();
        try
        {
            var page = pages[^1];
            if (!await CanLeaveAsync(page) || disposed) return false;
            pageHost.Child = null; pages.RemoveAt(pages.Count - 1); DisposePage(page.Content); Refresh(); QueuePageFocus(page.PreviousFocus); return true;
        }
        catch (Exception ex) { if (!disposed) ShowToast(ex.Message, true); return false; }
        finally { navigating = false; if (!disposed) RefreshInteraction(); }
    }

    public bool TryHandleBack()
    {
        if (disposed) return false;
        if (Dialogs.TryHandleBack() || navigating) return true;
        if (pages.Count == 0 && Section == MobileSection.Create) return CurrentPage is IMobileNavigationGuard { IsBusy: true };
        _ = BackAsync(); return true;
    }
    public void ShowToast(string message, bool error = false, string? actionLabel = null, Action? action = null) { if (!disposed) toast.Show(message, error, actionLabel, action); }

    public void ApplySafeArea(Thickness padding)
    {
        safeArea = new Thickness(Math.Max(0, padding.Left), Math.Clamp(padding.Top, 0, 59), Math.Max(0, padding.Right), Math.Clamp(padding.Bottom, 0, 34));
        if (!disposed && CurrentPage is IMobileSafeAreaAware aware)
        { pageHost.Padding = new Thickness(0); aware.ApplySafeArea(safeArea); }
        else pageHost.Padding = new Thickness(safeArea.Left, safeArea.Top, safeArea.Right,
            pages.Count > 0 && !pages[^1].HandlesBottomSafeArea ? safeArea.Bottom : 0);
        navigation.Height = 74 + safeArea.Bottom;
        navigation.Padding = new Thickness(Math.Max(12, safeArea.Left), 4, Math.Max(12, safeArea.Right), safeArea.Bottom);
        Dialogs.Margin = new Thickness(safeArea.Left, safeArea.Top, safeArea.Right, 0); Dialogs.BottomSafeArea = safeArea.Bottom;
        toast.Margin = new Thickness(16 + safeArea.Left, 0, 16 + safeArea.Right, 18 + safeArea.Bottom);
    }

    private void Refresh()
    {
        var changed = !ReferenceEquals(pageHost.Child,CurrentPage);
        pageHost.Child = CurrentPage; navigation.IsVisible = pages.Count == 0;
        if(changed) QueuePageFocus();
        foreach (var (section, button) in tabs)
        {
            var active = section == Section; var color = active ? MobileVisuals.Primary : MobileVisuals.Brush("#697586");
            var content = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(MobileVisuals.Icon(section switch { MobileSection.Create => "image-square", MobileSection.Templates => "squares-four", _ => "user" }, 30, color, active ? "regular" : "light"));
            var label = MobileVisuals.Text(Label(section), 11.52, color, active ? FontWeight.Bold : FontWeight.SemiBold);
            label.HorizontalAlignment = HorizontalAlignment.Center; content.Children.Add(label); button.Content = content;
            AutomationProperties.SetHelpText(button, active ? "当前页面" : "切换页面");
        }
        ApplySafeArea(safeArea); RefreshInteraction(); Changed?.Invoke();
    }
    private void QueuePageFocus(Control? previous = null)
    {
        var target=CurrentPage;
        Dispatcher.UIThread.Post(() =>
        {
            if(disposed || !ReferenceEquals(CurrentPage,target) || Dialogs.Count>0 || !target.IsEffectivelyVisible || !target.IsEffectivelyEnabled) return;
            if(previous is { IsEffectivelyVisible:true, IsEffectivelyEnabled:true } && previous.GetVisualRoot()==this.GetVisualRoot()) { previous.Focus(); return; }
            if(!target.IsKeyboardFocusWithin) { target.Focusable=true; target.Focus(); }
        },DispatcherPriority.Loaded);
    }
    private void RefreshInteraction() => body.IsEnabled = !navigating && Dialogs.Count == 0;
    private static string Label(MobileSection section) => section switch { MobileSection.Create => "创作", MobileSection.Templates => "模板", _ => "我的" };
    private static Task<bool> CanLeaveAsync(Page page) => page.CanLeave?.Invoke()
        ?? (page.Content is IMobileNavigationGuard guard ? guard.CanLeaveAsync() : Task.FromResult(true));
    private void DisposePage(Control page) { if (!roots.Values.Contains(page)) ReleasePage(page); }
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
        if (disposed) return;
        insets = TopLevel.GetTopLevel(this)?.InsetsManager;
        if (insets is null) return;
        insets.DisplayEdgeToEdgePreference = true; insets.SafeAreaChanged += SafeAreaChanged; ApplySafeArea(insets.SafeAreaPadding);
    }
    private void SafeAreaChanged(object? sender, SafeAreaChangedArgs e) => ApplySafeArea(e.SafeAreaPadding);
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (insets is not null) insets.SafeAreaChanged -= SafeAreaChanged; insets = null; base.OnDetachedFromVisualTree(e);
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true; backRegistration.Dispose();
        if (insets is not null) insets.SafeAreaChanged -= SafeAreaChanged; insets = null;
        Dialogs.Dispose(); toast.Dispose(); pageHost.Child = null;
        foreach (var page in pages) DisposePage(page.Content); pages.Clear();
        foreach (var root in roots.Values.Distinct()) ReleasePage(root); roots.Clear();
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
