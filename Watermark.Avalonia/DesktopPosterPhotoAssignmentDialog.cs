using Avalonia.Controls;
using Avalonia;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed class DesktopPosterPhotoAssignmentDialog:DesktopModalDialog<bool>
{
    public PosterPhotoAssignmentForm Form{get;}
    public DesktopPosterPhotoAssignmentDialog(Window owner,Control backgroundContent,WMNativePhotoSelection selection,int slots,IWMPhotoPicker? picker=null)
        :this(owner,backgroundContent,new PosterPhotoAssignmentForm(selection,slots,picker??NativePhotoPicker.ForWindow(owner,"替换照片",false))){}
    public DesktopPosterPhotoAssignmentDialog(Window owner,Control backgroundContent,PosterPhotoAssignmentForm form)
        :base(owner,backgroundContent,form,560,"desktop-poster-assignment","确认照片顺序",true,form.Dispose,()=>form.PendingDisposal,form.RequestCancel,form.TryHandleBack)
    {Form=form;form.Finished+=Complete;}
    protected override void OnSizeChanged(SizeChangedEventArgs e){base.OnSizeChanged(e);Form?.ApplyViewport(Bounds.Width,Bounds.Height);}
}
