using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed class NativeExternalActions(Window owner) : IWMExternalActionService
{
    public Task OpenUrlAsync(string url) => NativeDialogs.OpenUrlAsync(url);
    public async Task CopyTextAsync(string text) => await Dispatcher.UIThread.InvokeAsync(async () =>
    {
        if (owner.Clipboard is null) throw new InvalidOperationException("当前窗口无法访问剪贴板。");
        await owner.Clipboard.SetTextAsync(text);
    });
    public async Task<string?> PickFolderAsync() => await Dispatcher.UIThread.InvokeAsync(async () =>
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "选择文件夹" });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    });
    public string? ResolveContainingFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { var full = Path.GetFullPath(path); var directory = Directory.Exists(full) ? full : Path.GetDirectoryName(full); return Directory.Exists(directory) ? directory : null; }
        catch { return null; }
    }
    public Task<bool> RevealFolderAsync(string path)
    {
        var folder = ResolveContainingFolder(path); if (folder is null) return Task.FromResult(false);
        if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = true });
        else if (OperatingSystem.IsMacOS()) Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { folder }, UseShellExecute = false });
        else Process.Start(new ProcessStartInfo("xdg-open") { ArgumentList = { folder }, UseShellExecute = false });
        return Task.FromResult(true);
    }
}
