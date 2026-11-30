using System.Runtime.InteropServices;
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
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

/// <summary>FKFinder's caption layout with the platform's usual button placement and actions.</summary>
internal sealed partial class DesktopWindowTitleBar : UserControl
{
    private static readonly IBrush Surface = StudioTheme.Brush("#F7F7F8");
    private static readonly IBrush TitleInk = StudioTheme.Brush("#4A505A");
    private static readonly IBrush Divider = StudioTheme.Brush("#EEEEEE");
    private static readonly IBrush KeyboardFocus = StudioTheme.Brush("#2463D4");
    private static readonly IBrush InactiveTrafficLight = StudioTheme.Brush("#C8C8C8");
    private static readonly IBrush TrafficLightOutline = StudioTheme.Brush("#24000000");
    private readonly DesktopChromeWindow owner;
    private readonly bool mac = OperatingSystem.IsMacOS();
    private readonly TextBlock title;
    private readonly StackPanel buttons;
    private readonly Button minimize;
    private readonly Button expand;
    private readonly Border divider;
    private readonly TrafficLight[] trafficLights;
    private readonly PhosphorIcon expandIcon;
    private readonly PhosphorIcon restoreIcon;

    private sealed record TrafficLight(Button Button, Ellipse Face, Control Symbol, IBrush Fill, IBrush PressedFill);

    public DesktopWindowTitleBar(DesktopChromeWindow owner)
    {
        this.owner = owner;
        var dragSurface = new Border { Background = Brushes.Transparent };
        dragSurface.PointerPressed += OnCaptionPressed;
        title = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(mac ? 104 : 148, 0),
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = TitleInk,
            IsHitTestVisible = false
        };
        expandIcon = CreateIcon(mac ? "corners-out" : "square");
        restoreIcon = CreateIcon(mac ? "corners-in" : "copy");
        var expandIcons = new Grid { Children = { expandIcon, restoreIcon }, IsHitTestVisible = false };

        buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = mac ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = mac ? new Thickness(14, 0, 0, 0) : new Thickness(0, 0, 5, 0),
            Background = Brushes.Transparent
        };
        void Minimize() => owner.WindowState = WindowState.Minimized;
        if (mac)
        {
            var closeLight = CreateTrafficLight("close", "关闭窗口", CreateIcon("x"), owner.Close, "#FF5F57", "#E04A43", "#760E08");
            var minimizeLight = CreateTrafficLight("minimize", "最小化窗口", CreateIcon("minus"), Minimize, "#FEBC2E", "#DEA123", "#805400");
            var fullScreenLight = CreateTrafficLight("expand", "进入全屏", expandIcons, owner.ToggleFullScreen, "#28C840", "#20AD35", "#075D13");
            trafficLights = [closeLight, minimizeLight, fullScreenLight];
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
            minimize = CreateButton("minimize", "最小化窗口", CreateIcon("minus"), Minimize);
            expand = CreateButton("expand", "最大化窗口", expandIcons, owner.ToggleMaximize);
            buttons.Children.Add(minimize);
            buttons.Children.Add(expand);
            buttons.Children.Add(CreateButton("close", "关闭窗口", CreateIcon("x"), owner.Close, closing: true));
        }

        divider = new Border
        {
            Height = 1, VerticalAlignment = VerticalAlignment.Bottom,
            Background = Divider, IsHitTestVisible = false
        };
        Content = new Grid
        {
            Height = 44, Background = Surface,
            Children = { dragSurface, title, buttons, divider }
        };
        AutomationProperties.SetAutomationId(this, "desktop-window-title-bar");
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        owner.PropertyChanged += OnOwnerPropertyChanged;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        owner.PropertyChanged -= OnOwnerPropertyChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnOwnerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.TitleProperty || e.Property == Window.WindowStateProperty
            || e.Property == Window.CanMinimizeProperty || e.Property == Window.CanMaximizeProperty
            || e.Property == Window.IsActiveProperty)
            Refresh();
    }

    private void Refresh()
    {
        title.Text = owner.Title;
        divider.IsVisible = !string.IsNullOrWhiteSpace(title.Text);
        minimize.IsEnabled = owner.CanMinimize && owner.WindowState != WindowState.FullScreen;
        expand.IsEnabled = owner.CanMaximize;

        var restoring = mac ? owner.WindowState == WindowState.FullScreen : owner.WindowState == WindowState.Maximized;
        expandIcon.IsVisible = !restoring;
        restoreIcon.IsVisible = restoring;
        var label = mac
            ? restoring ? "退出全屏" : "进入全屏"
            : restoring ? "还原窗口" : "最大化窗口";
        SetLabel(expand, label);
        RefreshTrafficLights();
    }

    private void OnCaptionPressed(object? sender, PointerPressedEventArgs e)
    {
        if (owner.IsCaptionBlocked || owner.WindowState == WindowState.FullScreen
            || !e.Pointer.IsPrimary
            || e.GetCurrentPoint(owner).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
            return;

        e.Handled = true;
        // AppKit tracks drag gestures when counting clicks. Avalonia can count a
        // click after a drag as the second press of a double-click.
        var clickCount = mac && e.Pointer.Type == PointerType.Mouse
            ? MacCaptionInput.LeftMouseClickCount() ?? e.ClickCount
            : e.ClickCount;
        if (clickCount == 2)
            owner.ToggleMaximize();
        else
            owner.BeginMoveDrag(e);
    }

    private PhosphorIcon CreateIcon(string name) => new(name)
    {
        Width = mac ? 10 : 15,
        Height = mac ? 10 : 15,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private Button CreateButton(string id, string label, Control icon, Action invoke, bool closing = false)
    {
        var button = new Button
        {
            Content = icon,
            Width = mac ? 24 : 44,
            Height = mac ? 24 : 32,
            MinHeight = 0,
            MinWidth = 0,
            Padding = default,
            BorderThickness = default,
            CornerRadius = new CornerRadius(mac ? 12 : 5),
            Cursor = new Cursor(StandardCursorType.Arrow),
            Template = new FuncControlTemplate<Button>((_, names) =>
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
            })
        };
        button.Styles.Add(new Style(x => x.OfType<Button>())
        {
            Setters = { new Setter(Button.BackgroundProperty, Brushes.Transparent), new Setter(Button.ForegroundProperty, StudioTheme.InkSecondary) }
        });
        if (!mac)
        {
            button.Styles.Add(new Style(x => x.OfType<Button>().Class(":focus-visible"))
            {
                Setters = { new Setter(Button.BackgroundProperty, StudioTheme.AccentSoft) }
            });
            button.Styles.Add(new Style(x => x.OfType<Button>().Class(":pointerover"))
            {
                Setters =
                {
                    new Setter(Button.BackgroundProperty, closing ? StudioTheme.Danger : StudioTheme.HoverSurface),
                    new Setter(Button.ForegroundProperty, closing ? Brushes.White : StudioTheme.InkPrimary)
                }
            });
            button.Styles.Add(new Style(x => x.OfType<Button>().Class(":pressed"))
            {
                Setters = { new Setter(Button.BackgroundProperty, closing ? StudioTheme.Brush("#B91C1C") : StudioTheme.BorderStrong) }
            });
            button.Styles.Add(new Style(x => x.OfType<Button>().Class(":disabled"))
            {
                Setters = { new Setter(Button.BackgroundProperty, Brushes.Transparent), new Setter(Button.OpacityProperty, .4) }
            });
        }
        button.Click += (_, _) => { if (!owner.IsCaptionBlocked) invoke(); };
        AutomationProperties.SetAutomationId(button, "desktop-window-" + id);
        SetLabel(button, label);
        return button;
    }

    private static void SetLabel(Button button, string label)
    {
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
    }

    private TrafficLight CreateTrafficLight(string id, string label, Control symbol, Action invoke,
        string fill, string pressedFill, string ink)
    {
        var fillBrush = StudioTheme.Brush(fill);
        var light = new Ellipse
        {
            Fill = fillBrush,
            Stroke = TrafficLightOutline,
            StrokeThickness = .5
        };
        var face = new Viewbox
        {
            Width = 14, Height = 14, IsHitTestVisible = false,
            Child = new Grid { Width = 12, Height = 12, Children = { light, symbol } }
        };
        var button = CreateButton(id, label, face, invoke);
        button.Foreground = StudioTheme.Brush(ink);
        button.FocusAdorner = new FuncTemplate<Control>(() => new Ellipse
        {
            Width = 22, Height = 22, Stroke = KeyboardFocus, StrokeThickness = 2,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        });
        button.Styles.Add(new Style(x => x.OfType<Button>().Class(":disabled"))
        {
            Setters = { new Setter(IsHitTestVisibleProperty, false) }
        });
        return new TrafficLight(button, light, symbol, fillBrush, StudioTheme.Brush(pressedFill));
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

    private static partial class MacCaptionInput
    {
        private static readonly nint Application = GetClass("NSApplication");
        private static readonly nint SharedApplication = GetSelector("sharedApplication");
        private static readonly nint CurrentEvent = GetSelector("currentEvent");
        private static readonly nint EventType = GetSelector("type");
        private static readonly nint ClickCount = GetSelector("clickCount");

        public static int? LeftMouseClickCount()
        {
            const nint leftMouseDown = 1;
            var application = SendMessage(Application, SharedApplication);
            var currentEvent = SendMessage(application, CurrentEvent);
            return currentEvent != 0 && SendMessage(currentEvent, EventType) == leftMouseDown
                ? (int)SendMessage(currentEvent, ClickCount)
                : null;
        }

        [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
        private static partial nint GetClass(string className);

        [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
        private static partial nint GetSelector(string selector);

        [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
        private static partial nint SendMessage(nint receiver, nint selector);
    }
}
