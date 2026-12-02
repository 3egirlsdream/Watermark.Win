using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Watermark.Avalonia;

internal static class NativeDialogs
{
    internal static readonly BoxShadows DesktopDialogShadow = BoxShadows.Parse(
        "0 0 34 -10 #30000000, 0 4 14 -4 #1C000000");

    public static Task<bool> ConfirmAsync(Window owner, string title, string text, bool warning = false)
    {
        if (owner is DesktopChromeWindow { WindowOverlayHost: { } host } && owner.Content is Control background)
            return ShowInHostAsync(owner, host, background, (o, bg) => new DesktopConfirmDialog(o, bg, title, text, warning));
        return new DesktopConfirmationWindow(title, text, warning).ShowConfirmationAsync(owner);
    }

    internal static async Task<T?> ShowInHostAsync<T>(Window owner, Grid host, Control background, Func<Window, Control, DesktopModalDialog<T>> factory)
    {
        await using var dialog = factory(owner, background);
        host.Children.Add(dialog);
        try { return await dialog.Result; }
        finally { host.Children.Remove(dialog); }
    }

    public static Task OpenUrlAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException("链接必须使用 HTTP 或 HTTPS。", nameof(url));
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        return Task.CompletedTask;
    }

    internal static void ConfigureClientOverlay(Window dialog)
    {
        dialog.SystemDecorations = SystemDecorations.None;
        dialog.ShowInTaskbar = false;
        dialog.CanResize = false;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        dialog.Background = Brushes.Transparent;
        dialog.UseLayoutRounding = false;
    }

    /// <summary>Present an owned Windows modal over exactly the owner's client area, even if it moves or changes DPI.</summary>
    internal static async Task<T?> ShowOverClientAsync<T>(Window owner, Window dialog, DesktopModalDialog<T> overlay)
    {
        SyncClientArea();
        owner.PositionChanged += OnOwnerMoved;
        owner.SizeChanged += OnOwnerResized;
        owner.ScalingChanged += OnScalingChanged;
        owner.Activated += OnOwnerActivated;
        dialog.ScalingChanged += OnScalingChanged;
        try
        {
            var closed = dialog.ShowDialog<T?>(owner);
            dialog.UpdateLayout();
            if (await Task.WhenAny(closed, overlay.Result) == overlay.Result && dialog.IsVisible)
                dialog.Close(await overlay.Result);
            return await closed;
        }
        finally
        {
            owner.PositionChanged -= OnOwnerMoved;
            owner.SizeChanged -= OnOwnerResized;
            owner.ScalingChanged -= OnScalingChanged;
            owner.Activated -= OnOwnerActivated;
            dialog.ScalingChanged -= OnScalingChanged;
            await overlay.DisposeAsync();
        }

        void OnOwnerMoved(object? sender, PixelPointEventArgs args) => SyncClientArea();
        void OnOwnerResized(object? sender, SizeChangedEventArgs args) => SyncClientArea();
        void OnScalingChanged(object? sender, EventArgs args) => SyncClientArea();
        void OnOwnerActivated(object? sender, EventArgs args)
        {
            if (dialog.IsVisible) dialog.Activate();
        }

        void SyncClientArea()
        {
            dialog.Position = owner.PointToScreen(default);
            dialog.Width = owner.ClientSize.Width;
            dialog.Height = owner.ClientSize.Height;
        }
    }

    internal sealed class DesktopConfirmationWindow : Window
    {
        private readonly DesktopConfirmDialog confirmation;

        public DesktopConfirmationWindow(string title, string text, bool warning)
        {
            Title = title;
            ConfigureClientOverlay(this);
            var backdrop = new Grid();
            confirmation = new DesktopConfirmDialog(this, backdrop, title, text, warning);
            Content = new Grid { Children = { backdrop, confirmation } };
        }

        public Task<bool> ShowConfirmationAsync(Window owner) => ShowOverClientAsync(owner, this, confirmation);
    }
}
