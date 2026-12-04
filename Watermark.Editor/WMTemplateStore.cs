#nullable enable

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Watermark.Shared.Models;
using Watermark.Editor;

namespace Watermark.Razor.Workspace;

public sealed class WMTemplateStore
{
    public const string CollagePreviewFile = "collage-preview.jpg";

    // The local flattened cover is a separate publication input. Archives contain only the reusable design.
    public Task SavePackageAsync(WMCanvas canvas, string root) =>
        SaveCoreAsync(canvas, root, retainEditorResources: false, createCover: false);

    private const string DefaultImageFileName = WMTemplateDocument.DefaultPhotoFileName;
    private const string ResourceDirectoryName = "resources";

    public Task SaveAsync(WMCanvas canvas)
        => SaveAsync(canvas, Global.AppPath.TemplatesFolder);

    public Task SaveAsync(WMCanvas canvas, string templatesRoot)
        => SaveCoreAsync(canvas, templatesRoot, retainEditorResources: false);

    public Task SaveAsync(WMCanvas canvas, string templatesRoot, string folderName, Func<Task> verifyBeforePublish)
        => SaveCoreAsync(canvas, templatesRoot, retainEditorResources: false, folderName, verifyBeforePublish);

    public Task<IReadOnlyDictionary<string, string>> SaveForEditorAsync(WMCanvas canvas, string templatesRoot)
        => SaveCoreAsync(canvas, templatesRoot, retainEditorResources: true);

    public Task<IReadOnlyDictionary<string, string>> SaveForEditorAsync(WMCanvas canvas, string templatesRoot, string folderName)
        => SaveCoreAsync(canvas, templatesRoot, retainEditorResources: true, folderName);

    public Task SaveWithDefaultPhotoExifAsync(WMCanvas canvas, string templatesRoot,
        IReadOnlyDictionary<string, string> photoExif, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return SaveCoreAsync(canvas, templatesRoot, retainEditorResources: false,
            verifyBeforePublish: () => { token.ThrowIfCancellationRequested(); return Task.CompletedTask; },
            photoExif: photoExif);
    }

    private async Task<IReadOnlyDictionary<string, string>> SaveCoreAsync(
        WMCanvas canvas, string templatesRoot, bool retainEditorResources, string? folderName = null,
        Func<Task>? verifyBeforePublish = null, IReadOnlyDictionary<string, string>? photoExif = null, bool createCover = true)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentException.ThrowIfNullOrWhiteSpace(templatesRoot);
        EnsureSafeTemplateId(canvas.ID);
        var root = Path.GetFullPath(templatesRoot);
        if (folderName is not null) EnsureSafeTemplateId(folderName);
        var directory = Path.Combine(root, folderName ?? canvas.ID);
        WMPosterTemplateMigration.UpgradeCodeConstructedLegacy(
            canvas,
            File.Exists(Path.Combine(directory, DefaultImageFileName)));
        WMPosterTemplateMigration.Normalize(canvas);
        var errors = WMTemplateValidator.Validate(canvas, directory);
        var blocking = errors.Where(error => error.Severity == WMValidationSeverity.Error).ToList();
        if (blocking.Count > 0)
            throw new WMTemplateValidationException(blocking);

        var persistedCanvas = CloneForPersistence(canvas);
        if (retainEditorResources && !string.IsNullOrWhiteSpace(persistedCanvas.Path))
            photoExif ??= persistedCanvas.Exif.GetValueOrDefault(persistedCanvas.ID);
        Directory.CreateDirectory(root);
        var staging = Path.Combine(root, $".{canvas.ID}.{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(staging);
            var collage = canvas.PosterManifest.Kind == WMTemplateKind.Collage;
            if (!collage && Directory.Exists(directory))
                CopyDirectory(directory, staging);
            WMCanvas? coverDocument = null;
            if (collage)
            {
                WMTemplateDocument.ResolveResourcePaths(persistedCanvas, directory);
                if (createCover) coverDocument = CloneForPersistence(persistedCanvas);
                WMCollageTemplate.ClearTemplatePhotos(persistedCanvas);
                persistedCanvas.Path = "";
                photoExif = null;
            }

            var resources = new ResourceStaging(directory, staging, cleanPackage: collage);
            if (retainEditorResources && !collage) await resources.PreservePreviousPrimaryAsync(persistedCanvas).ConfigureAwait(false);
            persistedCanvas.Path = await resources.StagePrimaryAsync(persistedCanvas.Path, photoExif).ConfigureAwait(false);
            await PrepareResourcesAsync(persistedCanvas, resources).ConfigureAwait(false);

            var target = Path.Combine(staging, "config.json");
            var temporary = target + ".tmp";
            var config = Global.CanvasSerializeTemplateFile(persistedCanvas);
            if (coverDocument is not null)
                await StageCollageCoverAsync(coverDocument, directory, staging, config).ConfigureAwait(false);
            await File.WriteAllTextAsync(temporary, config).ConfigureAwait(false);
            try
            {
                if (Directory.Exists(target))
                    throw new IOException("模板配置路径被同名目录占用。", new UnauthorizedAccessException(target));
                File.Move(temporary, target, true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }

            // Normal templates load their default image by convention from
            // <template>/default.jpg. Canvas.Path is runtime-only, so an empty
            // value after loading does not mean the user asked us to delete it.
            if (persistedCanvas.CanvasSizing.Mode != WMCanvasSizingMode.FollowPrimary
                && string.IsNullOrWhiteSpace(persistedCanvas.Path))
            {
                var defaultImage = Path.Combine(staging, DefaultImageFileName);
                if (File.Exists(defaultImage)) File.Delete(defaultImage);
                File.Delete(Path.Combine(staging, WMTemplateDocument.DefaultPhotoExifFileName));
            }

            if (verifyBeforePublish is not null) await verifyBeforePublish().ConfigureAwait(false);
            PublishStagedDirectory(staging, directory);
            return resources.PublishedPaths;
        }
        finally
        {
            TryDeleteDirectory(staging);
        }
    }

    private static async Task StageCollageCoverAsync(WMCanvas document, string previousDirectory, string staging, string config)
    {
        var target = Path.Combine(staging, CollagePreviewFile);
        var previousCover = Path.Combine(previousDirectory, CollagePreviewFile);
        var previousConfig = Path.Combine(previousDirectory, "config.json");
        var previousKey = previousCover + ".sha256";
        var frames = WMCollageTemplate.Frames(document);
        var populated = frames.Any(frame => !string.IsNullOrEmpty(frame.Path));
        var key = populated ? await CollageCoverKeyAsync(document, frames, config).ConfigureAwait(false) : null;
        if (File.Exists(previousCover) && File.Exists(previousConfig)
            && string.Equals(config, await File.ReadAllTextAsync(previousConfig).ConfigureAwait(false), StringComparison.Ordinal)
            && (!populated || File.Exists(previousKey) && key == await File.ReadAllTextAsync(previousKey).ConfigureAwait(false)))
        {
            File.Copy(previousCover, target);
            if (File.Exists(previousKey)) File.Copy(previousKey, target + ".sha256");
            return;
        }

        var preview = await new WMTemplateRenderer(new WatermarkHelper()).RenderAsync(
            new WMTemplateRenderRequest(document, Format: SkiaSharp.SKEncodedImageFormat.Jpeg, Quality: 75)
            { MaximumShortSide = 1080, UseTemplateDefaultPrimary = false }).ConfigureAwait(false);
        if (preview.Length == 0) throw new InvalidDataException("拼图预览生成失败。");
        await File.WriteAllBytesAsync(target, preview).ConfigureAwait(false);
        if (key is not null) await File.WriteAllTextAsync(target + ".sha256", key).ConfigureAwait(false);
    }

    private static async Task<string> CollageCoverKeyAsync(WMCanvas document, IReadOnlyList<WMContainer> frames, string config)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("collage-jpeg-1080-v1"u8);
        hash.AppendData(SHA256.HashData(Encoding.UTF8.GetBytes(config)));
        var sources = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var frame in frames)
        {
            if (string.IsNullOrEmpty(frame.Path)) { hash.AppendData([0]); continue; }
            hash.AppendData([1]);
            if (!sources.TryGetValue(frame.Path, out var digest))
            {
                await using var file = File.OpenRead(frame.Path);
                sources[frame.Path] = digest = await SHA256.HashDataAsync(file).ConfigureAwait(false);
            }
            hash.AppendData(digest);
            if (document.Exif.TryGetValue(frame.ID, out var exif))
                hash.AppendData(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(exif, WMTemplatePhotoJsonContext.Default.DictionaryStringString)));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>Publish a complete staged directory on the same volume, retaining the old directory until the rename succeeds.</summary>
    public static void PublishStagedDirectory(string staging, string directory)
    {
        var backup = Path.Combine(Path.GetDirectoryName(directory)!, $".{Path.GetFileName(directory)}.{Guid.NewGuid():N}.backup");
        var hadExisting = Directory.Exists(directory);
        if (hadExisting) MoveDirectoryWithRetry(directory, backup);
        try
        {
            MoveDirectoryWithRetry(staging, directory);
        }
        catch
        {
            if (hadExisting && !Directory.Exists(directory) && !File.Exists(directory))
                MoveDirectoryWithRetry(backup, directory);
            throw;
        }
        if (hadExisting) TryDeleteDirectory(backup);
    }

    private static void MoveDirectoryWithRetry(string source, string destination)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 6)
            {
                Thread.Sleep(35 * (attempt + 1));
            }
        }
    }

    private static WMCanvas CloneForPersistence(WMCanvas canvas)
    {
        var clone = Global.ReadConfig(Global.CanvasSerialize(canvas));
        clone.Path = canvas.Path;
        clone.Exif = canvas.Exif.ToDictionary(
            pair => pair.Key,
            pair => new Dictionary<string, string>(pair.Value));
        return clone;
    }

    private static async Task PrepareResourcesAsync(WMCanvas canvas, ResourceStaging resources)
    {
        foreach (var control in Global.EnumerateControls(canvas))
        {
            switch (control)
            {
                case WMContainer container:
                    container.Path = await resources.StageAsync(container.Path, required: true).ConfigureAwait(false);
                    break;
                case WMLogo logo:
                    logo.Path = await resources.StageAsync(logo.Path, required: false).ConfigureAwait(false);
                    break;
            }
        }

        foreach (var font in WMTemplateFontReferences.Enumerate(canvas))
        {
            var resource = font.Read();
            if (!IsFileResource(resource!)) continue;
            font.Write(await resources.StageAsync(resource, required: false).ConfigureAwait(false));
        }
    }

    private sealed class ResourceStaging(string templateDirectory, string stagingDirectory, bool cleanPackage)
    {
        private static readonly StringComparer PathComparer =
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        private readonly Dictionary<string, string> packagedSources = new(PathComparer);
        private readonly Dictionary<string, string> publishedPaths = new(PathComparer);

        public IReadOnlyDictionary<string, string> PublishedPaths => publishedPaths;

        public async Task PreservePreviousPrimaryAsync(WMCanvas canvas)
        {
            var defaultPath = Path.Combine(templateDirectory, DefaultImageFileName);
            if (!File.Exists(defaultPath)) return;
            var source = FindPrimarySource(canvas.Path);
            var willChange = string.IsNullOrWhiteSpace(canvas.Path)
                ? canvas.CanvasSizing.Mode != WMCanvasSizingMode.FollowPrimary
                : source is not null && !PathComparer.Equals(source, defaultPath);
            if (!willChange) return;
            var archived = await StageAsync(defaultPath, required: true).ConfigureAwait(false);
            publishedPaths[DefaultImageFileName] = Path.Combine(templateDirectory, archived);
        }

        public async Task<string> StagePrimaryAsync(string? path, IReadOnlyDictionary<string, string>? metadata)
        {
            var source = FindPrimarySource(path);
            if (source is null)
            {
                if (metadata is not null) throw new FileNotFoundException("模板默认主图不存在。", path);
                return path ?? string.Empty;
            }
            var relative = Path.GetRelativePath(templateDirectory, source);

            // The primary path is runtime-only. LoadAsync looks for the conventional
            // name even if the photo was selected from inside the template folder.
            if (!PathComparer.Equals(relative, DefaultImageFileName))
                File.Copy(source, Path.Combine(stagingDirectory, DefaultImageFileName), overwrite: true);
            await StagePrimaryExifAsync(source, metadata).ConfigureAwait(false);
            if (!IsSafeRelativePath(relative))
            {
                var destination = Path.Combine(templateDirectory, DefaultImageFileName);
                publishedPaths[source] = destination;
                publishedPaths[path!] = destination;
            }
            return DefaultImageFileName;
        }

        private async Task StagePrimaryExifAsync(string source, IReadOnlyDictionary<string, string>? metadata)
        {
            var exifFileName = WMTemplateDocument.DefaultPhotoExifFileName;
            var stagedExif = Path.Combine(stagingDirectory, exifFileName);
            if (metadata is not null)
            {
                await using var output = File.Create(stagedExif);
                await JsonSerializer.SerializeAsync(output, new Dictionary<string, string>(metadata),
                    WMTemplatePhotoJsonContext.Default.DictionaryStringString).ConfigureAwait(false);
            }
            else
            {
                var sourceExif = Path.Combine(Path.GetDirectoryName(source)!, exifFileName);
                if (PathComparer.Equals(Path.GetFileName(source), DefaultImageFileName) && File.Exists(sourceExif))
                    File.Copy(sourceExif, stagedExif, overwrite: true);
                else
                    File.Delete(stagedExif);
            }
        }

        private string? FindPrimarySource(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var source = Resolve(path);
            var relative = Path.GetRelativePath(templateDirectory, source);
            return (Path.IsPathRooted(path) || IsSafeRelativePath(relative)) && File.Exists(source) ? source : null;
        }

        public async Task<string> StageAsync(string? path, bool required)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            var rooted = Path.IsPathRooted(path);
            if (!rooted && !PathComparer.Equals(Path.GetFileName(NormalizeSeparators(path)), DefaultImageFileName)) return path;

            var source = Resolve(path);
            if (!File.Exists(source)) return !rooted || required ? path : string.Empty;
            var relative = Path.GetRelativePath(templateDirectory, source);
            if (IsSafeRelativePath(relative))
            {
                // Another layer may use the primary file as ordinary artwork.
                // Give that layer its own stable reference before the default can change.
                if (!cleanPackage && !PathComparer.Equals(relative, DefaultImageFileName)) return rooted ? relative : path;
            }
            else if (!rooted) return path;

            if (!packagedSources.TryGetValue(source, out var packaged))
            {
                packaged = await StageContentAsync(source).ConfigureAwait(false);
                packagedSources.Add(source, packaged);
            }
            var destination = Path.Combine(templateDirectory, packaged);
            publishedPaths[source] = destination;
            publishedPaths[path] = destination;
            return packaged;
        }

        private async Task<string> StageContentAsync(string source)
        {
            var resourceFolder = Path.Combine(stagingDirectory, ResourceDirectoryName);
            Directory.CreateDirectory(resourceFolder);
            await using var input = OpenResource(source);
            var digest = await SHA256.HashDataAsync(input).ConfigureAwait(false);
            var stem = $"asset-{Convert.ToHexString(digest).ToLowerInvariant()}";
            var extension = Path.GetExtension(source).ToLowerInvariant();
            for (var suffix = 0; ; suffix++)
            {
                var name = suffix == 0 ? $"{stem}{extension}" : $"{stem}-{suffix}{extension}";
                var destination = Path.Combine(resourceFolder, name);
                if (Directory.Exists(destination)) continue;
                if (File.Exists(destination))
                {
                    await using var existing = OpenResource(destination);
                    if (existing.Length != input.Length) continue;
                    var stagedDigest = await SHA256.HashDataAsync(existing).ConfigureAwait(false);
                    if (!digest.AsSpan().SequenceEqual(stagedDigest)) continue;
                }
                else
                {
                    input.Position = 0;
                    await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                        bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    await input.CopyToAsync(output).ConfigureAwait(false);
                }
                return Path.Combine(ResourceDirectoryName, name);
            }
        }

        private string Resolve(string path) => Path.IsPathRooted(path)
            ? Path.GetFullPath(path)
            : Path.GetFullPath(Path.Combine(templateDirectory, NormalizeSeparators(path)));

        private static string NormalizeSeparators(string path) =>
            path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

        private static FileStream OpenResource(string path) =>
            new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
    }

    private static void CopyDirectory(string source, string destination)
    {
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.TopDirectoryOnly))
        {
            var info = new DirectoryInfo(directory);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            var childDestination = Path.Combine(destination, info.Name);
            Directory.CreateDirectory(childDestination);
            CopyDirectory(directory, childDestination);
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.TopDirectoryOnly))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
    }

    /// <summary>Best-effort cleanup of a staging or backup directory after publication.</summary>
    public static void TryDeleteDirectory(string path)
    {
        if (!Directory.Exists(path)) return;
        try
        {
            Directory.Delete(path, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static bool IsSafeRelativePath(string path) =>
        path != ".."
        && !path.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
        && !Path.IsPathRooted(path);

    private static bool IsFileResource(string fontFamily) =>
        !string.IsNullOrWhiteSpace(fontFamily)
        && (Path.IsPathRooted(fontFamily)
            || Path.GetExtension(fontFamily).Length > 0
            && (fontFamily.Contains(Path.DirectorySeparatorChar)
                || fontFamily.Contains(Path.AltDirectorySeparatorChar)));

    public static void EnsureSafeTemplateId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id is "." or ".." || Path.IsPathRooted(id)
            || id.Contains('/') || id.Contains('\\') || Path.GetFileName(id) != id)
            throw new ArgumentException("模板 ID 无效。", nameof(id));
    }
}
