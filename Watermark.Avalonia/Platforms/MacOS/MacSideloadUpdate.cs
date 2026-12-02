using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace Watermark.Avalonia.Platforms.MacOS;

[SupportedOSPlatform("macos")]
internal static class MacSideloadUpdate
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    internal const string BundleId = "com.top.thankful.watermark.andorid";
    private const string Requirement = "identifier \"com.top.thankful.watermark.andorid\" and anchor apple generic " +
        "and certificate 1[field.1.2.840.113635.100.6.2.6] exists " +
        "and certificate leaf[field.1.2.840.113635.100.6.1.13] exists and certificate leaf[subject.OU] = AXBYDPHN88";

    internal static async Task<string> InstallAsync(string url, string version, Action<long, long> progress)
    {
        var bundle = new DirectoryInfo(AppContext.BaseDirectory);
        while (bundle != null && !bundle.Name.EndsWith(".app", StringComparison.Ordinal))
            bundle = bundle.Parent;
        if (bundle?.Parent == null)
            throw new InvalidOperationException("请从已安装的轻影应用中更新。");
        if (!Version.TryParse(version, out _) || url != $"https://cdn.thankful.top/releases/macos/Litograph-{version}.zip")
            throw new InvalidOperationException("更新地址与轻影侧载包或版本不匹配。");

        var work = Path.Combine(bundle.Parent.FullName, $".Litograph-update-{Guid.NewGuid():N}");
        // A standard user may not be able to replace applications installed by an administrator.
        try { Directory.CreateDirectory(work, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        catch (UnauthorizedAccessException)
        {
            await RunAsync("/usr/bin/open", Path.ChangeExtension(url, ".pkg"));
            return "请打开已下载的轻影安装包，按提示完成更新。";
        }

        var handedOff = false;
        try
        {
            var archive = Path.Combine(work, "update.zip");
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using (var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            await using (var target = File.Create(archive))
            {
                var buffer = new byte[81920];
                long received = 0;
                int count;
                while ((count = await source.ReadAsync(buffer).ConfigureAwait(false)) != 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, count)).ConfigureAwait(false);
                    received += count;
                    progress(received, response.Content.Headers.ContentLength ?? 0);
                }
            }

            // The release ZIP contains regular files and directories only. .NET confines
            // extraction to this directory and restores the Unix permissions from the archive.
            ZipFile.ExtractToDirectory(archive, work);
            File.Delete(archive);
            var staged = Path.Combine(work, "Litograph.app");
            var plist = Path.Combine(staged, "Contents", "Info.plist");
            await RunAsync("/usr/bin/codesign", "--verify", "--deep", "--strict", "--all-architectures", "-R", "=" + Requirement, staged);
            if (await ReadPlistAsync(plist, "CFBundleIdentifier") != BundleId ||
                await ReadPlistAsync(plist, "CFBundleExecutable") != "Litograph" ||
                await ReadPlistAsync(plist, "CFBundleShortVersionString") != version)
                throw new InvalidDataException("更新包的应用标识、主程序或版本与当前更新不符。");
            var architecture = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x86_64";
            await RunAsync("/usr/bin/lipo", Path.Combine(staged, "Contents/MacOS/Litograph"), "-verify_arch", architecture);
            await RunAsync("/usr/sbin/spctl", "--assess", "--type", "execute", staged);

            var executable = Path.Combine(staged, "Contents/MacOS/Litograph");
            if (await RunAsync(executable, "--version") != version)
                throw new InvalidDataException("更新包中的程序无法在当前系统运行，或版本不匹配。");
            var helper = Path.Combine(bundle.FullName, "Contents/Resources/apply-update.sh");
            using var handoff = Process.Start(StartInfo("/bin/bash", helper, Environment.ProcessId.ToString(),
                bundle.FullName, work, await ReadPlistAsync(Path.Combine(bundle.FullName, "Contents/Info.plist"), "CFBundleShortVersionString")));
            if (handoff == null) throw new IOException("无法启动更新程序。");
            handedOff = true;
            Dispatcher.UIThread.Post(() =>
                (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow?.Close());
            return "更新已准备好，关闭轻影后将安装并重新打开应用。";
        }
        finally
        {
            if (!handedOff && Directory.Exists(work)) Directory.Delete(work, true);
        }
    }

    private static Task<string> ReadPlistAsync(string path, string key) =>
        RunAsync("/usr/bin/plutil", "-extract", key, "raw", "-o", "-", path);

    private static ProcessStartInfo StartInfo(string file, params string[] args)
    {
        var info = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }

    private static async Task<string> RunAsync(string file, params string[] args)
    {
        var info = StartInfo(file, args);
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        using var process = Process.Start(info) ?? throw new IOException($"无法运行 {file}");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await Task.WhenAll(output, error, process.WaitForExitAsync()).ConfigureAwait(false);
        if (process.ExitCode != 0) throw new IOException($"{Path.GetFileName(file)}: {error.Result.Trim()}");
        return output.Result.Trim();
    }
}
