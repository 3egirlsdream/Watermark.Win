using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>Shared native layer commands; history, tree and slot ownership remain canonical.</summary>
public static class TemplateLayerCommands
{
    public static void Duplicate(WMTemplateEditorState editor, string id, bool appendCopySuffix = true,
        IReadOnlyList<WMDesignBounds>? bounds = null)
    {
        if (editor.IsTransactionActive || WMControlTree.Find(editor.Draft, id) is not { } node) return;
        IWMControl? copy = null;
        editor.Mutate("复制图层", () => { copy = WMControlTree.Duplicate(editor.Draft, id, bounds); if (appendCopySuffix) copy.Name = DisplayName(node) + " 副本"; },
            WMTemplateChangeKind.Layout | WMTemplateChangeKind.Order | WMTemplateChangeKind.Paint, [id]);
        editor.Select(copy!.ID);
    }

    public static async Task DeleteAsync(WMTemplateEditorState editor, string id,
        Func<string, int, Task<bool>> confirm, Func<bool> isCurrent, IReadOnlyList<WMDesignBounds>? bounds = null)
    {
        if (editor.IsTransactionActive || WMControlTree.Find(editor.Draft, id) is not { IsLocked: false } node) return;
        var draft = editor.Draft; var revision = editor.CurrentRevision;
        var descendants = CountDescendants(node);
        if (descendants > 0 && !await confirm(DisplayName(node), descendants)) return;
        if (!isCurrent() || !ReferenceEquals(editor.Draft, draft) || editor.CurrentRevision != revision
            || editor.IsTransactionActive || WMControlTree.Find(draft, id) is not { IsLocked: false }) return;
        var parent = WMControlTree.FindParent(draft, id)?.ID;
        editor.Mutate("删除图层", () => WMControlTree.Remove(draft, id, bounds),
            WMTemplateChangeKind.Layout | WMTemplateChangeKind.Order | WMTemplateChangeKind.Paint, [id]);
        editor.Select(parent);
    }

    private static int CountDescendants(IWMControl control)
    {
        if (control is not WMContainer container) return 0;
        var pending = new Stack<IWMControl>(container.Controls); var seen = new HashSet<IWMControl>(ReferenceEqualityComparer.Instance);
        while (pending.TryPop(out var node))
        { if (!seen.Add(node)) continue; if (node is WMContainer child) foreach (var descendant in child.Controls) pending.Push(descendant); }
        return seen.Count;
    }

    public static string DisplayName(IWMControl node) => string.IsNullOrWhiteSpace(node.Name) ? node switch
    { WMContainer => "未命名容器", WMText => "未命名文字", WMLogo => "未命名图标", _ => "未命名分割线" } : node.Name;
}
