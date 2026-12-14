using Watermark.Shared.Models;
using Watermark.Shared.Storage;

namespace Watermark.Razor.Workspace;

/// <summary>Native host composition of the same durable controller, preview and export services as Razor.</summary>
public sealed class WMNativeWorkspaceHost : IAsyncDisposable
{
    private readonly string workspaceRoot;
    private readonly WMProcessingScheduler scheduler = new();
    private readonly WMWorkspaceRenderCoordinator coordinator = new();
    private readonly WMObjectUrlRegistry resources;
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly WMColorPipelineCompiler? colorCompiler;
    private int disposed;
    public WMNativeSurfaceBackend Surfaces { get; } = new();
    public WMWorkspacePerformanceCounters Metrics { get; } = new();
    public WMWorkspaceSessionStore Sessions { get; }
    public WMWorkspaceController Controller { get; }
    public WMGalleryPhotoPreview GalleryPhotos { get; }
    public IWMTemplateRenderer TemplateRenderer { get; }
    public IWMImagingCapabilityProvider Capabilities { get; }
    public IWMColorEngine ColorEngine { get; }
    public IWMImagingDiagnosticsService Diagnostics { get; }
    public IWMWorkspaceTraceStore Traces { get; }

    public WMNativeWorkspaceHost(string root, IWMExportSink? exportSink = null,
        IWMTemplateRenderer? templateRenderer = null, IWMColorPresetLibrary? colorPresetLibrary = null,
        IWMImageStackEngine? imageStackEngine = null, IWMWorkspaceTraceStore? traceStore = null,
        IWMPhotoDecoder? photoDecoder = null, IWMTiff16Encoder? tiff16Encoder = null, bool watermarkOnly = false,
        bool externalTemplatePreview = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        root = Path.GetFullPath(root);
        workspaceRoot = root;
        // Anchor standalone workspace roots before Traces initializes so .diagnostics shares {root}/litograph.db.
        _ = WMDatabaseRegistry.ForRoot(root);
        var nativeCapabilities = new WMNativeImagingCapabilities();
        Capabilities = new WMHostImagingCapabilityProvider(nativeCapabilities, root);
        var execution = new WMExecutionProfileProvider(nativeCapabilities);
        var helper = new WatermarkHelper();
        var renderer = templateRenderer ?? new WMTemplateRenderer(helper);
        TemplateRenderer = renderer;
        var highPrecisionRenderer = new WMHighPrecisionTemplateRenderer(helper);
        ColorEngine = new WMOcioColorEngine();
        Diagnostics = new WMImagingDiagnosticsService(nativeCapabilities, ColorEngine, Capabilities);
        Traces = traceStore ?? new WMWorkspaceTraceStore(Path.Combine(root, ".diagnostics"));
        WMColorGradeOperationProcessor? color = null;
        WMColorAnalysisService? analysis = null;
        if (!watermarkOnly)
        {
            analysis = new WMColorAnalysisService();
            var lookMapper = new WMColorLookMapper();
            colorCompiler = new WMColorPipelineCompiler(lookMapper, analysis, ColorEngine, Metrics);
            var colorPipeline = new WMHighPrecisionColorPipeline(lookMapper, analysis, ColorEngine);
            color = new WMColorGradeOperationProcessor(scheduler, lookMapper, analysis, colorPipeline);
        }
        var templates = new WMTemplateOperationProcessor(renderer, scheduler, highPrecisionRenderer);
        var fastJpeg = new WMFastJpegExportService(renderer, color, scheduler, Metrics);
        var cache = new WMArtifactCache();
        var highPrecision = new WMFullResolutionRenderPipeline(templates, color, scheduler,
            highPrecisionTemplateRenderer: highPrecisionRenderer,
            tiff16Encoder: tiff16Encoder ?? new WMNativeTiff16Encoder(), fastJpegExportService: fastJpeg, metrics: Metrics, persistentCache: cache);
        var renderPlanCompiler = new WMRenderPlanCompiler(watermarkOnly);
        var export = new WMFullResolutionRenderService(fastJpeg, execution, highPrecision, renderPlanCompiler);
        photoDecoder ??= new WMCompositePhotoDecoder(new WMNativePhotoDecoder(), new WMSkiaPhotoDecoder());
        var importer = new WMImageImportService(new WMLocalSourceStager(copyLocalSources: true),
            new WMMetadataExtractorReader(), Metrics, photoDecoder);
        GalleryPhotos = new(this, importer, execution, lifetime.Token);
        var stacks = watermarkOnly ? null : imageStackEngine ?? new WMMultiFrameStackEngine(
            new WMLocalSourceStager(copyLocalSources: true), new WMMetadataExtractorReader(),
            photoDecoder,
            new WMNativeFrameAligner(), new WMNativeFullResolutionTileWarper(), new WMMultiFramePreviewEngine());
        Sessions = new WMWorkspaceSessionStore(importer, execution, root, watermarkOnly);
        resources = new WMObjectUrlRegistry(Surfaces, Metrics);
        var preview = new WMWorkspacePreviewService(renderer, color, scheduler, execution, Metrics, cache);
        Controller = new WMWorkspaceController(Sessions, coordinator, resources, preview, export,
            exportSink ?? new WMLocalExportSink(), artifactCache: cache,
            imagingCapabilities: Capabilities, executionProfiles: execution, imageImporter: importer,
            imageStackEngine: stacks,
            derivedMediaProcessor: watermarkOnly ? null : new WMCollageDerivedMediaProcessor(cache, execution, Metrics),
            performanceCounters: Metrics, traceStore: Traces,
            colorReferenceService: analysis is null ? null : new WMColorReferenceService(analysis, scheduler, execution, Sessions),
            colorPresetLibrary: watermarkOnly ? null : colorPresetLibrary ?? new WMColorPresetLibrary(), colorEngine: ColorEngine,
            renderPlanCompiler: renderPlanCompiler,
            colorPipelineCompiler: colorCompiler,
            watermarkOnly: watermarkOnly, externalTemplatePreview: externalTemplatePreview,
            posterApplicationProcessor: new WMPosterApplicationProcessor(renderer, cache, execution, Metrics));
    }

    public async Task<string> CreateAsync(CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        await lifecycle.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            var id = await Sessions.CreateEmptyAsync(token: linked.Token).ConfigureAwait(false);
            if (!await Controller.OpenAsync(id, linked.Token).ConfigureAwait(false))
                throw new IOException("无法打开新建工作台会话。");
            return id;
        }
        finally { lifecycle.Release(); }
    }

    public Task<bool> OpenAsync(string sessionId, CancellationToken token = default) => OpenCoreAsync(sessionId,null,token);
    public Task<bool> OpenWithTemplateAsync(string sessionId,WMWorkspaceTemplateEdit template,CancellationToken token=default) => OpenCoreAsync(sessionId,template,token);
    private async Task<bool> OpenCoreAsync(string sessionId,WMWorkspaceTemplateEdit? template,CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        await lifecycle.WaitAsync(linked.Token).ConfigureAwait(false);
        try { return template is null?await Controller.OpenAsync(sessionId, linked.Token).ConfigureAwait(false):await Controller.OpenWithTemplateAsync(sessionId,template,linked.Token).ConfigureAwait(false); }
        finally { lifecycle.Release(); }
    }

    public async Task<bool> RecoverAsync(WMWorkspaceRecoveryRequest request, CancellationToken token = default) =>
        await RecoverCoreAsync(request, null, token) == true;

    public Task<bool?> RecoverIfCurrentAsync(WMWorkspaceRecoveryRequest request, WMWorkspaceOpenResult expected, CancellationToken token = default) =>
        RecoverCoreAsync(request, expected, token);

    private async Task<bool?> RecoverCoreAsync(WMWorkspaceRecoveryRequest request, WMWorkspaceOpenResult? expected, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        await lifecycle.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            if (expected is not null && !ReferenceEquals(expected, Controller.State.Recovery)) return null;
            return await Controller.RecoverAsync(request.Action, request.AffectedIds, linked.Token).ConfigureAwait(false);
        }
        finally { lifecycle.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel();
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            await GalleryPhotos.ReleaseAsync().ConfigureAwait(false);
            await Controller.CloseAsync().ConfigureAwait(false);
            await coordinator.DisposeAsync().ConfigureAwait(false);
            colorCompiler?.Dispose();
            await resources.DisposeAsync().ConfigureAwait(false);
            scheduler.Dispose();
            ClearStandaloneDatabasePools(workspaceRoot);
        }
        finally { lifecycle.Release(); lifetime.Dispose(); }
    }

    /// <summary>
    /// Evicts and clears pooled SQLite connections belonging to an isolated temporary workspace
    /// directory before deleting it on Windows. Never touches the shared application database.
    /// </summary>
    public static void ReleaseStandaloneDatabases(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return;
        foreach (var dbPath in EnumerateStandaloneDatabasePaths(directory))
        {
            try { WMDatabaseRegistry.Release(dbPath); }
            catch { }
        }
    }

    private static void ClearStandaloneDatabasePools(string directory)
    {
        foreach (var dbPath in EnumerateStandaloneDatabasePaths(directory))
        {
            try { WMDatabaseRegistry.ForDatabaseFile(dbPath).ClearPool(); }
            catch { }
        }
    }

    private static IReadOnlyCollection<string> EnumerateStandaloneDatabasePaths(string directory)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var results = new HashSet<string>(comparer);
        var defaultDbPath = TryGetDefaultDatabasePath();

        void AddIfStandalone(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate)) return;
            var full = Path.GetFullPath(candidate);
            if (defaultDbPath is not null && string.Equals(full, defaultDbPath, comparison)) return;
            results.Add(full);
        }

        try { AddIfStandalone(WMDatabaseRegistry.ForRoot(directory).DatabasePath); }
        catch { }

        try
        {
            if (Directory.Exists(directory))
            {
                foreach (var file in Directory.EnumerateFiles(directory, WMDatabaseRegistry.DatabaseFileName, SearchOption.AllDirectories))
                    AddIfStandalone(file);
            }
        }
        catch { }

        return results;
    }

    private static string? TryGetDefaultDatabasePath()
    {
        try { return WMDatabaseRegistry.GetDefaultDatabasePath(); }
        catch { return null; }
    }
}
