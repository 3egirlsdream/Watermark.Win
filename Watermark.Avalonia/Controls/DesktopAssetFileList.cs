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
internal sealed class DesktopAssetFileList : Panel, ILogicalScrollable
{
    internal const double ListRowHeight = 36;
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
        ratioRefresh.Tick += (_, _) =>
        {
            ratioRefresh.Stop();
            if (!Appearance.Compact || isListView) return;
            var anchor = Anchor();
            groups.SetRatios(items, thumbnailRatios);
            Reflow(anchor);
            InvalidateMeasure();
            backdropLayer.InvalidateVisual();
            RaiseScrollInvalidated(EventArgs.Empty);
        };
    }

    private readonly PhotoGroupLayout groups = new();
    private readonly Dictionary<int, TextBlock> headers = [];
    private bool Grouped => groups.HasHeaders;
    internal PhotoListOptions Options { get; private set; } = new();

    public bool ShowFileColumns { get; private set; }

    public void SetFileColumns(bool visible)
    {
        if (ShowFileColumns == visible) return;
        ShowFileColumns = visible;
        foreach (var tile in realized.Values) tile.SetFileColumns(visible);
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
            isListView = value;
            if (!value && Appearance.Compact) groups.SetRatios(items, thumbnailRatios);
            CloseMenus();
            ClearRealizedTiles();
            offset = 0;
            StopMorph();
            ArrangeRows();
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
        StopMorph();
        var oldIndex = VisibleRange().First;
        var anchor = keepAnchor && oldIndex < items.Count ? items[oldIndex].Id : null;
        var remainder = anchor is null ? 0 : -TileBounds(oldIndex).Y;
        items = PhotoListOrdering.Order(original, Options);
        indices = new Dictionary<string, int>(items.Count, StringComparer.Ordinal);
        for (var index = 0; index < items.Count; index++) indices.Add(items[index].Id, index);
        foreach (var header in headers.Values) Children.Remove(header);
        headers.Clear();
        groups.Reset(items, Options.Group);
        var keys = items.Select(item => item.ThumbnailKey ?? item.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var key in thumbnailRatios.Keys.Where(key => !keys.Contains(key)).ToArray()) thumbnailRatios.Remove(key);
        groups.SetRatios(items, thumbnailRatios);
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
        RealizeTiles(refresh: true);
    }

    private void ArrangeRows() => groups.Arrange(viewport.Width, Appearance, isListView);
    private Rect TileBounds(int index) => groups.Bounds(index).Translate(new Vector(0, -offset));
    private (int First, int End) VisibleRange() => groups.Range(offset, offset + viewport.Height);

    private (int First, double Y) Anchor()
    {
        if (offset <= 0 || items.Count == 0) return (-1, 0);
        var index = VisibleRange().First;
        return (index, TileBounds(index).Y);
    }

    private void Reflow((int First, double Y) anchor)
    {
        ArrangeRows();
        SetOffset(anchor.First >= 0 ? groups.Bounds(anchor.First).Y - anchor.Y : offset);
    }

    internal void SetAppearance(PhotoGridAppearance value, bool animate)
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
        if (value.Compact && !Appearance.Compact) groups.SetRatios(items, thumbnailRatios);
        Appearance = value;
        Reflow(anchor);
        if (!isListView)
        {
            foreach (var tile in realized.Values) tile.StylePhoto(value);
            RealizeTiles();
            StartMorph(start);
        }
        InvalidateMeasure();
        backdropLayer.InvalidateVisual();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    private void RememberRatio(string key, IImage image)
    {
        if (image.Size.Height <= 0 || image.Size.Width <= 0) return;
        var ratio = image.Size.Width / image.Size.Height;
        if (thumbnailRatios.TryGetValue(key, out var previous) && Math.Abs(previous - ratio) < .015) return;
        thumbnailRatios[key] = ratio;
        if (Appearance.Compact && !isListView && !ratioRefresh.IsEnabled) ratioRefresh.Start();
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
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 204;
        var height = double.IsFinite(availableSize.Height) ? availableSize.Height : Math.Min(groups.Height, 600);
        SetViewport(new(width, height));
        RealizeTiles();
        backdropLayer.Measure(viewport);
        foreach (var header in headers.Values) header.Measure(new Size(width, PhotoGroupLayout.HeaderHeight));
        foreach (var tile in realized.Values) tile.Measure(groups.Bounds(tile.Index).Size);
        return viewport;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (viewport != finalSize)
        {
            SetViewport(finalSize);
            RealizeTiles();
        }
        backdropLayer.Arrange(new Rect(finalSize));
        foreach (var (index, header) in headers)
            header.Arrange(new Rect(0, groups.Sections[index].Top - offset, finalSize.Width, PhotoGroupLayout.HeaderHeight));
        foreach (var tile in realized.Values)
        {
            var target = TileBounds(tile.Index);
            tile.Arrange(target);
            if (morphStarts is not null)
            {
                var actual = MovingBounds(tile.MediaId, target);
                var transform = tile.RenderTransform as MatrixTransform ?? new MatrixTransform();
                transform.Matrix = new Matrix(actual.Width / target.Width, 0, 0, actual.Height / target.Height,
                    actual.X - target.X, actual.Y - target.Y);
                tile.RenderTransform = transform;
            }
        }
        return finalSize;
    }

    private void RealizeTiles(bool refresh = false)
    {
        var (first, end) = groups.Range(offset, offset + viewport.Height, OverscanRows);
        if (Grouped)
        {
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
            var bounds = MovingBounds(id, TileBounds(index));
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
                var pen = isFocused ? FocusOutline : isCurrent || (isSelected?.Invoke(id) ?? item.IsSelected) ? CurrentOutline : isHovered ? HoverOutline : DefaultOutline;
                context.DrawRectangle(fill, pen, new RoundedRect(bounds.Deflate(1), 8));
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
        private readonly PhotoListFileColumns? fileColumns;
        private readonly Border? sourceTag;
        private readonly Grid? tags;
        private readonly TextBlock? galleryCaption;
        private readonly Grid? photoArt;
        private readonly Border? captionShade;
        private readonly PhotoCaptionGlass? glass;
        private readonly TextBlock? formatLabel;
        private readonly DesktopAssetFileList owner;
        private string ratioKey;
        private static readonly IBrush NameGradient = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Color.FromArgb(180, 0, 0, 0), 1) }
        };
        private readonly TextBlock sourceLabel = new() { FontFamily = StudioTheme.UiFont, FontSize = 10,
            Foreground = StudioTheme.InkMuted, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = false };
        private bool updating;

        public Tile(DesktopAssetFileList list, string mediaId, int index, bool listMode)
        {
            owner = list;
            ratioKey = MediaId = mediaId;
            RenderTransformOrigin = RelativePoint.TopLeft;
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
                var rowContent = new Grid
                {
                    ColumnDefinitions = new("Auto,*,Auto"), Margin = new Thickness(4, 0, 8, 0)
                };
                thumbFrame.Margin = new Thickness(0, 0, 8, 0);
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
                var frame = new Border
                {
                    Background = StudioTheme.SubtleSurface, CornerRadius = new CornerRadius(5),
                    ClipToBounds = true, Child = layers
                };
                formatLabel = new TextBlock { FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White };
                AutomationProperties.SetAutomationId(formatLabel, "desktop-photo-type");
                sourceLabel.Foreground = Brushes.White;
                var badge = new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(5), Padding = new Thickness(4, 1), CornerRadius = new CornerRadius(3),
                    Background = new SolidColorBrush(Color.FromArgb(145, 0, 0, 0)), IsHitTestVisible = false,
                    Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { formatLabel, sourceLabel } }
                };
                layers.Children.Add(badge);
                glass = new PhotoCaptionGlass(Thumbnail);
                captionShade = new Border
                {
                    VerticalAlignment = VerticalAlignment.Bottom, ClipToBounds = true, IsHitTestVisible = false,
                    Child = glass
                };
                layers.Children.Add(captionShade);
                galleryCaption = new TextBlock
                {
                    FontSize = 13, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Bottom,
                    TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, IsHitTestVisible = false
                };
                AutomationProperties.SetAutomationId(galleryCaption, "desktop-photo-name");
                photoArt = new Grid { RowDefinitions = new("*,Auto"), Children = { frame, galleryCaption } };
                StylePhoto(list.Appearance);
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
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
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
                    if (e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty) UpdateCheck();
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
            photoArt.Margin = new Thickness(1);
            galleryCaption.FontSize = style.Size <= 96 ? 11 : 13;
            Grid.SetRow(galleryCaption, style.NameOutside ? 1 : 0);
            galleryCaption.Height = style.NameOutside ? 22 : double.NaN;
            galleryCaption.Padding = style.NameOutside ? new Thickness(2, 3, 2, 0) : new Thickness(7, 0, 7, 4);
            galleryCaption.Foreground = style.NameOutside ? StudioTheme.InkPrimary : Brushes.White;
            captionShade.IsVisible = !style.NameOutside;
            captionShade.Height = style.GlassCaption ? (style.Size <= 96 ? 22 : 26) : 34;
            captionShade.Background = style.GlassCaption ? Brushes.Transparent : NameGradient;
            glass!.IsVisible = style.GlassCaption && !style.NameOutside;
        }

        private void UpdateCheck()
        {
            if (photoArt is not null) Check.Opacity = IsPointerOver || IsKeyboardFocusWithin || Check.IsChecked == true ? 1 : 0;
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
        private int requestedPixels;
        private CancellationTokenSource? pending;

        public async void LoadThumbnail(DesktopAssetRow row, Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load)
        {
            ratioKey = row.ThumbnailKey ?? MediaId;
            if (requestedKey == row.ThumbnailKey && requestedPixels >= owner.ThumbnailPixels) return;
            if (requestedKey != row.ThumbnailKey) SetThumbnail(null, null);
            else pending?.Cancel();
            requestedPixels = owner.ThumbnailPixels;
            requestedKey = row.ThumbnailKey;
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
            requestedKey = null;
            ShowThumbnail(image, lease);
        }

        private void ShowThumbnail(IImage? image, NativePreviewBitmapCache.Lease? lease)
        {
            var previous = thumbnailLease;
            thumbnailLease = lease;
            Thumbnail.Source = image;
            glass?.InvalidateImage();
            if (image is not null && owner.indices.TryGetValue(MediaId, out var index)
                && owner.items[index].Facts?.Photo is not { Width: > 0, Height: > 0 })
                owner.RememberRatio(ratioKey, image);
            placeholder.IsVisible = image is null;
            previous?.Dispose();
        }

        public void SetFileColumns(bool visible)
        {
            if (fileColumns is null || tags is null) return;
            fileColumns.IsVisible = visible;
            DockPanel.SetDock(tags, visible ? Dock.Right : Dock.Bottom);
            tags.Margin = visible ? new Thickness(6, 0, 0, 0) : default;
            sourceTag!.Padding = new Thickness(visible ? 5 : 3, 1);
        }

        public void Present(DesktopAssetRow item, bool selected, bool current, bool hasWatermark)
        {
            AutomationProperties.SetName(Open, item.DisplayName);
            sourceLabel.Text = item.SourceLabel;
            sourceLabel.IsVisible = item.SourceLabel is not null && (photoArt is null || item.Imported && item.SourceFolder is not null);
            if (sourceTag is not null) sourceTag.IsVisible = sourceLabel.IsVisible;
            if (tags is not null)
            {
                tags.IsVisible = sourceLabel.IsVisible || hasWatermark;
                watermark.Margin = sourceLabel.IsVisible ? new Thickness(3, 0, 0, 0) : default;
            }
            fileColumns?.Present(item);
            if (formatLabel is not null) formatLabel.Text = item.FileType;
            var details = item.SourceDetails;
            ToolTip.SetTip(Open, details ?? item.DisplayName);
            AutomationProperties.SetHelpText(Open, hasWatermark ? (details is null ? "已设置水印" : $"已设置水印\n{details}") : details ?? "");
            AutomationProperties.SetName(Check, "选择 " + item.DisplayName);
            updating = true;
            Check.IsChecked = selected;
            updating = false;
            UpdateCheck();
            Open.Classes.Set("current", current);
            watermark.IsVisible = hasWatermark;
            if (listNameLabel is not null) listNameLabel.Text = item.DisplayName;
            if (galleryCaption is not null)
            {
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
