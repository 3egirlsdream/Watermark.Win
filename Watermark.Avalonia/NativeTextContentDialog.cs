using Avalonia.Controls;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

internal static class NativeTextContentDialog
{
    public static async Task EditAsync(Window owner, WMTemplateEditorState editor, string id, Func<bool> isCurrent)
    {
        if (editor.IsTransactionActive || WMControlTree.Find(editor.Draft, id) is not WMText { IsLocked: false } text) return;
        var draft = editor.Draft; var revision = editor.CurrentRevision;
        var sources = WMControlTree.Flatten(draft)
            .Where(node => WMPosterAssetSlots.Find(draft, node)?.Purpose == WMPosterAssetPurpose.Photo)
            .ToDictionary(node => node.ID, node => string.IsNullOrWhiteSpace(node.Name) ? "照片" : node.Name);
        if (draft.HasPrimaryImage) sources[draft.ID] = draft.Name;
        using var content = new TextContentEditor(text, sources);
        var dialog = new Window { Title = "编辑文字内容", Width = 980, Height = 760, MinWidth = 360, MinHeight = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, SystemDecorations = SystemDecorations.None,
            Content = content, ShowInTaskbar = false };
        content.Completed += () => dialog.Close(true); content.Cancelled += () => dialog.Close(false);
        if (!await dialog.ShowDialog<bool>(owner) || !isCurrent() || !ReferenceEquals(editor.Draft, draft)
            || editor.CurrentRevision != revision || editor.IsTransactionActive
            || WMControlTree.Find(draft, id) is not WMText { IsLocked: false } current) return;
        editor.Mutate("配置拍摄信息", () => { current.Exifs = content.CopyEntries(); current.BindedContainerId = content.BoundContainerId; },
            WMTemplateChangeKind.Resource | WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint, [id]);
    }
}
