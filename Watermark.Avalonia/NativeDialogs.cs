using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Watermark.Avalonia;

internal static class NativeDialogs
{
    public static async Task<bool> ConfirmAsync(Window owner, string title, string text)
    {
        var dialog = new Window { Title = title, Width = 400, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 20 }; panel.Children.Add(new TextBlock { Text = text, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var no = new Button { Content = "取消" }; no.Click += (_, _) => dialog.Close(false);
        var yes = new Button { Content = "确定" }; yes.Click += (_, _) => dialog.Close(true);
        buttons.Children.Add(no); buttons.Children.Add(yes); panel.Children.Add(buttons); dialog.Content = panel; return await dialog.ShowDialog<bool>(owner);
    }
    public static Task OpenUrlAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new ArgumentException("链接必须使用 HTTP 或 HTTPS。", nameof(url));
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); return Task.CompletedTask;
    }
}
