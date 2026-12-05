using Avalonia;
using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Export;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class DesktopPreviewWorkspaceTests
{
    [AvaloniaFact]
    public async Task CollageWorkbenchShowsCanvasActionsForOnlyTheSelectedComponent()
    {
        await using var fixture = await Fixture.Open(startEmpty: true);
        var window = fixture.Window;
        DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "新建拼图模板");
        var canvas = Field<TemplateCanvas>(window, "appliedCanvas");
        var inspector = Field<TemplateInspector>(window, "appliedInspector");
        var actions = Field<StackPanel>(window, "canvasPhotoActions");
        await Until(() => canvas.Editor is not null && canvas.IsHitTestVisible);
        var editor = canvas.Editor!;
        try
        {
            Assert.Empty(window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());
            Assert.False(Field<Border>(window, "mediaPaneHost").IsEffectivelyVisible);
            Assert.True(Button(window, "添加图片占位").IsEffectivelyVisible);
            Click(Button(window, "添加图片占位"));
            await Until(() => HasAction("选择照片"));
            Assert.DoesNotContain(inspector.GetVisualDescendants(), c => c is InspectorResourceField);
            Assert.False(HasAction("选择背景图片"));
            var layout = Field<TemplateLayoutPanel>(window, "appliedLayout");
            Assert.DoesNotContain(layout.GetVisualDescendants().OfType<Control>(), item =>
                AutomationProperties.GetName(item) is "宽度（像素）" or "高度（像素）" or "定位方式" or "宽度" or "所属容器");
            Assert.Contains(layout.GetVisualDescendants().OfType<TextBox>(), box => box.Text == "1:1");
            var tree = Field<DesignerLayerTree>(window, "appliedLayers");
            Assert.Contains(tree.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "空框" && text.IsEffectivelyVisible);
            Field<TemplateComponentPalette>(window, "appliedComponents").ExpandPinned();
            Click(Button(window, "添加容器"));
            await Until(() => HasAction("选择背景图片"));
            Assert.False(HasAction("选择照片"));
            Assert.DoesNotContain(inspector.GetVisualDescendants(), c => c is InspectorResourceField);
            var container = Assert.IsType<WMContainer>(WMControlTree.Find(editor.Draft, editor.SelectedControlId!));
            var file = Path.Combine(fixture.Root, "background.png");
            using (var image = new SKBitmap(90, 60))
            {
                image.Erase(SKColors.Green);
                using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(file, bytes.ToArray());
            }
            inspector.PickResourceAsync = _ => Task.FromResult<string?>(file);
            Click(Button(actions, "选择背景图片"));
            await Until(() => HasAction("清除背景图片"));
            Assert.Equal(file, container.Path);
            Assert.Null(WMPosterAssetSlots.Find(editor.Draft, container));
            Click(Button(actions, "清除背景图片"));
            await Until(() => HasAction("选择背景图片"));
            Assert.True(string.IsNullOrEmpty(container.Path));
            Assert.Single(WMCollageTemplate.Frames(editor.Draft));
        }
        finally { editor.MarkSaved(); }

        bool HasAction(string name) => actions.GetVisualDescendants().OfType<Button>()
            .Any(b => AutomationProperties.GetName(b) == name && b.IsEffectivelyVisible);
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    }

    [AvaloniaFact]
    public async Task PreviouslyGeneratedCollageExportsAtTheRequestedResolution()
    {
        var draft = WMCollageTemplate.Create();
        WMCollageTemplate.SetAspect(draft.CanvasSizing, new WMAspectRatio { Width = 4, Height = 3 });
        WMCollageTemplate.AddFrame(draft);
        var filled = WMCollageTemplate.AddFrame(draft);
        await using var fixture = await Fixture.Open(emptyWorkspaceTemplate: draft);
        var controller = fixture.Host.Controller;
        var generated = await controller.ApplyPosterAsync(WMWorkspaceTemplateEdit.FromCanvas(draft),
            [new PosterSource("blue", SKColors.Blue)], imagesFirst: false, collageSlotIds: [filled.PosterMetadata!.AssetSlotId]);
        await controller.UpdateExportDraftAsync(controller.State.ExportTool.Draft with
        {
            Format = WMExportFormat.Jpeg8, MaximumLongEdge = 1920,
            Destination = WMExportDestinationKind.SystemPicker, DestinationDirectory = fixture.Root
        });
        await controller.StartExportAsync([Assert.Single(generated)]);
        var result = Assert.Single(controller.State.ExportTool.Results);
        Assert.True(result.Status == WMExportItemStatus.Succeeded, result.ErrorMessage);
        using var final = SKBitmap.Decode(result.DestinationHandle);
        Assert.Equal(1920, final.Width);
        Assert.Equal(1440, final.Height);
        Assert.True(final.GetPixel(final.Width * 3 / 4, final.Height / 4).Blue > 245);
        Assert.True(final.GetPixel(final.Width * 3 / 4, final.Height / 4).Red < 10);
    }

    [AvaloniaFact]
    public async Task CollageLibraryExportsCurrentPreviewWithSparseAndReorderedPhotos()
    {
        var first = new PosterSource("red", SKColors.Red);
        var second = new WMPhotoImportSource("blue.png", _ =>
        {
            using var image = new SKBitmap(240, 80);
            using var paint = new SKCanvas(image);
            using var brush = new SKPaint();
            for (var x = 0; x < image.Width; x++)
            {
                brush.Color = new SKColor((byte)x, 0, 255);
                paint.DrawRect(x, 0, 1, image.Height, brush);
            }
            using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
            return Task.FromResult<Stream>(new MemoryStream(bytes.ToArray()));
        });
        await using var fixture = await Fixture.Open(emptyWorkspaceTemplate: WMCollageTemplate.Create(),
            photoPickerFactory: (_, multiple) => new AssignmentPicker(() => multiple ? [first, second] : [second]));
        var window = fixture.Window;
        var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
        var page = Field<TemplateLibraryControls>(window, "templatePage");
        try
        {
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板");
            window.UpdateLayout();
            await Until(() => page.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "拼图模板"));
            Click(Button(page, "拼图模板"));
            Click(Button(page, "新建拼图模板"));
            await Until(() => Current() is not null);
            window.UpdateLayout();
            var designer = window;
            var canvas = Field<TemplateCanvas>(window, "appliedCanvas");
            await Until(() => Field<TemplateComponentPalette>(window, "appliedComponents").IsEnabled);
            var layout = Field<TemplateLayoutPanel>(window, "appliedLayout");
            var ratio = layout.GetVisualDescendants().OfType<TextBox>().Single(box => AutomationProperties.GetName(box) == "画布比例");
            ratio.Text = "4:3";
            Assert.True(layout.CommitPendingInputs());
            Assert.Equal("4:3", WMCollageTemplate.AspectLabel(canvas.Editor!.Draft.CanvasSizing));
            Click(Button(designer, "添加图片占位"));
            Click(Button(designer, "添加图片占位"));
            await Until(() => Button(designer, "批量选图").IsEffectivelyEnabled);
            Click(Button(designer, "批量选图"));
            await Until(() => WMCollageTemplate.Frames(canvas.Editor!.Draft).All(f => File.Exists(f.Path)));
            var frames = WMCollageTemplate.Frames(canvas.Editor!.Draft);
            Assert.Equal(2, frames.Count);
            var draft = canvas.Editor.Draft;
            Assert.Equal(2, draft.PosterManifest.AssetSlots.Count);
            window.UpdateLayout();
            Assert.DoesNotContain(designer.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "调整裁切位置");
            Field<TemplateComponentPalette>(window, "appliedComponents").TryClose();
            await Until(() => canvas.IsHitTestVisible && canvas.CurrentFrame?.Layers.Count >= 2);
            var photoBox = canvas.CurrentFrame!.Layers.Single(l => l.NodeId == frames[1].ID).Bounds;
            var wheelPoint = new Point(photoBox.X + photoBox.Width / 2, photoBox.Y + photoBox.Height / 2)
                .Transform(canvas.ViewTransform);
            var initialHistory = canvas.Editor.HistoryCount;
            var initialView = canvas.ViewTransform;
            // Dispatch one burst without pumping the headless input loop between its events.
            var pointer = new Pointer(1, PointerType.Mouse, true);
            var properties = new PointerPointProperties();
            for (ulong timestamp = 1; timestamp <= 2; timestamp++)
                canvas.RaiseEvent(new PointerWheelEventArgs(canvas, pointer, canvas, wheelPoint, timestamp,
                    properties, KeyModifiers.None, new Vector(0, 1)));
            await Until(() => !canvas.Editor.IsTransactionActive);
            var secondSlot = WMPosterAssetSlots.Find(draft, frames[1])!;
            Assert.InRange(secondSlot.GetCropSettings(240, 80).VisibleHeight, .7, .9);
            Assert.Equal(initialView, canvas.ViewTransform);
            Assert.Equal(initialHistory + 1, canvas.Editor.HistoryCount);
            var export = window.OpenExportDialogAsync();
            await Until(() => Field<DesktopExportDialog?>(window, "exportDialog") is { IsVisible: true });
            var dialog = Field<DesktopExportDialog>(window, "exportDialog");
            try
            {
                Assert.Equal("导出拼图", dialog.Title);
                var adapter = Field<IDesktopExportAdapter>(dialog.View, "adapter");
                var settings = adapter.Snapshot.Draft with { MaximumLongEdge = -1, CustomMaximumLongEdge = 1850,
                    Destination = WMExportDestinationKind.SystemPicker, DestinationDirectory = fixture.Root };
                foreach (var format in new[] { WMExportFormat.Jpeg8, WMExportFormat.Png16 })
                {
                    await adapter.UpdateDraftAsync(settings with { Format = format });
                    var result = Assert.Single(await adapter.StartExportAsync(false, default));
                    Assert.True(result.Status == WMExportItemStatus.Succeeded, result.ErrorMessage);
                    using var image = SKBitmap.Decode(result.RenderedPath);
                    Assert.Equal(1850, image.Width);
                    Assert.Equal(1388, image.Height);
                    Assert.True(image.GetPixel(image.Width / 4, image.Height / 4).Red > 230);
                    Assert.True(image.GetPixel(3 * image.Width / 4, image.Height / 4).Blue > 230);
                }
            }
            finally
            {
                await Until(() => dialog.CanClose && !dialog.View.IsBusy);
                dialog.Close();
                await export.WaitAsync(TimeSpan.FromSeconds(5));
            }
            Assert.Same(draft, Current()!.Draft);
            Assert.Empty(fixture.Host.Controller.State.Media);
            Click(Button(designer, "保存模板"));
            await Until(() => library.Library.Templates.Any(t => t.ID == draft.ID) && !canvas.Editor.IsDirty);
            var package = library.Library.Templates.Single(t => t.ID == draft.ID);
            var saved = await WMTemplateDocument.LoadAsync(package.Path);
            Assert.Equal(secondSlot.Crop.Settings, saved.PosterManifest.AssetSlots[1].Crop.Settings);
            Assert.All(WMCollageTemplate.Frames(saved), f => Assert.True(string.IsNullOrEmpty(f.Path)));
            using (var cover = SKBitmap.Decode(Path.Combine(Path.GetDirectoryName(package.Path)!, WMTemplateStore.CollagePreviewFile)))
            {
                Assert.True(cover.GetPixel(cover.Width / 4, cover.Height / 4).Red > 240);
                Assert.True(cover.GetPixel(3 * cover.Width / 4, cover.Height / 4).Blue > 240);
            }
            Click(Button(designer, "退出编辑"));
            await Until(() => Current() is null);

            window.UpdateLayout();
            await Until(() => page.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "直接进入"));
            Click(Button(page, "直接进入"));
            await Until(() => Current() is not null);
            window.UpdateLayout();
            await Until(() => canvas.IsHitTestVisible && canvas.CurrentFrame?.Layers.Count >= 2);
            var previewFrame = WMCollageTemplate.Frames(canvas.Editor!.Draft)[1];
            var bounds = canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == previewFrame.ID).Bounds;
            var center = canvas.TranslatePoint(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2)
                .Transform(canvas.ViewTransform), window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            await Until(() => File.Exists(previewFrame.Path));
            await Until(() => canvas.IsHitTestVisible && window.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "更换照片" && b.IsEffectivelyVisible));
            var history = canvas.Editor.HistoryCount;
            var slot = WMPosterAssetSlots.Find(canvas.Editor.Draft, previewFrame)!;
            var initialCrop = slot.GetCropSettings(240, 80);
            // Start away from the first click so the native input is a drag, not a double-click.
            var start = center + new Vector(0, 16);
            var end = start + new Vector(25, 0);
            window.MouseMove(start);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Vector(12, 0), RawInputModifiers.LeftMouseButton);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            Assert.True(slot.GetCropSettings(240, 80).CenterX < initialCrop.CenterX);
            Assert.Equal(0, previewFrame.Style.Transform.OffsetXPercent);
            Assert.Equal(history + 1, canvas.Editor.HistoryCount);
            var before = fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode);
            using var pixels = await ExportPreviewAsync();
            Assert.Equal(1920, pixels.Width);
            Assert.Equal(1440, pixels.Height);
            Assert.Equal(SKColors.White, pixels.GetPixel(pixels.Width / 4, pixels.Height / 4));
            var croppedCenter = pixels.GetPixel((int)(pixels.Width * .73), (int)(pixels.Height * .27));
            var expectedRed = slot.GetCropSettings(240, 80).CenterX * 240;
            Assert.InRange((double)croppedCenter.Red, expectedRed - 3, expectedRed + 3);
            Assert.Equal(255, croppedCenter.Blue);
            Assert.Equal(before + 1, fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));

            Click(Button(designer, "退出预览"));
            await Until(() => Field<DesktopConfirmDialog?>(window, "confirmationDialog") is { IsOpen: true });
            window.UpdateLayout();
            Click(Button(Field<DesktopConfirmDialog>(window, "confirmationDialog"), "确定"));
            await Until(() => Current() is null && page.IsEffectivelyVisible);
            window.UpdateLayout();
            Click(Button(page, "选图使用"));
            await Until(() => Current() is not null);
            await Until(() => canvas.IsHitTestVisible && !Field<bool>(window, "editingApplied"));
            window.UpdateLayout();
            await Until(() => WMCollageTemplate.Frames(canvas.Editor!.Draft).All(f => File.Exists(f.Path)));
            window.UpdateLayout();
            frames = WMCollageTemplate.Frames(canvas.Editor!.Draft);
            var firstPhoto = frames[0].Path;
            Field<TemplateComponentPalette>(window, "appliedComponents").ExpandPinned();
            window.UpdateLayout();
            var tree = Field<DesignerLayerTree>(window, "appliedLayers");
            Assert.Contains(tree.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == Path.GetFileName(firstPhoto));
            var handle = tree.GetVisualDescendants().OfType<Border>().Single(b => AutomationProperties.GetAutomationId(b) == "drag-" + frames[0].ID);
            var tail = tree.GetVisualDescendants().OfType<Border>().Single(b => AutomationProperties.GetAutomationId(b) == "layer-drop-slot-root-2");
            var destination = tail.TranslatePoint(new Rect(tail.Bounds.Size).Center, window)!.Value;
            var grip = handle.TranslatePoint(new Rect(handle.Bounds.Size).Center, window)!.Value;
            window.MouseDown(grip, MouseButton.Left);
            window.MouseMove(destination, RawInputModifiers.LeftMouseButton);
            window.MouseUp(destination, MouseButton.Left);
            Assert.Equal(firstPhoto, frames[1].Path);
            Assert.Equal(secondSlot.Crop.Settings, WMPosterAssetSlots.Find(canvas.Editor.Draft, frames[1])!.Crop.Settings);
            using var swapped = await ExportPreviewAsync(useShortcut: true);
            var firstCenter = swapped.GetPixel((int)(swapped.Width * .27), (int)(swapped.Height * .27));
            Assert.InRange((int)firstCenter.Red, 117, 122);
            Assert.Equal(255, firstCenter.Blue);
            Assert.Equal(SKColors.Red, swapped.GetPixel(3 * swapped.Width / 4, swapped.Height / 4));
        }
        finally
        {
            Field<DesktopConfirmDialog?>(window, "confirmationDialog")?.RequestClose();
            Current()?.MarkSaved();
        }

        async Task<SKBitmap> ExportPreviewAsync(bool useShortcut = false)
        {
            var editor = Current()!;
            var footer = Field<DesktopAppliedTemplateFooter>(window, "appliedFooter");
            var actions = footer.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible)
                .Select(AutomationProperties.GetName).ToArray();
            Assert.Equal(new[] { "退出预览", "另存为新模板" }, actions);
            var exportButton = Assert.IsAssignableFrom<Button>(Field<Border>(window, "exportFrame").Child);
            Assert.True(exportButton.IsEffectivelyVisible && exportButton.IsEffectivelyEnabled);
            if (useShortcut)
            {
                Field<TemplateCanvas>(window, "appliedCanvas").Focus();
                window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
                window.KeyReleaseQwerty(PhysicalKey.S, RawInputModifiers.Control);
            }
            else Click(exportButton);
            await Until(() => Field<DesktopExportDialog?>(window, "exportDialog") is { IsVisible: true });
            var dialog = Field<DesktopExportDialog>(window, "exportDialog");
            try
            {
                Assert.Equal("导出拼图", dialog.Title);
                var adapter = Field<IDesktopExportAdapter>(dialog.View, "adapter");
                await adapter.UpdateDraftAsync(adapter.Snapshot.Draft with
                {
                    Format = WMExportFormat.Png16, MaximumLongEdge = 1920,
                    Destination = WMExportDestinationKind.SystemPicker, DestinationDirectory = fixture.Root
                });
                var result = Assert.Single(await adapter.StartExportAsync(false, default));
                Assert.True(result.Status == WMExportItemStatus.Succeeded, result.ErrorMessage);
                Assert.True(File.Exists(result.DestinationHandle));
                return SKBitmap.Decode(result.DestinationHandle);
            }
            finally
            {
                await Until(() => dialog.CanClose && !dialog.View.IsBusy);
                dialog.Close();
                await Until(() => Field<DesktopExportDialog?>(window, "exportDialog") is null);
                Assert.Same(editor, Current());
                Assert.Empty(fixture.Host.Controller.State.Media);
            }
        }

        WMTemplateEditorState? Current() => Field<WMTemplateEditorState?>(window, "directTemplateEditor");
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    }
}
