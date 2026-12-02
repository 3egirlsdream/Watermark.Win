using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Watermark.Avalonia.Controls;

/// <summary>Migrated from MacExplorer/FKFinder Controls/WindowTitleBar for compact modal dialog cards.</summary>
public sealed class FKDialogTitleBar : UserControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<FKDialogTitleBar, string?>(nameof(Title));

    public static readonly StyledProperty<bool> CanCloseProperty =
        AvaloniaProperty.Register<FKDialogTitleBar, bool>(nameof(CanClose), true);

    public static readonly StyledProperty<bool> ShowDividerProperty =
        AvaloniaProperty.Register<FKDialogTitleBar, bool>(nameof(ShowDivider), true);

    private static readonly IBrush CloseFillBrush = StudioTheme.Brush("#FF5F57");
    private static readonly IBrush ClosePressedBrush = StudioTheme.Brush("#E04A43");
    private static readonly IBrush CloseSymbolBrush = StudioTheme.Brush("#760E08");
    private static readonly IBrush InactiveTrafficLight = StudioTheme.Brush("#C8C8C8");
    private static readonly IBrush TrafficLightOutline = StudioTheme.Brush("#24000000");
    private static readonly StreamGeometry CloseSymbolGeometry = StreamGeometry.Parse("M3.75,3.75 L8.25,8.25 M8.25,3.75 L3.75,8.25");

    private readonly bool mac = OperatingSystem.IsMacOS();
    private readonly TextBlock titleText;
    private readonly Border divider;
    private readonly Button closeButton;
    private readonly StackPanel? trafficLightsGroup;
    private readonly Ellipse? closeFace;
    private readonly global::Avalonia.Controls.Shapes.Path? closeSymbol;

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public bool CanClose { get => GetValue(CanCloseProperty); set => SetValue(CanCloseProperty, value); }
    public bool ShowDivider { get => GetValue(ShowDividerProperty); set => SetValue(ShowDividerProperty, value); }

    public Button CloseButton => closeButton;
    public event Action? CloseRequested;

    public FKDialogTitleBar(string? title = null)
    {
        MinHeight = 44;
        Height = 44;

        titleText = new TextBlock
        {
            Text = title ?? "",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(92, 0),
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Classes = { "dialog-window-title", "centered" },
            IsHitTestVisible = false
        };
        AutomationProperties.SetAutomationId(titleText, "fk-dialog-titlebar-title");

        Control controlsHost;
        if (mac)
        {
            closeSymbol = new global::Avalonia.Controls.Shapes.Path
            {
                Data = CloseSymbolGeometry,
                Stroke = CloseSymbolBrush,
                StrokeThickness = 1.25,
                StrokeLineCap = PenLineCap.Round,
                Width = 12,
                Height = 12,
                Stretch = Stretch.None,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Opacity = 0
            };
            closeFace = new Ellipse
            {
                Fill = CloseFillBrush,
                Stroke = TrafficLightOutline,
                StrokeThickness = 0.5
            };
            var closeView = new Viewbox
            {
                Width = 14,
                Height = 14,
                IsHitTestVisible = false,
                Child = new Grid { Width = 12, Height = 12, Children = { closeFace, closeSymbol } }
            };
            closeButton = new Button
            {
                Content = closeView,
                Width = 24,
                Height = 24,
                MinWidth = 24,
                MinHeight = 24,
                Padding = default,
                BorderThickness = default,
                CornerRadius = new CornerRadius(12),
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Arrow),
                Template = CreateSurfaceTemplate(),
                Classes = { "window-control" }
            };
            closeButton.FocusAdorner = new FuncTemplate<Control>(() => new Ellipse
            {
                Width = 22,
                Height = 22,
                Stroke = StudioTheme.Accent,
                StrokeThickness = 2,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            });
            closeButton.Click += (_, _) => { if (CanClose) CloseRequested?.Invoke(); };
            closeButton.PropertyChanged += (_, change) =>
            {
                if (change.Property == Button.IsPressedProperty || change.Property == IsEffectivelyEnabledProperty
                    || change.Property == IsFocusedProperty)
                    RefreshMacTrafficLights();
            };

            var minDot = CreateDisabledTrafficLight("minimize", "最小化窗口");
            var fullDot = CreateDisabledTrafficLight("expand", "进入全屏");

            trafficLightsGroup = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 0,
                Background = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Center,
                Classes = { "window-controls" },
                Children = { closeButton, minDot, fullDot }
            };
            trafficLightsGroup.PropertyChanged += (_, change) =>
            {
                if (change.Property == IsPointerOverProperty)
                    RefreshMacTrafficLights();
            };

            controlsHost = new Border
            {
                Padding = new Thickness(14, 0, 12, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = Brushes.Transparent,
                Child = trafficLightsGroup
            };
        }
        else
        {
            var icon = new PhosphorIcon("x")
            {
                Width = 14,
                Height = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            closeButton = new Button
            {
                Content = icon,
                Width = 28,
                Height = 28,
                MinWidth = 0,
                MinHeight = 0,
                Padding = default,
                BorderThickness = default,
                CornerRadius = new CornerRadius(6),
                Cursor = new Cursor(StandardCursorType.Arrow),
                Template = CreateSurfaceTemplate(),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 11, 0)
            };
            closeButton.Styles.Add(new Style(x => x.OfType<Button>())
            {
                Setters =
                {
                    new Setter(Button.BackgroundProperty, Brushes.Transparent),
                    new Setter(Button.ForegroundProperty, StudioTheme.InkSecondary)
                }
            });
            closeButton.Styles.Add(new Style(x => x.OfType<Button>().Class(":pointerover"))
            {
                Setters =
                {
                    new Setter(Button.BackgroundProperty, StudioTheme.Danger),
                    new Setter(Button.ForegroundProperty, Brushes.White)
                }
            });
            closeButton.Click += (_, _) => { if (CanClose) CloseRequested?.Invoke(); };
            controlsHost = closeButton;
        }

        AutomationProperties.SetName(closeButton, "关闭");
        AutomationProperties.SetAutomationId(closeButton, "fk-dialog-close");
        ToolTip.SetTip(closeButton, "关闭");

        divider = new Border
        {
            Height = 1,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        };
        divider[!Border.BackgroundProperty] = divider.GetResourceObservable("DialogDividerBrush").ToBinding();

        var surface = new Grid
        {
            Height = 44,
            Background = Brushes.Transparent,
            Children = { titleText, controlsHost, divider }
        };

        Content = surface;
        AutomationProperties.SetAutomationId(this, "fk-dialog-titlebar");
        Title = title;
        RefreshState();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty || change.Property == CanCloseProperty || change.Property == ShowDividerProperty)
            RefreshState();
    }

    private void RefreshState()
    {
        titleText.Text = Title ?? "";
        ToolTip.SetTip(titleText, Title);
        closeButton.IsEnabled = CanClose;
        divider.IsVisible = ShowDivider && !string.IsNullOrWhiteSpace(Title);
        RefreshMacTrafficLights();
    }

    private void RefreshMacTrafficLights()
    {
        if (!mac || closeFace is null || closeSymbol is null || trafficLightsGroup is null) return;
        var hovered = trafficLightsGroup.IsPointerOver;
        var available = closeButton.IsEffectivelyEnabled;
        closeFace.Fill = available
            ? closeButton.IsPressed ? ClosePressedBrush : CloseFillBrush
            : InactiveTrafficLight;
        closeSymbol.Opacity = available && (hovered || closeButton.IsFocused) ? 1 : 0;
    }

    private static Button CreateDisabledTrafficLight(string id, string label)
    {
        var light = new Ellipse
        {
            Fill = InactiveTrafficLight,
            Stroke = TrafficLightOutline,
            StrokeThickness = 0.5
        };
        var face = new Viewbox
        {
            Width = 14,
            Height = 14,
            IsHitTestVisible = false,
            Child = new Grid { Width = 12, Height = 12, Children = { light } }
        };
        var button = new Button
        {
            Content = face,
            Width = 24,
            Height = 24,
            MinWidth = 24,
            MinHeight = 24,
            Padding = default,
            BorderThickness = default,
            CornerRadius = new CornerRadius(12),
            Background = Brushes.Transparent,
            IsEnabled = false,
            Template = CreateSurfaceTemplate(),
            Classes = { "window-control" }
        };
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetAutomationId(button, "fk-dialog-" + id);
        return button;
    }

    private static FuncControlTemplate<Button> CreateSurfaceTemplate() => new((_, names) =>
    {
        var presenter = new ContentPresenter
        {
            Name = "PART_ContentPresenter",
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        names.Register(presenter.Name, presenter);
        presenter[!ContentPresenter.ContentProperty] = new TemplateBinding(ContentControl.ContentProperty);
        presenter[!ContentPresenter.BackgroundProperty] = new TemplateBinding(TemplatedControl.BackgroundProperty);
        presenter[!ContentPresenter.CornerRadiusProperty] = new TemplateBinding(TemplatedControl.CornerRadiusProperty);
        return presenter;
    });
}
