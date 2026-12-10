using Watermark.Avalonia;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>Platform adapters and application-owned services. The view releases assets, templates and workspace after its pages drain.</summary>
public sealed record MobileApplicationServices
{
    public required WMNativeWorkspaceHost Workspace { get; init; }
    public required WMNativeTemplateLibraryHost Templates { get; init; }
    public required IWMPhotoPicker Photos { get; init; }
    public required IWMPosterAssetLibrary Assets { get; init; }
    public required Func<string, Stream?> OpenAssetPreview { get; init; }
    public required IWMAccountService Accounts { get; init; }
    public required IWMTemplateMarketplaceService Marketplace { get; init; }
    public required IWMAdminDashboardService Admin { get; init; }
    public required IWMMembershipService Membership { get; init; }
    public required IWMAppSettingsService Settings { get; init; }
    public required IWMCacheMaintenanceService Cache { get; init; }
    public required IWMAppUpdateService Updates { get; init; }
    public required IWMResourceLibraryService Resources { get; init; }
    public required IWMExternalActionService External { get; init; }
    public required IWMApplicationStartupService Startup { get; init; }
    public required IWMHostCapabilities Capabilities { get; init; }
    public required NativeDiagnosticsServices Diagnostics { get; init; }
    public IWMSystemBackDispatcher Back { get; init; } = new WMSystemBackDispatcher();
    public IWMHapticFeedback? Haptic { get; init; }
    public IMobileGalleryStorageService? Storage { get; init; }
    public IMobileSystemPhotoLibrary? SystemPhotos { get; init; }
    public MobileStagingCache? StagingCache { get; init; }
    public MobileLongOperation? LongOperation { get; init; }
    public IMobileShareService? Share { get; init; }
    public IWMExportSink ExportSink { get; init; } = new WMLocalExportSink();
    public IMobileMemoryPressureService? MemoryPressure { get; init; }
    public IWMSystemAppearance? SystemAppearance { get; init; }
    public bool IsAndroid { get; init; } = OperatingSystem.IsAndroid();
}
