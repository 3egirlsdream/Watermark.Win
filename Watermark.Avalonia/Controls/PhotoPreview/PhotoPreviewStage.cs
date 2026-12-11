using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkiaSharp;

namespace Watermark.Avalonia.Controls;

/// <summary>
/// Shared image-only preview stage used by Gallery View, Built-in Image Viewer, and Spacebar QuickLook.
/// Strictly reuses Watermark's existing NativePreviewBitmapCache leases without creating a parallel decoder.
/// </summary>
public sealed class PhotoPreviewStage : UserControl
{
    public const int StagePreviewEdge = 1600;
    private static readonly double[] ZoomLevels = [1.0, 1.5, 2.0, 3.0, 4.0];

    private static readonly HashSet<string> TransparentImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".ico", ".svg", ".svgz", ".webp", ".gif", ".icns", ".tif", ".tiff"
    };

    private readonly Grid root = new() { ClipToBounds = true };
    private readonly Grid canvasHost = new() { ClipToBounds = true };
    private readonly GalleryImageCanvas fitCanvas = new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        IsVisible = false
    };
    private readonly GalleryImageCanvas zoomedCanvas = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        InnerMargin = 10,
        IsVisible = false
    };
    private readonly ScrollViewer zoomedScroll;
    private readonly GallerySkeletonView loadingSkeleton = new()
    {
        Mode = GallerySkeletonMode.StagePhoto,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        IsVisible = false
    };
    private readonly StackPanel statusOverlay;
    private readonly PhosphorIcon brokenIcon = new("image-broken", "light") { Width = 32, Height = 32, IsVisible = false };
    private readonly TextBlock statusTitle = new()
    {
        FontSize = 13, FontWeight = FontWeight.Medium, Foreground = StudioTheme.InkPrimary,
        HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360
    };
    private readonly TextBlock statusDetail = new()
    {
        FontSize = 11.5, Foreground = StudioTheme.InkMuted,
        HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap, MaxWidth = 360
    };
    private readonly Border previousSlot;
    private readonly Border nextSlot;
    private readonly Button previousButton;
    private readonly Button nextButton;

    private NativePreviewBitmapCache.Lease? currentLease;
    private CancellationTokenSource? loadCts;
    private CancellationTokenSource? fullResCts;
    private CancellationTokenSource? prefetchCts;
    private int loadVersion;
    private DesktopAssetRow? currentRow;
    private int rotationDegrees;
    private bool showCheckerboard;
    private bool? checkerboardOverride;
    private double zoomFactor = 1.0;
    private bool hasFullResLease;
    private bool isPanning;
    private Point panStartPoint;
    private Vector panStartOffset;

    public Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? TryAcquireInstant { get; set; }
    public Func<DesktopAssetRow, int, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? LoadStageAsync { get; set; }
    public Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? LoadFullResolutionAsync { get; set; }
    public Func<DesktopAssetRow, CancellationToken, Task>? PrefetchAsync { get; set; }
    public Func<bool>? ReduceMotion { get; set; }
    public bool AllowWheelZoom { get; set; } = true;

    public DesktopAssetRow? CurrentRow => currentRow;
    public bool HasImage => currentLease is not null && (fitCanvas.IsVisible || zoomedScroll.IsVisible);
    public PixelSize? DisplayedPixelSize => currentLease?.Bitmap.PixelSize;
    public int RotationDegrees => rotationDegrees;
    public bool IsZoomed => zoomFactor > 1.01 && zoomedScroll.IsVisible;
    public double ZoomFactor => zoomFactor;
    public bool ShowCheckerboard
    {
        get => showCheckerboard;
        set
        {
            if (showCheckerboard == value) return;
            showCheckerboard = value;
            SyncCanvasProperties();
            StateChanged?.Invoke();
        }
    }

    public event Action? StateChanged;
    public event Action? PreviousRequested;
    public event Action? NextRequested;

    public PhotoPreviewStage()
    {
        zoomedScroll = new ScrollViewer
        {
            IsVisible = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { zoomedCanvas }
            }
        };

        TextElement.SetForeground(brokenIcon, StudioTheme.InkMuted);
        statusOverlay = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            IsVisible = false,
            Children = { brokenIcon, statusTitle, statusDetail }
        };

        canvasHost.Children.Add(fitCanvas);
        canvasHost.Children.Add(zoomedScroll);
        canvasHost.Children.Add(loadingSkeleton);
        canvasHost.Children.Add(statusOverlay);

        (previousSlot, previousButton) = CreateStepControl("上一张", "caret-left", HorizontalAlignment.Left, () => PreviousRequested?.Invoke());
        (nextSlot, nextButton) = CreateStepControl("下一张", "caret-right", HorizontalAlignment.Right, () => NextRequested?.Invoke());

        root.Children.Add(canvasHost);
        root.Children.Add(previousSlot);
        root.Children.Add(nextSlot);
        Content = root;

        fitCanvas.DoubleTapped += (_, e) =>
        {
            if (!HasImage) return;
            ToggleZoom();
            e.Handled = true;
        };
        zoomedCanvas.DoubleTapped += (_, e) =>
        {
            if (!HasImage) return;
            ToggleZoom();
            e.Handled = true;
        };

        zoomedScroll.AddHandler(PointerPressedEvent, OnZoomedPointerPressed, RoutingStrategies.Tunnel);
        zoomedScroll.AddHandler(PointerMovedEvent, OnZoomedPointerMoved, RoutingStrategies.Tunnel);
        zoomedScroll.AddHandler(PointerReleasedEvent, OnZoomedPointerReleased, RoutingStrategies.Tunnel);
        zoomedScroll.PointerCaptureLost += (_, _) => EndPan();

        canvasHost.AddHandler(PointerWheelChangedEvent, OnStageWheel, RoutingStrategies.Tunnel);
        canvasHost.SizeChanged += (_, _) =>
        {
            if (IsZoomed) SizeZoomedCanvas();
        };

        DetachedFromVisualTree += (_, _) => Clear();
    }

    public void SetStageMargins(Thickness contentMargin, Thickness previousMargin, Thickness nextMargin)
    {
        canvasHost.Margin = contentMargin;
        previousSlot.Margin = previousMargin;
        nextSlot.Margin = nextMargin;
    }

    public void SetInteracting(bool interacting)
    {
        fitCanvas.IsInteracting = interacting;
        zoomedCanvas.IsInteracting = interacting;
    }

    public void SetNavigationState(bool canPrevious, bool canNext)
    {
        previousSlot.IsVisible = canPrevious;
        previousButton.IsEnabled = canPrevious;
        nextSlot.IsVisible = canNext;
        nextButton.IsEnabled = canNext;
    }

    public void SetCheckerboardOverride(bool? enabled)
    {
        checkerboardOverride = enabled;
        if (enabled.HasValue)
            ShowCheckerboard = enabled.Value;
    }

    public void ResetSessionOverrides() => checkerboardOverride = null;

    public void UpdateRowMetadata(DesktopAssetRow row)
    {
        if (currentRow is not null && string.Equals(currentRow.Id, row.Id, StringComparison.Ordinal))
            currentRow = row;
    }

    public async Task<bool> ShowAsync(DesktopAssetRow row, int debounceMs = 0, int stepDirection = 0, DesktopAssetRow? prefetchRow = null)
    {
        CancelInFlight();
        var version = ++loadVersion;
        currentRow = row;
        rotationDegrees = 0;
        zoomFactor = 1.0;
        hasFullResLease = false;
        showCheckerboard = checkerboardOverride ?? IsTransparentExtension(row.DisplayName);

        if (row.Offline)
        {
            ReleaseCurrentLease();
            ShowStatus(loading: false, broken: true, row.DisplayName, "外置图库当前离线，连接设备后即可查看原图。");
            StateChanged?.Invoke();
            return false;
        }

        // 1. Instant zero-decode paint from existing NativePreviewBitmapCache if warm.
        var instant = TryAcquireInstant?.Invoke(row);
        if (instant is not null)
        {
            SetCurrentLease(instant, fullResolution: false);
            HideStatus();
            if (stepDirection != 0)
                FKViewMotion.AnimateEnter(canvasHost, fromX: stepDirection * 14, fromOpacity: 0.35, durationMs: FKViewMotion.FastDurationMs, reduceMotion: ReduceMotion);
            StateChanged?.Invoke();
        }
        else
        {
            ReleaseCurrentLease();
            if (row.Facts?.Photo is { Width: > 0 and var w, Height: > 0 and var h })
                loadingSkeleton.AspectRatio = (double)w / h;
            else
                loadingSkeleton.AspectRatio = 4.0 / 3.0;
            ShowStatus(loading: true, broken: false, row.DisplayName, "正在读取图片…");
            StateChanged?.Invoke();
        }

        var cts = loadCts = new CancellationTokenSource();
        var token = cts.Token;

        try
        {
            if (debounceMs > 0)
                await Task.Delay(debounceMs, token);

            var loaded = LoadStageAsync is not null
                ? await LoadStageAsync(row, StagePreviewEdge, token)
                : null;

            if (token.IsCancellationRequested || version != loadVersion)
            {
                loaded?.Dispose();
                return false;
            }

            if (loaded is null)
            {
                if (currentLease is null)
                {
                    ShowStatus(loading: false, broken: true, row.DisplayName, "无法读取该图片");
                    StateChanged?.Invoke();
                    return false;
                }
                return true;
            }

            var hadInstant = currentLease is not null;
            SetCurrentLease(loaded, fullResolution: false);
            HideStatus();
            if (!hadInstant)
                FKViewMotion.AnimateEnter(canvasHost, fromX: stepDirection * 14, fromOpacity: 0.25, durationMs: 170, reduceMotion: ReduceMotion);
            StateChanged?.Invoke();

            if (prefetchRow is not null && PrefetchAsync is not null)
                _ = PrefetchNextAsync(prefetchRow, version);

            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch
        {
            if (version == loadVersion && !token.IsCancellationRequested && currentLease is null)
            {
                ShowStatus(loading: false, broken: true, row.DisplayName, "图片加载失败");
                StateChanged?.Invoke();
            }
            return false;
        }
    }

    public void Clear()
    {
        CancelInFlight();
        loadVersion++;
        currentRow = null;
        rotationDegrees = 0;
        zoomFactor = 1.0;
        hasFullResLease = false;
        ReleaseCurrentLease();
        HideStatus();
        SetNavigationState(false, false);
        StateChanged?.Invoke();
    }

    public void ToggleZoom()
    {
        if (!HasImage) return;
        SetZoomFactor(IsZoomed ? 1.0 : 2.0);
    }

    public void ResetZoom()
    {
        if (!IsZoomed) return;
        SetZoomFactor(1.0);
    }

    public void ZoomIn()
    {
        if (!HasImage) return;
        foreach (var level in ZoomLevels)
        {
            if (level > zoomFactor + 0.05)
            {
                SetZoomFactor(level);
                return;
            }
        }
    }

    public void ZoomOut()
    {
        if (!HasImage) return;
        for (var i = ZoomLevels.Length - 1; i >= 0; i--)
        {
            if (ZoomLevels[i] < zoomFactor - 0.05)
            {
                SetZoomFactor(ZoomLevels[i]);
                return;
            }
        }
        SetZoomFactor(1.0);
    }

    public void SetZoomFactor(double target)
    {
        if (!HasImage || currentLease is null) return;
        var clamped = Math.Clamp(target, 1.0, 4.0);
        if (clamped < 1.05) clamped = 1.0;
        if (Math.Abs(clamped - zoomFactor) < 0.01) return;

        var wasZoomed = IsZoomed;
        var prevExtent = zoomedScroll.Extent;
        var prevOffset = zoomedScroll.Offset;
        var viewport = zoomedScroll.Viewport;
        var centerFracX = wasZoomed && prevExtent.Width > 1 ? (prevOffset.X + viewport.Width / 2) / prevExtent.Width : 0.5;
        var centerFracY = wasZoomed && prevExtent.Height > 1 ? (prevOffset.Y + viewport.Height / 2) / prevExtent.Height : 0.5;

        zoomFactor = clamped;
        var zoomed = zoomFactor > 1.01;
        if (zoomed)
        {
            zoomedCanvas.Source = currentLease.Bitmap;
            zoomedCanvas.IsVisible = true;
            SyncCanvasProperties();
            SizeZoomedCanvas();
            zoomedScroll.IsVisible = true;
            fitCanvas.IsVisible = false;
            zoomedScroll.Cursor = new Cursor(StandardCursorType.Hand);

            Dispatcher.UIThread.Post(() =>
            {
                if (!IsZoomed) return;
                var newExtent = zoomedScroll.Extent;
                var vp = zoomedScroll.Viewport;
                var targetX = Math.Clamp(centerFracX * newExtent.Width - vp.Width / 2, 0, Math.Max(0, newExtent.Width - vp.Width));
                var targetY = Math.Clamp(centerFracY * newExtent.Height - vp.Height / 2, 0, Math.Max(0, newExtent.Height - vp.Height));
                zoomedScroll.Offset = new Vector(targetX, targetY);
            }, DispatcherPriority.Render);

            if (!hasFullResLease && currentRow is { } row && LoadFullResolutionAsync is not null)
                _ = UpgradeFullResolutionAsync(row, loadVersion);
        }
        else
        {
            EndPan();
            zoomedCanvas.IsVisible = false;
            zoomedCanvas.Source = null;
            zoomedScroll.IsVisible = false;
            fitCanvas.Source = currentLease.Bitmap;
            fitCanvas.IsVisible = true;
            SyncCanvasProperties();
        }

        StateChanged?.Invoke();
    }

    public void Rotate(int deltaDegrees)
    {
        if (!HasImage) return;
        rotationDegrees = GalleryImageCanvas.NormalizeRotation(rotationDegrees + deltaDegrees);
        SyncCanvasProperties();
        if (IsZoomed) SizeZoomedCanvas();
        StateChanged?.Invoke();
    }

    public byte[]? EncodeCurrentImageAsPng()
    {
        if (currentLease?.Bitmap is not { } bitmap) return null;
        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            bitmap.Save(ms);
            bytes = ms.ToArray();
        }
        return rotationDegrees == 0 ? bytes : RotatePngBytes(bytes, rotationDegrees);
    }

    private async Task UpgradeFullResolutionAsync(DesktopAssetRow row, int expectedVersion)
    {
        fullResCts?.Cancel();
        fullResCts?.Dispose();
        var cts = fullResCts = new CancellationTokenSource();
        var token = cts.Token;
        try
        {
            var full = await LoadFullResolutionAsync!(row, token);
            if (token.IsCancellationRequested || expectedVersion != loadVersion || !ReferenceEquals(currentRow, row))
            {
                full?.Dispose();
                return;
            }
            if (full is null) return;
            var currentSize = currentLease?.Bitmap.PixelSize;
            if (currentSize is { } cur && full.Bitmap.PixelSize.Width <= cur.Width && full.Bitmap.PixelSize.Height <= cur.Height)
            {
                full.Dispose();
                hasFullResLease = true;
                return;
            }
            SetCurrentLease(full, fullResolution: true);
            StateChanged?.Invoke();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch { }
    }

    private async Task PrefetchNextAsync(DesktopAssetRow nextRow, int expectedVersion)
    {
        prefetchCts?.Cancel();
        prefetchCts?.Dispose();
        var cts = prefetchCts = new CancellationTokenSource();
        var token = cts.Token;
        try
        {
            await Task.Delay(150, token);
            if (token.IsCancellationRequested || expectedVersion != loadVersion) return;
            await PrefetchAsync!(nextRow, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch { }
    }

    private void OnStageWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!AllowWheelZoom || !HasImage) return;
        var modifier = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (!modifier || Math.Abs(e.Delta.Y) <= Math.Abs(e.Delta.X)) return;
        var next = zoomFactor * (e.Delta.Y > 0 ? 1.2 : 1.0 / 1.2);
        SetZoomFactor(next);
        e.Handled = true;
    }

    private void OnZoomedPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsZoomed) return;
        var props = e.GetCurrentPoint(zoomedScroll).Properties;
        if (!props.IsLeftButtonPressed || e.ClickCount >= 2) return;
        isPanning = true;
        panStartPoint = e.GetPosition(zoomedScroll);
        panStartOffset = zoomedScroll.Offset;
        e.Pointer.Capture(zoomedScroll);
        e.Handled = true;
    }

    private void OnZoomedPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!isPanning) return;
        var delta = e.GetPosition(zoomedScroll) - panStartPoint;
        var maxX = Math.Max(0, zoomedScroll.Extent.Width - zoomedScroll.Viewport.Width);
        var maxY = Math.Max(0, zoomedScroll.Extent.Height - zoomedScroll.Viewport.Height);
        zoomedScroll.Offset = new Vector(
            Math.Clamp(panStartOffset.X - delta.X, 0, maxX),
            Math.Clamp(panStartOffset.Y - delta.Y, 0, maxY));
        e.Handled = true;
    }

    private void OnZoomedPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!isPanning) return;
        if (Equals(e.Pointer.Captured, zoomedScroll)) e.Pointer.Capture(null);
        EndPan();
        e.Handled = true;
    }

    private void EndPan() => isPanning = false;

    private void SetCurrentLease(NativePreviewBitmapCache.Lease lease, bool fullResolution)
    {
        var previous = currentLease;
        currentLease = lease;
        hasFullResLease = fullResolution;
        if (IsZoomed)
        {
            fitCanvas.Source = null;
            fitCanvas.IsVisible = false;
            zoomedCanvas.Source = lease.Bitmap;
            zoomedCanvas.IsVisible = true;
            zoomedScroll.IsVisible = true;
            SyncCanvasProperties();
            SizeZoomedCanvas();
        }
        else
        {
            zoomedCanvas.Source = null;
            zoomedCanvas.IsVisible = false;
            zoomedScroll.IsVisible = false;
            fitCanvas.Source = lease.Bitmap;
            fitCanvas.IsVisible = true;
            SyncCanvasProperties();
        }
        previous?.Dispose();
    }

    private void ReleaseCurrentLease()
    {
        EndPan();
        fitCanvas.Source = null;
        fitCanvas.IsVisible = false;
        zoomedCanvas.Source = null;
        zoomedCanvas.IsVisible = false;
        zoomedScroll.IsVisible = false;
        currentLease?.Dispose();
        currentLease = null;
    }

    private void SyncCanvasProperties()
    {
        fitCanvas.RotationDegrees = rotationDegrees;
        fitCanvas.ShowCheckerboard = showCheckerboard;
        zoomedCanvas.RotationDegrees = rotationDegrees;
        zoomedCanvas.ShowCheckerboard = showCheckerboard;
    }

    private void SizeZoomedCanvas()
    {
        if (currentLease?.Bitmap is not { } bitmap || canvasHost.Bounds.Width <= 0 || canvasHost.Bounds.Height <= 0) return;
        var swapped = rotationDegrees is 90 or 270;
        var effW = swapped ? bitmap.Size.Height : bitmap.Size.Width;
        var effH = swapped ? bitmap.Size.Width : bitmap.Size.Height;
        if (effW <= 0 || effH <= 0) return;
        var fitScale = Math.Min(canvasHost.Bounds.Width / effW, canvasHost.Bounds.Height / effH);
        var scale = fitScale * zoomFactor;
        zoomedCanvas.Width = Math.Max(1, effW * scale + zoomedCanvas.InnerMargin * 2);
        zoomedCanvas.Height = Math.Max(1, effH * scale + zoomedCanvas.InnerMargin * 2);
    }

    private void ShowStatus(bool loading, bool broken, string title, string detail)
    {
        loadingSkeleton.IsVisible = loading && !broken;
        brokenIcon.IsVisible = broken;
        statusTitle.Text = title;
        statusDetail.Text = detail;
        statusOverlay.IsVisible = broken;
    }

    private void HideStatus()
    {
        loadingSkeleton.IsVisible = false;
        brokenIcon.IsVisible = false;
        statusOverlay.IsVisible = false;
    }

    private void CancelInFlight()
    {
        loadCts?.Cancel();
        loadCts?.Dispose();
        loadCts = null;
        fullResCts?.Cancel();
        fullResCts?.Dispose();
        fullResCts = null;
        prefetchCts?.Cancel();
        prefetchCts?.Dispose();
        prefetchCts = null;
    }

    private static (Border Slot, Button Button) CreateStepControl(string name, string iconName, HorizontalAlignment align, Action onClick)
    {
        var glass = new Border
        {
            Classes = { "preview-step-glass" },
            Child = new PhosphorIcon(iconName)
            {
                Width = 22, Height = 22,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        var button = new Button
        {
            Classes = { "ghost", "preview-step-button" },
            Content = glass
        };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => onClick();

        var zone = new Border { Classes = { "preview-step-zone" }, Child = button };
        var slot = new Border
        {
            Classes = { "preview-step-slot" },
            HorizontalAlignment = align,
            IsVisible = false,
            Child = zone
        };
        return (slot, button);
    }

    private static bool IsTransparentExtension(string name) =>
        TransparentImageExtensions.Contains(Path.GetExtension(name));

    private static byte[] RotatePngBytes(byte[] pngBytes, int degrees)
    {
        using var src = SKBitmap.Decode(pngBytes);
        if (src is null) return pngBytes;
        var swapped = degrees is 90 or 270;
        var w = swapped ? src.Height : src.Width;
        var h = swapped ? src.Width : src.Height;
        using var dst = new SKBitmap(w, h, src.ColorType, src.AlphaType);
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(w / 2f, h / 2f);
        canvas.RotateDegrees(degrees);
        canvas.Translate(-src.Width / 2f, -src.Height / 2f);
        canvas.DrawBitmap(src, 0, 0);
        using var img = SKImage.FromBitmap(dst);
        using var encoded = img.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
}
