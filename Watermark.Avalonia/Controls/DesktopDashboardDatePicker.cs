using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using CultureInfo = System.Globalization.CultureInfo;

namespace Watermark.Avalonia.Controls;

internal sealed class DesktopDashboardDatePicker : CalendarDatePicker
{
    private readonly Func<DateTime> today;
    private DesktopDashboardCalendar? calendarView;
    private Popup? calendarPopup;
    private Button? trigger;
    private TextBox? input;
    private TextBlock? dateDisplay;
    private DateTime? preview;

    protected override Type StyleKeyOverride => typeof(CalendarDatePicker);

    public DesktopDashboardDatePicker(Func<DateTime> today)
    {
        this.today = today;
        FirstDayOfWeek = DayOfWeek.Monday;
        CalendarOpened += CalendarOpenedHandler;
        SelectedDateChanged += (_, _) => UpdateDateDisplay();
        CalendarClosed += (_, _) => ShowPreview(null);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (input is not null)
        {
            input.GotFocus -= InputGotFocus;
            input.LostFocus -= InputLostFocus;
        }
        base.OnApplyTemplate(e);
        calendarPopup = null;
        calendarView = null;
        input = e.NameScope.Find<TextBox>("PART_TextBox");
        dateDisplay = null;
        if (input?.Parent is Grid parts)
        {
            dateDisplay = new NativeCssTextBlock
            {
                FontFamily = AdminDashboardControls.DesktopMono, FontSize = 10, LineHeight = 15,
                Foreground = new SolidColorBrush(Color.Parse("#222A35")), TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, UseLayoutRounding = false
            };
            AutomationProperties.SetAutomationId(dateDisplay, "dashboard-calendar-date-display");
            AutomationProperties.SetAccessibilityView(dateDisplay, AccessibilityView.Raw);
            parts.Children.Add(dateDisplay);
            input.GotFocus += InputGotFocus;
            input.LostFocus += InputLostFocus;
            UpdateDateDisplay();
        }
        trigger = e.NameScope.Find<Button>("PART_Button");
        if (trigger is not null)
        {
            trigger.Focusable = true;
            trigger.IsTabStop = true;
        }
        if (e.NameScope.Find<Popup>("PART_Popup") is not { Child: Calendar dateModel } popup) return;

        // CalendarDatePicker still owns text parsing, date bounds and the open/close contract.
        // Its Calendar part supplies the validation model behind the desktop presentation.
        popup.Child = null;
        calendarPopup = popup;
        dateModel.IsVisible = false;
        calendarView = new DesktopDashboardCalendar(Choose, Close, ShowPreview);
        popup.Child = new Grid { Children = { dateModel, calendarView }, UseLayoutRounding = false };
        popup.PlacementTarget = this;
        popup.Placement = PlacementMode.BottomEdgeAlignedLeft;
        popup.VerticalOffset = 5;
        popup.OverlayDismissEventPassThrough = true;
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        // The stock picker redirects Tab focus to its text box, which closes an open dropdown.
        if (ReferenceEquals(e.Source, trigger) || e.Source is Control child && calendarPopup?.IsInsidePopup(child) == true) return;
        base.OnGotFocus(e);
    }

    private void InputGotFocus(object? sender, FocusChangedEventArgs e) => UpdateDateDisplay();
    private void InputLostFocus(object? sender, FocusChangedEventArgs e) => UpdateDateDisplay();

    private void ShowPreview(DateTime? value)
    {
        preview = value;
        UpdateDateDisplay();
    }

    private void UpdateDateDisplay()
    {
        if (input is null || dateDisplay is null) return;
        dateDisplay.Text = (preview ?? SelectedDate)?.ToString("yyyy'/'MM'/'dd", CultureInfo.InvariantCulture) ?? "yyyy/mm/日";
        dateDisplay.IsVisible = !input.IsFocused;
        input.Opacity = input.IsFocused ? 1 : 0;
    }

    private void CalendarOpenedHandler(object? sender, EventArgs e)
    {
        if (calendarView is not { } view) return;
        view.Open(SelectedDate, today().Date, DisplayDateStart?.Date ?? DateTime.MinValue,
            DisplayDateEnd?.Date ?? DateTime.MaxValue.Date);
        Dispatcher.UIThread.Post(() =>
        {
            if (IsDropDownOpen && ReferenceEquals(calendarView, view)) view.FocusDay();
        }, DispatcherPriority.Loaded);
    }

    private void Choose(DateTime? value)
    {
        SetCurrentValue(SelectedDateProperty, value);
        Close();
    }

    private void Close()
    {
        SetCurrentValue(IsDropDownOpenProperty, false);
        trigger?.Focus(NavigationMethod.Directional);
    }
}
