using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

internal sealed partial class FastFileList
{
    // The row surface is painted by the list. Native targets carry input, focus and automation.
    internal sealed class Tile : Grid
    {
        private static readonly FuncControlTemplate<Button> OpenTemplate =
            new((_, _) => new Border { Background = Brushes.Transparent });
        private static readonly FuncControlTemplate<CheckBox> CheckTemplate =
            new((_, _) => new Border { Background = Brushes.Transparent });

        private readonly FastFileList owner;
        private bool updating;
        public DesktopAssetRow? Row { get; private set; }
        public string SourceText { get; private set; } = "";
        public string ModifiedText { get; private set; } = "—";
        public string SizeText { get; private set; } = "—";
        public string TypeText { get; private set; } = "";
        public bool HasWatermark { get; private set; }
        public IImage? Pixels { get; private set; }
        public Button Open { get; }
        public CheckBox Check { get; }
        public string MediaId { get; set; }
        public int Index { get; set; }
        public bool ShowsSourceBadge(bool grid) => SourceText.Length > 0 &&
            (!grid || Row is { External: true } or { Imported: true, SourceFolder: not null });

        public Tile(FastFileList list, string mediaId, int index, bool listMode)
        {
            owner = list;
            MediaId = mediaId;
            Index = index;
            Open = new Button
            {
                Template = OpenTemplate,
                Padding = default,
                MinWidth = 0,
                MinHeight = 0,
                FocusAdorner = null,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            Check = new CheckBox
            {
                Template = CheckTemplate,
                Width = 22,
                Height = 22,
                Padding = default,
                MinWidth = 0,
                MinHeight = 0,
                FocusAdorner = null,
                Classes = { "desktop-media-selection" },
                HorizontalAlignment = listMode ? HorizontalAlignment.Center : HorizontalAlignment.Right,
                VerticalAlignment = listMode ? VerticalAlignment.Center : VerticalAlignment.Top,
                Margin = listMode ? default : new Thickness(6)
            };
            if (listMode)
            {
                ColumnDefinitions = new ColumnDefinitions { new(PhotoListColumnLayout.SelectionWidth, GridUnitType.Pixel), new(1, GridUnitType.Star) };
                SetColumn(Open, 1);
            }
            Children.Add(Open);
            Children.Add(Check);
            AutomationProperties.SetAutomationId(Check, "desktop-media-check");
            Check.IsCheckedChanged += (_, _) =>
            {
                if (!updating && list.Owns(this)) list.Toggled?.Invoke(MediaId);
                list.InvalidateRows();
            };
            Check.GotFocus += (_, _) => list.InvalidateRows();
            Check.LostFocus += (_, _) => list.InvalidateRows();
            AutomationProperties.SetAutomationId(Open, "desktop-media-open");
            Open.Click += (_, _) => { if (list.Owns(this)) list.Selected?.Invoke(MediaId); };
            Open.DoubleTapped += (_, _) => { if (list.Owns(this)) list.Activated?.Invoke(MediaId); };
            Open.GotFocus += (_, _) => list.InvalidateRows();
            Open.LostFocus += (_, _) => list.InvalidateRows();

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

            PointerEntered += (_, args) => list.BeginHover(this, args);
            PointerMoved += (_, args) => list.BeginHover(this, args);
            PointerExited += (_, _) => list.EndHover(this);
            if (!listMode)
                PropertyChanged += (_, args) =>
                {
                    if (args.Property == IsPointerOverProperty || args.Property == IsKeyboardFocusWithinProperty)
                        list.InvalidateRows();
                };
            AddHandler(PointerPressedEvent, (_, _) => list.EndHover(this), RoutingStrategies.Tunnel);
            AutomationProperties.SetAutomationId(this, "desktop-media-tile");
        }

        public void SetLayoutReady(bool ready)
        {
            if (IsHitTestVisible == ready) return;
            IsHitTestVisible = ready;
            Opacity = ready ? 1 : 0;
            Open.Focusable = Check.Focusable = ready;
            if (!ready) CancelCachedRead();
        }

        public void ForgetRow() => Row = null;

        public void Present(DesktopAssetRow row, bool selected, bool current, bool hasWatermark)
        {
            updating = true;
            Check.IsChecked = selected;
            updating = false;
            Open.Classes.Set("current", current);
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
            AutomationProperties.SetName(Open, row.DisplayName);
            AutomationProperties.SetName(Check, "选择 " + row.DisplayName);
            var details = row.SourceDetails;
            ToolTip.SetTip(Open, details ?? row.DisplayName);
            AutomationProperties.SetHelpText(Open, hasWatermark ? (details is null ? "已设置水印" : $"已设置水印\n{details}") : details ?? "");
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
}
