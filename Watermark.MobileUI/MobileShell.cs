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
public enum MobileNavigationItem { Create, Templates, Profile, Settings }
/// <summary>Ordinary routes keep the original app shell. Editors and workspaces own the full viewport.</summary>
public interface IMobileAppShellPage
{
    MobileNavigationItem? NavigationItem { get; }
}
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
    private readonly UniformGrid navigationButtons = new() { Columns = 3 };
    private readonly StackPanel navigationContent = new();
    private readonly ScrollViewer sidebarScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
    private readonly StackPanel recents = new() { Spacing = 5, Margin = new(0, 24, 0, 0) };
    private readonly Button brand, settings;
    private readonly Grid body = new() { RowDefinitions = new RowDefinitions("*,Auto"), ColumnDefinitions = new("Auto,*") };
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
    public bool IsNavigationVisible => !disposed && (pages.Count == 0 || CurrentPage is IMobileAppShellPage);
    private bool Wide => Bounds.Width >= 720;
    private bool Expanded => Bounds.Width >= 1024;
    private MobileNavigationItem? ActiveNavigation => CurrentPage is IMobileAppShellPage route ? route.NavigationItem : pages.Count == 0 ? (MobileNavigationItem)Section : null;
    public event Action? Changed;
    public event Action? SettingsRequested;
    public event Action<string>? RecentSessionRequested;

    public MobileShell(Func<MobileSection, Control> createRoot, IWMSystemBackDispatcher? systemBack = null)
    {
        this.createRoot = createRoot; this.systemBack = systemBack ?? new WMSystemBackDispatcher();
        Background = MobileVisuals.Page; Foreground = MobileVisuals.Ink;
        FontFamily = new FontFamily("Microsoft YaHei UI, PingFang SC, sans-serif"); FontSize = 14;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        body.Children.Add(pageHost);
        foreach (var section in Enum.GetValues<MobileSection>())
        {
            var button = MobileApplicationForms.Action(Label(section), ""); button.MinHeight = 70;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Click += async (_, _) => await NavigateAsync(section); tabs[section] = button; navigationButtons.Children.Add(button);
        }
        brand = MobileApplicationForms.Action("轻影创作", ""); brand.Click += async (_, _) => await NavigateAsync(MobileSection.Create);
        brand.HorizontalContentAlignment = HorizontalAlignment.Center; brand.Margin = new(0, 0, 0, 24); brand.Padding = new(0); brand.Background = Brushes.Transparent;
        settings = MobileApplicationForms.Action("设置", ""); settings.Click += (_, _) => { if (!disposed && !navigating && Dialogs.Count == 0 && ActiveNavigation != MobileNavigationItem.Settings) SettingsRequested?.Invoke(); };
        navigationContent.Children.Add(brand); navigationContent.Children.Add(navigationButtons); navigationContent.Children.Add(settings); navigationContent.Children.Add(recents);
        navigation = new Border { Child = navigationContent, Background = MobileVisuals.Brush("#FAFBFD"),
            BorderBrush = MobileVisuals.Divider, BorderThickness = new Thickness(0, 1, 0, 0) };
        AutomationProperties.SetAutomationId(navigation, "mobile-app-navigation");
        Grid.SetRow(navigation, 1); body.Children.Add(navigation);
        var root = new Grid(); root.Children.Add(body); root.Children.Add(Dialogs); root.Children.Add(toast); Content = root;
        Dialogs.Changed += RefreshInteraction;
        roots[MobileSection.Create] = createRoot(MobileSection.Create); Refresh();
        backRegistration = this.systemBack.Register(TryHandleBack);
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) e.Handled = this.systemBack.TryDispatch(); };
        SizeChanged += (_, _) => { if (!disposed) RefreshNavigation(); };
    }

    public async Task<bool> NavigateAsync(MobileSection section, bool resetCurrent = false)
    {
        if (disposed || navigating || Dialogs.Count > 0 || !resetCurrent && pages.Count == 0 && Section == section) return false;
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
        if (disposed) return;
        safeArea = MobileSafeArea.Normalize(padding);
        var pageSafeArea = IsNavigationVisible && !Wide ? new Thickness(safeArea.Left, safeArea.Top, safeArea.Right, 0) : safeArea;
        if (!disposed && CurrentPage is IMobileSafeAreaAware aware)
        { pageHost.Padding = new Thickness(0); aware.ApplySafeArea(pageSafeArea); }
        else pageHost.Padding = new Thickness(safeArea.Left, safeArea.Top, safeArea.Right,
            pages.Count > 0 && !pages[^1].HandlesBottomSafeArea ? pageSafeArea.Bottom : 0);
        navigation.Height = Wide ? double.NaN : 74 + safeArea.Bottom;
        navigation.Padding = Wide ? new Thickness(Math.Max(Expanded ? 18 : 10, safeArea.Left), Math.Max(Expanded ? 24 : 18, safeArea.Top), Expanded ? 18 : 10, safeArea.Bottom) : new Thickness(Math.Max(Bounds.Width < 359 ? 6 : 12, safeArea.Left), 4, Math.Max(Bounds.Width < 359 ? 6 : 12, safeArea.Right), safeArea.Bottom);
        Dialogs.Margin = new Thickness(safeArea.Left, safeArea.Top, safeArea.Right, 0); Dialogs.BottomSafeArea = safeArea.Bottom;
        toast.Margin = new Thickness(16 + safeArea.Left, 0, 16 + safeArea.Right, 18 + safeArea.Bottom);
    }

    private void Refresh()
    {
        var changed = !ReferenceEquals(pageHost.Child,CurrentPage);
        pageHost.Child = CurrentPage;
        if(changed) QueuePageFocus();
        RefreshNavigation(); RefreshInteraction(); Changed?.Invoke();
    }
    private void RefreshNavigation()
    {
        var sidebar = Wide && IsNavigationVisible;
        if (Wide && !ReferenceEquals(navigation.Child, sidebarScroll)) { navigation.Child = null; sidebarScroll.Content = navigationContent; navigation.Child = sidebarScroll; }
        else if (!Wide && !ReferenceEquals(navigation.Child, navigationContent)) { navigation.Child = null; sidebarScroll.Content = null; navigation.Child = navigationContent; }
        Grid.SetColumn(pageHost, sidebar ? 1 : 0); Grid.SetColumnSpan(pageHost, sidebar ? 1 : 2); Grid.SetColumn(navigation, 0); Grid.SetColumnSpan(navigation, sidebar ? 1 : 2); Grid.SetRow(navigation, Wide ? 0 : 1);
        navigation.IsVisible = IsNavigationVisible; navigation.Width = Wide ? Expanded ? 220 : 84 : double.NaN;
        navigation.Background = MobileVisuals.Brush(Wide ? "#FAFFFFFF" : "#FAFBFD"); navigation.BorderThickness = Wide ? new(0, 0, 1, 0) : new(0);
        // Render the phone separator inside the fixed 74px bar, preserving its
        // original 4px padding and 70px buttons without consuming safe-area pixels.
        navigation.BoxShadow = Wide ? default : new(new BoxShadow { IsInset = true, OffsetY = 1, Color = ((ISolidColorBrush)MobileVisuals.Divider).Color });
        navigationContent.Spacing = 0; navigationButtons.Columns = Wide ? 1 : 3; navigationButtons.Rows = Wide ? 3 : 1;
        brand.IsVisible = settings.IsVisible = Wide; recents.IsVisible = Expanded && recents.Children.Count > 0;
        var mark = MobileVisuals.Text("影", 16, Brushes.White, FontWeight.ExtraBold); mark.TextAlignment = TextAlignment.Center;
        var symbol = new Border { Child = mark, Width = Expanded ? 48 : 44, Height = Expanded ? 48 : 44, CornerRadius = new(13), Background = MobileVisuals.Primary };
        var brandName = MobileVisuals.Text("轻影", Expanded ? 16 : 11.52, weight: FontWeight.Bold);
        brand.Margin = Expanded ? new(4, 0, 4, 30) : new(0, 0, 0, 24);
        brand.HorizontalContentAlignment = Expanded ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        if (Expanded)
        {
            var brandContent = new Grid { ColumnDefinitions = new("48,*"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 2, RowSpacing = 2 };
            Grid.SetRowSpan(symbol, 2); brandContent.Children.Add(symbol); Grid.SetColumn(brandName, 1); brandContent.Children.Add(brandName);
            var subtitle = MobileVisuals.Text("Litograph", 10.24, MobileVisuals.Muted); Grid.SetColumn(subtitle, 1); Grid.SetRow(subtitle, 1); brandContent.Children.Add(subtitle); brand.Content = brandContent;
        }
        else { brandName.TextAlignment = TextAlignment.Center; brand.Content = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center, Children = { symbol, brandName } }; }
        foreach (var (section, button) in tabs)
        {
            var active = ActiveNavigation == (MobileNavigationItem)section || !Wide && section == MobileSection.Profile && ActiveNavigation == MobileNavigationItem.Settings;
            PresentNavigationButton(button, Label(section), section switch { MobileSection.Create => "image-square", MobileSection.Templates => Wide ? "grid-four" : "squares-four", _ => "user" }, active);
        }
        PresentNavigationButton(settings, "设置", "sliders-horizontal", ActiveNavigation == MobileNavigationItem.Settings);
        ApplySafeArea(safeArea);
    }
    private void PresentNavigationButton(Button button, string label, string icon, bool active)
    {
        var color = active ? MobileVisuals.Primary : MobileVisuals.Brush(Wide ? "#7B8798" : "#697586");
        var content = new StackPanel { Orientation = Wide && Expanded ? Orientation.Horizontal : Orientation.Vertical, Spacing = Wide ? Expanded ? 10 : 4 : 2, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new Border { Child = MobileVisuals.Icon(icon, Wide ? 24 : 30, color, !Wide && !active ? "light" : "regular"), Width = Wide ? 34 : 50, Height = Wide ? 34 : 38, CornerRadius = new(Wide ? 11 : 0), Background = Wide && !Expanded && active ? MobileVisuals.Brush("#EAF2FF") : Brushes.Transparent });
        var text = MobileVisuals.Text(label, Wide && Expanded ? 12.8 : 11.52, color, active ? FontWeight.Bold : FontWeight.SemiBold); text.HorizontalAlignment = Wide && Expanded ? HorizontalAlignment.Left : HorizontalAlignment.Center; content.Children.Add(text);
        button.Content = content; button.MinHeight = Wide ? Expanded ? 50 : 64 : 70; button.Margin = Wide ? new(0, 0, 0, 6) : new(0); button.CornerRadius = new(Wide ? 14 : 0);
        button.Padding = Wide ? Expanded ? new(10, 7) : new(4, 6) : new(8, 4, 8, 3); button.HorizontalContentAlignment = Wide && Expanded ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        button.Background = active && Wide && Expanded ? MobileVisuals.Brush("#EAF2FF") : Brushes.Transparent;
        AutomationProperties.SetHelpText(button, active ? "当前页面" : "切换页面");
    }
    public void SetRecentSessions(IReadOnlyList<WMWorkspaceSession> sessions)
    {
        if (disposed) return; recents.Children.Clear();
        var visible = sessions.Where(item => item.Mode != WMWorkspaceMode.TemplateDesign).Take(3).ToArray();
        if (visible.Length > 0)
        {
            recents.Children.Add(new Border { Height = 1, Background = MobileVisuals.Divider, Margin = new(0, 0, 0, 13) });
            var title = MobileVisuals.Text("最近会话", 10.24, MobileVisuals.Muted, FontWeight.Bold); title.Margin = new(8, 0, 8, 5); recents.Children.Add(title);
            foreach (var session in visible)
            {
                var label = session.MediaCatalog.FirstOrDefault()?.DisplayName ?? session.Media.FirstOrDefault()?.DisplayName ?? "未命名会话";
                var button = MobileApplicationForms.Action("打开最近会话 " + label, ""); AutomationProperties.SetAutomationId(button, "recent-session-" + session.Id); ToolTip.SetTip(button, label);
                var content = new Grid { ColumnDefinitions = new("22,*"), ColumnSpacing = 8 }; content.Children.Add(MobileVisuals.Icon("image", 18, MobileVisuals.Muted));
                var text = MobileVisuals.Text(label, 10.88, MobileVisuals.Muted); text.TextTrimming = TextTrimming.CharacterEllipsis; Grid.SetColumn(text, 1); content.Children.Add(text);
                button.Content = content; button.MinHeight = 40; button.Padding = new(8, 6); button.HorizontalContentAlignment = HorizontalAlignment.Stretch; button.Click += (_, _) => { if (!disposed && !navigating && Dialogs.Count == 0) RecentSessionRequested?.Invoke(session.Id); }; recents.Children.Add(button);
            }
        }
        RefreshNavigation();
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
