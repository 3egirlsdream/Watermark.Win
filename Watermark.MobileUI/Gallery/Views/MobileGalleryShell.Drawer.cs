using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Watermark.MobileUI.Platform;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed partial class MobileGalleryShell
{
    private MobileStudioLaunchContext LaunchContext(IReadOnlyList<MobilePhotoEntry> entries) =>
        new(entries, active, CurrentGallery?.ExternalVolume is not null,
            CurrentGallery?.ExternalVolume is not null && !online ||
            entries.Any(entry => entry.IsExternal && string.IsNullOrEmpty(entry.SourceUriOrPath)));

    public void OpenActionDrawer() => OpenDrawer(null);

    internal void OpenViewerActionDrawer(MobilePhotoEntry entry) => OpenDrawer(entry);

    private void OpenDrawer(MobilePhotoEntry? entry)
    {
        if (disposed || Dialogs.Count != 0 || entry is null && SelectedCount == 0) return;
        leftDrawer.Close();
        viewerDrawerEntry = entry;
        RefreshDrawerActions();
        if (drawerOpen) return;
        var wasHidden = !rightLayer.IsVisible;
        drawerAnimation++;
        drawerOpen = true;
        if (wasHidden)
        {
            drawerTranslation.Transitions = null;
            drawerTranslation.X = DrawerTravel;
        }
        rightLayer.IsVisible = true;
        RefreshInteraction();
        Dispatcher.UIThread.Post(() =>
        {
            if (!drawerOpen || disposed || draggingDrawer) return;
            SetDrawerOffset(0, animate: true);
            actionDrawer.Focus();
        }, DispatcherPriority.Loaded);
    }

    private double DrawerTravel => (rightDrawer.Width > 0 ? rightDrawer.Width : 304) + safe.Right + 12;

    public void CloseRightDrawer()
    {
        if (!drawerOpen) return;
        drawerOpen = false;
        viewerDrawerEntry = null;
        EndDrawerGesture();
        SetDrawerOffset(DrawerTravel, animate: true);
        RefreshInteraction();
        var animation = ++drawerAnimation;
        DispatcherTimer.RunOnce(() =>
        {
            if (disposed || drawerAnimation != animation) return;
            rightLayer.IsVisible = false;
            actionDrawer.Dispose();
        }, TimeSpan.FromMilliseconds(210));
    }

    private void RefreshDrawerActions()
    {
        IReadOnlyList<MobilePhotoEntry> entries = viewerDrawerEntry is { } current
            ? [inventory.FirstOrDefault(entry => entry.EntryId == current.EntryId) ?? current]
            : selection.ToArray();
        actionDrawer.Present(LaunchContext(entries));
    }

    private void SetDrawerOffset(double offset, bool animate)
    {
        drawerTranslation.Transitions = animate ? drawerSlide : null;
        drawerTranslation.X = offset;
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
        rightDrawer.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (drawerOpen && drawerPointer is null && e.GetCurrentPoint(rightLayer).Properties.IsLeftButtonPressed)
            {
                drawerPointer = e.Pointer;
                drawerStart = e.GetPosition(rightLayer);
            }
        }, RoutingStrategies.Tunnel);
        rightDrawer.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (drawerPointer != e.Pointer) return;
            var delta = e.GetPosition(rightLayer) - drawerStart;
            if (!draggingDrawer)
            {
                if (Math.Abs(delta.Y) > 8 && Math.Abs(delta.Y) > Math.Abs(delta.X)) { drawerPointer = null; return; }
                if (delta.X < 8 || delta.X < Math.Abs(delta.Y)) return;
                e.Pointer.Capture(rightDrawer);
                draggingDrawer = true;
            }
            e.PreventGestureRecognition();
            e.Handled = true;
            SetDrawerOffset(Math.Clamp(delta.X, 0, DrawerTravel), animate: false);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        rightDrawer.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (drawerPointer != e.Pointer) return;
            var dragged = draggingDrawer;
            var close = dragged && e.GetPosition(rightLayer).X - drawerStart.X > 72;
            EndDrawerGesture();
            if (!dragged) return;
            e.PreventGestureRecognition();
            e.Handled = true;
            if (close) CloseRightDrawer();
            else SetDrawerOffset(0, animate: true);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        rightDrawer.PointerCaptureLost += (_, e) =>
        {
            if (!draggingDrawer || drawerPointer != e.Pointer) return;
            EndDrawerGesture();
            if (drawerOpen) SetDrawerOffset(0, animate: true);
        };
    }

    internal void OpenCompare(MobilePhotoEntry left, MobilePhotoEntry right) =>
        PushPage(new MobileComparePage(this, imaging, left, right));

    internal Task CopyFromDrawerAsync(MobileStudioLaunchContext context) => OpenCopyAsync(context);

    internal async Task OpenExifDetailsAsync(MobilePhotoEntry entry, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
        var sheet = new MobileExifDetailsSheet(entry, imaging, linked.Token);
        var body = Column(4, sheet);
        var session = ShowSheet<bool>(Scroll(body));
        body.Children.Insert(0, Button("关闭照片信息", () => session.Close(), "x"));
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
        var tagEntry = Row(4);
        var rating = Select("批量星级", ["保持原评分", "清除评分", "1 星", "2 星", "3 星", "4 星", "5 星"]);
        if (notes.Select(note => note.Rating).Distinct().Count() == 1) rating.SelectedIndex = notes[0].Rating + 1;
        var favorite = Select("批量收藏", ["保持原收藏", "收藏", "取消收藏"]);
        if (notes.All(note => note.Favorite)) favorite.SelectedIndex = 1;
        var tagMode = Select("标签操作", ["添加标签", "移除标签"]);
        var body = Sheet("评分与标签", Text($"共 {entries.Count} 张照片", 13), Text("评分", 12), rating,
            Text("收藏", 12), favorite, Text("标签", 12), tagMode, input);
        if (tags.Length > 0)
        {
            var chips = new WrapPanel { ItemHeight = 44 };
            foreach (var tag in tags)
                chips.Children.Add(Button(tag, () =>
                {
                    var existing = ParseTags();
                    if (!existing.Contains(tag, StringComparer.OrdinalIgnoreCase))
                        input.Text = string.Join("，", existing.Append(tag));
                }));
            body.Children.Add(chips);
        }
        body.Children.Add(tagEntry);
        var dialog = ShowSheet<bool>(Scroll(body));
        tagEntry.Children.AddRange([Button("取消", () => dialog.Close()), Button("保存", () => dialog.Close(true), primary: true)]);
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
            await catalog.RemoveEntriesFromGalleryAsync(gallery.Id, entries, ct, preserveOriginals: true);
        else if (view == Favorites)
            await ChangeNoteAsync(() => preferences.UpdateNotesAsync(entries, note => note with { Favorite = false }, ct));
        else if (view.StartsWith(TagPrefix, StringComparison.Ordinal))
            await ChangeNoteAsync(() => preferences.UpdateNotesAsync(entries, note =>
                note with { Tags = note.Tags.Except([view[TagPrefix.Length..]], StringComparer.OrdinalIgnoreCase).ToArray() }, ct));
        await RefreshAfterRemovalAsync(entries);
        ShowToast($"已移出 {entries.Count} 张照片");
    }

    internal async Task DeleteEntriesAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct)
    {
        if (CurrentGallery?.ExternalVolume is not null || entries.Count == 0 || entries.Any(entry => entry.IsExternal)) return;
        if (!await Dialogs.ConfirmAsync("删除原片", $"永久删除 {entries.Count} 张原片？删除后无法撤销。", "删除原片", ct)) return;
        var deleted = new List<MobilePhotoEntry>();
        foreach (var entry in entries)
        {
            try { if (await storage.DeleteOriginalAsync(entry, ct)) deleted.Add(entry); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            { Console.Error.WriteLine($"删除原片失败 {ex.GetType().Name}"); }
        }
        if (deleted.Count > 0)
        {
            await catalog.ForgetDeletedEntriesAsync(deleted, ct);
            await RefreshAfterRemovalAsync(deleted);
        }
        var failed = entries.Count - deleted.Count;
        ShowToast(failed == 0 ? $"已删除 {deleted.Count} 张原片" : $"已删除 {deleted.Count} 张，{failed} 张未能删除", failed > 0);
    }

    private async Task RefreshAfterRemovalAsync(IReadOnlyList<MobilePhotoEntry> removed)
    {
        var ids = removed.Select(entry => entry.EntryId).ToHashSet(StringComparer.Ordinal);
        await ChangeSelectionAsync(() => selection.RemoveAll(entry => ids.Contains(entry.EntryId)));
        if (CurrentPage is MobilePhotoViewerPage viewer && ids.Contains(viewer.CurrentEntry.EntryId)) await PopPageAsync();
        await ReloadAsync();
    }
}
