using Avalonia.Controls;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

internal static class NativeTextContentDialog
{
    public static async Task EditAsync(Window owner, Grid overlayRoot, Control background, WMTemplateEditorState editor, string id, Func<bool> isCurrent)
    {
        if (editor.IsTransactionActive || WMControlTree.Find(editor.Draft, id) is not WMText { IsLocked: false } text) return;
        var draft = editor.Draft; var revision = editor.CurrentRevision;
        var sources = TemplatePhotoSources.Build(draft);
        using var content = new TextContentEditor(text, sources);
        await using var dialog = new DesktopTextContentDialog(owner, background, content);
        overlayRoot.Children.Add(dialog);
        bool completed;
        try { completed = await dialog.Result; }
        finally { overlayRoot.Children.Remove(dialog); }
        if (!completed || !isCurrent() || !ReferenceEquals(editor.Draft, draft)
            || editor.CurrentRevision != revision || editor.IsTransactionActive
            || WMControlTree.Find(draft, id) is not WMText { IsLocked: false } current) return;
        editor.Mutate("配置拍摄信息", () => { current.Exifs = content.CopyEntries(); current.BindedContainerId = content.BoundContainerId; },
            WMTemplateChangeKind.Resource | WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint, [id]);
    }
}
