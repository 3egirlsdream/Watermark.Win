using System.Diagnostics;
using System.Globalization;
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
    private const string ReleaseRoot = "https://cdn.thankful.top/releases/macos/Litograph-";
    private const string DiskImageMessage = "已下载并打开轻影磁盘映像，请把轻影拖到「应用程序」完成更新。";
    private const string Requirement = "identifier \"com.top.thankful.watermark.andorid\" and anchor apple generic " +
        "and certificate 1[field.1.2.840.113635.100.6.2.6] exists " +
        "and certificate leaf[field.1.2.840.113635.100.6.1.13] exists and certificate leaf[subject.OU] = AXBYDPHN88";

    internal static async Task<string> InstallAsync(string url, string version, Action<long, long> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var bundle = new DirectoryInfo(AppContext.BaseDirectory);
        while (bundle != null && !bundle.Name.EndsWith(".app", StringComparison.Ordinal))
            bundle = bundle.Parent;
        if (bundle?.Parent == null)
            throw new InvalidOperationException("请从已安装的轻影应用中更新。");
        var files = ResolveFiles(url, version, RuntimeInformation.ProcessArchitecture);

        // A bundle installed by the old PKG belongs to root, and macOS refuses to move
        // root-owned entries out of /Applications from the logged-in user. Open the matching
        // disk image instead so Finder can replace it with administrator approval.
        if (!await CanReplaceBundleAsync(bundle, token).ConfigureAwait(false))
        {
            await OpenDiskImageAsync(files.DiskImage, progress, token).ConfigureAwait(false);
            return DiskImageMessage;
        }

        var work = Path.Combine(bundle.Parent.FullName, $".Litograph-update-{Guid.NewGuid():N}");
        // A standard user may not be able to replace applications installed by an administrator.
        try { Directory.CreateDirectory(work, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        catch (UnauthorizedAccessException)
        {
            await OpenDiskImageAsync(files.DiskImage, progress, token).ConfigureAwait(false);
            return DiskImageMessage;
        }

        var handedOff = false;
        try
        {
            var archive = Path.Combine(work, "update.zip");
            await DesktopUpdateDownload.DownloadAsync(Http, files.Archive, archive, progress, token).ConfigureAwait(false);

            // The release ZIP contains regular files and directories only. .NET confines
            // extraction to this directory and restores the Unix permissions from the archive.
            await ZipFile.ExtractToDirectoryAsync(archive, work, token).ConfigureAwait(false);
            File.Delete(archive);
            var staged = Path.Combine(work, "Litograph.app");
            var plist = Path.Combine(staged, "Contents", "Info.plist");
            await RunAsync("/usr/bin/codesign", token, "--verify", "--deep", "--strict", "--all-architectures", "-R", "=" + Requirement, staged)
                .ConfigureAwait(false);
            if (await ReadPlistAsync(plist, "CFBundleIdentifier", token).ConfigureAwait(false) != BundleId ||
                await ReadPlistAsync(plist, "CFBundleExecutable", token).ConfigureAwait(false) != "Litograph" ||
                await ReadPlistAsync(plist, "CFBundleShortVersionString", token).ConfigureAwait(false) != version)
                throw new InvalidDataException("更新包的应用标识、主程序或版本与当前更新不符。");
            var architecture = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x86_64";
            await RunAsync("/usr/bin/lipo", token, Path.Combine(staged, "Contents/MacOS/Litograph"), "-verify_arch", architecture)
                .ConfigureAwait(false);

            // The released bundle is notarized and assessed in CI. Its first launch on this
            // Mac goes through Launch Services after the rollback-capable bundle replacement.
            var helper = Path.Combine(bundle.FullName, "Contents/Resources/apply-update.sh");
            var previous = await ReadPlistAsync(Path.Combine(bundle.FullName, "Contents/Info.plist"), "CFBundleShortVersionString", token)
                .ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                token.ThrowIfCancellationRequested();
                using var handoff = Process.Start(StartInfo("/bin/bash", helper, Environment.ProcessId.ToString(),
                    bundle.FullName, work, previous)) ?? throw new IOException("无法启动更新程序。");
                handedOff = true;
                Dispatcher.UIThread.Post(() =>
                    (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow?.Close());
            }).GetTask().ConfigureAwait(false);
            return "更新已准备好，关闭轻影后将安装并重新打开应用。";
        }
        finally
        {
            if (!handedOff && Directory.Exists(work)) Directory.Delete(work, true);
        }
    }

    /// <summary>
    /// The macOS release publishes the same version for both architectures. The update
    /// feed points at the Apple silicon ZIP; Intel (including Rosetta) clients pick the
    /// matching files by their process architecture.
    /// </summary>
    internal static (string Archive, string DiskImage) ResolveFiles(string url, string version, Architecture architecture)
    {
        if (!Version.TryParse(version, out _))
            throw new InvalidOperationException("更新服务返回了无效的版本信息。");
        var prefix = ReleaseRoot + version;
        var armArchive = prefix + "-macos.zip";
        var intelArchive = prefix + "-macos-intel.zip";
        // 2.0.15 and older clients only accept the original universal ZIP name.
        var legacyArchive = prefix + ".zip";
        if (url != legacyArchive && url != armArchive && url != intelArchive)
            throw new InvalidOperationException("更新地址与轻影侧载包或版本不匹配。");
        return architecture == Architecture.Arm64
            ? (armArchive, prefix + "-macos.dmg")
            : (intelArchive, prefix + "-macos-intel.dmg");
    }

    /// <summary>
    /// A bundle installed by the old PKG belongs to root, and macOS refuses to move
    /// root-owned entries out of /Applications, so only user-owned bundles can be swapped
    /// in place. Everyone else finishes the update through the signed disk image.
    /// </summary>
    private static async Task OpenDiskImageAsync(string url, Action<long, long> progress, CancellationToken token)
    {
        var directory = Path.Combine(NativeApplicationPaths.DataRoot, "Cache", "updates");
        Directory.CreateDirectory(directory);
        var image = Path.Combine(directory, Path.GetFileName(new Uri(url).AbsolutePath));
        var partial = image + ".part";
        try
        {
            await DesktopUpdateDownload.DownloadAsync(Http, url, partial, progress, token).ConfigureAwait(false);
            await RunAsync("/usr/bin/codesign", token, "--verify", "--strict", partial).ConfigureAwait(false);
            await RunAsync("/usr/sbin/spctl", token, "--assess", "--type", "open", "--context", "context:primary-signature", partial)
                .ConfigureAwait(false);
            File.Move(partial, image, true);
            await RunAsync("/usr/bin/open", token, image).ConfigureAwait(false);
        }
        finally
        {
            if (File.Exists(partial)) File.Delete(partial);
        }
    }

    /// <summary>
    /// A bundle installed by the old PKG belongs to root, and macOS refuses to move root-owned
    /// entries out of /Applications, so only user-owned bundles can be swapped in place.
    /// </summary>
    internal static async Task<bool> CanReplaceBundleAsync(DirectoryInfo bundle, CancellationToken token)
    {
        var owner = await RunAsync("/usr/bin/stat", token, "-f", "%u", bundle.FullName).ConfigureAwait(false);
        return uint.TryParse(owner, NumberStyles.None, CultureInfo.InvariantCulture, out var uid) && uid == GetUserId();
    }

    private static Task<string> ReadPlistAsync(string path, string key, CancellationToken token) =>
        RunAsync("/usr/bin/plutil", token, "-extract", key, "raw", "-o", "-", path);

    private static ProcessStartInfo StartInfo(string file, params string[] args)
    {
        var info = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }

    private static async Task<string> RunAsync(string file, CancellationToken token, params string[] args)
    {
        token.ThrowIfCancellationRequested();
        var info = StartInfo(file, args);
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        using var process = Process.Start(info) ?? throw new IOException($"无法运行 {file}");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) when (process.HasExited) { }
            await process.WaitForExitAsync().ConfigureAwait(false);
            await Task.WhenAll((Task)output, error).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }
        await Task.WhenAll(output, error).ConfigureAwait(false);
        if (process.ExitCode != 0) throw new IOException($"{Path.GetFileName(file)}: {error.Result.Trim()}");
        return output.Result.Trim();
    }

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "getuid")]
    private static extern uint GetUserId();
}
