using Watermark.Avalonia.Galleries;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private bool editingPhotoMetadata;

    private bool CanEditPhotoMetadata(string path) =>
        ShowingGalleryFiles && !ProtectedFile(path) && WMPhotoMetadataEditor.Supports(path);

    private async Task EditPhotoMetadataAsync(string path)
    {
        if (editingPhotoMetadata || closed || closing || !CanEditPhotoMetadata(path)) return;
        editingPhotoMetadata = true;
        try
        {
            var oldFile = indexedGalleryFiles.GetValueOrDefault(path);
            var edit = await Task.Run(() => WMPhotoMetadataEditor.Open(path));
            if (closed || closing || !CanEditPhotoMetadata(path)) return;
            var saved = await NativeDialogs.ShowInHostAsync<bool>(this, ModalOverlayHost, applicationContent,
                (owner, background) => new GalleryPhotoMetadataDialog(owner, background, edit,
                    () => PickPhotoMetadataAsync(edit.Path), changes => WMPhotoMetadataEditor.Save(edit, changes)));

            if (!saved || closed || closing) return;
            if (oldFile?.Row.ThumbnailKey is { } key) photoMetadata.Invalidate(key);
            workspaceFiles.Clear();
            ShowToast("元数据已保存到原图");
            await ReloadGalleryAsync(updatedMarks: null, keepCurrentRows: true);
        }
        finally { editingPhotoMetadata = false; }
    }

    private async Task<(string Name, IReadOnlyDictionary<WMPhotoMetadataField, string> Fields)?> PickPhotoMetadataAsync(string target)
    {
        var items = await NativePhotoPicker.PickAsync(StorageProvider, "选择元数据来源照片", multiple: false);
        try
        {
            if (items.FirstOrDefault() is not { } source) return null;
            if (PhotoGalleryCatalog.Paths.Equals(source.LocalPath, target))
                throw new InvalidDataException("请选择另一张照片作为元数据来源。");

            await using var input = await source.OpenReadAsync(CancellationToken.None);
            var fields = await Task.Run(() => WMPhotoMetadataEditor.ReadFields(input));
            return (source.DisplayName, fields);
        }
        finally
        {
            foreach (var item in items) await item.DisposeAsync();
        }
    }
}
