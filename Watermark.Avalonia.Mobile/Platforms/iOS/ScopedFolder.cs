using Foundation;

namespace Watermark.Avalonia.Mobile;

internal sealed record ScopedFolder(string DisplayName, byte[] Bookmark)
{
    public static ScopedFolder FromUrl(NSUrl url)
    {
        var started = url.StartAccessingSecurityScopedResource();
        try
        {
            if (!started && (url.Path is not { } path || !IOSGalleryStorageService.IsPrivatePath(path)))
                throw new UnauthorizedAccessException("系统未授予所选目录的访问权限。");
            using var data = url.CreateBookmarkData(NSUrlBookmarkCreationOptions.MinimalBookmark, null, null, out var error);
            if (error is not null) throw new NSErrorException(error);
            if (data is null) throw new IOException("无法保存所选目录的访问权限。");
            return new(url.LastPathComponent ?? "文件夹", data.ToArray());
        }
        finally { if (started) url.StopAccessingSecurityScopedResource(); }
    }

    public Access Open() => Open(Bookmark);

    public static Access Open(byte[] bookmark)
    {
        using var data = NSData.FromArray(bookmark);
        var url = NSUrl.FromBookmarkData(data, NSUrlBookmarkResolutionOptions.WithoutUI, null, out _, out var error);
        if (error is not null) throw new NSErrorException(error);
        if (url is null) throw new IOException("所选目录暂时不可访问。");
        var started = url.StartAccessingSecurityScopedResource();
        if (!started && (url.Path is not { } path || !IOSGalleryStorageService.IsPrivatePath(path)))
        {
            url.Dispose();
            throw new UnauthorizedAccessException("所选目录暂时不可访问。");
        }
        return new Access(url, started);
    }

    internal sealed class Access(NSUrl url, bool started) : IDisposable
    {
        private NSUrl? active = url;
        public NSUrl Url => active ?? throw new ObjectDisposedException(nameof(Access));

        public void Dispose()
        {
            var owned = Interlocked.Exchange(ref active, null);
            if (owned is null) return;
            if (started) owned.StopAccessingSecurityScopedResource();
            owned.Dispose();
        }
    }
}
