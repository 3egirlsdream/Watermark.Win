using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>Private provider/share staging. The original file and another request's directory never belong to this lease.</summary>
public sealed class MobileTemporaryFile : IAsyncDisposable
{
    private readonly string directory;
    private bool disposed;
    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    private MobileTemporaryFile(string root, string name)
    {
        name = System.IO.Path.GetFileName(name);
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..") throw new ArgumentException("临时文件缺少有效名称。", nameof(name));
        directory = System.IO.Path.Combine(System.IO.Path.GetFullPath(root), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory); Path = System.IO.Path.Combine(directory, name);
    }
    public static MobileTemporaryFile Create(string root, string name) => new(root, name);
    public IWMPhotoImportSource AsPhotoSource(string? mimeType = null) => new WMPhotoImportSource(Name,
        token => { token.ThrowIfCancellationRequested(); ObjectDisposedException.ThrowIf(disposed, this); return Task.FromResult<Stream>(File.OpenRead(Path)); }, mimeType, DisposeAsync);
    public ValueTask DisposeAsync()
    {
        if (disposed) return ValueTask.CompletedTask; disposed = true;
        try { Directory.Delete(directory, recursive: true); } catch (DirectoryNotFoundException) { } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return ValueTask.CompletedTask;
    }
}
