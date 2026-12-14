using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

/// <summary>
/// Image-only Gallery View migrated from FKFinder FileGalleryView + FileListView.Gallery:
/// rounded stage with PhotoPreviewStage + floating liquid-glass PhotoPreviewActionBar,
/// draggable splitter with persisted height, and virtualized horizontal filmstrip with edge fades.
/// </summary>
public sealed class DesktopPhotoGalleryView : UserControl
{
    public const double MinStripHeight = 84;
    public const double DefaultStripHeight = 108;
    public const double MaxStripHeight = 168;

    private sealed class StripMetrics
    {
        private double stripHeight = DefaultStripHeight;
        public event Action? Changed;

        public double StripHeight
        {
            get => stripHeight;
            set
            {
                var clamped = Math.Round(Math.Clamp(value, MinStripHeight, MaxStripHeight));
                if (Math.Abs(stripHeight - clamped) < 0.5) return;
                stripHeight = clamped;
                Changed?.Invoke();
            }
        }

        public double FrameHeight => Math.Clamp(Math.Round(stripHeight - 48), 36, 120);
        public double FrameWidth => Math.Round(FrameHeight * 1.28);
        public double CellWidth => FrameWidth + 8;
        public double ImageSize => Math.Max(26, FrameHeight - 12);
    }

    private readonly Border stageBorder;
    private readonly PhotoPreviewStage stage = new();
    private readonly PhotoPreviewActionBar actionBar = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(14, 0, 14, 14),
        IsVisible = false
    };
    private readonly Border splitter;
    private readonly ListBox filmstrip;
    private readonly Border edgeFadeLeft;
    private readonly Border edgeFadeRight;
    private readonly StripMetrics metrics = new();

    private IReadOnlyList<DesktopAssetRow> rows = [];
    private Dictionary<string, int> rowIndices = new(StringComparer.Ordinal);
    private Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? acquireThumb;
    private Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? loadThumb;
    private Func<string, bool>? hasWatermark;
    private ScrollViewer? stripScroll;
    private int currentIndex = -1;
    private string? currentId;
    private bool syncingSelection;
    private bool draggingSplitter;
    private bool dragFrameQueued;
    private double pendingDragHeight;
    private double dragStartY;
    private double dragStartHeight;
    private bool infoVisible;
    private bool? checkerboardOverride;

    public PhotoPreviewStage Stage => stage;
    public PhotoPreviewActionBar ActionBar => actionBar;
    public ListBox Filmstrip => filmstrip;
    public double StripHeight => metrics.StripHeight;
    public string? CurrentPhotoId => currentId;

    public Func<DesktopAssetRow, PhotoPreviewHostCapabilities>? GetCapabilities { get; set; }
    public Func<string, IReadOnlyList<Control>>? CreateMediaCommands { get; set; }
    public Func<bool>? ReduceMotion
    {
        get => stage.ReduceMotion;
        set => stage.ReduceMotion = value;
    }

    public event Action<string>? PhotoSelected;
    public event Action<string>? PhotoActivated;
    public event Action<double>? StripHeightCommitted;
    public event Action? ExitGalleryRequested;

    public event Action<string>? CopyImageRequested;
    public event Action<string>? FavoriteRequested;
    public event Action<string>? TagRequested;
    public event Action<string>? EditWatermarkRequested;
    public event Action<string>? ColorGradeRequested;
    public event Action? InfoRequested;
    public event Action<string>? DeleteRequested;
    public event Action<string>? RevealRequested;
    public event Action<string>? OpenDefaultRequested;
    public event Action<string>? CopyPathRequested;

    public DesktopPhotoGalleryView()
    {
        stage.SetStageMargins(
            new Thickness(16, 14, 16, 68),
            new Thickness(8, 0, 0, 42),
            new Thickness(0, 0, 8, 42));
        stage.PreviousRequested += () => Step(-1);
        stage.NextRequested += () => Step(1);
        stage.StateChanged += SyncActionBar;

        var stageGrid = new Grid();
        stageGrid.Children.Add(stage);
        stageGrid.Children.Add(actionBar);

        stageBorder = new Border
        {
            Classes = { "gallery-stage" },
            Child = stageGrid
        };
        stageBorder.SizeChanged += (_, _) => actionBar.UpdateAvailableWidth(stageBorder.Bounds.Width);

        splitter = new Border
        {
            Classes = { "gallery-splitter" },
            Child = new Border { Classes = { "gallery-splitter-pill" } }
        };
        ToolTip.SetTip(splitter, "拖拽调整胶片条高度，双击恢复默认");
        Grid.SetRow(splitter, 1);

        filmstrip = new ListBox
        {
            Classes = { "gallery-strip" },
            Height = metrics.StripHeight,
            SelectionMode = SelectionMode.Single,
            Focusable = true,
            IsTextSearchEnabled = false,
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel { Orientation = Orientation.Horizontal })
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(filmstrip, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(filmstrip, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(filmstrip, "画廊胶片条");
        AutomationProperties.SetAutomationId(filmstrip, "desktop-gallery-filmstrip");

        filmstrip.ItemTemplate = new FuncDataTemplate<DesktopAssetRow>((row, _) =>
        {
            if (row is null) return null;
            return CreateFilmstripCell(row);
        });

        edgeFadeLeft = new Border { Classes = { "gallery-edge-fade-left" }, IsVisible = false };
        edgeFadeRight = new Border { Classes = { "gallery-edge-fade-right" }, IsVisible = false };

        var stripGrid = new Grid();
        stripGrid.Children.Add(filmstrip);
        stripGrid.Children.Add(edgeFadeLeft);
        stripGrid.Children.Add(edgeFadeRight);

        var stripHost = new Border
        {
            Classes = { "gallery-strip-host" },
            Child = stripGrid
        };
        Grid.SetRow(stripHost, 2);

        var layout = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto") };
        layout.Children.Add(stageBorder);
        layout.Children.Add(splitter);
        layout.Children.Add(stripHost);
        Content = layout;

        AutomationProperties.SetAutomationId(this, "desktop-photo-gallery-view");
        ConfigureActionBar();
        ConfigureSplitter();
        ConfigureFilmstrip();
    }

    public void SetStripHeight(double height, bool notify = false)
    {
        metrics.StripHeight = height;
        if (Math.Abs(filmstrip.Height - metrics.StripHeight) >= 0.5)
            filmstrip.Height = metrics.StripHeight;
        if (!draggingSplitter)
            UpdateEdgeFades();
        if (notify) StripHeightCommitted?.Invoke(metrics.StripHeight);
    }

    public void SetInfoVisible(bool visible)
    {
        infoVisible = visible;
        stageBorder.Margin = new Thickness(10, 8, visible ? 4 : 10, 0);
        SyncActionBar();
    }

    public void ConfigureImagePipeline(
        Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? tryAcquireInstant,
        Func<DesktopAssetRow, int, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? loadStage,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? loadFullRes,
        Func<DesktopAssetRow, CancellationToken, Task>? prefetch)
    {
        stage.TryAcquireInstant = tryAcquireInstant;
        stage.LoadStageAsync = loadStage;
        stage.LoadFullResolutionAsync = loadFullRes;
        stage.PrefetchAsync = prefetch;
    }

    public void Present(
        IReadOnlyList<DesktopAssetRow> visibleRows,
        string? selectedId,
        Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? acquireThumbnail,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? loadThumbnail,
        Func<string, bool>? watermarkPredicate)
    {
        acquireThumb = acquireThumbnail;
        loadThumb = loadThumbnail;
        hasWatermark = watermarkPredicate;

        var sameOrder = SameRowOrder(rows, visibleRows);
        rows = visibleRows;
        if (!sameOrder)
        {
            rowIndices.Clear();
            for (var i = 0; i < rows.Count; i++)
                rowIndices[rows[i].Id] = i;
        }

        if (rows.Count == 0)
        {
            ReleaseStageContent();
            return;
        }

        if (!sameOrder || filmstrip.ItemsSource is null)
        {
            syncingSelection = true;
            try
            {
                if (!ReferenceEquals(filmstrip.ItemsSource, rows))
                    filmstrip.ItemsSource = rows;
            }
            finally { syncingSelection = false; }
        }

        var targetIndex = -1;
        if (selectedId is not null && rowIndices.TryGetValue(selectedId, out var matched))
            targetIndex = matched;
        else if (currentId is not null && rowIndices.TryGetValue(currentId, out var previous))
            targetIndex = previous;
        else
            targetIndex = Math.Clamp(currentIndex, 0, rows.Count - 1);

        SelectIndex(targetIndex, emitSelection: false, animateDirection: 0);
    }

    public void RefreshActionBar() => SyncActionBar();

    public void ClosePopups() => actionBar.ClosePopups();

    public void ReleaseStageContent()
    {
        actionBar.ClosePopups();
        actionBar.IsVisible = false;
        currentIndex = -1;
        currentId = null;
        stage.Clear();
        syncingSelection = true;
        try { filmstrip.ItemsSource = null; }
        finally { syncingSelection = false; }
        edgeFadeLeft.IsVisible = false;
        edgeFadeRight.IsVisible = false;
    }

    public void AnimateEntrance()
    {
        FKViewMotion.AnimateEnter(stageBorder, fromScale: 0.97, fromOpacity: 0, durationMs: 200, reduceMotion: ReduceMotion);
        FKViewMotion.AnimateEnter(filmstrip, fromY: 20, fromOpacity: 0, durationMs: 210, reduceMotion: ReduceMotion);
    }

    public void FocusFilmstrip()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (IsEffectivelyVisible) filmstrip.Focus();
        }, DispatcherPriority.Loaded);
    }

    public void Step(int delta)
    {
        if (rows.Count == 0) return;
        var next = Math.Clamp(currentIndex + delta, 0, rows.Count - 1);
        if (next != currentIndex)
            SelectIndex(next, emitSelection: true, animateDirection: Math.Sign(delta));
    }

    public bool TryHandleKeyDown(KeyEventArgs e)
    {
        if (e.Handled || !IsVisible) return false;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            if (actionBar.IsAnyPopupOpen)
            {
                actionBar.ClosePopups();
                return e.Handled = true;
            }
            if (stage.IsZoomed)
            {
                stage.ResetZoom();
                return e.Handled = true;
            }
            ExitGalleryRequested?.Invoke();
            return e.Handled = true;
        }

        if (rows.Count == 0) return false;

        if (e.KeyModifiers == KeyModifiers.Shift && e.Key == Key.R && stage.HasImage)
        {
            stage.Rotate(-90);
            return e.Handled = true;
        }

        if (e.KeyModifiers != KeyModifiers.None) return false;

        switch (e.Key)
        {
            case Key.Left:
                Step(-1);
                return e.Handled = true;
            case Key.Right:
                Step(1);
                return e.Handled = true;
            case Key.Home:
                SelectIndex(0, emitSelection: true, animateDirection: -1);
                return e.Handled = true;
            case Key.End:
                SelectIndex(rows.Count - 1, emitSelection: true, animateDirection: 1);
                return e.Handled = true;
            case Key.Z when stage.HasImage:
                stage.ToggleZoom();
                return e.Handled = true;
            case Key.R when stage.HasImage:
                stage.Rotate(90);
                return e.Handled = true;
            case Key.C when stage.HasImage:
                var next = !stage.ShowCheckerboard;
                checkerboardOverride = next;
                stage.SetCheckerboardOverride(next);
                SyncActionBar();
                return e.Handled = true;
            case Key.I:
                InfoRequested?.Invoke();
                return e.Handled = true;
            case Key.T when currentId is { } tagId:
                TagRequested?.Invoke(tagId);
                return e.Handled = true;
            default:
                return false;
        }
    }

    private void SelectIndex(int index, bool emitSelection, int animateDirection)
    {
        if (rows.Count == 0) return;
        index = Math.Clamp(index, 0, rows.Count - 1);
        var row = rows[index];
        var sameRow = currentId == row.Id
            && stage.CurrentRow is { } activeRow
            && string.Equals(activeRow.Id, row.Id, StringComparison.Ordinal)
            && string.Equals(activeRow.ThumbnailKey, row.ThumbnailKey, StringComparison.Ordinal)
            && activeRow.Offline == row.Offline;
        currentIndex = index;
        currentId = row.Id;

        syncingSelection = true;
        try
        {
            if (filmstrip.SelectedIndex != index)
                filmstrip.SelectedIndex = index;
            if (!sameRow)
                filmstrip.ScrollIntoView(index);
        }
        finally { syncingSelection = false; }

        if (!sameRow)
            CenterFilmstripItem(index);
        stage.SetNavigationState(rows.Count > 1 && index > 0, rows.Count > 1 && index < rows.Count - 1);

        if (emitSelection)
            PhotoSelected?.Invoke(row.Id);

        if (sameRow)
        {
            stage.UpdateRowMetadata(row);
            SyncActionBar();
            return;
        }

        var prefetchIndex = animateDirection < 0 ? index - 1 : index + 1;
        var prefetchRow = prefetchIndex >= 0 && prefetchIndex < rows.Count ? rows[prefetchIndex] : null;
        actionBar.ClosePopups();
        SyncActionBar();
        _ = stage.ShowAsync(row, debounceMs: emitSelection ? 80 : 0, stepDirection: animateDirection, prefetchRow: prefetchRow);
    }

    private void SyncActionBar()
    {
        if (currentIndex < 0 || currentIndex >= rows.Count)
        {
            actionBar.IsVisible = false;
            return;
        }

        var row = rows[currentIndex];
        var caps = GetCapabilities?.Invoke(row) ?? new PhotoPreviewHostCapabilities();
        var hasImage = stage.HasImage;
        var notes = row.Facts?.Notes;

        actionBar.ApplyState(new PhotoPreviewActionBarState
        {
            CounterText = $"{currentIndex + 1} / {rows.Count}",
            FileName = row.DisplayName,
            MetaText = PhotoPreviewMetadataFormatter.BuildBarMeta(row, stage.DisplayedPixelSize, stage.RotationDegrees, stage.ZoomFactor),
            CompactIdentity = infoVisible,
            Tags = notes?.Tags,
            ShowZoom = hasImage,
            IsZoomed = hasImage && stage.IsZoomed,
            IsZoomEnabled = hasImage,
            ShowRotate = hasImage,
            ShowCheckerboard = hasImage,
            IsCheckerboardChecked = hasImage && stage.ShowCheckerboard,
            ShowCopyImage = hasImage && caps.CanCopyImage,
            ShowFavorite = caps.CanFavorite,
            IsFavorite = notes?.Favorite == true,
            ShowTag = caps.CanTag,
            ShowEditWatermark = caps.CanEditWatermark,
            ShowColorGrade = caps.CanColorGrade,
            ShowExpandAction = true,
            ExpandActionIcon = "corners-out",
            ExpandActionTip = "打开内置看图页面",
            ShowInfoToggle = true,
            IsInfoVisible = infoVisible || caps.InfoVisible,
            ShowDelete = caps.CanDelete,
            ShowReveal = caps.CanReveal,
            ShowOpenDefault = caps.CanOpenDefault,
            ShowCopyPath = caps.CanCopyPath
        });
        actionBar.UpdateAvailableWidth(stageBorder.Bounds.Width);
        actionBar.IsVisible = actionBar.HasVisibleContent;
    }

    private void ConfigureActionBar()
    {
        actionBar.ZoomClicked += () => stage.ToggleZoom();
        actionBar.RotateClicked += () => stage.Rotate(90);
        actionBar.CheckerboardToggled += enabled =>
        {
            checkerboardOverride = enabled;
            stage.SetCheckerboardOverride(enabled);
            SyncActionBar();
        };
        actionBar.CopyImageClicked += () => { if (currentId is { } id) CopyImageRequested?.Invoke(id); };
        actionBar.FavoriteClicked += () => { if (currentId is { } id) FavoriteRequested?.Invoke(id); };
        actionBar.TagClicked += () => { if (currentId is { } id) TagRequested?.Invoke(id); };
        actionBar.EditWatermarkClicked += () => { if (currentId is { } id) EditWatermarkRequested?.Invoke(id); };
        actionBar.ColorGradeClicked += () => { if (currentId is { } id) ColorGradeRequested?.Invoke(id); };
        actionBar.ExpandClicked += () => { if (currentId is { } id) PhotoActivated?.Invoke(id); };
        actionBar.InfoClicked += () => InfoRequested?.Invoke();
        actionBar.DeleteClicked += () => { if (currentId is { } id) DeleteRequested?.Invoke(id); };
        actionBar.RevealClicked += () => { if (currentId is { } id) RevealRequested?.Invoke(id); };
        actionBar.OpenDefaultClicked += () => { if (currentId is { } id) OpenDefaultRequested?.Invoke(id); };
        actionBar.CopyPathClicked += () => { if (currentId is { } id) CopyPathRequested?.Invoke(id); };
    }

    private void ConfigureSplitter()
    {
        void SetSplitterInteracting(bool active)
        {
            draggingSplitter = active;
            stage.SetInteracting(active);
            actionBar.SetInteracting(active);
            if (!active)
            {
                dragFrameQueued = false;
                UpdateEdgeFades();
                foreach (var thumb in filmstrip.GetVisualDescendants().OfType<FilmstripThumbImage>())
                    thumb.InvalidateVisual();
            }
        }

        void FlushPendingDragHeight()
        {
            dragFrameQueued = false;
            if (!draggingSplitter) return;
            SetStripHeight(pendingDragHeight, notify: false);
        }

        splitter.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(splitter).Properties.IsLeftButtonPressed) return;
            dragStartY = e.GetPosition(this).Y;
            dragStartHeight = metrics.StripHeight;
            pendingDragHeight = dragStartHeight;
            ToolTip.SetIsOpen(splitter, false);
            SetSplitterInteracting(true);
            e.Pointer.Capture(splitter);
            e.Handled = true;
        };
        splitter.PointerMoved += (_, e) =>
        {
            if (!draggingSplitter) return;
            var deltaY = e.GetPosition(this).Y - dragStartY;
            pendingDragHeight = dragStartHeight - deltaY;
            if (!dragFrameQueued)
            {
                dragFrameQueued = true;
                if (TopLevel.GetTopLevel(this) is { } top)
                    top.RequestAnimationFrame(_ => FlushPendingDragHeight());
                else
                    FlushPendingDragHeight();
            }
            e.Handled = true;
        };
        splitter.PointerReleased += (_, e) =>
        {
            if (!draggingSplitter) return;
            var finalHeight = pendingDragHeight;
            SetSplitterInteracting(false);
            if (Equals(e.Pointer.Captured, splitter)) e.Pointer.Capture(null);
            SetStripHeight(finalHeight, notify: true);
            e.Handled = true;
        };
        splitter.PointerCaptureLost += (_, _) =>
        {
            if (!draggingSplitter) return;
            var finalHeight = pendingDragHeight;
            SetSplitterInteracting(false);
            SetStripHeight(finalHeight, notify: true);
        };
        splitter.DoubleTapped += (_, e) =>
        {
            SetStripHeight(DefaultStripHeight, notify: true);
            e.Handled = true;
        };
    }

    private void ConfigureFilmstrip()
    {
        filmstrip.SelectionChanged += (_, _) =>
        {
            if (syncingSelection || filmstrip.SelectedItem is not DesktopAssetRow row) return;
            if (rowIndices.TryGetValue(row.Id, out var index) && index != currentIndex)
                SelectIndex(index, emitSelection: true, animateDirection: Math.Sign(index - currentIndex));
        };
        filmstrip.DoubleTapped += (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.Content is not DesktopAssetRow row) return;
            PhotoActivated?.Invoke(row.Id);
            e.Handled = true;
        };
        filmstrip.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (e.KeyModifiers == KeyModifiers.None && Math.Abs(e.Delta.Y) > Math.Abs(e.Delta.X))
            {
                if (stripScroll is null) AttachStripScroll();
                if (stripScroll is { } scroll)
                {
                    var maxOffset = Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width);
                    scroll.Offset = scroll.Offset.WithX(Math.Clamp(scroll.Offset.X - e.Delta.Y * 92, 0, maxOffset));
                    UpdateEdgeFades();
                    e.Handled = true;
                }
            }
        }, RoutingStrategies.Tunnel);
        filmstrip.AddHandler(KeyDownEvent, (_, e) => TryHandleKeyDown(e), RoutingStrategies.Tunnel);
        filmstrip.TemplateApplied += (_, _) =>
            Dispatcher.UIThread.Post(AttachStripScroll, DispatcherPriority.Loaded);
    }

    private Control CreateFilmstripCell(DesktopAssetRow row)
    {
        var thumb = new FilmstripThumbImage(row, () => acquireThumb, () => loadThumb, () => draggingSplitter)
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var frameGrid = new Grid();
        frameGrid.Children.Add(thumb);

        if (row.IsRawJpgPair || row.IsSubAlbum)
        {
            var badges = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(2, 2, 0, 0),
                IsHitTestVisible = false
            };
            var pillBg = new SolidColorBrush(Color.FromArgb(170, 15, 18, 24));
            var texts = row.IsSubAlbum && row.MergeGroup is { } sub
                ? new[] { $"{sub.ReasonLabel}·{sub.ShotCount}" }
                : row.TypeBadges.ToArray();
            foreach (var badgeText in texts)
            {
                badges.Children.Add(new Border
                {
                    Background = pillBg,
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(3, 0.5),
                    Child = new TextBlock
                    {
                        Text = badgeText,
                        FontSize = 8.5,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = Brushes.White
                    }
                });
            }
            frameGrid.Children.Add(badges);
        }

        if (hasWatermark?.Invoke(row.Id) == true)
        {
            frameGrid.Children.Add(new Border
            {
                Width = 7, Height = 7,
                CornerRadius = new CornerRadius(999),
                Background = StudioTheme.Accent,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 1, 0),
                IsHitTestVisible = false
            });
        }

        var frame = new Border { Classes = { "gallery-thumb-frame" }, Child = frameGrid };

        var label = new TextBlock
        {
            Text = row.DisplayName,
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            Classes = { "gallery-item-name" }
        };
        var labelPill = new Border { Classes = { "gallery-label-pill" }, Child = label };

        var cell = new StackPanel
        {
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { frame, labelPill }
        };

        void ApplyMetrics()
        {
            thumb.Width = thumb.Height = metrics.ImageSize;
            frame.Width = metrics.FrameWidth;
            frame.Height = metrics.FrameHeight;
            cell.Width = metrics.CellWidth;
        }

        ApplyMetrics();
        cell.AttachedToVisualTree += (_, _) =>
        {
            metrics.Changed -= ApplyMetrics;
            metrics.Changed += ApplyMetrics;
            ApplyMetrics();
        };
        cell.DetachedFromVisualTree += (_, _) => metrics.Changed -= ApplyMetrics;

        AutomationProperties.SetName(cell, row.DisplayName);
        ToolTip.SetTip(cell, row.DisplayName);

        var menu = new ContextMenu();
        menu.Opening += (_, e) =>
        {
            var items = CreateMediaCommands?.Invoke(row.Id);
            if (items is not { Count: > 0 }) { e.Cancel = true; return; }
            menu.ItemsSource = items;
        };
        cell.ContextMenu = menu;
        return cell;
    }

    private void AttachStripScroll()
    {
        var scroll = filmstrip.FindDescendantOfType<ScrollViewer>();
        if (ReferenceEquals(stripScroll, scroll)) return;
        if (stripScroll is not null) stripScroll.ScrollChanged -= OnStripScrollChanged;
        stripScroll = scroll;
        if (stripScroll is not null)
        {
            stripScroll.ScrollChanged += OnStripScrollChanged;
            UpdateEdgeFades();
        }
    }

    private void OnStripScrollChanged(object? sender, ScrollChangedEventArgs e) => UpdateEdgeFades();

    private void UpdateEdgeFades()
    {
        if (stripScroll is null) AttachStripScroll();
        if (stripScroll is not { } scroll)
        {
            edgeFadeLeft.IsVisible = false;
            edgeFadeRight.IsVisible = false;
            return;
        }
        var maxOffset = Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width);
        edgeFadeLeft.IsVisible = maxOffset > 2 && scroll.Offset.X > 2;
        edgeFadeRight.IsVisible = maxOffset > 2 && scroll.Offset.X < maxOffset - 2;
    }

    private void CenterFilmstripItem(int index)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsEffectivelyVisible) return;
            if (stripScroll is null) AttachStripScroll();
            if (stripScroll is not { } scroll || scroll.Viewport.Width <= 0) return;
            var maxOffset = Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width);
            if (maxOffset <= 1) { UpdateEdgeFades(); return; }
            var stride = metrics.CellWidth + 10;
            var targetX = Math.Clamp(12 + index * stride - (scroll.Viewport.Width - stride) / 2, 0, maxOffset);
            scroll.Offset = scroll.Offset.WithX(targetX);
            UpdateEdgeFades();
        }, DispatcherPriority.Loaded);
    }

    private static bool SameRowOrder(IReadOnlyList<DesktopAssetRow> previous, IReadOnlyList<DesktopAssetRow> next)
    {
        if (ReferenceEquals(previous, next)) return true;
        if (previous.Count != next.Count || previous.Count == 0) return false;
        for (var i = 0; i < previous.Count; i++)
        {
            if (!string.Equals(previous[i].Id, next[i].Id, StringComparison.Ordinal)
                || !string.Equals(previous[i].ThumbnailKey, next[i].ThumbnailKey, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private sealed class FilmstripThumbImage : Control
    {
        private readonly DesktopAssetRow row;
        private readonly Func<Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>?> getAcquire;
        private readonly Func<Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>?> getLoad;
        private readonly Func<bool> isInteracting;
        private NativePreviewBitmapCache.Lease? lease;
        private CancellationTokenSource? cts;

        public FilmstripThumbImage(
            DesktopAssetRow row,
            Func<Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>?> getAcquire,
            Func<Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>?> getLoad,
            Func<bool> isInteracting)
        {
            this.row = row;
            this.getAcquire = getAcquire;
            this.getLoad = getLoad;
            this.isInteracting = isInteracting;
            IsHitTestVisible = false;
            AttachedToVisualTree += (_, _) => Load();
            DetachedFromVisualTree += (_, _) => Release();
        }

        private void Load()
        {
            Release();
            if (row.Offline) return;
            if (getAcquire()?.Invoke(row) is { } cached)
            {
                lease = cached;
                InvalidateVisual();
                return;
            }
            if (getLoad() is not { } loader) return;
            var local = cts = new CancellationTokenSource();
            _ = LoadAsync(loader, local);
        }

        private async Task LoadAsync(
            Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> loader,
            CancellationTokenSource local)
        {
            try
            {
                var loaded = await loader(row, local.Token);
                if (local.IsCancellationRequested || !ReferenceEquals(cts, local))
                {
                    loaded?.Dispose();
                    return;
                }
                lease?.Dispose();
                lease = loaded;
                InvalidateVisual();
            }
            catch (OperationCanceledException) when (local.IsCancellationRequested) { }
            catch { }
        }

        private void Release()
        {
            cts?.Cancel();
            cts?.Dispose();
            cts = null;
            lease?.Dispose();
            lease = null;
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (lease?.Bitmap is not { } bitmap || Bounds.Width <= 1 || Bounds.Height <= 1) return;
            var srcW = bitmap.Size.Width;
            var srcH = bitmap.Size.Height;
            if (srcW <= 0 || srcH <= 0) return;
            var scale = Math.Min(Bounds.Width / srcW, Bounds.Height / srcH);
            var w = Math.Max(1, srcW * scale);
            var h = Math.Max(1, srcH * scale);
            var rect = new Rect((Bounds.Width - w) / 2, (Bounds.Height - h) / 2, w, h);
            var interpolation = isInteracting() ? BitmapInterpolationMode.LowQuality : BitmapInterpolationMode.MediumQuality;
            using (context.PushClip(new RoundedRect(rect, Math.Min(4, Math.Min(w, h) / 6))))
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = interpolation }))
            {
                context.DrawImage(bitmap, rect);
            }
        }
    }
}
