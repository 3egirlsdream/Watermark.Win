using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Editor;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public sealed class InspectorColorField : StackPanel, IDisposable
{
    public ColorView Palette { get; }
    public TextBox Hex { get; }
    public Button Swatch { get; }
    private bool syncing;
    private readonly Flyout? flyout;
    private readonly Popup? popup;
    private readonly DesktopInspectorColorPresentation? desktop;
    public bool IsPaletteOpen => desktop?.IsOpen ?? (popup?.IsOpen ?? flyout?.IsOpen == true);
    internal bool IsInlinePaletteOpen => desktop?.IsInlineOpen == true;
    internal void RestoreInlinePalette() => desktop?.OpenInline();
    private bool disposed, flushingText;
    private Action commitText = () => { };

    public InspectorColorField(string label, string? value, Action<string> changed, Action begin, Action end,
        Action cancel, Action<string> error, bool useOverlay = false, bool desktopStyle = false)
    {
        if (desktopStyle)
        {
            desktop = new DesktopInspectorColorPresentation(this, label, value, changed, begin, end, cancel, error, () => TextValidated?.Invoke());
            Palette = desktop.Palette; Hex = desktop.Hex; Swatch = desktop.Swatch; return;
        }
        Spacing = 5;
        Children.Add(new TextBlock { Text = label, FontSize = 11 });
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("30,*"), ColumnSpacing = 6 };
        var initial = WMTemplateColor.TryParse(value, out var parsed) ? FromSkia(parsed) : Colors.Transparent;
        Palette = new ColorView { Color = initial, IsAlphaEnabled = true, IsAlphaVisible = true,
            IsColorPaletteVisible = true, HexInputAlphaPosition = AlphaComponentPosition.Trailing,
            MaxWidth = 320 };
        // The stock color view includes its own tab glyphs. Keep the same
        // Phosphor Regular icon system as the rest of the application.
        Palette.TemplateApplied += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            var names = new[] { "eyedropper", "palette", "sliders-horizontal" };
            foreach (var tabs in Palette.GetVisualDescendants().OfType<TabControl>())
                foreach (var (tab, index) in tabs.Items.OfType<TabItem>().Select((tab, index) => (tab, index)))
                    if (index < names.Length) tab.Header = new PhosphorIcon(names[index]);
        }, DispatcherPriority.Loaded);
        var fill = new Border { Background = new SolidColorBrush(initial), Width = 22, Height = 22, CornerRadius = new CornerRadius(3),
            BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1) };
        Swatch = new Button { Content = fill, Padding = new Thickness(3), Width = 30, Height = 30 };
        AutomationProperties.SetName(Swatch, "打开" + label + "色盘");
        Hex = new TextBox { Text = value ?? "", MinHeight = 30, FontSize = 12 };
        AutomationProperties.SetName(Hex, label);
        Grid.SetColumn(Hex, 1); row.Children.Add(Swatch); row.Children.Add(Hex); Children.Add(row);
        if (useOverlay)
        {
            Palette.Width = Palette.MaxWidth = 320;
            // ColorSlider thumbs extend beyond their tracks; retain that inset before
            // scaling the complete picker to a phone viewport.
            var view = new Viewbox { Child = new Border { Child = Palette, Padding = new Thickness(10, 0) },
                Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            var scroll = new ScrollViewer { Content = view, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            popup = new Popup { Child = new Border { Child = scroll, Background = Brushes.White, Padding = new Thickness(8), CornerRadius = new CornerRadius(12) },
                PlacementTarget = Swatch, Placement = PlacementMode.TopEdgeAlignedLeft, ShouldUseOverlayLayer = true, IsLightDismissEnabled = true, OverlayDismissEventPassThrough = false };
            void ResizePalette()
            {
                var size = TopLevel.GetTopLevel(this)?.ClientSize ?? new Size(390, 480);
                view.Width = Math.Max(200, Math.Min(340, size.Width - 32)); scroll.MaxHeight = Math.Max(180, size.Height - 32);
            }
            popup.Opened += (_, _) => { ResizePalette(); begin(); };
            SizeChanged += (_, _) => { if (!disposed && popup.IsOpen) ResizePalette(); };
            popup.Closed += (_, _) => end(); Children.Add(popup);
        }
        else { flyout = new Flyout { Content = Palette }; flyout.Opened += (_, _) => begin(); flyout.Closed += (_, _) => end(); }
        Swatch.Click += (_, _) => { if (disposed) return; if (popup is not null) popup.IsOpen = !popup.IsOpen; else flyout!.ShowAt(Swatch); };
        Palette.ColorChanged += (_, e) =>
        {
            if (syncing || disposed || !IsEffectivelyEnabled) return;
            fill.Background = new SolidColorBrush(e.NewColor);
            Hex.Text = ToRgba(e.NewColor);
            begin();
            changed(Hex.Text);
        };
        Palette.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            cancel(); ClosePalette(); e.Handled = true;
        };
        void Commit()
        {
            if (syncing || disposed || !IsEffectivelyEnabled && !flushingText) return;
            if (!WMTemplateColor.TryParse(Hex.Text, out var next)) { error("请输入有效的十六进制颜色。"); return; }
            TextValidated?.Invoke();
            var color = FromSkia(next);
            if (color == Palette.Color) return;
            syncing = true;
            try { Palette.Color = color; fill.Background = new SolidColorBrush(color); }
            finally { syncing = false; }
            changed(ToRgba(color));
        }
        commitText = Commit;
        Hex.LostFocus += (_, _) => Commit();
        Hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
    }

    public event Action? TextValidated;

    public void CommitPendingText(bool force = false)
    { if (disposed) return; if (desktop is not null) { desktop.CommitText(force); return; } flushingText = force; try { commitText(); } finally { flushingText = false; } }

    public void Present(string? value, bool force = false)
    {
        if (desktop is not null) { desktop.Present(value, force); return; }
        var color = WMTemplateColor.TryParse(value, out var parsed) ? FromSkia(parsed) : Colors.Transparent;
        if (!force && color == Palette.Color) return;
        syncing = true;
        try { Palette.Color = color; Hex.Text = value ?? ""; ((Border)Swatch.Content!).Background = new SolidColorBrush(color); }
        finally { syncing = false; }
    }
    public void ClosePalette() { if (desktop is not null) desktop.Close(); else if (popup is not null) popup.IsOpen = false; else flyout?.Hide(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { ClosePalette(); base.OnDetachedFromVisualTree(e); }
    public void Dispose() { if (disposed) return; disposed = true; if (desktop is not null) desktop.Dispose(); else ClosePalette(); }

    private static Color FromSkia(SKColor color) => Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
    private static string ToRgba(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}";
}
