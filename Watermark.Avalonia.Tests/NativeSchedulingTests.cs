using SkiaSharp;
using Watermark.Editor;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeSchedulingTests
{
    [Fact]
    public async Task SupersedingAnotherNode_RetainsBothInvalidationsAndLatestPixels()
    {
        var canvas = new WMCanvas
        {
            Name = "并发预览", LayoutSchemaVersion = 2,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 },
            ImageProperties = new WMImage { Show = false }
        };
        foreach (var (id, top) in new[] { ("A", 30), ("B", 60) })
            canvas.Children.Add(new WMLine { ID = id, Color = "#000000FF", Thickness = 4,
                Style = new WMStyle { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(10),
                    Top = WMStyleLength.Percent(top), Width = WMStyleLength.Percent(60) } });
        var renderer = new BlockingRenderer();
        await using var session = new WMNativeDesignerSession(renderer);
        using var initial = await session.RenderAsync(canvas, WMTemplateChangeSet.Initial());
        Assert.NotNull(initial);
        ((WMLine)canvas.Children[0]).Color = "#FF0000FF";
        var cancelled = session.RenderAsync(canvas,
            new(1, WMTemplateChangePhase.Update, WMTemplateChangeKind.Paint, ["A"], "修改 A"));
        await renderer.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        ((WMLine)canvas.Children[1]).Color = "#0000FFFF";
        using var latest = await session.RenderAsync(canvas,
            new(2, WMTemplateChangePhase.Commit, WMTemplateChangeKind.Paint, ["B"], "修改 B"));
        Assert.Null(await cancelled);
        Assert.NotNull(latest);
        Assert.Equal(new[] { "A", "B" }, renderer.LastChange!.NodeIds.Order());
        var firstBounds = latest.Frame.Layers.Single(layer => layer.NodeId == "A").Bounds;
        var secondBounds = latest.Frame.Layers.Single(layer => layer.NodeId == "B").Bounds;
        Assert.Equal(SKColors.Red, Assert.IsType<SKBitmap>(latest.Surface).GetPixel((int)(firstBounds.X + firstBounds.Width / 2), (int)Math.Round(firstBounds.Y)));
        Assert.Equal(SKColors.Blue, Assert.IsType<SKBitmap>(latest.Surface).GetPixel((int)(secondBounds.X + secondBounds.Width / 2), (int)Math.Round(secondBounds.Y)));
        Assert.Equal(1, session.Metrics!.DecodeCount);
        Assert.Equal(0, session.Metrics.EncodeCount);
    }

    private sealed class BlockingRenderer : IWMDesignSceneRenderer
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public WMTemplateChangeSet? LastChange { get; private set; }

        public async ValueTask<IWMDesignSceneSession> OpenSessionAsync(WMCanvas canvas,
            WMZipedTemplate? ziped = null, CancellationToken cancellationToken = default) =>
            new BlockingSession(await new WMDesignSceneRenderer(new WatermarkHelper()).OpenSessionAsync(canvas, ziped, cancellationToken), this);

        private sealed class BlockingSession(IWMDesignSceneSession inner, BlockingRenderer owner)
            : IWMDesignSceneSession, IWMDesignSceneSurfaceSession
        {
            private bool block = true;
            public WMDesignSceneFrame CurrentFrame => inner.CurrentFrame;
            public WMDesignSceneMetricsSnapshot Metrics => inner.Metrics;

            public async Task<WMDesignSceneUpdate> UpdateAsync(WMCanvas canvas, WMTemplateChangeSet changeSet,
                WMDesignSceneQuality quality, CancellationToken cancellationToken = default)
            {
                if (block)
                {
                    block = false;
                    owner.Entered.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                owner.LastChange = changeSet;
                return await inner.UpdateAsync(canvas, changeSet, quality, cancellationToken);
            }

            public Task<SKBitmap> CopySurfaceAsync(CancellationToken cancellationToken = default) =>
                ((IWMDesignSceneSurfaceSession)inner).CopySurfaceAsync(cancellationToken);
            public Task<WMDesignRenderResult> FlushAsync(CancellationToken cancellationToken = default) => inner.FlushAsync(cancellationToken);
            public ValueTask DisposeAsync() => inner.DisposeAsync();
        }
    }
}
