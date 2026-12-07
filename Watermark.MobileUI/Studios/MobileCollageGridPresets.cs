using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Studios;

/// <summary>Vector miniature layout preview for built-in collage grid presets.</summary>
internal sealed class CollagePresetPreview : Control
{
    private static readonly IBrush PaperFill = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#FFFFFF"));
    private static readonly IPen PaperBorder = new Pen(new SolidColorBrush(global::Avalonia.Media.Color.Parse("#1F000000")), 0.8);
    private static readonly IBrush CellFill = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#CFD6E0"));
    private static readonly IBrush CellSelectedFill = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#F5C85B"));
    private static readonly IBrush CellAccentFill = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#BCC6D4"));
    private readonly IReadOnlyList<Rect> cells;
    private readonly bool selected;

    public CollagePresetPreview(IReadOnlyList<Rect> cells, bool selected = false)
    {
        this.cells = cells;
        this.selected = selected;
        Width = 52;
        Height = 58;
        IsHitTestVisible = false;
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 4 || h <= 4) return;
        // Draw crisp miniature poster card
        var paperW = Math.Min(w - 2, (h - 2) * 0.84);
        var paperH = Math.Min(h - 2, paperW / 0.84);
        var paper = new Rect((w - paperW) / 2, (h - paperH) / 2, paperW, paperH);
        context.DrawRectangle(PaperFill, PaperBorder, paper, 4, 4);

        var margin = Math.Max(2.5, paperW * 0.08);
        var gap = Math.Max(1.8, paperW * 0.045);
        var innerW = Math.Max(1, paper.Width - margin * 2);
        var innerH = Math.Max(1, paper.Height - margin * 2);

        for (var i = 0; i < cells.Count; i++)
        {
            var c = cells[i];
            var left = paper.Left + margin + c.Left * innerW + (c.Left > 0.001 ? gap / 2 : 0);
            var top = paper.Top + margin + c.Top * innerH + (c.Top > 0.001 ? gap / 2 : 0);
            var right = paper.Left + margin + c.Right * innerW - (c.Right < 0.999 ? gap / 2 : 0);
            var bottom = paper.Top + margin + c.Bottom * innerH - (c.Bottom < 0.999 ? gap / 2 : 0);
            var rect = new Rect(left, top, Math.Max(2, right - left), Math.Max(2, bottom - top));
            var fill = selected ? CellSelectedFill : (i % 2 == 0 ? CellFill : CellAccentFill);
            context.DrawRectangle(fill, null, rect, 2, 2);
        }
    }
}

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
