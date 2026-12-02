using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly PhotoGalleryCatalog galleryCatalog;
    private readonly NativeSelect gallerySelect = new() { Width = 185, PlaceholderText = "选择图库…" };
    private readonly TextBlock galleryStatus = new() { FontSize = 12, Foreground = StudioTheme.InkMuted,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = global::Avalonia.Media.TextTrimming.CharacterEllipsis };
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
    private Control galleryToolbar = null!;
    private Button galleryEdit = null!;
    private Button galleryReturn = null!;
    private bool galleryMode = true;
    private bool ShowingGalleryFiles => galleryMode || activeGallery is not null;
    private bool updatingGallerySelect;
    private bool openingGalleryPhotos;
    private bool galleryNameOpen;
    private bool enteredEditor;
    private readonly Dictionary<string, string> renamedOriginals = new(StringComparer.Ordinal);
    private string? OriginalPath(WMWorkspaceMedia item) => renamedOriginals.TryGetValue(item.Id, out var path) ? path :
        Path.IsPathFullyQualified(item.OriginalReference) ? item.OriginalReference : null;

    private Control CreateGalleryPane()
    {
        galleryOverview.Content = galleryCards;
        mediaPane.AddBrowserOverview(galleryOverview);
        AutomationProperties.SetName(gallerySelect, "图库");
        gallerySelect.SelectionChanged += async (_, _) =>
        {
            if (!updatingGallerySelect && gallerySelect.SelectedItem is PhotoGallery selected)
                await RunAsync(() => OpenGalleryAsync(selected));
        };
        var add = ToolbarCommand("plus", "新建图库", CreateGalleryAsync);
        var sources = ToolbarCommand("folders", "管理图库", () => Task.CompletedTask);
        sources.ContextMenu = new ContextMenu { Placement = PlacementMode.BottomEdgeAlignedLeft };
        sources.Click += (_, _) =>
        {
            if (activeGallery is not { } gallery) return;
            var menu = sources.ContextMenu;
            menu.Items.Clear();
            menu.Items.Add(MoreCommand("添加文件夹…", "folder-open", () => AddGalleryFoldersAsync(gallery)));
            var remove = MoreCommand("移除来源文件夹", "folder");
            foreach (var folder in gallery.Folders)
                remove.Items.Add(MoreCommand(folder, "folder", () => ChangeGalleryAsync(gallery.Id, g =>
                    g with { Folders = g.Folders.Except([folder], PhotoGalleryCatalog.Paths).ToArray() })));
            remove.IsEnabled = gallery.Folders.Length > 0;
            menu.Items.Add(remove);
            menu.Items.Add(new Separator());
            menu.Items.Add(MoreCommand("重命名图库…", "pencil", () => RenameGalleryAsync(gallery)));
            menu.Items.Add(MoreCommand("删除图库…", "trash", () => DeleteGalleryAsync(gallery)));
            menu.Open(sources);
        };
        var refresh = ToolbarCommand("arrows-clockwise", "刷新", () => ReloadGalleryAsync());
        galleryEdit = ToolbarCommand("frame-corners", "水印编辑", () => EditGalleryPhotosAsync(SelectedGalleryPaths()), primary: true);
        gallerySelect.PropertyChanged += (_, e) =>
        {
            if (e.Property == NativeSelect.SelectedItemProperty)
                sources.IsEnabled = refresh.IsEnabled = gallerySelect.SelectedItem is PhotoGallery;
        };
        sources.IsEnabled = refresh.IsEnabled = galleryEdit.IsEnabled = false;
        var toolbar = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 12, Margin = new Thickness(14, 8) };
        toolbar.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6,
            Children = { gallerySelect, add, sources, refresh } });
        toolbar.Children.Add(At(galleryStatus, 1));
        toolbar.Children.Add(At(galleryEdit, 2));
        galleryToolbar = toolbar;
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
        var pane = new Grid { RowDefinitions = new("Auto,*") };
        pane.Children.Add(toolbar);
        Grid.SetRow(mediaPane, 1);
        pane.Children.Add(mediaPane);
        return pane;
    }

    private void SetGalleryOptions(PhotoGallery[] options, string? selected)
    {
        updatingGallerySelect = true;
        try
        {
            galleries = options;
            activeGallery = galleries.FirstOrDefault(g => g.Id == selected);
            gallerySelect.ItemsSource = galleries;
            gallerySelect.SelectedItem = activeGallery;
            galleryOverview.IsVisible = galleryMode && activeGallery is null && options.Length > 0;
            if (galleryOverview.IsVisible) BuildGalleryCards();
        }
        finally { updatingGallerySelect = false; }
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
                if (last is null || snapshot.Files.Length != last.Files.Length)
                {
                    galleryFiles = snapshot.Files;
                    PresentGalleryFiles();
                }
                last = snapshot;
            }
            var found = galleryFiles.Select(f => f.Path).ToHashSet(PhotoGalleryCatalog.Paths);
            var previousCount = checkedPaths.Count;
            checkedPaths.IntersectWith(found);
            var lostCurrent = currentPath is not null && !found.Contains(currentPath);
            if (lostCurrent) currentPath = null;
            if (lostCurrent || checkedPaths.Count != previousCount) PresentGalleryFiles();
            galleryEdit.IsEnabled = currentPath is not null || checkedPaths.Count != 0;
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
            galleryRows = galleryFiles.Select(file => file.Row).ToArray();
            indexedGalleryFiles = galleryFiles.ToDictionary(f => f.Path, PhotoGalleryCatalog.Paths);
            presentedFiles = galleryFiles;
        }
        var marked = host.Controller.State.Media.Where(m => MatchesGalleryVersion(m) && host.Controller.GetMediaTemplateId(m.Id) is not null)
            .Select(OriginalPath).OfType<string>().ToHashSet(PhotoGalleryCatalog.Paths);
        mediaPane.SetEmptyMessage(activeGallery is null ? "选择图库" : "图库中还没有图片",
            activeGallery is null ? "从上方打开已有图库，或新建图库。" : "导入图片，或在「管理图库」中添加文件夹。");
        mediaPane.PresentGallery(galleryRows, currentPath, LoadGalleryThumbnailAsync, marked.Contains, checkedPaths);
        galleryEdit.IsEnabled = currentPath is not null || checkedPaths.Count > 0;
        removeMedia.IsEnabled = checkedPaths.Count > 0;
    }

    private async Task<NativePreviewBitmapCache.Lease?> LoadGalleryThumbnailAsync(DesktopAssetRow row, CancellationToken token)
    {
        await thumbnailSlots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                return galleryThumbnails.AcquireThumbnail(row.ThumbnailKey!, () => File.OpenRead(row.Id), 160);
            }, token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
        { return null; }
        finally { thumbnailSlots.Release(); }
    }

    private async Task<string?> AskGalleryNameAsync(string title, string initial)
    {
        if (galleryNameOpen) return null;
        galleryNameOpen = true;
        try { return await NativeDialogs.ShowInHostAsync<string>(this, ModalOverlayHost, applicationContent,
            (owner, background) => new GalleryNameDialog(owner, background, title, initial)); }
        finally { galleryNameOpen = false; }
    }

    private async Task CreateGalleryAsync()
    {
        if (await AskGalleryNameAsync("新建图库", "") is not { } name) return;
        var gallery = PhotoGallery.Create(name);
        var options = await galleryCatalog.UpdateAsync(all => [.. all, gallery]);
        SetGalleryOptions(options, activeGallery?.Id);
        await OpenGalleryAsync(gallery);
    }

    private async Task RenameGalleryAsync(PhotoGallery gallery)
    {
        if (await AskGalleryNameAsync("重命名图库", gallery.Name) is { } name)
            await ChangeGalleryAsync(gallery.Id, g => g with { Name = name });
    }

    private async Task DeleteGalleryAsync(PhotoGallery gallery)
    {
        if (!await ConfirmAsync("删除图库", $"删除「{gallery.Name}」的图库配置？原始图片会保留。", warning: true)) return;
        var options = await galleryCatalog.UpdateAsync(all => all.Where(g => g.Id != gallery.Id).ToArray());
        galleryLoad?.Cancel();
        SetGalleryOptions(options, null);
        galleryFiles = []; currentPath = null; checkedPaths.Clear(); galleryStatus.Text = "";
        PresentGalleryFiles();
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
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "添加来源文件夹", AllowMultiple = true });
        try
        {
            var paths = picked.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
            if (paths.Length > 0) await ChangeGalleryAsync(gallery.Id, g => g with { Folders = PhotoGalleryCatalog.Include(g.Folders, paths) });
        }
        finally { NativePhotoPicker.ReleaseStorageItems(picked); }
    }

    private PhotoGallery? ImportDestination() => activeGallery ?? galleries.FirstOrDefault();

    private async Task ImportIntoGalleryAsync(PhotoGallery gallery, IReadOnlyList<IWMPhotoImportSource> sources)
    {
        var options = await galleryCatalog.ImportAsync(gallery.Id, sources);
        if (closed || closing) return;
        SetGalleryOptions(options, activeGallery?.Id ?? gallery.Id);
        if (activeGallery?.Id == gallery.Id) await ReloadGalleryAsync();
    }

    private async Task ImportIntoEditorAsync(IReadOnlyList<IWMPhotoImportSource> sources)
    {
        var gallery = ImportDestination();
        var paths = sources.Select(s => s.LocalPath).OfType<string>().Where(GalleryFileLoader.IsPhoto).ToArray();
        await host.Controller.ImportMediaAsync(sources);
        if (gallery is not null && paths.Length > 0 && !closed && !closing)
            await ChangeGalleryAsync(gallery.Id, g => PhotoGalleryCatalog.AddFiles(g, paths));
    }

    private async Task PasteGalleryFilesAsync()
    {
        if (Clipboard is null || ImportDestination() is not { } gallery) return;
        var items = await Clipboard.TryGetFilesAsync();
        if (items is not { Length: > 0 }) { ShowToast("剪贴板中没有图片文件。"); return; }
        await using var selection = new WMNativePhotoSelection(NativePhotoPicker.FromDroppedItems(items));
        if (selection.Sources.Count > 0) await ImportIntoGalleryAsync(gallery, selection.Sources);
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
