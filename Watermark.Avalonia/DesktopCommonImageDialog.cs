using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;

namespace Watermark.Avalonia;

public sealed class DesktopCommonImageDialog : DesktopModalDialog<bool>
{
    private readonly NativeCommonImageSurface surface;
    public Task PendingLoad => surface.PendingLoad;

    public DesktopCommonImageDialog(Window owner, Control background, string title, string url,
        Func<string, CancellationToken, Task<Bitmap?>>? loader = null)
        : this(owner, background, title, new NativeCommonImageSurface(title, url, loader)) { }

    private DesktopCommonImageDialog(Window owner, Control background, string title, NativeCommonImageSurface surface)
        : base(owner, background, Wrap(surface.View), 332, "desktop-common-image", title, false,
            () => _ = surface.StopAsync(), surface.StopAsync)
    {
        this.surface = surface;
    }

    public void KeepFocus()
    {
        if (IsOpen && !IsKeyboardFocusWithin) Frame.Focus();
    }

    private static Control Wrap(Grid image)
    {
        var body = new Border { Padding = new Thickness(16), Child = image };
        var scroll = new ScrollViewer
        {
            Content = body, Padding = default, AllowAutoHide = false, UseLayoutRounding = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetAutomationId(scroll, "desktop-common-image-scroll");
        return scroll;
    }
}
