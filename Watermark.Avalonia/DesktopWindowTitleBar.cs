using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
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
    private static readonly IBrush InactiveTrafficLight = StudioTheme.Brush("#C8C8C8");
    private static readonly IBrush TrafficLightOutline = StudioTheme.Brush("#24000000");
    private readonly DesktopChromeWindow owner;
    private readonly bool mac = OperatingSystem.IsMacOS();
    private readonly TextBlock title;
    private readonly StackPanel buttons;
    private readonly Button close;
    private readonly Button minimize;
    private readonly Button expand;
    private readonly TrafficLight[] trafficLights;
    private readonly PhosphorIcon expandIcon;
    private readonly PhosphorIcon restoreIcon;

    private sealed record TrafficLight(Button Button, Border Face, Control Symbol, IBrush Fill, IBrush PressedFill);

    public DesktopWindowTitleBar(DesktopChromeWindow owner)
    {
        this.owner = owner;
        var dragSurface = new Border { Background = Brushes.Transparent };
        dragSurface.PointerPressed += OnCaptionPressed;
        title = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(mac ? 96 : 148, 0),
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            IsHitTestVisible = false
        };
        expandIcon = CreateIcon(mac ? "corners-out" : "square");
        restoreIcon = CreateIcon(mac ? "corners-in" : "copy");
        var expandIcons = new Grid { Children = { expandIcon, restoreIcon }, IsHitTestVisible = false };

        close = CreateButton("close", "关闭窗口", CreateIcon("x"), owner.Close, closing: true);
        minimize = CreateButton("minimize", "最小化窗口", CreateIcon("minus"), () => owner.WindowState = WindowState.Minimized);
        expand = CreateButton("expand", "最大化窗口", expandIcons, mac ? owner.ToggleFullScreen : owner.ToggleMaximize);
        buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = mac ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = mac ? new Thickness(11, 0, 0, 0) : new Thickness(0, 0, 5, 0)
        };
        if (mac)
        {
            trafficLights = [WrapTrafficLight(close, "#FF5F57", "#E04A43", "#760E08"),
                WrapTrafficLight(minimize, "#FEBC2E", "#DEA123", "#805400"),
                WrapTrafficLight(expand, "#28C840", "#20AD35", "#075D13")];
            buttons.Children.Add(close);
            buttons.Children.Add(minimize);
            buttons.Children.Add(expand);
            buttons.PropertyChanged += (_, change) =>
            {
                if (change.Property == IsPointerOverProperty) RefreshTrafficLights();
            };
            foreach (var light in trafficLights)
                light.Button.PropertyChanged += (_, change) =>
                {
                    if (change.Property == Button.IsPressedProperty || change.Property == IsEffectivelyEnabledProperty
                        || change.Property == IsFocusedProperty)
                        RefreshTrafficLights();
                };
        }
        else
        {
            trafficLights = [];
            buttons.Children.Add(minimize);
            buttons.Children.Add(expand);
            buttons.Children.Add(close);
        }

        Content = new Border
        {
            Height = 44,
            Background = StudioTheme.ChromeSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new Grid { Children = { dragSurface, title, buttons } }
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
        title.Foreground = owner.IsActive ? StudioTheme.InkSecondary : StudioTheme.InkMuted;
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
            Width = mac ? 22 : 44,
            Height = mac ? 26 : 32,
            MinHeight = 0,
            MinWidth = 0,
            Padding = default,
            BorderThickness = default,
            CornerRadius = new CornerRadius(5),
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

    private static TrafficLight WrapTrafficLight(Button button, string fill, string pressedFill, string ink)
    {
        button.Foreground = StudioTheme.Brush(ink);
        var fillBrush = StudioTheme.Brush(fill);
        var symbol = (Control)button.Content!;
        button.Content = null;
        var light = new Border
        {
            Child = symbol,
            Background = fillBrush,
            BorderBrush = TrafficLightOutline,
            BorderThickness = new Thickness(.5),
            CornerRadius = new CornerRadius(7),
            Width = 14,
            Height = 14,
            IsHitTestVisible = false
        };
        button.Content = light;
        return new TrafficLight(button, light, symbol, fillBrush, StudioTheme.Brush(pressedFill));
    }

    private void RefreshTrafficLights()
    {
        if (!mac) return;
        var hovered = buttons.IsPointerOver;
        foreach (var light in trafficLights)
        {
            var available = light.Button.IsEffectivelyEnabled;
            light.Face.Background = available && (owner.IsActive || hovered)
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
