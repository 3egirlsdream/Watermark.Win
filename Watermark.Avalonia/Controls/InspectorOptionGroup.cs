using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

public sealed record InspectorOption<T>(T Value, string Label, string Icon = "");

/// <summary>The fixed-choice segmented control used by the original template inspector.</summary>
public sealed class InspectorOptionGroup<T> : StackPanel
{
    private readonly RadioButton[] buttons;
    private readonly InspectorOption<T>[] options;
    private readonly Action<T> changed;
    private readonly bool fixedSelection;
    private T value;
    private bool selecting;

    public InspectorOptionGroup(string label, T value, IEnumerable<InspectorOption<T>> options, Action<T> changed,
        bool inlineLabel = false, bool desktopTypography = false, bool fixedSelection = false, bool wrapOptions = false)
    {
        this.value = value; this.options = options.ToArray(); this.changed = changed; this.fixedSelection = fixedSelection;
        Spacing = 5; UseLayoutRounding = false; Classes.Add("inspector-options"); AutomationProperties.SetName(this, label);
        TextBlock caption = desktopTypography
            ? new NativeCssTextBlock { Text = label, FontSize = 10, LineHeight = 15, FontWeight = FontWeight.Bold,
                FontFamily = NativeCssSystemFonts.Resolve(DesktopColorTypography.Family, FontWeight.Bold), Foreground = Brush("#657284"), VerticalAlignment = VerticalAlignment.Center }
            : new TextBlock { Text = label, FontSize = inlineLabel ? 12 : 10, FontWeight = FontWeight.Bold, Foreground = Brush("#657284"), VerticalAlignment = VerticalAlignment.Center };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(',', this.options.Select(_ => "*"))), ColumnSpacing = 3 };
        var frame = new Border { Background = Brush("#EFEFF0"), CornerRadius = new CornerRadius(13), Padding = new Thickness(3),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 1, Blur = 2, Color = Color.Parse("#091D2430"), IsInset = true }), Child = grid };
        if (inlineLabel)
        {
            var inline = new Grid { ColumnDefinitions = new ColumnDefinitions("34,*"), ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center };
            inline.Children.Add(caption); Grid.SetColumn(frame, 1); inline.Children.Add(frame); Children.Add(inline);
        }
        else { Children.Add(caption); Children.Add(frame); }
        var group = "inspector-" + Guid.NewGuid().ToString("N");
        buttons = this.options.Select((option, index) =>
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (option.Icon.Length > 0) content.Children.Add(new PhosphorIcon(option.Icon) { Width = 16, Height = 16 });
            TextBlock text = desktopTypography
                ? new NativeCssTextBlock { FontFamily = DesktopColorTypography.Family, LineHeight = inlineLabel ? 15 : 16.5 }
                : new TextBlock();
            text.Text = option.Label;
            text.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(text);
            // A rejected selection is restored by this group. Avalonia must not then
            // uncheck the original option when it finishes processing the click.
            var button = new RadioButton { Content = content, GroupName = fixedSelection ? $"{group}-{index}" : group, MinWidth = 0, Height = 30, MinHeight = 30,
                Padding = new Thickness(inlineLabel ? 3 : 6, 0), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(10),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                FontSize = inlineLabel ? 10 : 11, Classes = { "inspector-option" } };
            if (desktopTypography) button.Classes.Add("desktop-inspector-option");
            AutomationProperties.SetName(button, option.Label); ToolTip.SetTip(button, option.Label); Grid.SetColumn(button, index); grid.Children.Add(button);
            button.IsCheckedChanged += (_, _) => { if (button.IsChecked == true && !selecting && IsEffectivelyEnabled && button.IsEffectivelyEnabled) Select(index, true); };
            button.KeyDown += (_, e) => Navigate(e, index);
            return button;
        }).ToArray();
        if (wrapOptions && buttons.Length > 3)
        {
            grid.SizeChanged += (_, args) =>
            {
                var columns = args.NewSize.Width < 224 ? 2 : buttons.Length;
                if (grid.ColumnDefinitions.Count == columns) return;
                grid.ColumnDefinitions = new ColumnDefinitions(string.Join(',', Enumerable.Repeat("*", columns)));
                grid.RowDefinitions = new RowDefinitions(string.Join(',', Enumerable.Repeat("Auto", (buttons.Length + columns - 1) / columns)));
                grid.RowSpacing = columns == 2 ? 3 : 0;
                for (var index = 0; index < buttons.Length; index++)
                {
                    Grid.SetColumn(buttons[index], index % columns);
                    Grid.SetRow(buttons[index], index / columns);
                }
            };
        }
        Select(Array.FindIndex(this.options, option => EqualityComparer<T>.Default.Equals(option.Value, value)), false);
    }

    private void Select(int index, bool notify)
    {
        if (fixedSelection && notify)
            index = Array.FindIndex(options, option => EqualityComparer<T>.Default.Equals(option.Value, value));
        if (index < 0) return;
        var next = options[index].Value; var different = !EqualityComparer<T>.Default.Equals(value, next); value = next;
        selecting = true;
        try { for (var item = 0; item < buttons.Length; item++) buttons[item].IsChecked = item == index; }
        finally { selecting = false; }
        if (notify && different) changed(next);
    }

    private void Navigate(KeyEventArgs e, int index)
    {
        if (!IsEffectivelyEnabled || e.Handled) return;
        var next = e.Key switch { Key.Right or Key.Down => (index + 1) % buttons.Length, Key.Left or Key.Up => (index + buttons.Length - 1) % buttons.Length,
            Key.Home => 0, Key.End => buttons.Length - 1, _ => -1 };
        if (next < 0) return;
        var button = buttons[next];
        if (button.Classes.Contains("desktop-inspector-option")) button.Focus(NavigationMethod.Directional);
        else button.Focus();
        Select(next, true); e.Handled = true;
    }
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}
