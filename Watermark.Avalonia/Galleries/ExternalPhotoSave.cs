using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Galleries;

internal enum SaveScopeMatchMode { Any, All }
internal enum SaveLayout { Flat, TakenDate, Folders }
internal enum SaveConflict { Smart, Skip, Rename, Overwrite }
internal sealed record CullPhoto(GalleryFile File, PhotoNotes Notes, bool Checked);

internal sealed record SaveScopeFilter
{
    public bool AllPhotos { get; init; }
    public bool Checked { get; init; }
    public bool Favorite { get; init; }
    public PhotoPick[] Picks { get; init; } = [];
    public int[] Ratings { get; init; } = [];
    public WMPhotoColorLabel[] Colors { get; init; } = [];
    public string[] Tags { get; init; } = [];
    public SaveScopeMatchMode MatchMode { get; init; } = SaveScopeMatchMode.Any;

    public bool IsEmpty => !AllPhotos && !Checked && !Favorite
        && Picks.Length == 0 && Ratings.Length == 0 && Colors.Length == 0 && Tags.Length == 0;

    public int ActiveGroupCount =>
        (Checked ? 1 : 0)
        + (Favorite ? 1 : 0)
        + (Picks.Length > 0 ? 1 : 0)
        + (Ratings.Length > 0 ? 1 : 0)
        + (Colors.Length > 0 ? 1 : 0)
        + (Tags.Length > 0 ? 1 : 0);

    public bool Matches(CullPhoto photo)
    {
        if (AllPhotos) return true;
        if (IsEmpty) return false;
        if (MatchMode == SaveScopeMatchMode.Any)
        {
            return (Checked && photo.Checked)
                || (Favorite && photo.Notes.Favorite)
                || (Picks.Length > 0 && Array.IndexOf(Picks, photo.Notes.Pick) >= 0)
                || (Ratings.Length > 0 && Array.IndexOf(Ratings, photo.Notes.Rating) >= 0)
                || (Colors.Length > 0 && Array.IndexOf(Colors, photo.Notes.ColorLabel) >= 0)
                || (Tags.Length > 0 && Tags.Any(photo.Notes.HasTag));
        }

        return (!Checked || photo.Checked)
            && (!Favorite || photo.Notes.Favorite)
            && (Picks.Length == 0 || Array.IndexOf(Picks, photo.Notes.Pick) >= 0)
            && (Ratings.Length == 0 || Array.IndexOf(Ratings, photo.Notes.Rating) >= 0)
            && (Colors.Length == 0 || Array.IndexOf(Colors, photo.Notes.ColorLabel) >= 0)
            && (Tags.Length == 0 || Tags.Any(photo.Notes.HasTag));
    }

    public CullPhoto[] Filter(IReadOnlyList<CullPhoto> photos) =>
        photos.Where(Matches).ToArray();

    public string Describe(int totalCount)
    {
        if (AllPhotos) return $"全部照片（共 {totalCount} 张）";
        if (IsEmpty) return "请至少选择一个导出条件";
        var parts = new List<string>(6);
        if (Checked) parts.Add("当前勾选");
        if (Favorite) parts.Add("已收藏");
        if (Picks.Length > 0)
        {
            var ordered = PhotoPickOptions.Choices.Where(c => Array.IndexOf(Picks, c.Value) >= 0).Select(c => c.Label);
            parts.Add(string.Join("、", ordered));
        }
        if (Ratings.Length > 0)
        {
            var ordered = new[] { 5, 4, 3, 2, 1, 0 }
                .Where(r => Array.IndexOf(Ratings, r) >= 0)
                .Select(r => r == 0 ? "未评分" : $"{r} 星");
            parts.Add(string.Join("、", ordered));
        }
        if (Colors.Length > 0)
        {
            var ordered = PhotoColorLabelOptions.Choices.Select(c => c.Value)
                .Append(WMPhotoColorLabel.None)
                .Where(c => Array.IndexOf(Colors, c) >= 0)
                .Select(PhotoColorLabelOptions.Label);
            parts.Add(string.Join("、", ordered));
        }
        if (Tags.Length > 0)
            parts.Add(string.Join("、", Tags.Select(t => $"#{t}")));

        return parts.Count <= 1
            ? parts.FirstOrDefault() ?? "请至少选择一个导出条件"
            : string.Join(MatchMode == SaveScopeMatchMode.Any ? " 或 " : " 且 ", parts);
    }

    public static SaveScopeFilter DefaultFor(IReadOnlyList<CullPhoto> photos)
    {
        if (photos.Any(p => p.Checked))
            return new() { Checked = true };
        if (photos.Any(p => p.Notes.Pick == PhotoPick.Accepted))
            return new() { Picks = [PhotoPick.Accepted] };
        if (photos.Any(p => p.Notes.Favorite))
            return new() { Favorite = true };
        var rated = photos.Where(p => p.Notes.Rating is >= 1 and <= 5)
            .Select(p => p.Notes.Rating)
            .Distinct()
            .OrderDescending()
            .ToArray();
        if (rated.Length > 0)
            return new() { Ratings = rated };
        var colored = PhotoColorLabelOptions.Choices.Select(c => c.Value)
            .Where(c => photos.Any(p => p.Notes.ColorLabel == c))
            .ToArray();
        if (colored.Length > 0)
            return new() { Colors = colored };
        if (photos.Count > 0)
            return new() { AllPhotos = true };
        return new() { Checked = true };
    }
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
                        if (photo.Notes.Rating > 0 || photo.Notes.ColorLabel != WMPhotoColorLabel.None)
                        {
                            try
                            {
                                WMXmpMetadata.WriteSidecar(
                                    target,
                                    photo.Notes.Rating,
                                    photo.Notes.ColorLabel,
                                    updateRating: photo.Notes.Rating > 0,
                                    updateColorLabel: photo.Notes.ColorLabel != WMPhotoColorLabel.None);
                            }
                            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException) { }
                        }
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
