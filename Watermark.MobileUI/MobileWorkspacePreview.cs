using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Rendering;
using Watermark.Razor.Workspace;
using Watermark.MobileUI.Gallery;

namespace Watermark.MobileUI;

/// <summary>Displays the controller's published surfaces; it never starts a second image pipeline.</summary>
public sealed class MobileWorkspacePreview : UserControl, IDisposable
{
    private readonly WMNativeWorkspaceHost host;
    private readonly Image placeholderImage = new() { Stretch = Stretch.Uniform, Margin = new Thickness(14, 8), IsVisible = false, IsHitTestVisible = false };
    private readonly Image image = new() { Stretch = Stretch.Uniform, Margin = new Thickness(14, 8) };
    private readonly TextBlock empty = MobileVisuals.Text("", 12, MobileVisuals.Brush("#788496"));
    private readonly Border original;
    private readonly StackPanel updating;
    private readonly Dictionary<string, NativePreviewBitmapCache.Lease> bitmaps = new(StringComparer.Ordinal);
    private readonly HashSet<string> failed = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource lifetime = new();
    private readonly NativeColorPreview gpu;
    private readonly MobilePhotoGestureCanvas? viewport;
    private readonly bool studioMode;
    private bool placeholderHiding;
    internal Bitmap? DisplayedBitmap => image.Source as Bitmap;
    private string? sourceId, originalUrl, stableUrl, presentedSession;
    private long presentedGeneration;
    private long capabilityGeneration = -1;
    private CancellationTokenSource? press;
    private IPointer? pointer;
    private Point pressStart;
    private bool pressRequested, disposed, paused;
    private string? pressSession, pressMedia;
    private long pressGeneration;
    public NativePreviewBitmapCache BitmapCache { get; } = new();
    public int DecodeCount => BitmapCache.DecodeCount;
    public int CachedBitmapCount => bitmaps.Count;
    public bool HasImage => image.Source is not null;
    internal bool HasDisplayedFrame => image.Source is not null || (gpu.IsVisible && gpu.HasFrame);
    public string? DisplayedUrl { get; private set; }
    public event Action<string, bool>? Notice;
    internal event Action<PhotoHistogramData?>? GpuHistogramUpdated;
    internal event Action? DisplayedFrameChanged;

    public MobileWorkspacePreview(WMNativeWorkspaceHost host) : this(host, studio: false, initialPlaceholder: null) { }

    internal MobileWorkspacePreview(WMNativeWorkspaceHost host, bool studio, Bitmap? initialPlaceholder = null)
    {
        this.host = host;
        studioMode = studio;
        var surface = new Grid { ClipToBounds = true, Background = new RadialGradientBrush
        {
            Center = new RelativePoint(.5, .5, RelativeUnit.Relative), GradientOrigin = new RelativePoint(.5, .5, RelativeUnit.Relative),
            GradientStops = [new(Color.Parse("#40435369"), 0), new(Color.Parse("#0010151E"), .58)]
        } };
        if (studio)
            MobileVisuals.BindToken(this, BackgroundProperty, "MobileEditorBackgroundBrush");
        else
            Background = MobileVisuals.Brush("#10151E");
        var pixels = studio ? new Grid() : surface;
        if (studio)
        {
            surface.Background = Brushes.Transparent;
            viewport = new MobilePhotoGestureCanvas(studio: true);
            pixels.IsHitTestVisible = false;
            viewport.AddLayer(pixels);
            viewport.HoldStarted += () => StartStudioCompare(delayed: true);
            viewport.HoldEnded += CancelPress;
            surface.Children.Add(viewport);
        }
        pixels.Children.Add(placeholderImage);
        pixels.Children.Add(image);
        gpu = new NativeColorPreview(host.ColorEngine) { Margin = new Thickness(14, 8), IsVisible = false };
        pixels.Children.Add(gpu); gpu.CapabilityChanged += CapabilityChanged; gpu.FrameChanged += UpdateVisibility;
        gpu.PerformanceMeasured += PerformanceMeasured;
        gpu.HistogramUpdated += OnGpuHistogramUpdated;
        var placeholder = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        placeholder.Children.Add(MobileVisuals.Icon("image", 32, MobileVisuals.Brush("#788496")));
        empty.HorizontalAlignment = HorizontalAlignment.Center; placeholder.Children.Add(empty); empty.Tag = placeholder; surface.Children.Add(placeholder);
        updating = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        updating.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 58, Height = 3 });
        var updatingLabel = MobileVisuals.Text("正在更新", 11, Brushes.White); updatingLabel.HorizontalAlignment = HorizontalAlignment.Center; updating.Children.Add(updatingLabel); surface.Children.Add(updating);
        original = new Border { Child = MobileVisuals.Text("原图", 11, Brushes.White, FontWeight.SemiBold), Background = MobileVisuals.Brush("#B814161A"),
            BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 4),
            Margin = new Thickness(24, 18), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        surface.Children.Add(original); Content = surface;
        AutomationProperties.SetName(this, "当前照片预览");
        if (!studio)
        {
            PointerPressed += BeginPress; PointerMoved += MovePress; PointerReleased += EndPress;
            PointerCaptureLost += (_, _) => CancelPress(); PointerExited += (_, _) => CancelPress();
        }
        if (initialPlaceholder is not null)
        {
            placeholderImage.Source = initialPlaceholder;
            placeholderImage.IsVisible = true;
        }
        Present(host.Controller.State);
    }

    public void Present(WMWorkspaceState state, bool pause = false)
    {
        if (disposed) return;
        paused = pause;
        var identity = $"{state.SessionId}:{state.SessionGeneration}:{state.CurrentMediaId}";
        if (identity != sourceId)
        { CancelPress(); viewport?.Reset(); sourceId = identity; originalUrl = stableUrl = null; }
        presentedSession = state.SessionId; presentedGeneration = state.SessionGeneration;
        if (pause || viewport is null && state.HasTransientEdits) CancelPress();
        if (state.IsComparingOriginal) originalUrl = state.PreviewUrl;
        else stableUrl = state.PreviewUrl;
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var url in new[] { state.PreviewUrl, stableUrl, originalUrl, state.Mode == WMWorkspaceMode.ColorGrade ? state.PreviewPresentation.BaseUrl : null })
            if (url is not null) wanted.Add(url);
        // A compare press switches between two retained bitmaps. Selection, checkbox,
        // progress and viewport changes do not re-decode either published surface.
        image.Source = GetBitmap(state.PreviewUrl); DisplayedUrl = image.Source is null ? null : state.PreviewUrl;
        var coloring = !pause && state.Mode == WMWorkspaceMode.ColorGrade && !state.IsComparingOriginal && state.CurrentMediaId is not null;
        gpu.IsVisible = coloring;
        gpu.Present(coloring ? state.PreviewPresentation : null, url => GetBitmap(url) is { } bitmap ? NativeColorSource.Capture(url, bitmap) : null);
        foreach (var url in bitmaps.Keys.Where(url => !wanted.Contains(url)).ToArray()) { bitmaps[url].Dispose(); bitmaps.Remove(url); }
        failed.RemoveWhere(url => !wanted.Contains(url));
        original.IsVisible = state.IsComparingOriginal;
        updating.IsVisible = !studioMode && !pause && state.Activity == WMWorkspaceActivity.Previewing && !(coloring && gpu.HasFrame);
        empty.Text = state.Media.Count == 0 ? "导入照片后开始创作" : "正在准备预览…";
        if (state.PreviewUrl is { } current && failed.Contains(current)) empty.Text = "无法显示当前预览";
        if (coloring && capabilityGeneration != state.SessionGeneration && gpu.Capability is { } capability) CapabilityChanged(capability);
        UpdateVisibility();
    }

    private Bitmap? GetBitmap(string? url)
    {
        if (url is null || failed.Contains(url)) return null;
        if (bitmaps.TryGetValue(url, out var cached)) { if(url==host.Controller.State.PreviewUrl)BitmapCache.AssociatePublished(cached,host,host.Controller.State); return cached.Bitmap; }
        try
        {
            var bitmap = url == host.Controller.State.PreviewUrl ? BitmapCache.AcquirePublished(host,host.Controller.State)
                : BitmapCache.Acquire(url,()=>host.Surfaces.OpenRead(url));
            if (bitmap is null) return null;
            bitmaps[url] = bitmap; return bitmap.Bitmap;
        }
        catch (Exception ex) { failed.Add(url); Notice?.Invoke(ex.Message, true); return null; }
    }
    internal void SetPlaceholder(Bitmap? bitmap)
    {
        if (disposed || HasDisplayedFrame) return;
        placeholderImage.Source = bitmap;
        placeholderImage.IsVisible = bitmap is not null;
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        if (disposed) return;
        var hasFrame = HasDisplayedFrame;
        image.IsVisible = !gpu.IsVisible || !gpu.HasFrame;
        ((Control)empty.Tag!).IsVisible = !hasFrame && !placeholderImage.IsVisible;
        if (hasFrame && placeholderImage.IsVisible && !placeholderHiding)
        {
            placeholderHiding = true;
            void ClearPlaceholder()
            {
                if (disposed) return;
                placeholderHiding = false;
                if (!HasDisplayedFrame) return;
                placeholderImage.IsVisible = false;
                placeholderImage.Source = null;
                DisplayedFrameChanged?.Invoke();
            }
            if (TopLevel.GetTopLevel(this) is { } top)
                top.RequestAnimationFrame(_ => ClearPlaceholder());
            else
                ClearPlaceholder();
        }
    }
    private void OnGpuHistogramUpdated(PhotoHistogramData? data) => GpuHistogramUpdated?.Invoke(data);

    private async void CapabilityChanged(WMColorPreviewCapability capability)
    {
        if (disposed || paused || !OwnsCurrentSession()) return;
        capabilityGeneration = host.Controller.State.SessionGeneration;
        try { await host.Controller.SetColorPreviewCapabilityAsync(capability, lifetime.Token); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); }
    }
    private async void PerformanceMeasured(WMColorPreviewPerformanceSample sample)
    {
        if (disposed || !OwnsCurrentSession()) return;
        try { await host.Controller.RecordColorPreviewPerformanceAsync(sample); }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); }
    }
    private void BeginPress(object? sender, PointerPressedEventArgs e)
    {
        if (pointer is not null) { CancelPress(); return; }
        var state = host.Controller.State;
        if (disposed || paused || !OwnsCurrentSession() || state.CurrentMedia is null || state.HasTransientEdits || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        pointer = e.Pointer; pressStart = e.GetPosition(this); pressSession = state.SessionId; pressGeneration = state.SessionGeneration; pressMedia = state.CurrentMediaId;
        press = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); e.Pointer.Capture(this);
        _ = ShowOriginalAsync(press.Token);
    }
    internal void StartStudioCompare(bool delayed)
    {
        var state = host.Controller.State;
        if (disposed || paused || press is not null || state.Mode != WMWorkspaceMode.ColorGrade || state.CurrentMedia is null) return;
        pressSession = state.SessionId;
        pressGeneration = state.SessionGeneration;
        pressMedia = state.CurrentMediaId;
        press = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        _ = ShowOriginalAsync(press.Token, delayed);
    }
    private async Task ShowOriginalAsync(CancellationToken token, bool delayed = true)
    {
        try
        {
            if (delayed) await Task.Delay(180, token);
            token.ThrowIfCancellationRequested();
            if (disposed || paused || !SamePressSource()) return;
            pressRequested = true;
            await host.Controller.SetCompareOriginalAsync(true, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); }
    }
    private bool SamePressSource()
    {
        var state = host.Controller.State;
        return state.SessionId == pressSession && state.SessionGeneration == pressGeneration && state.CurrentMediaId == pressMedia;
    }
    private bool OwnsCurrentSession() => presentedSession is not null && host.Controller.State.SessionId == presentedSession && host.Controller.State.SessionGeneration == presentedGeneration;
    private void MovePress(object? sender, PointerEventArgs e)
    {
        if (pointer != e.Pointer) return;
        var delta = e.GetPosition(this) - pressStart;
        if (Math.Abs(delta.X) > 8 || Math.Abs(delta.Y) > 8) CancelPress();
    }
    private void EndPress(object? sender, PointerReleasedEventArgs e) { if (pointer == e.Pointer) CancelPress(); }
    public void CancelPress()
    {
        var previous = pointer; pointer = null; press?.Cancel(); press?.Dispose(); press = null;
        var restore = pressRequested && SamePressSource(); pressRequested = false;
        if (previous?.Captured == this) previous.Capture(null);
        if (restore) _ = RestorePreviewAsync();
    }
    private async Task RestorePreviewAsync()
    {
        try { await host.Controller.SetCompareOriginalAsync(false); }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); }
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { CancelPress(); base.OnDetachedFromVisualTree(e); }
    public void Dispose()
    {
        if (disposed) return; viewport?.Stop(); CancelPress(); disposed = true; lifetime.Cancel(); lifetime.Dispose();
        gpu.CapabilityChanged -= CapabilityChanged; gpu.FrameChanged -= UpdateVisibility; gpu.PerformanceMeasured -= PerformanceMeasured; gpu.HistogramUpdated -= OnGpuHistogramUpdated; gpu.Dispose();
        image.Source = null; foreach (var bitmap in bitmaps.Values) bitmap.Dispose(); bitmaps.Clear(); BitmapCache.Dispose(); failed.Clear(); Content = null;
    }
}
