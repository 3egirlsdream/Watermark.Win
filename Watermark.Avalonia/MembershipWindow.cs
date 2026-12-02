using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Standalone MacExplorer/FKFinder DialogWindow host for membership.</summary>
public sealed class MembershipWindow : DesktopDialogWindow
{
    private readonly DesktopMembershipForm form;
    private readonly NativeToast toast = new();

    public event Action<string, bool>? Notice;
    public event Action? LoginRequested;
    public event Action? Paid;

    public MembershipWindow(IWMMembershipService membership, IWMAccountService accounts,
        IWMExternalActionService external, IWMMembershipPaymentClock? clock = null)
    {
        Title = "开通会员";
        Width = 720;
        MaxHeight = 800;
        SizeToContent = SizeToContent.Height;
        ShowInTaskbar = false;
        form = new DesktopMembershipForm(membership, accounts, external, clock);
        Content = new Grid
        {
            Children =
            {
                new ScrollViewer { Content = form, Padding = default, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden },
                toast
            }
        };
        form.Notice += (message, error) => { toast.Show(message, error); Notice?.Invoke(message, error); };
        form.LoginRequested += () => LoginRequested?.Invoke();
        form.Paid += () => Paid?.Invoke();
        form.Finished += result => Close(result);
        Closing += (_, args) => { if (form.BlocksDismissal) args.Cancel = true; };
        Closed += (_, _) => { form.Dispose(); toast.Dispose(); };
        KeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            args.Handled = true;
            form.RequestClose();
        };
    }
}
