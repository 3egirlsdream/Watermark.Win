using Avalonia;

namespace Watermark.Avalonia.Controls;

public enum PhotoGridDensity { UltraCompact, Compact, Comfortable }

// Compact is the existing on-disk flag for equal-height, variable-width rows.
public sealed record PhotoGridAppearance(double Size = 144, bool Compact = true, bool NameOutside = false,
    PhotoGridDensity Density = PhotoGridDensity.UltraCompact, bool GlassCaption = true)
{
    public const double Minimum = 64, Maximum = 320;
    internal static readonly PhotoGridAppearance SidebarDefault = new(90, false, Density: PhotoGridDensity.Comfortable);

    public PhotoGridAppearance Normalize() => this with
    {
        Size = double.IsFinite(Size) ? Math.Clamp(Size, Minimum, Maximum) : 144,
        Density = Enum.IsDefined(Density) ? Density : PhotoGridDensity.UltraCompact
    };
}

// One geometry model for visible cells, group headers, directional navigation and scroll anchors.
internal sealed class PhotoGroupLayout
{
    internal const double HeaderHeight = 30;
    internal sealed record Section(int Start, int Count, string Label)
    {
        internal double Top;
    }
    private readonly record struct Row(int Start, int Count, double Y, double UnitWidth);
    internal readonly List<Section> Sections = [];
    private readonly List<Row> rows = [];
    private double[] widths = [];
    private double width, gap, cellHeight;
    private PhotoGridAppearance? appearance;
    private bool list, grouped;
    internal bool HasHeaders => grouped && Sections.Count > 0;
    internal double Height { get; private set; }
    internal double Stride => cellHeight + gap;

    internal void Reset(IReadOnlyList<DesktopAssetRow> items, PhotoGroup group)
    {
        Sections.Clear();
        grouped = group != PhotoGroup.None;
        appearance = null;
        var comparer = PhotoListOrdering.GroupComparer(group);
        for (var start = 0; start < items.Count;)
        {
            var key = PhotoListOrdering.GroupKey(items[start], group);
            var end = grouped ? start + 1 : items.Count;
            while (end < items.Count && comparer.Equals(PhotoListOrdering.GroupKey(items[end], group), key)) end++;
            Sections.Add(new(start, end - start, string.IsNullOrWhiteSpace(key) ? "未知" : key));
            start = end;
        }
    }

    internal void SetRatios(IReadOnlyList<DesktopAssetRow> items, IReadOnlyDictionary<string, double> thumbnails)
    {
        if (widths.Length != items.Count + 1) widths = new double[items.Count + 1];
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var photo = item.Facts?.Photo;
            var w = photo?.Width ?? item.WorkspaceMedia?.Artifact.Width;
            var h = photo?.Height ?? item.WorkspaceMedia?.Artifact.Height;
            var ratio = w is > 0 && h is > 0 ? (double)w.Value / h.Value : 0;
            if (photo?.Orientation is >= 5 and <= 8 && ratio > 0) ratio = 1 / ratio;
            if (ratio <= 0) ratio = thumbnails.GetValueOrDefault(item.ThumbnailKey ?? item.Id, 1.35);
            widths[i + 1] = widths[i] + Math.Clamp(ratio, .6, 2.4);
        }
        appearance = null;
    }

    internal void Arrange(double availableWidth, PhotoGridAppearance style, bool listView)
    {
        var nextWidth = Math.Max(1, availableWidth);
        if (width == nextWidth && appearance == style && list == listView) return;
        width = nextWidth;
        appearance = style;
        list = listView;
        var compact = !list && style.Compact;
        gap = list ? 2 : style.Density switch
        {
            PhotoGridDensity.Compact => 4,
            PhotoGridDensity.Comfortable => 8,
            _ => 0 // Each tile also has a one-pixel inset for its selection outline.
        };
        var edge = Math.Min(width, style.Size);
        cellHeight = list ? DesktopAssetFileList.ListRowHeight : edge + (style.NameOutside ? 22 : 0);
        var columns = list ? 1 : Math.Max(1, (int)((width + gap) / (edge + gap)));
        rows.Clear();
        Height = 0;
        foreach (var section in Sections)
        {
            section.Top = Height;
            if (grouped) Height += HeaderHeight;
            var end = section.Start + section.Count;
            for (var i = section.Start; i < end;)
            {
                var count = Math.Min(columns, end - i);
                var unit = list ? width : edge;
                if (compact)
                {
                    // Choose the row break closest to the requested image height.
                    count = 1;
                    double used = edge * (widths[i + 1] - widths[i]);
                    while (i + count < end && used < width)
                    {
                        var next = used + gap + edge * (widths[i + count + 1] - widths[i + count]);
                        if (next > width && next - width > width - used) break;
                        used = next;
                        count++;
                    }
                    var fitted = (width - (count - 1) * gap) / (widths[i + count] - widths[i]);
                    unit = i + count == end ? Math.Min(edge, fitted) : fitted;
                }
                rows.Add(new(i, count, Height, unit));
                Height += Stride;
                i += count;
            }
        }
        if (rows.Count > 0) Height -= gap;
    }

    internal Rect Bounds(int index)
    {
        var row = rows[RowFor(index)];
        var col = index - row.Start;
        if (!list && appearance!.Compact)
            return new((widths[index] - widths[row.Start]) * row.UnitWidth + col * gap, row.Y,
                (widths[index + 1] - widths[index]) * row.UnitWidth, cellHeight);
        return new(col * (row.UnitWidth + gap), row.Y, row.UnitWidth, cellHeight);
    }

    private int RowFor(int index) => Last(rows.Count, i => rows[i].Start <= index);
    private int RowAt(double y) => Last(rows.Count, i => rows[i].Y <= y);
    internal int SectionAt(double y) => Last(Sections.Count, i => Sections[i].Top <= y);
    internal (int First, int End) Range(double top, double bottom, int overscan = 0)
    {
        if (rows.Count == 0 || bottom <= top) return (0, 0);
        var first = Math.Max(0, RowAt(top) - overscan);
        var last = Math.Min(rows.Count - 1, RowAt(bottom) + overscan);
        return (rows[first].Start, rows[last].Start + rows[last].Count);
    }
    internal int Horizontal(int index, int delta)
    {
        var row = rows[RowFor(index)];
        return Math.Clamp(index + delta, row.Start, row.Start + row.Count - 1);
    }
    internal int Vertical(int index, int delta)
    {
        var row = RowFor(index);
        var target = rows[Math.Clamp(row + delta, 0, rows.Count - 1)];
        if (list || !appearance!.Compact) return target.Start + Math.Min(index - rows[row].Start, target.Count - 1);
        var x = Bounds(index).Center.X;
        for (var i = target.Start; i < target.Start + target.Count - 1; i++)
            if (Bounds(i).Right + gap / 2 >= x) return i;
        return target.Start + target.Count - 1;
    }
    private static int Last(int count, Func<int, bool> before)
    {
        int lo = 0, hi = count - 1;
        while (lo < hi)
        {
            var mid = lo + (hi - lo + 1) / 2;
            if (before(mid)) lo = mid; else hi = mid - 1;
        }
        return lo;
    }
}
