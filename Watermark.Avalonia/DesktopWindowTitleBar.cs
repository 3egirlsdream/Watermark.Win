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
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Platforms.MacOS;

namespace Watermark.Avalonia;

/// <summary>Migrated from FKFinder's WindowTitleBar with native traffic lights and TitleBarContent menu-bar host.</summary>
internal sealed class DesktopWindowTitleBar : UserControl
{
    public static readonly StyledProperty<Control?> TitleBarContentProperty =
        AvaloniaProperty.Register<DesktopWindowTitleBar, Control?>(nameof(TitleBarContent));

    public static readonly StyledProperty<bool> ShowDividerProperty =
        AvaloniaProperty.Register<DesktopWindowTitleBar, bool>(nameof(ShowDivider), true);

    private static readonly IBrush CloseSymbolBrush = StudioTheme.Brush("#760E08");
    private static readonly IBrush MinimizeSymbolBrush = StudioTheme.Brush("#805400");
    private static readonly IBrush FullScreenSymbolBrush = StudioTheme.Brush("#075D13");
    private static readonly IBrush ClosePressedBrush = StudioTheme.Brush("#E04A43");
    private static readonly IBrush MinimizePressedBrush = StudioTheme.Brush("#DEA123");
    private static readonly IBrush FullScreenPressedBrush = StudioTheme.Brush("#20AD35");
    private static readonly IBrush InactiveTrafficLight = StudioTheme.Brush("#C8C8C8");
    private static readonly IBrush TrafficLightOutline = StudioTheme.Brush("#24000000");

    private static readonly StreamGeometry EnterFullScreenGeometry = StreamGeometry.Parse("M3,3 H7 L3,7 Z M9,9 H5 L9,5 Z");
    private static readonly StreamGeometry ExitFullScreenGeometry = StreamGeometry.Parse("M5.25,5.25 H2.75 L5.25,2.75 Z M6.75,6.75 H9.25 L6.75,9.25 Z");
    private static readonly StreamGeometry CloseSymbolGeometry = StreamGeometry.Parse("M3.75,3.75 L8.25,8.25 M8.25,3.75 L3.75,8.25");
    private static readonly StreamGeometry MinimizeSymbolGeometry = StreamGeometry.Parse("M3,6 H9");

    private readonly DesktopChromeWindow owner;
    private readonly bool mac = OperatingSystem.IsMacOS();
    private readonly TextBlock title;
    private readonly Grid surface;
    private readonly Border contentHost;
    private readonly ContentPresenter contentPresenter;
    private readonly StackPanel buttons;
    private readonly Button closeButton;
    private readonly Button minimize;
    private readonly Button expand;
    private readonly Border divider;
    private readonly TrafficLight[] trafficLights;
    private readonly global::Avalonia.Controls.Shapes.Path? macFullScreenSymbol;
    private readonly PhosphorIcon? winExpandIcon;
    private readonly PhosphorIcon? winRestoreIcon;

    private sealed record TrafficLight(Button Button, Ellipse Face, Control Symbol, IBrush Fill, IBrush PressedFill);

    public Control? TitleBarContent { get => GetValue(TitleBarContentProperty); set => SetValue(TitleBarContentProperty, value); }
    public bool ShowDivider { get => GetValue(ShowDividerProperty); set => SetValue(ShowDividerProperty, value); }
    /// <summary>Window traffic-light / caption buttons mounted above the modal overlay so they are never covered by modal scrims.</summary>
    internal Control WindowControlsOverlay { get; }

    public DesktopWindowTitleBar(DesktopChromeWindow owner)
    {
        this.owner = owner;
        MinHeight = 44;

        var dragSurface = new Border { Background = Brushes.Transparent };
        dragSurface.PointerPressed += OnCaptionPressed;

        title = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(mac ? 104 : 148, 0),
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontFamily = StudioTheme.UiFont,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkSecondary,
            IsHitTestVisible = false
        };

        contentPresenter = new ContentPresenter
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        contentPresenter[!ContentPresenter.ContentProperty] = this[!TitleBarContentProperty];

        contentHost = new Border
        {
            Margin = mac ? new Thickness(88, 0, 10, 0) : new Thickness(12, 0, 148, 0),
            Background = Brushes.Transparent,
            IsVisible = false,
            ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = contentPresenter
        };
        contentHost.PointerPressed += OnContentHostPointerPressed;

        buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 0,
            HorizontalAlignment = mac ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = mac ? new Thickness(14, 0, 0, 0) : new Thickness(0, 0, 5, 0),
            Background = Brushes.Transparent
        };

        void Minimize() => owner.WindowState = WindowState.Minimized;

        if (mac)
        {
            var closePath = new global::Avalonia.Controls.Shapes.Path
            {
                Data = CloseSymbolGeometry,
                Stroke = CloseSymbolBrush,
                StrokeThickness = 1.25,
                StrokeLineCap = PenLineCap.Round,
                Width = 12, Height = 12, Stretch = Stretch.None,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            var minPath = new global::Avalonia.Controls.Shapes.Path
            {
                Data = MinimizeSymbolGeometry,
                Stroke = MinimizeSymbolBrush,
                StrokeThickness = 1.25,
                StrokeLineCap = PenLineCap.Round,
                Width = 12, Height = 12, Stretch = Stretch.None,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            macFullScreenSymbol = new global::Avalonia.Controls.Shapes.Path
            {
                Data = EnterFullScreenGeometry,
                Fill = FullScreenSymbolBrush,
                Width = 12, Height = 12, Stretch = Stretch.None,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };

            var closeLight = CreateTrafficLight("close", "关闭窗口", closePath, owner.Close, "#FF5F57", ClosePressedBrush);
            var minimizeLight = CreateTrafficLight("minimize", "最小化窗口", minPath, Minimize, "#FEBC2E", MinimizePressedBrush);
            var fullScreenLight = CreateTrafficLight("expand", "进入全屏", macFullScreenSymbol, owner.ToggleFullScreen, "#28C840", FullScreenPressedBrush);
            trafficLights = [closeLight, minimizeLight, fullScreenLight];
            closeButton = closeLight.Button;
            minimize = minimizeLight.Button;
            expand = fullScreenLight.Button;

            buttons.PropertyChanged += (_, change) =>
            {
                if (change.Property == IsPointerOverProperty) RefreshTrafficLights();
            };
            foreach (var light in trafficLights)
            {
                buttons.Children.Add(light.Button);
                light.Button.PropertyChanged += (_, change) =>
                {
                    if (change.Property == Button.IsPressedProperty || change.Property == IsEffectivelyEnabledProperty
                        || change.Property == IsFocusedProperty)
                        RefreshTrafficLights();
                };
            }
        }
        else
        {
            trafficLights = [];
            winExpandIcon = CreateWinIcon("square");
            winRestoreIcon = CreateWinIcon("copy");
            var expandIcons = new Grid { Children = { winExpandIcon, winRestoreIcon }, IsHitTestVisible = false };
            minimize = CreateWinButton("minimize", "最小化窗口", CreateWinIcon("minus"), Minimize);
            expand = CreateWinButton("expand", "最大化窗口", expandIcons, owner.ToggleMaximize);
            closeButton = CreateWinButton("close", "关闭窗口", CreateWinIcon("x"), owner.Close, closing: true);
            buttons.Children.Add(minimize);
            buttons.Children.Add(expand);
            buttons.Children.Add(closeButton);
        }

        divider = new Border
        {
            Height = 1,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        };
        divider[!Border.BackgroundProperty] = divider.GetResourceObservable("WorkspaceDividerBrush").ToBinding();

        WindowControlsOverlay = new Border
        {
            Child = buttons,
            Background = Brushes.Transparent,
            HorizontalAlignment = mac ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = mac ? new Thickness(14, 0, 0, 0) : new Thickness(0, 0, 5, 0)
        };
        buttons.Margin = default;
        buttons.HorizontalAlignment = HorizontalAlignment.Center;

        surface = new Grid
        {
            Height = 44,
            Children = { dragSurface, title, contentHost, divider }
        };
        surface[!Panel.BackgroundProperty] = surface.GetResourceObservable("TitleBarBackgroundBrush").ToBinding();

        Content = surface;
        AutomationProperties.SetAutomationId(this, "desktop-window-title-bar");
        AutomationProperties.SetAutomationId(WindowControlsOverlay, "desktop-window-controls");
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        owner.PropertyChanged += OnOwnerPropertyChanged;
        owner.Activated += OnOwnerActivationChanged;
        owner.Deactivated += OnOwnerActivationChanged;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        owner.PropertyChanged -= OnOwnerPropertyChanged;
        owner.Activated -= OnOwnerActivationChanged;
        owner.Deactivated -= OnOwnerActivationChanged;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleBarContentProperty || change.Property == ShowDividerProperty)
            Refresh();
    }

    private void OnOwnerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.TitleProperty || e.Property == Window.WindowStateProperty
            || e.Property == Window.CanMinimizeProperty || e.Property == Window.CanMaximizeProperty
            || e.Property == DesktopChromeWindow.CanCloseProperty
            || e.Property == Window.IsActiveProperty || e.Property == DesktopChromeWindow.IsCaptionBlockedProperty
            || e.Property == DesktopChromeWindow.ExtendContentToTopProperty)
            Refresh();
    }

    private void OnOwnerActivationChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        title.Text = owner.Title;
        var overlay = owner.ExtendContentToTop;
        PseudoClasses.Set(":overlay", overlay);
        if (overlay)
            surface.Background = Brushes.Transparent;
        else
            surface[!Panel.BackgroundProperty] = surface.GetResourceObservable("TitleBarBackgroundBrush").ToBinding();

        var hasContent = TitleBarContent is not null;
        contentHost.IsVisible = hasContent;
        title.IsVisible = !hasContent && !overlay;
        divider.IsVisible = ShowDivider && (hasContent || (title.IsVisible && !string.IsNullOrWhiteSpace(title.Text)));

        var blocked = owner.IsCaptionBlocked;
        closeButton.IsEnabled = owner.CanClose;
        minimize.IsEnabled = owner.CanMinimize && owner.WindowState != WindowState.FullScreen;
        expand.IsEnabled = owner.CanMaximize;

        var restoring = mac ? owner.WindowState == WindowState.FullScreen : owner.WindowState == WindowState.Maximized;
        if (macFullScreenSymbol is not null)
            macFullScreenSymbol.Data = restoring ? ExitFullScreenGeometry : EnterFullScreenGeometry;
        if (winExpandIcon is not null && winRestoreIcon is not null)
        {
            winExpandIcon.IsVisible = !restoring;
            winRestoreIcon.IsVisible = restoring;
        }

        var label = mac
            ? restoring ? "退出全屏" : "进入全屏"
            : restoring ? "还原窗口" : "最大化窗口";
        SetLabel(expand, label);
        PseudoClasses.Set(":fullscreen", owner.WindowState == WindowState.FullScreen);
        PseudoClasses.Set(":inactive", !owner.IsActive);
        PseudoClasses.Set(":modal-blocked", blocked);
        RefreshTrafficLights();
    }

    private void OnContentHostPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled) return;
        // Popup presses can bubble through their logical owner outside the caption's visual tree.
        if (e.Source is not Control source
            || (source != contentHost && !contentHost.IsVisualAncestorOf(source))
            || IsInteractiveControl(source))
            return;

        OnCaptionPressed(sender, e);
    }

    private static bool IsInteractiveControl(Control control)
    {
        for (Visual? current = control; current is not null; current = current.GetVisualParent())
        {
            if (current is Button or TextBox or ComboBox or MenuItem or Menu or ToggleSwitch or CheckBox or Slider)
                return true;
            if (current is DesktopWindowTitleBar) break;
        }
        return false;
    }

    private void OnCaptionPressed(object? sender, PointerPressedEventArgs e)
    {
        if (owner.IsCaptionBlocked || owner.WindowState == WindowState.FullScreen
            || !e.Pointer.IsPrimary
            || e.GetCurrentPoint(owner).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
            return;

        e.Handled = true;
        var isDoubleClick = mac && e.Pointer.Type == PointerType.Mouse
            ? MacWindowChrome.IsCurrentMouseDoubleClick() || e.ClickCount == 2
            : e.ClickCount == 2;
        if (isDoubleClick)
            owner.ToggleMaximize();
        else
            owner.BeginMoveDrag(e);
    }

    private static PhosphorIcon CreateWinIcon(string name) => new(name)
    {
        Width = 15, Height = 15,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private Button CreateWinButton(string id, string label, Control icon, Action invoke, bool closing = false)
    {
        var button = new Button
        {
            Content = icon,
            Width = 44, Height = 32, MinHeight = 0, MinWidth = 0,
            Padding = default, BorderThickness = default, CornerRadius = new CornerRadius(5),
            Cursor = new Cursor(StandardCursorType.Arrow),
            Template = CreateSurfaceTemplate()
        };
        button.Styles.Add(new Style(x => x.OfType<Button>())
        {
            Setters = { new Setter(Button.BackgroundProperty, Brushes.Transparent), new Setter(Button.ForegroundProperty, StudioTheme.InkSecondary) }
        });
        button.Styles.Add(new Style(x => x.OfType<Button>().Class(":pointerover"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, closing ? StudioTheme.Danger : StudioTheme.HoverSurface),
                new Setter(Button.ForegroundProperty, closing ? Brushes.White : StudioTheme.InkPrimary)
            }
        });
        button.Click += (_, _) => invoke();
        AutomationProperties.SetAutomationId(button, "desktop-window-" + id);
        SetLabel(button, label);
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

    private TrafficLight CreateTrafficLight(string id, string label, Control symbol, Action invoke, string fillHex, IBrush pressedFill)
    {
        var fillBrush = StudioTheme.Brush(fillHex);
        var light = new Ellipse
        {
            Fill = fillBrush,
            Stroke = TrafficLightOutline,
            StrokeThickness = 0.5
        };
        var face = new Viewbox
        {
            Width = 14, Height = 14, IsHitTestVisible = false,
            Child = new Grid { Width = 12, Height = 12, Children = { light, symbol } }
        };
        var button = new Button
        {
            Content = face,
            Width = 24, Height = 24, MinWidth = 24, MinHeight = 24,
            Padding = default, BorderThickness = default, CornerRadius = new CornerRadius(12),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Arrow),
            Template = CreateSurfaceTemplate(),
            Classes = { "window-control" }
        };
        button.FocusAdorner = new FuncTemplate<Control>(() => new Ellipse
        {
            Width = 22, Height = 22, Stroke = StudioTheme.Accent, StrokeThickness = 2,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        });
        button.Click += (_, _) => invoke();
        AutomationProperties.SetAutomationId(button, "desktop-window-" + id);
        SetLabel(button, label);
        return new TrafficLight(button, light, symbol, fillBrush, pressedFill);
    }

    private static void SetLabel(Button button, string label)
    {
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
    }

    private void RefreshTrafficLights()
    {
        if (!mac) return;
        var hovered = buttons.IsPointerOver;
        foreach (var light in trafficLights)
        {
            var available = light.Button.IsEffectivelyEnabled;
            light.Face.Fill = available && (owner.IsActive || hovered)
                ? light.Button.IsPressed ? light.PressedFill : light.Fill
                : InactiveTrafficLight;
            light.Symbol.Opacity = available && (hovered || light.Button.IsFocused) ? 1 : 0;
        }
    }
}
