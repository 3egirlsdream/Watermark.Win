using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Watermark.Avalonia.Galleries;

internal sealed class AtomicGalleryJson<T>(string path, JsonTypeInfo<T> type, Func<T> initial) where T : class
{
    public async Task<T> ReadAsync()
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return await JsonSerializer.DeserializeAsync(stream, type) ?? throw new InvalidDataException("图库配置为空。");
        }
        catch (FileNotFoundException) { return initial(); }
        catch (DirectoryNotFoundException) { return initial(); }
    }

    public async Task<T> UpdateAsync(Func<T, T> change, Action? beforeReplace = null, Action? rollback = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var writer = await AcquireWriterAsync();
        var result = change(await ReadAsync());
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = File.Create(temp)) await JsonSerializer.SerializeAsync(stream, result, type);
            beforeReplace?.Invoke();
            try { File.Move(temp, path, overwrite: true); }
            catch { rollback?.Invoke(); throw; }
            return result;
        }
        finally { File.Delete(temp); }
    }

    private async Task<FileStream> AcquireWriterAsync()
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None); }
            catch (IOException) when (attempt < 50) { await Task.Delay(40); }
        }
    }
}
