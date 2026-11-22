using Avalonia.Threading;
using Foundation;
using Photos;
using PhotosUI;
using UIKit;
using UniformTypeIdentifiers;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.iOS;

/// <summary>Owns native presentation and provider file lifetimes. All image processing stays in the shared workspace.</summary>
internal sealed class IOSPlatformServices(Func<UIViewController> currentOwner) : IWMPhotoPicker, IWMExportSink, IWMDiagnosticReportExporter, IAsyncDisposable
{
    private readonly MobileNativeOperationScope requests = new();
    private static string TemporaryRoot => Path.Combine(Path.GetTempPath(), "litograph-native-transfers");
    private async Task<T> Run<T>(Func<CancellationToken, Task<T>> action, CancellationToken token) => await Dispatcher.UIThread.InvokeAsync(() => requests.RunAsync(action, token));

    public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken cancellationToken = default,
        WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker) => Run(async token =>
    {
        // The original iOS entry is Files (including cloud documents and RAW). Asset replacement uses Photos.
        return presentation == WMPhotoPickerPresentation.FullScreenGallery ? await PickPhotosAsync(token) : await PickFilesAsync(token);
    }, cancellationToken);

    private async Task<IReadOnlyList<IWMPhotoImportSource>> PickFilesAsync(CancellationToken token)
    {
        using var picker = new UIDocumentPickerViewController([UTTypes.Image, UTTypes.RawImage], asCopy: false) { AllowsMultipleSelection = true };
        var completion = new TaskCompletionSource<NSUrl[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var callbacks = new DocumentCallbacks(completion); picker.Delegate = callbacks;
        var urls = await PresentAsync(picker, completion.Task, token); var sources = new List<IWMPhotoImportSource>();
        try
        {
            foreach (var url in urls)
            {
                token.ThrowIfCancellationRequested(); var access = url.StartAccessingSecurityScopedResource();
                try
                {
                    var name = url.LastPathComponent ?? "photo"; var staged = MobileTemporaryFile.Create(TemporaryRoot, name);
                    try
                    {
                        await Task.Run(() =>
                        {
                            using var coordinator = new NSFileCoordinator(); Exception? failure = null;
                            using var cancel = token.Register(coordinator.Cancel);
                            coordinator.CoordinateRead(url, NSFileCoordinatorReadingOptions.WithoutChanges, out var error, readable =>
                            {
                                try { CopyProviderFile(readable.Path ?? throw new IOException("照片没有可读取的文件位置。"), staged.Path, token); }
                                catch (Exception ex) { failure = ex; } // Managed exceptions must never escape an Objective-C coordination callback.
                            });
                            if (error is not null) throw new NSErrorException(error);
                            if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                            token.ThrowIfCancellationRequested();
                        });
                        sources.Add(staged.AsPhotoSource());
                    }
                    catch { await staged.DisposeAsync(); throw; }
                }
                finally { if (access) url.StopAccessingSecurityScopedResource(); }
            }
            token.ThrowIfCancellationRequested(); return sources;
        }
        catch { foreach (var source in sources) await source.DisposeAsync(); throw; }
        finally { foreach (var url in urls) url.Dispose(); }
    }

    private async Task<IReadOnlyList<IWMPhotoImportSource>> PickPhotosAsync(CancellationToken token)
    {
        using var configuration = new PHPickerConfiguration { Filter = PHPickerFilter.ImagesFilter, SelectionLimit = 0,
            PreferredAssetRepresentationMode = PHPickerConfigurationAssetRepresentationMode.Current };
        if (OperatingSystem.IsIOSVersionAtLeast(15)) configuration.Selection = PHPickerConfigurationSelection.Ordered;
        using var picker = new PHPickerViewController(configuration) { ModalPresentationStyle = UIModalPresentationStyle.FullScreen };
        var completion = new TaskCompletionSource<PHPickerResult[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var callbacks = new PhotoCallbacks(completion); picker.Delegate = callbacks;
        var selected = await PresentAsync(picker, completion.Task, token); var sources = new List<IWMPhotoImportSource>();
        try
        {
            foreach (var result in selected)
            {
                token.ThrowIfCancellationRequested(); var provider = result.ItemProvider;
                bool Conforms(string identifier, UTType category) { using var value = UTType.CreateFromIdentifier(identifier); return value?.ConformsTo(category) == true; }
                var type = provider.RegisteredTypeIdentifiers.FirstOrDefault(identifier => Conforms(identifier, UTTypes.RawImage))
                    ?? provider.RegisteredTypeIdentifiers.FirstOrDefault(identifier => Conforms(identifier, UTTypes.Image)) ?? UTTypes.Image.Identifier;
                var loaded = new TaskCompletionSource<IWMPhotoImportSource>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var progress = provider.LoadFileRepresentation(type, (url, error) =>
                {
                    MobileTemporaryFile? staged = null;
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        if (error is not null) throw new NSErrorException(error);
                        if (url?.Path is not { } file) throw new IOException("照片提供方没有返回原始文件。");
                        var name = provider.SuggestedName ?? Path.GetFileName(file);
                        if (string.IsNullOrEmpty(Path.GetExtension(name)))
                        {
                            using var fileType = UTType.CreateFromIdentifier(type);
                            name += fileType?.PreferredFilenameExtension is { Length: > 0 } extension ? "." + extension : Path.GetExtension(file);
                        }
                        staged = MobileTemporaryFile.Create(TemporaryRoot, name);
                        // NSItemProvider's URL is valid only for this callback. Preserve the exact file before returning.
                        CopyProviderFile(file, staged.Path, token); token.ThrowIfCancellationRequested();
                        if (!loaded.TrySetResult(staged.AsPhotoSource())) staged.DisposeAsync().GetAwaiter().GetResult();
                    }
                    catch (Exception ex) { staged?.DisposeAsync().GetAwaiter().GetResult(); loaded.TrySetException(ex); }
                });
                using var cancel = token.Register(progress.Cancel);
                // Drain the real provider callback, including cancellation, before releasing its delegate or staging lease.
                sources.Add(await loaded.Task);
            }
            token.ThrowIfCancellationRequested(); return sources;
        }
        catch { foreach (var source in sources) await source.DisposeAsync(); throw; }
        finally { foreach (var result in selected) result.Dispose(); }
    }

    private static void CopyProviderFile(string source, string destination, CancellationToken token)
    {
        using var input = File.OpenRead(source); using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[128 * 1024]; int count;
        while ((count = input.Read(buffer)) > 0) { token.ThrowIfCancellationRequested(); output.Write(buffer, 0, count); }
        token.ThrowIfCancellationRequested(); output.Flush();
    }

    public Task<string> SaveAsync(string renderedPath, string suggestedFileName, WMExportFormat format,
        WMExportDestinationKind destination, CancellationToken cancellationToken = default) => Run(async token =>
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(renderedPath)) throw new FileNotFoundException("导出产物不存在。", renderedPath);
        if (format == WMExportFormat.Tiff16 || destination == WMExportDestinationKind.SystemPicker)
            return await ExportDocumentAsync(renderedPath, suggestedFileName, token);
        return await AddToPhotosAsync(renderedPath, suggestedFileName, token);
    }, cancellationToken);

    public Task<WMDiagnosticExportResult> ExportAsync(string reportPath, string suggestedFileName, CancellationToken cancellationToken = default) => Run(async token =>
        new WMDiagnosticExportResult(true, await ExportDocumentAsync(reportPath, suggestedFileName, token)), cancellationToken);

    private async Task<string> ExportDocumentAsync(string source, string name, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(source)) throw new FileNotFoundException("导出产物不存在。", source);
        await using var staged = MobileTemporaryFile.Create(TemporaryRoot, Path.GetFileName(name));
        await using (var input = File.OpenRead(source))
        await using (var output = new FileStream(staged.Path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, FileOptions.Asynchronous))
        { await input.CopyToAsync(output, token); await output.FlushAsync(token); }
        token.ThrowIfCancellationRequested();
        using var url = NSUrl.FromFilename(staged.Path);
        using var picker = new UIDocumentPickerViewController([url], asCopy: true);
        var completion = new TaskCompletionSource<NSUrl[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var callbacks = new DocumentCallbacks(completion); picker.Delegate = callbacks;
        var exported = await PresentAsync(picker, completion.Task, token);
        try { return exported.FirstOrDefault()?.AbsoluteString ?? throw new OperationCanceledException("已取消导出。", token); }
        finally { foreach (var item in exported) item.Dispose(); }
    }

    private static async Task<string> AddToPhotosAsync(string source, string name, CancellationToken token)
    {
        var permission = new TaskCompletionSource<PHAuthorizationStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        PHPhotoLibrary.RequestAuthorization(PHAccessLevel.AddOnly, status => permission.TrySetResult(status));
        var status = await permission.Task.WaitAsync(token);
        if (status is not PHAuthorizationStatus.Authorized and not PHAuthorizationStatus.Limited) throw new UnauthorizedAccessException("需要添加照片权限才能保存到系统相册。");
        token.ThrowIfCancellationRequested();
        using var url = NSUrl.FromFilename(source); using var options = new PHAssetResourceCreationOptions { OriginalFilename = Path.GetFileName(name), ShouldMoveFile = false };
        var completed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously); string? identifier = null; Exception? failure = null;
        PHPhotoLibrary.SharedPhotoLibrary.PerformChanges(() =>
        {
            try { var request = PHAssetCreationRequest.CreationRequestForAsset(); request.AddResource(PHAssetResourceType.Photo, url, options); identifier = request.PlaceholderForCreatedAsset?.LocalIdentifier; }
            catch (Exception ex) { failure = ex; }
        }, (success, error) =>
        {
            if (failure is not null) completed.TrySetException(failure);
            else if (success) completed.TrySetResult("photos:" + identifier);
            else completed.TrySetException(error is null ? new IOException("系统相册未能保存照片。") : new NSErrorException(error));
        });
        // Photos commits atomically and cannot be canceled once started. Report its actual completion and retain the source lease until then.
        return await completed.Task;
    }

    private async Task<T> PresentAsync<T>(UIViewController controller, Task<T> completion, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); var owner = currentOwner();
        if (owner.PresentedViewController is not null) throw new InvalidOperationException("请先关闭当前系统窗口，再重试此操作。");
        controller.ModalInPresentation = true;
        try { await owner.PresentViewControllerAsync(controller, true); return await completion.WaitAsync(token); }
        finally { if (controller.PresentingViewController is not null) await controller.DismissViewControllerAsync(true); }
    }

    public async ValueTask DisposeAsync() => await Dispatcher.UIThread.InvokeAsync(async () => await requests.DisposeAsync());

    private sealed class DocumentCallbacks(TaskCompletionSource<NSUrl[]> completion) : UIDocumentPickerDelegate
    {
        public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls) => completion.TrySetResult(urls);
        public override void WasCancelled(UIDocumentPickerViewController controller) => completion.TrySetResult([]);
    }
    private sealed class PhotoCallbacks(TaskCompletionSource<PHPickerResult[]> completion) : PHPickerViewControllerDelegate
    { public override void DidFinishPicking(PHPickerViewController picker, PHPickerResult[] results) => completion.TrySetResult(results); }
}
