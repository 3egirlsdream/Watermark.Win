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
    public bool MobileStyle { get; }
    private readonly global::Avalonia.Controls.Primitives.Popup mobileMenu = new() { ShouldUseOverlayLayer = true, IsLightDismissEnabled = true, OverlayDismissEventPassThrough = false };
    public bool TryHandleBack() { if (mobileMenu.IsOpen) { mobileMenu.IsOpen = false; return true; } if (dragPointer is not null) { EndDrag(); return true; } return false; }
    public bool AllowRootTailDrop { get; set; }
    public bool IsDragging => dragPointer is not null || componentDragType is not null;
    internal bool IsInteracting => IsDragging || desktopContextMenu is { IsOpen: true } || desktopAddMenu is { IsOpen: true };
    internal bool UseCompactDesktopActions { get; set; }
    public bool IsBusy { get; private set; }
    public event Action? BusyChanged;
    public event Action? InteractionEnded;
    public event Action<string>? Failed;
    private readonly Button pickPhotos;
    public Func<string?, Task>? PickCollagePhotosRequested { get; set; }
    public bool ReorderPhotoAssignments { get; set; }

    public Func<Type, string?, Task>? AddRequested { get; set; }
    public Func<string, int, Task<bool>> ConfirmDeleteAsync { get; set; } = (_, _) => Task.FromResult(false);
    public Func<WMDesignSceneFrame?> GetFrame { get; set; } = () => null;

    public DesignerLayerTree(bool mobileStyle = false, bool showAddMenu = true)
    {
        MobileStyle = mobileStyle;
        RowDefinitions = new RowDefinitions(mobileStyle ? "52,*" : "48,*"); Background = Brush("#F8F9FB"); Focusable = true;
        if (!MobileStyle)
        {
            IsTabStop = false;
            UseLayoutRounding = false;
            TextElement.SetFontFamily(this, DesktopColorTypography.Family);
        }
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(mobileStyle ? 16 : 14, 0, 10, 0) };
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        var heading = new TextBlock { Text = "图层", FontSize = 13, FontWeight = MobileStyle ? FontWeight.Bold : (FontWeight)750 };
        if (!MobileStyle)
        {
            heading.Foreground = Brush("#263241");
            heading.Height = heading.LineHeight = 19.5;
            count.Height = count.LineHeight = 16.5;
            count.Margin = new Thickness(0, 1, 0, 0);
        }
        title.Children.Add(heading); title.Children.Add(count); header.Children.Add(title);
        pickPhotos = ActionButton("images", "批量选图", "批量选图", () => _ = PickPhotosAsync(null));
        pickPhotos.IsVisible = false;
        pickPhotos.Height = pickPhotos.MinHeight = 26;
        pickPhotos.Padding = new Thickness(8, 0);
        pickPhotos.CornerRadius = new CornerRadius(6);
        pickPhotos.Background = StudioTheme.AccentSoft;
        pickPhotos.Foreground = StudioTheme.Accent;
        pickPhotos.BorderBrush = StudioTheme.AccentBorder;
        pickPhotos.BorderThickness = new Thickness(1);
        pickPhotos.Cursor = new Cursor(StandardCursorType.Hand);
        Grid.SetColumn(pickPhotos, 1);
        header.Children.Add(pickPhotos);
        if (showAddMenu)
        {
            var add = ActionButton("plus", "添加", "添加图层", () => { }); add.Padding = new Thickness(7, 0); add.Height = add.MinHeight = 30;
            var commands = new[] { ("bounding-box", "容器", typeof(WMContainer)), ("text-t", "文字", typeof(WMText)),
                ("shapes", "图标", typeof(WMLogo)), ("minus", "分割线", typeof(WMLine)) };
            if (MobileStyle) add.Click += (_, _) => OpenMobileMenu(add, commands.Select(item => (item.Item1, item.Item2, (Func<Task>)(() => AddAsync(item.Item3, null)))));
            else ConfigureDesktopAdd(add, commands.Select(item => Menu(item.Item1, item.Item2, () => AddAsync(item.Item3, null))));
            Grid.SetColumn(add, 2); header.Children.Add(add);
        }
        Children.Add(new Border { Child = header, BorderBrush = Brush("#DCE1E8"), BorderThickness = new Thickness(0, 0, 0, 1) });
        scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        if (!MobileStyle)
        {
            scroll.AllowAutoHide = false;
            scroll.VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
            scroll.Classes.Add("desktop-webview-scroll");
        }
        Grid.SetRow(scroll, 1); Children.Add(scroll);
        if (MobileStyle) Children.Add(mobileMenu);
        hoverTimer.Tick += (_, _) => ExpandHovered();
        scrollTimer.Tick += (_, _) => AutoScroll();
        LayoutUpdated += (_, _) => RefreshDropAfterLayout();
        if (!MobileStyle) RegisterComponentDropHandlers();
    }

    public void Present(WMTemplateEditorState? state)
    {
        if (disposed) return;
        var changedDocument = !ReferenceEquals(editor, state);
        if (changedDocument)
        {
            if (editor is not null) editor.Changed -= CancelDocumentDrag;
            mobileMenu.IsOpen = false; EndDrag(); collapsed.Clear(); editingId = null; rowStamps = []; editor = state;
            if (editor is not null) editor.Changed += CancelDocumentDrag;
            else
            {
                CloseDesktopMenus();
                body.Children.Clear(); rows.Clear(); slots.Clear(); renameBox = null;
                count.Text = "0";
            }
        }
        pickPhotos.IsVisible = !ReorderPhotoAssignments && state?.Draft.PosterManifest.Kind == WMTemplateKind.Collage && PickCollagePhotosRequested is not null;
        pickPhotos.IsEnabled = pickPhotos.IsVisible && WMCollageTemplate.Frames(state!.Draft).Any(f => !f.IsLocked && string.IsNullOrEmpty(f.Path));
        Refresh(changedDocument, preserveRename: true);
    }

    // A drop belongs to the draft at pointer-down. Undo/redo and other edits
    // must release its capture before the old pointer-up can move a new draft.
    private void CancelDocumentDrag() { if (dragPointer is not null) EndDrag(); }

    private async Task PickPhotosAsync(string? target)
    {
        if (!CanEdit || PickCollagePhotosRequested is not { } pick) return;
        try { await pick(target); }
        catch (Exception ex) { Failed?.Invoke(ex.Message); }
    }

    private bool CanEdit => !disposed && editor is not null && !IsBusy && !editor.IsTransactionActive && IsEffectivelyEnabled;
    private IWMControl? Find(string id) => editor is null ? null : WMControlTree.Find(editor.Draft, id);
    private void Refresh(bool force = false, bool preserveRename = false)
    {
        if (editor is null || disposed) return;
        var next = SnapshotRows(editor.Draft);
        if (!force && (preserveRename || editingId is null && renameBox is null) && rowStamps.SequenceEqual(next))
        {
            foreach (var (id, row) in rows) row.Select(editor.SelectedControlId == id);
            return;
        }
        rowStamps = next;
        mobileMenu.IsOpen = false;
        CloseDesktopMenus();
        rebuilding = true;
        try
        {
            body.Children.Clear(); rows.Clear(); slots.Clear(); renameBox = null;
            count.Text = WMControlTree.Flatten(editor.Draft).Count.ToString();
            var visited = new HashSet<IWMControl>(ReferenceEqualityComparer.Instance);
            if (editor.Draft.Children.Count > 0 || MobileStyle) Append(editor.Draft.Children, null, 0, visited);
            if (editor.Draft.Children.Count == 0 && !MobileStyle) body.Children.Add(DesktopEmpty());
            else if (editor.Draft.Children.Count == 0) body.Children.Add(new StackPanel { Margin = new Thickness(0, 32), Spacing = 10,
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
            if (node is WMContainer container && !IsPhotoFrame(node) && !collapsed.Contains(node.ID)) Append(container.Controls, node.ID, depth + 1, visited);
        }
        AddSlot(parent, nodes.Count, depth);
    }

    private void AddSlot(string? parent, int index, int depth)
    {
        var indent = new Thickness(12 + depth * 14, 0, 6, 0);
        var slot = new Border { Height = 5, Background = Brushes.Transparent };
        if (MobileStyle) slot.Margin = indent;
        else
        {
            slot.UseLayoutRounding = false;
            slot.Child = new Border
            {
                Height = 2, Margin = indent, VerticalAlignment = VerticalAlignment.Center,
                CornerRadius = new(1), IsHitTestVisible = false
            };
        }
        AutomationProperties.SetAutomationId(slot, $"layer-drop-slot-{parent ?? "root"}-{index}");
        body.Children.Add(slot); slots.Add((slot, parent, index));
    }

    private void AddRow(IWMControl node, string? parent, int index, int depth)
    {
        var id = node.ID; var selected = editor!.SelectedControlId == id;
        var displayName = DisplayName(node);
        var photo = node is WMContainer frame && IsPhotoFrame(node)
            ? string.IsNullOrEmpty(frame.Path) ? "未选照片" : Path.GetFileName(frame.Path)
            : null;
        var row = new Border { Height = MobileStyle ? 44 : photo is null ? 32 : 40, Padding = new Thickness(3 + depth * 14, 0, 3, 0), CornerRadius = new CornerRadius(5),
            Background = Brush(selected ? "#DFEAFA" : "#00FFFFFF"), Focusable = true };
        if (!MobileStyle) SetDesktopRowFocusStyle(row);
        AutomationProperties.SetAutomationId(row, "layer-row-" + id); AutomationProperties.SetName(row, displayName);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(MobileStyle ? "28,22,24,*,Auto" : "18,16,18,*,Auto"), ColumnSpacing = 3 };
        Button? toggle = null;
        if (node is WMContainer && photo is null)
        {
            var isCollapsed = collapsed.Contains(id);
            var label = MobileStyle ? "折叠或展开容器" : isCollapsed ? "展开容器" : "收起容器";
            toggle = Icon(isCollapsed ? "caret-right" : "caret-down", label, "collapse-" + id, () => ToggleCollapsed(id), MobileStyle ? 28 : 18);
            if (!MobileStyle)
            {
                StyleDesktopRowButton(toggle, selected ? "#164F9B" : "#3D4959");
                ToolTip.SetTip(toggle, isCollapsed ? "展开" : "收起");
            }
            grid.Children.Add(toggle);
        }
        var gripSize = MobileStyle ? 14 : UsesWindowsDesktopStyle ? 10 : 11;
        var grip = new PhosphorIcon("dots-six") { Width = gripSize, Height = gripSize, RenderTransform = new RotateTransform(90), RenderTransformOrigin = RelativePoint.Center,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(grip, Brush("#98A2AF"));
        var drag = new Border { Width = MobileStyle ? 22 : 16, Background = Brushes.Transparent, Child = grip, Opacity = node.IsLocked ? .45 : 1 };
        if (node.IsLocked || !UsesWindowsDesktopStyle) drag.Cursor = new Cursor(node.IsLocked ? StandardCursorType.No : StandardCursorType.SizeAll);
        if (!MobileStyle) ConfigureDesktopLayerDrag(row, drag, id, node.IsLocked);
        else drag.PointerPressed += (_, e) => StartDrag(id, drag, e);
        AutomationProperties.SetAutomationId(drag, "drag-" + id); AutomationProperties.SetName(drag, node.IsLocked ? "图层已锁定" : "拖动图层");
        Grid.SetColumn(drag, 1); grid.Children.Add(drag);
        var symbol = new PhosphorIcon(photo is not null ? "frame-corners" : NodeIcon(node)) { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center, Opacity = node.Enabled ? 1 : .48 };
        if (!MobileStyle) symbol.HorizontalAlignment = HorizontalAlignment.Left;
        TextElement.SetForeground(symbol, selected ? StudioTheme.Accent : NodeTint(node));
        Grid.SetColumn(symbol, 2); grid.Children.Add(symbol);
        TextBlock? caption = null;
        if (editingId == id)
        {
            renameBox = new TextBox { Text = UsesWindowsDesktopStyle ? SingleLineLayerName(displayName) : displayName,
                Height = MobileStyle ? 40 : 24, MinHeight = MobileStyle ? 40 : 24, Padding = new Thickness(5, 0), FontSize = 12,
                VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderBrush = Brush("#4F83CC") };
            if (!MobileStyle)
            {
                renameBox.MinWidth = 0;
                renameBox.LineHeight = 18;
                if (UsesWindowsDesktopStyle) ConfigureWindowsLayerNameBox(renameBox);
                renameBox.Classes.Add("desktop-layer-name");
            }
            AutomationProperties.SetName(renameBox, "图层名称");
            AutomationProperties.SetAutomationId(renameBox, "rename-" + id);
            var input = renameBox;
            input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitRename(id, input.Text); e.Handled = true; }
                else if (e.Key == Key.Escape) { editingId = null; Refresh(); e.Handled = true; } };
            input.LostFocus += (_, _) =>
            {
                if (!rebuilding && editingId == id && !ReferenceEquals(desktopContextRename, input))
                    CommitRename(id, input.Text);
            };
            Grid.SetColumn(input, 3); grid.Children.Add(input);
        }
        else
        {
            var name = caption = new TextBlock { Text = UsesWindowsDesktopStyle ? NativeCssTextBlock.CollapseWhitespace(displayName) : displayName,
                FontSize = MobileStyle ? 13 : 12, Foreground = Brush(selected ? "#164F9B" : "#3D4959"),
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = node.Enabled ? 1 : .48 };
            if (!MobileStyle) name.Height = name.LineHeight = 18;
            if (UsesWindowsDesktopStyle) name.FontFamily = WindowsLayerNameFont;
            Control title = name;
            if (photo is not null)
            {
                var detail = new TextBlock { Text = photo, FontSize = 10, Foreground = StudioTheme.InkSecondary,
                    TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, Opacity = node.Enabled ? 1 : .48 };
                title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, detail } };
                AutomationProperties.SetName(row, $"{displayName} · {photo}");
            }
            ToolTip.SetTip(title, photo is null ? displayName : $"{displayName} · {photo}");
            title.DoubleTapped += (_, e) => { BeginRename(id); e.Handled = true; };
            Grid.SetColumn(title, 3); grid.Children.Add(title);
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        var copy = Icon("copy", "复制图层", "copy-" + id, () => Duplicate(id));
        var delete = Icon("trash", "删除图层", "delete-" + id, () => _ = DeleteAsync(id));
        var eye = Icon(node.Enabled ? "eye" : "eye-slash", "显示或隐藏图层", "visible-" + id, () => ToggleVisibility(id), MobileStyle ? 40 : 24);
        var lockBtn = Icon(node.IsLocked ? "lock" : "lock-open", "锁定或解锁图层", "lock-" + id, () => ToggleLock(id), MobileStyle ? 40 : 24);
        Button? more = null;
        if (!MobileStyle) { actions.Children.Add(copy); actions.Children.Add(delete); }
        actions.Children.Add(eye);
        actions.Children.Add(lockBtn);
        if (MobileStyle) actions.Children.Add(Icon("dots-three", "更多图层操作", "more-" + id, () => ShowContext(id), 40));
        else
        {
            if (UseCompactDesktopActions)
            {
                more = Icon("dots-three", "更多图层操作", "more-" + id, () => ShowContext(id));
                actions.Children.Add(more);
            }
            foreach (var action in actions.Children.OfType<Button>()) StyleDesktopRowButton(action, "#697789");
        }
        Grid.SetColumn(actions, 4); grid.Children.Add(actions); row.Child = grid;
        void ShowActions(bool show)
        {
            if (MobileStyle) return;
            var compact = HasCompactActions(row);
            if (more is not null) more.IsVisible = compact && (show || !node.Enabled || node.IsLocked);
            copy.IsVisible = delete.IsVisible = !compact && show;
            eye.IsVisible = !compact && (show || !node.Enabled);
            lockBtn.IsVisible = !compact && (show || node.IsLocked);
        }
        void UpdateActions() => ShowActions(selected || row.IsPointerOver || (!MobileStyle && row.IsKeyboardFocusWithin));
        ShowActions(selected); row.PointerEntered += (_, _) => { ShowActions(true); if (!selected && candidate?.View != row) row.Background = Brush("#EEF1F5"); };
        row.PointerExited += (_, _) => { UpdateActions(); if (!selected && candidate?.View != row) row.Background = Brushes.Transparent; };
        if (!MobileStyle)
        {
            if (more is not null) row.SizeChanged += (_, _) => UpdateActions();
            row.PropertyChanged += (_, e) => { if (e.Property == IsKeyboardFocusWithinProperty) UpdateActions(); };
        }
        row.PointerPressed += (_, e) =>
        {
            if ((e.Pointer.Type == PointerType.Touch || e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) && e.Source is Control source
                && !source.GetSelfAndVisualAncestors().Any(v => v is Button or TextBox || ReferenceEquals(v, drag)))
            {
                editor?.Select(id);
                if (rows.TryGetValue(id, out var current))
                    current.View.Focus(MobileStyle ? NavigationMethod.Unspecified : NavigationMethod.Pointer);
            }
        };
        row.KeyDown += async (_, e) =>
        {
            if (e.Source is TextBox) return;
            if (e.Key == Key.F2) { BeginRename(id); e.Handled = true; }
            else if (e.Key is Key.Delete or Key.Back) { e.Handled = true; await DeleteAsync(id); }
            else if (e.Key is Key.Left or Key.Right && node is WMContainer && !IsPhotoFrame(node)) { SetCollapsed(id, e.Key == Key.Left); e.Handled = true; }
            else if (e.Key is Key.Enter or Key.Space) { editor?.Select(id); e.Handled = true; }
        };
        row.ContextRequested += (_, e) => { ShowContext(id); e.Handled = true; };
        rows[id] = new(row, parent, index, depth, value =>
        {
            selected = value; row.Background = value ? Brush("#DFEAFA") : row.IsPointerOver ? Brush("#EEF1F5") : Brushes.Transparent;
            if (caption is not null) caption.Foreground = Brush(value ? "#164F9B" : "#3D4959");
            if (!MobileStyle)
            {
                TextElement.SetForeground(symbol, value ? StudioTheme.Accent : NodeTint(node));
                if (toggle is not null) toggle.Foreground = value ? StudioTheme.Accent : Brush("#475569");
            }
            UpdateActions();
        });
        if (dragging && draggedId == id && !MobileStyle)
        {
            draggedRow = row;
            row.Opacity = 0.55;
        }
        body.Children.Add(row);
    }

    private void SetCollapsed(string id, bool value)
    {
        var changed = value ? collapsed.Add(id) : collapsed.Remove(id);
        if (MobileStyle)
        {
            Refresh(true);
            if (rows.TryGetValue(id, out var row)) row.View.Focus();
        }
        else if (changed) RefreshDesktopCollapse(id);
    }
    private void ToggleCollapsed(string id) => SetCollapsed(id, !collapsed.Contains(id));

    public void BeginRename(string id)
    {
        if (!CanEdit || Find(id) is null) return;
        editor!.Select(id); editingId = id; Refresh();
        if (renameBox is { } input) Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(renameBox, input)) return;
            input.Focus();
            if (UsesWindowsDesktopStyle)
            {
                var end = input.Text?.Length ?? 0;
                input.SelectionStart = input.SelectionEnd = end;
                input.CaretIndex = end;
            }
            else input.SelectAll();
        });
    }

    public void CommitPendingRename()
    {
        if (!CanEdit || editingId is not { } id || renameBox is not { } input) return;
        var restoreFocus = input.IsFocused;
        CommitRename(id, input.Text);
        if (restoreFocus && rows.TryGetValue(id, out var row)) row.View.Focus();
    }

    private void CommitRename(string id, string? text)
    {
        if (editingId != id) return; editingId = null;
        if (UsesWindowsDesktopStyle && Find(id) is { } node)
        {
            var originalName = DisplayName(node);
            // The single-line editor strips CR and LF from its display. Keep the original
            // value when the displayed name has not been edited.
            if (text == SingleLineLayerName(originalName)) text = originalName;
        }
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
            TemplateLayerCommands.Duplicate(editor!, id); Refresh();
        }
        catch (Exception ex) { Failed?.Invoke(ex.Message); }
    }
    public Task DeleteAsync(string id) => DeleteAsync(id, ConfirmDeleteAsync);

    public async Task DeleteAsync(string id, Func<string, int, Task<bool>> confirm)
    {
        if (!CanEdit || Find(id) is not { } node) return;
        var origin = editor!;
        try
        {
            await TemplateLayerCommands.DeleteAsync(origin, id, async (name, descendants) =>
            {
                IsBusy = true; BusyChanged?.Invoke();
                try { return await confirm(name, descendants); }
                finally { IsBusy = false; BusyChanged?.Invoke(); }
            }, () => ReferenceEquals(origin, editor) && CanEdit);
            Refresh();
        }
        catch (Exception ex) { if (!disposed) Failed?.Invoke(ex.Message); }
    }
    private async Task AddAsync(Type type, string? parent)
    {
        if (!CanEdit) return;
        try { if (AddRequested is not null) await AddRequested(type, parent); }
        catch (Exception ex) { if (!disposed) Failed?.Invoke(ex.Message); }
    }
    private bool HasCompactActions(Border row) => !MobileStyle && UseCompactDesktopActions && row.Bounds.Width is > 0 and < 192;

    private void ToggleVisibility(string id) => Mutate(id, "切换图层可见性", node => node.Enabled = !node.Enabled, WMTemplateChangeKind.Paint);

    private void ToggleLock(string id) => Mutate(id, "切换图层锁定", node => node.IsLocked = !node.IsLocked, WMTemplateChangeKind.Selection);

    private void ShowContext(string id)
    {
        if (!CanEdit || Find(id) is not { } node) return;
        var activeRename = UsesWindowsDesktopStyle && editingId == id && renameBox is { IsFocused: true }
            ? renameBox : null;
        if (activeRename is null) { editor!.Select(id); Refresh(); }
        if (!rows.TryGetValue(id, out var current)) return;
        var items = new List<MenuItem> { ContextCommand("pencil", "重命名", () => { BeginRename(id); return Task.CompletedTask; }),
            ContextCommand("copy", "复制", () => { Duplicate(id); return Task.CompletedTask; }) };
        if (HasCompactActions(current.View))
        {
            items.Add(ContextCommand(node.Enabled ? "eye-slash" : "eye", node.Enabled ? "隐藏图层" : "显示图层",
                () => { ToggleVisibility(id); return Task.CompletedTask; }));
            items.Add(ContextCommand(node.IsLocked ? "lock-open" : "lock", node.IsLocked ? "解锁图层" : "锁定图层",
                () => { ToggleLock(id); return Task.CompletedTask; }));
        }
        if (node is WMContainer { IsLocked: false } photo && IsPhotoFrame(node) && PickCollagePhotosRequested is not null)
            items.Add(ContextCommand("frame-corners", string.IsNullOrEmpty(photo.Path) ? "选择照片" : "更换照片", () => PickPhotosAsync(id)));
        if (node is WMContainer { IsLocked: false } && !IsPhotoFrame(node))
        {
            if (WMControlTree.FindParent(editor!.Draft, id) is null)
                items.Add(ContextCommand("bounding-box", "添加子容器到此容器", () => AddAsync(typeof(WMContainer), id)));
            foreach (var (type, label, icon) in new[] { (typeof(WMText), "添加文字到此容器", "text-t"), (typeof(WMLogo), "添加图片到此容器", "shapes"), (typeof(WMLine), "添加线条到此容器", "minus") })
                items.Add(ContextCommand(icon, label, () => AddAsync(type, id)));
        }
        if (WMControlTree.FindParent(editor!.Draft, id) is not null)
        {
            if (node.Style.Position == WMPosition.Absolute)
                items.Add(ContextCommand("rows", "加入自动布局 (Flex)", () => { Mutate(id, "加入自动布局", n => { n.Style.Position = WMPosition.Static; n.Style.Top = n.Style.Right = n.Style.Bottom = n.Style.Left = null; n.Style.Transform = new WMTransform(); }, WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint); return Task.CompletedTask; }));
            else
                items.Add(ContextCommand("bounding-box", "改为自由定位", () => { Mutate(id, "改为自由定位", n => { n.Style.Position = WMPosition.Absolute; n.Style.Left ??= WMStyleLength.Percent(0); n.Style.Top ??= WMStyleLength.Percent(0); }, WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint); return Task.CompletedTask; }));
        }
        items.Add(ContextCommand("trash", "删除", () => DeleteAsync(id)));
        if (MobileStyle)
        {
            OpenMobileMenu(current.View, items.Select(item => (item.Icon is Control { Tag: string icon } ? icon : "dots-three", item.Header?.ToString() ?? "", (Func<Task>)(() => { item.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); return Task.CompletedTask; }))));
        }
        else OpenDesktopContext(current.View, items, activeRename);

        MenuItem ContextCommand(string icon, string label, Func<Task> action) => Menu(icon, label, () =>
        {
            if (activeRename is not null && ReferenceEquals(renameBox, activeRename)) CommitPendingRename();
            return action();
        });
    }
    private void OpenMobileMenu(Control target, IEnumerable<(string Icon, string Label, Func<Task> Action)> commands)
    {
        mobileMenu.IsOpen = false;
        var panel = new StackPanel { MinWidth = 170, Spacing = 2 };
        foreach (var command in commands)
        {
            var button = ActionButton(command.Icon, command.Label, command.Label, () => { }); button.MinHeight = 40; button.Padding = new Thickness(12, 0); button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Click += async (_, _) => { mobileMenu.IsOpen = false; try { await command.Action(); } catch (Exception ex) { Failed?.Invoke(ex.Message); } }; panel.Children.Add(button);
        }
        mobileMenu.Child = new Border { Child = panel, Background = Brushes.White, CornerRadius = new CornerRadius(10), Padding = new Thickness(6) };
        mobileMenu.PlacementTarget = target; mobileMenu.IsOpen = true;
    }

    private static MenuItem Menu(string icon, string label, Func<Task> action)
    { var item = new MenuItem { Header = label, Icon = new PhosphorIcon(icon) { Width = 15, Height = 15, Tag = icon } }; item.Click += async (_, _) => await action(); return item; }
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
    private static string DisplayName(IWMControl node) => TemplateLayerCommands.DisplayName(node);
    private bool IsPhotoFrame(IWMControl node) => editor is not null && WMCollageTemplate.IsFrame(editor.Draft, node);

    private static string NodeIcon(IWMControl node) => node switch { WMContainer => "bounding-box", WMText => "text-t", WMLogo => "shapes", _ => "minus" };
    private static IBrush NodeTint(IWMControl node) => node switch
    {
        WMContainer => StudioTheme.ContainerTint,
        WMText => StudioTheme.TextTint,
        WMLogo => StudioTheme.LogoTint,
        _ => StudioTheme.LineTint
    };
    private static IBrush Brush(string color) => new SolidColorBrush(global::Avalonia.Media.Color.Parse(color));
    private sealed record LayerRow(Border View, string? Parent, int Index, int Depth, Action<bool> Select);
    private sealed record RowStamp(string Id, string? Parent, Type Kind, string? Name, bool Visible, bool Locked, string? Photo);
    private static IReadOnlyList<RowStamp> SnapshotRows(WMCanvas canvas)
    {
        var result = new List<RowStamp>(); var seen = new HashSet<IWMControl>(ReferenceEqualityComparer.Instance);
        void Append(IReadOnlyList<IWMControl> nodes, string? parent)
        {
            foreach (var node in nodes)
            {
                if (!seen.Add(node)) continue;
                result.Add(new(node.ID, parent, node.GetType(), node.Name, node.Enabled, node.IsLocked,
                    node is WMContainer frame && WMCollageTemplate.IsFrame(canvas, node) ? frame.Path ?? "" : null));
                if (node is WMContainer container) Append(container.Controls, node.ID);
            }
        }
        Append(canvas.Children, null); return result;
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true; mobileMenu.IsOpen = false; CloseDesktopMenus(); EndDrag();
        desktopHandCursors.Dispose();
        if (editor is not null) editor.Changed -= CancelDocumentDrag;
        editor = null;
    }
}
