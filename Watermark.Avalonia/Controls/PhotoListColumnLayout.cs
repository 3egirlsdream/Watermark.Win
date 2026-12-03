namespace Watermark.Avalonia.Controls;

public enum PhotoListColumn { Name, Modified, Size, Type }

[Flags]
public enum PhotoListColumnMask
{
    None = 0,
    Name = 1 << (int)PhotoListColumn.Name,
    Modified = 1 << (int)PhotoListColumn.Modified,
    Size = 1 << (int)PhotoListColumn.Size,
    Type = 1 << (int)PhotoListColumn.Type,
    Metadata = Modified | Size | Type
}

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

    public PhotoListWidths With(PhotoListColumn column, double width) => column switch
    {
        PhotoListColumn.Name => this with { Name = width },
        PhotoListColumn.Modified => this with { Modified = width },
        PhotoListColumn.Size => this with { Size = width },
        _ => this with { Type = width }
    };
}

/// <summary>Adapts FKFinder's default fitting and explicit column widths to the photo list.</summary>
public sealed record PhotoListColumnLayout(
    double? Name = null, double? Modified = null, double? Size = null, double? Type = null,
    PhotoListColumnMask? Hidden = null)
{
    internal const double SelectionWidth = 30;
    internal const double MenuWidth = 28;
    internal const double NameInset = 36;
    internal static readonly PhotoListColumn[] Columns = Enum.GetValues<PhotoListColumn>();
    private static readonly PhotoListColumn[] ShrinkOrder = [PhotoListColumn.Name, PhotoListColumn.Type, PhotoListColumn.Size, PhotoListColumn.Modified];
    private static readonly PhotoListWidths Defaults = new(420, 170, 110, 230);
    private static readonly PhotoListWidths Minimums = new(138, 116, 80, 104);
    private static readonly PhotoListWidths Maximums = new(8192, 360, 300, 360);

    public bool IsVisible(PhotoListColumn column, bool showMetadataByDefault = true) =>
        (HiddenColumns(showMetadataByDefault) & Mask(column)) == 0;

    public PhotoListColumnLayout SetVisible(PhotoListColumn column, bool visible, bool showMetadataByDefault = true)
    {
        var mask = Mask(column) & PhotoListColumnMask.Metadata;
        var hidden = HiddenColumns(showMetadataByDefault);
        return this with { Hidden = visible ? hidden & ~mask : hidden | mask };
    }

    public PhotoListColumnLayout Resize(PhotoListColumn column, double? width) => column switch
    {
        PhotoListColumn.Name => this with { Name = width },
        PhotoListColumn.Modified => this with { Modified = width },
        PhotoListColumn.Size => this with { Size = width },
        _ => this with { Type = width }
    };

    public static double ClampWidth(PhotoListColumn column, double width) =>
        double.IsFinite(width) ? Math.Clamp(width, Minimums[column], Maximums[column]) : Defaults[column];

    internal PhotoListWidths Fit(double viewport, bool showMetadataByDefault)
    {
        var hidden = HiddenColumns(showMetadataByDefault);
        var available = Math.Max(0, viewport - SelectionWidth - MenuWidth);
        var effective = Defaults;
        foreach (var column in Columns)
            if ((hidden & Mask(column)) != 0) effective = effective.With(column, 0);

        var overflow = effective.Total - available;
        if (overflow <= 0)
            effective = effective with { Name = effective.Name - overflow };
        else
            foreach (var column in ShrinkOrder)
            {
                if (effective[column] == 0 || overflow <= 0) continue;
                var reduction = Math.Min(overflow, effective[column] - Minimums[column]);
                effective = effective.With(column, effective[column] - reduction);
                overflow -= reduction;
            }

        // An explicit width overrides the fitted default so neighbouring widths stay stable during a drag.
        foreach (var column in Columns)
            if (effective[column] > 0 && ManualWidth(column) is { } width)
                effective = effective.With(column, ClampWidth(column, width));
        return effective;
    }

    private PhotoListColumnMask HiddenColumns(bool showMetadataByDefault) =>
        (Hidden ?? (showMetadataByDefault ? PhotoListColumnMask.None : PhotoListColumnMask.Metadata)) & PhotoListColumnMask.Metadata;

    private double? ManualWidth(PhotoListColumn column) => column switch
    {
        PhotoListColumn.Name => Name, PhotoListColumn.Modified => Modified, PhotoListColumn.Size => Size, _ => Type
    };

    private static PhotoListColumnMask Mask(PhotoListColumn column) => (PhotoListColumnMask)(1 << (int)column);
}

public sealed record PhotoListColumnPreferences(PhotoListColumnLayout? Layout = null, PhotoListColumnFilters? Filters = null, PhotoListOptions? Ordering = null);
