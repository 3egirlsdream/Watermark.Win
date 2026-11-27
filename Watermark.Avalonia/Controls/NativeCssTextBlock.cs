using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Watermark.Avalonia.Controls;

/// <summary>Retains the fractional line boxes and glyph advances used by the original CSS.</summary>
public sealed class NativeCssTextBlock : TextBlock
{
    internal static readonly Regex CollapsibleWhitespace = new("[\u0009\u000A\u000C\u000D ]+", RegexOptions.Compiled);

    internal static string CollapseWhitespace(string value) => CollapsibleWhitespace.Replace(value, " ").Trim(' ');

    private double measuredHeight;
    public bool KeepCollapsedLineWidth { get; set; }
    public bool PreserveLastLineAtNaturalHeight { get; set; }
    protected override TextLayout CreateTextLayout(string? text)
    {
        if (FontWeight != FontWeight.Normal || Inlines is { Count: > 0 }) return base.CreateTextLayout(text);
        var matched = NativeCssFontWeight.SystemTypeface(FontFamily, FontWeight);
        if (matched.Weight == FontWeight) return base.CreateTextLayout(text);
        // On Windows a cached simulated bold face can share the same family,
        // weight table and advances as the regular face.
        var face = OperatingSystem.IsWindows()
            ? NativeCssSystemFonts.Resolve(matched.FontFamily, FontWeight)
            : matched.FontFamily;
        var typeface = new Typeface(face, FontStyle, matched.Weight, FontStretch);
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
        measuredHeight = TextLayout.Height + Padding.Top + Padding.Bottom;
        return new Size(width + Padding.Left + Padding.Right, measuredHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Removing the card padding can leave a fractionally smaller height than the measured last line.
        var difference = measuredHeight - finalSize.Height;
        if (PreserveLastLineAtNaturalHeight && difference is > 0 and < 1e-6)
            base.ArrangeOverride(new Size(finalSize.Width, measuredHeight));
        else
            base.ArrangeOverride(finalSize);
        return finalSize;
    }
}
