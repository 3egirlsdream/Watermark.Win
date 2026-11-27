using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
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
    public async Task RealWorkbench_FailedNativeImportPreservesSessionAndCanRetry()
    {
        var picker = new WorkspacePicker();
        await using var fixture = await Fixture.Open(photoPickerFactory: (_, _) => picker);
        var controller = fixture.Host.Controller;
        var sessionDirectory = fixture.Host.Sessions.GetSessionDirectory(controller.State.SessionId!);
        var priorIds = controller.State.Media.Select(item => item.Id).ToArray();
        var priorHistory = controller.State.History.ToArray();
        var priorFiles = SessionImportFiles(sessionDirectory);
        var photoPath = Path.Combine(fixture.Root, "source-0.png");
        var valid = NativePhotoPickerLifetimeTests.File("ready.png");
        var corrupt = NativePhotoPickerLifetimeTests.File("corrupt.png");
        valid.State.Open = () => Task.FromResult<Stream>(File.OpenRead(photoPath));
        corrupt.State.Open = () => Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));
        picker.Pick = _ => Task.FromResult(NativePhotoPicker.FromFiles([valid.File, corrupt.File]));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => PhotoCommand(fixture.Window, "ImportAsync"));
        Assert.Contains("corrupt.png", error.Message);
        Assert.Equal(priorIds, controller.State.Media.Select(item => item.Id));
        Assert.Equal(priorHistory, controller.State.History);
        Assert.Equal(priorFiles, SessionImportFiles(sessionDirectory));
        foreach (var file in new[] { valid, corrupt })
        {
            Assert.Equal(1, file.State.Opens);
            Assert.Equal(1, file.State.Disposals);
        }

        var before = fixture.Host.Metrics.Snapshot();
        var retry = NativePhotoPickerLifetimeTests.File("ready.png");
        retry.State.Open = valid.State.Open;
        picker.Pick = _ => Task.FromResult(NativePhotoPicker.FromFiles([retry.File]));
        await PhotoCommand(fixture.Window, "ImportAsync");

        Assert.Equal(priorHistory.Length + 1, controller.State.History.Count);
        var result = Assert.Single(controller.State.Media, item => item.DisplayName == "ready.png");
        Assert.Equal(await File.ReadAllBytesAsync(photoPath), await File.ReadAllBytesAsync(result.Artifact.FilePath));
        Assert.True(File.Exists(result.Artifact.PreviewPath));
        Assert.Equal(1, retry.State.Opens);
        Assert.Equal(1, retry.State.Disposals);
        var after = fixture.Host.Metrics.Snapshot();
        Assert.Equal(1, after.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode) - before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
        Assert.Equal(1, after.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode) - before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));

    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RealWorkbench_ReleasesUnpublishedFilesWhenThePickerLeaseFailsOrSessionChanges(bool switchSession)
    {
        var picker = new WorkspacePicker();
        await using var fixture = await Fixture.Open(photoPickerFactory: (_, _) => picker);
        var controller = fixture.Host.Controller;
        var generation = controller.SessionGeneration;
        var sessionDirectory = fixture.Host.Sessions.GetSessionDirectory(controller.State.SessionId!);
        var priorFiles = SessionImportFiles(sessionDirectory);
        var priorHistory = controller.State.History.ToArray();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var otherReleased = 0;
        Task<Stream> Open(CancellationToken _) => Task.FromResult<Stream>(File.OpenRead(Path.Combine(fixture.Root, "source-0.png")));
        var first = new WMPhotoImportSource("first.png", Open, disposeAsync: () =>
        {
            releasing.TrySetResult();
            return new ValueTask(release.Task);
        });
        var second = new WMPhotoImportSource("second.png", Open, disposeAsync: () =>
        {
            otherReleased++;
            return ValueTask.CompletedTask;
        });
        picker.Pick = _ => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([first, second]);
        var importing = PhotoCommand(fixture.Window, "ImportAsync");
        Task<string>? replacement = null;
        try
        {
            await releasing.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(priorFiles.Length + 4, SessionImportFiles(sessionDirectory).Length);
            Assert.Equal(priorHistory, controller.State.History);
            if (switchSession)
            {
                replacement = fixture.Host.CreateAsync();
                await Until(() => controller.SessionGeneration != generation);
                Assert.False(replacement.IsCompleted);
                release.SetResult();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => importing);
                await replacement;
                Assert.Empty(controller.State.History);
                Assert.Empty(controller.State.Media);
            }
            else
            {
                release.SetException(new IOException("picker release failed"));
                await Assert.ThrowsAsync<IOException>(() => importing);
                Assert.Equal(priorHistory, controller.State.History);
            }
            Assert.Equal(1, otherReleased);
            Assert.Equal(priorFiles, SessionImportFiles(sessionDirectory));
        }
        finally
        {
            release.TrySetResult();
            if (replacement is not null) await replacement;
        }
    }

    private static string[] SessionImportFiles(string sessionDirectory) => new[] { "sources", "previews" }
        .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(sessionDirectory, folder))).Order().ToArray();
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
    public async Task RealWorkbench_NativePhotoDropImportsInOrderAndIgnoresFolders()
    {
        await using var fixture = await Fixture.Open(emptyWorkspaceTemplate: new WMCanvas());
        using var bitmap = Bitmap();
        var photoPath = Path.Combine(fixture.Root, "drop.png");
        bitmap.Save(photoPath);
        var first = NativePhotoPickerLifetimeTests.File("first.png");
        var second = NativePhotoPickerLifetimeTests.File("second.png");
        first.State.Open = second.State.Open = () => Task.FromResult<Stream>(File.OpenRead(photoPath));
        var folder = DispatchProxy.Create<IStorageFolder, NativePhotoPickerLifetimeTests.StorageFileProxy>();
        var folderState = (NativePhotoPickerLifetimeTests.StorageFileProxy)(object)folder;
        using var data = Transfer(first.File, folder, second.File, folder);
        var (point, stage) = DropTarget(fixture);
        var effect = DragDropEffects.None;
        stage.AddHandler(DragDrop.DragEnterEvent, (_, e) => effect = e.DragEffects);
        var before = fixture.Host.Metrics.Snapshot();

        fixture.Window.DragDrop(point, RawDragEventType.DragEnter, data, DragDropEffects.Copy | DragDropEffects.Move);
        Assert.Equal(DragDropEffects.Copy, effect);
        Assert.Equal(0, first.State.NameReads + second.State.NameReads + folderState.Disposals);
        fixture.Window.DragDrop(point, RawDragEventType.Drop, data, DragDropEffects.Copy | DragDropEffects.Move);
        await Until(() => !Field<bool>(fixture.Window, "importingDroppedPhotos"));

        Assert.Equal(new[] { "first.png", "second.png" }, fixture.Host.Controller.State.Media.Select(item => item.DisplayName));
        Assert.Single(fixture.Host.Controller.State.History);
        Assert.Null(fixture.Host.Controller.State.ErrorMessage);
        Assert.Equal(1, first.State.Opens);
        Assert.Equal(1, second.State.Opens);
        Assert.Equal(1, first.State.Disposals);
        Assert.Equal(1, second.State.Disposals);
        Assert.Equal(1, folderState.Disposals);
        Assert.Equal(0, folderState.NameReads + folderState.Opens);
        var after = fixture.Host.Metrics.Snapshot();
        Assert.Equal(2, after.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode) - before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
        Assert.Equal(2, after.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode) - before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_PhotoDropWithdrawsCopyWhenCropStartsDuringDrag()
    {
        await using var fixture = await Fixture.Open();
        var file = NativePhotoPickerLifetimeTests.File("uncropped.png");
        using var data = Transfer(file.File);
        var (point, stage) = DropTarget(fixture);
        var effect = DragDropEffects.None;
        stage.AddHandler(DragDrop.DragEnterEvent, (_, e) => effect = e.DragEffects);
        stage.AddHandler(DragDrop.DropEvent, (_, e) => effect = e.DragEffects);
        fixture.Window.DragDrop(point, RawDragEventType.DragEnter, data, DragDropEffects.Copy);
        Assert.Equal(DragDropEffects.Copy, effect);

        await fixture.Host.Controller.BeginCropEditAsync();
        fixture.Window.DragDrop(point, RawDragEventType.Drop, data, DragDropEffects.Copy);

        Assert.Equal(DragDropEffects.None, effect);
        Assert.Equal(0, file.State.NameReads + file.State.Opens + file.State.Disposals);
        Assert.Equal(WMWorkspaceMode.Crop, fixture.Host.Controller.State.TransientEditMode);
        Assert.Equal(2, fixture.Host.Controller.State.Media.Count);
    }

    [AvaloniaFact]
    public async Task RealWorkbench_ReplacingSessionCancelsAPendingNativePhotoDrop()
    {
        await using var fixture = await Fixture.Open();
        var file = NativePhotoPickerLifetimeTests.File("late-drop.png");
        var response = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        file.State.Open = () => response.Task;
        using var data = Transfer(file.File);
        var (point, _) = DropTarget(fixture);
        var controller = fixture.Host.Controller;
        var generation = controller.SessionGeneration;
        var metrics = fixture.Host.Metrics.Snapshot();
        var late = new NativePhotoPickerLifetimeTests.CountedStream();

        fixture.Window.DragDrop(point, RawDragEventType.DragEnter, data, DragDropEffects.Copy);
        fixture.Window.DragDrop(point, RawDragEventType.Drop, data, DragDropEffects.Copy);
        Task<string>? replacement = null;
        try
        {
            await Until(() => file.State.Opens == 1);
            replacement = fixture.Host.CreateAsync();
            await Until(() => controller.SessionGeneration != generation);
            Assert.False(replacement.IsCompleted);
            Assert.Equal(0, file.State.Disposals);
            response.SetResult(late);
            Assert.Equal(await replacement, controller.State.SessionId);
            await Until(() => !Field<bool>(fixture.Window, "importingDroppedPhotos"));
            Assert.Empty(controller.State.Media);
            Assert.Empty(controller.State.History);
            Assert.Equal(0, late.Reads);
            Assert.Equal(1, late.Disposals);
            Assert.Equal(1, file.State.Disposals);
            Assert.Equal(metrics.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode),
                fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
        }
        finally
        {
            response.TrySetResult(late);
            if (replacement is not null) await replacement;
        }
    }

    private static (global::Avalonia.Point Point, Grid Stage) DropTarget(Fixture fixture)
    {
        var preview = Field<DesktopPreviewControls>(fixture.Window, "previewPane");
        var stage = Assert.IsType<Grid>(preview.GetVisualParent());
        return (Center(stage, fixture.Window), stage);
    }

    private static DataTransfer Transfer(params IStorageItem[] items)
    {
        var transfer = new DataTransfer();
        foreach (var item in items) transfer.Add(DataTransferItem.CreateFile(item));
        return transfer;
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

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RealWorkbench_DeferredTemplateCardKeepsTheNewWorkMode(bool returnToTemplate)
    {
        await using var fixture = await Fixture.Open();
        var controller = fixture.Host.Controller;
        var window = fixture.Window;
        var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
        await QueuePhotoPoster(fixture);
        var refreshLock = Field<SemaphoreSlim>(library.Library, "refreshLock");
        await refreshLock.WaitAsync();
        Task applying;
        WMWorkspaceState switched;
        WMWorkspaceMetricSnapshot metrics;
        try
        {
            applying = PhotoCommand(window, "ApplyTemplateAsync");
            Assert.False(applying.IsCompleted);
            var rail = Field<DesktopFeatureRail>(window, "featureRail");
            await Until(() => rail.ModeButtons[WMWorkspaceMode.MultiFrame].IsEffectivelyEnabled);
            rail.ModeButtons[WMWorkspaceMode.MultiFrame].RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            await Until(() => controller.State.Mode == WMWorkspaceMode.MultiFrame);
            if (returnToTemplate)
            {
                rail.ModeButtons[WMWorkspaceMode.Template].RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
                await Until(() => controller.State.Mode == WMWorkspaceMode.Template);
            }
            switched = controller.State;
            metrics = fixture.Host.Metrics.Snapshot();
        }
        finally { refreshLock.Release(); }

        await applying;
        Assert.Equal(returnToTemplate ? WMWorkspaceMode.Template : WMWorkspaceMode.MultiFrame, controller.State.Mode);
        Assert.Null(controller.State.TemplateEdit);
        Assert.Equal(switched.History, controller.State.History);
        Assert.Equal(switched.PreviewUrl, controller.State.PreviewUrl);
        Assert.Equal(metrics.Calls.OrderBy(pair => pair.Key), fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_DeferredTemplateCardStaysCanceledAfterReturningToTheSamePhoto()
    {
        await using var fixture = await Fixture.Open();
        var controller = fixture.Host.Controller;
        var window = fixture.Window;
        var original = Assert.Single(controller.State.Media, media => media.Id == controller.State.CurrentMediaId);
        var next = Assert.Single(controller.State.Media, media => media.Id != original.Id);
        var strip = Field<DesktopMediaStrip>(window, "mediaPane");
        var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
        await QueuePhotoPoster(fixture);
        var refreshLock = Field<SemaphoreSlim>(library.Library, "refreshLock");
        await refreshLock.WaitAsync();
        Task applying;
        WMWorkspaceState returned;
        WMWorkspaceMetricSnapshot metrics;
        try
        {
            applying = PhotoCommand(window, "ApplyTemplateAsync");
            Assert.False(applying.IsCompleted);
            await Choose(next);
            await Choose(original);
            returned = controller.State;
            metrics = fixture.Host.Metrics.Snapshot();
        }
        finally { refreshLock.Release(); }

        await applying;
        Assert.Equal(original.Id, controller.State.CurrentMediaId);
        Assert.Null(controller.State.TemplateEdit);
        Assert.Equal(returned.History, controller.State.History);
        Assert.Equal(returned.PreviewUrl, controller.State.PreviewUrl);
        Assert.Equal(metrics.Calls.OrderBy(pair => pair.Key), fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));

        async Task Choose(WMWorkspaceMedia media)
        {
            Button(strip, media.DisplayName).RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            await Until(() => controller.State.CurrentMediaId == media.Id && controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_TemplateCardUsesTheCurrentScopeBeforeTheViewRefreshes()
    {
        await using var fixture = await Fixture.Open();
        var controller = fixture.Host.Controller;
        var window = fixture.Window;
        await QueuePhotoPoster(fixture);
        controller.SetApplyScope(WMApplyScope.Current);
        foreach (var media in controller.State.Media.Where(media => media.IsSelected).ToArray())
            await controller.ToggleMediaSelectionAsync(media.Id);
        Assert.DoesNotContain(controller.State.Media, media => media.IsSelected);
        var scope = Field<ComboBox>(window, "scope");
        await Until(() => scope.SelectedIndex == 1 && Field<int>(window, "refreshQueued") == 0);
        var refresh = typeof(PhotoWorkspaceWindow).GetField("refreshQueued", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var metrics = fixture.Host.Metrics.Snapshot();
        var before = controller.State;
        refresh.SetValue(window, 1);
        try
        {
            controller.SetApplyScope(WMApplyScope.Selected);
            Assert.Equal(1, scope.SelectedIndex);
            await PhotoCommand(window, "ApplyTemplateAsync");
            Assert.Equal(WMApplyScope.Selected, controller.State.ApplyScope);
            Assert.Null(controller.State.TemplateEdit);
            Assert.Equal(before.PreviewUrl, controller.State.PreviewUrl);
            Assert.Equal(before.History, controller.State.History);
            Assert.Equal(metrics.Calls.OrderBy(pair => pair.Key), fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
        }
        finally { refresh.SetValue(window, 0); }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_PosterConfirmationCannotApplyPickedFilesAfterPhotosArriveInTheSameSession()
    {
        var picker = new WorkspacePicker();
        await using var fixture = await Fixture.Open(photoPickerFactory: (_, _) => picker);
        await PreparePhotoPoster(fixture);
        var controller = fixture.Host.Controller;
        var photo = Path.Combine(fixture.Root, "source-0.png");
        var picked = new[] { NativePhotoPickerLifetimeTests.File("first.png"), NativePhotoPickerLifetimeTests.File("second.png") };
        foreach (var file in picked) file.State.Open = () => Task.FromResult<Stream>(File.OpenRead(photo));
        picker.Pick = _ => Task.FromResult(NativePhotoPicker.FromFiles(picked.Select(file => file.File).ToArray()));
        var applying = PhotoCommand(fixture.Window, "ApplyTemplateAsync");
        await Until(() => Field<DesktopPosterPhotoAssignmentDialog?>(fixture.Window, "posterAssignmentDialog") is { IsOpen: true });
        var session = controller.State.SessionId;
        try
        {
            await controller.ImportMediaAsync([new WMPhotoImportSource("during-confirmation.png", _ => Task.FromResult<Stream>(File.OpenRead(photo)))]);
            Assert.Equal(session, controller.State.SessionId);
            var imported = controller.State;
            var pixels = Read(fixture.Host);
            var before = fixture.Host.Metrics.Snapshot();
            var dialog = Field<DesktopPosterPhotoAssignmentDialog>(fixture.Window, "posterAssignmentDialog");
            Button(dialog, "生成海报").RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            await applying;
            Assert.Equal(imported.CurrentMediaId, controller.State.CurrentMediaId);
            Assert.Equal(imported.History, controller.State.History);
            Assert.Equal(imported.PreviewUrl, controller.State.PreviewUrl);
            Assert.Equal(pixels, Read(fixture.Host));
            Assert.Equal(before.Calls.OrderBy(pair => pair.Key), fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
            Assert.All(picked, file => { Assert.Equal(0, file.State.Opens); Assert.Equal(1, file.State.Disposals); });
        }
        finally
        {
            Field<DesktopPosterPhotoAssignmentDialog?>(fixture.Window, "posterAssignmentDialog")?.RequestClose();
            await applying;
        }
    }

    private static async Task PreparePhotoPoster(Fixture fixture)
    {
        await QueuePhotoPoster(fixture);
        await fixture.Host.CreateAsync();
    }

    private static async Task QueuePhotoPoster(Fixture fixture)
    {
        var library=Field<WMNativeTemplateLibraryHost>(fixture.Window,"templateLibrary");var canvas=new WMCanvas{ID="PICKER-POSTER",Name="选图海报",LayoutSchemaVersion=2,Path=Path.Combine(fixture.Root,"source-0.png"),ImageProperties=new(){Show=true},CanvasSizing=new(){Mode=WMCanvasSizingMode.Fixed,ReferenceWidth=400,ReferenceHeight=300}};WMPosterAssetSlots.EnsurePrimary(canvas);
        var second=new WMContainer{ID="SECOND",Path=canvas.Path,PNode=new(0,"0"),Style=new(){Position=WMPosition.Absolute,Width=WMStyleLength.Percent(50),Height=WMStyleLength.Percent(100)}};canvas.Children.Add(second);WMPosterAssetSlots.Ensure(canvas,second).Purpose=WMPosterAssetPurpose.Photo;await library.Store.SaveAsync(canvas,library.TemplatesRoot);await library.Library.RefreshChangedAsync();
        typeof(PhotoWorkspaceWindow).GetField("selectedTemplate",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(fixture.Window,library.Library.Templates.Single(item=>item.ID==canvas.ID));
    }
    private static Task PhotoCommand(PhotoWorkspaceWindow window,string method,object argument)=>(Task)typeof(PhotoWorkspaceWindow).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,[argument])!;
    private static Task PhotoCommand(PhotoWorkspaceWindow window,string method)=>(Task)typeof(PhotoWorkspaceWindow).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null)!;
    private sealed class WorkspacePicker:IWMPhotoPicker
    {
        public int Calls;public Func<CancellationToken,Task<IReadOnlyList<IWMPhotoImportSource>>> Pick=_=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([]);
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker){Calls++;return Pick(token);}
    }
}
