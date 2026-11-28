using Avalonia.Platform.Storage;
using Avalonia.Controls;
using System.Runtime.ExceptionServices;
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
    private static readonly FilePickerFileType StandardPhotos = new("普通照片")
    {
        Patterns = ["*.jpg", "*.jpeg", "*.png", "*.heic", "*.heif", "*.tif", "*.tiff", "*.webp"]
    };
    private static readonly FilePickerFileType RawPhotos = new("RAW 照片")
    {
        Patterns = ["*.dng", "*.cr2", "*.cr3", "*.nef", "*.nrw", "*.arw", "*.sr2", "*.raf", "*.orf",
            "*.rw2", "*.rwl", "*.pef", "*.3fr", "*.iiq", "*.srw"]
    };
    public static readonly FilePickerFileType Photos = new("照片与 RAW")
    {
        Patterns = [..StandardPhotos.Patterns!, ..RawPhotos.Patterns!]
    };

    public static async Task<IReadOnlyList<IWMPhotoImportSource>> PickAsync(IStorageProvider storage,
        string title = "导入图片", bool multiple = true,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = multiple, FileTypeFilter = [Photos, StandardPhotos, RawPhotos]
        });
        if(cancellationToken.IsCancellationRequested)ReleaseItemsAndThrow(files,new OperationCanceledException(cancellationToken));
        return FromFiles(files);
    }
    internal static IReadOnlyList<IWMPhotoImportSource> FromDroppedItems(IReadOnlyList<IStorageItem> items)
    {
        var files = items.OfType<IStorageFile>().ToArray();
        var errors = new List<Exception>();
        ReleaseItems(items.Where(item => item is not IStorageFile), errors);
        if (errors.Count > 0)
        {
            ReleaseItems(files, errors);
            ThrowReleaseErrors(errors);
        }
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
        catch(Exception error){ReleaseItemsAndThrow(files,error);throw;}
    }

    private static void ReleaseItemsAndThrow(IEnumerable<IStorageItem> items, Exception error)
    {
        var errors = new List<Exception> { error };
        ReleaseItems(items, errors);
        ThrowReleaseErrors(errors);
    }

    internal static void ReleaseStorageItems(IEnumerable<IStorageItem> items)
    {
        var errors = new List<Exception>();
        ReleaseItems(items, errors);
        if (errors.Count > 0) ThrowReleaseErrors(errors);
    }

    private static void ReleaseItems(IEnumerable<IStorageItem> items, List<Exception> errors)
    {
        foreach (var item in items.Distinct<IStorageItem>(ReferenceEqualityComparer.Instance))
        {
            try { item.Dispose(); }
            catch (Exception error) { errors.Add(error); }
        }
    }

    private static void ThrowReleaseErrors(List<Exception> errors)
    {
        if (errors.Count > 1) throw new AggregateException(errors);
        ExceptionDispatchInfo.Capture(errors[0]).Throw();
    }
}
