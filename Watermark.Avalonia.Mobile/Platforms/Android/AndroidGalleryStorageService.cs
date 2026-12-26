using Android.Content;
using Android.OS;
using Android.OS.Storage;
using Android.Provider;
using Microsoft.Win32.SafeHandles;
using Watermark.MobileUI.Platform;
using Watermark.Razor.Workspace;
using AndroidUri = global::Android.Net.Uri;
using Document = Android.Provider.DocumentsContract.Document;

namespace Watermark.Avalonia.Mobile;

internal sealed class AndroidGalleryStorageService(MobileStagingCache cache) : IMobileGalleryStorageService, IWMPhotoPicker
{
    private const string ExternalAuthority = "com.android.externalstorage.documents";
    private static readonly string[] Columns = [Document.ColumnDocumentId, Document.ColumnDisplayName,
        Document.ColumnMimeType, Document.ColumnSize, Document.ColumnLastModified];
    private static Context Context => global::Android.App.Application.Context;
    internal static ContentResolver Resolver => Context.ContentResolver!;

    public event Action? VolumesChanged;
    internal void NotifyVolumesChanged() => VolumesChanged?.Invoke();

    public Task<IReadOnlyList<MobileStorageVolume>> GetExternalVolumesAsync(CancellationToken ct = default)
        => Task.Run<IReadOnlyList<MobileStorageVolume>>(() =>
        {
            ct.ThrowIfCancellationRequested();
            var volumes = RemovableVolumes().GroupBy(VolumeId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            var result = new List<MobileStorageVolume>();
            var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var grant in Resolver.PersistedUriPermissions)
            {
                ct.ThrowIfCancellationRequested();
                if (!grant.IsReadPermission || grant.Uri is not { } tree || !DocumentsContract.IsTreeUri(tree)) continue;
                var id = GetVolumeId(tree);
                if (id?.Equals("primary", StringComparison.OrdinalIgnoreCase) == true) continue;
                StorageVolume? volume = null;
                if (id is not null)
                {
                    volumes.TryGetValue(id, out volume);
                    assigned.Add(id);
                }
                result.Add(DescribeTree(tree, volume, ct));
            }
            foreach (var pair in volumes)
            {
                ct.ThrowIfCancellationRequested();
                if (assigned.Contains(pair.Key)) continue;
                var volume = pair.Value;
                var initialUri = DocumentsContract.BuildDocumentUri(ExternalAuthority, pair.Key + ":");
                result.Add(new(pair.Key, volume.GetDescription(Context) ?? pair.Key, initialUri?.ToString() ?? "",
                    GetKind(volume, pair.Key), true, true, IsMounted(volume)) { IsAuthorized = false });
            }
            return result;
        }, ct);

    public async Task<MobileStorageVolume?> PickFolderAsync(bool preferExternal, CancellationToken ct = default)
    {
        var external = preferExternal
            ? (await GetExternalVolumesAsync(ct).ConfigureAwait(false)).FirstOrDefault(volume => volume.IsOnline)
            : null;
        return await PickTreeAsync(external?.RootUriOrPath, ct).ConfigureAwait(false);
    }

    public Task<MobileStorageVolume?> PickExternalFolderAsync(MobileStorageVolume volume, CancellationToken ct = default) =>
        PickTreeAsync(volume.RootUriOrPath, ct);

    private async Task<MobileStorageVolume?> PickTreeAsync(string? initialUri, CancellationToken ct)
    {
        using var initial = initialUri is null ? null : AndroidUri.Parse(initialUri);
        using var tree = await MainActivity.Require().PickDocumentTreeAsync(initial, ct).ConfigureAwait(false);
        if (tree is null) return null;
        var result = await Task.Run(() => DescribeTree(tree, FindVolume(tree), ct), ct).ConfigureAwait(false);
        NotifyVolumesChanged();
        return result;
    }

    public async Task<IReadOnlyList<IWMPhotoImportSource>> PickPhotosAsync(bool allowMultiple, bool includeRawFiles, CancellationToken ct = default)
    {
        var activity = MainActivity.Require();
        var photos = includeRawFiles
            ? await activity.PickOpenDocumentsAsync(allowMultiple, ct).ConfigureAwait(false)
            : await activity.PickImagesAsync(ct, allowMultiple: allowMultiple).ConfigureAwait(false);
        return await MakeSourcesAsync(photos, includeRawFiles, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken cancellationToken = default,
        WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker)
    {
        var photos = await MainActivity.Require().PickImagesAsync(cancellationToken, presentation).ConfigureAwait(false);
        return await MakeSourcesAsync(photos, includeRaw: true, cancellationToken).ConfigureAwait(false);
    }

    private static Task<IReadOnlyList<IWMPhotoImportSource>> MakeSourcesAsync(IReadOnlyList<AndroidUri> photos, bool includeRaw, CancellationToken ct)
        => Task.Run<IReadOnlyList<IWMPhotoImportSource>>(() =>
        {
            var result = new List<IWMPhotoImportSource>();
            foreach (var uri in photos)
            {
                ct.ThrowIfCancellationRequested();
                var name = ReadDisplayName(uri) ?? $"photo-{result.Count + 1}.jpg";
                var mime = Resolver.GetType(uri);
                if (!includeRaw && MobilePhotoExtensions.IsRawExtension(name)) continue;
                if (!MobilePhotoExtensions.IsSupportedPhotoName(name) && mime?.StartsWith("image/", StringComparison.Ordinal) != true) continue;
                result.Add(new WMPhotoImportSource(name, token => OpenContentAsync(uri, token), mime));
            }
            return result;
        }, ct);

    public IAsyncEnumerable<IReadOnlyList<MobilePhotoEntry>> ScanFolderAsync(MobileStorageVolume folder, CancellationToken ct = default)
        => MobileFileTransfers.BatchAsync(token => IsContent(folder.RootUriOrPath)
            ? ScanTree(folder, token) : MobileFileTransfers.ScanLocal(folder.RootUriOrPath, folder, token), ct);

    private static IEnumerable<MobilePhotoEntry> ScanTree(MobileStorageVolume folder, CancellationToken ct)
    {
        using var tree = AndroidUri.Parse(folder.RootUriOrPath)!;
        var root = DocumentsContract.GetTreeDocumentId(tree) ?? throw new IOException("无法解析目录访问权限。");
        var directories = new Queue<(string Id, string Relative)>();
        var visited = new HashSet<string>(StringComparer.Ordinal) { root };
        directories.Enqueue((root, ""));
        while (directories.TryDequeue(out var directory))
        {
            ct.ThrowIfCancellationRequested();
            using var children = DocumentsContract.BuildChildDocumentsUriUsingTree(tree, directory.Id)!;
            // Resolve .nomedia before returning any leaf in the directory.
            List<Child>? entries;
            try { entries = ReadChildren(children, ct); }
            catch (Java.Lang.SecurityException ex) { throw new UnauthorizedAccessException("目录读取权限已失效。", ex); }
            catch (Java.Lang.Exception ex) when (ct.IsCancellationRequested) { throw new System.OperationCanceledException(null, ex, ct); }
            catch (Java.Lang.Exception ex) { throw new IOException("外置目录暂时无法读取。", ex); }
            if (entries is null) continue;
            foreach (var item in entries)
            {
                ct.ThrowIfCancellationRequested();
                if (item.Name.StartsWith('.')) continue;
                var relative = directory.Relative.Length == 0 ? item.Name : directory.Relative + "/" + item.Name;
                if (item.IsDirectory)
                {
                    if (visited.Add(item.Id)) directories.Enqueue((item.Id, relative));
                }
                else if (MobilePhotoExtensions.IsSupportedPhotoName(item.Name))
                {
                    using var uri = DocumentsContract.BuildDocumentUriUsingTree(tree, item.Id);
                    if (uri is null) continue;
                    var separator = item.Id.IndexOf(':');
                    var volumePath = folder.IsRemovable && separator >= 0 ? item.Id[(separator + 1)..] : relative;
                    yield return new($"{folder.Id}:{item.Id}", item.Name, volumePath, uri.ToString()!, item.Size,
                        MobilePhotoExtensions.NormalizePhotoTimestampMs(item.Modified), 0, MobilePhotoExtensions.NormalizeExtension(item.Name), folder.IsRemovable || folder.IsReadOnly, folder.Id);
                }
            }
        }
    }

    private sealed record Child(string Id, string Name, bool IsDirectory, long Size, long Modified);

    private static List<Child>? ReadChildren(AndroidUri children, CancellationToken ct)
    {
        using var signal = new CancellationSignal();
        using var registration = ct.Register(signal.Cancel);
        using var cursor = Resolver.Query(children, Columns, null, null, null, signal)
            ?? throw new IOException("无法读取所选目录。");
        var entries = new List<Child>();
        while (cursor.MoveToNext())
        {
            ct.ThrowIfCancellationRequested();
            var name = cursor.GetString(1);
            if (name == ".nomedia") return null;
            if (name is null || cursor.GetString(0) is not { } id) continue;
            entries.Add(new(id, name, cursor.GetString(2) == Document.MimeTypeDir,
                cursor.IsNull(3) ? 0 : cursor.GetLong(3), cursor.IsNull(4) ? 0 : cursor.GetLong(4)));
        }
        return entries;
    }

    public async Task<Stream> OpenReadAsync(MobilePhotoEntry entry, CancellationToken ct = default)
    {
        if (!IsContent(entry.SourceUriOrPath))
            return await Task.Run<Stream>(() => File.OpenRead(entry.SourceUriOrPath), ct).ConfigureAwait(false);
        using var uri = AndroidUri.Parse(entry.SourceUriOrPath)!;
        return await OpenContentAsync(uri, ct).ConfigureAwait(false);
    }

    private static Task<Stream> OpenContentAsync(AndroidUri uri, CancellationToken ct) => Task.Run<Stream>(() =>
    {
        using var signal = new CancellationSignal();
        using var registration = ct.Register(signal.Cancel);
        try
        {
            using var descriptor = Resolver.OpenFileDescriptor(uri, "r", signal);
            if (descriptor is { StatSize: >= 0 })
            {
                var handle = new SafeFileHandle((IntPtr)descriptor.DetachFd(), ownsHandle: true);
                try { return new FileStream(handle, FileAccess.Read); }
                catch { handle.Dispose(); throw; }
            }
        }
        catch (Java.IO.FileNotFoundException) { /* Some providers supply only a stream or an asset range. */ }
        catch (Java.Lang.SecurityException ex) { throw new UnauthorizedAccessException("照片读取权限已失效。", ex); }
        catch (global::Android.OS.OperationCanceledException) when (ct.IsCancellationRequested)
        { throw new System.OperationCanceledException(ct); }
        ct.ThrowIfCancellationRequested();
        try { return Resolver.OpenInputStream(uri) ?? throw new IOException("无法打开所选照片。"); }
        catch (Java.IO.FileNotFoundException ex) { throw new IOException("无法打开所选照片。", ex); }
        catch (Java.Lang.SecurityException ex) { throw new UnauthorizedAccessException("照片读取权限已失效。", ex); }
    }, ct);

    public Task<string> MaterializeLocalReadOnlyPathAsync(MobilePhotoEntry entry, CancellationToken ct = default) =>
        cache.GetOrStageAsync(entry, token => OpenReadAsync(entry, token), ct);

    public Task<MobileLocalPhotoLease> AcquireLocalReadOnlyPathAsync(MobilePhotoEntry entry, CancellationToken ct = default) =>
        cache.AcquireReadOnlyPathAsync(entry, token => OpenReadAsync(entry, token), ct);

    public Task<string> CopyToLocalDirectoryAsync(MobilePhotoEntry entry, string localTargetDir, string fileName, CancellationToken ct = default)
        => MobileFileTransfers.CopyAtomicallyAsync(token => OpenReadAsync(entry, token), localTargetDir, fileName, entry.FileSize, ct);

    public Task<string> CopyToLocalDirectoryAsync(MobilePhotoEntry entry, string localTargetDir, string fileName,
        IProgress<long> progress, CancellationToken ct = default) =>
        MobileFileTransfers.CopyAtomicallyAsync(token => OpenReadAsync(entry, token), localTargetDir, fileName, entry.FileSize, ct, progress);

    public async Task<bool> DeleteOriginalAsync(MobilePhotoEntry entry, CancellationToken ct = default)
    {
        if (entry.IsExternal) throw new InvalidOperationException("外置存储为只读模式，禁止删除原片。");
        if (IsContent(entry.SourceUriOrPath))
        {
            using var uri = AndroidUri.Parse(entry.SourceUriOrPath);
            if (uri is null) return false;
            if (IsMediaStoreUri(uri))
                return (await DeleteMediaStoreBatchAsync([entry], ct).ConfigureAwait(false)).Count > 0;
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                if (GetVolumeId(uri) is { } id && !id.Equals("primary", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("外置存储为只读模式，禁止删除原片。");
                return DocumentsContract.DeleteDocument(Resolver, uri);
            }, ct).ConfigureAwait(false);
        }

        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var path = Path.GetFullPath(entry.SourceUriOrPath);
            var privateRoot = Path.GetFullPath(Context.ApplicationInfo!.DataDir!) + Path.DirectorySeparatorChar;
            if (!path.StartsWith(privateRoot, StringComparison.Ordinal))
                throw new InvalidOperationException("仅允许删除应用私有存储中的原片。");
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MobilePhotoEntry>> DeleteOriginalsAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct = default)
    {
        if (entries.Count == 0) return [];
        var mediaStore = new List<MobilePhotoEntry>();
        var others = new List<MobilePhotoEntry>();
        foreach (var entry in entries)
        {
            if (entry.IsExternal) continue;
            if (IsContent(entry.SourceUriOrPath))
            {
                using var uri = AndroidUri.Parse(entry.SourceUriOrPath);
                if (uri is not null && IsMediaStoreUri(uri))
                {
                    mediaStore.Add(entry);
                    continue;
                }
            }
            others.Add(entry);
        }

        var deleted = new List<MobilePhotoEntry>(entries.Count);
        if (mediaStore.Count > 0)
            deleted.AddRange(await DeleteMediaStoreBatchAsync(mediaStore, ct).ConfigureAwait(false));
        foreach (var entry in others)
        {
            try
            {
                if (await DeleteOriginalAsync(entry, ct).ConfigureAwait(false))
                    deleted.Add(entry);
            }
            catch (Exception ex) when (ex is not System.OperationCanceledException)
            {
                Console.Error.WriteLine($"删除原片失败 {ex.GetType().Name}");
            }
        }
        return deleted;
    }

    private static async Task<List<MobilePhotoEntry>> DeleteMediaStoreBatchAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct)
    {
        if (entries.Count == 0) return [];
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var uris = new List<AndroidUri>(entries.Count);
            var validEntries = new List<MobilePhotoEntry>(entries.Count);
            try
            {
                foreach (var entry in entries)
                {
                    var parsed = AndroidUri.Parse(entry.SourceUriOrPath);
                    if (parsed is null) continue;
                    uris.Add(parsed);
                    validEntries.Add(entry);
                }
                if (uris.Count == 0) return [];
                var approved = await MainActivity.Require().RequestMediaDeleteAsync(uris, ct).ConfigureAwait(false);
                return approved ? validEntries : [];
            }
            catch (System.OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"批量删除系统相册原片失败 {ex.GetType().Name}");
                return [];
            }
            finally
            {
                foreach (var uri in uris) uri.Dispose();
            }
        }

        return await Task.Run(() =>
        {
            var deleted = new List<MobilePhotoEntry>(entries.Count);
            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var uri = AndroidUri.Parse(entry.SourceUriOrPath);
                    if (uri is not null && Resolver.Delete(uri, null, null) > 0)
                        deleted.Add(entry);
                }
                catch (Exception ex) when (ex is not System.OperationCanceledException)
                {
                    Console.Error.WriteLine($"删除系统相册原片失败 {ex.GetType().Name}");
                }
            }
            return deleted;
        }, ct).ConfigureAwait(false);
    }

    private static bool IsMediaStoreUri(AndroidUri uri) =>
        string.Equals(uri.Authority, MediaStore.Authority, StringComparison.OrdinalIgnoreCase);

    public Task ReleaseFolderAccessAsync(string rootUriOrPath, CancellationToken ct = default) => Task.Run(() =>
    {
        ct.ThrowIfCancellationRequested();
        if (!IsContent(rootUriOrPath)) return;
        using var uri = AndroidUri.Parse(rootUriOrPath)!;
        var grant = Resolver.PersistedUriPermissions.FirstOrDefault(item => uri.Equals(item.Uri));
        if (grant is null) return;
        var flags = (grant.IsReadPermission ? ActivityFlags.GrantReadUriPermission : 0) |
            (grant.IsWritePermission ? ActivityFlags.GrantWriteUriPermission : 0);
        if (flags != 0) Resolver.ReleasePersistableUriPermission(uri, flags);
        NotifyVolumesChanged();
    }, ct);

    internal static AndroidUri TreeDocument(AndroidUri tree) =>
        DocumentsContract.BuildDocumentUriUsingTree(tree, DocumentsContract.GetTreeDocumentId(tree)) ??
        throw new IOException("无法解析所选目录。");

    internal static string TreeDisplayName(AndroidUri tree)
    {
        using var document = TreeDocument(tree);
        return ReadDisplayName(document) ?? DocumentsContract.GetTreeDocumentId(tree) ?? "文件夹";
    }

    private static string? ReadDisplayName(AndroidUri uri)
    {
        try
        {
            using var cursor = Resolver.Query(uri, [IOpenableColumns.DisplayName], null, null, null);
            return cursor?.MoveToFirst() == true ? cursor.GetString(0) : null;
        }
        catch (Java.Lang.Exception) { return null; }
    }

    private static MobileStorageVolume DescribeTree(AndroidUri tree, StorageVolume? volume, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var id = GetVolumeId(tree);
        var removable = id is not null && !id.Equals("primary", StringComparison.OrdinalIgnoreCase);
        var kind = removable ? GetKind(volume, id!) : id is null ? MobileStorageVolumeKind.DocumentTree : MobileStorageVolumeKind.Internal;
        using var document = TreeDocument(tree);
        var name = (volume is null || IsMounted(volume)) ? ReadDisplayName(document) : null;
        var root = tree.ToString()!;
        var grant = Resolver.PersistedUriPermissions.FirstOrDefault(item => tree.Equals(item.Uri));
        return new(id ?? root, name ?? volume?.GetDescription(Context) ?? DocumentsContract.GetTreeDocumentId(tree) ?? root,
            root, kind, removable, removable || grant?.IsWritePermission != true, name is not null);
    }

    private static bool IsContent(string location) => location.StartsWith("content://", StringComparison.OrdinalIgnoreCase);
    private static IEnumerable<StorageVolume> RemovableVolumes() =>
        (Context.GetSystemService(Context.StorageService) as StorageManager)?.StorageVolumes.Where(volume => volume.IsRemovable) ?? [];
    private static string VolumeId(StorageVolume volume) => volume.Uuid ?? volume.GetDescription(Context) ?? volume.ToString() ?? "external";
    private static bool IsMounted(StorageVolume volume) => volume.State is "mounted" or "mounted_ro";
    private static StorageVolume? FindVolume(AndroidUri tree) => GetVolumeId(tree) is { } id
        ? RemovableVolumes().FirstOrDefault(volume => VolumeId(volume).Equals(id, StringComparison.OrdinalIgnoreCase)) : null;

    private static string? GetVolumeId(AndroidUri uri)
    {
        if (uri.Authority != ExternalAuthority) return null;
        var id = DocumentsContract.IsTreeUri(uri) ? DocumentsContract.GetTreeDocumentId(uri)
            : DocumentsContract.IsDocumentUri(Context, uri) ? DocumentsContract.GetDocumentId(uri) : null;
        return id?.Split(':', 2)[0];
    }

    private static MobileStorageVolumeKind GetKind(StorageVolume? volume, string id)
    {
        // StorageVolume does not expose the transport type. Use the provider volume ID and the system's display name.
        var label = id + " " + volume?.GetDescription(Context);
        if (OperatingSystem.IsAndroidVersionAtLeast(30)) label += " " + volume?.Directory?.AbsolutePath;
        return label.Contains("usb", StringComparison.OrdinalIgnoreCase) || label.Contains("U盘", StringComparison.OrdinalIgnoreCase)
            ? MobileStorageVolumeKind.UsbExternal : MobileStorageVolumeKind.SdCard;
    }
}
