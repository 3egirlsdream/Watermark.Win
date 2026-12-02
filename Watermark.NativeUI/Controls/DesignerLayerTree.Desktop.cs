using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesignerLayerTree
{
    private const double AddTriggerWidth = 74.09375;
    private const double AddMenuWidth = 127;
    private static readonly Thickness MenuShadowInsets = new(16, 12, 16, 36);
    private readonly DesktopHandCursors desktopHandCursors = new();
    private Border? activeDesktopGrip;
    private string? lastDesktopPressId;
    private bool lastDesktopPressDragged;
    private FontFamily? windowsLayerNameFont;
    private ContextMenu? desktopAddMenu;
    private ContextMenu? desktopContextMenu;
    private TextBox? desktopContextRename;

    private bool UsesWindowsDesktopStyle => !MobileStyle && OperatingSystem.IsWindows();
    private FontFamily WindowsLayerNameFont => windowsLayerNameFont ??=
        NativeCssSystemFonts.Resolve(DesktopColorTypography.Family, FontWeight.Normal);

    private static string SingleLineLayerName(string name) => name.Replace("\r", "").Replace("\n", "");

    private static string FlattenInsertedLayerName(string text) =>
        text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');

    private void ConfigureWindowsLayerNameBox(TextBox input)
    {
        input.FontFamily = WindowsLayerNameFont;
        input.Classes.Add("windows-layer-name");
        input.ContextFlyout = null;
        input.ClearSelectionOnLostFocus = false;
        input.AddHandler(TextInputEvent, (_, e) =>
        {
            if (e.Text is { } text) e.Text = FlattenInsertedLayerName(text);
        }, RoutingStrategies.Tunnel);
        input.PastingFromClipboard += PasteWindowsLayerName;
    }

    private async void PasteWindowsLayerName(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox input || TopLevel.GetTopLevel(input)?.Clipboard is not { } clipboard) return;
        e.Handled = true;
        try
        {
            var text = await clipboard.TryGetTextAsync();
            if (!string.IsNullOrEmpty(text) && ReferenceEquals(renameBox, input) && CanEdit)
                input.SelectedText = FlattenInsertedLayerName(text);
        }
        catch (TimeoutException) { }
    }

    internal void RevealRenameCaret(LayerRenameTextPresenter presenter, Rect caret, double scaling)
    {
        if (dragPointer is not null || renameBox is not { IsFocused: true } input
            || !ReferenceEquals(presenter.FindAncestorOfType<TextBox>(), input)
            || scroll.Viewport.Height <= 0
            || presenter.TranslatePoint(caret.TopLeft, body) is not { } position)
            return;

        // The WebView reveals the caret line inside the field, with one DIP at either end.
        // Measure from the list body so repeated requests are independent of pending scroll layout.
        const double caretInset = 1;
        var top = body.Margin.Top + position.Y + caretInset;
        var bottom = top + Math.Max(0, caret.Height - 2 * caretInset);
        var offset = scroll.Offset;
        if (top < offset.Y)
            scroll.SetCurrentValue(ScrollViewer.OffsetProperty, offset.WithY(Math.Floor(top * scaling) / scaling));
        else if (bottom > offset.Y + scroll.Viewport.Height)
            scroll.SetCurrentValue(ScrollViewer.OffsetProperty, offset.WithY(Math.Ceiling((bottom - scroll.Viewport.Height) * scaling) / scaling));
    }

    private void ConfigureDesktopLayerDrag(Border row, Border grip, string id, bool locked)
    {
        if (UsesWindowsDesktopStyle)
        {
            grip.Height = 10;
            grip.VerticalAlignment = VerticalAlignment.Center;
        }
        ToolTip.SetTip(grip, locked ? "图层已锁定" : "拖动图层");
        if (locked) return;

        // Allow dragging from anywhere on an unlocked row (except buttons/rename TextBox) as well as the grip.
        row.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Source is Control source && !source.GetSelfAndVisualAncestors().Any(v => v is Button or TextBox))
            {
                var fromGrip = source.GetSelfAndVisualAncestors().Any(v => ReferenceEquals(v, grip));
                if (!fromGrip && e.ClickCount >= 2 && !lastDesktopPressDragged && lastDesktopPressId == id)
                {
                    lastDesktopPressId = null;
                    lastDesktopPressDragged = false;
                    BeginRename(id);
                    e.Handled = true;
                    return;
                }
                if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed)
                {
                    lastDesktopPressId = id;
                    lastDesktopPressDragged = false;
                    if (!fromGrip) editor?.Select(id);
                    StartDrag(id, grip, e, focusRow: !fromGrip);
                }
            }
        }, RoutingStrategies.Tunnel);
        if (UsesWindowsDesktopStyle)
        {
            grip.PointerEntered += (_, e) =>
            {
                if (!disposed && e.Pointer.Type != PointerType.Touch && activeDesktopGrip != grip)
                    grip.Cursor = desktopHandCursors.Get(grip, grabbing: false);
            };
        }
    }

    private void SetWindowsLayerGripPressed(Border grip)
    {
        activeDesktopGrip = grip;
        var cursor = desktopHandCursors.Get(this, grabbing: true);
        grip.Cursor = cursor;
        SetCurrentValue(CursorProperty, cursor);
    }

    private void ResetWindowsLayerGrip()
    {
        if (activeDesktopGrip is not { } grip) return;
        activeDesktopGrip = null;
        grip.Cursor = desktopHandCursors.Get(this, grabbing: false);
        ClearValue(CursorProperty);
    }

    private void PreserveWindowsLayerFocus(Action update)
    {
        if (!UsesWindowsDesktopStyle
            || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not Control focused
            || !focused.GetVisualAncestors().Contains(this)
            || AutomationProperties.GetAutomationId(focused) is not { Length: > 0 } focusId)
        {
            update();
            return;
        }

        var navigation = focused.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Pointer;
        var rename = ReferenceEquals(focused, renameBox) ? renameBox : null;
        var draft = rename?.Text;
        var caret = rename?.CaretIndex ?? 0;
        var start = rename?.SelectionStart ?? 0;
        var end = rename?.SelectionEnd ?? 0;
        update();

        // Rebuilding rows can replace the focused control without changing its layer or command.
        var replacement = this.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(control => AutomationProperties.GetAutomationId(control) == focusId);
        if (replacement is null || ReferenceEquals(replacement, focused)) return;
        if (rename is not null && replacement is TextBox input)
        {
            input.Text = draft;
            input.CaretIndex = caret;
            input.SelectionStart = start;
            input.SelectionEnd = end;
        }
        replacement.Focus(navigation);
    }

    private static void SetDesktopRowFocusStyle(Border row) => row.FocusAdorner = new FuncTemplate<Control>(() => new Border
    {
        BorderBrush = Brush("#2D6CDF"), BorderThickness = new Thickness(2), CornerRadius = row.CornerRadius, IsHitTestVisible = false
    });

    private void RefreshDesktopCollapse(string id)
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        var focusId = focused is not null && rows.TryGetValue(id, out var previous)
            && focused.GetSelfAndVisualAncestors().Contains(previous.View)
                ? AutomationProperties.GetAutomationId(focused) : null;
        var navigation = focused?.Classes.Contains(":focus-visible") == true ? NavigationMethod.Tab : NavigationMethod.Pointer;
        Refresh(true);
        if (focusId is null || !rows.TryGetValue(id, out var current)) return;
        var replacement = current.View.GetSelfAndVisualDescendants().OfType<Control>()
            .FirstOrDefault(control => AutomationProperties.GetAutomationId(control) == focusId);
        replacement?.Focus(navigation);
    }

    private static void StyleDesktopRowButton(Button button, string color)
    {
        button.Classes.Add("desktop-layer-action");
        button.Foreground = Brush(color);
        button.CornerRadius = new CornerRadius(4);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.FocusAdorner = new FuncTemplate<Control>(() =>
        {
            var outline = new Border
            {
                BorderBrush = Brush("#101010"), BorderThickness = new Thickness(1), Margin = new Thickness(-1),
                CornerRadius = new CornerRadius(5), IsHitTestVisible = false
            };
            outline.SetValue(AdornerLayer.IsClipEnabledProperty, false);
            return outline;
        });
    }

    private void ConfigureDesktopAdd(Button button, IEnumerable<MenuItem> entries)
    {
        button.Classes.Add("desktop-layer-add");
        button.Width = AddTriggerWidth;
        button.Height = button.MinHeight = 28;
        button.Padding = default;
        button.CornerRadius = new CornerRadius(4);
        button.Foreground = Brush("#263241");
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Content = new Panel
        {
            Width = button.Width,
            Height = 18,
            Children =
            {
                new PhosphorIcon("plus") { Width = 18, Height = 18, Margin = new Thickness(8.4375, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left },
                new NativeCssTextBlock { Text = "添加", FontSize = 12, LineHeight = 18, FontWeight = FontWeight.Medium,
                    Margin = new Thickness(35.4375, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }
            }
        };
        var menu = CreateDesktopMenu(entries, isAddMenu: true);
        desktopAddMenu = menu;
        menu.Opening += (_, args) => args.Cancel = !CanEdit;
        button.ContextMenu = menu;
        button.Click += (_, _) =>
        {
            if (menu.IsOpen) menu.Close();
            else if (CanEdit) menu.Open(button);
        };
    }

    private static ContextMenu CreateDesktopMenu(IEnumerable<MenuItem> entries, bool isAddMenu)
    {
        var menu = new ContextMenu
        {
            Width = (isAddMenu ? AddMenuWidth : 184) + MenuShadowInsets.Left + MenuShadowInsets.Right,
            UseLayoutRounding = false,
            FontFamily = DesktopColorTypography.Family,
            Placement = isAddMenu ? PlacementMode.BottomEdgeAlignedLeft : PlacementMode.BottomEdgeAlignedRight,
            // Masa anchors the add menu to whole CSS pixels. The row menu uses the row's inset.
            HorizontalOffset = isAddMenu ? AddTriggerWidth - Math.Floor(AddTriggerWidth) - MenuShadowInsets.Left : MenuShadowInsets.Right - 5,
            VerticalOffset = -MenuShadowInsets.Top + (isAddMenu ? .5 : -3),
            Template = new FuncControlTemplate<ContextMenu>((control, scope) =>
            {
                var items = new ItemsPresenter { Name = "PART_ItemsPresenter", ItemsPanel = control.ItemsPanel };
                scope.Register(items.Name, items);
                KeyboardNavigation.SetTabNavigation(items, KeyboardNavigationMode.Continue);
                var panel = new Border
                {
                    Margin = MenuShadowInsets,
                    Child = items,
                    Background = Brushes.White,
                    CornerRadius = new CornerRadius(isAddMenu ? 4 : 7),
                    BorderBrush = isAddMenu ? null : Brush("#CFD6DF"),
                    BorderThickness = isAddMenu ? default : new Thickness(1),
                    Padding = isAddMenu ? new Thickness(0, 8) : new Thickness(5),
                    BoxShadow = BoxShadows.Parse(isAddMenu
                        ? "0 5 5 -3 #33000000, 0 8 10 1 #24000000, 0 3 14 2 #1F000000"
                        : "0 10 24 0 #2E1C2633")
                };
                AutomationProperties.SetAutomationId(panel, isAddMenu ? "desktop-layer-add-menu" : "desktop-layer-context-menu");
                var surface = new Panel { Background = Brushes.Transparent, Children = { panel } };
                surface.PointerPressed += (_, args) =>
                {
                    if (!ReferenceEquals(args.Source, surface)) return;
                    args.Handled = true;
                    control.Close();
                };
                return surface;
            })
        };
        foreach (var entry in entries)
        {
            var label = entry.Header as string ?? "";
            entry.Classes.Add(isAddMenu ? "desktop-layer-add-item" : "desktop-layer-context-item");
            entry.Height = entry.MinHeight = isAddMenu ? 40 : 30;
            if (!isAddMenu) entry.Margin = new Thickness(0, 0, 0, 2);
            entry.Template = new FuncControlTemplate<MenuItem>((item, _) =>
            {
                var text = DesktopColorTypography.Text(label, isAddMenu ? 13 : 12, isAddMenu ? 16 : 18,
                    isAddMenu ? "#DE000000" : label == "删除" ? "#A13A2B" : "#374456", isAddMenu ? 500 : 400);
                text.VerticalAlignment = VerticalAlignment.Center;
                var content = new Panel { Margin = new Thickness(isAddMenu ? 16 : 9, 0), Children = { text } };
                if (isAddMenu && item.Icon is PhosphorIcon icon)
                {
                    icon.Width = icon.Height = 24;
                    icon.HorizontalAlignment = HorizontalAlignment.Left;
                    icon.VerticalAlignment = VerticalAlignment.Center;
                    TextElement.SetForeground(icon, Brush("#DE000000"));
                    text.Width = 39;
                    text.HorizontalAlignment = HorizontalAlignment.Right;
                    content.Children.Add(icon);
                }
                return new Border { Name = "PART_LayoutRoot", Child = content, CornerRadius = new CornerRadius(isAddMenu ? 0 : 5) };
            });
            AutomationProperties.SetName(entry, label);
            menu.Items.Add(entry);
        }
        if (!isAddMenu && menu.Items[^1] is MenuItem last) last.Margin = default;
        return menu;
    }

    private void OpenDesktopContext(Control anchor, IReadOnlyList<MenuItem> entries, TextBox? activeRename)
    {
        CloseDesktopMenus();
        var menu = CreateDesktopMenu(entries, isAddMenu: false);
        desktopContextMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(desktopContextMenu, menu)) desktopContextMenu = null;
            if (!disposed) InteractionEnded?.Invoke();
        };
        if (activeRename is not null)
        {
            desktopContextRename = activeRename;
            menu.Closed += (_, _) =>
            {
                if (!ReferenceEquals(desktopContextRename, activeRename)) return;
                desktopContextRename = null;
                if (CanEdit && ReferenceEquals(renameBox, activeRename)) activeRename.Focus();
            };
        }
        anchor.ContextMenu = menu;
        menu.Open(anchor);
    }

    private void CloseDesktopMenus()
    {
        desktopAddMenu?.Close();
        desktopContextRename = null;
        desktopContextMenu?.Close();
        desktopContextMenu = null;
    }

    private static Control DesktopEmpty() => new Border
    {
        Height = 160,
        Child = new StackPanel
        {
            Spacing = 7,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new PhosphorIcon("stack") { Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Center,
                    [TextElement.ForegroundProperty] = Brush("#8A95A4") },
                DesktopColorTypography.Text("暂无图层", 12, 18, "#8A95A4")
            }
        }
    };
}
