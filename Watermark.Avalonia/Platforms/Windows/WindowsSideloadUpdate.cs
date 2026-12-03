using System.Diagnostics;

namespace Watermark.Avalonia.Platforms.Windows;

internal static class WindowsSideloadUpdate
{
    private static readonly HttpClient Http = new();
    private const string InstallerUrl = "https://cdn.thankful.top/Watermark.Win.Update.exe";
    // The first installer that accepts the pinned version and application PID.
    private static readonly Version MinimumInstallerVersion = new(2, 0, 1);

    internal static async Task StartAsync(string version)
    {
        var expected = Version.Parse(version);
        var directory = Path.Combine(NativeApplicationPaths.DataRoot, "Cache", "updates");
        Directory.CreateDirectory(directory);
        var installer = Path.Combine(directory, "Watermark.Win.Update.exe");
        var partial = Path.Combine(directory, $"{Guid.NewGuid():N}.part");
        try
        {
            await DownloadAsync(InstallerUrl, partial).ConfigureAwait(false);
            if (!SupportsPinnedUpdate(partial))
            {
                // The fixed CDN URL can briefly serve an older cached installer.
                var fallback = $"https://cdn.thankful.top/releases/windows/{MinimumInstallerVersion}/Watermark.Win.Update.exe";
                await DownloadAsync(fallback, partial).ConfigureAwait(false);
                if (!SupportsPinnedUpdate(partial))
                    throw new InvalidDataException("下载的轻影安装器不支持应用内更新。");
            }
            File.Move(partial, installer, true);
            var info = new ProcessStartInfo(installer) { UseShellExecute = true };
            if (RequiresElevation(AppContext.BaseDirectory)) info.Verb = "runas";
            info.ArgumentList.Add("/DIR=" + Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
            info.ArgumentList.Add("--version");
            info.ArgumentList.Add(expected.ToString());
            info.ArgumentList.Add("--pid");
            info.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            // The updater requests a normal application close after staging the ZIP.
            using var process = Process.Start(info) ?? throw new IOException("无法启动轻影安装器。");
        }
        finally { File.Delete(partial); }
    }

    private static async Task DownloadAsync(string source, string destination)
    {
        using var response = await Http.GetAsync(source, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var file = File.Create(destination);
        await response.Content.CopyToAsync(file).ConfigureAwait(false);
    }

    private static bool SupportsPinnedUpdate(string path)
    {
        var metadata = FileVersionInfo.GetVersionInfo(path);
        return metadata.ProductName?.TrimEnd() == "Watermark.Win.Update" &&
            new Version(metadata.FileMajorPart, metadata.FileMinorPart, metadata.FileBuildPart) >= MinimumInstallerVersion;
    }

    private static bool RequiresElevation(string directory)
    {
        var probe = Path.Combine(directory, $".litograph-{Guid.NewGuid():N}.tmp");
        try
        {
            using var file = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return false;
        }
        catch (UnauthorizedAccessException) { return true; }
    }
}
