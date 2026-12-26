using Watermark.MobileUI.Platform;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Gallery;

public enum MobileStudioFeature { Watermark, Collage, ColorGrade, StarTrail }

public sealed record MobileStudioLaunchContext(IReadOnlyList<MobilePhotoEntry> Entries, string? ActiveGalleryId,
    bool IsExternalGallery, bool IsExternalOffline, bool IsSystemAlbum = false)
{
    internal MobileTemplateSelection? Template { get; init; }
    internal int PhotoCount => Template?.Sources.Count ?? Entries.Count;
}

internal sealed record MobileTemplateSelection(WMCanvas Canvas, IReadOnlyList<IWMPhotoImportSource> Sources)
{
    internal bool IsCollage => Canvas.PosterManifest.Kind == WMTemplateKind.Collage
        && !(WMPosterAssetSlots.OrderedPhotoSlots(Canvas).Count == 1 && Sources.Count > 1);
    internal bool IsBatchWatermark => WMPosterAssetSlots.OrderedPhotoSlots(Canvas) is [var only]
        && only.Id == Canvas.PosterManifest.PrimaryAssetSlotId;
}

public interface IMobileStudioRouter
{
    Task LaunchFeatureAsync(MobileStudioFeature feature, MobileStudioLaunchContext context, CancellationToken ct = default);
    Task LaunchDirectExportAsync(MobileStudioLaunchContext context, CancellationToken ct = default);
    Task LaunchCompareAsync(MobilePhotoEntry left, MobilePhotoEntry right, CancellationToken ct = default);
    Task LaunchExternalCopyAsync(MobileStudioLaunchContext context, CancellationToken ct = default);
    Task LaunchExifDetailsAsync(MobilePhotoEntry entry, CancellationToken ct = default);
    Task LaunchRatingAndTagsAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct = default);
    Task RemoveFromGalleryAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct = default);
    Task DeleteOriginalsAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct = default);
}
