using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

/// <summary>The persistent original ExifConfig dialog, sized against its client viewport.</summary>
public sealed class DesktopTextContentDialog : DesktopModalDialog<bool>
{
    public TextContentEditor Form { get; }

    public DesktopTextContentDialog(Window owner, Control background, TextContentEditor form)
        : base(owner, background, form, 980, "desktop-text-content", "编辑文字内容", true,
            form.Dispose, () => Task.CompletedTask, () => { }, form.TryHandleBack)
    {
        Form = form;
        form.CloseOnEscape = false;
        if (DialogTitleBar is not null)
        {
            DialogTitleBar.CloseRequested -= RequestClose;
            DialogTitleBar.CloseRequested += () => Complete(false);
        }
        // Keep the focused frame inside the tab cycle so it enters the form before the window's other controls.
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetTabNavigation(Frame, KeyboardNavigationMode.Continue);
        KeyboardNavigation.SetIsTabStop(Frame, false);
        form.Completed += () => Complete(true);
        form.Cancelled += () => Complete(false);
    }

    protected override Size? FrameSizeForViewport(Size viewport) => new Size(
        Math.Min(980, Math.Min(viewport.Width * .94, Math.Max(0, viewport.Width - 48))),
        Math.Min(760, viewport.Height * .9));
}
