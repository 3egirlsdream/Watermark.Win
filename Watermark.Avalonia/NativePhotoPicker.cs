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
        {return await PickAsync(owner.StorageProvider,title,multiple,cancellationToken);}
    }
    public static readonly FilePickerFileType Photos = new("照片与 RAW")
    {
        Patterns = ["*.jpg", "*.jpeg", "*.png", "*.webp", "*.tif", "*.tiff", "*.heic", "*.heif",
            "*.dng", "*.cr2", "*.cr3", "*.nef", "*.nrw", "*.arw", "*.sr2", "*.raf", "*.orf",
            "*.rw2", "*.rwl", "*.pef", "*.3fr", "*.iiq", "*.srw"]
    };
    public static async Task<IReadOnlyList<IWMPhotoImportSource>> PickAsync(IStorageProvider storage,
        string title = "导入图片", bool multiple = true,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var files=await storage.OpenFilePickerAsync(new FilePickerOpenOptions{Title=title,AllowMultiple=multiple,FileTypeFilter=[Photos]});
        if(cancellationToken.IsCancellationRequested)ReleaseFilesAndThrow(files,new OperationCanceledException(cancellationToken));
        return FromFiles(files);
    }
    /// <summary>Transfers ownership of the selected storage objects without opening photo streams.</summary>
    public static IReadOnlyList<IWMPhotoImportSource> FromFiles(IReadOnlyList<IStorageFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        try
        {
            var owned=new Dictionary<IStorageFile,NativeStoragePhotoSource>(ReferenceEqualityComparer.Instance);var sources=new List<IWMPhotoImportSource>(files.Count);
            foreach(var file in files){if(!owned.TryGetValue(file,out var source))owned.Add(file,source=new(file));sources.Add(source);}return sources;
        }
        catch(Exception error){ReleaseFilesAndThrow(files,error);throw;}
    }
    private static void ReleaseFilesAndThrow(IReadOnlyList<IStorageFile> files,Exception error)
    {
        var errors=new List<Exception>{error};foreach(var file in files.Distinct(ReferenceEqualityComparer.Instance).OfType<IStorageFile>())try{file.Dispose();}catch(Exception failure){errors.Add(failure);}
        if(errors.Count>1)throw new AggregateException(errors);System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }
}
