using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace Watermark.Avalonia.Platforms.Windows;

internal static class WindowsSideloadUpdate
{
    private static readonly HttpClient Http = new();
    internal static async Task StartAsync(string version)
    {
        // Versioned installers understand /DIR even while the legacy website
        // alias is cached. The installer independently checks the latest ZIP.
        var expected = Version.Parse(version);
        var source = $"https://cdn.thankful.top/releases/windows/{expected}/Watermark.Win.Update.exe";
        var directory = Path.Combine(NativeApplicationPaths.DataRoot, "Cache", "updates");
        Directory.CreateDirectory(directory);
        var installer = Path.Combine(directory, "Watermark.Win.Update.exe");
        var partial = Path.Combine(directory, $"{Guid.NewGuid():N}.part");
        try
        {
            using var response = await Http.GetAsync(source, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using (var file = File.Create(partial)) await response.Content.CopyToAsync(file).ConfigureAwait(false);
            var metadata = FileVersionInfo.GetVersionInfo(partial);
            if (metadata.ProductName?.TrimEnd() != "Watermark.Win.Update" ||
                new Version(metadata.FileMajorPart, metadata.FileMinorPart, metadata.FileBuildPart) != expected)
                throw new InvalidDataException("安装器的产品或版本与当前更新不符。");
            File.Move(partial, installer, true);
            var info = new ProcessStartInfo(installer) { UseShellExecute = true };
            if (RequiresElevation(AppContext.BaseDirectory)) info.ArgumentList.Add("/ALLUSERS");
            info.ArgumentList.Add("/DIR=" + Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
            using var process = Process.Start(info) ?? throw new IOException("无法启动轻影安装器。");
            Dispatcher.UIThread.Post(() =>
                (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow?.Close());
        }
        finally { File.Delete(partial); }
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
