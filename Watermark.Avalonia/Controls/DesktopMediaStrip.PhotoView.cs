using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesktopMediaStrip
{
    private readonly Slider photoSize = SizeSlider();
    private readonly Slider inlineSize = SizeSlider();

    private static Slider SizeSlider() => new()
    {
        Minimum = PhotoGridAppearance.Minimum, Maximum = PhotoGridAppearance.Maximum, SmallChange = 1, LargeChange = 16,
        IsSnapToTickEnabled = false, Classes = { "compact-slider" }, Margin = new Thickness(8, 0)
    };
    private readonly CheckBox compactPhotos = new() { Content = "紧凑模式" };
    private readonly CheckBox externalNames = new() { Content = "文件名显示在图片下方" };
    private readonly TextBlock sizeLabel = new() { HorizontalAlignment = HorizontalAlignment.Center, FontSize = 12 };
    private readonly Popup photoViewPopup = new();
    private readonly DispatcherTimer wheelCommit = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private Button photoViewButton = null!;
    private bool syncingAppearance;
    private PhotoGridAppearance savedAppearance = new(90, false);
    public event Action<PhotoGridAppearance>? AppearanceChanged;
    public PhotoGridAppearance Appearance => files.Appearance;
    public int ThumbnailPixels => files.ThumbnailPixels;
    public Func<bool>? ReducePhotoMotion { get => files.ReduceMotion; set => files.ReduceMotion = value; }

    private Control CreatePhotoViewPicker()
    {
        photoViewButton = IconActionButton("缩略图显示设置", "resize", () => photoViewPopup.IsOpen = !photoViewPopup.IsOpen);
        AutomationProperties.SetAutomationId(photoViewButton, "desktop-photo-view-settings");
        AutomationProperties.SetName(photoSize, "缩略图大小");
        AutomationProperties.SetName(inlineSize, "缩略图大小");
        AutomationProperties.SetAutomationId(inlineSize, "desktop-media-zoom");
        ToolTip.SetTip(inlineSize, "缩略图大小");
        AutomationProperties.SetName(compactPhotos, "紧凑模式");
        AutomationProperties.SetName(externalNames, "文件名显示在图片下方");
        var labels = new Grid { ColumnDefinitions = new("*,Auto,*"), Margin = new Thickness(12, 0) };
        labels.Children.Add(Label("小", 11, StudioTheme.InkMuted));
        Grid.SetColumn(sizeLabel, 1);
        labels.Children.Add(sizeLabel);
        var large = Label("大", 11, StudioTheme.InkMuted);
        large.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(large, 2);
        labels.Children.Add(large);
        var switches = new StackPanel { Margin = new Thickness(8, 2), Children = { compactPhotos, externalNames } };
        photoViewPopup.PlacementTarget = photoViewButton;
        photoViewPopup.Placement = PlacementMode.TopEdgeAlignedRight;
        photoViewPopup.OverlayInputPassThroughElement = photoViewButton;
        photoViewPopup.IsLightDismissEnabled = true;
        photoViewPopup.ShouldUseOverlayLayer = true;
        photoViewPopup.OverlayDismissEventPassThrough = true;
        photoViewPopup.WindowManagerAddShadowHint = false;
        photoViewPopup.Child = new Border
        {
            Classes = { "context-submenu-surface" },
            Child = new StackPanel { Width = 260, Spacing = 6, Margin = new Thickness(2, 6),
                Children = { labels, photoSize, new Separator(), switches } }
        };
        // Use the FKFinder status-bar gesture as well as its popup. Trackpad deltas can be fractional.
        Scroller.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (IsListView || e.KeyModifiers != KeyModifiers.Control || Math.Abs(e.Delta.Y) <= Math.Abs(e.Delta.X)) return;
            photoSize.Value = Math.Clamp(photoSize.Value + e.Delta.Y * 12, photoSize.Minimum, photoSize.Maximum);
            wheelCommit.Stop();
            wheelCommit.Start();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        wheelCommit.Tick += (_, _) => CommitAppearance();
        photoViewPopup.Opened += (_, _) => photoSize.Focus();
        photoViewPopup.Closed += (_, _) => CommitAppearance();
        photoViewPopup.Child.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            photoViewPopup.IsOpen = false;
            photoViewButton.Focus();
            e.Handled = true;
        };
        photoSize.ValueChanged += (_, _) =>
        {
            inlineSize.Value = photoSize.Value;
            PreviewAppearance();
        };
        inlineSize.ValueChanged += (_, _) => photoSize.Value = inlineSize.Value;
        foreach (var slider in new[] { photoSize, inlineSize })
        {
            slider.AddHandler(PointerReleasedEvent, (_, _) => CommitAppearance(), RoutingStrategies.Bubble, handledEventsToo: true);
            slider.AddHandler(Thumb.DragCompletedEvent, (_, _) => CommitAppearance(), RoutingStrategies.Bubble, handledEventsToo: true);
            slider.AddHandler(KeyUpEvent, (_, _) => CommitAppearance(), RoutingStrategies.Bubble, handledEventsToo: true);
        }
        compactPhotos.IsCheckedChanged += (_, _) => { PreviewAppearance(); CommitAppearance(); };
        externalNames.IsCheckedChanged += (_, _) => { PreviewAppearance(); CommitAppearance(); };
        SetAppearance(savedAppearance);
        return new Panel { Children = { photoViewButton, photoViewPopup } };
    }

    public void SetAppearance(PhotoGridAppearance value)
    {
        syncingAppearance = true;
        try
        {
            savedAppearance = value.Normalize();
            photoSize.Value = savedAppearance.Size;
            compactPhotos.IsChecked = savedAppearance.Compact;
            externalNames.IsChecked = savedAppearance.NameOutside;
            sizeLabel.Text = $"{savedAppearance.Size:0.#} px";
            files.SetAppearance(savedAppearance, animate: false);
            UpdateThumbnailResolution();
        }
        finally { syncingAppearance = false; }
    }

    private void PreviewAppearance()
    {
        if (syncingAppearance) return;
        sizeLabel.Text = $"{photoSize.Value:0.#} px";
        files.SetAppearance(new(photoSize.Value, compactPhotos.IsChecked == true, externalNames.IsChecked == true), animate: true);
    }

    private void CommitAppearance()
    {
        wheelCommit.Stop();
        if (syncingAppearance || files.Appearance == savedAppearance) return;
        savedAppearance = files.Appearance;
        UpdateThumbnailResolution();
        AppearanceChanged?.Invoke(savedAppearance);
    }

    private void UpdateThumbnailResolution()
    {
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var pixels = IsListView ? 48 * scale : savedAppearance.Size * (savedAppearance.Compact ? 1.8 : 1) * scale;
        files.SetThumbnailPixels(pixels <= 160 ? 160 : pixels <= 320 ? 320 : pixels <= 640 ? 640 : 960);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (TopLevel.GetTopLevel(this) is { } top) top.ScalingChanged += ScreenScaleChanged;
        UpdateThumbnailResolution();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (e.Root is TopLevel top) top.ScalingChanged -= ScreenScaleChanged;
        photoViewPopup.IsOpen = false;
        CommitAppearance();
        base.OnDetachedFromVisualTree(e);
    }
    private void ScreenScaleChanged(object? sender, EventArgs args) => UpdateThumbnailResolution();
}
