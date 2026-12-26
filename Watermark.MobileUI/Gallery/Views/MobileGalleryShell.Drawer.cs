using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed partial class MobileGalleryShell
{
    private MobileStudioLaunchContext LaunchContext(IReadOnlyList<MobilePhotoEntry> entries,
        string? overrideGalleryId = null, bool isSystemAlbum = false) =>
        isSystemAlbum
            ? new(entries, overrideGalleryId, IsExternalGallery: false, IsExternalOffline: false, IsSystemAlbum: true)
            : new(entries, overrideGalleryId ?? active, CurrentGallery?.ExternalVolume is not null,
                CurrentGallery?.ExternalVolume is not null && !online ||
                entries.Any(entry => entry.IsExternal && string.IsNullOrEmpty(entry.SourceUriOrPath)),
                IsSystemAlbum: false);

    public void OpenActionDrawer() => OpenDrawer(null);

    internal void OpenViewerActionDrawer(MobilePhotoEntry entry) => OpenDrawer(entry);

    internal void OpenAlbumActionDrawer(MobileSystemAlbumPhotosPage albumPage, IReadOnlyList<MobilePhotoEntry> entries)
    {
        if (disposed || Dialogs.Count != 0 || entries.Count == 0) return;
        albumDrawerContext = (albumPage, entries.ToArray());
        OpenDrawer(null, keepAlbumContext: true);
    }

    internal void RefreshAlbumDrawerIfOpen(MobileSystemAlbumPhotosPage albumPage, IReadOnlyList<MobilePhotoEntry> entries)
    {
        if (!drawerOpen || albumDrawerContext is not { } ctx || !ReferenceEquals(ctx.Page, albumPage)) return;
        if (entries.Count == 0)
        {
            CloseRightDrawer();
            return;
        }
        albumDrawerContext = (albumPage, entries.ToArray());
        RefreshDrawerActions();
    }

    internal void LaunchAlbumFeature(MobileSystemAlbumPhotosPage albumPage, MobileStudioFeature feature,
        IReadOnlyList<MobilePhotoEntry> entries, Control? source)
    {
        if (disposed || entries.Count == 0) return;
        var items = entries.ToArray();
        var fallback = CaptureControlBounds(source);
        PendingLaunchOrigin = items.Length == 1 && albumPage.CaptureTileBounds(items[0].EntryId) is { } tile ? tile : fallback;
        PendingReturnOrigin = items.Length == 1
            ? () => albumPage.CaptureTileBounds(items[0].EntryId) ?? fallback
            : () => CaptureControlBounds(source) ?? fallback;
        var context = LaunchContext(items, "system-album:" + albumPage.AlbumId, isSystemAlbum: true);
        _ = RunAsync(() => router.LaunchFeatureAsync(feature, context, lifetime.Token));
    }

    internal Task DeleteAlbumEntriesAsync(IReadOnlyList<MobilePhotoEntry> entries) =>
        RunAsync(() => DeleteEntriesAsync(entries, lifetime.Token));

    private CancellationTokenSource? rightDrawerMotion;

    private void OpenDrawer(MobilePhotoEntry? entry, bool keepAlbumContext = false)
    {
        if (disposed || Dialogs.Count != 0 || (!keepAlbumContext && entry is null && SelectedCount == 0)) return;
        leftDrawer.Close();
        viewerDrawerEntry = entry;
        if (!keepAlbumContext) albumDrawerContext = null;
        ArrangeActionDrawerChrome();
        RefreshDrawerActions();
        if (drawerOpen) return;
        drawerOpen = true;
        rightDrawerMotion?.Cancel();
        rightDrawerMotion?.Dispose();
        rightDrawerMotion = null;
        drawerTranslation.Transitions = null;
        drawerTranslation.X = 0;
        drawerTranslation.Y = 0;
        rightScrim.Transitions = null;
        rightLayer.IsVisible = true;
        rightLayer.IsHitTestVisible = true;
        var anchor = IsCompactViewport ? new Vector(0, -1) : new Vector(-1, 0);
        rightDrawerMotion = MobileMotion.AnimateSheet(this, rightDrawer, rightScrim, anchor, entering: true);
        RefreshInteraction();
        Dispatcher.UIThread.Post(() =>
        {
            if (!drawerOpen || disposed || draggingDrawer) return;
            actionDrawer.Focus();
        }, DispatcherPriority.Loaded);
    }

    private double DrawerTravel => IsCompactViewport
        ? Math.Max(420, (rightDrawer.Bounds.Height > 0 ? rightDrawer.Bounds.Height : Bounds.Height * 0.72) + safe.Bottom + 24)
        : (rightDrawer.Width > 0 ? rightDrawer.Width : 340) + safe.Right + 12;

    public void CloseRightDrawer()
    {
        if (!drawerOpen) return;
        drawerOpen = false;
        viewerDrawerEntry = null;
        albumDrawerContext = null;
        EndDrawerGesture();
        rightDrawerMotion?.Cancel();
        rightDrawerMotion?.Dispose();
        rightDrawerMotion = null;
        drawerTranslation.Transitions = null;
        rightScrim.Transitions = null;
        rightLayer.IsHitTestVisible = false;
        actionDrawer.Dismiss();
        RefreshInteraction();
        var anchor = IsCompactViewport ? new Vector(0, -1) : new Vector(-1, 0);
        rightDrawerMotion = MobileMotion.AnimateSheetDismiss(this, rightDrawer, rightScrim, drawerTranslation, anchor, DrawerTravel, () =>
        {
            if (!drawerOpen)
            {
                rightScrim.Opacity = 0;
                rightLayer.IsVisible = false;
                rightDrawer.Opacity = 1;
            }
        });
    }

    private void RefreshDrawerActions()
    {
        if (albumDrawerContext is { } albumCtx)
        {
            actionDrawer.Present(LaunchContext(albumCtx.Entries, "system-album:" + albumCtx.Page.AlbumId, isSystemAlbum: true));
            return;
        }
        IReadOnlyList<MobilePhotoEntry> entries = viewerDrawerEntry is { } current
            ? [inventory.FirstOrDefault(entry => entry.EntryId == current.EntryId) ?? current]
            : selection.ToArray();
        actionDrawer.Present(LaunchContext(entries));
    }

    private void SetDrawerOffset(double offset)
    {
        drawerTranslation.Transitions = null;
        if (IsCompactViewport)
        {
            drawerTranslation.X = 0;
            drawerTranslation.Y = offset;
        }
        else
        {
            drawerTranslation.Y = 0;
            drawerTranslation.X = offset;
        }
    }

    private void EndDrawerGesture()
    {
        var pointer = drawerPointer;
        drawerPointer = null;
        draggingDrawer = false;
        if (pointer?.Captured == rightDrawer) pointer.Capture(null);
    }

    private void WireDrawerGesture()
    {
        double dragOrigin = 0;
        var startedOnGrabber = false;
        var scrollScopeActive = false;
        var snapGen = 0;

        rightDrawer.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!drawerOpen || drawerPointer is not null || !e.GetCurrentPoint(rightLayer).Properties.IsLeftButtonPressed) return;
            var onGrabber = IsCompactViewport && e.GetPosition(rightDrawer).Y <= 24;
            startedOnGrabber = onGrabber;
            if (!onGrabber && IsCompactViewport && actionDrawer.ScrollOffsetY > 0.5) return;
            snapGen++;
            drawerPointer = e.Pointer;
            drawerStart = e.GetPosition(rightLayer);
        }, RoutingStrategies.Tunnel);
        rightDrawer.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (drawerPointer != e.Pointer) return;
            var current = e.GetPosition(rightLayer);
            var delta = current - drawerStart;
            var compact = IsCompactViewport;
            var primaryDelta = compact ? delta.Y : delta.X;
            var secondaryDelta = compact ? Math.Abs(delta.X) : Math.Abs(delta.Y);
            if (!draggingDrawer)
            {
                if (!startedOnGrabber)
                {
                    if (primaryDelta < -6 || (secondaryDelta > 10 && secondaryDelta > Math.Abs(primaryDelta))) { drawerPointer = null; return; }
                    if (compact && actionDrawer.ScrollOffsetY > 0.5) { drawerPointer = null; return; }
                }
                if (primaryDelta < (startedOnGrabber ? 4 : 14) || primaryDelta < secondaryDelta * 1.15) return;
                e.Pointer.Capture(rightDrawer);
                draggingDrawer = true;
                dragOrigin = compact ? current.Y : current.X;
                SetScrollScope(true);
            }
            e.PreventGestureRecognition();
            e.Handled = true;
            var travel = DrawerTravel;
            var offset = Math.Clamp((compact ? current.Y : current.X) - dragOrigin, 0, travel);
            SetDrawerOffset(offset);
            rightScrim.Transitions = null;
            rightScrim.Opacity = Math.Clamp(1 - offset / travel, 0, 1);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        rightDrawer.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (drawerPointer != e.Pointer) return;
            var dragged = draggingDrawer;
            var end = e.GetPosition(rightLayer);
            var distance = (IsCompactViewport ? end.Y : end.X) - dragOrigin;
            var close = dragged && distance > 72;
            EndDrawerGesture();
            SetScrollScope(false);
            if (!dragged) return;
            e.PreventGestureRecognition();
            e.Handled = true;
            if (close) CloseRightDrawer();
            else SnapBackDrawer();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        rightDrawer.PointerCaptureLost += (_, e) =>
        {
            if (!draggingDrawer || drawerPointer != e.Pointer) return;
            EndDrawerGesture();
            SetScrollScope(false);
            if (drawerOpen) SnapBackDrawer();
        };

        void SetScrollScope(bool active)
        {
            if (scrollScopeActive == active) return;
            scrollScopeActive = active;
            if (active) FrostedGlassBackdrop.BeginScrollActivity();
            else FrostedGlassBackdrop.EndScrollActivity();
        }

        void SnapBackDrawer()
        {
            var startOffset = IsCompactViewport ? drawerTranslation.Y : drawerTranslation.X;
            var startOpacity = rightScrim.Opacity;
            if (Math.Abs(startOffset) < 0.5 || TopLevel.GetTopLevel(rightDrawer) is not { } top || !MobileMotion.ShouldAnimatePages)
            {
                SetDrawerOffset(0);
                rightScrim.Opacity = 1;
                return;
            }
            var gen = ++snapGen;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            void Step(TimeSpan _)
            {
                if (gen != snapGen || !drawerOpen || !rightDrawer.IsAttachedToVisualTree()) return;
                var t = Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds / 150.0, 0.0, 1.0);
                var ease = 1.0 - Math.Pow(1.0 - t, 3);
                SetDrawerOffset(startOffset * (1.0 - ease));
                rightScrim.Opacity = startOpacity + (1.0 - startOpacity) * ease;
                if (t < 1.0) top.RequestAnimationFrame(Step);
                else { SetDrawerOffset(0); rightScrim.Opacity = 1; }
            }
            top.RequestAnimationFrame(Step);
        }
    }

    internal void OpenCompare(MobilePhotoEntry left, MobilePhotoEntry right)
    {
        var origin = CaptureControlBounds(rightDrawer) ?? CapturePhotoTileBounds(left.EntryId);
        PushPage(new MobileComparePage(this, imaging, left, right), origin);
    }

    internal Task CopyFromDrawerAsync(MobileStudioLaunchContext context) => OpenCopyAsync(context);

    internal async Task OpenExifDetailsAsync(MobilePhotoEntry entry, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
        var sheet = new MobileExifDetailsSheet(entry, imaging, linked.Token);
        var title = Text("照片信息", 16.5, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new Thickness(14, 0, 14, 4);
        var wrapper = new Grid { RowDefinitions = new("Auto,*") };
        wrapper.Children.Add(title);
        var scroller = Scroll(sheet);
        Grid.SetRow(scroller, 1);
        wrapper.Children.Add(scroller);
        var session = ShowSheet<bool>(wrapper);
        try { await session.Result; }
        finally { sheet.Dispose(); await sheet.PendingLoad; }
    }

    internal async Task EditNotesAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct)
    {
        if (entries.Count == 0) return;
        var notes = entries.Select(GetNote).ToArray();
        var input = new TextBox { Watermark = "使用逗号分隔标签", MinHeight = 44, MaxLength = 400 };
        AutomationProperties.SetName(input, "标签");
        var tags = MobilePhotoBrowserStateStore.GetAllTags(state);
        var rating = Select("批量星级", ["保持原评分", "清除评分", "1 星", "2 星", "3 星", "4 星", "5 星"]);
        if (notes.Select(note => note.Rating).Distinct().Count() == 1) rating.SelectedIndex = notes[0].Rating + 1;
        var favorite = Select("批量收藏", ["保持原收藏", "收藏", "取消收藏"]);
        if (notes.All(note => note.Favorite)) favorite.SelectedIndex = 1;
        var tagMode = Select("标签操作", ["添加标签", "移除标签"]);
        var form = Card(Column(12,
            Column(5, MutedText("评分", 12, true), rating),
            Column(5, MutedText("收藏", 12, true), favorite),
            Column(5, MutedText("标签", 12, true), tagMode, input)),
            radius: 16, padding: new Thickness(14, 14), surfaceKey: "SurfaceBrush");
        if (tags.Length > 0)
        {
            var chips = new WrapPanel { ItemHeight = 40 };
            foreach (var tag in tags)
            {
                var chip = PillButton(tag, () =>
                {
                    var existing = ParseTags();
                    if (!existing.Contains(tag, StringComparer.OrdinalIgnoreCase))
                        input.Text = string.Join("，", existing.Append(tag));
                }, text: tag, surfaceKey: "SurfaceMutedBrush", capsuleHeight: 32);
                chip.Margin = new Thickness(0, 0, 6, 4);
                chips.Children.Add(chip);
            }
            ((StackPanel)form.Child!).Children.Add(chips);
        }
        var footer = new Grid { ColumnDefinitions = new("*,1.35*"), ColumnSpacing = 10, Margin = new Thickness(0, 6, 0, 0) };
        var heading = Text("评分与标签", 16.5, true);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        var countSub = MutedText($"共 {entries.Count} 张照片", 12);
        countSub.HorizontalAlignment = HorizontalAlignment.Center;
        var body = Column(8, heading, countSub, form, footer);
        body.Margin = new Thickness(16, 0, 16, 16);
        var dialog = ShowSheet<bool>(Scroll(body));
        var cancel = MobileMotion.SurfaceButton(Button("取消", () => dialog.Close()));
        cancel.HorizontalAlignment = HorizontalAlignment.Stretch;
        cancel.MinHeight = 48;
        cancel.CornerRadius = new(14);
        Token(cancel, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
        var save = MobileMotion.SurfaceButton(Button("保存", () => dialog.Close(true), primary: true));
        save.HorizontalAlignment = HorizontalAlignment.Stretch;
        save.MinHeight = 48;
        save.CornerRadius = new(14);
        footer.Children.Add(cancel);
        Grid.SetColumn(save, 1); footer.Children.Add(save);
        if (!await dialog.Result) return;
        var labels = ParseTags();
        await ChangeNoteAsync(() => preferences.UpdateNotesAsync(entries, note => note with
        {
            Rating = rating.SelectedIndex <= 0 ? note.Rating : rating.SelectedIndex - 1,
            Favorite = favorite.SelectedIndex <= 0 ? note.Favorite : favorite.SelectedIndex == 1,
            Tags = labels.Length == 0 ? note.Tags : tagMode.SelectedIndex == 0
                ? note.Tags.Union(labels, StringComparer.OrdinalIgnoreCase).ToArray()
                : note.Tags.Except(labels, StringComparer.OrdinalIgnoreCase).ToArray()
        }, ct));
        ShowToast($"已更新 {entries.Count} 张照片");

        string[] ParseTags() => (input.Text ?? "").Split([',', '，'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    internal async Task RemoveEntriesAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct)
    {
        if (CurrentGallery?.ExternalVolume is not null || entries.Count == 0 || entries.Any(entry => entry.IsExternal)) return;
        var gallery = CurrentGallery;
        var view = active;
        if (!await Dialogs.ConfirmAsync("移出图库", $"将 {entries.Count} 张照片移出当前图库。原片会保留。", "移出图库", ct)) return;
        if (gallery is not null)
            galleries = await catalog.RemoveEntriesFromGalleryAsync(gallery.Id, entries, ct, preserveOriginals: true);
        else if (view == Favorites)
            await ChangeNoteAsync(() => preferences.UpdateNotesAsync(entries, note => note with { Favorite = false }, ct));
        else if (view.StartsWith(TagPrefix, StringComparison.Ordinal))
            await ChangeNoteAsync(() => preferences.UpdateNotesAsync(entries, note =>
                note with { Tags = note.Tags.Except([view[TagPrefix.Length..]], StringComparer.OrdinalIgnoreCase).ToArray() }, ct));
        await RefreshAfterRemovalAsync(entries, deletedOriginals: false);
        ShowToast($"已移出 {entries.Count} 张照片");
    }

    internal async Task DeleteEntriesAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct)
    {
        if (entries.Count == 0 || entries.Any(entry => entry.IsExternal)) return;
        if (!await Dialogs.ConfirmAsync("删除原片", $"永久删除 {entries.Count} 张原片？删除后无法撤销。", "删除原片", ct)) return;
        var deleted = await storage.DeleteOriginalsAsync(entries, ct);
        if (deleted.Count > 0)
        {
            galleries = await catalog.ForgetDeletedEntriesAsync(deleted, ct);
            await RefreshAfterRemovalAsync(deleted, deletedOriginals: true);
        }
        var failed = entries.Count - deleted.Count;
        ShowToast(failed == 0 ? $"已删除 {deleted.Count} 张原片" : $"已删除 {deleted.Count} 张，{failed} 张未能删除", failed > 0);
    }

    private async Task RefreshAfterRemovalAsync(IReadOnlyList<MobilePhotoEntry> removed, bool deletedOriginals)
    {
        if (disposed || removed.Count == 0) return;
        var ids = removed.Select(entry => entry.EntryId).ToHashSet(StringComparer.Ordinal);
        var sourcePaths = removed
            .Select(entry => entry.SourceUriOrPath)
            .Where(path => !string.IsNullOrEmpty(path))
            .ToHashSet(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        bool Matches(MobilePhotoEntry entry) =>
            ids.Contains(entry.EntryId) || (!string.IsNullOrEmpty(entry.SourceUriOrPath) && sourcePaths.Contains(entry.SourceUriOrPath));

        var hadInInventory = inventory.Any(Matches);
        if (hadInInventory)
        {
            var removedInventoryIds = inventory.Where(Matches).Select(entry => entry.EntryId).ToArray();
            inventory = inventory.Where(entry => !Matches(entry)).ToArray();
            foreach (var id in removedInventoryIds)
            {
                metadata.Remove(id);
                metadataRead.Remove(id);
            }
        }

        var hadInSelection = selection.Any(Matches);
        if (hadInSelection)
            await ChangeSelectionAsync(() => selection.RemoveAll(Matches), openDrawerOnFirstSelection: false);

        if (CurrentPage is MobilePhotoViewerPage viewer && Matches(viewer.CurrentEntry))
            await PopPageAsync();

        if (hadInInventory)
        {
            ApplyVisibleEntries(animateRemoval: true);
            RenderToolbar();
            RenderBanner();
        }

        if (deletedOriginals)
        {
            string? updatedAlbumId = null;
            MobilePhotoEntry[]? remainingAlbumEntries = null;
            foreach (var albumPage in pages.OfType<MobileSystemAlbumPhotosPage>())
            {
                if (albumPage.RemoveEntriesInPlace(ids, sourcePaths, out var remaining))
                {
                    updatedAlbumId = albumPage.AlbumId;
                    remainingAlbumEntries = remaining;
                }
            }
            RemoveEntriesFromSystemAlbumCache(ids);
            albumView?.ApplyRemovedEntriesInPlace(ids, updatedAlbumId, remainingAlbumEntries);
        }
    }
}
