using Avalonia.Threading;
using Foundation;
using Photos;
using UIKit;
using UniformTypeIdentifiers;
using Watermark.MobileUI;
using Watermark.MobileUI.Platform;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Mobile;

/// <summary>Owns native presentation and provider file lifetimes. All image processing stays in the shared workspace.</summary>
internal sealed class IOSPlatformServices : IMobileBatchExportSink, IMobileShareService, IWMDiagnosticReportExporter, IAsyncDisposable
{
    private readonly Func<UIViewController> currentOwner;
    private ScopedFolder? batchDirectory;
    public IOSGalleryStorageService Storage { get; }

    public IOSPlatformServices(Func<UIViewController> currentOwner, MobileStagingCache cache)
    {
        this.currentOwner = currentOwner;
        Storage = new IOSGalleryStorageService(this, cache);
    }

    public string? ActiveBatchDirectoryDisplayName => Volatile.Read(ref batchDirectory)?.DisplayName;
    public void ClearBatchDirectory() => Volatile.Write(ref batchDirectory, null);

    public Task<bool> PickBatchDirectoryAsync(CancellationToken ct = default) => Run(async token =>
    {
        using var picker = new UIDocumentPickerViewController([UTTypes.Folder], asCopy: false);
        var urls = await PickDocumentsAsync(picker, token);
        try
        {
            if (urls.FirstOrDefault() is not { } url) return false;
            var folder = ScopedFolder.FromUrl(url);
            Volatile.Write(ref batchDirectory, folder);
            return true;
        }
        finally { foreach (var url in urls) url.Dispose(); }
    }, ct);

    private readonly MobileNativeOperationScope requests = new();
    private static string TemporaryRoot => Path.Combine(Path.GetTempPath(), "litograph-native-transfers");
    internal async Task<T> Run<T>(Func<CancellationToken, Task<T>> action, CancellationToken token) => await Dispatcher.UIThread.InvokeAsync(() => requests.RunAsync(action, token));

    public Task<string> SaveAsync(string renderedPath, string suggestedFileName, WMExportFormat format,
        WMExportDestinationKind destination, CancellationToken cancellationToken = default) => Run(async token =>
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(renderedPath)) throw new FileNotFoundException("导出产物不存在。", renderedPath);
        if (destination == WMExportDestinationKind.SystemPicker)
        {
            var folder = Volatile.Read(ref batchDirectory);
            return folder is null ? await ExportDocumentAsync(renderedPath, suggestedFileName, token)
                : await Task.Run(() => ExportToFolder(folder, renderedPath, suggestedFileName, token), token);
        }
        if (format == WMExportFormat.Tiff16) return await ExportDocumentAsync(renderedPath, suggestedFileName, token);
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
        var exported = await PickDocumentsAsync(picker, token);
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

    internal async Task<T> PresentAsync<T>(UIViewController controller, Task<T> completion, CancellationToken token)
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
    internal async Task<NSUrl[]> PickDocumentsAsync(UIDocumentPickerViewController picker, CancellationToken token)
    {
        var completion = new TaskCompletionSource<NSUrl[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var callbacks = new DocumentCallbacks(completion);
        picker.Delegate = callbacks;
        return await PresentAsync(picker, completion.Task, token);
    }

    private static string ExportToFolder(ScopedFolder folder, string source, string name, CancellationToken ct)
    {
        using var scope = folder.Open();
        using var coordinator = new NSFileCoordinator();
        using var cancel = ct.Register(coordinator.Cancel);
        Exception? failure = null;
        string? saved = null;
        coordinator.CoordinateWrite(scope.Url, 0, out var error, directory =>
        {
            try
            {
                var root = directory.Path ?? throw new IOException("所选目录不可写。");
                var target = WMLocalExportSink.UniquePath(root, Path.GetFileName(name));
                saved = MobileFileTransfers.CopyFileAtomicallyAsync(source, root, Path.GetFileName(target), ct).GetAwaiter().GetResult();
            }
            catch (Exception ex) { failure = ex; }
        });
        if (error is not null) throw new NSErrorException(error);
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return saved ?? throw new IOException("文件未保存。");
    }

    public Task<bool> ShareFilesAsync(IReadOnlyList<string> filePaths, CancellationToken ct = default) => Run(async token =>
    {
        if (filePaths.Count == 0) return false;
        var urls = new List<NSUrl>(filePaths.Count);
        try
        {
            foreach (var path in filePaths)
            {
                token.ThrowIfCancellationRequested();
                if (!File.Exists(path)) throw new FileNotFoundException("分享文件不存在。", path);
                urls.Add(NSUrl.FromFilename(path));
            }
            using var controller = new UIActivityViewController(urls.Cast<NSObject>().ToArray(), null);
            var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            controller.CompletionWithItemsHandler = (_, success, _, error) =>
            {
                if (error is not null) completed.TrySetException(new NSErrorException(error));
                else completed.TrySetResult(success);
            };
            if (controller.PopoverPresentationController is { } popover && currentOwner().View is { } view)
            {
                popover.SourceView = view;
                var bounds = view.Bounds;
                popover.SourceRect = new CoreGraphics.CGRect(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2, 1, 1);
            }
            return await PresentAsync(controller, completed.Task, token);
        }
        finally { foreach (var url in urls) url.Dispose(); }
    }, ct);
}

internal static class IOSIdentity
{
    public static string Key()
    {
        // Called by the existing startup service only after local privacy consent.
        var identifier = UIDevice.CurrentDevice.IdentifierForVendor?.AsString();
        if (string.IsNullOrWhiteSpace(identifier))
        {
            var db = Watermark.Shared.Storage.WMDatabaseRegistry.Default;
            identifier = Watermark.Shared.Storage.WMSettingsStore.GetString(db, "identity", "ios_fallback_id");
            if (string.IsNullOrWhiteSpace(identifier))
            {
                const string legacyKey = "Watermark.DeviceIdentifier";
                var legacy = NSUserDefaults.StandardUserDefaults.StringForKey(legacyKey);
                identifier = string.IsNullOrWhiteSpace(legacy) ? Guid.NewGuid().ToString("N") : legacy;
                Watermark.Shared.Storage.WMSettingsStore.SetString(db, "identity", "ios_fallback_id", identifier);
                if (!string.IsNullOrWhiteSpace(legacy))
                    NSUserDefaults.StandardUserDefaults.RemoveObject(legacyKey);
            }
        }
        return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(identifier.Replace("-", "", StringComparison.Ordinal) + "CATLNMSL")).Replace("-", "", StringComparison.Ordinal);
    }
}
internal sealed class IOSHapticFeedback : IWMHapticFeedback
{
    public void Perform() => Dispatcher.UIThread.Post(() =>
    {
        var view = AppDelegate.CurrentController().View; if (view is null) return;
#pragma warning disable CA1422 // Constructor is needed only on iOS versions before the 17.5 view-bound factory.
        using var feedback = OperatingSystem.IsIOSVersionAtLeast(17, 5) ? UIImpactFeedbackGenerator.GetFeedbackGenerator(UIImpactFeedbackStyle.Light, view) : new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Light);
#pragma warning restore CA1422
        feedback.Prepare(); feedback.ImpactOccurred();
    });
}
internal sealed class IOSAlipayLauncher : IWMAlipayAppLauncher
{
    public Task<WMAlipayAppLaunchResult> LaunchAsync(string orderInfo, CancellationToken token = default)
    { token.ThrowIfCancellationRequested(); return Task.FromResult(WMAlipayAppLaunchResult.Unsupported); }
}
internal sealed class IOSUpdateHost(IWMExternalActionService external) : IWMAppUpdateHost
{
    public bool IsMacAppStore => false;
    public bool UsesAppStore => true;
    public Version GetVersion() => Version.TryParse(NSBundle.MainBundle.InfoDictionary?["CFBundleShortVersionString"]?.ToString(), out var version)
        ? version : typeof(IOSUpdateHost).Assembly.GetName().Version ?? new Version();
    public string UpdateVersion => "";
    public string UpdateMessage => "请在 App Store 查看更新。";
    public string LinkPath => "https://apps.apple.com/app/id6541761957";
    public Task<bool> CheckUpdate() => Task.FromResult(false);
    public Task Update(Action<long, long> progress) => external.OpenUrlAsync(LinkPath);
}

internal sealed class IOSSystemAppearance : IWMSystemAppearance
{
    public void SetWorkspaceActive(bool active) => SetGalleryAppearance(active, false);

    public void SetGalleryAppearance(bool immersive, bool darkTheme) => Dispatcher.UIThread.Post(() =>
    {
        if (UIApplication.SharedApplication.Delegate is AppDelegate { Window.RootViewController: global::Avalonia.iOS.IAvaloniaViewController controller })
            controller.PreferredStatusBarStyle = immersive || darkTheme ? UIStatusBarStyle.LightContent : UIStatusBarStyle.DarkContent;
    });
}

internal sealed class IOSMemoryPressureService : IMobileMemoryPressureService
{
    public event Action<MobileMemoryPressureLevel>? PressureChanged;
    public void Report() => PressureChanged?.Invoke(MobileMemoryPressureLevel.Critical);
}
