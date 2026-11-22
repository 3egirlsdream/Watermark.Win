using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>Native presentation of MacLayerTree. All persisted edits use the canonical editor and tree.</summary>
public sealed partial class DesignerLayerTree : Grid, IDisposable
{
    private readonly StackPanel body = new() { Margin = new Thickness(5, 7, 5, 14) };
    private readonly ScrollViewer scroll;
    private readonly TextBlock count = new() { FontSize = 11, Foreground = Brush("#8A95A4"), VerticalAlignment = VerticalAlignment.Center };
    private readonly HashSet<string> collapsed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LayerRow> rows = new(StringComparer.Ordinal);
    private readonly List<(Control View, string? Parent, int Index)> slots = [];
    private IReadOnlyList<RowStamp> rowStamps = [];
    private WMTemplateEditorState? editor;
    private string? editingId;
    private TextBox? renameBox;
    private bool rebuilding, disposed;
    public bool IsBusy { get; private set; }
    public event Action? BusyChanged;
    public event Action<string>? Failed;
    public Func<Type, string?, Task>? AddRequested { get; set; }
    public Func<string, int, Task<bool>> ConfirmDeleteAsync { get; set; } = (_, _) => Task.FromResult(false);
    public Func<WMDesignSceneFrame?> GetFrame { get; set; } = () => null;

    public DesignerLayerTree()
    {
        RowDefinitions = new RowDefinitions("48,*"); Background = Brush("#F8F9FB"); Focusable = true;
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(14, 0, 10, 0) };
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new TextBlock { Text = "图层", FontSize = 13, FontWeight = FontWeight.Bold }); title.Children.Add(count); header.Children.Add(title);
        var add = ActionButton("plus", "添加", "添加图层", () => { }); add.Padding = new Thickness(7, 0); add.Height = add.MinHeight = 30;
        var menu = new ContextMenu();
        menu.ItemsSource = new[] { ("folder", "容器", typeof(WMContainer)), ("text-t", "文字", typeof(WMText)),
            ("image", "图标", typeof(WMLogo)), ("minus", "分割线", typeof(WMLine)) }
            .Select(item => Menu(item.Item1, item.Item2, () => AddAsync(item.Item3, null))).ToArray();
        add.ContextMenu = menu; add.Click += (_, _) => menu.Open(add); Grid.SetColumn(add, 1); header.Children.Add(add);
        Children.Add(new Border { Child = header, BorderBrush = Brush("#DCE1E8"), BorderThickness = new Thickness(0, 0, 0, 1) });
        scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1); Children.Add(scroll);
        hoverTimer.Tick += (_, _) => ExpandHovered();
        scrollTimer.Tick += (_, _) => AutoScroll();
    }

    public void Present(WMTemplateEditorState state)
    {
        if (disposed) return;
        var changedDocument = !ReferenceEquals(editor, state);
        if (changedDocument) { EndDrag(); collapsed.Clear(); editingId = null; rowStamps = []; editor = state; }
        Refresh(changedDocument);
    }

    private bool CanEdit => !disposed && editor is not null && !IsBusy && !editor.IsTransactionActive && IsEffectivelyEnabled;
    private IWMControl? Find(string id) => editor is null ? null : WMControlTree.Find(editor.Draft, id);
    private void Refresh(bool force = false)
    {
        if (editor is null || disposed) return;
        var next = SnapshotRows(editor.Draft);
        if (!force && editingId is null && renameBox is null && rowStamps.SequenceEqual(next))
        {
            foreach (var (id, row) in rows) row.Select(editor.SelectedControlId == id);
            return;
        }
        rowStamps = next;
        rebuilding = true;
        try
        {
            body.Children.Clear(); rows.Clear(); slots.Clear(); renameBox = null;
            count.Text = WMControlTree.Flatten(editor.Draft).Count.ToString();
            var visited = new HashSet<IWMControl>(ReferenceEqualityComparer.Instance);
            Append(editor.Draft.Children, null, 0, visited);
            if (editor.Draft.Children.Count == 0) body.Children.Add(new StackPanel { Margin = new Thickness(0, 32), Spacing = 10,
                Children = { new PhosphorIcon("stack") { Width = 30, Height = 30, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = "暂无图层", FontSize = 12, Foreground = Brush("#8A95A4"), HorizontalAlignment = HorizontalAlignment.Center } } });
        }
        finally { rebuilding = false; }
    }

    private void Append(IReadOnlyList<IWMControl> nodes, string? parent, int depth, HashSet<IWMControl> visited)
    {
        for (var index = 0; index < nodes.Count; index++)
        {
            var node = nodes[index]; if (!visited.Add(node)) continue;
            AddSlot(parent, index, depth); AddRow(node, parent, index, depth);
            if (node is WMContainer container && !collapsed.Contains(node.ID)) Append(container.Controls, node.ID, depth + 1, visited);
        }
        AddSlot(parent, nodes.Count, depth);
    }

    private void AddSlot(string? parent, int index, int depth)
    {
        var slot = new Border { Height = 5, Margin = new Thickness(12 + depth * 14, 0, 6, 0), Background = Brushes.Transparent };
        body.Children.Add(slot); slots.Add((slot, parent, index));
    }

    private void AddRow(IWMControl node, string? parent, int index, int depth)
    {
        var id = node.ID; var selected = editor!.SelectedControlId == id;
        var row = new Border { Height = 32, Padding = new Thickness(3 + depth * 14, 0, 3, 0), CornerRadius = new CornerRadius(5),
            Background = Brush(selected ? "#DFEAFA" : "#00FFFFFF"), Focusable = true };
        AutomationProperties.SetAutomationId(row, "layer-row-" + id); AutomationProperties.SetName(row, DisplayName(node));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("18,16,18,*,Auto"), ColumnSpacing = 3 };
        if (node is WMContainer)
        {
            var toggle = Icon(collapsed.Contains(id) ? "caret-right" : "caret-down", "折叠或展开容器", "collapse-" + id, () => ToggleCollapsed(id), 18);
            grid.Children.Add(toggle);
        }
        var grip = new PhosphorIcon("dots-six") { Width = 14, Height = 14, RenderTransform = new RotateTransform(90), RenderTransformOrigin = RelativePoint.Center,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(grip, Brush("#98A2AF"));
        var drag = new Border { Width = 16, Background = Brushes.Transparent, Cursor = new Cursor(node.IsLocked ? StandardCursorType.No : StandardCursorType.SizeAll), Child = grip, Opacity = node.IsLocked ? .45 : 1 };
        AutomationProperties.SetAutomationId(drag, "drag-" + id); AutomationProperties.SetName(drag, node.IsLocked ? "图层已锁定" : "拖动图层");
        drag.PointerPressed += (_, e) => StartDrag(id, e); Grid.SetColumn(drag, 1); grid.Children.Add(drag);
        var symbol = new PhosphorIcon(NodeIcon(node)) { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center, Opacity = node.Enabled ? 1 : .48 };
        TextElement.SetForeground(symbol, Brush("#697789"));
        Grid.SetColumn(symbol, 2); grid.Children.Add(symbol);
        TextBlock? caption = null;
        if (editingId == id)
        {
            renameBox = new TextBox { Text = DisplayName(node), Height = 24, MinHeight = 24, Padding = new Thickness(5, 0), FontSize = 12,
                VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderBrush = Brush("#4F83CC") };
            AutomationProperties.SetName(renameBox, "图层名称"); var input = renameBox;
            input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitRename(id, input.Text); e.Handled = true; }
                else if (e.Key == Key.Escape) { editingId = null; Refresh(); e.Handled = true; } };
            input.LostFocus += (_, _) => { if (!rebuilding && editingId == id) CommitRename(id, input.Text); };
            Grid.SetColumn(input, 3); grid.Children.Add(input);
        }
        else
        {
            var name = caption = new TextBlock { Text = DisplayName(node), FontSize = 12, Foreground = Brush(selected ? "#164F9B" : "#3D4959"),
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = node.Enabled ? 1 : .48 };
            ToolTip.SetTip(name, DisplayName(node)); name.DoubleTapped += (_, e) => { BeginRename(id); e.Handled = true; }; Grid.SetColumn(name, 3); grid.Children.Add(name);
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        var copy = Icon("copy", "复制图层", "copy-" + id, () => Duplicate(id));
        var delete = Icon("trash", "删除图层", "delete-" + id, () => _ = DeleteAsync(id));
        actions.Children.Add(copy); actions.Children.Add(delete);
        actions.Children.Add(Icon(node.Enabled ? "eye" : "eye-slash", "显示或隐藏图层", "visible-" + id, () => Mutate(id, "切换图层可见性", n => n.Enabled = !n.Enabled, WMTemplateChangeKind.Paint)));
        actions.Children.Add(Icon(node.IsLocked ? "lock" : "lock-open", "锁定或解锁图层", "lock-" + id, () => Mutate(id, "切换图层锁定", n => n.IsLocked = !n.IsLocked, WMTemplateChangeKind.Selection)));
        Grid.SetColumn(actions, 4); grid.Children.Add(actions); row.Child = grid;
        void ShowActions(bool show) { copy.Opacity = delete.Opacity = show ? 1 : 0; copy.IsHitTestVisible = delete.IsHitTestVisible = show; }
        ShowActions(selected); row.PointerEntered += (_, _) => { ShowActions(true); if (!selected && candidate?.View != row) row.Background = Brush("#EEF1F5"); };
        row.PointerExited += (_, _) => { ShowActions(selected); if (!selected && candidate?.View != row) row.Background = Brushes.Transparent; };
        row.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed && e.Source is Control source
                && !source.GetSelfAndVisualAncestors().Any(v => v is Button or TextBox || ReferenceEquals(v, drag)))
            { editor?.Select(id); if (rows.TryGetValue(id, out var current)) current.View.Focus(); }
        };
        row.KeyDown += async (_, e) =>
        {
            if (e.Source is TextBox) return;
            if (e.Key == Key.F2) { BeginRename(id); e.Handled = true; }
            else if (e.Key is Key.Delete or Key.Back) { e.Handled = true; await DeleteAsync(id); }
            else if (e.Key is Key.Left or Key.Right && node is WMContainer) { SetCollapsed(id, e.Key == Key.Left); e.Handled = true; }
            else if (e.Key is Key.Enter or Key.Space) { editor?.Select(id); e.Handled = true; }
        };
        row.ContextRequested += (_, e) => { ShowContext(id); e.Handled = true; };
        rows[id] = new(row, parent, index, depth, value =>
        {
            selected = value; row.Background = value ? Brush("#DFEAFA") : row.IsPointerOver ? Brush("#EEF1F5") : Brushes.Transparent;
            if (caption is not null) caption.Foreground = Brush(value ? "#164F9B" : "#3D4959");
            ShowActions(value || row.IsPointerOver);
        });
        body.Children.Add(row);
    }

    private void SetCollapsed(string id, bool value)
    { if (value) collapsed.Add(id); else collapsed.Remove(id); Refresh(true); if (rows.TryGetValue(id, out var row)) row.View.Focus(); }
    private void ToggleCollapsed(string id) => SetCollapsed(id, !collapsed.Contains(id));

    public void BeginRename(string id)
    {
        if (!CanEdit || Find(id) is null) return;
        editor!.Select(id); editingId = id; Refresh();
        if (renameBox is { } input) Dispatcher.UIThread.Post(() => { if (ReferenceEquals(renameBox, input)) { input.Focus(); input.SelectAll(); } });
    }
    private void CommitRename(string id, string? text)
    {
        if (editingId != id) return; editingId = null;
        var value = text?.Trim(); if (!string.IsNullOrWhiteSpace(value)) Mutate(id, "重命名图层", n => n.Name = value, WMTemplateChangeKind.Selection);
        Refresh();
    }
    private void Mutate(string id, string label, Action<IWMControl> change, WMTemplateChangeKind kind)
    {
        if (!CanEdit || Find(id) is not { } node) return;
        try { editor!.Mutate(label, () => change(node), kind, [id]); Refresh(); }
        catch (Exception ex) { Failed?.Invoke(ex.Message); }
    }
    public void Duplicate(string id)
    {
        if (!CanEdit || Find(id) is not { } node) return;
        try
        {
            IWMControl? copy = null;
            editor!.Mutate("复制图层", () => { copy = WMControlTree.Duplicate(editor.Draft, id); copy.Name = DisplayName(node) + " 副本"; },
                WMTemplateChangeKind.Layout | WMTemplateChangeKind.Order | WMTemplateChangeKind.Paint, [id]);
            editor.Select(copy!.ID); Refresh();
        }
        catch (Exception ex) { Failed?.Invoke(ex.Message); }
    }
    public async Task DeleteAsync(string id)
    {
        if (!CanEdit || Find(id) is not { } node) return;
        var origin = editor!; var draft = origin.Draft;
        try
        {
            var descendants = node is WMContainer container ? CountDescendants(container) : 0;
            if (descendants > 0)
            {
                IsBusy = true; BusyChanged?.Invoke();
                bool approved;
                try { approved = await ConfirmDeleteAsync(DisplayName(node), descendants); }
                finally { IsBusy = false; BusyChanged?.Invoke(); }
                if (!approved || disposed || !ReferenceEquals(origin, editor) || !ReferenceEquals(draft, origin.Draft)) return;
            }
            if (!CanEdit || Find(id) is null) return;
            var parent = WMControlTree.FindParent(draft, id)?.ID;
            origin.Mutate("删除图层", () => WMControlTree.Remove(draft, id), WMTemplateChangeKind.Layout | WMTemplateChangeKind.Order | WMTemplateChangeKind.Paint, [id]);
            origin.Select(parent); Refresh();
        }
        catch (Exception ex) { if (!disposed) Failed?.Invoke(ex.Message); }
    }
    private async Task AddAsync(Type type, string? parent)
    {
        if (!CanEdit) return;
        try { if (AddRequested is not null) await AddRequested(type, parent); }
        catch (Exception ex) { if (!disposed) Failed?.Invoke(ex.Message); }
    }
    private void ShowContext(string id)
    {
        if (!CanEdit || Find(id) is not { } node) return;
        editor!.Select(id); Refresh(); if (!rows.TryGetValue(id, out var current)) return;
        var items = new List<MenuItem> { Menu("pencil", "重命名", () => { BeginRename(id); return Task.CompletedTask; }),
            Menu("copy", "复制", () => { Duplicate(id); return Task.CompletedTask; }) };
        if (node is WMContainer)
            foreach (var (type, label, icon) in new[] { (typeof(WMText), "添加文字到此容器", "text-t"), (typeof(WMLogo), "添加图片到此容器", "image"), (typeof(WMLine), "添加线条到此容器", "minus") })
                items.Add(Menu(icon, label, () => AddAsync(type, id)));
        if (WMControlTree.FindParent(editor.Draft, id) is not null && node.Style.Position == WMPosition.Absolute)
            items.Add(Menu("rows", "加入自动布局", () => { Mutate(id, "加入自动布局", n => { n.Style.Position = WMPosition.Static; n.Style.Top = n.Style.Right = n.Style.Bottom = n.Style.Left = null; n.Style.Transform = new WMTransform(); }, WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint); return Task.CompletedTask; }));
        items.Add(Menu("trash", "删除", () => DeleteAsync(id)));
        var menu = new ContextMenu { ItemsSource = items }; current.View.ContextMenu = menu; menu.Open(current.View);
    }
    private static int CountDescendants(WMContainer container)
    {
        var pending = new Stack<IWMControl>(container.Controls); var seen = new HashSet<IWMControl>(ReferenceEqualityComparer.Instance);
        while (pending.TryPop(out var node)) { if (!seen.Add(node)) continue; if (node is WMContainer child) foreach (var descendant in child.Controls) pending.Push(descendant); }
        return seen.Count;
    }
    private static MenuItem Menu(string icon, string label, Func<Task> action)
    { var item = new MenuItem { Header = label, Icon = new PhosphorIcon(icon) { Width = 15, Height = 15 } }; item.Click += async (_, _) => await action(); return item; }
    private static Button ActionButton(string icon, string? text, string label, Action action)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new PhosphorIcon(icon) { Width = 14, Height = 14 });
        if (text is not null) content.Children.Add(new TextBlock { Text = text, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content, Foreground = Brush("#697789"), Padding = new Thickness(0), BorderThickness = new Thickness(0), Classes = { "tool" },
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, label); ToolTip.SetTip(button, label); button.Click += (_, _) => action(); return button;
    }
    private static Button Icon(string icon, string label, string id, Action action, int size = 24)
    { var button = ActionButton(icon, null, label, action); button.Width = button.Height = button.MinHeight = size; AutomationProperties.SetAutomationId(button, id); return button; }
    private static string DisplayName(IWMControl node) => string.IsNullOrWhiteSpace(node.Name) ? node switch { WMContainer => "未命名容器", WMText => "未命名文字", WMLogo => "未命名图标", _ => "未命名分割线" } : node.Name;
    private static string NodeIcon(IWMControl node) => node switch { WMContainer => "folder", WMText => "text-t", WMLogo => "image", _ => "minus" };
    private static IBrush Brush(string color) => new SolidColorBrush(global::Avalonia.Media.Color.Parse(color));
    private sealed record LayerRow(Border View, string? Parent, int Index, int Depth, Action<bool> Select);
    private sealed record RowStamp(string Id, string? Parent, Type Kind, string? Name, bool Visible, bool Locked);
    private static IReadOnlyList<RowStamp> SnapshotRows(WMCanvas canvas)
    {
        var result = new List<RowStamp>(); var seen = new HashSet<IWMControl>(ReferenceEqualityComparer.Instance);
        void Append(IReadOnlyList<IWMControl> nodes, string? parent)
        {
            foreach (var node in nodes)
            {
                if (!seen.Add(node)) continue;
                result.Add(new(node.ID, parent, node.GetType(), node.Name, node.Enabled, node.IsLocked));
                if (node is WMContainer container) Append(container.Controls, node.ID);
            }
        }
        Append(canvas.Children, null); return result;
    }
    public void Dispose() { if (disposed) return; disposed = true; EndDrag(); editor = null; }
}
