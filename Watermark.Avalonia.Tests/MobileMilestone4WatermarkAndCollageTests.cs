using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Studios;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Storage = Watermark.Avalonia.Tests.MobileMilestone2GalleryTests.Storage;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileMilestone4WatermarkAndCollageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"litograph-m4-{Guid.NewGuid():N}");

    [AvaloniaFact]
    public async Task EphemeralWorkspacePreservesSelectionOrderAndDeletesItsOnlySession()
    {
        var photos = Photos(2).Reverse().ToArray();
        var storage = new Storage { Materialize = photo => photo.SourceUriOrPath };
        await using var primary = new WMNativeWorkspaceHost(Path.Combine(root, "workspaces"));
        var workspace = await MobileEphemeralWorkspace.CreateAsync(root, "watermark", photos, storage, new Sink(root), true);
        try
        {
            Assert.StartsWith(Path.Combine(root, "ephemeral", "watermark-"), workspace.DirectoryPath);
            Assert.Equal(2, storage.Materializations);
            Assert.Equal(photos.Select(photo => photo.SourceUriOrPath), workspace.LocalPaths);
            Assert.Equal(photos, workspace.Host.Controller.State.Media.Select(media => workspace.EntryByMediaId[media.Id]));
            Assert.Empty(await primary.Sessions.ListRecentEntriesAsync());
        }
        finally
        {
            await Task.WhenAll(workspace.DisposeAsync().AsTask(), workspace.DisposeAsync().AsTask());
        }
        Assert.False(Directory.Exists(workspace.DirectoryPath));
        Assert.Empty(await primary.Sessions.ListRecentEntriesAsync());
        Assert.All(photos, photo => Assert.True(File.Exists(photo.SourceUriOrPath)));

        using var cancellation = new CancellationTokenSource();
        var interrupted = new Storage { Materialize = photo => { cancellation.Cancel(); return photo.SourceUriOrPath; } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            MobileEphemeralWorkspace.CreateAsync(root, "collage", photos, interrupted, new Sink(root), false, cancellation.Token));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(root, "ephemeral")));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocalWatermarkWithLegacyShortColorOpensExportFromToolbar(bool showCanvas)
    {
        var photos = Photos(1);
        var template = new WMCanvas
        {
            Name = "经典水印相框", LayoutSchemaVersion = 2, BackgroundColor = "#FFF",
            ImageProperties = new WMImage { Show = true },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary }
        };
        WMPosterAssetSlots.EnsurePrimary(template);
        var package = Path.Combine(root, "library", "Templates", template.ID);
        Directory.CreateDirectory(package);
        await File.WriteAllTextAsync(Path.Combine(package, "config.json"), Global.CanvasSerialize(template));

        await using var fixture = await OpenGalleryAsync(photos, new Sink(root));
        await SelectAsync(fixture, photos);
        Click(fixture.Shell, "加水印");
        var window = fixture.Window;
        await UntilAsync(window, () => fixture.Shell.CurrentPage is MobileWatermarkStudioPage);
        var page = Assert.IsType<MobileWatermarkStudioPage>(fixture.Shell.CurrentPage);
        await page.Initialization;
        await UntilAsync(window, () => Find(page, template.Name) is not null);
        Click(page, template.Name);
        await UntilAsync(window, () => !page.IsBusy && page.Editor?.Draft.ID == template.ID);
        if (showCanvas)
            Click(page, "画布");

        Pump(window);
        var export = ButtonByName(page, "导出水印");
        Assert.True(export.IsEffectivelyEnabled);
        var center = export.TranslatePoint(new Point(export.Bounds.Width / 2, export.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        await UntilAsync(window, () => fixture.Shell.Dialogs.GetVisualDescendants().OfType<MobileExportSheet>()
            .Any(sheet => FindStart(sheet) is { IsEffectivelyEnabled: true }));
        Assert.Equal("#FFF", page.Editor!.Draft.BackgroundColor);
        Assert.DoesNotContain(fixture.Shell.Dialogs.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "关闭导出");
        Assert.True(fixture.Shell.Dialogs.TryHandleBack());
        await UntilAsync(window, () => fixture.Shell.Dialogs.Count == 0 && !page.IsBusy);
    }

    [AvaloniaFact]
    public async Task WatermarkDrawerRouteSupportsBatchNudgeExifCompareAndExport()
    {
        var photos = Photos(2);
        var sink = new Sink(root);
        await using var fixture = await OpenGalleryAsync(photos, sink);
        await SelectAsync(fixture, photos);
        Click(fixture.Shell, "加水印");
        var window = fixture.Window;
        await UntilAsync(window, () => fixture.Shell.CurrentPage is MobileWatermarkStudioPage);
        var page = Assert.IsType<MobileWatermarkStudioPage>(fixture.Shell.CurrentPage);
        await page.Initialization;
        Pump(window);
        var session = Assert.IsType<MobileEphemeralWorkspace>(page.Session);
        var template = new WMCanvas
        {
            Name = "行旅水印", LayoutSchemaVersion = 2, ImageProperties = new WMImage { Show = true },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary }
        };
        WMPosterAssetSlots.EnsurePrimary(template);
        Assert.True(page.Canvas.MobileStyle);
        await page.UseTemplateAsync(template);
        Assert.Equal(template.ID, page.Editor?.Draft.ID);
        page.Undo();
        Assert.NotEqual(template.ID, page.Editor?.Draft.ID);
        page.Redo();
        Assert.Equal(template.ID, page.Editor?.Draft.ID);
        var toggle = page.GetVisualDescendants().OfType<ToggleSwitch>()
            .Single(item => AutomationProperties.GetName(item) == "套用全部 (2)");
        toggle.IsChecked = true;
        Assert.True(page.ApplyToAll);

        Click(page, "添加");
        Pump(window);
        Click(page, "文字");
        await UntilAsync(window, () => page.Editor?.SelectedControlId is not null);
        var editor = Assert.IsType<WMTemplateEditorState>(page.Editor);
        var id = editor.SelectedControlId!;
        await page.WaitForCanvasAsync();
        Pump(window);
        Click(page, "微调");
        Pump(window);
        var nudge = Assert.Single(page.GetVisualDescendants().OfType<MobileNudgePad>());
        var before = Assert.IsType<WMText>(WMControlTree.Find(editor.Draft, id)).Style.Transform.OffsetXPercent;
        var count = editor.HistoryCount;
        nudge.SetStep(5);
        Assert.True(nudge.Begin(1, 0));
        nudge.Repeat();
        nudge.Repeat();
        nudge.Finish();
        Assert.Equal(count + 1, editor.HistoryCount);
        Assert.True(Assert.IsType<WMText>(WMControlTree.Find(editor.Draft, id)).Style.Transform.OffsetXPercent > before);
        page.Undo();
        Assert.Equal(before, Assert.IsType<WMText>(WMControlTree.Find(editor.Draft, id)).Style.Transform.OffsetXPercent);
        page.Redo();

        Click(page, "改字");
        await UntilAsync(window, () => fixture.Shell.Dialogs.GetVisualDescendants().OfType<MobileTextEditSheet>().Any());
        var sheet = Assert.Single(fixture.Shell.Dialogs.GetVisualDescendants().OfType<MobileTextEditSheet>());
        sheet.Input.Text = "相机档案 ";
        sheet.Input.SelectionStart = sheet.Input.SelectionEnd = sheet.Input.Text.Length;
        Click(sheet, "相机品牌");
        Click(sheet, "确认");
        await UntilAsync(window, () => Assert.IsType<WMText>(WMControlTree.Find(editor.Draft, id)).Exifs.Any(exif => exif.Key == "Make"));

        Pump(window);
        var compare = ButtonByName(page, "按住对比原图");
        var point = compare.TranslatePoint(new Point(compare.Bounds.Width / 2, compare.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        Assert.True(page.IsComparingOriginal);
        Assert.False(page.Canvas.IsVisible);
        window.MouseUp(point, MouseButton.Left);
        Assert.False(page.IsComparingOriginal);
        Assert.True(page.Canvas.IsVisible);

        page.Canvas.SetZoom(2);
        var blank = page.Canvas.TranslatePoint(new Point(4, 4), window)!.Value;
        using (var finger = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true))
        {
            for (var i = 0; i < 2; i++)
            {
                Touch(window, page.Canvas, finger, blank, InputElement.PointerPressedEvent);
                Touch(window, page.Canvas, finger, blank, InputElement.PointerReleasedEvent);
            }
        }
        Assert.Equal(1, page.Canvas.Zoom);

        window.Width = 900;
        Pump(window);
        Assert.True(page.Canvas.Bounds.Width <= 581, "Wide layout reserves a 320dp side panel.");
        window.Width = 393;
        Pump(window);
        await ExportAsync(fixture, page, "导出水印", sink, 2);
        Assert.All(session.Host.Controller.State.Media, media => Assert.Equal(template.ID, session.Host.Controller.GetMediaTemplateId(media.Id)));
        await page.SelectPhotoAsync(session.Host.Controller.State.Media[1].Id);
        Assert.Contains(editor.Draft.Children.OfType<WMText>(), text => text.Exifs.Any(exif => exif.Key == "Make"));
        Assert.True(await fixture.Shell.PopPageAsync());
        Assert.False(Directory.Exists(session.DirectoryPath));
        Assert.Equal(2, fixture.Shell.SelectedCount);
    }

    [AvaloniaFact]
    public async Task CollageMarketAppliesDownloadedLayoutWithoutChangingSelectedPhotos()
    {
        var template = MobileCollageGridPresets.ForPhotoCount(2)[0].Create();
        template.Name = "市场拼图";
        template.BackgroundColor = "#345678";
        var offer = new WMZipedTemplate { WatermarkId = template.ID, Name = template.Name };
        var photos = Photos(2);
        await using var fixture = await OpenGalleryAsync(photos, new Sink(root),
            query =>
            {
                Assert.Equal(WMTemplateMarketCategory.Collage, query.Category);
                return new(WMTemplateMarketplaceStatus.Succeeded, [offer]);
            },
            async item =>
            {
                Assert.Equal(template.ID, item.WatermarkId);
                var package = Path.Combine(root, "library", "Templates", template.ID);
                Directory.CreateDirectory(package);
                await File.WriteAllTextAsync(Path.Combine(package, "config.json"), Global.CanvasSerialize(template));
                return new(WMTemplateMarketplaceStatus.Succeeded);
            });
        await SelectAsync(fixture, photos);
        Click(fixture.Shell, "拼图");
        var window = fixture.Window;
        await UntilAsync(window, () => fixture.Shell.CurrentPage is MobileCollageStudioPage);
        var page = Assert.IsType<MobileCollageStudioPage>(fixture.Shell.CurrentPage);
        await page.Initialization;
        await page.WaitForCanvasAsync();
        Pump(window);
        var editor = Assert.IsType<WMTemplateEditorState>(page.Editor);
        var paths = WMCollageTemplate.Frames(editor.Draft).Select(frame => frame.Path).ToArray();
        Click(page, "模板市场");
        await UntilAsync(window, () => !page.IsBusy && (Find(page, "查看精选模板 " + template.Name) ?? Find(page, "查看模板 " + template.Name)) is not null);
        Assert.True(page.IsPanelExpanded);
        var marketCard = Find(page, "查看精选模板 " + template.Name) ?? Find(page, "查看模板 " + template.Name);
        Assert.NotNull(marketCard);
        marketCard.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        await UntilAsync(window, () => Find(fixture.Shell.Dialogs, "下载到本地") is not null);
        Click(fixture.Shell.Dialogs, "下载到本地");
        await UntilAsync(window, () => Find(fixture.Shell.Dialogs, "立即使用") is not null);
        Click(fixture.Shell.Dialogs, "立即使用");
        await UntilAsync(window, () => !page.IsBusy && editor.Draft.BackgroundColor == template.BackgroundColor);
        Assert.False(page.IsPanelExpanded);
        Assert.Equal(paths, WMCollageTemplate.Frames(editor.Draft).Select(frame => frame.Path));
        Assert.Equal(new[] { "Camera A", "Camera B" },
            WMCollageTemplate.Frames(editor.Draft).Select(frame => editor.Draft.Exif[frame.ID]["Make"]));
    }

    [AvaloniaFact]
    public async Task WatermarkMarketExpandsPanelSeparatesCollageAndRefreshesDownloadedList()
    {
        var photos = Photos(1);
        var template = new WMCanvas
        {
            ID = "WM-MKT-1", Name = "云端极简水印", LayoutSchemaVersion = 2,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary },
            ImageProperties = new() { Show = true },
            Children = [new WMText { ID = "T1", Name = "文字", Exifs = [new() { Prefix = "Test" }], Style = new() { Position = WMPosition.Absolute } }]
        };
        WMPosterAssetSlots.EnsurePrimary(template);
        var requestedCategories = new List<WMTemplateMarketCategory>();
        await using var fixture = await OpenGalleryAsync(photos, new Sink(root),
            query =>
            {
                requestedCategories.Add(query.Category);
                return new(WMTemplateMarketplaceStatus.Succeeded,
                [
                    new WMZipedTemplate { WatermarkId = "COLLAGE-LEAK", Name = "误混入的三格拼图", CanvasType = Watermark.Shared.Enums.CanvasType.Split },
                    new WMZipedTemplate { WatermarkId = template.ID, Name = template.Name, UserDisplayName = "轻影", DownloadTimes = 12 }
                ]);
            },
            async item =>
            {
                var dir = Path.Combine(root, "library", "Templates", item.WatermarkId);
                Directory.CreateDirectory(dir);
                await File.WriteAllTextAsync(Path.Combine(dir, "config.json"), Global.CanvasSerialize(template));
                return new(WMTemplateMarketplaceStatus.Succeeded);
            });
        await SelectAsync(fixture, photos);
        Click(fixture.Shell, "加水印");
        var window = fixture.Window;
        await UntilAsync(window, () => fixture.Shell.CurrentPage is MobileWatermarkStudioPage);
        var page = Assert.IsType<MobileWatermarkStudioPage>(fixture.Shell.CurrentPage);
        await page.Initialization;
        Pump(window);

        Assert.False(page.IsPanelExpanded);
        Click(page, "模板市场");
        await UntilAsync(window, () => !page.IsBusy && (Find(page, "查看精选模板 " + template.Name) ?? Find(page, "查看模板 " + template.Name)) is not null);
        Assert.True(page.IsPanelExpanded);
        Assert.All(requestedCategories, cat => Assert.NotEqual(WMTemplateMarketCategory.Collage, cat));
        Assert.Null(Find(page, "市场分类 拼图"));
        Assert.NotNull(Find(page, "市场分类 推荐"));
        Assert.Null(Find(page, "查看精选模板 误混入的三格拼图"));
        Assert.Null(Find(page, "查看模板 误混入的三格拼图"));

        var card = Find(page, "查看精选模板 " + template.Name) ?? Find(page, "查看模板 " + template.Name);
        Assert.NotNull(card);
        card.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        await UntilAsync(window, () => Find(fixture.Shell.Dialogs, "下载到本地") is not null);
        Click(fixture.Shell.Dialogs, "下载到本地");
        await UntilAsync(window, () => Find(fixture.Shell.Dialogs, "立即使用") is not null);
        Assert.True(fixture.Shell.Dialogs.TryHandleBack());
        await UntilAsync(window, () => fixture.Shell.Dialogs.Count == 0);

        Click(page, "已下载");
        await UntilAsync(window, () => !page.IsPanelExpanded && Find(page, template.Name) is not null);
        Assert.NotNull(Find(page, template.Name));
    }

    [AvaloniaFact]
    public async Task CollageDrawerRouteEditsSlotsAndExportsPosterAndLinearThroughTheSameSheet()
    {
        var photos = Photos(3);
        var sink = new Sink(root);
        await using var fixture = await OpenGalleryAsync(photos, sink);
        await SelectAsync(fixture, photos);
        Click(fixture.Shell, "拼图");
        var window = fixture.Window;
        await UntilAsync(window, () => fixture.Shell.CurrentPage is MobileCollageStudioPage);
        var page = Assert.IsType<MobileCollageStudioPage>(fixture.Shell.CurrentPage);
        await page.Initialization;
        await page.WaitForCanvasAsync();
        Pump(window);
        var session = Assert.IsType<MobileEphemeralWorkspace>(page.Session);
        var editor = Assert.IsType<WMTemplateEditorState>(page.Editor);
        var slots = WMCollageTemplate.Frames(editor.Draft);
        Assert.Equal(3, slots.Count);
        Assert.Equal(new[] { "Camera A", "Camera B", "Camera C" }, slots.Select(slot => editor.Draft.Exif[slot.ID]["Make"]));
        var a = slots[0].ID;
        var b = slots[1].ID;
        var firstPath = slots[0].Path;
        var secondPath = slots[1].Path;
        var position = FramePoint(a);
        using (var finger = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true))
        {
            Touch(window, page.Canvas, finger, position, InputElement.PointerPressedEvent);
            Touch(window, page.Canvas, finger, position, InputElement.PointerReleasedEvent);
        }
        Assert.Equal(a, editor.SelectedControlId);
        Pump(window);
        Click(page, "互换");
        Assert.Equal(a, page.SwapSourceId);
        Assert.False(await fixture.Shell.PopPageAsync());
        Assert.Null(page.SwapSourceId);
        Click(page, "互换");
        var history = editor.HistoryCount;
        page.TapFrame(b);
        Assert.Equal(history + 1, editor.HistoryCount);
        Assert.Equal(secondPath, slots[0].Path);
        Assert.Equal(firstPath, slots[1].Path);
        Assert.Equal("Camera B", editor.Draft.Exif[a]["Make"]);
        Assert.Equal("Camera A", editor.Draft.Exif[b]["Make"]);
        Assert.Null(page.SwapSourceId);

        var c = slots[2].ID;
        var aPoint = FramePoint(a);
        var cPoint = FramePoint(c);
        using (var finger = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true))
        {
            Touch(window, page.Canvas, finger, aPoint, InputElement.PointerPressedEvent);
            await Task.Delay(390);
            Pump(window);
            Touch(window, page.Canvas, finger, cPoint, InputElement.PointerMovedEvent);
            Touch(window, page.Canvas, finger, cPoint, InputElement.PointerReleasedEvent);
        }
        Assert.Equal("Camera C", editor.Draft.Exif[a]["Make"]);
        Assert.Equal("Camera A", editor.Draft.Exif[b]["Make"]);
        Assert.Equal("Camera B", editor.Draft.Exif[c]["Make"]);

        Pump(window);
        Click(page, "裁切");
        await UntilAsync(window, () => fixture.Shell.Dialogs.GetVisualDescendants().OfType<CropCanvas>().Any());
        var slider = fixture.Shell.Dialogs.GetVisualDescendants().OfType<Slider>()
            .Single(field => AutomationProperties.GetName(field) == "槽位照片缩放");
        slider.Value = 2;
        Click(fixture.Shell.Dialogs, "确认裁切");
        await UntilAsync(window, () => WMPosterAssetSlots.Find(editor.Draft, slots[2])?.Crop.Settings?.VisibleWidth < 1);
        Pump(window);
        Click(page, "旋转");
        Assert.Equal(1, WMPosterAssetSlots.Find(editor.Draft, slots[2])?.Crop.Settings?.QuarterTurns);

        Click(page, "比例与间距");
        Pump(window);
        Click(page, "4:5");
        Assert.Equal("4:5", WMCollageTemplate.AspectLabel(editor.Draft.CanvasSizing));
        page.UpdateGrid(outer: 6, gap: 5, radius: 9);
        Assert.All(slots, slot => Assert.Equal(9, slot.ContainerProperties.CornerRadius));
        var swappedPaths = slots.Select(slot => slot.Path).ToArray();
        Click(page, "版式");
        Pump(window);
        Click(page, "上1下2");
        Assert.Equal(swappedPaths, WMCollageTemplate.Frames(editor.Draft).Select(slot => slot.Path));
        Assert.Equal("Camera C", editor.Draft.Exif[WMCollageTemplate.Frames(editor.Draft)[0].ID]["Make"]);
        await ExportAsync(fixture, page, "导出拼图", sink, 1);

        Click(page, "长图拼接");
        await page.PendingLinearPreview;
        Assert.True(page.IsLinear);
        var vertical = Output();
        Assert.True(vertical.Artifact.Height > vertical.Artifact.Width);
        var original = page.LinearOrder.ToArray();
        page.ChangeOrder(original[1], -1);
        Assert.Equal(new[] { original[1], original[0], original[2] }, page.LinearOrder);
        page.ChangeOrder(original[1], 1);
        Assert.Equal(original, page.LinearOrder);
        await page.ChangeDirection(WMCollageDirection.Horizontal);
        await page.PendingLinearPreview;
        var horizontal = Output();
        Assert.True(horizontal.Artifact.Width > horizontal.Artifact.Height);
        Assert.NotEqual(vertical.Id, horizontal.Id);
        await ExportAsync(fixture, page, "导出拼图", sink, 2);
        Assert.True(await fixture.Shell.PopPageAsync());
        Assert.False(Directory.Exists(session.DirectoryPath));

        WMWorkspaceMedia Output() => Assert.Single(session.Host.Controller.State.Media, item => item.Id == page.LinearMediaId);

        Point FramePoint(string id)
        {
            var bounds = page.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == id).Bounds;
            var point = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2).Transform(page.Canvas.ViewTransform);
            return page.Canvas.TranslatePoint(point, window)!.Value;
        }
    }

    [AvaloniaFact]
    public async Task CollageAndWatermark_AutoHideQuickToolbarOnTabSwitch_SupportPhotoPanPinch_AndLongPressLinearReorder()
    {
        var photos = Photos(3, 480, 340);
        var sink = new Sink(root);
        await using var fixture = await OpenGalleryAsync(photos, sink);
        await SelectAsync(fixture, photos);
        Click(fixture.Shell, "拼图");
        var window = fixture.Window;
        await UntilAsync(window, () => fixture.Shell.CurrentPage is MobileCollageStudioPage);
        var page = Assert.IsType<MobileCollageStudioPage>(fixture.Shell.CurrentPage);
        await page.Initialization;
        await page.WaitForCanvasAsync();
        Pump(window);

        var editor = Assert.IsType<WMTemplateEditorState>(page.Editor);
        var slots = WMCollageTemplate.Frames(editor.Draft);
        var frameA = slots[0];
        var slotA = WMPosterAssetSlots.Find(editor.Draft, frameA)!;

        // 1. Select frame on 版式 tab -> quick toolbar visible; switch to 比例与间距 -> auto-hides cleanly
        page.TapFrame(frameA.ID);
        Pump(window);
        Assert.True(page.IsSelectionToolbarVisible);
        var canvasHeightBefore = page.Canvas.Bounds.Height;
        Click(page, "比例与间距");
        Pump(window);
        Assert.False(page.IsSelectionToolbarVisible);
        Assert.Equal(canvasHeightBefore, page.Canvas.Bounds.Height, 1);
        Click(page, "装饰");
        Pump(window);
        Assert.False(page.IsSelectionToolbarVisible);
        Assert.Equal(canvasHeightBefore, page.Canvas.Bounds.Height, 1);
        Click(page, "版式");
        Pump(window);
        Assert.True(page.IsSelectionToolbarVisible);

        // 2. Two-finger pinch zoom inside selected collage frame + single-finger drag pan inside frame
        var boundsA = page.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == frameA.ID).Bounds;
        var centerA = new Point(boundsA.X + boundsA.Width / 2, boundsA.Y + boundsA.Height / 2).Transform(page.Canvas.ViewTransform);
        var centerWin = page.Canvas.TranslatePoint(centerA, window)!.Value;
        using (var f1 = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true))
        using (var f2 = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, false))
        {
            var p1Start = new Point(centerWin.X - 14, centerWin.Y);
            var p2Start = new Point(centerWin.X + 14, centerWin.Y);
            var p1End = new Point(centerWin.X - 34, centerWin.Y);
            var p2End = new Point(centerWin.X + 34, centerWin.Y);
            Touch(window, page.Canvas, f1, p1Start, InputElement.PointerPressedEvent);
            Touch(window, page.Canvas, f2, p2Start, InputElement.PointerPressedEvent);
            Touch(window, page.Canvas, f1, p1End, InputElement.PointerMovedEvent);
            Touch(window, page.Canvas, f2, p2End, InputElement.PointerMovedEvent);
            Touch(window, page.Canvas, f2, p2End, InputElement.PointerReleasedEvent);
            Touch(window, page.Canvas, f1, p1End, InputElement.PointerReleasedEvent);
        }
        Pump(window);
        var zoomed = slotA.Crop.Settings;
        Assert.NotNull(zoomed);
        Assert.True(zoomed!.VisibleWidth < 0.95 && zoomed.VisibleHeight < 0.95, $"Expected pinch zoom to crop in, got {zoomed}");

        var centerBeforePan = zoomed.CenterX;
        using (var finger = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true))
        {
            Touch(window, page.Canvas, finger, centerWin, InputElement.PointerPressedEvent);
            Touch(window, page.Canvas, finger, new Point(centerWin.X + 26, centerWin.Y + 12), InputElement.PointerMovedEvent);
            Touch(window, page.Canvas, finger, new Point(centerWin.X + 26, centerWin.Y + 12), InputElement.PointerReleasedEvent);
        }
        Pump(window);
        var panned = slotA.Crop.Settings;
        Assert.NotNull(panned);
        Assert.NotEqual(centerBeforePan, panned!.CenterX);

        // 3. Switch to Long-image stitching and long-press drag card 0 to slot 2, then drag card 2 back to slot 0
        Click(page, "长图拼接");
        await page.PendingLinearPreview;
        Pump(window);
        var beforeOrder = page.LinearOrder.ToArray();
        var props = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other);
        Border LinearCard(int index) => page.GetVisualDescendants().OfType<Border>()
            .Single(b => AutomationProperties.GetAutomationId(b) == $"linear-photo-{index}");

        var firstCard = LinearCard(0);
        var thirdCard = LinearCard(2);
        var startPt = firstCard.TranslatePoint(new Point(firstCard.Bounds.Width / 2, firstCard.Bounds.Height / 2), window)!.Value;
        var endPt = thirdCard.TranslatePoint(new Point(thirdCard.Bounds.Width / 2, thirdCard.Bounds.Height / 2), window)!.Value;
        using (var finger = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true))
        {
            firstCard.RaiseEvent(new PointerPressedEventArgs(firstCard, finger, window, startPt, 0, props, KeyModifiers.None));
            await Task.Delay(290);
            Pump(window);
            firstCard.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, firstCard, finger, window, endPt, 1, props, KeyModifiers.None));
            firstCard.RaiseEvent(new PointerReleasedEventArgs(firstCard, finger, window, endPt, 2, props, KeyModifiers.None, MouseButton.Left));
            Assert.Null(finger.Captured);
        }
        Pump(window);
        Assert.Equal(new[] { beforeOrder[1], beforeOrder[2], beforeOrder[0] }, page.LinearOrder);
        for (var i = 0; i < 3; i++)
        {
            var card = LinearCard(i);
            var transform = Assert.IsType<global::Avalonia.Media.TranslateTransform>(card.RenderTransform);
            Assert.Equal(0, transform.X);
            Assert.Equal(0, transform.Y);
            Assert.Equal(0, card.ZIndex);
        }

        // Second consecutive drag verifies the strip never gets stuck after drop
        var movedCard = LinearCard(2);
        var slot0Card = LinearCard(0);
        var start2 = movedCard.TranslatePoint(new Point(movedCard.Bounds.Width / 2, movedCard.Bounds.Height / 2), window)!.Value;
        var end2 = slot0Card.TranslatePoint(new Point(slot0Card.Bounds.Width / 2, slot0Card.Bounds.Height / 2), window)!.Value;
        using (var finger2 = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true))
        {
            movedCard.RaiseEvent(new PointerPressedEventArgs(movedCard, finger2, window, start2, 0, props, KeyModifiers.None));
            await Task.Delay(290);
            Pump(window);
            movedCard.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, movedCard, finger2, window, end2, 1, props, KeyModifiers.None));
            movedCard.RaiseEvent(new PointerReleasedEventArgs(movedCard, finger2, window, end2, 2, props, KeyModifiers.None, MouseButton.Left));
            Assert.Null(finger2.Captured);
        }
        Pump(window);
        Assert.Equal(beforeOrder, page.LinearOrder);
    }

    [AvaloniaFact]
    public async Task WatermarkStudio_BottomTabSwitch_KeepsStableCanvasHeight_AndAutoHidesSelectionToolbar()
    {
        var photos = Photos(1, 320, 240);
        var template = new WMCanvas
        {
            Name = "测试水印", LayoutSchemaVersion = 2, BackgroundColor = "#FFFFFFFF",
            ImageProperties = new WMImage { Show = true },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary },
            Children =
            [
                new WMText
                {
                    ID = "WM_TEXT", Name = "签名", FontFamily = Global.DefaultFont, FontSize = 3,
                    Exifs = [new() { Prefix = "Litograph" }],
                    Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(20), Width = WMStyleLength.Percent(40), Height = WMStyleLength.Auto() }
                }
            ]
        };
        WMPosterAssetSlots.EnsurePrimary(template);
        var package = Path.Combine(root, "library", "Templates", template.ID);
        Directory.CreateDirectory(package);
        await File.WriteAllTextAsync(Path.Combine(package, "config.json"), Global.CanvasSerialize(template));

        await using var fixture = await OpenGalleryAsync(photos, new Sink(root));
        await SelectAsync(fixture, photos);
        Click(fixture.Shell, "加水印");
        var window = fixture.Window;
        await UntilAsync(window, () => fixture.Shell.CurrentPage is MobileWatermarkStudioPage);
        var page = Assert.IsType<MobileWatermarkStudioPage>(fixture.Shell.CurrentPage);
        await page.Initialization;
        await UntilAsync(window, () => Find(page, template.Name) is not null);
        Click(page, template.Name);
        await UntilAsync(window, () => !page.IsBusy && page.Editor?.Draft.ID == template.ID);
        await page.WaitForCanvasAsync();
        Pump(window);

        var baseCanvasHeight = page.Canvas.Bounds.Height;
        Assert.True(baseCanvasHeight > 120);
        page.Editor!.Select("WM_TEXT");
        Pump(window);
        Assert.False(page.IsSelectionToolbarVisible);

        Click(page, "元素");
        Pump(window);
        Assert.True(page.IsSelectionToolbarVisible);
        Assert.Equal(baseCanvasHeight, page.Canvas.Bounds.Height, 1);

        Click(page, "画布");
        Pump(window);
        Assert.False(page.IsSelectionToolbarVisible);
        Assert.Equal(baseCanvasHeight, page.Canvas.Bounds.Height, 1);

        Click(page, "图层");
        Pump(window);
        Assert.True(page.IsSelectionToolbarVisible);
        Assert.Equal(baseCanvasHeight, page.Canvas.Bounds.Height, 1);

        Click(page, "模板");
        Pump(window);
        Assert.False(page.IsSelectionToolbarVisible);
        Assert.Equal(baseCanvasHeight, page.Canvas.Bounds.Height, 1);
    }

    private static void Touch(Window window, TemplateCanvas canvas, IPointer pointer, Point point, RoutedEvent routed)
    {
        var properties = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other);
        canvas.RaiseEvent(routed == InputElement.PointerPressedEvent
            ? new PointerPressedEventArgs(canvas, pointer, window, point, 0, properties, KeyModifiers.None)
            : routed == InputElement.PointerReleasedEvent
                ? new PointerReleasedEventArgs(canvas, pointer, window, point, 1, properties, KeyModifiers.None, MouseButton.Left)
                : new PointerEventArgs(routed, canvas, pointer, window, point, 1, properties, KeyModifiers.None));
    }

    private IReadOnlyList<MobilePhotoEntry> Photos(int count, int width = 96, int height = 68)
    {
        Directory.CreateDirectory(root);
        return Enumerable.Range(0, count).Select(i =>
        {
            var file = $"{(char)('a' + i)}.jpg";
            var path = Path.Combine(root, file);
            using var bitmap = new SKBitmap(width, height);
            bitmap.Erase(new SKColor((byte)(30 + i * 80), 50, 140));
            using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 94);
            var bytes = JpegMetadataHelper.AddExifMetadata(encoded.ToArray(),
                new WMPhotoMetadata { Make = $"Camera {(char)('A' + i)}" }, bitmap.Width, bitmap.Height);
            File.WriteAllBytes(path, bytes);
            return new MobilePhotoEntry(file, file, file, path, bytes.Length, 1, 1, ".jpg", false, null);
        }).ToArray();
    }

    private async Task<GalleryFixture> OpenGalleryAsync(IReadOnlyList<MobilePhotoEntry> photos, Sink sink,
        Func<WMTemplateMarketplaceQuery, WMTemplateMarketplacePageResult>? search = null,
        Func<WMZipedTemplate, Task<WMTemplateMarketplaceResult>>? download = null)
    {
        var storage = new Storage { Entries = photos, Materialize = photo => photo.SourceUriOrPath };
        var catalog = new MobileGalleryCatalog(root);
        await catalog.AddFolderAsync("default", new("local", "测试相册", root, MobileStorageVolumeKind.Internal, false, true, true));
        var services = MobileProfileAccountTests.Milestone4Services(root, storage, sink, search, download);
        var app = new MobileV2ApplicationView(services, root, Path.Combine(root, "cache"));
        var window = new Window { Width = 393, Height = 850, Content = app };
        window.Show();
        await app.Privacy.ChooseAsync(true);
        await app.Privacy.PendingStartup;
        var shell = Assert.IsType<MobileGalleryShell>(app.Shell);
        await shell.PendingLoad;
        return new(window, app, shell);
    }

    private static async Task SelectAsync(GalleryFixture fixture, IReadOnlyList<MobilePhotoEntry> photos)
    {
        foreach (var photo in photos) await fixture.Shell.ToggleSelectionAsync(photo);
        fixture.Shell.OpenActionDrawer();
        Pump(fixture.Window);
        await UntilAsync(fixture.Window, () => fixture.Shell.IsRightDrawerOpen);
    }

    private static async Task ExportAsync(GalleryFixture fixture, Control studio, string name, Sink sink, int total)
    {
        Pump(fixture.Window);
        Click(studio, name);
        await UntilAsync(fixture.Window, () => fixture.Shell.Dialogs.GetVisualDescendants().OfType<MobileExportSheet>()
            .Any(sheet => FindStart(sheet) is { IsEffectivelyEnabled: true }));
        var sheet = Assert.Single(fixture.Shell.Dialogs.GetVisualDescendants().OfType<MobileExportSheet>());
        FindStart(sheet)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await UntilAsync(fixture.Window, () => Find(sheet, "完成") is { IsEffectivelyEnabled: true });
        Assert.Equal(total, sink.Outputs.Count);
        Assert.All(sink.Outputs, path => { using var jpeg = SKBitmap.Decode(path); Assert.NotNull(jpeg); });
        Click(sheet, "完成");
        await UntilAsync(fixture.Window, () => fixture.Shell.Dialogs.Count == 0 && studio is MobileStudioPage { IsBusy: false });
    }

    private static Button? FindStart(MobileExportSheet sheet) => sheet.GetVisualDescendants().OfType<Button>()
        .FirstOrDefault(button => button.IsEffectivelyVisible &&
            AutomationProperties.GetName(button)?.StartsWith("开始导出", StringComparison.Ordinal) == true);

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static async Task UntilAsync(Window window, Func<bool> done)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        do
        {
            Pump(window);
            if (done()) return;
            await Task.Delay(10);
        } while (DateTime.UtcNow < until);
        Assert.True(done(), string.Join(" | ", window.GetVisualDescendants().OfType<TextBlock>()
            .Where(block => block.IsEffectivelyVisible).Select(block => block.Text)));
    }

    private static Button? Find(Control control, string name) => control.GetVisualDescendants().OfType<Button>()
        .FirstOrDefault(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);
    private static Button ButtonByName(Control root, string name) => Assert.IsType<Button>(Find(root, name));
    private static void Click(Control root, string name)
    {
        var button = ButtonByName(root, name);
        Assert.True(button.IsEffectivelyEnabled, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private sealed record GalleryFixture(Window Window, MobileV2ApplicationView App, MobileGalleryShell Shell) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Window.Content = null;
            Window.Close();
            await App.DisposeAsync();
        }
    }

    private sealed class Sink(string root) : IWMExportSink
    {
        public List<string> Outputs { get; } = [];
        public async Task<string> SaveAsync(string path, string name, WMExportFormat format,
            WMExportDestinationKind destination, CancellationToken token = default)
        {
            var directory = Path.Combine(root, "published");
            Directory.CreateDirectory(directory);
            var copy = Path.Combine(directory, $"{Guid.NewGuid():N}-{name}");
            await using var input = File.OpenRead(path);
            await using var output = File.Create(copy);
            await input.CopyToAsync(output, token);
            Outputs.Add(copy);
            return copy;
        }
    }
}

public sealed partial class MobileProfileAccountTests
{
    internal static MobileApplicationServices Milestone4Services(string root, IMobileGalleryStorageService storage, IWMExportSink sink,
        Func<WMTemplateMarketplaceQuery, WMTemplateMarketplacePageResult>? search = null,
        Func<WMZipedTemplate, Task<WMTemplateMarketplaceResult>>? download = null)
    {
        var workspace = new WMNativeWorkspaceHost(Path.Combine(root, "workspaces"));
        return new MobileApplicationServices
        {
            Workspace = workspace, Templates = new(Path.Combine(root, "library")), Photos = new ApplicationPicker(),
            Assets = new ApplicationAssets(), OpenAssetPreview = _ => null, Accounts = new Accounts(),
            Marketplace = new ApplicationMarket { Search = search, Download = download }, Admin = new Admin(), Membership = new Membership(),
            Settings = new Settings { Load = (_, _) => Task.FromResult(new WMAppSettingsState(false, 3, 8, false)) },
            Cache = new Cache(), Updates = new Updates(), Resources = new ResourceLibrary(),
            External = new External(), Startup = new PrivacyStartup(), Capabilities = new Capabilities(),
            Storage = storage, ExportSink = sink, Diagnostics = new(workspace.Diagnostics, workspace.Traces, new DiagnosticReports())
        };
    }
}
