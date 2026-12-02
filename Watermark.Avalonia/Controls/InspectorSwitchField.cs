using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>The original dense inset switch, shared by desktop and mobile inspectors.</summary>
public sealed class InspectorSwitchField : Border
{
    public ToggleSwitch Toggle { get; }
    public TextBlock Caption { get; }

    public InspectorSwitchField(string label, bool value, bool card = false, bool mobile = false, string? caption = null)
    {
        Classes.Add("inspector-switch"); MinHeight = card ? 42 : 30;
        if (card)
        {
            Background = new SolidColorBrush(Color.Parse("#F1F3F6")); BorderBrush = new SolidColorBrush(Color.Parse("#143E4B5B"));
            BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(9);
            Padding = mobile ? new Thickness(10, 6, 8, 6) : new Thickness(9, 5, 7, 5);
        }
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = mobile ? 4 : 0, UseLayoutRounding = false };
        var captionSize = card ? 10 : 11;
        Caption = mobile
            ? new TextBlock { Text = caption ?? label, FontSize = captionSize, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse("#4A5768")) }
            : DesktopColorTypography.Text(caption ?? label, captionSize, captionSize * 1.5, "#4A5768", 700);
        Caption.TextWrapping = TextWrapping.Wrap;
        Caption.VerticalAlignment = VerticalAlignment.Center;
        Toggle = new ToggleSwitch { IsChecked = value, MinWidth = 0, MinHeight = 0, Width = 44, Height = 22, OnContent = null, OffContent = null,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Classes = { "inspector-inset-switch" } };
        if (!mobile) Toggle.Margin = new Thickness(0, 0, 2, 0);
        AutomationProperties.SetName(Toggle, label); ToolTip.SetTip(Toggle, label);
        row.Children.Add(Caption); Grid.SetColumn(Toggle, 1); row.Children.Add(Toggle); Child = row;
    }
}

public sealed class InspectorSwitchGrid : Grid
{
    public InspectorSwitchGrid(string name, bool mobile = false)
    {
        ColumnDefinitions = new ColumnDefinitions("*,*"); ColumnSpacing = RowSpacing = mobile ? 6 : 7; UseLayoutRounding = false;
        AutomationProperties.SetName(this, name);
    }
    public void Add(InspectorSwitchField field)
    {
        var index = Children.Count; if (index % 2 == 0) RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        SetRow(field, index / 2); SetColumn(field, index % 2); Children.Add(field);
    }
}
