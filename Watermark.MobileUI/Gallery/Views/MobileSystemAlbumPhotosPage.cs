using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.Shared.Models;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

/// <summary>Full album contents, loaded only when the user opens an album from the preview tab.</summary>
public sealed class MobileSystemAlbumPhotosPage : UserControl, IMobileSafeAreaAware, IMobileAsyncPage, IMobileTransitionAware
{
    private static readonly PhotoListOptions DefaultOrdering = MobileGalleryOrdering.DefaultOptions;

    private readonly MobileGalleryShell shell;
    private readonly MobileThumbnailAndMetadataService imaging;
    private readonly IMobileSystemPhotoLibrary library;
    private readonly string albumId;
    private readonly string albumName;
    private readonly string? albumFingerprint;
    private readonly FastFileList photos = new() { MobileMode = true, BottomPadding = 24 };
    private readonly ScrollViewer scroll;
    private readonly Border top = new();
    private readonly Grid normalBar;
    private readonly Grid selectionBar;
    private readonly TextBlock selectionCountText;
    private readonly Button selectAllBtn;
    private readonly TextBlock selectAllLabel;
    private readonly Border selectionBottomBar;
    private readonly Button selWatermarkBtn, selCollageBtn, selColorBtn, selDeleteBtn, selMoreBtn;
    private readonly TextBlock selMoreLabel;
    private readonly Border titlePill;
    private readonly TextBlock titleText;
    private readonly Border? backCircle;
    private readonly Grid toolsHost = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly List<(Border Circle, bool Active)> toolIcons = [];
    private readonly TextBlock status = MutedText("正在读取相册照片…", 13);
    private readonly ProgressBar progressBar = new() { Height = 4, Minimum = 0, Maximum = 1, IsIndeterminate = true, Width = 198 };
    private readonly StackPanel loading = new() { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly DispatcherTimer loadingRevealTimer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly DispatcherTimer transitionFallbackTimer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(320) };
    private readonly Progress<MobilePhotoLibraryProgress> progress;
    private volatile bool loadingVisible;
    private readonly TextBlock count = MutedText("", 12);
    private readonly MobileTaskGroup work = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<string, WMPhotoMetadata> metadata = new(StringComparer.Ordinal);
    private readonly HashSet<string> metadataRead = new(StringComparer.Ordinal);
    private readonly List<MobilePhotoEntry> selection = [];
    private readonly Dictionary<string, int> selectionRanks = new(StringComparer.Ordinal);
    private CancellationTokenSource? indexing;
    private MobilePhotoEntry[] entries = [];
    private MobilePhotoEntry[] visibleEntries = [];
    private Dictionary<string, MobilePhotoEntry> byId = new(StringComparer.Ordinal);
    private PhotoListOptions ordering = DefaultOrdering;
    private int lastThumbnailColumns = 3;
    private bool isListView;
    private string? loadError;
    private Thickness safe;
    private bool loadStarted;
    private bool loadCompleted;
    private bool headerScrolled;
    private bool pendingMetadataRefresh;
    private bool disposed;

    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public string AlbumId => albumId;
    public PhotoListOptions CurrentOrdering => ordering;
    public IReadOnlyList<MobilePhotoEntry> VisibleEntries => visibleEntries;
    public bool IsSelectionMode => selection.Count > 0;
    public int SelectedCount => selection.Count;
    public int SelectionIndex(MobilePhotoEntry entry) => selectionRanks.GetValueOrDefault(entry.EntryId);
    internal FastFileList PhotoList => photos;

    public MobileSystemAlbumPhotosPage(MobileGalleryShell shell, MobileThumbnailAndMetadataService imaging,
        IMobileSystemPhotoLibrary library, string albumId, string albumName, string? albumFingerprint = null)
    {
        this.shell = shell; this.imaging = imaging; this.library = library;
        this.albumId = albumId; this.albumName = albumName; this.albumFingerprint = albumFingerprint;
        ordering = MobileGalleryOrdering.NormalizeMobileOptions(shell.CurrentAlbumOrdering, allowFolderGroup: false);
        TopLevel.SetAutoSafeAreaPadding(this, false);
        Token(this, BackgroundProperty, "WindowBackgroundBrush");
        photos.SetAppearance(new PhotoGridAppearance(Size: 120, Compact: false, NameOutside: false,
            Density: PhotoGridDensity.Compact, GlassCaption: false), animate: false);
        photos.MobileColumns = lastThumbnailColumns;
        photos.SetThumbnailPixels(320);
        photos.SetOptions(ordering);
        photos.Selected += OnPhotoSelected;
        photos.Toggled += ToggleSelectionById;
        photos.LongPressed += OnPhotoLongPressed;
        photos.SweepSelected += AddSweptPhotos;
        photos.MobileHapticRequested += () => shell.PerformHaptic();
        photos.GetMobileTileBadges = id => byId.TryGetValue(id, out var entry)
            ? shell.GetTileBadgesForEntry(entry, selectionRanks.GetValueOrDefault(id)) : default;
        photos.AcquireMovingThumbnail = row => byId.TryGetValue(row.Id, out var entry)
            ? imaging.TryAcquireAnyCachedThumbnail(entry) : null;
        photos.MobileColumnsChanged += cols =>
        {
            if (!isListView) lastThumbnailColumns = Math.Clamp(cols, 2, 8);
            UpdateThumbnailPixels();
        };
        photos.SizeChanged += (_, _) => UpdateThumbnailPixels();
        photos.ViewportSettled += FlushPendingMetadataRefresh;
        scroll = Scroll(photos);
        scroll.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        progress = new(OnProgress);
        status.HorizontalAlignment = HorizontalAlignment.Center;
        status.VerticalAlignment = VerticalAlignment.Center;
        loading.Children.Add(progressBar);
        loading.Children.Add(status);

        var back = ChromeCircleButton("返回相册", "caret-left", () => _ = shell.RunAsync(async () => await shell.PopPageAsync()), scrolled: false);
        backCircle = back.Content as Border;
        titleText = Text(albumName, 18, true);
        titleText.FontWeight = FontWeight.Bold;
        titleText.MaxWidth = 156;
        count.FontSize = 12;
        Token(count, TextBlock.ForegroundProperty, "TextSecondaryBrush");
        var titleRow = Row(6, titleText, count);
        titleRow.VerticalAlignment = VerticalAlignment.Center;
        titlePill = FrostedSurface(
            titleRow,
            new CornerRadius(18),
            tone: FrostedGlassTone.Floating,
            shadow: FrostedShadowLevel.Floating,
            liveBlur: false,
            blurSigma: 16,
            padding: new Thickness(2, 0),
            active: false);
        titlePill.Height = 36;
        titlePill.VerticalAlignment = VerticalAlignment.Center;
        titlePill.HorizontalAlignment = HorizontalAlignment.Left;
        var leftGroup = Row(6, back, titlePill);
        leftGroup.VerticalAlignment = VerticalAlignment.Center;
        normalBar = new Grid
        {
            Height = 54,
            ColumnDefinitions = new("*,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(14, 0, 14, 0),
            Children = { leftGroup }
        };
        Grid.SetColumn(toolsHost, 1);
        normalBar.Children.Add(toolsHost);
        RenderHeaderTools();

        // Persistent selection top bar (same 54px height, toggled via IsVisible so zero tree rebuild or layout jump).
        var cancelSel = PillButton("取消多选", ClearSelection, text: "取消", surfaceKey: "MobileTitlebarPillBrush", capsuleHeight: 34);
        selectionCountText = Text("选择照片", 16.5, true);
        selectionCountText.HorizontalAlignment = HorizontalAlignment.Center;
        selectAllLabel = Text("全选", 14, true, AmberText);
        var selectAllCapsule = FrostedSurface(
            selectAllLabel,
            new CornerRadius(17),
            tone: FrostedGlassTone.Button,
            shadow: FrostedShadowLevel.Button,
            liveBlur: false,
            padding: new Thickness(14, 0));
        selectAllCapsule.Height = 34;
        selectAllBtn = MobileMotion.CapsuleButton(Button("全选", ToggleSelectAll));
        selectAllBtn.MinHeight = 34;
        selectAllBtn.Height = 34;
        selectAllBtn.Padding = new(0);
        selectAllBtn.ClipToBounds = false;
        selectAllBtn.Content = selectAllCapsule;
        selectionBar = Bar(cancelSel, selectionCountText, selectAllBtn, 54);
        selectionBar.Margin = new Thickness(14, 0, 14, 0);
        selectionBar.IsVisible = false;

        var topBars = new Grid { Children = { normalBar, selectionBar } };
        top.Child = topBars;
        top.VerticalAlignment = VerticalAlignment.Top;
        top.ZIndex = 2;
        ApplyScrollGlassBar(top, scrolled: false);
        top.SizeChanged += (_, _) => UpdateScrollTopPadding();
        photos.ScrollOffsetChanged += UpdateHeaderGlass;

        // Persistent floating selection dock for batch edit & batch delete (zero rebuild on enter/exit).
        var dock = new Grid { ColumnDefinitions = new("*,*,*,*,Auto"), ColumnSpacing = 2, Height = 56, Margin = new(6, 0, 6, 0) };
        selWatermarkBtn = CreateDockAction("加水印", "水印", "frame-corners", () => LaunchSelectionFeature(MobileStudioFeature.Watermark, selWatermarkBtn!));
        selCollageBtn = CreateDockAction("拼图", "拼图", "squares-four", () => LaunchSelectionFeature(MobileStudioFeature.Collage, selCollageBtn!));
        selColorBtn = CreateDockAction("调色", "调色", "sliders-horizontal", () => LaunchSelectionFeature(MobileStudioFeature.ColorGrade, selColorBtn!));
        selDeleteBtn = CreateDockAction("删除原片", "删除", "trash", () => { if (selection.Count > 0) _ = shell.DeleteAlbumEntriesAsync(selection.ToArray()); }, ink: AppleRed);
        selMoreLabel = Text("更多", 12, true);
        Token(selMoreLabel, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
        var moreIcon = Icon("dots-three", 15);
        Token(moreIcon, TextElement.ForegroundProperty, "MobilePrimaryCtaFgBrush");
        var moreContent = Row(4, moreIcon, selMoreLabel);
        moreContent.HorizontalAlignment = HorizontalAlignment.Center;
        var morePill = new Border
        {
            Height = 38, MinWidth = 74, CornerRadius = new(19),
            Padding = new(12, 0),
            Child = moreContent
        };
        Surface(morePill, "MobilePrimaryCtaBgBrush");
        selMoreBtn = MobileMotion.CapsuleButton(Button("功能抽屉拉手", () =>
        {
            if (selection.Count > 0) shell.OpenAlbumActionDrawer(this, selection.ToArray());
        }));
        selMoreBtn.Padding = new(0);
        selMoreBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        selMoreBtn.Content = morePill;

        var dockItems = new Control[] { selWatermarkBtn, selCollageBtn, selColorBtn, selDeleteBtn, selMoreBtn };
        for (var i = 0; i < dockItems.Length; i++)
        {
            Grid.SetColumn(dockItems[i], i);
            dock.Children.Add(dockItems[i]);
        }
        selectionBottomBar = new Border
        {
            Background = Brushes.Transparent,
            BorderThickness = new(0),
            ClipToBounds = false,
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ZIndex = 3,
            IsVisible = false,
            Child = FloatingDock(dock, radius: 28, margin: new Thickness(16, 0, 16, 0), maxWidth: 460)
        };

        var layout = new Grid { Children = { scroll, loading, top, selectionBottomBar } };
        Content = layout;
        loadingRevealTimer.Tick += (_, _) =>
        {
            loadingRevealTimer.Stop();
            if (!disposed && !loadCompleted)
            {
                loadingVisible = true;
                loading.IsVisible = true;
            }
        };
        transitionFallbackTimer.Tick += (_, _) =>
        {
            transitionFallbackTimer.Stop();
            if (!disposed) photos.SetDeferColdThumbnails(false);
        };
        if (MobileMotion.ShouldAnimatePages)
        {
            photos.SetDeferColdThumbnails(true);
            transitionFallbackTimer.Start();
        }
        if (shell.TryGetCachedSystemAlbumPhotos(albumId, albumFingerprint, ordering, shell.CurrentState, out var cachedEntries, out var cachedBuilt))
        {
            entries = cachedEntries;
            loadStarted = true;
            loadCompleted = true;
            loadingVisible = false;
            loading.IsVisible = false;
            if (cachedBuilt is not null)
                ApplyBuiltResult(cachedBuilt);
            else
                ApplyVisibleEntries();
            count.Text = $"{entries.Length} 张照片";
            QueueIndexIfNeeded();
        }
        else
        {
            StartLoad();
        }
    }

    private void RenderHeaderTools()
    {
        toolIcons.Clear();
        toolsHost.Children.Clear();
        var orderingActive = ordering.Group != PhotoGroup.None || ordering != DefaultOrdering;
        var orderingBtn = ChromeCircleButton("分组与排序", "arrows-down-up", () => _ = shell.RunAsync(OpenOrderingAsync),
            active: orderingActive, scrolled: headerScrolled);
        if (orderingBtn.Content is Border orderingCircle) toolIcons.Add((orderingCircle, orderingActive));
        var orderingSlot = new Grid { Children = { orderingBtn }, VerticalAlignment = VerticalAlignment.Center };
        if (orderingActive)
        {
            orderingSlot.Children.Add(new Border
            {
                Width = 6, Height = 6, CornerRadius = new(3), Background = Amber,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new(0, 5, 5, 0), IsHitTestVisible = false
            });
        }

        var viewBtn = ChromeCircleButton("视图切换", isListView ? "squares-four" : "rows", ToggleViewMode,
            active: false, scrolled: headerScrolled);
        if (viewBtn.Content is Border viewCircle) toolIcons.Add((viewCircle, false));

        var tools = Row(6, orderingSlot, viewBtn);
        tools.VerticalAlignment = VerticalAlignment.Center;
        toolsHost.Children.Add(tools);
    }

    private async Task OpenOrderingAsync()
    {
        var sheet = new MobilePhotoOrderingSheet(ordering, DefaultOrdering, allowFolderGroup: false);
        var dialog = shell.ShowSheet<PhotoListOptions>(sheet);
        sheet.Applied += options => dialog.Close(options);
        sheet.Cancelled += () => dialog.Close();
        if (await dialog.Result is { } next)
            ApplyOrdering(next);
    }

    public void ApplyOrdering(PhotoListOptions options)
    {
        if (disposed) return;
        var normalized = MobileGalleryOrdering.NormalizeMobileOptions(options, allowFolderGroup: false);
        ordering = normalized;
        pendingMetadataRefresh = false;
        _ = work.Run(() => shell.SaveAlbumOrderingAsync(normalized));
        RenderHeaderTools();
        ApplyVisibleEntries();
        QueueIndexIfNeeded();
    }

    private void ToggleViewMode()
    {
        if (disposed) return;
        isListView = !isListView;
        photos.IsListView = isListView;
        if (!isListView) photos.MobileColumns = Math.Clamp(lastThumbnailColumns, 2, 8);
        UpdateThumbnailPixels();
        RenderHeaderTools();
    }

    private void UpdateHeaderGlass(double offsetY)
    {
        // Hysteresis prevents header glass/font flicker when hovering near the top edge.
        var scrolled = headerScrolled ? offsetY > 6 : offsetY > 18;
        if (headerScrolled == scrolled) return;
        headerScrolled = scrolled;
        ApplyScrollGlassBar(top, scrolled);
        if (backCircle is not null) StyleTitlebarIconCircle(backCircle, scrolled);
        foreach (var (circle, isActive) in toolIcons)
            StyleTitlebarIconCircle(circle, scrolled, isActive);
        if (GetFrostedBackdrop(titlePill) is { } pillGlass)
        {
            pillGlass.Active = scrolled;
            pillGlass.LiveBlur = scrolled;
        }
        if (GetFrostedContentHost(titlePill) is { } pillHost)
            pillHost.Padding = scrolled ? new Thickness(12, 0) : new Thickness(2, 0);
        titleText.FontSize = scrolled ? 15 : 18;
        count.FontSize = scrolled ? 11.5 : 12;
    }

    private void UpdateScrollTopPadding()
    {
        var height = top.Bounds.Height > 1 ? top.Bounds.Height : safe.Top + 54;
        photos.TopPadding = height + 8;
    }

    private void StartLoad()
    {
        if (disposed || loadStarted) return;
        loadStarted = true;
        loadingRevealTimer.Start();
        PendingLoad = work.Run(LoadAsync);
    }

    public void OnPageTransitionSettled()
    {
        transitionFallbackTimer.Stop();
        if (disposed) return;
        photos.SetDeferColdThumbnails(false);
        StartLoad();
    }

    private void OnProgress(MobilePhotoLibraryProgress value)
    {
        if (disposed || !loadingVisible) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnProgress(value));
            return;
        }
        if (!loading.IsVisible) return;
        var determinate = value.Total > 0;
        progressBar.IsIndeterminate = !determinate;
        if (determinate) progressBar.Value = value.Fraction;
        status.Text = determinate ? $"正在读取 {value.Completed:N0} / {value.Total:N0} 张照片…" : $"正在读取照片… 已扫描 {value.Completed:N0} 张";
    }

    private async Task LoadAsync()
    {
        try
        {
            var stateSnapshot = shell.CurrentState;
            var orderingSnapshot = ordering;
            var (loaded, built) = await Task.Run(async () =>
            {
                var list = (await library.GetPhotosAsync(albumId, progress, lifetime.Token).ConfigureAwait(false)).ToArray();
                lifetime.Token.ThrowIfCancellationRequested();
                var result = MobileGalleryOrdering.BuildAlbumSnapshot(list, albumName, stateSnapshot, null, orderingSnapshot);
                return (list, result);
            }, lifetime.Token).ConfigureAwait(true);
            if (disposed) return;
            entries = loaded;
            metadata.Clear();
            metadataRead.Clear();
            shell.CacheSystemAlbumPhotos(albumId, albumFingerprint, loaded, orderingSnapshot, stateSnapshot, built);
            if (ordering == orderingSnapshot && ReferenceEquals(shell.CurrentState, stateSnapshot))
                ApplyBuiltResult(built);
            else
                ApplyVisibleEntries();
            count.Text = $"{entries.Length} 张照片";
            loadCompleted = true;
            loadingVisible = false;
            loadingRevealTimer.Stop();
            loading.IsVisible = false;
            QueueIndexIfNeeded();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (disposed) return;
            Console.Error.WriteLine("读取系统相册照片失败 " + ex.GetType().Name);
            loadCompleted = true;
            loadingRevealTimer.Stop();
            loadError = "无法读取相册照片。请检查相册访问权限。";
            progressBar.IsVisible = false;
            status.Text = loadError;
            loading.IsVisible = true;
            count.Text = "读取失败";
        }
    }

    private void ApplyVisibleEntries(bool animateRemoval = false)
    {
        var stateSnapshot = shell.CurrentState;
        var built = MobileGalleryOrdering.BuildAlbumSnapshot(entries, albumName, stateSnapshot, metadata, ordering);
        if (entries.Length > 0 && metadata.Count == 0)
            shell.CacheSystemAlbumPhotos(albumId, albumFingerprint, entries, ordering, stateSnapshot, built);
        ApplyBuiltResult(built, animateRemoval);
    }

    private void ApplyBuiltResult(MobilePhotoListResult built, bool animateRemoval = false)
    {
        byId = built.ById;
        visibleEntries = built.VisibleEntries;
        photos.IsMobileSelectionMode = IsSelectionMode;
        photos.MobileSelectedCount = SelectedCount;
        photos.Present(built.Rows, null, _ => null, null,
            row => byId.TryGetValue(row.Id, out var entry) ? imaging.TryAcquireCachedThumbnail(entry, photos.ThumbnailPixels) : null,
            (row, ct) => byId.TryGetValue(row.Id, out var entry)
                ? imaging.GetThumbnailAsync(entry, photos.ThumbnailPixels, ct) : Task.FromResult<NativePreviewBitmapCache.Lease?>(null),
            id => selectionRanks.GetValueOrDefault(id) > 0,
            (row, pixels, ct) => byId.TryGetValue(row.Id, out var entry)
                ? imaging.GetDiskCachedThumbnailAsync(entry, pixels, ct) : Task.FromResult<NativePreviewBitmapCache.Lease?>(null),
            built.Snapshot,
            animateMobileReflow: animateRemoval);
    }

    private static Button CreateDockAction(string automationName, string label, string icon, Action click, IBrush? ink = null)
    {
        var glyph = Icon(icon, 20, ink);
        var caption = Text(label, 10.5, ink is not null, ink);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        var stack = Column(2.5, glyph, caption);
        stack.HorizontalAlignment = HorizontalAlignment.Center;
        stack.VerticalAlignment = VerticalAlignment.Center;
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.MinHeight = 50;
        button.Padding = new(2, 2);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Content = stack;
        return button;
    }

    private void LaunchSelectionFeature(MobileStudioFeature feature, Control source)
    {
        if (disposed || selection.Count == 0) return;
        shell.LaunchAlbumFeature(this, feature, selection.ToArray(), source);
    }

    private void OnPhotoSelected(string id)
    {
        if (IsSelectionMode)
        {
            ToggleSelectionById(id);
            return;
        }
        OpenPhoto(id);
    }

    private void OnPhotoLongPressed(string id)
    {
        if (disposed || !byId.TryGetValue(id, out var entry)) return;
        shell.PerformHaptic();
        if (SelectionIndex(entry) == 0)
        {
            selection.Add(entry);
            RebuildSelectionRanks();
            RefreshSelectionVisuals();
        }
    }

    private void ToggleSelectionById(string id)
    {
        if (disposed || !byId.TryGetValue(id, out var entry)) return;
        ToggleSelection(entry);
    }

    public void ToggleSelection(MobilePhotoEntry entry)
    {
        if (disposed) return;
        if (SelectionIndex(entry) is var idx && idx > 0) selection.RemoveAt(idx - 1);
        else selection.Add(entry);
        RebuildSelectionRanks();
        RefreshSelectionVisuals();
    }

    private void AddSweptPhotos(string[] ids)
    {
        if (disposed || ids.Length == 0) return;
        var added = false;
        foreach (var id in ids)
        {
            if (byId.TryGetValue(id, out var entry) && SelectionIndex(entry) == 0)
            {
                selection.Add(entry);
                added = true;
            }
        }
        if (!added) return;
        RebuildSelectionRanks();
        RefreshSelectionVisuals();
    }

    private void ToggleSelectAll()
    {
        if (disposed || visibleEntries.Length == 0) return;
        if (visibleEntries.All(entry => SelectionIndex(entry) > 0))
        {
            var visible = visibleEntries.Select(entry => entry.EntryId).ToHashSet(StringComparer.Ordinal);
            selection.RemoveAll(entry => visible.Contains(entry.EntryId));
        }
        else
        {
            selection.AddRange(visibleEntries.Where(entry => SelectionIndex(entry) == 0));
        }
        RebuildSelectionRanks();
        RefreshSelectionVisuals();
    }

    public void ClearSelection()
    {
        if (disposed || selection.Count == 0) return;
        selection.Clear();
        RebuildSelectionRanks();
        RefreshSelectionVisuals();
    }

    private void RebuildSelectionRanks()
    {
        selectionRanks.Clear();
        for (var i = 0; i < selection.Count; i++)
            selectionRanks[selection[i].EntryId] = i + 1;
    }

    private void RefreshSelectionVisuals()
    {
        var selecting = IsSelectionMode;
        normalBar.IsVisible = !selecting;
        selectionBar.IsVisible = selecting;
        selectionBottomBar.IsVisible = selecting;
        UpdateBottomPadding();
        if (selecting)
        {
            selectionCountText.Text = $"已选 {SelectedCount} 张";
            var allSelected = visibleEntries.Length > 0 && visibleEntries.All(entry => SelectionIndex(entry) > 0);
            selectAllLabel.Text = allSelected ? "取消全选" : "全选";
            AutomationProperties.SetName(selectAllBtn, selectAllLabel.Text);
            selMoreLabel.Text = $"更多 {SelectedCount}";
            AutomationProperties.SetName(selMoreBtn, $"功能抽屉拉手，已选 {SelectedCount} 张");
        }
        photos.IsMobileSelectionMode = selecting;
        photos.MobileSelectedCount = SelectedCount;
        photos.RefreshMobileVisuals();
        shell.RefreshAlbumDrawerIfOpen(this, selection);
    }

    internal void RefreshVisuals()
    {
        if (!disposed) photos.RefreshMobileVisuals();
    }

    internal bool RemoveEntriesInPlace(IReadOnlySet<string> ids, IReadOnlySet<string> sourcePaths, out MobilePhotoEntry[] remainingEntries)
    {
        remainingEntries = entries;
        if (disposed || (ids.Count == 0 && sourcePaths.Count == 0)) return false;

        bool Matches(MobilePhotoEntry entry) =>
            ids.Contains(entry.EntryId) || (!string.IsNullOrEmpty(entry.SourceUriOrPath) && sourcePaths.Contains(entry.SourceUriOrPath));

        if (!entries.Any(Matches)) return false;
        var removedIds = entries.Where(Matches).Select(entry => entry.EntryId).ToArray();
        entries = entries.Where(entry => !Matches(entry)).ToArray();
        remainingEntries = entries;
        foreach (var id in removedIds)
        {
            metadata.Remove(id);
            metadataRead.Remove(id);
        }
        if (selection.RemoveAll(Matches) > 0)
            RebuildSelectionRanks();
        count.Text = $"{entries.Length} 张照片";
        ApplyVisibleEntries(animateRemoval: true);
        RefreshSelectionVisuals();
        return true;
    }

    internal Rect? CaptureTileBounds(string entryId) =>
        photos.TryGetTileViewportRect(entryId, out var r) && photos.TranslatePoint(r.TopLeft, shell.PageHost) is { } tl
            ? new Rect(tl, r.Size)
            : null;

    private void QueueIndexIfNeeded()
    {
        if (disposed || entries.Length == 0 || !MobileGalleryOrdering.NeedsMetadata(ordering)) return;
        _ = work.Run(IndexMetadataAsync);
    }

    private void FlushPendingMetadataRefresh()
    {
        if (disposed || !pendingMetadataRefresh || photos.IsViewportMoving || FrostedGlassBackdrop.IsScrolling) return;
        pendingMetadataRefresh = false;
        if (MobileGalleryOrdering.NeedsMetadata(ordering))
            ApplyVisibleEntries();
    }

    private async Task IndexMetadataAsync()
    {
        if (indexing is not null || entries.Length == 0) return;
        var requested = entries;
        var current = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        indexing = current;
        var ct = current.Token;
        try
        {
            var nextUpdate = Environment.TickCount64;
            foreach (var batch in requested.Where(entry => !metadataRead.Contains(entry.EntryId)).Chunk(16))
            {
                var results = await Task.WhenAll(batch.Select(async entry => (entry.EntryId, await imaging.ReadMetadataAsync(entry, ct))));
                ct.ThrowIfCancellationRequested();
                foreach (var (id, result) in results)
                {
                    metadataRead.Add(id);
                    if (result is not null) metadata[id] = result;
                }
                if (Environment.TickCount64 >= nextUpdate)
                {
                    nextUpdate = Environment.TickCount64 + 350;
                    Notify();
                }
            }
            Notify();

            void Notify()
            {
                if (disposed || !MobileGalleryOrdering.NeedsMetadata(ordering)) return;
                // Avoid re-grouping or shifting offsets mid-scroll (prevents vertical jitter & inertia cancellation).
                if (photos.IsViewportMoving || FrostedGlassBackdrop.IsScrolling)
                {
                    pendingMetadataRefresh = true;
                    return;
                }
                pendingMetadataRefresh = false;
                ApplyVisibleEntries();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(indexing, current)) indexing = null;
            current.Dispose();
        }
    }

    private void OpenPhoto(string id)
    {
        if (!byId.TryGetValue(id, out var entry)) return;
        var activeList = visibleEntries.Length > 0 ? visibleEntries : entries;
        var index = Array.FindIndex(activeList, item => item.EntryId == entry.EntryId);
        if (index >= 0)
        {
            var viewer = new MobilePhotoViewerPage(shell, imaging, activeList, index, albumPage: this);
            var origin = CaptureTileBounds(entry.EntryId);
            shell.PushPage(viewer, origin, () => CaptureTileBounds(viewer.CurrentEntry.EntryId) ?? origin);
        }
    }

    private void UpdateThumbnailPixels()
    {
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var edgePx = photos.MobileCellEdge * scale;
        photos.SetThumbnailPixels(isListView || edgePx <= 170 ? 160 : edgePx <= 340 ? 320 : 480);
    }

    private void UpdateBottomPadding()
    {
        photos.BottomPadding = IsSelectionMode
            ? 110 + Math.Max(0, safe.Bottom - 18)
            : 24;
    }

    public void ApplySafeArea(Thickness padding)
    {
        safe = MobileSafeArea.Normalize(padding);
        top.Padding = new Thickness(safe.Left, safe.Top, safe.Right, 0);
        scroll.Padding = new Thickness(0, 0, 0, Math.Max(safe.Bottom, 12));
        selectionBottomBar.Padding = new Thickness(safe.Left, 0, safe.Right, Math.Max(safe.Bottom, 18));
        UpdateBottomPadding();
        UpdateScrollTopPadding();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        loadingVisible = false;
        loadingRevealTimer.Stop();
        transitionFallbackTimer.Stop();
        indexing?.Cancel();
        lifetime.Cancel();
        photos.ClearThumbnails();
        photos.Present([], null, _ => null, null);
        PendingDisposal = DrainAsync();
    }

    private async Task DrainAsync()
    {
        try { await work.DrainAsync(); }
        finally { lifetime.Dispose(); }
    }
}
