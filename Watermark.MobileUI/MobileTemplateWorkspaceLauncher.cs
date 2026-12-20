using Watermark.MobileUI.Studios;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

/// <summary>Opens the unified mobile studio in template design mode over the existing TemplateDesign manifest and its undo history.</summary>
public static class MobileTemplateWorkspaceLauncher
{
    public static Task<MobileStudioPage?> CreateAsync(WMNativeWorkspaceHost workspace, WMNativeTemplateLibraryHost library,
        IWMPosterAssetLibrary assets, Func<string, Stream?> openPreview, MobilePageNavigator shell,
        IWMHapticFeedback? haptic = null, IWMSystemBackDispatcher? back = null, CancellationToken token = default,
        IWMTemplateMarketplaceService? marketplace = null, IWMResourceLibraryService? resources = null) =>
        CreateAsync(workspace, library, assets, openPreview, new NavigatorStudioHost(shell), haptic, back, token, marketplace, resources);

    internal static async Task<MobileStudioPage?> CreateAsync(WMNativeWorkspaceHost workspace, WMNativeTemplateLibraryHost library,
        IWMPosterAssetLibrary assets, Func<string, Stream?> openPreview, IMobileStudioHost host,
        IWMHapticFeedback? haptic = null, IWMSystemBackDispatcher? back = null, CancellationToken token = default,
        IWMTemplateMarketplaceService? marketplace = null, IWMResourceLibraryService? resources = null)
    {
        WMNativeTemplateDraftSession? draft = null;
        var state = workspace.Controller.State;
        try
        {
            try { draft = await WMNativeTemplateDraftSession.OpenAsync(workspace, library, token); }
            catch (InvalidDataException) when (state.TemplateId is not null && File.Exists(library.ConfigPath(state.TemplateId)))
            {
                if (!await host.Dialogs.ConfirmAsync("草稿无法恢复", "草稿内容无法读取。要放弃这份草稿并打开已保存模板吗？选择返回会保留草稿。", "打开已保存模板", token)) return null;
                token.ThrowIfCancellationRequested();
                if (!await workspace.Controller.TrySetTemplateDraftAsync(state.SessionId!, state.SessionGeneration, null, token)) return null;
                draft = await WMNativeTemplateDraftSession.OpenAsync(workspace, library, token);
            }
            token.ThrowIfCancellationRequested();
            var context = new MobileTemplateDesignContext(draft.Document, library, assets, openPreview, DraftSession: draft);
            return draft.Document.PosterManifest.Kind == WMTemplateKind.Collage
                ? new MobileCollageStudioPage(host, context, marketplace, haptic, back, resources)
                : new MobileWatermarkStudioPage(host, context, marketplace, haptic, back, resources);
        }
        catch { if (draft is not null) await draft.DisposeAsync(); throw; }
    }
}
