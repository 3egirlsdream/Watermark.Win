using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Watermark.Avalonia.Controls;

internal sealed class DesktopMultiFrameCheckBox : CheckBox
{
    private Border? mark;
    private bool restoreFocusable;
    private KeyModifiers? releaseModifiers;

    public DesktopMultiFrameCheckBox()
    {
        AddHandler(PointerPressedEvent, PreviewPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, RestoreFocusable, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    protected override Type StyleKeyOverride => typeof(CheckBox);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        mark = e.NameScope.Find<Border>("Box");
    }

    private void PreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsEffectivelyEnabled || mark is null
            || e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed
            || new Rect(mark.Bounds.Size).Contains(e.GetPosition(mark)))
            return;

        // The label clears focus on press. Its completed click activates the input.
        if (Focusable)
        {
            restoreFocusable = true;
            SetCurrentValue(FocusableProperty, false);
        }
        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
    }

    private void RestoreFocusable(object? sender, PointerPressedEventArgs e)
    {
        if (!restoreFocusable) return;
        restoreFocusable = false;
        SetCurrentValue(FocusableProperty, true);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        releaseModifiers = e.InitialPressMouseButton == MouseButton.Left ? e.KeyModifiers : null;
        try { base.OnPointerReleased(e); }
        finally { releaseModifiers = null; }
    }

    protected override void OnClick()
    {
        if (releaseModifiers is { } modifiers && !IsFocused)
            Focus(NavigationMethod.Pointer, modifiers);
        base.OnClick();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (IsFocused && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0)
            PseudoClasses.Set(":keyboard-focus", true);

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        PseudoClasses.Set(":keyboard-focus", false);
    }
}
