using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

/// <summary>The mobile crop panel; all geometry is normalized by the existing crop planner.</summary>
public sealed class MobileCropControls : UserControl, IDisposable
{
    private static readonly IBrush Ink = MobileVisuals.Ink, Active = MobileVisuals.Primary, ActiveText = MobileVisuals.PrimaryText;
    private readonly Border surface;
    private readonly StackPanel rows = new() { Spacing = 14, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid geometry = new() { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), MaxWidth = 520 };
    private readonly Grid aspects = new() { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*"), ColumnSpacing = 2, MaxWidth = 520 };
    private readonly Grid angleRow = new() { ColumnDefinitions = new ColumnDefinitions("34,*"), ColumnSpacing = 9, IsVisible = false, MaxWidth = 520 };
    private readonly Dictionary<string, Button> commands = [];
    private readonly Dictionary<WMCropAspectPreset, Button> ratios = [];
    private readonly TextBlock angleCaption = MobileVisuals.Text("0.0°", 12, Active, FontWeight.Bold);
    private WMCropSettings settings = WMCropSettings.Identity;
    private int width = 1, height = 1;
    private bool wide, disposed, posterStyle;
    public void SetPosterStyle(bool value) { if (disposed || posterStyle == value) return; posterStyle = value; Refresh(); }
    private double bottomInset;
    public MobileNumericField Straighten { get; }
    public bool IsStraightenOpen => angleRow.IsVisible;
    public event Action<WMCropSettings>? SettingsChanged;
    public event Action? LayoutChanged;

    public MobileCropControls(IWMHapticFeedback? haptic = null, IWMSystemBackDispatcher? systemBack = null)
    {
        var labels = new[] { ("rotate", "旋转", "顺时针旋转 90 度", "arrow-clockwise"),
            ("horizontal", "水平翻转", "水平翻转", "flip-horizontal"), ("vertical", "垂直翻转", "垂直翻转", "flip-vertical"),
            ("straighten", "拉直", "拉直", "angle") };
        for (var index = 0; index < labels.Length; index++)
        {
            var (key, label, name, icon) = labels[index];
            var copy = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Bottom };
            var glyph = new Grid { Height = 27 }; glyph.Children.Add(MobileVisuals.Icon(icon, 27, Ink));
            copy.Children.Add(glyph); var caption = MobileVisuals.Text(label, 12, Ink); caption.HorizontalAlignment = HorizontalAlignment.Center; copy.Children.Add(caption);
            var button = MobileVisuals.Button(name, copy); button.Classes.Add("color-action"); button.MinHeight = 64; button.CornerRadius = new CornerRadius(8);
            button.Padding = new Thickness(3, 6); button.VerticalContentAlignment = VerticalAlignment.Bottom;
            button.Click += (_, _) => Execute(key); commands[key] = button; Grid.SetColumn(button, index); geometry.Children.Add(button);
            if (index > 0)
            {
                var divider = new Border { Width = 1, Height = 28, Background = MobileVisuals.Brush("#2EFFFFFF"), HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 18, 0, 0), IsHitTestVisible = false, Tag = "divider" };
                Grid.SetColumn(divider, index); geometry.Children.Add(divider);
            }
        }
        angleCaption.HorizontalAlignment = HorizontalAlignment.Center; angleCaption.VerticalAlignment = VerticalAlignment.Top;
        geometry.Children.Add(angleCaption);
        rows.Children.Add(geometry);
        angleRow.Children.Add(MobileVisuals.Text("拉直", 11, MobileVisuals.Brush("#9FA8B5")));
        Straighten = new MobileNumericField(haptic, systemBack) { Label = "拉直", Minimum = -45, Maximum = 45, Step = .1, Unit = "°", ShowLabel = false, MinHeight = 40 };
        Straighten.ValueChanged += value => Change(settings with { StraightenDegrees = Math.Abs(value) < .15 ? 0 : value });
        Straighten.InteractionEnded += Refresh;
        Grid.SetColumn(Straighten, 1); angleRow.Children.Add(Straighten); rows.Children.Add(angleRow);
        var presets = new[] { (WMCropAspectPreset.Free, "自由", 25d, 25d), (WMCropAspectPreset.Original, "原始", 26d, 19d),
            (WMCropAspectPreset.Square, "1:1", 25d, 25d), (WMCropAspectPreset.FourThree, "4:3", 28d, 22d),
            (WMCropAspectPreset.ThreeTwo, "3:2", 28d, 19d), (WMCropAspectPreset.SixteenNine, "16:9", 29d, 16d) };
        for (var index = 0; index < presets.Length; index++)
        {
            var (preset, label, w, h) = presets[index];
            var content = new StackPanel { Spacing = 7, VerticalAlignment = VerticalAlignment.Bottom };
            content.Children.Add(new AspectSymbol(preset == WMCropAspectPreset.Free) { Width = w, Height = h, HorizontalAlignment = HorizontalAlignment.Center });
            var caption = MobileVisuals.Text(label, 12, Ink); caption.HorizontalAlignment = HorizontalAlignment.Center; content.Children.Add(caption);
            var button = MobileVisuals.Button(label, content); button.Classes.Add("color-action"); button.MinHeight = 58;
            button.Padding = new Thickness(1, 4); button.CornerRadius = new CornerRadius(8); button.VerticalContentAlignment = VerticalAlignment.Bottom;
            button.Click += (_, _) => Change(WMCropPlanner.SelectAspect(settings, preset, width, height));
            ratios[preset] = button; Grid.SetColumn(button, index); aspects.Children.Add(button);
        }
        rows.Children.Add(aspects);
        surface = new Border { Child = rows, Background = Brushes.Transparent, Padding = new Thickness(12, 8, 12, 10) }; Content = surface;
        Refresh();
    }
    private void Execute(string key)
    {
        if (disposed || !IsEffectivelyEnabled) return;
        if (key == "straighten")
        { angleRow.IsVisible = !angleRow.IsVisible; if (!angleRow.IsVisible) Straighten.ClosePicker(); Refresh(); LayoutChanged?.Invoke(); return; }
        Change(key switch { "rotate" => WMCropPlanner.RotateClockwise(settings, width, height),
            "horizontal" => settings with { FlipHorizontal = !settings.FlipHorizontal },
            "vertical" => settings with { FlipVertical = !settings.FlipVertical }, _ => settings });
    }
    public void Present(WMCropSettings value, int sourceWidth, int sourceHeight)
    {
        if (disposed) return; width = Math.Max(1, sourceWidth); height = Math.Max(1, sourceHeight);
        settings = WMCropPlanner.Normalize(value, width, height); Refresh();
    }
    public void SetLayout(bool wide, double safeBottom)
    {
        if (disposed) return; this.wide = wide; bottomInset = MobileSafeArea.NormalizeInset(safeBottom); Refresh();
    }
    private void Change(WMCropSettings next)
    {
        if (disposed || !IsEffectivelyEnabled) return;
        next = WMCropPlanner.Normalize(next, width, height); if (next == settings) return;
        settings = next; Refresh(); SettingsChanged?.Invoke(next);
    }
    private void Refresh()
    {
        Straighten.Value = settings.StraightenDegrees; angleCaption.Text = settings.StraightenDegrees.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "°";
        rows.Spacing = posterStyle ? 8 : wide ? 10 : IsStraightenOpen ? 8 : 12;
        rows.VerticalAlignment = wide || posterStyle ? VerticalAlignment.Top : VerticalAlignment.Center;
        surface.Background = Brushes.Transparent;
        surface.Padding = wide || posterStyle ? new Thickness(0, 0, 0, bottomInset) : new Thickness(12, IsStraightenOpen ? 0 : 4, 12, 10 + bottomInset);
        geometry.ColumnDefinitions = new ColumnDefinitions(wide ? "*,*,*" : "*,*,*,*"); geometry.RowDefinitions = new RowDefinitions(wide ? "Auto,Auto" : posterStyle ? "14,62" : "14,68"); geometry.ColumnSpacing = 8; geometry.RowSpacing = wide ? 8 : 0;
        var index = 0;
        foreach (var (key, button) in commands)
        {
            Grid.SetColumn(button, index % (wide ? 3 : 4)); Grid.SetRow(button, wide ? index / 3 : 1); index++;
            var active = key switch { "horizontal" => settings.FlipHorizontal, "vertical" => settings.FlipVertical,
                "straighten" => IsStraightenOpen || Math.Abs(settings.StraightenDegrees) > .001, _ => false };
            SetColors(button, active, false); button.MinHeight = wide ? 66 : posterStyle ? 60 : 66;
            button.CornerRadius = new CornerRadius(15);
            button.VerticalContentAlignment = VerticalAlignment.Center;
        }
        foreach (var divider in geometry.Children.OfType<Border>()) { divider.IsVisible = false; Grid.SetRow(divider, 1); }
        Grid.SetColumn(angleCaption, wide ? 0 : 3); Grid.SetRow(angleCaption, wide ? 1 : 0);
        angleCaption.FontSize = wide || posterStyle ? 9.5 : 11.5; angleCaption.Margin = new Thickness(0, wide ? 2 : 0, 0, 0);
        aspects.ColumnDefinitions = new ColumnDefinitions(wide ? "*,*,*" : "*,*,*,*,*,*"); aspects.RowDefinitions = new RowDefinitions(wide ? "Auto,Auto" : "Auto"); aspects.ColumnSpacing = aspects.RowSpacing = wide ? 7 : 4;
        index = 0;
        foreach (var (preset, button) in ratios)
        { Grid.SetColumn(button, index % (wide ? 3 : 6)); Grid.SetRow(button, index / (wide ? 3 : 6)); index++; SetColors(button, settings.AspectPreset == preset, true); }
        angleCaption.Foreground = ActiveText;
        foreach (var label in angleRow.Children.OfType<TextBlock>()) MobileVisuals.BindToken(label, TextBlock.ForegroundProperty, "TextMutedBrush");
    }
    private void SetColors(Button button, bool active, bool aspect)
    {
        if (aspect)
        {
            button.CornerRadius = new CornerRadius(14);
            button.BorderThickness = new Thickness(0);
            if (active) MobileVisuals.BindToken(button, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "MobileToolTileBrush");
            else button.Background = Brushes.Transparent;
        }
        else
        {
            button.CornerRadius = new CornerRadius(15);
            button.BorderThickness = new Thickness(0);
            button.BorderBrush = Brushes.Transparent;
            button.Classes.Set("mobile-shadow", !active);
            button.Classes.Set("mobile-shadow-selected", active);
            MobileVisuals.BindToken(button, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, active ? "MobileToolTileSelectedBrush" : "MobileToolTileBrush");
        }
        var color = active ? Ink : MobileVisuals.Muted;
        if (!aspect) color = Ink;
        TextElement.SetForeground(button, color);
        foreach (var text in ((StackPanel)button.Content!).Children.OfType<TextBlock>())
        {
            if (active || !aspect) MobileVisuals.BindToken(text, TextBlock.ForegroundProperty, "TextPrimaryBrush");
            else MobileVisuals.BindToken(text, TextBlock.ForegroundProperty, "TextMutedBrush");
            text.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
            text.FontSize = wide || posterStyle ? 10.5 : 11.5;
        }
        foreach (var icon in ((StackPanel)button.Content!).Children.OfType<Grid>().SelectMany(grid => grid.Children).OfType<Watermark.Avalonia.Controls.PhosphorIcon>())
        {
            MobileVisuals.BindToken(icon, TextElement.ForegroundProperty, "TextPrimaryBrush");
            icon.Width = icon.Height = wide ? 22 : 24;
        }
        foreach (var symbol in ((StackPanel)button.Content!).Children.OfType<AspectSymbol>()) symbol.Stroke = active ? Ink : MobileVisuals.Muted;
        AutomationProperties.SetHelpText(button, active ? "当前设置" : "调整裁切");
    }
    public void Dispose() { if (disposed) return; disposed = true; Straighten.Dispose(); }

    private sealed class AspectSymbol(bool dashed) : Control
    {
        private IBrush stroke = Ink;
        public IBrush Stroke { get => stroke; set { stroke = value; InvalidateVisual(); } }
        public override void Render(DrawingContext context) => context.DrawRectangle(null, new Pen(stroke, 2, dashed ? DashStyle.Dash : null), new Rect(Bounds.Size).Deflate(1), 3, 3);
    }
}
