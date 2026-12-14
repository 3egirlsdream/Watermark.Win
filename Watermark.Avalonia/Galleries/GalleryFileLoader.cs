using System.Diagnostics;
using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed record GalleryFile(string Path, long Length, long Modified, string? SourceFolder, bool Imported, long Created = 0)
{
    public DesktopAssetRow Row { get; } = new(Path, System.IO.Path.GetFileName(Path), false, $"{Path}|{Length}|{Modified}",
        SourceFolder: SourceFolder, Imported: Imported, Facts: new(Bytes: Length, Created: Created, Modified: Modified));
}
internal sealed record GallerySnapshot(GalleryFile[] Files, string[] Unavailable, bool IsFinal);

internal static class GalleryFileLoader
{
    internal const FileAttributes SkippedAttributes = FileAttributes.Hidden | FileAttributes.System;
    private static readonly HashSet<string> Extensions = NativePhotoPicker.Photos.Patterns!
        .Select(pattern => pattern.TrimStart('*')).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static bool SystemEntry(ReadOnlySpan<char> name) => name.StartsWith(".") ||
        name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase);

    internal static bool IsPhoto(string path) => Extensions.Contains(Path.GetExtension(path));

    // FKFinder's producer/consumer contract: one queued snapshot, cancellable worker,
    // 256-entry batches and no more than one intermediate publication per 100 ms.
    public static IAsyncEnumerable<GallerySnapshot> LoadAsync(PhotoGallery gallery, CancellationToken cancellation = default,
        bool publishIntermediate = true) =>
        gallery.External is { } external ? LoadAsync([], external.Roots, external.ResolveExcludedPaths(gallery.Excluded), false, publishIntermediate, cancellation, external.Volume.Root)
            : LoadAsync(gallery.Files, gallery.Folders, gallery.Excluded, true, publishIntermediate, cancellation);

    public static IAsyncEnumerable<GallerySnapshot> LoadMarkedFilesAsync(string[] paths, CancellationToken cancellation,
        bool publishIntermediate = true) => LoadAsync(paths, [], [], false, publishIntermediate, cancellation);

    /// <summary>Lazily samples up to <paramref name="limit"/> photo files for overview folder previews without scanning full directories.</summary>
    public static GalleryFile[] SamplePreviewFiles(PhotoGallery gallery, int limit, bool offline, CancellationToken cancellation = default)
    {
        if (limit <= 0 || cancellation.IsCancellationRequested) return [];
        var results = new List<GalleryFile>(limit);
        var seen = new HashSet<string>(PhotoGalleryCatalog.Paths);

        if (gallery.External is { } external)
        {
            var externalExcluded = external.ResolveExcludedPaths(gallery.Excluded).ToHashSet(PhotoGalleryCatalog.Paths);
            if (external.Inventory.Length > 0)
            {
                foreach (var item in external.Inventory)
                {
                    if (cancellation.IsCancellationRequested || results.Count >= limit) break;
                    try
                    {
                        var fullPath = ExternalGallery.Resolve(external.RelativeBase, item.RelativePath);
                        if (!IsPhoto(fullPath) || externalExcluded.Contains(fullPath) || !seen.Add(fullPath)) continue;
                        if (!offline && !File.Exists(fullPath)) continue;
                        results.Add(new(fullPath, item.Length, item.Modified, Path.GetDirectoryName(fullPath), false, item.Created));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
                if (results.Count > 0 || offline) return results.ToArray();
            }
            if (offline) return [];
            EnumerateFolders(external.Roots, volumeRoot: external.Volume.Root, excluded: externalExcluded, seen, results, limit, cancellation);
            return results.ToArray();
        }

        var excluded = gallery.Excluded.ToHashSet(PhotoGalleryCatalog.Paths);
        foreach (var path in gallery.Files)
        {
            if (cancellation.IsCancellationRequested || results.Count >= limit) break;
            if (!IsPhoto(path) || excluded.Contains(path) || !seen.Add(path)) continue;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) continue;
                results.Add(new(info.FullName, info.Length, info.LastWriteTimeUtc.Ticks, null, true, info.CreationTimeUtc.Ticks));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        if (results.Count < limit && gallery.Folders.Length > 0)
            EnumerateFolders(gallery.Folders, volumeRoot: null, excluded, seen, results, limit, cancellation);

        return results.ToArray();
    }

    private static bool CanRecurse(ref FileSystemEntry e, bool isExternal)
    {
        if ((e.Attributes & SkippedAttributes) != 0 || SystemEntry(e.FileName)) return false;
        if ((e.Attributes & FileAttributes.ReparsePoint) == 0) return true;
        if (isExternal) return false;
        try { return new DirectoryInfo(e.ToFullPath()).LinkTarget is null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static void EnumerateFolders(string[] folders, string? volumeRoot, HashSet<string> excluded,
        HashSet<string> seen, List<GalleryFile> results, int limit, CancellationToken token)
    {
        var isExternal = volumeRoot is not null;
        foreach (var folder in folders)
        {
            if (token.IsCancellationRequested || results.Count >= limit) break;
            try
            {
                if (isExternal) ExternalGallery.RequirePhysicalPath(folder, volumeRoot);
                var entries = new FileSystemEnumerable<GalleryFile>(folder,
                    (ref FileSystemEntry e) => new(e.ToFullPath(), e.Length, e.LastWriteTimeUtc.UtcTicks, folder, false, e.CreationTimeUtc.UtcTicks),
                    new EnumerationOptions
                    {
                        IgnoreInaccessible = true,
                        RecurseSubdirectories = true,
                        AttributesToSkip = isExternal ? SkippedAttributes | FileAttributes.ReparsePoint : SkippedAttributes
                    })
                {
                    ShouldRecursePredicate = (ref FileSystemEntry e) =>
                        !token.IsCancellationRequested && CanRecurse(ref e, isExternal),
                    ShouldIncludePredicate = (ref FileSystemEntry e) =>
                        !token.IsCancellationRequested && !e.IsDirectory && !SystemEntry(e.FileName) && IsPhoto(e.FileName.ToString())
                };
                foreach (var file in entries)
                {
                    if (token.IsCancellationRequested || results.Count >= limit) break;
                    if (excluded.Contains(file.Path) || !seen.Add(file.Path)) continue;
                    results.Add(file);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async IAsyncEnumerable<GallerySnapshot> LoadAsync(string[] paths, string[] folders, string[] exclusions, bool imported,
        bool publishIntermediate,
        [EnumeratorCancellation] CancellationToken cancellation = default, string? volumeRoot = null)
    {
        var isExternal = volumeRoot is not null;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var token = lifetime.Token;
        var channel = Channel.CreateBounded<GallerySnapshot>(new BoundedChannelOptions(1)
            { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
        var worker = Task.Run(async () =>
        {
            try
            {
                var excluded = exclusions.ToHashSet(PhotoGalleryCatalog.Paths);
                var indices = new Dictionary<string, int>(PhotoGalleryCatalog.Paths);
                var files = new List<GalleryFile>();
                var unavailable = new List<string>();
                GalleryFile[]? publishedFiles = null;
                long published = 0;
                async ValueTask AddAsync(GalleryFile file)
                {
                    if (excluded.Contains(file.Path)) return;
                    if (indices.TryGetValue(file.Path, out var index))
                    {
                        var previous = files[index];
                        if (file.SourceFolder is null || previous.SourceFolder is not null) return;
                        files[index] = new(previous.Path, previous.Length, previous.Modified, file.SourceFolder, previous.Imported, previous.Created);
                    }
                    else
                    {
                        indices.Add(file.Path, files.Count);
                        files.Add(file);
                    }
                    publishedFiles = null;
                    if (!publishIntermediate || files.Count % 256 != 0 || Stopwatch.GetElapsedTime(published).TotalMilliseconds < 100) return;
                    publishedFiles = files.ToArray();
                    await channel.Writer.WriteAsync(new(publishedFiles, unavailable.ToArray(), IsFinal: false), token);
                    published = Stopwatch.GetTimestamp();
                }

                foreach (var path in paths)
                {
                    token.ThrowIfCancellationRequested();
                    if (!IsPhoto(path)) continue;
                    try
                    {
                        var info = new FileInfo(path);
                        await AddAsync(new(info.FullName, info.Length, info.LastWriteTimeUtc.Ticks, null, imported, info.CreationTimeUtc.Ticks));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unavailable.Add(path); }
                }

                foreach (var folder in folders)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (isExternal) ExternalGallery.RequirePhysicalPath(folder, volumeRoot);
                        else
                        {
                            using var probe = Directory.EnumerateFileSystemEntries(folder, "*",
                                new EnumerationOptions { IgnoreInaccessible = false }).GetEnumerator();
                            probe.MoveNext();
                        }
                        var entries = new FileSystemEnumerable<GalleryFile>(folder,
                            (ref FileSystemEntry e) => new(e.ToFullPath(), e.Length, e.LastWriteTimeUtc.UtcTicks, folder, false, e.CreationTimeUtc.UtcTicks),
                            new EnumerationOptions
                            {
                                IgnoreInaccessible = true,
                                RecurseSubdirectories = true,
                                AttributesToSkip = isExternal ? SkippedAttributes | FileAttributes.ReparsePoint : SkippedAttributes
                            })
                        {
                            ShouldRecursePredicate = (ref FileSystemEntry e) =>
                            {
                                token.ThrowIfCancellationRequested();
                                return CanRecurse(ref e, isExternal);
                            },
                            ShouldIncludePredicate = (ref FileSystemEntry e) =>
                            {
                                token.ThrowIfCancellationRequested();
                                return !e.IsDirectory && !SystemEntry(e.FileName) && IsPhoto(e.FileName.ToString());
                            }
                        };
                        foreach (var file in entries)
                        {
                            token.ThrowIfCancellationRequested();
                            await AddAsync(file);
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unavailable.Add(folder); }
                }

                await channel.Writer.WriteAsync(new(publishedFiles ?? files.ToArray(), unavailable.ToArray(), IsFinal: true), token);
                channel.Writer.TryComplete();
            }
            catch (Exception error) { channel.Writer.TryComplete(error); }
        });
        try
        {
            await foreach (var snapshot in channel.Reader.ReadAllAsync(token))
            {
                token.ThrowIfCancellationRequested();
                yield return snapshot;
            }
        }
        finally { lifetime.Cancel(); await worker.ConfigureAwait(false); }
    }
}
