using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

/// <summary>Full album contents, loaded only when the user opens an album from the preview tab.</summary>
public sealed class MobileSystemAlbumPhotosPage : UserControl, IMobileSafeAreaAware, IMobileAsyncPage, IMobileTransitionAware
{
    private readonly MobileGalleryShell shell;
    private readonly MobileThumbnailAndMetadataService imaging;
    private readonly IMobileSystemPhotoLibrary library;
    private readonly string albumId;
    private readonly string albumName;
    private readonly FastFileList photos = new() { MobileMode = true, BottomPadding = 24 };
    private readonly ScrollViewer scroll;
    private readonly Border top = new();
    private readonly Border titlePill;
    private readonly TextBlock titleText;
    private readonly Border? backCircle;
    private readonly TextBlock status = MutedText("正在读取相册照片…", 13);
    private readonly ProgressBar progressBar = new() { Height = 4, Minimum = 0, Maximum = 1, IsIndeterminate = true, Width = 198 };
    private readonly StackPanel loading = new() { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly DispatcherTimer loadingRevealTimer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly Progress<MobilePhotoLibraryProgress> progress;
    private readonly TextBlock count = MutedText("", 12);
    private readonly MobileTaskGroup work = new();
    private readonly CancellationTokenSource lifetime = new();
    private MobilePhotoEntry[] entries = [];
    private Dictionary<string, MobilePhotoEntry> byId = new(StringComparer.Ordinal);
    private string? loadError;
    private Thickness safe;
    private bool loadStarted;
    private bool loadCompleted;
    private bool headerScrolled;
    private bool disposed;

    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;

    public MobileSystemAlbumPhotosPage(MobileGalleryShell shell, MobileThumbnailAndMetadataService imaging,
        IMobileSystemPhotoLibrary library, string albumId, string albumName)
    {
        this.shell = shell; this.imaging = imaging; this.library = library; this.albumId = albumId; this.albumName = albumName;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        Token(this, BackgroundProperty, "WindowBackgroundBrush");
        photos.SetAppearance(new PhotoGridAppearance(Size: 120, Compact: false, NameOutside: false,
            Density: PhotoGridDensity.Compact, GlassCaption: false), animate: false);
        photos.MobileColumns = 3;
        photos.SetThumbnailPixels(320);
        photos.Selected += OpenPhoto;
        photos.AcquireMovingThumbnail = row => byId.TryGetValue(row.Id, out var entry)
            ? imaging.TryAcquireAnyCachedThumbnail(entry) : null;
        photos.MobileColumnsChanged += _ => UpdateThumbnailPixels();
        photos.SizeChanged += (_, _) => UpdateThumbnailPixels();
        scroll = Scroll(photos);
        progress = new(OnProgress);
        status.HorizontalAlignment = HorizontalAlignment.Center;
        status.VerticalAlignment = VerticalAlignment.Center;
        loading.Children.Add(progressBar);
        loading.Children.Add(status);

        var back = ChromeCircleButton("返回相册", "caret-left", () => _ = shell.RunAsync(async () => await shell.PopPageAsync()), scrolled: false);
        backCircle = back.Content as Border;
        titleText = Text(albumName, 18, true);
        titleText.FontWeight = FontWeight.Bold;
        titleText.MaxWidth = 200;
        count.FontSize = 12;
        Token(count, TextBlock.ForegroundProperty, "TextSecondaryBrush");
        var titleRow = Row(6, titleText, count);
        titleRow.VerticalAlignment = VerticalAlignment.Center;
        titlePill = FrostedSurface(
            titleRow,
            new CornerRadius(18),
            tone: FrostedGlassTone.Floating,
            shadow: FrostedShadowLevel.Floating,
            liveBlur: false,
            blurSigma: 16,
            padding: new Thickness(2, 0),
            active: false);
        titlePill.Height = 36;
        titlePill.VerticalAlignment = VerticalAlignment.Center;
        titlePill.HorizontalAlignment = HorizontalAlignment.Left;
        var leftGroup = Row(6, back, titlePill);
        leftGroup.VerticalAlignment = VerticalAlignment.Center;
        var bar = new Grid { Height = 54, Margin = new Thickness(14, 0, 14, 0), Children = { leftGroup } };
        top.Child = bar;
        top.VerticalAlignment = VerticalAlignment.Top;
        top.ZIndex = 2;
        ApplyScrollGlassBar(top, scrolled: false);
        top.SizeChanged += (_, _) => UpdateScrollTopPadding();
        photos.ScrollOffsetChanged += UpdateHeaderGlass;

        var layout = new Grid { Children = { scroll, loading, top } };
        Content = layout;
        loadingRevealTimer.Tick += (_, _) =>
        {
            loadingRevealTimer.Stop();
            if (!disposed && !loadCompleted) loading.IsVisible = true;
        };
        OnPageTransitionSettled();
    }

    private void UpdateHeaderGlass(double offsetY)
    {
        var scrolled = offsetY > 12;
        if (headerScrolled == scrolled) return;
        headerScrolled = scrolled;
        ApplyScrollGlassBar(top, scrolled);
        if (backCircle is not null) StyleTitlebarIconCircle(backCircle, scrolled);
        if (GetFrostedBackdrop(titlePill) is { } pillGlass)
        {
            pillGlass.Active = scrolled;
            pillGlass.LiveBlur = scrolled;
        }
        if (GetFrostedContentHost(titlePill) is { } pillHost)
            pillHost.Padding = scrolled ? new Thickness(12, 0) : new Thickness(2, 0);
        titleText.FontSize = scrolled ? 15 : 18;
        count.FontSize = scrolled ? 11.5 : 12;
    }

    private void UpdateScrollTopPadding()
    {
        var height = top.Bounds.Height > 1 ? top.Bounds.Height : safe.Top + 54;
        photos.TopPadding = height + 8;
    }

    public void OnPageTransitionSettled()
    {
        if (disposed || loadStarted) return;
        loadStarted = true;
        loadingRevealTimer.Start();
        PendingLoad = work.Run(LoadAsync);
    }

    private void OnProgress(MobilePhotoLibraryProgress value)
    {
        if (disposed) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnProgress(value));
            return;
        }
        var determinate = value.Total > 0;
        progressBar.IsIndeterminate = !determinate;
        if (determinate) progressBar.Value = value.Fraction;
        status.Text = determinate ? $"正在读取 {value.Completed:N0} / {value.Total:N0} 张照片…" : $"正在读取照片… 已扫描 {value.Completed:N0} 张";
    }

    private async Task LoadAsync()
    {
        try
        {
            entries = (await library.GetPhotosAsync(albumId, progress, lifetime.Token).ConfigureAwait(true)).ToArray();
            if (disposed) return;
            byId = entries.ToDictionary(entry => entry.EntryId, StringComparer.Ordinal);
            var rows = entries.Select(entry =>
            {
                var thumbnailKey = FormattableString.Invariant($"{entry.EntryId}|{entry.FileSize}|{entry.ModifiedUnixMs}");
                return new DesktopAssetRow(entry.EntryId, entry.DisplayName, false, ThumbnailKey: thumbnailKey,
                    Facts: new(Bytes: entry.FileSize >= 0 ? entry.FileSize : null,
                        Created: entry.CreatedUnixMs > 0 ? entry.CreatedUnixMs : null,
                        Modified: entry.ModifiedUnixMs > 0 ? entry.ModifiedUnixMs : null));
            }).ToArray();
            var snapshot = new PhotoListSnapshot(rows, new PhotoListOptions(PhotoSort.Taken, true), PhotoFilter.All);
            photos.IsMobileSelectionMode = false;
            photos.Present(rows, null, _ => null, null,
                row => byId.TryGetValue(row.Id, out var entry) ? imaging.TryAcquireCachedThumbnail(entry, photos.ThumbnailPixels) : null,
                (row, ct) => byId.TryGetValue(row.Id, out var entry)
                    ? imaging.GetThumbnailAsync(entry, photos.ThumbnailPixels, ct) : Task.FromResult<NativePreviewBitmapCache.Lease?>(null),
                null,
                (row, pixels, ct) => byId.TryGetValue(row.Id, out var entry)
                    ? imaging.GetDiskCachedThumbnailAsync(entry, pixels, ct) : Task.FromResult<NativePreviewBitmapCache.Lease?>(null),
                snapshot);
            count.Text = $"{entries.Length} 张照片";
            loadCompleted = true;
            loadingRevealTimer.Stop();
            loading.IsVisible = false;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (disposed) return;
            Console.Error.WriteLine("读取系统相册照片失败 " + ex.GetType().Name);
            loadCompleted = true;
            loadingRevealTimer.Stop();
            loadError = "无法读取相册照片。请检查相册访问权限。";
            progressBar.IsVisible = false;
            status.Text = loadError;
            loading.IsVisible = true;
            count.Text = "读取失败";
        }
    }

    private void OpenPhoto(string id)
    {
        if (!byId.TryGetValue(id, out var entry)) return;
        var index = Array.FindIndex(entries, item => item.EntryId == entry.EntryId);
        if (index >= 0) shell.PushPage(new MobilePhotoViewerPage(shell, imaging, entries, index));
    }

    private void UpdateThumbnailPixels()
    {
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var edgePx = photos.MobileCellEdge * scale;
        photos.SetThumbnailPixels(edgePx <= 170 ? 160 : edgePx <= 340 ? 320 : 480);
    }

    public void ApplySafeArea(Thickness padding)
    {
        safe = MobileSafeArea.Normalize(padding);
        top.Padding = new Thickness(safe.Left, safe.Top, safe.Right, 0);
        scroll.Padding = new Thickness(0, 0, 0, Math.Max(safe.Bottom, 12));
        UpdateScrollTopPadding();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        loadingRevealTimer.Stop();
        lifetime.Cancel();
        photos.ClearThumbnails();
        photos.Present([], null, _ => null, null);
        PendingDisposal = DrainAsync();
    }

    private async Task DrainAsync()
    {
        try { await work.DrainAsync(); }
        finally { lifetime.Dispose(); }
    }
}
