using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using WMFilmLooks = Watermark.Shared.Models.WMFilmLooks;

namespace Watermark.Avalonia.Galleries;

/// <summary>Original film-frame marks for the desktop LUT menu, in a 20 × 16 design grid.</summary>
internal sealed class FilmPresetIcon : Control
{
    private sealed class Mark(string color, string lettering)
    {
        public IBrush Stock { get; } = new ImmutableSolidColorBrush(Color.Parse(color));
        public Geometry Lettering { get; } = Geometry.Parse(lettering);
    }

    // Letterforms are drawn on the grid so the tiny marks are independent of installed fonts.
    private static readonly Dictionary<string, Mark> Marks = new(StringComparer.Ordinal)
    {
        ["STD"] = new("#465F73",
            "M6.8 5.7 H3.7 V9 H6.8 V12.5 H3.7 M8.5 5.7 H12 M10.25 5.7 V12.5 M13.7 12.5 V5.7 H15.3 Q17.1 5.7 17.1 9.1 Q17.1 12.5 15.3 12.5 Z"),
        ["V"] = new("#A54723",
            "M6.6 5.7 L10 12.5 L13.4 5.7"),
        ["S"] = new("#915774",
            "M12.6 5.7 H8.3 Q7.3 5.7 7.3 6.8 V8 Q7.3 9 8.3 9 H11.7 Q12.7 9 12.7 10.1 V11.4 Q12.7 12.5 11.7 12.5 H7.2"),
        ["CC"] = new("#306B6D",
            "M8.7 5.7 H5.5 Q4.3 5.7 4.3 7 V11.2 Q4.3 12.5 5.5 12.5 H8.7 M15.6 5.7 H12.4 Q11.2 5.7 11.2 7 V11.2 Q11.2 12.5 12.4 12.5 H15.6"),
        ["NC"] = new("#914B3B",
            "M4.3 12.5 V5.7 L8.9 12.5 V5.7 M15.6 5.7 H12.4 Q11.2 5.7 11.2 7 V11.2 Q11.2 12.5 12.4 12.5 H15.6"),
        ["RA"] = new("#506747",
            "M4.3 12.5 V5.7 H7.1 Q9 5.7 9 7.5 Q9 9.2 7.1 9.2 H4.3 M6.8 9.2 L9.2 12.5 M10.9 12.5 L13.4 5.7 L16 12.5 M11.7 10.6 H15.2"),
        ["NS"] = new("#89555E",
            "M4.3 12.5 V5.7 L8.9 12.5 V5.7 M15.7 5.7 H12.4 Q11.2 5.7 11.2 6.9 V8 Q11.2 9 12.4 9 H14.5 Q15.7 9 15.7 10.1 V11.4 Q15.7 12.5 14.5 12.5 H11.2"),
        ["E"] = new("#575C86",
            "M12.8 5.7 H7.5 V12.5 H12.8 M7.5 9 H12"),
        ["EB"] = new("#526573",
            "M9 5.7 H4.4 V12.5 H9 M4.4 9 H8.4 M11.5 12.5 V5.7 H14 Q15.7 5.7 15.7 7.3 Q15.7 9 14 9 H11.5 M14 9 Q15.9 9 15.9 10.7 Q15.9 12.5 14 12.5 H11.5"),
        ["A"] = new("#383A40",
            "M6.9 12.5 L10 5.7 L13.1 12.5 M7.9 10.4 H12.1"),
    };

    private static readonly Mark Custom = new("#675E7C",
        "M5 6.8 H15 M5 11.5 H15 M8.2 5.2 V8.4 M12 9.9 V13.2");
    private static readonly IPen LetterPen = new ImmutablePen(Brushes.White, 1.15, lineJoin: PenLineJoin.Round);
    private readonly Mark mark;

    public FilmPresetIcon(string presetId)
    {
        mark = WMFilmLooks.GetPresetAbbreviation(presetId) is { } code ? Marks.GetValueOrDefault(code, Custom) : Custom;
        Width = 20;
        Height = 16;
        IsHitTestVisible = false;
    }

    static FilmPresetIcon() => AffectsRender<FilmPresetIcon>(TextElement.ForegroundProperty);

    public override void Render(DrawingContext context)
    {
        var scale = Math.Min(Bounds.Width / 20, Bounds.Height / 16);
        using var transform = context.PushTransform(Matrix.CreateScale(scale, scale) *
            Matrix.CreateTranslation((Bounds.Width - 20 * scale) / 2, (Bounds.Height - 16 * scale) / 2));
        var edge = new Pen(TextElement.GetForeground(this), .75);
        context.DrawRectangle(mark.Stock, edge, new Rect(.8, 1.5, 18.4, 13), 2, 2);
        context.DrawRectangle(Brushes.White, null, new Rect(3.4, 3.2, 2.4, 1));
        context.DrawRectangle(Brushes.White, null, new Rect(14.2, 3.2, 2.4, 1));
        context.DrawGeometry(null, LetterPen, mark.Lettering);
    }
}
