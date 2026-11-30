using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>Shared native layer commands; history, tree and slot ownership remain canonical.</summary>
public static class TemplateLayerCommands
{
    public static async Task AddAsync(WMTemplateEditorState editor, Type type, string? parent, Func<bool> isCurrent)
    {
        string? fallbackFont = null;
        if (type == typeof(WMText) && !Global.TryGetFont(Global.DefaultFont, out _))
        {
            try { await new APIHelper().DownloadFonts([Global.DefaultFont]); }
            catch { }
            if (!isCurrent()) return;
            if (!Global.TryGetFont(Global.DefaultFont, out _) && Directory.Exists(Global.AppPath.FontFolder))
                fallbackFont = Path.GetFileName(Directory.EnumerateFiles(Global.AppPath.FontFolder)
                    .FirstOrDefault(path => path.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".otf", StringComparison.OrdinalIgnoreCase)));
        }
        if (!isCurrent() || editor.IsTransactionActive || parent is not null && WMControlTree.Find(editor.Draft, parent) is not WMContainer { IsLocked: false }) return;
        IWMControl? added = null;
        editor.Mutate("添加图层", () =>
        {
            added = WMControlTree.Add(editor.Draft, type, parent);
            added.EnsureTransform();
            added.Name = type == typeof(WMContainer) ? "新容器" : type == typeof(WMText) ? "新文字" : type == typeof(WMLogo) ? "新图标" : "新分割线";
            if (added is WMText text && !string.IsNullOrWhiteSpace(fallbackFont))
                text.FontFamily = fallbackFont;
            if (added is WMContainer container && parent is null)
            {
                var index = editor.Draft.Children.OfType<WMContainer>().Count() - 1;
                if (index > 0) container.Style.Top = WMStyleLength.Percent(Math.Min(75, index * 14));
            }
        }, WMTemplatePropertyChangeClassifier.Classify(editor.SelectedControlId is null, "添加图层")
            | WMTemplateChangeKind.Layout | WMTemplateChangeKind.Order | WMTemplateChangeKind.Resource,
            editor.SelectedControlId is { } id ? [id] : []);
        editor.Select(added?.ID);
    }

    public static void Duplicate(WMTemplateEditorState editor, string id, bool appendCopySuffix = true)
    {
        if (editor.IsTransactionActive || WMControlTree.Find(editor.Draft, id) is not { } node) return;
        IWMControl? copy = null;
        editor.Mutate("复制图层", () => { copy = WMControlTree.Duplicate(editor.Draft, id); if (appendCopySuffix) copy.Name = DisplayName(node) + " 副本"; },
            WMTemplateChangeKind.Layout | WMTemplateChangeKind.Order | WMTemplateChangeKind.Paint, [id]);
        editor.Select(copy!.ID);
    }

    public static async Task DeleteAsync(WMTemplateEditorState editor, string id,
        Func<string, int, Task<bool>> confirm, Func<bool> isCurrent)
    {
        if (editor.IsTransactionActive || WMControlTree.Find(editor.Draft, id) is not { IsLocked: false } node) return;
        var draft = editor.Draft; var revision = editor.CurrentRevision;
        var descendants = CountDescendants(node);
        if (descendants > 0 && !await confirm(DisplayName(node), descendants)) return;
        if (!isCurrent() || !ReferenceEquals(editor.Draft, draft) || editor.CurrentRevision != revision
            || editor.IsTransactionActive || WMControlTree.Find(draft, id) is not { IsLocked: false }) return;
        var parent = WMControlTree.FindParent(draft, id)?.ID;
        editor.Mutate("删除图层", () => WMControlTree.Remove(draft, id),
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
