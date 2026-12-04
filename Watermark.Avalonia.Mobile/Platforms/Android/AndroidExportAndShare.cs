using Android.Content;
using Avalonia.Threading;
using Watermark.MobileUI.Platform;
using AndroidUri = global::Android.Net.Uri;
using Android.Provider;
using System.Runtime.Versioning;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Mobile;

internal sealed class AndroidBatchExportSink : IMobileBatchExportSink
{
    private sealed record BatchDirectory(AndroidUri Tree, string DisplayName)
    {
        public HashSet<string>? Names { get; set; }
    }
    private readonly SemaphoreSlim writes = new(1, 1);
    private BatchDirectory? batch;
    public string? ActiveBatchDirectoryDisplayName => Volatile.Read(ref batch)?.DisplayName;

    public async Task<bool> PickBatchDirectoryAsync(CancellationToken ct = default)
    {
        var tree = await MainActivity.Require().PickDocumentTreeAsync(null, ct).ConfigureAwait(false);
        if (tree is null) return false;
        var grant = AndroidGalleryStorageService.Resolver.PersistedUriPermissions
            .FirstOrDefault(permission => tree.Equals(permission.Uri));
        if (grant?.IsWritePermission != true) throw new UnauthorizedAccessException("系统未授予所选目录的写权限。");
        var displayName = await Task.Run(() => AndroidGalleryStorageService.TreeDisplayName(tree), ct).ConfigureAwait(false);
        Volatile.Write(ref batch, new BatchDirectory(tree, displayName));
        return true;
    }

    public void ClearBatchDirectory() => Volatile.Write(ref batch, null);

    public async Task<string> SaveAsync(
        string renderedPath,
        string suggestedFileName,
        WMExportFormat format,
        WMExportDestinationKind destination,
        CancellationToken cancellationToken = default)
    {
        var activity = MainActivity.Instance
                       ?? throw new InvalidOperationException("Android 页面尚未就绪。");
        if (!File.Exists(renderedPath)) throw new FileNotFoundException("导出产物不存在。", renderedPath);
        var fileName = Path.GetFileName(suggestedFileName);
        if (string.IsNullOrWhiteSpace(fileName)) fileName = "Litograph.jpg";
        var mimeType = format switch
        {
            WMExportFormat.Png16 => "image/png",
            WMExportFormat.Tiff16 => "image/tiff",
            _ => "image/jpeg"
        };

        cancellationToken.ThrowIfCancellationRequested();
        if (destination == WMExportDestinationKind.SystemPicker)
        {
            var selected = Volatile.Read(ref batch);
            return selected is null
                ? await SaveWithDocumentPickerAsync(activity, renderedPath, fileName, mimeType, cancellationToken).ConfigureAwait(false)
                : await SaveToTreeAsync(selected, renderedPath, fileName, mimeType, cancellationToken).ConfigureAwait(false);
        }

        if (IsAtLeastAndroid29)
            return await SaveToMediaStoreAsync(
                activity, renderedPath, fileName, mimeType, cancellationToken).ConfigureAwait(false);

        if (!await activity.RequestLegacyStorageWriteAsync(cancellationToken).ConfigureAwait(false))
            throw new UnauthorizedAccessException("需要照片存储权限才能保存到系统相册。");

#pragma warning disable CA1422
        var pictures = Android.OS.Environment.GetExternalStoragePublicDirectory(
            Android.OS.Environment.DirectoryPictures)?.AbsolutePath
            ?? throw new IOException("系统图片目录不可用。");
#pragma warning restore CA1422
        var directory = Path.Combine(pictures, "Litograph");
        Directory.CreateDirectory(directory);
        var target = WMLocalExportSink.UniquePath(directory, fileName);
        await MobileFileTransfers.CopyFileAtomicallyAsync(renderedPath, directory, Path.GetFileName(target), cancellationToken).ConfigureAwait(false);
        Android.Media.MediaScannerConnection.ScanFile(
            activity, [target], [mimeType], null);
        return target;
    }

    [SupportedOSPlatform("android29.0")]
    private static async Task<string> SaveToMediaStoreAsync(
        MainActivity activity,
        string renderedPath,
        string fileName,
        string mimeType,
        CancellationToken cancellationToken)
    {
        var resolver = activity.ContentResolver
                       ?? throw new InvalidOperationException("Android ContentResolver 不可用。");
        var values = new ContentValues();
        values.Put(MediaStore.IMediaColumns.DisplayName, fileName);
        values.Put(MediaStore.IMediaColumns.MimeType, mimeType);
        values.Put(MediaStore.IMediaColumns.RelativePath, "Pictures/Litograph");
        values.Put(MediaStore.IMediaColumns.IsPending, 1);
        var collection = MediaStore.Images.Media.ExternalContentUri
                         ?? throw new InvalidOperationException("系统相册不可用。");
        var uri = resolver.Insert(collection, values)
                  ?? throw new IOException("无法创建系统相册文件。");
        try
        {
            await WriteDocumentAsync(resolver, uri, renderedPath, cancellationToken).ConfigureAwait(false);
            var completed = new ContentValues();
            completed.Put(MediaStore.IMediaColumns.IsPending, 0);
            resolver.Update(uri, completed, null, null);
            return uri.ToString() ?? fileName;
        }
        catch
        {
            try { resolver.Delete(uri, null, null); } catch (Java.Lang.Exception) { }
            throw;
        }
    }

    [SupportedOSPlatformGuard("android29.0")]
    private static bool IsAtLeastAndroid29 => OperatingSystem.IsAndroidVersionAtLeast(29);

    private static async Task<string> SaveWithDocumentPickerAsync(
        MainActivity activity,
        string renderedPath,
        string fileName,
        string mimeType,
        CancellationToken cancellationToken)
    {
        var uri = await activity.CreateDocumentAsync(
            fileName,
            mimeType,
            cancellationToken).ConfigureAwait(false);
        if (uri is null) throw new OperationCanceledException("未选择保存位置。", cancellationToken);
        return await SaveCreatedDocumentAsync(uri, renderedPath, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> SaveToTreeAsync(BatchDirectory selected, string source, string name, string mimeType, CancellationToken ct)
    {
        await writes.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(async () =>
            {
                using var directory = AndroidGalleryStorageService.TreeDocument(selected.Tree);
                var resolver = AndroidGalleryStorageService.Resolver;
                var names = selected.Names ??= ReadNames(selected.Tree, ct);
                var available = name;
                var stem = Path.GetFileNameWithoutExtension(name);
                var extension = Path.GetExtension(name);
                for (var suffix = 2; names.Contains(available); suffix++)
                    available = $"{stem} ({suffix}){extension}";

                ct.ThrowIfCancellationRequested();
                using var uri = DocumentsContract.CreateDocument(resolver, directory, mimeType, available)
                    ?? throw new IOException("无法在所选目录创建文件。");
                var address = await SaveCreatedDocumentAsync(uri, source, ct).ConfigureAwait(false);
                names.Add(available);
                return address;
            }, ct).ConfigureAwait(false);
        }
        finally { writes.Release(); }
    }

    private static HashSet<string> ReadNames(AndroidUri tree, CancellationToken ct)
    {
        using var children = DocumentsContract.BuildChildDocumentsUriUsingTree(tree, DocumentsContract.GetTreeDocumentId(tree))
            ?? throw new IOException("无法读取导出目录。");
        using var signal = new global::Android.OS.CancellationSignal();
        using var registration = ct.Register(signal.Cancel);
        using var cursor = AndroidGalleryStorageService.Resolver.Query(children,
            [DocumentsContract.Document.ColumnDisplayName], null, null, null, signal)
            ?? throw new IOException("无法读取导出目录。");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (cursor.MoveToNext())
        {
            ct.ThrowIfCancellationRequested();
            if (cursor.GetString(0) is { } name) names.Add(name);
        }
        return names;
    }

    private static async Task<string> SaveCreatedDocumentAsync(AndroidUri uri, string source, CancellationToken ct)
    {
        var resolver = AndroidGalleryStorageService.Resolver;
        try
        {
            await WriteDocumentAsync(resolver, uri, source, ct).ConfigureAwait(false);
            return uri.ToString()!;
        }
        catch
        {
            try { DocumentsContract.DeleteDocument(resolver, uri); } catch (Java.Lang.Exception) { }
            throw;
        }
    }

    private static async Task WriteDocumentAsync(ContentResolver resolver, AndroidUri uri, string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var output = resolver.OpenOutputStream(uri, "w") ?? throw new IOException("无法写入导出文件。");
        await source.CopyToAsync(output, ct).ConfigureAwait(false);
        await output.FlushAsync(ct).ConfigureAwait(false);
    }
}

internal sealed class AndroidShareService : IMobileShareService
{
    public async Task<bool> ShareFilesAsync(IReadOnlyList<string> filePaths, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (filePaths.Count == 0) return false;
        var context = global::Android.App.Application.Context;
        var root = Path.Combine(context.CacheDir!.AbsolutePath, "share");
        var transfer = Path.Combine(root, Guid.NewGuid().ToString("N"));
        var uris = new List<AndroidUri>(filePaths.Count);
        var launched = false;
        try
        {
            foreach (var path in filePaths)
            {
                ct.ThrowIfCancellationRequested();
                if (path.StartsWith("content://", StringComparison.OrdinalIgnoreCase))
                {
                    uris.Add(AndroidUri.Parse(path) ?? throw new IOException("分享文件地址无效。"));
                    continue;
                }

                var staged = await MobileFileTransfers.CopyFileAtomicallyAsync(path,
                    Path.Combine(transfer, uris.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    Path.GetFileName(path), ct).ConfigureAwait(false);
                using var file = new Java.IO.File(staged);
                uris.Add(AndroidX.Core.Content.FileProvider.GetUriForFile(context, context.PackageName + ".updateFileProvider", file)
                    ?? throw new IOException("无法建立分享文件的访问地址。"));
            }

            launched = await Dispatcher.UIThread.InvokeAsync(() =>
            {
                ct.ThrowIfCancellationRequested();
                using var send = new Intent(uris.Count == 1 ? Intent.ActionSend : Intent.ActionSendMultiple);
                send.SetType(uris.Count == 1 ? context.ContentResolver?.GetType(uris[0]) ?? "*/*"
                    : uris.All(uri => context.ContentResolver?.GetType(uri)?.StartsWith("image/", StringComparison.Ordinal) == true)
                        ? "image/*" : "*/*");
                send.AddFlags(ActivityFlags.GrantReadUriPermission);
                using var clip = ClipData.NewRawUri("轻影", uris[0]) ?? throw new IOException("无法建立分享内容。");
                foreach (var uri in uris.Skip(1))
                {
                    using var item = new ClipData.Item(uri);
                    clip.AddItem(item);
                }
                send.ClipData = clip;
                if (uris.Count == 1) send.PutExtra(Intent.ExtraStream, uris[0]);
                else send.PutParcelableArrayListExtra(Intent.ExtraStream, uris.Cast<global::Android.OS.IParcelable>().ToList());
                using var chooser = Intent.CreateChooser(send, "分享");
                MainActivity.Require().StartActivity(chooser);
                return true;
            });
            return launched;
        }
        finally
        {
            foreach (var uri in uris) uri.Dispose();
            if (!launched && Directory.Exists(transfer)) Directory.Delete(transfer, recursive: true);
        }
    }
}
