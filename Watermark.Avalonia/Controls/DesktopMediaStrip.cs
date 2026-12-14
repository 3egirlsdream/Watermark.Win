using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

public sealed record DesktopAssetRow(string Id, string DisplayName, bool IsSelected, string? ThumbnailKey = null,
    WMWorkspaceMedia? WorkspaceMedia = null, string? SourceFolder = null, bool Imported = false, PhotoFileFacts? Facts = null, bool External = false, bool Offline = false,
    PhotoMergeGroup? MergeGroup = null)
{
    public string FileType => Path.GetExtension(DisplayName).TrimStart('.').ToUpperInvariant();
    public bool IsSubAlbum => MergeGroup is { Kind: PhotoMergeKind.SubAlbum };
    public bool IsRawJpgPair => MergeGroup is { Kind: PhotoMergeKind.RawJpgPair };
    public IReadOnlyList<string> TypeBadges => MergeGroup is { Kind: PhotoMergeKind.RawJpgPair, BadgeTypes.Length: > 0 }
        ? MergeGroup.BadgeTypes
        : (FileType.Length > 0 ? [FileType] : []);
    public IReadOnlyList<string> MemberPaths => MergeGroup is { MemberPaths.Length: > 0 } ? MergeGroup.MemberPaths : [Id];

    public string? SourceLabel => (SourceFolder, Imported) switch
    {
        (not null, true) => "文件夹 + 导入",
        (not null, false) => "文件夹",
        (null, true) => "单独导入",
        _ => null
    };

    public string? SourceDetails => (SourceFolder, Imported) switch
    {
        (not null, true) => $"来源文件夹：{SourceFolder}\n导入图片：{Id}",
        (not null, false) => $"来源文件夹：{SourceFolder}\n图片：{Id}",
        (null, true) => $"导入图片：{Id}",
        _ => null
    };
}

/// <summary>FKFinder-styled persistent file browser with Grid/List/Gallery view toggle, adaptive status bar.</summary>
public sealed partial class DesktopMediaStrip : UserControl
{
    private readonly FastFileList files = new();
    private readonly DesktopPhotoGalleryView galleryView = new() { IsVisible = false };
    private readonly TextBlock count = Label("0 张", 11, StudioTheme.InkMuted);
    private readonly TextBlock emptyTitle = Label("暂无素材", 13, StudioTheme.InkSecondary, FontWeight.SemiBold);
    private readonly TextBlock emptyHint = Label("将图片拖到这里，或点击底部导入按钮。", 11, StudioTheme.InkMuted);
    private readonly StackPanel emptyState;
    private readonly GallerySkeletonView galleryLoadingState;
    private readonly DesktopPhotoListHeader listColumnHeader;
    private readonly Button gridModeButton;
    private readonly Button listModeButton;
    private readonly Button galleryModeButton;
    private PhotoBrowserViewMode viewMode = PhotoBrowserViewMode.Grid;
    private PhotoBrowserViewMode lastNonGalleryMode = PhotoBrowserViewMode.Grid;
    private bool allowGalleryView = true;
    private string? lastCurrentId;
    private Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? lastAcquireThumb;
    private Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? lastLoadThumb;
    private Func<string, bool>? lastHasWatermark;
    private readonly Button selectAll;
    private readonly Button clearSelection;
    private readonly Button removeSelected;
    private readonly Button sortBy = new() { Classes = { "secondary", "compact" }, Height = 28, MinHeight = 28, MinWidth = 0, Padding = new Thickness(8, 0) };
    private readonly TextBlock sortCaption = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl sortIcon = new() { Width = 14, Height = 14 };
    private readonly NativeSelect groupBy = new() { MinWidth = 0, Height = 28, MinHeight = 28, FitPopupToOptions = true };
    private readonly Button info;
    private bool infoVisible;
    private bool syncingOptions;
    private bool mergePhotos;
    private bool subAlbumActive;
    public event Action<PhotoListOptions>? OptionsChanged;
    public event Action<bool>? MergePhotosChanged;
    public event Action? InfoRequested;
    public Func<WMWorkspaceMedia, PhotoFileFacts>? WorkspaceFacts { get; set; }
    public PhotoListOptions Options => files.Options;
    private readonly Button importButton;
    private readonly Grid body;
    private readonly Grid viewport;
    public event Action<PhotoListColumnLayout>? ColumnLayoutChanged;

    public bool ShowGalleryColumns
    {
        get => files.ShowFileColumns;
        set
        {
            if (files.ShowFileColumns == value) return;
            listColumnHeader.ResetInteraction();
            files.SetFileColumns(value);
        }
    }

    public PhotoFilter Filter => files.Filter;
    public bool MergePhotos
    {
        get => mergePhotos;
        set => SetMergePhotos(value, notify: false);
    }
    public bool EffectiveMergePhotos => mergePhotos && !subAlbumActive && allowGalleryView && !toolInputs;
    public bool SubAlbumActive
    {
        get => subAlbumActive;
        set
        {
            if (subAlbumActive == value) return;
            subAlbumActive = value;
            files.SetMergePhotos(EffectiveMergePhotos);
            UpdateMergeButtonVisual();
            var pad = Bounds.Width < 390 ? 12 : 16;
            UpdateStatusLayout(Bounds.Width - pad);
        }
    }

    public void SetMergePhotos(bool value, bool notify = false)
    {
        if (mergePhotos == value) return;
        mergePhotos = value;
        files.SetMergePhotos(EffectiveMergePhotos);
        UpdateMergeButtonVisual();
        UpdateCounts(files.VisibleRows.Count(files.RowSelected), files.SourceRows.Count);
        if (notify) MergePhotosChanged?.Invoke(value);
    }

    public IReadOnlyList<DesktopAssetRow> VisibleRows => files.VisibleRows;
    public IEnumerable<DesktopAssetRow> SelectedVisibleRows => files.VisibleRows.Where(files.RowSelected);
    public bool InFilter(string id) => Filter == PhotoFilter.All || files.ContainsVisibleId(id);
    public readonly record struct ScrollPosition(string? PhotoId, double ViewportY, double Offset);
    public ScrollPosition CaptureScrollPosition(string? preferredPhoto) => files.CaptureScrollPosition(preferredPhoto);
    public void RestoreScrollPosition(ScrollPosition position) => files.RestoreScrollPosition(position);
    public bool HasTileKeyboardFocus() => files.HasTileKeyboardFocus();
    public void FocusItem(string id) => files.FocusItem(id);
    public Func<IEnumerable<string>>? AvailableTags { get; set; }
    public event Action? FilterChanged;
    public event Action? FilterPanelOpened;

    public ScrollViewer Scroller { get; }
    public bool ExternalReadOnly
    {
        get => !importButton.IsEnabled;
        set { importButton.IsEnabled = !value; removeSelected.IsEnabled = !value && clearSelection.IsEnabled; }
    }
    public Button ImportButton => importButton;
    public DesktopPhotoGalleryView GalleryView => galleryView;
    public void AddBrowserOverview(Control overview) => viewport.Children.Add(overview);
    public Control MediaViewport => viewport;
    public event Action<PhotoBrowserViewMode>? ViewModeChanged;
    public event Action? ImportRequested;
    public event Action<string>? Selected;
    public event Action<string>? Activated;
    public event Action<string>? Toggled;
    public event Action<string[]>? BoxSelected
    {
        add => files.BoxSelected += value;
        remove => files.BoxSelected -= value;
    }
    public event Action? SelectAllRequested;
    public event Action? ClearSelectionRequested;
    public event Action? RemoveSelectedRequested;
    public event Action<string, Control>? Hovered;
    public event Action? HoverEnded;
    public event Action? MenuClosed;

    public Func<string, IReadOnlyList<Control>>? CreateMediaCommands
    {
        get => files.CreateMediaCommands;
        set
        {
            files.CreateMediaCommands = value;
            galleryView.CreateMediaCommands = value;
        }
    }

    public DesktopMediaStrip()
    {
        FontFamily = StudioTheme.UiFont;
        files.Selected += id => Selected?.Invoke(id);
        files.Activated += id => Activated?.Invoke(id);
        files.Toggled += id => Toggled?.Invoke(id);
        files.Hovered += (id, anchor) => Hovered?.Invoke(id, anchor);
        files.HoverEnded += () => HoverEnded?.Invoke();
        files.MenuClosed += () => MenuClosed?.Invoke();

        galleryView.PhotoSelected += id =>
        {
            lastCurrentId = id;
            Selected?.Invoke(id);
        };
        galleryView.PhotoActivated += id => Activated?.Invoke(id);
        galleryView.InfoRequested += () => InfoRequested?.Invoke();
        galleryView.ExitGalleryRequested += () => SetViewMode(lastNonGalleryMode, notify: true);

        // FKFinder segmented Grid / List / Gallery view mode toggle
        gridModeButton = CreateViewModeButton("网格视图", "squares-four", () => SetViewMode(PhotoBrowserViewMode.Grid, notify: true));
        listModeButton = CreateViewModeButton("列表视图", "list", () => SetViewMode(PhotoBrowserViewMode.List, notify: true));
        galleryModeButton = CreateViewModeButton("画廊视图", "film-strip", () => SetViewMode(PhotoBrowserViewMode.Gallery, notify: true));
        AutomationProperties.SetAutomationId(gridModeButton, "desktop-media-view-grid");
        AutomationProperties.SetAutomationId(listModeButton, "desktop-media-view-list");
        AutomationProperties.SetAutomationId(galleryModeButton, "desktop-media-view-gallery");
        var viewModeTrack = new Border
        {
            Classes = { "fk-segmented-track" },
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Children = { gridModeButton, listModeButton, galleryModeButton }
            }
        };

        info = IconActionButton("展开详情面板", "info", () => InfoRequested?.Invoke());
        AutomationProperties.SetAutomationId(info, "desktop-media-details-toggle");

        importButton = IconActionButton("导入图片", "plus", () =>
        {
            morePopup.IsOpen = false;
            ImportRequested?.Invoke();
        });
        AutomationProperties.SetAutomationId(importButton, "desktop-media-import");

        listColumnHeader = new DesktopPhotoListHeader(files);
        listColumnHeader.SortRequested += sort =>
            ChooseOptions(Options with { Sort = sort, Descending = Options.Sort == sort && !Options.Descending });
        listColumnHeader.SelectionRequested += selected =>
        {
            if (selected) SelectAllRequested?.Invoke();
            else ClearSelectionRequested?.Invoke();
        };
        listColumnHeader.LayoutCommitted += layout => ColumnLayoutChanged?.Invoke(layout);

        // FKFinder empty state
        var emptyIcon = new PhosphorIcon("images", "light")
        {
            Width = 26, Height = 26,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        TextElement.SetForeground(emptyIcon, StudioTheme.InkMuted);
        var emptyMedallion = new Border
        {
            Width = 56, Height = 56,
            CornerRadius = new CornerRadius(14),
            Background = StudioTheme.SubtleSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 4),
            Child = emptyIcon
        };
        emptyTitle.FontSize = 14;
        emptyTitle.Foreground = StudioTheme.InkPrimary;
        emptyTitle.HorizontalAlignment = HorizontalAlignment.Center;
        emptyHint.FontSize = 12;
        emptyHint.LineHeight = 18;
        emptyHint.MaxWidth = 280;
        emptyHint.HorizontalAlignment = HorizontalAlignment.Center;
        emptyHint.TextAlignment = TextAlignment.Center;
        emptyHint.TextWrapping = TextWrapping.Wrap;
        emptyState = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(20),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Children = { emptyMedallion, emptyTitle, emptyHint }
        };

        galleryLoadingState = new GallerySkeletonView
        {
            Mode = GallerySkeletonMode.GalleryView,
            StripHeight = galleryView.StripHeight,
            IsVisible = false
        };
        galleryView.StripHeightCommitted += h => galleryLoadingState.StripHeight = h;

        Scroller = new ScrollViewer
        {
            Content = files,
            Padding = new Thickness(8, 8, 8, 8),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        if (OperatingSystem.IsWindows()) Scroller.Classes.Add("desktop-media-scroll");
        viewport = new Grid
        {
            Background = StudioTheme.CardSurface,
            Children = { Scroller, galleryView, galleryLoadingState, emptyState }
        };
        Grid.SetRow(viewport, 1);

        // FKFinder bottom status bar
        count.VerticalAlignment = VerticalAlignment.Center;
        count.TextTrimming = TextTrimming.CharacterEllipsis;

        selectAll = IconActionButton("全选素材", "check-square", () => SelectAllRequested?.Invoke());
        clearSelection = IconActionButton("取消勾选", "x", () => ClearSelectionRequested?.Invoke());
        removeSelected = IconActionButton("移除选中素材", "trash", () => RemoveSelectedRequested?.Invoke());
        ConfigureSortMenu();
        groupBy.ItemsSource = PhotoListOrdering.Groups.Select(o => o.Label).ToArray();
        AutomationProperties.SetName(groupBy, "分组依据");
        ToolTip.SetTip(groupBy, "分组依据");
        groupBy.SelectionChanged += (_, _) =>
        {
            if (!syncingOptions && groupBy.SelectedIndex >= 0) ChooseOptions(Options with { Group = PhotoListOrdering.Groups[groupBy.SelectedIndex].Key });
        };
        var footer = CreateStatusBar(viewModeTrack);
        Grid.SetRow(footer, 2);
        body = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Children = { viewport, footer }
        };
        rootBorder = new Border
        {
            Background = StudioTheme.CardSurface,
            ClipToBounds = true,
            Child = body
        };
        Content = rootBorder;

        AutomationProperties.SetAutomationId(this, "desktop-media-strip");
        AutomationProperties.SetAutomationId(footer, "desktop-media-status");
        AutomationProperties.SetAutomationId(count, "desktop-media-count");
        AutomationProperties.SetAutomationId(Scroller, "desktop-media-scroll");
        AutomationProperties.SetAutomationId(emptyState, "desktop-media-empty");
        AutomationProperties.SetName(files, "素材列表");

        SetOptions(Options);
        UpdateViewModeVisuals();
        Present([], null, _ => null);
    }

    private readonly Border rootBorder;
    private bool overviewActive;

    public bool OverviewActive
    {
        get => overviewActive;
        set
        {
            if (overviewActive == value) return;
            overviewActive = value;
            if (overviewActive) CloseMenus();
            statusBar.IsVisible = !overviewActive;
            listColumnHeader.IsVisible = !overviewActive;
            var surface = overviewActive ? StudioTheme.WindowBackground : StudioTheme.CardSurface;
            viewport.Background = surface;
            rootBorder.Background = surface;
            ApplyActiveViewSurface(animateGallery: false);
            emptyState.IsVisible = !overviewActive && !loadingGallery && files.VisibleRows.Count == 0;
        }
    }

    public PhotoBrowserViewMode ViewMode
    {
        get => viewMode;
        set => SetViewMode(value, notify: false);
    }

    public bool AllowGalleryView
    {
        get => allowGalleryView;
        set
        {
            if (allowGalleryView == value) return;
            allowGalleryView = value;
            galleryModeButton.IsVisible = value && !toolInputs;
            files.SetMergePhotos(EffectiveMergePhotos);
            ApplyActiveViewSurface(animateGallery: false);
        }
    }

    public bool IsGalleryView => allowGalleryView && viewMode == PhotoBrowserViewMode.Gallery;

    public bool IsListView
    {
        get => EffectiveViewMode == PhotoBrowserViewMode.List;
        set => SetViewMode(value ? PhotoBrowserViewMode.List : PhotoBrowserViewMode.Grid, notify: false);
    }

    private PhotoBrowserViewMode EffectiveViewMode =>
        !allowGalleryView && viewMode == PhotoBrowserViewMode.Gallery ? lastNonGalleryMode : viewMode;

    public void SetViewMode(PhotoBrowserViewMode mode, bool notify)
    {
        if (!allowGalleryView && mode == PhotoBrowserViewMode.Gallery) mode = lastNonGalleryMode;
        var previousEffective = EffectiveViewMode;
        var changed = viewMode != mode;
        viewMode = mode;
        if (mode != PhotoBrowserViewMode.Gallery) lastNonGalleryMode = mode;
        ApplyActiveViewSurface(animateGallery: notify && previousEffective != PhotoBrowserViewMode.Gallery && EffectiveViewMode == PhotoBrowserViewMode.Gallery);
        if (changed && notify) ViewModeChanged?.Invoke(mode);
    }

    private void ApplyActiveViewSurface(bool animateGallery)
    {
        var effective = EffectiveViewMode;
        var isList = effective == PhotoBrowserViewMode.List;
        var isGallery = effective == PhotoBrowserViewMode.Gallery;

        if (isList != files.IsListView)
        {
            CommitAppearance();
            listColumnHeader.ResetInteraction();
            if (isList) body.Children.Insert(0, listColumnHeader);
            else body.Children.Remove(listColumnHeader);
        }
        else if (!isList && body.Children.Contains(listColumnHeader))
        {
            body.Children.Remove(listColumnHeader);
        }

        if (isList || isGallery) photoViewPopup.IsOpen = false;
        listColumnHeader.IsVisible = !overviewActive;
        files.IsListView = isList;

        var wasGallery = galleryView.IsVisible;
        Scroller.IsVisible = !overviewActive && !isGallery;
        galleryView.IsVisible = !overviewActive && isGallery && files.VisibleRows.Count > 0;
        galleryLoadingState.IsVisible = !overviewActive && isGallery && loadingGallery && files.VisibleRows.Count == 0;
        if (isGallery)
        {
            SyncGalleryView();
            if (animateGallery || (!wasGallery && galleryView.IsVisible))
            {
                galleryView.AnimateEntrance();
                galleryView.FocusFilmstrip();
            }
        }
        else if (wasGallery)
        {
            var anchor = galleryView.CurrentPhotoId;
            galleryView.ReleaseStageContent();
            if (anchor is not null && files.ContainsVisibleId(anchor))
                files.RestoreScrollPosition(new ScrollPosition(anchor, 0, 0));
        }

        var pad = Bounds.Width < 390 ? 12 : 16;
        UpdateStatusLayout(Bounds.Width - pad);
        UpdateThumbnailResolution();
        UpdateViewModeVisuals();
    }

    private void UpdateViewModeVisuals()
    {
        var effective = EffectiveViewMode;
        gridModeButton.Classes.Set("active", effective == PhotoBrowserViewMode.Grid);
        listModeButton.Classes.Set("active", effective == PhotoBrowserViewMode.List);
        galleryModeButton.Classes.Set("active", effective == PhotoBrowserViewMode.Gallery);
        galleryModeButton.IsVisible = allowGalleryView && !toolInputs && !(statusLayout?.Collapsed ?? false);
    }

    private void SyncGalleryView()
    {
        if (overviewActive || !IsGalleryView)
        {
            galleryView.IsVisible = false;
            galleryLoadingState.IsVisible = false;
            return;
        }
        var visible = files.VisibleRows;
        galleryView.IsVisible = visible.Count > 0;
        galleryLoadingState.StripHeight = galleryView.StripHeight;
        galleryLoadingState.IsVisible = loadingGallery && visible.Count == 0;
        if (galleryView.IsVisible)
            galleryView.Present(visible, lastCurrentId, lastAcquireThumb, lastLoadThumb, lastHasWatermark);
        else
            galleryView.ReleaseStageContent();
    }

    public void Present(IReadOnlyList<WMWorkspaceMedia> media, string? currentId, Func<WMWorkspaceMedia, IImage?> thumbnail,
        Func<string, bool>? hasWatermark = null,
        Func<WMWorkspaceMedia, NativePreviewBitmapCache.Lease?>? acquireThumbnail = null)
    {
        var rows = WorkspaceRows(media);
        lastCurrentId = currentId;
        lastAcquireThumb = acquireThumbnail is null ? null : row => acquireThumbnail(row.WorkspaceMedia!);
        lastLoadThumb = null;
        lastHasWatermark = hasWatermark;
        files.Present(rows, currentId, row => thumbnail(row.WorkspaceMedia!), hasWatermark, lastAcquireThumb);
        UpdateCounts(media.Count(m => m.IsSelected), media.Count);
        RefreshOpenFilterPanel();
    }

    public void PresentWorkspace(IReadOnlyList<WMWorkspaceMedia> media, string? currentId,
        IReadOnlyDictionary<string, string?> previewUrls, Func<string, bool> hasWatermark,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load,
        Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?> cached)
    {
        lastCurrentId = currentId;
        lastAcquireThumb = cached;
        lastLoadThumb = load;
        lastHasWatermark = hasWatermark;
        files.Present(WorkspaceRows(media, previewUrls), currentId, _ => null, hasWatermark, cached, load);
        UpdateCounts(media.Count(m => m.IsSelected), media.Count);
        RefreshOpenFilterPanel();
    }

    private DesktopAssetRow[] WorkspaceRows(IReadOnlyList<WMWorkspaceMedia> media,
        IReadOnlyDictionary<string, string?>? previewUrls = null)
    {
        var rows = media.Select(m => new DesktopAssetRow(m.Id, m.DisplayName, m.IsSelected,
            previewUrls?.GetValueOrDefault(m.Id), WorkspaceMedia: m,
            Facts: WorkspaceFacts?.Invoke(m) ?? new PhotoFileFacts(Photo: m.Artifact.Metadata))).ToArray();
        return rows;
    }

    public void PresentGallery(IReadOnlyList<DesktopAssetRow> rows, string? currentId,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load, Func<string, bool> hasWatermark, IReadOnlySet<string> selection) =>
        PresentGallery(rows, currentId, load, hasWatermark, selection, cached: null);

    public void PresentGallery(IReadOnlyList<DesktopAssetRow> rows, string? currentId,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load, Func<string, bool> hasWatermark,
        IReadOnlySet<string> selection, Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? cached)
        => PresentGallery(rows, currentId, load, hasWatermark, selection, cached, loadCached: null);

    public void PresentGallery(IReadOnlyList<DesktopAssetRow> rows, string? currentId,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load, Func<string, bool> hasWatermark,
        IReadOnlySet<string> selection, Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? cached,
        Func<DesktopAssetRow, int, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? loadCached,
        PhotoListSnapshot? snapshot = null)
    {
        lastCurrentId = currentId;
        lastAcquireThumb = cached;
        lastLoadThumb = load;
        lastHasWatermark = hasWatermark;
        bool IsRowSelected(string id)
        {
            if (files.TryGetVisibleRow(id, out var row) && row.MergeGroup is { MemberPaths.Length: > 0 } group)
                return group.MemberPaths.All(selection.Contains);
            return selection.Contains(id);
        }
        files.Present(rows, currentId, _ => null, hasWatermark, cached, load, IsRowSelected, loadCached, snapshot);
        UpdateCounts(files.VisibleRows.Count(files.RowSelected), rows.Count);
        RefreshOpenFilterPanel();
    }

    private string sourceEmptyTitle = "暂无素材";
    private string sourceEmptyHint = "将图片拖到这里，或点击底部导入按钮。";
    private bool loadingGallery;

    public void SetGalleryLoading(bool loading)
    {
        loadingGallery = loading;
        files.SetGalleryLoading(loading);
        emptyState.IsVisible = !overviewActive && !loadingGallery && files.VisibleRows.Count == 0;
        SyncGalleryView();
    }

    public void SetEmptyMessage(string title, string hint)
    {
        sourceEmptyTitle = title;
        sourceEmptyHint = hint;
    }

    private void UpdateCounts(int selection, int total)
    {
        var filtered = Filter != PhotoFilter.All;
        var visible = files.VisibleRows.Count;
        var merged = EffectiveMergePhotos;
        if (filtered) selection = files.VisibleRows.Count(files.RowSelected);
        string summary;
        if (merged)
        {
            var matchedRaw = filtered ? files.FilteredSourceCount : total;
            summary = filtered
                ? $"{visible} 项（{matchedRaw} / {total} 张）"
                : visible == total
                    ? (selection == 0 ? $"共 {total} 张" : $"{total} 张")
                    : $"共 {visible} 项（{total} 张）";
        }
        else
        {
            summary = filtered ? $"{visible} / {total} 张" : selection == 0 ? $"共 {total} 张" : $"{total} 张";
        }
        count.Text = selection == 0 ? summary : $"{summary} · 已选 {selection}";
        ToolTip.SetTip(count, count.Text);
        selectAll.IsEnabled = selection < visible;
        listColumnHeader.UpdateSelection(selection, visible);
        clearSelection.IsEnabled = selection > 0;
        removeSelected.IsEnabled = !ExternalReadOnly && selection > 0;
        var noMatches = filtered && total > 0 && visible == 0;
        emptyTitle.Text = noMatches ? "没有符合条件的图片" : sourceEmptyTitle;
        emptyHint.Text = noMatches ? "打开底部筛选面板，调整或清除条件。" : sourceEmptyHint;
        emptyState.IsVisible = !overviewActive && !loadingGallery && visible == 0;
        SyncGalleryView();
    }

    public void CloseMenus()
    {
        listColumnHeader.ResetInteraction();
        filterPopup.IsOpen = false;
        morePopup.IsOpen = false;
        sortBy.ContextMenu?.Close();
        groupBy.IsDropDownOpen = false;
        photoViewPopup.IsOpen = false;
        galleryView.ClosePopups();
        CommitAppearance();
        files.CloseMenus();
    }
    public void ClearThumbnails()
    {
        files.ClearThumbnails();
        galleryView.ReleaseStageContent();
    }

    private void ConfigureSortMenu()
    {
        var menu = new ContextMenu { Placement = PlacementMode.BottomEdgeAlignedLeft };
        ConfigureMenu(sortBy, menu, SortCommands);
        sortBy.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
            Children = { sortIcon, sortCaption, new PhosphorIcon("caret-down") { Width = 10, Height = 10 } } };
        AutomationProperties.SetName(sortBy, "排序依据");
        ToolTip.SetTip(sortBy, "排序依据和方向");
    }

    private static void ConfigureMenu(Button button, ContextMenu menu, Func<Control[]> commands)
    {
        menu.ItemsSource = commands();
        button.ContextMenu = menu;
        menu.Opening += (_, _) => menu.ItemsSource = commands();
        button.Click += (_, _) =>
        {
            if (menu.IsOpen) { menu.Close(); return; }
            menu.ItemsSource = commands();
            menu.Open(button);
        };
    }

    private Control[] SortCommands()
    {
        var commands = new List<Control>();
        foreach (var (key, label) in PhotoListOrdering.Sorts)
            commands.Add(Choice("sort", label, key == Options.Sort, () => ChooseOptions(Options with
            {
                Sort = key, Seed = key == PhotoSort.Random ? Random.Shared.Next() : Options.Seed
            })));
        commands.Add(new Separator());
        commands.Add(Choice("direction", "升序", !Options.Descending, () => ChooseOptions(Options with { Descending = false })));
        commands.Add(Choice("direction", "降序", Options.Descending, () => ChooseOptions(Options with { Descending = true })));
        commands.Add(new Separator());
        var ignoreFormat = new MenuItem
        {
            Header = "忽略文件格式",
            ToggleType = MenuItemToggleType.CheckBox,
            IsChecked = Options.IgnoreFileFormat
        };
        AutomationProperties.SetAutomationId(ignoreFormat, "desktop-media-ignore-format");
        ToolTip.SetTip(ignoreFormat, "排序与分组时忽略扩展名，将同名不同格式（如 RAW 与 JPG）的照片排列在一起");
        ignoreFormat.Click += (_, _) => ChooseOptions(Options with { IgnoreFileFormat = !Options.IgnoreFileFormat });
        commands.Add(ignoreFormat);
        return commands.ToArray();
    }

    private static MenuItem Choice(string group, string label, bool selected, Action action)
    {
        var item = new MenuItem { Header = label, ToggleType = MenuItemToggleType.Radio, GroupName = group, IsChecked = selected };
        item.Click += (_, _) => action();
        return item;
    }

    private void ChooseOptions(PhotoListOptions value)
    {
        SetOptions(value);
        OptionsChanged?.Invoke(value);
    }

    public void SetOptions(PhotoListOptions value)
    {
        files.SetOptions(value);
        syncingOptions = true;
        try
        {
            sortCaption.Text = PhotoListOrdering.Sorts.First(o => o.Key == value.Sort).Label;
            sortIcon.Content = new PhosphorIcon(value.Descending ? "arrow-down" : "arrow-up") { Width = 14, Height = 14 };
            var directionText = value.Descending ? "降序" : "升序";
            var help = value.IgnoreFileFormat ? $"{sortCaption.Text} · {directionText} · 忽略文件格式" : $"{sortCaption.Text} · {directionText}";
            AutomationProperties.SetHelpText(sortBy, help);
            ToolTip.SetTip(sortBy, value.IgnoreFileFormat ? "排序依据和方向（已开启：忽略文件格式）" : "排序依据和方向");
            if (moreIgnoreFormatCheck is not null) moreIgnoreFormatCheck.IsChecked = value.IgnoreFileFormat;
            groupBy.SelectedIndex = Array.FindIndex(PhotoListOrdering.Groups, o => o.Key == value.Group);
            listColumnHeader.UpdateSort();
        }
        finally { syncingOptions = false; }
        SyncGalleryView();
    }

    public void SetColumnPreferences(PhotoListColumnPreferences preferences, PhotoListOptions defaultOrdering)
    {
        listColumnHeader.ResetInteraction();
        files.SetColumnLayout(preferences.Layout ?? new());
        SetOptions(preferences.Ordering ?? defaultOrdering);
    }

    public void SetInfoVisible(bool visible)
    {
        infoVisible = visible;
        UpdateInfoButtonVisual();
        galleryView.SetInfoVisible(visible);
    }

    private static Button CreateViewModeButton(string name, string iconName, Action action)
    {
        var icon = new PhosphorIcon(iconName) { Width = 14, Height = 14 };
        var button = new Button
        {
            Content = icon,
            Classes = { "segment-btn" }
        };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    private static Button IconActionButton(string name, string iconName, Action? action = null)
    {
        var symbol = new PhosphorIcon(iconName) { Width = 15, Height = 15 };
        var button = new Button
        {
            Content = symbol,
            Classes = { "icon-action" }
        };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        if (action is not null) button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock Label(string value, double size, IBrush color, FontWeight weight = FontWeight.Normal) =>
        new() { Text = value, FontFamily = StudioTheme.UiFont, FontSize = size, FontWeight = weight, Foreground = color };
}
