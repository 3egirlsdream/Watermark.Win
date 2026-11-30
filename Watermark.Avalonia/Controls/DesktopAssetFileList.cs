using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>Two-column thumbnail browser with viewport-based realization.</summary>
internal sealed class DesktopAssetFileList : Panel, ILogicalScrollable
{
    private const int Columns = 2;
    private const double Gap = 8;
    private const int OverscanRows = 1;
    private static readonly Pen DefaultOutline = new(StudioTheme.Border, 1);
    private static readonly Pen HoverOutline = new(StudioTheme.BorderStrong, 1);
    private static readonly Pen CurrentOutline = new(StudioTheme.Accent, 2);
    private static readonly Pen FocusOutline = new(StudioTheme.AccentPressed, 2);

    private readonly Dictionary<string, Tile> realized = new(StringComparer.Ordinal);
    private readonly TileOutlines outlines;
    private IReadOnlyList<WMWorkspaceMedia> original = [];
    private IReadOnlyList<WMWorkspaceMedia> items = [];
    private Dictionary<string, int> indices = new(StringComparer.Ordinal);
    private Func<WMWorkspaceMedia, IImage?> thumbnail = _ => null;
    private Func<string, bool>? hasWatermark;
    private string? currentId;
    private Size viewport;
    private double offset;
    private Tile? hovered;
    private ContextMenu? openMenu;

    public event Action<string>? Selected;
    public event Action<string>? Toggled;
    public event Action<string, Control>? Hovered;
    public event Action? HoverEnded;
    public Func<string, IReadOnlyList<MenuItem>>? CreateMediaCommands { get; set; }

    public DesktopAssetFileList()
    {
        Background = StudioTheme.CardSurface;
        ClipToBounds = true;
        outlines = new TileOutlines(this) { IsHitTestVisible = false };
        Children.Add(outlines);
    }

    public bool? SortAscending { get; private set; }

    public void SortByName()
    {
        SortAscending = SortAscending != true;
        UpdateItems(keepAnchor: false);
    }

    public void Present(IReadOnlyList<WMWorkspaceMedia> media, string? currentMediaId,
        Func<WMWorkspaceMedia, IImage?> getThumbnail, Func<string, bool>? getHasWatermark)
    {
        original = media;
        currentId = currentMediaId;
        thumbnail = getThumbnail;
        hasWatermark = getHasWatermark;
        UpdateItems();
    }

    private void UpdateItems(bool keepAnchor = true)
    {
        // Keep the top visible photo in view across passive changes to the library.
        var oldRow = (int)Math.Floor(offset / RowStride);
        var oldIndex = oldRow * Columns;
        var anchor = keepAnchor && oldIndex < items.Count ? items[oldIndex].Id : null;
        items = SortAscending switch
        {
            true => original.OrderBy(item => item.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToArray(),
            false => original.OrderByDescending(item => item.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToArray(),
            null => original
        };
        indices = new Dictionary<string, int>(items.Count, StringComparer.Ordinal);
        for (var index = 0; index < items.Count; index++) indices.Add(items[index].Id, index);

        var anchored = anchor is not null && indices.TryGetValue(anchor, out var newIndex)
            ? newIndex / Columns * RowStride + offset - oldRow * RowStride : keepAnchor ? offset : 0;
        SetOffset(anchored);
        RealizeTiles(refresh: true);
        InvalidateMeasure();
        outlines.InvalidateVisual();
        RaiseScrollInvalidated(EventArgs.Empty);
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
    public Size ScrollSize => new(0, RowStride);
    public Size PageScrollSize => new(0, Math.Max(RowStride, viewport.Height - RowStride));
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
            outlines.InvalidateVisual();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
    }

    private bool SetOffset(double value)
    {
        var next = double.IsFinite(value) ? Math.Clamp(value, 0, Math.Max(0, Extent.Height - viewport.Height)) : 0;
        if (offset == next) return false;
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
        var top = index / Columns * RowStride;
        if (top < offset) Offset = new Vector(0, top);
        else if (top + CellSize > offset + viewport.Height) Offset = new Vector(0, top + CellSize - viewport.Height);
        return previous != offset;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 204;
        var size = new Size(width, double.IsFinite(availableSize.Height) ? availableSize.Height : Math.Min(ContentHeight(width), 600));
        var changed = viewport != size;
        var oldStride = RowStride;
        viewport = size;
        SetOffset(oldStride == RowStride ? offset : offset / oldStride * RowStride);
        RealizeTiles();
        outlines.Measure(size);
        var cell = new Size(CellSize, CellSize);
        foreach (var tile in realized.Values) tile.Measure(cell);
        if (changed)
        {
            CloseMenus();
            outlines.InvalidateVisual();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        outlines.Arrange(new Rect(finalSize));
        foreach (var tile in realized.Values) tile.Arrange(TileBounds(tile.Index));
        return finalSize;
    }

    private int RowCount => (items.Count + Columns - 1) / Columns;
    private static double CellSizeFor(double width) => Math.Max(0, Math.Floor((width - Gap) / Columns));
    private double CellSize => CellSizeFor(viewport.Width);
    private double RowStride => CellSize + Gap;
    private double ContentHeight(double width) => RowCount == 0 ? 0 : RowCount * (CellSizeFor(width) + Gap) - Gap;

    private Rect TileBounds(int index) => new((viewport.Width - Columns * CellSize - Gap) / 2 + index % Columns * RowStride,
        index / Columns * RowStride - offset, CellSize, CellSize);

    private (int First, int End) VisibleRange()
    {
        if (CellSize <= 0 || viewport.Height <= 0) return (0, 0);
        var first = Math.Min(items.Count, (int)Math.Floor(offset / RowStride) * Columns);
        var end = Math.Min(items.Count, (int)Math.Ceiling((offset + viewport.Height) / RowStride) * Columns);
        return (first, end);
    }

    private void RealizeTiles(bool refresh = false)
    {
        var (first, end) = VisibleRange();
        if (end > first)
        {
            first = Math.Max(0, first - OverscanRows * Columns);
            end = Math.Min(items.Count, end + OverscanRows * Columns);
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
            tile.Thumbnail.Source = null;
            realized.Remove(tile.MediaId);
            Children.Remove(tile);
        }

        for (var index = first; index < end; index++)
        {
            var item = items[index];
            if (!realized.TryGetValue(item.Id, out var tile))
            {
                tile = new Tile(this, item.Id, index);
                realized.Add(item.Id, tile);
                tile.Present(item, item.Id == currentId, thumbnail(item), hasWatermark?.Invoke(item.Id) == true);
                Children.Insert(index - first + 1, tile);
            }
            else
            {
                var childIndex = index - first + 1;
                if (Children[childIndex] != tile)
                    Children.Move(Children.IndexOf(tile), childIndex);
                if (refresh) tile.Present(item, item.Id == currentId, thumbnail(item), hasWatermark?.Invoke(item.Id) == true);
            }
        }
    }

    private void DrawTiles(DrawingContext context)
    {
        var (first, end) = VisibleRange();
        for (var index = first; index < end; index++)
        {
            var id = items[index].Id;
            var focus = realized.TryGetValue(id, out var tile) && tile.Open.IsFocused
                && tile.Open.Classes.Contains(":focus-visible");
            var pen = focus ? FocusOutline : id == currentId ? CurrentOutline : hovered?.MediaId == id ? HoverOutline : DefaultOutline;
            context.DrawRectangle(null, pen, new RoundedRect(TileBounds(index).Deflate(1), 7));
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || items.Count == 0 || e.Source is not Control source
            || source.GetVisualAncestors().OfType<Tile>().FirstOrDefault() is not { } tile || !Owns(tile)) return;
        var page = Math.Max(1, (int)(viewport.Height / RowStride) - 1);
        var next = e.Key switch
        {
            Key.Left => tile.Index % Columns == 0 ? tile.Index : tile.Index - 1,
            Key.Right => tile.Index % Columns == Columns - 1 ? tile.Index : Math.Min(items.Count - 1, tile.Index + 1),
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
        var row = Math.Clamp(index / Columns + rowDelta, 0, RowCount - 1);
        return Math.Min(row * Columns + index % Columns, items.Count - 1);
    }

    private bool Owns(Tile tile) => realized.TryGetValue(tile.MediaId, out var active) && ReferenceEquals(active, tile);

    private void BeginHover(Tile tile, PointerEventArgs args)
    {
        if (args.Pointer.Type != PointerType.Mouse || args.GetCurrentPoint(tile).Properties.IsLeftButtonPressed
            || openMenu is not null || !IsEffectivelyEnabled || ReferenceEquals(hovered, tile) || !Owns(tile)) return;
        EndHover();
        hovered = tile;
        outlines.InvalidateVisual();
        Hovered?.Invoke(tile.MediaId, tile);
    }

    private void EndHover(Tile? tile = null)
    {
        if (hovered is null || tile is not null && !ReferenceEquals(hovered, tile)) return;
        hovered = null;
        outlines.InvalidateVisual();
        HoverEnded?.Invoke();
    }

    private sealed class TileOutlines(DesktopAssetFileList list) : Control
    {
        public override void Render(DrawingContext context) => list.DrawTiles(context);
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
        private bool updating;

        public Tile(DesktopAssetFileList list, string mediaId, int index)
        {
            MediaId = mediaId;
            Index = index;
            var icon = new PhosphorIcon("file-image", "light")
            {
                Width = 23, Height = 23, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            TextElement.SetForeground(icon, StudioTheme.InkSecondary);
            placeholder = icon;
            var frame = new Border
            {
                Background = StudioTheme.SubtleSurface, CornerRadius = new CornerRadius(5), ClipToBounds = true, Child = Thumbnail
            };
            var art = new Grid { Margin = new Thickness(3), Children = { frame, icon } };
            AutomationProperties.SetAutomationId(frame, "desktop-media-thumb");
            var watermarkIcon = new PhosphorIcon("frame-corners") { Width = 14, Height = 14 };
            TextElement.SetForeground(watermarkIcon, StudioTheme.AccentHover);
            watermark = new Border
            {
                Background = Brushes.White, CornerRadius = new CornerRadius(4), BoxShadow = StudioTheme.CardShadow,
                Width = 21, Height = 19, Margin = new Thickness(7), HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, IsVisible = false, Child = watermarkIcon
            };
            Open = new Button
            {
                Content = art, Template = OpenTemplate, MinWidth = 0, MinHeight = 0, Padding = default,
                FocusAdorner = null, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch
            };
            AutomationProperties.SetAutomationId(Open, "desktop-media-open");
            Open.Click += (_, _) => { if (list.Owns(this)) list.Selected?.Invoke(MediaId); };
            Open.GotFocus += (_, _) => list.outlines.InvalidateVisual();
            Open.LostFocus += (_, _) => list.outlines.InvalidateVisual();

            Check = new CheckBox
            {
                Width = 22, Height = 22, MinWidth = 0, MinHeight = 0, Padding = default, FocusAdorner = null,
                Template = SelectionTemplate(), Classes = { "desktop-media-selection" },
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(4)
            };
            AutomationProperties.SetAutomationId(Check, "desktop-media-check");
            Check.IsCheckedChanged += (_, _) =>
            {
                if (!updating && list.Owns(this)) list.Toggled?.Invoke(MediaId);
            };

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
            };
            AutomationProperties.SetAutomationId(menu, "desktop-media-context-menu");
            ContextMenu = menu;
            Children.Add(Open);
            Children.Add(watermark);
            Children.Add(Check);
            PointerEntered += (_, args) => list.BeginHover(this, args);
            PointerMoved += (_, args) => list.BeginHover(this, args);
            PointerExited += (_, _) => list.EndHover(this);
            AddHandler(PointerPressedEvent, (_, _) => list.EndHover(this), RoutingStrategies.Tunnel);
            AutomationProperties.SetAutomationId(this, "desktop-media-tile");
        }

        public string MediaId { get; }
        public int Index { get; set; }
        public Button Open { get; }
        public CheckBox Check { get; }
        public Image Thumbnail { get; } = new() { Stretch = Stretch.UniformToFill };

        public void Present(WMWorkspaceMedia item, bool current, IImage? thumbnail, bool hasWatermark)
        {
            AutomationProperties.SetName(Open, item.DisplayName);
            AutomationProperties.SetHelpText(Open, hasWatermark ? "已设置水印" : "");
            AutomationProperties.SetName(Check, "选择 " + item.DisplayName);
            updating = true;
            Check.IsChecked = item.IsSelected;
            updating = false;
            Open.Classes.Set("current", current);
            Thumbnail.Source = thumbnail;
            placeholder.IsVisible = thumbnail is null;
            watermark.IsVisible = hasWatermark;
        }
    }

    private static FuncControlTemplate<CheckBox> SelectionTemplate() => new((parent, _) =>
    {
        var square = new Border
        {
            Width = 14, Height = 14, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), BoxShadow = StudioTheme.CardShadow,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var mark = new PhosphorIcon("check") { Width = 11, Height = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(mark, Brushes.White);
        var icon = new Grid { Width = 14, Height = 14, Children = { square, mark } };
        AutomationProperties.SetAutomationId(icon, "desktop-media-checkbox-square");
        square.Bind(Border.BackgroundProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected => selected == true ? StudioTheme.Accent : Brushes.White));
        square.Bind(Border.BorderBrushProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected => selected == true ? StudioTheme.Accent : StudioTheme.BorderStrong));
        mark.Bind(IsVisibleProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected => selected == true));
        var frame = new Border { Child = icon, Background = Brushes.Transparent };
        var outline = new DesktopAccountFocusOutline { TargetCornerRadius = new CornerRadius(3), SnapToDevicePixels = true, IsHitTestVisible = false };
        return new Grid { Children = { frame, outline } };
    });
}
