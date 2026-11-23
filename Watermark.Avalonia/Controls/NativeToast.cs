using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Watermark.Avalonia.Controls;

/// <summary>The same compact, single bottom notice used by the desktop workspace.</summary>
public sealed class NativeToast : Border, IDisposable
{
    private static WeakReference<NativeToast>? active;
    private readonly TextBlock text = new() { Foreground = Brushes.White, FontSize = 11, LineHeight = 16, TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(4) };
    private Action? onAction;
    private long version;
    public NativeToast()
    {
        Child = text; IsVisible = false; CornerRadius = new CornerRadius(7); Padding = new Thickness(13, 9); MinHeight = 34;
        Margin = new Thickness(16, 0, 16, 18);
        BoxShadow = new BoxShadows(new BoxShadow { Blur = 28, OffsetY = 10, Color = Color.Parse("#331F2937") });
        HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Bottom;
        timer.Tick += (_, _) => Hide();
    }
    public void Show(string message, bool error = false) => Show(message,error,null,null);
    public void Show(string message, bool error, string? actionLabel, Action? action)
    {
        if (active?.TryGetTarget(out var previous) == true && !ReferenceEquals(previous, this)) previous.Hide();
        active = new WeakReference<NativeToast>(this);
        var requested = ++version;
        onAction = action;
        Child = null;
        if (text.Parent is Grid oldRow) oldRow.Children.Remove(text);
        if (action is not null && !string.IsNullOrWhiteSpace(actionLabel))
        {
            // Match wm-toast.css: only the message owns 9px vertical padding;
            // the 28px action is centered beside the resulting 34px message row.
            Padding = new Thickness(0);
            text.Margin = new Thickness(13, 9);
            var link = new Button { Content = actionLabel, FontSize = 11, FontWeight = FontWeight.Medium,
                Foreground = new SolidColorBrush(Color.Parse("#DCEAFF")), Background = Brushes.Transparent,
                MinHeight = 0, Height = 28, Padding = new Thickness(8, 0), Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center, Classes = { "tool", "color-action" } };
            global::Avalonia.Automation.AutomationProperties.SetName(link, actionLabel);
            link.Click += (_, _) => { if (!IsVisible || requested != version) return; var invoke = onAction; Hide(); invoke?.Invoke(); };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(text); Grid.SetColumn(link, 1); row.Children.Add(link); Child = row;
        }
        else
        {
            Padding = new Thickness(13, 9);
            text.Margin = new Thickness(0);
            Child = text;
        }
        text.Text = message; Background = new SolidColorBrush(Color.Parse(error ? "#B34434" : "#263447"));
        IsVisible = true; timer.Stop(); timer.Start();
    }
    private void Hide() { IsVisible = false; timer.Stop(); onAction=null;version++; }
    public void Dispose() { Hide(); if (active?.TryGetTarget(out var previous) == true && ReferenceEquals(previous, this)) active = null; }
}
