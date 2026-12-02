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
    [AvaloniaFact]
    public async Task ClosingAssetLibraryRestoresTheCurrentResponsiveColumnsWithoutRendering()
    {
        using var asset = new AssetFixture();
        var window = new MainWindow(Document(true), posterAssets: asset, openAssetPreview: asset.OpenPreview) { Width = 1040, Height = 700 };
        window.Show();
        try
        {
            await Settled(window);
            var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
            var inspector = Assert.Single(window.GetVisualDescendants().OfType<TemplateInspector>());
            var layers = Assert.Single(window.GetVisualDescendants().OfType<DesignerLayerTree>());
            var editor = canvas.Editor!;
            editor.Select("TARGET");
            NativeDesignerTestAccess.OpenFullProperties(window);
            await Settled(window);
            var frame = canvas.CurrentFrame;
            var zoom = canvas.Zoom;
            var original = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = renderer.Metrics!;
            var layerWidth = layers.Bounds.Width;
            var inspectorWidth = inspector.Bounds.Width;
            var canvasOrigin = canvas.TranslatePoint(default, window);
            var canvasWidth = canvas.Bounds.Width;
            Click(window, "选择图片素材");
            var panel = Assert.Single(window.GetVisualDescendants().OfType<DesktopPosterAssetEditor>());
            Assert.False(inspector.IsVisible);
            var panelWidth = panel.Bounds.Width;
            Assert.True(panelWidth > inspectorWidth);
            window.Width = 1180;
            await Until(() => window.ClientSize.Width == 1180);
            window.UpdateLayout();
            Assert.True(panel.Bounds.Width >= panelWidth);
            window.Width = 1040;
            await Until(() => window.ClientSize.Width == 1040);
            window.UpdateLayout();
            Assert.Same(frame, canvas.CurrentFrame);
            Click(panel, "取消替换素材");
            await Settled(window);

            Assert.True(inspector.IsVisible);
            Assert.Equal(layerWidth, layers.Bounds.Width);
            Assert.Equal(inspectorWidth, inspector.Bounds.Width);
            Assert.Equal(canvasOrigin, canvas.TranslatePoint(default, window));
            Assert.Equal(canvasWidth, canvas.Bounds.Width);
            Assert.Equal(frame!.BaseSurfaceVersion, canvas.CurrentFrame!.BaseSurfaceVersion);
            Assert.Equal(zoom, canvas.Zoom);
            Assert.Equal(history, editor.HistoryCount);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            var after = renderer.Metrics!;
            Assert.Equal(metrics.DecodeCount, after.DecodeCount);
            Assert.Equal(metrics.LayoutCount, after.LayoutCount);
            Assert.Equal(metrics.LayerRasterCount, after.LayerRasterCount);
            Assert.Equal(metrics.CompositeCount, after.CompositeCount);
            Assert.Equal(metrics.EncodeCount, after.EncodeCount);
        }
        finally { await window.Designer.DisposeAsync(); }
    }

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
            NativeDesignerTestAccess.OpenFullProperties(window);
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
            Assert.Equal(previewMetrics.LayerRasterCount, renderer.Metrics.LayerRasterCount);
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
            NativeDesignerTestAccess.OpenFullProperties(window);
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
            NativeDesignerTestAccess.OpenFullProperties(window);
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

    [AvaloniaFact]
    public async Task SavingAfterAddingAndCroppingAnEarlierLayerPreservesExistingResourcesOnReopen()
    {
        using var asset = new AssetFixture();
        var root = Path.Combine(Path.GetTempPath(), $"wm-designer-save-assets-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var externalLogo = Path.Combine(root, "red.png");
            using (var red = new SKBitmap(120, 80))
            {
                red.Erase(SKColors.Red);
                using var png = red.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(externalLogo, png.ToArray());
            }
            var templates = Path.Combine(root, "templates");
            var document = Document(true);
            var logo = Assert.IsType<WMLogo>(document.Children.Single());
            logo.PNode = new WMPNode(0, "0");
            logo.AutoSetLogo = false;
            logo.Path = externalLogo;
            await new WMTemplateStore().SaveAsync(document, templates);
            var config = Path.Combine(templates, document.ID, "config.json");
            var saved = await WMTemplateDocument.LoadAsync(config);
            var retainedPath = Assert.IsType<WMLogo>(saved.Children.Single()).Path;
            var retainedBytes = File.ReadAllBytes(retainedPath);
            File.Delete(externalLogo);

            var window = new MainWindow(saved, config, templates, posterAssets: asset, openAssetPreview: asset.OpenPreview);
            window.Show();
            SKColor[] expectedPixels;
            try
            {
                var editor = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>()).Editor!;
                var background = new WMContainer
                {
                    ID = "BACKGROUND", Name = "右侧背景",
                    Style = new()
                    {
                        Position = WMPosition.Absolute, Left = WMStyleLength.Percent(50),
                        Width = WMStyleLength.Percent(50), Height = WMStyleLength.Percent(50)
                    }
                };
                editor.Mutate("插入容器", () =>
                {
                    WMControlTree.Add(editor.Draft, background, preferredParentId: null);
                    Assert.True(WMControlTree.Move(editor.Draft, background.ID, parentId: null, index: 0));
                });
                editor.Select(background.ID);
                NativeDesignerTestAccess.OpenFullProperties(window);
                Click(window, "选择背景图片");
                var panel = Assert.Single(window.GetVisualDescendants().OfType<DesktopPosterAssetEditor>());
                Click(panel, "选择素材 Blue.png");
                Click(panel, "下一步");
                Click(panel, "完整");
                Click(panel, "1:1");
                Click(panel, "旋转");
                Click(panel, "完成");
                await Settled(window);
                var frame = await new WatermarkHelper().GenerationDesignPreviewAsync(editor.Draft, null);
                using var expected = SKBitmap.Decode(frame.ImageBytes);
                Assert.True(expected.GetPixel(expected.Width / 4, expected.Height / 4).Red > 235);
                Assert.True(expected.GetPixel(expected.Width * 3 / 4, expected.Height / 4).Blue > 235);
                expectedPixels = expected.Pixels;
                var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                window.TemplateSaved += id => completion.TrySetResult(id);
                Click(window, "保存");
                Assert.Equal(document.ID, await completion.Task.WaitAsync(TimeSpan.FromSeconds(10)));
                File.Delete(asset.Reference.ResourcePath);
            }
            finally { await window.Designer.DisposeAsync(); }

            Assert.Equal(retainedBytes, File.ReadAllBytes(retainedPath));
            var reopened = await WMTemplateDocument.LoadAsync(config);
            Assert.Collection(reopened.Children,
                control => Assert.IsType<WMContainer>(control),
                control => Assert.Equal(retainedPath, Assert.IsType<WMLogo>(control).Path));
            var crop = WMPosterAssetSlots.Find(reopened, reopened.Children[0])!;
            Assert.Equal(WMPosterAssetFit.Contain, crop.Fit);
            Assert.Equal(asset.Reference.Id, crop.DefaultAssetId);
            Assert.Equal(1, crop.Crop.Settings!.QuarterTurns);
            Assert.Equal(WMCropAspectPreset.Square, crop.Crop.Settings.AspectPreset);
            Assert.DoesNotContain(asset.Reference.ResourcePath, await File.ReadAllTextAsync(config));
            var replay = await new WatermarkHelper().GenerationDesignPreviewAsync(reopened, null);
            using var actual = SKBitmap.Decode(replay.ImageBytes);
            Assert.Equal(expectedPixels, actual.Pixels);
        }
        finally { Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public async Task SavingOnlyThePrimaryPhotoPreservesPixelsAndUndoAcrossRepeatedSaves()
    {
        using var asset = new AssetFixture();
        var root = Path.Combine(Path.GetTempPath(), $"wm-designer-primary-history-{Guid.NewGuid():N}");
        var document = Document(true);
        var directory = Path.Combine(root, document.ID);
        Directory.CreateDirectory(directory);
        try
        {
            var defaultPath = Path.Combine(directory, "default.jpg");
            using (var red = new SKBitmap(120, 80))
            {
                red.Erase(SKColors.Red);
                using var jpeg = red.Encode(SKEncodedImageFormat.Jpeg, 100);
                File.WriteAllBytes(defaultPath, jpeg.ToArray());
            }
            var originalBytes = File.ReadAllBytes(defaultPath);
            var replacementBytes = File.ReadAllBytes(asset.Reference.ResourcePath);
            var logo = Assert.IsType<WMLogo>(document.Children.Single());
            logo.AutoSetLogo = false;
            logo.Path = "default.jpg";
            logo.PNode = new(0, "0");
            WMPosterAssetSlots.SetPrimaryEnabled(document, true);
            document.ImageProperties.Show = true;
            var config = Path.Combine(directory, "config.json");
            File.WriteAllText(config, Global.CanvasSerialize(document));
            var loaded = await WMTemplateDocument.LoadAsync(config);
            var window = new MainWindow(loaded, config, root);
            window.Show();
            try
            {
                var editor = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>()).Editor!;
                var inspector = Assert.Single(window.GetVisualDescendants().OfType<TemplateInspector>());
                inspector.PickResourceAsync = kind =>
                {
                    Assert.Equal(InspectorResourceKind.Photo, kind);
                    return Task.FromResult<string?>(asset.Reference.ResourcePath);
                };
                var saved = 0;
                window.TemplateSaved += _ => saved++;
                await Settled(window);
                var history = editor.HistoryCount;
                var originalSlots = editor.Draft.Children.Count;
                Click(window, "选择默认主图");
                await Until(() => editor.Draft.Path == asset.Reference.ResourcePath);
                Assert.Equal(originalSlots, editor.Draft.Children.Count);
                Assert.True(editor.IsDirty);
                await Settled(window);
                var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
                var beforeSave = renderer.Metrics!;
                Click(window, "保存");
                await Until(() => saved == 1);
                Assert.False(editor.IsDirty);
                Assert.Equal(history + 1, editor.HistoryCount);
                Assert.Equal(beforeSave, renderer.Metrics);
                File.Delete(asset.Reference.ResourcePath);
                Assert.Equal(replacementBytes, File.ReadAllBytes(editor.Draft.Path));
                Assert.Equal(originalBytes, File.ReadAllBytes(Assert.IsType<WMLogo>(editor.Draft.Children.Single()).Path));

                Click(window, "撤销");
                await Settled(window);
                Assert.True(editor.IsDirty);
                Assert.Equal(originalBytes, File.ReadAllBytes(editor.Draft.Path));
                var undoFrame = (await renderer.FlushAsync())!;
                using var undoPixels = SKBitmap.Decode(undoFrame.ImageBytes);
                Assert.True(undoPixels.GetPixel(undoPixels.Width * 3 / 4, undoPixels.Height / 2).Red > 200);
                Click(window, "保存");
                await Until(() => saved == 2);
                Assert.True(editor.CanRedo);
                Assert.Equal(originalBytes, File.ReadAllBytes(defaultPath));
                Click(window, "重做");
                await Settled(window);
                Assert.True(editor.IsDirty);
                Assert.Equal(replacementBytes, File.ReadAllBytes(editor.Draft.Path));
                Assert.Equal(originalBytes, File.ReadAllBytes(Assert.IsType<WMLogo>(editor.Draft.Children.Single()).Path));
                var redoFrame = (await renderer.FlushAsync())!;
                using var redoPixels = SKBitmap.Decode(redoFrame.ImageBytes);
                Assert.True(redoPixels.GetPixel(redoPixels.Width * 3 / 4, redoPixels.Height / 2).Blue > 200);
                Assert.True(redoPixels.GetPixel(redoPixels.Width / 4, redoPixels.Height / 4).Red > 200);
                Assert.Equal(history + 1, editor.HistoryCount);
            }
            finally { await window.Designer.DisposeAsync(); }
        }
        finally { Directory.Delete(root, true); }
    }

    private static WMCanvas Document(bool isLogo) => new()
    {
        LayoutSchemaVersion = 2, Name = "素材替换", ImageProperties = new() { Show = false },
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 480, ReferenceHeight = 360 },
        Children = [isLogo
            ? new WMLogo { ID = "TARGET", Name = "Logo", AutoSetLogo = true, Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(50), Height = WMStyleLength.Percent(50) } }
            : new WMContainer { ID = "TARGET", Name = "卡片", BackgroundColor = "#E9E9E9FF", Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(50), Height = WMStyleLength.Percent(50) } }]
    };

    private static T? Find<T>(Control scope, string name) where T : Control =>
        scope.GetVisualDescendants().OfType<T>().SingleOrDefault(control => control.IsEffectivelyVisible && AutomationProperties.GetName(control)?.Split(" (")[0] == name);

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
