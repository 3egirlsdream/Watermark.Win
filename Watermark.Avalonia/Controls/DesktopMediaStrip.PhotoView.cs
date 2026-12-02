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
        IsSnapToTickEnabled = false, Classes = { "compact-slider" }, Margin = new Thickness(8, 0)
    };
    private readonly StackPanel popupChoices = new() { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly List<(Button Button, Func<PhotoGridAppearance, bool> Selected)> segments = [];
    private readonly List<(Button Button, int Direction)> zoomSteps = [];
    private Border layoutChoices = null!;
    private Border densityChoices = null!;
    private readonly ToggleButton glassOption = new()
    {
        Content = IconLabel("text-align-left", "毛玻璃条"), Classes = { "icon-action" },
        Width = double.NaN, Padding = new Thickness(8, 0), HorizontalAlignment = HorizontalAlignment.Left
    };
    private readonly TextBlock pixels = new() { FontSize = 11, Foreground = StudioTheme.Accent, VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox externalNames = new() { Content = "文件名显示在图片下方" };
    private readonly TextBlock sizeLabel = new() { HorizontalAlignment = HorizontalAlignment.Center, FontSize = 12 };
    private readonly Popup photoViewPopup = new();
    private readonly DispatcherTimer wheelCommit = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private Button photoViewButton = null!;
    private bool syncingAppearance;
    private PhotoGridAppearance savedAppearance = PhotoGridAppearance.SidebarDefault;
    public event Action<PhotoGridAppearance>? AppearanceChanged;
    public PhotoGridAppearance Appearance => files.Appearance;
    public int ThumbnailPixels => files.ThumbnailPixels;
    public Func<bool>? ReducePhotoMotion { get => files.ReduceMotion; set => files.ReduceMotion = value; }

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
            Classes = { "ghost", "small" }, Padding = new Thickness(3, 0), MinWidth = 0,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children =
                { pixels, new PhosphorIcon("caret-down") { Width = 9, Height = 9 } } }
        };
        AutomationProperties.SetName(photoViewButton, "缩略图显示设置");
        ToolTip.SetTip(photoViewButton, "缩略图显示设置");
        photoViewButton.Click += (_, _) => photoViewPopup.IsOpen = !photoViewPopup.IsOpen;
        inlineSize.Margin = new Thickness(2, 0);
        AutomationProperties.SetAutomationId(photoViewButton, "desktop-photo-view-settings");
        AutomationProperties.SetName(photoSize, "缩略图大小");
        AutomationProperties.SetName(inlineSize, "缩略图大小");
        AutomationProperties.SetAutomationId(inlineSize, "desktop-media-zoom");
        ToolTip.SetTip(inlineSize, "缩略图大小");
        AutomationProperties.SetName(externalNames, "文件名显示在图片下方");
        var popupScale = new Grid { ColumnDefinitions = new("Auto,*,Auto") };
        var increase = ZoomStep(1);
        Grid.SetColumn(photoSize, 1);
        Grid.SetColumn(increase, 2);
        popupScale.Children.Add(ZoomStep(-1));
        popupScale.Children.Add(photoSize);
        popupScale.Children.Add(increase);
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
                Children = { sizeLabel, popupScale, new Separator(), popupChoices, externalNames } }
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
        photoSize.ValueChanged += (_, _) => PreviewSize(photoSize.Value);
        inlineSize.ValueChanged += (_, _) => PreviewSize(inlineSize.Value);
        foreach (var slider in new[] { photoSize, inlineSize })
        {
            slider.AddHandler(PointerReleasedEvent, (_, _) => CommitAppearance(), RoutingStrategies.Bubble, handledEventsToo: true);
            slider.AddHandler(Thumb.DragCompletedEvent, (_, _) => CommitAppearance(), RoutingStrategies.Bubble, handledEventsToo: true);
            slider.AddHandler(KeyUpEvent, (_, _) => CommitAppearance(), RoutingStrategies.Bubble, handledEventsToo: true);
        }
        glassOption.IsCheckedChanged += (_, _) => ChangeAppearance(Appearance with { GlassCaption = glassOption.IsChecked == true });
        externalNames.IsCheckedChanged += (_, _) => ChangeAppearance(Appearance with { NameOutside = externalNames.IsChecked == true });
        return new Panel { Children = { photoViewButton, photoViewPopup } };

        Button Density(string label, PhotoGridDensity density) => Segment(label, null, s => s.Density == density,
            () => ChangeAppearance(Appearance with { Density = density }));
    }

    private static StackPanel IconLabel(string icon, string label) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
        Children = { new PhosphorIcon(icon) { Width = 13, Height = 13 },
            new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center } }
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
        files.SetAppearance(Appearance with { Size = size }, animate: true);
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
