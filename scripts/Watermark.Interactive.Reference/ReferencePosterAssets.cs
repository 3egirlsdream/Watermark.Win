using SkiaSharp;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace InteractiveReference;

public sealed class ReferencePosterAssets : IWMPosterAssetLibrary
{
    public static byte[] Preview { get; } = CreatePreview();

    public Task<IReadOnlyList<WMPosterAssetReference>> ListAsync(
        WMPosterAssetSource source, string templateId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<WMPosterAssetReference>>(
            [new("reference-blue", source, "image/png", "Blue.png", "Blue.png", "/designer-asset-preview", Preview.Length, 200, 120)]);

    public Task<IReadOnlyList<WMPosterAssetReference>> ImportFromDeviceAsync(CancellationToken cancellationToken = default) =>
        ListAsync(WMPosterAssetSource.Device, "", cancellationToken);

    public Task RememberUseAsync(WMPosterAssetReference asset, CancellationToken cancellationToken = default) => Task.CompletedTask;

    private static byte[] CreatePreview()
    {
        using var bitmap = new SKBitmap(200, 120);
        bitmap.Erase(SKColors.DodgerBlue);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = SKColors.LightSkyBlue };
        canvas.DrawRect(new SKRect(0, 0, 100, 120), paint);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
}
