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
    internal const double DefaultRatio = 1.35;
    internal sealed record Section(int Start, int Count, string Label)
    {
        internal double Top;
        internal int FirstRow;
    }
    private readonly record struct Row(int Start, int Count, double Y, double UnitWidth);
    internal readonly List<Section> Sections = [];
    private readonly List<Row> rows = [];
    private double[] widths = [];
    private double width, gap, cellHeight, edge, uniformRatio, horizontalPadding, topPadding;
    private int columns, rowCount, fixedColumns;
    private bool variableRows;
    private PhotoGridAppearance? appearance;
    private bool list, grouped;
    internal bool HasHeaders => grouped && Sections.Count > 0;
    internal double Height { get; private set; }
    internal double Stride => cellHeight + gap;
    internal double HorizontalPadding => horizontalPadding;
    internal int Columns => columns;

    internal void Reset(IReadOnlyList<(int Start, int Count, string Label)> sections, PhotoGroup group)
    {
        Sections.Clear();
        grouped = group != PhotoGroup.None;
        appearance = null;
        foreach (var (start, count, label) in sections)
            Sections.Add(new(start, count, label));
    }

    internal static IReadOnlyList<(int Start, int Count, string Label)> BuildSections(IReadOnlyList<DesktopAssetRow> items, PhotoGroup group) =>
        BuildSections(items, new PhotoListOptions(Group: group));

    internal static IReadOnlyList<(int Start, int Count, string Label)> BuildSections(IReadOnlyList<DesktopAssetRow> items, PhotoListOptions options)
    {
        var group = options.Group;
        var sections = new List<(int, int, string)>();
        var comparer = PhotoListOrdering.GroupComparer(group);
        var ignoreLookup = options.IgnoreFileFormat && group != PhotoGroup.None
            ? PhotoListOrdering.BuildIgnoreFormatGroupLookup(items, group)
            : null;
        string? KeyFor(DesktopAssetRow row) => ignoreLookup is not null
            ? ignoreLookup.GetValueOrDefault(row.Id)
            : PhotoListOrdering.GroupKey(row, group);

        for (var start = 0; start < items.Count;)
        {
            var key = KeyFor(items[start]);
            var end = group == PhotoGroup.None ? items.Count : start + 1;
            while (end < items.Count && comparer.Equals(KeyFor(items[end]), key)) end++;
            sections.Add((start, end - start, string.IsNullOrWhiteSpace(key) ? "未知" : key));
            start = end;
        }
        return sections;
    }

    internal void SetRatios(IReadOnlyList<DesktopAssetRow> items, IReadOnlyDictionary<string, double> thumbnails)
    {
        if (widths.Length != items.Count + 1) widths = new double[items.Count + 1];
        uniformRatio = 0;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            double ratio;
            if (item.IsSubAlbum)
            {
                // Merged sub-albums always render as square (1:1) in both waterfall and compact grid.
                ratio = 1.0;
            }
            else
            {
                var photo = item.Facts?.Photo;
                var w = photo?.Width ?? item.WorkspaceMedia?.Artifact.Width;
                var h = photo?.Height ?? item.WorkspaceMedia?.Artifact.Height;
                ratio = w is > 0 && h is > 0 ? (double)w.Value / h.Value : 0;
                if (photo?.Orientation is >= 5 and <= 8 && ratio > 0) ratio = 1 / ratio;
                if (ratio <= 0) ratio = thumbnails.GetValueOrDefault(item.ThumbnailKey ?? item.Id, DefaultRatio);
                ratio = Math.Clamp(ratio, .6, 2.4);
            }
            if (i == 0) uniformRatio = ratio;
            else if (ratio != uniformRatio) uniformRatio = 0;
            widths[i + 1] = widths[i] + ratio;
        }
        appearance = null;
    }

    internal void Arrange(double availableWidth, PhotoGridAppearance style, bool listView,
        int fixedColumnCount = 0, double? customListRowHeight = null, double? customGap = null,
        double sidePadding = 0, double startPadding = 0)
    {
        var nextWidth = Math.Max(1, availableWidth);
        var nextFixed = Math.Max(0, fixedColumnCount);
        var nextListHeight = customListRowHeight ?? FastFileList.ListRowHeight;
        var nextSide = Math.Max(0, sidePadding);
        var nextTop = Math.Max(0, startPadding);
        var nextGap = customGap ?? (listView ? 2 : style.Density switch
        {
            PhotoGridDensity.Compact => 4,
            PhotoGridDensity.Comfortable => 8,
            _ => 0 // Each tile also has a one-pixel inset for its selection outline.
        });
        if (width == nextWidth && appearance == style && list == listView && fixedColumns == nextFixed
            && Math.Abs(gap - nextGap) < 0.001 && Math.Abs(horizontalPadding - nextSide) < 0.001
            && Math.Abs(topPadding - nextTop) < 0.001 && (!listView || Math.Abs(cellHeight - nextListHeight) < 0.001))
            return;
        width = nextWidth;
        appearance = style;
        list = listView;
        fixedColumns = nextFixed;
        gap = nextGap;
        horizontalPadding = nextSide;
        topPadding = nextTop;
        var innerWidth = Math.Max(1, width - horizontalPadding * 2);
        var compact = !list && style.Compact && fixedColumns == 0;
        if (list)
        {
            columns = 1;
            edge = innerWidth;
        }
        else if (fixedColumns > 0)
        {
            columns = fixedColumns;
            edge = Math.Max(44, (innerWidth - gap * (columns - 1)) / columns);
        }
        else
        {
            edge = Math.Min(innerWidth, style.Size);
            columns = compact && uniformRatio != 0
                ? Math.Max(1, (int)Math.Floor((innerWidth + gap) / (edge * uniformRatio + gap) + .5))
                : Math.Max(1, (int)((innerWidth + gap) / (edge + gap)));
        }
        cellHeight = list ? nextListHeight : edge + (style.NameOutside ? 22 : 0);
        variableRows = compact && uniformRatio == 0;
        rows.Clear();
        rowCount = 0;
        Height = topPadding;
        foreach (var section in Sections)
        {
            section.Top = Height;
            section.FirstRow = rowCount;
            if (grouped) Height += HeaderHeight;
            if (!variableRows)
            {
                var count = (section.Count - 1) / columns + 1;
                rowCount += count;
                Height += count * Stride;
                continue;
            }

            var end = section.Start + section.Count;
            for (var i = section.Start; i < end;)
            {
                // Choose the row break closest to the requested image height.
                var count = 1;
                var used = edge * (widths[i + 1] - widths[i]);
                while (i + count < end && used < innerWidth)
                {
                    var next = used + gap + edge * (widths[i + count + 1] - widths[i + count]);
                    if (next > innerWidth && next - innerWidth > innerWidth - used) break;
                    used = next;
                    count++;
                }
                var fitted = (innerWidth - (count - 1) * gap) / (widths[i + count] - widths[i]);
                rows.Add(new(i, count, Height, i + count == end ? Math.Min(edge, fitted) : fitted));
                rowCount++;
                Height += Stride;
                i += count;
            }
        }
        if (rowCount > 0) Height -= gap;
        else Height = 0;
    }

    private Row GetRow(int number)
    {
        if (variableRows) return rows[number];
        var section = Sections[SectionForRow(number)];
        var local = number - section.FirstRow;
        var start = section.Start + local * columns;
        var remaining = section.Count - local * columns;
        var count = Math.Min(columns, remaining);
        var innerWidth = Math.Max(1, width - horizontalPadding * 2);
        var unit = list ? innerWidth : edge;
        if (!list && fixedColumns == 0 && appearance!.Compact)
        {
            unit = (innerWidth - (count - 1) * gap) / (count * uniformRatio);
            if (remaining == count) unit = Math.Min(edge, unit);
        }
        return new(start, count, section.Top + (grouped ? HeaderHeight : 0) + local * Stride, unit);
    }

    internal Rect Bounds(int index)
    {
        var row = GetRow(RowFor(index));
        var col = index - row.Start;
        if (!list && fixedColumns == 0 && appearance!.Compact)
            return new(horizontalPadding + (widths[index] - widths[row.Start]) * row.UnitWidth + col * gap, row.Y,
                (widths[index + 1] - widths[index]) * row.UnitWidth, cellHeight);
        return new(horizontalPadding + col * (row.UnitWidth + gap), row.Y, row.UnitWidth, cellHeight);
    }

    internal int IndexAt(Point point)
    {
        if (rowCount == 0 || point.Y < 0 || point.Y > Height) return -1;
        var row = GetRow(RowAt(point.Y));
        for (var i = row.Start; i < row.Start + row.Count; i++)
            if (Bounds(i).Contains(point)) return i;
        return -1;
    }

    internal int RowStart(int index) => GetRow(RowFor(index)).Start;

    private int RowFor(int index)
    {
        if (variableRows) return Last(rows, index, static row => row.Start);
        var section = Sections[Last(Sections, index, static s => s.Start)];
        return section.FirstRow + (index - section.Start) / columns;
    }

    private int SectionForRow(int row) => Last(Sections, row, static s => s.FirstRow);

    private int RowAt(double y)
    {
        var section = Sections[SectionAt(y)];
        var top = section.Top + (grouped ? HeaderHeight : 0);
        if (y < top) return Math.Max(0, section.FirstRow - 1);
        return Math.Min(section.FirstRow + (int)Math.Floor((y - top) / Stride), rowCount - 1);
    }

    internal int SectionAt(double y) => Last(Sections, y, static s => s.Top);
    internal (int First, int End) Range(double top, double bottom, int overscan = 0)
    {
        if (rowCount == 0 || bottom <= top) return (0, 0);
        var topRow = RowAt(top);
        // Keep a full row available at the trailing edge. Otherwise fractional scrolling
        // repeatedly detaches and reattaches a whole row as the bottom edge crosses it.
        var bottomRow = overscan > 0 && !grouped
            ? topRow + (int)Math.Ceiling((bottom - top) / Stride)
            : RowAt(bottom);
        var first = GetRow(Math.Max(0, topRow - overscan));
        var last = GetRow(Math.Min(rowCount - 1, bottomRow + overscan));
        return (first.Start, last.Start + last.Count);
    }
    internal int Horizontal(int index, int delta)
    {
        var row = GetRow(RowFor(index));
        return Math.Clamp(index + delta, row.Start, row.Start + row.Count - 1);
    }
    internal int Vertical(int index, int delta)
    {
        var row = RowFor(index);
        var target = GetRow(Math.Clamp(row + delta, 0, rowCount - 1));
        if (list || !appearance!.Compact) return target.Start + Math.Min(index - GetRow(row).Start, target.Count - 1);
        var x = Bounds(index).Center.X;
        for (var i = target.Start; i < target.Start + target.Count - 1; i++)
            if (Bounds(i).Right + gap / 2 >= x) return i;
        return target.Start + target.Count - 1;
    }
    private static int Last<T>(List<T> sorted, double value, Func<T, double> key)
    {
        int lo = 0, hi = sorted.Count - 1;
        while (lo < hi)
        {
            var mid = lo + (hi - lo + 1) / 2;
            if (key(sorted[mid]) <= value) lo = mid; else hi = mid - 1;
        }
        return lo;
    }
}
