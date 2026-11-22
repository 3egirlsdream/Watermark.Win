using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>One selected storage item. The import operation owns both it and its opened stream.</summary>
public sealed class NativeResourceImportFile(string name, Func<CancellationToken, Task<Stream>> openRead, Action? release = null) : IDisposable
{
    private int disposed;
    public string Name { get; } = name;
    public Task<Stream> OpenReadAsync(CancellationToken token)
    { ObjectDisposedException.ThrowIf(disposed != 0, this); token.ThrowIfCancellationRequested(); return openRead(token); }
    public void Dispose() { if (Interlocked.Exchange(ref disposed, 1) == 0) release?.Invoke(); }
}

public static class NativeResourceImport
{
    public const int MaximumBytes = 32 * 1024 * 1024;
    public static async Task<MemoryStream> ReadAsync(Stream source, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (source.CanSeek && source.Length - source.Position > MaximumBytes) throw new IOException("资源文件不能超过 32 MB。");
        var bytes = new MemoryStream();
        try
        {
            var buffer = new byte[81920]; int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, MaximumBytes - bytes.Length + 1)), token)) > 0)
            {
                token.ThrowIfCancellationRequested();
                if (bytes.Length + read > MaximumBytes) throw new IOException("资源文件不能超过 32 MB。");
                await bytes.WriteAsync(buffer.AsMemory(0, read), token);
            }
            token.ThrowIfCancellationRequested(); bytes.Position = 0; return bytes;
        }
        catch { bytes.Dispose(); throw; }
    }
    public static async Task<NativeResourceImportFile?> PickAsync(TopLevel owner, WMResourceKind kind, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var files = await Dispatcher.UIThread.InvokeAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            return owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = kind == WMResourceKind.Logo ? "导入图标" : "导入字体", AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(kind == WMResourceKind.Logo ? "PNG / JPEG" : "TTF / OTF")
                { Patterns = kind == WMResourceKind.Logo ? ["*.png", "*.jpg", "*.jpeg"] : ["*.ttf", "*.otf"], MimeTypes = kind == WMResourceKind.Logo ? ["image/png", "image/jpeg"] : ["font/ttf", "font/otf"] }]
            });
        });
        var selected = files.FirstOrDefault();
        foreach (var extra in files.Skip(1)) extra.Dispose();
        if (token.IsCancellationRequested) { selected?.Dispose(); token.ThrowIfCancellationRequested(); }
        return selected is null ? null : new(selected.Name, async cancellation =>
        {
            cancellation.ThrowIfCancellationRequested(); var stream = await selected.OpenReadAsync();
            if (cancellation.IsCancellationRequested) { await stream.DisposeAsync(); cancellation.ThrowIfCancellationRequested(); }
            return stream;
        }, selected.Dispose);
    }
}
