using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Watermark.Avalonia.Galleries;

internal static class WindowsExternalStorage
{
    internal static ExternalStorageVolume? Read(DriveInfo drive)
    {
        var root = drive.Name;
        if (drive.DriveType != DriveType.Removable && (drive.DriveType != DriveType.Fixed || !HasExternalBus(root))) return null;
        if (!drive.IsReady) return null;
        var name = new StringBuilder(261);
        if (!GetVolumeInformationW(root, name, name.Capacity, out var serial, out _, out _, null, 0)) return null;
        var guid = new StringBuilder(64);
        var identity = GetVolumeNameForVolumeMountPointW(root, guid, guid.Capacity) ? guid.ToString() : $"serial-{serial:X8}";
        return new(identity, name.Length > 0 ? name.ToString() : $"卷 {serial:X8}", root);
    }

    private static bool HasExternalBus(string root)
    {
        using var handle = CreateFileW(@"\\.\" + root.TrimEnd('\\'), 0, 7, 0, 3, 0, 0);
        if (handle.IsInvalid) return false;
        // STORAGE_PROPERTY_QUERY for StorageDeviceProperty / PropertyStandardQuery.
        const uint queryProperty = 0x2D1400;
        var query = new byte[12];
        var header = new byte[8];
        if (!DeviceIoControl(handle, queryProperty, query, query.Length, header, header.Length, out var returned, 0)
            || returned < header.Length) return false;
        var length = BitConverter.ToInt32(header, 4);
        if (length is < 32 or > 1048576) return false;
        var descriptor = new byte[length];
        return DeviceIoControl(handle, queryProperty, query, query.Length, descriptor, descriptor.Length, out var size, 0)
            && IsExternalDescriptor(descriptor.AsSpan(0, size));
    }

    internal static bool IsExternalDescriptor(ReadOnlySpan<byte> descriptor) =>
        descriptor.Length >= 32 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(descriptor[28..]) is 7 or 12 or 13; // USB, SD, MMC

    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);
    [DllImport("kernel32")]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, int inputSize,
        [Out] byte[] output, int outputSize, out int returned, nint overlapped);
    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool GetVolumeInformationW(string root, StringBuilder name, int capacity, out uint serial,
        out uint maxComponent, out uint flags, StringBuilder? fs, int fsSize);
    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string root, StringBuilder name, int capacity);
}
