using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Watermark.Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    internal Action<string> MoveOriginalToTrash { get; init; } = GalleryFileActions.Trash;

    private IReadOnlyList<Control> CreateGalleryCommands(string path)
    {
        if (activeTab is not { } tab || !CanUseAssetCommands(host.Controller.State) || openingGalleryPhotos) return [];
        if (galleryMode && !PhotoGalleryCatalog.Paths.Equals(currentPath, path))
        {
            currentPath = path;
            PresentGalleryFiles();
        }
        var paths = checkedPaths.Contains(path) ? new[] { path }.Concat(checkedPaths.Where(p => mediaPane.InFilter(p) && !PhotoGalleryCatalog.Paths.Equals(p, path))).ToArray() : [path];
        bool Current() => ShowingGalleryFiles && activeTab == tab && !closing && !closed;
        if (ExternalOffline)
        {
            var edit = MoreCommand("水印编辑", "frame-corners");
            edit.IsEnabled = false;
            return [edit];
        }
        var removalPaths = RemovalTargets(path);
        Task RemoveFromGallery() => Current() ? RemoveGalleryFilesAsync(removalPaths) : Task.CompletedTask;
        var menu = new List<Control>
        {
            FileQuickActions(paths, removalPaths, tab.Kind switch
            {
                GalleryTabKind.Favorites => "取消收藏",
                GalleryTabKind.Tag => $"移除「{tab.Name}」标签",
                _ => "从当前图库移除，保留原始文件"
            }, RemoveFromGallery, _ => Current()), new Separator(),
            CreatePhotoComparisonCommand(checkedPaths.Contains(path))
        };
        if (IsExternal) menu.RemoveRange(0, 2);
        var targets = paths.Where(indexedGalleryFiles.ContainsKey).Select(p => (indexedGalleryFiles[p], (WMWorkspaceMedia?)null)).ToArray();
        if (targets.Length > 0)
        {
            menu.AddRange(OrganizationCommands(targets, Current, path));
            menu.Add(new Separator());
        }
        if (galleryMode)
        {
            menu.Add(GalleryLutMenu(path, Current));
            var removeLut = MoreCommand("移除 LUT", "x", () => Current() && galleryMode && !ExternalOffline
                && imageTool is null && !openingGalleryPhotos && CanUseAssetCommands(host.Controller.State)
                ? RemoveGalleryLutAsync(path) : Task.CompletedTask);
            removeLut.IsEnabled = GalleryRecipe(path) is not null;
            ToolTip.SetTip(removeLut, "清除这张照片已保存的调色");
            menu.Add(removeLut);
            menu.Add(MoreCommand("照片调色…", "sliders-horizontal", () => Current() ? OpenImageToolAsync(true, path) : Task.CompletedTask));
            var stack = MoreCommand("合成星轨…", "moon-stars", () => Current() ? OpenImageToolAsync(false, path) : Task.CompletedTask);
            stack.IsEnabled = ImageToolPaths(false, path).Length >= 2;
            menu.Add(stack);
        }
        menu.Add(MoreCommand("水印编辑", "frame-corners", () => Current() ? EditGalleryPhotosAsync(paths) : Task.CompletedTask));
        var expected = host.Controller.State;
        var (watermarkPaths, checkedCount) = WatermarkTargets(path);
        var imported = expected.Media.Where(MatchesGalleryVersion).ToLookup(m => OriginalPath(m)!, PhotoGalleryCatalog.Paths);
        var mediaIds = watermarkPaths.Select(p => imported[p].FirstOrDefault()?.Id).ToArray();
        var selection = checkedCount > 0 ? checkedPaths.ToArray() : checkedPaths.Append(path).ToArray();
        menu.Add(BuildWatermarkMenu(expected, mediaIds[0] ?? watermarkPaths[0], mediaIds, checkedCount,
            template => Current() && IsWorkspaceContextCurrent(expected)
                ? EditGalleryPhotosAsync(watermarkPaths, ids => SetAssetWatermarkAsync(expected, ids, template), selection)
                : Task.CompletedTask));
        var media = imported[path].FirstOrDefault();
        var removeWatermark = MoreCommand("移除水印", "x", () => media is not null && CanRemoveWatermark(media)
            ? SetAssetWatermarkAsync(expected, [media.Id], null) : Task.CompletedTask);
        removeWatermark.IsEnabled = media is not null && CanRemoveWatermark(media);
        menu.Add(removeWatermark);
        menu.Add(BuildCollageMenu(expected, mediaIds[0] ?? watermarkPaths[0], watermarkPaths, checkedCount,
            template => Current() && IsWorkspaceContextCurrent(expected)
                ? OpenCollageDesignerAsync(template, use: true, initialPhotoPaths: watermarkPaths, fromGallery: galleryMode)
                : Task.CompletedTask));
        menu.Add(new Separator());
        if (activeGallery is not null && galleryMode && paths.Length == 1 && indexedGalleryFiles.TryGetValue(path, out var file))
            menu.Add(MoreCommand("查看图库来源…", "folders", () => Current() ? ManageGalleriesAsync(file) : Task.CompletedTask));
        menu.AddRange(CreateFileCommands(paths, Current));
        return menu;

        bool CanRemoveWatermark(WMWorkspaceMedia target) =>
            Current() && IsWorkspaceContextCurrent(expected) && !ExternalOffline && imageTool is null && !openingGalleryPhotos
            && MatchesGalleryVersion(target) && CanStartAssetWatermarkChange(host.Controller.State, target.Id)
            && host.Controller.GetMediaTemplateId(target.Id) is not null;
    }

    private IEnumerable<Control> CreateFileCommands(string[] paths, Func<bool> current)
    {
        var path = paths[0];
        var single = paths.Length == 1;
        var open = MoreCommand("用默认应用打开", "arrow-square-out", () => { GalleryFileActions.Open(path); return Task.CompletedTask; });
        open.IsEnabled = single;
        yield return open;
        if (single && (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows()))
            yield return MoreCommand("打开方式…", "app-window", () =>
            { GalleryFileActions.OpenWith(path, TryGetPlatformHandle()?.Handle ?? 0); return Task.CompletedTask; });
        yield return MoreCommand("详细信息", "info", () => ShowFileMetadataAsync(path));
        if (single && CanEditPhotoMetadata(path))
            yield return MoreCommand("编辑照片元数据…", "pencil-simple",
                () => current() ? EditPhotoMetadataAsync(path) : Task.CompletedTask);
        if (OperatingSystem.IsMacOS() && single)
            yield return MoreCommand("快速查看", "eye", () => { GalleryFileActions.Launch("/usr/bin/qlmanage", "-p", path); return Task.CompletedTask; });
        yield return MoreCommand(OperatingSystem.IsMacOS() ? "在访达中显示" : "在文件资源管理器中显示", "folder-open",
            () => { GalleryFileActions.Reveal(path); return Task.CompletedTask; });
        yield return new Separator();
        if (!paths.Any(ProtectedFile))
        {
            yield return MoreCommand("移动到文件夹…", "folder-open", () => MoveOriginalsAsync(paths));
            yield return MoreCommand("制作副本", "plus-square", () => DuplicateOriginalsAsync(paths));
        }
        if (paths.Any(GalleryImageCompression.Supports))
            yield return MoreCommand("压缩图片…", "sliders-horizontal", () => CompressOriginalsAsync(paths, current));
        yield return MoreCommand("复制文件路径", "copy", async () =>
        {
            if (Clipboard is { } clipboard) await clipboard.SetTextAsync(string.Join(Environment.NewLine, paths));
        });
    }

    private string[] RemovalTargets(string contextId)
    {
        var selected = mediaPane.SelectedVisibleRows.Select(row => row.Id).ToArray();
        return selected.Length > 1 ? selected : [contextId];
    }

    private MenuItem FileQuickActions(string[] paths, string?[] removalPaths, string removeTip, Func<Task> remove, Func<string, bool> current, bool canRemove = true)
    {
        bool CanTrash(string path) => (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            && current(path) && CanUseAssetCommands(host.Controller.State) && Path.IsPathFullyQualified(path) && !ProtectedFile(path);
        var multiple = removalPaths.Length > 1;
        var originals = removalPaths.OfType<string>().Distinct(PhotoGalleryCatalog.Paths).ToArray();
        var bar = new Grid { ColumnDefinitions = new("*,*,*,*"), ColumnSpacing = 4, MinWidth = multiple ? 232 : 204 };
        Add("复制", "复制文件到剪贴板", "copy", () => CopyOriginalFilesAsync(paths), paths.Length > 0);
        Add(multiple ? "全部移除" : "移除", removeTip, "minus-square", remove, canRemove);
        Add("重命名", "重命名文件", "pencil", () => RenameOriginalAsync(paths[0]), paths.Length == 1 && !ProtectedFile(paths[0]));
        Add(multiple ? "全部删除" : "删除", $"将原始文件移到{GalleryFileActions.TrashName}", "trash",
            () => TrashOriginalsAsync(originals, CanTrash), originals.Length > 0 && !removalPaths.Contains(null) && originals.All(CanTrash), "danger");
        return new MenuItem
        {
            Focusable = false, HorizontalAlignment = HorizontalAlignment.Stretch,
            Template = new FuncControlTemplate<MenuItem>((_, _) => new Border { Padding = new Thickness(4, 4, 4, 4), Child = bar })
        };

        void Add(string title, string tip, string icon, Func<Task> run, bool enabled = true, string style = "ghost")
        {
            var glyph = new PhosphorIcon(icon) { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center };
            var caption = new TextBlock { Text = title, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
            var button = new Button
            {
                Height = 46, MinHeight = 46, MinWidth = 0, Padding = new Thickness(4, 0),
                CornerRadius = new CornerRadius(7), Classes = { style }, IsEnabled = enabled,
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

    private async Task TrashOriginalsAsync(string[] paths, Func<string, bool> canTrash)
    {
        if (!paths.All(canTrash)) return;
        var target = GalleryFileActions.TrashName;
        var files = paths.Length == 1 ? $"原始文件「{Path.GetFileName(paths[0])}」" : $"选中的 {paths.Length} 个原始文件";
        if (!await ConfirmAsync($"移到{target}", $"将{files}移到{target}？", warning: true) || !paths.All(canTrash)) return;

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

    private async Task RemoveGalleryFilesAsync(string[] paths)
    {
        if (IsExternal || paths.Length == 0) return;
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
