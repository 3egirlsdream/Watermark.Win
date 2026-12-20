using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.MobileUI;

/// <summary>The original fullscreen dialog: one scroll owner and a natural-flow card.</summary>
internal sealed class MobileNewTemplateSurface:ScrollViewer,IDisposable
{
    protected override Type StyleKeyOverride=>typeof(ScrollViewer);
    private readonly MobileNewTemplateForm form;
    private readonly MobileOverlayHost owner;
    private bool subscribed,disposed;
    public MobileNewTemplateSurface(MobileNewTemplateForm form,MobileOverlayHost owner)
    {
        this.form=form;this.owner=owner;UseLayoutRounding=false;
        MobileVisuals.BindToken(this,BackgroundProperty,"WindowBackgroundBrush");
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        MobileScrollPhysics.Attach(this);
        Content=new Border{Child=form,Margin=new(12),HorizontalAlignment=HorizontalAlignment.Stretch};
        AutomationProperties.SetAutomationId(this,"mobile-new-template-surface");UpdateSafeArea();
    }
    private void UpdateSafeArea(){if(disposed)return;Margin=new(0,0,0,owner.BottomSafeArea);UpdateMinimumHeight();}
    private void UpdateMinimumHeight(){if(!disposed)form.MinHeight=Math.Max(0,Viewport.Height-24);}
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e){base.OnPropertyChanged(e);if(e.Property==ViewportProperty&&form is not null)UpdateMinimumHeight();}
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e){base.OnAttachedToVisualTree(e);if(!subscribed){owner.SafeAreaChanged+=UpdateSafeArea;subscribed=true;}UpdateSafeArea();}
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e){Unsubscribe();base.OnDetachedFromVisualTree(e);}
    private void Unsubscribe(){if(subscribed){owner.SafeAreaChanged-=UpdateSafeArea;subscribed=false;}}
    public void Dispose(){if(disposed)return;disposed=true;Unsubscribe();Content=null;}
}
