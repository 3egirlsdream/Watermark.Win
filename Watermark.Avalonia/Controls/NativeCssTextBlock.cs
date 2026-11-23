using Avalonia;
using Avalonia.Controls;

namespace Watermark.Avalonia.Controls;

/// <summary>Retains the fractional line boxes and glyph advances used by the original CSS.</summary>
internal sealed class NativeCssTextBlock : TextBlock
{
    protected override Size MeasureOverride(Size availableSize)
    {
        base.MeasureOverride(availableSize);
        return new Size(TextLayout.WidthIncludingTrailingWhitespace + Padding.Left + Padding.Right, TextLayout.Height + Padding.Top + Padding.Bottom);
    }
}
