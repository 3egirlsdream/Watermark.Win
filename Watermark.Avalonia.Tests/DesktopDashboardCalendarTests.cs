using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativeAdminDashboardTests
{
    private static readonly DateTime CalendarToday = new(2026, 11, 25);

    [AvaloniaFact]
    public async Task DesktopDateCalendar_MatchesTheReferenceGridAndPreviewsKeysWithoutQuerying()
    {
        var service = new Service();
        await using var page = new AdminDashboardControls(service, () => CalendarToday);
        var window = ShowCalendarDashboard(page);
        try
        {
            await page.ActivateAsync();
            Pump(window);
            var picker = Picker(page, "firstInput");
            var firstDate = CalendarToday.AddDays(-29);
            Assert.Equal("2026/10/27", DisplayedDate(picker));
            var surface = OpenCalendar(window, picker);
            // The WebView2 screenshot at 200% shows a 218x281 DIP popup,
            // 28 DIP cells, with the Monday-first grid at x=11, y=73.
            Assert.Equal(new Size(218, 281), surface.Bounds.Size);
            var first = CalendarDay(surface, new DateTime(2026, 9, 28));
            Assert.Equal(new Size(28, 28), first.Bounds.Size);
            Assert.Equal(new Point(11, 73), first.TranslatePoint(default, surface));
            var selected = CalendarDay(surface, firstDate);
            Assert.Equal(new Point(39, 185), selected.TranslatePoint(default, surface));
            Assert.True(selected.IsTabStop);
            Assert.True(selected.IsFocused);

            CalendarKey(selected, Key.PageDown);
            Pump(window);
            Assert.Equal(firstDate, picker.SelectedDate);
            Assert.Equal("2026/11/25", DisplayedDate(picker));
            Assert.Single(service.Calls);
            Assert.False(CalendarDay(surface, CalendarToday.AddDays(1)).IsEnabled);
            Assert.False(NamedCalendarButton(surface, "下个月").IsEnabled);

            CalendarKey(CalendarDay(surface, CalendarToday), Key.Escape);
            Pump(window);
            Assert.True(picker.IsDropDownOpen);
            Assert.Equal("2026/10/27", DisplayedDate(picker));
            CalendarKey(CalendarDay(surface, firstDate), Key.Escape);
            Pump(window);
            Assert.False(picker.IsDropDownOpen);
            Assert.True(NamedCalendarButton(picker, "选择起始日期").IsFocused);
            Assert.Single(service.Calls);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DesktopDateCalendar_YearAndMonthNavigationCommitsOnlyTheChosenDay()
    {
        var service = new Service();
        await using var page = new AdminDashboardControls(service, () => CalendarToday);
        var window = ShowCalendarDashboard(page);
        try
        {
            await page.ActivateAsync();
            Pump(window);
            var picker = Picker(page, "firstInput");
            var surface = OpenCalendar(window, picker);
            ClickCalendarButton(NamedCalendarButton(surface, "选择月份和年份"));
            Pump(window);
            var years = Assert.Single(surface.GetVisualDescendants().OfType<ListBox>());
            Assert.True(years.IsEffectivelyVisible);
            Assert.Equal(2026, years.SelectedItem);
            Assert.Equal(new Size(186, 124), years.Bounds.Size);
            var firstMonth = NamedCalendarButton(surface, "1月");
            Assert.Equal(new Size(45, 34), firstMonth.Bounds.Size);
            Assert.Equal(new Point(11, 169), firstMonth.TranslatePoint(default, surface));
            Assert.False(NamedCalendarButton(surface, "12月").IsEnabled);
            years.SelectedItem = 2025;
            Assert.True(NamedCalendarButton(surface, "12月").IsEnabled);
            years.SelectedItem = 2026;
            ClickCalendarButton(NamedCalendarButton(surface, "11月"));
            Pump(window);
            Assert.False(years.IsEffectivelyVisible);
            Assert.Single(service.Calls);

            var chosen = new DateTime(2026, 11, 18);
            ClickCalendarButton(CalendarDay(surface, chosen));
            Pump(window);
            Assert.False(picker.IsDropDownOpen);
            Assert.Equal(chosen, page.Session.StartDate);
            Assert.Equal(WMAdminDashboardRangePreset.Custom, page.Session.Preset);
            Assert.Equal(2, service.Calls.Count);
            Assert.Equal(chosen, service.Calls[^1].Start);
            Assert.Equal(CalendarToday, service.Calls[^1].End);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DesktopDateCalendar_ClearPersistsAndTodayRestoresAValidRange()
    {
        var service = new Service();
        await using var page = new AdminDashboardControls(service, () => CalendarToday);
        var window = ShowCalendarDashboard(page);
        try
        {
            await page.ActivateAsync();
            Pump(window);
            var picker = Picker(page, "firstInput");
            ClickCalendarButton(NamedCalendarButton(OpenCalendar(window, picker), "清除"));
            Pump(window);
            Assert.False(picker.IsDropDownOpen);
            Assert.Null(picker.SelectedDate);
            Assert.Null(page.Session.StartDateInput);
            Assert.Equal("yyyy/mm/日", DisplayedDate(picker));
            Assert.Equal("请选择有效日期", page.Session.FilterError);
            await page.Session.LoadAsync(true);
            Assert.Single(service.Calls);

            ClickCalendarButton(NamedCalendarButton(OpenCalendar(window, picker), "今天"));
            Pump(window);
            Assert.Equal(CalendarToday, picker.SelectedDate);
            Assert.Equal("2026/11/25", DisplayedDate(picker));
            Assert.Null(page.Session.FilterError);
            Assert.Equal(2, service.Calls.Count);
            Assert.Equal(CalendarToday, service.Calls[^1].Start);

            OpenCalendar(window, picker);
            page.Deactivate();
            Assert.False(picker.IsDropDownOpen);
            Assert.Equal(2, service.Calls.Count);
        }
        finally { window.Close(); }
    }

    private static Window ShowCalendarDashboard(AdminDashboardControls page)
    {
        var window = new Window { Width = 990, Height = 630, Content = page };
        window.Show();
        return window;
    }

    private static CalendarDatePicker Picker(Control root, string id) => Assert.Single(
        root.GetVisualDescendants().OfType<CalendarDatePicker>(),
        picker => AutomationProperties.GetAutomationId(picker) == "desktop-admin-" + id);

    private static Control OpenCalendar(Window window, CalendarDatePicker picker)
    {
        var trigger = Assert.Single(picker.GetVisualDescendants().OfType<Button>(), button => button.Name == "PART_Button");
        ClickCalendarButton(trigger);
        Pump(window);
        Assert.True(picker.IsDropDownOpen);
        var popup = Assert.Single(picker.GetVisualDescendants().OfType<Popup>(), item => item.Name == "PART_Popup");
        var surface = Assert.Single(((Grid)popup.Child!).Children,
            item => AutomationProperties.GetAutomationId(item) == "dashboard-calendar-popup");
        return surface;
    }

    private static Button CalendarDay(Control surface, DateTime day) => Assert.Single(
        surface.GetVisualDescendants().OfType<Button>(),
        button => AutomationProperties.GetAutomationId(button) == $"dashboard-calendar-day-{day:yyyy-MM-dd}");

    private static Button NamedCalendarButton(Control surface, string name) => Assert.Single(
        surface.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name);

    private static string? DisplayedDate(CalendarDatePicker picker) => Assert.Single(
        picker.GetVisualDescendants().OfType<TextBlock>(),
        text => AutomationProperties.GetAutomationId(text) == "dashboard-calendar-date-display").Text;

    private static void ClickCalendarButton(Button button)
    {
        Assert.True(button.IsEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void CalendarKey(Button button, Key key) =>
        button.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
}
