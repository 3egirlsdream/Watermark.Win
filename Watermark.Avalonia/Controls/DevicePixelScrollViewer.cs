using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace Watermark.Avalonia.Controls;

internal class DevicePixelScrollViewer(double scrollbarWidth, MidpointRounding rounding) : ScrollViewer
{
    private ScrollBar? verticalScrollbar;
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        verticalScrollbar = e.NameScope.Find<ScrollBar>("PART_VerticalScrollBar");
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        SetVerticalScrollbarWidth(this, verticalScrollbar, scrollbarWidth, rounding);
        return base.MeasureOverride(availableSize);
    }

    internal static void SetVerticalScrollbarWidth(ScrollViewer viewer, ScrollBar? bar, double width, MidpointRounding rounding)
    {
        if (bar is null) return;

        // The original WebView2 scrollbars reserve whole device pixels.
        var scale = LayoutHelper.GetLayoutScale(viewer);
        bar.SetCurrentValue(WidthProperty, Math.Round(width * scale, rounding) / scale);
    }
}
