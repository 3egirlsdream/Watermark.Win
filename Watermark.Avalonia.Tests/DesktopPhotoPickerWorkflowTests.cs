using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class DesktopPreviewWorkspaceTests
{
    [AvaloniaTheory]
    [InlineData("ImportAsync",false)][InlineData("ImportAsync",true)]
    [InlineData("ChooseColorReferenceAsync",false)][InlineData("ChooseColorReferenceAsync",true)]
    public async Task RealWorkbench_LatePhotoPickerCannotWriteAfterSessionChangeOrWindowClose(string command,bool close)
    {
        var picker=new WorkspacePicker();var response=new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously);picker.Pick=_=>response.Task;await using var fixture=await Fixture.Open(photoPickerFactory:(_,_)=>picker);var window=fixture.Window;var old=fixture.Host.Controller.State.SessionId;var originalMedia=fixture.Host.Controller.State.Media.Select(item=>item.Id).ToArray();var picking=PhotoCommand(window,command);
        try
        {
            Assert.Equal(1,picker.Calls);await PhotoCommand(window,command);Assert.Equal(1,picker.Calls);
            if(close){window.Close();await Until(()=>!window.IsVisible);}else{await fixture.Host.CreateAsync();Assert.NotEqual(old,fixture.Host.Controller.State.SessionId);}
            var file=NativePhotoPickerLifetimeTests.File("late.png");response.SetResult(NativePhotoPicker.FromFiles([file.File]));await picking;Assert.Equal(0,file.State.Opens);Assert.Equal(1,file.State.Disposals);if(close)Assert.Equal(originalMedia,fixture.Host.Controller.State.Media.Select(item=>item.Id));else Assert.Empty(fixture.Host.Controller.State.Media);
        }
        finally{response.TrySetResult([]);await picking;}
    }
    [AvaloniaFact]
    public async Task RealWorkbench_PhotoImportStagesTheStorageStreamOnceAndReleasesItsFileOnce()
    {
        var picker=new WorkspacePicker();var requests=new List<(string Title,bool Multiple)>();await using var fixture=await Fixture.Open(photoPickerFactory:(title,multiple)=>{requests.Add((title,multiple));return picker;});var file=NativePhotoPickerLifetimeTests.File("imported.png");file.State.Open=()=>Task.FromResult<Stream>(File.OpenRead(Path.Combine(fixture.Root,"source-0.png")));picker.Pick=_=>Task.FromResult(NativePhotoPicker.FromFiles([file.File]));
        await PhotoCommand(fixture.Window,"ImportAsync");Assert.Equal(("导入图片",true),Assert.Single(requests));Assert.Equal(1,file.State.Opens);Assert.Equal(1,file.State.Disposals);Assert.Equal(3,fixture.Host.Controller.State.Media.Count);Assert.Null(fixture.Host.Controller.State.ErrorMessage);
    }
    [AvaloniaFact]
    public async Task RealWorkbench_ReferencePickerReadsOnlyTheFirstFileAndReleasesUnexpectedExtras()
    {
        var picker=new WorkspacePicker();var requests=new List<(string Title,bool Multiple)>();await using var fixture=await Fixture.Open(photoPickerFactory:(title,multiple)=>{requests.Add((title,multiple));return picker;});var photo=NativePhotoPickerLifetimeTests.File("reference.png");var extra=NativePhotoPickerLifetimeTests.File("unused.png");photo.State.Open=()=>Task.FromResult<Stream>(File.OpenRead(Path.Combine(fixture.Root,"source-0.png")));picker.Pick=_=>Task.FromResult(NativePhotoPicker.FromFiles([photo.File,extra.File]));
        await PhotoCommand(fixture.Window,"ChooseColorReferenceAsync");Assert.Equal(("选择调色参考图",false),Assert.Single(requests));Assert.Equal(1,photo.State.Opens);Assert.Equal(0,extra.State.Opens);Assert.Equal(1,photo.State.Disposals);Assert.Equal(1,extra.State.Disposals);Assert.NotNull(fixture.Host.Controller.State.ColorGradeTool.Reference.PreviewUrl);Assert.Null(fixture.Host.Controller.State.ErrorMessage);
    }
    [AvaloniaFact]
    public async Task RealWorkbench_RejectedDropStillReleasesEveryTransferredStorageItem()
    {
        await using var fixture=await Fixture.Open();fixture.Window.Close();await Until(()=>!fixture.Window.IsVisible);var first=NativePhotoPickerLifetimeTests.File("first.png");var second=NativePhotoPickerLifetimeTests.File("second.png");await PhotoCommand(fixture.Window,"ImportFilesAsync",new global::Avalonia.Platform.Storage.IStorageFile[]{first.File,second.File});Assert.Equal(0,first.State.Opens+second.State.Opens);Assert.Equal(1,first.State.Disposals);Assert.Equal(1,second.State.Disposals);
    }
    [AvaloniaFact]
    public async Task RealWorkbench_NewTemplatePickerSharesOwnershipAndCancellationDoesNotReadThePhoto()
    {
        var picker=new WorkspacePicker();var requests=new List<(string Title,bool Multiple)>();await using var fixture=await Fixture.Open(photoPickerFactory:(title,multiple)=>{requests.Add((title,multiple));return picker;});var file=NativePhotoPickerLifetimeTests.File("default.png");picker.Pick=_=>Task.FromResult(NativePhotoPicker.FromFiles([file.File]));var sidebar=Field<TemplateLibraryControls>(fixture.Window,"templateSidebar");fixture.Window.UpdateLayout();Tap(Button(sidebar,"新建模板"));await Until(()=>Field<DesktopNewTemplateDialog?>(fixture.Window,"newTemplateDialog")is{IsOpen:true});var dialog=Field<DesktopNewTemplateDialog>(fixture.Window,"newTemplateDialog");fixture.Window.UpdateLayout();
        Tap(Button(dialog,"选择默认主图"));await dialog.Form.PendingAction;Assert.Equal(0,file.State.Opens);dialog.RequestClose();await Until(()=>Field<DesktopNewTemplateDialog?>(fixture.Window,"newTemplateDialog")is null);Assert.Equal(1,file.State.Disposals);Assert.Equal(("选择默认主图",true),Assert.Single(requests));
        void Tap(Control control){var point=Center(control,fixture.Window);fixture.Window.MouseDown(point,MouseButton.Left);fixture.Window.MouseUp(point,MouseButton.Left);}
    }
    [AvaloniaFact]
    public async Task RealWorkbench_CanceledPosterPickerDoesNotGenerateOrCreateHistory()
    {
        var picker=new WorkspacePicker();var requests=new List<(string Title,bool Multiple)>();await using var fixture=await Fixture.Open(photoPickerFactory:(title,multiple)=>{requests.Add((title,multiple));return picker;});await PreparePhotoPoster(fixture);var metrics=fixture.Host.Metrics.Snapshot();await PhotoCommand(fixture.Window,"ApplyTemplateAsync");Assert.Equal(("选择海报照片",true),Assert.Single(requests));Assert.Empty(fixture.Host.Controller.State.Media);Assert.Empty(fixture.Host.Controller.State.History);Assert.Null(fixture.Host.Controller.State.ErrorMessage);Assert.Equal(metrics.Calls.OrderBy(p=>p.Key),fixture.Host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));
    }
    [AvaloniaFact]
    public async Task RealWorkbench_PosterConfirmationCannotApplyPickedFilesToAReplacementSession()
    {
        var picker=new WorkspacePicker();await using var fixture=await Fixture.Open(photoPickerFactory:(_,_)=>picker);await PreparePhotoPoster(fixture);var first=NativePhotoPickerLifetimeTests.File("first.png");var second=NativePhotoPickerLifetimeTests.File("second.png");picker.Pick=_=>Task.FromResult(NativePhotoPicker.FromFiles([first.File,second.File]));var applying=PhotoCommand(fixture.Window,"ApplyTemplateAsync");await Until(()=>Field<DesktopPosterPhotoAssignmentDialog?>(fixture.Window,"posterAssignmentDialog")is{IsOpen:true});
        try
        {
            await fixture.Host.CreateAsync();var replacement=fixture.Host.Controller.State.SessionId;var dialog=Field<DesktopPosterPhotoAssignmentDialog>(fixture.Window,"posterAssignmentDialog");Button(dialog,"生成海报").RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));await applying;Assert.Equal(replacement,fixture.Host.Controller.State.SessionId);Assert.Empty(fixture.Host.Controller.State.Media);Assert.Empty(fixture.Host.Controller.State.History);Assert.Equal(0,first.State.Opens+second.State.Opens);Assert.Equal(1,first.State.Disposals);Assert.Equal(1,second.State.Disposals);
        }
        finally{Field<DesktopPosterPhotoAssignmentDialog?>(fixture.Window,"posterAssignmentDialog")?.RequestClose();await applying;}
    }
    private static async Task PreparePhotoPoster(Fixture fixture)
    {
        var library=Field<WMNativeTemplateLibraryHost>(fixture.Window,"templateLibrary");var canvas=new WMCanvas{ID="PICKER-POSTER",Name="选图海报",LayoutSchemaVersion=2,Path=Path.Combine(fixture.Root,"source-0.png"),ImageProperties=new(){Show=true},CanvasSizing=new(){Mode=WMCanvasSizingMode.Fixed,ReferenceWidth=400,ReferenceHeight=300}};WMPosterAssetSlots.EnsurePrimary(canvas);
        var second=new WMContainer{ID="SECOND",Path=canvas.Path,PNode=new(0,"0"),Style=new(){Position=WMPosition.Absolute,Width=WMStyleLength.Percent(50),Height=WMStyleLength.Percent(100)}};canvas.Children.Add(second);WMPosterAssetSlots.Ensure(canvas,second).Purpose=WMPosterAssetPurpose.Photo;await library.Store.SaveAsync(canvas,library.TemplatesRoot);await library.Library.RefreshChangedAsync();
        typeof(PhotoWorkspaceWindow).GetField("selectedTemplate",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(fixture.Window,library.Library.Templates.Single(item=>item.ID==canvas.ID));await fixture.Host.CreateAsync();
    }
    private static Task PhotoCommand(PhotoWorkspaceWindow window,string method,object argument)=>(Task)typeof(PhotoWorkspaceWindow).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,[argument])!;
    private static Task PhotoCommand(PhotoWorkspaceWindow window,string method)=>(Task)typeof(PhotoWorkspaceWindow).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null)!;
    private sealed class WorkspacePicker:IWMPhotoPicker
    {
        public int Calls;public Func<CancellationToken,Task<IReadOnlyList<IWMPhotoImportSource>>> Pick=_=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([]);
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker){Calls++;return Pick(token);}
    }
}
