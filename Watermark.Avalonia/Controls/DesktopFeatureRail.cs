using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>WMDesktopFeatureRail presentation. Mode changes remain owned by the workbench.</summary>
public sealed class DesktopFeatureRail : UserControl
{
    private static readonly TimeSpan ModeTransitionDuration = TimeSpan.FromMilliseconds(150);
    private static readonly SplineEasing ModeTransitionEasing = new(.25, .1, .25, 1);
    private readonly StackPanel buttons = new() { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Border frame;
    private readonly Dictionary<WMWorkspaceMode, Button> modes = [];
    private readonly Dictionary<WMWorkspaceMode, Border> highlights = [];
    public IReadOnlyDictionary<WMWorkspaceMode, Button> ModeButtons => modes;
    public event Action<WMWorkspaceMode>? ModeRequested;

    public DesktopFeatureRail()
    {
        UseLayoutRounding = false;
        FontFamily = new FontFamily("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
        frame = new Border { Background = StudioTheme.PanelSurface, BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(7, 10), Child = buttons, ClipToBounds = true };
        Content = frame; AutomationProperties.SetAutomationId(this, "desktop-feature-rail");
        foreach (var (mode, icon, label) in new[] { (WMWorkspaceMode.Crop, "crop", "裁切"), (WMWorkspaceMode.Template, "swatches", "预设"), (WMWorkspaceMode.ColorGrade, "sliders-horizontal", "调色"), (WMWorkspaceMode.MultiFrame, "moon-stars", "多帧") })
        {
            var body = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
            body.Children.Add(new PhosphorIcon(icon) { Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Center });
            body.Children.Add(new NativeCssTextBlock { Text = label, FontSize = 11, LineHeight = 13, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center });
            var button = new DesktopRippleButton
            {
                Content = body, Width = 46, Height = 46, MinWidth = 0, MinHeight = 0,
                Padding = new Thickness(0), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
                Classes = { "workspace-toolbar-button", "desktop-feature-button" },
                Transitions =
                [
                    new BrushTransition { Property = BackgroundProperty, Duration = ModeTransitionDuration, Easing = ModeTransitionEasing },
                    new BrushTransition { Property = ForegroundProperty, Duration = ModeTransitionDuration, Easing = ModeTransitionEasing }
                ]
            };
            AutomationProperties.SetName(button, "工作模式 " + label);
            AutomationProperties.SetAutomationId(button, "desktop-feature-" + mode);
            button.Styles.Add(new Style(selector => selector.OfType<Button>()) { Setters = { new Setter(BackgroundProperty, Brushes.Transparent), new Setter(ForegroundProperty, StudioTheme.InkSecondary) } });
            button.Styles.Add(new Style(selector => selector.OfType<Button>().Class(":pointerover")) { Setters = { new Setter(BackgroundProperty, StudioTheme.HoverSurface), new Setter(ForegroundProperty, StudioTheme.InkPrimary) } });
            button.Styles.Add(new Style(selector => selector.OfType<Button>().Class("active")) { Setters = { new Setter(BackgroundProperty, StudioTheme.ChromeSurface), new Setter(ForegroundProperty, StudioTheme.Accent) } });
            button.Styles.Add(new Style(selector => selector.OfType<Button>().Class(":disabled")) { Setters = { new Setter(ForegroundProperty, Brush("#42000000")), new Setter(OpacityProperty, 1d) } });
            var ring = new Border
            {
                Name = "ModeSelectionRing", BorderBrush = StudioTheme.AccentBorder, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), IsHitTestVisible = false,
                BoxShadow = StudioTheme.CardShadow,
                Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = ModeTransitionDuration, Easing = ModeTransitionEasing }]
            };
            var cell = new Grid(); cell.Children.Add(button); cell.Children.Add(ring);
            button.Click += (_, _) => ModeRequested?.Invoke(mode); modes.Add(mode, button); highlights.Add(mode, ring); buttons.Children.Add(cell);
        }
        Present(WMWorkspaceMode.Template, true, true);
    }
    public void SetViewportWidth(double width)
    {
        var narrow = width <= 1120; frame.Padding = narrow ? new Thickness(6, 8) : new Thickness(7, 10); buttons.Spacing = narrow ? 5 : 6;
        foreach (var button in modes.Values) button.Width = button.Height = narrow ? 42 : 46;
    }
    public void Present(WMWorkspaceMode mode, bool colorAvailable, bool enabled)
    {
        foreach (var (kind, button) in modes)
        {
            button.Classes.Set("active", mode == kind);
            button.IsEnabled = enabled && (kind != WMWorkspaceMode.ColorGrade || colorAvailable);
            highlights[kind].Opacity = mode == kind ? 1 : 0;
        }
    }
    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
}
