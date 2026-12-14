using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public enum PhotoShape { Landscape, Portrait, Square }

public sealed record PhotoFilter
{
    private static readonly (string Keyword, string Brand)[] KnownBrands =
    [
        ("hasselblad", "Hasselblad"),
        ("leica", "Leica"),
        ("fujifilm", "Fujifilm"),
        ("fuji", "Fujifilm"),
        ("sony", "Sony"),
        ("canon", "Canon"),
        ("nikon", "Nikon"),
        ("apple", "Apple"),
        ("iphone", "Apple"),
        ("ipad", "Apple"),
        ("panasonic", "Panasonic"),
        ("lumix", "Panasonic"),
        ("om digital", "OM System"),
        ("om system", "OM System"),
        ("olympus", "Olympus"),
        ("ricoh", "Ricoh"),
        ("pentax", "Pentax"),
        ("sigma", "Sigma"),
        ("dji", "DJI"),
        ("huawei", "Huawei"),
        ("xiaomi", "Xiaomi"),
        ("redmi", "Xiaomi"),
        ("oppo", "OPPO"),
        ("vivo", "vivo"),
        ("oneplus", "OnePlus"),
        ("samsung", "Samsung"),
        ("google", "Google"),
        ("pixel", "Google"),
        ("honor", "Honor"),
        ("gopro", "GoPro"),
        ("insta360", "Insta360"),
        ("arashi vision", "Insta360"),
        ("phase one", "Phase One"),
        ("kodak", "Kodak"),
        ("zeiss", "Zeiss"),
        ("minolta", "Minolta"),
        ("casio", "Casio"),
        ("motorola", "Motorola"),
        ("nokia", "Nokia"),
        ("nubia", "Nubia"),
        ("meizu", "Meizu"),
        ("realme", "realme")
    ];

    private static readonly string[] CorporateSuffixes =
    [
        "imaging company, ltd.", "imaging corp.", "camera ag", "corporation", "corp.",
        "incorporated", "inc.", "co., ltd.", "co.,ltd.", "company", "ltd.", "gmbh", "ag"
    ];

    public static PhotoFilter All { get; } = new();

    public string Query { get; init; } = "";
    public bool? Favorite { get; init; }
    public int? Rating { get; init; }
    public PhotoPick? Pick { get; init; }
    public WMPhotoColorLabel? ColorLabel { get; init; }
    public string[] Tags { get; init; } = [];
    public string[] FileTypes { get; init; } = [];
    public string[] Cameras { get; init; } = [];
    public PhotoShape? Shape { get; init; }

    public PhotoFilter(
        string Query = "",
        bool? Favorite = null,
        int? Rating = null,
        PhotoPick? Pick = null,
        IReadOnlyList<string>? Tags = null,
        IReadOnlyList<string>? FileTypes = null,
        IReadOnlyList<string>? Cameras = null,
        PhotoShape? Shape = null,
        WMPhotoColorLabel? ColorLabel = null)
    {
        this.Query = (Query ?? "").Trim();
        this.Favorite = Favorite;
        this.Rating = Rating;
        this.Pick = Pick;
        this.ColorLabel = ColorLabel;
        this.Tags = NormalizeSet(Tags);
        this.FileTypes = NormalizeSet(FileTypes);
        this.Cameras = NormalizeSet(Cameras);
        this.Shape = Shape;
    }

    public bool NeedsMetadata => Rating.HasValue || ColorLabel.HasValue || Cameras.Length > 0 || Shape.HasValue || Query.Length > 0;

    public bool Matches(DesktopAssetRow row)
    {
        var notes = row.Facts?.Notes;
        var photo = row.Facts?.Photo;
        if (Favorite.HasValue && Favorite != (notes?.Favorite ?? false) ||
            Rating.HasValue && Rating != (notes?.Rating ?? 0) ||
            Pick.HasValue && Pick != (notes?.Pick ?? PhotoPick.None) ||
            ColorLabel.HasValue && ColorLabel != (notes?.ColorLabel ?? WMPhotoColorLabel.None) ||
            Tags.Length > 0 && !Tags.Any(tag => notes?.HasTag(tag) == true) ||
            FileTypes.Length > 0 && !FileTypes.Any(type => StringComparer.OrdinalIgnoreCase.Equals(type, row.FileType)))
            return false;
        if (Query.Length > 0 && !Contains(row.DisplayName, Query) && !Contains(notes?.Title, Query) && !Contains(notes?.Description, Query))
            return false;
        if (Cameras.Length > 0 && !Cameras.Any(camera => MatchesCamera(photo, camera)))
            return false;
        if (Shape is null) return true;
        if (photo?.Width is not > 0 || photo.Height is not > 0) return false;
        var (width, height) = (photo.Width.Value, photo.Height.Value);
        if (photo.Orientation is >= 5 and <= 8) (width, height) = (height, width);
        var shape = width == height ? PhotoShape.Square : width > height ? PhotoShape.Landscape : PhotoShape.Portrait;
        return shape == Shape;
    }

    public static string? CameraBrand(WMPhotoMetadata? photo)
    {
        if (photo is null) return null;
        var make = photo.Make?.Trim() ?? "";
        var model = photo.Model?.Trim() ?? "";
        if (make.Length == 0 && model.Length == 0) return null;

        if (MatchKnownBrand(make) is { } fromMake) return fromMake;
        if (MatchKnownBrand(model) is { } fromModel) return fromModel;

        if (make.Length > 0)
        {
            var cleaned = make;
            foreach (var suffix in CorporateSuffixes)
            {
                if (cleaned.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    cleaned = cleaned[..^suffix.Length].TrimEnd(' ', ',', '.', '-');
            }
            return cleaned.Length > 0 ? cleaned : make;
        }

        if (model.StartsWith("ILCE-", StringComparison.OrdinalIgnoreCase) || model.StartsWith("DSC-", StringComparison.OrdinalIgnoreCase))
            return "Sony";
        if (model.StartsWith("EOS ", StringComparison.OrdinalIgnoreCase))
            return "Canon";
        var space = model.IndexOf(' ');
        return space > 0 ? model[..space] : model;
    }

    public bool Equals(PhotoFilter? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;
        return StringComparer.Ordinal.Equals(Query, other.Query)
            && Favorite == other.Favorite
            && Rating == other.Rating
            && Pick == other.Pick
            && ColorLabel == other.ColorLabel
            && Shape == other.Shape
            && Tags.SequenceEqual(other.Tags, StringComparer.OrdinalIgnoreCase)
            && FileTypes.SequenceEqual(other.FileTypes, StringComparer.OrdinalIgnoreCase)
            && Cameras.SequenceEqual(other.Cameras, StringComparer.OrdinalIgnoreCase);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Query, StringComparer.Ordinal);
        hash.Add(Favorite);
        hash.Add(Rating);
        hash.Add(Pick);
        hash.Add(ColorLabel);
        hash.Add(Shape);
        foreach (var item in Tags) hash.Add(item, StringComparer.OrdinalIgnoreCase);
        foreach (var item in FileTypes) hash.Add(item, StringComparer.OrdinalIgnoreCase);
        foreach (var item in Cameras) hash.Add(item, StringComparer.OrdinalIgnoreCase);
        return hash.ToHashCode();
    }

    private static string? MatchKnownBrand(string text)
    {
        if (text.Length == 0) return null;
        foreach (var (keyword, brand) in KnownBrands)
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                return brand;
        return null;
    }

    private static bool MatchesCamera(WMPhotoMetadata? photo, string camera)
    {
        if (photo is null) return false;
        var brand = CameraBrand(photo);
        return (brand is not null && StringComparer.OrdinalIgnoreCase.Equals(brand, camera))
            || Contains($"{photo.Make} {photo.Model}", camera);
    }

    private static string[] NormalizeSet(IReadOnlyList<string>? values) =>
        values is null or { Count: 0 }
            ? []
            : values.Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.CurrentCultureIgnoreCase)
                .ToArray();

    private static bool Contains(string? text, string value) => text?.Contains(value, StringComparison.OrdinalIgnoreCase) == true;
}
