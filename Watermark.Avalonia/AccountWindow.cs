using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Standalone host for callers that do not already have a workspace overlay.</summary>
public sealed class AccountWindow : Window
{
    private readonly DesktopAccountForm form;
    private readonly NativeToast toast = new();

    public NativeAccountMode Mode => form.Mode;
    public event Action<string, bool>? Notice;

    public AccountWindow(IWMAccountService accounts, Func<string, string, Task<bool>> confirm,
        Func<string, Task> openUrl, NativeAccountMode mode = NativeAccountMode.Login)
    {
        Title = "账号";
        Width = 390;
        MaxHeight = 800;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.Transparent;
        form = new DesktopAccountForm(accounts, confirm, openUrl, mode);
        Content = new Grid
        {
            Children =
            {
                new ScrollViewer { Content = form, Padding = default, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden },
                toast
            }
        };
        form.Notice += (message, error) => { toast.Show(message, error); Notice?.Invoke(message, error); };
        form.Finished += result => Close(result);
        KeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            args.Handled = true;
            form.RequestClose();
        };
        Closing += (_, args) => { if (form.IsBusy) args.Cancel = true; };
        Closed += (_, _) => { form.Dispose(); toast.Dispose(); };
    }

    public void SetMode(NativeAccountMode mode) => form.SetMode(mode);
}
