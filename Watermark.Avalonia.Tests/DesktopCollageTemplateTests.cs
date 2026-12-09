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
            Assert.True(Field<DesktopCollageSidebar>(window, "collageSidebar").IsEffectivelyVisible);
            Assert.False(Field<TemplateComponentPalette>(window, "appliedComponents").IsEffectivelyVisible);
            Assert.True(Button(window, "添加照片框").IsEffectivelyVisible);
            Click(Button(window, "添加照片框"));
            await Until(() => HasAction("选择照片"));
            Assert.DoesNotContain(inspector.GetVisualDescendants(), c => c is InspectorResourceField);
            Assert.False(HasAction("选择背景图片"));
            Assert.Contains(inspector.GetVisualDescendants().OfType<TextBox>(), box => box.Text == "1:1");
            Assert.Contains(inspector.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "比例预设 4:3");
            var tree = Field<DesignerLayerTree>(window, "appliedLayers");
            Assert.Contains(tree.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "未选照片" && text.IsEffectivelyVisible);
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
            var inspector = Field<TemplateInspector>(window, "appliedInspector");
            await Until(() => Field<DesktopCollageSidebar>(window, "collageSidebar").IsEnabled);
            var ratio = inspector.GetVisualDescendants().OfType<TextBox>().Single(box => AutomationProperties.GetName(box) == "画布比例");
            ratio.Text = "4:3";
            Assert.True(inspector.CommitPendingInputs());
            Assert.Equal("4:3", WMCollageTemplate.AspectLabel(canvas.Editor!.Draft.CanvasSizing));
            Click(Button(designer, "添加照片框"));
            Click(Button(designer, "添加照片框"));
            await Until(() => Button(designer, "批量选图").IsEffectivelyEnabled);
            Click(Button(designer, "批量选图"));
            await Until(() => WMCollageTemplate.Frames(canvas.Editor!.Draft).All(f => File.Exists(f.Path)));
            var frames = WMCollageTemplate.Frames(canvas.Editor!.Draft);
            Assert.Equal(2, frames.Count);
            var draft = canvas.Editor.Draft;
            Assert.Equal(2, draft.PosterManifest.AssetSlots.Count);
            window.UpdateLayout();
            Assert.DoesNotContain(designer.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "调整裁切位置");
            await Until(() => canvas.IsHitTestVisible && canvas.CurrentFrame?.Layers.Count >= 2);
            var photoBox = canvas.CurrentFrame!.Layers.Single(l => l.NodeId == frames[1].ID).Bounds;
            var wheelPoint = canvas.TranslatePoint(
                new Point(photoBox.X + photoBox.Width / 2, photoBox.Y + photoBox.Height / 2)
                    .Transform(canvas.ViewTransform), window)!.Value;
            var initialHistory = canvas.Editor.HistoryCount;
            var initialView = canvas.ViewTransform;
            // Dispatch one burst without pumping the headless input loop between its events.
            var pointer = new Pointer(1, PointerType.Mouse, true);
            var properties = new PointerPointProperties();
            for (ulong timestamp = 1; timestamp <= 2; timestamp++)
                canvas.RaiseEvent(new PointerWheelEventArgs(canvas, pointer, window, wheelPoint, timestamp,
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
            Assert.Equal(new[] { "另存为新模板", "导出拼图" }, actions);
            Assert.True(window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-collage-exit").IsEffectivelyVisible);
            Assert.False(window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-media-sidebar-toggle").IsEffectivelyVisible);
            Assert.False(window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-return-to-gallery").IsEffectivelyVisible);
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

    [AvaloniaFact]
    public async Task CollagePresetAndAspectPillsWorkCleanlyWithoutOccludingCanvas()
    {
        var samplePhoto = new WMPhotoImportSource("mountain.png", _ =>
        {
            using var image = new SKBitmap(400, 300);
            using var canvas = new SKCanvas(image);
            using var paint = new SKPaint
            {
                Shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0), new SKPoint(0, 300),
                    [SKColor.Parse("#6B7FA6"), SKColor.Parse("#D8C2D8"), SKColor.Parse("#1F3A52")],
                    [0f, 0.55f, 1f], SKShaderTileMode.Clamp)
            };
            canvas.DrawRect(0, 0, 400, 300, paint);
            using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
            return Task.FromResult<Stream>(new MemoryStream(bytes.ToArray()));
        });
        await using var fixture = await Fixture.Open(startEmpty: true,
            photoPickerFactory: (_, _) => new AssignmentPicker(() => [samplePhoto]));
        var window = fixture.Window;
        var captureDir = Environment.GetEnvironmentVariable("WM_CAPTURE_COLLAGE_UI_DIR");
        DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "新建拼图模板");
        var canvas = Field<TemplateCanvas>(window, "appliedCanvas");
        var inspector = Field<TemplateInspector>(window, "appliedInspector");
        var sidebar = Field<DesktopCollageSidebar>(window, "collageSidebar");
        await Until(() => canvas.Editor is not null && canvas.IsHitTestVisible && sidebar.IsEnabled);
        var editor = canvas.Editor!;
        try
        {
            // Apply "左一右二" preset from docked left sidebar
            Click(Button(sidebar, "应用版式 左一右二"));
            await Until(() => WMCollageTemplate.Frames(editor.Draft).Count == 3);
            Assert.Equal("照片框 1", WMCollageTemplate.Frames(editor.Draft)[0].Name);
            Assert.Equal(WMCollageTemplate.Frames(editor.Draft)[0].ID, editor.SelectedControlId);

            // Click 4:3 aspect preset pill directly in right inspector
            Click(Button(inspector, "比例预设 4:3"));
            await Until(() => WMCollageTemplate.AspectLabel(editor.Draft.CanvasSizing) == "4:3");
            await Until(() => inspector.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "选择槽位照片"));

            // Fill first photo frame via inspector card button
            Click(Button(inspector, "选择槽位照片"));
            await Until(() => File.Exists(WMCollageTemplate.Frames(editor.Draft)[0].Path));
            await Until(() => canvas.CurrentFrame?.Layers.Count >= 3);
            window.UpdateLayout();

            // Select second (empty) frame so we see both filled frame + empty wireframe + inspector
            editor.Select(WMCollageTemplate.Frames(editor.Draft)[1].ID);
            await Until(() => editor.SelectedControlId == WMCollageTemplate.Frames(editor.Draft)[1].ID);
            window.UpdateLayout();

            if (!string.IsNullOrEmpty(captureDir))
            {
                Directory.CreateDirectory(captureDir);
                using var designerFrame = window.CaptureRenderedFrame();
                designerFrame?.Save(Path.Combine(captureDir, "collage-designer.png"));
            }

            // Save template and inspect Template Library Collage tab
            Click(Button(window, "保存模板"));
            var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
            await Until(() => library.Library.Templates.Any(t => t.ID == editor.Draft.ID) && !editor.IsDirty);
            Click(Button(window, "退出编辑"));
            await Until(() => Field<WMTemplateEditorState?>(window, "directTemplateEditor") is null);

            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板");
            var page = Field<TemplateLibraryControls>(window, "templatePage");
            await Until(() => page.IsEffectivelyVisible && page.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "拼图模板"));
            window.UpdateLayout();
            Click(Button(page, "拼图模板"));
            await Until(() => page.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "选图使用"));
            window.UpdateLayout();

            if (!string.IsNullOrEmpty(captureDir))
            {
                using var libraryFrame = window.CaptureRenderedFrame();
                libraryFrame?.Save(Path.Combine(captureDir, "collage-library.png"));
            }
        }
        finally { editor.MarkSaved(); }

        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    }

    [AvaloniaFact]
    public async Task GalleryContextMenu_ApplyCollage_HoverPreviewsAndOpensMainPreviewForEditAndExport()
    {
        var replacement = new WMPhotoImportSource("replacement.png", _ =>
        {
            using var image = new SKBitmap(300, 100);
            for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
                image.SetPixel(x, y, new SKColor((byte)(x * 255 / image.Width), 120, 220));
            using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
            return Task.FromResult<Stream>(new MemoryStream(bytes.ToArray()));
        });
        await using var fixture = await Fixture.Open(startEmpty: true,
            photoPickerFactory: (_, _) => new AssignmentPicker(() => [replacement]));
        var window = fixture.Window;
        var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");

        // Save a 2-frame collage template into the library
        var template = WMCollageTemplate.Create();
        template.Name = "双图拼图";
        WMCollageTemplate.SetAspect(template.CanvasSizing, new WMAspectRatio { Width = 4, Height = 3 });
        WMCollageTemplate.ApplyPreset(template, WMCollageTemplate.Presets[0]);
        await library.SaveForEditorAsync(template);
        await library.Library.RefreshChangedAsync();

        // Create two real photos and import them into the gallery / workspace
        var photo1 = Path.Combine(fixture.Root, "p1.png");
        var photo2 = Path.Combine(fixture.Root, "p2.png");
        WriteGradientPhoto(photo1, new SKColor(220, 60, 60), new SKColor(180, 30, 80));
        WriteGradientPhoto(photo2, new SKColor(40, 120, 220), new SKColor(30, 70, 170));
        await fixture.Host.Controller.ImportMediaAsync([
            new WMPhotoImportSource("p1.png", _ => Task.FromResult<Stream>(File.OpenRead(photo1)), localPath: photo1),
            new WMPhotoImportSource("p2.png", _ => Task.FromResult<Stream>(File.OpenRead(photo2)), localPath: photo2)
        ]);
        await Until(() => fixture.Host.Controller.State.Media.Count == 2);
        await fixture.Host.Controller.SetAllMediaSelectionAsync(false, fixture.Host.Controller.State.SessionGeneration);
        await Until(() => !Field<DesktopMediaStrip>(window, "mediaPane").SelectedVisibleRows.Any());
        window.UpdateLayout();

        // Right-click menu on asset should contain "应用拼图" with our collage template
        var mediaId = fixture.Host.Controller.State.Media[0].Id;
        var createAssetCommands = typeof(PhotoWorkspaceWindow).GetMethod("CreateAssetCommands",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var commands = Assert.IsAssignableFrom<IReadOnlyList<Control>>(createAssetCommands.Invoke(window, [mediaId]));
        var applyCollage = Assert.Single(commands.OfType<MenuItem>(),
            m => AutomationProperties.GetAutomationId(m) == "desktop-media-apply-collage");
        var option = Assert.Single(applyCollage.Items.OfType<MenuItem>(),
            m => AutomationProperties.GetAutomationId(m) == "desktop-media-collage-option");
        Assert.Equal("双图拼图", option.Header);

        // Trigger hover preview on the collage template option -> assetHoverPanel renders and becomes visible
        var hoverAnchor = new Border { Width = 140, Height = 28, HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top, Margin = new Thickness(40, 120, 0, 0) };
        var hoverLayer = Field<Canvas>(window, "assetHoverLayer");
        hoverLayer.Children.Add(hoverAnchor);
        window.UpdateLayout();
        var showHover = typeof(PhotoWorkspaceWindow).GetMethod("ShowCollageHoverAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var hoverTask = (Task)showHover.Invoke(window, [fixture.Host.Controller.State.SessionGeneration, mediaId, new[] { photo1, photo2 },
            library.Library.Templates.Single(t => t.ID == template.ID), hoverAnchor])!;
        await hoverTask;
        var hoverPanel = Field<Border>(window, "assetHoverPanel");
        var hoverImage = Field<Image>(window, "assetHoverImage");
        Assert.True(hoverPanel.IsVisible);
        Assert.NotNull(hoverImage.Source);
        hoverLayer.Children.Remove(hoverAnchor);

        // Clicking the collage menu option opens main window Collage Preview with photo pre-filled
        option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var canvas = Field<TemplateCanvas>(window, "appliedCanvas");
        await Until(() => Field<WMTemplateEditorState?>(window, "directTemplateEditor") is not null
            && canvas.IsHitTestVisible && canvas.CurrentFrame?.Layers.Count >= 2);
        var editor = Field<WMTemplateEditorState>(window, "directTemplateEditor");
        try
        {
            var frames = WMCollageTemplate.Frames(editor.Draft);
            Assert.Equal(2, frames.Count);
            Assert.True(File.Exists(frames[0].Path));
            Assert.True(string.IsNullOrEmpty(frames[1].Path));

            // Top-left exit button is visible; media sidebar toggle & top-right return-to-gallery are hidden
            var topExit = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-collage-exit");
            var sidebarToggle = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-media-sidebar-toggle");
            var galleryReturn = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-return-to-gallery");
            Assert.True(topExit.IsEffectivelyVisible);
            Assert.Equal("退出预览", AutomationProperties.GetName(topExit));
            Assert.False(sidebarToggle.IsEffectivelyVisible);
            Assert.False(galleryReturn.IsEffectivelyVisible);

            // Modify photo in frame 2 via canvas click, then pan photo position
            var bounds2 = canvas.CurrentFrame!.Layers.Single(l => l.NodeId == frames[1].ID).Bounds;
            var center2 = canvas.TranslatePoint(new Point(bounds2.X + bounds2.Width / 2, bounds2.Y + bounds2.Height / 2)
                .Transform(canvas.ViewTransform), window)!.Value;
            window.MouseDown(center2, MouseButton.Left);
            window.MouseUp(center2, MouseButton.Left);
            await Until(() => File.Exists(frames[1].Path));

            var slot2 = WMPosterAssetSlots.Find(editor.Draft, frames[1])!;
            var cropBefore = slot2.GetCropSettings(300, 100);
            var start = center2 + new Vector(0, 14);
            window.MouseMove(start);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Vector(20, 0), RawInputModifiers.LeftMouseButton);
            window.MouseUp(start + new Vector(20, 0), MouseButton.Left);
            Assert.True(slot2.GetCropSettings(300, 100).CenterX < cropBefore.CenterX);

            var captureDir = Environment.GetEnvironmentVariable("WM_CAPTURE_COLLAGE_UI_DIR");
            if (!string.IsNullOrEmpty(captureDir))
            {
                Directory.CreateDirectory(captureDir);
                window.UpdateLayout();
                using var previewShot = window.CaptureRenderedFrame();
                previewShot?.Save(Path.Combine(captureDir, "collage-preview-from-menu.png"));
            }

            // Export directly from preview footer button "导出拼图"
            var exportBtn = Button(window, "导出拼图");
            Assert.True(exportBtn.IsEffectivelyVisible && exportBtn.IsEffectivelyEnabled);
            exportBtn.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            await Until(() => Field<DesktopExportDialog?>(window, "exportDialog") is { IsVisible: true });
            var dialog = Field<DesktopExportDialog>(window, "exportDialog");
            try
            {
                Assert.Equal("导出拼图", dialog.Title);
                var adapter = Field<IDesktopExportAdapter>(dialog.View, "adapter");
                await adapter.UpdateDraftAsync(adapter.Snapshot.Draft with
                {
                    Format = WMExportFormat.Jpeg8, MaximumLongEdge = 1200,
                    Destination = WMExportDestinationKind.SystemPicker, DestinationDirectory = fixture.Root
                });
                var result = Assert.Single(await adapter.StartExportAsync(false, default));
                Assert.True(result.Status == WMExportItemStatus.Succeeded, result.ErrorMessage);
                Assert.True(File.Exists(result.DestinationHandle));
            }
            finally
            {
                await Until(() => dialog.CanClose && !dialog.View.IsBusy);
                dialog.Close();
                await Until(() => Field<DesktopExportDialog?>(window, "exportDialog") is null);
            }

            // Exit via unified top-left exit button
            editor.MarkSaved();
            topExit.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            await Until(() => Field<WMTemplateEditorState?>(window, "directTemplateEditor") is null);
            Assert.False(topExit.IsEffectivelyVisible);
        }
        finally
        {
            Field<WMTemplateEditorState?>(window, "directTemplateEditor")?.MarkSaved();
        }

        static void WriteGradientPhoto(string path, SKColor start, SKColor end)
        {
            using var image = new SKBitmap(320, 240);
            using var c = new SKCanvas(image);
            using var paint = new SKPaint
            {
                Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(320, 240), [start, end], SKShaderTileMode.Clamp)
            };
            c.DrawRect(0, 0, 320, 240, paint);
            using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, bytes.ToArray());
        }
    }
}
