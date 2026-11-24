using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Watermark.MobileUI;

/// <summary>Original padding-zero fullscreen card; the shell already owns top/side insets.</summary>
internal sealed class MobilePosterPhotoAssignmentSurface:ScrollViewer,IDisposable
{
    protected override Type StyleKeyOverride=>typeof(ScrollViewer);
    private readonly MobileOverlayHost owner;private bool subscribed,disposed;
    public MobilePosterPhotoAssignmentSurface(MobilePosterPhotoAssignment form,MobileOverlayHost owner)
    {
        this.owner=owner;Content=form;UseLayoutRounding=false;HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;VerticalScrollBarVisibility=ScrollBarVisibility.Auto;AutomationProperties.SetAutomationId(this,"mobile-poster-assignment-surface");UpdateSafeArea();
    }
    private void UpdateSafeArea(){if(!disposed)Margin=new(0,0,0,owner.BottomSafeArea);}
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e){base.OnAttachedToVisualTree(e);if(!subscribed){owner.SafeAreaChanged+=UpdateSafeArea;subscribed=true;}UpdateSafeArea();}
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e){Unsubscribe();base.OnDetachedFromVisualTree(e);}
    private void Unsubscribe(){if(subscribed){owner.SafeAreaChanged-=UpdateSafeArea;subscribed=false;}}
    public void Dispose(){if(disposed)return;disposed=true;Unsubscribe();Content=null;}
}
