using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Rendering;
using Avalonia.Threading;

namespace Watermark.Avalonia.Controls;

internal sealed partial class FastFileList
{
    // The row surface is painted by the list. Native targets carry input, focus and automation.
    internal sealed class Tile : Button, ICustomHitTest
    {
        private readonly FastFileList owner;
        private readonly bool listMode;
        private readonly DispatcherTimer? holdTimer;
        private Rect interactionBounds;
        private bool updating, holdConsumed;
        private IPointer? holdPointer;
        private Point holdOrigin;
        private IPointer? sweepPointer;
        private Point sweepOrigin, lastSweepPoint;
        private List<string>? sweptIds;
        public DesktopAssetRow? Row { get; private set; }
        public string SourceText { get; private set; } = "";
        public string ModifiedText { get; private set; } = "—";
        public string SizeText { get; private set; } = "—";
        public string TypeText { get; private set; } = "";
        public IReadOnlyList<string> TypeBadges { get; private set; } = [];
        public bool HasWatermark { get; private set; }
        public IImage? Pixels { get; private set; }
        public IImage?[] CoverPixels { get; } = new IImage?[3];
        internal TileCheck Check { get; }
        internal bool ItemHasFocus => IsFocused || Check.IsFocused;
        internal bool ItemHasPointer => IsPointerOver || Check.IsPointerOver;
        public string MediaId { get; set; }
        public int Index { get; set; }
        public bool ShowsSourceBadge(bool grid) => SourceText.Length > 0 &&
            (!grid || Row is { External: true } or { Imported: true, SourceFolder: not null });

        public Tile(FastFileList list, string mediaId, int index, bool listMode)
        {
            owner = list;
            this.listMode = listMode;
            MediaId = mediaId;
            Index = index;
            Template = null;
            Padding = default;
            MinWidth = MinHeight = 0;
            FocusAdorner = null;
            Cursor = new Cursor(StandardCursorType.Hand);
            var checkSize = list.mobileMode ? 44 : 22;
            Check = new TileCheck(this)
            {
                Width = checkSize,
                Height = checkSize,
                Classes = { "desktop-media-selection" }
            };
            AutomationProperties.SetAutomationId(Check, "desktop-media-check");
            if (list.mobileMode)
            {
                Check.Click += (_, _) =>
                {
                    if (!updating && list.Owns(this)) list.Toggled?.Invoke(MediaId);
                    list.InvalidateRows();
                };
            }
            else
            {
                Check.IsCheckedChanged += (_, _) =>
                {
                    if (!updating && list.Owns(this)) list.Toggled?.Invoke(MediaId);
                    list.InvalidateRows();
                };
            }
            AutomationProperties.SetAutomationId(this, "desktop-media-open");
            Click += (_, _) =>
            {
                if (holdConsumed) { holdConsumed = false; return; }
                if (list.Owns(this)) list.Selected?.Invoke(MediaId);
            };
            DoubleTapped += (_, args) =>
            {
                if (!list.mobileMode && (!listMode || args.GetPosition(this).X >= PhotoListColumnLayout.SelectionWidth) && list.Owns(this))
                    list.Activated?.Invoke(MediaId);
            };

            if (list.mobileMode)
            {
                holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                holdTimer.Tick += (_, _) =>
                {
                    holdTimer.Stop();
                    if (holdPointer is null || !list.Owns(this)) return;
                    holdConsumed = true;
                    list.LongPressed?.Invoke(MediaId);
                };
                AddHandler(PointerPressedEvent, (_, e) =>
                {
                    if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                    holdOrigin = e.GetPosition(this);
                    holdPointer = e.Pointer;
                    holdConsumed = false;
                    holdTimer.Start();
                }, RoutingStrategies.Tunnel);
                AddHandler(PointerMovedEvent, (_, e) =>
                {
                    if (holdPointer != e.Pointer) return;
                    if (((Vector)(e.GetPosition(this) - holdOrigin)).Length > 8)
                    {
                        holdConsumed = true;
                        StopHold();
                    }
                }, RoutingStrategies.Tunnel, handledEventsToo: true);
                AddHandler(PointerReleasedEvent, (_, _) => StopHold(), RoutingStrategies.Tunnel, handledEventsToo: true);
                PointerCaptureLost += (_, _) => StopHold();

                Check.AddHandler(PointerPressedEvent, StartSweep, RoutingStrategies.Tunnel);
                Check.AddHandler(PointerMovedEvent, MoveSweep, RoutingStrategies.Tunnel);
                Check.AddHandler(PointerReleasedEvent, FinishSweep, RoutingStrategies.Tunnel);
                Check.PointerCaptureLost += (_, e) => { if (sweepPointer == e.Pointer) ResetSweep(); };
            }

            if (!list.mobileMode)
            {
                var menu = new ContextMenu();
                menu.Opening += (_, args) =>
                {
                    list.EndHover();
                    var commands = list.Owns(this) ? list.CreateMediaCommands?.Invoke(MediaId) : null;
                    args.Cancel = commands is null || commands.Count == 0;
                    if (!args.Cancel)
                    {
                        list.openMenu = menu;
                        menu.ItemsSource = commands;
                    }
                };
                menu.Closed += (_, _) =>
                {
                    if (ReferenceEquals(list.openMenu, menu)) list.openMenu = null;
                    menu.ItemsSource = null;
                    list.MenuClosed?.Invoke();
                };
                AutomationProperties.SetAutomationId(menu, "desktop-media-context-menu");
                ContextMenu = menu;
                Check.ContextMenu = menu;

                WireInput(this);
                WireInput(Check);
            }

            void WireInput(Control target)
            {
                target.PointerEntered += (_, args) => list.BeginHover(this, args);
                target.PointerMoved += (_, args) => list.BeginHover(this, args);
                target.PointerExited += (_, args) =>
                {
                    if (!new Rect(Bounds.Size).Contains(args.GetPosition(this))) list.EndHover(this);
                };
                target.AddHandler(PointerPressedEvent, (_, _) => list.EndHover(this), RoutingStrategies.Tunnel);
                target.GotFocus += (_, _) => list.InvalidateRows();
                target.LostFocus += (_, _) => list.InvalidateRows();
                if (!listMode)
                    target.PropertyChanged += (_, args) =>
                    {
                        if (args.Property == IsPointerOverProperty) list.InvalidateRows();
                    };
            }
        }

        protected override Type StyleKeyOverride => typeof(Button);

        // Avalonia 11's composition target transforms the hit point into local coordinates.
        bool ICustomHitTest.HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (owner.mobileMode || !listMode || e.GetPosition(this).X >= PhotoListColumnLayout.SelectionWidth)
                base.OnPointerPressed(e);
        }

        private void StopHold()
        {
            holdTimer?.Stop();
            holdPointer = null;
        }

        private void StartSweep(object? sender, PointerPressedEventArgs e)
        {
            if (!owner.mobileMode || e.Pointer.Type != PointerType.Touch || owner.MobileSelectedCount == 0 || listMode || sweepPointer is not null)
                return;
            sweepPointer = e.Pointer;
            sweepOrigin = lastSweepPoint = e.GetPosition(owner);
            sweepPointer.Capture(Check);
            e.PreventGestureRecognition();
            e.Handled = true;
        }

        private void MoveSweep(object? sender, PointerEventArgs e)
        {
            if (sweepPointer != e.Pointer) return;
            var point = e.GetPosition(owner);
            if (sweptIds is null && ((Vector)(point - sweepOrigin)).Length < 10) return;
            if (sweptIds is null)
            {
                sweptIds = [];
                AddSweepId(MediaId);
            }
            var delta = (Vector)(point - lastSweepPoint);
            var steps = Math.Max(1, (int)Math.Ceiling(delta.Length / 12));
            for (var i = 1; i <= steps; i++)
            {
                if (owner.HitTestMediaId(lastSweepPoint + delta * (i / (double)steps)) is { } hitId)
                    AddSweepId(hitId);
            }
            lastSweepPoint = point;
            e.Handled = true;
        }

        private void AddSweepId(string id)
        {
            if (sweptIds is null || (owner.isSelected?.Invoke(id) ?? false) || sweptIds.Contains(id, StringComparer.Ordinal))
                return;
            sweptIds.Add(id);
            owner.SetSweepPreview(sweptIds);
        }

        private void FinishSweep(object? sender, PointerReleasedEventArgs e)
        {
            if (sweepPointer != e.Pointer) return;
            MoveSweep(sender, e);
            var ids = sweptIds?.ToArray();
            var tap = ids is null && new Rect(Check.Bounds.Size).Contains(e.GetPosition(Check)) ? MediaId : null;
            ResetSweep();
            if (ids is { Length: > 0 }) owner.SweepSelected?.Invoke(ids);
            else if (tap is not null && owner.Owns(this)) owner.Toggled?.Invoke(tap);
            e.Handled = true;
        }

        private void ResetSweep()
        {
            var contact = sweepPointer;
            sweepPointer = null;
            if (contact?.Captured == Check) contact.Capture(null);
            if (sweptIds is null) return;
            sweptIds = null;
            owner.SetSweepPreview(null);
        }

        internal void PositionTargets(Rect bounds, Point checkCenter)
        {
            if (interactionBounds == bounds) return;
            interactionBounds = bounds;
            Canvas.SetLeft(this, bounds.X);
            Canvas.SetTop(this, bounds.Y);
            Width = bounds.Width;
            Height = bounds.Height;
            Canvas.SetLeft(Check, checkCenter.X - Check.Width / 2);
            Canvas.SetTop(Check, checkCenter.Y - Check.Height / 2);
        }

        public void SetLayoutReady(bool ready)
        {
            if (IsHitTestVisible == ready) return;
            Focusable = IsHitTestVisible = Check.Focusable = Check.IsHitTestVisible = ready;
            Opacity = Check.Opacity = ready ? 1 : 0;
            if (!ready) CancelCachedRead();
        }

        public void ForgetRow() => Row = null;

        public void Present(DesktopAssetRow row, bool selected, bool current, bool hasWatermark)
        {
            updating = true;
            Check.IsChecked = selected;
            updating = false;
            Classes.Set("current", current);
            if (owner.mobileMode)
                AutomationProperties.SetName(Check, (selected ? "取消勾选 " : "勾选 ") + row.DisplayName);
            if (ReferenceEquals(Row, row) && HasWatermark == hasWatermark) return;
            Row = row;
            HasWatermark = hasWatermark;
            SourceText = row.External
                ? string.Join(" · ", new[]
                {
                    row.Facts?.Notes is { Pick: not PhotoPick.None } note ? PhotoPickOptions.Label(note.Pick) : null,
                    row.Facts?.Notes is { Favorite: true } ? "收藏" : null,
                    row.Facts?.Notes is { Rating: > 0 } stars ? $"★{stars.Rating}" : null,
                    row.Facts?.Notes is { ColorLabel: not Watermark.Shared.Models.WMPhotoColorLabel.None } color ? PhotoColorLabelOptions.Label(color.ColorLabel) : null
                }.OfType<string>())
                : row.SourceLabel ?? "";
            ModifiedText = row.Facts?.Modified is > 0 and var ticks && ticks <= DateTime.MaxValue.Ticks
                ? new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy/MM/dd HH:mm") : "—";
            SizeText = row.Facts?.SizeText ?? "—";
            TypeBadges = row.TypeBadges;
            TypeText = row.MergeGroup switch
            {
                { Kind: PhotoMergeKind.RawJpgPair } => string.Join(" + ", TypeBadges),
                { Kind: PhotoMergeKind.SubAlbum } group => $"{group.ReasonLabel} · {group.ShotCount}",
                _ => row.FileType
            };
            if (owner.mobileMode)
            {
                AutomationProperties.SetName(this, "查看 " + row.DisplayName);
                AutomationProperties.SetName(Check, (selected ? "取消勾选 " : "勾选 ") + row.DisplayName);
                var badge = owner.GetMobileTileBadges?.Invoke(row.Id).FormatBadge;
                AutomationProperties.SetHelpText(this, badge ?? "");
            }
            else
            {
                AutomationProperties.SetName(this, row.DisplayName);
                AutomationProperties.SetName(Check, "选择 " + row.DisplayName);
                var details = row.SourceDetails;
                ToolTip.SetTip(this, details ?? row.DisplayName);
                AutomationProperties.SetHelpText(this, hasWatermark ? (details is null ? "已设置水印" : $"已设置水印\n{details}") : details ?? "");
            }
        }

        private NativePreviewBitmapCache.Lease? thumbnailLease;
        private readonly NativePreviewBitmapCache.Lease?[] coverLeases = new NativePreviewBitmapCache.Lease?[3];

        private string? requestedKey;
        private int requestedPixels;
        private CancellationTokenSource? pending;
        private int cachedRequestPixels;
        private CancellationTokenSource? pendingCached;
        private string? requestedCoverKey;
        private int requestedCoverPixels;
        private CancellationTokenSource? pendingCovers;
        private int cachedCoverRequestPixels;
        private CancellationTokenSource? pendingCachedCovers;

        public void LoadThumbnail(DesktopAssetRow row, Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load,
            bool visible)
        {
            if (row.MergeGroup is { Kind: PhotoMergeKind.SubAlbum } subAlbum)
            {
                LoadSubAlbumCovers(row, subAlbum, load, visible);
                return;
            }
            ClearSubAlbumCovers();
            if (row.Offline)
            {
                if (requestedKey is not null || thumbnailLease is not null) SetThumbnail(null, null);
                return;
            }
            var key = row.ThumbnailKey ?? row.Id;
            var pixels = owner.ThumbnailPixels;
            if (!visible && owner.viewportIdle.IsEnabled) CancelCachedRead();
            if (requestedKey == key && requestedPixels >= pixels) return;
            if (requestedKey != key) SetThumbnail(null, null);
            else pending?.Cancel();
            // While dragging the zoom slider the final decode bucket is still unknown.
            // Fill newly revealed tiles from the cache and fetch any misses on release.
            if (owner.sizing && owner.acquireThumbnail is { } cached)
            {
                CancelCachedRead();
                if (cached(row) is not { } warm) return;
                requestedPixels = pixels;
                requestedKey = key;
                ShowThumbnail(warm.Bitmap, warm);
                return;
            }
            if (owner.viewportIdle.IsEnabled && owner.AcquireMovingThumbnail is { } quick)
            {
                if (requestedKey != key)
                {
                    requestedKey = key;
                    if (owner.acquireThumbnail?.Invoke(row) is { } warm)
                    {
                        requestedPixels = pixels;
                        ShowThumbnail(warm.Bitmap, warm);
                        return;
                    }
                    if (quick(row) is { } small)
                        ShowThumbnail(small.Bitmap, small, rememberRatio: false);
                }
                if (visible && cachedRequestPixels != pixels && owner.loadCachedThumbnail is { } loadCached)
                {
                    CancelCachedRead();
                    cachedRequestPixels = pixels;
                    LoadCachedThumbnail(row, pixels, loadCached);
                }
                return;
            }
            // The settled request can reuse an in-flight disk decode for the same size.
            if (cachedRequestPixels != pixels) CancelCachedRead();
            requestedPixels = pixels;
            requestedKey = key;
            LoadColdThumbnail(row, load);
        }

        private async void LoadCachedThumbnail(DesktopAssetRow row, int pixels,
            Func<DesktopAssetRow, int, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load)
        {
            using var request = new CancellationTokenSource();
            pendingCached = request;
            try
            {
                var lease = await load(row, pixels, request.Token);
                if (lease is null) return;
                if (request.IsCancellationRequested || requestedPixels > pixels) lease.Dispose();
                else
                {
                    requestedPixels = pixels;
                    ShowThumbnail(lease.Bitmap, lease);
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally { if (ReferenceEquals(pendingCached, request)) pendingCached = null; }
        }

        private async void LoadColdThumbnail(DesktopAssetRow row, Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load)
        {
            using var request = new CancellationTokenSource();
            pending = request;
            try
            {
                var lease = await load(row, request.Token);
                if (request.IsCancellationRequested) lease?.Dispose();
                else if (lease is not null || thumbnailLease is null) ShowThumbnail(lease?.Bitmap, lease);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally { if (ReferenceEquals(pending, request)) pending = null; }
        }

        private void LoadSubAlbumCovers(
            DesktopAssetRow row,
            PhotoMergeGroup subAlbum,
            Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load,
            bool visible)
        {
            if (requestedKey is not null || thumbnailLease is not null)
            {
                pending?.Cancel();
                CancelCachedRead();
                requestedKey = null;
                requestedPixels = 0;
                ShowThumbnail(null, null, rememberRatio: false);
            }
            if (row.Offline || subAlbum.CoverRows.Length == 0)
            {
                ClearSubAlbumCovers();
                return;
            }

            var covers = subAlbum.CoverRows;
            var count = Math.Min(3, covers.Length);
            var pixels = owner.ThumbnailPixels;
            var key = string.Join(";", covers.Take(count).Select(c => c.ThumbnailKey ?? c.Id));
            if (!visible && owner.viewportIdle.IsEnabled) CancelCachedCoverRead();
            if (requestedCoverKey == key && requestedCoverPixels >= pixels) return;
            if (requestedCoverKey != key) ClearSubAlbumCovers();
            else pendingCovers?.Cancel();

            var missingSlots = new List<(int Slot, DesktopAssetRow CoverRow)>(count);
            for (var i = 0; i < count; i++)
            {
                var coverRow = covers[i];
                if (owner.acquireThumbnail?.Invoke(coverRow) is { } warm)
                {
                    SetCoverSlot(i, warm.Bitmap, warm);
                }
                else
                {
                    if (owner.AcquireMovingThumbnail?.Invoke(coverRow) is { } quick && CoverPixels[i] is null)
                        SetCoverSlot(i, quick.Bitmap, quick);
                    missingSlots.Add((i, coverRow));
                }
            }

            requestedCoverKey = key;
            if (missingSlots.Count == 0)
            {
                CancelCachedCoverRead();
                requestedCoverPixels = pixels;
                return;
            }
            // While dragging the zoom slider or actively scrolling, leave requestedCoverPixels unset
            // for missing slots so settling after sizing/scroll triggers the cold cover decode.
            if (owner.sizing)
            {
                CancelCachedCoverRead();
                return;
            }
            if (owner.viewportIdle.IsEnabled && owner.AcquireMovingThumbnail is not null)
            {
                if (visible && cachedCoverRequestPixels != pixels && owner.loadCachedThumbnail is { } loadCached)
                {
                    CancelCachedCoverRead();
                    cachedCoverRequestPixels = pixels;
                    LoadCachedSubAlbumCovers(missingSlots, pixels, loadCached);
                }
                return;
            }

            if (cachedCoverRequestPixels != pixels) CancelCachedCoverRead();
            requestedCoverPixels = pixels;
            LoadColdSubAlbumCovers(missingSlots, load);
        }

        private async void LoadCachedSubAlbumCovers(
            List<(int Slot, DesktopAssetRow CoverRow)> slots,
            int pixels,
            Func<DesktopAssetRow, int, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load)
        {
            using var request = new CancellationTokenSource();
            pendingCachedCovers = request;
            try
            {
                var loaded = 0;
                foreach (var (slot, coverRow) in slots)
                {
                    if (request.IsCancellationRequested) return;
                    var lease = await load(coverRow, pixels, request.Token);
                    if (lease is null) continue;
                    if (request.IsCancellationRequested || requestedCoverPixels > pixels)
                    {
                        lease.Dispose();
                        return;
                    }
                    SetCoverSlot(slot, lease.Bitmap, lease);
                    loaded++;
                }
                if (!request.IsCancellationRequested && loaded == slots.Count && requestedCoverPixels < pixels)
                    requestedCoverPixels = pixels;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally { if (ReferenceEquals(pendingCachedCovers, request)) pendingCachedCovers = null; }
        }

        private async void LoadColdSubAlbumCovers(
            List<(int Slot, DesktopAssetRow CoverRow)> slots,
            Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load)
        {
            using var request = new CancellationTokenSource();
            pendingCovers = request;
            try
            {
                foreach (var (slot, coverRow) in slots)
                {
                    if (request.IsCancellationRequested) return;
                    var lease = await load(coverRow, request.Token);
                    if (request.IsCancellationRequested)
                    {
                        lease?.Dispose();
                        return;
                    }
                    if (lease is not null)
                        SetCoverSlot(slot, lease.Bitmap, lease);
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally { if (ReferenceEquals(pendingCovers, request)) pendingCovers = null; }
        }

        private void SetCoverSlot(int slot, IImage? image, NativePreviewBitmapCache.Lease? lease)
        {
            if (slot < 0 || slot >= coverLeases.Length) { lease?.Dispose(); return; }
            if (ReferenceEquals(CoverPixels[slot], image))
            {
                if (ReferenceEquals(coverLeases[slot], lease)) return;
                if (coverLeases[slot] is not null && lease is not null) { lease.Dispose(); return; }
            }
            var previous = coverLeases[slot];
            coverLeases[slot] = lease;
            CoverPixels[slot] = image;
            owner.InvalidateRows();
            previous?.Dispose();
        }

        private void ClearSubAlbumCovers()
        {
            pendingCovers?.Cancel();
            pendingCovers = null;
            CancelCachedCoverRead();
            requestedCoverKey = null;
            requestedCoverPixels = 0;
            var changed = false;
            for (var i = 0; i < coverLeases.Length; i++)
            {
                if (coverLeases[i] is not null || CoverPixels[i] is not null) changed = true;
                var prev = coverLeases[i];
                coverLeases[i] = null;
                CoverPixels[i] = null;
                prev?.Dispose();
            }
            if (changed) owner.InvalidateRows();
        }

        private void CancelCachedCoverRead()
        {
            if (pendingCachedCovers is not { } request) return;
            pendingCachedCovers = null;
            cachedCoverRequestPixels = 0;
            request.Cancel();
        }

        public void SetThumbnail(IImage? image, NativePreviewBitmapCache.Lease? lease)
        {
            StopHold();
            ResetSweep();
            holdConsumed = false;
            pending?.Cancel();
            CancelCachedRead();
            ClearSubAlbumCovers();
            requestedKey = null;
            requestedPixels = 0;
            cachedRequestPixels = 0;
            ShowThumbnail(image, lease);
        }

        private void CancelCachedRead()
        {
            if (pendingCached is not { } request) return;
            pendingCached = null;
            cachedRequestPixels = 0;
            request.Cancel();
        }

        private void ShowThumbnail(IImage? image, NativePreviewBitmapCache.Lease? lease, bool rememberRatio = true)
        {
            if (ReferenceEquals(Pixels, image))
            {
                if (ReferenceEquals(thumbnailLease, lease)) return;
                if (thumbnailLease is not null && lease is not null) { lease.Dispose(); return; }
            }
            var previous = thumbnailLease;
            thumbnailLease = lease;
            Pixels = image;
            if (owner.mobileMode) owner.drawing.InvalidateVisual();
            else owner.InvalidateRows();
            if (rememberRatio && image is not null && owner.indices.TryGetValue(MediaId, out var index))
                owner.RememberRatio(owner.items[index], image);
            previous?.Dispose();
        }

    }

    internal sealed class TileCheck : CheckBox, ICustomHitTest
    {
        internal Tile Tile { get; }

        internal TileCheck(Tile tile)
        {
            Tile = tile;
            Template = null;
            Padding = default;
            MinWidth = MinHeight = 0;
            FocusAdorner = null;
        }

        protected override Type StyleKeyOverride => typeof(CheckBox);

        bool ICustomHitTest.HitTest(Point point) => new Rect(Bounds.Size).Contains(point);
    }
}
