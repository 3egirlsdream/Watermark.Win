using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Razor.Components.Mac.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private WMTemplateEditorState? keyboardEditor;
    private string? keyboardControlId;
    private bool spacePressed, spacePanning;
    private bool desktopFocusVisible, inheritDesktopOutlineOnPress;
    private Interactive? desktopPointerHost;
    private static readonly Pen desktopFocusOutline = new(new SolidColorBrush(global::Avalonia.Media.Color.FromArgb(140, 39, 110, 199)), 2);
    public event Action<string>? RenameRequested;
    public event Action<string>? DeleteRequested;
    public event Action? SaveRequested;

    public void CommitKeyboardMove() => FinishKeyboardMove(true);

    private void FinishKeyboardMove(bool commit)
    {
        var owner = keyboardEditor; keyboardEditor = null; keyboardControlId = null;
        if (owner?.IsTransactionActive != true) return;
        var wasApplying = applyingGesture; applyingGesture = true;
        try
        {
            if (commit) owner.CommitTransaction(reuseLatestPreview: owner.Draft.LayoutSchemaVersion >= WMLayoutMigration.V3SchemaVersion);
            else owner.CancelTransaction();
        }
        finally { applyingGesture = wasApplying; }
    }

    private void MoveSelected(Key key, double step)
    {
        if (Editor is not { SelectedControlId: { } id } owner || frame is null
            || activePointer is not null || touches.Count != 0) return;
        if (keyboardEditor is not null && (!ReferenceEquals(owner, keyboardEditor) || keyboardControlId != id)) CommitKeyboardMove();
        var layer = frame.Layers.FirstOrDefault(layer => layer.NodeId == id);
        if (layer is null || !IsLayerVisible(layer) || IsLocked(layer)
            || LiveControl(id) is not { Style.Position: WMPosition.Absolute } control) return;
        if (owner.IsTransactionActive && keyboardEditor is null) return;
        var bounds = layer.Bounds;
        if (bounds.ParentWidth <= 0 || bounds.ParentHeight <= 0) return;
        var transform = control.Style.Transform;
        var x = transform.OffsetXPercent + (key == Key.Left ? -step : key == Key.Right ? step : 0) / bounds.ParentWidth * 100;
        var y = transform.OffsetYPercent + (key == Key.Up ? -step : key == Key.Down ? step : 0) / bounds.ParentHeight * 100;
        var flat = owner.Draft.LayoutSchemaVersion >= WMLayoutMigration.V3SchemaVersion;
        var kind = flat ? WMTemplateChangeKind.Layout : WMTemplateChangeKind.Geometry;
        (x, y) = MacCanvasBoundary.ClampOffsets(bounds, Math.Clamp(x, -100, 100), Math.Clamp(y, -100, 100), transform.ScaleX, transform.ScaleY, transform.Rotation);
        if (x.Equals(transform.OffsetXPercent) && y.Equals(transform.OffsetYPercent)) return;
        applyingGesture = true;
        try
        {
            if (keyboardEditor is null)
            {
                keyboardEditor = owner; keyboardControlId = id;
                owner.BeginTransaction("键盘移动", kind, [id]);
            }
            owner.Mutate("键盘移动", () =>
            {
                if (flat)
                    MacCanvasTransform.ApplyV3Drag(owner.Draft, control, bounds, ConstraintBounds(),
                        (x - transform.OffsetXPercent) * bounds.ParentWidth / 100,
                        (y - transform.OffsetYPercent) * bounds.ParentHeight / 100);
                else
                    (transform.OffsetXPercent, transform.OffsetYPercent) = (x, y);
            }, kind, [id]);
        }
        finally { applyingGesture = false; }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (disposed || !IsEffectivelyEnabled || e.Handled) return;
        if (e.Key == Key.Escape && DismissAnchorOffer()) { e.Handled = true; return; }
        DismissAnchorOffer();
        if (IsFocused && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0
            && e.Key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin))
            SetDesktopFocusVisible(true);
        if (e.Key is Key.LeftAlt or Key.RightAlt) { snapAltPressed = true; ClearSnapGuides(); e.Handled = true; return; }
        if (e.Key == Key.Escape && IsInteracting) { CancelGesture(); e.Handled = true; return; }
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        { MoveSelected(e.Key, e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1); e.Handled = true; return; }
        CommitKeyboardMove();
        if (e.Key == Key.Space)
        {
            if (AllowViewportPan && !spacePressed)
            {
                spacePressed = true;
                RefreshDesktopCursor();
                if (HidesDesktopSelection) InvalidateVisual();
            }
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && Editor?.SelectedControlId is { } rename && RenameRequested is not null)
        { RenameRequested(rename); e.Handled = true; return; }
        if (e.Key is Key.Delete or Key.Back && Editor?.SelectedControlId is { } delete && DeleteRequested is not null)
        { DeleteRequested(delete); e.Handled = true; return; }
        if (!(e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))) return;
        switch (e.Key)
        {
            case Key.OemPlus: case Key.Add: SetZoom(Math.Round(zoom + .1, 3)); break;
            case Key.OemMinus: case Key.Subtract: SetZoom(Math.Round(zoom - .1, 3)); break;
            case Key.D0: case Key.NumPad0: Fit(); break;
            case Key.D when Editor?.SelectedControlId is { } id: TemplateLayerCommands.Duplicate(Editor, id, appendCopySuffix: false, ConstraintBounds()); break;
            case Key.Z when Editor is not null: if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) Editor.Redo(); else Editor.Undo(); break;
            case Key.Y when Editor is not null: Editor.Redo(); break;
            case Key.S when SaveRequested is not null: SaveRequested(); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key is Key.LeftAlt or Key.RightAlt) { snapAltPressed = false; e.Handled = true; return; }
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down) { CommitKeyboardMove(); e.Handled = true; }
        else if (e.Key == Key.Space)
        {
            if (HidesDesktopSelection) InvalidateVisual();
            spacePressed = false;
            if (spacePanning) CancelGesture(); else RefreshDesktopCursor();
            e.Handled = true;
        }
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        SetDesktopFocusVisible(false);
        spacePressed = false; CommitKeyboardMove(); CancelGesture(); base.OnLostFocus(e);
    }

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        SetDesktopFocusVisible(e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (DesktopDesignerViewport && this.GetVisualParent() is Interactive parent)
        {
            desktopPointerHost = parent;
            parent.AddHandler(PointerPressedEvent, RememberDesktopPointerFocus, RoutingStrategies.Tunnel);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        desktopPointerHost?.RemoveHandler(PointerPressedEvent, RememberDesktopPointerFocus);
        desktopPointerHost = null;
        inheritDesktopOutlineOnPress = false;
        cursorPosition = null;
        DismissAnchorOffer();
        SetDesktopFocusVisible(false);
        CancelGesture();
        base.OnDetachedFromVisualTree(e);
    }

    private void RememberDesktopPointerFocus(object? sender, PointerPressedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, this)) return;
        inheritDesktopOutlineOnPress = false;
        if (IsFocused || e.Pointer.Type == PointerType.Touch) return;
        // The source's tunnel handler moves focus before OnPointerPressed runs.
        var previous = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        inheritDesktopOutlineOnPress = previous is null
            || previous is InputElement origin && origin.Classes.Contains(":focus-visible")
            || previous is Visual scope && scope.IsVisualAncestorOf(this);
    }

    private void SetDesktopFocusVisible(bool visible)
    {
        if (!DesktopDesignerViewport || desktopFocusVisible == visible) return;
        desktopFocusVisible = visible;
        InvalidateVisual();
    }
}
