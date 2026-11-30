using System.Text.Json;
using System.Text.Json.Serialization;
using Newtonsoft.Json.Linq;
using Watermark.Shared.Models;

namespace Watermark.Editor;

/// <summary>Loads a local document with the same resource paths for the editor and library previews.</summary>
public static class WMTemplateDocument
{
    internal const string DefaultPhotoFileName = "default.jpg";
    internal const string DefaultPhotoExifFileName = "default.exif.json";

    public static async Task<WMCanvas> LoadAsync(string configPath, CancellationToken token = default)
    {
        var json = await File.ReadAllTextAsync(configPath, token).ConfigureAwait(false);
        var parsed = JObject.Parse(json);
        var id = parsed.GetValue("ID", StringComparison.OrdinalIgnoreCase)?.Value<string>();
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("模板配置缺少 ID。");
        var canvas = Global.ReadConfig(json);
        if (canvas.ID != id) throw new InvalidDataException("模板配置无法读取，请检查图层结构。");
        var directory = Path.GetDirectoryName(Path.GetFullPath(configPath))!;
        ResolveResourcePaths(canvas, directory);
        var primary = Path.Combine(directory, DefaultPhotoFileName);
        if (File.Exists(primary))
        {
            canvas.Path = primary;
            var exifPath = Path.Combine(directory, DefaultPhotoExifFileName);
            if (File.Exists(exifPath))
            {
                await using var exifStream = File.OpenRead(exifPath);
                canvas.Exif[canvas.ID] = await JsonSerializer.DeserializeAsync(
                    exifStream, WMTemplatePhotoJsonContext.Default.DictionaryStringString, token).ConfigureAwait(false) ?? [];
            }
        }
        return canvas;
    }

    public static void ResolveResourcePaths(WMCanvas canvas, string directory)
    {
        foreach (var control in Global.EnumerateControls(canvas))
        {
            if (control is WMLogo logo && !string.IsNullOrWhiteSpace(logo.Path))
            {
                var resolved = Resolve(logo.Path);
                // An unpackaged logo can intentionally refer to the shared brand library.
                // Preserve that relative key when the document does not own the resource.
                if (File.Exists(resolved)) logo.Path = resolved;
            }
            if (control is WMContainer container && !string.IsNullOrWhiteSpace(container.Path)) container.Path = Resolve(container.Path);
        }
        foreach (var font in WMTemplateFontReferences.Enumerate(canvas))
        {
            var path = font.Read();
            if (!string.IsNullOrWhiteSpace(path) && !Path.IsPathRooted(path))
            { var resolved = Resolve(path); if (File.Exists(resolved)) font.Write(resolved); }
        }

        string Resolve(string path)
        {
            if (Path.IsPathRooted(path)) return path;
            var portable = path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            var resolved = Path.GetFullPath(Path.Combine(directory, portable));
            var relative = Path.GetRelativePath(directory, resolved);
            if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(relative))
                throw new InvalidDataException("模板资源不能位于模板目录之外。");
            return resolved;
        }
    }
}

[JsonSerializable(typeof(Dictionary<string, string>))]
internal partial class WMTemplatePhotoJsonContext : JsonSerializerContext
{
}
