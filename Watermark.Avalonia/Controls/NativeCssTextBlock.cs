using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Media.TextFormatting.Unicode;

namespace Watermark.Avalonia.Controls;

/// <summary>Retains the fractional line boxes and glyph advances used by the original CSS.</summary>
public sealed class NativeCssTextBlock : TextBlock
{
    internal static readonly Regex CollapsibleWhitespace = new("[\u0009\u000A\u000C\u000D ]+", RegexOptions.Compiled);

    internal static string CollapseWhitespace(string value) => CollapsibleWhitespace.Replace(value, " ").Trim(' ');

    private double measuredHeight;
    public bool KeepCollapsedLineWidth { get; set; }
    public bool PreserveLastLineAtNaturalHeight { get; set; }
    internal bool UseCjkQuoteWrapping { get; set; }
    internal bool KeepFractionalLeftPadding { get; set; }
    internal bool CenterTightLineBox { get; set; }

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        // TextBlock rounds padding at paint time. Match the fractional inset measured by the CSS label.
        var x = KeepFractionalLeftPadding ? Padding.Left : origin.X;
        var y = origin.Y;
        // CSS line-height smaller than the font's natural height applies negative half-leading rather than pinning the top.
        if (CenterTightLineBox && !double.IsNaN(LineHeight) && LineHeight > 0
            && TextLayout.TextLines is [{ OverhangAfter: > 0 } line])
            y -= line.OverhangAfter / 2;
        base.RenderTextLayout(context, new Point(x, y));
    }

    protected override TextLayout CreateTextLayout(string? text)
    {
        if (Inlines is { Count: > 0 }) return base.CreateTextLayout(text);
        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        if (FontWeight == FontWeight.Normal)
        {
            var matched = NativeCssFontWeight.SystemTypeface(FontFamily, FontWeight);
            if (matched.Weight != FontWeight)
            {
                // Windows can cache a simulated bold face under the regular family and weight.
                var face = OperatingSystem.IsWindows()
                    ? NativeCssSystemFonts.Resolve(matched.FontFamily, FontWeight)
                    : matched.FontFamily;
                typeface = new Typeface(face, FontStyle, matched.Weight, FontStretch);
            }
        }
        if (UseCjkQuoteWrapping) text = FormatCjkQuoteLines(text, typeface);
        if (typeface.Weight == FontWeight) return base.CreateTextLayout(text);
        var properties = new GenericTextRunProperties(typeface, FontSize, TextDecorations, Foreground, fontFeatures: FontFeatures);
        // Supply only the resolved face. TextBlock keeps ownership of shaping,
        // paragraph direction, line spacing, wrapping, ellipsis and layout caches.
        _textRuns = [new TextCharacters(text ?? "", properties)];
        return base.CreateTextLayout(text);
    }

    private string? FormatCjkQuoteLines(string? text, Typeface typeface)
    {
        var width = GetMaxSizeFromConstraint().Width;
        if (text is null || TextWrapping != TextWrapping.Wrap || FlowDirection != FlowDirection.LeftToRight
            || !double.IsFinite(width) || width <= 0)
            return text;

        // The original Chinese UI treats smart quotes between East Asian characters as
        // opening/closing punctuation. Use those classes only for finding break opportunities.
        char[]? breakText = null;
        for (var index = 1; index < text.Length - 1; index++)
        {
            if (text[index] is not ('“' or '”' or '‘' or '’')
                || !Codepoint.ReadAt(text.AsSpan(), index - 1, out _).IsEastAsian
                || !Codepoint.ReadAt(text.AsSpan(), index + 1, out _).IsEastAsian)
                continue;
            breakText ??= text.ToCharArray();
            breakText[index] = text[index] is '“' or '‘' ? '「' : '」';
        }
        if (breakText is null) return text;

        using var unwrapped = new TextLayout(text, typeface, FontSize, Foreground,
            flowDirection: FlowDirection, letterSpacing: LetterSpacing, fontFeatures: FontFeatures);
        if (unwrapped.TextLines.Count != 1 || unwrapped.WidthIncludingTrailingWhitespace <= width) return text;

        var line = unwrapped.TextLines[0];
        double Advance(int index) => line.GetDistanceFromCharacterHit(new CharacterHit(index));
        var opportunities = new LineBreakEnumerator(breakText);
        var start = 0;
        var startAdvance = 0d;
        var lastBreak = 0;
        StringBuilder? display = null;
        while (opportunities.MoveNext(out var point))
        {
            if (lastBreak > start && Advance(point.PositionMeasure) - startAdvance > width)
            {
                display ??= new StringBuilder(text.Length + 4);
                display.Append(text.AsSpan(start, lastBreak - start)).Append('\n');
                start = lastBreak;
                startAdvance = Advance(start);
            }
            lastBreak = point.PositionWrap;
        }

        // Only the display layout receives newlines. Text and automation keep the original string.
        return display?.Append(text.AsSpan(start)).ToString() ?? text;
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
