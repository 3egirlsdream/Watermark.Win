using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal enum SaveScope { Checked, Accepted, Favorite, OneStar, TwoStars, ThreeStars, FourStars, FiveStars }
internal enum SaveLayout { Flat, TakenDate, Folders }
internal enum SaveConflict { Smart, Skip, Rename, Overwrite }
internal sealed record CullPhoto(GalleryFile File, PhotoNotes Notes, bool Checked)
{
    internal bool Matches(SaveScope scope) => scope switch
    {
        SaveScope.Checked => Checked,
        SaveScope.Accepted => Notes.Pick == PhotoPick.Accepted,
        SaveScope.Favorite => Notes.Favorite,
        _ => Notes.Rating >= scope - SaveScope.OneStar + 1
    };
}
internal sealed record SaveSettings(string Destination, SaveLayout Layout, SaveConflict Conflict, string? GalleryName);
internal sealed record SavedPhoto(string Path, PhotoNotes Notes);
internal sealed record SaveProgress(int Completed, int Total, string Filename);
internal sealed record SaveResult(int Copied, int Skipped, int Failed, bool Canceled, SavedPhoto[] Photos);

internal sealed class ExternalPhotoSave(GalleryMetadataIndex metadata, Func<string, Stream>? openSource = null)
{
    internal static string ValidateDestination(string directory, IEnumerable<ExternalStorageVolume> volumes)
    {
        if (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory)) throw new IOException("请选择已有的本地目标目录。");
        directory = LocalPath(directory);
        RequireLocal(directory, volumes.Select(v => LocalPath(v.Root)));
        ExternalGallery.RequirePhysicalPath(directory);
        return directory;
    }

    private static string LocalPath(string path)
    {
        path = Path.GetFullPath(path);
        // System temp directories on macOS have both a public and a /private spelling.
        if (OperatingSystem.IsMacOS())
            foreach (var alias in new[] { "/var", "/tmp" })
                if (ExternalGallery.Contains(alias, path) && new DirectoryInfo(alias).ResolveLinkTarget(true) is { } resolved)
                    return Path.GetFullPath(Path.GetRelativePath(alias, path), resolved.FullName);
        return path;
    }

    private static void RequireLocal(string path, IEnumerable<string> protectedRoots)
    {
        if (protectedRoots.Any(root => ExternalGallery.Contains(root, path)))
            throw new IOException("请选择电脑上的目录，外置存储仅供读取。");
    }

    internal async Task<SaveResult> CopyAsync(ExternalGallery source, IReadOnlyList<CullPhoto> photos, SaveSettings settings,
        IReadOnlyList<ExternalStorageVolume> volumes, IProgress<SaveProgress>? progress, CancellationToken token)
    {
        var destination = ValidateDestination(settings.Destination, volumes.Append(source.Volume));
        var protectedRoots = volumes.Append(source.Volume).Select(v => LocalPath(v.Root)).Distinct(PhotoGalleryCatalog.Paths).ToArray();
        var saved = new Dictionary<string, SavedPhoto>(PhotoGalleryCatalog.Paths);
        int copied = 0, skipped = 0, failed = 0;
        foreach (var photo in photos)
        {
            if (token.IsCancellationRequested) break;
            var file = photo.File;
            var name = Path.GetFileName(file.Path);
            string? temporary = null;
            try
            {
                progress?.Report(new(copied + skipped + failed, photos.Count, name));
                if (!source.ContainsPath(file.Path)) throw new IOException("源文件不在外置图库范围内。");
                var relative = ExternalGallery.Relative(source.RelativeBase, file.Path);
                ExternalGallery.RequirePhysicalPath(file.Path, source.Volume.Root);
                var info = new FileInfo(file.Path);
                if (info.Length != file.Length || info.LastWriteTimeUtc.Ticks != file.Modified)
                    throw new IOException("源文件已变更，请刷新图库。");
                var folder = settings.Layout switch
                {
                    SaveLayout.Folders => Path.GetDirectoryName(ExternalGallery.Resolve(destination, relative))!,
                    SaveLayout.TakenDate => Path.Combine(destination, (metadata.Read(file, token).Photo.DateTimeOriginal
                        ?? new DateTimeOffset(info.LastWriteTime)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
                    _ => destination
                };
                RequireLocal(folder, protectedRoots);
                ExternalGallery.RequirePhysicalPath(folder);
                Directory.CreateDirectory(folder);
                var target = Path.Combine(folder, name);
                ExternalGallery.RequirePhysicalPath(target);
                if (File.Exists(target) && (settings.Conflict == SaveConflict.Skip ||
                    settings.Conflict == SaveConflict.Smart && new FileInfo(target).Length == file.Length))
                {
                    skipped++;
                    if (settings.Conflict == SaveConflict.Smart) saved.TryAdd(target, new(target, photo.Notes));
                    continue;
                }

                var candidate = Path.Combine(folder, $".wm-{Guid.NewGuid():N}.tmp");
                await using (var input = openSource?.Invoke(file.Path) ?? new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
                await using (var output = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                {
                    temporary = candidate;
                    await input.CopyToAsync(output, token).ConfigureAwait(false);
                    if (output.Length != file.Length) throw new EndOfStreamException("源文件读取不完整。");
                    output.Flush(flushToDisk: true);
                }
                for (var suffix = 1; ; suffix++)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        File.Move(candidate, target, settings.Conflict == SaveConflict.Overwrite);
                        temporary = null;
                        saved[target] = new(target, photo.Notes);
                        copied++;
                        break;
                    }
                    catch (IOException) when (File.Exists(target) && settings.Conflict != SaveConflict.Overwrite)
                    {
                        ExternalGallery.RequirePhysicalPath(target);
                        if (settings.Conflict == SaveConflict.Skip ||
                            settings.Conflict == SaveConflict.Smart && new FileInfo(target).Length == file.Length)
                        {
                            if (settings.Conflict == SaveConflict.Smart) saved.TryAdd(target, new(target, photo.Notes));
                            skipped++;
                            break;
                        }
                        target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)}_{suffix}{Path.GetExtension(name)}");
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed++; }
            finally
            {
                if (temporary is not null) File.Delete(temporary);
                progress?.Report(new(copied + skipped + failed, photos.Count, name));
            }
        }
        return new(copied, skipped, failed, token.IsCancellationRequested, saved.Values.ToArray());
    }
}
