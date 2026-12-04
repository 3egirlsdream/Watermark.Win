using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Watermark.MobileUI.Serialization;

public sealed class MobileAtomicJsonStore<T>(string path, JsonTypeInfo<T> type, Func<T> initial) where T : class
{
    private readonly string path = Path.GetFullPath(path);

    public async Task<T> ReadAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
            return await JsonSerializer.DeserializeAsync(stream, type, ct).ConfigureAwait(false)
                ?? throw new InvalidDataException("移动端配置为空。");
        }
        catch (FileNotFoundException) { return initial(); }
        catch (DirectoryNotFoundException) { return initial(); }
    }

    public async Task WriteAsync(T value, CancellationToken ct = default)
    {
        using var writer = await AcquireWriterAsync(ct).ConfigureAwait(false);
        await ReplaceAsync(value, ct).ConfigureAwait(false);
    }

    public async Task<T> UpdateAsync(Func<T, T> change, CancellationToken ct = default)
    {
        using var writer = await AcquireWriterAsync(ct).ConfigureAwait(false);
        var result = change(await ReadAsync(ct).ConfigureAwait(false));
        await ReplaceAsync(result, ct).ConfigureAwait(false);
        return result;
    }

    private async Task ReplaceAsync(T value, CancellationToken ct)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(stream, value, type, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    private async Task<FileStream> AcquireWriterAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        for (var attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try { return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None); }
            catch (IOException) when (attempt < 50) { await Task.Delay(40, ct).ConfigureAwait(false); }
        }
    }
}
