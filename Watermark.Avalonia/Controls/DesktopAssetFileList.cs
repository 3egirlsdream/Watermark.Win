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

/// <summary>The desktop media library uses FKFinder's compact file-list geometry and viewport painting.</summary>
internal sealed class DesktopAssetFileList : Panel, ILogicalScrollable
{
    internal const double RowHeight = 30;
    internal const double NameInset = 43;
    internal const double TrailingInset = 26;
    private const int OverscanRows = 2;
    private static readonly IBrush Stripe = StudioTheme.Brush("#F7F8FA");
    private static readonly IBrush Hover = StudioTheme.Brush("#ECEEF2");
    private static readonly IBrush Selection = StudioTheme.Brush("#E5EEFC");
    private static readonly IBrush SelectedHover = StudioTheme.Brush("#D8E6FA");
    private static readonly Pen FocusOutline = new(StudioTheme.Brush("#2463D4"), 1);

    private readonly Dictionary<string, Row> realized = new(StringComparer.Ordinal);
    private readonly RowBackground background;
    private IReadOnlyList<WMWorkspaceMedia> original = [];
    private IReadOnlyList<WMWorkspaceMedia> items = [];
    private Dictionary<string, int> indices = new(StringComparer.Ordinal);
    private Func<WMWorkspaceMedia, IImage?> thumbnail = _ => null;
    private Func<string, bool>? hasWatermark;
    private string? currentId;
    private Size viewport;
    private double offset;
    private Row? hovered;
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
        background = new RowBackground(this) { IsHitTestVisible = false };
        Children.Add(background);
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
        // Keep the top visible file at the same viewport position across list changes, as FKFinder does.
        var oldIndex = (int)Math.Floor(offset / RowHeight);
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
            ? newIndex * RowHeight + offset - oldIndex * RowHeight : keepAnchor ? offset : 0;
        SetOffset(anchored);
        RealizeRows(refresh: true);
        InvalidateMeasure();
        background.InvalidateVisual();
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
    public Size Extent => new(viewport.Width, items.Count * RowHeight);
    public Size ScrollSize => new(0, RowHeight);
    public Size PageScrollSize => new(0, Math.Max(RowHeight, viewport.Height - RowHeight));
    public event EventHandler? ScrollInvalidated;
    public void RaiseScrollInvalidated(EventArgs e) => ScrollInvalidated?.Invoke(this, e);

    public Vector Offset
    {
        get => new(0, offset);
        set
        {
            if (!SetOffset(value.Y)) return;
            RealizeRows();
            InvalidateMeasure();
            background.InvalidateVisual();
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
        var row = target as Row ?? target.GetVisualAncestors().OfType<Row>().FirstOrDefault();
        return row is not null && Owns(row) && ScrollToRow(row.Index);
    }

    public Control? GetControlInDirection(NavigationDirection direction, Control? from) => null;

    private bool ScrollToRow(int index)
    {
        var previous = offset;
        var top = index * RowHeight;
        if (top < offset) Offset = new Vector(0, top);
        else if (top + RowHeight > offset + viewport.Height) Offset = new Vector(0, top + RowHeight - viewport.Height);
        return previous != offset;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : 236,
            double.IsFinite(availableSize.Height) ? availableSize.Height : Math.Min(Extent.Height, 20 * RowHeight));
        var changed = viewport != size;
        viewport = size;
        SetOffset(offset);
        RealizeRows();
        background.Measure(size);
        foreach (var row in realized.Values) row.Measure(new Size(size.Width, RowHeight));
        if (changed) RaiseScrollInvalidated(EventArgs.Empty);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        background.Arrange(new Rect(finalSize));
        foreach (var row in realized.Values)
            row.Arrange(new Rect(0, row.Index * RowHeight - offset, finalSize.Width, RowHeight));
        return finalSize;
    }

    private (int First, int End) VisibleRange()
    {
        if (viewport.Height <= 0) return (0, 0);
        var first = Math.Min(items.Count, (int)Math.Floor(offset / RowHeight));
        var end = Math.Min(items.Count, (int)Math.Ceiling((offset + viewport.Height) / RowHeight));
        return (first, end);
    }

    private void RealizeRows(bool refresh = false)
    {
        var (first, end) = VisibleRange();
        if (end > first)
        {
            first = Math.Max(0, first - OverscanRows);
            end = Math.Min(items.Count, end + OverscanRows);
        }

        foreach (var row in realized.Values.ToArray())
        {
            if (indices.TryGetValue(row.MediaId, out var index) && index >= first && index < end)
            {
                row.Index = index;
                continue;
            }
            EndHover(row);
            row.ContextMenu?.Close();
            row.Thumbnail.Source = null;
            realized.Remove(row.MediaId);
            Children.Remove(row);
        }

        for (var index = first; index < end; index++)
        {
            var item = items[index];
            if (!realized.TryGetValue(item.Id, out var row))
            {
                row = new Row(this, item.Id, index);
                realized.Add(item.Id, row);
                row.Present(item, item.Id == currentId, thumbnail(item), hasWatermark?.Invoke(item.Id) == true);
                Children.Insert(index - first + 1, row);
            }
            else
            {
                var childIndex = index - first + 1;
                if (Children[childIndex] != row)
                    Children.Move(Children.IndexOf(row), childIndex);
                if (refresh) row.Present(item, item.Id == currentId, thumbnail(item), hasWatermark?.Invoke(item.Id) == true);
            }
        }
    }

    private void DrawRows(DrawingContext context)
    {
        var (first, end) = VisibleRange();
        for (var index = first; index < end; index++)
        {
            var id = items[index].Id;
            var isHovered = hovered?.MediaId == id;
            var fill = id == currentId ? isHovered ? SelectedHover : Selection
                : isHovered ? Hover : index % 2 == 1 ? Stripe : null;
            var row = new Rect(0, index * RowHeight - offset, Bounds.Width, RowHeight);
            var focus = realized.TryGetValue(id, out var realizedRow) && realizedRow.Open.IsFocused
                && realizedRow.Open.Classes.Contains(":focus-visible");
            context.DrawRectangle(fill, focus ? FocusOutline : null, new RoundedRect(row.Deflate(.5), 7.5));
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || items.Count == 0 || e.Source is not Control source
            || source.GetVisualAncestors().OfType<Row>().FirstOrDefault() is not { } row || !Owns(row)) return;
        var page = Math.Max(1, (int)(viewport.Height / RowHeight) - 1);
        var next = e.Key switch
        {
            Key.Up => row.Index - 1,
            Key.Down => row.Index + 1,
            Key.Home => 0,
            Key.End => items.Count - 1,
            Key.PageUp => row.Index - page,
            Key.PageDown => row.Index + page,
            _ => (int?)null
        };
        if (next is null) return;
        var index = Math.Clamp(next.Value, 0, items.Count - 1);
        ScrollToRow(index);
        if (realized.TryGetValue(items[index].Id, out var target))
        {
            (ReferenceEquals(source, row.Check) ? (Control)target.Check : target.Open).Focus(NavigationMethod.Directional);
            e.Handled = true;
        }
    }

    private bool Owns(Row row) => realized.TryGetValue(row.MediaId, out var active) && ReferenceEquals(active, row);

    private void BeginHover(Row row, PointerEventArgs args)
    {
        if (args.Pointer.Type != PointerType.Mouse || args.GetCurrentPoint(row).Properties.IsLeftButtonPressed
            || openMenu is not null || !IsEffectivelyEnabled || ReferenceEquals(hovered, row) || !Owns(row)) return;
        EndHover();
        hovered = row;
        background.InvalidateVisual();
        Hovered?.Invoke(row.MediaId, row);
    }

    private void EndHover(Row? row = null)
    {
        if (hovered is null || row is not null && !ReferenceEquals(hovered, row)) return;
        hovered = null;
        background.InvalidateVisual();
        HoverEnded?.Invoke();
    }

    private sealed class RowBackground(DesktopAssetFileList list) : Control
    {
        public override void Render(DrawingContext context) => list.DrawRows(context);
    }

    private sealed class Row : Grid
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
        private readonly TextBlock name;
        private readonly Control watermark;
        private readonly Control placeholder;
        private bool updating;

        public Row(DesktopAssetFileList list, string mediaId, int index)
        {
            MediaId = mediaId;
            Index = index;
            var icon = new PhosphorIcon("file-image", "light") { Width = 18, Height = 18 };
            TextElement.SetForeground(icon, StudioTheme.InkSecondary);
            placeholder = icon;
            var frame = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(2), ClipToBounds = true, Child = Thumbnail };
            var art = new Grid { Children = { icon, frame } };
            AutomationProperties.SetAutomationId(frame, "desktop-media-thumb");
            name = new TextBlock
            {
                FontSize = 13, Foreground = StudioTheme.InkPrimary, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            watermark = new PhosphorIcon("frame-corners") { Width = 14, Height = 14, IsVisible = false };
            TextElement.SetForeground(watermark, StudioTheme.AccentHover);
            var details = new Grid
            {
                ColumnDefinitions = new("18,*,14"), ColumnSpacing = 10, Margin = new Thickness(15, 0, TrailingInset + 5, 0),
                Children = { art, name, watermark }
            };
            SetColumn(name, 1);
            SetColumn(watermark, 2);
            Open = new Button
            {
                Content = details, Template = OpenTemplate, MinWidth = 0, MinHeight = 0, Padding = default,
                FocusAdorner = null, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch
            };
            AutomationProperties.SetAutomationId(Open, "desktop-media-open");
            Open.Click += (_, _) => { if (list.Owns(this)) list.Selected?.Invoke(MediaId); };
            Open.GotFocus += (_, _) => list.background.InvalidateVisual();
            Open.LostFocus += (_, _) => list.background.InvalidateVisual();

            Check = new CheckBox
            {
                Width = 22, Height = 22, MinWidth = 0, MinHeight = 0, Padding = default, FocusAdorner = null,
                Template = SelectionTemplate(), Classes = { "desktop-media-selection" },
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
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
        public Image Thumbnail { get; } = new() { Stretch = Stretch.Uniform };

        public void Present(WMWorkspaceMedia item, bool current, IImage? thumbnail, bool hasWatermark)
        {
            name.Text = item.DisplayName;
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
            Width = 14, Height = 14, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1),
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
