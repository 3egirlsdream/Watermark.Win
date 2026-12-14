using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Gallery;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI.Studios;

public sealed class MobileEphemeralWorkspace : IAsyncDisposable
{
    private readonly object gate = new();
    private Task? disposal;

    private MobileEphemeralWorkspace(string directory, WMNativeWorkspaceHost host)
    {
        DirectoryPath = directory;
        Host = host;
    }

    public string DirectoryPath { get; }
    public WMNativeWorkspaceHost Host { get; }
    public IReadOnlyDictionary<string, MobilePhotoEntry> EntryByMediaId { get; private set; } =
        new Dictionary<string, MobilePhotoEntry>();
    public IReadOnlyList<string> LocalPaths { get; private set; } = [];

    public static Task<MobileEphemeralWorkspace> CreateAsync(string cacheDir, string featureTag,
        IReadOnlyList<MobilePhotoEntry> entries, IMobileGalleryStorageService storage,
        IWMExportSink exportSink, bool watermarkOnly, CancellationToken ct = default) =>
        CreateAsync(cacheDir, featureTag, entries, storage, exportSink, watermarkOnly, null, ct);

    public static Task<MobileEphemeralWorkspace> CreateAsync(string cacheDir, string featureTag,
        IReadOnlyList<MobilePhotoEntry> entries, IMobileGalleryStorageService storage,
        IWMExportSink exportSink, bool watermarkOnly, IProgress<(int Completed, int Total)>? progress,
        CancellationToken ct = default, bool externalTemplatePreview = false, WMWorkspaceMode mode = WMWorkspaceMode.Template)
        => CreateAsync(cacheDir, featureTag, entries, storage, exportSink, watermarkOnly, progress,
            ct, externalTemplatePreview, mode, null);

    internal static async Task<MobileEphemeralWorkspace> CreateAsync(string cacheDir, string featureTag,
        IReadOnlyList<MobilePhotoEntry> entries, IMobileGalleryStorageService storage, IWMExportSink exportSink,
        bool watermarkOnly, IProgress<(int Completed, int Total)>? progress, CancellationToken ct,
        bool externalTemplatePreview, WMWorkspaceMode mode, MobileTemplateSelection? template)
    {
        if (string.IsNullOrWhiteSpace(featureTag) || featureTag.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw new ArgumentException("工坊标识无效。", nameof(featureTag));
        if (entries.Count == 0 && template is null) throw new ArgumentException("请至少选择一张照片。", nameof(entries));
        ct.ThrowIfCancellationRequested();

        var root = Path.Combine(Path.GetFullPath(cacheDir), "ephemeral", $"{featureTag}-{Guid.NewGuid():N}");
        MobileEphemeralWorkspace? workspace = null;
        var sources = new List<IWMPhotoImportSource>(entries.Count);
        try
        {
            Directory.CreateDirectory(root);
            workspace = new(root, new(root, exportSink, watermarkOnly: watermarkOnly, externalTemplatePreview: externalTemplatePreview));
            if (template is not null)
            {
                if (template.IsCollage)
                {
                    var store = workspace.Host.Sessions;
                    var sessionId = template.Sources.Count == 0
                        ? await store.CreateEmptyAsync(mode, token: ct).ConfigureAwait(false)
                        : await store.CreateAsync(mode, template.Sources, token: ct).ConfigureAwait(false);
                    if (!await workspace.Host.OpenAsync(sessionId, ct).ConfigureAwait(false))
                        throw new IOException("无法打开拼图模板。");
                }
                else
                {
                    await new WMNativeTemplateWorkspaceLauncher(workspace.Host)
                        .LaunchAsync(template.Canvas, template.Sources, "/mobile/templates", ct, keepOpen: true).ConfigureAwait(false);
                }
                return workspace;
            }

            var paths = new string[entries.Count];
            for (var i = 0; i < entries.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report((i, entries.Count));
                var source = await MobileGalleryImportSources.AcquireAsync(storage, entries[i], ct).ConfigureAwait(false);
                sources.Add(source);
                paths[i] = source.LocalPath!;
            }
            progress?.Report((entries.Count, entries.Count));

            var launcher = new WMWorkspaceLauncher(workspace.Host.Sessions);
            var id = await launcher.CreateFromSourcesAsync(mode, sources, null, ct).ConfigureAwait(false);
            if (!await workspace.Host.OpenAsync(id, ct).ConfigureAwait(false))
                throw new IOException("无法打开工坊会话。");
            var media = workspace.Host.Controller.State.Media;
            if (media.Count != entries.Count) throw new IOException("部分照片无法导入工坊。");

            workspace.EntryByMediaId = media.Select((item, i) => (item.Id, Entry: entries[i]))
                .ToDictionary(item => item.Id, item => item.Entry, StringComparer.Ordinal);
            workspace.LocalPaths = Array.AsReadOnly(paths);
            ct.ThrowIfCancellationRequested();
            return workspace;
        }
        catch
        {
            if (workspace is not null) await workspace.DisposeAsync().ConfigureAwait(false);
            else DeleteDirectory(root);
            throw;
        }
        finally { await WMNativePhotoSelection.DisposeSourcesAsync(sources).ConfigureAwait(false); }
    }

    public ValueTask DisposeAsync()
    {
        lock (gate) return new(disposal ??= ReleaseAsync());
    }

    private async Task ReleaseAsync()
    {
        try
        {
            try { await Host.Controller.CancelActiveJobAsync().ConfigureAwait(false); }
            finally { await Host.DisposeAsync().ConfigureAwait(false); }
        }
        finally
        {
            WMNativeWorkspaceHost.ReleaseStandaloneDatabases(DirectoryPath);
            DeleteDirectory(DirectoryPath);
        }
    }

    private static void DeleteDirectory(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
