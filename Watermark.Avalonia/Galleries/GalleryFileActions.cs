using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.VisualBasic.FileIO;

namespace Watermark.Avalonia.Galleries;

internal static class GalleryFileActions
{
    internal static string RenamedPath(string source, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name != Path.GetFileName(name)
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("请输入有效的文件名。");
        var target = Path.Combine(Path.GetDirectoryName(source)!, name);
        if (!GalleryFileLoader.IsPhoto(target)) throw new ArgumentException("请保留照片文件扩展名。");
        return target;
    }

    public static string Duplicate(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        using var input = File.OpenRead(path);
        for (var number = 1; ; number++)
        {
            var suffix = number == 1 ? " 副本" : $" 副本 {number}";
            var target = Path.Combine(folder, stem + suffix + Path.GetExtension(path));
            FileStream output;
            try { output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException) when (File.Exists(target)) { continue; }
            try
            {
                using (output) input.CopyTo(output);
                return target;
            }
            catch { File.Delete(target); throw; }
        }
    }

    public static void Open(string path) =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();

    public static void Reveal(string path)
    {
        if (OperatingSystem.IsMacOS()) Launch("/usr/bin/open", "-R", path);
        else if (OperatingSystem.IsWindows())
        {
            // Explorer parses /select and the quoted path as one argument.
            Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"")
                { UseShellExecute = false })?.Dispose();
        }
        else Open(Path.GetDirectoryName(path)!);
    }

    public static void Launch(string program, params string[] args)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        Process.Start(start)?.Dispose();
    }

    public static void OpenWith(string path, nint owner)
    {
        if (OperatingSystem.IsMacOS())
        {
            if (ChooseMacApplication(path) != 0) throw new IOException("无法使用所选应用打开照片。");
        }
        else if (OperatingSystem.IsWindows())
        {
            var info = new OpenAsInfo { File = path, Flags = 4 }; // OAIF_EXEC
            var result = SHOpenWithDialog(owner, ref info);
            if (result < 0 && result != unchecked((int)0x800704C7)) Marshal.ThrowExceptionForHR(result);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenAsInfo
    {
        public string File;
        public string? Class;
        public uint Flags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHOpenWithDialog(nint owner, ref OpenAsInfo info);

    [DllImport("libWatermarkMacChrome", EntryPoint = "WMChooseApplication")]
    private static extern int ChooseMacApplication([MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    public static void Trash(string path)
    {
        if (OperatingSystem.IsMacOS())
        {
            if (TrashMacFile(path) != 0) throw new IOException($"无法移到废纸篓：{Path.GetFileName(path)}");
        }
        else if (OperatingSystem.IsWindows())
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
        else throw new PlatformNotSupportedException();
    }

    [DllImport("libWatermarkMacChrome", EntryPoint = "WMTrashFile")]
    private static extern int TrashMacFile([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
}
