#nullable enable

using System.Security.Cryptography;
using System.Text;
using Watermark.Shared.Models;
using Watermark.Editor;

namespace Watermark.Razor.Workspace;

/// <summary>
/// Produces a self-contained template snapshot for a workspace transaction.
/// Referenced template/logo images are copied into the session and paths in the
/// serialized canvas point at those immutable copies.
/// </summary>
public sealed class WMTemplateSnapshotService
{
    public async Task<string> CreateAsync(
        WMWorkspaceSession session,
        string templateId,
        WMCanvas source,
        CancellationToken cancellationToken = default) =>
        (await CreateSelectionAsync(session, templateId, source, cancellationToken, defaultPrimaryPath: "").ConfigureAwait(false)).CanvasJson!;

    public async Task<WMWorkspaceTemplateSelection> CreateSelectionAsync(
        WMWorkspaceSession session,
        string templateId,
        WMCanvas source,
        CancellationToken cancellationToken = default,
        string? defaultPrimaryPath = null) =>
        (await PrepareSelectionAsync(session, templateId, source, cancellationToken, defaultPrimaryPath).ConfigureAwait(false)).Selection;

    internal async Task<(WMWorkspaceTemplateSelection Selection, string? Directory)> PrepareSelectionAsync(
        WMWorkspaceSession session, string templateId, WMCanvas source,
        CancellationToken cancellationToken, string? defaultPrimaryPath)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();

        var canvas = Global.ReadConfig(Global.CanvasSerialize(source));
        var templateDirectory = Path.Combine(Global.AppPath.TemplatesFolder, templateId);
        var references = EnumerateReferences(canvas, templateDirectory);
        var primaryPath = defaultPrimaryPath ?? (!string.IsNullOrWhiteSpace(source.Path)
            ? source.Path
            : canvas.HasPrimaryImage && File.Exists(Path.Combine(templateDirectory, "default.jpg"))
                ? Path.Combine(templateDirectory, "default.jpg") : "");
        if (references.Length == 0 && string.IsNullOrWhiteSpace(primaryPath))
            return (new(templateId, Global.CanvasSerialize(canvas), ""), null);

        var sessionDirectory = ResolveSessionDirectory(session);
        var snapshotDirectory = Path.Combine(
            sessionDirectory, "snapshots", "templates", Guid.NewGuid().ToString("N"));
        var resourceDirectory = Path.Combine(snapshotDirectory, "resources");
        Directory.CreateDirectory(resourceDirectory);
        var copied = new Dictionary<string, string>(StringComparer.Ordinal);

        try
        {
            foreach (var reference in references)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sourcePath = ResolveReference(reference, templateDirectory);
                if (sourcePath is null)
                    throw new FileNotFoundException($"模板资源不存在：{reference.Path}", reference.Path);

                if (!copied.TryGetValue(sourcePath, out var immutablePath))
                {
                    immutablePath = await CopyResourceAsync(
                        sourcePath, resourceDirectory, cancellationToken).ConfigureAwait(false);
                    copied[sourcePath] = immutablePath;
                }
                reference.Rewrite(immutablePath);
            }

            string primaryResource = "";
            if (!string.IsNullOrWhiteSpace(primaryPath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var resolved = ResolveResourcePath(primaryPath, templateDirectory, null)
                    ?? throw new FileNotFoundException("模板默认主图不存在。", primaryPath);
                if (!copied.TryGetValue(resolved, out var immutablePath))
                {
                    immutablePath = await CopyResourceAsync(resolved, resourceDirectory, cancellationToken).ConfigureAwait(false);
                    copied[resolved] = immutablePath;
                }
                primaryResource = Path.GetRelativePath(sessionDirectory, immutablePath).Replace('\\', '/');
            }
            var json = Global.CanvasSerialize(canvas);
            var configPath = Path.Combine(snapshotDirectory, "config.json");
            await WriteAtomicAsync(configPath, Encoding.UTF8.GetBytes(json), cancellationToken)
                .ConfigureAwait(false);
            return (new(templateId, json, primaryResource), snapshotDirectory);
        }
        catch
        {
            TryDeleteDirectory(snapshotDirectory);
            throw;
        }
    }

    internal static void DiscardPreparedSelection(string? directory)
    {
        if (directory is not null) TryDeleteDirectory(directory);
    }

    // Resource paths change when a transient edit becomes a durable snapshot. The graph
    // identity follows the bytes, so that transition can reuse the existing preview.
    internal static async Task<string> ResourceFingerprintJsonAsync(WMCanvas source, CancellationToken token)
    {
        var canvas = Global.ReadConfig(Global.CanvasSerialize(source));
        canvas.Exif = source.Exif;
        var templateDirectory = Path.Combine(Global.AppPath.TemplatesFolder, canvas.ID);
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        // Logo nodes may select a different file from their configured fallback.
        // Use the same EXIF and path resolution as the ordinary render.
        foreach (var (logo, path) in WatermarkHelper.EnumerateLogoResources(canvas))
            logo.Path = await FingerprintAsync(Path.GetFullPath(path)).ConfigureAwait(false);

        foreach (var reference in EnumerateReferences(canvas, templateDirectory).Where(item => !item.AllowLogoLibrary))
        {
            token.ThrowIfCancellationRequested();
            var path = ResolveReference(reference, templateDirectory);
            if (path is null) continue;
            reference.Rewrite(await FingerprintAsync(path).ConfigureAwait(false));
        }
        return Global.CanvasSerialize(canvas);

        async Task<string> FingerprintAsync(string path)
        {
            token.ThrowIfCancellationRequested();
            if (!hashes.TryGetValue(path, out var hash))
                hashes[path] = hash = await HashResourceAsync(path, token).ConfigureAwait(false);
            return hash;
        }
    }

    internal static async Task<string> HashResourceAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return "sha256:" + Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
    }

    private static string? ResolveReference(ResourceReference reference, string templateDirectory) =>
        ResolveResourcePath(reference.Path, templateDirectory,
            reference.AllowFontLibrary ? Global.AppPath.FontFolder : reference.AllowLogoLibrary ? Global.AppPath.LogoesFolder : null);

    private static ResourceReference[] EnumerateReferences(WMCanvas canvas, string templateDirectory) =>
        Global.EnumerateControls(canvas)
            .Select(control => control switch
            {
                WMLogo logo when !string.IsNullOrWhiteSpace(logo.Path) =>
                    new ResourceReference(logo.Path, value => logo.Path = value, true),
                WMContainer container when !string.IsNullOrWhiteSpace(container.Path) =>
                    new ResourceReference(container.Path, value => container.Path = value, false),
                _ => null
            })
            .Where(item => item is not null)
            .Cast<ResourceReference>()
            .Concat(WMTemplateFontReferences.Enumerate(canvas)
                .Where(font => !string.IsNullOrWhiteSpace(font.Read()))
                .Where(font => Path.IsPathRooted(font.Read()!)
                    || font.Read()!.Contains(Path.DirectorySeparatorChar)
                    || font.Read()!.Contains(Path.AltDirectorySeparatorChar)
                    || ResolveResourcePath(font.Read()!, templateDirectory, Global.AppPath.FontFolder) is not null)
                .Select(font => new ResourceReference(font.Read()!, font.Write, false, true)))
            .ToArray();

    internal static string? ResolveDefaultPrimaryPath(WMWorkspaceSession session, string? resource)
    {
        if (resource is null || resource.Length == 0) return resource;
        var relative = resource.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(relative)) throw new InvalidDataException("模板默认主图快照路径无效。");
        var root = Path.GetFullPath(ResolveSessionDirectory(session));
        var snapshotRoot = Path.Combine(root, "snapshots", "templates") + Path.DirectorySeparatorChar;
        var resolved = Path.GetFullPath(Path.Combine(root, relative));
        if (!resolved.StartsWith(snapshotRoot, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("模板默认主图快照路径超出了会话资源目录。");
        return resolved;
    }

    private static string ResolveSessionDirectory(WMWorkspaceSession session)
    {
        var artifact = (session.MediaCatalog.FirstOrDefault() ?? session.Media.FirstOrDefault())?.Artifact
                       ?? throw new InvalidOperationException("没有可用于建立模板快照的素材。");
        var artifactPath = artifact.PreviewPath ?? artifact.FilePath;
        var artifactDirectory = Directory.GetParent(artifactPath)
                                ?? throw new InvalidOperationException("素材路径没有有效目录。");
        // Derived posters/collages live more than one directory below the session.
        // Catalog order survives removal of the first visible photo.
        for (var directory = artifactDirectory; directory is not null; directory = directory.Parent)
            if (directory.Name == session.Id) return directory.FullName;
        return artifactDirectory.Parent?.FullName ?? artifactDirectory.FullName;
    }

    private static string? ResolveResourcePath(
        string reference,
        string templateDirectory,
        string? fallbackDirectory)
    {
        var candidates = new List<string>();
        if (Path.IsPathFullyQualified(reference)) candidates.Add(reference);
        else
        {
            candidates.Add(Path.Combine(templateDirectory, reference));
            if (!string.IsNullOrWhiteSpace(fallbackDirectory))
                candidates.Add(Path.Combine(fallbackDirectory, reference));
        }

        foreach (var candidate in candidates)
        {
            try
            {
                var fullPath = Path.GetFullPath(candidate);
                if (File.Exists(fullPath)) return fullPath;
            }
            catch (Exception) when (candidate.Length > 0)
            {
                // Invalid legacy paths are reported as a missing resource below.
            }
        }
        return null;
    }

    private static async Task<string> CopyResourceAsync(
        string sourcePath,
        string destinationDirectory,
        CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(sourcePath);
        if (extension.Length is 0 or > 16) extension = ".bin";
        var nameHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sourcePath)))[..24];
        var destination = Path.Combine(destinationDirectory, $"{nameHash}{extension.ToLowerInvariant()}");
        if (File.Exists(destination) && new FileInfo(destination).Length > 0) return destination;

        var temporary = destination + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var input = new FileStream(
                             sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                             256 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(
                             temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             256 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            File.Move(temporary, destination, true);
            return destination;
        }
        finally
        {
            TryDeleteFile(temporary);
        }
    }

    private static async Task WriteAtomicAsync(
        string path,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken)
    {
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var output = new FileStream(
                             temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await output.WriteAsync(content, cancellationToken).ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            File.Move(temporary, path, true);
        }
        finally
        {
            TryDeleteFile(temporary);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
    }

    private sealed record ResourceReference(
        string Path,
        Action<string> Rewrite,
        bool AllowLogoLibrary,
        bool AllowFontLibrary = false);
}
