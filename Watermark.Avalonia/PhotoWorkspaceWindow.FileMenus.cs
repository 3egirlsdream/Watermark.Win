using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Watermark.Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    internal Action<string> MoveOriginalToTrash { get; init; } = GalleryFileActions.Trash;

    private string[] SelectedEditPaths()
    {
        var selectedRows = mediaPane.SelectedVisibleRows.Where(r => !r.IsSubAlbum).ToArray();
        if (selectedRows.Length > 0)
            return selectedRows.Select(r => ResolvePrimaryPhotoPath(r.Id)).Distinct(PhotoGalleryCatalog.Paths).ToArray();
        if (currentPath is not null && mediaPane.InFilter(currentPath) && FindVisibleRow(currentPath) is { IsSubAlbum: false })
            return [ResolvePrimaryPhotoPath(currentPath)];
        return SelectedGalleryPaths();
    }

    private IReadOnlyList<Control> CreateGalleryCommands(string path)
    {
        if (activeTab is not { } tab || !CanUseAssetCommands(host.Controller.State) || openingGalleryPhotos) return [];
        if (FindVisibleRow(path) is { IsSubAlbum: true, MergeGroup: { } subGroup })
            return CreateSubAlbumCommands(subGroup, tab);
        if (galleryMode && !PhotoGalleryCatalog.Paths.Equals(currentPath, path))
        {
            currentPath = path;
            PresentGalleryFiles();
        }
        var rowMembers = ExpandRowMemberPaths(path);
        var isRowChecked = rowMembers.All(checkedPaths.Contains);
        var paths = isRowChecked
            ? rowMembers.Concat(checkedPaths.Where(p => mediaPane.InFilter(p) && !rowMembers.Contains(p, PhotoGalleryCatalog.Paths))).ToArray()
            : rowMembers;
        var primaryPath = ResolvePrimaryPhotoPath(path);
        var editPaths = isRowChecked
            ? new[] { primaryPath }.Concat(mediaPane.SelectedVisibleRows.Where(r => !r.IsSubAlbum).Select(r => ResolvePrimaryPhotoPath(r.Id))).Distinct(PhotoGalleryCatalog.Paths).ToArray()
            : [primaryPath];
        bool Current() => ShowingGalleryFiles && activeTab == tab && !closing && !closed;
        if (ExternalOffline)
        {
            var edit = MoreCommand("水印编辑", "magic-wand");
            edit.IsEnabled = false;
            return [edit];
        }
        var removalPaths = RemovalTargets(path);
        Task RemoveFromGallery() => Current() ? RemoveGalleryFilesAsync(removalPaths) : Task.CompletedTask;
        var menu = new List<Control>();
        if (!IsExternal)
        {
            menu.Add(FileQuickActions(paths, removalPaths, tab.Kind switch
            {
                GalleryTabKind.Favorites => "取消收藏",
                GalleryTabKind.Tag => $"移除「{tab.Name}」标签",
                _ => "从当前图库移除，保留原始文件"
            }, RemoveFromGallery));
            menu.Add(new Separator());
        }
        var targets = paths.Where(indexedGalleryFiles.ContainsKey).Select(p => (indexedGalleryFiles[p], (WMWorkspaceMedia?)null)).ToArray();
        if (targets.Length > 0)
        {
            menu.AddRange(OrganizationCommands(targets, Current, primaryPath));
            menu.Add(new Separator());
        }
        if (galleryMode)
        {
            menu.Add(MoreCommand("照片调色…", "sliders-horizontal", () => Current() ? OpenImageToolAsync(true, primaryPath) : Task.CompletedTask));
            menu.Add(GalleryLutMenu(primaryPath, Current));
        }
        menu.Add(MoreCommand("水印编辑", "magic-wand", () => Current() ? EditGalleryPhotosAsync(editPaths) : Task.CompletedTask));
        var expected = host.Controller.State;
        var (watermarkPaths, checkedCount) = WatermarkTargets(primaryPath);
        var imported = expected.Media.Where(MatchesGalleryVersion).ToLookup(m => OriginalPath(m)!, PhotoGalleryCatalog.Paths);
        var mediaIds = watermarkPaths.Select(p => imported[p].FirstOrDefault()?.Id).ToArray();
        var selection = checkedCount > 0 ? checkedPaths.ToArray() : checkedPaths.Append(primaryPath).ToArray();
        var media = imported[primaryPath].FirstOrDefault();
        MenuItem? removeWatermark = null;
        if (media is not null && CanRemoveWatermark(media))
        {
            removeWatermark = MoreCommand("移除水印", "x", () => CanRemoveWatermark(media)
                ? SetAssetWatermarkAsync(expected, [media.Id], null) : Task.CompletedTask);
            AutomationProperties.SetAutomationId(removeWatermark, "desktop-media-remove-watermark");
        }
        menu.Add(BuildWatermarkMenu(expected, mediaIds[0] ?? watermarkPaths[0], mediaIds, checkedCount,
            template => Current() && IsWorkspaceContextCurrent(expected)
                ? EditGalleryPhotosAsync(watermarkPaths, ids => SetAssetWatermarkAsync(expected, ids, template), selection)
                : Task.CompletedTask, removeWatermark));
        menu.Add(BuildCollageMenu(expected, mediaIds[0] ?? watermarkPaths[0], watermarkPaths, checkedCount,
            template => Current() && IsWorkspaceContextCurrent(expected)
                ? OpenCollageDesignerAsync(template, use: true, initialPhotoPaths: watermarkPaths, fromGallery: galleryMode)
                : Task.CompletedTask));
        if (galleryMode && ImageToolPaths(false, primaryPath).Length >= 2)
            menu.Add(MoreCommand("合成星轨…", "moon-stars", () => Current() ? OpenImageToolAsync(false, primaryPath) : Task.CompletedTask));
        var compare = CreatePhotoComparisonCommand(checkedPaths.Contains(primaryPath));
        if (compare.IsEnabled) menu.Add(compare);
        menu.Add(new Separator());
        MenuItem? gallerySource = activeGallery is not null && galleryMode && paths.Length == 1 && indexedGalleryFiles.TryGetValue(primaryPath, out var file)
            ? MoreCommand("查看图库来源…", "folders", () => Current() ? ManageGalleriesAsync(file) : Task.CompletedTask)
            : null;
        menu.AddRange(CreateFileCommands(paths, Current, gallerySource));
        if (!IsExternal && CreateTrashCommand(removalPaths, _ => Current()) is { } trash)
        {
            menu.Add(new Separator());
            menu.Add(trash);
        }
        return menu;

        bool CanRemoveWatermark(WMWorkspaceMedia target) =>
            Current() && IsWorkspaceContextCurrent(expected) && !ExternalOffline && imageTool is null && !openingGalleryPhotos
            && MatchesGalleryVersion(target) && CanStartAssetWatermarkChange(host.Controller.State, target.Id)
            && host.Controller.GetMediaTemplateId(target.Id) is not null;
    }

    private IReadOnlyList<Control> CreateSubAlbumCommands(PhotoMergeGroup subGroup, GalleryTab tab)
    {
        bool Current() => ShowingGalleryFiles && activeTab == tab && !closing && !closed;
        var allChecked = subGroup.MemberPaths.All(checkedPaths.Contains);
        var menu = new List<Control>
        {
            MoreCommand($"打开{subGroup.ReasonLabel}子相册（{subGroup.MemberPaths.Length} 个文件）", "folder-open", () =>
            {
                if (Current()) EnterSubAlbum(subGroup);
                return Task.CompletedTask;
            }),
            MoreCommand(allChecked ? "取消勾选子相册内所有照片" : "勾选子相册内所有照片", allChecked ? "x" : "check-square",
                () => Current() ? ToggleAssetAsync(subGroup.GroupId) : Task.CompletedTask)
        };
        if (!IsExternal)
        {
            menu.Add(new Separator());
            menu.Add(MoreCommand("移出图库（保留原图）", "minus-square",
                () => Current() ? RemoveGalleryFilesAsync(subGroup.MemberPaths) : Task.CompletedTask));
            if (CreateTrashCommand(subGroup.MemberPaths, _ => Current()) is { } trash)
                menu.Add(trash);
        }
        return menu;
    }

    private IEnumerable<Control> CreateFileCommands(string[] paths, Func<bool> current, MenuItem? gallerySource = null)
    {
        var path = paths[0];
        var single = paths.Length == 1;
        yield return MoreCommand(OperatingSystem.IsMacOS() ? "在访达中显示" : "在文件资源管理器中显示", "folder-open",
            () => { GalleryFileActions.Reveal(path); return Task.CompletedTask; });
        yield return MoreCommand("详细信息", "info", () => ShowFileMetadataAsync(path));
        if (single)
        {
            var openDefault = MoreCommand("用默认应用打开", "arrow-square-out", () => { GalleryFileActions.Open(path); return Task.CompletedTask; });
            if (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
            {
                var openWith = MoreCommand("打开方式", "arrow-square-out");
                AutomationProperties.SetAutomationId(openWith, "desktop-media-open-with");
                openWith.Items.Add(openDefault);
                openWith.Items.Add(MoreCommand("选择其他应用…", "app-window", () =>
                { GalleryFileActions.OpenWith(path, TryGetPlatformHandle()?.Handle ?? 0); return Task.CompletedTask; }));
                yield return openWith;
            }
            else
                yield return openDefault;
        }
        var fileActions = MoreCommand("文件操作", "folder");
        AutomationProperties.SetAutomationId(fileActions, "desktop-media-file-actions");
        var hasTopGroup = false;
        if (single && CanEditPhotoMetadata(path))
        {
            fileActions.Items.Add(MoreCommand("编辑照片元数据…", "note-pencil",
                () => current() ? EditPhotoMetadataAsync(path) : Task.CompletedTask));
            hasTopGroup = true;
        }
        if (paths.Any(GalleryImageCompression.Supports))
        {
            fileActions.Items.Add(MoreCommand("压缩图片…", "corners-in", () => CompressOriginalsAsync(paths, current)));
            hasTopGroup = true;
        }
        if (hasTopGroup) fileActions.Items.Add(new Separator());
        if (!paths.Any(ProtectedFile))
        {
            fileActions.Items.Add(MoreCommand("移动到文件夹…", "tray-arrow-down", () => MoveOriginalsAsync(paths)));
            fileActions.Items.Add(MoreCommand("制作副本", "plus-square", () => DuplicateOriginalsAsync(paths)));
        }
        fileActions.Items.Add(MoreCommand("复制文件路径", "paperclip", async () =>
        {
            if (Clipboard is { } clipboard) await clipboard.SetTextAsync(string.Join(Environment.NewLine, paths));
        }));
        if (gallerySource is not null) fileActions.Items.Add(gallerySource);
        yield return fileActions;
    }

    private string[] RemovalTargets(string contextId)
    {
        var selected = mediaPane.SelectedVisibleRows
            .SelectMany(row => row.MemberPaths)
            .Distinct(PhotoGalleryCatalog.Paths)
            .ToArray();
        return selected.Length > 1 ? selected : ExpandRowMemberPaths(contextId);
    }

    private MenuItem FileQuickActions(string[] paths, string?[] removalPaths, string removeTip, Func<Task> remove, bool canRemove = true)
    {
        var multiple = removalPaths.Length > 1;
        var bar = new Grid { ColumnDefinitions = new("*,*,*,*"), ColumnSpacing = 4, MinWidth = multiple ? 236 : 228 };
        Add("快速查看", "快速查看 (Space)", "eye", () => { OpenQuickLookForPhoto(paths[0]); return Task.CompletedTask; }, paths.Length == 1);
        Add("复制", "复制文件到剪贴板", "copy", () => CopyOriginalFilesAsync(paths), paths.Length > 0);
        Add("重命名", "重命名文件", "pencil", () => RenameOriginalAsync(paths[0]), paths.Length == 1 && !ProtectedFile(paths[0]));
        Add(multiple ? "全部移除" : "移除", removeTip, "minus-square", remove, canRemove);
        return new MenuItem
        {
            Focusable = false, HorizontalAlignment = HorizontalAlignment.Stretch,
            Template = new FuncControlTemplate<MenuItem>((_, _) => new Border { Padding = new Thickness(4, 4, 4, 4), Child = bar })
        };

        void Add(string title, string tip, string icon, Func<Task> run, bool enabled = true)
        {
            var glyph = new PhosphorIcon(icon) { Width = 15, Height = 15, HorizontalAlignment = HorizontalAlignment.Center };
            var caption = new TextBlock { Text = title, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
            var button = new Button
            {
                Height = 44, MinHeight = 44, MinWidth = 0, Padding = new Thickness(4, 0),
                CornerRadius = new CornerRadius(7), Classes = { "ghost" }, IsEnabled = enabled,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
                Content = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children = { glyph, caption } }
            };
            AutomationProperties.SetName(button, title);
            ToolTip.SetTip(button, tip);
            button.Click += async (_, e) => { e.Handled = true; mediaPane.CloseMenus(); await RunAsync(run); };
            Grid.SetColumn(button, bar.Children.Count);
            bar.Children.Add(button);
        }
    }

    private MenuItem? CreateTrashCommand(string?[] removalPaths, Func<string, bool> current)
    {
        bool CanTrash(string path) => (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            && current(path) && CanUseAssetCommands(host.Controller.State) && Path.IsPathFullyQualified(path) && !ProtectedFile(path);
        var originals = removalPaths.OfType<string>().Distinct(PhotoGalleryCatalog.Paths).ToArray();
        if (originals.Length == 0 || removalPaths.Contains(null) || !originals.All(CanTrash)) return null;
        var label = removalPaths.Length > 1
            ? $"移到{GalleryFileActions.TrashName}（{originals.Length} 项）"
            : $"移到{GalleryFileActions.TrashName}";
        var item = MoreCommand(label, new PhosphorIcon("trash") { Width = 15, Height = 15 },
            () => TrashOriginalsAsync(originals, CanTrash));
        item.Classes.Add("menu-danger");
        AutomationProperties.SetAutomationId(item, "desktop-media-trash");
        ToolTip.SetTip(item, $"将原始文件移到{GalleryFileActions.TrashName}");
        return item;
    }

    private async Task TrashOriginalsAsync(string[] paths, Func<string, bool> canTrash)
    {
        if (!paths.All(canTrash)) return;
        var target = GalleryFileActions.TrashName;
        var files = paths.Length == 1 ? $"原始文件「{Path.GetFileName(paths[0])}」" : $"选中的 {paths.Length} 个原始文件";
        if (!await ConfirmAsync($"移到{target}", $"将{files}移到{target}？", warning: true) || !paths.All(canTrash)) return;
        await TrashOriginalsConfirmedAsync(paths, canTrash);
    }

    private async Task TrashOriginalsConfirmedAsync(string[] paths, Func<string, bool> canTrash)
    {
        if (!paths.All(canTrash)) return;
        var target = GalleryFileActions.TrashName;
        details.CommitNotes();
        var recycled = new HashSet<string>(PhotoGalleryCatalog.Paths);
        var failures = new List<string>();
        try
        {
            foreach (var path in paths)
            {
                if (!canTrash(path)) break;
                try { await Task.Run(() => MoveOriginalToTrash(path)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
                {
                    failures.Add($"「{Path.GetFileName(path)}」未能移到{target}。{e.Message}");
                    continue;
                }
                recycled.Add(path);
            }
        }
        finally
        {
            if (recycled.Count > 0) await ForgetRecycledOriginalsAsync(recycled);
        }
        if (failures.Count > 0)
            throw new IOException(paths.Length == 1 ? failures[0] : $"已移到{target} {recycled.Count} 个，失败 {failures.Count} 个。{failures[0]}");
    }

    private async Task ForgetRecycledOriginalsAsync(HashSet<string> recycled)
    {
        UpdateBrowser(b => b.RemoveNotes(recycled));
        try
        {
            var options = await galleryCatalog.UpdateAsync(all => all.Select(g => g with
            {
                Files = g.Files.Where(p => !recycled.Contains(p)).ToArray(),
                AddedOrder = g.AddedOrder?.Where(p => !recycled.Contains(p)).ToArray(),
                Excluded = g.Excluded.Where(p => !recycled.Contains(p)).ToArray()
            }).ToArray());
            if (closed || closing) return;
            details.SetKnownTags(browser.TagLibrary);
            SetGalleryOptions(options, activeTab);
        }
        finally { if (!closed && !closing) await ReloadGalleryAsync(); }
    }

    private async Task MoveOriginalsAsync(string[] paths)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "移动到文件夹" });
        string? destination;
        try { destination = folders.FirstOrDefault()?.TryGetLocalPath(); }
        finally { NativePhotoPicker.ReleaseStorageItems(folders); }
        if (destination is null || paths.Any(ProtectedFile) || ProtectedFile(destination)) return;
        try
        {
            foreach (var path in paths)
            {
                var target = Path.Combine(destination, Path.GetFileName(path));
                if (!PhotoGalleryCatalog.Paths.Equals(path, target)) await MoveOriginalAsync(path, target);
            }
        }
        finally { await ReloadGalleryAsync(); }
    }

    private async Task CopyOriginalFilesAsync(string[] paths)
    {
        if (Clipboard is not { } clipboard) return;
        var transfer = new FileClipboardTransfer();
        try
        {
            foreach (var path in paths)
            {
                var file = await StorageProvider.TryGetFileFromPathAsync(path) ?? throw new FileNotFoundException("找不到图片", path);
                transfer.Add(file);
            }
            await clipboard.SetDataAsync(transfer);
        }
        catch { transfer.Dispose(); throw; }
    }

    private sealed class FileClipboardTransfer : IAsyncDataTransfer
    {
        private readonly DataTransfer transfer = new();
        private readonly List<IStorageFile> files = [];
        public IReadOnlyList<DataFormat> Formats => transfer.Formats;
        public IReadOnlyList<IAsyncDataTransferItem> Items => ((IAsyncDataTransfer)transfer).Items;

        public void Add(IStorageFile file)
        {
            files.Add(file);
            transfer.Add(DataTransferItem.CreateFile(file));
        }

        public void Dispose()
        {
            ((IDisposable)transfer).Dispose();
            NativePhotoPicker.ReleaseStorageItems(files);
            files.Clear();
        }
    }

    private async Task RemoveGalleryFilesAsync(string[] paths, bool allowExternalExclusion = false)
    {
        if ((IsExternal && !allowExternalExclusion) || paths.Length == 0) return;
        if (activeGallery is { } gallery)
            await ChangeGalleryAsync(gallery.Id, g => PhotoGalleryCatalog.RemoveFiles(g, paths));
        else if (activeTab is { } tab)
        {
            var marked = paths.Where(p => browser.Notes.ContainsKey(NoteKey(p))).ToDictionary(p => p, p => browser.Notes[NoteKey(p)], PhotoGalleryCatalog.Paths);
            EditPhotoNotes(marked, n => tab.Kind == GalleryTabKind.Favorites ? n with { Favorite = false } : n.SetTag(tab.Id, false));
        }
    }

    private async Task RenameOriginalAsync(string path)
    {
        if (ProtectedFile(path)) return;
        if (await AskGalleryNameAsync("重命名文件", Path.GetFileName(path)) is not { } name) return;
        var target = GalleryFileActions.RenamedPath(path, name);
        if (string.Equals(target, path, StringComparison.Ordinal)) return;
        await MoveOriginalAsync(path, target);
        await ReloadGalleryAsync();
    }

    private async Task MoveOriginalAsync(string path, string target)
    {
        if (ProtectedFile(path) || ProtectedFile(target)) return;
        details.CommitNotes();
        var affected = host.Controller.State.Media.Where(m => PhotoGalleryCatalog.Paths.Equals(OriginalPath(m), path)).ToArray();
        var options = await Task.Run(() => galleryCatalog.UpdateAsync(all => all.Select(g => PhotoGalleryCatalog.RenameFile(g, path, target)).ToArray(),
            beforeReplace: () => File.Move(path, target), rollback: () => File.Move(target, path)));
        UpdateBrowser(state => state.RemapPhotos([(path, target)], [path]));
        foreach (var item in affected) originalPathsByMediaId[item.Id] = target;
        if (PhotoGalleryCatalog.Paths.Equals(currentPath, path)) currentPath = target;
        if (checkedPaths.Remove(path)) checkedPaths.Add(target);
        SetGalleryOptions(options, activeTab);
    }

    private async Task DuplicateOriginalsAsync(string[] paths)
    {
        var gallery = activeGallery;
        if (paths.Any(ProtectedFile)) return;
        var copies = new List<string>();
        try { foreach (var path in paths) copies.Add(await Task.Run(() => GalleryFileActions.Duplicate(path))); }
        finally
        {
            if (gallery is not null && copies.Count > 0) await RegisterGalleryCopiesAsync(gallery.Id, copies);
        }
    }
    private Task RegisterGalleryCopiesAsync(string galleryId, IReadOnlyList<string> copies) =>
        ChangeGalleryAsync(galleryId, g => g with
        {
            Files = PhotoGalleryCatalog.Include(g.Files, copies.Where(path =>
                !PhotoGalleryCatalog.ContainsFolder(g, Path.GetDirectoryName(path)) ||
                (File.GetAttributes(path) & GalleryFileLoader.SkippedAttributes) != 0)),
            Excluded = g.Excluded.Except(copies, PhotoGalleryCatalog.Paths).ToArray()
        });
}
