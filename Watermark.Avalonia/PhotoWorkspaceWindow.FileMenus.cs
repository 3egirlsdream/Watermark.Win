using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Watermark.Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Watermark.Avalonia.Galleries;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private IReadOnlyList<Control> CreateGalleryCommands(string path)
    {
        if (activeGallery is not { } gallery || !CanUseAssetCommands(host.Controller.State) || openingGalleryPhotos) return [];
        if (galleryMode && !PhotoGalleryCatalog.Paths.Equals(currentPath, path))
        {
            currentPath = path;
            PresentGalleryFiles();
        }
        var paths = checkedPaths.Contains(path) ? new[] { path }.Concat(checkedPaths.Where(p => !PhotoGalleryCatalog.Paths.Equals(p, path))).ToArray() : [path];
        bool Current() => ShowingGalleryFiles && activeGallery?.Id == gallery.Id && !closing && !closed;
        var menu = new List<Control>
        {
            FileQuickActions(paths), new Separator(),
            MoreCommand("水印编辑", "frame-corners", () => Current() ? EditGalleryPhotosAsync(paths) : Task.CompletedTask)
        };
        var media = host.Controller.State.Media.FirstOrDefault(m => MatchesGalleryVersion(m) && PhotoGalleryCatalog.Paths.Equals(OriginalPath(m), path));
        var templateMenu = BuildWatermarkMenu(host.Controller.State, media?.Id, template => Current()
            ? EditGalleryPhotosAsync([path], id => SetAssetWatermarkAsync(host.Controller.State, id, template))
            : Task.CompletedTask, galleryPath: path);
        var canChange = media is null || (CanChangeAssetWatermark(host.Controller.State, media.Id)
            && !assetWatermarkChanges.Contains((host.Controller.SessionGeneration, media.Id)));
        templateMenu.IsEnabled = canChange;
        menu.Add(templateMenu);
        var removeWatermark = MoreCommand("移除水印", "x", () => Current() ? EditGalleryPhotosAsync([path],
            id => SetAssetWatermarkAsync(host.Controller.State, id, null)) : Task.CompletedTask);
        removeWatermark.IsEnabled = canChange && media is not null && host.Controller.GetMediaTemplateId(media.Id) is not null;
        menu.Add(removeWatermark);
        menu.Add(new Separator());
        if (galleryMode && paths.Length == 1 && indexedGalleryFiles.TryGetValue(path, out var file))
            menu.Add(MoreCommand("查看图库来源…", "folders", () => Current() ? ManageGalleriesAsync(file) : Task.CompletedTask));
        menu.AddRange(CreateFileCommands(paths));
        menu.Add(new Separator());
        menu.Add(MoreCommand("从图库移除", "minus-square", () => Current() ? RemoveGalleryFilesAsync(paths) : Task.CompletedTask));
        return menu;
    }

    private IEnumerable<Control> CreateFileCommands(string[] paths)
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
        if (OperatingSystem.IsMacOS() && single)
            yield return MoreCommand("快速查看", "eye", () => { GalleryFileActions.Launch("/usr/bin/qlmanage", "-p", path); return Task.CompletedTask; });
        yield return MoreCommand(OperatingSystem.IsMacOS() ? "在访达中显示" : "在文件资源管理器中显示", "folder-open",
            () => { GalleryFileActions.Reveal(path); return Task.CompletedTask; });
        yield return new Separator();
        yield return MoreCommand("移动到文件夹…", "folder-open", () => MoveOriginalsAsync(paths));
        yield return MoreCommand("制作副本", "plus-square", () => DuplicateOriginalsAsync(paths));
        yield return MoreCommand("复制文件路径", "copy", async () =>
        {
            if (Clipboard is { } clipboard) await clipboard.SetTextAsync(string.Join(Environment.NewLine, paths));
        });
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
            yield return MoreCommand(OperatingSystem.IsMacOS() ? "移到废纸篓…" : "移到回收站…", "trash", () => TrashOriginalsAsync(paths));
    }

    private MenuItem FileQuickActions(string[] paths)
    {
        var bar = new Grid { ColumnDefinitions = new("*,*,*"), MinWidth = 192 };
        Add("复制", "复制文件到剪贴板", "copy", () => CopyOriginalFilesAsync(paths));
        Add("删除", OperatingSystem.IsMacOS() ? "将原始文件移到废纸篓" : "将原始文件移到回收站", "trash",
            () => TrashOriginalsAsync(paths), OperatingSystem.IsMacOS() || OperatingSystem.IsWindows());
        Add("重命名", "重命名文件", "pencil", () => RenameOriginalAsync(paths[0]), paths.Length == 1);
        return new MenuItem
        {
            Focusable = false, HorizontalAlignment = HorizontalAlignment.Stretch,
            Template = new FuncControlTemplate<MenuItem>((_, _) => new Border { Padding = new Thickness(4, 8, 4, 4), Child = bar })
        };

        void Add(string title, string tip, string icon, Func<Task> run, bool enabled = true)
        {
            var button = new Button { Width = 44, Height = 44, MinHeight = 44, MinWidth = 0, Padding = default,
                CornerRadius = new CornerRadius(6), Classes = { "ghost" }, IsEnabled = enabled,
                HorizontalAlignment = HorizontalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
                Content = new StackPanel { Spacing = 2, Children = {
                    new PhosphorIcon(icon) { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = title, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center } } } };
            AutomationProperties.SetName(button, title);
            ToolTip.SetTip(button, tip);
            button.Click += async (_, e) => { e.Handled = true; mediaPane.CloseMenus(); await RunAsync(run); };
            Grid.SetColumn(button, bar.Children.Count);
            bar.Children.Add(button);
        }
    }

    private async Task MoveOriginalsAsync(string[] paths)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "移动到文件夹" });
        string? destination;
        try { destination = folders.FirstOrDefault()?.TryGetLocalPath(); }
        finally { NativePhotoPicker.ReleaseStorageItems(folders); }
        if (destination is null) return;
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
        if (paths.Length == 0 || activeGallery is not { } gallery) return;
        await ChangeGalleryAsync(gallery.Id, g => PhotoGalleryCatalog.RemoveFiles(g, paths));
    }

    private async Task RenameOriginalAsync(string path)
    {
        if (await AskGalleryNameAsync("重命名文件", Path.GetFileName(path)) is not { } name) return;
        var target = GalleryFileActions.RenamedPath(path, name);
        if (string.Equals(target, path, StringComparison.Ordinal)) return;
        await MoveOriginalAsync(path, target);
        await ReloadGalleryAsync();
    }

    private async Task MoveOriginalAsync(string path, string target)
    {
        details.CommitNotes();
        var affected = host.Controller.State.Media.Where(m => PhotoGalleryCatalog.Paths.Equals(OriginalPath(m), path)).ToArray();
        var options = await Task.Run(() => galleryCatalog.UpdateAsync(all => all.Select(g => PhotoGalleryCatalog.RenameFile(g, path, target)).ToArray(),
            beforeReplace: () => File.Move(path, target), rollback: () => File.Move(target, path)));
        UpdateBrowser(state => state.Notes.TryGetValue(path, out var note) ? state.WithNote(path, null).WithNote(target, note) : state);
        foreach (var item in affected) originalPathsByMediaId[item.Id] = target;
        if (PhotoGalleryCatalog.Paths.Equals(currentPath, path)) currentPath = target;
        if (checkedPaths.Remove(path)) checkedPaths.Add(target);
        SetGalleryOptions(options, activeGallery?.Id);
    }

    private async Task DuplicateOriginalsAsync(string[] paths)
    {
        var gallery = activeGallery;
        var copies = new List<string>();
        try { foreach (var path in paths) copies.Add(await Task.Run(() => GalleryFileActions.Duplicate(path))); }
        finally
        {
            if (gallery is not null && copies.Count > 0)
                await ChangeGalleryAsync(gallery.Id, g => g with
                {
                    Files = PhotoGalleryCatalog.Include(g.Files, copies.Where(path =>
                        !PhotoGalleryCatalog.ContainsFolder(g, Path.GetDirectoryName(path)) ||
                        (File.GetAttributes(path) & GalleryFileLoader.SkippedAttributes) != 0)),
                    Excluded = g.Excluded.Except(copies, PhotoGalleryCatalog.Paths).ToArray()
                });
        }
    }

    private async Task TrashOriginalsAsync(string[] paths)
    {
        var target = OperatingSystem.IsMacOS() ? "废纸篓" : "回收站";
        if (!await ConfirmAsync($"移到{target}", $"将 {paths.Length} 个原始文件移到{target}？", warning: true)) return;
        var removed = new List<string>();
        try { foreach (var path in paths) { await Task.Run(() => GalleryFileActions.Trash(path)); removed.Add(path); } }
        finally
        {
            if (removed.Count > 0)
            {
                var options = await galleryCatalog.UpdateAsync(all => all.Select(g => g with
                {
                    Files = g.Files.Except(removed, PhotoGalleryCatalog.Paths).ToArray(),
                    AddedOrder = g.AddedOrder?.Except(removed, PhotoGalleryCatalog.Paths).ToArray(),
                    Excluded = g.Excluded.Except(removed, PhotoGalleryCatalog.Paths).ToArray()
                }).ToArray());
                UpdateBrowser(state => state.WithoutNotes(removed));
                SetGalleryOptions(options, activeGallery?.Id);
                await ReloadGalleryAsync();
            }
        }
    }
}
