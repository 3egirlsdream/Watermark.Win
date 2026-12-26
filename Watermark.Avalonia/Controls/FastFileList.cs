using System.Diagnostics;
using Avalonia;
using Avalonia.Threading;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

internal readonly record struct MobileTileBadges(int SelectionIndex, bool Favorite, int Rating, bool HasColorRecipe, string? FormatBadge);

/// <summary>FKFinder's viewport drawing model with the gallery's layout, thumbnail leases and native interaction targets.</summary>
internal sealed partial class FastFileList : Panel, ILogicalScrollable
{
    internal const double ListRowHeight = 36;
    internal const double MobileListRowHeight = 54;
    private const int OverscanRows = 2;

    private static readonly IBrush HoverFill = StudioTheme.HoverSurface;
    private static readonly IBrush SelectedFill = StudioTheme.AccentSoft;
    private static readonly IBrush SelectedHoverFill = StudioTheme.AccentSoftHover;
    private static readonly IBrush AlternateRowFill = StudioTheme.AlternateRowSurface;
    private static readonly IBrush PhotoHairlineBorder = new SolidColorBrush(Color.FromArgb(24, 15, 23, 42));
    private static readonly IBrush PhotoHoverBorder = new SolidColorBrush(Color.FromArgb(92, 36, 99, 212));
    private static readonly IBrush PhotoSelectedTint = new SolidColorBrush(Color.FromArgb(20, 36, 99, 212));
    private static readonly IBrush PhotoInnerHighlight = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255));
    private static readonly BoxShadows PhotoHoverShadow = BoxShadows.Parse("0 3 10 -2 #1F0F172A, 0 1 3 0 #140F172A");
    private static readonly BoxShadows PhotoSelectedShadow = BoxShadows.Parse("0 3 12 -2 #362463D4, 0 1 4 0 #1E2463D4");
    private static readonly Pen FocusOutline = new(StudioTheme.AccentPressed, 2);

    private readonly Dictionary<string, Tile> realized = new(StringComparer.Ordinal);
    private readonly Stack<Tile> spareTiles = new();
    private readonly Canvas interactionLayer = new();
    private readonly TranslateTransform scrollTranslation = new();
    private readonly TranslateTransform drawingTranslation = new();
    private readonly DrawingLayer drawing;
    private readonly CaptionLayer captions;
    private readonly CaptionLayer captionBlur;
    private (int First, int End, int HeaderStart, int HeaderEnd) realizedRange;
    private (int First, int End) thumbnailViewport;
    private bool refreshThumbnails;
    private IReadOnlyList<DesktopAssetRow> original = [];
    private IReadOnlyList<DesktopAssetRow> items = [];
    private Dictionary<string, int> indices = new(StringComparer.Ordinal);
    private HashSet<string> visibleMemberIds = new(StringComparer.Ordinal);
    private Func<DesktopAssetRow, IImage?> thumbnail = _ => null;
    private Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? acquireThumbnail;
    private Func<string, bool>? hasWatermark;
    private Func<string, bool>? isSelected;
    private Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? loadThumbnail;
    private Func<DesktopAssetRow, int, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? loadCachedThumbnail;
    public event Action<string>? Activated;
    private string? currentId;
    private double? pendingSize;
    internal Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? AcquireMovingThumbnail { get; set; }
    private readonly DispatcherTimer viewportIdle = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(90) };
    private bool sizing;
    private long lastViewportInput;
    internal bool IsViewportMoving => Stopwatch.GetElapsedTime(lastViewportInput) < viewportIdle.Interval;
    internal PhotoGridAppearance PreviewAppearance => pendingSize is { } size ? Appearance with { Size = size } : Appearance;
    private Size viewport;
    private double drawingOffset;
    private double mobileRealizationOffset;
    private bool mobileSlotSyncQueued;
    private bool mobileThumbnailRefreshQueued;
    private readonly Dictionary<string, double> thumbnailRatios = new(StringComparer.Ordinal);
    private readonly DispatcherTimer ratioRefresh = new() { Interval = TimeSpan.FromMilliseconds(75) };
    private Dictionary<string, Rect>? morphStarts;
    private long morphStart;
    private int morphGeneration;
    internal Func<bool>? ReduceMotion { get; set; }
    internal PhotoGridAppearance Appearance { get; private set; } = PhotoGridAppearance.SidebarDefault;

    private double offset;
    private DesktopMediaStrip.ScrollPosition? pendingScrollPosition;
    private string? preferredLayoutAnchor;
    private string? pendingFocusId;
    private Tile? hovered;
    private ContextMenu? openMenu;
    private bool isListView;

    public event Action<string>? Selected;
    public event Action<string>? Toggled;
    public event Action<string, Control>? Hovered;
    public event Action? HoverEnded;
    public event Action? MenuClosed;
    public Func<string, IReadOnlyList<Control>>? CreateMediaCommands { get; set; }

    private bool mobileMode;
    private int mobileColumns = 3;
    private double bottomPadding;
    private double topPadding;
    private readonly Dictionary<string, int> sweepPreviewRanks = new(StringComparer.Ordinal);
    internal bool MobileMode
    {
        get => mobileMode;
        set
        {
            if (mobileMode == value) return;
            mobileMode = value;
            Background = value ? Brushes.Transparent : StudioTheme.CardSurface;
            interactionLayer.IsVisible = !value;
            interactionLayer.IsHitTestVisible = !value;
            ClearRealizedTiles();
            ClearMobileSlots();
            ArrangeRows();
            InvalidateMeasure();
            InvalidateRows();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
    }
    internal int MobileColumns
    {
        get => mobileColumns;
        set
        {
            var next = Math.Max(1, value);
            if (mobileColumns == next) return;
            mobileColumns = next;
            if (!mobileMode) return;
            ArrangeRows();
            refreshThumbnails = true;
            InvalidateMeasure();
            InvalidateRows();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
    }
    internal double BottomPadding
    {
        get => bottomPadding;
        set
        {
            var next = Math.Max(0, value);
            if (Math.Abs(bottomPadding - next) < 0.1) return;
            bottomPadding = next;
            RaiseScrollInvalidated(EventArgs.Empty);
        }
    }
    internal double TopPadding
    {
        get => topPadding;
        set
        {
            var next = Math.Max(0, value);
            if (Math.Abs(topPadding - next) < 0.5) return;
            topPadding = next;
            if (!mobileMode) return;
            ArrangeRows();
            InvalidateMeasure();
            InvalidateRows();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
    }
    internal bool IsMobileSelectionMode { get; set; }
    internal int MobileSelectedCount { get; set; }
    internal Func<string, MobileTileBadges>? GetMobileTileBadges { get; set; }
    internal event Action<string>? LongPressed;
    internal event Action<string[]>? SweepSelected;
    internal event Action<double>? ScrollOffsetChanged;
    internal event Action? ViewportSettled;
    internal int RealizedTileCount => mobileMode ? mobileSlots.Count : realized.Count;
    internal int EffectiveGridColumns => groups.Columns;
    private double MobileGridGap => mobileColumns <= 2 ? 6.0 : mobileColumns == 3 ? 4.0 : 3.0;
    private double MobileGridSidePadding => mobileColumns <= 3 ? 12.0 : 6.0;

    internal double MobileCellEdge
    {
        get
        {
            if (isListView) return 54;
            var cols = Math.Max(1, mobileColumns);
            var side = MobileGridSidePadding;
            var gap = MobileGridGap;
            var inner = Math.Max(0, viewport.Width - side * 2);
            return Math.Max(44, (inner - gap * (cols - 1)) / cols);
        }
    }

    internal void RefreshMobileVisuals()
    {
        if (!mobileMode) return;
        InvalidateRows();
    }

    internal string? HitTestMediaId(Point viewportPoint)
    {
        if (!new Rect(viewport).Contains(viewportPoint)) return null;
        var index = groups.IndexAt(viewportPoint + new Vector(0, offset));
        return index >= 0 && index < items.Count ? items[index].Id : null;
    }

    internal void SetSweepPreview(IReadOnlyList<string>? ids)
    {
        sweepPreviewRanks.Clear();
        if (ids is not null)
        {
            for (var i = 0; i < ids.Count; i++)
                sweepPreviewRanks[ids[i]] = MobileSelectedCount + i + 1;
        }
        InvalidateRows();
    }

    public FastFileList()
    {
        Background = StudioTheme.CardSurface;
        ClipToBounds = true;
        drawing = new DrawingLayer(this)
        {
            IsHitTestVisible = false, RenderTransform = drawingTranslation, RenderTransformOrigin = RelativePoint.TopLeft
        };
        captionBlur = new CaptionLayer(this, blur: true)
        {
            IsVisible = false, IsHitTestVisible = false, Effect = new BlurEffect { Radius = 6 }
        };
        captions = new CaptionLayer(this, blur: false) { IsVisible = false, IsHitTestVisible = false };
        Children.Add(drawing);
        Children.Add(captionBlur);
        Children.Add(captions);
        interactionLayer.RenderTransform = scrollTranslation;
        interactionLayer.RenderTransformOrigin = RelativePoint.TopLeft;
        Children.Add(interactionLayer);
        ConfigureBoxSelection();
        ConfigureMobileInput();
        viewportIdle.Tick += (_, _) => ResumeAfterScroll();
        ratioRefresh.Tick += (_, _) =>
        {
            if (IsViewportMoving && Appearance.Compact && !isListView) return;
            ratioRefresh.Stop();
            if (!Appearance.Compact || isListView) return;
            ApplyWaterfallRatios();
        };
        ActualThemeVariantChanged += (_, _) =>
        {
            if (!mobileMode) return;
            ClearTextLayouts();
            InvalidateRows();
        };
    }

    private readonly PhotoGroupLayout groups = new();
    private readonly Dictionary<int, TextBlock> headers = [];
    private bool Grouped => groups.HasHeaders;
    internal IReadOnlyList<DesktopAssetRow> SourceRows => original;
    internal IReadOnlyList<DesktopAssetRow> VisibleRows => items;
    internal int FilteredSourceCount { get; private set; }
    internal bool RowSelected(DesktopAssetRow row) => isSelected?.Invoke(row.Id) ?? row.IsSelected;
    internal bool TryGetVisibleRow(string id, out DesktopAssetRow row)
    {
        if (indices.TryGetValue(id, out var index) && index >= 0 && index < items.Count)
        {
            row = items[index];
            return true;
        }
        row = null!;
        return false;
    }
    internal bool ContainsVisibleId(string id) => indices.ContainsKey(id) || visibleMemberIds.Contains(id);
    internal PhotoFilter Filter { get; private set; } = PhotoFilter.All;
    internal bool MergePhotos { get; private set; }

    internal void SetFilter(PhotoFilter filter)
    {
        if (Filter == filter) return;
        Filter = filter;
        CloseMenus();
        UpdateItems(keepAnchor: false);
    }

    internal void SetMergePhotos(bool merge)
    {
        if (MergePhotos == merge) return;
        MergePhotos = merge;
        CloseMenus();
        UpdateItems(keepAnchor: true);
    }

    internal bool HasTileKeyboardFocus() =>
        realized.Values.Any(tile => tile.ItemHasFocus);

    internal void FocusItem(string id)
    {
        pendingFocusId = id;
        if (realized.TryGetValue(id, out var tile) && tile.Focusable && tile.IsEffectivelyVisible)
        {
            pendingFocusId = null;
            tile.Focus();
            InvalidateRows();
        }
        else
        {
            InvalidateMeasure();
        }
    }

    internal PhotoListOptions Options { get; private set; } = new();
    internal PhotoListWidths EffectiveColumns { get; private set; }
    internal PhotoListColumnLayout ColumnLayout { get; private set; } = new();

    internal void SetColumnLayout(PhotoListColumnLayout layout)
    {
        if (ColumnLayout == layout) return;
        ColumnLayout = layout;
        UpdateColumnWidths();
    }

    private void UpdateColumnWidths(bool notify = true)
    {
        if (!isListView) return;
        var effective = ColumnLayout.Fit(viewport.Width, ShowFileColumns);
        if (EffectiveColumns == effective) return;
        EffectiveColumns = effective;
        InvalidateMeasure();
        InvalidateRows();
        if (notify) RaiseScrollInvalidated(EventArgs.Empty);
    }

    public bool ShowFileColumns { get; private set; }

    public void SetFileColumns(bool visible)
    {
        if (ShowFileColumns == visible) return;
        ShowFileColumns = visible;
        UpdateColumnWidths();
    }

    internal void SetOptions(PhotoListOptions options)
    {
        if (Options == options) return;
        Options = options;
        CloseMenus();
        UpdateItems(keepAnchor: false);
    }

    public bool IsListView
    {
        get => isListView;
        set
        {
            if (isListView == value) return;
            EndBoxSelection();
            CancelWaterfallRead();
            isListView = value;
            if (!value && Appearance.Compact) groups.SetRatios(items, thumbnailRatios);
            CloseMenus();
            ClearRealizedTiles();
            pendingScrollPosition = null;
            preferredLayoutAnchor = null;
            var offsetChanged = Math.Abs(offset) > 0.0001;
            offset = 0;
            drawingOffset = 0;
            scrollTranslation.Y = 0;
            StopMorph();
            UpdateColumnWidths();
            ArrangeRows();
            refreshThumbnails = true;
            InvalidateMeasure();
            InvalidateRows();
            RaiseScrollInvalidated(EventArgs.Empty);
            if (offsetChanged) ScrollOffsetChanged?.Invoke(0);
        }
    }

    public void Present(IReadOnlyList<DesktopAssetRow> media, string? currentMediaId,
        Func<DesktopAssetRow, IImage?> getThumbnail, Func<string, bool>? getHasWatermark,
        Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? getThumbnailLease = null,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? load = null, Func<string, bool>? selection = null,
        Func<DesktopAssetRow, int, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? loadCached = null,
        PhotoListSnapshot? snapshot = null,
        bool animateMobileReflow = false)
    {
        var optionsChanged = snapshot is not null && Options != snapshot.Options;
        if (optionsChanged)
        {
            Options = snapshot!.Options;
            CloseMenus();
        }
        var sameRows = ReferenceEquals(original, media);
        isSelected = selection;
        loadThumbnail = load;
        loadCachedThumbnail = loadCached;
        original = media;
        currentId = currentMediaId;
        thumbnail = getThumbnail;
        acquireThumbnail = getThumbnailLease;
        hasWatermark = getHasWatermark;
        if (sameRows && !optionsChanged)
        {
            RealizeTiles(refresh: true);
            InvalidateRows();
        }
        else UpdateItems(keepAnchor: !optionsChanged, snapshot: snapshot, animateMobileReflow: animateMobileReflow && !optionsChanged);
    }

    private void ClearRealizedTiles()
    {
        if (mobileMode) ClearMobileSlots();
        foreach (var tile in realized.Values.ToArray())
        {
            EndHover(tile);
            tile.ContextMenu?.Close();
            tile.SetThumbnail(null, null);
            DetachTile(tile);
        }
        realized.Clear();
        spareTiles.Clear();
    }

    private void UpdateItems(bool keepAnchor = true, PhotoListSnapshot? snapshot = null, bool animateMobileReflow = false)
    {
        EndBoxSelection();
        Dictionary<string, Rect>? reflowStarts = null;
        if (mobileMode && animateMobileReflow && keepAnchor && items.Count > 0
            && ReduceMotion?.Invoke() != true && viewport.Width > 1 && viewport.Height > 1)
        {
            reflowStarts = new Dictionary<string, Rect>(mobileSlots.Count, StringComparer.Ordinal);
            foreach (var (id, slot) in mobileSlots)
            {
                if (slot.Index >= 0 && slot.Index < items.Count)
                    reflowStarts[id] = MovingBounds(id, TileBounds(slot.Index));
            }
        }
        StopMorph();
        CancelWaterfallRead();
        waterfallHeaderMisses.Clear();
        var (anchorIndex, anchorY) = Anchor();
        var anchor = keepAnchor && anchorIndex >= 0 ? items[anchorIndex].Id : null;
        List<(string Id, double Y)>? fallbackAnchors = null;
        if (keepAnchor && items.Count > 0 && offset > 0)
        {
            var (visFirst, visEnd) = VisibleRange();
            var limit = Math.Min(visEnd, visFirst + 16);
            if (limit > visFirst + 1)
            {
                fallbackAnchors = new List<(string Id, double Y)>(limit - visFirst - 1);
                for (var i = visFirst + 1; i < limit; i++)
                    fallbackAnchors.Add((items[i].Id, TileBounds(i).Y));
            }
        }
        if (snapshot is null || snapshot.Options != Options || snapshot.Filter != Filter
            || snapshot.MergePhotos != MergePhotos || !ReferenceEquals(snapshot.Rows, original))
            snapshot = new PhotoListSnapshot(original, Options, Filter, MergePhotos);
        items = snapshot.VisibleRows;
        FilteredSourceCount = snapshot.FilteredSourceCount;
        if (mobileMode && items.Count == 0) ClearTextLayouts();
        if (!keepAnchor || items.Count == 0)
        {
            pendingScrollPosition = null;
            preferredLayoutAnchor = null;
        }
        indices = new Dictionary<string, int>(items.Count, StringComparer.Ordinal);
        visibleMemberIds = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        for (var index = 0; index < items.Count; index++)
        {
            var row = items[index];
            indices.Add(row.Id, index);
            if (row.MergeGroup is { MemberPaths.Length: > 0 } group)
            {
                foreach (var member in group.MemberPaths)
                    visibleMemberIds.Add(member);
            }
        }
        if (preferredLayoutAnchor is { } preferred && !indices.ContainsKey(preferred)) preferredLayoutAnchor = null;
        foreach (var header in headers.Values) interactionLayer.Children.Remove(header);
        headers.Clear();
        groups.Reset(snapshot.Sections, Options.Group);
        if (thumbnailRatios.Count > 0)
        {
            var keys = items.Select(item => item.ThumbnailKey ?? item.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var key in thumbnailRatios.Keys.Where(key => !keys.Contains(key)).ToArray()) thumbnailRatios.Remove(key);
        }
        if (!isListView && Appearance.Compact) groups.SetRatios(items, thumbnailRatios);
        ArrangeRows();
        double anchored;
        if (anchor is not null && indices.TryGetValue(anchor, out var newIndex))
        {
            anchored = groups.Bounds(newIndex).Y - anchorY;
        }
        else if (fallbackAnchors is not null && TryResolveFallbackAnchor(fallbackAnchors, out var fallbackOffset))
        {
            anchored = fallbackOffset;
        }
        else
        {
            anchored = keepAnchor ? offset : 0;
        }
        SetOffset(anchored, trackInput: false);
        RealizeTiles(refresh: true);
        if (reflowStarts is { Count: > 0 } && items.Count > 0)
        {
            var moved = false;
            foreach (var (id, startRect) in reflowStarts)
            {
                if (indices.TryGetValue(id, out var idx))
                {
                    var targetRect = TileBounds(idx);
                    if (Math.Abs(targetRect.X - startRect.X) > 0.5 || Math.Abs(targetRect.Y - startRect.Y) > 0.5)
                    {
                        moved = true;
                        break;
                    }
                }
            }
            if (moved)
            {
                morphAnchorIndex = null;
                morphFocalOrigin = new Point(viewport.Width / 2, viewport.Height + Math.Max(80, groups.Stride));
                StartMorph(reflowStarts);
            }
        }
        InvalidateMeasure();
        InvalidateRows();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    private bool TryResolveFallbackAnchor(List<(string Id, double Y)> candidates, out double resolvedOffset)
    {
        foreach (var (id, y) in candidates)
        {
            if (indices.TryGetValue(id, out var idx))
            {
                resolvedOffset = groups.Bounds(idx).Y - y;
                return true;
            }
        }
        resolvedOffset = 0;
        return false;
    }

    public void ClearThumbnails()
    {
        CancelWaterfallRead();
        viewportIdle.Stop();
        if (mobileMode) ClearMobileThumbnails();
        foreach (var tile in realized.Values)
        {
            tile.SetThumbnail(null, null);
        }
    }

    public void CloseMenus()
    {
        openMenu?.Close();
        EndHover();
    }

    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public bool IsLogicalScrollEnabled => true;
    public Size Viewport => viewport;
    public Size Extent => new(viewport.Width, groups.Height > 0 ? groups.Height + bottomPadding : 0);
    public Size ScrollSize => new(0, Math.Max(1, groups.Stride));
    public Size PageScrollSize => new(0, Math.Max(groups.Stride, viewport.Height - groups.Stride));
    public event EventHandler? ScrollInvalidated;
    public void RaiseScrollInvalidated(EventArgs e) => ScrollInvalidated?.Invoke(this, e);

    public Vector Offset
    {
        get => new(0, offset);
        set
        {
            var previousVisible = mobileMode ? default : VisibleRange();
            var wasMorphing = morphStarts is not null;
            if (!SetOffset(value.Y)) return;
            preferredLayoutAnchor = null;
            StopMorph();
            if (RealizationRange() != realizedRange)
            {
                if (mobileMode) QueueMobileSlotSync();
                else InvalidateMeasure();
            }
            else if (ScrollingThumbnailViewportChanged())
            {
                if (mobileMode) QueueMobileThumbnailRefresh();
                else InvalidateMeasure();
            }
            if (wasMorphing || !mobileMode && (captionBlur.IsVisible || previousVisible != VisibleRange())) InvalidateRows();
            // Avoid re-entering ScrollContentPresenter.UpdateFromScrollable -> ScrollViewer.CalculatedPropertiesChanged
            // on every 120Hz touch move when the incoming offset was accepted without clamping.
            if (!mobileMode || Math.Abs(offset - value.Y) > 0.001)
                RaiseScrollInvalidated(EventArgs.Empty);
        }
    }

    private bool SetOffset(double value, bool trackInput = true)
    {
        var next = double.IsFinite(value) ? Math.Clamp(value, 0, Math.Max(0, Extent.Height - viewport.Height)) : 0;
        if (Math.Abs(offset - next) < 0.0001) return false;
        offset = next;
        if (mobileMode)
        {
            // RenderTransform mutations still invoke Visual.InvalidateVisual() in Avalonia 12.
            // Keep drawingTranslation at 0 and draw directly at the device-pixel-snapped offset
            // so mid-scroll and post-stop coordinate rebases never produce ±1px jitter.
            drawingOffset = offset;
            if (drawingTranslation.Y != 0) drawingTranslation.Y = 0;
            drawing.InvalidateVisual();
        }
        else
        {
            scrollTranslation.Y = -offset;
            drawingTranslation.Y = drawingOffset - offset;
        }
        if (trackInput) lastViewportInput = Stopwatch.GetTimestamp();
        if (trackInput && AcquireMovingThumbnail is not null && !viewportIdle.IsEnabled)
            viewportIdle.Start();
        CloseMenus();
        ScrollOffsetChanged?.Invoke(offset);
        return true;
    }

    private void ResumeAfterScroll()
    {
        if (IsViewportMoving) return;
        viewportIdle.Stop();
        // Resolve cold misses after layout has selected the final visible and overscan rows.
        refreshThumbnails = true;
        if (mobileMode)
        {
            SyncMobileSlots(refresh: true);
        }
        else
        {
            InvalidateRows();
            InvalidateMeasure();
        }
        ViewportSettled?.Invoke();
    }

    public bool BringIntoView(Control target, Rect targetRect)
    {
        // Touch focus on a partially visible tile must not scroll the mobile grid.
        if (mobileMode) return true;
        var tile = InteractionTile(target);
        return tile is not null && Owns(tile) && ScrollToTile(tile.Index);
    }

    public Control? GetControlInDirection(NavigationDirection direction, Control? from) => null;

    private bool ScrollToTile(int index)
    {
        var previous = offset;
        var top = TileBounds(index).Y + offset;
        var itemHeight = groups.Bounds(index).Height;
        if (top < offset) Offset = new Vector(0, top);
        else if (top + itemHeight > offset + viewport.Height) Offset = new Vector(0, top + itemHeight - viewport.Height);
        return previous != offset;
    }

    internal int ThumbnailPixels { get; private set; } = 160;
    internal void SetThumbnailPixels(int value)
    {
        if (ThumbnailPixels == value) return;
        ThumbnailPixels = value;
        refreshThumbnails = true;
        if (mobileMode) SyncMobileSlots(refresh: true);
        else InvalidateMeasure();
    }

    private void ArrangeRows()
    {
        if (mobileMode)
        {
            var gap = isListView ? 0 : MobileGridGap;
            var side = isListView ? 0 : MobileGridSidePadding;
            groups.Arrange(viewport.Width, Appearance, isListView,
                fixedColumnCount: isListView ? 0 : mobileColumns,
                customListRowHeight: MobileListRowHeight,
                customGap: gap,
                sidePadding: side,
                startPadding: isListView ? topPadding : topPadding);
        }
        else groups.Arrange(viewport.Width, Appearance, isListView);
    }
    private Rect TileBounds(int index) => groups.Bounds(index).Translate(new Vector(0, -offset));

    public bool TryGetTileViewportRect(string mediaId, out Rect rect)
    {
        if (indices.TryGetValue(mediaId, out var index) && index >= 0 && index < items.Count)
        {
            rect = TileBounds(index);
            return rect.Width > 0 && rect.Height > 0;
        }
        rect = default;
        return false;
    }
    private (int First, int End) VisibleRange() => groups.Range(offset, offset + viewport.Height);
    private bool ScrollingThumbnailViewportChanged() =>
        viewportIdle.IsEnabled && loadCachedThumbnail is not null && VisibleRange() != thumbnailViewport;

    internal DesktopMediaStrip.ScrollPosition CaptureScrollPosition(string? preferredPhoto)
    {
        var (first, end) = VisibleRange();
        if (first == end) return new(null, 0, offset);
        var index = preferredPhoto is not null && indices.TryGetValue(preferredPhoto, out var preferred)
            && TileBounds(preferred).Intersects(new Rect(viewport)) ? preferred : first;
        return new(items[index].Id, TileBounds(index).Y, offset);
    }

    internal void RestoreScrollPosition(DesktopMediaStrip.ScrollPosition position)
    {
        pendingScrollPosition = position;
        InvalidateMeasure();
    }

    private void ApplyPendingScrollPosition()
    {
        if (pendingScrollPosition is not { } position || viewport.Width <= 0 || viewport.Height <= 0) return;
        pendingScrollPosition = null;
        preferredLayoutAnchor = null;
        var target = position.Offset;
        if (position.PhotoId is { } photo && indices.TryGetValue(photo, out var index))
        {
            preferredLayoutAnchor = photo;
            var bounds = groups.Bounds(index);
            var y = Math.Clamp(position.ViewportY, Math.Min(0, 1 - bounds.Height), Math.Max(0, viewport.Height - 1));
            target = bounds.Y - y;
        }
        if (!SetOffset(target, trackInput: false)) return;
        StopMorph();
        InvalidateRows();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    private (int First, double Y) Anchor()
    {
        // Preserve the same photo through successive reflows until the list is scrolled.
        if (preferredLayoutAnchor is { } photo && indices.TryGetValue(photo, out var preferred))
            return (preferred, TileBounds(preferred).Y);
        if (offset <= 0 || items.Count == 0) return (-1, 0);
        var index = VisibleRange().First;
        return (index, TileBounds(index).Y);
    }

    private void Reflow((int First, double Y) anchor, bool trackInput = true)
    {
        ArrangeRows();
        SetOffset(anchor.First >= 0 ? groups.Bounds(anchor.First).Y - anchor.Y : offset, trackInput);
    }

    internal void PreviewSize(double size)
    {
        SetSizing(true);
        pendingSize = size;
        lastViewportInput = Stopwatch.GetTimestamp();
        InvalidateMeasure();
    }

    private void SetSizing(bool value)
    {
        if (sizing == value) return;
        sizing = value;
        InvalidateRows();
    }

    private void ApplyPendingSize()
    {
        if (pendingSize is not { } size) return;
        pendingSize = null;
        ApplyAppearance(Appearance with { Size = size }, animate: false);
    }

    internal void CommitSizePreview()
    {
        if (!sizing) return;
        ApplyPendingSize();
        refreshThumbnails = true;
        SetSizing(false);
        InvalidateMeasure();
    }

    internal void SetAppearance(PhotoGridAppearance value, bool animate)
    {
        pendingSize = null;
        if (sizing)
        {
            SetSizing(false);
            refreshThumbnails = true;
            InvalidateMeasure();
        }
        ApplyAppearance(value, animate);
    }

    private void ApplyAppearance(PhotoGridAppearance value, bool animate)
    {
        value = value.Normalize();
        if (Appearance == value) return;
        if (value == (Appearance with { GlassCaption = value.GlassCaption }))
        {
            Appearance = value;
            InvalidateRows();
            return;
        }
        var anchor = Anchor();
        var start = !isListView && animate && ReduceMotion?.Invoke() != true && DesktopExportControls.ClientAreaAnimationsEnabled &&
            TopLevel.GetTopLevel(this)?.TryGetPlatformHandle() is { Handle: not 0 }
            ? realized.Values.ToDictionary(tile => tile.MediaId, tile => MovingBounds(tile.MediaId, TileBounds(tile.Index))) : null;
        refreshThumbnails = true;
        if (!value.Compact) CancelWaterfallRead();
        if (value.Compact && !Appearance.Compact) groups.SetRatios(items, thumbnailRatios);
        Appearance = value;
        Reflow(anchor);
        if (!isListView) StartMorph(start);
        InvalidateMeasure();
        InvalidateRows();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    private void RememberRatio(DesktopAssetRow row, IImage image)
    {
        if (row.IsSubAlbum || row.Facts?.Photo is { Width: > 0, Height: > 0 } || image.Size.Height <= 0 || image.Size.Width <= 0) return;
        if (row.WorkspaceMedia is null && ReadGalleryRatio is not null && Appearance.Compact && !isListView) return;
        var key = row.ThumbnailKey ?? row.Id;
        var ratio = image.Size.Width / image.Size.Height;
        ratio = Math.Clamp(ratio, .6, 2.4);
        if (Math.Abs(thumbnailRatios.GetValueOrDefault(key, PhotoGroupLayout.DefaultRatio) - ratio) < .015) return;
        thumbnailRatios[key] = ratio;
        if (Appearance.Compact && !isListView && !ratioRefresh.IsEnabled) ratioRefresh.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        EndBoxSelection();
        DetachMobileInputLifecycle();
        CancelMobilePrimaryGesture();
        mobilePointers.Clear();
        pinchActive = false;
        pinchUsed = false;
        StopPinchSnap();
        ApplyPinchScale(1.0);
        ratioRefresh.Stop();
        StopMorph();
        ClearThumbnails();
        if (!mobileMode) ClearTextLayouts();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachMobileInputLifecycle();
        refreshThumbnails = true;
        InvalidateMeasure();
    }

    private void StartMorph(Dictionary<string, Rect>? start)
    {
        StopMorph();
        if (start is not { Count: > 0 } || TopLevel.GetTopLevel(this) is not { } top) return;
        morphStarts = start;
        morphStart = Stopwatch.GetTimestamp();
        var generation = morphGeneration;
        top.RequestAnimationFrame(Frame);
        void Frame(TimeSpan timestamp)
        {
            if (generation != morphGeneration) return;
            if (Stopwatch.GetElapsedTime(morphStart).TotalMilliseconds >= 240 || !IsEffectivelyVisible) StopMorph();
            else top.RequestAnimationFrame(Frame);
            PositionInteractions();
            InvalidateRows();
        }
    }

    private void StopMorph()
    {
        if (morphStarts is null) return;
        morphStarts = null;
        morphAnchorIndex = null;
        morphGeneration++;
        if (mobileMode)
        {
            refreshThumbnails = true;
            SyncMobileSlots(refresh: true);
        }
        else PositionInteractions();
    }

    private Rect MovingBounds(string id, Rect target)
    {
        if (morphStarts is null) return target;
        var t = Math.Clamp(Stopwatch.GetElapsedTime(morphStart).TotalMilliseconds / 240, 0, 1);
        var remaining = Math.Pow(1 - t, 3);
        if (morphStarts.TryGetValue(id, out var start))
            return new(target.X + (start.X - target.X) * remaining, target.Y + (start.Y - target.Y) * remaining,
                target.Width + (start.Width - target.Width) * remaining, target.Height + (start.Height - target.Height) * remaining);
        if (!mobileMode) return target;
        // Smoothly glide newly entering off-screen tiles toward their final slots from the focal direction.
        var scaleFrom = 0.88 + 0.12 * (1 - remaining);
        var cx = target.Center.X + (target.Center.X - morphFocalOrigin.X) * 0.14 * remaining;
        var cy = target.Center.Y + (target.Center.Y - morphFocalOrigin.Y) * 0.14 * remaining;
        var w = target.Width * scaleFrom;
        var h = target.Height * scaleFrom;
        return new Rect(cx - w / 2, cy - h / 2, w, h);
    }

    private void SetViewport(Size size)
    {
        if (viewport == size) return;
        var anchor = Anchor();
        viewport = size;
        refreshThumbnails = true;
        StopMorph();
        Reflow(anchor);
        UpdateColumnWidths(notify: false);
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        ApplyPendingSize();
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 204;
        var height = double.IsFinite(availableSize.Height) ? availableSize.Height : Math.Min(groups.Height, 600);
        SetViewport(new(width, height));
        // Restore the photo before realizing and loading the new viewport.
        ApplyPendingScrollPosition();
        RealizeTiles();
        drawing.Measure(viewport);
        if (!mobileMode)
        {
            captionBlur.Measure(viewport);
            captions.Measure(viewport);
            if (selectionLayer.IsVisible) selectionLayer.Measure(viewport);
            interactionLayer.Measure(new Size(width, Math.Max(height, groups.Height)));
        }
        return viewport;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (viewport != finalSize)
        {
            SetViewport(finalSize);
            ApplyPendingScrollPosition();
            RealizeTiles();
            if (!mobileMode)
                interactionLayer.Measure(new Size(finalSize.Width, Math.Max(finalSize.Height, groups.Height)));
        }
        var viewportBounds = new Rect(finalSize);
        drawing.Arrange(viewportBounds);
        if (!mobileMode)
        {
            captionBlur.Arrange(viewportBounds);
            captions.Arrange(viewportBounds);
            if (selectionLayer.IsVisible) selectionLayer.Arrange(viewportBounds);
            interactionLayer.Arrange(new Rect(0, 0, finalSize.Width, Math.Max(finalSize.Height, groups.Height)));
        }
        return finalSize;
    }

    private void PositionInteractions()
    {
        foreach (var tile in realized.Values)
        {
            var bounds = groups.Bounds(tile.Index);
            if (morphStarts is not null)
                bounds = MovingBounds(tile.MediaId, TileBounds(tile.Index)).Translate(new Vector(0, offset));
            tile.PositionTargets(bounds, CheckCenter(bounds));
        }
        foreach (var (index, header) in headers)
        {
            Canvas.SetTop(header, groups.Sections[index].Top);
            header.Width = viewport.Width;
        }
    }

    private Point CheckCenter(Rect bounds) => mobileMode
        ? (isListView ? new Point(bounds.Right - 26, bounds.Center.Y) : new Point(bounds.Right - 22, bounds.Y + 22))
        : (isListView ? new Point(bounds.X + PhotoListColumnLayout.SelectionWidth / 2, bounds.Center.Y)
            : new Point(bounds.Right - 17, bounds.Y + 17));

    private void DetachTile(Tile tile)
    {
        var position = interactionLayer.Children.IndexOf(tile);
        interactionLayer.Children.RemoveRange(position, 2);
    }

    private void RealizeTiles(bool refresh = false)
    {
        if (mobileMode)
        {
            SyncMobileSlots(refresh);
            return;
        }
        var range = RealizationRange();
        refresh |= refreshThumbnails;
        refreshThumbnails = false;
        if (!refresh && realizedRange == range)
        {
            if (!ScrollingThumbnailViewportChanged()) return;
            if (mobileMode)
            {
                LoadViewportThumbnails(range.First, ReadyWaterfallEnd(range.First, range.End));
                return;
            }
        }
        if (mobileMode) mobileRealizationOffset = MobileRealizationOrigin;
        realizedRange = range;
        var (first, end, start, last) = range;
        var readyEnd = ReadyWaterfallEnd(first, end);
        if (Grouped)
        {
            foreach (var i in headers.Keys.Where(i => i < start || i > last).ToArray())
            {
                interactionLayer.Children.Remove(headers[i]);
                headers.Remove(i);
            }
            for (var i = start; i <= last; i++)
            {
                if (headers.ContainsKey(i)) continue;
                var title = new TextBlock
                {
                    Text = groups.Sections[i].Label, Opacity = 0, Height = PhotoGroupLayout.HeaderHeight,
                    IsHitTestVisible = false
                };
                AutomationProperties.SetName(title, title.Text);
                AutomationProperties.SetAutomationId(title, "desktop-media-group");
                headers.Add(i, title);
                interactionLayer.Children.Add(title);
            }
        }

        // Keep each button and checkbox together while recycling. Retire interactive tiles so a
        // pointer release, focus indication or open command cannot migrate to a different file.
        var reusable = new Queue<Tile>();
        for (var position = 0; position < interactionLayer.Children.Count && interactionLayer.Children[position] is Tile tile;)
        {
            if (indices.TryGetValue(tile.MediaId, out var index) && index >= first && index < end)
            {
                tile.Index = index;
                position += 2;
                continue;
            }
            var canRecycle = !tile.ItemHasFocus && !tile.ItemHasPointer && !tile.IsPressed
                && !tile.Check.IsPressed && tile.ContextMenu?.IsOpen != true;
            EndHover(tile);
            tile.ContextMenu?.Close();
            tile.SetThumbnail(null, null);
            realized.Remove(tile.MediaId);
            if (canRecycle)
            {
                reusable.Enqueue(tile);
                position += 2;
            }
            else interactionLayer.Children.RemoveRange(position, 2);
        }

        for (var index = first; index < end; index++)
        {
            var item = items[index];
            if (realized.TryGetValue(item.Id, out var tile))
            {
                tile.SetLayoutReady(index < readyEnd);
                if (refresh) PresentTile(tile, item);
                continue;
            }
            if (!reusable.TryDequeue(out tile))
            {
                if (!spareTiles.TryPop(out tile)) tile = new Tile(this, item.Id, index, isListView);
                interactionLayer.Children.InsertRange((index - first) * 2, [tile, tile.Check]);
            }
            tile.MediaId = item.Id;
            tile.Index = index;
            tile.SetLayoutReady(index < readyEnd);
            realized.Add(item.Id, tile);
            PresentTile(tile, item);
        }
        // A zoom can shrink and then grow the viewport within one gesture.
        // Keep a bounded number of detached controls without their rows or bitmap leases.
        var spareLimit = end == first ? 0 : 96;
        foreach (var unused in reusable)
        {
            DetachTile(unused);
            if (spareTiles.Count < spareLimit)
            {
                unused.ForgetRow();
                spareTiles.Push(unused);
            }
        }
        while (spareTiles.Count > spareLimit) spareTiles.Pop();

        // Preserve tab/automation order with one collection move for each contiguous run.
        // Scrolling one row normally just rotates the retained block past the recycled edge.
        for (var i = first; i < end;)
        {
            var position = (i - first) * 2;
            var expected = realized[items[i].Id];
            if (interactionLayer.Children[position] == expected) { i++; continue; }
            var from = interactionLayer.Children.IndexOf(expected);
            var count = 1;
            while (i + count < end && from + count * 2 < interactionLayer.Children.Count &&
                interactionLayer.Children[from + count * 2] == realized[items[i + count].Id]) count++;
            // Rotate the smaller run so scrolling by one row moves just the edge pair(s).
            var gap = from - position;
            var length = count * 2;
            if (gap < length) interactionLayer.Children.MoveRange(position, gap, from + length - 1);
            else interactionLayer.Children.MoveRange(from, length, position);
            i += count;
        }

        PositionInteractions();
        LoadViewportThumbnails(first, readyEnd);
        if (pendingFocusId is { } focusId && realized.TryGetValue(focusId, out var focusTile) && focusTile.Focusable)
        {
            pendingFocusId = null;
            focusTile.Focus();
        }
        InvalidateRows();
    }

    private void QueueMobileSlotSync()
    {
        if (mobileSlotSyncQueued) return;
        if (TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            SyncMobileSlots();
            return;
        }
        mobileSlotSyncQueued = true;
        topLevel.RequestAnimationFrame(_ =>
        {
            mobileSlotSyncQueued = false;
            if (this.IsAttachedToVisualTree() && mobileMode)
                SyncMobileSlots();
        });
    }

    private void QueueMobileThumbnailRefresh()
    {
        if (mobileThumbnailRefreshQueued || TopLevel.GetTopLevel(this) is not { } topLevel) return;
        mobileThumbnailRefreshQueued = true;
        topLevel.RequestAnimationFrame(_ =>
        {
            mobileThumbnailRefreshQueued = false;
            if (this.IsAttachedToVisualTree() && ScrollingThumbnailViewportChanged() && RealizationRange() == realizedRange)
            {
                if (mobileMode) LoadMobileViewportThumbnails(realizedRange.First, realizedRange.End);
                else LoadViewportThumbnails(realizedRange.First, ReadyWaterfallEnd(realizedRange.First, realizedRange.End));
            }
        });
    }

    private void LoadViewportThumbnails(int first, int readyEnd)
    {
        thumbnailViewport = VisibleRange();
        if (loadThumbnail is not { } load) return;

        var (visibleFirst, visibleEnd) = thumbnailViewport;
        visibleFirst = Math.Clamp(visibleFirst, first, readyEnd);
        visibleEnd = Math.Clamp(visibleEnd, visibleFirst, readyEnd);
        LoadRange(visibleFirst, visibleEnd, visible: true);
        LoadRange(first, visibleFirst, visible: false);
        LoadRange(visibleEnd, readyEnd, visible: false);

        void LoadRange(int from, int to, bool visible)
        {
            for (var i = from; i < to; i++)
                realized[items[i].Id].LoadThumbnail(items[i], load, visible);
        }
    }

    private double MobileRealizationOrigin =>
        Math.Abs(offset - mobileRealizationOffset) < Math.Max(260, groups.Stride * 3) ? mobileRealizationOffset : offset;

    private (int First, int End, int HeaderStart, int HeaderEnd) RealizationRange()
    {
        if (mobileMode)
        {
            if (viewport.Width <= 0 || viewport.Height <= 0) return (0, 0, -1, -1);
            // Keep comfortable overscan beyond the hysteresis threshold (including compact 54dp list rows) to avoid frequent mid-fling slot churn.
            var origin = MobileRealizationOrigin;
            var buffer = Math.Max(360, groups.Stride * 4);
            var top = Math.Max(0, origin - buffer);
            var bottom = origin + viewport.Height + buffer;
            var (first, end) = groups.Range(top, bottom);
            return (first, end, Grouped ? groups.SectionAt(top) : -1, Grouped ? groups.SectionAt(bottom) : -1);
        }
        var range = groups.Range(offset, offset + viewport.Height, isListView ? OverscanRows : 1);
        return (range.First, range.End, Grouped ? groups.SectionAt(offset) : -1, Grouped ? groups.SectionAt(offset + viewport.Height) : -1);
    }

    private void PresentTile(Tile tile, DesktopAssetRow item)
    {
        if (loadThumbnail is null)
        {
            var pixels = acquireThumbnail?.Invoke(item);
            tile.SetThumbnail(pixels?.Bitmap ?? thumbnail(item), pixels);
        }
        tile.Present(item, isSelected?.Invoke(item.Id) ?? item.IsSelected, item.Id == currentId, hasWatermark?.Invoke(item.Id) == true);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || items.Count == 0 || e.Source is not Control source
            || InteractionTile(source) is not { } tile || !Owns(tile)) return;
        var page = Math.Max(1, (int)(viewport.Height / Math.Max(1, groups.Stride)) - 1);
        var next = e.Key switch
        {
            Key.Left => groups.Horizontal(tile.Index, -1),
            Key.Right => groups.Horizontal(tile.Index, 1),
            Key.Up => groups.Vertical(tile.Index, -1),
            Key.Down => groups.Vertical(tile.Index, 1),
            Key.Home => 0,
            Key.End => items.Count - 1,
            Key.PageUp => groups.Vertical(tile.Index, -page),
            Key.PageDown => groups.Vertical(tile.Index, page),
            _ => (int?)null
        };
        if (next is null) return;
        var index = next.Value;
        ScrollToTile(index);
        RealizeTiles();
        if (realized.TryGetValue(items[index].Id, out var target))
        {
            (source is TileCheck ? (Control)target.Check : target).Focus(NavigationMethod.Directional);
            e.Handled = true;
        }
    }

    private static Tile? InteractionTile(Control control) => control is TileCheck check ? check.Tile : control as Tile;

    private bool Owns(Tile tile) => realized.TryGetValue(tile.MediaId, out var active) && ReferenceEquals(active, tile);

    protected override AutomationPeer OnCreateAutomationPeer() => new FastListPeer(this);

    private sealed class FastListPeer(FastFileList owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;
        protected override string GetClassNameCore() => nameof(FastFileList);
    }

    private void BeginHover(Tile tile, PointerEventArgs args)
    {
        if (args.Pointer.Type != PointerType.Mouse || args.GetCurrentPoint(tile).Properties.IsLeftButtonPressed
            || openMenu is not null || !IsEffectivelyEnabled || ReferenceEquals(hovered, tile) || !Owns(tile)) return;
        EndHover();
        hovered = tile;
        InvalidateRows();
        Hovered?.Invoke(tile.MediaId, tile);
    }

    private void EndHover(Tile? tile = null)
    {
        if (hovered is null || tile is not null && !ReferenceEquals(hovered, tile)) return;
        hovered = null;
        InvalidateRows();
        HoverEnded?.Invoke();
    }

    internal static FuncControlTemplate<CheckBox> SelectionTemplate() => new((parent, _) =>
    {
        var square = new Border
        {
            Width = 16, Height = 16, CornerRadius = StudioTheme.RadiusSm, BorderThickness = new Thickness(1),
            BoxShadow = StudioTheme.CardShadow,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var mark = new PhosphorIcon("check") { Width = 11, Height = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(mark, Brushes.White);
        var mixed = new PhosphorIcon("minus") { Width = 11, Height = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(mixed, Brushes.White);
        var icon = new Grid { Width = 16, Height = 16, Children = { square, mark, mixed } };
        AutomationProperties.SetAutomationId(icon, "desktop-media-checkbox-square");
        square.Bind(Border.BackgroundProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected =>
            selected != false ? StudioTheme.Accent : StudioTheme.Brush("#F2FFFFFF")));
        square.Bind(Border.BorderBrushProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected =>
            selected != false ? StudioTheme.Accent : StudioTheme.Brush("#C5CBD6")));
        mark.Bind(IsVisibleProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected => selected == true));
        mixed.Bind(IsVisibleProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected => selected is null));
        var frame = new Border { Child = icon, Background = Brushes.Transparent };
        var outline = new DesktopAccountFocusOutline { TargetCornerRadius = StudioTheme.RadiusSm, SnapToDevicePixels = true, IsHitTestVisible = false };
        return new Grid { Children = { frame, outline } };
    });

}
