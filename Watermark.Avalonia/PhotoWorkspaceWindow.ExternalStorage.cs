using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly IExternalStorageService externalStorage;
    private readonly Func<string?, string, Task<string?>>? externalFolderPicker;
    private readonly Func<string?, string, Task<string[]>>? externalFoldersPicker;
    private readonly DispatcherTimer volumeTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private ExternalStorageVolume[] volumes = [];
    private Task? volumeRefresh;
    private readonly WrapPanel volumeCards = new();
    private readonly StackPanel externalVolumesSection = new() { Spacing = 10, IsVisible = false };
    private readonly TextBlock externalVolumesCount = new()
    {
        FontSize = 11,
        FontWeight = FontWeight.Medium,
        Foreground = StudioTheme.Success
    };
    private readonly TextBlock galleriesSectionTitle = new()
    {
        Text = "我的图库",
        FontSize = 14,
        FontWeight = FontWeight.SemiBold,
        Foreground = StudioTheme.InkPrimary,
        IsVisible = false
    };
    private readonly Border offlineBar = new()
    {
        Background = StudioTheme.WarningSoft,
        BorderBrush = StudioTheme.Border,
        BorderThickness = new Thickness(0, 1, 0, 0),
        Padding = new Thickness(14, 7),
        IsVisible = false
    };
    private readonly TextBlock offlineMessage = new()
    {
        FontSize = 12.5,
        FontWeight = FontWeight.Medium,
        Foreground = StudioTheme.InkPrimary,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly HashSet<string> missingExternalRoots = [];
    private Button saveExternal = null!;
    private MenuItem fileImportCommand = null!;
    private CancellationTokenSource? externalCopy;
    private ExternalSaveDialog? externalDialog;

    private void InitializeExternalStorageChrome()
    {
        var countPill = new Border
        {
            Background = StudioTheme.SuccessSoft,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(8, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = externalVolumesCount
        };
        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock
                {
                    Text = "外置存储设备",
                    FontSize = 14,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = StudioTheme.InkPrimary,
                    VerticalAlignment = VerticalAlignment.Center
                },
                countPill,
                new TextBlock
                {
                    Text = "零拷贝浏览选片，选完后再保存到电脑",
                    FontSize = 12,
                    Foreground = StudioTheme.InkMuted,
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };
        externalVolumesSection.Children.Clear();
        externalVolumesSection.Children.Add(titleRow);
        externalVolumesSection.Children.Add(volumeCards);

        var warningIcon = new PhosphorIcon("warning-circle")
        {
            Width = 16,
            Height = 16,
            VerticalAlignment = VerticalAlignment.Center
        };
        TextElement.SetForeground(warningIcon, StudioTheme.Warning);
        var offlineActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                ExternalBannerButton("arrows-clockwise", "重新检测", () => RefreshVolumesAsync(true)),
                ExternalBannerButton("folder-open", "手动定位目录", LocateExternalAsync)
            }
        };
        var offlineGrid = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10 };
        offlineGrid.Children.Add(warningIcon);
        offlineGrid.Children.Add(At(offlineMessage, 1));
        offlineGrid.Children.Add(At(offlineActions, 2));
        offlineBar.Child = offlineGrid;
    }

    private Button ExternalBannerButton(string icon, string label, Func<Task> action)
    {
        var glyph = new PhosphorIcon(icon) { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(glyph, StudioTheme.InkSecondary);
        var button = new Button
        {
            Classes = { "secondary", "small" },
            Height = 26,
            MinHeight = 26,
            MinWidth = 0,
            Padding = new Thickness(10, 0),
            CornerRadius = StudioTheme.RadiusMd,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    glyph,
                    new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        AutomationProperties.SetName(button, label);
        button.Click += async (_, _) => await RunAsync(action);
        return button;
    }

    private bool Offline(PhotoGallery? gallery) => gallery?.External is { } e &&
        (missingExternalRoots.Contains(gallery.Id) || !volumes.Any(v => SameVolume(v, e.Volume) && PhotoGalleryCatalog.Paths.Equals(v.Root, e.Volume.Root)));
    private static bool SameVolume(ExternalStorageVolume a, ExternalStorageVolume b) =>
        string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
    private bool ExternalOffline => Offline(activeGallery);
    private bool IsExternal => activeGallery?.External is not null;
    private bool ProtectedFile(string path) => galleries.Any(g => g.External is { } e && e.ContainsPath(path));

    private string NoteKey(string path)
    {
        var source = activeGallery?.External;
        if (source is null || !source.ContainsPath(path))
            source = galleries.FirstOrDefault(g => g.External is { } ext && !Offline(g) && ext.ContainsPath(path))?.External;
        return source?.NoteKey(path) ?? path;
    }

    private string? PathForNote(string key)
    {
        if (!key.StartsWith("external:", StringComparison.Ordinal)) return key;
        foreach (var gallery in galleries)
            if (gallery.External is { } e && !Offline(gallery) && key.StartsWith(e.NotePrefix, StringComparison.Ordinal))
                return ExternalGallery.Resolve(e.Volume.Root, key[e.NotePrefix.Length..]);
        return null;
    }

    private Task RememberChecksAsync()
    {
        if (activeGallery is not { External: { } e } gallery) return Task.CompletedTask;
        var relative = checkedPaths.Select(p => ExternalGallery.Relative(e.RelativeBase, p)).ToArray();
        UpdateBrowser(b => b.SetChecks(gallery.Id, relative));
        return browserSave;
    }

    private void RestoreChecks()
    {
        checkedPaths.Clear();
        if (activeGallery is { External: { } e } gallery && browser.ExternalChecks.TryGetValue(gallery.Id, out var paths))
            checkedPaths.UnionWith(paths.Select(p => ExternalGallery.Resolve(e.RelativeBase, p)));
    }

    internal async Task RefreshVolumesAsync(bool force = false)
    {
        while (volumeRefresh is { IsCompleted: false } previous) { await previous; if (!force) return; }
        if (closed || closing) return;
        var task = DetectAsync();
        volumeRefresh = task;
        try { await task; }
        finally { if (ReferenceEquals(task, volumeRefresh)) volumeRefresh = null; }

        async Task DetectAsync()
        {
            var next = (await Task.Run(externalStorage.GetVolumes)).ToArray();
            if (closed || closing || detachingGallery || !force && volumes.SequenceEqual(next)) return;
            var previousVolumes = volumes;
            details.CommitNotes();
            var active = activeGallery;
            var wasOffline = Offline(active);
            volumes = next;
            missingExternalRoots.Clear();
            var inserted = next.Where(v => !previousVolumes.Any(p => p == v)).ToArray();
            if (galleries.Any(g => g.External is { } e && next.Any(v => SameVolume(v, e.Volume) && v != e.Volume)))
            {
                foreach (var gallery in galleries)
                {
                    if (gallery.External is not { } old || next.FirstOrDefault(v => SameVolume(v, old.Volume)) is not { } mounted
                        || PhotoGalleryCatalog.Paths.Equals(old.Volume.Root, mounted.Root)) continue;
                    galleryThumbnails.ClearUnused(k => ThumbnailKeyPath(k) is not { } path || !old.ContainsPath(path));
                    photoMetadata.RemoveWhere(k => ThumbnailKeyPath(k) is { } path && old.ContainsPath(path));
                    foreach (var media in host.Controller.State.Media)
                        if (OriginalPath(media) is { } path && old.ContainsPath(path))
                        {
                            originalPathsByMediaId[media.Id] = ExternalGallery.Resolve(mounted.Root, ExternalGallery.Relative(old.Volume.Root, path));
                            workspaceFiles.Remove(media.Id);
                        }
                }
                var options = await galleryCatalog.UpdateAsync(all => all.Select(g =>
                    g.External is { } e && next.FirstOrDefault(v => SameVolume(v, e.Volume)) is { } v
                        ? g with { External = e with { Volume = v } } : g).ToArray());
                if (closed || closing) return;
                SetGalleryOptions(options, activeTab);
            }
            var changedActive = active?.External is not null && (force || wasOffline != ExternalOffline || active.External.Volume != activeGallery?.External?.Volume);
            if (changedActive)
            {
                if (ExternalOffline || active?.External?.Volume != activeGallery?.External?.Volume) externalCopy?.Cancel();
                galleryLoad?.Cancel();
                enrichment?.Cancel();
                detailsLoad?.Cancel();
                HideAssetHover();
                details.Clear();
                detailsPixels?.Dispose();
                detailsPixels = null;
                detailsKey = null;
                mediaPane.ClearThumbnails();
                if (currentPath is { } current && active?.External is { } previousSource && activeGallery?.External is { } connected
                    && previousSource.ContainsPath(current))
                    currentPath = ExternalGallery.Resolve(connected.RelativeBase, ExternalGallery.Relative(previousSource.RelativeBase, current));
                RestoreChecks();
            }
            SyncGalleryTabs();
            UpdateExternalActions();
            BuildVolumeCards();
            galleryOverview.IsVisible = ShowingGalleryOverview;
            if (ShowingGalleryOverview) BuildGalleryCards();
            if (changedActive) await ReloadGalleryAsync();
            else if (activeTab is { Kind: not GalleryTabKind.Gallery }) await ReloadGalleryAsync();
            if (force || inserted.Length == 0) return;
            var newVolume = inserted.FirstOrDefault(v => !galleries.Any(g => g.External is { } e && SameVolume(e.Volume, v)));
            if (newVolume is not null)
                toast.Show($"检测到外置存储「{newVolume.Name}」", false, "立即选片",
                    () => _ = RunAsync(() => CreateExternalGalleryAsync(newVolume, newVolume.Root)), dismissible: true);
            else if (inserted.Any(v => activeGallery?.External is not { } e || !SameVolume(e.Volume, v)))
                ShowToast($"已重连外置存储「{string.Join("、", inserted.Select(v => v.Name))}」");
        }
    }

    private void BuildVolumeCards()
    {
        volumeCards.Children.Clear();
        externalVolumesSection.IsVisible = volumes.Length > 0;
        galleriesSectionTitle.IsVisible = volumes.Length > 0;
        externalVolumesCount.Text = $"{volumes.Length} 台已连接";

        foreach (var v in volumes)
        {
            var icon = new PhosphorIcon("hard-drive")
            {
                Width = 20,
                Height = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            TextElement.SetForeground(icon, StudioTheme.Success);
            var medallion = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = StudioTheme.RadiusLg,
                Background = StudioTheme.SuccessSoft,
                VerticalAlignment = VerticalAlignment.Center,
                Child = icon
            };

            var nameText = new TextBlock
            {
                Text = v.Name,
                FontSize = 14,
                FontWeight = FontWeight.SemiBold,
                Foreground = StudioTheme.InkPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            var statusPill = new Border
            {
                Background = StudioTheme.SuccessSoft,
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(7, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "已连接",
                    FontSize = 10.5,
                    FontWeight = FontWeight.Medium,
                    Foreground = StudioTheme.Success
                }
            };
            var titleRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { nameText, At(statusPill, 1) } };
            var rootText = new TextBlock
            {
                Text = v.Root,
                FontSize = 11.5,
                Foreground = StudioTheme.InkMuted,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            ToolTip.SetTip(rootText, v.Root);

            var info = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { titleRow, rootText } };
            var header = new Grid
            {
                ColumnDefinitions = new("Auto,*"),
                ColumnSpacing = 12,
                Margin = new Thickness(14, 13, 14, 12),
                Children = { medallion, At(info, 1) }
            };

            var openIcon = new PhosphorIcon("hard-drive") { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(openIcon, Brushes.White);
            var openDrive = new Button
            {
                Classes = { "primary", "small" },
                Height = 26,
                MinHeight = 26,
                MinWidth = 0,
                Padding = new Thickness(10, 0),
                CornerRadius = StudioTheme.RadiusMd,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        openIcon,
                        new TextBlock { Text = "整盘选片", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center }
                    }
                }
            };
            AutomationProperties.SetName(openDrive, v.Name);
            ToolTip.SetTip(openDrive, $"打开「{v.Name}」整盘浏览选片");
            openDrive.Click += async (_, _) => await RunAsync(() => CreateExternalGalleryAsync(v, v.Root));

            var folderIcon = new PhosphorIcon("folder-open") { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(folderIcon, StudioTheme.InkSecondary);
            var pickFolder = new Button
            {
                Classes = { "secondary", "small" },
                Height = 26,
                MinHeight = 26,
                MinWidth = 0,
                Padding = new Thickness(9, 0),
                CornerRadius = StudioTheme.RadiusMd,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        folderIcon,
                        new TextBlock { Text = "选文件夹", FontSize = 12, VerticalAlignment = VerticalAlignment.Center }
                    }
                }
            };
            AutomationProperties.SetName(pickFolder, $"选择「{v.Name}」中的文件夹");
            ToolTip.SetTip(pickFolder, $"选择「{v.Name}」中的文件夹");
            pickFolder.Click += async (_, _) => await RunAsync(async () =>
            {
                var folders = await PickExternalFoldersAsync(v.Root, "选择盘内文件夹");
                if (folders.Length > 0)
                    await CreateExternalGalleryAsync(v, folders);
            });

            var actions = new Grid
            {
                ColumnDefinitions = new("*,Auto"),
                ColumnSpacing = 6,
                Children = { openDrive, At(pickFolder, 1) }
            };
            var actionBar = new Border
            {
                Background = StudioTheme.SubtleSurface,
                BorderBrush = StudioTheme.DialogDivider,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(10, 8),
                Child = actions
            };

            var card = new Border
            {
                Width = 288,
                Margin = new Thickness(0, 0, 12, 12),
                Background = StudioTheme.CardSurface,
                BorderBrush = StudioTheme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = StudioTheme.RadiusLg,
                BoxShadow = StudioTheme.CardShadow,
                ClipToBounds = true,
                Child = new StackPanel { Children = { header, actionBar } }
            };
            volumeCards.Children.Add(card);
        }
    }

    private async Task<string?> PickExternalFolderAsync(string? start, string title)
    {
        if (externalFolderPicker is not null) return await externalFolderPicker(start, title);
        using var initial = start is null ? null : await StorageProvider.TryGetFolderFromPathAsync(start);
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, SuggestedStartLocation = initial });
        try { return Platforms.MacOS.StoreMembership.RetainGalleryPath(picked.FirstOrDefault()?.TryGetLocalPath()); }
        finally { NativePhotoPicker.ReleaseStorageItems(picked); }
    }

    private async Task<string[]> PickExternalFoldersAsync(string? start, string title)
    {
        if (externalFoldersPicker is not null) return await externalFoldersPicker(start, title);
        if (externalFolderPicker is not null)
            return await externalFolderPicker(start, title) is { } single ? [single] : [];
        using var initial = start is null ? null : await StorageProvider.TryGetFolderFromPathAsync(start);
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            SuggestedStartLocation = initial,
            AllowMultiple = true
        });
        try { return picked.Select(item => Platforms.MacOS.StoreMembership.RetainGalleryPath(item.TryGetLocalPath())).OfType<string>().ToArray(); }
        finally { NativePhotoPicker.ReleaseStorageItems(picked); }
    }

    private Task CreateExternalGalleryAsync(ExternalStorageVolume volume, string folder) =>
        CreateExternalGalleryAsync(volume, [folder]);

    private async Task CreateExternalGalleryAsync(ExternalStorageVolume volume, IReadOnlyList<string> folders)
    {
        if (!volumes.Contains(volume)) throw new IOException("外置磁盘已断开。");
        var external = ExternalGallery.Create(volume, folders);
        var gallery = galleries.FirstOrDefault(g => g.External is { } e && e.SameScope(external));
        if (gallery is null)
        {
            var title = external.EffectiveSubfolders.Length > 1
                ? $"{Path.GetFileName(external.Root)} 等 {external.EffectiveSubfolders.Length} 个文件夹"
                : external.Subfolder == "." ? volume.Name : Path.GetFileName(external.Root);
            gallery = PhotoGallery.Create(title) with { External = external };
            SetGalleryOptions(await galleryCatalog.UpdateAsync(all => [.. all, gallery]), activeTab);
        }
        if (!galleryMode) await ReturnToGalleryAsync();
        await OpenGalleryAsync(gallery);
    }

    private async Task LocateExternalAsync()
    {
        if (activeGallery is not { External: { } e } gallery) return;
        var picked = await PickExternalFoldersAsync(null, "定位原图库目录");
        if (picked.Length == 0 || activeGallery?.Id != gallery.Id) return;
        await RefreshVolumesAsync(true);
        var volume = volumes.FirstOrDefault(v => SameVolume(v, e.Volume) && picked.All(folder => ExternalGallery.Contains(v.Root, folder)));
        if (volume is null) throw new IOException($"请选择外置磁盘「{e.Volume.Name}」内的图库目录。");
        var located = ExternalGallery.Create(volume, picked);
        if (located.SameScope(e)) return;
        var update = await galleryCatalog.UpdateAsync(all => all.Select(g => g.Id == gallery.Id && g.External is { } old
            ? g with { External = located with { Inventory = old.Inventory } } : g).ToArray());
        var mapped = new Dictionary<string, PhotoNotes>(PhotoGalleryCatalog.Paths);
        var obsolete = new List<string>();
        foreach (var f in e.Inventory)
        {
            var oldPath = ExternalGallery.Resolve(e.RelativeBase, f.RelativePath);
            var key = e.NoteKey(oldPath);
            if (!browser.Notes.TryGetValue(key, out var note)) continue;
            mapped[located.NoteKey(ExternalGallery.Resolve(located.RelativeBase, f.RelativePath))] = note;
            if (!update.Any(g => g.External is { } other && SameVolume(other.Volume, volume) && other.ContainsPath(oldPath))) obsolete.Add(key);
        }
        UpdateBrowser(b => b.RemoveNotes(obsolete).CopyNotes(mapped));
        await browserSave;
        missingExternalRoots.Remove(gallery.Id);
        SetGalleryOptions(update, activeTab);
        RestoreChecks();
        await ReloadGalleryAsync();
    }

    private void UpdateExternalActions()
    {
        if (saveExternal is null) return;
        saveExternal.IsVisible = IsExternal;
        saveExternal.IsEnabled = !ExternalOffline && galleryFiles.Length > 0 && galleryLoad is null;
        galleryImport.IsVisible = !IsExternal;
        mediaPane.ExternalReadOnly = IsExternal;
        if (fileImportCommand is not null) fileImportCommand.IsEnabled = !IsExternal && imageTool is null;
        offlineBar.IsVisible = galleryMode && ExternalOffline;
        if (offlineBar.IsVisible) offlineMessage.Text = $"外置磁盘「{activeGallery!.External!.Volume.Name}」未连接，请重新连接后继续选片与保存";
        externalDialog?.SetOnline(!ExternalOffline);
    }

    private async Task RememberExternalInventoryAsync(PhotoGallery gallery, GalleryFile[] files, CancellationToken token)
    {
        var external = gallery.External!;
        // Promote existing absolute-path notes when a previously local source is first opened as an external gallery.
        var legacy = files.Where(f => browser.Notes.ContainsKey(f.Path)).Select(f => (f.Path, Key: external.NoteKey(f.Path))).ToArray();
        if (legacy.Length > 0)
        {
            UpdateBrowser(state =>
            {
                var notes = new Dictionary<string, PhotoNotes>(PhotoGalleryCatalog.Paths);
                foreach (var (path, key) in legacy)
                    if (!state.Notes.ContainsKey(key) && state.Notes.TryGetValue(path, out var note)) notes[key] = note;
                return state.RemoveNotes(legacy.Select(p => p.Path)).CopyNotes(notes);
            });
            presentedFiles = null;
            PresentGalleryFiles();
        }
        var inventory = files.Select(f => new ExternalFile(ExternalGallery.Relative(external.RelativeBase, f.Path), f.Length, f.Modified, f.Created)).ToArray();
        if (external.Inventory.SequenceEqual(inventory)) return;
        var options = await galleryCatalog.UpdateAsync(all => all.Select(g => g.Id == gallery.Id && g.External?.Volume == external.Volume
            && !token.IsCancellationRequested ? g with { External = g.External with { Inventory = inventory } } : g).ToArray());
        token.ThrowIfCancellationRequested();
        SetGalleryOptions(options, activeTab);
    }

    private async Task ApplyCullKeyAsync(Key key)
    {
        var tab = activeTab;
        var source = activeGallery?.External?.Volume;
        var known = new Dictionary<string, PhotoNotes>(PhotoGalleryCatalog.Paths);
        var missing = new List<(GalleryFile File, Watermark.Razor.Workspace.WMWorkspaceMedia? Media)>();
        foreach (var path in SelectedGalleryPaths())
        {
            if (!indexedGalleryFiles.TryGetValue(path, out var file)) continue;
            var note = browser.Notes.GetValueOrDefault(NoteKey(path)) ?? photoMetadata.Cached(file)?.EmbeddedNotes;
            if (note is null && !ExternalOffline) missing.Add((file, null));
            else known[path] = note ?? new();
        }
        var originals = await ReadOriginalNotesAsync(known, missing);
        if (originals.Count == 0 || tab != activeTab || source != activeGallery?.External?.Volume || !galleryMode || closing || closed) return;
        var favorite = !originals.Values.All(n => n.Favorite);
        EditPhotoNotes(originals, n => key switch
        {
            Key.P => n with { Pick = PhotoPick.Accepted },
            Key.X => n with { Pick = PhotoPick.Rejected },
            Key.U => n with { Pick = PhotoPick.None },
            Key.F => n with { Favorite = favorite },
            _ => n with { Rating = key >= Key.NumPad0 ? key - Key.NumPad0 : key - Key.D0 }
        });
    }
}
