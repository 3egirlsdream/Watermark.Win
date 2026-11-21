using System.Diagnostics;
using System.Management;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace Watermark.Avalonia;

/// <summary>Keep the desktop membership device key compatible with the existing hosts.</summary>
public static class NativeDesktopIdentity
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
        try
        {
            using var searcher = new ManagementObjectSearcher(new SelectQuery("select UUID from Win32_ComputerSystemProduct"));
            using var rows = searcher.Get();
            foreach (ManagementObject item in rows) using (item) { if (item["UUID"]?.ToString() is { Length: > 0 } id) return id; }
        }
        catch { }
        try { if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography", "MachineGuid", null)?.ToString() is { Length: > 0 } id) return id; } catch { }
        return $"{Environment.MachineName}-{Environment.UserName}";
    }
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
        var folder = Path.Combine(NativeApplicationPaths.DataRoot, ".sys"); Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "device-id");
        if (File.Exists(path) && File.ReadAllText(path).Trim() is { Length: > 0 } existing) return existing;
        var id = Guid.NewGuid().ToString("N"); File.WriteAllText(path, id); return id;
    }
}
