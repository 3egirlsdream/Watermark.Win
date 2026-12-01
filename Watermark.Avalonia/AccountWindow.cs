using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Standalone MacExplorer/FKFinder DialogWindow host for account flows.</summary>
public sealed class AccountWindow : DesktopDialogWindow
{
    private readonly DesktopAccountForm form;
    private readonly NativeToast toast = new();

    public NativeAccountMode Mode => form.Mode;
    public event Action<string, bool>? Notice;

    public AccountWindow(IWMAccountService accounts, Func<string, string, Task<bool>> confirm,
        Func<string, Task> openUrl, NativeAccountMode mode = NativeAccountMode.Login)
    {
        Width = 390;
        MaxHeight = 800;
        SizeToContent = SizeToContent.Height;
        ShowInTaskbar = false;
        form = new DesktopAccountForm(accounts, confirm, openUrl, mode);
        Title = form.CurrentTitle;
        form.TitleChanged += title => Title = title;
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
