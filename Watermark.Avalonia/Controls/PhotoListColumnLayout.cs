namespace Watermark.Avalonia.Controls;

internal enum PhotoListColumn { Name, Modified, Size, Type }

internal readonly record struct PhotoListWidths(double Name, double Modified, double Size, double Type)
{
    public double Total => Name + Modified + Size + Type;

    public double this[PhotoListColumn column] => column switch
    {
        PhotoListColumn.Name => Name,
        PhotoListColumn.Modified => Modified,
        PhotoListColumn.Size => Size,
        _ => Type
    };
}

/// <summary>Preferred widths for the adjustable columns. The last visible column fills the viewport.</summary>
public sealed record PhotoListColumnLayout(double? Name = null, double? Modified = null, double? Size = null)
{
    internal const double SelectionWidth = 30;
    internal const double NameInset = 36;
    internal static readonly PhotoListColumn[] Columns = Enum.GetValues<PhotoListColumn>();
    private static readonly PhotoListWidths Minimums = new(138, 116, 80, 104);

    internal PhotoListColumnLayout Resize(PhotoListColumn column, double? width) => column switch
    {
        PhotoListColumn.Name => this with { Name = width },
        PhotoListColumn.Modified => this with { Modified = width },
        PhotoListColumn.Size => this with { Size = width },
        _ => this
    };

    internal static double ClampDragWidth(PhotoListColumn column, PhotoListWidths widths, double width)
    {
        // On narrow viewports the proportional minimums already fill the available width.
        var minimum = Math.Min(widths[column], Minimums[column]);
        var maximum = widths[column] + Math.Max(0, widths.Type - Minimums.Type);
        return Math.Clamp(width, minimum, maximum);
    }

    internal PhotoListWidths Fit(double viewport, bool showMetadata)
    {
        var available = Math.Max(0, viewport - SelectionWidth);
        if (!showMetadata) return new(available, 0, 0, 0);

        if (available <= Minimums.Total)
        {
            var scale = available / Minimums.Total;
            return new(Minimums.Name * scale, Minimums.Modified * scale, Minimums.Size * scale, Minimums.Type * scale);
        }

        const double defaultModified = 170;
        const double defaultSize = 110;
        const double defaultType = 230;
        var defaultName = Math.Max(Minimums.Name, available - defaultModified - defaultSize - defaultType);
        var name = PreferredWidth(Name, defaultName, Minimums.Name);
        var modified = PreferredWidth(Modified, defaultModified, Minimums.Modified);
        var size = PreferredWidth(Size, defaultSize, Minimums.Size);

        // Old saved widths and window resizes must fit before the last column takes the remainder.
        var overflow = Math.Max(0, name + modified + size + Minimums.Type - available);
        Shrink(ref name, Minimums.Name, ref overflow);
        Shrink(ref size, Minimums.Size, ref overflow);
        Shrink(ref modified, Minimums.Modified, ref overflow);
        return new(name, modified, size, Math.Max(0, available - name - modified - size));

        double PreferredWidth(double? width, double fallback, double minimum) =>
            width is { } saved && double.IsFinite(saved) ? Math.Clamp(saved, minimum, available) : fallback;

        static void Shrink(ref double width, double minimum, ref double overflow)
        {
            var reduction = Math.Min(overflow, width - minimum);
            width -= reduction;
            overflow -= reduction;
        }
    }
}

public sealed record PhotoListColumnPreferences(PhotoListColumnLayout? Layout = null, PhotoListOptions? Ordering = null);
