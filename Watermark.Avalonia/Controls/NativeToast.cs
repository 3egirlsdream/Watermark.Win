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
    public NativeToast()
    {
        Child = text; IsVisible = false; CornerRadius = new CornerRadius(7); Padding = new Thickness(13, 9); MinHeight = 34;
        Margin = new Thickness(16, 0, 16, 18);
        BoxShadow = new BoxShadows(new BoxShadow { Blur = 28, OffsetY = 10, Color = Color.Parse("#331F2937") });
        HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Bottom;
        timer.Tick += (_, _) => Hide();
    }
    public void Show(string message, bool error = false)
    {
        if (active?.TryGetTarget(out var previous) == true && !ReferenceEquals(previous, this)) previous.Hide();
        active = new WeakReference<NativeToast>(this);
        text.Text = message; Background = new SolidColorBrush(Color.Parse(error ? "#B34434" : "#263447"));
        IsVisible = true; timer.Stop(); timer.Start();
    }
    private void Hide() { IsVisible = false; timer.Stop(); }
    public void Dispose() { Hide(); if (active?.TryGetTarget(out var previous) == true && ReferenceEquals(previous, this)) active = null; }
}
