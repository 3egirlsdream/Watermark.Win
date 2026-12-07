using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Export;

public sealed class MobileExportSheet : UserControl, IDisposable
{
    private readonly IMobileExportAdapter adapter;
    private readonly IMobileShareService? share;
    private readonly IWMHapticFeedback? haptic;
    private readonly Action<string, bool>? toast;
    private readonly MobileLongOperation? longOperation;
    private readonly MobileTaskGroup work = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly StackPanel options = Column(8);
    private readonly TextBlock badge = Text("", 11, true, StudioTheme.Accent);
    private readonly TextBlock title = Text("", 19, true);
    private readonly TextBlock count = Text("", 12);
    private readonly TextBlock introduction = Text("", 12);
    private readonly TextBlock pending = Text("", 12);
    private readonly TextBlock error = Text("", 12, ink: StudioTheme.Danger);
    private readonly TextBlock folder = Text("点击选择保存目录", 11);
    private readonly TextBlock qualityReadout = Text("", 13, true);
    private readonly TextBlock progressMessage = Text("", 12);
    private readonly ProgressBar progress = new() { Minimum = 0, Maximum = 100, Height = 5 };
    private readonly Slider quality = new() { Minimum = 60, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true, Height = 40 };
    private readonly MobileNumericField customSize;
    private readonly Button close, start, cancel, retry, shareButton, done, apply, all, effect, listHeader, album, directory;
    private readonly Control qualitySection, pendingSection, progressSection;
    private readonly StackPanel resultsSection;
    private readonly ScrollViewer listScroll;
    private readonly ItemsRepeater items = new() { Layout = new StackLayout() };
    private ExportRow[] rows = [];
    private readonly Grid resultActions = new() { ColumnSpacing = 5 };
    private readonly TextBlock successSummary = Text("", 13, true, StudioTheme.Success);
    private readonly TextBlock failureSummary = Text("", 13, true, StudioTheme.Danger);
    private readonly Dictionary<WMExportFormat, Button> formats = [];
    private readonly Dictionary<int, Button> sizes = [];
    private IReadOnlyList<MobileExportItem>? shownItems;
    private IReadOnlyList<WMExportItemResult>? shownResults;
    private MobileDialog<bool>? dialog;
    private MobileOverlayHost? dialogHost;
    private Action? cancelOnBackConfirmed;
    private CancellationTokenSource? exportCancellation;
    private bool confirmingExit, exitAfterCancel;
    private bool displaying, draggingQuality, expanded, preparing, working, disposed;
    private int refreshQueued;
    private bool CanDismiss => !preparing && !working && !adapter.Snapshot.IsBusy;

    public MobileExportSheet(IMobileExportAdapter adapter, IMobileShareService? share = null,
        IWMSystemBackDispatcher? back = null, IWMHapticFeedback? haptic = null, Action<string, bool>? toast = null,
        MobileLongOperation? longOperation = null)
    {
        this.adapter = adapter;
        this.share = share;
        this.haptic = haptic;
        this.toast = toast;
        this.longOperation = longOperation;

        close = CloseCircleButton("关闭导出", Close);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Top;
        var heading = new Grid { ColumnDefinitions = new("*,44"), ColumnSpacing = 10 };
        var tag = new Border
        {
            Background = AmberSoft, CornerRadius = new(999), Padding = new(10, 3),
            HorizontalAlignment = HorizontalAlignment.Left, Child = badge
        };
        badge.Foreground = AmberText;
        Token(count, TextBlock.ForegroundProperty, "TextMutedBrush");
        heading.Children.Add(Column(4, tag, title, count));
        Grid.SetColumn(close, 1);
        heading.Children.Add(close);
        pending.TextWrapping = TextWrapping.Wrap;
        apply = MobileMotion.SurfaceButton(Button("立即应用", () => Run(async () =>
        {
            if (!await adapter.ApplyUnappliedEditsAsync()) throw new InvalidOperationException("调整尚未应用，请检查当前工坊。");
        }), text: "立即应用", ink: AmberText));
        apply.CornerRadius = new(12);
        apply.Background = AmberSoft;
        pendingSection = Card(TwoColumns(pending, apply, "*,Auto"), radius: 14, padding: new Thickness(12, 10), surfaceKey: "SurfaceBrush");

        introduction.TextWrapping = TextWrapping.Wrap;
        Token(introduction, TextBlock.ForegroundProperty, "TextMutedBrush");
        options.Children.AddRange([introduction, pendingSection]);

        options.Children.Add(Heading("输出格式"));
        options.Children.Add(SegmentedChoices(formats, [
            (WMExportFormat.Jpeg8, "JPEG"), (WMExportFormat.Png16, "PNG 16"), (WMExportFormat.Tiff16, "TIFF 16")
        ], format => UpdateDraft(draft => draft with { Format = format })));
        qualityReadout.FontFamily = StudioTheme.MonoFont;
        qualityReadout.MinWidth = 42;
        qualityReadout.TextAlignment = TextAlignment.Right;
        AutomationProperties.SetName(quality, "JPEG 品质");
        quality.ValueChanged += (_, _) =>
        {
            qualityReadout.Text = $"{quality.Value:0}%";
            if (!displaying && !draggingQuality) CommitQuality();
        };
        quality.AddHandler(PointerPressedEvent, (_, _) => draggingQuality = true, RoutingStrategies.Tunnel);
        quality.AddHandler(PointerReleasedEvent, (_, _) => FinishQualityDrag(), RoutingStrategies.Tunnel, handledEventsToo: true);
        quality.AddHandler(PointerCaptureLostEvent, (_, _) => FinishQualityDrag(), RoutingStrategies.Bubble, handledEventsToo: true);
        qualitySection = Card(TwoColumns(Text("品质", 13.5, true), TwoColumns(quality, qualityReadout, "*,Auto"), "Auto,*"),
            radius: 14, padding: new Thickness(14, 6), surfaceKey: "SurfaceBrush");
        options.Children.Add(qualitySection);

        options.Children.Add(Heading("输出尺寸"));
        options.Children.Add(SegmentedChoices(sizes, [(0, "原尺寸"), (3840, "4K"), (1920, "1080p"), (-1, "自定义")], size =>
            UpdateDraft(draft => draft with
            {
                MaximumLongEdge = size == 0 ? null : size,
                CustomMaximumLongEdge = size == -1 ? NormalizeCustomSize(draft.CustomMaximumLongEdge) : draft.CustomMaximumLongEdge
            })));
        customSize = new(haptic, back) { Label = "最长边", Unit = "px", Minimum = 320, Maximum = 16384, Step = 100 };
        customSize.InteractionEnded += () => UpdateDraft(draft => draft with { CustomMaximumLongEdge = (int)customSize.Value });
        options.Children.Add(customSize);

        options.Children.Add(Heading("保存位置"));
        album = Destination("系统相册", "images", Amber, Text("保存到手机相册", 11.5), WMExportDestinationKind.PlatformDefault);
        directory = Destination("指定文件夹", "folder-open", AppleOrange, folder, WMExportDestinationKind.SystemPicker);
        options.Children.Add(TwoColumns(album, directory, "*,*"));

        listHeader = MobileMotion.ChromeButton(Button("待导出清单", () => { expanded = !expanded; Present(); }));
        listHeader.Padding = new(4, 0);
        listHeader.CornerRadius = new(10);
        listHeader.HorizontalContentAlignment = HorizontalAlignment.Left;
        all = MobileMotion.ChromeButton(Button("全选", () => Run(() => adapter.SetAllItemsSelectionAsync(adapter.Snapshot.SelectedCount < adapter.Snapshot.Items.Count)), ink: AmberText));
        effect = MobileMotion.ChromeButton(Button("仅已加效果", () => Run(adapter.SelectEffectItemsOnlyAsync), ink: AmberText));
        all.Padding = effect.Padding = new Thickness(10, 0);
        all.CornerRadius = effect.CornerRadius = new(10);
        items.ItemTemplate = new FuncDataTemplate<ExportRow>((_, _) => new ContentControl(), supportsRecycling: true);
        items.ElementPrepared += (_, e) => PresentRow((ContentControl)e.Element, e.Index);
        items.ElementIndexChanged += (_, e) => PresentRow((ContentControl)e.Element, e.NewIndex);
        items.ElementClearing += (_, e) => ((ContentControl)e.Element).Content = null;
        listScroll = Scroll(items);
        listScroll.MaxHeight = 180;
        options.Children.Add(Card(Column(4, TwoColumns(listHeader, Row(2, all, effect), "*,Auto"), listScroll),
            radius: 14, padding: new Thickness(12, 4), surfaceKey: "SurfaceBrush"));
        var metadata = Text("自动保留原图 EXIF 元数据并嵌入 sRGB 色彩配置", 11.5);
        metadata.TextWrapping = TextWrapping.Wrap;
        metadata.Margin = new Thickness(6, 2, 6, 0);
        Token(metadata, TextBlock.ForegroundProperty, "TextMutedBrush");
        options.Children.Add(metadata);

        start = FullButton("开始导出", () => Export(false), primary: true, height: 50);
        start.CornerRadius = new(25);
        cancel = FullButton("取消导出", () => _ = CancelAsync(), ink: AppleRed, height: 48);
        cancel.Background = AppleRedSoft;
        retry = FullButton("重试失败项", () => Export(true), height: 48);
        Token(retry, TemplatedControl.BackgroundProperty, "SurfaceBrush");
        shareButton = FullButton("系统分享", () => Run(ShareAsync), height: 48);
        Token(shareButton, TemplatedControl.BackgroundProperty, "SurfaceBrush");
        done = FullButton("完成", Close, primary: true, height: 48);
        progressSection = Column(8, progress, progressMessage, cancel);
        resultsSection = Column(8, Row(6, successSummary, failureSummary), resultActions);
        error.TextWrapping = TextWrapping.Wrap;
        var footer = Column(8, error, new Border { Child = start, CornerRadius = new(25), BoxShadow = ApplePrimaryShadow, Margin = new(0, 4, 0, 6) }, progressSection, resultsSection);
        footer.ClipToBounds = false;
        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 10, Margin = new(16, 2, 16, 20), ClipToBounds = false };
        root.Children.Add(heading);
        var scroll = Scroll(options);
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        Content = root;
        adapter.Changed += QueuePresent;
        Present();
    }

    public static async Task ShowAsync(MobileOverlayHost host, IMobileExportAdapter adapter, IMobileShareService? share,
        IWMSystemBackDispatcher? back, IWMHapticFeedback? haptic, Action<string, bool>? toast,
        Action? cancelOnBackConfirmed = null, MobileLongOperation? longOperation = null)
    {
        await using var ownedAdapter = adapter;
        if (host.ContainsContent<MobileExportSheet>()) return;
        using var sheet = new MobileExportSheet(adapter, share, back, haptic, toast, longOperation);
        sheet.dialogHost = host;
        sheet.cancelOnBackConfirmed = cancelOnBackConfirmed;
        sheet.preparing = adapter is WorkspaceMobileExportAdapterBase;
        sheet.Present();
        var bottom = host.Bounds.Width < 720;
        using var backRegistration = back?.Register(() => host.TryHandleBack());
        sheet.dialog = host.Show<bool>(sheet, bottom, () => sheet.CanDismiss, Appearance(bottom), sheet.HandleBusyBack);
        host.SizeChanged += Resize;
        try
        {
            if (adapter is WorkspaceMobileExportAdapterBase workspace) sheet.Initialize(workspace);
            await sheet.dialog.Result;
        }
        finally
        {
            host.SizeChanged -= Resize;
            sheet.lifetime.Cancel();
            await sheet.work.DrainAsync();
        }
        if (sheet.exitAfterCancel) cancelOnBackConfirmed?.Invoke();

        void Resize(object? sender, SizeChangedEventArgs args)
        {
            var next = args.NewSize.Width < 720;
            if (next == bottom) return;
            bottom = next;
            sheet.dialog.UpdatePresentation(bottom, Appearance(bottom));
        }

        MobileOverlayAppearance Appearance(bool asSheet)
        {
            sheet.Width = asSheet ? double.NaN : 520;
            var fallback = ResolveResource(host, "WindowBackgroundBrush", MobileVisuals.Page);
            var background = ResolveResource(host, asSheet ? "MobileGroupedSheetBrush" : "SurfaceElevatedBrush", fallback);
            return new(asSheet ? new(26, 26, 0, 0) : new(20), background, 520) { MaximumHeightFraction = asSheet ? 0.90 : 1 };
        }
    }

    private void Initialize(WorkspaceMobileExportAdapterBase workspace) => _ = work.Run(async () =>
    {
        try { await workspace.InitializeAsync(lifetime.Token); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) { ShowError(ex); }
        finally
        {
            preparing = false;
            if (lifetime.IsCancellationRequested) Close();
            else if (!disposed) Present();
        }
    });

    private void Close() => dialog?.Close();

    private bool HandleBusyBack()
    {
        if (customSize.IsPickerOpen)
        {
            customSize.ClosePicker(restoreFocus: true);
            return true;
        }
        if (CanDismiss) return false;
        if (cancelOnBackConfirmed is not null && (adapter.Snapshot.IsBusy || preparing || working))
            _ = ConfirmCancelAndLeaveAsync();
        else if (adapter.Snapshot.IsBusy || preparing)
            toast?.Invoke("请先取消导出，或等待导出完成。", false);
        return true;
    }

    private async Task ConfirmCancelAndLeaveAsync()
    {
        if (confirmingExit || dialogHost is null) return;
        confirmingExit = true;
        try
        {
            if (!await dialogHost.ConfirmAsync("取消导出并返回？", "正在进行的导出将停止。", "取消导出并返回", lifetime.Token))
                return;
            exitAfterCancel = true;
            var wasPreparing = preparing;
            await CancelAsync();
            if (!wasPreparing) lifetime.Cancel();
            await work.DrainAsync();
            Close();
        }
        catch (OperationCanceledException) { }
        finally { confirmingExit = false; }
    }

    private Button Destination(string label, string icon, IBrush iconFill, TextBlock detail, WMExportDestinationKind destination)
    {
        Token(detail, TextBlock.ForegroundProperty, "TextMutedBrush");
        var button = FullButton(label, () => Run(async () => { await adapter.SetDestinationAsync(destination, lifetime.Token); }), height: 60);
        button.Padding = new Thickness(12, 9);
        button.Content = TwoColumns(AppleIconTile(icon, iconFill, size: 32, iconSize: 16, radius: 8),
            Column(2, Text(label, 14, true), detail), "Auto,*");
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        return button;
    }

    private static Border SegmentedChoices<T>(Dictionary<T, Button> buttons, (T Value, string Label)[] choices, Action<T> select) where T : notnull
    {
        var grid = new Grid { ColumnSpacing = 2 };
        foreach (var (value, label) in choices)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var button = FullButton(label, () => select(value), height: 36);
            button.MinWidth = 0;
            button.Padding = new(4, 0);
            if (button.Content is TextBlock tb) tb.FontSize = 13.5;
            Grid.SetColumn(button, buttons.Count);
            grid.Children.Add(button);
            buttons.Add(value, button);
        }
        return SegmentedTrack(grid, radius: 11);
    }

    private static Button FullButton(string label, Action action, bool primary = false, int height = 44, IBrush? ink = null)
    {
        var button = MobileMotion.SurfaceButton(Button(label, action, primary: primary, ink: ink));
        button.MinHeight = height;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.CornerRadius = new(14);
        return button;
    }

    private static Grid TwoColumns(Control left, Control right, string columns)
    {
        var row = new Grid { ColumnDefinitions = new(columns), ColumnSpacing = 8, Children = { left } };
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        return row;
    }

    private static TextBlock Heading(string name) => SectionLabel(name, new Thickness(2, 6, 0, 2));

    private static void StylizeSegment(Button choice, bool selected)
    {
        StyleSegment(choice, selected);
        AutomationProperties.SetHelpText(choice, selected ? "当前选项" : "选择选项");
    }

    private static void StylizeCard(Button choice, bool selected)
    {
        Token(choice, TemplatedControl.BackgroundProperty, "SurfaceBrush");
        if (selected)
        {
            choice.BorderBrush = AppleBlue;
            choice.BorderThickness = new(1.75);
        }
        else
        {
            choice.BorderBrush = Brushes.Transparent;
            choice.BorderThickness = new(0);
        }
        AutomationProperties.SetHelpText(choice, selected ? "当前选项" : "选择选项");
    }

    private static int NormalizeCustomSize(int size) => Math.Clamp(320 + (int)Math.Round((size - 320) / 100d) * 100, 320, 16384);

    private void UpdateDraft(Func<WMExportDraft, WMExportDraft> update) => Run(() =>
    {
        var draft = adapter.Snapshot.Draft;
        var next = update(draft);
        return next == draft ? Task.CompletedTask : adapter.UpdateDraftAsync(next);
    });

    private void CommitQuality()
    {
        var value = (int)Math.Round(quality.Value);
        UpdateDraft(draft => draft with { Quality = value });
    }

    private void FinishQualityDrag()
    {
        if (!draggingQuality) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!draggingQuality || disposed) return;
            draggingQuality = false;
            CommitQuality();
        }, DispatcherPriority.Input);
    }

    private void Export(bool retryFailed) => Run(async () =>
    {
        haptic?.Perform();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        exportCancellation = cancellation;
        try
        {
            if (longOperation is null) await Start(cancellation.Token);
            else await longOperation.RunAsync("Litograph.Export", Start, cancellation.Token);
        }
        finally { exportCancellation = null; }

        Task Start(CancellationToken token) => adapter.StartExportAsync(retryFailed, token);
    });

    private async Task CancelAsync()
    {
        if (preparing)
        {
            lifetime.Cancel();
            return;
        }
        try
        {
            exportCancellation?.Cancel();
            await adapter.CancelExportAsync();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private async Task ShareAsync()
    {
        if (share is null) return;
        var files = adapter.Snapshot.Results.Where(result => result.Status == WMExportItemStatus.Succeeded)
            .Select(SharePath).OfType<string>().ToArray();
        if (files.Length == 0) throw new IOException("没有可分享的导出文件。");
        await share.ShareFilesAsync(files, lifetime.Token);
    }

    private static string? SharePath(WMExportItemResult result)
    {
        if (result.DestinationHandle is { Length: > 0 } handle &&
            (File.Exists(handle) || handle.StartsWith("content://", StringComparison.OrdinalIgnoreCase))) return handle;
        return result.RenderedPath is { } rendered && File.Exists(rendered) ? rendered : result.DestinationHandle;
    }

    private void Run(Func<Task> action)
    {
        if (disposed || !CanDismiss) return;
        working = true;
        error.Text = null;
        Present();
        _ = work.Run(async () =>
        {
            try { await action(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { ShowError(ex); }
            finally { working = false; if (!disposed && !lifetime.IsCancellationRequested) Present(); }
        });
    }

    private void ShowError(Exception ex)
    {
        if (disposed || lifetime.IsCancellationRequested) return;
        error.Text = ex.Message;
        error.IsVisible = true;
    }

    private void QueuePresent()
    {
        if (Interlocked.Exchange(ref refreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref refreshQueued, 0);
            if (!disposed && !lifetime.IsCancellationRequested) Present();
        });
    }

    private void Present()
    {
        displaying = true;
        try
        {
            var snapshot = adapter.Snapshot;
            var draft = snapshot.Draft;
            var settingsEnabled = !preparing && !working && !snapshot.IsBusy;
            badge.Text = snapshot.ScenarioBadge;
            title.Text = snapshot.Title;
            count.Text = $"已选 {snapshot.SelectedCount} 张";
            introduction.Text = string.Join(" ", new[] { snapshot.Subtitle, snapshot.ScenarioHint }.Where(value => !string.IsNullOrWhiteSpace(value)));
            introduction.IsVisible = !string.IsNullOrEmpty(introduction.Text);
            close.IsVisible = !snapshot.IsBusy && !preparing;
            close.IsEnabled = settingsEnabled;
            options.IsEnabled = settingsEnabled;
            error.IsVisible = !string.IsNullOrEmpty(error.Text);
            pending.Text = snapshot.UnappliedEditsMessage;
            pendingSection.IsVisible = snapshot.HasUnappliedEdits;
            foreach (var (format, button) in formats)
            {
                button.IsEnabled = format switch { WMExportFormat.Png16 => snapshot.Capabilities.CanPng16,
                    WMExportFormat.Tiff16 => snapshot.Capabilities.CanTiff16, _ => true };
                StylizeSegment(button, format == draft.Format);
            }
            foreach (var (edge, button) in sizes) StylizeSegment(button, edge == (draft.MaximumLongEdge ?? 0));
            if (!draggingQuality) quality.Value = draft.Quality;
            qualityReadout.Text = $"{quality.Value:0}%";
            qualitySection.IsVisible = draft.Format == WMExportFormat.Jpeg8;
            if (!customSize.IsInteracting) customSize.Value = draft.CustomMaximumLongEdge;
            customSize.IsVisible = draft.MaximumLongEdge == -1;
            album.IsEnabled = draft.Format != WMExportFormat.Tiff16;
            StylizeCard(album, album.IsEnabled && draft.Destination == WMExportDestinationKind.PlatformDefault);
            if (!album.IsEnabled) AutomationProperties.SetHelpText(album, "TIFF 16 请保存到指定文件夹");
            StylizeCard(directory, draft.Format == WMExportFormat.Tiff16 || draft.Destination == WMExportDestinationKind.SystemPicker);
            folder.Text = snapshot.BatchDirectoryName is { Length: > 0 } name ? $"目录：{name}" : "点击选择保存目录";
            PresentList(snapshot);
            PresentActions(snapshot, settingsEnabled);
        }
        finally { displaying = false; }
    }

    private void PresentList(MobileExportSnapshot snapshot)
    {
        var listLabel = $"待导出清单（已选 {snapshot.SelectedCount} / 共 {snapshot.Items.Count} 张）";
        var header = Text(listLabel, 11, true);
        listHeader.Content = TwoColumns(header, Icon(expanded ? "caret-up" : "caret-down", 12), "*,Auto");
        AutomationProperties.SetName(listHeader, listLabel);
        all.IsVisible = snapshot.Capabilities.SupportsBatchSelection;
        SetLabel(all, snapshot.SelectedCount == snapshot.Items.Count ? "反选" : "全选");
        effect.IsVisible = snapshot.Capabilities.SupportsEffectFilter;
        SetLabel(effect, snapshot.Capabilities.EffectFilterLabel);
        listScroll.IsVisible = expanded;
        if (!expanded || (shownItems?.SequenceEqual(snapshot.Items) == true && shownResults?.SequenceEqual(snapshot.Results) == true)) return;
        shownItems = snapshot.Items;
        shownResults = snapshot.Results;
        var results = snapshot.Results.ToDictionary(result => result.MediaId, StringComparer.Ordinal);
        rows = snapshot.Items.Select(item => new ExportRow(item, results.GetValueOrDefault(item.Id),
            snapshot.Capabilities.SupportsBatchSelection)).ToArray();
        items.ItemsSource = rows;
        foreach (var row in items.Children.OfType<ContentControl>()) PresentRow(row, items.GetElementIndex(row));
    }

    private void PresentRow(ContentControl element, int index)
    {
        if (index >= 0 && index < rows.Length) element.Content = BuildRow(rows[index]);
    }

    private Control BuildRow(ExportRow row)
    {
        var item = row.Item;
        var check = new CheckBox { IsChecked = item.IsSelected, IsEnabled = row.Selectable, MinHeight = 44, Padding = new(0) };
        AutomationProperties.SetName(check, $"选择 {item.DisplayName}");
        check.Click += (_, _) => Run(() => adapter.ToggleItemSelectionAsync(item.Id));
        var subtitle = Text(item.Subtitle, 11);
        var copy = Column(1, Text(item.DisplayName, 12, true), subtitle);
        var leading = TwoColumns(check, copy, "30,*");
        if (item.LoadThumbnail?.Invoke() is { } thumbnail)
        {
            var image = new Image { Source = thumbnail, Width = 28, Height = 28, Stretch = Stretch.UniformToFill };
            leading = TwoColumns(image, leading, "Auto,*");
        }
        if (row.Result is not { } result) return leading;
        var succeeded = result.Status == WMExportItemStatus.Succeeded;
        var reason = result.ErrorMessage ?? (succeeded ? "已保存" : "未完成");
        var marker = Icon(succeeded ? "check-circle" : "warning-circle", 17, succeeded ? StudioTheme.Success : StudioTheme.Danger);
        AutomationProperties.SetName(marker, reason);
        if (!succeeded)
        {
            subtitle.Text = reason;
            subtitle.Foreground = StudioTheme.Danger;
            ToolTip.SetTip(leading, reason);
        }
        return TwoColumns(leading, marker, "*,Auto");
    }

    private void PresentActions(MobileExportSnapshot snapshot, bool settingsEnabled)
    {
        var busy = preparing || snapshot.IsBusy;
        progressSection.IsVisible = busy;
        progress.IsIndeterminate = preparing;
        progress.Value = 100 * Math.Clamp(snapshot.Progress, 0, 1);
        progressMessage.Text = preparing ? "正在读取选中的照片…" : snapshot.ProgressMessage;
        if (start.Parent is Border startFrame) startFrame.IsVisible = !busy && snapshot.Results.Count == 0;
        start.IsVisible = !busy && snapshot.Results.Count == 0;
        start.IsEnabled = settingsEnabled && snapshot.SelectedCount > 0 && !snapshot.HasUnappliedEdits;
        SetLabel(start, $"开始导出 ({snapshot.SelectedCount} 张)");
        resultsSection.IsVisible = !busy && snapshot.Results.Count > 0;
        if (!resultsSection.IsVisible) return;

        successSummary.Text = $"成功 {snapshot.SucceededCount} 张";
        failureSummary.Text = $"· 失败 {snapshot.FailedCount} 张";
        failureSummary.IsVisible = snapshot.FailedCount > 0;
        resultActions.Children.Clear();
        resultActions.ColumnDefinitions.Clear();
        var retryCount = snapshot.RetryableFailedIds.Count;
        if (retryCount > 0)
        {
            SetLabel(retry, $"重试失败项 ({retryCount})");
            retry.IsEnabled = settingsEnabled && !snapshot.HasUnappliedEdits;
            Add(retry);
        }
        if (snapshot.SucceededCount > 0 && share is not null)
        {
            shareButton.IsEnabled = settingsEnabled;
            Add(shareButton);
        }
        done.IsEnabled = settingsEnabled;
        Add(done);

        void Add(Button button)
        {
            resultActions.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Grid.SetColumn(button, resultActions.Children.Count);
            resultActions.Children.Add(button);
        }
    }

    private static void SetLabel(Button button, string label)
    {
        ((TextBlock)button.Content!).Text = label;
        AutomationProperties.SetName(button, label);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        adapter.Changed -= QueuePresent;
        lifetime.Cancel();
        lifetime.Dispose();
        customSize.Dispose();
    }

    private sealed record ExportRow(MobileExportItem Item, WMExportItemResult? Result, bool Selectable);
}
