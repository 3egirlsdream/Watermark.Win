using System.Security.Cryptography;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>Shared native import policy keeps existing font bytes immutable.</summary>
public static class NativeFontImport
{
    public static async Task<string> ImportAsync(IWMResourceLibraryService resources, string fileName, Stream content,
        string? fontDirectory = null, CancellationToken token = default)
    {
        var name = Path.GetFileName(fileName);
        if (Path.GetExtension(name).ToLowerInvariant() is not ".ttf" and not ".otf") throw new IOException("字体仅支持 TTF 和 OTF。");
        using var bytes = new MemoryStream();
        var buffer = new byte[81920]; int length;
        while ((length = await content.ReadAsync(buffer, token)) > 0)
        {
            if (bytes.Length + length > 32 * 1024 * 1024) throw new IOException("资源文件不能超过 32 MB。");
            await bytes.WriteAsync(buffer.AsMemory(0, length), token);
        }
        var directory = fontDirectory ?? Global.AppPath.FontFolder;
        var hash = SHA256.HashData(bytes.GetBuffer().AsSpan(0, (int)bytes.Length));
        async Task<bool> SameFile(string candidate)
        {
            var path = Path.Combine(directory, candidate); if (!File.Exists(path)) return false;
            await using var existing = File.OpenRead(path);
            var existingHash = await SHA256.HashDataAsync(existing, token); return hash.SequenceEqual(existingHash);
        }
        if (await SameFile(name)) return name;
        if (File.Exists(Path.Combine(directory, name)))
        {
            // Keep existing templates and cached typefaces attached to their original bytes.
            var stem = Path.GetFileNameWithoutExtension(name);
            name = stem[..Math.Min(80, stem.Length)] + "-" + Convert.ToHexString(hash).ToLowerInvariant() + Path.GetExtension(name);
            if (await SameFile(name)) return name;
        }
        bytes.Position = 0;
        var result = await resources.ImportAsync(WMResourceKind.Font, name, bytes, token);
        if (!result.Succeeded) throw new IOException(result.Message);
        return name;
    }
}
