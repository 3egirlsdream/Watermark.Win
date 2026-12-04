using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using MetadataExtractor;
using SkiaSharp;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Directory = System.IO.Directory;

namespace Watermark.Avalonia.Tests;

public sealed class MobileExportTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-mobile-export-" + Guid.NewGuid().ToString("N"));

    [AvaloniaFact]
    public async Task OriginalComparison_RealSurfaceBackendReusesBytesWithoutDecodeReplayOrEncode()
    {
        await using var host = await HostAsync(new WMLocalExportSink()); var controller = host.Controller; var initial = host.Metrics.Snapshot();
        await controller.SetCompareOriginalAsync(true); var original = controller.State.PreviewUrl!; Assert.True(host.Surfaces.TryGet(original, out var bytes));
        for (var index = 0; index < 40; index++)
        {
            await controller.SetCompareOriginalAsync(false); Assert.True(host.Surfaces.TryGet(original, out _));
            await controller.SetCompareOriginalAsync(true); Assert.Equal(original, controller.State.PreviewUrl);
        }
        AssertStages(initial, host.Metrics.Snapshot(), 0);
        Assert.Equal(1, host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.BlobCreate) - initial.Calls.GetValueOrDefault(WMWorkspaceMetricStage.BlobCreate));
        using var image = SKBitmap.Decode(bytes.ToArray()); Assert.Equal(240, image.Width); Assert.Equal(160, image.Height);
        await controller.CloseAsync(); Assert.Equal(0, host.Surfaces.Count);
    }

    private async Task<WMNativeWorkspaceHost> HostAsync(IWMExportSink sink, int count = 1)
    {
        Directory.CreateDirectory(root); var sources = new List<IWMPhotoImportSource>();
        for (var index = 0; index < count; index++)
        {
            var path = Path.Combine(root, $"source-{index}.png"); using var bitmap = new SKBitmap(240, 160); bitmap.Erase(index == 0 ? SKColors.Coral : SKColors.RoyalBlue);
            using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); await File.WriteAllBytesAsync(path, data.ToArray());
            sources.Add(new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path))));
        }
        var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"), exportSink: sink); await host.CreateAsync(); await host.Controller.ImportMediaAsync(sources); return host;
    }
    private static void AssertStages(WMWorkspaceMetricSnapshot before, WMWorkspaceMetricSnapshot after, int delta)
    { foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }) Assert.Equal(delta, after.Calls.GetValueOrDefault(stage) - before.Calls.GetValueOrDefault(stage)); }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
