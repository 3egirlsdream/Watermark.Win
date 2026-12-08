using System.Runtime.InteropServices;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Platforms.MacOS;

internal static class StoreMembership
{
    private const string Library = "libLitographStoreKit.dylib";

    internal static WMAppleStoreMembership Instance { get; } =
        new(litograph_store_start, litograph_store_request, "litograph.vip.");

    [DllImport(Library, EntryPoint = "litograph_gallery_restore")]
    internal static extern void RestoreGalleryFolders();
    [DllImport(Library, EntryPoint = "litograph_gallery_remember")]
    private static extern void RememberItem([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int directory);

    internal static string? RetainGalleryPath(string? path, bool directory = true)
    {
        if (path is not null && NativeDesktopUpdateHost.IsStoreBuild && OperatingSystem.IsMacOS())
            global::Avalonia.Threading.Dispatcher.UIThread.Invoke(() => RememberItem(path, directory ? 1 : 0));
        return path;
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void litograph_store_start(IntPtr reply);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void litograph_store_request(long id, [MarshalAs(UnmanagedType.LPUTF8Str)] string operation,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string product, [MarshalAs(UnmanagedType.LPUTF8Str)] string account);
}
