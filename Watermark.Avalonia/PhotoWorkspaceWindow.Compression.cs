using Watermark.Avalonia.Galleries;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private bool compressingOriginals;

    private async Task CompressOriginalsAsync(string[] paths, Func<bool> current)
    {
        if (compressingOriginals || !current()) return;
        var supported = paths.Where(GalleryImageCompression.Supports).ToArray();
        if (supported.Length == 0) return;
        var gallery = activeGallery;
        var unsupported = paths.Length - supported.Length;

        compressingOriginals = true;
        try
        {
            string? destination = null;
            if (supported.Any(ProtectedFile))
            {
                var selected = await PickExternalFolderAsync(browser.LastSaveDirectory, "选择压缩副本的本地保存目录");
                if (selected is null || !current() || closed || closing) return;
                var protectedVolumes = volumes.Concat(galleries.Select(g => g.External?.Volume).OfType<ExternalStorageVolume>());
                destination = ExternalPhotoSave.ValidateDestination(selected, protectedVolumes);
            }

            var result = await NativeDialogs.ShowInHostAsync<GalleryCompressionBatch>(this, ModalOverlayHost, applicationContent,
                (owner, background) => new GalleryCompressionDialog(owner, background, supported.Length, unsupported,
                    supported.Count(GalleryImageCompression.SupportsLowLoss), destination,
                    (options, progress, token) => Task.Run(() => GalleryImageCompression.Run(supported, destination, options, token, progress))));
            if (result is null || closed || closing) return;
            if (gallery is { External: null } && result.Copies.Length > 0)
                await RegisterGalleryCopiesAsync(gallery.Id, result.Copies.Select(copy => copy.Path).ToArray());

            var onlyUnchanged = !result.Cancelled && result.Copies.Length == 0 && result.Unchanged > 0
                && result.Failed == 0 && result.Unsupported + unsupported == 0;
            var message = onlyUnchanged ? $"压缩完成，{result.Unchanged} 张图片未能进一步缩小"
                : result.Cancelled ? "压缩已停止" : $"已生成 {result.Copies.Length} 个压缩副本";
            if (result.Cancelled && result.Copies.Length > 0) message += $"，已生成 {result.Copies.Length} 个副本";
            if (result.Copies.Length > 0)
            {
                var originalBytes = result.Copies.Sum(copy => copy.OriginalBytes);
                var savedBytes = originalBytes - result.Copies.Sum(copy => copy.CompressedBytes);
                var size = savedBytes >= 1024 * 1024 ? $"{savedBytes / 1048576d:0.#} MB"
                    : savedBytes >= 1024 ? $"{savedBytes / 1024d:0.#} KB" : $"{savedBytes} B";
                message += $"，缩小 {savedBytes / (double)originalBytes:P1}，节省 {size}";
            }
            if (result.MissedSizeTarget > 0) message += $"，{result.MissedSizeTarget} 张未达到缩小 2/3 的目标";
            if (!onlyUnchanged && result.Unchanged > 0) message += $"，{result.Unchanged} 张未能进一步缩小";
            if (result.Unsupported + unsupported > 0) message += $"，跳过 {result.Unsupported + unsupported} 张不支持的图片";
            if (result.Failed > 0) message += $"，{result.Failed} 张失败。{result.FirstError}";
            ShowToast(message, result.Failed > 0);
        }
        finally { compressingOriginals = false; }
    }
}
