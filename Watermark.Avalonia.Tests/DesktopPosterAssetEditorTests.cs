using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPosterAssetEditorTests
{
    [AvaloniaTheory]
    [InlineData(false, "选择背景图片")]
    [InlineData(true, "选择图片素材")]
    public async Task ResourceLibraryPreviewsCropAndFitAndCommitsOneUndo(bool isLogo, string entry)
    {
        using var asset = new AssetFixture();
        var window = new MainWindow(Document(isLogo), posterAssets: asset, openAssetPreview: asset.OpenPreview);
        window.Show();
        try
        {
            var template = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
            var editor = template.Editor!;
            editor.Select("TARGET");
            await Settled(window);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var initialMetrics = renderer.Metrics!;
            var original = Global.CanvasSerialize(editor.Draft);
            var initialHistory = editor.HistoryCount;
            Click(window, entry);
            var panel = Assert.Single(window.GetVisualDescendants().OfType<DesktopPosterAssetEditor>());
            Assert.True(editor.IsTransactionActive);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(initialMetrics, renderer.Metrics);
            Assert.False(ByName<Button>(panel, "下一步").IsEnabled);
            Assert.Empty(window.OwnedWindows);
            var firstCard = ByName<Button>(panel, "选择素材 Blue.png");
            Assert.Equal((panel.Bounds.Width - 24 - 3 * 8) / 4, firstCard.Bounds.Width, 2);
            Assert.Equal(firstCard.Bounds.Width + 20, firstCard.Bounds.Height, 2);

            var search = ByName<TextBox>(panel, "搜索素材");
            Assert.Equal(18, search.Bounds.Height);
            search.Text = "missing";
            await Until(() => Find<Button>(panel, "选择素材 Blue.png") is null);
            search.Text = " BLUE ";
            await Until(() => Find<Button>(panel, "选择素材 Blue.png") is not null);
            Click(panel, "选择素材 Blue.png");
            var target = editor.Draft.Children.Single();
            if (target is WMLogo logo)
            {
                Assert.Equal(asset.Reference.ResourcePath, logo.Path);
                Assert.True(logo.Enabled);
                Assert.False(logo.AutoSetLogo);
            }
            else
            {
                var container = Assert.IsType<WMContainer>(target);
                Assert.Equal(asset.Reference.ResourcePath, container.Path);
                Assert.True(container.ContainerProperties.Show);
            }
            Assert.Equal(initialHistory, editor.HistoryCount);
            Assert.Empty(asset.Remembered);
            Assert.Equal(1, asset.PreviewOpens);

            Click(panel, "下一步");
            Assert.True(panel.CropView.IsVisible);
            Assert.False(template.IsVisible);
            Assert.Equal(0, panel.CropView.SourceDecodeCount);
            Click(panel, "完整");
            Click(panel, "旋转");
            Click(panel, "1:1");
            var slot = WMPosterAssetSlots.Find(editor.Draft, target)!;
            Assert.Equal(WMPosterAssetFit.Contain, slot.Fit);
            Assert.Equal(asset.Reference.Id, slot.DefaultAssetId);
            Assert.Equal(WMCropAspectPreset.Square, slot.Crop.Settings!.AspectPreset);
            Assert.Equal(1, slot.Crop.Settings.QuarterTurns);
            await Until(() => panel.CropView.SelectionBounds.Width > 40);
            var beforeDrag = slot.Crop.Settings;
            var corner = panel.CropView.TranslatePoint(panel.CropView.SelectionBounds.BottomRight, window)!.Value;
            window.MouseDown(corner, MouseButton.Left);
            window.MouseMove(corner - new Vector(24, 24));
            window.MouseUp(corner - new Vector(24, 24), MouseButton.Left);
            Assert.True(slot.Crop.Settings!.VisibleWidth < beforeDrag.VisibleWidth);
            Click(panel, "重置");
            Assert.Equal(WMPosterAssetFit.Cover, slot.Fit);
            Assert.Equal(WMCropSettings.Identity, slot.Crop.Settings);
            Click(panel, "拉伸");
            Click(panel, "水平翻转");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(panel.CropView.IsVisible);
            Assert.True(editor.IsTransactionActive);
            Click(panel, "下一步");
            Assert.Equal(1, asset.PreviewOpens);
            await Settled(window);
            var previewMetrics = renderer.Metrics!;
            Click(panel, "完成");
            await Settled(window);

            Assert.True(template.IsVisible);
            Assert.False(editor.IsTransactionActive);
            Assert.Equal(initialHistory + 1, editor.HistoryCount);
            Assert.Equal(WMPosterAssetFit.Fill, slot.Fit);
            Assert.True(slot.Crop.Settings!.FlipHorizontal);
            Assert.Equal(asset.Reference, Assert.Single(asset.Remembered));
            Assert.Equal(previewMetrics.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(previewMetrics.EncodeCount, renderer.Metrics.EncodeCount);
            Assert.Equal(previewMetrics.CompositeCount, renderer.Metrics.CompositeCount);
            Assert.True(editor.Undo());
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally { await window.Designer.DisposeAsync(); }
    }

    [AvaloniaFact]
    public async Task SourceSwitchCancelsPreviousLoadAndEscapeDiscardsDevicePreview()
    {
        using var asset = new AssetFixture { BlockRecent = true };
        var window = new MainWindow(Document(true), posterAssets: asset, openAssetPreview: asset.OpenPreview);
        window.Show();
        try
        {
            var editor = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>()).Editor!;
            editor.Select("TARGET");
            var original = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;
            Click(window, "选择图片素材");
            var panel = Assert.Single(window.GetVisualDescendants().OfType<DesktopPosterAssetEditor>());
            Click(panel, "我的素材");
            Assert.True(asset.RecentToken.IsCancellationRequested);
            Click(panel, "模板素材");
            Assert.Equal(editor.Draft.ID, asset.TemplateId);
            Click(panel, "设备照片");
            Assert.Equal(1, asset.DeviceOpens);
            Assert.Equal(asset.Reference.ResourcePath, Assert.IsType<WMLogo>(editor.Draft.Children.Single()).Path);
            asset.ReleaseRecent();
            Click(panel, "下一步");
            Click(panel, "垂直翻转");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await Settled(window);

            Assert.Empty(window.GetVisualDescendants().OfType<DesktopPosterAssetEditor>());
            Assert.False(editor.IsTransactionActive);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount);
            Assert.Empty(asset.Remembered);
        }
        finally { asset.ReleaseRecent(); await window.Designer.DisposeAsync(); }
    }

    [AvaloniaFact]
    public async Task SelectingAnotherLayerDiscardsThePreviewAndKeepsTheNewSelection()
    {
        using var asset = new AssetFixture();
        var document = Document(true);
        document.Children.Add(new WMLine { ID = "NEXT", Name = "另一图层", Style = new() { Position = WMPosition.Absolute } });
        var window = new MainWindow(document, posterAssets: asset, openAssetPreview: asset.OpenPreview);
        window.Show();
        try
        {
            var editor = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>()).Editor!;
            editor.Select("TARGET");
            var original = Global.CanvasSerialize(editor.Draft);
            Click(window, "选择图片素材");
            var panel = Assert.Single(window.GetVisualDescendants().OfType<DesktopPosterAssetEditor>());
            Click(panel, "选择素材 Blue.png");
            var row = Assert.Single(window.GetVisualDescendants().OfType<Border>(),
                control => AutomationProperties.GetAutomationId(control) == "layer-row-NEXT");
            var point = row.TranslatePoint(new Point(70, row.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            await Until(() => !editor.IsTransactionActive);
            Assert.Equal("NEXT", editor.SelectedControlId);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Empty(window.GetVisualDescendants().OfType<DesktopPosterAssetEditor>());
        }
        finally { await window.Designer.DisposeAsync(); }
    }

    private static WMCanvas Document(bool isLogo) => new()
    {
        LayoutSchemaVersion = 2, Name = "素材替换", ImageProperties = new() { Show = false },
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 480, ReferenceHeight = 360 },
        Children = [isLogo
            ? new WMLogo { ID = "TARGET", Name = "Logo", AutoSetLogo = true, Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(50), Height = WMStyleLength.Percent(50) } }
            : new WMContainer { ID = "TARGET", Name = "容器", Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(50), Height = WMStyleLength.Percent(50) } }]
    };

    private static T? Find<T>(Control scope, string name) where T : Control =>
        scope.GetVisualDescendants().OfType<T>().SingleOrDefault(control => control.IsEffectivelyVisible && AutomationProperties.GetName(control) == name);

    private static T ByName<T>(Control scope, string name) where T : Control =>
        Find<T>(scope, name) ?? throw new InvalidOperationException($"Missing visible {typeof(T).Name}: {name}");

    private static void Click(Control scope, string name)
    {
        Dispatcher.UIThread.RunJobs();
        ByName<Button>(scope, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static Task Settled(MainWindow window) => ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(TimeSpan.FromSeconds(10));

    private static async Task Until(Func<bool> ready)
    {
        var timeout = DateTime.UtcNow.AddSeconds(5);
        while (!ready() && DateTime.UtcNow < timeout) await Task.Delay(10);
        Assert.True(ready());
    }

    private sealed class AssetFixture : IWMPosterAssetLibrary, IDisposable
    {
        private readonly byte[] bytes;
        private readonly TaskCompletionSource releaseRecent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public WMPosterAssetReference Reference { get; }
        public List<WMPosterAssetReference> Remembered { get; } = [];
        public bool BlockRecent { get; init; }
        public CancellationToken RecentToken { get; private set; }
        public string? TemplateId { get; private set; }
        public int PreviewOpens { get; private set; }
        public int DeviceOpens { get; private set; }

        public AssetFixture()
        {
            using var bitmap = new SKBitmap(200, 120);
            bitmap.Erase(SKColors.DodgerBlue);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            bytes = png.ToArray();
            var file = Path.Combine(Path.GetTempPath(), $"wm-asset-{Guid.NewGuid():N}.png");
            File.WriteAllBytes(file, bytes);
            Reference = new("asset-blue", WMPosterAssetSource.Recent, "image/png", "Blue.png", file, "preview-blue", bytes.Length, 200, 120);
        }

        public Stream? OpenPreview(string url)
        {
            Assert.Equal(Reference.PreviewUrl, url);
            PreviewOpens++;
            return new MemoryStream(bytes, writable: false);
        }

        public async Task<IReadOnlyList<WMPosterAssetReference>> ListAsync(WMPosterAssetSource source, string templateId, CancellationToken cancellationToken)
        {
            if (source == WMPosterAssetSource.Template) TemplateId = templateId;
            if (source == WMPosterAssetSource.Recent && BlockRecent)
            {
                RecentToken = cancellationToken;
                await releaseRecent.Task;
                return [Reference with { DisplayName = "Stale.png" }];
            }
            return [Reference];
        }

        public Task<IReadOnlyList<WMPosterAssetReference>> ImportFromDeviceAsync(CancellationToken cancellationToken)
        {
            DeviceOpens++;
            return Task.FromResult<IReadOnlyList<WMPosterAssetReference>>([Reference with { Source = WMPosterAssetSource.Device }]);
        }

        public Task RememberUseAsync(WMPosterAssetReference item, CancellationToken cancellationToken)
        {
            Remembered.Add(item);
            return Task.CompletedTask;
        }

        public void ReleaseRecent() => releaseRecent.TrySetResult();
        public void Dispose() => File.Delete(Reference.ResourcePath);
    }
}
