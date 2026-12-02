using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

public sealed class DesktopMembershipDialog : DesktopModalDialog<bool>
{
    public DesktopMembershipForm Form { get; }

    public DesktopMembershipDialog(Window owner, Control background, DesktopMembershipForm form)
        : base(owner, background, new ScrollViewer
        {
            Content = form, Padding = default,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        }, 720, "desktop-membership-dialog", "开通会员", false, form.Dispose, () => form.PendingDisposal, form.RequestClose)
    {
        Form = form;
        form.BlocksDismissalChanged += blocked => SetDialogCanClose(!blocked);
        CycleFocus(() => form.KeyboardOrder, revealPadding: 4);
        form.Finished += Complete;
    }

    public void KeepFocus()
    {
        if (IsOpen && !IsKeyboardFocusWithin) Frame.Focus();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (Form is null) return;
        var width = e.NewSize.Width;
        Form.ApplyViewport(width);
        var narrow = width <= 760;
        Frame.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Frame.Margin = narrow ? new Thickness(24, 0, 0, 0) : default;
        // The original narrow card extends to the right of its 24px outer margin.
        if (narrow) Frame.Width = Math.Max(0, width - 28);
    }
}
