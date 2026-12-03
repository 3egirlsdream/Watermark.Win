using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileTemplatesPageTests
{
    [AvaloniaTheory]
    [InlineData(310,300)][InlineData(390,400)][InlineData(768,360)]
    public async Task PosterAssignment_UsesOneFullscreenSurfaceAndCanReorderScrollAndCancelWithoutPhotoProcessing(int width,int height)
    {
        await using var f=await Fixture.CreateAsync(width,height);var canvas=AssignmentCanvas(f.Root,true);await f.Library.Store.SaveAsync(canvas,f.Library.TemplatesRoot);await f.Library.Library.RefreshChangedAsync();await f.Library.Library.EnsurePreviewAsync(canvas.ID);await f.Page.ReloadLocalAsync();
        f.Shell.ApplySafeArea(new(16,44,20,32));var one=new Source("one.png");var two=new Source("two.png");f.Picker.Pick=()=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([one,two]);var before=f.Host.Metrics.Snapshot();var applying=f.Page.UseLocalAsync(canvas.ID);await Until(()=>f.Shell.Dialogs.Count==1);PumpSurface(f.Window);var form=AssignmentForm(f.Shell);var surface=AssignmentSurface(f.Shell);
        try
        {
            Assert.Equal(16,form.TranslatePoint(default,f.Window)!.Value.X,2);Assert.Equal(44,form.TranslatePoint(default,f.Window)!.Value.Y,2);Assert.Equal(width-36,form.Bounds.Width,2);Assert.Equal(32,surface.Margin.Bottom);Assert.Empty(f.Window.OwnedWindows);
            using var pointer=new Pointer(Pointer.GetNextFreeId(),PointerType.Touch,true);var grip=ControlId(form,"photo-grip-0");var contact=grip.TranslatePoint(new(8,10),f.Window)!.Value;Touch(grip,pointer,f.Window,contact,InputElement.PointerPressedEvent);Assert.Same(form,pointer.Captured);
            Assert.True(f.Shell.Dialogs.TryHandleBack());Assert.Null(pointer.Captured);Assert.Equal(1,f.Shell.Dialogs.Count);Assert.False(applying.IsCompleted);Assert.True(form.Move(0,1));PumpSurface(f.Window);Assert.Contains(ControlId(form,"photo-row-0").GetVisualDescendants().OfType<TextBlock>(),text=>text.Text=="two.png");
            surface.ScrollToEnd();PumpSurface(f.Window);Assert.True(surface.Offset.Y>0);var cancel=Button(form,"取消照片顺序");var bottom=cancel.TranslatePoint(new(0,cancel.Bounds.Height),f.Window)!.Value.Y;Assert.InRange(bottom,0,height-32+.02);
            Assert.Equal(0,one.Opens+two.Opens);Assert.Equal(before.Calls.OrderBy(p=>p.Key),f.Host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));var point=cancel.TranslatePoint(new(cancel.Bounds.Width/2,cancel.Bounds.Height/2),f.Window)!.Value;f.Window.MouseDown(point,MouseButton.Left);f.Window.MouseUp(point,MouseButton.Left);await applying;
            Assert.Equal(0,f.Shell.Dialogs.Count);Assert.Empty(f.Opened);Assert.Empty(await f.Host.Sessions.ListRecentAsync());Assert.Equal(new[]{1,1},new[]{one.Disposals,two.Disposals});Assert.Equal(0,one.Opens+two.Opens);Assert.Null(surface.Content);
        }
        finally{if(!applying.IsCompleted){form.RequestCancel();await applying;}}
    }

    [AvaloniaFact]
    public async Task PosterAssignment_SafeInsetsApplyOnceAndFollowBottomChangeAndRotation()
    {
        await using var f=await Fixture.CreateAsync(390,844);var canvas=AssignmentCanvas(f.Root,true);await f.Library.Store.SaveAsync(canvas,f.Library.TemplatesRoot);f.Picker.Pick=()=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([new Source("one"),new Source("two")]);f.Shell.ApplySafeArea(new(18,64,22,48));var applying=f.Page.UseLocalAsync(canvas.ID);await Until(()=>f.Shell.Dialogs.Count==1);PumpSurface(f.Window);var form=AssignmentForm(f.Shell);var surface=AssignmentSurface(f.Shell);
        try
        {
            Assert.Equal(18,form.TranslatePoint(default,f.Window)!.Value.X,2);Assert.Equal(64,form.TranslatePoint(default,f.Window)!.Value.Y,2);Assert.Equal(350,form.Bounds.Width,2);Assert.Equal(48,surface.Margin.Bottom);f.Shell.ApplySafeArea(new(18,64,22,72));PumpSurface(f.Window);Assert.Equal(72,surface.Margin.Bottom);
            f.Window.Width=932;f.Window.Height=430;f.Shell.ApplySafeArea(new(72,24,0,48));PumpSurface(f.Window);Assert.Equal(72,form.TranslatePoint(default,f.Window)!.Value.X,2);Assert.Equal(24,form.TranslatePoint(default,f.Window)!.Value.Y,2);Assert.Equal(860,form.Bounds.Width,2);Assert.Equal(4,Assert.IsType<Grid>(ControlId(form,"photo-row-0")).ColumnDefinitions.Count);
            surface.ScrollToEnd();PumpSurface(f.Window);var done=Button(form,"生成海报");Assert.True(done.TranslatePoint(new(0,done.Bounds.Height),f.Window)!.Value.Y<=430-48+.02);form.RequestCancel();await applying;var margin=surface.Margin;f.Shell.ApplySafeArea(new(0,0,0,96));PumpSurface(f.Window);Assert.Equal(margin,surface.Margin);Assert.Null(surface.Content);
        }
        finally{if(!applying.IsCompleted){form.RequestCancel();await applying;}}
    }

    [AvaloniaFact]
    public async Task PosterAssignment_PageCloseWaitsForRepeatedReplacementAndReleasesLateSourcesWithoutOpening()
    {
        await using var f=await Fixture.CreateAsync();var canvas=AssignmentCanvas(f.Root,false);await f.Library.Store.SaveAsync(canvas,f.Library.TemplatesRoot);var one=new Source("one");var two=new Source("two");f.Picker.Pick=()=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([one,two]);var applying=f.Page.UseLocalAsync(canvas.ID);
        var response = new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await Until(() =>
            {
                PumpSurface(f.Window);
                return f.Shell.GetVisualDescendants().OfType<MobilePosterPhotoAssignment>().Any();
            });
            var form = AssignmentForm(f.Shell);
            f.Picker.Pick = () => response.Task;
            var replacing=form.ReplaceAsync(0);Assert.Same(replacing,form.ReplaceAsync(0));Assert.Equal(2,f.Picker.Calls);Assert.True(f.Shell.Dialogs.TryHandleBack());Assert.Equal(1,f.Shell.Dialogs.Count);f.Page.Dispose();Assert.False(f.Page.PendingDisposal.IsCompleted);
            var late=new Source("late");var extra=new Source("extra");response.SetResult([late,extra]);await replacing;await applying;await f.Page.PendingDisposal;Assert.Equal(new[]{1,1,1,1},new[]{one.Disposals,two.Disposals,late.Disposals,extra.Disposals});Assert.Equal(0,one.Opens+two.Opens+late.Opens+extra.Opens);Assert.Empty(f.Opened);Assert.Empty(await f.Host.Sessions.ListRecentAsync());
        }
        finally{response.TrySetResult([]);f.Page.Dispose();await applying;await f.Page.PendingDisposal;}
    }

    [AvaloniaFact]
    public async Task PosterAssignment_ConfirmationUsesReorderedSourcesOnceAndTheCanonicalPosterRenderer()
    {
        await using var f=await Fixture.CreateAsync();var canvas=AssignmentCanvas(f.Root,false);await f.Library.Store.SaveAsync(canvas,f.Library.TemplatesRoot);var red=new Source("red.png",Solid(SKColors.Red));var blue=new Source("blue.png",Solid(SKColors.Blue));f.Picker.Pick=()=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([red,blue]);var applying=f.Page.UseLocalAsync(canvas.ID);await Until(()=>f.Shell.Dialogs.Count==1);var form=AssignmentForm(f.Shell);
        try
        {
            Assert.True(form.Move(0,1));PumpSurface(f.Window);Click(f.Shell.Dialogs,"生成海报");await applying;Assert.Single(f.Opened);Assert.Equal(new[]{1,1},new[]{red.Opens,blue.Opens});Assert.Equal(new[]{1,1},new[]{red.Disposals,blue.Disposals});
            var media=Assert.Single(f.Host.Controller.State.Media);using var pixels=SKBitmap.Decode(media.Artifact.FilePath);Assert.NotNull(pixels);var left=pixels.GetPixel(pixels.Width/4,pixels.Height/2);var right=pixels.GetPixel(pixels.Width*3/4,pixels.Height/2);Assert.True(left.Blue>240&&left.Red<15,$"left={left}");Assert.True(right.Red>240&&right.Blue<15,$"right={right}");Assert.Equal(0,f.Shell.Dialogs.Count);
        }
        finally{if(!applying.IsCompleted){form.RequestCancel();await applying;}}
        static byte[] Solid(SKColor color){using var bitmap=new SKBitmap(80,60);bitmap.Erase(color);using var data=bitmap.Encode(SKEncodedImageFormat.Png,100);return data.ToArray();}
    }
    private static WMCanvas AssignmentCanvas(string root,bool emptySlot)
    {
        var canvas=Canvas("素材分配");canvas.Path=PhotoPath(root);WMPosterAssetSlots.SetPrimaryEnabled(canvas,true);
        var photo=new WMContainer{ID="SECOND",Path=canvas.Path,PNode=new(0,"0"),Style=new(){Position=WMPosition.Absolute,Left=WMStyleLength.Percent(50),Top=WMStyleLength.Percent(0),Width=WMStyleLength.Percent(50),Height=WMStyleLength.Percent(100)}};canvas.Children.Add(photo);WMPosterAssetSlots.Ensure(canvas,photo).Purpose=WMPosterAssetPurpose.Photo;
        if(emptySlot){var optional=new WMContainer{ID="OPTIONAL",PNode=new(1,"0"),Style=new(){Position=WMPosition.Absolute,Left=WMStyleLength.Percent(0),Top=WMStyleLength.Percent(0),Width=WMStyleLength.Percent(1),Height=WMStyleLength.Percent(1)}};canvas.Children.Add(optional);WMPosterAssetSlots.Ensure(canvas,optional).Purpose=WMPosterAssetPurpose.Photo;}
        return canvas;
    }
    private static MobilePosterPhotoAssignment AssignmentForm(Control root)=>root.GetVisualDescendants().OfType<MobilePosterPhotoAssignment>().Single();
    private static ScrollViewer AssignmentSurface(Control root)=>(ScrollViewer)ControlId(root,"mobile-poster-assignment-surface");
}
