using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Immutable;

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
        ["fujifilm-provia-v1"] = new("#465F73", // STD
            "M6.8 5.7 H3.7 V9 H6.8 V12.5 H3.7 M8.5 5.7 H12 M10.25 5.7 V12.5 M13.7 12.5 V5.7 H15.3 Q17.1 5.7 17.1 9.1 Q17.1 12.5 15.3 12.5 Z"),
        ["fujifilm-velvia-v1"] = new("#A54723", // VIV
            "M3.6 5.7 L5.6 12.5 L7.6 5.7 M9 5.7 H11 M10 5.7 V12.5 M9 12.5 H11 M12.4 5.7 L14.4 12.5 L16.4 5.7"),
        ["fujifilm-astia-v1"] = new("#915774", // SFT
            "M6.8 5.7 H3.6 V9 H6.8 V12.5 H3.6 M8.7 12.5 V5.7 H11.8 M8.7 9 H11.1 M13.3 5.7 H16.9 M15.1 5.7 V12.5"),
        ["fujifilm-classic-chrome-v1"] = new("#306B6D", // DOC
            "M3.4 12.5 V5.7 H4.8 Q6.7 5.7 6.7 9.1 Q6.7 12.5 4.8 12.5 ZM8.6 7.1 Q8.6 5.7 9.6 5.7 H11 Q12 5.7 12 7.1 V11.1 Q12 12.5 11 12.5 H9.6 Q8.6 12.5 8.6 11.1 ZM16.8 5.7 H14.8 Q13.8 5.7 13.8 7.2 V11 Q13.8 12.5 14.8 12.5 H16.8"),
        ["fujifilm-classic-neg-v1"] = new("#914B3B", // NEG
            "M3.4 12.5 V5.7 L6.8 12.5 V5.7 M12 5.7 H8.9 V12.5 H12 M8.9 9 H11.4 M16.9 5.7 H14.8 Q13.7 5.7 13.7 7.2 V11 Q13.7 12.5 14.8 12.5 H17 V9.2 H15.7"),
        ["fujifilm-reala-ace-v1"] = new("#506747", // NAT
            "M3.3 12.5 V5.7 L6.7 12.5 V5.7 M8.4 12.5 L10.4 5.7 L12.4 12.5 M9.1 10.2 H11.7 M13.2 5.7 H16.9 M15.1 5.7 V12.5"),
        ["fujifilm-pro-neg-std-v1"] = new("#89555E", // POR
            "M3.4 12.5 V5.7 H5.3 Q6.8 5.7 6.8 7.6 Q6.8 9.5 5.3 9.5 H3.4 M8.6 7.1 Q8.6 5.7 9.6 5.7 H11 Q12 5.7 12 7.1 V11.1 Q12 12.5 11 12.5 H9.6 Q8.6 12.5 8.6 11.1 ZM13.8 12.5 V5.7 H15.7 Q17.1 5.7 17.1 7.5 Q17.1 9.2 15.7 9.2 H13.8 M15.2 9.2 L17 12.5"),
        ["fujifilm-eterna-v1"] = new("#575C86", // CIN
            "M7 5.7 H4.9 Q3.7 5.7 3.7 7.3 V10.9 Q3.7 12.5 4.9 12.5 H7 M8.7 5.7 H10.9 M9.8 5.7 V12.5 M8.7 12.5 H10.9 M12.9 12.5 V5.7 L16.4 12.5 V5.7"),
        ["fujifilm-eterna-bb-v1"] = new("#526573", // BB
            "M5.2 12.5 V5.7 H7.5 Q9 5.7 9 7.3 Q9 9 7.5 9 H5.2 M7.5 9 Q9.2 9 9.2 10.7 Q9.2 12.5 7.5 12.5 H5.2 M11.2 12.5 V5.7 H13.5 Q15 5.7 15 7.3 Q15 9 13.5 9 H11.2 M13.5 9 Q15.2 9 15.2 10.7 Q15.2 12.5 13.5 12.5 H11.2"),
        ["fujifilm-acros-v1"] = new("#383A40", // BW
            "M4.7 12.5 V5.7 H6.8 Q8.4 5.7 8.4 7.3 Q8.4 9 6.8 9 H4.7 M6.8 9 Q8.6 9 8.6 10.7 Q8.6 12.5 6.8 12.5 H4.7 M10.2 5.7 L11.3 12.5 L13 8.6 L14.7 12.5 L15.8 5.7"),
    };

    private static readonly Mark Custom = new("#675E7C",
        "M5 6.8 H15 M5 11.5 H15 M8.2 5.2 V8.4 M12 9.9 V13.2");
    private static readonly IPen LetterPen = new ImmutablePen(Brushes.White, 1.15, lineJoin: PenLineJoin.Round);
    private readonly Mark mark;

    public FilmPresetIcon(string presetId)
    {
        mark = Marks.GetValueOrDefault(presetId, Custom);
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
