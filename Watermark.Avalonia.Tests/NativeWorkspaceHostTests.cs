using MetadataExtractor;
using Directory = System.IO.Directory;
using SkiaSharp;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeWorkspaceHostTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-native-workspace-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CropDraft_DoesNotRenderUntilApplied_AndExportsThroughTheCanonicalTransform()
    {
        Directory.CreateDirectory(root);
        var photo = Path.Combine(root, "crop.png");
        using (var bitmap = new SKBitmap(1200, 800))
        {
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Coral);
            using var paint = new SKPaint { Color = SKColors.RoyalBlue };
            canvas.DrawRect(600, 0, 600, 800, paint);
            using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(photo, data.ToArray());
        }
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"));
        await host.CreateAsync(); await host.Controller.ImportMediaAsync([Source(photo)]);
        var originalState = host.Controller.State;
        var before = host.Metrics.Snapshot();
        await host.Controller.BeginCropEditAsync();
        for (var i = 0; i < 100; i++)
            await host.Controller.UpdateCropDraftAsync(new WMCropSettings { VisibleWidth = .5 + i * .001, VisibleHeight = .5, AspectPreset = WMCropAspectPreset.Free });
        Assert.Equal(originalState.History.Count, host.Controller.State.History.Count);
        Assert.Equal(originalState.PreviewUrl, host.Controller.State.PreviewUrl);
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(Count(before, stage), Count(host.Metrics.Snapshot(), stage));
        await host.Controller.DiscardTransientEditsAsync();
        Assert.False(host.Controller.State.HasTransientEdits);
        Assert.Equal(originalState.History.Count, host.Controller.State.History.Count);
        await host.Controller.BeginCropEditAsync();
        var crop = WMCropPlanner.Normalize(new WMCropSettings { QuarterTurns = 1, FlipHorizontal = true,
            StraightenDegrees = 12, VisibleWidth = .6, VisibleHeight = .6, AspectPreset = WMCropAspectPreset.Free }, 1200, 800);
        await host.Controller.UpdateCropDraftAsync(crop); await host.Controller.CommitCropDraftAsync();
        Assert.False(host.Controller.State.HasTransientEdits);
        Assert.Equal(originalState.History.Count + 1, host.Controller.State.History.Count);
        var id = Assert.Single(host.Controller.State.Media).Id;
        var request = new WMExportRequest([id], WMExportFormat.Jpeg8, null, 100, WMExportDestinationKind.SystemPicker)
            { DestinationDirectory = Path.Combine(root, "exports") };
        var exportBefore = host.Metrics.Snapshot();
        var result = await host.Controller.ExportAsync(request);
        Assert.True(result.IsSuccess);
        using var decodedSource = SKBitmap.Decode(photo);
        using var expected = WMCropProcessor.Apply(decodedSource, crop);
        using var actual = SKBitmap.Decode(Assert.Single(result.Items).DestinationHandle!);
        Assert.Equal(expected.Width, actual.Width); Assert.Equal(expected.Height, actual.Height);
        foreach (var x in new[] { actual.Width / 4, actual.Width * 3 / 4 })
        foreach (var y in new[] { actual.Height / 4, actual.Height * 3 / 4 })
        {
            var a = actual.GetPixel(x, y); var b = expected.GetPixel(x, y);
            Assert.InRange(Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue), 0, 12);
        }
        var exportAfter = host.Metrics.Snapshot();
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(1, Count(exportAfter, stage) - Count(exportBefore, stage));
        Assert.True((await host.Controller.ExportAsync(request)).IsSuccess);
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(Count(exportAfter, stage), Count(host.Metrics.Snapshot(), stage));
        await host.Controller.UndoAsync();
        Assert.Equal(WMCropSettings.Identity, host.Controller.State.CropTool.Committed);
        await host.Controller.RedoAsync();
        Assert.Equal(crop, host.Controller.State.CropTool.Committed);
    }

    [Fact]
    public async Task ReopenSavedWorkspace_RestoresSourcesTemplateSelectionAndHistory()
    {
        Directory.CreateDirectory(root);
        var photo = WritePhoto("saved.png", SKColors.Coral, 480, 240);
        var sessions = Path.Combine(root, "sessions");
        string id;
        string mediaId;
        var template = Template();
        await using (var first = new WMNativeWorkspaceHost(sessions))
        {
            id = await first.CreateAsync();
            await first.Controller.ImportMediaAsync([Source(photo)]);
            mediaId = Assert.Single(first.Controller.State.Media).Id;
            await first.Controller.CommitTemplateAsync(new(template.ID, Global.CanvasSerialize(template)), WMApplyScope.Selected);
        }
        File.Delete(photo); // Recovery must use the staged source rather than the original import path.
        await using var reopened = new WMNativeWorkspaceHost(sessions);
        var recent = await reopened.Sessions.ListRecentAsync();
        Assert.Contains(recent, session => session.Id == id && session.Media.Count == 1);
        Assert.True(await reopened.OpenAsync(id));
        var state = reopened.Controller.State;
        Assert.Equal(mediaId, Assert.Single(state.Media).Id);
        Assert.Equal(mediaId, state.CurrentMediaId);
        Assert.True(state.Media[0].IsSelected);
        Assert.Equal(template.ID, state.TemplateId);
        Assert.NotNull(state.PreviewUrl);
        Assert.NotNull(reopened.Controller.GetMediaPreviewUrl(mediaId));
        Assert.True(state.CanUndo);
        await reopened.Controller.UndoAsync();
        Assert.Null(reopened.Controller.State.TemplateId);
        await reopened.Controller.RedoAsync();
        Assert.Equal(template.ID, reopened.Controller.State.TemplateId);
        var blank = await reopened.CreateAsync();
        Assert.NotEqual(id, blank);
        Assert.Empty(reopened.Controller.State.Media);
        Assert.True(await reopened.OpenAsync(id));
        Assert.Single(reopened.Controller.State.Media);
    }

    [Fact]
    public async Task CanceledExportSink_DoesNotPublishAPartialDestination()
    {
        Directory.CreateDirectory(root);
        var photo = WritePhoto("source.png", SKColors.Red, 20, 20);
        var output = Path.Combine(root, "exports"); Directory.CreateDirectory(output);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new WMLocalExportSink().SaveAsync(
            photo, "output.jpg", WMExportFormat.Jpeg8, WMExportDestinationKind.SystemPicker, output, cancelled.Token));
        Assert.Empty(Directory.EnumerateFiles(output));
        Assert.True(File.Exists(photo));
    }

    [Fact]
    public async Task NativeTiffExport_UsesNativeEncoderWhenAvailable()
    {
        Directory.CreateDirectory(root);
        var photo = WritePhoto("source.png", SKColors.Blue, 200, 100);
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"));
        var capability = host.Capabilities.Probe(WMImagingFeature.Tiff16);
        if (!capability.IsAvailable) { Assert.False(string.IsNullOrWhiteSpace(capability.UnavailableReason)); return; }
        await host.CreateAsync();
        await host.Controller.ImportMediaAsync([Source(photo)]);
        var result = await host.Controller.ExportAsync(new WMExportRequest(
            [host.Controller.State.Media[0].Id], WMExportFormat.Tiff16, null, 100, WMExportDestinationKind.SystemPicker)
            { DestinationDirectory = Path.Combine(root, "exports") });
        Assert.True(result.IsSuccess, string.Join(";", result.Items.Select(item => item.ErrorMessage)));
        var metadata = MetadataExtractor.ImageMetadataReader.ReadMetadata(Assert.Single(result.Items).DestinationHandle!);
        var imageDirectory = Assert.Single(metadata.OfType<MetadataExtractor.Formats.Exif.ExifIfd0Directory>());
        var depths = imageDirectory.GetInt32Array(MetadataExtractor.Formats.Exif.ExifDirectoryBase.TagBitsPerSample);
        Assert.NotNull(depths); Assert.All(depths, depth => Assert.Equal(16, depth));
    }

    [Fact]
    public async Task TemplateSnapshot_CopiesFragmentFontsAndKeepsThemImmutable()
    {
        var sourceDirectory = Path.Combine(root, "session", "sources");
        Directory.CreateDirectory(sourceDirectory);
        var photo = Path.Combine(sourceDirectory, "photo.png");
        await File.WriteAllBytesAsync(photo, [1]);
        var font = Path.Combine(root, "font.ttf");
        byte[] original = [0, 1, 2, 3];
        await File.WriteAllBytesAsync(font, original);
        var template = Template();
        template.Children.Add(new WMText { ID = "TEXT", FontFamily = font,
            Style = new WMStyle { Position = WMPosition.Absolute },
            Exifs = [new WMExifConfigInfo { Prefix = "Hello", PrefixStyle = new WMFontStyle { Enabled = true, FontFamily = font } }] });
        var session = new WMWorkspaceSession { Id = "session", Media = [new WMWorkspaceMedia
        { Id = "media", DisplayName = "photo.png", OriginalReference = photo, Artifact = new WMImageArtifact { Id = "artifact", FilePath = photo } }] };
        var snapshot = await new WMTemplateSnapshotService().CreateAsync(session, template.ID, template);
        await File.WriteAllBytesAsync(font, [9, 8, 7]);
        var loaded = Global.ReadConfig(snapshot);
        var fonts = Watermark.Editor.WMTemplateFontReferences.Enumerate(loaded).Select(reference => reference.Read())
            .Where(path => !string.IsNullOrEmpty(path)).ToArray();
        Assert.Equal(2, fonts.Length);
        Assert.Single(fonts.Distinct());
        foreach (var path in fonts) Assert.Equal(original, await File.ReadAllBytesAsync(path!));
        Assert.Equal(font, Assert.IsType<WMText>(template.Children[1]).FontFamily);
    }

    [Fact]
    public async Task ImportTemplateExport_PreservesFullResolutionAndReusesCachedExport()
    {
        Directory.CreateDirectory(root);
        var red = WritePhoto("red.png", new SKColor(200, 30, 30), 1800, 900);
        var blue = WritePhoto("blue.png", new SKColor(30, 30, 200), 1800, 900);
        var original = await File.ReadAllBytesAsync(red);
        var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"));
        try
        {
            var id = await host.CreateAsync();
            await host.Controller.ImportMediaAsync([Source(red), Source(blue)]);
            Assert.Equal(2, host.Controller.State.Media.Count);
            Assert.All(host.Controller.State.Media, media =>
            {
                Assert.NotEqual(media.OriginalReference, media.Artifact.FilePath);
                Assert.True(File.Exists(media.Artifact.PreviewPath));
            });
            var template = Template();
            await host.Controller.CommitTemplateAsync(new(template.ID, Global.CanvasSerialize(template)), WMApplyScope.Selected);
            var state = host.Controller.State;
            Assert.NotNull(state.PreviewUrl);
            Assert.StartsWith("wm-native:", state.PreviewUrl);
            Assert.True(host.Surfaces.TryGet(state.PreviewUrl, out var previewBytes));
            using (var preview = SKBitmap.Decode(previewBytes.ToArray())) Assert.True(preview.Width < 1800);
            var ids = state.Media.Select(media => media.Id).ToArray();
            var request = new WMExportRequest(ids, WMExportFormat.Jpeg8, null, 100, WMExportDestinationKind.SystemPicker)
                { DestinationDirectory = Path.Combine(root, "exports") };
            var before = host.Metrics.Snapshot();
            var exported = await host.Controller.ExportAsync(request);
            Assert.True(exported.IsSuccess, string.Join(";", exported.Items.Select(item => item.ErrorMessage)));
            Assert.Equal(2, exported.Items.Count);
            foreach (var item in exported.Items)
            {
                using var bitmap = SKBitmap.Decode(item.DestinationHandle!);
                Assert.Equal(1800, bitmap.Width);
                Assert.Equal(990, bitmap.Height);
                var bytes = await File.ReadAllBytesAsync(item.DestinationHandle!);
                Assert.True(bytes.AsSpan().IndexOf("ICC_PROFILE\0"u8) >= 0);
            }
            var after = host.Metrics.Snapshot();
            Assert.Equal(2, Count(after, WMWorkspaceMetricStage.Decode) - Count(before, WMWorkspaceMetricStage.Decode));
            Assert.Equal(2, Count(after, WMWorkspaceMetricStage.Replay) - Count(before, WMWorkspaceMetricStage.Replay));
            Assert.Equal(2, Count(after, WMWorkspaceMetricStage.Encode) - Count(before, WMWorkspaceMetricStage.Encode));
            Assert.Equal(0, Count(after, WMWorkspaceMetricStage.Scale) - Count(before, WMWorkspaceMetricStage.Scale));
            var repeat = await host.Controller.ExportAsync(request);
            Assert.True(repeat.IsSuccess);
            var repeated = host.Metrics.Snapshot();
            foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
                Assert.Equal(Count(after, stage), Count(repeated, stage));
            Assert.NotEqual(exported.Items[0].DestinationHandle, repeat.Items[0].DestinationHandle);
            Assert.Equal(await File.ReadAllBytesAsync(exported.Items[0].DestinationHandle!), await File.ReadAllBytesAsync(repeat.Items[0].DestinationHandle!));
            Assert.Equal(original, await File.ReadAllBytesAsync(red));
            var persisted = await host.Sessions.OpenAsync(id);
            Assert.True(persisted.IsOpened);
            Assert.True(host.Controller.State.CanUndo);
            await host.Controller.UndoAsync();
            Assert.Null(host.Controller.State.TemplateId);
            await host.Controller.RedoAsync();
            Assert.Equal(template.ID, host.Controller.State.TemplateId);
        }
        finally { await host.DisposeAsync(); }
        Assert.Equal(0, host.Surfaces.Count);
    }

    [Fact]
    public async Task ManagedPng16Export_IsA16BitFileAtOriginalResolution()
    {
        Directory.CreateDirectory(root);
        var photo = WritePhoto("photo.png", new SKColor(50, 100, 150), 420, 240);
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"));
        await host.CreateAsync();
        await host.Controller.ImportMediaAsync([Source(photo)]);
        var result = await host.Controller.ExportAsync(new WMExportRequest(
            [host.Controller.State.Media[0].Id], WMExportFormat.Png16, null, 100, WMExportDestinationKind.SystemPicker)
            { DestinationDirectory = Path.Combine(root, "exports") });
        Assert.True(result.IsSuccess, string.Join(";", result.Items.Select(item => item.ErrorMessage)));
        var path = Assert.Single(result.Items).DestinationHandle!;
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Equal(16, bytes[24]); // PNG IHDR sample depth, not an 8-bit PNG renamed as PNG16.
        using var bitmap = SKBitmap.Decode(path);
        Assert.Equal(420, bitmap.Width); Assert.Equal(240, bitmap.Height);
    }

    private string WritePhoto(string name, SKColor color, int width, int height)
    {
        var path = Path.Combine(root, name);
        using var bitmap = new SKBitmap(width, height); bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, encoded.ToArray()); return path;
    }

    private static IWMPhotoImportSource Source(string path) =>
        new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path)));

    private static WMCanvas Template()
    {
        var canvas = new WMCanvas { Name = "底部留白", LayoutSchemaVersion = 2,
            BorderThickness = new WMThickness { Bottom = 10 },
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary },
            BackgroundColor = "#FFFFFFFF", ImageProperties = new WMImage { Show = true } };
        WMPosterAssetSlots.EnsurePrimary(canvas);
        canvas.Children.Add(new WMLine { ID = "LINE", Thickness = 2, Color = "#000000FF",
            Style = new WMStyle { Position = WMPosition.Absolute, Bottom = WMStyleLength.Percent(2), Left = WMStyleLength.Percent(10), Width = WMStyleLength.Percent(80) } });
        return canvas;
    }

    private static int Count(WMWorkspaceMetricSnapshot snapshot, WMWorkspaceMetricStage stage) => snapshot.Calls.GetValueOrDefault(stage);
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
