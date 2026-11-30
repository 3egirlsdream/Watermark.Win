using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>Opens the full designer over the existing TemplateDesign manifest and its undo history.</summary>
public static class MobileTemplateWorkspaceLauncher
{
    public static async Task<MobileTemplateDesignerPage?> CreateAsync(WMNativeWorkspaceHost workspace, WMNativeTemplateLibraryHost library,
        IWMPosterAssetLibrary assets, Func<string, Stream?> openPreview, MobileShell shell,
        IWMHapticFeedback? haptic = null, IWMSystemBackDispatcher? back = null, CancellationToken token = default)
    {
        WMNativeTemplateDraftSession? draft = null; var state = workspace.Controller.State;
        try
        {
            try { draft = await WMNativeTemplateDraftSession.OpenAsync(workspace, library, token, upgradeLayoutToV3: false); }
            catch (InvalidDataException) when (state.TemplateId is not null && File.Exists(library.ConfigPath(state.TemplateId)))
            {
                if (!await shell.Dialogs.ConfirmAsync("草稿无法恢复", "草稿内容无法读取。要放弃这份草稿并打开已保存模板吗？选择返回会保留草稿。", "打开已保存模板", token)) return null;
                token.ThrowIfCancellationRequested();
                if (!await workspace.Controller.TrySetTemplateDraftAsync(state.SessionId!, state.SessionGeneration, null, token)) return null;
                draft = await WMNativeTemplateDraftSession.OpenAsync(workspace, library, token, upgradeLayoutToV3: false);
            }
            token.ThrowIfCancellationRequested();
            return new(draft.Document, library, assets, openPreview, shell, haptic, back, draftSession: draft);
        }
        catch { if (draft is not null) await draft.DisposeAsync(); throw; }
    }
}
