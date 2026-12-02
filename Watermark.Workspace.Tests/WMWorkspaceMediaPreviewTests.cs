using SkiaSharp;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMWorkspaceMediaPreviewTests : IDisposable
{
    private readonly string root = Path.Combine(
        Path.GetTempPath(), $"watermark-media-hover-preview-{Guid.NewGuid():N}");

    [Fact]
    public async Task ReadMediaPreviewAsync_WithTemplateOverride_PreviewsWithoutMutatingSessionAndReusesCache()
    {
        var sessionDir = Path.Combine(root, "sessions");
        await using var host = new WMNativeWorkspaceHost(sessionDir, watermarkOnly: true);
        var sessionId = await host.CreateAsync();
        Assert.True(await host.OpenAsync(sessionId));

        var photo1 = WritePhoto("photo1.png", SKColors.ForestGreen);
        var photo2 = WritePhoto("photo2.png", SKColors.DarkOrange);
        await host.Controller.ImportMediaAsync([Source(photo1), Source(photo2)]);
        var state = host.Controller.State;
        Assert.Equal(2, state.Media.Count);
        var secondMediaId = state.Media[1].Id;

        var redTemplate = new WMCanvas
        {
            Name = "红色预览模板",
            LayoutSchemaVersion = 2,
            BackgroundColor = "#D93025FF",
            ImageProperties = new WMImage { Show = true },
            CanvasSizing = new WMCanvasSizing
            {
                Mode = WMCanvasSizingMode.Fixed,
                ReferenceWidth = 400,
                ReferenceHeight = 300
            }
        };
        var edit = WMWorkspaceTemplateEdit.FromCanvas(redTemplate);

        var beforeFirst = host.Metrics.Snapshot();
        var first = await host.Controller.ReadMediaPreviewAsync(
            secondMediaId, state.SessionGeneration, edit, preview => preview);
        Assert.NotNull(first);
        Assert.False(first!.CacheHit);
        Assert.True(File.Exists(first.FilePath));
        Assert.Null(host.Controller.GetMediaTemplateId(secondMediaId));
        Assert.False(host.Controller.State.HasTransientEdits);
        Assert.Equal(state.CurrentMediaId, host.Controller.State.CurrentMediaId);

        var afterFirst = host.Metrics.Snapshot();
        Assert.Equal(beforeFirst.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode) + 1,
            afterFirst.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));

        var second = await host.Controller.ReadMediaPreviewAsync(
            secondMediaId, state.SessionGeneration, edit, preview => preview);
        Assert.NotNull(second);
        Assert.True(second!.CacheHit);
        Assert.Equal(first.Fingerprint, second.Fingerprint);
        Assert.Equal(first.FilePath, second.FilePath);
        Assert.Equal(afterFirst.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode),
            host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
        Assert.Equal(afterFirst.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode),
            host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));
    }

    [Fact]
    public async Task GalleryHoverReusesCandidateWithoutPublishingAndEditorAdoptsTheSameSource()
    {
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"), watermarkOnly: true);
        var session = await host.CreateAsync();
        var generation = host.Controller.SessionGeneration;
        var path = WritePhoto("图库照片.png", SKColors.ForestGreen);
        var edit = WMWorkspaceTemplateEdit.FromCanvas(new WMCanvas
        {
            Name = "图库水印", LayoutSchemaVersion = 2,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary }
        });
        var first = await host.GalleryPhotos.ReadAsync(path, generation, edit, p => p, default);
        Assert.NotNull(first);
        var before = host.Metrics.Snapshot();
        var second = await host.GalleryPhotos.ReadAsync(path, generation, edit, p => p, default);
        Assert.Equal(first!.Fingerprint, second!.Fingerprint);
        Assert.True(second.CacheHit);
        Assert.Empty(host.Controller.State.Media);
        Assert.Null(host.Controller.State.CurrentMediaId);
        Assert.Equal(before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode),
            host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
        Assert.Equal(before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode),
            host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));
        var staged = Assert.Single(Directory.GetFiles(Path.Combine(host.Sessions.GetSessionDirectory(session), "sources")));
        await host.GalleryPhotos.ImportAsync([path], generation);
        var media = Assert.Single(host.Controller.State.Media);
        Assert.Equal(staged, media.Artifact.FilePath);
        var committed = await host.Controller.ReadMediaPreviewAsync(media.Id, generation, edit, p => p);
        Assert.Equal(first.Fingerprint, committed!.Fingerprint);
        Assert.True(committed.CacheHit);
    }

    private string WritePhoto(string name, SKColor color)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, name);
        using var bitmap = new SKBitmap(240, 80);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static IWMPhotoImportSource Source(string path) =>
        new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path)));

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
}
