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
    private CancellationTokenSource? updateDownloadCancellation;
    private long loadVersion;
    private TopLevel? viewport;
    private readonly Grid cards = new() { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 18, RowSpacing = 18, MaxWidth = 1060, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top };
    private readonly StackPanel accountBody = new();
    private readonly StackPanel storageBody = new();
    private readonly Dictionary<WMCacheArea, (Button Button, TextBlock Size)> cacheRows = [];
    private readonly StackPanel versionBody = new();
    private readonly TextBlock versionCaption = Label("", 13.5, "#1D1D1F", 600);
    private readonly TextBlock versionMessage = Label("", 11.5, "#737A86");
    private readonly NativeCssTextBlock versionActionLabel = new() { LineHeight = 17, VerticalAlignment = VerticalAlignment.Center };
    private readonly ProgressBar versionProgress = new() { Maximum = 100, Height = 4, Foreground = StudioTheme.Accent };
    private readonly Button versionAction;
    private readonly Border versionRow;
    private readonly CheckBox enhancedExif = new() { Padding = new Thickness(18, 15), VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "settings-checkbox" } };
    private readonly NumericUpDown threads = new() { Minimum = 1, Maximum = 1, Value = 1, Increment = 1, ShowButtonSpinner = false, Width = 28, MinWidth = 0, Height = 22, MinHeight = 22, Padding = new(0), BorderThickness = new(0), Background = Brushes.Transparent, Foreground = StudioTheme.Accent, FontSize = 12, FontWeight = FontWeight.SemiBold, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { "settings-thread-input" } };
    private readonly Slider threadSlider = new() { Minimum = 1, Maximum = 1, Value = 1, TickFrequency = 1, SmallChange = 1, LargeChange = 1, IsSnapToTickEnabled = true, Height = 28, MinHeight = 0, ClipToBounds = false, Classes = { "settings-slider" } };
    private readonly TextBlock threadLimit = Label("", 11.5, "#737A86", 500);
    private readonly TextBlock loading = Label("正在加载设置…", 14, "#737A86", 500);
    private readonly StackPanel loadingPanel = new() { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Control loadingSpinner = Spinner(28, 3);
    private readonly Control savingSpinner = Spinner(15, 2);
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
        global::Avalonia.Controls.Documents.TextElement.SetFontFamily(this, StudioTheme.UiFont);
        RowDefinitions = new RowDefinitions("*"); Background = StudioTheme.WindowBackground;
        savingState.Children.Add(savingSpinner); savingState.Children.Add(Label("正在保存…", 12, "#59606B", 500));
        AutomationProperties.SetAutomationId(savingState, "settings-saving-state");
        var body = new Grid { Margin = new Thickness(28, 24, 28, 32) }; body.Children.Add(cards);
        loading.HorizontalAlignment = HorizontalAlignment.Center; loading.VerticalAlignment = VerticalAlignment.Center;
        retry = Command("重新加载设置", "arrows-clockwise", LoadAsync);
        retry.IsVisible = false;
        retry.Background = StudioTheme.CardSurface; retry.Foreground = StudioTheme.InkPrimary;
        retry.BorderBrush = StudioTheme.Border; retry.BorderThickness = new Thickness(1);
        retry.Height = 34; retry.Padding = new Thickness(14, 0); retry.CornerRadius = StudioTheme.RadiusInteraction;
        loadingPanel.Children.Add(loadingSpinner); loadingPanel.Children.Add(loading); loadingPanel.Children.Add(retry);
        var scroll = new ScrollViewer { Content = body, Padding = default, AllowAutoHide = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        scroll.Styles.Add(new Style(selector => selector.OfType<ScrollBar>())
        {
            Setters = { new Setter(WidthProperty, 11d), new Setter(MinWidthProperty, 0d), new Setter(MaxWidthProperty, 11d) }
        });
        AutomationProperties.SetAutomationId(scroll, "settings-scroll");
        var content = new Grid { Children = { scroll, loadingPanel } }; Children.Add(content);
        AutomationProperties.SetAutomationId(cards, "desktop-settings-cards");

        cards.Children.Add(Card("account", "账号与会员", "账号信息、权益与安全", "user", "#EBF2FE", "#2463D4", accountBody));

        var processing = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        var enhancedCopy = new StackPanel { Spacing = 3 };
        enhancedCopy.Children.Add(Label("增强 EXIF 解析", 13, "#1D1D1F", 500));
        enhancedCopy.Children.Add(Label("尝试读取相机厂商扩展元数据", 11.5, "#737A86"));
        enhancedExif.Content = enhancedCopy;
        var switchRow = new Border { Child = enhancedExif, BorderBrush = Brush("#F0F2F5"), BorderThickness = new(0, 0, 0, 1) };
        processing.Children.Add(switchRow);
        AutomationProperties.SetAutomationId(switchRow, "settings-exif-row");

        var range = new StackPanel { Margin = new Thickness(18, 16, 18, 12), Spacing = 10 };
        var rangeHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        var rangeCopy = new StackPanel { Spacing = 3 };
        rangeCopy.Children.Add(Label("最大处理线程", 13, "#1D1D1F", 500));
        rangeCopy.Children.Add(Label("建议为处理器核心数减一", 11.5, "#737A86"));
        rangeHeader.Children.Add(rangeCopy);
        threadLimit.VerticalAlignment = VerticalAlignment.Center;
        threadLimit.Margin = new Thickness(0, 0, 5, 0);
        var valuesContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
        valuesContent.Children.Add(threads);
        valuesContent.Children.Add(threadLimit);
        var valuesPill = new Border
        {
            Child = valuesContent,
            Background = Brush("#F3F5F9"),
            BorderBrush = Brush("#E3E6EC"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(3, 2, 6, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(valuesPill, 1);
        rangeHeader.Children.Add(valuesPill);
        range.Children.Add(rangeHeader);
        range.Children.Add(threadSlider);
        var rangeRow = new Border { Child = range };
        Grid.SetRow(rangeRow, 1);
        processing.Children.Add(rangeRow);
        AutomationProperties.SetAutomationId(rangeRow, "settings-thread-row");
        AutomationProperties.SetName(threads, "最大处理线程");
        AutomationProperties.SetName(threadSlider, "最大处理线程滑条");
        AutomationProperties.SetName(enhancedExif, "增强 EXIF 解析");

        save = Command("保存处理设置", "floppy-disk", SaveAsync);
        save.Classes.Add("settings-primary");
        save.Background = StudioTheme.Accent;
        save.Foreground = Brushes.White;
        save.FontSize = 12.5;
        save.FontWeight = FontWeight.SemiBold;
        save.Height = 34;
        save.Padding = new Thickness(16, 0);
        save.BorderThickness = default;
        save.CornerRadius = StudioTheme.RadiusInteraction;
        var saveRow = new Grid { ColumnDefinitions = new("*,Auto") };
        savingState.HorizontalAlignment = HorizontalAlignment.Left;
        saveRow.Children.Add(savingState);
        Grid.SetColumn(save, 1);
        saveRow.Children.Add(save);
        var saveFooter = new Border
        {
            Child = saveRow,
            Background = Brush("#FAFBFD"),
            BorderBrush = Brush("#EEF0F4"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(18, 12),
            VerticalAlignment = VerticalAlignment.Bottom
        };
        Grid.SetRow(saveFooter, 2);
        processing.Children.Add(saveFooter);

        var processingCard = Card("processing", "处理设置", "元数据解析与并发性能", "sliders-horizontal", "#F0EEFF", "#5B4CE6", processing);
        Grid.SetColumn(processingCard, 1);
        cards.Children.Add(processingCard);

        var storage = Card("storage", "资源与缓存", "本地素材与缓存维护", "database", "#E9F7F0", "#1F7A4D", storageBody);
        Grid.SetRow(storage, 1);
        cards.Children.Add(storage);

        versionAction = Command("检查更新", null, RunVersionActionAsync);
        versionRow = BuildVersionRow();
        BuildHelpRows();
        var version = Card("version", "版本与帮助", "版本更新与服务支持", "arrows-clockwise", "#F2F4F7", "#475467", versionBody);
        Grid.SetRow(version, 1);
        Grid.SetColumn(version, 1);
        cards.Children.Add(version);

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

    public void RevealVersion()
    {
        UpdateLayout();
        if (versionRow.IsEffectivelyVisible) versionRow.BringIntoView();
    }

    public void CancelUpdateDownload()
    {
        if (updateDownloadCancellation is not { IsCancellationRequested: false } cancellation) return;
        cancellation.Cancel();
        if (!disposed) RenderVersion();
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
            var summary = new Grid { ColumnDefinitions = new("40,*"), ColumnSpacing = 12 };
            var initial = Label(state.DisplayName.FirstOrDefault().ToString(), 15, "#FFFFFF", 600);
            initial.HorizontalAlignment = HorizontalAlignment.Center;
            initial.VerticalAlignment = VerticalAlignment.Center;
            var avatarBackground = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = [new GradientStop(Color.Parse("#3B7BF2"), 0), new GradientStop(Color.Parse("#2463D4"), 1)]
            };
            summary.Children.Add(new Border
            {
                Child = initial, Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(20), Background = avatarBackground
            });

            var copy = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            var name = Label(state.DisplayName, 14, "#1D1D1F", 600);
            name.TextWrapping = TextWrapping.NoWrap;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            copy.Children.Add(name);

            var meta = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            var user = Label(state.UserName ?? "", 12, "#59606B");
            user.TextWrapping = TextWrapping.NoWrap;
            user.TextTrimming = TextTrimming.CharacterEllipsis;
            user.VerticalAlignment = VerticalAlignment.Center;
            meta.Children.Add(user);

            var planBadge = new Border
            {
                Background = state.IsVip ? StudioTheme.AccentSoft : Brush("#EAECEF"),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 1.5),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Label(state.IsVip ? "会员" : "免费版", 11, state.IsVip ? "#2463D4" : "#4A505A", 500)
            };
            meta.Children.Add(planBadge);
            copy.Children.Add(meta);
            Grid.SetColumn(copy, 1);
            summary.Children.Add(copy);

            accountBody.Children.Add(new Border
            {
                Child = summary,
                Background = Brush("#F7F8FA"),
                BorderBrush = Brush("#ECEEF2"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 12),
                Margin = new Thickness(14, 14, 14, 6)
            });

            accountBody.Children.Add(Row("会员与权益", "caret-right", () => OpenMembership?.Invoke() ?? Task.CompletedTask));
            accountBody.Children.Add(Row("修改密码", "caret-right", () => OpenAccount?.Invoke(NativeAccountMode.ChangePassword) ?? Task.CompletedTask));
            var switchAccount = Row("切换账号", "sign-in", async () => { await accounts.SignOutAsync(); if (!disposed && OpenAccount is not null) await OpenAccount(NativeAccountMode.Login); });
            accountBody.Children.Add(switchAccount);

            var delete = Row("永久删除账号", "trash", () => OpenAccount?.Invoke(NativeAccountMode.Delete) ?? Task.CompletedTask);
            MarkDanger(delete);
            delete.BorderThickness = default;
            accountBody.Children.Add(delete);
        }
        else
        {
            var empty = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 10 };
            var glyph = new PhosphorIcon("user-circle") { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center };
            global::Avalonia.Controls.Documents.TextElement.SetForeground(glyph, StudioTheme.InkSubtle);
            var hint = Label(Watermark.Shared.Models.Global.StoreMembershipExpiry is not null ? (state.IsVip ? "App Store 会员已开通" : "基础版可直接使用，订阅可解锁会员权益。") : "登录后同步会员和模板权益。", 12.5, "#59606B");
            hint.VerticalAlignment = VerticalAlignment.Center;
            empty.Children.Add(glyph);
            Grid.SetColumn(hint, 1);
            empty.Children.Add(hint);
            accountBody.Children.Add(new Border
            {
                Child = empty,
                Background = Brush("#F7F8FA"),
                BorderBrush = Brush("#ECEEF2"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 13),
                Margin = new Thickness(14, 14, 14, 8)
            });
            if (Watermark.Shared.Models.Global.StoreMembershipExpiry is not null)
                accountBody.Children.Add(Row("会员与权益", "caret-right", () => OpenMembership?.Invoke() ?? Task.CompletedTask));
            var login = Row("登录或注册账号", "caret-right", () => OpenAccount?.Invoke(NativeAccountMode.Login) ?? Task.CompletedTask);
            MarkPrimary(login);
            login.BorderThickness = default;
            accountBody.Children.Add(login);
        }
    }

    private void BuildStorage()
    {
        storageBody.Children.Add(Row("图标与字体", "caret-right", () => OpenResources?.Invoke() ?? Task.CompletedTask));
        foreach (var (area, title, icon) in new[]
        {
            (WMCacheArea.Temporary, "清理临时缓存", "broom"),
            (WMCacheArea.MarketPreviews, "重置市场预览", "arrows-clockwise"),
            (WMCacheArea.LogoLibrary, "重置图标库", "arrows-clockwise")
        })
        {
            var button = Row(title, icon, () => ClearCacheAsync(area));
            var row = (Grid)button.Content!;
            var glyph = row.Children[1];
            row.Children.RemoveAt(1);
            var size = Label(FormatBytes(0), 11, "#59606B", 500);
            size.LineHeight = 14;
            size.TextWrapping = TextWrapping.NoWrap;
            size.VerticalAlignment = VerticalAlignment.Center;
            var badge = new Border
            {
                Child = size,
                Background = Brush("#F3F4F6"),
                BorderBrush = Brush("#E8EBF0"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            var trailing = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 10,
                Children = { badge, glyph }
            };
            Grid.SetColumn(trailing, 1);
            row.Children.Add(trailing);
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

    private Border BuildVersionRow()
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        var copy = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        versionMessage.TextWrapping = TextWrapping.Wrap;
        copy.Children.Add(versionCaption);
        copy.Children.Add(versionMessage);
        if (FontManager.Current.DefaultFontFamily == WindowsUiFont.Family)
            copy.Children.Add(Label("界面使用小米 MiSans 字体", 11.5, "#737A86"));
        row.Children.Add(copy);

        versionAction.Content = versionActionLabel;
        versionAction.Classes.Add("settings-pill");
        versionAction.FontSize = 12;
        versionAction.FontWeight = FontWeight.Medium;
        versionAction.Padding = new Thickness(12, 0);
        versionAction.MinHeight = 0;
        versionAction.MinWidth = 0;
        versionAction.Height = 30;
        versionAction.CornerRadius = new CornerRadius(7);
        versionAction.BorderThickness = default;
        versionAction.VerticalAlignment = VerticalAlignment.Center;
        versionAction.Background = StudioTheme.AccentSoft;
        versionAction.Foreground = StudioTheme.Accent;
        Grid.SetColumn(versionAction, 1);
        row.Children.Add(versionAction);
        AutomationProperties.SetAutomationId(versionAction, "settings-version-action");

        AutomationProperties.SetAutomationId(versionProgress, "settings-version-progress");
        AutomationProperties.SetName(versionProgress, "更新下载进度");
        var content = new StackPanel { Margin = new Thickness(18, 12), Spacing = 8, Children = { row, versionProgress } };
        var version = new Border { MinHeight = 60, Child = content, BorderBrush = Brush("#F0F2F5"), BorderThickness = new(0, 0, 0, 1) };
        AutomationProperties.SetAutomationId(version, "settings-version-row");
        versionBody.Children.Add(version);
        return version;
    }

    private void RenderVersion()
    {
        var state = updates.State;
        versionCaption.Text = (OperatingSystem.IsWindows() ? "Litograph " : "轻影 ") + state.CurrentVersion;
        var cancelling = updateDownloadCancellation?.IsCancellationRequested == true;
        versionMessage.Text = cancelling ? "正在取消下载…" : state.Message ?? "当前桌面版本";
        versionMessage.Foreground = state.HasError ? StudioTheme.Danger : Brush("#737A86");
        ToolTip.SetTip(versionMessage, state.IsDownloading ? null : state.ReleaseNotes);
        AutomationProperties.SetHelpText(versionMessage, state.IsDownloading ? null : state.ReleaseNotes);

        var label = state switch
        {
            { IsDownloading: true } when updateDownloadCancellation is not null && !cancelling => "取消下载",
            { IsDownloading: true } => "下载中…",
            { IsChecking: true } => "检查中…",
            { UpdateAvailable: true } => "立即更新",
            _ => "检查更新"
        };
        versionActionLabel.Text = label;
        AutomationProperties.SetName(versionAction, label);
        versionAction.IsEnabled = !state.IsChecking && !cancelling
            && (!state.IsDownloading || updateDownloadCancellation is not null);
        versionProgress.IsVisible = state.IsDownloading;
        versionProgress.Value = state.DownloadProgress;
        versionProgress.IsIndeterminate = state.IsDownloading && state.DownloadProgress == 0;
    }

    private async Task RunVersionActionAsync()
    {
        if (updateDownloadCancellation is not null)
        {
            CancelUpdateDownload();
            return;
        }

        var state = updates.State;
        if (state.IsChecking || state.IsDownloading) return;
        if (!state.UpdateAvailable)
        {
            await updates.CheckAsync(lifetime.Token);
            return;
        }

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        updateDownloadCancellation = cancellation;
        try { await updates.StartUpdateAsync(cancellation.Token); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            updateDownloadCancellation = null;
            if (!disposed) RenderVersion();
        }
    }

    private void BuildHelpRows()
    {
        versionBody.Children.Add(Row("用户协议", "arrow-square-out", () => external.OpenUrlAsync("https://thankful.top/protocol")));
        versionBody.Children.Add(Row("隐私协议", "arrow-square-out", () => external.OpenUrlAsync("https://thankful.top/private")));
        versionBody.Children.Add(Row("交流群：836325187", "copy", async () => { await external.CopyTextAsync("836325187"); Report("群号已复制。"); }));

        var revoke = Row("撤回本地隐私授权", "shield-slash", async () => { if (!await confirm("撤回隐私授权", "将退出本机账号，下次进入移动端时需要重新确认隐私协议。继续吗？") || disposed) return; await settings.RevokePrivacyConsentAsync(lifetime.Token); Report("本地隐私授权已撤回。"); });
        MarkDanger(revoke);
        revoke.BorderThickness = default;
        versionBody.Children.Add(revoke);
    }

    private static void MarkPrimary(Button button)
    {
        button.Classes.Add("settings-action-primary");
        button.Background = StudioTheme.AccentSoft;
        button.Foreground = StudioTheme.Accent;
        button.FontWeight = FontWeight.SemiBold;
    }

    private static void MarkDanger(Button button)
    {
        button.Classes.Add("settings-action-danger");
        button.Background = Brushes.White;
        button.Foreground = StudioTheme.Danger;
    }

    private Button Row(string label, string icon, Func<Task> action)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        row.Children.Add(new NativeCssTextBlock { Text = label, LineHeight = 19, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        var glyph = new PhosphorIcon(icon) { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, Classes = { "settings-row-icon" } };
        Grid.SetColumn(glyph, 1);
        row.Children.Add(glyph);
        var button = Command(label, null, action);
        button.Classes.Add("settings-action");
        button.Content = row;
        button.FontSize = 13;
        button.Height = 44;
        button.Padding = new Thickness(18, 0);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Background = Brushes.White;
        button.Foreground = StudioTheme.InkPrimary;
        button.CornerRadius = new CornerRadius(0);
        button.BorderBrush = Brush("#F0F2F5");
        button.BorderThickness = new Thickness(0, 0, 0, 1);
        return button;
    }

    private Button Command(string label, string? icon, Func<Task> action)
    {
        var body = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null) body.Children.Add(new PhosphorIcon(icon) { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center });
        body.Children.Add(new NativeCssTextBlock { Text = label, LineHeight = icon is null ? 17 : 18, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = body, FontSize = 12.5, VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, Classes = { "color-action", "settings-command" } };
        button.FocusAdorner = KeyboardOutline(() => button.CornerRadius);
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => { if (disposed) return; PendingAction = RunActionAsync(action); Track(PendingAction); };
        return button;
    }

    private static FuncTemplate<Control> KeyboardOutline(Func<CornerRadius> cornerRadius) => new(() =>
    {
        var outline = new Border
        {
            Name = "SettingsFocusOutline", CornerRadius = cornerRadius(), IsHitTestVisible = false,
            BorderThickness = new(2), BorderBrush = Brush("#592463D4"), Margin = new(-2)
        };
        outline.SetValue(AdornerLayer.IsClipEnabledProperty, false);
        return outline;
    });

    private async Task RunActionAsync(Func<Task> action) { try { await action(); } catch (OperationCanceledException) when (disposed) { } catch (Exception ex) { Report(ex.Message, true); } }
    private void Track(Task operation) { operations.Add(operation); _ = ObserveAsync(operation); }
    private async Task ObserveAsync(Task operation) { try { await operation; } catch { } finally { operations.Remove(operation); } }

    private static Border Card(string idKey, string title, string subtitle, string icon, string iconBgHex, string iconFgHex, Control body)
    {
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(18, 15) };
        var glyph = new Border
        {
            Child = new PhosphorIcon(icon) { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            Width = 34, Height = 34, CornerRadius = new CornerRadius(9), Background = Brush(iconBgHex),
            VerticalAlignment = VerticalAlignment.Center
        };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(glyph, Brush(iconFgHex));
        header.Children.Add(glyph);

        var copy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(Label(title, 14, "#1D1D1F", 600));
        copy.Children.Add(Label(subtitle, 11.5, "#737A86"));
        header.Children.Add(copy);

        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,1,*") };
        content.Children.Add(header);
        var divider = new Border { Height = 1, Background = Brush("#EEF0F4") };
        Grid.SetRow(divider, 1);
        content.Children.Add(divider);
        Grid.SetRow(body, 2);
        content.Children.Add(body);

        AutomationProperties.SetAutomationId(header, "settings-card-header-" + idKey);
        var card = new Border
        {
            Child = new Border { Child = content, CornerRadius = new CornerRadius(11), ClipToBounds = true },
            Background = StudioTheme.CardSurface,
            CornerRadius = new CornerRadius(12),
            BorderBrush = Brush("#E3E6EC"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Stretch,
            BoxShadow = BoxShadows.Parse("0 1 2 0 #0A101828, 0 4 12 -2 #08101828")
        };
        AutomationProperties.SetAutomationId(card, "settings-card-" + idKey);
        return card;
    }

    private void ResizeCards()
    {
        var oneColumn = (viewport?.ClientSize.Width ?? Bounds.Width) <= 980;
        if (cards.ColumnDefinitions.Count == (oneColumn ? 1 : 2)) return;
        cards.ColumnDefinitions = new ColumnDefinitions(oneColumn ? "*" : "*,*");
        cards.RowDefinitions = new RowDefinitions(oneColumn ? "Auto,Auto,Auto,Auto" : "Auto,Auto");
        cards.MaxWidth = oneColumn ? 680 : 1060;
        for (var i = 0; i < cards.Children.Count; i++)
        {
            Grid.SetColumn(cards.Children[i], oneColumn ? 0 : i % 2);
            Grid.SetRow(cards.Children[i], oneColumn ? i : i / 2);
        }
    }

    private void Report(string message, bool error = false) { if (!disposed) Notice?.Invoke(message, error); }
    private static string FormatBytes(long value) => value < 1024 * 1024 ? $"{value / 1024d:0.#} KB" : $"{value / 1024d / 1024d:0.#} MB";

    private static TextBlock Label(string text, double size, string color, int weight = 400) => new NativeCssTextBlock
    {
        Text = text, FontSize = size, LineHeight = size * 1.45, FontWeight = (FontWeight)weight,
        FontFamily = weight == 400 ? StudioTheme.UiFont : NativeCssSystemFonts.Resolve(StudioTheme.UiFont, (FontWeight)weight),
        Foreground = Brush(color), TextWrapping = TextWrapping.Wrap
    };

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private static Control Spinner(double size, double stroke) => new global::Avalonia.Controls.Shapes.Path { Width = size, Height = size, Data = Geometry.Parse("M 17,1.5 A 15.5,15.5 0 1 1 1.5,17"), Stretch = Stretch.Uniform, Stroke = StudioTheme.InkSubtle, StrokeThickness = stroke, RenderTransform = new RotateTransform(), RenderTransformOrigin = RelativePoint.Center };

    public void Dispose()
    {
        if (disposed) return; disposed = true; accounts.Changed -= AccountChanged; updates.Changed -= UpdatesChanged; DetachViewport(); Deactivate(); lifetime.Cancel(); PendingDisposal = DrainAsync();
    }

    private async Task DrainAsync() { await Task.WhenAll(operations.ToArray()); lifetime.Dispose(); }
    public async ValueTask DisposeAsync() { Dispose(); await PendingDisposal; }
}
