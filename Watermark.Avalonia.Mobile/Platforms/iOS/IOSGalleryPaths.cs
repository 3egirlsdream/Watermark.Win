using Watermark.MobileUI.Gallery;

namespace Watermark.Avalonia.Mobile;

internal static class IOSGalleryPaths
{
    internal static async Task RestoreAfterContainerMoveAsync(string root, CancellationToken ct)
    {
        try
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            await MobileContainerPathRelocator.RestoreAfterContainerMoveAsync(root, documents, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            Console.Error.WriteLine("恢复 iOS 图库路径失败 " + ex.GetType().Name);
        }
    }
}
