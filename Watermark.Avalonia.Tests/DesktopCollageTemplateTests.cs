using Avalonia.Automation;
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
    public async Task CollageLibraryCreatesEmptyTemplateAndGeneratesOnePhotoFromSparseAssignment()
    {
        var first = new PosterSource("red", SKColors.Red);
        var second = new PosterSource("blue", SKColors.Blue);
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
            Click(Button(page, "新建模板"));
            await Until(() => Current() is not null);
            window.UpdateLayout();
            var designer = Current()!;
            var canvas = designer.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            Click(Button(designer, "添加占位框"));
            Click(Button(designer, "添加占位框"));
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
            Click(Button(designer, "保存"));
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
            Click(Button(designer, "返回上一页"));
            await Until(() => Current() is null);

            window.UpdateLayout();
            await Until(() => page.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "直接进入"));
            Click(Button(page, "直接进入"));
            await Until(() => Current() is not null);
            window.UpdateLayout();
            designer = Current()!;
            var chooseLast = designer.GetVisualDescendants().OfType<Button>().Where(b => AutomationProperties.GetName(b) == "选图").Last();
            Click(chooseLast);
            canvas = designer.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            await Until(() => File.Exists(WMCollageTemplate.Frames(canvas.Editor!.Draft)[1].Path));
            var before = fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode);
            Click(Button(designer, "生成拼图"));
            await Until(() => Current() is null && fixture.Host.Controller.State.Media.Count == 1);
            var output = Assert.Single(fixture.Host.Controller.State.Media);
            using var pixels = SKBitmap.Decode(output.Artifact.FilePath);
            Assert.Equal(SKColors.White, pixels.GetPixel(pixels.Width / 4, pixels.Height / 4));
            Assert.Equal(SKColors.Blue, pixels.GetPixel(3 * pixels.Width / 4, pixels.Height / 4));
            Assert.Equal(before + 1, fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));

            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板");
            window.UpdateLayout();
            Click(Button(page, "选图使用"));
            await Until(() => Current() is not null);
            designer = Current()!;
            window.UpdateLayout();
            canvas = designer.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            await Until(() => WMCollageTemplate.Frames(canvas.Editor!.Draft).All(f => File.Exists(f.Path)));
            window.UpdateLayout();
            frames = WMCollageTemplate.Frames(canvas.Editor!.Draft);
            var firstPhoto = frames[0].Path;
            var handle = designer.GetVisualDescendants().OfType<Border>().Single(b => AutomationProperties.GetName(b) == "拖动第 2 张照片");
            using var transfer = new DataTransfer();
            var format = DataFormat.CreateStringApplicationFormat("com.3egirlsdream.watermark.collage-frame");
            transfer.Add(DataTransferItem.Create(format, frames[0].ID));
            handle.RaiseEvent(new DragEventArgs(DragDrop.DropEvent, transfer, handle, default, KeyModifiers.None));
            Assert.Equal(firstPhoto, frames[1].Path);
            Assert.Equal(secondSlot.Crop.Settings, WMPosterAssetSlots.Find(canvas.Editor.Draft, frames[1])!.Crop.Settings);
            Click(Button(designer, "生成拼图"));
            await Until(() => Current() is null && fixture.Host.Controller.State.Media.Count == 2);
            var reordered = fixture.Host.Controller.State.Media.Single(m => m.Id != output.Id);
            using var swapped = SKBitmap.Decode(reordered.Artifact.FilePath);
            Assert.Equal(SKColors.Blue, swapped.GetPixel(swapped.Width / 4, swapped.Height / 4));
            Assert.Equal(SKColors.Red, swapped.GetPixel(3 * swapped.Width / 4, swapped.Height / 4));
        }
        finally { if (Current() is { } remaining) await remaining.DisposeAsync(); }

        DesktopTemplateDesigner? Current() => Field<DesktopTemplateDesignerDialog?>(window, "collageDesigner")?.Designer;
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    }
}
