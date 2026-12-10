using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Foundation;
using PhotosUI;
using UIKit;
using UniformTypeIdentifiers;
using Watermark.MobileUI;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Mobile;

internal sealed class IOSGalleryStorageService : IMobileGalleryStorageService, IWMPhotoPicker
{
    private const string BookmarkPrefix = "ios-bookmark://";
    private const string GalleryPrefix = "ios-gallery://";
    private readonly IOSPlatformServices platform;
    private readonly MobileStagingCache cache;
    private readonly string bookmarkDirectory;
    private readonly MobileAtomicJsonStore<MobilePersistedVolume[]> volumes;
    private static string TemporaryRoot => Path.Combine(Path.GetTempPath(), "litograph-native-transfers");

    public IOSGalleryStorageService(IOSPlatformServices platform, MobileStagingCache cache)
    {
        this.platform = platform;
        this.cache = cache;
        bookmarkDirectory = Path.Combine(Global.AppPath.BasePath, "gallery-bookmarks");
        volumes = new(Path.Combine(bookmarkDirectory, "volumes.json"), MobileJsonContext.Default.MobilePersistedVolumeArray, () => []);
    }

    public event Action? VolumesChanged;
    internal void NotifyVolumesChanged() => VolumesChanged?.Invoke();

    public async Task<IReadOnlyList<MobileStorageVolume>> GetExternalVolumesAsync(CancellationToken ct = default)
    {
        var saved = await volumes.ReadAsync(ct).ConfigureAwait(false);
        return await Task.Run<IReadOnlyList<MobileStorageVolume>>(() =>
        {
            var result = new List<MobileStorageVolume>(saved.Length);
            foreach (var item in saved)
            {
                ct.ThrowIfCancellationRequested();
                if (!item.IsRemovable && !item.IsReadOnly) continue;
                var online = false;
                try
                {
                    using var scope = OpenBookmark(item.Id);
                    online = scope.Url.Path is { } path && Directory.Exists(path);
                }
                catch (IOException) { }
                catch (NSErrorException) { }
                catch (UnauthorizedAccessException) { }
                result.Add(new(item.Id, item.DisplayName, item.RootUriOrPath, item.Kind, item.IsRemovable, item.IsReadOnly, online));
            }
            return result;
        }, ct).ConfigureAwait(false);
    }

    public Task<MobileStorageVolume?> PickFolderAsync(bool preferExternal, CancellationToken ct = default) => platform.Run<MobileStorageVolume?>(async token =>
    {
        using var picker = new UIDocumentPickerViewController([UTTypes.Folder], asCopy: false);
        ScopedFolder.Access? initial = null;
        if (preferExternal && (await GetExternalVolumesAsync(token)).FirstOrDefault(volume => volume.IsOnline) is { } external)
        {
            initial = OpenBookmark(external.Id);
            picker.DirectoryUrl = initial.Url;
        }
        using (initial)
        {
            var urls = await platform.PickDocumentsAsync(picker, token);
            try
            {
                if (urls.FirstOrDefault() is not { } url) return null;
                var folder = ScopedFolder.FromUrl(url);
                var path = url.Path ?? throw new IOException("所选目录没有文件地址。");
                using var scope = folder.Open();
                var removable = IsRemovable(scope.Url);
                var legacyId = FolderId(path);
                var identity = removable && scope.Url.TryGetResource(NSUrl.VolumeUUIDStringKey, out var value) &&
                    value is NSString uuid && scope.Url.TryGetResource(NSUrl.VolumeURLKey, out var rootResource) &&
                    rootResource is NSUrl { Path: { } volumePath }
                    ? FolderId($"{uuid}/{Path.GetRelativePath(volumePath, path)}") : legacyId;
                var id = File.Exists(BookmarkPath(legacyId)) ? legacyId : identity;
                var isPrivate = IsPrivatePath(path);
                var kind = removable ? MobileStorageVolumeKind.UsbExternal
                    : isPrivate ? MobileStorageVolumeKind.Internal : MobileStorageVolumeKind.DocumentTree;
                var root = BookmarkPrefix + id;
                var data = folder.Bookmark;
                var staged = await MobileFileTransfers.CopyAtomicallyAsync(_ => Task.FromResult<Stream>(new MemoryStream(data, writable: false)),
                    bookmarkDirectory, id + "." + Guid.NewGuid().ToString("N"), data.Length, token);
                try { File.Move(staged, BookmarkPath(id), overwrite: true); }
                finally { File.Delete(staged); }
                var persisted = new MobilePersistedVolume(id, folder.DisplayName, root, kind, removable, !isPrivate || removable);
                await volumes.UpdateAsync(items => [.. items.Where(item => item.Id != id), persisted], token);
                NotifyVolumesChanged();
                return new(id, folder.DisplayName, root, kind, removable, persisted.IsReadOnly, true);
            }
            finally { foreach (var url in urls) url.Dispose(); }
        }
    }, ct);

    private static string FolderId(string key) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));

    private static bool IsRemovable(NSUrl url)
    {
        return url.TryGetResource(NSUrl.VolumeIsRemovableKey, out var value) &&
            value is NSNumber { BoolValue: true };
    }

    public IAsyncEnumerable<IReadOnlyList<MobilePhotoEntry>> ScanFolderAsync(MobileStorageVolume folder, CancellationToken ct = default)
        => MobileFileTransfers.BatchAsync(token => Scan(folder, token), ct);

    private IEnumerable<MobilePhotoEntry> Scan(MobileStorageVolume folder, CancellationToken ct)
    {
        if (!folder.RootUriOrPath.StartsWith(BookmarkPrefix, StringComparison.Ordinal))
        {
            foreach (var entry in MobileFileTransfers.ScanLocal(folder.RootUriOrPath, folder, ct)) yield return entry;
            yield break;
        }
        var id = folder.RootUriOrPath[BookmarkPrefix.Length..];
        using var scope = OpenBookmark(id);
        var root = scope.Url.Path ?? throw new IOException("目录暂时不可访问。");
        foreach (var entry in MobileFileTransfers.ScanLocal(root, folder, ct,
            file => GalleryPrefix + id + "/" + Uri.EscapeDataString(Path.GetRelativePath(root, file.FullName))))
            yield return entry;
    }

    public Task<Stream> OpenReadAsync(MobilePhotoEntry entry, CancellationToken ct = default) =>
        IOSSystemPhotoLibrary.IsPhotoLibraryUri(entry.SourceUriOrPath)
            ? IOSSystemPhotoLibrary.OpenAssetAsync(entry.SourceUriOrPath, ct)
            : Task.Run<Stream>(() =>
    {
        ct.ThrowIfCancellationRequested();
        if (!entry.SourceUriOrPath.StartsWith(GalleryPrefix, StringComparison.Ordinal)) return File.OpenRead(entry.SourceUriOrPath);
        var (scope, file) = OpenGalleryFile(entry.SourceUriOrPath);
        using (file)
        {
            try
            {
                return CoordinateRead(file, readable => new ScopedPhotoStream(readable, scope), ct);
            }
            catch { scope.Dispose(); throw; }
        }
    }, ct);

    public Task<string> MaterializeLocalReadOnlyPathAsync(MobilePhotoEntry entry, CancellationToken ct = default) =>
        cache.GetOrStageAsync(entry, token => OpenReadAsync(entry, token), ct);

    public Task<MobileLocalPhotoLease> AcquireLocalReadOnlyPathAsync(MobilePhotoEntry entry, CancellationToken ct = default) =>
        cache.AcquireReadOnlyPathAsync(entry, token => OpenReadAsync(entry, token), ct);

    public Task<string> CopyToLocalDirectoryAsync(MobilePhotoEntry entry, string localTargetDir, string fileName, CancellationToken ct = default) =>
        MobileFileTransfers.CopyAtomicallyAsync(token => OpenReadAsync(entry, token), localTargetDir, fileName, entry.FileSize, ct);

    public Task<string> CopyToLocalDirectoryAsync(MobilePhotoEntry entry, string localTargetDir, string fileName,
        IProgress<long> progress, CancellationToken ct = default) =>
        MobileFileTransfers.CopyAtomicallyAsync(token => OpenReadAsync(entry, token), localTargetDir, fileName, entry.FileSize, ct, progress);

    public Task<bool> DeleteOriginalAsync(MobilePhotoEntry entry, CancellationToken ct = default)
    {
        if (entry.IsExternal) throw new InvalidOperationException("外置存储为只读模式，禁止删除原片。");
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            if (entry.SourceUriOrPath.StartsWith(GalleryPrefix, StringComparison.Ordinal))
            {
                var (scope, file) = OpenGalleryFile(entry.SourceUriOrPath);
                using (scope)
                using (file)
                    return DeletePrivateFile(file.Path ?? throw new IOException("原片暂时不可访问。"));
            }
            return DeletePrivateFile(entry.SourceUriOrPath);
        }, ct);
    }

    private static bool DeletePrivateFile(string path)
    {
        if (!IsPrivatePath(path)) throw new InvalidOperationException("外置存储为只读模式，禁止删除原片。");
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    public async Task ReleaseFolderAccessAsync(string rootUriOrPath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!rootUriOrPath.StartsWith(BookmarkPrefix, StringComparison.Ordinal)) return;
        var id = rootUriOrPath[BookmarkPrefix.Length..];
        var path = BookmarkPath(id);
        await volumes.UpdateAsync(items => [.. items.Where(item => item.Id != id)], ct).ConfigureAwait(false);
        File.Delete(path);
        NotifyVolumesChanged();
    }

    private ScopedFolder.Access OpenBookmark(string id) => ScopedFolder.Open(File.ReadAllBytes(BookmarkPath(id)));

    private string BookmarkPath(string id)
    {
        if (id.Length != 32 || id.Any(character => !char.IsAsciiHexDigit(character)))
            throw new InvalidDataException("目录书签标识无效。");
        return Path.Combine(bookmarkDirectory, id + ".bookmark");
    }

    private (ScopedFolder.Access Scope, NSUrl File) OpenGalleryFile(string locator)
    {
        var value = locator[GalleryPrefix.Length..];
        var separator = value.IndexOf('/');
        if (separator < 0) throw new InvalidDataException("原片地址无效。");
        var scope = OpenBookmark(value[..separator]);
        try
        {
            var root = scope.Url.Path ?? throw new IOException("目录暂时不可访问。");
            var absolute = Path.GetFullPath(Path.Combine(root, Uri.UnescapeDataString(value[(separator + 1)..])));
            if (!IsChildPath(root, absolute)) throw new InvalidDataException("原片地址不在所选目录中。");
            return (scope, NSUrl.FromFilename(absolute));
        }
        catch { scope.Dispose(); throw; }
    }

    internal static bool IsPrivatePath(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
        return IsChildPath(Path.GetDirectoryName(home) ?? home, path);
    }

    private static bool IsChildPath(string root, string path) =>
        Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar,
            StringComparison.Ordinal);

    private static T CoordinateRead<T>(NSUrl url, Func<string, T> read, CancellationToken ct)
    {
        using var coordinator = new NSFileCoordinator();
        using var cancel = ct.Register(coordinator.Cancel);
        Exception? failure = null;
        T? result = default;
        coordinator.CoordinateRead(url, NSFileCoordinatorReadingOptions.WithoutChanges, out var error, readable =>
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                result = read(readable.Path ?? throw new IOException("照片没有可读取的文件位置。"));
            }
            catch (Exception ex) { failure = ex; }
        });
        if (error is not null)
        {
            if (result is IDisposable resource) resource.Dispose();
            throw new NSErrorException(error);
        }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        return result ?? throw new IOException("照片提供方没有返回原始文件。");
    }

    private sealed class ScopedPhotoStream(string path, ScopedFolder.Access scope)
        : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.Asynchronous)
    {
        protected override void Dispose(bool disposing)
        {
            try { base.Dispose(disposing); }
            finally { if (disposing) scope.Dispose(); }
        }
        public override async ValueTask DisposeAsync()
        {
            try { await base.DisposeAsync().ConfigureAwait(false); }
            finally { scope.Dispose(); }
        }
    }


    public Task<IReadOnlyList<IWMPhotoImportSource>> PickPhotosAsync(bool allowMultiple, bool includeRawFiles, CancellationToken ct = default)
        => platform.Run(token => includeRawFiles ? PickFilesAsync(allowMultiple, token) : PickLibraryAsync(allowMultiple, false, token), ct);

    public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken cancellationToken = default,
        WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker)
        => platform.Run(token => presentation == WMPhotoPickerPresentation.FullScreenGallery
            ? PickLibraryAsync(true, true, token) : PickFilesAsync(true, token), cancellationToken);

    private async Task<IReadOnlyList<IWMPhotoImportSource>> PickFilesAsync(bool allowMultiple, CancellationToken token)
    {
        using var picker = new UIDocumentPickerViewController([UTTypes.Image, UTTypes.RawImage], asCopy: false) { AllowsMultipleSelection = allowMultiple };
        var urls = await platform.PickDocumentsAsync(picker, token); var sources = new List<IWMPhotoImportSource>();
        try
        {
            foreach (var url in urls)
            {
                token.ThrowIfCancellationRequested(); var access = url.StartAccessingSecurityScopedResource();
                try
                {
                    var name = url.LastPathComponent ?? "photo";
                    if (!MobilePhotoExtensions.IsSupportedPhotoName(name)) continue; var staged = MobileTemporaryFile.Create(TemporaryRoot, name);
                    try
                    {
                        await Task.Run(() =>
                        {
                            using var coordinator = new NSFileCoordinator(); Exception? failure = null;
                            using var cancel = token.Register(coordinator.Cancel);
                            coordinator.CoordinateRead(url, NSFileCoordinatorReadingOptions.WithoutChanges, out var error, readable =>
                            {
                                try { CopyProviderFile(readable.Path ?? throw new IOException("照片没有可读取的文件位置。"), staged.Path, token); }
                                catch (Exception ex) { failure = ex; } // Managed exceptions must never escape an Objective-C coordination callback.
                            });
                            if (error is not null) throw new NSErrorException(error);
                            if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                            token.ThrowIfCancellationRequested();
                        });
                        sources.Add(staged.AsPhotoSource());
                    }
                    catch { await staged.DisposeAsync(); throw; }
                }
                finally { if (access) url.StopAccessingSecurityScopedResource(); }
            }
            token.ThrowIfCancellationRequested(); return sources;
        }
        catch { foreach (var source in sources) await source.DisposeAsync(); throw; }
        finally { foreach (var url in urls) url.Dispose(); }
    }

    private async Task<IReadOnlyList<IWMPhotoImportSource>> PickLibraryAsync(bool allowMultiple, bool includeRaw, CancellationToken token)
    {
        using var configuration = new PHPickerConfiguration { Filter = PHPickerFilter.ImagesFilter, SelectionLimit = allowMultiple ? 0 : 1,
            PreferredAssetRepresentationMode = includeRaw ? PHPickerConfigurationAssetRepresentationMode.Current
                : PHPickerConfigurationAssetRepresentationMode.Compatible };
        if (OperatingSystem.IsIOSVersionAtLeast(15)) configuration.Selection = PHPickerConfigurationSelection.Ordered;
        using var picker = new PHPickerViewController(configuration) { ModalPresentationStyle = UIModalPresentationStyle.FullScreen };
        var completion = new TaskCompletionSource<PHPickerResult[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var callbacks = new PhotoCallbacks(completion); picker.Delegate = callbacks;
        var selected = await platform.PresentAsync(picker, completion.Task, token); var sources = new List<IWMPhotoImportSource>();
        try
        {
            foreach (var result in selected)
            {
                token.ThrowIfCancellationRequested(); var provider = result.ItemProvider;
                bool Conforms(string identifier, UTType category) { using var value = UTType.CreateFromIdentifier(identifier); return value?.ConformsTo(category) == true; }
                var type = (includeRaw
                    ? provider.RegisteredTypeIdentifiers.FirstOrDefault(identifier => Conforms(identifier, UTTypes.RawImage))
                    : null) ?? provider.RegisteredTypeIdentifiers.FirstOrDefault(identifier =>
                        Conforms(identifier, UTTypes.Image) && !Conforms(identifier, UTTypes.RawImage)) ?? UTTypes.Image.Identifier;
                var loaded = new TaskCompletionSource<IWMPhotoImportSource>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var progress = provider.LoadFileRepresentation(type, (url, error) =>
                {
                    MobileTemporaryFile? staged = null;
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        if (error is not null) throw new NSErrorException(error);
                        if (url?.Path is not { } file) throw new IOException("照片提供方没有返回原始文件。");
                        var name = provider.SuggestedName ?? Path.GetFileName(file);
                        if (string.IsNullOrEmpty(Path.GetExtension(name)))
                        {
                            using var fileType = UTType.CreateFromIdentifier(type);
                            name += fileType?.PreferredFilenameExtension is { Length: > 0 } extension ? "." + extension : Path.GetExtension(file);
                        }
                        staged = MobileTemporaryFile.Create(TemporaryRoot, name);
                        // NSItemProvider's URL is valid only for this callback. Preserve the exact file before returning.
                        CopyProviderFile(file, staged.Path, token); token.ThrowIfCancellationRequested();
                        if (!loaded.TrySetResult(staged.AsPhotoSource())) staged.DisposeAsync().GetAwaiter().GetResult();
                    }
                    catch (Exception ex) { staged?.DisposeAsync().GetAwaiter().GetResult(); loaded.TrySetException(ex); }
                });
                using var cancel = token.Register(progress.Cancel);
                // Drain the real provider callback, including cancellation, before releasing its delegate or staging lease.
                var source = await loaded.Task;
                if (includeRaw || !MobilePhotoExtensions.IsRawExtension(source.DisplayName)) sources.Add(source);
                else await source.DisposeAsync();
            }
            token.ThrowIfCancellationRequested(); return sources;
        }
        catch { foreach (var source in sources) await source.DisposeAsync(); throw; }
        finally { foreach (var result in selected) result.Dispose(); }
    }

    private static void CopyProviderFile(string source, string destination, CancellationToken token)
    {
        using var input = File.OpenRead(source); using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[128 * 1024]; int count;
        while ((count = input.Read(buffer)) > 0) { token.ThrowIfCancellationRequested(); output.Write(buffer, 0, count); }
        token.ThrowIfCancellationRequested(); output.Flush();
    }

    private sealed class PhotoCallbacks(TaskCompletionSource<PHPickerResult[]> completion) : PHPickerViewControllerDelegate
    { public override void DidFinishPicking(PHPickerViewController picker, PHPickerResult[] results) => completion.TrySetResult(results); }
}
