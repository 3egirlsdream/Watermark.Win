using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>The native counterpart of WmNumericSlider's touch presentation. External value changes are silent.</summary>
public sealed class MobileNumericField : Grid, Watermark.Avalonia.Controls.INativeNumericPresentation
{
    public static readonly StyledProperty<string> LabelProperty = AvaloniaProperty.Register<MobileNumericField, string>(nameof(Label), "");
    public static readonly StyledProperty<string> UnitProperty = AvaloniaProperty.Register<MobileNumericField, string>(nameof(Unit), "");
    public static readonly StyledProperty<bool> ShowLabelProperty = AvaloniaProperty.Register<MobileNumericField, bool>(nameof(ShowLabel), true);
    public static readonly StyledProperty<double> MinimumProperty = AvaloniaProperty.Register<MobileNumericField, double>(nameof(Minimum));
    public static readonly StyledProperty<double> MaximumProperty = AvaloniaProperty.Register<MobileNumericField, double>(nameof(Maximum), 100);
    public static readonly StyledProperty<double> StepProperty = AvaloniaProperty.Register<MobileNumericField, double>(nameof(Step), 1);
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<MobileNumericField, double>(nameof(Value), coerce: (owner, value) => ((MobileNumericField)owner).Normalize(value));

    private static readonly IBrush Accent = MobileVisuals.Primary, AccentText = MobileVisuals.PrimaryText, Outline = MobileVisuals.Divider;
    private readonly IWMHapticFeedback? haptic;
    private readonly IWMSystemBackDispatcher? systemBack;
    private readonly TextBlock caption = MobileVisuals.Text("", 13.5, weight: FontWeight.Medium);
    private readonly TextBlock number = MobileVisuals.Text("", 14, weight: FontWeight.SemiBold);
    private readonly TextBlock suffix = MobileVisuals.Text("", 11, MobileVisuals.Muted, FontWeight.Medium);
    private readonly Popup picker;
    private readonly Border wheel;
    private readonly Button[] choices = new Button[5];
    private IDisposable? backRegistration;
    private Gesture? gesture;
    private readonly Slider? slider;
    private readonly Border? gradientRail;
    private readonly Border? zeroTick;
    private readonly double resetValue;
    private readonly bool inlineTrackLabel;
    private IPointer? sliderPointer;
    private bool projectingSlider, snappedToZero;
    private ulong lastSliderTap;
    private Point sliderStart, lastTapPosition;
    private bool sliderMoved;
    private bool ready, disposed, applyingInput, interacting, keyboardToggle;
    public Control View => this;
    public void SetValue(double value) => Value = value;
    public void SetRailGradient(IBrush? brush)
    {
        if (gradientRail is null || slider is null) return;
        gradientRail.Background = brush;
        gradientRail.IsVisible = brush is not null;
        slider.Classes.Set("gradient-rail", brush is not null);
        if (zeroTick is not null)
        {
            zeroTick.IsVisible = Min < 0 && Max > 0;
            zeroTick.Background = brush is not null
                ? new SolidColorBrush(Color.FromArgb(224, 255, 255, 255))
                : new SolidColorBrush(Color.FromArgb(64, 20, 22, 26));
        }
    }
    public void CloseEditor() => ClosePicker();
    public Button Trigger { get; }
    public bool IsPickerOpen => picker.IsOpen;
    public bool IsInteracting => interacting;
    public string Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string Unit { get => GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public bool ShowLabel { get => GetValue(ShowLabelProperty); set => SetValue(ShowLabelProperty, value); }
    public double Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Step { get => GetValue(StepProperty); set => SetValue(StepProperty, value); }
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public event Action<double>? ValueChanged;
    public event Action? InteractionStarted;
    public event Action? InteractionEnded;
    internal event Action? InteractionCancelled;

    public MobileNumericField() : this(null) { }
    public MobileNumericField(IWMHapticFeedback? haptic, IWMSystemBackDispatcher? systemBack = null)
        : this(haptic, systemBack, null) { }

    internal MobileNumericField(IWMHapticFeedback? haptic, IWMSystemBackDispatcher? systemBack, double? trackReset, bool inlineTrackLabel = false)
    {
        this.inlineTrackLabel = inlineTrackLabel;
        this.haptic = haptic; this.systemBack = systemBack;
        ColumnDefinitions = new ColumnDefinitions("*,Auto"); ColumnSpacing = 10; MinHeight = 46;
        Children.Add(caption);
        var readout = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readout.Children.Add(number); readout.Children.Add(suffix);
        Trigger = MobileMotion.SurfaceButton(MobileVisuals.Button("", readout)); Trigger.Width = 76; Trigger.Height = Trigger.MinHeight = 36;
        Trigger.HorizontalContentAlignment = HorizontalAlignment.Center; Trigger.HorizontalAlignment = HorizontalAlignment.Right;
        Trigger.Padding = new Thickness(9, 0); Trigger.BorderThickness = new Thickness(0); Trigger.CornerRadius = new CornerRadius(12);
        if (trackReset is null)
            MobileVisuals.BindToken(Trigger, TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
        else
            Trigger.Background = Brushes.Transparent;
        Trigger.BorderBrush = Brushes.Transparent;
        Grid.SetColumn(Trigger, 1); Children.Add(Trigger);
        Trigger.Click += (_, _) => TogglePicker();

        var rows = new StackPanel();
        for (var index = 0; index < choices.Length; index++)
        {
            var button = MobileMotion.RowButton(MobileVisuals.Button("", MobileVisuals.Text("", 14)));
            button.Height = button.MinHeight = 31; button.Padding = new Thickness(8, 0); button.CornerRadius = new CornerRadius(8);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            ToolTip.SetTip(button, null);
            button.Click += (_, _) => { if (button.Tag is double value) Choose(value); };
            rows.Children.Add(button); choices[index] = button;
        }
        wheel = new Border { Child = rows, Padding = new Thickness(5), CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(0),
            BoxShadow = Gallery.MobileGalleryUi.AppleDialogShadow, Focusable = true };
        MobileVisuals.BindToken(wheel, Border.BackgroundProperty, "SurfaceElevatedBrush");
        // Use the top-level overlay: scrolling panels, drawers and toolbars cannot clip the wheel.
        picker = new Popup { Child = wheel, PlacementTarget = Trigger, Placement = PlacementMode.Center,
            ShouldUseOverlayLayer = true, IsLightDismissEnabled = true, OverlayDismissEventPassThrough = false };
        Children.Add(picker);
        picker.Opened += (_, _) => { backRegistration = this.systemBack?.Register(() => { ClosePicker(true); return true; }); Refresh(); };
        picker.Closed += (_, _) => { backRegistration?.Dispose(); backRegistration = null; EndGesture(); EndInteraction(); Refresh(); };

        WirePointer(Trigger, false); WirePointer(wheel, true);
        AddHandler(KeyDownEvent, HandleKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, HandleKeyUp, RoutingStrategies.Tunnel);
        wheel.AddHandler(KeyDownEvent, HandleKeyDown, RoutingStrategies.Tunnel);
        wheel.AddHandler(KeyUpEvent, HandleKeyUp, RoutingStrategies.Tunnel);
        AddHandler(LostFocusEvent, (_, _) => { if (!IsKeyboardFocusWithin && !picker.IsOpen) EndInteraction(); }, RoutingStrategies.Bubble, true);
        if (trackReset is { } reset)
        {
            resetValue = reset;
            caption.FontSize = 13;
            caption.FontWeight = FontWeight.Medium;
            number.FontSize = 12.5;
            number.FontWeight = FontWeight.SemiBold;
            gradientRail = new Border
            {
                Height = 6,
                CornerRadius = new CornerRadius(3),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0),
                IsHitTestVisible = false,
                IsVisible = false
            };
            zeroTick = new Border
            {
                Width = 2,
                Height = 10,
                CornerRadius = new CornerRadius(1),
                Background = new SolidColorBrush(Color.FromArgb(64, 20, 22, 26)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                IsVisible = false
            };
            slider = new Slider { Height = 26, MinWidth = 44, VerticalAlignment = VerticalAlignment.Center,
                TickPlacement = TickPlacement.None };
            var sliderHost = new Grid { Children = { gradientRail, zeroTick, slider } };
            Children.Add(sliderHost);
            if (inlineTrackLabel)
            {
                MinHeight = 28;
                ColumnDefinitions = new("54,*,Auto");
                ColumnSpacing = 10;
                SetColumn(sliderHost, 1);
                SetColumn(Trigger, 2);
                Trigger.Height = Trigger.MinHeight = 28;
                Trigger.Background = Brushes.Transparent;
                Trigger.HorizontalContentAlignment = HorizontalAlignment.Right;
                Trigger.Padding = new Thickness(0);
            }
            else
            {
                MinHeight = 30;
                RowDefinitions = new("Auto,28");
                ColumnSpacing = 10;
                SetColumn(caption, 0);
                SetRow(caption, 0);
                SetColumn(Trigger, 1);
                SetRow(Trigger, 0);
                SetColumn(sliderHost, 0);
                SetRow(sliderHost, 1);
                SetColumnSpan(sliderHost, 2);
                Trigger.Height = Trigger.MinHeight = 28;
                Trigger.Background = Brushes.Transparent;
                Trigger.HorizontalContentAlignment = HorizontalAlignment.Right;
                Trigger.Padding = new Thickness(0);
            }
            foreach (var choice in choices) choice.Height = choice.MinHeight = choice.MinWidth = 44;
            number.FontFamily = Watermark.Avalonia.Controls.StudioTheme.MonoFont;
            WireSlider(slider);
        }
        ready = true; Refresh();
    }

    private double Min => double.IsFinite(Minimum) ? Minimum : 0;
    private double Max => double.IsFinite(Maximum) && Maximum >= Min ? Maximum : Min;
    private double EffectiveStep => double.IsFinite(Step) && Step > 0 ? Step : 1;
    private int Precision => Math.Max(DecimalPlaces(Min), Math.Max(DecimalPlaces(Max), DecimalPlaces(EffectiveStep)));
    private static int DecimalPlaces(double value)
    {
        var text = value.ToString("0.############", CultureInfo.InvariantCulture); var point = text.IndexOf('.');
        return point < 0 ? 0 : text.Length - point - 1;
    }
    private double Normalize(double value)
    {
        if (!double.IsFinite(value)) return Min;
        var clamped = Math.Clamp(value, Min, Max);
        var stepped = Min + Math.Round((clamped - Min) / EffectiveStep, MidpointRounding.AwayFromZero) * EffectiveStep;
        if (!double.IsFinite(stepped)) return clamped;
        return Math.Clamp(Math.Round(stepped, Precision, MidpointRounding.AwayFromZero), Min, Max);
    }
    private string Format(double value) => value.ToString(Precision == 0 ? "0" : "0." + new string('#', Precision), CultureInfo.InvariantCulture);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (!ready || disposed) return;
        if (change.Property == MinimumProperty || change.Property == MaximumProperty || change.Property == StepProperty)
        { EndGesture(); EndInteraction(); CoerceValue(ValueProperty); Refresh(); }
        else if (change.Property == ValueProperty)
        { if (!applyingInput) { EndGesture(); EndInteraction(); } Refresh(); }
        else if (change.Property == LabelProperty || change.Property == UnitProperty || change.Property == ShowLabelProperty) Refresh();
        else if (change.Property == IsEffectivelyEnabledProperty && !IsEffectivelyEnabled) { ClosePicker(); EndGesture(); EndInteraction(); }
    }

    private void Refresh()
    {
        if (!ready || disposed) return;
        caption.Text = Label; caption.IsVisible = ShowLabel; ColumnSpacing = ShowLabel ? (inlineTrackLabel ? 12 : 10) : (slider is not null ? 10 : 0);
        if (slider is not null)
        {
            var sliderHost = slider.Parent as Control ?? slider;
            if (!inlineTrackLabel)
            {
                RowDefinitions[0].Height = ShowLabel ? GridLength.Auto : new GridLength(0);
                if (ShowLabel)
                {
                    SetRow(Trigger, 0);
                    SetColumn(Trigger, 1);
                    SetRow(sliderHost, 1);
                    SetColumn(sliderHost, 0);
                    SetColumnSpan(sliderHost, 2);
                }
                else
                {
                    SetRow(sliderHost, 1);
                    SetColumn(sliderHost, 0);
                    SetColumnSpan(sliderHost, 1);
                    SetRow(Trigger, 1);
                    SetColumn(Trigger, 1);
                }
            }
            if (zeroTick is not null)
                zeroTick.IsVisible = Min < 0 && Max > 0;
            projectingSlider = true;
            try
            {
                slider.Minimum = Min;
                slider.Maximum = Max;
                slider.SmallChange = EffectiveStep;
                slider.LargeChange = EffectiveStep * 10;
                slider.TickFrequency = Math.Max(EffectiveStep, (Max - Min) / 8);
                slider.Value = Value;
            }
            finally { projectingSlider = false; }
            AutomationProperties.SetName(slider, Label);
        }
        number.Text = Format(Value); suffix.Text = Unit; suffix.IsVisible = !string.IsNullOrEmpty(Unit);
        Trigger.Width = wheel.Width = Unit.Length > 2 ? 92 : slider is not null ? (string.IsNullOrEmpty(Unit) ? 34 : 52) : 78;
        AutomationProperties.SetName(Trigger, $"{Label}，当前 {Format(Value)}{Unit}");
        AutomationProperties.SetHelpText(Trigger, "点击选择数值，上下滑动微调");
        ToolTip.SetTip(Trigger, Label);
        Trigger.Classes.Set("mobile-shadow-selected", picker.IsOpen);
        for (var index = 0; index < choices.Length; index++)
        {
            var raw = Value + (index - 2) * EffectiveStep; var valid = double.IsFinite(raw) && raw >= Min - EffectiveStep / 100 && raw <= Max + EffectiveStep / 100;
            var value = Normalize(raw); var selected = index == 2;
            var button = choices[index]; var text = (TextBlock)button.Content!;
            button.Tag = valid ? value : null; button.IsEnabled = valid; text.Text = valid ? Format(value) : "";
            text.Foreground = selected ? AccentText : MobileVisuals.Muted; text.FontSize = selected ? 18 : 14;
            text.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Medium;
            button.Background = selected ? MobileVisuals.PrimarySoft : Brushes.Transparent;
            AutomationProperties.SetName(button, valid ? $"{Label} {Format(value)}{Unit}" : "已到达范围边界");
            AutomationProperties.SetHelpText(button, selected ? "当前数值" : "选择数值");
        }
    }

    public void OpenPicker()
    {
        if (disposed || !IsEffectivelyEnabled || picker.IsOpen || TopLevel.GetTopLevel(this) is null) return;
        Trigger.Focus(); picker.IsOpen = true;
    }
    public void ClosePicker(bool restoreFocus = false)
    {
        if (picker.IsOpen) picker.IsOpen = false;
        if (restoreFocus && !disposed && IsEffectivelyEnabled && TopLevel.GetTopLevel(this) is not null) Trigger.Focus();
    }
    private void TogglePicker() { if (picker.IsOpen) ClosePicker(true); else OpenPicker(); }
    private void ApplyUserValue(double value, bool feedback = true)
    {
        if (disposed || !IsEffectivelyEnabled || !double.IsFinite(value)) return;
        var next = Normalize(value); if (next.Equals(Value)) return;
        if (!interacting) { interacting = true; InteractionStarted?.Invoke(); }
        if (disposed) return;
        applyingInput = true;
        try { SetCurrentValue(ValueProperty, next); }
        finally { applyingInput = false; }
        ValueChanged?.Invoke(next);
        if (feedback) haptic?.Perform();
    }
    private void EndInteraction() { if (!interacting) return; interacting = false; InteractionEnded?.Invoke(); }
    private void Choose(double value)
    {
        try { ApplyUserValue(value); }
        finally { EndInteraction(); ClosePicker(true); }
    }

    private void WirePointer(Control surface, bool isWheel)
    {
        surface.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (disposed || !IsEffectivelyEnabled || !e.GetCurrentPoint(surface).Properties.IsLeftButtonPressed) return;
            if (gesture is not null) { e.PreventGestureRecognition(); e.Handled = true; return; }
            var point = e.GetPosition(surface);
            var option = isWheel ? (int)Math.Floor((point.Y - 6) / choices[0].Height) : -1;
            var tapValue = option >= 0 && option < choices.Length ? choices[option].Tag as double? : null;
            gesture = new Gesture(e.Pointer, surface, point.Y, Value, tapValue);
            e.Pointer.Capture(surface); surface.Focus(); e.PreventGestureRecognition(); e.Handled = true;
        }, RoutingStrategies.Tunnel);
        surface.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (gesture is not { } current || current.Pointer != e.Pointer || current.Surface != surface) return;
            var distance = current.StartY - e.GetPosition(surface).Y;
            if (!current.Moved && Math.Abs(distance) < (isWheel ? 8 : 10)) return;
            current.Moved = true;
            var steps = Math.Round(distance / 24, MidpointRounding.AwayFromZero);
            ApplyUserValue(current.StartValue + steps * EffectiveStep); e.Handled = true;
        }, RoutingStrategies.Tunnel);
        surface.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (gesture is not { } current || current.Pointer != e.Pointer || current.Surface != surface) return;
            EndGesture();
            if (!current.Moved)
            { if (isWheel) { if (current.TapValue is { } value) Choose(value); } else TogglePicker(); }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        surface.PointerCaptureLost += (_, e) => { if (gesture?.Pointer == e.Pointer) EndGesture(); };
        surface.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (gesture is not null || disposed || !IsEffectivelyEnabled || e.Delta.Y == 0) return;
            try { ApplyUserValue(Value + Math.Sign(e.Delta.Y) * EffectiveStep); }
            finally { EndInteraction(); }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }
    private void WireSlider(Slider track)
    {
        track.ValueChanged += (_, _) =>
        {
            if (!projectingSlider && sliderPointer is null) ApplyUserValue(track.Value, feedback: false);
        };
        track.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (sliderPointer is not null || !IsEffectivelyEnabled || !e.GetCurrentPoint(track).Properties.IsLeftButtonPressed) return;
            sliderPointer = e.Pointer;
            sliderStart = e.GetPosition(track);
            sliderMoved = false;
            snappedToZero = false;
            e.Pointer.Capture(track);
            track.Focus();
            e.PreventGestureRecognition();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        track.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (sliderPointer != e.Pointer) return;
            var point = e.GetPosition(track);
            if (((Vector)(point - sliderStart)).Length > 4) sliderMoved = true;
            if (sliderMoved) ChangeSlider(point.X);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        track.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (sliderPointer != e.Pointer) return;
            var point = e.GetPosition(track);
            if (!sliderMoved && lastSliderTap != 0 && e.Timestamp - lastSliderTap <= 320 && ((Vector)(point - lastTapPosition)).Length <= 24)
            {
                ApplyUserValue(resetValue);
                lastSliderTap = 0;
            }
            else
            {
                ChangeSlider(point.X);
                lastSliderTap = sliderMoved ? 0 : e.Timestamp;
                lastTapPosition = point;
            }
            FinishSlider();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        track.PointerCaptureLost += (_, e) => { if (sliderPointer == e.Pointer) FinishSlider(); };
    }

    private void ChangeSlider(double x)
    {
        var width = slider!.Bounds.Width;
        var value = Min + (Max - Min) * Math.Clamp((x - 9) / Math.Max(1, width - 18), 0, 1);
        var zero = Min < 0 && Max > 0 && Math.Abs(value) <= (Max - Min) * .025;
        ApplyUserValue(zero ? 0 : value, feedback: zero && !snappedToZero);
        snappedToZero = zero;
    }

    private void FinishSlider()
    {
        var owner = sliderPointer;
        sliderPointer = null;
        if (owner is null) return;
        if (owner.Captured == slider) owner.Capture(null);
        EndInteraction();
    }

    internal void FinishInput()
    {
        ClosePicker();
        FinishSlider();
        EndGesture();
        EndInteraction();
    }

    private void EndGesture()
    {
        if (gesture is not { } current) return;
        gesture = null;
        if (ReferenceEquals(current.Pointer.Captured, current.Surface)) current.Pointer.Capture(null);
        EndInteraction();
    }
    private void HandleKeyDown(object? sender, KeyEventArgs e)
    {
        if (disposed || !IsEffectivelyEnabled || e.Handled) return;
        var next = e.Key switch { Key.Up => Value + EffectiveStep, Key.Down => Value - EffectiveStep,
            Key.PageUp => Value + 10 * EffectiveStep, Key.PageDown => Value - 10 * EffectiveStep,
            Key.Home => Min, Key.End => Max, _ => double.NaN };
        if (!double.IsNaN(next)) { ApplyUserValue(next); e.Handled = true; }
        else if (e.Key == Key.Escape && picker.IsOpen) { ClosePicker(true); e.Handled = true; }
        else if (e.Key == Key.Escape && slider is not null && interacting)
        {
            interacting = false;
            InteractionCancelled?.Invoke();
            FinishInput();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Space)
        {
            if (!keyboardToggle)
            {
                keyboardToggle = true;
                if (e.Source is Button { Tag: double value } && picker.IsOpen) Choose(value);
                else TogglePicker();
            }
            e.Handled = true;
        }
    }
    private void HandleKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End) { EndInteraction(); e.Handled = true; }
        else if (e.Key == Key.Escape && slider is not null && interacting)
        {
            interacting = false;
            InteractionCancelled?.Invoke();
            FinishInput();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Space) { keyboardToggle = false; e.Handled = true; }
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    { FinishInput(); keyboardToggle = false; base.OnDetachedFromVisualTree(e); }
    public void Dispose()
    {
        if (disposed) return; disposed = true; FinishInput();
        backRegistration?.Dispose(); backRegistration = null; picker.Child = null;
    }
    private sealed class Gesture(IPointer pointer, Control surface, double startY, double startValue, double? tapValue)
    {
        public IPointer Pointer { get; } = pointer;
        public Control Surface { get; } = surface;
        public double StartY { get; } = startY;
        public double StartValue { get; } = startValue;
        public double? TapValue { get; } = tapValue;
        public bool Moved { get; set; }
    }
}
