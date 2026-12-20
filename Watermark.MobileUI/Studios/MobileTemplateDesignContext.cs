using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Studios;

/// <summary>Carries template-authoring state when the unified mobile studio opens in template design mode instead of a photo apply session.</summary>
public sealed record MobileTemplateDesignContext(
    WMCanvas Document,
    WMNativeTemplateLibraryHost Library,
    IWMPosterAssetLibrary Assets,
    Func<string, Stream?> OpenAssetPreview,
    WMNativeTemplateDraftSession? DraftSession = null,
    Func<WMCanvas, CancellationToken, Task>? ApplyInstance = null,
    NativeTemplateInstancePresenter? InstancePreview = null,
    Func<CancellationToken, Task<string>>? FontForNewText = null,
    Func<InspectorResourceKind, CancellationToken, Task<string?>>? ResourcePicker = null);
