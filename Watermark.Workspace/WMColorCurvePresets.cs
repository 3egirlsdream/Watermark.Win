using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>The original mobile master-curve presets, shared by both UI hosts.</summary>
public static class WMColorCurvePresets
{
    public static List<WMCurvePoint> Points(string preset) => preset switch
    {
        "contrast" =>
        [
            new() { X = 0, Y = 0 },
            new() { X = .25f, Y = .18f },
            new() { X = .5f, Y = .48f },
            new() { X = .75f, Y = .82f },
            new() { X = 1, Y = 1 }
        ],
        "soft" =>
        [
            new() { X = 0, Y = .06f },
            new() { X = .25f, Y = .28f },
            new() { X = .5f, Y = .52f },
            new() { X = .75f, Y = .76f },
            new() { X = 1, Y = .96f }
        ],
        _ =>
        [
            new() { X = 0, Y = 0 },
            new() { X = .25f, Y = .25f },
            new() { X = .5f, Y = .5f },
            new() { X = .75f, Y = .75f },
            new() { X = 1, Y = 1 }
        ]
    };

}
