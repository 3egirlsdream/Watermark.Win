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
    public async Task CollageLibraryCreatesEmptyTemplateAndGeneratesOnePhotoFromSparseAssignment()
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
            await Until(() => designer.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "调整裁切位置"));
            Click(Button(designer, "调整裁切位置"));
            window.UpdateLayout();
            var crop = designer.GetVisualDescendants().OfType<DesktopPosterAssetEditor>().Single();
            Click(crop.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b)?.Split(" (")[0] == "水平翻转"));
            Click(Button(crop, "完成"));
            await Until(() => !canvas.Editor.IsTransactionActive);
            var secondSlot = WMPosterAssetSlots.Find(draft, frames[1])!;
            Assert.True(secondSlot.Crop.Settings!.FlipHorizontal);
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
            Click(Button(designer, "生成拼图"));
            await Until(() => Current() is null && fixture.Host.Controller.State.Media.Count == 1);
            var output = Assert.Single(fixture.Host.Controller.State.Media);
            using var pixels = SKBitmap.Decode(output.Artifact.FilePath);
            Assert.Equal(SKColors.White, pixels.GetPixel(pixels.Width / 4, pixels.Height / 4));
            var croppedCenter = pixels.GetPixel((int)(pixels.Width * .73), (int)(pixels.Height * .27));
            var expectedRed = (1 - slot.GetCropSettings(240, 80).CenterX) * 240; // The saved frame is flipped horizontally.
            Assert.InRange((double)croppedCenter.Red, expectedRed - 3, expectedRed + 3);
            Assert.Equal(255, croppedCenter.Blue);
            Assert.Equal(before + 1, fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));

            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板");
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
            Click(Button(designer, "生成拼图"));
            await Until(() => Current() is null && fixture.Host.Controller.State.Media.Count == 2);
            var reordered = fixture.Host.Controller.State.Media.Single(m => m.Id != output.Id);
            using var swapped = SKBitmap.Decode(reordered.Artifact.FilePath);
            var firstCenter = swapped.GetPixel((int)(swapped.Width * .27), (int)(swapped.Height * .27));
            Assert.InRange((int)firstCenter.Red, 117, 122);
            Assert.Equal(255, firstCenter.Blue);
            Assert.Equal(SKColors.Red, swapped.GetPixel(3 * swapped.Width / 4, swapped.Height / 4));
        }
        finally { Current()?.MarkSaved(); }

        WMTemplateEditorState? Current() => Field<WMTemplateEditorState?>(window, "directTemplateEditor");
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    }
}
