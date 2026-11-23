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
    public Control View => this;
    public void CloseEditor() => End();
    public void Dispose() => End();
    public Slider Track { get; }
    public NumericUpDown Number { get; }

    public InspectorNumericField(string label, double value, double min, double max, double step,
        Action<double> changed, Action begin, Action end, Action cancel, string unit = "", bool showLabel = true)
    {
        this.begin = begin; this.end = end; this.cancel = cancel;
        ColumnDefinitions = new ColumnDefinitions(showLabel ? "Auto,*,76" : "*,76");
        ColumnSpacing = 10; MinHeight = 38; UseLayoutRounding = false;
        Classes.Add("inspector-number");
        var caption = new TextBlock { Text = label, FontSize = 11, FontWeight = (FontWeight)650, Foreground = new SolidColorBrush(Color.Parse("#334155")),
            MinWidth = 32, IsVisible = showLabel, VerticalAlignment = VerticalAlignment.Center };
        Children.Add(caption);
        Track = new Slider { Minimum = min, Maximum = max, TickFrequency = step,
            IsSnapToTickEnabled = true, Value = Math.Clamp(value, min, max), MinWidth = 70,
            VerticalAlignment = VerticalAlignment.Center, MinHeight = 0, Height = 30 };
        Grid.SetColumn(Track, showLabel ? 1 : 0); Children.Add(Track);
        Track.Classes.Add("inspector-range");
        Number = new NumericUpDown { Minimum = (decimal)min, Maximum = (decimal)max,
            Increment = (decimal)step, Value = (decimal)Math.Clamp(value, min, max),
            ShowButtonSpinner = false, FormatString = "0.###", HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12, Height = 30, MinHeight = 30, MinWidth = 0, Padding = new Thickness(0), BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Classes = { "inspector-value" } };
        var readout = new Grid { Width = unit.Length > 2 ? 94 : 76, Height = 30, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            ColumnDefinitions = new ColumnDefinitions("*,Auto"), Classes = { "inspector-readout" } };
        var border = new Border { Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.Parse("#CFD6DF")), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5) };
        Grid.SetColumnSpan(border, 2); readout.Children.Add(border);
        Number.Margin = new Thickness(8, 0, unit.Length == 0 ? 8 : 0, 0); readout.Children.Add(Number);
        var suffix = new TextBlock { Text = unit, FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#516074")), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 8, 0), IsVisible = unit.Length > 0 };
        Grid.SetColumn(suffix, 1); readout.Children.Add(suffix); Grid.SetColumn(readout, showLabel ? 2 : 1); Children.Add(readout);
        ToolTip.SetTip(Track, label); ToolTip.SetTip(Number, label);
        global::Avalonia.Automation.AutomationProperties.SetName(Track, label);
        global::Avalonia.Automation.AutomationProperties.SetName(Number, label);
        Track.PropertyChanged += (_, e) =>
        {
            if (e.Property != Slider.ValueProperty || syncing) return;
            Apply(Track.Value);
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

        void Apply(double next)
        {
            Begin();
            syncing = true;
            try { Track.Value = next; Number.Value = (decimal)next; }
            finally { syncing = false; }
            changed(next);
        }
    }

    private void Begin() { if (active) return; active = true; begin(); }
    private void End() { if (!active) return; active = false; end(); }

    public void SetValue(double value)
    {
        syncing = true;
        try { Track.Value = value; Number.Value = (decimal)value; }
        finally { syncing = false; }
    }
}
