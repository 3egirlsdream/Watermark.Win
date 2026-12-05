using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Rendering;

namespace Watermark.Avalonia.Controls;

internal sealed partial class FastFileList
{
    // The row surface is painted by the list. Native targets carry input, focus and automation.
    internal sealed class Tile : Button, ICustomHitTest
    {
        private readonly FastFileList owner;
        private readonly bool listMode;
        private Rect interactionBounds;
        private bool updating;
        public DesktopAssetRow? Row { get; private set; }
        public string SourceText { get; private set; } = "";
        public string ModifiedText { get; private set; } = "—";
        public string SizeText { get; private set; } = "—";
        public string TypeText { get; private set; } = "";
        public bool HasWatermark { get; private set; }
        public IImage? Pixels { get; private set; }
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
            Check = new TileCheck(this)
            {
                Width = 22,
                Height = 22,
                Classes = { "desktop-media-selection" }
            };
            AutomationProperties.SetAutomationId(Check, "desktop-media-check");
            Check.IsCheckedChanged += (_, _) =>
            {
                if (!updating && list.Owns(this)) list.Toggled?.Invoke(MediaId);
                list.InvalidateRows();
            };
            AutomationProperties.SetAutomationId(this, "desktop-media-open");
            Click += (_, _) => { if (list.Owns(this)) list.Selected?.Invoke(MediaId); };
            DoubleTapped += (_, args) =>
            {
                if ((!listMode || args.GetPosition(this).X >= PhotoListColumnLayout.SelectionWidth) && list.Owns(this))
                    list.Activated?.Invoke(MediaId);
            };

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
            if (!listMode || e.GetPosition(this).X >= PhotoListColumnLayout.SelectionWidth)
                base.OnPointerPressed(e);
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
            if (ReferenceEquals(Row, row) && HasWatermark == hasWatermark) return;
            Row = row;
            HasWatermark = hasWatermark;
            SourceText = row.External
                ? string.Join(" · ", new[]
                {
                    row.Facts?.Notes is { Pick: not PhotoPick.None } note ? PhotoPickOptions.Label(note.Pick) : null,
                    row.Facts?.Notes is { Favorite: true } ? "收藏" : null,
                    row.Facts?.Notes is { Rating: > 0 } stars ? $"★{stars.Rating}" : null
                }.OfType<string>())
                : row.SourceLabel ?? "";
            ModifiedText = row.Facts?.Modified is > 0 and var ticks && ticks <= DateTime.MaxValue.Ticks
                ? new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy/MM/dd HH:mm") : "—";
            SizeText = row.Facts?.SizeText ?? "—";
            TypeText = row.FileType;
            AutomationProperties.SetName(this, row.DisplayName);
            AutomationProperties.SetName(Check, "选择 " + row.DisplayName);
            var details = row.SourceDetails;
            ToolTip.SetTip(this, details ?? row.DisplayName);
            AutomationProperties.SetHelpText(this, hasWatermark ? (details is null ? "已设置水印" : $"已设置水印\n{details}") : details ?? "");
        }

        private NativePreviewBitmapCache.Lease? thumbnailLease;

        private string? requestedKey;
        private int requestedPixels;
        private CancellationTokenSource? pending;
        private int cachedRequestPixels;
        private CancellationTokenSource? pendingCached;

        public void LoadThumbnail(DesktopAssetRow row, Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load,
            bool visible)
        {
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

        public void SetThumbnail(IImage? image, NativePreviewBitmapCache.Lease? lease)
        {
            pending?.Cancel();
            CancelCachedRead();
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
            owner.InvalidateRows();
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
