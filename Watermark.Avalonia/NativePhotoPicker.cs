using Avalonia.Platform.Storage;
using Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public static class NativePhotoPicker
{
    public static IWMPhotoPicker ForWindow(Window owner,string title="选择默认主图",bool multiple=true)=>new WindowPicker(owner,title,multiple);
    private sealed class WindowPicker(Window owner,string title,bool multiple):IWMPhotoPicker
    {
        public async Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken cancellationToken=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker)
        {cancellationToken.ThrowIfCancellationRequested();return await PickAsync(owner.StorageProvider,title,multiple);}
    }
    public static readonly FilePickerFileType Photos = new("照片与 RAW")
    {
        Patterns = ["*.jpg", "*.jpeg", "*.png", "*.webp", "*.tif", "*.tiff", "*.heic", "*.heif",
            "*.dng", "*.cr2", "*.cr3", "*.nef", "*.nrw", "*.arw", "*.sr2", "*.raf", "*.orf",
            "*.rw2", "*.rwl", "*.pef", "*.3fr", "*.iiq", "*.srw"]
    };
    public static async Task<IReadOnlyList<IWMPhotoImportSource>> PickAsync(IStorageProvider storage,
        string title = "导入图片", bool multiple = true) => FromFiles(await storage.OpenFilePickerAsync(
            new FilePickerOpenOptions { Title = title, AllowMultiple = multiple, FileTypeFilter = [Photos] }));
    public static IReadOnlyList<IWMPhotoImportSource> FromFiles(IReadOnlyList<IStorageFile> files) =>
        files.Select(file => (IWMPhotoImportSource)new WMPhotoImportSource(file.Name,
            async token => { token.ThrowIfCancellationRequested(); return await file.OpenReadAsync(); })).ToArray();
}
