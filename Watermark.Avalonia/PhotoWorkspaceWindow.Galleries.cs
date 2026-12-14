using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly PhotoGalleryCatalog galleryCatalog;
    private readonly GalleryThumbnailStore galleryThumbnailStore;
    private readonly Image openingPhoto = new() { Stretch = Stretch.Uniform, Margin = new Thickness(12) };
    private readonly Border openingPhotoStage = new() { Background = StudioTheme.WorkspaceStage, IsVisible = false };
    private readonly GalleryTabStrip galleryTabs = new();
    private readonly TextBlock galleryStatus = new() { FontSize = 12, Foreground = StudioTheme.InkMuted,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = global::Avalonia.Media.TextTrimming.CharacterEllipsis };
    private readonly TextBlock galleryMetadataStatus = new() { Text = "正在读取图片信息…", FontSize = 12, Foreground = StudioTheme.InkMuted,
        VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly NativePreviewBitmapCache galleryThumbnails = new(144L * 1024 * 1024, 300);
    private readonly HashSet<string> checkedPaths = new(PhotoGalleryCatalog.Paths);
    private PhotoGallery[] galleries = [];
    private PhotoGallery? activeGallery;
    private GalleryTab? activeTab;
    private string[] markedPaths = [];
    private GalleryFile[] galleryFiles = [];
    private GalleryFile[]? presentedFiles;
    private IReadOnlyList<DesktopAssetRow> galleryRows = [];
    private Dictionary<string, GalleryFile> indexedGalleryFiles = new(PhotoGalleryCatalog.Paths);
    private readonly Dictionary<string, (long Length, long Modified)> editedFileVersions = [];
    private string? currentPath;
    private CancellationTokenSource? galleryLoad;
    private CancellationTokenSource? galleryOverviewPreviewLoad;
    private readonly List<NativePreviewBitmapCache.Lease> galleryOverviewLeases = [];
    private string? galleryCardsSignature;
    private bool galleriesLoaded;
    private bool fullBrowserHydrated;
    private HomeBrowserSummary? homeBrowserSummary;
    private Task? browserHydrationTask;
    private readonly WrapPanel galleryCards = new() { ClipToBounds = false, ItemSpacing = 12, LineSpacing = 14 };
    private readonly TextBlock galleryOverviewCount = new()
    {
        FontSize = 13,
        FontFamily = new global::Avalonia.Media.FontFamily("SFMono-Regular,Menlo,Consolas,monospace"),
        Foreground = StudioTheme.InkMuted,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 0, 3)
    };
    private readonly ScrollViewer galleryOverview = new()
    {
        Background = StudioTheme.WindowBackground,
        IsVisible = false
    };
    private readonly Grid galleryToolbar = new() { ColumnDefinitions = new("*,Auto,Auto,Auto"), ColumnSpacing = 6,
        Margin = new Thickness(10, 3), IsEnabled = false };
    private Button galleryImport = null!;
    private Button galleryAddFolder = null!;
    private Grid galleryTabGroup = null!;
    private bool galleryMode = true;
    private bool ShowingGalleryFiles => galleryMode || activeTab is not null;
    private bool ShowingGalleryOverview => galleryMode && activeTab is null && (!galleriesLoaded || galleries.Length > 0 || volumes.Length > 0 || HomeTagLibrary().Length > 0);
    private bool updatingGalleryTabs;
    private bool openingGalleryPhotos;
    private bool detachingGallery;
    private bool galleryNameOpen;
    private bool enteredEditor;
    private readonly Dictionary<string, string> originalPathsByMediaId = new(StringComparer.Ordinal);
    private string? OriginalPath(WMWorkspaceMedia item) => originalPathsByMediaId.TryGetValue(item.Id, out var path) ? path :
        Path.IsPathFullyQualified(item.OriginalReference) ? item.OriginalReference : null;

    private nint HitTestGalleryScrollBar(nint hwnd, uint message, nint wParam, nint lParam, ref bool handled)
    {
        const uint wmNcHitTest = 0x0084;
        if (message != wmNcHitTest || WindowState != WindowState.Normal) return 0;

        // WM_NCHITTEST packs signed screen pixels, including negative monitor coordinates.
        var screenPoint = new PixelPoint(unchecked((short)lParam), unchecked((short)(lParam >> 16)));
        var point = this.PointToClient(screenPoint);
        // Only the vertical scrollbar at the right window edge can overlap the Win32 resize frame.
        if (point.X < ClientSize.Width - 16 || point.X >= ClientSize.Width) return 0;
        if (this.InputHitTest(point) is Visual hit &&
            hit.FindAncestorOfType<ScrollBar>(includeSelf: true)?.TemplatedParent is ScrollViewer viewer &&
            viewer.Classes.Contains("desktop-media-scroll"))
        {
            handled = true;
            return (nint)Win32Properties.Win32HitTestValue.Client;
        }
        return 0;
    }

    private Control CreateGalleryPane()
    {
        InitializeHomeOverviewLayout();
        galleryOverview.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && !galleryOverview.IsVisible)
                ClearGalleryOverviewPreviews();
        };
        if (OperatingSystem.IsWindows())
        {
            galleryOverview.Classes.Add("desktop-media-scroll");
            Win32Properties.AddWndProcHookCallback(this, HitTestGalleryScrollBar);
        }
        mediaPane.AddBrowserOverview(galleryOverviewHost);
        mediaPane.ReadGalleryRatio = ReadGalleryRatioAsync;
        mediaPane.AcquireMovingThumbnail = row => closing || closed || row.Offline || row.ThumbnailKey is null ? null
            : row.WorkspaceMedia is null ? galleryThumbnails.TryAcquireCachedPhoto(row.ThumbnailKey, 160)
            : thumbnails.TryAcquireCachedPhoto(row.ThumbnailKey, 160);
        galleryTabs.SelectionChanged += async (_, _) =>
        {
            if (!updatingGalleryTabs && galleryTabs.SelectedItem is GalleryTab tab)
                await RunAsync(() => OpenGalleryTabAsync(tab));
        };
        galleryTabs.CreateTabCommands = CreateGalleryTabCommands;
        galleryImport = ToolbarCommand("file-arrow-down", "导入图片", ImportAsync, primary: true);
        AutomationProperties.SetAutomationId(galleryImport, "gallery-import");
        galleryImport.MinHeight = galleryImport.Height = 24;
        galleryImport.IsEnabled = false;
        var add = GalleryIconButton("plus", "新建图库", "gallery-add-tab", CreateGalleryAsync, 24);
        galleryTabGroup = new Grid
        {
            ColumnDefinitions = new("*,Auto"),
            ColumnSpacing = 4,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { galleryTabs, At(add, 1) }
        };
        galleryToolbar.Children.Add(galleryTabGroup);
        galleryToolbar.Children.Add(CreateSubAlbumHeader());
        galleryToolbar.Children.Add(At(new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Spacing = 4, Children = { galleryStatus, galleryMetadataStatus } }, 1));
        saveExternal = ToolbarCommand("floppy-disk", "保存到电脑…", SaveExternalAsync, primary: true);
        saveExternal.MinHeight = saveExternal.Height = 24;
        saveExternal.IsVisible = false;
        galleryAddFolder = GalleryIconButton("folder-open", "添加来源文件夹", "gallery-add-folder",
            AddActiveGalleryFoldersAsync, 24);
        galleryAddFolder.IsEnabled = false;
        galleryToolbar.Children.Add(At(galleryAddFolder, 2));
        galleryToolbar.Children.Add(At(galleryImport, 3));
        galleryToolbar.Children.Add(At(saveExternal, 3));
        galleryToolbar.Children.Add(At(CreateSubAlbumKeepButton(), 3));
        var galleryToolbarBar = new Border
        {
            Background = StudioTheme.TitleBarSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new StackPanel { Children = { galleryToolbar, offlineBar } }
        };
        galleryToolbarBar[!IsVisibleProperty] = galleryToolbar[!IsVisibleProperty];
        var backgroundMenu = new ContextMenu();
        backgroundMenu.Opening += (_, e) =>
        {
            if (!CanUseAssetCommands(host.Controller.State) || openingGalleryPhotos) { e.Cancel = true; return; }
            backgroundMenu.Items.Clear();
            var comparison = CreatePhotoComparisonCommand();
            if (comparison.IsEnabled) backgroundMenu.Items.Add(comparison);
            if (!galleryMode) { e.Cancel = !comparison.IsEnabled; return; }
            if (IsExternal) { e.Cancel = !comparison.IsEnabled; return; }
            backgroundMenu.Items.Add(MoreCommand("导入图片…", "file-arrow-down", ImportAsync));
            backgroundMenu.Items.Add(MoreCommand("粘贴图片到图库", "copy", PasteGalleryFilesAsync));
            if (activeGallery is { } gallery)
            {
                backgroundMenu.Items.Add(MoreCommand("添加文件夹…", "folder-open", () => AddGalleryFoldersAsync(gallery)));
                backgroundMenu.Items.Add(MoreCommand("刷新", "arrows-clockwise", ReloadGalleryAsync));
            }
        };
        mediaPane.MediaViewport.ContextMenu = backgroundMenu;
        var pane = new Grid { RowDefinitions = new("Auto,*"), ColumnDefinitions = new("*,Auto") };
        Grid.SetColumn(galleryDetailsHost, 1);
        Grid.SetRow(galleryDetailsHost, 1);
        Grid.SetColumnSpan(galleryToolbarBar, 2);
        pane.Children.Add(galleryDetailsHost);
        pane.Children.Add(galleryToolbarBar);
        Grid.SetRow(mediaPane, 1);
        pane.Children.Add(mediaPane);
        openingPhotoStage.Child = openingPhoto;
        Grid.SetRow(openingPhotoStage, 1);
        pane.Children.Add(openingPhotoStage);
        return pane;
    }

    private Button GalleryIconButton(string icon, string label, string id, Func<Task> action, int size)
    {
        var button = new Button
        {
            Content = new PhosphorIcon(icon) { Width = 16, Height = 16 },
            Classes = { "icon-action" },
            Width = size, MinWidth = size, Height = size, MinHeight = size,
            Padding = default
        };
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetAutomationId(button, id);
        ToolTip.SetTip(button, label);
        button.Click += async (_, _) => await RunAsync(action);
        return button;
    }

    private async Task RefreshGalleryBrowserAsync()
    {
        if (activeTab is not null)
        {
            await ReloadGalleryAsync();
            return;
        }

        var previous = galleries;
        var options = await galleryCatalog.ReadAsync();
        if (galleryMode && !closed && !closing && activeTab is null && ReferenceEquals(previous, galleries))
            SetGalleryOptions(options, null);
    }

    private void SetGalleryOptions(PhotoGallery[] options, GalleryTab? selected)
    {
        var previous = activeTab;
        if (previous?.Id != selected?.Id || previous?.Kind != selected?.Kind) details.CommitNotes();
        galleries = options;
        activeGallery = null;
        activeTab = selected;
        if (selected is { Kind: GalleryTabKind.Gallery })
        {
            activeGallery = galleries.FirstOrDefault(g => g.Id == selected.Id);
            activeTab = activeGallery is null ? null : GalleryTab.FromGallery(activeGallery);
        }
        else if (selected is { Kind: GalleryTabKind.Tag }
            && !browser.TagLibrary.Contains(selected.Id, StringComparer.OrdinalIgnoreCase))
        {
            activeTab = null;
        }
        if (previous?.Kind != activeTab?.Kind || previous?.Id != activeTab?.Id)
        {
            ClearSubAlbumState();
            ClosePhotoOverlays();
            galleryLoad?.Cancel();
            enrichment?.Cancel();
            inspectedFile = null;
            galleryFiles = [];
            currentPath = null;
            RestoreChecks();
            galleryStatus.Text = "";
            ToolTip.SetTip(galleryStatus, null);
            PresentGalleryFiles();
            mediaPane.Scroller.Offset = default;
        }
        addedIndices = (activeGallery?.AddedOrder ?? activeGallery?.Files ?? []).Distinct(PhotoGalleryCatalog.Paths)
            .Select((path,index) => (path,index)).ToDictionary(p => p.path, p => (long)p.index, PhotoGalleryCatalog.Paths);
        SyncGalleryTabs();
        galleryImport.IsEnabled = activeGallery is not null;
        galleryAddFolder.IsEnabled = activeGallery is { External: null };
        UpdateExternalActions();
        galleryManager?.SetGalleries(options, galleryManager.SelectedGallery?.Id);
        SyncGalleryOverviewChrome();
        if (galleryOverview.IsVisible) BuildGalleryCards();
    }

    private void SyncGalleryOverviewChrome()
    {
        var browsing = galleryMode && imageTool is null;
        var overview = browsing && ShowingGalleryOverview && !libraryPage.IsVisible;
        galleryOverviewHost.IsVisible = overview;
        galleryOverview.IsVisible = overview;
        mediaPane.OverviewActive = overview;
        galleryToolbar.IsVisible = browsing && !overview;
        UpdateSubAlbumBar();
        if (titleBarCenterBrand is not null)
            titleBarCenterBrand.IsVisible = overview && !photoViewerOverlay.IsVisible && !libraryPage.IsVisible;
        UpdateTitleBarNavigation();
        var wasDetailsVisible = details.IsVisible;
        LayoutPhotoDetails();
        if (wasDetailsVisible != details.IsVisible) SyncPhotoDetails();
    }

    private string[] HomeTagLibrary() =>
        fullBrowserHydrated ? browser.TagLibrary : (homeBrowserSummary?.TagLibrary ?? browser.TagLibrary);

    private string[] HomeMarkedPaths(GalleryTab tab)
    {
        if (fullBrowserHydrated) return MarkedPaths(tab);
        if (homeBrowserSummary is not { } summary) return [];
        var rawKeys = tab.Kind == GalleryTabKind.Favorites
            ? summary.FavoriteKeys
            : summary.TagKeys.TryGetValue(tab.Id, out var keys) ? keys : [];
        return rawKeys.Select(PathForNote).OfType<string>().Distinct(PhotoGalleryCatalog.Paths).ToArray();
    }

    private void SyncGalleryTabs()
    {
        updatingGalleryTabs = true;
        try { galleryTabs.UpdateTabs(galleries, HomeTagLibrary(), activeTab, Offline); }
        finally { updatingGalleryTabs = false; }
    }

    private void ClearGalleryOverviewPreviews()
    {
        galleryOverviewPreviewLoad?.Cancel();
        galleryOverviewPreviewLoad?.Dispose();
        galleryOverviewPreviewLoad = null;
        foreach (var lease in galleryOverviewLeases)
            lease.Dispose();
        galleryOverviewLeases.Clear();
        galleryCardsSignature = null;
    }

    private string ComputeGalleryCardsSignature()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("VIEW|").Append((int)overviewFilterMode).Append('|')
          .Append((int)overviewSortMode).Append('|')
          .Append(overviewSearchQuery).Append('\n');
        foreach (var g in galleries)
        {
            sb.Append(g.Id).Append('|').Append(g.Name).Append('|')
              .Append(g.Folders.Length).Append('|').Append(string.Join(";", g.Folders)).Append('|')
              .Append(g.Files.Length).Append('|').Append(string.Join(";", g.Files.Take(3))).Append('|')
              .Append(g.Excluded.Length).Append('|');
            if (g.External is { } ext)
                sb.Append(ext.Volume.Id).Append('|').Append(ext.Volume.Root).Append('|')
                  .Append(ext.Inventory.Length).Append('|').Append(Offline(g));
            sb.Append('\n');
        }
        var favs = HomeMarkedPaths(GalleryTab.Favorites);
        sb.Append("FAV|").Append(favs.Length).Append('|').Append(string.Join(";", favs.Take(3))).Append('\n');
        foreach (var tag in HomeTagLibrary())
        {
            var tagPaths = HomeMarkedPaths(GalleryTab.FromTag(tag));
            sb.Append("TAG|").Append(tag).Append('|').Append(tagPaths.Length).Append('|').Append(string.Join(";", tagPaths.Take(3))).Append('\n');
        }
        return sb.ToString();
    }

    private sealed record OverviewFolderEntry(
        int OrderIndex,
        OverviewFilterMode Category,
        int SortCount,
        string Name,
        string Subtitle,
        string CodeTag,
        string? StatusText,
        Color? StatusFg,
        Color? StatusBg,
        string Id,
        string AutomationName,
        Func<Task> Open,
        Action<FrostedFolderControl, FrostedFolderItem, CancellationTokenSource>? LoadPreview);

    private void BuildGalleryCards()
    {
        if (!galleriesLoaded) return;

        var tags = HomeTagLibrary();
        var totalFolders = galleries.Length + 1 + tags.Length;
        var signature = ComputeGalleryCardsSignature();
        if (galleryCardsSignature == signature)
            return;

        ClearGalleryOverviewPreviews();
        galleryCardsSignature = signature;
        galleryOverviewCount.Text = $"/ {totalFolders:00} ARCHIVES";
        UpdateOverviewFooterSummary();
        galleryCards.Children.Clear();

        var previewCts = new CancellationTokenSource();
        galleryOverviewPreviewLoad = previewCts;
        var entries = new List<OverviewFolderEntry>(totalFolders);
        var order = 0;

        for (var i = 0; i < galleries.Length; i++)
        {
            var gallery = galleries[i];
            var isExternal = gallery.External is not null;
            var isOffline = Offline(gallery);

            string subtitle;
            string? statusText = null;
            Color? statusFg = null;
            Color? statusBg = null;
            int sortCount;
            if (gallery.External is { } external)
            {
                var volumeLabel = external.EffectiveSubfolders.Length > 1
                    ? $"{external.Volume.Name} · {external.EffectiveSubfolders.Length} 个文件夹"
                    : external.Volume.Name;
                subtitle = $"{volumeLabel} · {external.Inventory.Length} 张";
                statusText = isOffline ? "离线" : "已连接";
                statusFg = isOffline ? Color.Parse("#B45309") : Color.Parse("#15803D");
                statusBg = isOffline ? Color.FromArgb(32, 245, 158, 11) : Color.FromArgb(28, 22, 163, 74);
                sortCount = external.Inventory.Length;
            }
            else
            {
                subtitle = $"{gallery.Folders.Length} 个文件夹 · {gallery.Files.Length} 张导入";
                sortCount = gallery.Files.Length + gallery.Folders.Length * 10;
            }

            var codeTag = isExternal ? (isOffline ? "OFFLINE" : "DRIVE") : "GALLERY";
            var capturedGallery = gallery;
            var capturedOffline = isOffline;
            entries.Add(new(
                order++,
                isExternal ? OverviewFilterMode.External : OverviewFilterMode.Local,
                sortCount,
                gallery.Name,
                subtitle,
                codeTag,
                statusText,
                statusFg,
                statusBg,
                gallery.Id,
                $"打开图库 {gallery.Name}",
                () => OpenGalleryAsync(capturedGallery),
                (ctrl, item, cts) => _ = LoadGalleryOverviewPreviewAsync(capturedGallery, capturedOffline, ctrl, item, cts)));
        }

        // Favorites folder ("我的收藏")
        {
            var favPaths = HomeMarkedPaths(GalleryTab.Favorites);
            entries.Add(new(
                order++,
                OverviewFilterMode.Collections,
                favPaths.Length,
                "我的收藏",
                favPaths.Length > 0 ? $"{favPaths.Length} 张收藏" : "暂无收藏",
                "FAVORITES",
                "收藏",
                Color.Parse("#D1344B"),
                Color.FromArgb(26, 209, 52, 75),
                "__favorites__",
                "打开图库 我的收藏",
                () => OpenGalleryTabAsync(GalleryTab.Favorites),
                favPaths.Length > 0
                    ? (ctrl, item, cts) => _ = LoadPathsOverviewPreviewAsync(favPaths, ctrl, item, cts)
                    : null));
        }

        // Tag folders
        foreach (var tag in tags)
        {
            var tagTab = GalleryTab.FromTag(tag);
            var tagPaths = HomeMarkedPaths(tagTab);
            var capturedTag = tag;
            entries.Add(new(
                order++,
                OverviewFilterMode.Collections,
                tagPaths.Length,
                tag,
                tagPaths.Length > 0 ? $"{tagPaths.Length} 张照片" : "暂无照片",
                "TAG",
                "标签",
                StudioTheme.AccentColor,
                Color.FromArgb(26, 36, 99, 212),
                $"__tag__:{tag}",
                $"打开标签 {tag}",
                () => OpenGalleryTabAsync(tagTab),
                tagPaths.Length > 0
                    ? (ctrl, item, cts) => _ = LoadPathsOverviewPreviewAsync(tagPaths, ctrl, item, cts)
                    : null));
        }

        IEnumerable<OverviewFolderEntry> filtered = entries;
        if (overviewFilterMode != OverviewFilterMode.All)
            filtered = filtered.Where(e => e.Category == overviewFilterMode);
        if (overviewSearchQuery.Length > 0)
            filtered = filtered.Where(e => MatchesOverviewSearch(overviewSearchQuery, e.Name, e.Subtitle, e.StatusText, e.CodeTag));

        filtered = overviewSortMode switch
        {
            OverviewSortMode.Name => filtered.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase),
            OverviewSortMode.Count => filtered.OrderByDescending(e => e.SortCount).ThenBy(e => e.OrderIndex),
            _ => filtered.OrderBy(e => e.OrderIndex)
        };

        var visibleEntries = filtered.ToList();
        var folderIndex = 0;
        foreach (var entry in visibleEntries)
        {
            var item = CreateOverviewFolderItem(
                entry.Id, entry.Name, entry.Subtitle, $"{++folderIndex:00} / {entry.CodeTag}",
                entry.StatusText, entry.StatusFg, entry.StatusBg);
            var folderControl = CreateOverviewFolderControl(item);
            var card = CreateOverviewFolderButton(folderControl, entry.AutomationName, entry.Open);
            galleryCards.Children.Add(card);
            entry.LoadPreview?.Invoke(folderControl, item, previewCts);
        }

        var filtering = overviewFilterMode != OverviewFilterMode.All || overviewSearchQuery.Length > 0;
        if (overviewGalleryFilterHint is not null)
        {
            overviewGalleryFilterHint.IsVisible = filtering;
            if (filtering)
                overviewGalleryFilterHint.Text = $"· 显示 {visibleEntries.Count} / {totalFolders}";
        }

        if (overviewSearchQuery.Length == 0 && (overviewFilterMode is OverviewFilterMode.All or OverviewFilterMode.Local))
            galleryCards.Children.Add(CreateGhostCreateFolderTile());

        if (overviewEmptyFilterState is not null && overviewEmptyFilterMessage is not null)
        {
            var emptyMatch = visibleEntries.Count == 0 && filtering;
            overviewEmptyFilterState.IsVisible = emptyMatch;
            if (emptyMatch)
            {
                overviewEmptyFilterMessage.Text = overviewSearchQuery.Length > 0
                    ? $"未找到包含「{overviewSearchQuery}」的图库或集合"
                    : "当前分类下暂无图库或集合";
            }
        }
    }

    private static FrostedFolderItem CreateOverviewFolderItem(
        string id, string name, string subtitle, string code, string? statusText, Color? statusFg, Color? statusBg) => new()
    {
        Id = id,
        Name = name,
        Subtitle = subtitle,
        Code = code,
        StatusText = statusText,
        StatusForeground = statusFg,
        StatusBackground = statusBg,
        Cards =
        [
            FrostedFolderCard.CreateCoolArchivalPlaceholder(0),
            FrostedFolderCard.CreateCoolArchivalPlaceholder(1),
            FrostedFolderCard.CreateCoolArchivalPlaceholder(2)
        ]
    };

    private FrostedFolderControl CreateOverviewFolderControl(FrostedFolderItem item) => new()
    {
        Item = item,
        FolderSize = OverviewFolderSize,
        BlurAmount = 11,
        Spread = 1.0,
        ViewMode = FrostedFolderViewMode.Tilted,
        FolderTheme = FrostedFolderTheme.Light,
        ReduceMotion = () => OperatingSystem.IsMacOS() && Platforms.MacOS.MacWindowChrome.PrefersReducedMotion,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };

    private Button CreateOverviewFolderButton(FrostedFolderControl folderControl, string automationName, Func<Task> onClick)
    {
        var card = new Button
        {
            Content = folderControl,
            Width = OverviewFolderCardWidth,
            Classes = { "gallery-frosted-folder" }
        };
        AutomationProperties.SetName(card, automationName);
        card.Click += async (_, _) => await RunAsync(onClick);
        return card;
    }

    private Task LoadGalleryOverviewPreviewAsync(
        PhotoGallery gallery, bool isOffline, FrostedFolderControl control, FrostedFolderItem baseItem, CancellationTokenSource previewCts) =>
        LoadOverviewSamplesAsync(
            token => GalleryFileLoader.SamplePreviewFiles(gallery, 3, isOffline, token),
            cacheOnly: isOffline,
            control,
            baseItem,
            previewCts);

    private Task LoadPathsOverviewPreviewAsync(
        string[] paths, FrostedFolderControl control, FrostedFolderItem baseItem, CancellationTokenSource previewCts) =>
        LoadOverviewSamplesAsync(
            token => SampleExistingPaths(paths, 3, token),
            cacheOnly: false,
            control,
            baseItem,
            previewCts);

    private static GalleryFile[] SampleExistingPaths(string[] paths, int limit, CancellationToken token)
    {
        var results = new List<GalleryFile>(limit);
        foreach (var path in paths)
        {
            if (token.IsCancellationRequested || results.Count >= limit) break;
            if (!GalleryFileLoader.IsPhoto(path)) continue;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) continue;
                results.Add(new(info.FullName, info.Length, info.LastWriteTimeUtc.Ticks, null, false, info.CreationTimeUtc.Ticks));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return results.ToArray();
    }

    private async Task LoadOverviewSamplesAsync(
        Func<CancellationToken, GalleryFile[]> sampleFiles, bool cacheOnly, FrostedFolderControl control, FrostedFolderItem baseItem, CancellationTokenSource previewCts)
    {
        var token = previewCts.Token;
        const int previewCount = 3;
        const int previewEdge = 320;
        var acquired = new List<NativePreviewBitmapCache.Lease>(previewCount);
        try
        {
            var samples = await Task.Run(() => sampleFiles(token), token);
            if (samples.Length == 0 || token.IsCancellationRequested || closed || closing || !galleryOverview.IsVisible)
                return;

            var cards = new List<FrostedFolderCard>(previewCount);
            foreach (var file in samples)
            {
                if (token.IsCancellationRequested || closed || closing) break;
                var row = file.Row;
                if (row.ThumbnailKey is null) continue;
                var version = GalleryPhotoVersion(row);
                var lease = await galleryThumbnails.AcquireDecodedPhotoAsync(
                    row.ThumbnailKey,
                    () => galleryThumbnailStore.Load(row.Id, version, previewEdge, token, cacheOnly: cacheOnly),
                    previewEdge,
                    token);
                if (lease is null) continue;
                acquired.Add(lease);
                cards.Add(new FrostedFolderCard
                {
                    Title = Path.GetFileName(file.Path),
                    Bitmap = lease.Bitmap
                });
            }

            if (cards.Count == 0 || token.IsCancellationRequested || closed || closing || !galleryOverview.IsVisible
                || !ReferenceEquals(galleryOverviewPreviewLoad, previewCts))
            {
                foreach (var lease in acquired) lease.Dispose();
                return;
            }

            while (cards.Count < previewCount)
                cards.Add(FrostedFolderCard.CreateCoolArchivalPlaceholder(cards.Count));

            galleryOverviewLeases.AddRange(acquired);
            acquired.Clear();

            control.Item = new FrostedFolderItem
            {
                Id = baseItem.Id,
                Name = baseItem.Name,
                Subtitle = baseItem.Subtitle,
                Code = baseItem.Code,
                StatusText = baseItem.StatusText,
                StatusForeground = baseItem.StatusForeground,
                StatusBackground = baseItem.StatusBackground,
                Cards = cards
            };
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            foreach (var lease in acquired) lease.Dispose();
        }
    }

    private Task OpenGalleryAsync(PhotoGallery gallery) => OpenGalleryTabAsync(GalleryTab.FromGallery(gallery));

    private async Task OpenGalleryTabAsync(GalleryTab tab)
    {
        if (openingGalleryPhotos || !galleryMode) return;
        await EnsureBrowserHydratedAsync(CancellationToken.None);
        if (closed || closing || !galleryMode) return;
        SetGalleryOptions(galleries, tab);
        await ReloadGalleryAsync();
    }

    private Task ReloadGalleryAsync() => ReloadGalleryAsync(null);

    private async Task ReloadGalleryAsync(string[]? updatedMarks, bool keepCurrentRows = false)
    {
        galleryLoad?.Cancel();
        enrichment?.Cancel();
        if (activeTab is not { } tab) return;
        var gallery = activeGallery;
        using var load = new CancellationTokenSource();
        galleryLoad = load;
        mediaPane.SetGalleryLoading(true);
        galleryStatus.Text = "正在读取图片…";
        try
        {
            UpdateExternalActions();
            if (ExternalOffline && gallery?.External is { } offline)
            {
                galleryFiles = offline.OfflineFiles(gallery.Excluded);
                PresentGalleryFiles();
                galleryStatus.Text = "";
                return;
            }
            GallerySnapshot? last = null;
            GalleryFile[]? publishedIntermediate = null;
            if (gallery is null) markedPaths = updatedMarks ?? MarkedPaths(tab);
            // A refresh after returning from the editor keeps the full gallery on screen.
            var publishIntermediate = !keepCurrentRows && mediaPane.Options.Group == PhotoGroup.None;
            var metadataRestore = photoMetadata.RestoreAsync();
            var snapshots = gallery is not null ? GalleryFileLoader.LoadAsync(gallery, load.Token, publishIntermediate)
                : GalleryFileLoader.LoadMarkedFilesAsync(markedPaths, load.Token, publishIntermediate);
            await foreach (var snapshot in snapshots)
            {
                if (load.IsCancellationRequested || closed || closing) return;
                if (gallery?.External is { } external && snapshot.Unavailable.Length > 0)
                {
                    missingExternalRoots.Add(gallery.Id);
                    galleryFiles = external.OfflineFiles(gallery.Excluded);
                    PresentGalleryFiles();
                    galleryStatus.Text = "";
                    return;
                }
                if (!snapshot.IsFinal && mediaPane.Options.Group == PhotoGroup.None && !ReferenceEquals(snapshot.Files, publishedIntermediate))
                {
                    galleryFiles = publishedIntermediate = snapshot.Files;
                    PresentGalleryFiles();
                }
                last = snapshot;
            }
            await metadataRestore;
            load.Token.ThrowIfCancellationRequested();
            var files = last?.Files ?? [];
            if (gallery?.External is { } source)
            {
                if (!source.Roots.All(Directory.Exists))
                {
                    missingExternalRoots.Add(gallery.Id);
                    galleryFiles = source.OfflineFiles(gallery.Excluded);
                    RestoreChecks();
                    PresentGalleryFiles();
                    galleryStatus.Text = "";
                    return;
                }
                PromoteExternalGalleryNotes(source, files);
            }
            var projection = await PrepareGroupedGalleryAsync(files, load.Token);
            load.Token.ThrowIfCancellationRequested();
            if (closed || closing) return;
            galleryFiles = files;
            var found = files.Select(f => f.Path).ToHashSet(PhotoGalleryCatalog.Paths);
            var previousCount = checkedPaths.Count;
            checkedPaths.IntersectWith(found);
            var lostCurrent = currentPath is not null && !found.Contains(currentPath);
            if (lostCurrent) currentPath = null;
            if (projection is not null || !ReferenceEquals(publishedIntermediate, files) ||
                !ReferenceEquals(presentedFiles, files) || lostCurrent || checkedPaths.Count != previousCount)
                PresentGalleryFiles(projection, reuseEqualRows: keepCurrentRows);
            // Primary photo list is now on screen; clear loading placeholder immediately before background persistence/enrichment.
            mediaPane.SetGalleryLoading(false);
            galleryStatus.Text = last?.Unavailable.Length > 0 ? $"{last.Unavailable.Length} 个来源无法读取" : "";
            ToolTip.SetTip(galleryStatus, last?.Unavailable.Length > 0 ? string.Join(Environment.NewLine, last.Unavailable.Take(20)) : null);
            if (checkedPaths.Count != previousCount) await RememberChecksAsync();
            load.Token.ThrowIfCancellationRequested();
            if (gallery?.External is not null) await RememberExternalInventoryAsync(gallery, files, load.Token);
            else if (gallery is not null) await RememberGalleryOrderAsync(gallery, load.Token);
            load.Token.ThrowIfCancellationRequested();
            if (projection is null) await EnrichGalleryAsync();
            load.Token.ThrowIfCancellationRequested();
            photoMetadata.TrimInactive(files.Select(f => f.Row.ThumbnailKey!).ToHashSet(StringComparer.Ordinal));
            await photoMetadata.PersistAsync(load.Token);
            load.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(galleryLoad, load))
            {
                galleryLoad = null;
                mediaPane.SetGalleryLoading(false);
                UpdateExternalActions();
            }
        }
    }

    private void PresentGalleryFiles(PhotoListSnapshot? snapshot = null, bool reuseEqualRows = false)
    {
        if (!ShowingGalleryFiles) return;
        // On a tab switch clear the old rows before applying the destination's preferences.
        if (galleryFiles.Length > 0) SyncPhotoListPreferences();
        SyncGalleryOverviewChrome();
        if (snapshot is not null || !ReferenceEquals(presentedFiles, galleryFiles))
        {
            var rows = snapshot?.Rows ?? BuildGalleryRows(galleryFiles);
            if (reuseEqualRows && galleryRows.SequenceEqual(rows)) snapshot = null;
            else galleryRows = rows;
            if (!ReferenceEquals(presentedFiles, galleryFiles) &&
                (!reuseEqualRows || presentedFiles is null || !presentedFiles.AsSpan().SequenceEqual(galleryFiles)))
                indexedGalleryFiles = galleryFiles.ToDictionary(f => f.Path, PhotoGalleryCatalog.Paths);
            presentedFiles = galleryFiles;
        }
        var marked = host.Controller.State.Media.Where(m => MatchesGalleryVersion(m) && host.Controller.GetMediaTemplateId(m.Id) is not null)
            .Select(OriginalPath).OfType<string>().ToHashSet(PhotoGalleryCatalog.Paths);
        var (title, hint) = activeTab?.Kind switch
        {
            GalleryTabKind.Favorites => ("还没有收藏的照片", "在照片上点击「收藏」后，即可在这里查看。"),
            GalleryTabKind.Tag => ("还没有使用此标签的照片", $"给照片添加「{activeTab.Name}」标签后，即可在这里查看。"),
            GalleryTabKind.Gallery => ("图库中还没有图片", "导入图片，或在「文件 → 管理图库」中添加文件夹。"),
            _ => ("选择图库", "点击图库页签，或用页签旁的「＋」新建图库。")
        };
        mediaPane.SetEmptyMessage(title, hint);
        var rowsToPresent = galleryRows;
        var snapshotToPresent = snapshot;
        if (activeSubAlbum is { } subSession)
        {
            var memberSet = subSession.MemberPaths.ToHashSet(PhotoGalleryCatalog.Paths);
            rowsToPresent = galleryRows.Where(r => memberSet.Contains(r.Id)).ToArray();
            snapshotToPresent = null;
        }
        mediaPane.PresentGallery(rowsToPresent, currentPath, LoadGalleryThumbnailAsync, marked.Contains, checkedPaths,
            row => closing || closed || row.Offline || row.IsSubAlbum || row.ThumbnailKey is null ? null : galleryThumbnails.TryAcquireCachedPhoto(row.ThumbnailKey, mediaPane.ThumbnailPixels),
            (row, edge, token) => LoadGalleryPhotoAsync(row, edge, token, cacheOnly: true), snapshotToPresent);
        if (galleryFiles.Length == 0) SyncPhotoListPreferences();
        UpdateSubAlbumBar();
        var canExportGrades = galleryMode && !ExternalOffline && browser.ColorEdits.Count > 0 &&
            SelectedGalleryPaths().Any(p => GalleryRecipe(p) is not null);
        if (galleryLutExportAvailable != canExportGrades)
        {
            galleryLutExportAvailable = canExportGrades;
            UpdateTitleBarNavigation();
        }
        removeMedia.IsEnabled = !IsExternal && checkedPaths.Any(mediaPane.InFilter);
        SyncPhotoDetails();
        SyncOpenPhotoOverlays();
        if (galleryMode && IsGalleryTourActive) SyncTourWithWorkspaceState();
    }

    private Task<NativePreviewBitmapCache.Lease?> LoadGalleryThumbnailAsync(DesktopAssetRow row, CancellationToken token) =>
        LoadGalleryPhotoAsync(row, mediaPane.ThumbnailPixels, token);

    private string GalleryPhotoVersion(DesktopAssetRow row)
    {
        if (row.MergeGroup is { Kind: PhotoMergeKind.RawJpgPair } pair)
        {
            var jpgPart = pair.JpgPath is not null && indexedGalleryFiles.TryGetValue(pair.JpgPath, out var jf)
                ? $"{NoteKey(jf.Path)}|{jf.Length}|{jf.Modified}"
                : pair.JpgPath ?? "";
            var rawPart = pair.RawPath is not null && indexedGalleryFiles.TryGetValue(pair.RawPath, out var rf)
                ? $"{NoteKey(rf.Path)}|{rf.Length}|{rf.Modified}"
                : pair.RawPath ?? "";
            return $"pair|{jpgPart}|{rawPart}";
        }
        return $"{NoteKey(row.Id)}|{row.Facts?.Bytes}|{row.Facts?.Modified}";
    }

    private Task<double?> ReadGalleryRatioAsync(DesktopAssetRow row, bool allowDecode, CancellationToken token) =>
        ReadGalleryRatioAsync(row, mediaPane.ThumbnailPixels, allowDecode, token);

    private async Task<double?> ReadGalleryRatioAsync(DesktopAssetRow row, int edge, bool allowDecode, CancellationToken token)
    {
        if (row.IsSubAlbum) return 1.0;
        if (closing || closed || row.Offline || ExternalOffline) return null;
        using (var cached = galleryThumbnails.TryAcquireCachedPhoto(row.ThumbnailKey!, edge))
            if (cached is not null) return (double)cached.Bitmap.PixelSize.Width / cached.Bitmap.PixelSize.Height;

        var version = GalleryPhotoVersion(row);
        var ratio = row.MergeGroup is { Kind: PhotoMergeKind.RawJpgPair } pair
            ? await Task.Run(() => galleryThumbnailStore.ReadMergedDisplayRatio(pair.JpgPath, pair.RawPath, version, edge), token)
            : await Task.Run(() => galleryThumbnailStore.ReadDisplayRatio(row.Id, version, edge), token);
        if (ratio.HasValue || !allowDecode || token.IsCancellationRequested) return ratio;

        // Use the normal thumbnail pipeline for formats without a readable image header.
        using var preview = await LoadGalleryPhotoAsync(row, edge, token);
        return preview is null ? null : (double)preview.Bitmap.PixelSize.Width / preview.Bitmap.PixelSize.Height;
    }

    private Task<NativePreviewBitmapCache.Lease?> LoadGalleryPhotoAsync(DesktopAssetRow row, int edge,
        CancellationToken token, bool embeddedOnly = false, bool cacheOnly = false)
    {
        if (closing || closed || row.Offline || ExternalOffline) return Task.FromResult<NativePreviewBitmapCache.Lease?>(null);
        if (row.MergeGroup is { Kind: PhotoMergeKind.SubAlbum, CoverRows.Length: > 0 } subAlbum)
            return LoadGalleryPhotoAsync(subAlbum.CoverRows[0], edge, token, embeddedOnly, cacheOnly);
        var version = GalleryPhotoVersion(row);
        if (row.MergeGroup is { Kind: PhotoMergeKind.RawJpgPair } pair)
        {
            return galleryThumbnails.AcquireDecodedPhotoAsync(row.ThumbnailKey!,
                () => galleryThumbnailStore.LoadMergedPair(pair.JpgPath, pair.RawPath, version, edge, token, embeddedOnly, cacheOnly), edge, token);
        }
        return galleryThumbnails.AcquireDecodedPhotoAsync(row.ThumbnailKey!,
            () => galleryThumbnailStore.Load(row.Id, version, edge, token, embeddedOnly, cacheOnly), edge, token);
    }

    private Task<NativePreviewBitmapCache.Lease?> LoadWorkspaceThumbnailAsync(string url, CancellationToken token) =>
        thumbnails.AcquirePhotoThumbnailAsync(url, () => host.Surfaces.OpenRead(url), mediaPane.ThumbnailPixels, token);

    private async Task<string?> AskGalleryNameAsync(string title, string initial, Control? folders = null, Action<ExternalGallery?>? use = null)
    {
        if (galleryNameOpen) return null;
        galleryNameOpen = true;
        try
        {
            GalleryNameDialog Create(Control background) => new(this, background, title, initial, folders, use is null ? null : volumes,
                root => PickExternalFoldersAsync(root, "选择盘内文件夹"), use);
            return galleryManager is { IsOpen: true } manager ? await manager.ShowNestedAsync(Create)
                : await NativeDialogs.ShowInHostAsync<string>(this, ModalOverlayHost, applicationContent, (_, bg) => Create(bg));
        }
        finally { galleryNameOpen = false; }
    }

    private async Task CreateGalleryAsync()
    {
        var folders = CreateFolderSection(async section =>
        {
            var picked = await pickGalleryFolders();
            if (picked.Length > 0) section.Show(PhotoGalleryCatalog.IncludeFolders(section.Paths, picked));
        }, (section, selected) =>
        {
            section.Show(section.Paths.Except(selected, PhotoGalleryCatalog.Paths).ToArray());
            return Task.CompletedTask;
        });
        folders.Height = 168;
        folders.Show([]);
        ExternalGallery? external = null;
        if (await AskGalleryNameAsync("新建图库", "", folders, selected => external = selected) is not { } name) return;
        var gallery = PhotoGallery.Create(name) with { Folders = external is null ? folders.Paths : [], External = external };
        var options = await galleryCatalog.UpdateAsync(all => [.. all, gallery]);
        SetGalleryOptions(options, activeTab);
        if (galleryManager is { IsOpen: true } manager) manager.SelectGallery(gallery.Id);
        else await OpenGalleryAsync(gallery);
    }

    private async Task RenameGalleryAsync(PhotoGallery gallery)
    {
        if (await AskGalleryNameAsync("重命名图库", gallery.Name) is { } name)
            await ChangeGalleryAsync(gallery.Id, g => g with { Name = name });
    }

    private IReadOnlyList<Control> CreateGalleryTabCommands(GalleryTab tab)
    {
        if (tab.Kind != GalleryTabKind.Gallery || !galleryMode || openingGalleryPhotos || detachingGallery || galleryManager is not null || !CanUseAssetCommands(host.Controller.State))
            return [];
        var gallery = galleries.FirstOrDefault(g => g.Id == tab.Id);
        if (gallery is null) return [];

        var edit = MoreCommand("编辑", "pencil", () => ManageGalleriesAsync(selectedGalleryId: gallery.Id));
        var detachIcon = new PhosphorIcon("trash") { Width = 15, Height = 15 };
        TextElement.SetForeground(detachIcon, StudioTheme.Danger);
        var detach = new MenuItem
        {
            Header = "一键解除图库",
            Icon = detachIcon,
            Foreground = StudioTheme.Danger
        };
        AutomationProperties.SetName(detach, "一键解除图库");
        ToolTip.SetTip(detach, "解除图库配置并释放本图库所有缓存与资源（保留磁盘原图）");
        detach.Click += async (_, _) => await RunAsync(() => DetachGalleryAsync(gallery));
        return [edit, new Separator(), detach];
    }

    private async Task DetachGalleryAsync(PhotoGallery gallery)
    {
        if (!galleryMode || openingGalleryPhotos || detachingGallery || galleryManager is not null || !CanUseAssetCommands(host.Controller.State))
            return;
        await RemoveGalleryAndReleaseResourcesAsync(gallery, showToast: true);
    }

    private async Task DeleteGalleryAsync(PhotoGallery gallery)
    {
        var message = $"删除「{gallery.Name}」的图库配置？原始图片会保留。";
        if (galleryManager is not { IsOpen: true } manager ||
            !await manager.ShowNestedAsync(bg => new DesktopConfirmDialog(this, bg, "删除图库", message, true))) return;
        await RemoveGalleryAndReleaseResourcesAsync(gallery, showToast: false);
    }

    private async Task RemoveGalleryAndReleaseResourcesAsync(PhotoGallery gallery, bool showToast)
    {
        if (detachingGallery || closing || closed) return;
        detachingGallery = true;
        try
        {
            gallery = galleries.FirstOrDefault(g => g.Id == gallery.Id) ?? gallery;
            var isActive = activeGallery?.Id == gallery.Id;
            var activePaths = isActive ? indexedGalleryFiles.Keys.ToHashSet(PhotoGalleryCatalog.Paths) : null;

            HideAssetHover();
            ClosePhotoOverlays();
            galleryTabs.CloseMenus();
            mediaPane.CloseMenus();

            var options = await galleryCatalog.UpdateAsync(all => all.Where(g => g.Id != gallery.Id).ToArray());
            if (closing || closed) return;

            bool BelongsToGallery(PhotoGallery target, string path) =>
                (target.External is { } ext && ext.ContainsPath(path)) || target.Files.Contains(path, PhotoGalleryCatalog.Paths)
                || (target.AddedOrder?.Contains(path, PhotoGalleryCatalog.Paths) == true)
                || PhotoGalleryCatalog.ContainsFolder(target, Path.GetDirectoryName(path));

            bool ExclusivelyInDetached(string path) =>
                (BelongsToGallery(gallery, path) || activePaths?.Contains(path) == true)
                && !options.Any(other => BelongsToGallery(other, path));

            if (isActive)
            {
                ClearSubAlbumState();
                galleryLoad?.Cancel();
                enrichment?.Cancel();
                detailsLoad?.Cancel();
                details.Clear();
                detailsPixels?.Dispose();
                detailsPixels = null;
                detailsKey = null;
                mediaPane.ClearThumbnails();
                inspectedFile = null;
                galleryFiles = [];
                presentedFiles = null;
                galleryRows = [];
                indexedGalleryFiles.Clear();
                addedIndices.Clear();
                currentPath = null;
                checkedPaths.Clear();
                galleryStatus.Text = "";
                ToolTip.SetTip(galleryStatus, null);
                galleryMetadataStatus.IsVisible = false;
                mediaPane.Scroller.Offset = default;
            }
            else if (DetailsTarget() is { } detailsTarget && ExclusivelyInDetached(detailsTarget.File.Path))
            {
                detailsLoad?.Cancel();
                details.Clear();
                detailsPixels?.Dispose();
                detailsPixels = null;
                detailsKey = null;
                inspectedFile = null;
            }

            await host.GalleryPhotos.ReleaseAsync();
            if (closing || closed) return;

            var state = host.Controller.State;
            var workspaceIds = state.Media
                .Where(m => OriginalPath(m) is { } p && ExclusivelyInDetached(p))
                .Select(m => m.Id)
                .ToArray();
            if (workspaceIds.Length > 0)
            {
                if (HasUnappliedWatermark(state) && state.CurrentMediaId is { } cur && workspaceIds.Contains(cur, StringComparer.Ordinal))
                    await appliedSession.DiscardAsync();
                if (displayedPixels is not null && state.CurrentMediaId is { } shown && workspaceIds.Contains(shown, StringComparer.Ordinal))
                {
                    preview.Source = null;
                    displayed = null;
                    displayedUrl = null;
                    displayedPixels.Dispose();
                    displayedPixels = null;
                }
                await host.Controller.RemoveMediaAsync(workspaceIds);
                if (closing || closed) return;
                foreach (var id in workspaceIds)
                {
                    originalPathsByMediaId.Remove(id);
                    editedFileVersions.Remove(id);
                    workspaceFiles.Remove(id);
                }
            }

            if (isActive && gallery.External is null)
                galleryThumbnails.ClearUnused();
            else
                galleryThumbnails.ClearUnused(key => ThumbnailKeyPath(key) is not { } p || !ExclusivelyInDetached(p));

            var remainingState = host.Controller.State;
            var workspaceKeepKeys = remainingState.Media
                .Select(m => WorkspaceFile(m).Row.ThumbnailKey!)
                .ToHashSet(StringComparer.Ordinal);
            await photoMetadata.RestoreAsync();
            if (isActive && gallery.External is null)
                photoMetadata.Retain(workspaceKeepKeys);
            else
                photoMetadata.RemoveWhere(key => !workspaceKeepKeys.Contains(key)
                    && ThumbnailKeyPath(key) is { } p && ExclusivelyInDetached(p));
            await photoMetadata.PersistAsync(CancellationToken.None);

            var keepUrls = remainingState.Media
                .Select(m => host.Controller.GetMediaPreviewUrl(m.Id))
                .OfType<string>()
                .ToHashSet(StringComparer.Ordinal);
            if (remainingState.PreviewUrl is { } currentPreviewUrl) keepUrls.Add(currentPreviewUrl);
            var activeFingerprint = remainingState.PreviewUrl is { } url
                ? host.Controller.GetPublishedPreviewArtifact(url, remainingState.PreviewVersion)?.Fingerprint
                : null;
            thumbnails.ClearUnused(keepUrls.Contains);
            previewPixels.ClearUnused(key => keepUrls.Contains(key) || (activeFingerprint is not null && key == activeFingerprint));

            var managedCandidates = gallery.Files.Where(p => !options.Any(other => BelongsToGallery(other, p))).ToArray();
            galleryCatalog.DeleteManagedImports(managedCandidates);
            var deletedManaged = managedCandidates.Where(p => !File.Exists(p)).ToArray();
            if (deletedManaged.Length > 0)
            {
                UpdateBrowser(b => b.RemoveNotes(deletedManaged));
                details.SetKnownTags(browser.TagLibrary);
            }

            if (gallery.External is { } removed)
            {
                UpdateBrowser(b =>
                {
                    var drop = new List<string>();
                    var sharedLocal = new List<(string From, string To)>();
                    foreach (var key in b.Notes.Keys.Union(b.ColorEdits.Keys, PhotoGalleryCatalog.Paths))
                    {
                        if (!key.StartsWith(removed.NotePrefix, StringComparison.Ordinal)) continue;
                        var path = ExternalGallery.Resolve(removed.Volume.Root, key[removed.NotePrefix.Length..]);
                        if (!removed.ContainsPath(path)) continue;
                        if (options.Any(g => g.External is { } ext && SameVolume(removed.Volume, ext.Volume)
                            && ext.ContainsPath(path))) continue;
                        if (options.Any(g => g.External is null && BelongsToGallery(g, path))) sharedLocal.Add((key, path));
                        drop.Add(key);
                    }
                    return b.RemapPhotos(sharedLocal, drop).SetChecks(gallery.Id, null);
                });
                await browserSave;
                missingExternalRoots.Remove(gallery.Id);
            }
            SetGalleryOptions(options, isActive ? null : activeTab);
            if (activeTab is { Kind: not GalleryTabKind.Gallery }) await ReloadGalleryAsync();
            mediaSignature = null;
            Refresh();
            if (showToast) ShowToast($"已解除图库「{gallery.Name}」并释放资源");
        }
        finally { detachingGallery = false; }
    }

    private static string? ThumbnailKeyPath(string key)
    {
        var last = key.LastIndexOf('|');
        if (last <= 0) return null;
        var previous = key.LastIndexOf('|', last - 1);
        return previous > 0 ? key[..previous] : null;
    }

    private async Task ChangeGalleryAsync(string id, Func<PhotoGallery, PhotoGallery> change)
    {
        var options = await galleryCatalog.UpdateAsync(all =>
        {
            if (!all.Any(g => g.Id == id)) throw new IOException("图库已被移除。");
            return all.Select(g => g.Id == id ? change(g) : g).ToArray();
        });
        if (closing || closed) return;
        SetGalleryOptions(options, activeTab);
        if (activeGallery?.Id == id) await ReloadGalleryAsync();
    }

    private Task AddActiveGalleryFoldersAsync() =>
        activeGallery is { External: null } gallery ? AddGalleryFoldersAsync(gallery) : Task.CompletedTask;

    private async Task AddGalleryFoldersAsync(PhotoGallery gallery)
    {
        if (gallery.External is not null) return;
        var paths = await pickGalleryFolders();
        if (paths.Length > 0) await ChangeGalleryAsync(gallery.Id, g => g with { Folders = PhotoGalleryCatalog.IncludeFolders(g.Folders, paths) });
    }

    private async Task<string[]> PickGalleryFoldersAsync()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "添加来源文件夹", AllowMultiple = true });
        try
        {
            return picked.Select(f => Platforms.MacOS.StoreMembership.RetainGalleryPath(f.TryGetLocalPath())).OfType<string>().ToArray();
        }
        finally { NativePhotoPicker.ReleaseStorageItems(picked); }
    }

    private bool choosingImportGallery;

    private async Task<PhotoGallery?> ChooseImportGalleryAsync()
    {
        if (activeGallery is not null) return IsExternal ? null : activeGallery;
        var local = galleries.Where(g => g.External is null).ToArray();
        if (local.Length == 1) return local[0];
        if (local.Length == 0 && galleries.Length > 0) return null;
        if (galleries.Length == 0)
        {
            if (galleryMode) await CreateGalleryAsync();
            return activeGallery;
        }
        if (choosingImportGallery) return null;
        choosingImportGallery = true;
        try
        {
            return await NativeDialogs.ShowInHostAsync<PhotoGallery>(this, ModalOverlayHost, applicationContent,
                (owner, background) => new GalleryDestinationDialog(owner, background, local));
        }
        finally { choosingImportGallery = false; }
    }

    private async Task ImportIntoGalleryAsync(PhotoGallery gallery, IReadOnlyList<IWMPhotoImportSource> sources, bool openFromOverview = true)
    {
        var (options, _) = await galleryCatalog.ImportAsync(gallery.Id, sources);
        if (closed || closing) return;
        SetGalleryOptions(options, activeTab ?? (openFromOverview ? GalleryTab.FromGallery(gallery) : null));
        if (activeGallery?.Id == gallery.Id) await ReloadGalleryAsync();
    }

    private async Task ImportIntoEditorAsync(IReadOnlyList<IWMPhotoImportSource> sources)
    {
        var expected = host.Controller.State;
        var gallery = await ChooseImportGalleryAsync();
        if ((gallery is null && galleries.Length > 0) || !IsWorkspaceContextCurrent(expected)) return;
        // Picker items can lose their local URL when the controller releases the native selection.
        var localPaths = sources.Select(s => s.LocalPath).ToArray();
        var imported = await host.Controller.ImportMediaWithResultAsync(sources, requiredGeneration: expected.SessionGeneration);
        if (gallery is null || imported.Count == 0 || !IsWorkspaceContextCurrent(expected)) return;

        var supported = imported.Select((media, index) => (Media: media, Path: localPaths[index]))
            .Where(item => GalleryFileLoader.IsPhoto(item.Media.DisplayName)).ToArray();
        if (supported.Length == 0) return;
        // Stream-only items already have a staged original. Keep a durable gallery copy without reopening the picker.
        var originals = supported.Select(item => new WMPhotoImportSource(item.Media.DisplayName,
            _ => Task.FromResult<Stream>(File.OpenRead(item.Media.Artifact.FilePath)), localPath: item.Path)).ToArray();
        var (options, paths) = await galleryCatalog.ImportAsync(gallery.Id, originals);
        if (!IsWorkspaceContextCurrent(expected)) return;
        for (var i = 0; i < supported.Length; i++) originalPathsByMediaId[supported[i].Media.Id] = paths[i];
        SetGalleryOptions(options, activeTab);
        if (activeGallery?.Id == gallery.Id)
        {
            checkedPaths.UnionWith(paths);
            currentPath ??= paths[0];
            await ReloadGalleryAsync();
            for (var i = 0; i < supported.Length; i++)
                if (indexedGalleryFiles.TryGetValue(paths[i], out var file))
                    editedFileVersions[supported[i].Media.Id] = (file.Length, file.Modified);
        }
    }

    private async Task PasteGalleryFilesAsync()
    {
        if (IsExternal || Clipboard is null) return;
        var items = await Clipboard.TryGetFilesAsync();
        if (items is not { Length: > 0 }) { ShowToast("剪贴板中没有图片文件。"); return; }
        await using var selection = new WMNativePhotoSelection(NativePhotoPicker.FromDroppedItems(items));
        if (selection.Sources.Count > 0 && await ChooseImportGalleryAsync() is { } gallery)
            await ImportIntoGalleryAsync(gallery, selection.Sources);
    }

    private string[] SelectedGalleryPaths()
    {
        var selected = checkedPaths.Where(mediaPane.InFilter).ToArray();
        if (selected.Length > 0) return selected;
        if (currentPath is null || !mediaPane.InFilter(currentPath)) return [];
        if (FindVisibleRow(currentPath) is { IsSubAlbum: true } subRow)
            return subRow.MemberPaths.Where(indexedGalleryFiles.ContainsKey).ToArray();
        return ExpandSyncedPairPaths(currentPath).Where(indexedGalleryFiles.ContainsKey).ToArray();
    }

    private bool MatchesGalleryVersion(WMWorkspaceMedia media) =>
        OriginalPath(media) is { } path && indexedGalleryFiles.TryGetValue(path, out var file)
        && (!editedFileVersions.TryGetValue(media.Id, out var version) || version == (file.Length, file.Modified));

    internal async Task EditGalleryPhotosAsync(string[] paths, Func<string[], Task>? afterOpen = null, string[]? selection = null)
    {
        if (ExternalOffline || paths.Length == 0 || openingGalleryPhotos || !CanUseAssetCommands(host.Controller.State)) return;
        openingGalleryPhotos = true;
        NativePreviewBitmapCache.Lease? openingPixels = null;
        galleryToolbar.IsEnabled = mediaPane.IsEnabled = false;
        try
        {
            var expected = host.Controller.State;
            var byPath = expected.Media.Where(MatchesGalleryVersion)
                .ToLookup(m => OriginalPath(m)!, PhotoGalleryCatalog.Paths);
            selection ??= paths;
            // A menu action only needs its explicit targets. Keep filtered-out checks without importing those photos.
            var toOpen = afterOpen is null ? paths.Concat(selection) : paths;
            var missing = toOpen.Distinct(PhotoGalleryCatalog.Paths).Where(p => !byPath.Contains(p)).ToArray();
            if (HasUnappliedWatermark(expected) && (missing.Length > 0 || byPath[paths[0]].FirstOrDefault()?.Id != expected.CurrentMediaId))
            {
                if (!await ConfirmAsync("切换素材", "放弃当前图片尚未应用的水印调整？", warning: true)) return;
                await appliedSession.DiscardAsync();
            }
            if (!IsWorkspaceContextCurrent(expected)) return;
            if (missing.Length > 0)
            {
                using var loading = new CancellationTokenSource();
                var quickPreview = Task.CompletedTask;
                if (afterOpen is null && indexedGalleryFiles.TryGetValue(paths[0], out var firstFile))
                {
                    openingPixels = galleryThumbnails.TryAcquireCachedPhoto(firstFile.Row.ThumbnailKey!, mediaPane.ThumbnailPixels);
                    ShowOpeningPhoto(openingPixels);
                    quickPreview = ShowLargerAsync(firstFile.Row);
                }
                var previous = expected.Media.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
                try { await host.GalleryPhotos.ImportAsync(missing, expected.SessionGeneration); }
                finally
                {
                    loading.Cancel();
                    await quickPreview;
                }

                async Task ShowLargerAsync(DesktopAssetRow row)
                {
                    try
                    {
                        var larger = await LoadGalleryPhotoAsync(row, 960, loading.Token, embeddedOnly: true);
                        if (larger is null) return;
                        if (loading.IsCancellationRequested || !IsWorkspaceContextCurrent(expected) || ExternalOffline)
                        {
                            larger.Dispose();
                            return;
                        }
                        ShowOpeningPhoto(larger);
                        openingPixels?.Dispose();
                        openingPixels = larger;
                    }
                    catch (OperationCanceledException) when (loading.IsCancellationRequested) { }
                }
                foreach (var imported in host.Controller.State.Media.Where(m => !previous.Contains(m.Id)))
                    if (OriginalPath(imported) is { } path && indexedGalleryFiles.TryGetValue(path, out var file))
                        editedFileVersions[imported.Id] = (file.Length, file.Modified);
            }
            if (!IsWorkspaceContextCurrent(expected)) return;
            byPath = host.Controller.State.Media.Where(MatchesGalleryVersion).ToLookup(m => OriginalPath(m)!, PhotoGalleryCatalog.Paths);
            var openedIds = paths.Select(p => byPath[p].FirstOrDefault()?.Id).OfType<string>().ToArray();
            if (afterOpen is not null && openedIds.Length != paths.Length)
            {
                ShowToast("部分照片无法打开，请刷新图库后重试。", true);
                return;
            }
            var first = byPath[paths[0]].FirstOrDefault();
            if (first is null) return;
            var selectedIds = selection.SelectMany(path => byPath[path]).Select(m => m.Id).ToArray();
            await host.Controller.SetMediaSelectionAsync(selectedIds, expected.SessionGeneration);
            await SelectWorkspacePhotoAsync(first.Id);
            if (host.Controller.State.CurrentMediaId != first.Id || !IsWorkspaceContextCurrent(expected)) return;
            currentPath = paths[0];
            checkedPaths.Clear();
            checkedPaths.UnionWith(selection);
            await RememberChecksAsync();
            EnterWatermarkWorkspace();
            PresentGalleryFiles();
            if (afterOpen is not null) await afterOpen(openedIds);
        }
        finally
        {
            ShowOpeningPhoto(null);
            openingPixels?.Dispose();
            openingGalleryPhotos = false;
            galleryToolbar.IsEnabled = true;
            if (!closed && !closing) Refresh();
        }
    }

    private void ShowOpeningPhoto(NativePreviewBitmapCache.Lease? pixels)
    {
        openingPhoto.Source = pixels?.Bitmap;
        openingPhotoStage.IsVisible = pixels is not null && galleryMode && !closed && !closing;
    }
}
