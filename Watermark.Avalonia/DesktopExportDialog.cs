using Avalonia;
using Avalonia.Controls;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Export;

namespace Watermark.Avalonia;

/// <summary>
/// Standalone modal export window that blocks its owner window and adapts to any
/// feature scenario via <see cref="IDesktopExportAdapter"/> (Watermark, StarTrail, ColorGrade, etc.).
/// </summary>
public sealed class DesktopExportDialog : DesktopModalDialog<bool>
{
    public DesktopExportStudioView View { get; }

    public DesktopExportDialog(Window owner, Control background, DesktopExportStudioView view)
        : base(owner, background, view, 720, "desktop-export-dialog", view.CurrentTitle, false,
            () => _ = view.DisposeAsync(), () => view.PendingDisposal, view.RequestClose)
    {
        View = view;
        view.TitleChanged += SetDialogTitle;
        view.BusyChanged += busy => SetDialogCanClose(!busy);
        view.CloseRequested += () => Complete(true);
    }

    protected override Size? FrameSizeForViewport(Size viewport) => new Size(
        Math.Min(740, Math.Max(560, viewport.Width - 64)),
        Math.Min(560, Math.Max(440, viewport.Height - 72)));

    public void KeepFocus()
    {
        if (IsOpen && !IsKeyboardFocusWithin) Frame.Focus();
    }

    /// <summary>
    /// Reusable entry point so any feature window (Watermark, StarTrail, ColorGrade)
    /// can present the shared blocking export modal with its own adapter.
    /// </summary>
    public static async Task ShowAsync(
        DesktopChromeWindow owner,
        Grid modalHost,
        Control background,
        IDesktopExportAdapter adapter,
        Action<string, bool>? notify = null,
        Action<DesktopExportDialog?>? trackActive = null)
    {
        var view = new DesktopExportStudioView(adapter);
        if (notify is not null) view.Notice += notify;
        var dialog = new DesktopExportDialog(owner, background, view);
        trackActive?.Invoke(dialog);
        modalHost.Children.Add(dialog);
        try
        {
            await dialog.Result;
        }
        finally
        {
            modalHost.Children.Remove(dialog);
            if (notify is not null) view.Notice -= notify;
            await dialog.DisposeAsync();
            trackActive?.Invoke(null);
        }
    }
}
