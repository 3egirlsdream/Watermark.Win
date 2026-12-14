#nullable enable

using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public sealed partial class WMWorkspaceController
{
    public bool IsCurrentMediaRaw()
    {
        lock (gate)
        {
            if (closed || session is null || state.CurrentMediaId is null) return false;
            var media = session.Media.FirstOrDefault(m => m.Id == state.CurrentMediaId)
                        ?? session.MediaCatalog.FirstOrDefault(m => m.Id == state.CurrentMediaId);
            return media?.Artifact.RawColorMetadata is not null;
        }
    }

    public WMRawColorMetadata? GetCurrentMediaRawColorMetadata()
    {
        lock (gate)
        {
            if (closed || session is null || state.CurrentMediaId is null) return null;
            var media = session.Media.FirstOrDefault(m => m.Id == state.CurrentMediaId)
                        ?? session.MediaCatalog.FirstOrDefault(m => m.Id == state.CurrentMediaId);
            return media?.Artifact.RawColorMetadata;
        }
    }

    public (IReadOnlyList<WMCameraProfileDescriptor> BuiltIn,
            IReadOnlyList<WMCameraProfileDescriptor> MatchedCamera,
            IReadOnlyList<WMCameraProfileDescriptor> Others) GetCameraProfilesForCurrentMedia()
    {
        var meta = GetCurrentMediaRawColorMetadata();
        return WMCameraProfiles.MatchForCamera(meta?.Make, meta?.Model, meta?.UniqueCameraModel);
    }

    public Task UpdateCameraProfileAsync(string? cameraProfileId, CancellationToken cancellationToken = default)
    {
        WMColorRecipe next;
        lock (gate)
        {
            if (closed || session is null) return Task.CompletedTask;
            next = WMColorRecipeSnapshot.Copy(state.ColorGradeTool.Draft) ?? new WMColorRecipe();
        }
        next.CameraProfileId = string.IsNullOrWhiteSpace(cameraProfileId)
            ? WMCameraProfiles.DefaultRawProfileId
            : cameraProfileId;
        return UpdateColorDraftAsync(next, cancellationToken);
    }

    public Task<WMCameraProfileImportResult> ImportCameraProfilesAsync(
        IReadOnlyList<(string FileName, Stream Stream)> sources,
        CancellationToken cancellationToken = default) =>
        WMCameraProfiles.ImportStreamsAsync(sources, cancellationToken);

    public Task<WMCameraProfileImportResult> ImportCameraProfileFolderAsync(
        string directoryPath,
        CancellationToken cancellationToken = default) =>
        WMCameraProfiles.ImportFolderAsync(directoryPath, cancellationToken);

    public Task<WMCameraProfileScanResult> ScanAdobeCameraProfilesAsync(
        CancellationToken cancellationToken = default) =>
        WMCameraProfiles.ScanAdobeInstalledProfilesAsync(cancellationToken);
}
