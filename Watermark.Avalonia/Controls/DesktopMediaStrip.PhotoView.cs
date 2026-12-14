using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesktopMediaStrip
{
    private readonly Slider photoSize = SizeSlider();
    private readonly Slider inlineSize = SizeSlider();

    private static Slider SizeSlider() => new()
    {
        Minimum = PhotoGridAppearance.Minimum, Maximum = PhotoGridAppearance.Maximum, SmallChange = 1, LargeChange = 16,
        IsSnapToTickEnabled = false, Classes = { "compact-slider" }, Margin = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center
    };
    private readonly StackPanel popupChoices = new() { Spacing = 10 };
    private readonly Border popupLayoutSlot = new();
    private readonly Border popupDensitySlot = new();
    private readonly Border popupGlassSlot = new();
    private StackPanel popupLayoutGroup = null!;
    private StackPanel popupDensityGroup = null!;
    private readonly List<(Button Button, Func<PhotoGridAppearance, bool> Selected)> segments = [];
    private readonly List<(Button Button, int Direction)> zoomSteps = [];
    private Border layoutChoices = null!;
    private Border densityChoices = null!;
    private readonly ToggleButton glassOption = new()
    {
        Content = IconLabel("text-align-left", "毛玻璃条"), Classes = { "icon-action" },
        Width = double.NaN, Padding = new Thickness(8, 0), HorizontalAlignment = HorizontalAlignment.Left
    };
    private readonly TextBlock pixels = new() { FontSize = 11, FontWeight = FontWeight.Medium, Foreground = StudioTheme.Accent, VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox externalNames = new() { Content = "文件名显示在图片下方", FontSize = 12 };
    private readonly TextBlock sizeLabel = new() { FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Accent, VerticalAlignment = VerticalAlignment.Center };
    private readonly Popup photoViewPopup = new();
    private Border photoViewPopupSurface = null!;
    private StackPanel photoViewContent = null!;
    private readonly DispatcherTimer wheelCommit = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private Button photoViewButton = null!;
    private bool syncingAppearance;
    private PhotoGridAppearance savedAppearance = PhotoGridAppearance.SidebarDefault;
    public event Action<PhotoGridAppearance>? AppearanceChanged;
    public PhotoGridAppearance Appearance => files.PreviewAppearance;
    public Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? AcquireMovingThumbnail
    {
        set => files.AcquireMovingThumbnail = value;
    }
    public Func<DesktopAssetRow, bool, CancellationToken, Task<double?>>? ReadGalleryRatio
    {
        set => files.ReadGalleryRatio = value;
    }
    public int ThumbnailPixels => files.ThumbnailPixels;
    public bool IsThumbnailViewportMoving => files.IsViewportMoving;
    public Func<bool>? ReducePhotoMotion
    {
        get => files.ReduceMotion;
        set
        {
            files.ReduceMotion = value;
            galleryView.ReduceMotion = value;
        }
    }

    private Control CreatePhotoViewPicker()
    {
        layoutChoices = SegmentTrack(
            Segment("紧凑网格", "grid-four", s => !s.Compact, () => ChangeAppearance(Appearance with { Compact = false })),
            Segment("等高瀑布流", "rows", s => s.Compact, () => ChangeAppearance(Appearance with { Compact = true })));
        densityChoices = SegmentTrack(Density("极紧凑", PhotoGridDensity.UltraCompact),
            Density("紧凑", PhotoGridDensity.Compact), Density("舒适", PhotoGridDensity.Comfortable));
        AutomationProperties.SetName(glassOption, "毛玻璃条");
        ToolTip.SetTip(glassOption, "在图片内的文件名下显示毛玻璃条");
        photoViewButton = new Button
        {
            Classes = { "ghost", "small" }, Padding = new Thickness(5, 0), MinWidth = 0, CornerRadius = StudioTheme.RadiusSm,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children =
                { pixels, new PhosphorIcon("caret-down") { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center } } }
        };
        AutomationProperties.SetName(photoViewButton, "缩略图显示设置");
        ToolTip.SetTip(photoViewButton, "缩略图显示设置");
        photoViewButton.Click += (_, _) =>
        {
            filterPopup.IsOpen = false;
            if (morePopup.IsOpen) morePopup.IsOpen = false;
            photoViewPopup.IsOpen = !photoViewPopup.IsOpen;
        };
        inlineSize.Margin = new Thickness(2, 0);
        AutomationProperties.SetAutomationId(photoViewButton, "desktop-photo-view-settings");
        AutomationProperties.SetName(photoSize, "缩略图大小");
        AutomationProperties.SetName(inlineSize, "缩略图大小");
        AutomationProperties.SetAutomationId(inlineSize, "desktop-media-zoom");
        ToolTip.SetTip(inlineSize, "缩略图大小");
        AutomationProperties.SetName(externalNames, "文件名显示在图片下方");

        var sizeHeader = new Grid { ColumnDefinitions = new("*,Auto") };
        sizeHeader.Children.Add(PopupSectionLabel("缩略图尺寸"));
        var sizeBadge = new Border
        {
            Background = StudioTheme.AccentSoft,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(8, 2),
            Child = sizeLabel
        };
        Grid.SetColumn(sizeBadge, 1);
        sizeHeader.Children.Add(sizeBadge);

        var popupScale = new Grid { ColumnDefinitions = new("Auto,*,Auto") };
        var increase = ZoomStep(1);
        Grid.SetColumn(photoSize, 1);
        Grid.SetColumn(increase, 2);
        popupScale.Children.Add(ZoomStep(-1));
        popupScale.Children.Add(photoSize);
        popupScale.Children.Add(increase);

        popupLayoutGroup = new StackPanel { Spacing = 5, Children = { PopupSectionLabel("布局方式"), popupLayoutSlot } };
        popupDensityGroup = new StackPanel { Spacing = 5, Children = { PopupSectionLabel("网格间距"), popupDensitySlot } };
        popupChoices.Children.Add(popupLayoutGroup);
        popupChoices.Children.Add(popupDensityGroup);
        popupChoices.Children.Add(popupGlassSlot);

        var captionGroup = new StackPanel
        {
            Spacing = 6,
            Children = { PopupSectionLabel("文件名显示"), externalNames }
        };

        photoViewContent = new StackPanel
        {
            Width = 264,
            Spacing = 10,
            Margin = new Thickness(8, 8),
            Children =
            {
                new StackPanel { Spacing = 6, Children = { sizeHeader, popupScale } },
                new Border { Height = 1, Background = StudioTheme.DialogDivider },
                popupChoices,
                captionGroup
            }
        };
        photoViewPopupSurface = new Border
        {
            Classes = { "context-submenu-surface" },
            Child = photoViewContent
        };
        photoViewPopup.PlacementTarget = photoViewButton;
        photoViewPopup.Placement = PlacementMode.TopEdgeAlignedRight;
        photoViewPopup.OverlayInputPassThroughElement = photoViewButton;
        photoViewPopup.IsLightDismissEnabled = true;
        photoViewPopup.ShouldUseOverlayLayer = true;
        photoViewPopup.OverlayDismissEventPassThrough = true;
        photoViewPopup.WindowManagerAddShadowHint = false;
        photoViewPopup.Child = photoViewPopupSurface;
        // Use the FKFinder status-bar gesture as well as its popup. Trackpad deltas can be fractional.
        Scroller.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (EffectiveViewMode != PhotoBrowserViewMode.Grid || e.KeyModifiers != KeyModifiers.Control || Math.Abs(e.Delta.Y) <= Math.Abs(e.Delta.X)) return;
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
        photoSize.ValueChanged += (_, _) => PreviewSize(photoSize.Value);
        inlineSize.ValueChanged += (_, _) => PreviewSize(inlineSize.Value);
        foreach (var slider in new[] { photoSize, inlineSize })
        {
            slider.AddHandler(PointerReleasedEvent, (_, _) => CommitAppearance(), RoutingStrategies.Bubble, handledEventsToo: true);
            slider.AddHandler(Thumb.DragCompletedEvent, (_, _) => CommitAppearance(), RoutingStrategies.Bubble, handledEventsToo: true);
            slider.AddHandler(KeyUpEvent, (_, _) => CommitAppearance(), RoutingStrategies.Bubble, handledEventsToo: true);
            slider.LostFocus += (_, _) => CommitAppearance();
        }
        glassOption.IsCheckedChanged += (_, _) => ChangeAppearance(Appearance with { GlassCaption = glassOption.IsChecked == true });
        externalNames.IsCheckedChanged += (_, _) => ChangeAppearance(Appearance with { NameOutside = externalNames.IsChecked == true });
        return new Panel { Children = { photoViewButton, photoViewPopup } };

        Button Density(string label, PhotoGridDensity density) => Segment(label, null, s => s.Density == density,
            () => ChangeAppearance(Appearance with { Density = density }));
    }

    private static TextBlock PopupSectionLabel(string text) => new()
    {
        Text = text,
        FontSize = 11,
        FontWeight = FontWeight.SemiBold,
        Foreground = StudioTheme.InkMuted,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static StackPanel IconLabel(string icon, string label) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
        Children = { new PhosphorIcon(icon) { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = label, FontSize = 12, LineHeight = 16, VerticalAlignment = VerticalAlignment.Center } }
    };

    private static Border SegmentTrack(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var button in buttons) row.Children.Add(button);
        return new Border { Classes = { "fk-segmented-track" }, Child = row };
    }

    private Button Segment(string label, string? icon, Func<PhotoGridAppearance, bool> selected, Action choose)
    {
        var button = new Button { Content = icon is null ? label : IconLabel(icon, label), Classes = { "segment-btn" } };
        AutomationProperties.SetName(button, label);
        segments.Add((button, selected));
        button.Click += (_, _) => choose();
        return button;
    }

    private Button ZoomStep(int direction)
    {
        var button = IconActionButton(direction < 0 ? "缩小缩略图" : "放大缩略图", direction < 0 ? "minus" : "plus",
            () => ChangeAppearance(Appearance with { Size = Appearance.Size + direction * photoSize.LargeChange }));
        button.Width = button.MinWidth = 22;
        button.Padding = new Thickness(3);
        zoomSteps.Add((button, direction));
        return button;
    }

    public void SetAppearance(PhotoGridAppearance value)
    {
        savedAppearance = value.Normalize();
        files.SetAppearance(savedAppearance, animate: false);
        SyncAppearanceControls();
        UpdateThumbnailResolution();
    }

    private void PreviewSize(double size)
    {
        if (syncingAppearance || size == Appearance.Size) return;
        files.PreviewSize(size);
        SyncAppearanceControls(sizeOnly: true);
    }

    private void ChangeAppearance(PhotoGridAppearance value)
    {
        if (syncingAppearance) return;
        files.SetAppearance(value, animate: true);
        SyncAppearanceControls();
        CommitAppearance();
    }

    private void UpdateSizeLabel(bool full)
    {
        sizeLabel.Text = $"{Appearance.Size:0.#} px";
        pixels.Text = full ? sizeLabel.Text : $"{Appearance.Size:0}px";
    }

    private void SyncAppearanceControls(bool sizeOnly = false)
    {
        syncingAppearance = true;
        try
        {
            var style = Appearance;
            inlineSize.Value = photoSize.Value = style.Size;
            UpdateSizeLabel(statusLayout?.Steps ?? false);
            foreach (var (button, direction) in zoomSteps)
                button.IsEnabled = direction < 0 ? style.Size > photoSize.Minimum : style.Size < photoSize.Maximum;
            if (sizeOnly) return;
            foreach (var (button, selected) in segments)
            {
                var active = selected(style);
                button.Classes.Set("active", active);
                AutomationProperties.SetHelpText(button, active ? "已选中" : null);
            }
            externalNames.IsChecked = style.NameOutside;
            glassOption.IsChecked = style.GlassCaption;
            glassOption.IsEnabled = !style.NameOutside;
        }
        finally { syncingAppearance = false; }
    }

    private void CommitAppearance()
    {
        wheelCommit.Stop();
        if (syncingAppearance) return;
        files.CommitSizePreview();
        if (files.Appearance == savedAppearance) return;
        savedAppearance = files.Appearance;
        UpdateThumbnailResolution();
        AppearanceChanged?.Invoke(savedAppearance);
    }

    private void UpdateThumbnailResolution()
    {
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var mode = EffectiveViewMode;
        var pixels = Math.Round(mode switch
        {
            PhotoBrowserViewMode.List => 48 * scale,
            PhotoBrowserViewMode.Gallery => Math.Max(72, galleryView.StripHeight - 40) * 1.4 * scale,
            _ => savedAppearance.Size * (savedAppearance.Compact ? 1.8 : 1) * scale
        });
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
        morePopup.IsOpen = false;
        CommitAppearance();
        base.OnDetachedFromVisualTree(e);
    }
    private void ScreenScaleChanged(object? sender, EventArgs args) => UpdateThumbnailResolution();
}
