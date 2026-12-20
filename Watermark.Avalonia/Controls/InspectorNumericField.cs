using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>The desktop inspector's range and numeric entry share one gesture.</summary>
public sealed class InspectorNumericField : Grid, INativeNumericPresentation
{
    private bool syncing;
    private bool active;
    private readonly Action begin;
    private readonly Action end;
    private readonly Action cancel;
    private readonly WindowsRange? windowsRange;
    private readonly GradientStops? rangeGradient;
    private readonly TextBlock? responsiveCaption;
    public Control View => this;
    public void CloseEditor() => End();
    public void Dispose() => End();
    public Slider Track { get; }
    public NumericUpDown Number { get; }
    internal Border NumberFrame { get; }

    public InspectorNumericField(string label, double value, double min, double max, double step,
        Action<double> changed, Action begin, Action end, Action cancel, string unit = "", bool showLabel = true,
        bool desktopInspector = false, bool responsive = false)
        : this(null, label, value, min, max, step, changed, begin, end, cancel, unit, showLabel, desktopInspector, responsive: responsive)
    {
    }

    internal InspectorNumericField(NumericUpDown? number, string label, double value, double min, double max, double step,
        Action<double> changed, Action begin, Action end, Action cancel, string unit = "", bool showLabel = true,
        bool desktopInspector = false, bool matchBrowserRange = false, bool responsive = false)
    {
        this.begin = begin; this.end = end; this.cancel = cancel;
        var stepText = step.ToString("0.########", CultureInfo.InvariantCulture);
        var decimalPoint = stepText.IndexOf('.');
        var precision = decimalPoint < 0 ? 0 : stepText.Length - decimalPoint - 1;
        var format = precision == 0 ? "0" : "0." + new string('#', precision);
        if (desktopInspector && OperatingSystem.IsWindows())
            windowsRange = new WindowsRange(min, max, step, precision);
        var readoutWidth = unit.Length > 2 ? 94 : 76;
        ColumnDefinitions = new ColumnDefinitions(showLabel ? $"Auto,*,{readoutWidth}" : $"*,{readoutWidth}");
        ColumnSpacing = 10; MinHeight = desktopInspector ? 42 : 38; UseLayoutRounding = false;
        Classes.Add("inspector-number");
        var caption = desktopInspector ? DesktopColorTypography.Text(label, 11, 14.85, "#334155", 650)
            : new TextBlock { Text = label, FontSize = 11, FontWeight = (FontWeight)650, Foreground = DesktopColorTypography.Brush("#334155") };
        caption.MinWidth = 32;
        caption.IsVisible = showLabel;
        caption.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(caption);
        Track = new Slider { Minimum = min, Maximum = max, TickFrequency = step,
            IsSnapToTickEnabled = true, Value = windowsRange?.Project(value) ?? Math.Clamp(value, min, max), MinWidth = 70,
            VerticalAlignment = VerticalAlignment.Center, MinHeight = 0, Height = 30 };
        Grid.SetColumn(Track, showLabel ? 1 : 0); Children.Add(Track);
        Track.Classes.Add("inspector-range");
        if (desktopInspector)
            Track.ZIndex = 1;
        if (desktopInspector || matchBrowserRange)
        {
            Track.SmallChange = step;
            Track.LargeChange = Math.Max(step, (max - min) / 10);
            Track.Classes.Add("continuous-inspector-range");
            Track.FocusAdorner = null;
            rangeGradient =
            [
                new GradientStop(Color.Parse("#2878E5"), 0),
                new GradientStop(Color.Parse("#216FD3"), 0),
                new GradientStop(Color.Parse("#DBE3EE"), 0),
                new GradientStop(Color.Parse("#DBE3EE"), 1)
            ];
            Track.Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, .5, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, .5, RelativeUnit.Relative), GradientStops = rangeGradient };
            UpdateRail(Math.Clamp(value, min, max));
        }
        Number = number ?? new NumericUpDown();
        Number.Minimum = (decimal)min;
        Number.Maximum = (decimal)max;
        Number.Increment = (decimal)step;
        Number.Value = windowsRange?.Readout(value) ?? (decimal)Math.Clamp(value, min, max);
        Number.ShowButtonSpinner = false;
        Number.FormatString = desktopInspector ? format : "0.###";
        Number.HorizontalContentAlignment = HorizontalAlignment.Center;
        Number.VerticalContentAlignment = Number.VerticalAlignment = VerticalAlignment.Center;
        Number.FontSize = 12;
        Number.Height = Number.MinHeight = 30;
        Number.MinWidth = 0;
        Number.Padding = Number.BorderThickness = default;
        Number.Background = Brushes.Transparent;
        Number.Classes.Add("inspector-value");
        if (desktopInspector)
        {
            Number.Classes.Add("template-inspector-value");
            Number.FontFamily = DesktopColorTypography.Family;
            Number.ClipValueToMinMax = true;
        }
        var readout = new Grid { Width = readoutWidth, Height = 30, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            ColumnDefinitions = new ColumnDefinitions("*,Auto"), Classes = { "inspector-readout" } };
        NumberFrame = new Border { Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.Parse("#CFD6DF")), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5) };
        Grid.SetColumnSpan(NumberFrame, 2); readout.Children.Add(NumberFrame);
        var inset = desktopInspector ? 9 : 8;
        Number.Margin = new Thickness(inset, 0, unit.Length == 0 ? inset : 0, 0); readout.Children.Add(Number);
        var suffix = desktopInspector ? DesktopColorTypography.Text(unit, 11, 16.5, "#516074")
            : new TextBlock { Text = unit, FontSize = 11, Foreground = DesktopColorTypography.Brush("#516074") };
        suffix.VerticalAlignment = VerticalAlignment.Center;
        suffix.Margin = new Thickness(2, 0, inset, 0);
        suffix.IsVisible = unit.Length > 0;
        Grid.SetColumn(suffix, 1); readout.Children.Add(suffix); Grid.SetColumn(readout, showLabel ? 2 : 1); Children.Add(readout);
        if (responsive && showLabel)
        {
            responsiveCaption = caption;
            RowDefinitions = new RowDefinitions("0,Auto");
            SetRow(caption, 1);
            SetRow(Track, 1);
            SetRow(readout, 1);
        }
        ToolTip.SetTip(Track, label); ToolTip.SetTip(Number, label);
        global::Avalonia.Automation.AutomationProperties.SetName(Track, label);
        global::Avalonia.Automation.AutomationProperties.SetName(Number, label);
        Track.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty && !syncing)
                Apply(Track.Value, previousTrackValue: e.OldValue as double?);
        };
        Number.ValueChanged += (_, _) =>
        {
            if (!syncing && Number.Value is { } next) Apply((double)next);
        };
        Track.AddHandler(PointerPressedEvent, (_, _) => Begin(), RoutingStrategies.Tunnel);
        Track.AddHandler(PointerReleasedEvent, (_, _) => End(), RoutingStrategies.Bubble, true);
        Track.PointerCaptureLost += (_, _) => End();
        AddHandler(LostFocusEvent, (_, _) =>
        {
            if (!IsKeyboardFocusWithin) End();
        }, RoutingStrategies.Bubble, true);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && active) { active = false; cancel(); e.Handled = true; }
            else if (e.Key == Key.Enter) { End(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        Track.KeyUp += (_, _) => End();

        void Apply(double next, double? previousTrackValue = null)
        {
            if (desktopInspector)
            {
                var snapped = min + Math.Round((next - min) / step, MidpointRounding.AwayFromZero) * step;
                next = Math.Clamp(Math.Round(snapped, precision, MidpointRounding.AwayFromZero), min,
                    previousTrackValue.HasValue ? windowsRange?.LastTick ?? max : max);
            }
            if (windowsRange is not null && previousTrackValue == next)
            {
                // Staying on the current tick leaves the stored value and its readout intact.
                syncing = true;
                try { Track.SetCurrentValue(Slider.ValueProperty, next); }
                finally { syncing = false; }
                return;
            }

            Begin();
            SetValue(next);
            changed(next);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (responsiveCaption is { } caption)
        {
            var compact = availableSize.Width < 225;
            ColumnDefinitions[0].Width = compact ? new GridLength(0) : GridLength.Auto;
            RowDefinitions[0].Height = compact ? GridLength.Auto : new GridLength(0);
            SetRow(caption, compact ? 0 : 1);
            SetColumnSpan(caption, compact ? 3 : 1);
            // The first column is still present at zero width in the compact grid.
            ColumnSpacing = compact ? 5 : 10;
            Track.MinWidth = compact ? 0 : 70;
        }
        return base.MeasureOverride(availableSize);
    }

    private sealed class WindowsRange
    {
        private readonly double minimum, maximum;
        private readonly decimal start, step, last;
        private readonly int precision;

        public WindowsRange(double minimum, double maximum, double step, int precision)
        {
            this.minimum = minimum;
            this.maximum = maximum;
            this.precision = precision;
            start = Attribute(minimum);
            this.step = Attribute(step);
            last = start + decimal.Floor((Attribute(maximum) - start) / this.step) * this.step;
        }

        public double LastTick => TickValue(last);

        public double Project(double value)
        {
            var units = (Attribute(Math.Clamp(value, minimum, maximum)) - start) / step;
            var closest = start + decimal.Round(units, 0, MidpointRounding.AwayFromZero) * step;
            return TickValue(Math.Min(closest, last));
        }

        // MacSlider writes G17 attributes. WebView2 projects those decimal values onto its step grid.
        static decimal Attribute(double value) =>
            decimal.Parse(value.ToString("G17", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

        private double TickValue(decimal value) =>
            Math.Clamp((double)decimal.Round(value, precision, MidpointRounding.AwayFromZero), minimum, maximum);

        // The number input displays the stored value rounded at the field's precision.
        public decimal Readout(double value) => (decimal)Math.Round(value, precision, MidpointRounding.AwayFromZero);
    }

    private void UpdateRail(double value)
    {
        if (rangeGradient is null) return;
        var range = Track.Maximum - Track.Minimum;
        var fraction = range > 0 ? Math.Clamp((value - Track.Minimum) / range, 0, 1) : 0;
        rangeGradient[1].Offset = fraction;
        rangeGradient[2].Offset = fraction;
    }

    private void Begin() { if (active) return; active = true; begin(); }
    private void End() { if (!active) return; active = false; end(); }

    public void SetValue(double value)
    {
        syncing = true;
        try
        {
            Track.SetCurrentValue(Slider.ValueProperty, windowsRange?.Project(value) ?? value);
            Number.Value = windowsRange?.Readout(value) ?? (decimal)value;
            UpdateRail(value);
        }
        finally { syncing = false; }
    }
}
