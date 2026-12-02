using Watermark.Avalonia.Galleries;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private async Task SaveExternalAsync()
    {
        if (activeGallery?.External is not { } source || ExternalOffline || externalDialog is not null || galleryLoad is not null) return;
        details.CommitNotes();
        var photos = galleryFiles.Select(f => new CullPhoto(f, browser.Notes.GetValueOrDefault(source.NoteKey(f.Path))
            ?? photoMetadata.Cached(f)?.EmbeddedNotes ?? new PhotoNotes(), checkedPaths.Contains(f.Path))).ToArray();
        var service = new ExternalPhotoSave(photoMetadata);
        SaveSettings? settings;
        SaveResult? result;
        using var lifetime = new CancellationTokenSource();
        externalCopy = lifetime;
        try
        {
            result = await NativeDialogs.ShowInHostAsync<SaveResult>(this, ModalOverlayHost, applicationContent, (owner, bg) =>
                externalDialog = new(owner, bg, photos, browser.LastSaveDirectory, start => PickExternalFolderAsync(start, "选择本地目标目录"),
                    folder => ExternalPhotoSave.ValidateDestination(folder, volumes.Append(source.Volume)),
                    async (selected, options, progress, token) =>
                    {
                        UpdateBrowser(b => b with { LastSaveDirectory = options.Destination });
                        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
                        var connected = await Task.Run(externalStorage.GetVolumes, linked.Token);
                        if (!connected.Any(v => SameVolume(v, source.Volume) && PhotoGalleryCatalog.Paths.Equals(v.Root, source.Volume.Root)))
                            throw new IOException("外置磁盘已断开，请重新连接。");
                        return await Task.Run(() => service.CopyAsync(source, selected, options, connected, progress, linked.Token));
                    }));
            settings = externalDialog?.Settings;
        }
        finally { externalDialog = null; externalCopy = null; }
        if (result is null || settings is null || closed || closing) return;
        await FinishExternalSaveAsync(result, settings);
    }

    private async Task FinishExternalSaveAsync(SaveResult result, SaveSettings settings)
    {
        var summary = $"{(result.Canceled ? "已取消" : "保存完成")} · 成功 {result.Copied} · 跳过 {result.Skipped} · 失败 {result.Failed}";
        if (settings.GalleryName is { } name && result.Photos.Length > 0)
        {
            var paths = result.Photos.Select(p => p.Path).ToArray();
            var local = PhotoGalleryCatalog.AddFiles(PhotoGallery.Create(name), paths);
            var options = await galleryCatalog.UpdateAsync(all => [.. all, local]);
            var notes = result.Photos.ToDictionary(p => p.Path, p => p.Notes, PhotoGalleryCatalog.Paths);
            UpdateBrowser(b => b.CopyNotes(notes));
            await browserSave;
            SetGalleryOptions(options, activeTab);
            await OpenGalleryAsync(local);
            ShowToast(summary, result.Failed > 0);
        }
        else toast.Show(summary, result.Failed > 0, "打开目标目录",
            () => _ = RunAsync(() => { GalleryFileActions.Open(settings.Destination); return Task.CompletedTask; }));
    }
}
