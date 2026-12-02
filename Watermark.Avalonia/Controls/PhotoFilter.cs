namespace Watermark.Avalonia.Controls;

public enum PhotoShape { Landscape, Portrait, Square }

public sealed record PhotoFilter(string Query = "", bool? Favorite = null, int? Rating = null, PhotoPick? Pick = null,
    string? Tag = null, string? FileType = null, string Camera = "", PhotoShape? Shape = null)
{
    public static PhotoFilter All { get; } = new();
    public bool NeedsMetadata => Rating.HasValue || Camera.Length > 0 || Shape.HasValue || Query.Length > 0;

    public bool Matches(DesktopAssetRow row)
    {
        var notes = row.Facts?.Notes;
        var photo = row.Facts?.Photo;
        if (Favorite.HasValue && Favorite != (notes?.Favorite ?? false) ||
            Rating.HasValue && Rating != (notes?.Rating ?? 0) ||
            Pick.HasValue && Pick != (notes?.Pick ?? PhotoPick.None) ||
            Tag is not null && notes?.HasTag(Tag) != true ||
            FileType is not null && !StringComparer.OrdinalIgnoreCase.Equals(FileType, row.FileType))
            return false;
        if (Query.Length > 0 && !Contains(row.DisplayName, Query) && !Contains(notes?.Title, Query) && !Contains(notes?.Description, Query))
            return false;
        if (Camera.Length > 0 && !Contains($"{photo?.Make} {photo?.Model}", Camera)) return false;
        if (Shape is null) return true;
        if (photo?.Width is not > 0 || photo.Height is not > 0) return false;
        var (width, height) = (photo.Width.Value, photo.Height.Value);
        if (photo.Orientation is >= 5 and <= 8) (width, height) = (height, width);
        var shape = width == height ? PhotoShape.Square : width > height ? PhotoShape.Landscape : PhotoShape.Portrait;
        return shape == Shape;
    }

    private static bool Contains(string? text, string value) => text?.Contains(value, StringComparison.OrdinalIgnoreCase) == true;
}
