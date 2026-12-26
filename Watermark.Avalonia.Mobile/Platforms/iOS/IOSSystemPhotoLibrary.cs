using Foundation;
using Photos;
using UIKit;
using Watermark.MobileUI.Platform;

namespace Watermark.Avalonia.Mobile;

/// <summary>Reads Photos framework collections. Only three assets per album are fetched for the album tab.</summary>
internal sealed class IOSSystemPhotoLibrary : IMobileSystemPhotoLibrary
{
    private const string Scheme = "photos://";

    public static bool IsPhotoLibraryUri(string location) =>
        location.StartsWith(Scheme, StringComparison.Ordinal);

    public static string AssetIdentifier(string location) =>
        Uri.UnescapeDataString(location[Scheme.Length..]);

    public Task<MobilePhotoLibraryAccess> GetAccessAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Map(PHPhotoLibrary.GetAuthorizationStatus(PHAccessLevel.ReadWrite)));
    }

    public async Task<MobilePhotoLibraryAccess> RequestAccessAsync(CancellationToken ct = default)
    {
        var current = await GetAccessAsync(ct).ConfigureAwait(false);
        if (current != MobilePhotoLibraryAccess.Denied) return current;
        var completion = new TaskCompletionSource<PHAuthorizationStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        PHPhotoLibrary.RequestAuthorization(PHAccessLevel.ReadWrite, status => completion.TrySetResult(status));
        return Map(await completion.Task.WaitAsync(ct).ConfigureAwait(false));
    }

    public Task<IReadOnlyList<MobileSystemAlbum>> GetAlbumsAsync(IProgress<MobilePhotoLibraryProgress>? progress = null,
        CancellationToken ct = default) =>
        Task.Run<IReadOnlyList<MobileSystemAlbum>>(() => QueryAlbums(progress, ct), ct);

    public Task<IReadOnlyList<MobilePhotoEntry>> GetPhotosAsync(string albumId,
        IProgress<MobilePhotoLibraryProgress>? progress = null, CancellationToken ct = default) =>
        Task.Run<IReadOnlyList<MobilePhotoEntry>>(() =>
        {
            ct.ThrowIfCancellationRequested();
            var collection = FindCollection(albumId);
            if (collection is null) return [];
            var assets = ReadAssets(collection, null, ct);
            progress?.Report(new(assets.Length, assets.Length));
            return assets;
        }, ct);

    private static IReadOnlyList<MobileSystemAlbum> QueryAlbums(IProgress<MobilePhotoLibraryProgress>? progress,
        CancellationToken ct)
    {
        var collections = new List<PHAssetCollection>();
        collections.AddRange(FetchCollections(PHAssetCollectionType.Album));
        collections.AddRange(FetchCollections(PHAssetCollectionType.SmartAlbum));
        var result = new List<MobileSystemAlbum>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < collections.Count; index++)
        {
            var collection = collections[index];
            ct.ThrowIfCancellationRequested();
            progress?.Report(new(index, collections.Count));
            if (string.IsNullOrEmpty(collection.LocalIdentifier) || !seen.Add(collection.LocalIdentifier)) continue;
            var estimate = collection.EstimatedAssetCount;
            if (estimate == 0) continue;
            using var previewOptions = AssetOptions(3);
            var previews = ReadAssets(collection, previewOptions, ct);
            if (previews.Length == 0) continue;
            var count = estimate > 0 ? (int)estimate : (int)PHAsset.FetchAssets(collection, null).Count;
            if (count <= 0) continue;
            result.Add(new(collection.LocalIdentifier, collection.LocalizedTitle ?? "未命名相册", count, previews));
        }
        progress?.Report(new(collections.Count, collections.Count));
        return result;
    }

    private static PHAssetCollection? FindCollection(string id)
    {
        using var fetched = PHAssetCollection.FetchAssetCollections([id], null);
        return fetched.FirstOrDefault() as PHAssetCollection;
    }

    private static IEnumerable<PHAssetCollection> FetchCollections(PHAssetCollectionType type)
    {
        using var fetched = PHAssetCollection.FetchAssetCollections(type, PHAssetCollectionSubtype.Any, null);
        foreach (var item in fetched)
            if (item is PHAssetCollection collection) yield return collection;
    }

    private static PHFetchOptions AssetOptions(int? limit)
    {
        var options = new PHFetchOptions
        {
            SortDescriptors = [new NSSortDescriptor("creationDate", false)]
        };
        if (limit is { } value) options.FetchLimit = (nuint)value;
        return options;
    }

    private static MobilePhotoEntry[] ReadAssets(PHAssetCollection collection, PHFetchOptions? options, CancellationToken ct)
    {
        using var fetched = PHAsset.FetchAssets(collection, options);
        var result = new List<MobilePhotoEntry>();
        foreach (var item in fetched)
        {
            ct.ThrowIfCancellationRequested();
            if (item is not PHAsset asset || asset.MediaType != PHAssetMediaType.Image) continue;
            var name = PHAssetResource.GetAssetResources(asset)
                .FirstOrDefault(resource => resource.ResourceType is PHAssetResourceType.Photo or PHAssetResourceType.FullSizePhoto
                    or PHAssetResourceType.AlternatePhoto)?.OriginalFilename ?? "photo.jpg";
            var extension = MobilePhotoExtensions.NormalizeExtension(name);
            if (!MobilePhotoExtensions.IsSupportedPhotoName(name)) continue;
            var created = ToUnixMs(asset.CreationDate);
            result.Add(new MobilePhotoEntry(
                EntryId: "photos:" + asset.LocalIdentifier,
                DisplayName: name,
                RelativePath: (collection.LocalizedTitle ?? "相册") + "/" + name,
                SourceUriOrPath: Scheme + Uri.EscapeDataString(asset.LocalIdentifier),
                FileSize: 0,
                ModifiedUnixMs: ToUnixMs(asset.ModificationDate) is var modified && modified > 0 ? modified : created,
                CreatedUnixMs: created,
                Extension: extension,
                IsExternal: false,
                VolumeId: null));
        }
        return result.ToArray();
    }

    private static long ToUnixMs(NSDate? date) =>
        date is null ? 0 : (long)(date.SecondsSince1970 * 1000);

    private static MobilePhotoLibraryAccess Map(PHAuthorizationStatus status) => status switch
    {
        PHAuthorizationStatus.Authorized => MobilePhotoLibraryAccess.Full,
        PHAuthorizationStatus.Limited => MobilePhotoLibraryAccess.Limited,
        _ => MobilePhotoLibraryAccess.Denied
    };

    /// <summary>Deletes system photo library assets in a single OS confirmation prompt.</summary>
    internal static async Task<bool> DeleteAssetsAsync(IReadOnlyList<string> locations, CancellationToken ct)
    {
        var ids = locations.Where(IsPhotoLibraryUri).Select(AssetIdentifier).Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0) return false;
        ct.ThrowIfCancellationRequested();
        using var fetched = PHAsset.FetchAssetsUsingLocalIdentifiers(ids, null);
        if (fetched.Count == 0) return false;
        var assets = new NSObject[fetched.Count];
        for (nuint i = 0; i < fetched.Count; i++) assets[i] = fetched[i];
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = ct.Register(() => completion.TrySetCanceled(ct));
        PHPhotoLibrary.SharedPhotoLibrary.PerformChanges(() => PHAssetChangeRequest.DeleteAssets(assets),
            (success, error) => completion.TrySetResult(success && error is null));
        return await completion.Task.ConfigureAwait(false);
    }

    /// <summary>Loads the original asset bytes for the shared thumbnail and metadata services.</summary>
    internal static Task<Stream> OpenAssetAsync(string location, CancellationToken ct) => Task.Run(() =>
    {
        ct.ThrowIfCancellationRequested();
        var identifier = AssetIdentifier(location);
        using var fetched = PHAsset.FetchAssetsUsingLocalIdentifiers([identifier], null);
        var asset = fetched.FirstOrDefault() as PHAsset ?? throw new IOException("系统相册中的照片已不可用。");
        var completion = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var options = new PHImageRequestOptions
        {
            NetworkAccessAllowed = true,
            DeliveryMode = PHImageRequestOptionsDeliveryMode.HighQualityFormat,
            Version = PHImageRequestOptionsVersion.Current
        };
        using var cancel = ct.Register(() => completion.TrySetCanceled(ct));
        PHImageManager.DefaultManager.RequestImageDataAndOrientation(asset, options,
            (data, _, _, info) =>
            {
                try
                {
                    if (data is null)
                    {
                        // Photos may first report a degraded placeholder with no bytes.
                        if (info?[PHImageKeys.Error] is NSError error) completion.TrySetException(new NSErrorException(error));
                        return;
                    }
                    completion.TrySetResult(new MemoryStream(data.ToArray(), writable: false));
                }
                catch (Exception ex) { completion.TrySetException(ex); }
            });
        return completion.Task.GetAwaiter().GetResult();
    }, ct);
}
