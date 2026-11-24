using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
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
        : base(owner, background, Wrap(surface.View), 300, "desktop-common-image", title, false,
            () => _ = surface.StopAsync(), surface.StopAsync)
    {
        this.surface = surface;
        Frame.CornerRadius = new CornerRadius(4);
        Frame.Background = Brushes.White;
        Frame.BoxShadow = BoxShadows.Parse("0 11 15 -7 #33000000, 0 24 38 3 #24000000, 0 9 46 8 #1F000000");
    }

    public void KeepFocus()
    {
        if (IsOpen && !IsKeyboardFocusWithin) Frame.Focus();
    }

    private static Border Wrap(Grid image)
    {
        var scroll = new ScrollViewer
        {
            Content = image, Padding = default, AllowAutoHide = false, UseLayoutRounding = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Classes = { "desktop-webview-scroll" }
        };
        AutomationProperties.SetAutomationId(scroll, "desktop-common-image-scroll");
        return new Border { Child = scroll, CornerRadius = new CornerRadius(4), ClipToBounds = true };
    }
}
