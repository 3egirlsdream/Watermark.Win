using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

public sealed class LayerRenameTextPresenter : TextPresenter
{
    public LayerRenameTextPresenter() => AddHandler(RequestBringIntoViewEvent, RevealCaret);

    protected override Size MeasureOverride(Size availableSize)
    {
        var measured = base.MeasureOverride(availableSize);
        return measured.WithWidth(TextLayout.WidthIncludingTrailingWhitespace);
    }

    protected override TextLayout CreateTextLayout()
    {
        var text = Text ?? string.Empty;
        var preedit = PreeditText;
        if ((!text.Contains('\t') && !(preedit?.Contains('\t') ?? false)) || (PasswordChar != default && !RevealPassword)
            || TextWrapping != TextWrapping.NoWrap)
            return base.CreateTextLayout();

        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        var normal = new GenericTextRunProperties(typeface, FontSize, foregroundBrush: Foreground, fontFeatures: FontFeatures);
        var start = Math.Min(SelectionStart, SelectionEnd);
        var end = Math.Max(SelectionStart, SelectionEnd);
        var highlight = ShowSelectionHighlight && SelectionForegroundBrush is { } selection && end > start
            ? new GenericTextRunProperties(typeface, FontSize, foregroundBrush: selection, fontFeatures: FontFeatures)
            : null;
        if (!string.IsNullOrEmpty(preedit))
        {
            start = Math.Clamp(CaretIndex, 0, text.Length);
            end = start + preedit.Length;
            text = text.Insert(start, preedit);
            highlight = new GenericTextRunProperties(typeface, FontSize, textDecorations: TextDecorations.Underline,
                foregroundBrush: Foreground, fontFeatures: FontFeatures);
        }
        var paragraph = new GenericTextParagraphProperties(FlowDirection, TextAlignment, true, false,
            normal, TextWrapping, LineHeight, 0, LetterSpacing);
        return new TextLayout(new TabTextSource(text, normal, highlight, start, end, LetterSpacing),
            paragraph, TextTrimming.None, double.PositiveInfinity, double.PositiveInfinity, 0);
    }

    private sealed class TabTextSource : ITextSource
    {
        private const int SpacesPerTab = 4;
        private readonly string text;
        private readonly TextRunProperties normal;
        private readonly TextRunProperties? highlight;
        private readonly int start;
        private readonly int end;
        private readonly Dictionary<int, double> tabWidths = new();

        public TabTextSource(string text, TextRunProperties normal, TextRunProperties? highlight,
            int start, int end, double letterSpacing)
        {
            this.text = text;
            this.normal = normal;
            this.highlight = highlight;
            this.start = start;
            this.end = end;
            var space = Measure(" ");
            var tabInterval = space * SpacesPerTab;
            var position = 0d;
            var previous = 0;
            for (var tab = text.IndexOf('\t'); tab >= 0; tab = text.IndexOf('\t', previous))
            {
                if (tab > previous)
                    position += Measure(text[previous..tab]);
                // A tab advances to the next stop with at least half a space of clearance.
                var stop = (Math.Floor(position / tabInterval) + 1) * tabInterval;
                if (stop - position < space / 2) stop += tabInterval;
                tabWidths.Add(tab, stop - position);
                position = stop;
                previous = tab + 1;
            }

            double Measure(string content)
            {
                using var layout = new TextLayout(content, normal.Typeface, normal.FontRenderingEmSize,
                    normal.ForegroundBrush, letterSpacing: letterSpacing, fontFeatures: normal.FontFeatures);
                return layout.WidthIncludingTrailingWhitespace;
            }
        }

        public TextRun GetTextRun(int index)
        {
            if (index >= text.Length) return new TextEndOfParagraph();
            if (tabWidths.TryGetValue(index, out var width))
                return new TabRun(text.AsMemory(index, 1), width, normal);

            var next = text.IndexOf('\t', index);
            var stop = next < 0 ? text.Length : next;
            if (highlight is null || index >= end)
                return new TextCharacters(text.AsMemory(index, stop - index), normal);
            if (index < start)
                return new TextCharacters(text.AsMemory(index, Math.Min(stop, start) - index), normal);
            return new TextCharacters(text.AsMemory(index, Math.Min(stop, end) - index), highlight);
        }
    }

    private sealed class TabRun(ReadOnlyMemory<char> text, double width, TextRunProperties properties) : DrawableTextRun
    {
        public override ReadOnlyMemory<char> Text { get; } = text;
        public override Size Size { get; } = new(width, 0);
        public override TextRunProperties Properties { get; } = properties;
        public override double Baseline => 0;
        public override void Draw(DrawingContext drawingContext, Point origin) { }
    }

    private void RevealCaret(object? sender, RequestBringIntoViewEventArgs e)
    {
        if (!ReferenceEquals(e.TargetObject, this)
            || this.FindAncestorOfType<ScrollViewer>() is not { } scroll
            || scroll.Viewport.Width <= 0)
            return;

        // Caret requests can repeat before the content has been arranged at its new offset.
        // The presenter is the scroll content, so its caret position is already absolute within it.
        var position = e.TargetRect.X;
        var offset = scroll.Offset.X;
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var pixel = 1 / scaling;
        var left = position - pixel;
        var right = position + pixel - scroll.Viewport.Width;
        if (position < offset) offset = Math.Floor(left * scaling) / scaling;
        else if (right > offset) offset = Math.Ceiling(right * scaling) / scaling;

        scroll.SetCurrentValue(ScrollViewer.OffsetProperty, new Vector(offset, scroll.Offset.Y));
        this.FindAncestorOfType<DesignerLayerTree>()?.RevealRenameCaret(this, e.TargetRect, scaling);
        e.Handled = true;
    }
}
