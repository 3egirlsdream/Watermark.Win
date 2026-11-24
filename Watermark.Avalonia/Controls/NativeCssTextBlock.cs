using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Watermark.Avalonia.Controls;

/// <summary>Retains the fractional line boxes and glyph advances used by the original CSS.</summary>
internal sealed class NativeCssTextBlock : TextBlock
{
    public bool KeepCollapsedLineWidth { get; init; }
    protected override TextLayout CreateTextLayout(string? text)
    {
        if (FontWeight != FontWeight.Normal || Inlines is { Count: > 0 }) return base.CreateTextLayout(text);
        var matched = NativeCssFontWeight.SystemTypeface(FontFamily, FontWeight);
        if (matched.Weight == FontWeight) return base.CreateTextLayout(text);
        var typeface = new Typeface(matched.FontFamily, FontStyle, matched.Weight, FontStretch);
        var properties = new GenericTextRunProperties(typeface, FontFeatures, FontSize, TextDecorations, Foreground);
        // Supply only the resolved face. TextBlock keeps ownership of shaping,
        // paragraph direction, line spacing, wrapping, ellipsis and layout caches.
        _textRuns = [new TextCharacters(text ?? "", properties)];
        return base.CreateTextLayout(text);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        base.MeasureOverride(availableSize);
        var width = KeepCollapsedLineWidth && TextLayout.TextLines.Any(line => line.HasCollapsed)
            ? TextLayout.MaxWidth : TextLayout.WidthIncludingTrailingWhitespace;
        return new Size(width + Padding.Left + Padding.Right, TextLayout.Height + Padding.Top + Padding.Bottom);
    }

}
