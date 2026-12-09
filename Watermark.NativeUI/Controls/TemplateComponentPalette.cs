using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed class TemplateComponentPalette : Grid
{
    private readonly DesignerLayerTree layers;
    private readonly Border layersHost;
    private readonly Button trigger;
    private readonly Border panel;
    private readonly UniformGrid tiles;
    private readonly ComponentButton photoFrame;
    private readonly TextBlock componentHeading = new() { Text = "水印组件", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkPrimary };

    private readonly ScrollViewer? layoutScroll;
    private readonly DispatcherTimer dismissTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private bool pinned;
    private bool dragging;

    private bool IsBusyInteracting => dragging || layers.IsInteracting;
    public bool IsExpanded => panel.IsVisible;
    public Button ToggleButton => trigger;
    public Func<Type, Task>? AddRequested { get; set; }
    public Action<string>? ReportError { get; set; }
    public event Action? Expanded;
    public event Action? Collapsed;

    public TemplateComponentPalette(DesignerLayerTree layers, Control? layout = null)
    {
        this.layers = layers;
        layers.AllowRootTailDrop = true;
        layers.InteractionEnded += ScheduleDismiss;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        RowDefinitions = new RowDefinitions("Auto,*");
        RowSpacing = 5;
        Margin = new Thickness(14, 12, 8, 8);
        TextElement.SetFontFamily(this, StudioTheme.UiFont);
        trigger = new Button
        {
            Content = new PhosphorIcon("squares-four") { Width = 19, Height = 19 },
            Width = 36, Height = 36, MinWidth = 0, MinHeight = 0, Padding = default,
            Background = StudioTheme.CardSurface, Foreground = StudioTheme.InkPrimary,
            BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand), Classes = { "color-action" }
        };
        AutomationProperties.SetAutomationId(trigger, "template-components-toggle");
        var triggerName = layout is null ? "组件和图层" : "组件、图层和布局";
        AutomationProperties.SetName(trigger, triggerName);
        ToolTip.SetTip(trigger, triggerName);
        trigger.Click += (_, _) =>
        {
            if (pinned) TryClose();
            else { pinned = true; SetExpanded(true); }
        };
        Children.Add(new Border
        {
            Child = trigger, HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(9), BoxShadow = StudioTheme.FloatingShadow
        });

        tiles = new UniformGrid { Columns = 4, ColumnSpacing = 5, RowSpacing = 5 };
        foreach (var component in TemplateComponentDrag.Components)
            if (component != TemplateComponentDrag.PhotoFrame) tiles.Children.Add(new ComponentButton(this, component));
        photoFrame = new ComponentButton(this, TemplateComponentDrag.PhotoFrame);
        var tools = new StackPanel
        {
            Spacing = 7, Margin = new Thickness(10, 9, 10, 10),
            Children =
            {
                componentHeading,
                tiles
            }
        };
        var divider = new Border { Height = 1, Background = StudioTheme.Border };
        Grid.SetRow(divider, 1);
        layersHost = new Border { Child = layers };
        Grid.SetRow(layersHost, 2);
        var components = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Children = { tools, divider, layersHost } };
        Control content = components;
        if (layout is not null)
        {
            layers.UseCompactDesktopActions = true;
            var layoutHeading = new Border
            {
                Background = StudioTheme.SubtleSurface, BorderBrush = StudioTheme.Border,
                BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 7),
                Child = new TextBlock { Text = "布局", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkPrimary }
            };
            layoutScroll = new ScrollViewer
            {
                Background = StudioTheme.PanelSurface, Content = layout,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            AutomationProperties.SetName(layoutScroll, "布局");
            // Keep layout gestures and their popups open when the pointer leaves the panel.
            layoutScroll.AddHandler(PointerPressedEvent, (_, _) => pinned = true, RoutingStrategies.Tunnel);
            SetRow(layoutScroll, 1);
            var layoutSection = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { layoutHeading, layoutScroll } };
            var columnDivider = new Border { Background = StudioTheme.Border };
            SetColumn(columnDivider, 1);
            SetColumn(layoutSection, 2);
            content = new Grid { ColumnDefinitions = new ColumnDefinitions("5*,1,7*"), Children = { components, columnDivider, layoutSection } };
        }
        var panelContent = new Border
        {
            CornerRadius = new CornerRadius(9),
            ClipToBounds = true,
            Child = content
        };
        panel = new Border
        {
            IsVisible = false,
            Background = StudioTheme.CardSurface, BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), BoxShadow = StudioTheme.FloatingShadow,
            Child = panelContent
        };
        SetRow(panel, 1);
        AutomationProperties.SetAutomationId(panel, "template-components-panel");
        Children.Add(panel);
        dismissTimer.Tick += (_, _) =>
        {
            dismissTimer.Stop();
            if (pinned || IsBusyInteracting || IsPointerOver) return;
            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox input
                && input.FindAncestorOfType<TemplateComponentPalette>() == this) return;
            SetExpanded(false);
        };
        LostFocus += (_, _) => ScheduleDismiss();
    }

    public void ShowCollageComponents(bool collage)
    {
        if (tiles.Children.Contains(photoFrame) == collage) return;
        if (collage) tiles.Children.Add(photoFrame);
        else tiles.Children.Remove(photoFrame);
        componentHeading.Text = collage ? "组件" : "水印组件";
        InvalidateMeasure();
    }

    public void DetachLayers()
    {
        if (ReferenceEquals(layersHost.Child, layers))
            layersHost.Child = null;
        layers.UseCompactDesktopActions = false;
    }

    public void AttachLayers()
    {
        if (!ReferenceEquals(layersHost.Child, layers))
            layersHost.Child = layers;
        layers.UseCompactDesktopActions = layoutScroll is not null;
    }

    public bool TryClose()
    {
        if (!IsExpanded || IsBusyInteracting) return false;
        var restoreFocus = IsKeyboardFocusWithin;
        Reset();
        if (restoreFocus) trigger.Focus();
        return true;
    }

    public void ExpandPinned()
    {
        pinned = true;
        SetExpanded(true);
    }

    public void Reset()
    {
        pinned = false;
        SetExpanded(false);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var availablePanelHeight = Math.Max(0, availableSize.Height - trigger.Height - RowSpacing);
        var hasLayout = layoutScroll is not null;
        panel.Width = Math.Min(hasLayout ? 610 : 276, availableSize.Width);
        panel.Height = hasLayout ? Math.Min(510, availablePanelHeight * .72) : Math.Min(315, availablePanelHeight);
        tiles.Columns = hasLayout && panel.Width < 450 ? 2
            : hasLayout && panel.Width < 570 && tiles.Children.Count == 5 ? 3
            : tiles.Children.Count;
        return base.MeasureOverride(availableSize);
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        if (e.Pointer.Type == PointerType.Mouse && IsEffectivelyEnabled) SetExpanded(true);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ScheduleDismiss();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Reset();
        base.OnDetachedFromVisualTree(e);
    }

    private void SetExpanded(bool expanded)
    {
        dismissTimer.Stop();
        if (IsExpanded == expanded) return;
        panel.IsVisible = expanded;
        trigger.Classes.Set("active", expanded);
        if (expanded)
        {
            if (layoutScroll is not null) layoutScroll.Offset = default;
            Expanded?.Invoke();
        }
        else Collapsed?.Invoke();
    }

    private void ScheduleDismiss()
    {
        if (IsExpanded && !pinned && !IsBusyInteracting && !IsPointerOver) dismissTimer.Start();
    }

    private async Task DragAsync(Type type, PointerPressedEventArgs e)
    {
        dragging = true;
        dismissTimer.Stop();
        try { await DragDrop.DoDragDropAsync(e, TemplateComponentDrag.Create(type), DragDropEffects.Copy); }
        catch (Exception ex) { ReportError?.Invoke(ex.Message); }
        finally { dragging = false; ScheduleDismiss(); }
    }

    private sealed class ComponentButton : Button
    {
        private readonly TemplateComponentPalette palette;
        private readonly Type type;
        private IPointer? pressedPointer;
        private PointerPressedEventArgs? pressedArgs;
        private Point pressPoint;
        private bool dragged;
        protected override Type StyleKeyOverride => typeof(Button);

        public ComponentButton(TemplateComponentPalette palette, TemplateComponentDrag.Component component)
        {
            this.palette = palette;
            type = component.Type;
        var icon = new PhosphorIcon(component.Icon) { Width = 17, Height = 17, HorizontalAlignment = HorizontalAlignment.Center };
            TextElement.SetForeground(icon, ComponentTint(component.Type));
            Content = new StackPanel
            {
                Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    icon,
                    new TextBlock { Text = component.Name, FontSize = 11, TextAlignment = TextAlignment.Center }
                }
            };
            Height = 45; MinWidth = 0; MinHeight = 0; Padding = default;
            HorizontalAlignment = HorizontalAlignment.Stretch;
            HorizontalContentAlignment = HorizontalAlignment.Center;
            VerticalContentAlignment = VerticalAlignment.Center;
            Background = StudioTheme.PanelSurface; Foreground = StudioTheme.InkPrimary;
            BorderBrush = StudioTheme.Border; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(6);
            Cursor = new Cursor(StandardCursorType.Hand);
            Classes.Add("color-action");
            AutomationProperties.SetAutomationId(this, "template-component-" + component.Key);
            AutomationProperties.SetName(this, "添加" + component.Name);
            Click += async (_, _) =>
            {
                if (!palette.dragging && palette.AddRequested is { } add) await add(type);
            };
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (e.Pointer.Type == PointerType.Mouse && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                pressedPointer = e.Pointer;
                pressedArgs = e;
                pressPoint = e.GetPosition(this);
                dragged = false;
            }
            base.OnPointerPressed(e);
        }

        protected override async void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (!ReferenceEquals(pressedPointer, e.Pointer) || pressedArgs is not { } startArgs || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
                || ((Vector)(e.GetPosition(this) - pressPoint)).Length < 5) return;
            pressedPointer = null;
            pressedArgs = null;
            dragged = true;
            e.Handled = true;
            await palette.DragAsync(type, startArgs);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            pressedPointer = null;
            pressedArgs = null;
            base.OnPointerReleased(e);
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            pressedPointer = null;
            pressedArgs = null;
            base.OnPointerCaptureLost(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key is Key.Enter or Key.Space) dragged = false;
            base.OnKeyDown(e);
        }

        protected override void OnClick()
        {
            if (!dragged) base.OnClick();
        }

        private static IBrush ComponentTint(Type type) => type switch
        {
            var t when t == typeof(WMCollageTemplate) => StudioTheme.Accent,
            var t when t == typeof(WMContainer) => StudioTheme.ContainerTint,
            var t when t == typeof(WMText) => StudioTheme.TextTint,
            var t when t == typeof(WMLogo) => StudioTheme.LogoTint,
            _ => StudioTheme.LineTint
        };
    }
}
