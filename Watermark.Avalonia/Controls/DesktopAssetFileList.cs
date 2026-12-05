using System.Diagnostics;
using Avalonia;
using Avalonia.Threading;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>Virtualized photo grid and file list sharing selection, keyboard navigation and group headers.</summary>
internal sealed partial class DesktopAssetFileList : Panel, ILogicalScrollable
{
    internal const double ListRowHeight = 36;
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
    private readonly RowBackdropLayer backdropLayer;
    private (int First, int End, int HeaderStart, int HeaderEnd) realizedRange;
    private (int First, int End) thumbnailViewport;
    private bool refreshThumbnails;
    private IReadOnlyList<DesktopAssetRow> original = [];
    private IReadOnlyList<DesktopAssetRow> items = [];
    private Dictionary<string, int> indices = new(StringComparer.Ordinal);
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
    private readonly Dictionary<string, double> thumbnailRatios = new(StringComparer.Ordinal);
    private readonly DispatcherTimer ratioRefresh = new() { Interval = TimeSpan.FromMilliseconds(75) };
    private Dictionary<string, Rect>? morphStarts;
    private long morphStart;
    private int morphGeneration;
    internal Func<bool>? ReduceMotion { get; set; }
    internal PhotoGridAppearance Appearance { get; private set; } = PhotoGridAppearance.SidebarDefault;

    private double offset;
    private Tile? hovered;
    private ContextMenu? openMenu;
    private bool isListView;

    public event Action<string>? Selected;
    public event Action<string>? Toggled;
    public event Action<string, Control>? Hovered;
    public event Action? HoverEnded;
    public event Action? MenuClosed;
    public Func<string, IReadOnlyList<Control>>? CreateMediaCommands { get; set; }

    public DesktopAssetFileList()
    {
        Background = StudioTheme.CardSurface;
        ClipToBounds = true;
        backdropLayer = new RowBackdropLayer(this) { IsHitTestVisible = false };
        Children.Add(backdropLayer);
        ConfigureBoxSelection();
        viewportIdle.Tick += (_, _) => ResumeAfterScroll();
        ratioRefresh.Tick += (_, _) =>
        {
            if (IsViewportMoving && Appearance.Compact && !isListView) return;
            ratioRefresh.Stop();
            if (!Appearance.Compact || isListView) return;
            ApplyWaterfallRatios();
        };
    }

    private readonly PhotoGroupLayout groups = new();
    private readonly Dictionary<int, Control> headers = [];
    private bool Grouped => groups.HasHeaders;
    internal IReadOnlyList<DesktopAssetRow> SourceRows => original;
    internal IReadOnlyList<DesktopAssetRow> VisibleRows => items;
    internal bool RowSelected(DesktopAssetRow row) => isSelected?.Invoke(row.Id) ?? row.IsSelected;
    internal bool ContainsVisibleId(string id) => indices.ContainsKey(id);
    internal PhotoFilter Filter { get; private set; } = PhotoFilter.All;

    internal void SetFilter(PhotoFilter filter)
    {
        if (Filter == filter) return;
        Filter = filter;
        CloseMenus();
        UpdateItems(keepAnchor: false);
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
        foreach (var tile in realized.Values) tile.SetColumnWidths(effective);
        InvalidateMeasure();
        backdropLayer.InvalidateVisual();
        if (notify) RaiseScrollInvalidated(EventArgs.Empty);
    }

    public bool ShowFileColumns { get; private set; }

    public void SetFileColumns(bool visible)
    {
        if (ShowFileColumns == visible) return;
        ShowFileColumns = visible;
        foreach (var tile in realized.Values) tile.SetFileColumns(visible);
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
            offset = 0;
            StopMorph();
            UpdateColumnWidths();
            ArrangeRows();
            refreshThumbnails = true;
            InvalidateMeasure();
            backdropLayer.InvalidateVisual();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
    }

    public void Present(IReadOnlyList<DesktopAssetRow> media, string? currentMediaId,
        Func<DesktopAssetRow, IImage?> getThumbnail, Func<string, bool>? getHasWatermark,
        Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? getThumbnailLease = null,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? load = null, Func<string, bool>? selection = null,
        Func<DesktopAssetRow, int, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? loadCached = null,
        PhotoListSnapshot? snapshot = null)
    {
        var sameRows = ReferenceEquals(original, media);
        isSelected = selection;
        loadThumbnail = load;
        loadCachedThumbnail = loadCached;
        original = media;
        currentId = currentMediaId;
        thumbnail = getThumbnail;
        acquireThumbnail = getThumbnailLease;
        hasWatermark = getHasWatermark;
        if (sameRows)
        {
            RealizeTiles(refresh: true);
            backdropLayer.InvalidateVisual();
        }
        else UpdateItems(snapshot: snapshot);
    }

    private void ClearRealizedTiles()
    {
        foreach (var tile in realized.Values.ToArray())
        {
            EndHover(tile);
            tile.ContextMenu?.Close();
            tile.SetThumbnail(null, null);
            Children.Remove(tile);
        }
        realized.Clear();
        spareTiles.Clear();
    }

    private void UpdateItems(bool keepAnchor = true, PhotoListSnapshot? snapshot = null)
    {
        EndBoxSelection();
        StopMorph();
        CancelWaterfallRead();
        waterfallHeaderMisses.Clear();
        var oldIndex = VisibleRange().First;
        var anchor = keepAnchor && oldIndex < items.Count ? items[oldIndex].Id : null;
        var remainder = anchor is null ? 0 : -TileBounds(oldIndex).Y;
        if (snapshot is null || snapshot.Options != Options || snapshot.Filter != Filter || !ReferenceEquals(snapshot.Rows, original))
            snapshot = new PhotoListSnapshot(original, Options, Filter);
        items = snapshot.VisibleRows;
        indices = new Dictionary<string, int>(items.Count, StringComparer.Ordinal);
        for (var index = 0; index < items.Count; index++) indices.Add(items[index].Id, index);
        foreach (var header in headers.Values) Children.Remove(header);
        headers.Clear();
        groups.Reset(snapshot.Sections, Options.Group);
        if (thumbnailRatios.Count > 0)
        {
            var keys = items.Select(item => item.ThumbnailKey ?? item.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var key in thumbnailRatios.Keys.Where(key => !keys.Contains(key)).ToArray()) thumbnailRatios.Remove(key);
        }
        if (!isListView && Appearance.Compact) groups.SetRatios(items, thumbnailRatios);
        ArrangeRows();
        var anchored = offset > 0 && anchor is not null && indices.TryGetValue(anchor, out var newIndex)
            ? TileBounds(newIndex).Y + offset + remainder : keepAnchor ? offset : 0;
        SetOffset(anchored);
        RealizeTiles(refresh: true);
        InvalidateMeasure();
        backdropLayer.InvalidateVisual();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    public void ClearThumbnails()
    {
        CancelWaterfallRead();
        viewportIdle.Stop();
        foreach (var tile in realized.Values)
        {
            tile.SetThumbnail(null, null);
            tile.SetResizing(sizing);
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
    public Size Extent => new(viewport.Width, groups.Height);
    public Size ScrollSize => new(0, Math.Max(1, groups.Stride));
    public Size PageScrollSize => new(0, Math.Max(groups.Stride, viewport.Height - groups.Stride));
    public event EventHandler? ScrollInvalidated;
    public void RaiseScrollInvalidated(EventArgs e) => ScrollInvalidated?.Invoke(this, e);

    public Vector Offset
    {
        get => new(0, offset);
        set
        {
            if (!SetOffset(value.Y)) return;
            StopMorph();
            if (RealizationRange() == realizedRange && !ScrollingThumbnailViewportChanged()) InvalidateArrange();
            else InvalidateMeasure();
            backdropLayer.InvalidateVisual();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
    }

    private bool SetOffset(double value, bool trackInput = true)
    {
        var next = double.IsFinite(value) ? Math.Clamp(value, 0, Math.Max(0, Extent.Height - viewport.Height)) : 0;
        if (Math.Abs(offset - next) < 0.001) return false;
        offset = next;
        if (trackInput) lastViewportInput = Stopwatch.GetTimestamp();
        if (trackInput && AcquireMovingThumbnail is not null && !viewportIdle.IsEnabled)
        {
            foreach (var tile in realized.Values) tile.SetResizing(true);
            viewportIdle.Start();
        }
        CloseMenus();
        return true;
    }

    private void ResumeAfterScroll()
    {
        if (IsViewportMoving) return;
        viewportIdle.Stop();
        foreach (var tile in realized.Values) tile.SetResizing(sizing);
        // Resolve cold misses after layout has selected the final visible and overscan rows.
        refreshThumbnails = true;
        InvalidateMeasure();
    }

    public bool BringIntoView(Control target, Rect targetRect)
    {
        var tile = target as Tile ?? target.GetVisualAncestors().OfType<Tile>().FirstOrDefault();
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
        InvalidateMeasure();
    }

    private void ArrangeRows() => groups.Arrange(viewport.Width, Appearance, isListView);
    private Rect TileBounds(int index) => groups.Bounds(index).Translate(new Vector(0, -offset));
    private (int First, int End) VisibleRange() => groups.Range(offset, offset + viewport.Height);
    private bool ScrollingThumbnailViewportChanged() =>
        viewportIdle.IsEnabled && loadCachedThumbnail is not null && VisibleRange() != thumbnailViewport;

    private (int First, double Y) Anchor()
    {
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
        foreach (var tile in realized.Values) tile.SetResizing(value || viewportIdle.IsEnabled);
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
            foreach (var tile in realized.Values) tile.StylePhoto(value);
            return;
        }
        var anchor = Anchor();
        var start = !isListView && animate && ReduceMotion?.Invoke() != true && DesktopExportControls.ClientAreaAnimationsEnabled &&
            TopLevel.GetTopLevel(this)?.TryGetPlatformHandle() is { Handle: not 0 }
            ? realized.Values.ToDictionary(tile => tile.MediaId, tile => MovingBounds(tile.MediaId, TileBounds(tile.Index))) : null;
        if (value.Compact != Appearance.Compact) refreshThumbnails = true;
        if (!value.Compact) CancelWaterfallRead();
        var oldStyle = Appearance;
        if (value.Compact && !Appearance.Compact) groups.SetRatios(items, thumbnailRatios);
        Appearance = value;
        Reflow(anchor);
        if (!isListView)
        {
            // Tile chrome only changes at caption size thresholds or when a layout option changes.
            if (oldStyle with { Size = value.Size } != value || CaptionSizeBand(oldStyle.Size) != CaptionSizeBand(value.Size))
                foreach (var tile in realized.Values) tile.StylePhoto(value);
            StartMorph(start);
        }
        InvalidateMeasure();
        backdropLayer.InvalidateVisual();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    private static int CaptionSizeBand(double size) => size <= 96 ? 0 : size <= 140 ? 1 : 2;

    private void RememberRatio(DesktopAssetRow row, IImage image)
    {
        if (row.Facts?.Photo is { Width: > 0, Height: > 0 } || image.Size.Height <= 0 || image.Size.Width <= 0) return;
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
        ratioRefresh.Stop();
        StopMorph();
        ClearThumbnails();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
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
            InvalidateArrange();
            backdropLayer.InvalidateVisual();
        }
    }

    private void StopMorph()
    {
        if (morphStarts is null) return;
        morphStarts = null;
        morphGeneration++;
        foreach (var tile in realized.Values) tile.RenderTransform = null;
    }

    private Rect MovingBounds(string id, Rect target)
    {
        if (morphStarts is null || !morphStarts.TryGetValue(id, out var start)) return target;
        var t = Math.Clamp(Stopwatch.GetElapsedTime(morphStart).TotalMilliseconds / 240, 0, 1);
        var remaining = Math.Pow(1 - t, 3);
        return new(target.X + (start.X - target.X) * remaining, target.Y + (start.Y - target.Y) * remaining,
            target.Width + (start.Width - target.Width) * remaining, target.Height + (start.Height - target.Height) * remaining);
    }

    private void SetViewport(Size size)
    {
        if (viewport == size) return;
        var anchor = Anchor();
        viewport = size;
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
        RealizeTiles();
        backdropLayer.Measure(viewport);
        if (selectionLayer.IsVisible) selectionLayer.Measure(viewport);
        foreach (var header in headers.Values) header.Measure(new Size(width, PhotoGroupLayout.HeaderHeight));
        foreach (var tile in realized.Values) tile.Measure(TileLayoutSize(tile, TileBounds(tile.Index).Size));
        return viewport;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var viewportChanged = viewport != finalSize;
        if (viewportChanged)
        {
            SetViewport(finalSize);
            RealizeTiles();
        }
        backdropLayer.Arrange(new Rect(finalSize));
        if (selectionLayer.IsVisible) selectionLayer.Arrange(new Rect(finalSize));
        foreach (var (index, header) in headers)
            header.Arrange(new Rect(0, groups.Sections[index].Top - offset, finalSize.Width, PhotoGroupLayout.HeaderHeight));
        foreach (var tile in realized.Values)
        {
            var target = TileBounds(tile.Index);
            var layout = TileLayoutSize(tile, target.Size);
            if (viewportChanged && isListView) tile.Measure(layout);
            tile.Arrange(new Rect(target.Position, layout));
            var actual = MovingBounds(tile.MediaId, target);
            if (actual.Size == layout && actual.Position == target.Position)
            {
                if (tile.RenderTransform is not null) tile.RenderTransform = null;
                continue;
            }
            var transform = tile.RenderTransform as MatrixTransform ?? new MatrixTransform();
            transform.Matrix = new Matrix(actual.Width / layout.Width, 0, 0, actual.Height / layout.Height,
                actual.X - target.X, actual.Y - target.Y);
            tile.RenderTransform = transform;
        }
        return finalSize;
    }

    // During a live drag, scale small changes from the last layout. Larger changes and
    // release remeasure the text and controls at their actual destination size.
    private Size TileLayoutSize(Tile tile, Size target)
    {
        var previous = tile.Bounds.Size;
        if (!sizing || isListView || previous.Width <= 0 || previous.Height <= 0) return target;
        return Math.Abs(target.Width / previous.Width - 1) <= .12 && Math.Abs(target.Height / previous.Height - 1) <= .12
            ? previous : target;
    }

    private void RealizeTiles(bool refresh = false)
    {
        var range = RealizationRange();
        refresh |= refreshThumbnails;
        refreshThumbnails = false;
        if (!refresh && realizedRange == range && !ScrollingThumbnailViewportChanged()) return;
        realizedRange = range;
        thumbnailViewport = VisibleRange();
        var (first, end, start, last) = range;
        var readyEnd = ReadyWaterfallEnd(first, end);
        if (Grouped)
        {
            foreach (var i in headers.Keys.Where(i => i < start || i > last).ToArray())
            {
                Children.Remove(headers[i]);
                headers.Remove(i);
            }
            for (var i = start; i <= last; i++)
            {
                if (headers.ContainsKey(i)) continue;
                var section = groups.Sections[i];
                var title = new TextBlock
                {
                    Text = section.Label,
                    FontSize = 12,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = StudioTheme.InkPrimary,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    IsHitTestVisible = false
                };
                AutomationProperties.SetName(title, section.Label);
                AutomationProperties.SetAutomationId(title, "desktop-media-group");
                var countBadge = new Border
                {
                    Background = StudioTheme.SubtleSurface,
                    CornerRadius = new CornerRadius(999),
                    Padding = new Thickness(7, 1),
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false,
                    Child = new TextBlock
                    {
                        Text = section.Count.ToString(),
                        FontSize = 11,
                        FontWeight = FontWeight.Medium,
                        Foreground = StudioTheme.InkMuted,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                var rule = new Border
                {
                    Height = 1,
                    Background = StudioTheme.Border,
                    Opacity = 0.65,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                };
                Grid.SetColumn(countBadge, 1);
                Grid.SetColumn(rule, 2);
                var header = new Grid
                {
                    ColumnDefinitions = new("Auto,Auto,*"),
                    ColumnSpacing = 8,
                    Margin = new Thickness(2, 0),
                    IsHitTestVisible = false,
                    Children = { title, countBadge, rule }
                };
                headers.Add(i, header);
                Children.Add(header);
            }
        }

        // Keep live control trees attached while recycling. Retire interactive tiles so a
        // pointer release, focus indication or open command cannot migrate to a different file.
        var reusable = new Queue<Tile>();
        foreach (var tile in Children.OfType<Tile>().ToArray())
        {
            if (indices.TryGetValue(tile.MediaId, out var index) && index >= first && index < end)
            {
                tile.Index = index;
                continue;
            }
            var canRecycle = !tile.IsKeyboardFocusWithin && !tile.IsPointerOver && !tile.Open.IsPressed
                && !tile.Check.IsPressed && tile.ContextMenu?.IsOpen != true;
            EndHover(tile);
            tile.ContextMenu?.Close();
            tile.SetThumbnail(null, null);
            realized.Remove(tile.MediaId);
            if (canRecycle) reusable.Enqueue(tile);
            else Children.Remove(tile);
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
                if (spareTiles.TryPop(out tile))
                {
                    tile.StylePhoto(Appearance);
                    tile.SetResizing(sizing || viewportIdle.IsEnabled);
                    tile.SetFileColumns(ShowFileColumns);
                }
                else tile = new Tile(this, item.Id, index, isListView);
                Children.Insert(index - first + 1, tile);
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
            Children.Remove(unused);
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
            var position = i - first + 1;
            var expected = realized[items[i].Id];
            if (Children[position] == expected) { i++; continue; }
            var from = Children.IndexOf(expected);
            var count = 1;
            while (i + count < end && from + count < Children.Count &&
                Children[from + count] == realized[items[i + count].Id]) count++;
            Children.MoveRange(from, count, position);
            i += count;
        }

        if (loadThumbnail is { } load)
        {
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
    }

    private (int First, int End, int HeaderStart, int HeaderEnd) RealizationRange()
    {
        var (first, end) = groups.Range(offset, offset + viewport.Height, isListView ? OverscanRows : 1);
        return (first, end, Grouped ? groups.SectionAt(offset) : -1, Grouped ? groups.SectionAt(offset + viewport.Height) : -1);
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

    private void DrawBackdrop(DrawingContext context)
    {
        var (first, end) = VisibleRange();
        for (var index = first; index < end; index++)
        {
            var item = items[index];
            var id = item.Id;
            var bounds = MovingBounds(id, TileBounds(index));
            var isCurrent = id == currentId;
            var isHovered = hovered?.MediaId == id;
            realized.TryGetValue(id, out var tile);
            var isFocused = tile is { Opacity: > 0 } && tile.Open.IsFocused
                && tile.Open.Classes.Contains(":focus-visible");

            if (isListView)
            {
                var selected = isSelected?.Invoke(id) ?? item.IsSelected;
                var fill = isCurrent || selected
                    ? (isHovered ? SelectedHoverFill : SelectedFill)
                    : isHovered ? HoverFill
                    : index % 2 == 1 ? AlternateRowFill : null;
                var pen = isFocused ? FocusOutline : null;
                if (fill is not null || pen is not null)
                    context.DrawRectangle(fill, pen, new RoundedRect(bounds.Deflate(0.5), 8));
            }
            else if (tile is { Opacity: 0 })
            {
                var radius = Appearance.Density == PhotoGridDensity.UltraCompact ? 5 : 8;
                var photoHeight = bounds.Height - (Appearance.NameOutside ? 22 : 0);
                var photoBounds = new Rect(bounds.X, bounds.Y, bounds.Width, photoHeight).Deflate(1);
                context.DrawRectangle(StudioTheme.SubtleSurface, null, new RoundedRect(photoBounds, radius));
            }
            else if (isFocused)
            {
                var radius = Appearance.Density == PhotoGridDensity.UltraCompact ? 6 : 9;
                context.DrawRectangle(null, FocusOutline, new RoundedRect(bounds.Deflate(0.5), radius));
            }
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || items.Count == 0 || e.Source is not Control source
            || source.GetVisualAncestors().OfType<Tile>().FirstOrDefault() is not { } tile || !Owns(tile)) return;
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
            (ReferenceEquals(source, tile.Check) ? (Control)target.Check : target.Open).Focus(NavigationMethod.Directional);
            e.Handled = true;
        }
    }

    private bool Owns(Tile tile) => realized.TryGetValue(tile.MediaId, out var active) && ReferenceEquals(active, tile);

    private void BeginHover(Tile tile, PointerEventArgs args)
    {
        if (args.Pointer.Type != PointerType.Mouse || args.GetCurrentPoint(tile).Properties.IsLeftButtonPressed
            || openMenu is not null || !IsEffectivelyEnabled || ReferenceEquals(hovered, tile) || !Owns(tile)) return;
        EndHover();
        hovered = tile;
        backdropLayer.InvalidateVisual();
        Hovered?.Invoke(tile.MediaId, tile);
    }

    private void EndHover(Tile? tile = null)
    {
        if (hovered is null || tile is not null && !ReferenceEquals(hovered, tile)) return;
        hovered = null;
        backdropLayer.InvalidateVisual();
        HoverEnded?.Invoke();
    }

    // Geometry comes from the viewport layout. Loading a portrait or landscape bitmap
    // into the same slot must not change the desired size of the surrounding controls.
    private sealed class ThumbnailImage : Image
    {
        protected override Size MeasureOverride(Size availableSize) => default;
        protected override Size ArrangeOverride(Size finalSize) => finalSize;
    }

    private sealed class RowBackdropLayer(DesktopAssetFileList list) : Control
    {
        public override void Render(DrawingContext context) => list.DrawBackdrop(context);
    }

    private sealed class Tile : Grid
    {
        private static readonly FuncControlTemplate<Button> OpenTemplate = new((parent, names) =>
        {
            var presenter = new ContentPresenter
            {
                Name = "PART_ContentPresenter", Background = Brushes.Transparent,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                [!ContentPresenter.ContentProperty] = parent[!ContentControl.ContentProperty]
            };
            names.Register(presenter.Name, presenter);
            return presenter;
        });

        private readonly Control watermark;
        private readonly Control placeholder;
        private Control? offlinePlaceholder;
        private readonly TextBlock? listNameLabel;
        private readonly PhotoListFileColumns? fileColumns;
        private readonly Grid? listRowContent;
        private readonly Border? sourceTag;
        private readonly Grid? tags;
        private readonly TextBlock? galleryCaption;
        private readonly Grid? photoArt;
        private readonly Border? photoFrame;
        private readonly Border? formatBadge;
        private readonly Border? hairlineRing;
        private readonly Border? selectionTint;
        private readonly Border? selectionRing;
        private readonly Border? selectionInnerRing;
        private readonly Border? captionShade;
        private readonly PhotoCaptionGlass? glass;
        private readonly TextBlock? formatLabel;
        private readonly DesktopAssetFileList owner;
        private bool isPhotoSelected;
        private bool isPhotoCurrent;
        private static readonly IBrush NameGradient = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Color.FromArgb(180, 0, 0, 0), 1) }
        };
        private readonly TextBlock sourceLabel = new() { FontFamily = StudioTheme.UiFont, FontSize = 10,
            Foreground = StudioTheme.InkMuted, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = false };
        private bool updating;
        private DesktopAssetRow? presentedRow;
        private bool presentedWatermark;

        public Tile(DesktopAssetFileList list, string mediaId, int index, bool listMode)
        {
            owner = list;
            MediaId = mediaId;
            RenderTransformOrigin = RelativePoint.TopLeft;
            Index = index;

            if (listMode)
            {
                ColumnDefinitions = new ColumnDefinitions { new(PhotoListColumnLayout.SelectionWidth, GridUnitType.Pixel), new(1, GridUnitType.Star) };
                var icon = new PhosphorIcon("file-image", "light")
                {
                    Width = 15, Height = 15,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                };
                TextElement.SetForeground(icon, StudioTheme.InkMuted);
                placeholder = icon;

                var thumbFrame = new Border
                {
                    Width = 24, Height = 24,
                    Background = StudioTheme.SubtleSurface,
                    CornerRadius = StudioTheme.RadiusSm,
                    BoxShadow = StudioTheme.ThumbnailShadow,
                    ClipToBounds = true,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new Grid { Children = { Thumbnail, icon } }
                };
                AutomationProperties.SetAutomationId(thumbFrame, "desktop-media-thumb");

                listNameLabel = new TextBlock
                {
                    FontFamily = StudioTheme.UiFont,
                    FontSize = 13,
                    Foreground = StudioTheme.InkPrimary,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };

                var wmBadge = new Border
                {
                    Background = StudioTheme.AccentSoft,
                    CornerRadius = StudioTheme.RadiusSm,
                    Padding = new Thickness(5, 1),
                    VerticalAlignment = VerticalAlignment.Center,
                    IsVisible = false,
                    Child = new TextBlock
                    {
                        Text = "水印",
                        FontFamily = StudioTheme.UiFont,
                        FontSize = 10,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = StudioTheme.Accent
                    }
                };
                watermark = wmBadge;

                sourceTag = new Border
                {
                    Background = StudioTheme.InputSurface, CornerRadius = StudioTheme.RadiusSm,
                    Padding = new Thickness(5, 1), Child = sourceLabel
                };
                Grid.SetColumn(wmBadge, 1);
                tags = new Grid
                {
                    ColumnDefinitions = new("*,Auto"), HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center, Children = { sourceTag, wmBadge }
                };
                var nameCell = new DockPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                    ClipToBounds = true, Children = { tags, listNameLabel }
                };
                fileColumns = new PhotoListFileColumns();
                SetFileColumns(list.ShowFileColumns);
                var rowContent = listRowContent = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions
                    {
                        new(PhotoListColumnLayout.NameInset, GridUnitType.Pixel), new(0, GridUnitType.Pixel),
                        new(0, GridUnitType.Pixel), new(1, GridUnitType.Star)
                    },
                    ClipToBounds = true
                };
                SetColumnWidths(list.EffectiveColumns);
                thumbFrame.Margin = new Thickness(4, 0, 8, 0);
                Grid.SetColumn(nameCell, 1);
                Grid.SetColumn(fileColumns, 2);
                rowContent.Children.Add(thumbFrame);
                rowContent.Children.Add(nameCell);
                rowContent.Children.Add(fileColumns);

                Open = new Button
                {
                    Content = rowContent, Template = OpenTemplate, MinWidth = 0, MinHeight = 0, Padding = default,
                    FocusAdorner = null, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    Cursor = new Cursor(StandardCursorType.Hand)
                };
                Grid.SetColumn(Open, 1);

                Check = CreateSelectionCheckBox(list, listMode: true);
                Grid.SetColumn(Check, 0);
                Children.Add(Check);
                Children.Add(Open);
            }
            else
            {
                var icon = new PhosphorIcon("file-image", "light")
                {
                    Width = 22, Height = 22,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                };
                TextElement.SetForeground(icon, StudioTheme.InkMuted);
                placeholder = icon;

                var layers = new Grid { Children = { Thumbnail, icon } };
                var frame = photoFrame = new Border
                {
                    Background = StudioTheme.SubtleSurface, CornerRadius = new CornerRadius(8),
                    ClipToBounds = true, Child = layers
                };
                formatLabel = new TextBlock { FontSize = 9.5, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetAutomationId(formatLabel, "desktop-photo-type");
                sourceLabel.Foreground = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255));
                sourceLabel.VerticalAlignment = VerticalAlignment.Center;
                var badge = formatBadge = new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(7), Padding = new Thickness(5.5, 2), CornerRadius = new CornerRadius(5),
                    Background = new SolidColorBrush(Color.FromArgb(156, 15, 18, 24)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)),
                    BorderThickness = new Thickness(0.5),
                    IsHitTestVisible = false,
                    Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { formatLabel, sourceLabel } }
                };
                selectionTint = new Border
                {
                    Background = PhotoSelectedTint,
                    IsHitTestVisible = false,
                    IsVisible = false
                };
                layers.Children.Add(selectionTint);
                layers.Children.Add(badge);
                glass = new PhotoCaptionGlass(Thumbnail);
                glass.SetResizing(list.sizing || list.viewportIdle.IsEnabled);
                captionShade = new Border
                {
                    VerticalAlignment = VerticalAlignment.Bottom, ClipToBounds = true, IsHitTestVisible = false,
                    Child = glass
                };
                layers.Children.Add(captionShade);
                hairlineRing = new Border
                {
                    BorderThickness = new Thickness(1),
                    BorderBrush = PhotoHairlineBorder,
                    CornerRadius = new CornerRadius(8),
                    IsHitTestVisible = false
                };
                layers.Children.Add(hairlineRing);
                selectionInnerRing = new Border
                {
                    BorderThickness = new Thickness(1),
                    BorderBrush = PhotoInnerHighlight,
                    CornerRadius = new CornerRadius(6),
                    IsHitTestVisible = false
                };
                selectionRing = new Border
                {
                    BorderThickness = new Thickness(2),
                    BorderBrush = StudioTheme.Accent,
                    CornerRadius = new CornerRadius(8),
                    IsHitTestVisible = false,
                    IsVisible = false,
                    Child = selectionInnerRing
                };
                layers.Children.Add(selectionRing);
                galleryCaption = new TextBlock
                {
                    FontSize = 12, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Bottom,
                    TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, IsHitTestVisible = false
                };
                AutomationProperties.SetAutomationId(galleryCaption, "desktop-photo-name");
                photoArt = new Grid { RowDefinitions = new("*,Auto"), Children = { frame, galleryCaption } };
                StylePhoto(list.Appearance);
                AutomationProperties.SetAutomationId(frame, "desktop-media-thumb");

                var watermarkIcon = new PhosphorIcon("frame-corners") { Width = 11, Height = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                TextElement.SetForeground(watermarkIcon, Brushes.White);
                watermark = new Border
                {
                    Background = StudioTheme.Accent,
                    BorderBrush = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    BoxShadow = StudioTheme.ThumbnailShadow,
                    Width = 18, Height = 18, Margin = new Thickness(0, 8, 32, 0),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    IsHitTestVisible = false, IsVisible = false,
                    Child = watermarkIcon
                };

                Open = new Button
                {
                    Content = photoArt, Template = OpenTemplate, MinWidth = 0, MinHeight = 0, Padding = default,
                    FocusAdorner = null, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    Cursor = new Cursor(StandardCursorType.Hand)
                };

                Check = CreateSelectionCheckBox(list, listMode: false);
                Children.Add(Open);
                Children.Add(watermark);
                Children.Add(Check);
                PropertyChanged += (_, e) =>
                {
                    if (e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty)
                    {
                        UpdateCheck();
                        UpdatePhotoVisualState();
                    }
                };
            }

            AutomationProperties.SetAutomationId(Open, "desktop-media-open");
            Open.Click += (_, _) => { if (list.Owns(this)) list.Selected?.Invoke(MediaId); };
            Open.DoubleTapped += (_, _) => { if (list.Owns(this)) list.Activated?.Invoke(MediaId); };
            Open.GotFocus += (_, _) => list.backdropLayer.InvalidateVisual();
            Open.LostFocus += (_, _) => list.backdropLayer.InvalidateVisual();

            var menu = new ContextMenu();
            menu.Opening += (_, args) =>
            {
                list.EndHover();
                var commands = list.Owns(this) ? list.CreateMediaCommands?.Invoke(MediaId) : null;
                args.Cancel = commands is null || commands.Count == 0;
                if (!args.Cancel)
                {
                    list.openMenu = menu;
                    menu.ItemsSource = commands;
                }
            };
            menu.Closed += (_, _) =>
            {
                if (ReferenceEquals(list.openMenu, menu)) list.openMenu = null;
                menu.ItemsSource = null;
                list.MenuClosed?.Invoke();
            };
            AutomationProperties.SetAutomationId(menu, "desktop-media-context-menu");
            ContextMenu = menu;

            PointerEntered += (_, args) => list.BeginHover(this, args);
            PointerMoved += (_, args) => list.BeginHover(this, args);
            PointerExited += (_, _) => list.EndHover(this);
            AddHandler(PointerPressedEvent, (_, _) => list.EndHover(this), RoutingStrategies.Tunnel);
            AutomationProperties.SetAutomationId(this, "desktop-media-tile");
        }

        public void StylePhoto(PhotoGridAppearance style)
        {
            if (photoArt is null || galleryCaption is null || captionShade is null) return;
            var radius = style.Density == PhotoGridDensity.UltraCompact ? 5 : 8;
            if (photoFrame is not null) photoFrame.CornerRadius = new CornerRadius(radius);
            if (hairlineRing is not null) hairlineRing.CornerRadius = new CornerRadius(radius);
            if (selectionRing is not null) selectionRing.CornerRadius = new CornerRadius(radius);
            if (selectionInnerRing is not null) selectionInnerRing.CornerRadius = new CornerRadius(Math.Max(0, radius - 2));
            photoArt.Margin = new Thickness(1);
            galleryCaption.FontSize = style.NameOutside
                ? (style.Size <= 96 ? 11 : 12)
                : (style.Size <= 96 ? 10.5 : style.Size <= 140 ? 11.5 : 12.5);
            Grid.SetRow(galleryCaption, style.NameOutside ? 1 : 0);
            galleryCaption.Height = style.NameOutside ? 22 : double.NaN;
            galleryCaption.Padding = style.NameOutside ? new Thickness(3, 4, 3, 0) : new Thickness(8, 0, 8, style.Size <= 96 ? 4 : 5);
            captionShade.IsVisible = !style.NameOutside;
            captionShade.Height = style.GlassCaption ? (style.Size <= 96 ? 22 : 26) : 34;
            captionShade.Background = style.GlassCaption ? Brushes.Transparent : NameGradient;
            glass!.IsVisible = style.GlassCaption && !style.NameOutside;
            UpdatePhotoVisualState();
        }

        private void UpdateCheck()
        {
            if (photoArt is not null) Check.Opacity = IsPointerOver || IsKeyboardFocusWithin || Check.IsChecked == true ? 1 : 0;
        }

        private void UpdatePhotoVisualState()
        {
            if (photoFrame is null) return;
            var highlighted = isPhotoSelected || isPhotoCurrent;
            if (selectionTint is not null) selectionTint.IsVisible = isPhotoSelected;
            if (selectionRing is not null) selectionRing.IsVisible = highlighted;
            if (hairlineRing is not null)
            {
                hairlineRing.IsVisible = !highlighted && (IsPointerOver || owner.Appearance.Density != PhotoGridDensity.UltraCompact);
                hairlineRing.BorderBrush = IsPointerOver ? PhotoHoverBorder : PhotoHairlineBorder;
                hairlineRing.BorderThickness = new Thickness(IsPointerOver ? 1.5 : 1);
            }
            photoFrame.BoxShadow = highlighted ? PhotoSelectedShadow : IsPointerOver ? PhotoHoverShadow : default;
            if (galleryCaption is not null)
            {
                if (owner.Appearance.NameOutside)
                {
                    galleryCaption.Foreground = highlighted ? StudioTheme.Accent : StudioTheme.InkPrimary;
                    galleryCaption.FontWeight = highlighted ? FontWeight.SemiBold : FontWeight.Medium;
                }
                else
                {
                    galleryCaption.Foreground = Brushes.White;
                    galleryCaption.FontWeight = FontWeight.Medium;
                }
            }
        }

        private CheckBox CreateSelectionCheckBox(DesktopAssetFileList list, bool listMode)
        {
            var check = new CheckBox
            {
                Width = 22, Height = 22, MinWidth = 0, MinHeight = 0, Padding = default, FocusAdorner = null,
                Template = listMode ? SelectionTemplate() : PhotoSelectionTemplate(),
                Classes = { "desktop-media-selection" },
                HorizontalAlignment = listMode ? HorizontalAlignment.Center : HorizontalAlignment.Right,
                VerticalAlignment = listMode ? VerticalAlignment.Center : VerticalAlignment.Top,
                Margin = listMode ? default : new Thickness(6)
            };
            if (!listMode) check.Classes.Add("desktop-photo-check");
            AutomationProperties.SetAutomationId(check, "desktop-media-check");
            check.IsCheckedChanged += (_, _) =>
            {
                if (!updating && list.Owns(this)) list.Toggled?.Invoke(MediaId);
            };
            return check;
        }

        public void SetResizing(bool value) => glass?.SetResizing(value);
        public void SetLayoutReady(bool ready)
        {
            if (IsHitTestVisible == ready) return;
            IsHitTestVisible = ready;
            Opacity = ready ? 1 : 0;
            if (!ready) CancelCachedRead();
        }
        public void ForgetRow() => presentedRow = null;
        public string MediaId { get; set; }
        public int Index { get; set; }
        public Button Open { get; }
        public CheckBox Check { get; }
        public Image Thumbnail { get; } = new ThumbnailImage() { Stretch = Stretch.UniformToFill };

        private NativePreviewBitmapCache.Lease? thumbnailLease;

        private string? requestedKey;
        private int requestedPixels;
        private CancellationTokenSource? pending;
        private int cachedRequestPixels;
        private CancellationTokenSource? pendingCached;

        public void LoadThumbnail(DesktopAssetRow row, Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load,
            bool visible)
        {
            if (row.Offline)
            {
                if (requestedKey is not null || thumbnailLease is not null) SetThumbnail(null, null);
                return;
            }
            var key = row.ThumbnailKey ?? row.Id;
            var pixels = owner.ThumbnailPixels;
            if (!visible && owner.viewportIdle.IsEnabled) CancelCachedRead();
            if (requestedKey == key && requestedPixels >= pixels) return;
            if (requestedKey != key) SetThumbnail(null, null);
            else pending?.Cancel();
            // While dragging the zoom slider the final decode bucket is still unknown.
            // Fill newly revealed tiles from the cache and fetch any misses on release.
            if (owner.sizing && owner.acquireThumbnail is { } cached)
            {
                CancelCachedRead();
                if (cached(row) is not { } warm) return;
                requestedPixels = pixels;
                requestedKey = key;
                ShowThumbnail(warm.Bitmap, warm);
                return;
            }
            if (owner.viewportIdle.IsEnabled && owner.AcquireMovingThumbnail is { } quick)
            {
                if (requestedKey != key)
                {
                    requestedKey = key;
                    if (owner.acquireThumbnail?.Invoke(row) is { } warm)
                    {
                        requestedPixels = pixels;
                        ShowThumbnail(warm.Bitmap, warm);
                        return;
                    }
                    if (quick(row) is { } small)
                        ShowThumbnail(small.Bitmap, small, rememberRatio: false);
                }
                if (visible && cachedRequestPixels != pixels && owner.loadCachedThumbnail is { } loadCached)
                {
                    CancelCachedRead();
                    cachedRequestPixels = pixels;
                    LoadCachedThumbnail(row, pixels, loadCached);
                }
                return;
            }
            // The settled request can reuse an in-flight disk decode for the same size.
            if (cachedRequestPixels != pixels) CancelCachedRead();
            requestedPixels = pixels;
            requestedKey = key;
            LoadColdThumbnail(row, load);
        }

        private async void LoadCachedThumbnail(DesktopAssetRow row, int pixels,
            Func<DesktopAssetRow, int, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load)
        {
            using var request = new CancellationTokenSource();
            pendingCached = request;
            try
            {
                var lease = await load(row, pixels, request.Token);
                if (lease is null) return;
                if (request.IsCancellationRequested || requestedPixels > pixels) lease.Dispose();
                else
                {
                    requestedPixels = pixels;
                    ShowThumbnail(lease.Bitmap, lease);
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally { if (ReferenceEquals(pendingCached, request)) pendingCached = null; }
        }

        private async void LoadColdThumbnail(DesktopAssetRow row, Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load)
        {
            using var request = new CancellationTokenSource();
            pending = request;
            try
            {
                var lease = await load(row, request.Token);
                if (request.IsCancellationRequested) lease?.Dispose();
                else if (lease is not null || thumbnailLease is null) ShowThumbnail(lease?.Bitmap, lease);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally { if (ReferenceEquals(pending, request)) pending = null; }
        }

        public void SetThumbnail(IImage? image, NativePreviewBitmapCache.Lease? lease)
        {
            pending?.Cancel();
            CancelCachedRead();
            requestedKey = null;
            requestedPixels = 0;
            cachedRequestPixels = 0;
            ShowThumbnail(image, lease);
        }

        private void CancelCachedRead()
        {
            if (pendingCached is not { } request) return;
            pendingCached = null;
            cachedRequestPixels = 0;
            request.Cancel();
        }

        private void ShowThumbnail(IImage? image, NativePreviewBitmapCache.Lease? lease, bool rememberRatio = true)
        {
            if (ReferenceEquals(Thumbnail.Source, image))
            {
                if (ReferenceEquals(thumbnailLease, lease)) return;
                if (thumbnailLease is not null && lease is not null) { lease.Dispose(); return; }
            }
            var previous = thumbnailLease;
            thumbnailLease = lease;
            Thumbnail.Source = image;
            glass?.InvalidateImage();
            if (rememberRatio && image is not null && owner.indices.TryGetValue(MediaId, out var index))
                owner.RememberRatio(owner.items[index], image);
            placeholder.Opacity = image is null ? 1 : 0;
            previous?.Dispose();
        }

        public void SetColumnWidths(PhotoListWidths widths)
        {
            if (listRowContent is null || fileColumns is null) return;
            var thumbnailSlot = Math.Min(widths.Name, PhotoListColumnLayout.NameInset);
            listRowContent.ColumnDefinitions[0].Width = new GridLength(thumbnailSlot);
            listRowContent.ColumnDefinitions[1].Width = new GridLength(widths.Name - thumbnailSlot);
            // The trailing star absorbs layout rounding so the metadata cells stay aligned with the header.
            listRowContent.ColumnDefinitions[2].Width = new GridLength(widths.Modified + widths.Size + widths.Type);
            fileColumns.SetWidths(widths);
        }

        public void SetFileColumns(bool visible)
        {
            if (fileColumns is null || tags is null) return;
            DockPanel.SetDock(tags, visible ? Dock.Right : Dock.Bottom);
            tags.Margin = visible ? new Thickness(6, 0, 0, 0) : default;
            sourceTag!.Padding = new Thickness(visible ? 5 : 3, 1);
        }

        public void Present(DesktopAssetRow item, bool selected, bool current, bool hasWatermark)
        {
            updating = true;
            Check.IsChecked = selected;
            updating = false;
            isPhotoSelected = selected;
            isPhotoCurrent = current;
            UpdateCheck();
            Open.Classes.Set("current", current);
            UpdatePhotoVisualState();
            if (ReferenceEquals(presentedRow, item) && presentedWatermark == hasWatermark) return;
            presentedRow = item;
            presentedWatermark = hasWatermark;
            if (item.Offline && offlinePlaceholder is null && placeholder.Parent is Panel frame)
            {
                var glyph = new PhosphorIcon("hard-drive", "light")
                {
                    Width = 18,
                    Height = 18,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                TextElement.SetForeground(glyph, StudioTheme.Warning);
                var badge = new Border
                {
                    Width = 34,
                    Height = 34,
                    CornerRadius = new CornerRadius(17),
                    Background = StudioTheme.WarningSoft,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = glyph
                };
                var caption = new TextBlock
                {
                    Text = "未连接",
                    FontSize = 10.5,
                    FontWeight = FontWeight.Medium,
                    Foreground = StudioTheme.InkMuted,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                offlinePlaceholder = new StackPanel
                {
                    Spacing = 5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false,
                    Children = { badge, caption }
                };
                frame.Children.Insert(frame.Children.IndexOf(placeholder) + 1, offlinePlaceholder);
            }
            if (offlinePlaceholder is not null) offlinePlaceholder.IsVisible = item.Offline;
            placeholder.IsVisible = !item.Offline;
            AutomationProperties.SetName(Open, item.DisplayName);
            sourceLabel.Text = item.External ? string.Join(" · ", new[] {
                item.Facts?.Notes is { Pick: not PhotoPick.None } n ? PhotoPickOptions.Label(n.Pick) : null,
                item.Facts?.Notes is { Favorite: true } ? "收藏" : null,
                item.Facts?.Notes is { Rating: > 0 } stars ? $"★{stars.Rating}" : null
            }.OfType<string>()) : item.SourceLabel;
            sourceLabel.IsVisible = item.External ? !string.IsNullOrEmpty(sourceLabel.Text) : item.SourceLabel is not null && (photoArt is null || item.Imported && item.SourceFolder is not null);
            if (sourceTag is not null) sourceTag.IsVisible = sourceLabel.IsVisible;
            if (tags is not null)
            {
                tags.IsVisible = sourceLabel.IsVisible || hasWatermark;
                watermark.Margin = sourceLabel.IsVisible ? new Thickness(3, 0, 0, 0) : default;
            }
            fileColumns?.Present(item);
            if (formatLabel is not null) formatLabel.Text = item.FileType;
            if (formatBadge is not null) formatBadge.IsVisible = !string.IsNullOrEmpty(item.FileType) || sourceLabel.IsVisible;
            var details = item.SourceDetails;
            ToolTip.SetTip(Open, details ?? item.DisplayName);
            AutomationProperties.SetHelpText(Open, hasWatermark ? (details is null ? "已设置水印" : $"已设置水印\n{details}") : details ?? "");
            AutomationProperties.SetName(Check, "选择 " + item.DisplayName);
            watermark.IsVisible = hasWatermark;
            if (listNameLabel is not null) listNameLabel.Text = item.DisplayName;
            if (galleryCaption is not null) galleryCaption.Text = item.DisplayName;
        }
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

    private static readonly IBrush PhotoCheckUncheckedFill = new SolidColorBrush(Color.FromArgb(115, 18, 22, 30));
    private static readonly IBrush PhotoCheckUncheckedBorder = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255));
    private static readonly BoxShadows PhotoCheckShadow = BoxShadows.Parse("0 1 4 0 #400F172A");

    private static FuncControlTemplate<CheckBox> PhotoSelectionTemplate() => new((parent, _) =>
    {
        var badge = new Border
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1.5),
            BoxShadow = PhotoCheckShadow,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var mark = new PhosphorIcon("check") { Width = 10, Height = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(mark, Brushes.White);
        var icon = new Grid { Width = 18, Height = 18, Children = { badge, mark } };
        AutomationProperties.SetAutomationId(icon, "desktop-media-checkbox-square");
        badge.Bind(Border.BackgroundProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected =>
            selected != false ? StudioTheme.Accent : PhotoCheckUncheckedFill));
        badge.Bind(Border.BorderBrushProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected =>
            selected != false ? Brushes.White : PhotoCheckUncheckedBorder));
        mark.Bind(IsVisibleProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected => selected == true));
        var frame = new Border { Child = icon, Background = Brushes.Transparent };
        var outline = new DesktopAccountFocusOutline { TargetCornerRadius = new CornerRadius(11), SnapToDevicePixels = true, IsHitTestVisible = false };
        return new Grid { Children = { frame, outline } };
    });
}
