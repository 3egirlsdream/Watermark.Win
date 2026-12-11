using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace Watermark.Avalonia;

/// <summary>Keep the desktop membership device key compatible with the existing hosts.</summary>
public static partial class NativeDesktopIdentity
{
    private static readonly Lazy<string> key = new(CreateKey);
    public static string Key() => key.Value;
    private static string CreateKey()
    {
        var id = OperatingSystem.IsWindows() ? WindowsId() : OperatingSystem.IsMacOS() ? MacId() : PersistedId();
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(id.Replace("-", "", StringComparison.Ordinal) + "CATLNMSL")).Replace("-", "", StringComparison.Ordinal);
    }
    [SupportedOSPlatform("windows")]
    private static string WindowsId()
    {
        try { if (ReadWindowsFirmwareId() is { } firmwareId) return firmwareId; } catch { }
        try { if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography", "MachineGuid", null)?.ToString() is { Length: > 0 } id) return id; } catch { }
        return $"{Environment.MachineName}-{Environment.UserName}";
    }
    [SupportedOSPlatform("windows")]
    private static unsafe string? ReadWindowsFirmwareId()
    {
        const uint rawSmbiosProvider = 0x52534D42; // RSMB
        var size = GetSystemFirmwareTable(rawSmbiosProvider, 0, null, 0);
        if (size is < 8 or > int.MaxValue) return null;

        var buffer = new byte[size];
        fixed (byte* data = buffer)
        {
            if (GetSystemFirmwareTable(rawSmbiosProvider, 0, data, size) != size) return null;
        }
        return ReadSmbiosSystemUuid(buffer);
    }

    internal static string? ReadSmbiosSystemUuid(ReadOnlySpan<byte> raw)
    {
        const int rawHeaderLength = 8;
        if (raw.Length < rawHeaderLength) return null;

        var size = BinaryPrimitives.ReadUInt32LittleEndian(raw[4..]);
        if (size > raw.Length - rawHeaderLength) return null;

        var table = raw.Slice(rawHeaderLength, (int)size);
        while (table.Length >= 4)
        {
            var type = table[0];
            var length = table[1];
            if (length < 4 || length > table.Length || type == 127) break;
            if (type == 1 && length >= 24)
            {
                var uuid = table.Slice(8, 16);
                if (uuid.IndexOfAnyExcept((byte)0xFF) < 0) return Guid.Empty.ToString("D");

                // Starting with SMBIOS 2.6, the first three UUID components are little-endian.
                var bigEndian = raw[1] < 2 || raw[1] == 2 && raw[2] < 6;
                return new Guid(uuid, bigEndian).ToString("D").ToUpperInvariant();
            }
            var stringsEnd = table[length..].IndexOf("\0\0"u8);
            if (stringsEnd < 0) break;
            table = table[(length + stringsEnd + 2)..];
        }
        return null;
    }

    [LibraryImport("kernel32.dll")]
    private static unsafe partial uint GetSystemFirmwareTable(uint provider, uint tableId, byte* buffer, uint size);

    private static string MacId()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("/usr/sbin/ioreg") { ArgumentList = { "-rd1", "-c", "IOPlatformExpertDevice" }, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true });
            if (process is not null)
            {
                var output = process.StandardOutput.ReadToEnd(); process.WaitForExit();
                var line = output.Split('\n').FirstOrDefault(value => value.Contains("\"IOPlatformSerialNumber\"", StringComparison.Ordinal));
                if (line?.Split('=', 2).ElementAtOrDefault(1)?.Trim().Trim('"') is { Length: > 0 } serial) return serial;
            }
        }
        catch { }
        return PersistedId();
    }
    private static string PersistedId()
    {
        var db = Watermark.Shared.Storage.WMDatabaseRegistry.ForRoot(NativeApplicationPaths.DataRoot);
        var folder = Path.Combine(NativeApplicationPaths.DataRoot, ".sys");
        var legacyPath = Path.Combine(folder, "device-id");
        Watermark.Shared.Storage.WMLegacyMigrationHelper.RunOnce(
            db,
            "legacy:.sys/device-id",
            legacyPath,
            () => File.Exists(legacyPath),
            (conn, tx) =>
            {
                var existing = File.ReadAllText(legacyPath).Trim();
                if (existing.Length == 0) return 0;
                Watermark.Shared.Storage.WMSettingsStore.SetString(conn, tx, "identity", "desktop_fallback_id", existing);
                return 1;
            },
            () =>
            {
                Watermark.Shared.Storage.WMLegacyMigrationHelper.TryDeleteFile(legacyPath);
                Watermark.Shared.Storage.WMLegacyMigrationHelper.TryDeleteDirectoryIfEmpty(folder);
            });

        if (Watermark.Shared.Storage.WMSettingsStore.GetString(db, "identity", "desktop_fallback_id") is { Length: > 0 } saved)
            return saved;
        var id = Guid.NewGuid().ToString("N");
        Watermark.Shared.Storage.WMSettingsStore.SetString(db, "identity", "desktop_fallback_id", id);
        return id;
    }
}
