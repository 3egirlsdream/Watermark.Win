using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Styling;
using Watermark.Razor.Workspace;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>The four existing desktop settings cards, using the shared application services.</summary>
public sealed class PreferencesControls : Grid, IDisposable, IAsyncDisposable
{
    private readonly IWMAccountService accounts;
    private readonly IWMAppSettingsService settings;
    private readonly IWMCacheMaintenanceService cache;
    private readonly IWMAppUpdateService updates;
    private readonly IWMExternalActionService external;
    private readonly Func<string, string, Task<bool>> confirm;
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<Task> operations = [];
    private CancellationTokenSource? loadCancellation;
    private long loadVersion;
    private TopLevel? viewport;
    private readonly Grid cards = new() { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 16, RowSpacing = 16, MaxWidth = 1060, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top };
    private readonly StackPanel accountBody = new();
    private readonly StackPanel storageBody = new();
    private readonly Dictionary<WMCacheArea, (Button Button, TextBlock Size)> cacheRows = [];
    private readonly StackPanel versionBody = new();
    private readonly CheckBox enhancedExif = new() { Padding = new Thickness(16, 14), VerticalContentAlignment = VerticalAlignment.Center, Classes = { "settings-checkbox" } };
    private readonly NumericUpDown threads = new() { Minimum = 1, Maximum = 1, Value = 1, Increment = 1, ShowButtonSpinner = false, Width = 28, MinWidth = 0, Height = 22, MinHeight = 22, Padding = new(0), BorderThickness = new(0), Background = Brushes.Transparent, Foreground = Brush("#1769D2"), FontSize = 10, FontWeight = (FontWeight)720, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Slider threadSlider = new() { Minimum = 1, Maximum = 1, Value = 1, TickFrequency = 1, SmallChange = 1, LargeChange = 1, IsSnapToTickEnabled = true, Height = 16, MinHeight = 0, Classes = { "settings-slider" } };
    private readonly TextBlock threadLimit = Label("", 10, "#1769D2");
    private readonly TextBlock loading = Label("正在加载设置…", 16, "#8190A3");
    private readonly StackPanel loadingPanel = new() { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Control loadingSpinner = Spinner(28, 3);
    private readonly Control savingSpinner = Spinner(16, 2);
    private readonly StackPanel savingState = new() { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly Button retry;
    private readonly Button save;
    private WMAppSettingsState? draft;
    private long cacheRevision;
    private bool saving;
    private TaskCompletionSource? saveCompletion;
    private bool cacheBusy;
    private bool syncingThreads;
    private bool disposed;
    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public Task PendingAction { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public event Action<string, bool>? Notice;
    public event Func<NativeAccountMode, Task>? OpenAccount;
    public event Func<Task>? OpenMembership;
    public event Func<Task>? OpenResources;
    public event Func<WMCacheArea, Task>? CacheCleared;

    public PreferencesControls(IWMAccountService accounts, IWMAppSettingsService settings, IWMCacheMaintenanceService cache,
        IWMAppUpdateService updates, IWMExternalActionService external, Func<string, string, Task<bool>> confirm)
    {
        this.accounts = accounts; this.settings = settings; this.cache = cache; this.updates = updates; this.external = external; this.confirm = confirm;
        threads.Resources["TextControlThemeMinHeight"] = 22d;
        threads.Resources["TextControlThemeMinWidth"] = 0d;
        threadSlider.FocusAdorner = KeyboardOutline(() => new CornerRadius(4));
        UseLayoutRounding = false;
        global::Avalonia.Controls.Documents.TextElement.SetFontFamily(this, Font);
        RowDefinitions = new RowDefinitions("Auto,*"); Background = Brush("#F7F8FA");
        var heading = new Grid { Margin = new Thickness(26, 22, 26, 18), ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12 };
        var headingCopy = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left }; headingCopy.Children.Add(Eyebrow("PREFERENCES"));
        var headingTitle = Label("设置", 21, "#263244", 700);
        headingTitle.LineHeight = 25.2; headingTitle.LetterSpacing = -.42; headingTitle.Margin = new(0, 3, 0, 0);
        headingCopy.Children.Add(headingTitle);
        var description = Label("账号、处理性能、本地资源与版本维护。", 11, "#778397"); description.Margin = new(0, 5, 0, 0); headingCopy.Children.Add(description); heading.Children.Add(headingCopy);
        savingState.Children.Add(savingSpinner); savingState.Children.Add(Label("正在保存", 10, "#6F7C8E")); Grid.SetColumn(savingState, 1); heading.Children.Add(savingState);
        AutomationProperties.SetAutomationId(savingState, "settings-saving-state");
        var pageHeader = new Border { Child = heading, Background = Brushes.White, BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(0, 0, 0, 1) };
        Children.Add(pageHeader);
        AutomationProperties.SetAutomationId(pageHeader, "settings-heading");
        var body = new Grid { Margin = new Thickness(24, 22, 24, 34) }; body.Children.Add(cards);
        loading.HorizontalAlignment = HorizontalAlignment.Center; loading.VerticalAlignment = VerticalAlignment.Center;
        retry = Command("重新加载设置", "arrows-clockwise", LoadAsync); retry.IsVisible = false;
        loadingPanel.Children.Add(loadingSpinner); loadingPanel.Children.Add(loading); loadingPanel.Children.Add(retry);
        var scroll = new ScrollViewer { Content = body, Padding = default, AllowAutoHide = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        scroll.Styles.Add(new Style(selector => selector.OfType<ScrollBar>())
        {
            Setters = { new Setter(WidthProperty, 11d), new Setter(MinWidthProperty, 0d), new Setter(MaxWidthProperty, 11d) }
        });
        AutomationProperties.SetAutomationId(scroll, "settings-scroll");
        var content = new Grid { Children = { scroll, loadingPanel } }; Grid.SetRow(content, 1); Children.Add(content);
        AutomationProperties.SetAutomationId(cards, "desktop-settings-cards");
        cards.Children.Add(Card("ACCOUNT", "账号与会员", "user", accountBody));
        var processing = new StackPanel();
        var enhancedCopy = new StackPanel { Spacing = 2 };
        enhancedCopy.Children.Add(Label("增强 EXIF 解析", 11, "#263244", 700));
        enhancedCopy.Children.Add(Label("尝试读取厂商扩展元数据", 9, "#8A95A5"));
        enhancedExif.Content = enhancedCopy;
        var switchRow = new Border { Child = enhancedExif, BorderBrush = Brush("#EDF0F3"), BorderThickness = new(0, 0, 0, 1) };
        processing.Children.Add(switchRow);
        AutomationProperties.SetAutomationId(switchRow, "settings-exif-row");
        var range = new StackPanel { Margin = new Thickness(16, 14), Spacing = 12 };
        var rangeHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        var rangeCopy = new StackPanel { Spacing = 2 }; rangeCopy.Children.Add(Label("最大处理线程", 11, "#263244", 700)); rangeCopy.Children.Add(Label("建议为处理器核心数减一", 9, "#8A95A5")); rangeHeader.Children.Add(rangeCopy);
        var values = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; values.Children.Add(threads); values.Children.Add(threadLimit); threadLimit.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(values, 1); rangeHeader.Children.Add(values);
        range.Children.Add(rangeHeader); range.Children.Add(threadSlider);
        var rangeRow = new Border { Child = range, BorderBrush = Brush("#EDF0F3"), BorderThickness = new(0, 0, 0, 1) };
        processing.Children.Add(rangeRow);
        AutomationProperties.SetAutomationId(rangeRow, "settings-thread-row");
        AutomationProperties.SetName(threads, "最大处理线程"); AutomationProperties.SetName(threadSlider, "最大处理线程滑条"); AutomationProperties.SetName(enhancedExif, "增强 EXIF 解析");
        save = Command("保存处理设置", "floppy-disk", SaveAsync); save.Background = Brush("#1769D2"); save.Foreground = Brushes.White; save.HorizontalAlignment = HorizontalAlignment.Right; save.Margin = new Thickness(14, 12); save.Height = 32; save.Padding = new(13, 0); save.BorderThickness = default; save.CornerRadius = new(6); processing.Children.Add(save);
        var processingCard = Card("PROCESSING", "处理设置", "sliders-horizontal", processing); Grid.SetColumn(processingCard, 1); cards.Children.Add(processingCard);
        var storage = Card("STORAGE", "资源与缓存", "database", storageBody); Grid.SetRow(storage, 1); cards.Children.Add(storage);
        var version = Card("VERSION", "版本与帮助", "arrows-clockwise", versionBody); Grid.SetRow(version, 1); Grid.SetColumn(version, 1); cards.Children.Add(version);
        threads.ValueChanged += (_, _) => SyncThreads(true); threadSlider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) SyncThreads(false); };
        accounts.Changed += AccountChanged; updates.Changed += UpdatesChanged; SizeChanged += (_, _) => ResizeCards();
        AttachedToVisualTree += (_, _) => { viewport = TopLevel.GetTopLevel(this); if (viewport is not null) viewport.SizeChanged += ViewportChanged; ResizeCards(); };
        DetachedFromVisualTree += (_, _) => { DetachViewport(); Deactivate(); };
        RenderAccount(); BuildStorage(); RenderVersion(); cards.IsVisible = false;
    }
    public Task LoadAsync()
    {
        if (disposed) return Task.CompletedTask;
        loadCancellation?.Cancel(); var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); loadCancellation = cancellation;
        PendingLoad = LoadCoreAsync(++loadVersion, cancellation); Track(PendingLoad); return PendingLoad;
    }
    private async Task LoadCoreAsync(long intent, CancellationTokenSource cancellation)
    {
        loadingPanel.IsVisible = loadingSpinner.IsVisible = true; retry.IsVisible = false; loading.Text = "正在加载设置…"; cards.IsVisible = false;
        loadingSpinner.Classes.Add("diagnostic-spinner");
        savingSpinner.Classes.Set("diagnostic-spinner", saving);
        try
        {
            // Re-entering while a save is pending must read its committed result.
            if (saveCompletion is { } pendingSave) await pendingSave.Task.WaitAsync(cancellation.Token);
            var loaded = await settings.LoadAsync(cancellation.Token); cancellation.Token.ThrowIfCancellationRequested();
            var measuredRevision = cacheRevision;
            var summary = await cache.MeasureAsync(cancellation.Token);
            if (disposed || cancellation.IsCancellationRequested || intent != loadVersion) return;
            draft = loaded; syncingThreads = true;
            enhancedExif.IsChecked = loaded.EnhancedExif; threads.Maximum = loaded.MaximumAllowedThreads; threadSlider.Maximum = loaded.MaximumAllowedThreads;
            threads.Value = loaded.MaximumThreads; threadSlider.Value = loaded.MaximumThreads; threadLimit.Text = "/ " + loaded.MaximumAllowedThreads;
            syncingThreads = false; cards.IsVisible = true; RenderAccount(); RenderVersion();
            if (measuredRevision == cacheRevision) UpdateCacheSummary(summary);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!disposed && intent == loadVersion) { Report(ex.Message, true); cards.IsVisible = draft is not null; loading.Text = "设置加载失败，请重试。"; loadingSpinner.IsVisible = false; retry.IsVisible = draft is null; }
        }
        finally
        {
            if (!disposed && intent == loadVersion)
            {
                loadingPanel.IsVisible = retry.IsVisible;
                loadingSpinner.Classes.Remove("diagnostic-spinner");
            }
            if (ReferenceEquals(loadCancellation, cancellation)) loadCancellation = null;
            cancellation.Dispose();
        }
    }
    public void Deactivate()
    {
        loadVersion++;
        loadCancellation?.Cancel();
        loadCancellation = null;
        loadingPanel.IsVisible = false;
        loadingSpinner.Classes.Remove("diagnostic-spinner");
        savingSpinner.Classes.Remove("diagnostic-spinner");
    }
    private void ViewportChanged(object? sender, SizeChangedEventArgs e) => ResizeCards();
    private void DetachViewport() { if (viewport is not null) viewport.SizeChanged -= ViewportChanged; viewport = null; }
    private void SyncThreads(bool fromNumber)
    {
        if (syncingThreads) return; syncingThreads = true;
        var value = Math.Clamp((int)Math.Round(fromNumber ? (double)(threads.Value ?? 1) : threadSlider.Value), 1, Math.Max(1, draft?.MaximumAllowedThreads ?? 1));
        threads.Value = value; threadSlider.Value = value; syncingThreads = false;
    }
    private async Task SaveAsync()
    {
        if (saving || draft is null || disposed) return; saving = true; saveCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously); savingState.IsVisible = true; save.IsEnabled = false;
        savingSpinner.Classes.Add("diagnostic-spinner");
        try { draft = await settings.UpdateAsync(enhancedExif.IsChecked == true, (int)(threads.Value ?? 1), lifetime.Token); Report("设置已保存。"); }
        finally
        {
            saving = false;
            savingSpinner.Classes.Remove("diagnostic-spinner");
            if (!disposed) { save.IsEnabled = true; savingState.IsVisible = false; }
            saveCompletion.TrySetResult();
        }
    }
    private void AccountChanged() => Dispatcher.UIThread.Post(() => { if (!disposed) RenderAccount(); });
    private void UpdatesChanged() => Dispatcher.UIThread.Post(() => { if (!disposed) RenderVersion(); });
    private void RenderAccount()
    {
        accountBody.Children.Clear(); var state = accounts.State;
        if (state.IsAuthenticated)
        {
            var summary = new Grid { ColumnDefinitions = new("34,*"), ColumnSpacing = 10, Margin = new Thickness(16, 13) };
            var initial = Label(state.DisplayName.FirstOrDefault().ToString(), 12, "#FFFFFF", 760);
            initial.HorizontalAlignment = HorizontalAlignment.Center;
            initial.VerticalAlignment = VerticalAlignment.Center;
            summary.Children.Add(new Border { Child = initial, Width = 34, Height = 34, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(17), Background = Brush("#1769D2") });
            var copy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center }; var name = Label(state.DisplayName, 12, "#263244"); name.FontWeight = FontWeight.Bold; name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis; copy.Children.Add(name);
            var user = Label($"{state.UserName} · {(state.IsVip ? "会员" : "免费版")}", 10, "#8792A3"); user.TextWrapping = TextWrapping.NoWrap; user.TextTrimming = TextTrimming.CharacterEllipsis; copy.Children.Add(user); Grid.SetColumn(copy, 1); summary.Children.Add(copy);
            accountBody.Children.Add(new Border { Child = summary, Background = Brush("#F8F9FB"), BorderBrush = Brush("#E8EBEF"), BorderThickness = new(0, 0, 0, 1) });
            accountBody.Children.Add(Row("会员与权益", "caret-right", () => OpenMembership?.Invoke() ?? Task.CompletedTask));
            accountBody.Children.Add(Row("修改密码", "caret-right", () => OpenAccount?.Invoke(NativeAccountMode.ChangePassword) ?? Task.CompletedTask));
            accountBody.Children.Add(Row("切换账号", "sign-in", async () => { await accounts.SignOutAsync(); if (!disposed && OpenAccount is not null) await OpenAccount(NativeAccountMode.Login); }));
            var delete = Row("永久删除账号", "caret-right", () => OpenAccount?.Invoke(NativeAccountMode.Delete) ?? Task.CompletedTask); delete.Foreground = Brush("#A84437"); delete.BorderThickness = default; accountBody.Children.Add(delete);
        }
        else
        {
            var empty = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(16) };
            var glyph = new PhosphorIcon("user-circle") { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center };
            global::Avalonia.Controls.Documents.TextElement.SetForeground(glyph, Brush("#8792A3"));
            var hint = Label("登录后同步会员和模板权益。", 10, "#8792A3"); hint.VerticalAlignment = VerticalAlignment.Center;
            empty.Children.Add(glyph); empty.Children.Add(hint); accountBody.Children.Add(empty);
            var login = Row("登录或注册账号", "caret-right", () => OpenAccount?.Invoke(NativeAccountMode.Login) ?? Task.CompletedTask);
            MarkPrimary(login); login.BorderThickness = default; accountBody.Children.Add(login);
        }
    }
    private void BuildStorage()
    {
        storageBody.Children.Add(Row("图标与字体", "caret-right", () => OpenResources?.Invoke() ?? Task.CompletedTask));
        foreach (var (area, title, icon) in new[] { (WMCacheArea.Temporary, "清理临时缓存", "broom"), (WMCacheArea.MarketPreviews, "重置市场预览", "arrows-clockwise"), (WMCacheArea.LogoLibrary, "重置图标库", "arrows-clockwise") })
        {
            var button = Row(title, icon, () => ClearCacheAsync(area));
            var row = (Grid)button.Content!;
            var text = row.Children[0];
            row.Children.RemoveAt(0);
            var size = Label(FormatBytes(0), 9, "#98A2B3");
            size.LineHeight = 12;
            size.Margin = new Thickness(0, 1.5, 0, 0);
            size.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Insert(0, new StackPanel
            {
                Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 8.2,
                Children = { text, size }
            });
            if (area == WMCacheArea.LogoLibrary) button.BorderThickness = default;
            storageBody.Children.Add(button);
            cacheRows.Add(area, (button, size));
        }
    }
    private void UpdateCacheSummary(WMCacheSummary summary)
    {
        cacheRows[WMCacheArea.Temporary].Size.Text = FormatBytes(summary.TemporaryBytes);
        cacheRows[WMCacheArea.MarketPreviews].Size.Text = FormatBytes(summary.MarketPreviewBytes);
        cacheRows[WMCacheArea.LogoLibrary].Size.Text = FormatBytes(summary.LogoBytes);
    }
    private async Task ClearCacheAsync(WMCacheArea area)
    {
        if (cacheBusy || disposed) return;
        cacheBusy = true;
        var started = false;
        try
        {
            if (area is WMCacheArea.MarketPreviews or WMCacheArea.LogoLibrary && !await confirm("确认重置", area == WMCacheArea.LogoLibrary ? "将删除个人导入图标并重新下载内置图标，是否继续？" : "将删除市场预览缓存，是否继续？")) return;
            if (disposed) return;
            started = true;
            foreach (var row in cacheRows.Values) row.Button.IsEnabled = false;
            var result = await cache.ClearAsync(area, lifetime.Token);
            if (disposed) return;
            cacheRevision++;
            UpdateCacheSummary(result.Summary);
            if (result.Succeeded && CacheCleared is not null) await CacheCleared(area);
            Report(result.Message, !result.Succeeded);
        }
        finally
        {
            cacheBusy = false;
            if (started && !disposed)
                foreach (var row in cacheRows.Values) row.Button.IsEnabled = true;
        }
    }
    private void RenderVersion()
    {
        versionBody.Children.Clear(); var state = updates.State;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(16, 0), ColumnSpacing = 12 };
        var copy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(Label("轻影 " + state.CurrentVersion, 12, "#475467", 700)); copy.Children.Add(Label(state.Message ?? "当前桌面版本", 10, "#8792A3")); row.Children.Add(copy);
        var check = Command("检查更新", null, async () => { var result = await updates.CheckAsync(lifetime.Token); Report(result.Message ?? "检查完成。", result.HasError); });
        check.FontSize = 10; check.FontWeight = (FontWeight)720; check.Padding = new(10, 6); check.MinHeight = 0; check.MinWidth = 0; check.Height = 27; check.CornerRadius = new(5); check.BorderThickness = default;
        check.VerticalAlignment = VerticalAlignment.Center; check.IsEnabled = !state.IsChecking && !state.IsDownloading;
        check.Background = Brush("#EDF4FD"); check.Foreground = Brush("#1769D2"); Grid.SetColumn(check, 1); row.Children.Add(check);
        var version = new Border { Height = 42, Child = row, BorderBrush = Brush("#EDF0F3"), BorderThickness = new(0, 0, 0, 1) };
        AutomationProperties.SetAutomationId(version, "settings-version-row");
        versionBody.Children.Add(version);
        if (state.UpdateAvailable) { var start = Row("获取版本 " + state.AvailableVersion, "arrow-square-out", async () => { var result = await updates.StartUpdateAsync(lifetime.Token); Report(result.Message, !result.Succeeded); }); start.IsEnabled = !state.IsDownloading; MarkPrimary(start); versionBody.Children.Add(start); }
        versionBody.Children.Add(Row("用户协议", "arrow-square-out", () => external.OpenUrlAsync("https://thankful.top/protocol")));
        versionBody.Children.Add(Row("隐私协议", "arrow-square-out", () => external.OpenUrlAsync("https://thankful.top/private")));
        versionBody.Children.Add(Row("交流群：836325187", "copy", async () => { await external.CopyTextAsync("836325187"); Report("群号已复制。"); }));
        var revoke = Row("撤回本地隐私授权", "shield-slash", async () => { if (!await confirm("撤回隐私授权", "将退出本机账号，下次进入移动端时需要重新确认隐私协议。继续吗？") || disposed) return; await settings.RevokePrivacyConsentAsync(lifetime.Token); Report("本地隐私授权已撤回。"); }); revoke.Foreground = Brush("#A84437"); revoke.BorderThickness = default; versionBody.Children.Add(revoke);
    }
    private static void MarkPrimary(Button button)
    {
        button.Background = Brush("#EDF4FD"); button.Foreground = Brush("#1769D2");
        button.FontWeight = (FontWeight)720;
    }
    private Button Row(string label, string icon, Func<Task> action)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        row.Children.Add(new NativeCssTextBlock { Text = label, LineHeight = 16.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        var glyph = new PhosphorIcon(icon) { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(glyph, 1); row.Children.Add(glyph);
        var button = Command(label, null, action); button.Classes.Add("settings-action"); button.Content = row; button.Height = 42; button.Padding = new Thickness(16, 0); button.HorizontalContentAlignment = HorizontalAlignment.Stretch; button.Background = Brushes.White; button.Foreground = Brush("#475467"); button.CornerRadius = new CornerRadius(0); button.BorderBrush = Brush("#EDF0F3"); button.BorderThickness = new Thickness(0, 0, 0, 1); return button;
    }
    private Button Command(string label, string? icon, Func<Task> action)
    {
        var body = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null) body.Children.Add(new PhosphorIcon(icon) { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center }); body.Children.Add(new NativeCssTextBlock { Text = label, LineHeight = icon is null ? 15 : 16.5, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = body, FontSize = 11, VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, Classes = { "color-action", "settings-command" } };
        button.FocusAdorner = KeyboardOutline(() => button.CornerRadius);
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => { if (disposed) return; PendingAction = RunActionAsync(action); Track(PendingAction); }; return button;
    }
    private static FuncTemplate<Control> KeyboardOutline(Func<CornerRadius> cornerRadius) => new(() =>
    {
        var outline = new Border
        {
            Name = "SettingsFocusOutline", CornerRadius = cornerRadius(), IsHitTestVisible = false,
            BorderThickness = new(1), BorderBrush = Brush("#101010"), Margin = new(-1)
        };
        outline.SetValue(AdornerLayer.IsClipEnabledProperty, false);
        return outline;
    });
    private async Task RunActionAsync(Func<Task> action) { try { await action(); } catch (OperationCanceledException) when (disposed) { } catch (Exception ex) { Report(ex.Message, true); } }
    private void Track(Task operation) { operations.Add(operation); _ = ObserveAsync(operation); }
    private async Task ObserveAsync(Task operation) { try { await operation; } catch { } finally { operations.Remove(operation); } }
    private static Border Card(string eyebrow, string title, string icon, StackPanel body)
    {
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(16, 14) };
        var glyph = new Border { Child = new PhosphorIcon(icon) { Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, Width = 32, Height = 32, CornerRadius = new CornerRadius(7), Background = Brush("#EDF4FD") }; global::Avalonia.Controls.Documents.TextElement.SetForeground(glyph, Brush("#1769D2")); header.Children.Add(glyph);
        var copy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center }; copy.Children.Add(Eyebrow(eyebrow)); copy.Children.Add(Label(title, 14, "#263244", 700)); header.Children.Add(copy);
        var content = new StackPanel(); content.Children.Add(header); content.Children.Add(new Border { Height = 1, Background = Brush("#E8EBEF") }); content.Children.Add(body);
        AutomationProperties.SetAutomationId(header, "settings-card-header-" + eyebrow.ToLowerInvariant());
        var card = new Border { Child = new Border { Child = content, CornerRadius = new(9), ClipToBounds = true }, Background = Brushes.White, CornerRadius = new CornerRadius(10), BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top,
            BoxShadow = new(new BoxShadow { OffsetY = 3, Blur = 10, Color = Color.Parse("#0A1F2937") }) };
        AutomationProperties.SetAutomationId(card, "settings-card-" + eyebrow.ToLowerInvariant());
        return card;
    }
    private void ResizeCards()
    {
        var oneColumn = (viewport?.ClientSize.Width ?? Bounds.Width) <= 980;
        if (cards.ColumnDefinitions.Count == (oneColumn ? 1 : 2)) return;
        cards.ColumnDefinitions = new ColumnDefinitions(oneColumn ? "*" : "*,*"); cards.RowDefinitions = new RowDefinitions(oneColumn ? "Auto,Auto,Auto,Auto" : "Auto,Auto"); cards.MaxWidth = oneColumn ? 680 : 1060;
        for (var i = 0; i < cards.Children.Count; i++) { Grid.SetColumn(cards.Children[i], oneColumn ? 0 : i % 2); Grid.SetRow(cards.Children[i], oneColumn ? i : i / 2); }
    }
    private void Report(string message, bool error = false) { if (!disposed) Notice?.Invoke(message, error); }
    private static string FormatBytes(long value) => value < 1024 * 1024 ? $"{value / 1024d:0.#} KB" : $"{value / 1024d / 1024d:0.#} MB";
    private static readonly FontFamily Font = new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    private static TextBlock Label(string text, double size, string color, int weight = 400) => new NativeCssTextBlock
    {
        Text = text, FontSize = size, LineHeight = size * 1.5, FontWeight = (FontWeight)weight,
        FontFamily = weight == 400 ? Font : NativeCssSystemFonts.Resolve(Font, (FontWeight)weight),
        Foreground = Brush(color), TextWrapping = TextWrapping.Wrap
    };
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private static Border Eyebrow(string text)
    {
        var label = Label(text, 9, "#8B96A6", 780);
        label.LetterSpacing = 1.08; label.VerticalAlignment = VerticalAlignment.Center; label.Margin = new(0, 4, 0, 0);
        return new Border { Height = 24, Child = label };
    }
    private static Control Spinner(double size, double stroke) => new global::Avalonia.Controls.Shapes.Path { Width = size, Height = size, Data = Geometry.Parse("M 17,1.5 A 15.5,15.5 0 1 1 1.5,17"), Stretch = Stretch.Uniform, Stroke = Brush("#8190A3"), StrokeThickness = stroke, RenderTransform = new RotateTransform(), RenderTransformOrigin = RelativePoint.Center };
    public void Dispose()
    {
        if (disposed) return; disposed = true; accounts.Changed -= AccountChanged; updates.Changed -= UpdatesChanged; DetachViewport(); Deactivate(); lifetime.Cancel(); PendingDisposal = DrainAsync();
    }
    private async Task DrainAsync() { await Task.WhenAll(operations.ToArray()); lifetime.Dispose(); }
    public async ValueTask DisposeAsync() { Dispose(); await PendingDisposal; }
}
