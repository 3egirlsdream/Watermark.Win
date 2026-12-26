using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed partial class MobileGalleryShell
{
    private readonly Dictionary<string, int> selectionRanks = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim selectionWrites = new(1);

    public int SelectionIndex(MobilePhotoEntry entry) => selectionRanks.GetValueOrDefault(entry.EntryId);
    public MobilePhotoNoteRecord GetNote(MobilePhotoEntry entry) => MobilePhotoBrowserStateStore.GetNote(state, entry);

    internal MobileTileBadges GetTileBadgesForEntry(MobilePhotoEntry entry, bool includeSelection = false) =>
        GetTileBadgesForEntry(entry, includeSelection ? selectionRanks.GetValueOrDefault(entry.EntryId) : 0);

    internal MobileTileBadges GetTileBadgesForEntry(MobilePhotoEntry entry, int selectionIndex)
    {
        var note = GetNote(entry);
        var label = MobilePhotoExtensions.GetFormatBadge(entry.DisplayName);
        var showFormat = MobilePhotoExtensions.IsRawExtension(entry.Extension) || label is "TIFF" or "HEIC";
        return new MobileTileBadges(
            SelectionIndex: selectionIndex,
            Favorite: note.Favorite,
            Rating: note.Rating,
            HasColorRecipe: !string.IsNullOrEmpty(note.ColorRecipeJson),
            FormatBadge: showFormat ? label : null);
    }

    internal void PerformHaptic() => haptic?.Perform();

    private MobileTileBadges GetTileBadges(string entryId) =>
        visibleById.TryGetValue(entryId, out var entry) ? GetTileBadgesForEntry(entry, includeSelection: true) : default;

    internal void ActivatePhoto(MobilePhotoEntry entry)
    {
        if (IsSelectionMode) { _ = RunAsync(() => ToggleSelectionAsync(entry)); return; }
        var entries = VisibleEntries;
        var index = entries.ToList().FindIndex(item => item.EntryId == entry.EntryId);
        if (index >= 0)
        {
            var viewer = new MobilePhotoViewerPage(this, imaging, entries, index);
            var origin = CapturePhotoTileBounds(entry.EntryId);
            PushPage(viewer, origin, () => CapturePhotoTileBounds(viewer.CurrentEntry.EntryId) ?? origin);
        }
    }

    internal void LongPress(MobilePhotoEntry entry)
    {
        haptic?.Perform();
        if (SelectionIndex(entry) == 0) _ = RunAsync(() => ToggleSelectionAsync(entry));
    }

    public Task ToggleSelectionAsync(MobilePhotoEntry entry) => ChangeSelectionAsync(() =>
    {
        if (SelectionIndex(entry) is var index && index > 0) selection.RemoveAt(index - 1);
        else selection.Add(entry);
    });

    internal Task KeepComparisonPhotoAsync(MobilePhotoEntry keep, MobilePhotoEntry other) => ChangeSelectionAsync(() =>
    {
        if (SelectionIndex(other) is var index && index > 0) selection.RemoveAt(index - 1);
        if (SelectionIndex(keep) == 0) selection.Add(keep);
    }, openDrawerOnFirstSelection: false);

    internal Task AddSweptPhotosAsync(IReadOnlyList<MobilePhotoEntry> entries) => ChangeSelectionAsync(() =>
    {
        selection.AddRange(entries.Where(entry => SelectionIndex(entry) == 0));
    }, openDrawerOnFirstSelection: false);

    private Task ClearSelectionAsync() => ChangeSelectionAsync(() => { selection.Clear(); CloseRightDrawer(); });

    private Task ToggleAllAsync() => ChangeSelectionAsync(() =>
    {
        if (visibleEntries.Length == 0) return;
        if (visibleEntries.All(entry => SelectionIndex(entry) > 0))
        {
            var visible = visibleEntries.Select(entry => entry.EntryId).ToHashSet(StringComparer.Ordinal);
            selection.RemoveAll(entry => visible.Contains(entry.EntryId));
        }
        else
        {
            selection.AddRange(visibleEntries.Where(entry => SelectionIndex(entry) == 0));
        }
    });

    private async Task ChangeSelectionAsync(Action change, bool openDrawerOnFirstSelection = true)
    {
        await selectionWrites.WaitAsync(lifetime.Token);
        try
        {
            if (disposed) return;
            var previous = selection.ToArray();
            change();
            RebuildSelectionRanks();
            try
            {
                if (CurrentGallery?.ExternalVolume is { } volume)
                {
                    var offlineSelection = state.ExternalCheckedByVolume.GetValueOrDefault(volume.Id) ?? [];
                    var known = inventory.Select(entry => entry.RelativePath).ToHashSet(StringComparer.Ordinal);
                    var paths = selection.Select(entry => entry.RelativePath).Concat(offlineSelection.Where(path => !known.Contains(path)));
                    state = await preferences.SetExternalCheckedAsync(volume.Id, paths, lifetime.Token);
                }
            }
            catch
            {
                selection.Clear();
                selection.AddRange(previous);
                RebuildSelectionRanks();
                throw;
            }
            if (disposed) return;
            RefreshSelection();
            if (openDrawerOnFirstSelection && previous.Length == 0 && SelectedCount == 1)
                ActionDrawerOpenRequested?.Invoke();
        }
        finally { selectionWrites.Release(); }
    }

    private void RebuildSelectionRanks()
    {
        selectionRanks.Clear();
        for (var i = 0; i < selection.Count; i++) selectionRanks[selection[i].EntryId] = i + 1;
    }

    private void RefreshSelection()
    {
        if (SelectedCount == 0 && viewerDrawerEntry is null && albumDrawerContext is null) CloseRightDrawer();
        photos.IsMobileSelectionMode = IsSelectionMode;
        photos.MobileSelectedCount = SelectedCount;
        RenderToolbar();
        photos.RefreshMobileVisuals();
        if (CurrentPage is MobilePhotoViewerPage viewer) viewer.RefreshNotes();
        if (drawerOpen) RefreshDrawerActions();
    }

    public Task ToggleFavoriteAsync(MobilePhotoEntry entry) => ChangeNoteAsync(() => preferences.ToggleFavoriteAsync(entry, lifetime.Token));
    public Task SetRatingAsync(MobilePhotoEntry entry, int rating) => ChangeNoteAsync(() => preferences.SetRatingAsync(entry, rating, lifetime.Token));

    private async Task ChangeNoteAsync(Func<Task<MobilePhotoBrowserStateRecord>> update)
    {
        await selectionWrites.WaitAsync(lifetime.Token);
        try
        {
            state = await update();
            if (disposed) return;
            RenderTabs(); ApplyVisibleEntries(); RefreshSelection();
            foreach (var albumPage in pages.OfType<MobileSystemAlbumPhotosPage>())
                albumPage.RefreshVisuals();
        }
        finally { selectionWrites.Release(); }
    }

    public void OpenSwitcher()
    {
        if (disposed) return;
        leftDrawer.Open(galleries, switcherTags, active);
        RefreshInteraction();
    }

    internal void CloseSwitcher()
    {
        leftDrawer.Close();
        RefreshInteraction();
    }

    private void ShowImport()
    {
        var local = CurrentGallery is { ExternalVolume: null };
        var titleText = Text("导入照片与文件夹", 16.5, true);
        titleText.HorizontalAlignment = HorizontalAlignment.Center;
        var rows = new List<Control>();
        MobileDialog<bool>? dialog = null;

        Add("添加文件夹", "绑定目录，今后可随时重新扫描", "folder-plus", AppleBlue, () => AddFolderAsync(active), local);
        Add("从相册导入照片", "从系统相册多选照片", "images", AppleGreen, () => ImportAsync(raw: false), local);
        Add("导入照片 / RAW 文件", "从文件选择器导入相机原片", "file-image", AppleOrange, () => ImportAsync(raw: true), local);
        Add("连接外置存储 / SD 卡", "以只读方式浏览读卡器或 U 盘", "hard-drives", AppleIndigo, ConnectExternalAsync, true);

        var hint = MutedText("原画质直读本地文件夹与外置存储设备，创作过程不上传原片。", 12);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(12, 0, 12, 0);
        var body = Column(8, titleText, InsetGroup(60, "SurfaceBrush", rows.ToArray()), hint);
        body.Margin = new Thickness(16, 0, 16, 16);
        dialog = ShowSheet<bool>(Scroll(body));

        void Add(string label, string detail, string icon, IBrush fill, Func<Task> action, bool enabled)
        {
            var copy = Column(2, Text(label, 15, true), MutedText(detail, 12.5));
            copy.VerticalAlignment = VerticalAlignment.Center;
            var row = new Grid { ColumnDefinitions = new("34,*,16"), ColumnSpacing = 12 };
            row.Children.Add(AppleIconTile(icon, fill, size: 34, iconSize: 18, radius: 9));
            Grid.SetColumn(copy, 1); row.Children.Add(copy);
            var chevron = Icon("caret-right", 14);
            Token(chevron, global::Avalonia.Controls.Documents.TextElement.ForegroundProperty, "TextMutedBrush");
            Grid.SetColumn(chevron, 2); row.Children.Add(chevron);

            var item = MobileMotion.RowButton(Button(label, () => { dialog?.Close(); _ = RunAsync(action); }));
            item.MinHeight = 62;
            item.Padding = new Thickness(14, 10);
            item.CornerRadius = new(0);
            item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            item.HorizontalAlignment = HorizontalAlignment.Stretch;
            item.Content = row;
            item.IsEnabled = enabled;
            if (!enabled) item.Opacity = 0.42;
            rows.Add(item);
        }
    }

    private async Task ImportAsync(bool raw)
    {
        if (CurrentGallery is not { ExternalVolume: null } gallery || operationCount > 0) return;
        operationCount++;
        try
        {
            var sources = await storage.PickPhotosAsync(allowMultiple: true, includeRawFiles: raw, lifetime.Token);
            try
            {
                if (sources.Count == 0) return;
                var result = await catalog.ImportPhotosAsync(gallery.Id, sources, lifetime.Token);
                await ReloadAsync();
                ShowToast(result.Imported.Length == 0 ? "没有可导入的照片" : $"已导入 {result.Imported.Length} 张照片");
            }
            finally { foreach (var source in sources) await source.DisposeAsync(); }
        }
        finally { operationCount--; }
    }

    internal async Task AddFolderAsync(string galleryId)
    {
        if (operationCount > 0) return;
        operationCount++;
        try
        {
            if (await storage.PickFolderAsync(preferExternal: false, lifetime.Token) is not { } folder) return;
            if (folder.IsRemovable)
            {
                await RegisterExternalAsync(folder);
                return;
            }
            galleries = await catalog.AddFolderAsync(galleryId, folder, lifetime.Token);
            await ReloadAsync(refreshCatalog: false);
        }
        finally { operationCount--; }
    }

    internal Task ConnectExternalAsync() => ConnectExternalAsync(null);

    internal async Task ConnectExternalAsync(MobileStorageVolume? detected)
    {
        if (operationCount > 0) return;
        operationCount++;
        try
        {
            var volume = detected is null ? await storage.PickFolderAsync(preferExternal: true, lifetime.Token)
                : detected.IsAuthorized ? detected : await storage.PickExternalFolderAsync(detected, lifetime.Token);
            if (volume is null) return;
            if (!volume.IsRemovable && volume.Kind == MobileStorageVolumeKind.Internal)
            {
                await catalog.ReleaseUnusedFolderAsync(volume.RootUriOrPath, storage, lifetime.Token);
                ShowToast("请选择 SD 卡、U 盘或外部文件提供方。", true);
                return;
            }
            await RegisterExternalAsync(volume);
        }
        finally { operationCount--; }
    }

    private async Task RegisterExternalAsync(MobileStorageVolume volume)
    {
        var gallery = await catalog.UpsertExternalGalleryAsync(volume, lifetime.Token);
        active = gallery.Id;
        selection.Clear(); RebuildSelectionRanks();
        filter = new();
        CloseSwitcher();
        await preferences.SetActiveGalleryAsync(active, lifetime.Token);
        await ReloadAsync();
    }

    internal async Task CreateGalleryAsync()
    {
        var name = await AskNameAsync("新建图库", "", "创建");
        if (name is null) return;
        var gallery = await catalog.CreateGalleryAsync(name, lifetime.Token);
        galleries = await catalog.ReadAsync(lifetime.Token);
        await SwitchGalleryAsync(gallery.Id);
    }

    internal void ShowGalleryActions(MobileGalleryRecord gallery)
    {
        var title = Text(gallery.Name, 16.5, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        MobileDialog<bool>? sheet = null;

        var rename = MakeRow("重命名", "pencil-simple", async () =>
        {
            if (await AskNameAsync("重命名", gallery.Name, "保存") is not { } name) return;
            await catalog.RenameGalleryAsync(gallery.Id, name, lifetime.Token);
            await ReloadAsync();
        });
        var folders = MakeRow("管理文件夹", "folder-open", () => ManageFoldersAsync(gallery.Id));
        var delete = MakeRow("删除图库", "trash", async () =>
        {
            if (!await ConfirmAsync("删除图库", $"删除“{gallery.Name}”及其图库记录？文件夹内的原片会保留，图库托管的私有副本会被清理。", "删除图库")) return;
            await catalog.DeleteGalleryAsync(gallery.Id, storage, lifetime.Token);
            if (active == gallery.Id) { filter = new(); selection.Clear(); RebuildSelectionRanks(); }
            await ReloadAsync();
            await preferences.SetActiveGalleryAsync(active, lifetime.Token);
        }, danger: true);

        var body = Column(10, title, InsetGroup(52, "SurfaceBrush", rename, folders), InsetGroup(0, "SurfaceBrush", delete));
        body.Margin = new Thickness(16, 0, 16, 16);
        sheet = ShowSheet<bool>(body);

        Button MakeRow(string label, string icon, Func<Task> action, bool danger = false)
        {
            var ink = danger ? AppleRed : null;
            var row = new Grid { ColumnDefinitions = new("24,*"), ColumnSpacing = 12, Children = { Icon(icon, 19, ink) } };
            var caption = Text(label, 15.5, danger, ink);
            Grid.SetColumn(caption, 1); row.Children.Add(caption);
            var button = MobileMotion.RowButton(Button(label, () => { sheet?.Close(); _ = RunAsync(action); }));
            button.Content = row;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(16, 0);
            button.MinHeight = 52;
            button.CornerRadius = new(0);
            return button;
        }
    }

    private async Task ManageFoldersAsync(string galleryId)
    {
        if (galleries.FirstOrDefault(item => item.Id == galleryId) is not { } gallery) return;
        var body = Sheet("管理文件夹");
        var dialog = ShowSheet<bool>(Scroll(body));
        if (gallery.Folders.Length == 0) body.Children.Add(MutedText("尚未绑定文件夹"));
        foreach (var folder in gallery.Folders)
        {
            var path = MutedText(folder.RootUriOrPath, 11);
            path.TextWrapping = TextWrapping.Wrap;
            var labels = Column(3, Text(folder.DisplayName, 14, true), path);
            labels.VerticalAlignment = VerticalAlignment.Center;
            var row = new Grid { ColumnDefinitions = new("*,44"), ColumnSpacing = 10, Children = { labels } };
            var remove = MobileMotion.ChromeButton(Button("移除文件夹 " + folder.DisplayName, () => _ = RunAsync(async () =>
            {
                if (!await ConfirmAsync("移除文件夹", $"停止在图库中显示“{folder.DisplayName}”内的照片？", "移除")) return;
                await catalog.RemoveFolderAsync(gallery.Id, folder.RootUriOrPath, storage, lifetime.Token);
                dialog.Close();
                await ReloadAsync();
                await ManageFoldersAsync(gallery.Id);
            }), "minus-circle"));
            remove.Width = remove.Height = remove.MinHeight = 44;
            remove.CornerRadius = new(22);
            remove.Background = Brushes.Transparent;
            remove.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(remove, 1); row.Children.Add(remove);
            body.Children.Add(Card(row, radius: 14, padding: new Thickness(14, 10)));
        }
        var addFolder = Button("添加文件夹", () => _ = RunAsync(async () =>
        {
            dialog.Close();
            await AddFolderAsync(galleryId);
            if (CurrentGallery?.ExternalVolume is null) await ManageFoldersAsync(galleryId);
        }), "folder-plus", "添加文件夹", true);
        addFolder.HorizontalAlignment = HorizontalAlignment.Stretch;
        body.Children.Add(addFolder);
        await dialog.Result;
    }

    private async Task<string?> AskNameAsync(string title, string value, string label)
    {
        var input = new TextBox { Text = value, MinHeight = 44, MaxLength = 80, CornerRadius = new(11) };
        AutomationProperties.SetName(input, title);
        var heading = Text(title, 17, true);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        var error = Text("", 12, ink: AppleRed);
        error.HorizontalAlignment = HorizontalAlignment.Center;
        error.IsVisible = false;
        var body = Column(12, heading, input, error);
        body.Margin = new Thickness(20, 18, 20, 16);
        var dialog = ShowSheet<string>(body, bottom: false);
        var cancel = MobileMotion.SurfaceButton(Button("取消", () => dialog.Close()));
        var save = MobileMotion.SurfaceButton(Button(label, Submit, primary: true));
        cancel.HorizontalAlignment = save.HorizontalAlignment = HorizontalAlignment.Stretch;
        cancel.MinHeight = save.MinHeight = 44;
        cancel.CornerRadius = save.CornerRadius = new(12);
        Token(cancel, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
        var actions = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 10, Margin = new Thickness(0, 4, 0, 0) };
        actions.Children.Add(cancel);
        Grid.SetColumn(save, 1); actions.Children.Add(save);
        body.Children.Add(actions);
        input.KeyDown += (_, e) => { if (e.Key == global::Avalonia.Input.Key.Enter) { e.Handled = true; Submit(); } };
        return await dialog.Result;

        void Submit()
        {
            if (input.Text?.Trim() is { Length: > 0 } name) dialog.Close(name);
            else { error.Text = "请输入名称。"; error.IsVisible = true; }
        }
    }

    private Task<bool> ConfirmAsync(string title, string explanation, string label) =>
        Dialogs.ConfirmAsync(title, explanation, label, lifetime.Token);

    private async Task OpenOrderingAsync()
    {
        var sheet = new MobilePhotoOrderingSheet(ordering, MobileGalleryOrdering.DefaultOptions, allowFolderGroup: true);
        var dialog = ShowSheet<PhotoListOptions>(sheet);
        sheet.Applied += options => dialog.Close(options);
        sheet.Cancelled += () => dialog.Close();
        if (await dialog.Result is { } next)
            await ApplyOrderingAsync(next);
    }

    private async Task OpenFiltersAsync()
    {
        var sheet = new MobileGalleryFilterSheet(filter, ordering, CameraBrands());
        var dialog = ShowSheet<MobileGalleryFilterSheet.Result>(sheet);
        sheet.Applied += options => dialog.Close(options);
        sheet.Cancelled += () => dialog.Close();
        void UpdateBrands(bool finished) => sheet.SetCameraBrands(CameraBrands(), finished);
        MetadataIndexUpdated += UpdateBrands;
        try
        {
            _ = RunAsync(IndexMetadataAsync);
            if (await dialog.Result is { } result) await ApplyFilterAsync(result.Filter, result.Ordering);
        }
        finally { MetadataIndexUpdated -= UpdateBrands; }
    }

    private async Task OpenCopyAsync() => await OpenCopyAsync(LaunchContext(selection.ToArray()));

    private async Task OpenCopyAsync(MobileStudioLaunchContext context)
    {
        if (CurrentGallery is not { ExternalVolume: not null } gallery) return;
        if (!online) { ShowToast("请重新连接外置存储后拷回。", true); return; }
        var sheet = new MobileExternalCopySheet(galleries, gallery.Name, context.Entries.Count, copier, inventory, context.Entries, state, lifetime.Token);
        var dialog = ShowSheet<MobileExternalCopyResult>(Scroll(sheet), canDismiss: () => !sheet.IsCopying, handleBack: sheet.TryCancelCopy);
        sheet.Closed += result => dialog.Close(result);
        try
        {
            if (await dialog.Result is not { } result) return;
            ShowToast($"已拷回 {result.Copied} 张，跳过 {result.Skipped} 张");
            if (result.Gallery is not null) await ReloadAsync();
        }
        finally
        {
            sheet.Dispose();
            await sheet.PendingCopy;
        }
    }

    internal Task OpenSmartAsync(string? tag) => SwitchGalleryAsync(tag is null ? Favorites : TagPrefix + tag);
}
