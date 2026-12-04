using Avalonia.Controls;
using Watermark.MobileUI.Platform;

namespace Watermark.MobileUI.Gallery;

internal sealed class GalleryStudioRouter(Func<MobileGalleryShell> shell,
    Func<MobileStudioLaunchContext, CancellationToken, Task>? export = null,
    IReadOnlyDictionary<MobileStudioFeature, Func<MobileStudioLaunchContext, CancellationToken, Task<Control>>>? factories = null)
    : IMobileStudioRouter
{
    public async Task LaunchFeatureAsync(MobileStudioFeature feature, MobileStudioLaunchContext context, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (context.IsExternalOffline || context.Entries.Count == 0) return;
        if (feature == MobileStudioFeature.StarTrail && context.Entries.Count < 2)
        {
            shell().ShowToast("星轨合成至少需要 2 张照片", true);
            return;
        }
        if (factories?.TryGetValue(feature, out var factory) == true)
        {
            var page = await factory(context, ct);
            if (ct.IsCancellationRequested)
            {
                if (page is IDisposable disposable) disposable.Dispose();
                if (page is IMobileAsyncPage asyncPage) await asyncPage.PendingDisposal;
                ct.ThrowIfCancellationRequested();
            }
            shell().PushPage(page);
            return;
        }
        var label = feature switch
        {
            MobileStudioFeature.Watermark => "加水印",
            MobileStudioFeature.Collage => "拼图",
            MobileStudioFeature.ColorGrade => "调色",
            _ => "星轨合成"
        };
        shell().ShowToast($"{label}工坊将在后续版本开放");
    }

    public Task LaunchDirectExportAsync(MobileStudioLaunchContext context, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (context.IsExternalOffline || context.Entries.Count == 0) return Task.CompletedTask;
        if (export is not null) return export(context, ct);
        shell().ShowToast("导出服务暂不可用", true);
        return Task.CompletedTask;
    }

    public Task LaunchCompareAsync(MobilePhotoEntry left, MobilePhotoEntry right, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        shell().OpenCompare(left, right);
        return Task.CompletedTask;
    }

    public Task LaunchExternalCopyAsync(MobileStudioLaunchContext context, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return shell().CopyFromDrawerAsync(context);
    }

    public Task LaunchExifDetailsAsync(MobilePhotoEntry entry, CancellationToken ct = default) => shell().OpenExifDetailsAsync(entry, ct);
    public Task LaunchRatingAndTagsAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct = default) => shell().EditNotesAsync(entries, ct);
    public Task RemoveFromGalleryAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct = default) => shell().RemoveEntriesAsync(entries, ct);
    public Task DeleteOriginalsAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct = default) => shell().DeleteEntriesAsync(entries, ct);
}
