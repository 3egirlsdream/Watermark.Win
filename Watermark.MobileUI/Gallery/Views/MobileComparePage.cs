using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed class MobileComparePage : UserControl, IMobileSafeAreaAware, IMobileAsyncPage
{
    private readonly MobileGalleryShell shell;
    private readonly MobilePhotoGestureCanvas canvas = new();
    private readonly Image imageA = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private readonly Image imageB = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private readonly Border clip = new() { Background = Immersive, IsHitTestVisible = false };
    private readonly Border divider = new() { Background = Brushes.White, IsHitTestVisible = false };
    private readonly Button slider;
    private readonly Canvas splitOverlay = new();
    private readonly Border header, footer;
    private readonly Button mode;
    private readonly CancellationTokenSource lifetime = new();
    private NativePreviewBitmapCache.Lease? leftPixels, rightPixels;
    private IPointer? dragging;
    private bool disposed;

    public MobilePhotoEntry LeftEntry { get; }
    public MobilePhotoEntry RightEntry { get; }
    public double SplitRatio { get; private set; } = 0.5;
    public bool IsVertical { get; private set; }
    public Task PendingImages { get; }
    public Task PendingDisposal => PendingImages;

    public MobileComparePage(MobileGalleryShell shell, MobileThumbnailAndMetadataService imaging, MobilePhotoEntry leftEntry, MobilePhotoEntry rightEntry)
    {
        this.shell = shell;
        LeftEntry = leftEntry; RightEntry = rightEntry;
        Background = Immersive;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        canvas.AddLayer(imageA); canvas.AddLayer(imageB, clip);
        canvas.SizeChanged += (_, _) => ArrangeSplit();
        slider = MobileMotion.SurfaceButton(Button("拖动对比分割线", () => { }, "arrows-left-right", ink: Brushes.White));
        slider.Width = slider.Height = 46;
        slider.CornerRadius = new(23);
        slider.Background = PhotoGlass;
        slider.BorderThickness = new(0);
        slider.AddHandler(PointerPressedEvent, StartDrag, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        slider.PointerMoved += (_, e) => { if (dragging == e.Pointer) DragTo(e.GetPosition(canvas)); };
        slider.PointerReleased += (_, e) =>
        {
            if (e.Pointer != dragging) return;
            DragTo(e.GetPosition(canvas));
            dragging = null; e.Pointer.Capture(null); e.Handled = true;
        };
        slider.PointerCaptureLost += (_, _) => dragging = null;
        slider.KeyDown += (_, e) =>
        {
            var key = e.Key;
            if (key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
            SetSplitRatio(SplitRatio + (key is Key.Left or Key.Up ? -0.05 : 0.05));
            e.Handled = true;
        };
        splitOverlay.Children.Add(divider); splitOverlay.Children.Add(slider);
        var stage = new Grid { Children = { canvas, splitOverlay } };
        mode = MobileMotion.CapsuleButton(Button("切换拉幕方向", ToggleOrientation, ink: Brushes.White));
        var names = Column(3, Text($"A  {LeftEntry.DisplayName}", 12, true, Brushes.White),
            Text($"B  {RightEntry.DisplayName}", 12, true, Brushes.White));
        names.VerticalAlignment = VerticalAlignment.Center;
        var backCircle = FrostedSurface(
            Icon("caret-left", 19, Brushes.White),
            new CornerRadius(19),
            tone: FrostedGlassTone.DarkGlass,
            shadow: FrostedShadowLevel.Floating,
            liveBlur: true,
            blurSigma: 12);
        backCircle.Width = 38;
        backCircle.Height = 38;
        backCircle.HorizontalAlignment = HorizontalAlignment.Center;
        backCircle.VerticalAlignment = VerticalAlignment.Center;
        var back = MobileMotion.CapsuleButton(Button("返回", () => _ = shell.RunAsync(async () => await shell.PopPageAsync())));
        back.Width = back.Height = back.MinWidth = back.MinHeight = 44;
        back.Padding = new(0);
        back.Content = backCircle;
        header = new Border { Child = Bar(back, names, mode, 52), Background = PhotoScrim };
        var actions = new Grid { ColumnDefinitions = new("*,*,*,*"), Height = 54, Margin = new(8, 2) };
        var commands = new[]
        {
            MobileMotion.CapsuleButton(Button("保留 A", () => _ = shell.RunAsync(() => KeepAsync(LeftEntry, RightEntry)), ink: Brushes.White)),
            MobileMotion.CapsuleButton(Button("保留 B", () => _ = shell.RunAsync(() => KeepAsync(RightEntry, LeftEntry)), ink: Brushes.White)),
            MobileMotion.CapsuleButton(Button("将 A 设为 5 星", () => _ = shell.RunAsync(() => RateAsync(LeftEntry)), "star", "A", ink: AppleOrange)),
            MobileMotion.CapsuleButton(Button("将 B 设为 5 星", () => _ = shell.RunAsync(() => RateAsync(RightEntry)), "star", "B", ink: AppleOrange))
        };
        for (var i = 0; i < commands.Length; i++)
        {
            commands[i].HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(commands[i], i); actions.Children.Add(commands[i]);
        }
        var footerDock = FrostedSurface(
            actions,
            new CornerRadius(27),
            tone: FrostedGlassTone.DarkGlass,
            shadow: FrostedShadowLevel.Floating,
            liveBlur: true,
            blurSigma: 16);
        footerDock.Margin = new(14, 6, 14, 10);
        footerDock.MaxWidth = 420;
        footerDock.HorizontalAlignment = HorizontalAlignment.Stretch;
        footer = new Border { Child = footerDock, Background = Brushes.Transparent };
        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), Children = { header } };
        Grid.SetRow(stage, 1); root.Children.Add(stage);
        Grid.SetRow(footer, 2); root.Children.Add(footer);
        Content = root;
        RefreshMode();
        PendingImages = LoadAsync(imaging, stage, lifetime.Token);
    }

    private async Task LoadAsync(MobileThumbnailAndMetadataService imaging, Grid stage, CancellationToken ct)
    {
        await Task.WhenAll(LoadOneAsync(LeftEntry, imageA, true), LoadOneAsync(RightEntry, imageB, false));

        async Task LoadOneAsync(MobilePhotoEntry entry, Image image, bool first)
        {
            try
            {
                var result = await imaging.GetThumbnailAsync(entry, 1600, ct);
                if (ct.IsCancellationRequested) { result?.Dispose(); return; }
                if (first) leftPixels = result; else rightPixels = result;
                image.Source = result?.Bitmap;
                if (result is null)
                {
                    var message = Text(first ? "A 预览不可用" : "B 预览不可用", 12, ink: Brushes.White);
                    message.IsHitTestVisible = false;
                    message.VerticalAlignment = first ? VerticalAlignment.Top : VerticalAlignment.Bottom;
                    message.Margin = new(12);
                    stage.Children.Add(message);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        }
    }

    private async Task KeepAsync(MobilePhotoEntry keep, MobilePhotoEntry other)
    {
        await shell.KeepComparisonPhotoAsync(keep, other);
        shell.ShowToast($"已保留 {keep.DisplayName}");
    }

    private async Task RateAsync(MobilePhotoEntry entry)
    {
        await shell.SetRatingAsync(entry, 5);
        shell.ShowToast($"已将 {entry.DisplayName} 设为 5 星");
    }

    private void StartDrag(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(slider).Properties.IsLeftButtonPressed || dragging is not null) return;
        dragging = e.Pointer;
        e.Pointer.Capture(slider);
        e.Handled = true;
    }

    public void DragTo(Point point)
    {
        var length = IsVertical ? canvas.Bounds.Height : canvas.Bounds.Width;
        if (length > 0) SetSplitRatio((IsVertical ? point.Y : point.X) / length);
    }

    public void SetSplitRatio(double ratio)
    {
        if (!double.IsFinite(ratio)) return;
        SplitRatio = Math.Clamp(ratio, 0.05, 0.95);
        ArrangeSplit();
    }

    public void ToggleOrientation()
    {
        IsVertical = !IsVertical;
        RefreshMode();
        ArrangeSplit();
    }

    private void RefreshMode()
    {
        var icon = IsVertical ? "arrows-down-up" : "arrows-left-right";
        mode.Content = Row(4, Icon(icon, 18, Brushes.White), Text(IsVertical ? "上下" : "左右", 13, ink: Brushes.White));
        slider.Content = Icon(icon, 21, Brushes.White);
    }

    private void ArrangeSplit()
    {
        var width = canvas.Bounds.Width;
        var height = canvas.Bounds.Height;
        var cut = (IsVertical ? height : width) * SplitRatio;
        clip.Clip = new RectangleGeometry(IsVertical ? new Rect(0, cut, width, height - cut) : new Rect(cut, 0, width - cut, height));
        divider.Width = IsVertical ? width : 2;
        divider.Height = IsVertical ? 2 : height;
        Canvas.SetLeft(divider, IsVertical ? 0 : cut - 1);
        Canvas.SetTop(divider, IsVertical ? cut - 1 : 0);
        Canvas.SetLeft(slider, Math.Clamp((IsVertical ? width / 2 : cut) - 22, 0, Math.Max(0, width - 44)));
        Canvas.SetTop(slider, Math.Clamp((IsVertical ? cut : height / 2) - 22, 0, Math.Max(0, height - 44)));
        AutomationProperties.SetHelpText(slider, $"{SplitRatio:P0}");
    }

    public void ApplySafeArea(Thickness padding)
    {
        header.Padding = new(padding.Left, padding.Top, padding.Right, 0);
        footer.Padding = new(padding.Left, 0, padding.Right, padding.Bottom);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        canvas.Stop();
        lifetime.Cancel(); lifetime.Dispose();
        imageA.Source = imageB.Source = null;
        leftPixels?.Dispose(); rightPixels?.Dispose();
    }
}
