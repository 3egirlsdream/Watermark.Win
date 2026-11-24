using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class DesktopPreviewWorkspaceTests
{
    [AvaloniaFact]
    public async Task RealWorkbench_PosterAssignmentIsPersistentSingleOwnedModalAndOwnerCloseDrainsIt()
    {
        await using var fixture=await Fixture.Open();var window=fixture.Window;var host=fixture.Host;var reads=0;await using var selection=new WMNativePhotoSelection([new WMPhotoImportSource("one",_=>{reads++;throw new InvalidOperationException();}),new WMPhotoImportSource("two",_=>{reads++;throw new InvalidOperationException();})]);
        var trigger=Button(Field<TemplateLibraryControls>(window,"templateSidebar"),"新建模板");trigger.Focus();var before=host.Metrics.Snapshot();var first=Open();await Until(()=>Field<DesktopPosterPhotoAssignmentDialog?>(window,"posterAssignmentDialog")is{IsOpen:true});var dialog=Field<DesktopPosterPhotoAssignmentDialog>(window,"posterAssignmentDialog");window.UpdateLayout();Assert.Empty(window.OwnedWindows);Assert.False(await Open());
        Button(dialog,"关闭照片确认").Focus();window.KeyPressQwerty(PhysicalKey.Z,RawInputModifiers.Control);window.KeyReleaseQwerty(PhysicalKey.Z,RawInputModifiers.Control);window.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});window.MouseDown(new Point(10,10),MouseButton.Left);window.MouseUp(new Point(10,10),MouseButton.Left);Assert.False(first.IsCompleted);Assert.True(dialog.IsOpen);Click(Button(dialog,"取消照片顺序"));Assert.False(await first);await Until(()=>Field<DesktopPosterPhotoAssignmentDialog?>(window,"posterAssignmentDialog")is null);Assert.True(trigger.IsFocused);
        var confirmed=Open();await Until(()=>Field<DesktopPosterPhotoAssignmentDialog?>(window,"posterAssignmentDialog")is{IsOpen:true});window.UpdateLayout();Click(Button(Field<DesktopPosterPhotoAssignmentDialog>(window,"posterAssignmentDialog"),"生成海报"));Assert.True(await confirmed);Assert.Equal(0,reads);Assert.Equal(before.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));
        var closing=Open();await Until(()=>Field<DesktopPosterPhotoAssignmentDialog?>(window,"posterAssignmentDialog")is{IsOpen:true});window.Close();Assert.False(await closing);await Until(()=>!window.IsVisible);Assert.Equal(0,reads);
        Task<bool> Open()=>(Task<bool>)typeof(PhotoWorkspaceWindow).GetMethod("ConfirmPosterPhotoOrderAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,[selection,3])!;
        void Click(Control control){var point=Center(control,window);window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);}
    }
}
