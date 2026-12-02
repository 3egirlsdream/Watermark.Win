using System.Runtime.InteropServices;
using System.Text;

namespace Watermark.Avalonia.Galleries;

internal static class MacExternalStorage
{
    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    private const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    internal static ExternalStorageVolume? Read(string root)
    {
        if (Path.GetDirectoryName(root) != "/Volumes") return null;
        // getattrlist returns the volume name, mounted BSD device and RFC-4122 UUID in attribute order.
        var list = new AttrList { Count = 5, Volume = 0x80000000 | 0x2000 | 0x8000 | 0x40000 };
        var bytes = new byte[4096];
        if (getattrlist(root, ref list, bytes, (nuint)bytes.Length, 0) != 0 || BitConverter.ToUInt32(bytes) < 36) return null;
        var uuid = new Guid(bytes.AsSpan(20, 16), bigEndian: true);
        var device = ReadString(12);
        var name = ReadString(4);
        if (uuid == Guid.Empty || name is null || device is null || !device.StartsWith("/dev/", StringComparison.Ordinal) || !IsExternal(device[5..])) return null;
        return new(uuid.ToString("D").ToUpperInvariant(), name, root);

        string? ReadString(int offset)
        {
            var start = offset + BitConverter.ToInt32(bytes, offset);
            var length = BitConverter.ToInt32(bytes, offset + 4);
            return start >= 36 && length > 0 && start <= bytes.Length - length
                ? Encoding.UTF8.GetString(bytes, start, length - 1) : null;
        }
    }

    private static bool IsExternal(string device)
    {
        var match = IOBSDNameMatching(0, 0, device);
        if (match == 0) return false;
        var media = IOServiceGetMatchingService(0, match); // consumes match
        if (media == 0) return false;
        var protocolKey = String("Protocol Characteristics");
        var locationKey = String("Physical Interconnect Location");
        var external = String("External");
        var protocol = IORegistryEntrySearchCFProperty(media, "IOService", protocolKey, 0, 3); // parents, recursive
        try
        {
            var location = protocol == 0 ? 0 : CFDictionaryGetValue(protocol, locationKey);
            return location != 0 && CFEqual(location, external);
        }
        finally
        {
            if (protocol != 0) CFRelease(protocol);
            CFRelease(external);
            CFRelease(locationKey);
            CFRelease(protocolKey);
            IOObjectRelease(media);
        }
    }

    private static nint String(string value) => CFStringCreateWithCString(0, value, 0x08000100);
    [StructLayout(LayoutKind.Sequential)]
    private struct AttrList { public ushort Count, Reserved; public uint Common, Volume, Directory, File, Fork; }
    [DllImport("libSystem")] private static extern int getattrlist(string path, ref AttrList attributes, [Out] byte[] buffer, nuint size, uint options);
    [DllImport(IOKit)] private static extern nint IOBSDNameMatching(uint port, uint options, string device);
    [DllImport(IOKit)] private static extern uint IOServiceGetMatchingService(uint port, nint matching);
    [DllImport(IOKit)] private static extern nint IORegistryEntrySearchCFProperty(uint entry, string plane, nint key, nint allocator, uint options);
    [DllImport(IOKit)] private static extern int IOObjectRelease(uint obj);
    [DllImport(CF)] private static extern nint CFStringCreateWithCString(nint allocator, string value, uint encoding);
    [DllImport(CF)] private static extern nint CFDictionaryGetValue(nint dictionary, nint key);
    [DllImport(CF)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool CFEqual(nint left, nint right);
    [DllImport(CF)] private static extern void CFRelease(nint value);
}
