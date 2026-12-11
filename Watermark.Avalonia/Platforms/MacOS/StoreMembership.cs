using System.Runtime.InteropServices;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Platforms.MacOS;

internal static partial class StoreMembership
{
    private const string Library = "libLitographStoreKit.dylib";

    internal static WMAppleStoreMembership Instance { get; } =
        new(litograph_store_start, litograph_store_request, "litograph.vip.");

    [LibraryImport(Library, EntryPoint = "litograph_gallery_restore")]
    internal static partial void RestoreGalleryFolders();
    [LibraryImport(Library, EntryPoint = "litograph_gallery_remember", StringMarshalling = StringMarshalling.Utf8)]
    private static partial void RememberItem(string path, int directory);

    internal static string? RetainGalleryPath(string? path, bool directory = true)
    {
        if (path is not null && NativeDesktopUpdateHost.IsStoreBuild && OperatingSystem.IsMacOS())
            global::Avalonia.Threading.Dispatcher.UIThread.Invoke(() => RememberItem(path, directory ? 1 : 0));
        return path;
    }

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial void litograph_store_start(IntPtr reply);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial void litograph_store_request(long id, string operation, string product, string account);
}
