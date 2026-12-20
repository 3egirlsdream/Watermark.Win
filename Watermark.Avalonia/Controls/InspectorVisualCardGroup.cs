using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>Card-grid option picker with schematic visual previews and keyboard navigation.</summary>
public sealed class InspectorVisualCardGroup<T> : StackPanel
{
    private readonly RadioButton[] buttons;
    private readonly (T Value, string Label)[] options;
    private readonly Action<T> changed;
    private readonly Grid grid;
    private readonly int? preferredColumns;
    private T value;
    private bool selecting;

    public InspectorVisualCardGroup(
        string label,
        T value,
        IEnumerable<(T Value, string Label)> options,
        Func<T, Control> previewFactory,
        Action<T> changed,
        bool desktopTypography = false,
        int? preferredColumns = null)
    {
        this.value = value;
        this.options = options.ToArray();
        this.changed = changed;
        this.preferredColumns = preferredColumns;

        Spacing = 6;
        UseLayoutRounding = false;
        Classes.Add("inspector-options");
        Classes.Add("inspector-visual-cards");
        AutomationProperties.SetName(this, label);

        TextBlock caption = desktopTypography
            ? new NativeCssTextBlock
            {
                Text = label,
                FontSize = 10,
                LineHeight = 15,
                FontWeight = FontWeight.Bold,
                FontFamily = NativeCssSystemFonts.Resolve(DesktopColorTypography.Family, FontWeight.Bold),
                Foreground = new SolidColorBrush(Color.Parse("#657284")),
                VerticalAlignment = VerticalAlignment.Center
            }
            : new TextBlock
            {
                Text = label,
                FontSize = 10,
                FontWeight = FontWeight.Bold,
                Foreground = new SolidColorBrush(Color.Parse("#657284")),
                VerticalAlignment = VerticalAlignment.Center
            };
        Children.Add(caption);

        grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        Children.Add(grid);

        var group = "inspector-card-" + Guid.NewGuid().ToString("N");
        var previewHeight = desktopTypography ? 36d : 44d;

        buttons = this.options.Select((option, index) =>
        {
            var previewHost = new Border
            {
                Height = previewHeight,
                CornerRadius = new CornerRadius(5),
                ClipToBounds = true,
                Classes = { "inspector-visual-preview" },
                Child = previewFactory(option.Value)
            };

            TextBlock name = desktopTypography
                ? new NativeCssTextBlock
                {
                    Text = option.Label,
                    FontFamily = DesktopColorTypography.Family,
                    FontSize = 10,
                    LineHeight = 14,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Center
                }
                : new TextBlock
                {
                    Text = option.Label,
                    FontSize = 10,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Center
                };

            var stack = new StackPanel
            {
                Spacing = 4,
                Children = { previewHost, name }
            };

            var button = new RadioButton
            {
                Content = stack,
                GroupName = group,
                MinWidth = 0,
                Padding = desktopTypography ? new Thickness(4, 4, 4, 5) : new Thickness(4, 6, 4, 6),
                CornerRadius = new CornerRadius(8),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Classes = { "inspector-visual-card" }
            };
            if (desktopTypography) button.Classes.Add("desktop-inspector-option");
            AutomationProperties.SetName(button, option.Label);
            ToolTip.SetTip(button, option.Label);
            grid.Children.Add(button);
            button.IsCheckedChanged += (_, _) =>
            {
                if (button.IsChecked == true && !selecting && IsEffectivelyEnabled && button.IsEffectivelyEnabled)
                    Select(index, notify: true);
            };
            button.KeyDown += (_, e) => Navigate(e, index);
            return button;
        }).ToArray();

        ApplyColumns(ResolveColumns(double.PositiveInfinity));
        grid.SizeChanged += (_, args) => ApplyColumns(ResolveColumns(args.NewSize.Width));
        Select(Array.FindIndex(this.options, option => EqualityComparer<T>.Default.Equals(option.Value, value)), notify: false);
    }

    public void SetValue(T next) =>
        Select(Array.FindIndex(options, option => EqualityComparer<T>.Default.Equals(option.Value, next)), notify: false);

    public int ColumnCount => grid.ColumnDefinitions.Count;

    private int ResolveColumns(double width)
    {
        var count = buttons.Length;
        if (count <= 1) return 1;
        if (preferredColumns is { } fixedCols)
        {
            var capped = Math.Clamp(fixedCols, 1, count);
            return double.IsFinite(width) && width > 0 && width < 204 && capped > 2 ? 2 : capped;
        }
        if (count == 2) return 2;
        if (count == 4) return 2;
        return double.IsFinite(width) && width > 0 && width < 204 ? 2 : 3;
    }

    private void ApplyColumns(int columns)
    {
        columns = Math.Max(1, columns);
        if (grid.ColumnDefinitions.Count == columns && grid.RowDefinitions.Count > 0) return;
        var rows = (buttons.Length + columns - 1) / columns;
        grid.ColumnDefinitions = new ColumnDefinitions(string.Join(',', Enumerable.Repeat("*", columns)));
        grid.RowDefinitions = new RowDefinitions(string.Join(',', Enumerable.Repeat("Auto", rows)));
        for (var i = 0; i < buttons.Length; i++)
        {
            Grid.SetColumn(buttons[i], i % columns);
            Grid.SetRow(buttons[i], i / columns);
        }
    }

    private void Select(int index, bool notify)
    {
        if (index < 0) return;
        var next = options[index].Value;
        var different = !EqualityComparer<T>.Default.Equals(value, next);
        value = next;
        selecting = true;
        try
        {
            for (var i = 0; i < buttons.Length; i++)
                buttons[i].IsChecked = i == index;
        }
        finally
        {
            selecting = false;
        }
        if (notify && different) changed(next);
    }

    private void Navigate(KeyEventArgs e, int index)
    {
        if (!IsEffectivelyEnabled || e.Handled) return;
        var columns = Math.Max(1, grid.ColumnDefinitions.Count);
        var next = e.Key switch
        {
            Key.Right => (index + 1) % buttons.Length,
            Key.Left => (index + buttons.Length - 1) % buttons.Length,
            Key.Down => index + columns < buttons.Length ? index + columns : index,
            Key.Up => index - columns >= 0 ? index - columns : index,
            Key.Home => 0,
            Key.End => buttons.Length - 1,
            _ => -1
        };
        if (next < 0 || next == index) return;
        var button = buttons[next];
        if (button.Classes.Contains("desktop-inspector-option")) button.Focus(NavigationMethod.Directional);
        else button.Focus();
        Select(next, notify: true);
        e.Handled = true;
    }
}
