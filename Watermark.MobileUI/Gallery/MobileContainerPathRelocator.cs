using Watermark.Shared.Storage;

namespace Watermark.MobileUI.Gallery;

/// <summary>
/// Relocates persisted local gallery file paths and photo note keys inside SQLite
/// after an iOS app sandbox container UUID changes across upgrades/reinstalls.
/// </summary>
public static class MobileContainerPathRelocator
{
    public static async Task RestoreAfterContainerMoveAsync(string root, string documentsDirectory, CancellationToken ct = default)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Path.IsPathFullyQualified(documentsDirectory)) return;
        var documents = Path.TrimEndingDirectorySeparator(Path.GetFullPath(documentsDirectory));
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

        // First ensure any legacy mobile JSON files are migrated into SQLite.
        var browserStore = new MobilePhotoBrowserStateStore(root);
        var galleryCatalog = new MobileGalleryCatalog(root);
        await browserStore.EnsureMigratedAsync(ct).ConfigureAwait(false);
        await galleryCatalog.EnsureMigratedAsync(ct).ConfigureAwait(false);

        var db = WMDatabaseRegistry.ForRoot(root);
        await db.WriteAsync((conn, tx, _) =>
        {
            WMPhotoBrowserRepository.RemapNoteKeys(conn, tx, WMPhotoBrowserRepository.MobileScope, key => RestoreEntryId(key));
            WMGalleryRepository.RemapScopePaths(
                conn,
                tx,
                WMGalleryRepository.MobileScope,
                path => RestorePath(path),
                id => RestoreEntryId(id, allowMissing: true));
            return Task.CompletedTask;
        }, ct).ConfigureAwait(false);
    }
}
