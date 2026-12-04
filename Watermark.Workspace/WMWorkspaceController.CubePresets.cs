using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public sealed partial class WMWorkspaceController
{
    public async Task ImportCubePresetAsync(string name, Stream source, CancellationToken cancellationToken = default)
    {
        EnsureColorEngineAvailable();
        if (colorPresetLibrary is not IWMCubePresetImporter importer)
            throw new PlatformNotSupportedException("当前宿主未注册 .cube 预设导入服务。");

        long currentEpoch;
        WMColorRecipe draft;
        string? media;
        CancellationTokenSource cancellation;
        lock (gate)
        {
            if (closed || session is null || epochCancellation is null)
                throw new InvalidOperationException("工作台会话尚未打开。");
            currentEpoch = epoch;
            draft = state.ColorGradeTool.Draft;
            media = state.CurrentMediaId;
            cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, epochCancellation.Token);
        }

        using (cancellation)
        {
            var token = cancellation.Token;
            var id = await importer.ImportCubeAsync(name, source, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var presets = colorPresetLibrary.Load();
            if (!TryUpdate(currentEpoch, null, value => value with
                { ColorGradeTool = value.ColorGradeTool with { Presets = presets } })) return;
            lock (gate)
            {
                // A late import may populate the library without replacing a newer edit.
                if (!IsCurrentLocked(currentEpoch) || state.CurrentMediaId != media || !ReferenceEquals(state.ColorGradeTool.Draft, draft)) return;
                if (presets.FirstOrDefault(item => item.Id == id) is { } preset)
                    _ = UpdateColorDraftCore(preset, cancellationToken);
            }
        }
    }
}
