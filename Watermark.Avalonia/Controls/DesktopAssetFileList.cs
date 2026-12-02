using Avalonia;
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

/// <summary>FKFinder-styled virtualized media file browser with fixed-size tiles/rows so panel resizing never stretches or jumps items.</summary>
internal sealed class DesktopAssetFileList : Panel, ILogicalScrollable
{
    internal const double FixedTileSize = 90;
    private const double GridGap = 8;
    private const double GridStride = FixedTileSize + GridGap;
    internal const double ListRowHeight = 36;
    private const double ListRowGap = 2;
    private const double ListRowStride = ListRowHeight + ListRowGap;
    private const int OverscanRows = 2;

    private static readonly IBrush HoverFill = StudioTheme.HoverSurface;
    private static readonly IBrush SelectedFill = StudioTheme.AccentSoft;
    private static readonly IBrush SelectedHoverFill = StudioTheme.AccentSoftHover;
    private static readonly IBrush AlternateRowFill = StudioTheme.AlternateRowSurface;
    private static readonly Pen DefaultOutline = new(StudioTheme.Border, 1);
    private static readonly Pen HoverOutline = new(StudioTheme.BorderStrong, 1);
    private static readonly Pen CurrentOutline = new(StudioTheme.Accent, 2);
    private static readonly Pen FocusOutline = new(StudioTheme.AccentPressed, 2);

    private readonly Dictionary<string, Tile> realized = new(StringComparer.Ordinal);
    private readonly RowBackdropLayer backdropLayer;
    private IReadOnlyList<DesktopAssetRow> original = [];
    private IReadOnlyList<DesktopAssetRow> items = [];
    private Dictionary<string, int> indices = new(StringComparer.Ordinal);
    private Func<DesktopAssetRow, IImage?> thumbnail = _ => null;
    private Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? acquireThumbnail;
    private Func<string, bool>? hasWatermark;
    private Func<string, bool>? isSelected;
    private Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? loadThumbnail;
    public event Action<string>? Activated;
    private string? currentId;
    private Size viewport;
    private int lastColumns = 2;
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
    }

    private readonly PhotoGroupLayout groups = new();
    private readonly Dictionary<int, TextBlock> headers = [];
    private bool Grouped => groups.Sections.Count > 0;
    internal PhotoListOptions Options { get; private set; } = new();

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
            isListView = value;
            CloseMenus();
            ClearRealizedTiles();
            offset = 0;
            lastColumns = ColumnsFor(viewport.Width);
            RealizeTiles(refresh: true);
            InvalidateMeasure();
            backdropLayer.InvalidateVisual();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
    }

    public void Present(IReadOnlyList<DesktopAssetRow> media, string? currentMediaId,
        Func<DesktopAssetRow, IImage?> getThumbnail, Func<string, bool>? getHasWatermark,
        Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? getThumbnailLease = null,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? load = null, Func<string, bool>? selection = null)
    {
        var sameRows = ReferenceEquals(original, media);
        isSelected = selection;
        loadThumbnail = load;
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
        else UpdateItems();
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
    }

    private void UpdateItems(bool keepAnchor = true)
    {
        var oldIndex = VisibleRange().First;
        var anchor = keepAnchor && oldIndex < items.Count ? items[oldIndex].Id : null;
        var remainder = anchor is null ? 0 : -TileBounds(oldIndex).Y;
        items = PhotoListOrdering.Order(original, Options);
        indices = new Dictionary<string, int>(items.Count, StringComparer.Ordinal);
        for (var index = 0; index < items.Count; index++) indices.Add(items[index].Id, index);
        foreach (var header in headers.Values) Children.Remove(header);
        headers.Clear();
        groups.Reset(items, Options.Group);
        groups.Arrange(ActiveColumns, ActiveRowStride);
        var anchored = anchor is not null && indices.TryGetValue(anchor, out var newIndex)
            ? TileBounds(newIndex).Y + offset + remainder : keepAnchor ? offset : 0;
        SetOffset(anchored);
        RealizeTiles(refresh: true);
        InvalidateMeasure();
        backdropLayer.InvalidateVisual();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    public void ClearThumbnails()
    {
        foreach (var tile in realized.Values) tile.SetThumbnail(null, null);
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
    public Size Extent => new(viewport.Width, ContentHeight(viewport.Width));
    public Size ScrollSize => new(0, ActiveRowStride);
    public Size PageScrollSize => new(0, Math.Max(ActiveRowStride, viewport.Height - ActiveRowStride));
    public event EventHandler? ScrollInvalidated;
    public void RaiseScrollInvalidated(EventArgs e) => ScrollInvalidated?.Invoke(this, e);

    public Vector Offset
    {
        get => new(0, offset);
        set
        {
            if (!SetOffset(value.Y)) return;
            RealizeTiles();
            InvalidateMeasure();
            backdropLayer.InvalidateVisual();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
    }

    private bool SetOffset(double value)
    {
        var next = double.IsFinite(value) ? Math.Clamp(value, 0, Math.Max(0, Extent.Height - viewport.Height)) : 0;
        if (Math.Abs(offset - next) < 0.001) return false;
        offset = next;
        CloseMenus();
        return true;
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
        var itemHeight = isListView ? ListRowHeight : FixedTileSize;
        if (top < offset) Offset = new Vector(0, top);
        else if (top + itemHeight > offset + viewport.Height) Offset = new Vector(0, top + itemHeight - viewport.Height);
        return previous != offset;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 204;
        var height = double.IsFinite(availableSize.Height) ? availableSize.Height : Math.Min(ContentHeight(width), 600);
        var size = new Size(width, height);
        var previousViewport = viewport;
        var previousCols = lastColumns;
        var previousExtentHeight = ContentHeight(previousViewport.Width);

        var oldFirst = items.Count == 0 ? 0 : Math.Min(VisibleRange().First, items.Count - 1);
        var remainder = items.Count == 0 ? 0 : -TileBounds(oldFirst).Y;
        viewport = size;
        var nextCols = ColumnsFor(width);
        lastColumns = nextCols;
        groups.Arrange(nextCols, ActiveRowStride);

        // Only adjust scroll anchor when the grid column count actually changes;
        // resizing within the same column count keeps scroll offset and item sizes completely stable.
        if (!isListView && previousCols != nextCols && items.Count > 0 && previousCols > 0)
        {
            SetOffset(TileBounds(oldFirst).Y + offset + remainder);
        }
        else if (Math.Abs(previousViewport.Height - size.Height) > 0.5)
        {
            SetOffset(offset);
        }

        RealizeTiles();
        backdropLayer.Measure(size);
        foreach (var header in headers.Values) header.Measure(new Size(width, PhotoGroupLayout.HeaderHeight));
        var itemSize = isListView ? new Size(Math.Max(0, viewport.Width), ListRowHeight) : new Size(FixedTileSize, FixedTileSize);
        foreach (var tile in realized.Values) tile.Measure(itemSize);

        var nextExtentHeight = ContentHeight(width);
        var heightOrColumnsChanged = previousCols != nextCols
            || Math.Abs(previousViewport.Height - size.Height) > 0.5
            || Math.Abs(previousExtentHeight - nextExtentHeight) > 0.5;
        if (heightOrColumnsChanged)
        {
            backdropLayer.InvalidateVisual();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
        else if (isListView && Math.Abs(previousViewport.Width - size.Width) > 0.5)
        {
            backdropLayer.InvalidateVisual();
        }
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Math.Abs(viewport.Width - finalSize.Width) > 0.5 || Math.Abs(viewport.Height - finalSize.Height) > 0.5)
        {
            viewport = finalSize;
            lastColumns = ColumnsFor(finalSize.Width);
            groups.Arrange(lastColumns, ActiveRowStride);
            RealizeTiles();
        }
        backdropLayer.Arrange(new Rect(finalSize));
        foreach (var (index, header) in headers)
            header.Arrange(new Rect(0, groups.Sections[index].Top - offset, finalSize.Width, PhotoGroupLayout.HeaderHeight));
        foreach (var tile in realized.Values) tile.Arrange(TileBounds(tile.Index));
        return finalSize;
    }

    private int ColumnsFor(double width)
    {
        if (isListView) return 1;
        if (width <= 0) return 1;
        return Math.Max(1, (int)Math.Floor((width + GridGap) / GridStride));
    }

    private int ActiveColumns => ColumnsFor(viewport.Width);
    private int RowCount => (items.Count + ActiveColumns - 1) / ActiveColumns;
    private double ActiveRowStride => isListView ? ListRowStride : GridStride;

    private double ContentHeight(double width)
    {
        if (items.Count == 0) return 0;
        if (Grouped)
        {
            groups.Arrange(ColumnsFor(width), ActiveRowStride);
            return groups.Height - (isListView ? ListRowGap : GridGap);
        }
        if (isListView) return items.Count * ListRowStride - ListRowGap;
        var cols = ColumnsFor(width);
        var rows = (items.Count + cols - 1) / cols;
        return rows * GridStride - GridGap;
    }

    private Rect TileBounds(int index)
    {
        if (Grouped)
        {
            groups.Arrange(ActiveColumns, ActiveRowStride);
            var pos = groups.Position(index);
            return new Rect(pos.Column * GridStride, pos.Y - offset, isListView ? viewport.Width : FixedTileSize,
                isListView ? ListRowHeight : FixedTileSize);
        }
        if (isListView)
            return new Rect(0, index * ListRowStride - offset, Math.Max(0, viewport.Width), ListRowHeight);
        var cols = ActiveColumns;
        // Left-aligned fixed-size grid (matching FKFinder FastFileListLayout) — zero horizontal shift on resize.
        return new Rect(index % cols * GridStride, index / cols * GridStride - offset, FixedTileSize, FixedTileSize);
    }

    private (int First, int End) VisibleRange()
    {
        var stride = ActiveRowStride;
        if (stride <= 0 || viewport.Height <= 0) return (0, 0);
        var cols = ActiveColumns;
        if (Grouped)
        {
            groups.Arrange(cols, stride);
            return (groups.FirstAt(offset), Math.Min(items.Count, groups.FirstAt(offset + viewport.Height) + cols));
        }
        var first = Math.Min(items.Count, Math.Max(0, (int)Math.Floor(offset / stride) * cols));
        var end = Math.Min(items.Count, Math.Max(0, (int)Math.Ceiling((offset + viewport.Height) / stride) * cols));
        return (first, end);
    }

    private void RealizeTiles(bool refresh = false)
    {
        var cols = ActiveColumns;
        var (first, end) = VisibleRange();
        if (Grouped)
        {
            groups.Arrange(cols, ActiveRowStride);
            var start = groups.SectionAt(offset);
            var last = groups.SectionAt(offset + viewport.Height);
            foreach (var i in headers.Keys.Where(i => i < start || i > last).ToArray())
            {
                Children.Remove(headers[i]);
                headers.Remove(i);
            }
            for (var i = start; i <= last; i++)
            {
                if (headers.ContainsKey(i)) continue;
                var section = groups.Sections[i];
                var header = new TextBlock { Text = $"{section.Label}  ·  {section.Count}", FontSize = 12,
                    FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkSecondary, Padding = new Thickness(4, 6),
                    TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false };
                AutomationProperties.SetName(header, section.Label);
                AutomationProperties.SetAutomationId(header, "desktop-media-group");
                headers.Add(i, header);
                Children.Add(header);
            }
        }
        if (end > first)
        {
            first = Math.Max(0, first - OverscanRows * cols);
            end = Math.Min(items.Count, end + OverscanRows * cols);
        }

        foreach (var tile in realized.Values.ToArray())
        {
            if (indices.TryGetValue(tile.MediaId, out var index) && index >= first && index < end)
            {
                tile.Index = index;
                continue;
            }
            EndHover(tile);
            tile.ContextMenu?.Close();
            tile.SetThumbnail(null, null);
            realized.Remove(tile.MediaId);
            Children.Remove(tile);
        }

        for (var index = first; index < end; index++)
        {
            var item = items[index];
            if (!realized.TryGetValue(item.Id, out var tile))
            {
                tile = new Tile(this, item.Id, index, isListView);
                realized.Add(item.Id, tile);
                PresentTile(tile, item);
                Children.Insert(index - first + 1, tile);
            }
            else
            {
                var childIndex = index - first + 1;
                if (childIndex < Children.Count && Children[childIndex] != tile)
                    Children.Move(Children.IndexOf(tile), childIndex);
                if (refresh) PresentTile(tile, item);
            }
        }
    }

    private void PresentTile(Tile tile, DesktopAssetRow item)
    {
        if (loadThumbnail is { } load)
            tile.LoadThumbnail(item, load);
        else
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
            var bounds = TileBounds(index);
            var isCurrent = id == currentId;
            var isHovered = hovered?.MediaId == id;
            var isFocused = realized.TryGetValue(id, out var tile) && tile.Open.IsFocused
                && tile.Open.Classes.Contains(":focus-visible");

            if (isListView)
            {
                var fill = isCurrent
                    ? (isHovered ? SelectedHoverFill : SelectedFill)
                    : isHovered ? HoverFill
                    : index % 2 == 1 ? AlternateRowFill : null;
                var pen = isFocused ? FocusOutline : null;
                if (fill is not null || pen is not null)
                    context.DrawRectangle(fill, pen, new RoundedRect(bounds.Deflate(0.5), 8));
            }
            else
            {
                var fill = isCurrent
                    ? (isHovered ? SelectedHoverFill : SelectedFill)
                    : isHovered ? HoverFill : null;
                var pen = isFocused ? FocusOutline : isCurrent ? CurrentOutline : isHovered ? HoverOutline : DefaultOutline;
                context.DrawRectangle(fill, pen, new RoundedRect(bounds.Deflate(1), 8));
            }
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || items.Count == 0 || e.Source is not Control source
            || source.GetVisualAncestors().OfType<Tile>().FirstOrDefault() is not { } tile || !Owns(tile)) return;
        var cols = ActiveColumns;
        var stride = Math.Max(1, ActiveRowStride);
        var page = Math.Max(1, (int)(viewport.Height / stride) - 1);
        var column = Grouped ? groups.Position(tile.Index).Column : tile.Index % cols;
        var next = e.Key switch
        {
            Key.Left => isListView ? tile.Index : (column == 0 ? tile.Index : tile.Index - 1),
            Key.Right => isListView ? tile.Index : ((column == cols - 1 || Grouped && tile.Index + 1 < items.Count && groups.Position(tile.Index + 1).Column == 0) ? tile.Index : Math.Min(items.Count - 1, tile.Index + 1)),
            Key.Up => VerticalIndex(tile.Index, -1),
            Key.Down => VerticalIndex(tile.Index, 1),
            Key.Home => 0,
            Key.End => items.Count - 1,
            Key.PageUp => VerticalIndex(tile.Index, -page),
            Key.PageDown => VerticalIndex(tile.Index, page),
            _ => (int?)null
        };
        if (next is null) return;
        var index = next.Value;
        ScrollToTile(index);
        if (realized.TryGetValue(items[index].Id, out var target))
        {
            (ReferenceEquals(source, tile.Check) ? (Control)target.Check : target.Open).Focus(NavigationMethod.Directional);
            e.Handled = true;
        }
    }

    private int VerticalIndex(int index, int rowDelta)
    {
        var cols = ActiveColumns;
        if (Grouped)
        {
            var pos = groups.Position(index);
            return groups.IndexAt(Math.Clamp(pos.Row + rowDelta, 0, groups.Rows - 1), pos.Column);
        }
        var row = Math.Clamp(index / cols + rowDelta, 0, Math.Max(0, RowCount - 1));
        return Math.Min(row * cols + index % cols, items.Count - 1);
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
        private readonly TextBlock? listNameLabel;
        private readonly TextBlock? galleryCaption;
        private readonly TextBlock sourceLabel = new() { FontFamily = StudioTheme.UiFont, FontSize = 10,
            Foreground = StudioTheme.InkMuted, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = false };
        private bool updating;

        public Tile(DesktopAssetFileList list, string mediaId, int index, bool listMode)
        {
            MediaId = mediaId;
            Index = index;

            if (listMode)
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*");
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

                var rowContent = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
                    ColumnSpacing = 8,
                    Margin = new Thickness(4, 0, 8, 0)
                };
                rowContent.Children.Add(thumbFrame);
                Grid.SetColumn(listNameLabel, 1);
                rowContent.Children.Add(listNameLabel);
                Grid.SetColumn(sourceLabel, 2);
                sourceLabel.VerticalAlignment = VerticalAlignment.Center;
                rowContent.Children.Add(sourceLabel);
                Grid.SetColumn(wmBadge, 3);
                rowContent.Children.Add(wmBadge);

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

                var frame = new Border
                {
                    Background = StudioTheme.SubtleSurface,
                    CornerRadius = StudioTheme.RadiusMd,
                    BoxShadow = StudioTheme.ThumbnailShadow,
                    ClipToBounds = true,
                    Child = Thumbnail
                };
                galleryCaption = new TextBlock { FontSize = 10, Foreground = StudioTheme.InkSecondary,
                    TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = false };
                Grid.SetRow(galleryCaption, 1);
                Grid.SetRow(sourceLabel, 2);
                sourceLabel.TextAlignment = TextAlignment.Center;
                var art = new Grid { Margin = new Thickness(4), RowDefinitions = new("*,Auto,Auto"),
                    Children = { frame, icon, galleryCaption, sourceLabel } };
                AutomationProperties.SetAutomationId(frame, "desktop-media-thumb");

                var watermarkIcon = new PhosphorIcon("frame-corners") { Width = 13, Height = 13 };
                TextElement.SetForeground(watermarkIcon, StudioTheme.Accent);
                watermark = new Border
                {
                    Background = StudioTheme.CardSurface,
                    BorderBrush = StudioTheme.Border,
                    BorderThickness = new Thickness(0.5),
                    CornerRadius = StudioTheme.RadiusSm,
                    BoxShadow = StudioTheme.CardShadow,
                    Width = 22, Height = 20, Margin = new Thickness(8),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                    IsHitTestVisible = false, IsVisible = false,
                    Child = watermarkIcon
                };

                Open = new Button
                {
                    Content = art, Template = OpenTemplate, MinWidth = 0, MinHeight = 0, Padding = default,
                    FocusAdorner = null, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    Cursor = new Cursor(StandardCursorType.Hand)
                };

                Check = CreateSelectionCheckBox(list, listMode: false);
                Children.Add(Open);
                Children.Add(watermark);
                Children.Add(Check);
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

        private CheckBox CreateSelectionCheckBox(DesktopAssetFileList list, bool listMode)
        {
            var check = new CheckBox
            {
                Width = 22, Height = 22, MinWidth = 0, MinHeight = 0, Padding = default, FocusAdorner = null,
                Template = SelectionTemplate(), Classes = { "desktop-media-selection" },
                HorizontalAlignment = listMode ? HorizontalAlignment.Center : HorizontalAlignment.Right,
                VerticalAlignment = listMode ? VerticalAlignment.Center : VerticalAlignment.Top,
                Margin = listMode ? new Thickness(6, 0, 2, 0) : new Thickness(5)
            };
            AutomationProperties.SetAutomationId(check, "desktop-media-check");
            check.IsCheckedChanged += (_, _) =>
            {
                if (!updating && list.Owns(this)) list.Toggled?.Invoke(MediaId);
            };
            return check;
        }

        public string MediaId { get; }
        public int Index { get; set; }
        public Button Open { get; }
        public CheckBox Check { get; }
        public Image Thumbnail { get; } = new() { Stretch = Stretch.UniformToFill };

        private NativePreviewBitmapCache.Lease? thumbnailLease;

        private string? requestedKey;
        private CancellationTokenSource? pending;

        public async void LoadThumbnail(DesktopAssetRow row, Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load)
        {
            if (requestedKey == row.ThumbnailKey) return;
            SetThumbnail(null, null);
            requestedKey = row.ThumbnailKey;
            using var request = new CancellationTokenSource();
            pending = request;
            try
            {
                var lease = await load(row, request.Token);
                if (request.IsCancellationRequested) lease?.Dispose();
                else ShowThumbnail(lease?.Bitmap, lease);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally { if (ReferenceEquals(pending, request)) pending = null; }
        }

        public void SetThumbnail(IImage? image, NativePreviewBitmapCache.Lease? lease)
        {
            pending?.Cancel();
            requestedKey = null;
            ShowThumbnail(image, lease);
        }

        private void ShowThumbnail(IImage? image, NativePreviewBitmapCache.Lease? lease)
        {
            var previous = thumbnailLease;
            thumbnailLease = lease;
            Thumbnail.Source = image;
            placeholder.IsVisible = image is null;
            previous?.Dispose();
        }

        public void Present(DesktopAssetRow item, bool selected, bool current, bool hasWatermark)
        {
            AutomationProperties.SetName(Open, item.DisplayName);
            sourceLabel.Text = item.SourceLabel;
            sourceLabel.IsVisible = item.SourceLabel is not null;
            var details = item.SourceDetails;
            ToolTip.SetTip(Open, details ?? item.DisplayName);
            AutomationProperties.SetHelpText(Open, hasWatermark ? (details is null ? "已设置水印" : $"已设置水印\n{details}") : details ?? "");
            AutomationProperties.SetName(Check, "选择 " + item.DisplayName);
            updating = true;
            Check.IsChecked = selected;
            updating = false;
            Open.Classes.Set("current", current);
            watermark.IsVisible = hasWatermark;
            if (listNameLabel is not null) listNameLabel.Text = item.DisplayName;
            if (galleryCaption is not null)
            {
                galleryCaption.IsVisible = item.ThumbnailKey is not null;
                galleryCaption.Text = item.DisplayName;
            }
        }
    }

    private static FuncControlTemplate<CheckBox> SelectionTemplate() => new((parent, _) =>
    {
        var square = new Border
        {
            Width = 16, Height = 16, CornerRadius = StudioTheme.RadiusSm, BorderThickness = new Thickness(0),
            BoxShadow = StudioTheme.CardShadow,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var mark = new PhosphorIcon("check") { Width = 11, Height = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(mark, Brushes.White);
        var icon = new Grid { Width = 16, Height = 16, Children = { square, mark } };
        AutomationProperties.SetAutomationId(icon, "desktop-media-checkbox-square");
        square.Bind(Border.BackgroundProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected =>
            selected == true ? StudioTheme.Info : StudioTheme.Brush("#E9E9E9")));
        mark.Bind(IsVisibleProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected => selected == true));
        var frame = new Border { Child = icon, Background = Brushes.Transparent };
        var outline = new DesktopAccountFocusOutline { TargetCornerRadius = StudioTheme.RadiusSm, SnapToDevicePixels = true, IsHitTestVisible = false };
        return new Grid { Children = { frame, outline } };
    });
}
