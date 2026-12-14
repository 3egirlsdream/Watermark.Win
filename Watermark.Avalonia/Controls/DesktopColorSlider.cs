using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using static Watermark.Avalonia.Controls.DesktopColorTypography;

namespace Watermark.Avalonia.Controls;

/// <summary>Capture One-inspired precision color slider with bipolar/gradient rail, inline readout, and double-click reset.</summary>
internal sealed class DesktopColorSlider : Border
{
    public Slider Track { get; }
    public NumericUpDown Number { get; }
    private readonly Border output, baseline, modifiedDot;
    private readonly NativeCssTextBlock title, suffix, baselineText;
    private readonly ColorSliderTrackVisual railVisual;
    private readonly string format, unit;
    private readonly double step, defaultValue;
    private readonly Action begin, end, cancel;
    private readonly Action<double> changed;
    private bool syncing, active, hovered, focused;

    public DesktopColorSlider(string label, double min, double max, double step, string format, string unit,
        Action<double> changed, Action begin, Action end, Action cancel,
        IBrush? railGradient = null, double defaultValue = 0)
    {
        this.format = format;
        this.unit = unit;
        this.step = step;
        this.defaultValue = defaultValue;
        this.changed = changed;
        this.begin = begin;
        this.end = end;
        this.cancel = cancel;
        Padding = new Thickness(0, 3, 0, 4);
        UseLayoutRounding = false;

        var body = new StackPanel { Spacing = 2 };
        var heading = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"), Height = 17 };

        title = Text(label, 11.5, 16, "#475569", 500);
        title.VerticalAlignment = VerticalAlignment.Center;
        modifiedDot = new Border
        {
            Width = 4,
            Height = 4,
            CornerRadius = new(999),
            Background = Brush("#2463D4"),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false
        };
        var titleGroup = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { title, modifiedDot }
        };
        titleGroup.DoubleTapped += (_, e) => { ResetToDefault(); e.Handled = true; };
        ToolTip.SetTip(titleGroup, "双击复位到默认值");
        heading.Children.Add(titleGroup);

        baselineText = Text("", 9.5, 13.5, "#2463D4", 600);
        baselineText.FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") };
        baseline = new Border
        {
            Child = baselineText,
            Padding = new Thickness(5, 1),
            CornerRadius = new(999),
            Background = Brush("#162463D4"),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false
        };
        Grid.SetColumn(baseline, 2);
        heading.Children.Add(baseline);

        var regular = NativeCssFontWeight.SystemTypeface(Family, FontWeight.Normal);
        Number = new NumericUpDown
        {
            Minimum = (decimal)min,
            Maximum = (decimal)max,
            Increment = (decimal)step,
            Value = (decimal)defaultValue,
            FormatString = format,
            ShowButtonSpinner = false,
            Height = 14.85,
            MinHeight = 0,
            MinWidth = 0,
            FontFamily = regular.FontFamily,
            FontWeight = regular.Weight,
            FontSize = 11,
            Foreground = Brush("#475569"),
            Background = Brushes.Transparent,
            Padding = new(0),
            BorderThickness = new(0),
            TextAlignment = TextAlignment.Right,
            HorizontalAlignment = HorizontalAlignment.Right,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        TextElement.SetFontFeatures(Number, new FontFeatureCollection { FontFeature.Parse("tnum") });
        Number.Classes.Add("color-value");
        Number.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<TextBox>("PART_TextBox") is { } t)
            {
                t.Classes.Add("color-value-text");
                t.MinHeight = 0;
                t.Height = 14.85;
                t.LineHeight = 14.85;
                t.BorderThickness = new(0);
                t.Margin = new(0);
                t.Padding = new(0);
                t.FocusAdorner = null;
                t.FontSize = 11;
                t.TextAlignment = TextAlignment.Right;
                ScrollViewer.SetVerticalScrollBarVisibility(t, global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
                ScrollViewer.SetHorizontalScrollBarVisibility(t, global::Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden);
            }
        };
        suffix = Text(unit, 11, 14.85, "#475569");
        suffix.FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") };
        suffix.VerticalAlignment = VerticalAlignment.Center;
        var valueBody = new Grid { ColumnDefinitions = new("*,Auto") };
        valueBody.Children.Add(Number);
        Grid.SetColumn(suffix, 1);
        valueBody.Children.Add(suffix);

        output = new Border
        {
            Child = valueBody,
            MinWidth = 42,
            Padding = new Thickness(5, 0.5),
            BorderThickness = new(1),
            BorderBrush = Brushes.Transparent,
            Background = Brushes.Transparent,
            CornerRadius = new(4),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Ibeam)
        };
        output.PointerEntered += (_, _) => { hovered = true; UpdateOutputChrome(); };
        output.PointerExited += (_, _) => { hovered = false; UpdateOutputChrome(); };
        output.GotFocus += (_, _) => { focused = true; UpdateOutputChrome(); };
        output.LostFocus += (_, _) => { focused = false; UpdateOutputChrome(); };
        output.PointerPressed += (_, e) =>
        {
            if (CanEdit() && e.GetCurrentPoint(output).Properties.IsLeftButtonPressed && !Number.IsKeyboardFocusWithin)
            {
                var edit = Number.GetVisualDescendants().OfType<TextBox>().SingleOrDefault();
                edit?.Focus();
                edit?.SelectAll();
            }
        };
        Grid.SetColumn(output, 3);
        heading.Children.Add(output);
        body.Children.Add(heading);

        railVisual = new ColorSliderTrackVisual(min, max, railGradient) { Height = 16, IsHitTestVisible = false };
        Track = new Slider
        {
            Minimum = min,
            Maximum = max,
            TickFrequency = step,
            IsSnapToTickEnabled = true,
            Height = 16,
            MinHeight = 0,
            MinWidth = 0,
            Classes = { "color-range" }
        };
        Track.DoubleTapped += (_, e) => { ResetToDefault(); e.Handled = true; };

        var trackHost = new Grid { Height = 16 };
        trackHost.Children.Add(railVisual);
        trackHost.Children.Add(Track);
        body.Children.Add(trackHost);
        Child = body;

        AutomationProperties.SetName(Number, label);
        AutomationProperties.SetName(Track, label);
        Number.ValueChanged += (_, _) => { if (!syncing && CanEdit() && Number.Value is { } v) Apply((double)v); };
        Track.ValueChanged += (_, _) => { if (!syncing && CanEdit()) Apply(Track.Value); };
        Track.AddHandler(PointerPressedEvent, (_, _) => Begin(), RoutingStrategies.Tunnel);
        Track.AddHandler(PointerReleasedEvent, (_, _) => End(), RoutingStrategies.Bubble, true);
        Track.PointerCaptureLost += (_, _) => End();
        AddHandler(LostFocusEvent, (_, _) => { if (!IsKeyboardFocusWithin) End(); }, RoutingStrategies.Bubble, true);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && active) { active = false; cancel(); e.Handled = true; }
            else if (e.Key == Key.Enter) { End(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        Track.KeyUp += (_, _) => End();

        Id(this, "color-slider");
        Id(heading, "color-slider-heading");
        Id(title, "color-slider-label");
        Id(baseline, "color-slider-baseline");
        Id(output, "color-slider-output");
        Id(Track, "color-slider-track");
        SetValue(defaultValue);
    }

    public void SetRailGradient(IBrush? gradient) => railVisual.SetGradient(gradient);

    private void ResetToDefault()
    {
        if (!CanEdit() || Math.Abs(Track.Value - defaultValue) <= step * 0.1) return;
        Begin();
        SetValue(defaultValue);
        changed(defaultValue);
        End();
    }

    private void Apply(double v)
    {
        Begin();
        SetValue(v);
        changed(v);
    }

    private void UpdateOutputChrome()
    {
        if (focused)
        {
            output.Background = Brushes.White;
            output.BorderBrush = Brush("#2463D4");
        }
        else if (hovered)
        {
            output.Background = Brush("#EEF2F7");
            output.BorderBrush = Brush("#CBD5E1");
        }
        else
        {
            output.Background = Brushes.Transparent;
            output.BorderBrush = Brushes.Transparent;
        }
    }

    private bool CanEdit() => IsEffectivelyEnabled && IsEffectivelyVisible;
    private void Begin() { if (active || !CanEdit()) return; active = true; begin(); }
    private void End() { if (!active) return; active = false; end(); }

    public void SetValue(double value, double? auto = null)
    {
        syncing = true;
        try { Track.Value = value; Number.Value = (decimal)value; }
        finally { syncing = false; }

        var modified = Math.Abs(value - defaultValue) > Math.Max(0.004, step * 0.25);
        modifiedDot.IsVisible = modified;
        title.Foreground = Brush(modified ? "#182131" : "#475569");
        title.FontWeight = modified ? FontWeight.SemiBold : FontWeight.Medium;
        var ink = Brush(modified ? "#182131" : "#596579");
        Number.Foreground = ink;
        suffix.Foreground = ink;

        var numeric = Text(value.ToString(format), 11, 14.85, "#475569");
        numeric.FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") };
        numeric.Measure(Size.Infinity);
        Number.Width = numeric.DesiredSize.Width;

        var measure = Text(value.ToString(format) + unit, 11, 14.85, "#475569");
        measure.FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") };
        measure.Measure(Size.Infinity);
        output.Width = Math.Max(42, measure.DesiredSize.Width + 12);

        var hasAuto = auto.HasValue && Math.Abs(auto.Value) > .004;
        baseline.IsVisible = hasAuto;
        baselineText.Text = hasAuto ? $"自 {(auto!.Value > 0 ? "+" : "")}{auto.Value.ToString(format)}{unit}" : "";
        railVisual.Update(value, hasAuto ? auto : null);
    }

    internal static LinearGradientBrush HorizontalGradient(params (double Offset, string Hex)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative) };
        foreach (var (offset, hex) in stops) brush.GradientStops.Add(new GradientStop(Color.Parse(hex), offset));
        return brush;
    }

    private sealed class ColorSliderTrackVisual(double min, double max, IBrush? gradient) : Control
    {
        private static readonly IBrush NeutralRail = Brush("#DCE2EC");
        private static readonly IBrush ActiveFill = Brush("#2463D4");
        private static readonly IBrush ZeroTickBrush = Brush("#94A3B8");
        private static readonly IBrush AutoMarkerFill = Brush("#2463D4");
        private static readonly Pen AutoMarkerHalo = new(Brushes.White, 1.2);
        private IBrush? railGradient = gradient;
        private double currentValue;
        private double? autoValue;

        public void SetGradient(IBrush? next) { railGradient = next; InvalidateVisual(); }

        public void Update(double value, double? auto)
        {
            currentValue = value;
            autoValue = auto;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (Bounds.Width <= 12 || Bounds.Height <= 0 || max <= min) return;
            const double thumbHalf = 6.0;
            var left = thumbHalf;
            var span = Math.Max(1, Bounds.Width - thumbHalf * 2);
            var cy = Bounds.Height / 2;
            const double railH = 3.0;
            var railRect = new Rect(left, cy - railH / 2, span, railH);

            // Base or semantic gradient rail
            context.DrawRectangle(railGradient ?? NeutralRail, null, new RoundedRect(railRect, 1.5));

            var isBipolar = min < 0 && max > 0;
            double XOf(double v) => left + Math.Clamp((v - min) / (max - min), 0, 1) * span;

            // Active fill for non-gradient rails (center-origin for bipolar, left-origin for unipolar)
            if (railGradient is null)
            {
                var anchorX = isBipolar ? XOf(0) : left;
                var valueX = XOf(currentValue);
                var fillX = Math.Min(anchorX, valueX);
                var fillW = Math.Abs(valueX - anchorX);
                if (fillW > 0.5)
                    context.DrawRectangle(ActiveFill, null, new RoundedRect(new Rect(fillX, cy - railH / 2, fillW, railH), 1.5));
            }

            // Center zero tick for bipolar sliders
            if (isBipolar)
            {
                var zeroX = XOf(0);
                context.DrawRectangle(ZeroTickBrush, null, new Rect(zeroX - 0.5, cy - 3.5, 1, 7));
            }

            // Reference look auto-baseline marker on the rail
            if (autoValue is { } auto)
            {
                var ax = XOf(auto);
                context.DrawRectangle(AutoMarkerFill, AutoMarkerHalo, new RoundedRect(new Rect(ax - 2, cy - 4.5, 4, 9), 1.5));
            }
        }
    }
}

internal static class DesktopColorTypography
{
    internal static readonly FontFamily Family = new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    internal static NativeCssTextBlock Text(string text, double size, double line, string color, int weight = 400) => new()
    {
        Text = text,
        FontFamily = weight >= 700 ? NativeCssSystemFonts.Resolve(Family, FontWeight.Bold) : Family,
        FontSize = size,
        LineHeight = line,
        FontWeight = (FontWeight)weight,
        Foreground = Brush(color)
    };
    internal static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    internal static void Id(Control control, string id) => AutomationProperties.SetAutomationId(control, id);
}
