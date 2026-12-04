using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Watermark.MobileUI;

/// <summary>CSS media queries and vw use the app viewport, including its navigation column.</summary>
internal static class MobileViewport
{
    public static double Width(Control page) => page.GetVisualAncestors().OfType<MobilePageNavigator>().FirstOrDefault()?.Bounds.Width ?? page.Bounds.Width;
}
