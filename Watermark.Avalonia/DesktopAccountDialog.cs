using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

public sealed class DesktopAccountDialog : DesktopModalDialog<bool>
{
    private bool revealFocusPending;

    public DesktopAccountForm Form { get; }

    public DesktopAccountDialog(Window owner, Control background, DesktopAccountForm form)
        : base(owner, background, new ScrollViewer
        {
            Content = form,
            Padding = default,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        }, 390, "desktop-account-dialog", "账号", false, form.Dispose, () => form.Disposed, form.RequestClose)
    {
        Form = form;
        Frame.CornerRadius = new CornerRadius(11);
        Frame.BoxShadow = new(new BoxShadow { OffsetY = 20, Blur = 58, Color = Color.Parse("#3D18202C") });
        CycleFocus(() => Form.GetVisualDescendants().OfType<Control>()
            .Where(control => (control.Classes.Contains("account-command") || control.Classes.Contains("account-field")
                    || control.Classes.Contains("account-agreement"))
                && control.Focusable && control.IsEffectivelyEnabled && control.IsEffectivelyVisible
                && KeyboardNavigation.GetIsTabStop(control))
            .ToArray());
        form.Finished += Complete;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (double.IsFinite(availableSize.Width) && double.IsFinite(availableSize.Height))
            ResizeFrame(availableSize);
        return base.MeasureOverride(availableSize);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (!IsOpen || revealFocusPending || (e.NewSize.Height >= e.PreviousSize.Height && e.NewSize.Width >= e.PreviousSize.Width))
            return;

        revealFocusPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            revealFocusPending = false;
            if (IsOpen && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control focused
                && focused.IsEffectivelyEnabled && focused.IsEffectivelyVisible
                && focused.GetVisualAncestors().Contains(Form))
            {
                // Leave room for the focus ring and the textbox glow outside the control's bounds.
                focused.BringIntoView(new Rect(focused.Bounds.Size).Inflate(4));
            }
        }, DispatcherPriority.Loaded);
    }

    protected override void LimitFrameHeight(double viewportHeight)
    {
        if (viewportHeight > 0 && Frame.Width > 0)
        {
            Form.Measure(new Size(Frame.Width, double.PositiveInfinity));
            var contentHeight = Form.DesiredSize.Height;
            // The original centers a dialog box up to 90% of the viewport, and allows the card to paint below it.
            var overflow = contentHeight - viewportHeight * .9;
            if (overflow > 0 && contentHeight <= viewportHeight * .95)
            {
                Frame.MaxHeight = contentHeight;
                Frame.Margin = new Thickness(0, overflow, 0, 0);
                return;
            }
        }

        base.LimitFrameHeight(viewportHeight);
        Frame.Margin = default;
    }

    public void KeepFocus()
    {
        if (IsOpen && !IsKeyboardFocusWithin) Frame.Focus();
    }
}
