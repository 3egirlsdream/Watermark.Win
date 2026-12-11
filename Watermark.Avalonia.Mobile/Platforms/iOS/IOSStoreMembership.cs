using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Mobile;

internal static partial class IOSStoreMembership
{
    internal static WMAppleStoreMembership Instance { get; } =
        new(litograph_store_start, litograph_store_request, "litograph.ios.vip.", useLegacyAccountExpiry: true);

    [LibraryImport("__Internal")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void litograph_store_start(IntPtr reply);

    [LibraryImport("__Internal", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void litograph_store_request(long id, string operation, string product, string account);
}
