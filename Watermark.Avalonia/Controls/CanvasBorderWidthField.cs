using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>The four independently selected sides used by the shared border crop.</summary>
public sealed class CanvasBorderWidthField : UniformGrid
{
    private readonly List<(CheckBox Input, Func<WMBorderSameWidth, bool> Read)> sides = [];
    private bool presenting;

    public CanvasBorderWidthField(WMBorderSameWidth value,
        Action<string, Action<WMBorderSameWidth>> change, bool touch = false)
    {
        Columns = 4;
        if (touch) MinHeight = 40;
        Add("上", v => v.Top, (v, selected) => v.Top = selected);
        Add("下", v => v.Bottom, (v, selected) => v.Bottom = selected);
        Add("左", v => v.Left, (v, selected) => v.Left = selected);
        Add("右", v => v.Right, (v, selected) => v.Right = selected);
        Present(value);

        void Add(string label, Func<WMBorderSameWidth, bool> read, Action<WMBorderSameWidth, bool> write)
        {
            var input = new CheckBox
            {
                Content = label, MinWidth = 0, MinHeight = touch ? 32 : 28,
                Padding = new Thickness(6, 0, 0, 0), FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(input, "边框等宽 " + label);
            input.IsCheckedChanged += (_, _) =>
            {
                if (presenting || !input.IsEffectivelyEnabled) return;
                var selected = input.IsChecked == true;
                change("边框等宽 " + label, target => write(target, selected));
            };
            sides.Add((input, read)); Children.Add(input);
        }
    }

    public void Present(WMBorderSameWidth value)
    {
        presenting = true;
        try { foreach (var (input, read) in sides) input.IsChecked = read(value); }
        finally { presenting = false; }
    }
}
