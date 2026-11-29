using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using System.Diagnostics;

namespace Watermark.Avalonia.Controls;

public sealed partial class AdminDashboardControls
{
    internal static readonly FontFamily DesktopSans = new("Avenir Next, PingFang SC, Noto Sans SC, Arial, sans-serif");
    internal static readonly FontFamily DesktopMono = new("NSimSun, SimSun, Courier New, monospace");
    private static readonly FontFamily DesktopSerif = new("Iowan Old Style, Songti SC, Noto Serif SC, SimSun, serif");
    private readonly TranslateTransform desktopStickyHeader = new();
    private DesktopBackdropBlur? desktopHeaderBlur;
    private (bool Stacked, bool Wrapped, bool AlignSummaryLeft)? filterArrangement;

    private ScrollViewer BuildDesktopScroll()
    {
        shell.RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto");
        var scroll = new ScrollViewer
        {
            Content = shell, Padding = default, AllowAutoHide = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Classes = { "desktop-admin-scroll" }
        };
        scroll.ScrollChanged += (_, _) =>
        {
            if (desktopStickyHeader.Y == scroll.Offset.Y) return;
            desktopStickyHeader.Y = scroll.Offset.Y;
            desktopHeaderBlur?.InvalidateVisual();
        };
        Id(scroll, "scroll");
        return scroll;
    }

    private Grid BuildDesktopHeader(Border tint)
    {
        desktopHeaderBlur = new DesktopBackdropBlur { Sigma = 18, Radius = 0, MirrorEdges = true };
        Id(desktopHeaderBlur, "headerBackdrop");
        return new Grid { RenderTransform = desktopStickyHeader, ZIndex = 12, Children = { desktopHeaderBlur, tint } };
    }

    private void SetDateWidths(bool compact, double fieldWidth, double pickerWidth)
    {
        var width = compact ? GridLength.Star : new GridLength(fieldWidth);
        if (range.ColumnDefinitions[0].Width.Equals(width)) return;
        range.ColumnDefinitions = [new ColumnDefinition(width), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(width)];
        foreach (var field in new[] { firstDate, lastDate })
        {
            field.Padding = compact ? new Thickness(5, 5) : new Thickness(8, 5);
            field.Width = compact ? double.NaN : fieldWidth;
            ((Grid)field.Child!).ColumnSpacing = compact ? 4 : 7;
        }
        start.Width = end.Width = compact ? double.NaN : pickerWidth;
    }

    private void ArrangeDesktopFilters(double width)
    {
        const double presetsAndDates = 281.15625 + 14 + 255.890625;
        var fullWidthSummary = ViewportWidth <= 980;
        summary.Measure(Size.Infinity);
        ArrangeFilters(width < presetsAndDates, fullWidthSummary || width < presetsAndDates + 14 + summary.DesiredSize.Width,
            fullWidthSummary);
    }

    private void ArrangeFilters(bool stacked, bool wrapped, bool alignSummaryLeft)
    {
        var arrangement = (stacked, wrapped, alignSummaryLeft);
        if (filterArrangement == arrangement) return;
        filterArrangement = arrangement;
        filters.ColumnDefinitions = new ColumnDefinitions(stacked ? "*" : wrapped ? "Auto,*" : "Auto,Auto,*");
        filters.RowDefinitions = new RowDefinitions(stacked ? "Auto,Auto,Auto" : wrapped ? "Auto,Auto" : "Auto");
        Grid.SetColumn(range, stacked ? 0 : 1);
        Grid.SetRow(range, stacked ? 1 : 0);
        Grid.SetColumn(summary, wrapped ? 0 : 2);
        Grid.SetRow(summary, stacked ? 2 : wrapped ? 1 : 0);
        Grid.SetColumnSpan(summary, wrapped && !stacked ? 2 : 1);
        summary.HorizontalAlignment = alignSummaryLeft
            ? mobilePresentation ? HorizontalAlignment.Left : HorizontalAlignment.Stretch
            : HorizontalAlignment.Right;
        range.HorizontalAlignment = mobilePresentation || stacked ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
    }

    private static NativeCssTextBlock DesktopText(string value, double size, double lineHeight, string color, bool mono = false) =>
        new()
        {
            Text = value, FontFamily = mono ? DesktopMono : DesktopSans, FontSize = size, LineHeight = lineHeight,
            Foreground = Brush(color), TextWrapping = TextWrapping.Wrap
        };

    private static NativeCssTextBlock DesktopTitle(string value, double size, double lineHeight) =>
        new()
        {
            Text = value, FontFamily = StudioTheme.UiFont,
            FontWeight = FontWeight.Bold, FontSize = size, LineHeight = lineHeight, Foreground = StudioTheme.InkPrimary
        };

    private static void SetCaption(Button button, string value, double size, double lineHeight)
    {
        var body = (StackPanel)button.Content!;
        var caption = DesktopText(value, size, lineHeight, "#777973");
        caption.TextWrapping = TextWrapping.NoWrap;
        caption.VerticalAlignment = VerticalAlignment.Center;
        body.Children[^1] = caption;
    }

    private static void ApplyCaptionStyle(Button button, bool selected)
    {
        var body = (StackPanel)button.Content!;
        var caption = (TextBlock)body.Children[^1];
        caption.Foreground = button.Foreground;
        caption.FontWeight = selected ? (FontWeight)650 : FontWeight.Normal;
    }

    private static Border MobileSkeleton()
    {
        var bars = new StackPanel { Spacing = 16, Margin = new Thickness(18) };
        foreach (var (width, height) in new[] { (70, 9), (110, 25), (85, 8) })
            bars.Children.Add(new Border { Width = width, Height = height, Background = Brush("#E5E3DD"), CornerRadius = new(12), HorizontalAlignment = HorizontalAlignment.Left });
        return Card(bars, 0, 14);
    }

    private static Border DesktopSkeleton()
    {
        var bars = new StackPanel();
        foreach (var (columns, height, space) in new[] { ("35*,65*", 9, 0), ("58*,42*", 25, 24), ("43*,57*", 8, 14) })
        {
            var bar = new Border { Height = height, Background = Brush("#E5E3DD"), CornerRadius = new(99) };
            bars.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions(columns), Margin = new Thickness(0, space, 0, 0), Children = { bar } });
        }
        return Card(bars, 18, 14);
    }

    private static Border DesktopLoading()
    {
        var spinner = new DesktopLoadingSpinner(34, 4);
        var message = DesktopText("正在汇总运营数据…", 16, 24, "#969892");
        var panel = CenteredStatus(spinner, message);
        panel.Margin = new Thickness(0, -14, 0, 0);
        var clock = new Stopwatch();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, _) => spinner.Elapsed = clock.Elapsed;
        spinner.AttachedToVisualTree += (_, _) => { clock.Restart(); timer.Start(); };
        spinner.DetachedFromVisualTree += (_, _) => { timer.Stop(); clock.Reset(); };
        Id(panel, "loading"); Id(spinner, "spinner");
        return panel;
    }

    private Border DesktopError()
    {
        var icon = new PhosphorIcon("cloud-warning") { Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Center };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(icon, Brush("#969892"));
        var heading = DesktopTitle("数据暂时没有抵达", 22, 33);
        heading.Margin = new Thickness(0, 4, 0, 0);
        var message = DesktopText(Session.ErrorMessage ?? "", 12, 18, "#969892");
        message.MaxWidth = 520; message.Margin = new Thickness(0, 0, 0, 7);
        message.TextAlignment = TextAlignment.Center;
        var retry = Command("重新加载", () => Session.LoadAsync(true));
        SetCaption(retry, "重新加载", 14, 21);
        retry.Width = 94.25; retry.Height = 36; retry.CornerRadius = new(4);
        retry.Background = Brush("#4318FF"); retry.Foreground = Brushes.White;
        retry.HorizontalAlignment = HorizontalAlignment.Center;
        ApplyCaptionStyle(retry, false);
        var panel = CenteredStatus(icon, heading, message, retry);
        Id(panel, "failure"); Id(retry, "retry");
        return panel;
    }

    private static Border CenteredStatus(params Control[] controls)
    {
        var content = new StackPanel { Spacing = 9, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var control in controls) content.Children.Add(control);
        return new Border { MinHeight = 210, Child = content };
    }

    private static void Id(Control control, string name) => AutomationProperties.SetAutomationId(control, "desktop-admin-" + name);
}
