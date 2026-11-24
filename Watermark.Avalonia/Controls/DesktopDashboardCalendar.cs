using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Watermark.Avalonia.Controls;

/// <summary>Compact Windows dashboard calendar with a Monday-first grid and year/month navigation.</summary>
internal sealed class DesktopDashboardCalendar : Grid
{
    private static readonly FontFamily Font = new("Arial, Noto Sans SC, Microsoft YaHei UI, sans-serif");
    private static readonly FontFamily ChineseFont = new("Microsoft YaHei UI, Noto Sans SC, sans-serif");
    private static readonly IBrush Ink = Brush("#111111");
    private static readonly IBrush Muted = Brush("#747474");
    private static readonly IBrush Disabled = Brush("#ADADAD");
    private static readonly IBrush TodayMark = Brush("#6E6E6E");
    private static readonly IBrush SelectedMark = Brush("#CFCFCF");
    private readonly Action<DateTime?> choose;
    private readonly Action close;
    private readonly Action<DateTime?> preview;
    private readonly Button header, previous, next, todayButton;
    private readonly TextBlock monthTitle = Label("", bold: true, font: ChineseFont);
    private readonly Grid daysPane, footer, monthsPane, monthGrid;
    private readonly ListBox years = new()
    {
        Height = 124, Width = 186, HorizontalAlignment = HorizontalAlignment.Left,
        FontSize = 12, FontFamily = Font, Padding = default,
        Classes = { "dashboard-calendar-years" }
    };
    private readonly Button[] dayButtons = new Button[42], monthButtons = new Button[12];
    private readonly DateTime?[] days = new DateTime?[42];
    private DateTime dateToday, min, max, shownMonth, cursor, openingDate;
    private int shownYear;
    private bool updatingYears, previewActive;

    public DesktopDashboardCalendar(Action<DateTime?> choose, Action close, Action<DateTime?> preview)
    {
        this.choose = choose;
        this.close = close;
        this.preview = preview;
        Width = 218; Height = 281; UseLayoutRounding = false;
        Background = Brushes.White;
        RowDefinitions = new RowDefinitions("45,196,40");
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        Identify(this, "dashboard-calendar-popup", "日期选择");

        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
            Children = { monthTitle, new PhosphorIcon("caret-down") { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center } }
        };
        header = ActionButton("选择月份和年份", titleRow, ToggleMonthView);
        header.HorizontalAlignment = HorizontalAlignment.Left;
        header.Height = 26;
        previous = Arrow("上个月", "arrow-up", -1);
        next = Arrow("下个月", "arrow-down", 1);
        var heading = new Grid { ColumnDefinitions = new("*,32,32"), Margin = new Thickness(10, 0, 9, 0) };
        Put(heading, header, 0, 0); Put(heading, previous, 0, 1); Put(heading, next, 0, 2);
        Children.Add(heading);

        daysPane = Matrix(7, 7, 28);
        daysPane.Margin = new Thickness(11, 0);
        for (var index = 0; index < 7; index++)
        {
            var weekday = Label("一二三四五六日"[index].ToString(), font: ChineseFont);
            Put(daysPane, weekday, 0, index);
        }
        for (var index = 0; index < days.Length; index++)
        {
            var cell = index;
            var day = ActionButton("日期", Label(""), () => { if (days[cell] is { } value) choose(value); });
            day.IsTabStop = false;
            dayButtons[index] = day;
            Put(daysPane, day, 1 + index / 7, index % 7);
        }
        Put(this, daysPane, 1, 0);

        var clear = ActionButton("清除", Label("清除", Brush("#00639B"), font: ChineseFont), () => choose(null));
        todayButton = ActionButton("今天", Label("今天", Brush("#00639B"), font: ChineseFont), () => choose(dateToday));
        clear.HorizontalAlignment = HorizontalAlignment.Left;
        todayButton.HorizontalAlignment = HorizontalAlignment.Right;
        clear.Height = todayButton.Height = 24;
        footer = new Grid { ColumnDefinitions = new("*,*"), Margin = new Thickness(21, 0) };
        Put(footer, clear, 0, 0); Put(footer, todayButton, 0, 1);
        Put(this, footer, 2, 0);

        monthGrid = Matrix(3, 4, 34);
        monthGrid.Width = 180;
        monthGrid.HorizontalAlignment = HorizontalAlignment.Left;
        for (var index = 0; index < monthButtons.Length; index++)
        {
            var month = index + 1;
            var caption = $"{month}月";
            var button = ActionButton(caption, Label(caption, font: ChineseFont), () => SelectMonth(month));
            monthButtons[index] = button;
            Put(monthGrid, button, index / 4, index % 4);
        }
        monthsPane = new Grid { RowDefinitions = new RowDefinitions("124,102"), Margin = new Thickness(11, 0, 9, 0), IsVisible = false };
        Put(monthsPane, years, 0, 0); Put(monthsPane, monthGrid, 1, 0);
        Grid.SetRowSpan(monthsPane, 2);
        Put(this, monthsPane, 1, 0);
        AutomationProperties.SetName(years, "年份");
        years.SelectionChanged += (_, _) =>
        {
            if (updatingYears || years.SelectedItem is not int year) return;
            shownYear = year;
            RenderMonths();
        };
        AddHandler(KeyDownEvent, NavigateFromKey, RoutingStrategies.Tunnel);
    }

    public void Open(DateTime? selection, DateTime today, DateTime first, DateTime last)
    {
        dateToday = today;
        min = first;
        max = last;
        openingDate = cursor = Clamp(selection ?? today);
        previewActive = false;
        shownMonth = FirstOfMonth(cursor);
        ShowMonthView(false);
        RenderDays();
    }

    public void FocusDay() =>
        dayButtons.FirstOrDefault(button => button.IsTabStop)?.Focus(NavigationMethod.Tab);

    private void RenderDays()
    {
        monthTitle.Text = $"{shownMonth.Year}年{shownMonth.Month}月";
        previous.IsEnabled = shownMonth > FirstOfMonth(min);
        next.IsEnabled = shownMonth < FirstOfMonth(max);
        todayButton.IsEnabled = IsAvailable(dateToday);
        var firstDay = DateOnly.FromDateTime(shownMonth).DayNumber - ((int)shownMonth.DayOfWeek + 6) % 7;
        for (var index = 0; index < days.Length; index++)
        {
            var number = firstDay + index;
            days[index] = number is >= 0 && number <= DateOnly.MaxValue.DayNumber
                ? DateOnly.FromDayNumber(number).ToDateTime(TimeOnly.MinValue) : null;
            var button = dayButtons[index];
            var label = (TextBlock)button.Content!;
            var day = days[index];
            label.Text = day?.Day.ToString() ?? "";
            button.IsEnabled = day is { } value && IsAvailable(value);
            var isToday = day == dateToday && button.IsEnabled;
            var isSelected = day == cursor && button.IsEnabled;
            label.FontWeight = isSelected || isToday ? FontWeight.Bold : FontWeight.Normal;
            label.Foreground = !button.IsEnabled ? Disabled : isToday ? Brushes.White : day!.Value.Month == shownMonth.Month ? Ink : Muted;
            button.Background = isToday ? TodayMark : isSelected ? SelectedMark : Brushes.Transparent;
            button.IsTabStop = isSelected;
            if (day is { } date) Identify(button, $"dashboard-calendar-day-{date:yyyy-MM-dd}", $"{date:yyyy年M月d日}");
        }
    }

    private void ToggleMonthView()
    {
        if (monthsPane.IsVisible)
        {
            ShowMonthView(false);
            FocusDay();
            return;
        }
        updatingYears = true;
        shownYear = shownMonth.Year;
        if (years.ItemsSource is not IReadOnlyList<int> current || current.Count != max.Year - min.Year + 1 || current[0] != min.Year)
            years.ItemsSource = Enumerable.Range(min.Year, max.Year - min.Year + 1).ToArray();
        years.SelectedItem = shownYear;
        updatingYears = false;
        RenderMonths();
        ShowMonthView(true);
        Dispatcher.UIThread.Post(() =>
        {
            if (!monthsPane.IsEffectivelyVisible) return;
            years.ScrollIntoView((object)shownYear);
            monthButtons[shownMonth.Month - 1].Focus(NavigationMethod.Tab);
        }, DispatcherPriority.Loaded);
    }

    private void ShowMonthView(bool visible)
    {
        monthsPane.IsVisible = visible;
        daysPane.IsVisible = footer.IsVisible = previous.IsVisible = next.IsVisible = !visible;
    }

    private void RenderMonths()
    {
        for (var index = 0; index < monthButtons.Length; index++)
        {
            var month = new DateTime(shownYear, index + 1, 1);
            var button = monthButtons[index];
            var label = (TextBlock)button.Content!;
            var isToday = month == FirstOfMonth(dateToday);
            var selected = month == shownMonth;
            button.IsEnabled = month >= FirstOfMonth(min) && month <= FirstOfMonth(max);
            button.Background = isToday ? TodayMark : selected ? SelectedMark : Brushes.Transparent;
            label.FontWeight = selected || isToday ? FontWeight.Bold : FontWeight.Normal;
            label.Foreground = !button.IsEnabled ? Disabled : isToday ? Brushes.White : Ink;
        }
    }

    private void SelectMonth(int month)
    {
        SetCursor(InMonth(new DateTime(shownYear, month, 1), cursor.Day));
        ShowMonthView(false);
        FocusDay();
    }

    private void SetCursor(DateTime date)
    {
        cursor = Clamp(date);
        shownMonth = FirstOfMonth(cursor);
        RenderDays();
    }

    private void NavigateFromKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (monthsPane.IsVisible) ToggleMonthView();
            else if (previewActive)
            {
                previewActive = false;
                preview(null);
                SetCursor(openingDate);
                FocusDay();
            }
            else close();
            e.Handled = true;
            return;
        }
        if (e.Source is not Button button || !dayButtons.Contains(button)) return;
        var dayStep = e.Key switch
        {
            Key.Left => -1, Key.Right => 1, Key.Up => -7, Key.Down => 7,
            Key.Home => -((int)cursor.DayOfWeek + 6) % 7,
            Key.End => 6 - ((int)cursor.DayOfWeek + 6) % 7,
            _ => 0
        };
        var original = cursor;
        if (e.Key is Key.PageUp or Key.PageDown)
        {
            var step = e.Key == Key.PageUp ? -1 : 1;
            SetCursor(MoveByMonths(cursor, e.KeyModifiers.HasFlag(KeyModifiers.Control) ? step * 12 : step));
        }
        else if (dayStep != 0)
        {
            var number = DateOnly.FromDateTime(cursor).DayNumber;
            var moved = Math.Clamp(number + dayStep, DateOnly.FromDateTime(min).DayNumber, DateOnly.FromDateTime(max).DayNumber);
            SetCursor(DateOnly.FromDayNumber(moved).ToDateTime(TimeOnly.MinValue));
        }
        else if (e.Key is not (Key.Home or Key.End)) return;
        if (cursor != original)
        {
            previewActive = cursor != openingDate;
            preview(previewActive ? cursor : null);
        }
        FocusDay();
        e.Handled = true;
    }

    private Button Arrow(string text, string icon, int step)
    {
        var button = ActionButton(text, new PhosphorIcon(icon, "light") { Width = 20, Height = 20 },
            () => SetCursor(MoveByMonths(cursor, step)));
        button.Height = 26;
        return button;
    }

    private DateTime MoveByMonths(DateTime date, int step)
    {
        static int Index(DateTime value) => (value.Year - 1) * 12 + value.Month - 1;
        var index = Math.Clamp(Index(date) + step, Index(min), Index(max));
        return InMonth(new DateTime(index / 12 + 1, index % 12 + 1, 1), date.Day);
    }

    private DateTime Clamp(DateTime date) => date < min ? min : date > max ? max : date;
    private bool IsAvailable(DateTime date) => date >= min && date <= max;
    private static DateTime FirstOfMonth(DateTime value) => new(value.Year, value.Month, 1);
    private static DateTime InMonth(DateTime month, int day) => month.AddDays(Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)) - 1);

    private static Grid Matrix(int rows, int columns, double rowHeight)
    {
        var grid = new Grid();
        for (var index = 0; index < rows; index++) grid.RowDefinitions.Add(new RowDefinition(new GridLength(rowHeight)));
        for (var index = 0; index < columns; index++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        return grid;
    }

    private static void Put(Grid grid, Control child, int row, int column)
    {
        Grid.SetRow(child, row); Grid.SetColumn(child, column);
        grid.Children.Add(child);
    }

    private static Button ActionButton(string name, Control content, Action action)
    {
        var button = new Button
        {
            Content = content, MinWidth = 0, MinHeight = 0, Padding = default, BorderThickness = default,
            CornerRadius = new CornerRadius(2), Background = Brushes.Transparent, Foreground = Ink,
            Classes = { "color-action", "dashboard-calendar-action" }
        };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock Label(string text, IBrush? foreground = null, bool bold = false, FontFamily? font = null) => new NativeCssTextBlock
    {
        Text = text, FontSize = 12, LineHeight = 18, FontFamily = font ?? Font, Foreground = foreground ?? Ink,
        FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
    private static void Identify(Control control, string id, string name)
    {
        AutomationProperties.SetAutomationId(control, id);
        AutomationProperties.SetName(control, name);
    }
}
