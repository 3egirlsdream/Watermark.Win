using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly PhotoGalleryCatalog galleryCatalog;
    private readonly GalleryTabStrip galleryTabs = new();
    private Button galleryRefresh = null!;
    private readonly TextBlock galleryStatus = new() { FontSize = 12, Foreground = StudioTheme.InkMuted,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = global::Avalonia.Media.TextTrimming.CharacterEllipsis };
    private readonly TextBlock galleryMetadataStatus = new() { Text = "正在读取图片信息…", FontSize = 12, Foreground = StudioTheme.InkMuted,
        VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly NativePreviewBitmapCache galleryThumbnails = new(24L * 1024 * 1024, 300);
    private readonly SemaphoreSlim thumbnailSlots = new(3);
    private readonly HashSet<string> checkedPaths = new(PhotoGalleryCatalog.Paths);
    private PhotoGallery[] galleries = [];
    private PhotoGallery? activeGallery;
    private GalleryFile[] galleryFiles = [];
    private GalleryFile[]? presentedFiles;
    private DesktopAssetRow[] galleryRows = [];
    private Dictionary<string, GalleryFile> indexedGalleryFiles = new(PhotoGalleryCatalog.Paths);
    private readonly Dictionary<string, (long Length, long Modified)> editedFileVersions = [];
    private string? currentPath;
    private CancellationTokenSource? galleryLoad;
    private readonly WrapPanel galleryCards = new() { Margin = new Thickness(16) };
    private readonly ScrollViewer galleryOverview = new() { Background = StudioTheme.CardSurface, IsVisible = false };
    private readonly Grid galleryToolbar = new() { ColumnDefinitions = new("*,Auto,Auto,Auto,Auto"), ColumnSpacing = 6,
        Margin = new Thickness(8, 4), IsEnabled = false };
    private Button galleryImport = null!;
    private Button galleryReturn = null!;
    private bool galleryMode = true;
    private bool ShowingGalleryFiles => galleryMode || activeGallery is not null;
    private bool updatingGalleryTabs;
    private bool openingGalleryPhotos;
    private bool galleryNameOpen;
    private bool enteredEditor;
    private readonly Dictionary<string, string> originalPathsByMediaId = new(StringComparer.Ordinal);
    private string? OriginalPath(WMWorkspaceMedia item) => originalPathsByMediaId.TryGetValue(item.Id, out var path) ? path :
        Path.IsPathFullyQualified(item.OriginalReference) ? item.OriginalReference : null;

    private Control CreateGalleryPane()
    {
        galleryOverview.Content = galleryCards;
        mediaPane.AddBrowserOverview(galleryOverview);
        galleryTabs.SelectionChanged += async (_, _) =>
        {
            if (!updatingGalleryTabs && galleryTabs.SelectedItem is GalleryTab tab &&
                galleries.FirstOrDefault(g => g.Id == tab.Id) is { } gallery)
                await RunAsync(() => OpenGalleryAsync(gallery));
        };
        galleryRefresh = ToolbarCommand("arrows-clockwise", "刷新", ReloadGalleryAsync);
        galleryImport = ToolbarCommand("file-arrow-down", "导入图片", ImportAsync, primary: true);
        AutomationProperties.SetAutomationId(galleryImport, "gallery-import");
        var add = ToolbarCommand("plus", "新建图库", CreateGalleryAsync);
        add.Content = new PhosphorIcon("plus") { Width = 16, Height = 16 };
        add.MinWidth = add.Width = 30;
        add.Padding = default;
        AutomationProperties.SetAutomationId(add, "gallery-add-tab");
        ToolTip.SetTip(add, "新建图库");
        galleryRefresh.IsEnabled = galleryImport.IsEnabled = false;
        galleryToolbar.Children.Add(galleryTabs);
        galleryToolbar.Children.Add(At(new StackPanel { VerticalAlignment = VerticalAlignment.Center,
            Children = { galleryStatus, galleryMetadataStatus } }, 1));
        galleryToolbar.Children.Add(At(galleryRefresh, 2));
        galleryToolbar.Children.Add(At(galleryImport, 3));
        galleryToolbar.Children.Add(At(add, 4));
        var backgroundMenu = new ContextMenu();
        backgroundMenu.Opening += (_, e) =>
        {
            if (!galleryMode || !CanUseAssetCommands(host.Controller.State) || openingGalleryPhotos) { e.Cancel = true; return; }
            backgroundMenu.Items.Clear();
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
        Grid.SetColumnSpan(galleryToolbar, 2);
        pane.Children.Add(galleryDetailsHost);
        pane.Children.Add(galleryToolbar);
        Grid.SetRow(mediaPane, 1);
        pane.Children.Add(mediaPane);
        return pane;
    }

    private void SetGalleryOptions(PhotoGallery[] options, string? selected)
    {
        updatingGalleryTabs = true;
        try
        {
            var previous = activeGallery;
            galleries = options;
            activeGallery = galleries.FirstOrDefault(g => g.Id == selected);
            if (previous is not null && activeGallery is null)
            {
                galleryLoad?.Cancel();
                galleryFiles = [];
                currentPath = null;
                checkedPaths.Clear();
                galleryStatus.Text = "";
                ToolTip.SetTip(galleryStatus, null);
                PresentGalleryFiles();
            }
            addedIndices = (activeGallery?.AddedOrder ?? activeGallery?.Files ?? []).Distinct(PhotoGalleryCatalog.Paths)
                .Select((path,index) => (path,index)).ToDictionary(p => p.path, p => (long)p.index, PhotoGalleryCatalog.Paths);
            galleryTabs.UpdateTabs(galleries, activeGallery?.Id);
            galleryImport.IsEnabled = activeGallery is not null;
            galleryRefresh.IsEnabled = activeGallery is not null;
            galleryManager?.SetGalleries(options, galleryManager.SelectedGallery?.Id);
            galleryOverview.IsVisible = galleryMode && activeGallery is null && options.Length > 0;
            if (galleryOverview.IsVisible) BuildGalleryCards();
        }
        finally { updatingGalleryTabs = false; }
    }

    private void BuildGalleryCards()
    {
        galleryCards.Children.Clear();
        foreach (var gallery in galleries)
        {
            var name = new TextBlock { Text = gallery.Name, FontSize = 14, FontWeight = global::Avalonia.Media.FontWeight.SemiBold,
                TextTrimming = global::Avalonia.Media.TextTrimming.CharacterEllipsis };
            var caption = new TextBlock { Text = $"{gallery.Folders.Length} 个文件夹 · {gallery.Files.Length} 张导入图片",
                FontSize = 11, Foreground = StudioTheme.InkMuted };
            var text = new StackPanel { Spacing = 5, Children = { name, caption } };
            var icon = new PhosphorIcon("images", "light") { Width = 29, Height = 29, VerticalAlignment = VerticalAlignment.Center };
            var content = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, Children = { icon, At(text, 1) } };
            var card = new Button { Content = content, Width = 220, Margin = new Thickness(4), Padding = new Thickness(14, 11),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Classes = { "secondary" } };
            AutomationProperties.SetName(card, $"打开图库 {gallery.Name}");
            card.Click += async (_, _) => await RunAsync(() => OpenGalleryAsync(gallery));
            galleryCards.Children.Add(card);
        }
    }

    private async Task OpenGalleryAsync(PhotoGallery gallery)
    {
        if (openingGalleryPhotos || !galleryMode) return;
        galleryLoad?.Cancel();
        if (activeGallery?.Id != gallery.Id)
        {
            inspectedFile = null;
            enrichment?.Cancel();
            galleryFiles = [];
            checkedPaths.Clear();
            currentPath = null;
            mediaPane.Scroller.Offset = default;
            PresentGalleryFiles();
        }
        SetGalleryOptions(galleries, gallery.Id);
        await ReloadGalleryAsync();
    }

    private async Task ReloadGalleryAsync()
    {
        galleryLoad?.Cancel();
        enrichment?.Cancel();
        if (activeGallery is not { } gallery) return;
        using var load = new CancellationTokenSource();
        galleryLoad = load;
        galleryStatus.Text = "正在读取图片…";
        try
        {
            GallerySnapshot? last = null;
            await foreach (var snapshot in GalleryFileLoader.LoadAsync(gallery, load.Token))
            {
                if (load.IsCancellationRequested || closed || closing) return;
                if (!ReferenceEquals(snapshot.Files, last?.Files))
                {
                    galleryFiles = snapshot.Files;
                    PresentGalleryFiles();
                }
                last = snapshot;
            }
            await RememberGalleryOrderAsync(gallery, load.Token);
            load.Token.ThrowIfCancellationRequested();
            photoMetadata.Retain(galleryFiles.Select(f => f.Row.ThumbnailKey!).ToHashSet(StringComparer.Ordinal));
            await EnrichGalleryAsync();
            load.Token.ThrowIfCancellationRequested();
            var found = galleryFiles.Select(f => f.Path).ToHashSet(PhotoGalleryCatalog.Paths);
            var previousCount = checkedPaths.Count;
            checkedPaths.IntersectWith(found);
            var lostCurrent = currentPath is not null && !found.Contains(currentPath);
            if (lostCurrent) currentPath = null;
            if (lostCurrent || checkedPaths.Count != previousCount) PresentGalleryFiles();
            galleryStatus.Text = last?.Unavailable.Length > 0 ? $"{last.Unavailable.Length} 个来源无法读取" : "";
            ToolTip.SetTip(galleryStatus, last?.Unavailable.Length > 0 ? string.Join(Environment.NewLine, last.Unavailable.Take(20)) : null);
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested) { }
        finally { if (ReferenceEquals(galleryLoad, load)) galleryLoad = null; }
    }

    private void PresentGalleryFiles()
    {
        if (!ShowingGalleryFiles) return;
        galleryOverview.IsVisible = galleryMode && activeGallery is null && galleries.Length > 0;
        if (!ReferenceEquals(presentedFiles, galleryFiles))
        {
            galleryRows = galleryFiles.Select(file => file.Row with { Facts = FactsFor(file, photoMetadata.Cached(file)) }).ToArray();
            indexedGalleryFiles = galleryFiles.ToDictionary(f => f.Path, PhotoGalleryCatalog.Paths);
            presentedFiles = galleryFiles;
        }
        var marked = host.Controller.State.Media.Where(m => MatchesGalleryVersion(m) && host.Controller.GetMediaTemplateId(m.Id) is not null)
            .Select(OriginalPath).OfType<string>().ToHashSet(PhotoGalleryCatalog.Paths);
        mediaPane.SetEmptyMessage(activeGallery is null ? "选择图库" : "图库中还没有图片",
            activeGallery is null ? "点击图库页签，或用右上角的「＋」新建图库。" : "导入图片，或在「文件 → 管理图库」中添加文件夹。");
        mediaPane.PresentGallery(galleryRows, currentPath, LoadGalleryThumbnailAsync, marked.Contains, checkedPaths);
        removeMedia.IsEnabled = checkedPaths.Count > 0;
        SyncPhotoDetails();
    }

    private async Task<NativePreviewBitmapCache.Lease?> LoadGalleryThumbnailAsync(DesktopAssetRow row, CancellationToken token)
    {
        var edge = mediaPane.ThumbnailPixels;
        await thumbnailSlots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                return galleryThumbnails.AcquirePhotoThumbnail(row.ThumbnailKey!, () => File.OpenRead(row.Id), edge);
            }, token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
        { return null; }
        finally { thumbnailSlots.Release(); }
    }

    private async Task<string?> AskGalleryNameAsync(string title, string initial, Control? folders = null)
    {
        if (galleryNameOpen) return null;
        galleryNameOpen = true;
        try
        {
            GalleryNameDialog Create(Control background) => new(this, background, title, initial, folders);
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
        if (await AskGalleryNameAsync("新建图库", "", folders) is not { } name) return;
        var gallery = PhotoGallery.Create(name) with { Folders = folders.Paths };
        var options = await galleryCatalog.UpdateAsync(all => [.. all, gallery]);
        SetGalleryOptions(options, activeGallery?.Id);
        if (galleryManager is { IsOpen: true } manager) manager.SelectGallery(gallery.Id);
        else await OpenGalleryAsync(gallery);
    }

    private async Task RenameGalleryAsync(PhotoGallery gallery)
    {
        if (await AskGalleryNameAsync("重命名图库", gallery.Name) is { } name)
            await ChangeGalleryAsync(gallery.Id, g => g with { Name = name });
    }

    private async Task DeleteGalleryAsync(PhotoGallery gallery)
    {
        var message = $"删除「{gallery.Name}」的图库配置？原始图片会保留。";
        if (galleryManager is not { IsOpen: true } manager ||
            !await manager.ShowNestedAsync(bg => new DesktopConfirmDialog(this, bg, "删除图库", message, true))) return;
        var options = await galleryCatalog.UpdateAsync(all => all.Where(g => g.Id != gallery.Id).ToArray());
        SetGalleryOptions(options, activeGallery?.Id);
    }

    private async Task ChangeGalleryAsync(string id, Func<PhotoGallery, PhotoGallery> change)
    {
        var options = await galleryCatalog.UpdateAsync(all =>
        {
            if (!all.Any(g => g.Id == id)) throw new IOException("图库已被移除。");
            return all.Select(g => g.Id == id ? change(g) : g).ToArray();
        });
        if (closing || closed) return;
        SetGalleryOptions(options, activeGallery?.Id);
        if (activeGallery?.Id == id) await ReloadGalleryAsync();
    }

    private async Task AddGalleryFoldersAsync(PhotoGallery gallery)
    {
        var paths = await pickGalleryFolders();
        if (paths.Length > 0) await ChangeGalleryAsync(gallery.Id, g => g with { Folders = PhotoGalleryCatalog.IncludeFolders(g.Folders, paths) });
    }

    private async Task<string[]> PickGalleryFoldersAsync()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "添加来源文件夹", AllowMultiple = true });
        try
        {
            return picked.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
        }
        finally { NativePhotoPicker.ReleaseStorageItems(picked); }
    }

    private bool choosingImportGallery;

    private async Task<PhotoGallery?> ChooseImportGalleryAsync()
    {
        if (activeGallery is not null) return activeGallery;
        if (galleries.Length == 1) return galleries[0];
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
                (owner, background) => new GalleryDestinationDialog(owner, background, galleries));
        }
        finally { choosingImportGallery = false; }
    }

    private async Task ImportIntoGalleryAsync(PhotoGallery gallery, IReadOnlyList<IWMPhotoImportSource> sources, bool openFromOverview = true)
    {
        var (options, _) = await galleryCatalog.ImportAsync(gallery.Id, sources);
        if (closed || closing) return;
        SetGalleryOptions(options, activeGallery?.Id ?? (openFromOverview ? gallery.Id : null));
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
        SetGalleryOptions(options, activeGallery?.Id);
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
        if (Clipboard is null) return;
        var items = await Clipboard.TryGetFilesAsync();
        if (items is not { Length: > 0 }) { ShowToast("剪贴板中没有图片文件。"); return; }
        await using var selection = new WMNativePhotoSelection(NativePhotoPicker.FromDroppedItems(items));
        if (selection.Sources.Count > 0 && await ChooseImportGalleryAsync() is { } gallery)
            await ImportIntoGalleryAsync(gallery, selection.Sources);
    }

    private string[] SelectedGalleryPaths() => checkedPaths.Count > 0 ? checkedPaths.ToArray() :
        currentPath is null ? [] : [currentPath];

    private bool MatchesGalleryVersion(WMWorkspaceMedia media) =>
        OriginalPath(media) is { } path && indexedGalleryFiles.TryGetValue(path, out var file)
        && (!editedFileVersions.TryGetValue(media.Id, out var version) || version == (file.Length, file.Modified));

    private async Task EditGalleryPhotosAsync(string[] paths, Func<string, Task>? afterOpen = null, string[]? selection = null)
    {
        if (paths.Length == 0 || openingGalleryPhotos || !CanUseAssetCommands(host.Controller.State)) return;
        openingGalleryPhotos = true;
        galleryToolbar.IsEnabled = mediaPane.IsEnabled = false;
        try
        {
            var expected = host.Controller.State;
            var byPath = expected.Media.Where(MatchesGalleryVersion)
                .ToLookup(m => OriginalPath(m)!, PhotoGalleryCatalog.Paths);
            selection ??= paths;
            var missing = paths.Concat(selection).Distinct(PhotoGalleryCatalog.Paths).Where(p => !byPath.Contains(p)).ToArray();
            if (HasUnappliedWatermark(expected) && (missing.Length > 0 || byPath[paths[0]].FirstOrDefault()?.Id != expected.CurrentMediaId))
            {
                if (!await ConfirmAsync("切换素材", "放弃当前图片尚未应用的水印调整？", warning: true)) return;
                await appliedSession.DiscardAsync();
            }
            if (!IsWorkspaceContextCurrent(expected)) return;
            if (missing.Length > 0)
            {
                var previous = expected.Media.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
                await host.GalleryPhotos.ImportAsync(missing, expected.SessionGeneration);
                foreach (var imported in host.Controller.State.Media.Where(m => !previous.Contains(m.Id)))
                    if (OriginalPath(imported) is { } path && indexedGalleryFiles.TryGetValue(path, out var file))
                        editedFileVersions[imported.Id] = (file.Length, file.Modified);
            }
            if (!IsWorkspaceContextCurrent(expected)) return;
            var wanted = selection.ToHashSet(PhotoGalleryCatalog.Paths);
            var matches = host.Controller.State.Media.Where(MatchesGalleryVersion).ToArray();
            var targets = matches.Where(m => wanted.Contains(OriginalPath(m)!)).ToArray();
            var first = matches.FirstOrDefault(m => PhotoGalleryCatalog.Paths.Equals(OriginalPath(m), paths[0]));
            if (first is null) return;
            await host.Controller.SetMediaSelectionAsync(targets.Select(m => m.Id).ToArray(), expected.SessionGeneration);
            await SelectWorkspacePhotoAsync(first.Id);
            if (host.Controller.State.CurrentMediaId != first.Id || !IsWorkspaceContextCurrent(expected)) return;
            currentPath = paths[0];
            checkedPaths.Clear();
            checkedPaths.UnionWith(selection);
            EnterWatermarkWorkspace();
            PresentGalleryFiles();
            if (afterOpen is not null) await afterOpen(first.Id);
        }
        finally { openingGalleryPhotos = false; galleryToolbar.IsEnabled = true; if (!closed && !closing) Refresh(); }
    }
}
