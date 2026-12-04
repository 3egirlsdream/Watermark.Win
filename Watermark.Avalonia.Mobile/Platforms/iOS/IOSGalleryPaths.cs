using System.Text.Json;
using Watermark.MobileUI.Serialization;

namespace Watermark.Avalonia.Mobile;

internal static class IOSGalleryPaths
{
    internal static async Task RestoreAfterContainerMoveAsync(string root, CancellationToken ct)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
        if (!Path.IsPathFullyQualified(documents)) return;
        documents = Path.TrimEndingDirectorySeparator(Path.GetFullPath(documents));
        var container = Path.GetDirectoryName(documents);
        if (container is null || Path.GetDirectoryName(container) is not { } containers ||
            !Guid.TryParseExact(Path.GetFileName(container), "D", out _) ||
            !root.StartsWith(container + "/", StringComparison.Ordinal)) return;

        var containersPrefix = containers + "/";
        var rootPrefix = root + "/";
        var previousRootSuffix = rootPrefix[container.Length..];
        var candidates = new Dictionary<string, string?>(StringComparer.Ordinal);

        string? FindCandidate(string path)
        {
            if (path.StartsWith(rootPrefix, StringComparison.Ordinal) ||
                !path.StartsWith(containersPrefix, StringComparison.Ordinal)) return null;

            var containerEnd = path.IndexOf('/', containersPrefix.Length);
            if (containerEnd < 0 ||
                !Guid.TryParseExact(path.AsSpan(containersPrefix.Length, containerEnd - containersPrefix.Length), "D", out _) ||
                !path.AsSpan(containerEnd).StartsWith(previousRootSuffix, StringComparison.Ordinal)) return null;

            var relative = path[(containerEnd + previousRootSuffix.Length)..];
            if ((!relative.StartsWith("Imports/", StringComparison.Ordinal) &&
                 !relative.StartsWith("ImportedFromExternal/", StringComparison.Ordinal)) ||
                relative.EndsWith('/') || relative.Contains('\0')) return null;

            var restored = Path.Combine(root, relative);
            return restored == Path.GetFullPath(restored) ? restored : null;
        }

        string RestorePath(string path, bool allowMissing = false)
        {
            if (!candidates.TryGetValue(path, out var candidate))
                candidates.Add(path, candidate = FindCandidate(path));
            return candidate is not null && (allowMissing || File.Exists(candidate)) ? candidate : path;
        }

        string RestoreEntryId(string id, bool allowMissing = false) => id.StartsWith("file:", StringComparison.Ordinal)
            ? "file:" + RestorePath(id[5..], allowMissing)
            : id;

        try
        {
            // Keep the per-photo keys in step with the paths used to generate local entry IDs.
            var browserPath = Path.Combine(root, "mobile-browser-state.json");
            if (File.Exists(browserPath))
            {
                var browser = new MobileAtomicJsonStore<MobilePhotoBrowserStateRecord>(browserPath,
                    MobileJsonContext.Default.MobilePhotoBrowserStateRecord, () => throw new FileNotFoundException());
                var state = await browser.ReadAsync(ct).ConfigureAwait(false);
                var relocated = state.Notes.Keys.Select(key => (Old: key, New: RestoreEntryId(key)))
                    .Where(pair => pair.Old != pair.New).ToArray();
                if (relocated.Length > 0)
                {
                    await browser.UpdateAsync(current =>
                    {
                        foreach (var (oldKey, newKey) in relocated)
                            if (current.Notes.Remove(oldKey, out var note)) current.Notes.TryAdd(newKey, note);
                        return current;
                    }, ct).ConfigureAwait(false);
                }
            }

            var catalogPath = Path.Combine(root, "mobile-galleries.json");
            if (!File.Exists(catalogPath)) return;
            var catalog = new MobileAtomicJsonStore<MobileGalleryRecord[]>(catalogPath,
                MobileJsonContext.Default.MobileGalleryRecordArray, () => []);
            var galleries = await catalog.ReadAsync(ct).ConfigureAwait(false);
            if (galleries.Any(gallery => gallery.ImportedFiles.Any(path => RestorePath(path) != path) ||
                    gallery.ExcludedEntryIds.Any(id => RestoreEntryId(id, allowMissing: true) != id)))
            {
                await catalog.UpdateAsync(current => current.Select(gallery => gallery with
                {
                    ImportedFiles = gallery.ImportedFiles.Select(path => RestorePath(path)).Distinct(StringComparer.Ordinal).ToArray(),
                    // Removing a private import can delete the file while retaining its exclusion key.
                    ExcludedEntryIds = gallery.ExcludedEntryIds.Select(id => RestoreEntryId(id, allowMissing: true))
                        .Distinct(StringComparer.Ordinal).ToArray()
                }).ToArray(), ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine("恢复 iOS 图库路径失败 " + ex.GetType().Name);
        }
    }
}
