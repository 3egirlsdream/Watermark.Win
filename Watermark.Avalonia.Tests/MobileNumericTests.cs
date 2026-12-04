using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileNumericTests
{
    [AvaloniaTheory]
    [InlineData("px", true, 80)]
    [InlineData("EV", false, 80)]
    [InlineData("像素/秒", true, 104)]
    public void OriginalTouchStyle_CentersValueAndUnit_AndKeepsCurrentValueInMiddle(string unit, bool showLabel, int width)
    {
        using var field = new MobileNumericField { Label = "尺寸", Unit = unit, ShowLabel = showLabel, Value = 50 };
        var window = Show(field);
        try
        {
            Assert.Equal(width, field.Trigger.Bounds.Width); Assert.Equal(40, field.Trigger.Bounds.Height);
            Assert.Equal(VerticalAlignment.Center, field.Trigger.VerticalContentAlignment);
            Assert.Equal(HorizontalAlignment.Center, field.Trigger.HorizontalContentAlignment);
            Assert.Equal(9, field.Trigger.CornerRadius.TopLeft);
            var readout = Assert.IsType<StackPanel>(field.Trigger.Content);
            var center = readout.TranslatePoint(new Point(readout.Bounds.Width / 2, readout.Bounds.Height / 2), field.Trigger)!.Value;
            Assert.InRange(Math.Abs(field.Trigger.Bounds.Width / 2 - center.X), 0, 1); Assert.InRange(Math.Abs(20 - center.Y), 0, 1);
            Assert.Equal(showLabel ? 1 : 0, field.GetVisualDescendants().OfType<TextBlock>().Count(t => t.IsVisible && t.Text == "尺寸"));
            Assert.Empty(field.GetVisualDescendants().OfType<Slider>());
            field.OpenPicker(); window.UpdateLayout();
            var popup = Popup(field); Assert.True(popup.IsUsingOverlayLayer); Assert.Empty(window.OwnedWindows);
            var options = Options(field); Assert.Equal(5, options.Length);
            Assert.Equal(new[] { "48", "49", "50", "51", "52" }, options.Select(Text));
            Assert.Equal(18, ((TextBlock)options[2].Content!).FontSize);
            Assert.All(options, button => Assert.Equal(31, button.Bounds.Height));
            Assert.All(options, button => Assert.Null(ToolTip.GetTip(button)));
            Assert.Equal(167, popup.Child!.Bounds.Height);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PointerTap_OpensClosesReopens_AndEscapeRestoresFocus()
    {
        using var field = new MobileNumericField { Label = "不透明度", Value = 50 }; var window = Show(field);
        try
        {
            Tap(window, field.Trigger); Assert.True(field.IsPickerOpen);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.False(field.IsPickerOpen); Assert.True(field.Trigger.IsFocused);
            Tap(window, field.Trigger); Assert.True(field.IsPickerOpen);
            // Tapping the selected middle row changes nothing and closes the picker.
            Tap(window, Options(field)[2]); Assert.False(field.IsPickerOpen); Assert.Equal(50, field.Value);
            field.Trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.True(field.IsPickerOpen);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ButtonDrag_DeduplicatesStepsAndBoundaries_AndCommitsOneGesture()
    {
        var haptic = new Haptic(); using var field = new MobileNumericField(haptic) { Value = 50 };
        var changes = new List<double>(); var starts = 0; var ends = 0;
        field.ValueChanged += changes.Add; field.InteractionStarted += () => starts++; field.InteractionEnded += () => ends++;
        var window = Show(field);
        try
        {
            var point = Center(field.Trigger, window); window.MouseDown(point, MouseButton.Left);
            foreach (var distance in new[] { 5, 24, 25, 48, 2000, 2100, -2000, -2100 }) window.MouseMove(point - new Vector(0, distance));
            window.MouseUp(point + new Vector(0, 2100), MouseButton.Left);
            Assert.Equal(new double[] { 51, 52, 100, 0 }, changes); Assert.Equal(4, haptic.Calls);
            Assert.Equal(1, starts); Assert.Equal(1, ends); Assert.False(field.IsInteracting); Assert.False(field.IsPickerOpen);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(0, -1)]
    [InlineData(100, 1)]
    public void DragBeyondBoundary_IsSilentAndDoesNotOpenPicker(int value, int direction)
    {
        var haptic = new Haptic(); using var field = new MobileNumericField(haptic) { Value = value };
        var starts = 0; field.InteractionStarted += () => starts++; var window = Show(field);
        try
        {
            var from = Center(field.Trigger, window); var to = from - new Vector(0, direction * 96);
            window.MouseDown(from, MouseButton.Left); window.MouseMove(to); window.MouseUp(to, MouseButton.Left);
            Assert.Equal(value, field.Value); Assert.Equal(0, haptic.Calls); Assert.Equal(0, starts); Assert.False(field.IsPickerOpen);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void KeyboardRepeat_IsOneTransaction_AndWheelAndSelectionEachCommitOnce()
    {
        var haptic = new Haptic(); using var field = new MobileNumericField(haptic) { Minimum = -1, Maximum = 1, Step = .1, Value = 0 };
        var starts = 0; var ends = 0; field.InteractionStarted += () => starts++; field.InteractionEnded += () => ends++;
        var window = Show(field);
        try
        {
            field.Trigger.Focus();
            window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None); window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
            Assert.Equal(.2, field.Value); Assert.True(field.IsInteracting);
            window.KeyReleaseQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
            Assert.Equal((1, 1, 2), (starts, ends, haptic.Calls));
            window.MouseWheel(Center(field.Trigger, window), new Vector(0, -1)); Assert.Equal(.1, field.Value);
            Assert.Equal((2, 2, 3), (starts, ends, haptic.Calls));
            field.OpenPicker(); window.UpdateLayout(); Tap(window, Options(field)[3]); Assert.Equal(.2, field.Value);
            Assert.Equal((3, 3, 4), (starts, ends, haptic.Calls)); Assert.False(field.IsPickerOpen);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void NumericOverlay_EscapesClippedDrawer_AndGetsSystemBackBeforeItsModal()
    {
        var back = new WMSystemBackDispatcher(); using var field = new MobileNumericField(null, back) { Value = 50 };
        using var shell = new MobilePageNavigator(new Border(), back); var window = new Window { Width = 320, Height = 640, Content = shell }; window.Show();
        try
        {
            var drawer = new Border { Child = field, Height = 46, ClipToBounds = true, Margin = new Thickness(16, 0) };
            var modal = shell.Dialogs.Show<bool>(drawer); window.UpdateLayout(); field.OpenPicker(); window.UpdateLayout();
            var wheel = Popup(field).Child!; var wheelTop = wheel.TranslatePoint(default, window)!.Value.Y;
            Assert.True(wheelTop < drawer.TranslatePoint(default, window)!.Value.Y);
            Assert.True(wheelTop >= 0); Assert.True(wheelTop + wheel.Bounds.Height <= window.Bounds.Height);
            Tap(window, Options(field)[1]); Assert.Equal(49, field.Value); Assert.False(field.IsPickerOpen);
            field.OpenPicker(); Assert.True(back.TryDispatch()); Assert.False(field.IsPickerOpen); Assert.Equal(1, shell.Dialogs.Count);
            Assert.True(field.Trigger.IsFocused); Assert.True(back.TryDispatch()); Assert.Equal(0, shell.Dialogs.Count); Assert.True(modal.Result.IsCompleted);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DismissClick_DoesNotActivateCoveredAction_AndNewModalClosesOldNumericOverlay()
    {
        var back = new WMSystemBackDispatcher(); using var field = new MobileNumericField(null, back) { Value = 50 };
        var actions = 0; var action = new Button { Content = "其他操作", Height = 44 }; action.Click += (_, _) => actions++;
        var page = new StackPanel { Spacing = 60, Margin = new Thickness(20) }; page.Children.Add(field); page.Children.Add(action);
        using var shell = new MobilePageNavigator(page, back); var window = new Window { Width = 390, Height = 640, Content = shell }; window.Show();
        try
        {
            field.OpenPicker(); Tap(window, action); Assert.False(field.IsPickerOpen); Assert.Equal(0, actions);
            Tap(window, action); Assert.Equal(1, actions);
            field.OpenPicker(); var dialog = shell.Dialogs.Show<bool>(new TextBox()); window.UpdateLayout();
            Assert.False(field.IsPickerOpen); Assert.True(back.TryDispatch()); Assert.Equal(0, shell.Dialogs.Count); Assert.True(dialog.Result.IsCompleted);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ExternalChanges_AreSilentAndCancelStalePointerOrigins_AndDisabledFieldsCannotReopen()
    {
        var haptic = new Haptic(); using var field = new MobileNumericField(haptic) { Minimum = .25, Maximum = 2.25, Step = .5, Value = .75 };
        var changes = new List<double>(); var ends = 0; field.ValueChanged += changes.Add; field.InteractionEnded += () => ends++;
        var window = Show(field);
        try
        {
            field.Value = 1.25; Assert.Empty(changes); Assert.Equal(0, haptic.Calls);
            var point = Center(field.Trigger, window); window.MouseDown(point, MouseButton.Left); window.MouseMove(point - new Vector(0, 24));
            Assert.Equal(1.75, field.Value); field.Value = .25; window.MouseMove(point - new Vector(0, 48)); window.MouseUp(point, MouseButton.Left);
            Assert.Equal(.25, field.Value); Assert.Equal(new[] { 1.75 }, changes); Assert.Equal(1, ends); Assert.Equal(1, haptic.Calls);
            field.OpenPicker(); field.IsEnabled = false; Assert.False(field.IsPickerOpen);
            field.OpenPicker(); field.Trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.False(field.IsPickerOpen);
            field.IsEnabled = true; field.OpenPicker(); Assert.True(field.IsPickerOpen); field.ClosePicker();
            field.Step = double.NaN; field.Value = 1.24; Assert.Equal(1.25, field.Value);
            field.Minimum = 2; field.Maximum = 1; Assert.Equal(2, field.Value); Assert.Equal(1, haptic.Calls);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(0, 2)]
    [InlineData(100, 2)]
    public void BoundaryWheel_AlwaysKeepsFiveRowsWithCurrentCentered_WithoutDuplicateSelections(int value, int disabled)
    {
        using var field = new MobileNumericField { Value = value }; var window = Show(field);
        try
        {
            field.OpenPicker(); window.UpdateLayout(); var options = Options(field);
            Assert.Equal(5, options.Length); Assert.Equal(value.ToString(), Text(options[2]));
            Assert.Equal(disabled, options.Count(button => !button.IsEnabled));
            Assert.Equal(3, options.Where(button => button.IsEnabled).Select(Text).Distinct().Count());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void TouchCapture_RejectsSecondFinger_AndEndsOnceWhenCaptureIsLost()
    {
        var haptic = new Haptic(); using var field = new MobileNumericField(haptic) { Value = 50 };
        var starts = 0; var ends = 0; field.InteractionStarted += () => starts++; field.InteractionEnded += () => ends++;
        var window = Show(field);
        using var first = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
        using var second = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, false);
        try
        {
            var point = Center(field.Trigger, window);
            Touch(field.Trigger, first, window, point, InputElement.PointerPressedEvent);
            Assert.Same(field.Trigger, first.Captured); Assert.True(first.IsGestureRecognitionSkipped);
            Touch(field.Trigger, second, window, point, InputElement.PointerPressedEvent);
            Touch(field.Trigger, second, window, point - new Vector(0, 96), InputElement.PointerMovedEvent); Assert.Equal(50, field.Value);
            Touch(field.Trigger, second, window, point, InputElement.PointerReleasedEvent); Assert.False(field.IsPickerOpen);
            Touch(field.Trigger, first, window, point - new Vector(0, 24), InputElement.PointerMovedEvent); Assert.Equal(51, field.Value);
            first.Capture(window); Assert.Same(window, first.Captured); Assert.Equal((1, 1, 1), (starts, ends, haptic.Calls));
            Touch(field.Trigger, first, window, point - new Vector(0, 72), InputElement.PointerMovedEvent); Assert.Equal(51, field.Value);
        }
        finally { first.Capture(null); second.Capture(null); window.Close(); }
    }

    [AvaloniaFact]
    public void DisposeAndDetach_EndActiveGestureAndReleaseOverlayBackRegistration()
    {
        var back = new WMSystemBackDispatcher(); using var field = new MobileNumericField(null, back) { Value = 50 };
        var changes = 0; var ends = 0; field.ValueChanged += _ => changes++; field.InteractionEnded += () => ends++;
        var window = Show(field);
        try
        {
            field.OpenPicker(); window.UpdateLayout(); var from = Center(Options(field)[2], window);
            window.MouseDown(from, MouseButton.Left); window.MouseMove(from - new Vector(0, 24));
            Assert.Equal(51, field.Value); window.Content = null;
            Assert.False(field.IsPickerOpen); Assert.False(field.IsInteracting); Assert.False(back.TryDispatch()); Assert.Equal(1, ends);
            window.MouseUp(from - new Vector(0, 24), MouseButton.Left); field.Dispose(); field.Dispose();
            Assert.Equal(1, changes); Assert.Equal(1, ends); field.OpenPicker(); Assert.False(field.IsPickerOpen);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ContinuousMobileGesture_UsesExistingTemplateTransactionsAndRestoresExactUndoRedo()
    {
        var canvas = new WMCanvas { ID = "MOBILE-NUMERIC", LayoutSchemaVersion = 2,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 600, ReferenceHeight = 400 } };
        var editor = WMTemplateEditorState.Create(canvas);
        using var field = new MobileNumericField { Minimum = 100, Maximum = 1000, Step = 10, Value = 600, Label = "画布宽度", Unit = "px" };
        field.InteractionStarted += () => editor.BeginTransaction("调整画布宽度");
        field.ValueChanged += value => editor.Mutate("调整画布宽度", () => editor.Draft.CanvasSizing.ReferenceWidth = (int)value);
        field.InteractionEnded += () => editor.CommitTransaction();
        editor.Changed += () => field.Value = editor.Draft.CanvasSizing.ReferenceWidth;
        var history = editor.HistoryCount; var window = Show(field);
        try
        {
            var point = Center(field.Trigger, window); window.MouseDown(point, MouseButton.Left);
            window.MouseMove(point - new Vector(0, 24)); window.MouseMove(point - new Vector(0, 48));
            Assert.Equal(620, editor.Draft.CanvasSizing.ReferenceWidth); Assert.Equal(history, editor.HistoryCount);
            window.MouseUp(point - new Vector(0, 48), MouseButton.Left);
            Assert.Equal(history + 1, editor.HistoryCount); Assert.False(editor.IsTransactionActive);
            Assert.True(editor.Undo()); Assert.Equal(600, field.Value); Assert.Equal(600, editor.Draft.CanvasSizing.ReferenceWidth);
            Assert.True(editor.Redo()); Assert.Equal(620, field.Value); Assert.Equal(620, editor.Draft.CanvasSizing.ReferenceWidth);
        }
        finally { window.Close(); }
    }

    private static Window Show(Control content)
    {
        var window = new Window { Width = 390, Height = 640, Content = new Border { Child = content, Height = 46,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0) } };
        window.Show(); window.UpdateLayout(); return window;
    }
    private static Popup Popup(MobileNumericField field) => Assert.Single(field.Children.OfType<Popup>());
    private static Button[] Options(MobileNumericField field) => Popup(field).Child!.GetVisualDescendants().OfType<Button>().ToArray();
    private static string Text(Button button) => ((TextBlock)button.Content!).Text!;
    private static Point Center(Control control, Window window)
    {
        window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
        return control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
    }
    private static void Tap(Window window, Control control) { window.UpdateLayout(); var point = Center(control, window); window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left); window.UpdateLayout(); }
    private static void Touch(Control control, IPointer pointer, Window window, Point point, RoutedEvent routedEvent)
    {
        var properties = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        control.RaiseEvent(routedEvent == InputElement.PointerPressedEvent
            ? new PointerPressedEventArgs(control, pointer, window, point, 0, properties, KeyModifiers.None)
            : routedEvent == InputElement.PointerReleasedEvent
                ? new PointerReleasedEventArgs(control, pointer, window, point, 1, new PointerPointProperties(), KeyModifiers.None, MouseButton.Left)
                : new PointerEventArgs(routedEvent, control, pointer, window, point, 1, properties, KeyModifiers.None));
    }
    private sealed class Haptic : IWMHapticFeedback { public int Calls; public void Perform() => Calls++; }
}
