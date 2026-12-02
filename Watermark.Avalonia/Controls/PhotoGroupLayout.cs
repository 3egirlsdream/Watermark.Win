namespace Watermark.Avalonia.Controls;

// Section geometry is shared by hit targets, scrolling, keyboard navigation and group captions.
internal sealed class PhotoGroupLayout
{
    internal const double HeaderHeight = 30;
    internal sealed record Section(int Start, int Count, string Label)
    {
        internal int FirstRow;
        internal double Top;
    }
    internal readonly List<Section> Sections = [];
    private int columns;
    private double stride;
    internal int Rows { get; private set; }
    internal double Height { get; private set; }

    internal void Reset(IReadOnlyList<DesktopAssetRow> items, PhotoGroup group)
    {
        Sections.Clear();
        columns = 0;
        if (group == PhotoGroup.None) return;
        var comparer = PhotoListOrdering.GroupComparer(group);
        for (var start = 0; start < items.Count;)
        {
            var label = PhotoListOrdering.GroupKey(items[start], group);
            var end = start + 1;
            while (end < items.Count && comparer.Equals(PhotoListOrdering.GroupKey(items[end], group), label)) end++;
            Sections.Add(new(start, end - start, string.IsNullOrWhiteSpace(label) ? "未知" : label));
            start = end;
        }
    }

    internal void Arrange(int cols, double rowStride)
    {
        if (columns == cols && stride == rowStride) return;
        columns = cols;
        stride = rowStride;
        Rows = 0;
        Height = 0;
        foreach (var group in Sections)
        {
            group.Top = Height;
            group.FirstRow = Rows;
            var count = (group.Count + cols - 1) / cols;
            Rows += count;
            Height += HeaderHeight + count * stride;
        }
    }

    private int FindLast(Func<Section, bool> atOrBefore)
    {
        int lo = 0, hi = Sections.Count - 1;
        while (lo < hi)
        {
            var mid = lo + (hi - lo + 1) / 2;
            if (atOrBefore(Sections[mid])) lo = mid; else hi = mid - 1;
        }
        return lo;
    }
    internal int SectionAt(double y) => FindLast(s => s.Top <= y);
    internal (double Y, int Column, int Row) Position(int index)
    {
        var g = Sections[FindLast(s => s.Start <= index)];
        var relative = index - g.Start;
        return (g.Top + HeaderHeight + relative / columns * stride, relative % columns, g.FirstRow + relative / columns);
    }
    internal int FirstAt(double y)
    {
        var g = Sections[SectionAt(y)];
        var row = Math.Max(0, (int)Math.Floor((y - g.Top - HeaderHeight) / stride));
        return g.Start + Math.Min(row * columns, g.Count - 1);
    }
    internal int IndexAt(int row, int column)
    {
        var g = Sections[FindLast(s => s.FirstRow <= row)];
        return g.Start + Math.Min((row - g.FirstRow) * columns + column, g.Count - 1);
    }
}
