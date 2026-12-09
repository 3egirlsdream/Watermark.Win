using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

/// <summary>Matches WebView number fields that publish on input or on a committed change.</summary>
internal sealed class NativeNumberInput : NumericUpDown
{
    private readonly bool wholeNumbers;
    private readonly bool updateWhileTyping;
    private TextBox? editor;

    public string? EditorClass { get; init; }

    public NativeNumberInput(bool wholeNumbers, bool updateWhileTyping = false)
    {
        this.wholeNumbers = wholeNumbers;
        this.updateWhileTyping = updateWhileTyping;
        NumberFormat = CultureInfo.InvariantCulture.NumberFormat;
        FormatString = "G29";
        ShowButtonSpinner = false;
        AllowSpin = updateWhileTyping;
        FocusAdorner = null;
        if (!updateWhileTyping)
        {
            AddHandler(KeyDownEvent, HandleEditKey, RoutingStrategies.Tunnel);
            AddHandler(PointerWheelChangedEvent, HandleWheel, RoutingStrategies.Tunnel);
        }
    }

    protected override Type StyleKeyOverride => typeof(NumericUpDown);
    public bool FocusEditor(NavigationMethod method) => editor?.Focus(method) == true;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        editor = e.NameScope.Find<TextBox>("PART_TextBox");
        if (editor is null) return;
        if (EditorClass is { } editorClass) editor.Classes.Add(editorClass);
        editor.Margin = default;
        editor.MinHeight = 0;
        editor.FocusAdorner = null;
        editor.Foreground = Foreground;
    }

    protected override void OnTextChanged(string? oldValue, string? newValue)
    {
        if (updateWhileTyping) base.OnTextChanged(oldValue, newValue);
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        var caret = editor?.CaretIndex ?? 0;
        base.OnGotFocus(e);
        if (editor is not { IsFocused: true } field) return;
        // The native spinner and text box select all on entry. Keep a caret in the original number field.
        field.CaretIndex = caret;
        field.ClearSelection();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        if (updateWhileTyping)
        {
            base.OnLostFocus(e);
            return;
        }
        if (IsKeyboardFocusWithin) return;
        var raw = Text;
        var editable = CanEdit;
        var valid = TryCommitValue(raw, out var number);
        if (editable && valid) SetCurrentValue(ValueProperty, Math.Clamp(number, Minimum, Maximum));

        // Give the base focus handling the committed value. Invalid text stays visible for correction.
        SetDisplay(Format(Value));
        base.OnLostFocus(e);
        if (editable && !valid) SetDisplay(raw);
    }

    public void Present(decimal value, bool resetText)
    {
        SetCurrentValue(ValueProperty, value);
        if (resetText) SetDisplay(Format(value));
    }

    private bool CanEdit => IsEffectivelyEnabled && IsEffectivelyVisible && !IsReadOnly && this.IsAttachedToVisualTree();

    private void HandleEditKey(object? sender, KeyEventArgs e)
    {
        if (!CanEdit || editor?.IsFocused != true || e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key is Key.Up or Key.Down) Step(e.Key == Key.Up, commit: true);
        if (e.Key is Key.Up or Key.Down or Key.Enter) e.Handled = true;
    }

    private void HandleWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!CanEdit || editor?.IsFocused != true || e.KeyModifiers != KeyModifiers.None || e.Delta.Y == 0) return;
        Step(e.Delta.Y > 0, commit: false);
        e.Handled = true;
    }

    private void Step(bool increase, bool commit)
    {
        if (Increment <= 0) return;
        var next = Minimum;
        if (TryParseNumber(Text, out var current))
        {
            next = Math.Clamp(current, Minimum, Maximum);
            if (current == next)
            {
                var units = (current - Minimum) / Increment;
                var stepped = increase ? decimal.Floor(units) + 1 : decimal.Ceiling(units) - 1;
                next = Math.Clamp(Minimum + stepped * Increment, Minimum, Maximum);
            }
        }

        if (commit) SetCurrentValue(ValueProperty, next);
        SetDisplay(Format(next));
        if (editor is { } field)
        {
            field.CaretIndex = field.Text?.Length ?? 0;
            field.ClearSelection();
        }
    }

    private bool TryCommitValue(string? input, out decimal value)
    {
        if (!wholeNumbers) return TryParseNumber(input, out value);
        var valid = int.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer);
        value = integer;
        return valid;
    }

    private static bool TryParseNumber(string? input, out decimal value)
    {
        if (decimal.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return true;
        if (!double.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number)) return false;
        // Extra-large exponents still clamp to the field's configured bounds.
        value = number < 0 ? decimal.MinValue : decimal.MaxValue;
        return true;
    }

    private string? Format(decimal? value) => value?.ToString(FormatString, NumberFormat);

    private void SetDisplay(string? text)
    {
        SetCurrentValue(TextProperty, text);
        if (editor is { } field && field.Text != text) field.SetCurrentValue(TextBox.TextProperty, text);
    }
}
