using Avalonia;
using Avalonia.Controls;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

public sealed class MobilePosterPhotoAssignment:PosterPhotoAssignmentForm
{
    public MobilePosterPhotoAssignment(WMNativePhotoSelection selection,int slots,IWMPhotoPicker picker,IWMHapticFeedback? haptic=null):base(selection,slots,picker,haptic){}
    private void Resize(){var size=TopLevel.GetTopLevel(this)?.ClientSize??Bounds.Size;ApplyViewport(size.Width,size.Height);}
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e){base.OnAttachedToVisualTree(e);Resize();}
    protected override void OnSizeChanged(SizeChangedEventArgs e){base.OnSizeChanged(e);Resize();}
}
