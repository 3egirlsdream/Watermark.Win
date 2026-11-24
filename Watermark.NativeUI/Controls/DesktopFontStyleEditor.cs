using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Shared.Models;
using static Watermark.Avalonia.Controls.DesktopColorTypography;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>The original CompactFontStyleEditor card, editing only the detached EXIF entry.</summary>
public sealed class DesktopFontStyleEditor : Border, IDisposable
{
    private sealed record FontChoice(string Value, string Label) { public override string ToString() => Label; }
    private readonly WMFontStyle style;
    private readonly string label;
    private readonly string[] fonts;
    private readonly Func<bool> current;
    private readonly Action changed;
    private readonly StackPanel layout = new() { Spacing = 0 };
    private readonly Border header;
    private readonly TextBlock title, summary;
    private readonly Flyout flyout;
    private Border? body, colorFill, colorRow;
    private Grid? fields;
    private NativeSelect? fontSelect;
    private TextBlock? colorCode;
    private bool disposed, syncing, picking, compact;
    private int bodyVersion;
    private string? previousColor;
    public ToggleSwitch EnabledToggle { get; }
    public ColorView Palette { get; }
    public bool IsColorPickerOpen => flyout.IsOpen;
    public bool CompactLayout
    {
        get => compact;
        set { if (compact == value) return; compact = value; UpdateLayoutMode(); }
    }

    public DesktopFontStyleEditor(string label, WMFontStyle style, IEnumerable<string> fonts, Func<bool> current, Action changed, bool compact = false)
    {
        this.label = label; this.style = style; this.fonts = fonts.ToArray(); this.current = current; this.changed = changed; this.compact = compact;
        BorderThickness = new(1); CornerRadius = new(9); MinWidth = 0; UseLayoutRounding = false; Child = layout;
        var heading = new Grid { ColumnDefinitions = new("*,38"), ColumnSpacing = 10 };
        var copy = new StackPanel { Spacing = 2, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        title = Text(label, 10, 15, "#435166", 760); title.TextTrimming = TextTrimming.CharacterEllipsis;
        summary = Text("", 8, 12, "#98A2B0"); copy.Children.Add(title); copy.Children.Add(summary); heading.Children.Add(copy);
        EnabledToggle = new ToggleSwitch { IsChecked = style.Enabled, OnContent = "", OffContent = "", Width = 38, Height = 22, MinWidth = 0, MinHeight = 0, Padding = new(0), VerticalAlignment = VerticalAlignment.Center, Classes = { "compact-font-switch" } };
        AutomationProperties.SetName(EnabledToggle, label + "样式覆盖"); Grid.SetColumn(EnabledToggle, 1); heading.Children.Add(EnabledToggle);
        header = new Border { Child = heading }; layout.Children.Add(header);
        Palette = new ColorView { MaxWidth = 320, IsAlphaEnabled = false, IsAlphaVisible = false, IsColorPaletteVisible = true };
        Palette.TemplateApplied += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (disposed) return;
            var names = new[] { "eyedropper", "palette", "sliders-horizontal" };
            foreach (var tabs in Palette.GetVisualDescendants().OfType<TabControl>())
                foreach (var (tab, index) in tabs.Items.OfType<TabItem>().Select((tab, index) => (tab, index)))
                    if (index < names.Length) tab.Header = new PhosphorIcon(names[index]);
        }, DispatcherPriority.Loaded);
        flyout = new Flyout { Content = Palette };
        flyout.Opened += (_, _) => { if (CanEdit()) { previousColor = style.FontColor; picking = true; } };
        flyout.Closed += (_, _) => picking = false;
        Palette.ColorChanged += (_, args) =>
        {
            if (syncing || !picking || !flyout.IsOpen || !CanEdit()) return;
            // Original input[type=color] changes RGB only. Keep the original alpha bytes verbatim.
            var alpha = !string.IsNullOrWhiteSpace(style.FontColor) && style.FontColor.Length == 9 ? style.FontColor[^2..] : "ff";
            style.FontColor = $"#{args.NewColor.R:x2}{args.NewColor.G:x2}{args.NewColor.B:x2}{alpha}";
            PresentColor(); changed();
        };
        Palette.KeyDown += (_, args) => { if (args.Key == Key.Escape) { CancelPicker(); args.Handled = true; } };
        EnabledToggle.IsCheckedChanged += (_, _) =>
        {
            if (!CanUse()) return;
            style.Enabled = EnabledToggle.IsChecked == true; RebuildBody(); changed();
        };
        Id(this, "compact-font-style"); RebuildBody();
    }

    private bool CanUse() => !disposed && current() && IsEffectivelyEnabled && IsEffectivelyVisible && TopLevel.GetTopLevel(this) is not null;
    private bool CanEdit() => style.Enabled && CanUse();
    private bool CanEdit(int version) => version == bodyVersion && CanEdit();
    private void RebuildBody()
    {
        bodyVersion++; fontSelect?.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false); flyout.Hide();
        if (body is not null) layout.Children.Remove(body);
        body = null; fields = null; fontSelect = null; colorCode = null; colorFill = null; colorRow = null;
        Background = Brush(style.Enabled ? "#FFFFFF" : "#F8FAFC"); BorderBrush = Brush(style.Enabled ? "#BFD6ED" : "#E1E6ED");
        BoxShadow = style.Enabled ? BoxShadows.Parse("0 1 2 0 #0A1A3552") : default;
        summary.Text = style.Enabled ? "单独设置" : "跟随文字组件";
        if (style.Enabled)
        {
            var version = bodyVersion;
            fields = new Grid { RowSpacing = 9, ColumnSpacing = 9, UseLayoutRounding = false };
            var emphasis = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 3, UseLayoutRounding = false };
            emphasis.Children.Add(Emphasis("粗体", "text-b", style.IsBold, value => style.IsBold = value, version));
            var italic = Emphasis("斜体", "text-italic", style.IsItalic, value => style.IsItalic = value, version); Grid.SetColumn(italic, 1); emphasis.Children.Add(italic);
            var emphasisFrame = new Border { Child = emphasis, Background = Brush("#F1F4F7"), CornerRadius = new(7), Padding = new(3) }; Id(emphasisFrame, "compact-style-emphasis");
            fields.Children.Add(emphasisFrame);
            var colorField = new StackPanel { Spacing = 4, Background = Brushes.Transparent }; colorField.Children.Add(Text("颜色", 8, 12, "#7B8798", 700));
            colorFill = new Border { Width = 22, Height = 16, BorderThickness = new(1), BorderBrush = Brush("#777777") };
            var pick = new Button { Content = colorFill, Width = 26, Height = 24, MinHeight = 0, MinWidth = 0, Padding = new(0), Background = Brushes.Transparent, BorderThickness = new(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { "color-action" } };
            AutomationProperties.SetName(pick, label + "颜色"); pick.Click += (_, _) => { if (CanEdit(version)) flyout.ShowAt(pick); };
            // The original label contains both the input and RGB code: clicking
            // its caption/code activates the same picker as clicking the swatch.
            colorField.PointerReleased += (_, args) =>
            {
                if (args.Handled || args.InitialPressMouseButton != MouseButton.Left || !CanEdit(version)) return;
                pick.Focus(); flyout.ShowAt(pick); args.Handled = true;
            };
            colorCode = Text("", 8, 12, "#637084"); colorCode.FontFamily = new("SFMono-Regular, Consolas, monospace"); colorCode.VerticalAlignment = VerticalAlignment.Center;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center }; row.Children.Add(pick); row.Children.Add(colorCode);
            colorRow = new Border { Child = row, Background = Brush("#FBFCFD"), BorderBrush = Brush("#D5DDE6"), BorderThickness = new(1), CornerRadius = new(6), Padding = new(5, 0, 8, 0) }; Id(colorRow, "compact-style-color"); colorField.Children.Add(colorRow); fields.Children.Add(colorField);
            var fontField = new StackPanel { Spacing = 4 }; fontField.Children.Add(Text("字体", 8, 12, "#7B8798", 700));
            var options = new List<FontChoice> { new("", "跟随主字体") };
            if (!string.IsNullOrWhiteSpace(style.FontFamily) && !fonts.Contains(style.FontFamily, StringComparer.Ordinal)) options.Add(new(style.FontFamily, Path.GetFileNameWithoutExtension(style.FontFamily)));
            options.AddRange(fonts.Select(font => new FontChoice(font, Path.GetFileNameWithoutExtension(font))));
            fontSelect = new NativeSelect { ItemsSource = options, SelectedItem = options.First(option => option.Value == (style.FontFamily ?? "")), MinWidth = 0 };
            AutomationProperties.SetName(fontSelect, label + "字体");
            void SelectFont() { if (CanEdit(version) && fontSelect.SelectedItem is FontChoice choice) { style.FontFamily = choice.Value; changed(); } }
            fontSelect.SelectionChanged += (_, _) => SelectFont(); fontSelect.SelectionReselected += (_, _) => SelectFont(); fontField.Children.Add(fontSelect); fields.Children.Add(fontField);
            body = new Border { Child = fields, BorderThickness = new(0, 1, 0, 0), BorderBrush = Brush("#E8EDF2"), Padding = new(10) }; layout.Children.Add(body); PresentColor();
        }
        UpdateLayoutMode();
    }

    private ToggleButton Emphasis(string text, string icon, bool value, Action<bool> set, int version)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new PhosphorIcon(icon) { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new NativeCssTextBlock { Text = text, FontFamily = NativeCssSystemFonts.Resolve(Family, (FontWeight)680), FontSize = 9, FontWeight = (FontWeight)680, LineHeight = 13.5, VerticalAlignment = VerticalAlignment.Center });
        var button = new ToggleButton { Content = content, IsChecked = value, MinWidth = 0, MinHeight = 28, Padding = new(7, 0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { "compact-font-emphasis" } };
        AutomationProperties.SetName(button, label + text); ToolTip.SetTip(button, text);
        button.IsCheckedChanged += (_, _) => { if (CanEdit(version)) { set(button.IsChecked == true); changed(); } }; return button;
    }
    private void UpdateLayoutMode()
    {
        header.Padding = compact ? new(11, 9) : new(10, 8); header.MinHeight = compact ? 54 : 48;
        title.FontSize = compact ? 11 : 10; title.LineHeight = compact ? 16.5 : 15;
        if (fields is null) return;
        fields.ColumnDefinitions = new(compact ? "*,*" : "*"); fields.RowDefinitions = new(compact ? "Auto,Auto" : "Auto,Auto,Auto");
        Grid.SetRow(fields.Children[0], 0); Grid.SetColumnSpan(fields.Children[0], compact ? 2 : 1);
        Grid.SetRow(fields.Children[1], 1); Grid.SetColumn(fields.Children[1], 0);
        Grid.SetRow(fields.Children[2], compact ? 1 : 2); Grid.SetColumn(fields.Children[2], compact ? 1 : 0);
        colorRow!.Height = compact ? 38 : 31; fontSelect!.TouchStyle = compact;
    }
    private string PreviewColor => !string.IsNullOrWhiteSpace(style.FontColor) && style.FontColor.StartsWith('#') && style.FontColor.Length >= 7 ? style.FontColor[..7] : "#000000";
    private void PresentColor()
    {
        if (colorCode is null) return;
        syncing = true;
        try { colorCode.Text = PreviewColor.ToUpperInvariant(); var color = Color.TryParse(PreviewColor, out var parsed) ? parsed : Color.FromRgb(0, 0, 0); colorFill!.Background = new SolidColorBrush(color); Palette.Color = color; }
        finally { syncing = false; }
    }
    private void CancelPicker()
    {
        if (picking && CanEdit() && style.FontColor != previousColor) { style.FontColor = previousColor!; PresentColor(); changed(); }
        flyout.Hide(); picking = false;
    }
    public bool TryHandleBack()
    {
        if (fontSelect?.TryHandleBack() == true) return true;
        if (!flyout.IsOpen) return false; CancelPicker(); return true;
    }
    public void CommitPendingInputs() { fontSelect?.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false); flyout.Hide(); }
    public void Dispose() { if (disposed) return; disposed = true; bodyVersion++; CommitPendingInputs(); }
}

/// <summary>Original desktop auto-fit minmax(168px, 1fr) style-card grid.</summary>
internal sealed class DesktopFontStyleGrid : Panel
{
    private bool compact;
    public bool CompactLayout { get => compact; set { if (compact == value) return; compact = value; InvalidateMeasure(); } }
    private int Columns(double width) => compact ? 1 : Math.Clamp((int)Math.Floor((width + 8) / 176), 1, Math.Max(1, Children.Count));
    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : Math.Max(168, Children.Count * 176 - 8); var columns = Columns(width); var cell = (width - (columns - 1) * 8) / columns; double height = 0;
        for (var row = 0; row * columns < Children.Count; row++)
        { double rowHeight = 0; foreach (var child in Children.Skip(row * columns).Take(columns)) { child.Measure(new(cell, double.PositiveInfinity)); rowHeight = Math.Max(rowHeight, child.DesiredSize.Height); } height += rowHeight + (row == 0 ? 0 : 8); }
        return new(width, height);
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = Columns(finalSize.Width); var cell = (finalSize.Width - (columns - 1) * 8) / columns; double y = 0;
        for (var row = 0; row * columns < Children.Count; row++)
        { var children = Children.Skip(row * columns).Take(columns).ToArray(); var height = children.Max(child => child.DesiredSize.Height); for (var col = 0; col < children.Length; col++) children[col].Arrange(new(col * (cell + 8), y, cell, height)); y += height + 8; }
        return finalSize;
    }
}
