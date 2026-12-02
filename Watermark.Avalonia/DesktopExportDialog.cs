using Avalonia.Controls;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Export;

namespace Watermark.Avalonia;

public sealed class DesktopExportDialog : DesktopDialogWindow, IAsyncDisposable
{
    private readonly NativeToast toast = new();

    public DesktopExportStudioView View { get; }
    internal Task Presentation { get; private set; } = Task.CompletedTask;

    public DesktopExportDialog(IDesktopExportAdapter adapter)
    {
        View = new DesktopExportStudioView(adapter);
        Title = View.CurrentTitle;
        Width = 740;
        Height = 560;
        ShowInTaskbar = false;
        Content = new Grid { Children = { View, toast } };

        CanClose = !View.IsBusy;
        View.TitleChanged += title => Title = title;
        View.BusyChanged += busy => CanClose = !busy;
        View.CloseRequested += Close;
        View.Notice += ShowToast;
        Closing += (_, args) =>
        {
            if (args.CloseReason is WindowCloseReason.WindowClosing or WindowCloseReason.Undefined)
                args.Cancel = View.IsBusy;
        };
    }

    internal Task ShowForAsync(Window owner)
    {
        if ((owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary) is { } screen)
        {
            MaxWidth = screen.WorkingArea.Width / screen.Scaling;
            MaxHeight = screen.WorkingArea.Height / screen.Scaling;
        }
        return Presentation = ShowDialog(owner);
    }

    internal void ShowToast(string message, bool error) => toast.Show(message, error);

    protected override void HandleEscape() => View.RequestClose();

    public ValueTask DisposeAsync()
    {
        toast.Dispose();
        return View.DisposeAsync();
    }
}
