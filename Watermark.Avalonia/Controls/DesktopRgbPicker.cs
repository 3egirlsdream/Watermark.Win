using System.Globalization;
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
using Avalonia.Threading;
using static Watermark.Avalonia.Controls.DesktopColorTypography;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>The desktop RGB editor used by the two template color fields.</summary>
internal sealed class DesktopRgbPicker : ColorView
{
    private enum Format { Rgb, Hsl, Hex }

    private readonly DesktopColorPlane plane = new();
    private readonly Slider hue = new() { Minimum = 0, Maximum = 360, SmallChange = 1, IsDirectionReversed = true, Height = 16, MinHeight = 0 };
    private readonly Border sample = new() { Width = 32, Height = 32, CornerRadius = new(16), VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid channels = new() { ColumnSpacing = 7 };
    private readonly TextBox[] values = [Channel(), Channel(), Channel()];
    private readonly TextBlock[] labels = [Text("", 11, 16.5, "#222222"), Text("", 11, 16.5, "#222222"), Text("", 11, 16.5, "#222222")];
    private readonly Button eyedropper = IconButton("屏幕取色", "eyedropper", 18);
    private readonly Button formatButton = IconButton("切换颜色格式", "caret-up-down", 12);
    private HsvColor hsv;
    private Format format;
    private bool synchronizing, updatingHsv, editingText;
    private Win32ScreenEyedropper? screenPick;
    private int screenPickGeneration;
    private Control? target;

    public DesktopRgbPicker(bool preserveAlpha = true)
    {
        IsAlphaEnabled = preserveAlpha;
        IsAlphaVisible = false;
        UseLayoutRounding = false;
        Width = 234;
        Height = 252;
        hsv = new HsvColor(Color);
        AutomationProperties.SetName(this, "任意颜色");
        AutomationProperties.SetName(plane, "饱和度和明度");
        AutomationProperties.SetName(hue, "色相");
        Id(plane, "desktop-rgb-plane");
        Id(hue, "desktop-rgb-hue");
        Id(sample, "desktop-rgb-sample");
        Id(eyedropper, "desktop-rgb-eyedropper");
        Id(formatButton, "desktop-rgb-format");

        var root = new Grid { RowDefinitions = new("137,46,32,35"), Children = { plane } };
        var tools = new Grid { ColumnDefinitions = new("16,32,*"), ColumnSpacing = 14, Margin = new(11, 0, 15, 0) };
        eyedropper.Width = 16;
        eyedropper.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(eyedropper, "点击屏幕上的颜色");
        tools.Children.Add(eyedropper);
        Grid.SetColumn(sample, 1);
        tools.Children.Add(sample);
        hue.VerticalAlignment = VerticalAlignment.Center;
        hue.Template = HueTemplate();
        Grid.SetColumn(hue, 2);
        tools.Children.Add(hue);
        Grid.SetRow(tools, 1);
        root.Children.Add(tools);

        var channelArea = new Grid { ColumnDefinitions = new("*,20"), RowDefinitions = new("32,35"), Margin = new(23, 0, 17, 0) };
        Grid.SetRowSpan(channels, 2);
        channelArea.Children.Add(channels);
        formatButton.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(formatButton, 1);
        Grid.SetRow(formatButton, 1);
        channelArea.Children.Add(formatButton);
        Grid.SetRow(channelArea, 2);
        Grid.SetRowSpan(channelArea, 2);
        root.Children.Add(channelArea);
        Template = new FuncControlTemplate<DesktopRgbPicker>((_, _) => new Border
        {
            Background = Brushes.White, BorderBrush = Brush("#BEBEBE"), BorderThickness = new(1), Child = root
        });

        foreach (var input in values)
        {
            input.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty && !synchronizing) ReadChannels(); };
            input.LostFocus += (_, _) => RefreshDisplay();
        }
        plane.UserSelected += (saturation, brightness) => SelectHsv(hsv.H, saturation, brightness);
        hue.ValueChanged += (_, _) => { if (!synchronizing) SelectHsv(hue.Value, hsv.S, hsv.V); };
        ColorChanged += (_, e) =>
        {
            if (updatingHsv) return;
            hsv = new HsvColor(e.NewColor);
            RefreshDisplay();
        };
        formatButton.Click += (_, _) => CycleFormat(1);
        formatButton.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down)) return;
            CycleFormat(e.Key == Key.Up ? -1 : 1);
            e.Handled = true;
        };
        eyedropper.Click += (_, _) => PickScreenColor();
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape || screenPick is null) return;
            StopScreenPick();
            e.Handled = true;
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        DetachedFromVisualTree += (_, _) => StopScreenPick();
        LayoutChannels();
        RefreshDisplay();
    }

    public Flyout CreateFlyout(double anchorHeight)
    {
        var theme = new ControlTheme(typeof(FlyoutPresenter))
        {
            Setters = { new Setter(TemplateProperty, new FuncControlTemplate<FlyoutPresenter>((_, scope) =>
            {
                var presenter = new ContentPresenter { Name = "PART_ContentPresenter" };
                presenter[!ContentPresenter.ContentProperty] = new TemplateBinding(ContentControl.ContentProperty);
                scope.Register(presenter.Name, presenter);
                return presenter;
            })) }
        };
        var flyout = new Flyout
        {
            Content = this, FlyoutPresenterTheme = theme, Placement = PlacementMode.BottomEdgeAlignedLeft,
            HorizontalOffset = 1, VerticalOffset = 5 - anchorHeight
        };
        flyout.Opened += (_, _) =>
        {
            target = flyout.Target;
            eyedropper.IsEnabled = target is not null && Win32ScreenEyedropper.CanStart(TopLevel.GetTopLevel(target));
            plane.Focus();
        };
        flyout.Closed += (_, _) => { StopScreenPick(); target = null; };
        return flyout;
    }

    private void LayoutChannels()
    {
        channels.Children.Clear();
        channels.ColumnDefinitions = new(format == Format.Hex ? "*" : "*,*,*");
        channels.RowDefinitions = new("32,35");
        var names = format switch { Format.Rgb => new[] { "R", "G", "B" }, Format.Hsl => new[] { "H", "S", "L" }, _ => new[] { "HEX" } };
        for (var index = 0; index < names.Length; index++)
        {
            labels[index].Text = names[index];
            labels[index].HorizontalAlignment = HorizontalAlignment.Center;
            labels[index].VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(values[index], names[index]);
            Grid.SetColumn(values[index], index);
            Grid.SetColumn(labels[index], index);
            Grid.SetRow(labels[index], 1);
            channels.Children.Add(values[index]);
            channels.Children.Add(labels[index]);
        }
        AutomationProperties.SetName(formatButton, $"切换颜色格式（{format.ToString().ToUpperInvariant()}）");
    }

    private void CycleFormat(int direction)
    {
        var next = ((int)format + direction + 3) % 3;
        format = (Format)next;
        LayoutChannels();
        RefreshDisplay();
    }

    private void RefreshDisplay()
    {
        synchronizing = true;
        try
        {
            plane.Present(hsv);
            hue.Value = hsv.H;
            sample.Background = new SolidColorBrush(Color.FromRgb(Color.R, Color.G, Color.B));
            if (editingText) return;
            var hsl = new HslColor(Color);
            var formatted = format switch
            {
                Format.Rgb => new[] { Number(Color.R), Number(Color.G), Number(Color.B) },
                Format.Hsl => new[] { Number(hsl.H), Number(hsl.S * 100) + "%", Number(hsl.L * 100) + "%" },
                _ => new[] { $"#{Color.R:x2}{Color.G:x2}{Color.B:x2}" }
            };
            for (var index = 0; index < formatted.Length; index++) values[index].Text = formatted[index];
        }
        finally { synchronizing = false; }
    }

    private void ReadChannels()
    {
        editingText = true;
        try
        {
            if (format == Format.Hex)
            {
                var text = (values[0].Text ?? "").Trim();
                if (!text.StartsWith('#')) text = "#" + text;
                if (text.Length == 7 && Color.TryParse(text, out var rgb)) Color = Color.FromArgb(Color.A, rgb.R, rgb.G, rgb.B);
                return;
            }
            if (format == Format.Rgb)
            {
                if (TryByte(values[0], out var red) && TryByte(values[1], out var green) && TryByte(values[2], out var blue))
                    Color = Color.FromArgb(Color.A, red, green, blue);
                return;
            }
            if (TryChannel(values[0], 360, out var h) && TryChannel(values[1], 100, out var s) && TryChannel(values[2], 100, out var l))
            {
                var next = new HslColor(Color.A / 255d, h, s / 100, l / 100).ToHsv();
                SelectHsv(next.H, next.S, next.V);
            }
        }
        finally { editingText = false; }
    }

    private void SelectHsv(double channelHue, double saturation, double value)
    {
        hsv = new HsvColor(Color.A / 255d, channelHue, saturation, value);
        updatingHsv = true;
        try { Color = hsv.ToRgb(); }
        finally { updatingHsv = false; }
        RefreshDisplay();
    }

    private void PickScreenColor()
    {
        if (target is null) return;
        if (screenPick is not null) { StopScreenPick(); return; }
        var generation = ++screenPickGeneration;
        Dispatcher.UIThread.Post(() =>
        {
            if (generation != screenPickGeneration || target is null) return;
            screenPick = Win32ScreenEyedropper.TryStart(TopLevel.GetTopLevel(target), result =>
            {
                if (generation != screenPickGeneration) return;
                screenPick = null;
                if (result is { } picked) Color = Color.FromArgb(Color.A, picked.R, picked.G, picked.B);
            });
        }, DispatcherPriority.Input);
    }

    private void StopScreenPick()
    {
        screenPickGeneration++;
        screenPick?.Dispose();
        screenPick = null;
    }

    private static string Number(double value) => value.ToString("0", CultureInfo.InvariantCulture);
    private static bool TryByte(TextBox input, out byte value) => byte.TryParse(input.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    private static bool TryChannel(TextBox input, double maximum, out double value) =>
        double.TryParse(input.Text?.Trim().TrimEnd('%'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
        && value >= 0 && value <= maximum;

    private static TextBox Channel() => new()
    {
        Height = 32, MinHeight = 0, MinWidth = 0, Padding = new(3, 0), BorderThickness = new(1), BorderBrush = Brush("#D0D0D0"),
        FontSize = 13, FontFamily = new("Arial, sans-serif"), LineHeight = 18, Foreground = Brush("#161616"), Background = Brushes.White,
        CornerRadius = new(0), TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
    };

    private static Button IconButton(string name, string glyph, double size)
    {
        var button = new Button
        {
            Content = new PhosphorIcon(glyph) { Width = size, Height = size }, Classes = { "color-action" },
            Background = Brushes.Transparent, Foreground = Brush("#171717"), BorderThickness = new(0), Padding = new(0),
            MinWidth = 0, MinHeight = 0, Height = 24, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static IControlTemplate HueTemplate() => new FuncControlTemplate<Slider>((slider, scope) =>
    {
        var gradient = new LinearGradientBrush { StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(1, 0, RelativeUnit.Relative) };
        var colors = new[] { Colors.Red, Colors.Magenta, Colors.Blue, Colors.Cyan, Colors.Lime, Colors.Yellow, Colors.Red };
        for (var index = 0; index < colors.Length; index++) gradient.GradientStops.Add(new GradientStop(colors[index], index / 6d));
        var channel = new Border { Background = gradient, Height = 12, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new(3), IsHitTestVisible = false };
        // Slider handles track presses and releases through these named template parts.
        var decrease = TrackButton("PART_DecreaseButton");
        var increase = TrackButton("PART_IncreaseButton");
        var track = new Track
        {
            Name = "PART_Track", Orientation = Orientation.Horizontal, Minimum = slider.Minimum, Maximum = slider.Maximum, IsDirectionReversed = true,
            Margin = new(-7, 0, -7, 0),
            DecreaseButton = decrease, IncreaseButton = increase,
            Thumb = new Thumb
            {
                Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center,
                Template = new FuncControlTemplate<Thumb>((_, _) => new Border { Background = Brushes.Transparent, BorderBrush = Brushes.White, BorderThickness = new(2), CornerRadius = new(7), BoxShadow = BoxShadows.Parse("0 0 2 0 #80000000") })
            }
        };
        track[!Track.ValueProperty] = new TemplateBinding(RangeBase.ValueProperty) { Mode = BindingMode.TwoWay };
        scope.Register(track.Name, track);
        scope.Register(decrease.Name!, decrease);
        scope.Register(increase.Name!, increase);
        return new Grid { Background = Brushes.Transparent, Children = { channel, track } };
    });

    private static RepeatButton TrackButton(string name) => new()
    {
        Name = name,
        Focusable = false,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        Template = new FuncControlTemplate<RepeatButton>((_, _) => new Border { Background = Brushes.Transparent })
    };
}
