using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Watermark.Avalonia;

internal static class NativeDialogs
{
    public static Task<bool> ConfirmAsync(Window owner, string title, string text, bool warning = false) =>
        new DesktopConfirmationWindow(owner, title, text, warning).ShowConfirmationAsync();

    public static Task OpenUrlAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException("链接必须使用 HTTP 或 HTTPS。", nameof(url));
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        return Task.CompletedTask;
    }

    /// <summary>Projects the shared confirmation over its owner's client area for commands using a native modal window.</summary>
    internal sealed class DesktopConfirmationWindow : Window
    {
        private readonly Window owner;
        private readonly DesktopConfirmDialog confirmation;

        public DesktopConfirmationWindow(Window owner, string title, string text, bool warning)
        {
            this.owner = owner;
            Title = title;
            SystemDecorations = SystemDecorations.None;
            ShowInTaskbar = false;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
            Background = Brushes.Transparent;
            UseLayoutRounding = false;

            var backdrop = new Grid();
            confirmation = new DesktopConfirmDialog(this, backdrop, title, text, warning);
            Content = new Grid { Children = { backdrop, confirmation } };
        }

        public async Task<bool> ShowConfirmationAsync()
        {
            SyncClientArea();
            owner.PositionChanged += OnOwnerMoved;
            owner.SizeChanged += OnOwnerResized;
            owner.ScalingChanged += OnScalingChanged;
            owner.Activated += OnOwnerActivated;
            ScalingChanged += OnScalingChanged;
            try
            {
                var closed = ShowDialog<bool>(owner);
                UpdateLayout();
                if (await Task.WhenAny(closed, confirmation.Result) == confirmation.Result && IsVisible)
                    Close(await confirmation.Result);
                return await closed;
            }
            finally
            {
                owner.PositionChanged -= OnOwnerMoved;
                owner.SizeChanged -= OnOwnerResized;
                owner.ScalingChanged -= OnScalingChanged;
                owner.Activated -= OnOwnerActivated;
                ScalingChanged -= OnScalingChanged;
                await confirmation.DisposeAsync();
            }
        }

        private void OnOwnerMoved(object? sender, PixelPointEventArgs args) => SyncClientArea();
        private void OnOwnerResized(object? sender, SizeChangedEventArgs args) => SyncClientArea();
        private void OnScalingChanged(object? sender, EventArgs args) => SyncClientArea();
        private void OnOwnerActivated(object? sender, EventArgs args)
        {
            if (IsVisible) Activate();
        }

        private void SyncClientArea()
        {
            Position = owner.PointToScreen(default);
            Width = owner.ClientSize.Width;
            Height = owner.ClientSize.Height;
        }
    }
}
