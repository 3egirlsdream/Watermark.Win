using System.Runtime.InteropServices;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Mobile;

internal static class IOSStoreMembership
{
    internal static WMAppleStoreMembership Instance { get; } =
        new(litograph_store_start, litograph_store_request, "litograph.ios.vip.", useLegacyAccountExpiry: true);

    [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
    private static extern void litograph_store_start(IntPtr reply);

    [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
    private static extern void litograph_store_request(long id, [MarshalAs(UnmanagedType.LPUTF8Str)] string operation,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string product, [MarshalAs(UnmanagedType.LPUTF8Str)] string account);
}
