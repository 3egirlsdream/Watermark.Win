using Avalonia;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Studios;

public sealed record MobileCollageGridPreset(string Name, int MinimumPhotos, IReadOnlyList<Rect> Cells)
{
    public WMCanvas Create()
    {
        var canvas = WMCollageTemplate.Create();
        canvas.Name = Name;
        foreach (var cell in Cells)
        {
            var frame = WMCollageTemplate.AddFrame(canvas);
            SetFrame(frame, cell, margin: 4, gap: 2);
        }
        return canvas;
    }

    private static void SetFrame(WMContainer frame, Rect cell, double margin, double gap)
    {
        var left = margin + cell.Left * (100 - 2 * margin) + (cell.Left == 0 ? 0 : gap / 2);
        var top = margin + cell.Top * (100 - 2 * margin) + (cell.Top == 0 ? 0 : gap / 2);
        var right = margin + cell.Right * (100 - 2 * margin) - (cell.Right >= .999999 ? 0 : gap / 2);
        var bottom = margin + cell.Bottom * (100 - 2 * margin) - (cell.Bottom >= .999999 ? 0 : gap / 2);
        frame.Style.Left = WMStyleLength.Percent(left);
        frame.Style.Top = WMStyleLength.Percent(top);
        frame.Style.Width = WMStyleLength.Percent(Math.Max(.25, right - left));
        frame.Style.Height = WMStyleLength.Percent(Math.Max(.25, bottom - top));
        frame.BackgroundColor = "#FFE4E8EF";
        frame.ContainerProperties.EnableRadius = true;
        frame.ContainerProperties.CornerRadius = 2;
    }
}

public static class MobileCollageGridPresets
{
    private static readonly MobileCollageGridPreset[] presets =
    [
        new("画报单图", 1, Grid(1, 1)),
        new("拍立得留白", 1, [new(.04, .02, .92, .79)]),
        new("左右分屏 (1×2)", 2, Grid(1, 2)),
        new("上下分屏 (2×1)", 2, Grid(2, 1)),
        new("主副画报 (2:1)", 2, [new(0, 0, 2d / 3, 1), new(2d / 3, 0, 1d / 3, 1)]),
        new("左1右2", 3, Lead(2, false)),
        new("上1下2", 3, Lead(2, true)),
        new("三列等分 (1×3)", 3, Grid(1, 3)),
        new("三行等分 (3×1)", 3, Grid(3, 1)),
        new("四宫格 (2×2)", 4, Grid(2, 2)),
        new("左1右3", 4, Lead(3, false)),
        new("上1下3", 4, Lead(3, true)),
        new("六宫格 (2×3)", 5, Grid(2, 3)),
        new("六宫格 (3×2)", 5, Grid(3, 2)),
        new("主图+5小图", 5, Lead(5, false)),
        new("九宫格 (3×3)", 7, Grid(3, 3))
    ];

    public static IReadOnlyList<MobileCollageGridPreset> ForPhotoCount(int count)
    {
        if (count < 1) count = 1;
        if (count > 9)
        {
            var columns = (int)Math.Ceiling(Math.Sqrt(count));
            var rows = (count + columns - 1) / columns;
            return [new($"{rows}×{columns} 网格", count, Grid(rows, columns))];
        }
        return presets.Where(item => item.MinimumPhotos <= count && item.Cells.Count >= count)
            .Concat(presets.Where(item => item.MinimumPhotos > count))
            .ToArray();
    }

    private static Rect[] Grid(int rows, int columns) =>
        Enumerable.Range(0, rows * columns).Select(i => new Rect(i % columns / (double)columns,
            i / columns / (double)rows, 1d / columns, 1d / rows)).ToArray();

    private static Rect[] Lead(int count, bool top)
    {
        if (top) return [new(0, 0, 1, .55), .. Enumerable.Range(0, count).Select(i => new Rect(i / (double)count, .55, 1d / count, .45))];
        return [new(0, 0, .55, 1), .. Enumerable.Range(0, count).Select(i => new Rect(.55, i / (double)count, .45, 1d / count))];
    }
}
