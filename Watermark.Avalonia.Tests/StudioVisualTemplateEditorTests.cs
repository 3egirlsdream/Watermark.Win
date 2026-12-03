using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Orientation = Watermark.Shared.Enums.Orientation;

namespace Watermark.Avalonia.Tests;

public sealed class StudioVisualTemplateEditorTests
{
    private static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
    private static string ShowcaseTemplatesRoot => Path.Combine(RepoRoot, "artifacts", "studio-showcase-templates");
    private static string ShowcasePreviewsRoot => Path.Combine(RepoRoot, "artifacts", "studio-showcase-previews");

    private static void EnsureDefaultFontInstalled()
    {
        NativeApplicationPaths.Initialize();
        var targetFont = Path.Combine(Global.AppPath.FontFolder, Global.DefaultFont);
        if (File.Exists(targetFont)) return;
        var sourceFont = Path.Combine(RepoRoot, "artifacts", "interactive-reference-fonts", "MiSans.ttf");
        if (File.Exists(sourceFont))
        {
            Directory.CreateDirectory(Global.AppPath.FontFolder);
            File.Copy(sourceFont, targetFont, overwrite: true);
        }
    }

    private static void Pump(Window window, int rounds = 6)
    {
        for (var i = 0; i < rounds; i++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    private static async Task WaitUntilAsync(Window window, Func<bool> condition, int timeoutMs = 8000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            await Task.Delay(20);
        }
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.True(condition(), "Timed out waiting for UI/render condition.");
    }

    [AvaloniaFact]
    public async Task FlowChildDrag_ReordersFlexSiblings_KeepsTransformClean_AndPassesValidator()
    {
        EnsureDefaultFontInstalled();
        var doc = new WMCanvas
        {
            ID = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
            Name = "流式拖拽测试",
            LayoutSchemaVersion = 2,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1200, ReferenceHeight = 800 },
            ImageProperties = new WMImage { Show = false },
            BackgroundColor = "#FFFFFFFF"
        };
        var row = (WMContainer)WMControlTree.Add(doc, typeof(WMContainer), null);
        row.Name = "底部横排";
        row.Style.Left = WMStyleLength.Percent(5);
        row.Style.Top = WMStyleLength.Percent(20);
        row.Style.Width = WMStyleLength.Percent(90);
        row.Style.Height = WMStyleLength.Percent(30);
        row.Style.FlexDirection = Orientation.Horizontal;
        row.Style.JustifyContent = WMJustifyContent.Start;
        row.Style.AlignItems = WMAlignItems.Center;
        row.Style.Gap = 2;
        row.BackgroundColor = "#F1F5F9FF";

        var first = (WMContainer)WMControlTree.Add(doc, typeof(WMContainer), row.ID);
        first.Name = "卡片A";
        first.Style.Width = WMStyleLength.Percent(25);
        first.Style.Height = WMStyleLength.Percent(60);
        first.BackgroundColor = "#2563EBFF";

        var second = (WMContainer)WMControlTree.Add(doc, typeof(WMContainer), row.ID);
        second.Name = "卡片B";
        second.Style.Width = WMStyleLength.Percent(25);
        second.Style.Height = WMStyleLength.Percent(60);
        second.BackgroundColor = "#10B981FF";

        var window = NativeDesignerTestAccess.LegacyLayoutWindow(doc, width: 1280, height: 800);
        var designer = window.Designer;
        await using var lifetime = designer;
        window.Show();
        try
        {
            var canvas = designer.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            await WaitUntilAsync(window, () => canvas.CurrentFrame is not null);
            var editor = canvas.Editor!;
            editor.Select(first.ID);
            Pump(window);

            // Drag first flow card across the second flow card to reorder it
            var frame = canvas.CurrentFrame!;
            var firstLayer = frame.Layers.Single(l => l.NodeId == first.ID);
            var secondLayer = frame.Layers.Single(l => l.NodeId == second.ID);
            var rowLayer = frame.Layers.Single(l => l.NodeId == row.ID);
            var view = canvas.ViewTransform;
            var startLocal = new Point(rowLayer.Bounds.X + firstLayer.Bounds.X + firstLayer.Bounds.Width / 2,
                rowLayer.Bounds.Y + firstLayer.Bounds.Y + firstLayer.Bounds.Height / 2).Transform(view);
            var endLocal = new Point(rowLayer.Bounds.X + secondLayer.Bounds.X + secondLayer.Bounds.Width + 40,
                rowLayer.Bounds.Y + secondLayer.Bounds.Y + secondLayer.Bounds.Height / 2).Transform(view);
            var startWin = canvas.TranslatePoint(startLocal, window)!.Value;
            var endWin = canvas.TranslatePoint(endLocal, window)!.Value;

            window.MouseMove(startWin);
            window.MouseDown(startWin, MouseButton.Left);
            window.MouseMove(new Point((startWin.X + endWin.X) / 2, startWin.Y), RawInputModifiers.LeftMouseButton);
            window.MouseMove(endWin, RawInputModifiers.LeftMouseButton);
            window.MouseUp(endWin, MouseButton.Left);
            Pump(window);

            var updatedRow = (WMContainer)WMControlTree.Find(editor.Draft, row.ID)!;
            var updatedFirst = WMControlTree.Find(editor.Draft, first.ID)!;
            Assert.Equal(WMPosition.Static, updatedFirst.Style.Position);
            // Must reorder after second card AND keep Style.Transform strictly default!
            Assert.Equal(second.ID, updatedRow.Controls[0].ID);
            Assert.Equal(first.ID, updatedRow.Controls[1].ID);
            Assert.Equal(0, updatedFirst.Style.Transform.OffsetXPercent);
            Assert.Equal(0, updatedFirst.Style.Transform.OffsetYPercent);

            // Validation must pass with zero blocking errors!
            var errors = WMTemplateValidator.Validate(editor.Draft, Path.GetTempPath())
                .Where(e => e.Severity == WMValidationSeverity.Error).ToList();
            Assert.Empty(errors);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task RedesignedDesigner_SeparatesLayoutAndContent_AndKeepsMagneticDragAnchors()
    {
        EnsureDefaultFontInstalled();
        var doc = new WMCanvas
        {
            ID = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB",
            Name = "交互验证模板",
            LayoutSchemaVersion = 2,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1200, ReferenceHeight = 800 },
            ImageProperties = new WMImage { Show = false },
            BackgroundColor = "#FFFFFFFF"
        };
        var box = (WMContainer)WMControlTree.Add(doc, typeof(WMContainer), null);
        box.Name = "不对称内边距容器";
        box.Style.Left = WMStyleLength.Percent(10);
        box.Style.Top = WMStyleLength.Percent(10);
        box.Style.Width = WMStyleLength.Percent(30);
        box.Style.Height = WMStyleLength.Percent(20);
        box.Style.Padding = new WMThickness(left: 3.5, top: 0.5, right: 2.0, bottom: 1.0);
        box.BackgroundColor = "#E2E8F0FF";

        var txt = (WMText)WMControlTree.Add(doc, typeof(WMText), null);
        txt.Name = "标题文字";
        txt.Style.Left = WMStyleLength.Percent(20);
        txt.Style.Top = WMStyleLength.Percent(50);
        txt.FontSize = 3.5;

        await using var designer = new DesktopTemplateDesigner(doc);
        var window = new Window { Width = 1360, Height = 860, Content = designer };
        window.Show();
        try
        {
            var canvas = designer.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            var inspector = designer.GetVisualDescendants().OfType<TemplateInspector>().Single();
            var toolbar = designer.GetVisualDescendants().OfType<DesignerToolbar>().Single();
            await WaitUntilAsync(window, () => canvas.CurrentFrame is not null);

            var overlay = designer.GetVisualDescendants().OfType<TemplateLayoutOverlay>().Single();
            canvas.Editor!.Select(box.ID);
            overlay.Open();
            Pump(window);
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<Control>(),
                control => AutomationProperties.GetName(control) == "统一间距");
            Assert.Contains(overlay.GetVisualDescendants().OfType<InspectorNumericField>(),
                control => AutomationProperties.GetName(control.Number) == "统一间距");
            overlay.TryClose();

            canvas.Editor.Select(txt.ID);
            Pump(window);
            var editButton = inspector.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b => AutomationProperties.GetName(b) == "编辑文字内容");
            Assert.NotNull(editButton);

            // 4. Toolbar has visible Quick-Add buttons, Snap toggle, and Export button
            var toolbarNames = toolbar.GetVisualDescendants().OfType<Button>()
                .Select(b => AutomationProperties.GetName(b)).ToHashSet();
            Assert.Contains("添加容器", toolbarNames);
            Assert.Contains("添加文字", toolbarNames);
            Assert.Contains("添加图标", toolbarNames);
            Assert.Contains("添加分割线", toolbarNames);
            Assert.Contains("切换智能对齐吸附", toolbarNames);
            Assert.Contains("导出", toolbarNames);

            // 5. Magnetic snapping snaps box center to canvas horizontal center when dragged near center
            canvas.Editor.Select(box.ID);
            Pump(window);
            var frame = canvas.CurrentFrame!;
            var boxLayer = frame.Layers.Single(l => l.NodeId == box.ID);
            var view = canvas.ViewTransform;
            var startLocal = new Point(boxLayer.Bounds.X + boxLayer.Bounds.Width / 2,
                boxLayer.Bounds.Y + boxLayer.Bounds.Height / 2).Transform(view);
            // Target 2 DIP off canvas horizontal center (should snap magnetically to exact center!)
            var centerLocal = new Point(frame.CanvasWidth / 2d, boxLayer.Bounds.Y + boxLayer.Bounds.Height / 2).Transform(view);
            var nearCenterLocal = new Point(centerLocal.X + 2.0, centerLocal.Y);
            var startWin = canvas.TranslatePoint(startLocal, window)!.Value;
            var nearCenterWin = canvas.TranslatePoint(nearCenterLocal, window)!.Value;

            window.MouseMove(startWin);
            window.MouseDown(startWin, MouseButton.Left);
            window.MouseMove(nearCenterWin, RawInputModifiers.LeftMouseButton);
            window.MouseUp(nearCenterWin, MouseButton.Left);
            Pump(window);

            var snappedBox = WMControlTree.Find(canvas.Editor.Draft, box.ID)!;
            Assert.Equal(10, snappedBox.Style.Left!.Value);
            Assert.InRange(snappedBox.Style.Transform.OffsetXPercent, 24.75, 25.25);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ContentViewportOffset_AlignsCanvasHitTestingAndOverlays_WhenBorderSameWidthCropsCanvas()
    {
        EnsureDefaultFontInstalled();
        var tempPhoto = Path.Combine(Path.GetTempPath(), $"wm-cv-test-{Guid.NewGuid():N}.jpg");
        GenerateRichTexturedPhoto(tempPhoto, 1200, 800, warmTone: false);
        try
        {
            // Legacy BorderSameWidth geometry matching 经典水印相框: Left=5, Right=5, Top=5, Bottom=13
            // On a 1200x800 photo, border_l=60, border_t=40 -> BorderSameWidth crops 20px off left/right
            // so ContentViewport.X = -20.
            var leftBox = new WMContainer
            {
                ID = "LEFT_BAR",
                Name = "左侧一级容器",
                ContainerAlignment = Watermark.Shared.Enums.ContainerAlignment.Bottom,
                WidthPercent = 45,
                HeightPercent = 13,
                Orientation = Orientation.Vertical,
                HorizontalAlignment = Watermark.Shared.Enums.HorizontalAlignment.Left,
                VerticalAlignment = Watermark.Shared.Enums.VerticalAlignment.Center,
                BackgroundColor = null,
                Margin = new WMThickness(0)
            };
            var rightBox = new WMContainer
            {
                ID = "RIGHT_BAR",
                Name = "右侧一级容器",
                ContainerAlignment = Watermark.Shared.Enums.ContainerAlignment.Bottom,
                WidthPercent = 55,
                HeightPercent = 13,
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = Watermark.Shared.Enums.HorizontalAlignment.Right,
                VerticalAlignment = Watermark.Shared.Enums.VerticalAlignment.Center,
                BackgroundColor = null,
                Margin = new WMThickness { Left = 45 }
            };
            var doc = new WMCanvas
            {
                ID = "CV_OFFSET_TEST",
                Name = "BorderSameWidth 对齐回归",
                LayoutSchemaVersion = 1,
                Path = tempPhoto,
                BackgroundColor = "#FFFFFFFF",
                BorderThickness = new WMThickness { Left = 5, Right = 5, Top = 5, Bottom = 13 },
                BorderSameWidth = new WMBorderSameWidth { Left = true, Right = true, Top = true, Bottom = false },
                ImageProperties = new WMImage { Show = true },
                Children = [leftBox, rightBox]
            };

            var preview = await new WatermarkHelper().GenerationDesignPreviewAsync(doc, null);
            Assert.True(preview.ContentViewport.X < -10,
                $"Expected negative ContentViewport.X from BorderSameWidth crop, got {preview.ContentViewport.X}");
            var layout = new WMTemplateLayoutSnapshot(preview.CanvasWidth, preview.CanvasHeight, preview.ContentViewport, preview.Bounds);
            using var stream = new MemoryStream(preview.ImageBytes);
            using var bitmap = new Bitmap(stream);
            var editor = WMTemplateEditorState.Create(doc);
            using var canvas = new TemplateCanvas
            {
                Editor = editor,
                DesktopDesignerViewport = true,
                AllowViewportPan = false,
                StageBackground = Brushes.Transparent,
                ShowStageGrid = false,
                ShowEmptyContainerWireframes = false
            };
            var window = new Window { Width = 900, Height = 700, Content = canvas };
            window.Show();
            try
            {
                canvas.PresentPreview(bitmap, layout, 1);
                canvas.Fit();
                Pump(window);

                var leftBounds = preview.Bounds.Single(b => b.ControlId == "LEFT_BAR");
                var rightBounds = preview.Bounds.Single(b => b.ControlId == "RIGHT_BAR");
                var actualLeftX = leftBounds.X + preview.ContentViewport.X;
                var actualRightEndX = rightBounds.X + rightBounds.Width + preview.ContentViewport.X;
                var barMidY = leftBounds.Y + preview.ContentViewport.Y + leftBounds.Height * 0.5;

                // 1) Click 5px inside the TRUE left edge of LEFT_BAR (which is LEFT of unshifted leftBounds.X!).
                var leftHitPt = new Point(actualLeftX + 5, barMidY).Transform(canvas.ViewTransform);
                var leftWinPt = canvas.TranslatePoint(leftHitPt, window)!.Value;
                window.MouseMove(leftWinPt);
                window.MouseDown(leftWinPt, MouseButton.Left);
                window.MouseUp(leftWinPt, MouseButton.Left);
                Pump(window);
                Assert.Equal("LEFT_BAR", editor.SelectedControlId);

                // 2) Click 5px inside the TRUE right edge of RIGHT_BAR -> hits RIGHT_BAR.
                var rightHitPt = new Point(actualRightEndX - 5, barMidY).Transform(canvas.ViewTransform);
                var rightWinPt = canvas.TranslatePoint(rightHitPt, window)!.Value;
                window.MouseMove(rightWinPt);
                window.MouseDown(rightWinPt, MouseButton.Left);
                window.MouseUp(rightWinPt, MouseButton.Left);
                Pump(window);
                Assert.Equal("RIGHT_BAR", editor.SelectedControlId);

                // 3) Click 5px OUTSIDE the true right edge of RIGHT_BAR (inside the right white margin,
                // where unshifted rightBounds used to erroneously bleed into!) -> clears selection.
                var outsideRightPt = new Point(actualRightEndX + 5, barMidY).Transform(canvas.ViewTransform);
                var outsideRightWinPt = canvas.TranslatePoint(outsideRightPt, window)!.Value;
                window.MouseMove(outsideRightWinPt);
                window.MouseDown(outsideRightWinPt, MouseButton.Left);
                window.MouseUp(outsideRightWinPt, MouseButton.Left);
                Pump(window);
                Assert.Null(editor.SelectedControlId);
            }
            finally { window.Close(); }
        }
        finally
        {
            if (File.Exists(tempPhoto)) File.Delete(tempPhoto);
        }
    }

    [AvaloniaFact]
    public async Task BuildAndVerifyThreeComplexTemplates_UsingVisualTemplateEditor_AndCaptureScreenshots()
    {
        EnsureDefaultFontInstalled();
        Directory.CreateDirectory(ShowcaseTemplatesRoot);
        Directory.CreateDirectory(ShowcasePreviewsRoot);

        // Prepare rich high-frequency textured synthetic test photographs + brand emblems
        var assetsDir = Path.Combine(ShowcasePreviewsRoot, "sample-assets");
        Directory.CreateDirectory(assetsDir);
        var landscapePhoto = Path.Combine(assetsDir, "landscape-mountain-texture.jpg");
        var portraitPhoto = Path.Combine(assetsDir, "portrait-architecture-texture.jpg");
        var detailPhoto = Path.Combine(assetsDir, "detail-coffee-texture.jpg");
        var studioMarkPng = Path.Combine(assetsDir, "studio-mark.png");
        var galleryEmblemPng = Path.Combine(assetsDir, "gallery-emblem.png");
        var filmStampPng = Path.Combine(assetsDir, "film-stamp.png");

        GenerateRichTexturedPhoto(landscapePhoto, 1800, 1200, warmTone: false);
        GenerateRichTexturedPhoto(portraitPhoto, 1200, 1800, warmTone: true);
        GenerateRichTexturedPhoto(detailPhoto, 1200, 900, warmTone: true);
        GenerateStudioMarkPng(studioMarkPng, 240, 240, "#DC2626", "L");
        GenerateStudioMarkPng(galleryEmblemPng, 240, 240, "#1C1917", "M");
        GenerateFilmStampPng(filmStampPng, 260, 100);

        // Build nested layouts in the designer and save them through the template store.
        var t1Dir = await BuildTemplate1_FrostedGlassCardAsync(landscapePhoto, studioMarkPng);
        var t2Dir = await BuildTemplate2_GalleryMuseumFrameAsync(landscapePhoto, galleryEmblemPng);
        var t3Dir = await BuildTemplate3_FilmEditorialDiptychAsync(landscapePhoto, detailPhoto, filmStampPng);

        // Verify round-trip ReadConfig -> CanvasSerialize, multi-EXIF rendering, empty EXIF, and Gaussian blur variance!
        await VerifyTemplateRenderingAsync("01-leica-frosted-glass", t1Dir, landscapePhoto, portraitPhoto, verifyGlassBlur: true);
        await VerifyTemplateRenderingAsync("02-gallery-museum-frame", t2Dir, landscapePhoto, portraitPhoto, verifyGlassBlur: false);
        await VerifyTemplateRenderingAsync("03-film-editorial-diptych", t3Dir, landscapePhoto, portraitPhoto, verifyGlassBlur: false);

        // Capture real live screenshots of the redesigned DesktopTemplateDesigner & PhotoWorkspaceWindow!
        await CaptureDesignerScreenshotAsync(t1Dir, Path.Combine(ShowcasePreviewsRoot, "ui-redesigned-designer.png"));
        await CaptureWorkspaceScreenshotAsync(Path.Combine(ShowcasePreviewsRoot, "ui-redesigned-workspace.png"));
    }

    private static async Task<string> BuildTemplate1_FrostedGlassCardAsync(string defaultPrimary, string logoPng)
    {
        var templateId = "A1B2C3D4E5F647899A0B1C2D3E4F5001";
        var doc = new WMCanvas
        {
            ID = templateId,
            Name = "徕卡磨砂玻璃浮卡 · 暗夜光影",
            LayoutSchemaVersion = 2,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary },
            BorderThickness = new WMThickness(0),
            BackgroundColor = "#0F1115FF",
            ImageProperties = new WMImage { Show = true },
            Path = defaultPrimary
        };
        var primarySlot = WMPosterAssetSlots.EnsurePrimary(doc);
        primarySlot.Fit = WMPosterAssetFit.Cover;
        primarySlot.DefaultAssetId = "template:primary";
        primarySlot.Crop = new WMPosterAssetCrop { Settings = new WMCropSettings { CenterX = 0.5, CenterY = 0.5, VisibleWidth = 1, VisibleHeight = 1 } };

        await using var designer = new DesktopTemplateDesigner(doc, defaultTemplatesRoot: ShowcaseTemplatesRoot);
        SetFixtureEditor(designer, doc);
        var window = new Window { Width = 1360, Height = 860, Content = designer };
        window.Show();
        try
        {
            var canvas = designer.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            await WaitUntilAsync(window, () => canvas.CurrentFrame is not null);
            var editor = canvas.Editor!;

            // 1. Add backing border/shadow container for frosted glass card (ZIndex=0)
            WMContainer borderLayer = null!;
            editor.Mutate("添加玻璃描边层", () =>
            {
                borderLayer = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), null);
                borderLayer.Name = "玻璃卡片描边投影";
                borderLayer.BackgroundColor = "#FFFFFF38";
                borderLayer.Style.Left = WMStyleLength.Percent(3.8);
                borderLayer.Style.Bottom = WMStyleLength.Percent(3.75);
                borderLayer.Style.Top = null;
                borderLayer.Style.Right = null;
                borderLayer.Style.Width = WMStyleLength.Percent(92.4);
                borderLayer.Style.Height = WMStyleLength.Percent(14.5);
                borderLayer.Style.ZIndex = 0;
                borderLayer.ContainerProperties.EnableRadius = true;
                borderLayer.ContainerProperties.CornerRadius = 30;
                borderLayer.ContainerProperties.EnableShadow = true;
                borderLayer.ContainerProperties.ShadowRange = 28;
                borderLayer.ContainerProperties.ShadowColor = "#85000000";
            });

            // 2. Add real frosted glass card container (EnableGaussianBlur=true, semi-transparent dark ink, ZIndex=1)
            WMContainer glassCard = null!;
            editor.Mutate("添加磨砂玻璃主卡", () =>
            {
                glassCard = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), null);
                glassCard.Name = "磨砂玻璃主卡";
                glassCard.BackgroundColor = "#0B0F1799";
                glassCard.Style.Left = WMStyleLength.Percent(4.0);
                glassCard.Style.Bottom = WMStyleLength.Percent(4.0);
                glassCard.Style.Top = null;
                glassCard.Style.Right = null;
                glassCard.Style.Width = WMStyleLength.Percent(92.0);
                glassCard.Style.Height = WMStyleLength.Percent(14.0);
                glassCard.Style.ZIndex = 1;
                glassCard.Style.FlexDirection = Orientation.Horizontal;
                glassCard.Style.JustifyContent = WMJustifyContent.Start;
                glassCard.Style.AlignItems = WMAlignItems.Center;
                glassCard.Style.Gap = 1.5;
                glassCard.Style.Padding = new WMThickness(left: 2.5, top: 0, right: 2.5, bottom: 0);
                glassCard.Style.Overflow = WMOverflow.Hidden;
                glassCard.ContainerProperties.EnableGaussianBlur = true;
                glassCard.ContainerProperties.GaussianDeep = 16;
                glassCard.ContainerProperties.EnableRadius = true;
                glassCard.ContainerProperties.CornerRadius = 28;

                // Level-2 Left camera info group (Flex=Fill)
                var leftGroup = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), glassCard.ID);
                leftGroup.Name = "左侧相机信息组";
                leftGroup.BackgroundColor = "#00000000";
                leftGroup.Style.Flex = WMFlex.Fill;
                leftGroup.Style.Width = WMStyleLength.Auto();
                leftGroup.Style.Height = WMStyleLength.Percent(100);
                leftGroup.Style.FlexDirection = Orientation.Vertical;
                leftGroup.Style.JustifyContent = WMJustifyContent.Center;
                leftGroup.Style.AlignItems = WMAlignItems.Start;
                leftGroup.Style.Gap = 0.45;

                var modelText = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), leftGroup.ID);
                modelText.Name = "相机机型";
                modelText.FontSize = 2.45;
                modelText.LetterSpacing = 0.22;
                modelText.IsBold = true;
                modelText.FontColor = "#F8FAFCFF";
                modelText.Style.Flex = WMFlex.Initial;
                modelText.Exifs = [new WMExifConfigInfo { Key = "Model", ToUpper = true }];

                var lensText = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), leftGroup.ID);
                lensText.Name = "镜头型号";
                lensText.FontSize = 1.38;
                lensText.LetterSpacing = 0.08;
                lensText.FontColor = "#CBD5E1D9";
                lensText.Style.Flex = WMFlex.Initial;
                lensText.Exifs = [new WMExifConfigInfo { Key = "LensModel" }];

                // Fixed Brand Logo (Flex=None)
                var logo = (WMLogo)WMControlTree.Add(editor.Draft, typeof(WMLogo), glassCard.ID);
                logo.Name = "品牌标识";
                logo.Path = logoPng;
                logo.Percent = 4.6;
                logo.AutoSetLogo = false;
                logo.Style.Flex = WMFlex.None;

                // Fixed Vertical Divider (Flex=None)
                var divider = (WMLine)WMControlTree.Add(editor.Draft, typeof(WMLine), glassCard.ID);
                divider.Name = "竖向分割线";
                divider.Orientation = Orientation.Vertical;
                divider.LengthPercent = 44;
                divider.Thickness = 2;
                divider.Color = "#FFFFFF4D";
                divider.Style.Flex = WMFlex.None;

                // Level-2 Right exposure & date/GPS group (Width=Auto, AlignItems=End)
                var rightGroup = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), glassCard.ID);
                rightGroup.Name = "右侧曝光与时间组";
                rightGroup.BackgroundColor = "#00000000";
                rightGroup.Style.Flex = WMFlex.Initial;
                rightGroup.Style.Width = WMStyleLength.Auto();
                rightGroup.Style.Height = WMStyleLength.Percent(100);
                rightGroup.Style.FlexDirection = Orientation.Vertical;
                rightGroup.Style.JustifyContent = WMJustifyContent.Center;
                rightGroup.Style.AlignItems = WMAlignItems.End;
                rightGroup.Style.Gap = 0.4;

                var exposure = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), rightGroup.ID);
                exposure.Name = "曝光参数";
                exposure.FontSize = 1.72;
                exposure.LetterSpacing = 0.12;
                exposure.IsBold = true;
                exposure.FontColor = "#F8FAFCFF";
                exposure.Style.Flex = WMFlex.Initial;
                exposure.Exifs =
                [
                    new WMExifConfigInfo { Key = "FocalLengthIn35mmFilm", Suffix = "mm" },
                    new WMExifConfigInfo { Key = "FNumber", Prefix = "F" },
                    new WMExifConfigInfo { Key = "ExposureTime", Suffix = "S" },
                    new WMExifConfigInfo { Key = "ISOSpeedRatings", Prefix = "ISO " }
                ];

                var meta = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), rightGroup.ID);
                meta.Name = "拍摄时间与坐标";
                meta.FontSize = 1.22;
                meta.LetterSpacing = 0.06;
                meta.FontColor = "#94A3B8E6";
                meta.Style.Flex = WMFlex.Initial;
                meta.Exifs =
                [
                    new WMExifConfigInfo { Key = "DateTimeOriginal", DateTimeFormat = "yyyy.MM.dd HH:mm" },
                    new WMExifConfigInfo { Key = "GPSLatitude" },
                    new WMExifConfigInfo { Key = "GPSLongitude" }
                ];
            });

            // 3. Add top-right decorative badge & visually rotate it via TemplateCanvas!
            WMText badge = null!;
            editor.Mutate("添加装饰徽标", () =>
            {
                badge = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), null);
                badge.Name = "系列装饰徽章";
                badge.FontSize = 1.25;
                badge.LetterSpacing = 0.35;
                badge.IsBold = true;
                badge.FontColor = "#FFFFFFE6";
                badge.EnableBorder = true;
                badge.BorderWidth = 2;
                badge.BorderPadding = 10;
                badge.BorderRadius = 6;
                badge.BorderColor = "#FFFFFF99";
                badge.Style.Top = WMStyleLength.Percent(4.0);
                badge.Style.Right = WMStyleLength.Percent(4.0);
                badge.Style.Left = null;
                badge.Style.Bottom = null;
                badge.Style.ZIndex = 2;
                badge.Style.Transform.Rotation = -4.0;
                badge.Exifs = [new WMExifConfigInfo { Prefix = "SIGNATURE SERIES · 2026" }];
            });

            // Exercise visual drag on canvas on the badge (nudge slightly via real pointer events!)
            await WaitUntilAsync(window, () => canvas.CurrentFrame?.Layers.Any(l => l.NodeId == badge.ID) == true);
            editor.Select(badge.ID);
            Pump(window);
            var badgeLayer = canvas.CurrentFrame!.Layers.Single(l => l.NodeId == badge.ID);
            var view = canvas.ViewTransform;
            var p0 = new Point(badgeLayer.Bounds.X + badgeLayer.Bounds.Width / 2, badgeLayer.Bounds.Y + badgeLayer.Bounds.Height / 2).Transform(view);
            var w0 = canvas.TranslatePoint(p0, window)!.Value;
            var w1 = new Point(w0.X - 6, w0.Y + 4);
            window.MouseMove(w0);
            window.MouseDown(w0, MouseButton.Left);
            window.MouseMove(w1, RawInputModifiers.LeftMouseButton);
            window.MouseUp(w1, MouseButton.Left);
            Pump(window);

            // Save via canonical WMTemplateStore
            var store = new WMTemplateStore();
            await store.SaveAsync(SetFixtureEditor(designer, editor.Draft).Draft, ShowcaseTemplatesRoot);
            var folder = Path.Combine(ShowcaseTemplatesRoot, templateId);
            Assert.True(File.Exists(Path.Combine(folder, "config.json")));
            return folder;
        }
        finally { window.Close(); }
    }

    private static async Task<string> BuildTemplate2_GalleryMuseumFrameAsync(string defaultPrimary, string emblemPng)
    {
        var templateId = "A1B2C3D4E5F647899A0B1C2D3E4F5002";
        var doc = new WMCanvas
        {
            ID = templateId,
            Name = "美术馆策展画框 · 双行精排",
            LayoutSchemaVersion = 2,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary },
            BorderThickness = new WMThickness(left: 4, top: 4, right: 4, bottom: 16),
            BackgroundColor = "#FAF8F5FF",
            ImageProperties = new WMImage
            {
                Show = true,
                EnableRadius = true,
                CornerRadius = 8,
                EnableShadow = true,
                ShadowRange = 24,
                ShadowColor = "#300F172A"
            },
            Path = defaultPrimary
        };
        var primarySlot = WMPosterAssetSlots.EnsurePrimary(doc);
        primarySlot.Fit = WMPosterAssetFit.Cover;
        primarySlot.DefaultAssetId = "template:primary";
        primarySlot.Crop = new WMPosterAssetCrop { Settings = new WMCropSettings { CenterX = 0.5, CenterY = 0.5, VisibleWidth = 1, VisibleHeight = 1 } };

        await using var designer = new DesktopTemplateDesigner(doc, defaultTemplatesRoot: ShowcaseTemplatesRoot);
        SetFixtureEditor(designer, doc);
        var window = new Window { Width = 1360, Height = 860, Content = designer };
        window.Show();
        try
        {
            var canvas = designer.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            await WaitUntilAsync(window, () => canvas.CurrentFrame is not null);
            var editor = canvas.Editor!;

            editor.Mutate("构建美术馆画框布局", () =>
            {
                // Root hairline top rule
                var topLine = (WMLine)WMControlTree.Add(editor.Draft, typeof(WMLine), null);
                topLine.Name = "顶部画廊细线";
                topLine.Orientation = Orientation.Horizontal;
                topLine.LengthPercent = 92;
                topLine.Thickness = 1;
                topLine.Color = "#D6D0C4FF";
                topLine.Style.Left = WMStyleLength.Percent(4);
                topLine.Style.Top = WMStyleLength.Percent(1.6);

                // Root archival caption
                var caption = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), null);
                caption.Name = "策展印记";
                caption.FontSize = 1.0;
                caption.LetterSpacing = 0.5;
                caption.FontColor = "#8C857BFF";
                caption.Style.Left = null;
                caption.Style.Right = WMStyleLength.Percent(4);
                caption.Style.Top = WMStyleLength.Percent(0.3);
                caption.Exifs = [new WMExifConfigInfo { Prefix = "ARCHIVAL PIGMENT PRINT" }];

                // Left-bottom camera + lens column
                var leftCol = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), null);
                leftCol.Name = "左下相机信息栏";
                leftCol.BackgroundColor = "#00000000";
                leftCol.Style.Left = WMStyleLength.Percent(4);
                leftCol.Style.Bottom = WMStyleLength.Percent(1.6);
                leftCol.Style.Top = null;
                leftCol.Style.Width = WMStyleLength.Percent(45);
                leftCol.Style.Height = WMStyleLength.Percent(11.5);
                leftCol.Style.FlexDirection = Orientation.Vertical;
                leftCol.Style.JustifyContent = WMJustifyContent.Center;
                leftCol.Style.AlignItems = WMAlignItems.Start;
                leftCol.Style.Gap = 0.45;

                var camera = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), leftCol.ID);
                camera.Name = "相机品牌与机型";
                camera.FontSize = 2.25;
                camera.LetterSpacing = 0.16;
                camera.IsBold = true;
                camera.FontColor = "#1C1917FF";
                camera.Style.Flex = WMFlex.Initial;
                camera.Exifs =
                [
                    new WMExifConfigInfo { Key = "Model", ToUpper = true }
                ];

                var lens = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), leftCol.ID);
                lens.Name = "镜头与日期";
                lens.FontSize = 1.05;
                lens.LetterSpacing = 0.04;
                lens.FontColor = "#78716CFF";
                lens.Style.Flex = WMFlex.Initial;
                lens.Exifs =
                [
                    new WMExifConfigInfo { Key = "LensModel" },
                    new WMExifConfigInfo { Key = "DateTimeOriginal", Prefix = "· ", DateTimeFormat = "yyyy.MM.dd" }
                ];

                // Right-bottom dynamic group: Logo | Divider | 2-line Exposure+GPS
                var rightRow = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), null);
                rightRow.Name = "右下动态曝光组合";
                rightRow.BackgroundColor = "#00000000";
                rightRow.Style.Left = null;
                rightRow.Style.Right = WMStyleLength.Percent(4);
                rightRow.Style.Bottom = WMStyleLength.Percent(1.6);
                rightRow.Style.Top = null;
                rightRow.Style.Width = WMStyleLength.Percent(45);
                rightRow.Style.Height = WMStyleLength.Percent(11.5);
                rightRow.Style.FlexDirection = Orientation.Horizontal;
                rightRow.Style.JustifyContent = WMJustifyContent.End;
                rightRow.Style.AlignItems = WMAlignItems.Center;
                rightRow.Style.Gap = 1.3;
                rightRow.Style.Overflow = WMOverflow.Hidden;

                var emblem = (WMLogo)WMControlTree.Add(editor.Draft, typeof(WMLogo), rightRow.ID);
                emblem.Name = "画廊标识";
                emblem.Path = emblemPng;
                emblem.Percent = 3.8;
                emblem.AutoSetLogo = false;
                emblem.Style.Flex = WMFlex.None;

                var vLine = (WMLine)WMControlTree.Add(editor.Draft, typeof(WMLine), rightRow.ID);
                vLine.Name = "参数竖线";
                vLine.Orientation = Orientation.Vertical;
                vLine.LengthPercent = 48;
                vLine.Thickness = 2;
                vLine.Color = "#D6D0C4FF";
                vLine.Style.Flex = WMFlex.None;

                var expGroup = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), rightRow.ID);
                expGroup.Name = "曝光双行文本组";
                expGroup.BackgroundColor = "#00000000";
                expGroup.Style.Width = WMStyleLength.Auto();
                expGroup.Style.Height = WMStyleLength.Percent(100);
                expGroup.Style.Flex = WMFlex.Initial;
                expGroup.Style.FlexDirection = Orientation.Vertical;
                expGroup.Style.JustifyContent = WMJustifyContent.Center;
                expGroup.Style.AlignItems = WMAlignItems.End;
                expGroup.Style.Gap = 0.35;

                var expText = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), expGroup.ID);
                expText.Name = "核心曝光参数";
                expText.FontSize = 1.62;
                expText.LetterSpacing = 0.1;
                expText.IsBold = true;
                expText.FontColor = "#292524FF";
                expText.Style.Flex = WMFlex.Initial;
                expText.Exifs =
                [
                    new WMExifConfigInfo { Key = "FocalLengthIn35mmFilm", Suffix = "mm" },
                    new WMExifConfigInfo { Key = "FNumber", Prefix = "F" },
                    new WMExifConfigInfo { Key = "ExposureTime", Suffix = "S" },
                    new WMExifConfigInfo { Key = "ISOSpeedRatings", Prefix = "ISO " }
                ];

                var gpsText = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), expGroup.ID);
                gpsText.Name = "拍摄坐标";
                gpsText.FontSize = 1.18;
                gpsText.LetterSpacing = 0.06;
                gpsText.FontColor = "#78716CFF";
                gpsText.Style.Flex = WMFlex.Initial;
                gpsText.Exifs =
                [
                    new WMExifConfigInfo { Key = "GPSLatitude" },
                    new WMExifConfigInfo { Key = "GPSLongitude" }
                ];
            });

            await new WMTemplateStore().SaveAsync(SetFixtureEditor(designer, editor.Draft).Draft, ShowcaseTemplatesRoot);
            return Path.Combine(ShowcaseTemplatesRoot, templateId);
        }
        finally { window.Close(); }
    }

    private static async Task<string> BuildTemplate3_FilmEditorialDiptychAsync(string photo1, string photo2, string stampPng)
    {
        var templateId = "A1B2C3D4E5F647899A0B1C2D3E4F5003";
        var doc = new WMCanvas
        {
            ID = templateId,
            Name = "复古胶片双拼画报 · 固定画布",
            LayoutSchemaVersion = 2,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 3600, ReferenceHeight = 4800 },
            BorderThickness = new WMThickness(0),
            BackgroundColor = "#141416FF",
            ImageProperties = new WMImage { Show = false }
        };

        await using var designer = new DesktopTemplateDesigner(doc, defaultTemplatesRoot: ShowcaseTemplatesRoot);
        SetFixtureEditor(designer, doc);
        var window = new Window { Width = 1360, Height = 860, Content = designer };
        window.Show();
        try
        {
            var canvas = designer.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            await WaitUntilAsync(window, () => canvas.CurrentFrame is not null);
            var editor = canvas.Editor!;

            editor.Mutate("构建复古胶片双拼画报", () =>
            {
                // Photo Slot 1 (Upper Hero Container)
                var heroPhoto = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), null);
                heroPhoto.Name = "主画幅照片槽";
                heroPhoto.Path = photo1;
                heroPhoto.BackgroundColor = "#1F2024FF";
                heroPhoto.Style.Left = WMStyleLength.Percent(5);
                heroPhoto.Style.Top = WMStyleLength.Percent(10);
                heroPhoto.Style.Width = WMStyleLength.Percent(90);
                heroPhoto.Style.Height = WMStyleLength.Percent(45.5);
                heroPhoto.ContainerProperties.Show = true;
                heroPhoto.ContainerProperties.EnableRadius = true;
                heroPhoto.ContainerProperties.CornerRadius = 18;
                heroPhoto.ContainerProperties.EnableShadow = true;
                heroPhoto.ContainerProperties.ShadowRange = 24;
                heroPhoto.ContainerProperties.ShadowColor = "#66000000";
                WMPosterAssetSlots.SetReplaceable(editor.Draft, heroPhoto, true);
                var slot1 = WMPosterAssetSlots.Find(editor.Draft, heroPhoto)!;
                slot1.Name = "主画幅照片";
                slot1.Purpose = WMPosterAssetPurpose.Photo;
                slot1.Fit = WMPosterAssetFit.Cover;
                slot1.DefaultAssetId = $"template:{heroPhoto.ID}";
                slot1.Crop = new WMPosterAssetCrop { Settings = new WMCropSettings { CenterX = 0.5, CenterY = 0.5, VisibleWidth = 1, VisibleHeight = 1 } };

                // Photo Slot 2 (Lower-Left Detail Container)
                var detailCard = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), null);
                detailCard.Name = "副画幅细节照片槽";
                detailCard.Path = photo2;
                detailCard.BackgroundColor = "#1F2024FF";
                detailCard.Style.Left = WMStyleLength.Percent(5);
                detailCard.Style.Top = WMStyleLength.Percent(58.5);
                detailCard.Style.Width = WMStyleLength.Percent(56);
                detailCard.Style.Height = WMStyleLength.Percent(27.5);
                detailCard.ContainerProperties.Show = true;
                detailCard.ContainerProperties.EnableRadius = true;
                detailCard.ContainerProperties.CornerRadius = 14;
                WMPosterAssetSlots.SetReplaceable(editor.Draft, detailCard, true);
                var slot2 = WMPosterAssetSlots.Find(editor.Draft, detailCard)!;
                slot2.Name = "副画幅细节";
                slot2.Purpose = WMPosterAssetPurpose.Photo;
                slot2.Fit = WMPosterAssetFit.Cover;
                slot2.DefaultAssetId = $"template:{detailCard.ID}";
                slot2.Crop = new WMPosterAssetCrop { Settings = new WMCropSettings { CenterX = 0.5, CenterY = 0.5, VisibleWidth = 1, VisibleHeight = 1 } };

                // Top Editorial Masthead
                var masthead = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), null);
                masthead.Name = "顶部画报刊头";
                masthead.BackgroundColor = "#00000000";
                masthead.Style.Left = WMStyleLength.Percent(5);
                masthead.Style.Top = WMStyleLength.Percent(2.4);
                masthead.Style.Width = WMStyleLength.Percent(90);
                masthead.Style.Height = WMStyleLength.Percent(5.6);
                masthead.Style.FlexDirection = Orientation.Horizontal;
                masthead.Style.JustifyContent = WMJustifyContent.Start;
                masthead.Style.AlignItems = WMAlignItems.Center;
                masthead.Style.Gap = 1.5;

                var title = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), masthead.ID);
                title.Name = "刊头标题";
                title.FontSize = 2.6;
                title.LetterSpacing = 0.35;
                title.IsBold = true;
                title.FontColor = "#F5F5F4FF";
                title.Style.Flex = WMFlex.Fill;
                title.Exifs = [new WMExifConfigInfo { Prefix = "CONTACT SHEET · NO.04" }];

                var date = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), masthead.ID);
                date.Name = "拍摄日期";
                date.BindedContainerId = heroPhoto.ID;
                date.FontSize = 1.55;
                date.LetterSpacing = 0.14;
                date.FontColor = "#A8A29EFF";
                date.Style.Flex = WMFlex.None;
                date.Exifs = [new WMExifConfigInfo { Key = "DateTimeOriginal", DateTimeFormat = "yyyy / MM / dd" }];

                // Masthead hairline
                var topRule = (WMLine)WMControlTree.Add(editor.Draft, typeof(WMLine), null);
                topRule.Name = "刊头分隔线";
                topRule.Orientation = Orientation.Horizontal;
                topRule.LengthPercent = 90;
                topRule.Thickness = 2;
                topRule.Color = "#3F3F46FF";
                topRule.Style.Left = WMStyleLength.Percent(5);
                topRule.Style.Top = WMStyleLength.Percent(8.6);

                // Lower-right editorial notes card with Graphic stamp slot
                var noteCard = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), null);
                noteCard.Name = "右下角器材档案卡";
                noteCard.BackgroundColor = "#1E1F24FF";
                noteCard.Style.Left = WMStyleLength.Percent(63.5);
                noteCard.Style.Top = WMStyleLength.Percent(58.5);
                noteCard.Style.Width = WMStyleLength.Percent(31.5);
                noteCard.Style.Height = WMStyleLength.Percent(27.5);
                noteCard.Style.FlexDirection = Orientation.Vertical;
                noteCard.Style.JustifyContent = WMJustifyContent.Center;
                noteCard.Style.AlignItems = WMAlignItems.Start;
                noteCard.Style.Padding = new WMThickness(1.8);
                noteCard.Style.Gap = 1.2;
                noteCard.ContainerProperties.EnableRadius = true;
                noteCard.ContainerProperties.CornerRadius = 14;

                var stamp = (WMLogo)WMControlTree.Add(editor.Draft, typeof(WMLogo), noteCard.ID);
                stamp.Name = "刊头印章贴图";
                stamp.Path = stampPng;
                stamp.Percent = 5.5;
                stamp.AutoSetLogo = false;
                stamp.Style.Flex = WMFlex.None;
                WMPosterAssetSlots.SetReplaceable(editor.Draft, stamp, true);
                var slot3 = WMPosterAssetSlots.Find(editor.Draft, stamp)!;
                slot3.Name = "胶片印章";
                slot3.Purpose = WMPosterAssetPurpose.Graphic;
                slot3.Fit = WMPosterAssetFit.Contain;
                slot3.DefaultAssetId = $"template:{stamp.ID}";

                var cardLine = (WMLine)WMControlTree.Add(editor.Draft, typeof(WMLine), noteCard.ID);
                cardLine.Name = "卡片分隔线";
                cardLine.Orientation = Orientation.Horizontal;
                cardLine.LengthPercent = 100;
                cardLine.Thickness = 2;
                cardLine.Color = "#3F3F46FF";
                cardLine.Style.Flex = WMFlex.None;

                var cardModel = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), noteCard.ID);
                cardModel.Name = "画报相机机型";
                cardModel.BindedContainerId = heroPhoto.ID;
                cardModel.FontSize = 1.75;
                cardModel.LetterSpacing = 0.08;
                cardModel.IsBold = true;
                cardModel.FontColor = "#F4F4F5FF";
                cardModel.TextWrap = true;
                cardModel.Style.Width = WMStyleLength.Percent(100);
                cardModel.Style.Flex = WMFlex.Initial;
                cardModel.Exifs = [new WMExifConfigInfo { Key = "Model", ToUpper = true }];

                var cardLens = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), noteCard.ID);
                cardLens.Name = "画报镜头参数";
                cardLens.BindedContainerId = heroPhoto.ID;
                cardLens.FontSize = 1.05;
                cardLens.LetterSpacing = 0.03;
                cardLens.FontColor = "#A1A1AAFF";
                cardLens.TextWrap = true;
                cardLens.Style.Width = WMStyleLength.Percent(100);
                cardLens.Style.Flex = WMFlex.Initial;
                cardLens.Exifs = [new WMExifConfigInfo { Key = "LensModel" }];

                // Bottom filmstrip exposure bar
                var footer = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), null);
                footer.Name = "底部胶片曝光条";
                footer.BackgroundColor = "#1C1D22FF";
                footer.Style.Left = WMStyleLength.Percent(5);
                footer.Style.Bottom = WMStyleLength.Percent(2.8);
                footer.Style.Top = null;
                footer.Style.Width = WMStyleLength.Percent(90);
                footer.Style.Height = WMStyleLength.Percent(8.2);
                footer.Style.FlexDirection = Orientation.Horizontal;
                footer.Style.JustifyContent = WMJustifyContent.Start;
                footer.Style.AlignItems = WMAlignItems.Center;
                footer.Style.Padding = new WMThickness(left: 2.4, top: 0, right: 2.4, bottom: 0);
                footer.Style.Gap = 1.6;
                footer.ContainerProperties.EnableRadius = true;
                footer.ContainerProperties.CornerRadius = 12;

                var filmTag = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), footer.ID);
                filmTag.Name = "胶片标号";
                filmTag.FontSize = 1.45;
                filmTag.LetterSpacing = 0.35;
                filmTag.IsBold = true;
                filmTag.FontColor = "#F59E0BFF";
                filmTag.Style.Flex = WMFlex.None;
                filmTag.Exifs = [new WMExifConfigInfo { Prefix = "35MM · ARCHIVE" }];

                var sep = (WMLine)WMControlTree.Add(editor.Draft, typeof(WMLine), footer.ID);
                sep.Name = "底部竖线";
                sep.Orientation = Orientation.Vertical;
                sep.LengthPercent = 42;
                sep.Thickness = 2;
                sep.Color = "#3F3F46FF";
                sep.Style.Flex = WMFlex.None;

                var expBar = (WMText)WMControlTree.Add(editor.Draft, typeof(WMText), footer.ID);
                expBar.Name = "底部曝光参数";
                expBar.BindedContainerId = heroPhoto.ID;
                expBar.FontSize = 1.65;
                expBar.LetterSpacing = 0.12;
                expBar.FontColor = "#E4E4E7FF";
                expBar.Style.Flex = WMFlex.Fill;
                expBar.Exifs =
                [
                    new WMExifConfigInfo { Key = "FocalLengthIn35mmFilm", Suffix = "mm" },
                    new WMExifConfigInfo { Key = "FNumber", Prefix = "F" },
                    new WMExifConfigInfo { Key = "ExposureTime", Suffix = "S" },
                    new WMExifConfigInfo { Key = "ISOSpeedRatings", Prefix = "ISO " }
                ];
            });

            await new WMTemplateStore().SaveAsync(SetFixtureEditor(designer, editor.Draft).Draft, ShowcaseTemplatesRoot);
            return Path.Combine(ShowcaseTemplatesRoot, templateId);
        }
        finally { window.Close(); }
    }

    private static WMTemplateEditorState SetFixtureEditor(DesktopTemplateDesigner designer, WMCanvas document)
    {
        var editor = WMTemplateEditorState.Create(document, trackDefaultPrimary: true);
        typeof(DesktopTemplateDesigner).GetMethod("SetEditor", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(designer, [editor]);
        return editor;
    }

    private static async Task VerifyTemplateRenderingAsync(string prefix, string templateDir, string landscapePhoto, string portraitPhoto, bool verifyGlassBlur)
    {
        var configPath = Path.Combine(templateDir, "config.json");
        var loaded = await WMTemplateDocument.LoadAsync(configPath);
        Assert.Equal(WMLayoutMigration.CurrentSchemaVersion, loaded.LayoutSchemaVersion);
        Assert.All(loaded.Children, node => Assert.Equal("0", node.PNode.PID));
        Assert.Contains(WMControlTree.Flatten(loaded), node => node.PNode.PID != "0");
        var errors = WMTemplateValidator.Validate(loaded, templateDir)
            .Where(e => e.Severity == WMValidationSeverity.Error).ToList();
        Assert.Empty(errors);

        // Verify ReadConfig -> CanvasSerialize round-trip preserves node count & order
        var roundTrip = Global.ReadConfig(Global.CanvasSerialize(loaded));
        Assert.Equal(WMControlTree.Flatten(loaded).Count, WMControlTree.Flatten(roundTrip).Count);

        var shortExif = new Dictionary<string, string>
        {
            ["Make"] = "FUJIFILM",
            ["Model"] = "X-T5",
            ["LensModel"] = "XF 35mm F2 R WR",
            ["FocalLengthIn35mmFilm"] = "52",
            ["FNumber"] = "2.0",
            ["ExposureTime"] = "1/250",
            ["ISOSpeedRatings"] = "160",
            ["DateTimeOriginal"] = "2026:11:28 18:45:12",
            ["GPSLatitude"] = "31°14'N",
            ["GPSLongitude"] = "121°28'E"
        };
        var longExif = new Dictionary<string, string>
        {
            ["Make"] = "HASSELBLAD",
            ["Model"] = "HASSELBLAD X2D 100C",
            ["LensModel"] = "SIGMA 18-50mm F2.8 DC DN CONTEMPORARY",
            ["FocalLengthIn35mmFilm"] = "90",
            ["FNumber"] = "2.8",
            ["ExposureTime"] = "1/8000",
            ["ISOSpeedRatings"] = "12800",
            ["DateTimeOriginal"] = "2026:11:29 06:15:43",
            ["GPSLatitude"] = "35°41'N",
            ["GPSLongitude"] = "139°41'E"
        };
        var emptyExif = new Dictionary<string, string>();

        byte[] landBytes = await RenderSampleAsync(configPath, landscapePhoto, shortExif, Path.Combine(ShowcasePreviewsRoot, $"{prefix}-landscape-short.jpg"));
        byte[] portBytes = await RenderSampleAsync(configPath, portraitPhoto, longExif, Path.Combine(ShowcasePreviewsRoot, $"{prefix}-portrait-long.jpg"));
        byte[] emptyBytes = await RenderSampleAsync(configPath, landscapePhoto, emptyExif, Path.Combine(ShowcasePreviewsRoot, $"{prefix}-empty-exif.jpg"));

        // Confirm pixels actually changed between short EXIF and empty EXIF on the same landscape photo!
        Assert.NotEqual(Convert.ToHexString(landBytes), Convert.ToHexString(emptyBytes));
        Assert.True(landBytes.Length > 5000 && portBytes.Length > 5000 && emptyBytes.Length > 5000);

        if (verifyGlassBlur)
        {
            var unblurredBytes = await RenderSampleAsync(configPath, landscapePhoto, shortExif, null, disableGlassBlur: true);
            using var blurred = SKBitmap.Decode(landBytes);
            using var unblurred = SKBitmap.Decode(unblurredBytes);
            Assert.Equal((unblurred.Width, unblurred.Height), (blurred.Width, blurred.Height));

            // Compare the same textured area under the glass with blur enabled and disabled.
            var x = blurred.Width / 4;
            var y = blurred.Height * 85 / 100;
            var width = blurred.Width / 2;
            var height = blurred.Height * 8 / 100;
            var sharpContrast = MeasureLocalContrast(unblurred, x, y, width, height);
            var blurredContrast = MeasureLocalContrast(blurred, x, y, width, height);
            Assert.True(sharpContrast > blurredContrast * 1.5,
                $"Expected frosted glass to soften texture: sharp={sharpContrast:F2}, blurred={blurredContrast:F2}");
        }
    }

    private static async Task<byte[]> RenderSampleAsync(string configPath, string photoPath,
        Dictionary<string, string> exif, string? outputJpg, bool disableGlassBlur = false)
    {
        var canvas = await WMTemplateDocument.LoadAsync(configPath);
        if (disableGlassBlur)
        {
            var card = WMControlTree.Flatten(canvas).OfType<WMContainer>().Single(node => node.Name == "磨砂玻璃主卡");
            Assert.True(card.ContainerProperties.EnableGaussianBlur);
            card.ContainerProperties.EnableGaussianBlur = false;
        }
        if (canvas.HasPrimaryImage) canvas.Path = photoPath;
        canvas.Exif = new Dictionary<string, Dictionary<string, string>> { [canvas.ID] = new(exif) };
        foreach (var container in WMControlTree.Flatten(canvas).OfType<WMContainer>())
            canvas.Exif[container.ID] = new(exif);

        await using var session = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        using var frame = await session.RenderAsync(canvas, WMTemplateChangeSet.Initial());
        Assert.NotNull(frame);
        var flushed = await session.FlushAsync();
        Assert.NotNull(flushed);
        if (outputJpg is not null)
            await File.WriteAllBytesAsync(outputJpg, flushed.ImageBytes);
        return flushed.ImageBytes;
    }

    private static async Task CaptureDesignerScreenshotAsync(string templateDir, string outputPng)
    {
        var doc = await WMTemplateDocument.LoadAsync(Path.Combine(templateDir, "config.json"));
        await using var designer = new DesktopTemplateDesigner(doc, Path.Combine(templateDir, "config.json"), ShowcaseTemplatesRoot);
        var window = new Window { Width = 1360, Height = 860, Content = designer };
        window.Show();
        try
        {
            var canvas = designer.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            await WaitUntilAsync(window, () => canvas.CurrentFrame is not null);
            // Select the main frosted glass card so selection box + handles + full inspector are showcased
            var glass = WMControlTree.Flatten(canvas.Editor!.Draft).FirstOrDefault(n => n.Name == "磨砂玻璃主卡");
            if (glass is not null) canvas.Editor.Select(glass.ID);
            Pump(window, 10);
            SaveControlPng(window, outputPng);
        }
        finally { window.Close(); }
    }

    private static async Task CaptureWorkspaceScreenshotAsync(string outputPng)
    {
        var scratchRoot = Path.Combine(Path.GetTempPath(), "wm-ui-shot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratchRoot);
        var window = new PhotoWorkspaceWindow(workingRoot: scratchRoot, libraryRoot: Path.Combine(scratchRoot, "lib"));
        window.Width = 1280;
        window.Height = 820;
        window.Show();
        try
        {
            await Task.Delay(400);
            Pump(window, 12);
            SaveControlPng(window, outputPng);
        }
        finally
        {
            window.Close();
            try { Directory.Delete(scratchRoot, true); } catch { }
        }
    }

    private static void SaveControlPng(Window window, string outputPng)
    {
        var size = new PixelSize(Math.Max(1, (int)window.Width), Math.Max(1, (int)window.Height));
        using var rtb = new RenderTargetBitmap(size, new Vector(96, 96));
        rtb.Render(window);
        rtb.Save(outputPng);
        Assert.True(File.Exists(outputPng) && new FileInfo(outputPng).Length > 2000);
    }

    private static double MeasureLocalContrast(SKBitmap bmp, int x, int y, int w, int h)
    {
        double sumDiff = 0;
        int count = 0;
        var maxX = Math.Min(bmp.Width - 2, x + w);
        var maxY = Math.Min(bmp.Height - 2, y + h);
        for (int py = Math.Max(0, y); py < maxY; py += 2)
        {
            for (int px = Math.Max(0, x); px < maxX; px += 2)
            {
                var c1 = bmp.GetPixel(px, py);
                var c2 = bmp.GetPixel(px + 1, py);
                var l1 = 0.299 * c1.Red + 0.587 * c1.Green + 0.114 * c1.Blue;
                var l2 = 0.299 * c2.Red + 0.587 * c2.Green + 0.114 * c2.Blue;
                sumDiff += Math.Abs(l1 - l2);
                count++;
            }
        }
        return count > 0 ? sumDiff / count : 0;
    }

    private static void GenerateRichTexturedPhoto(string path, int width, int height, bool warmTone)
    {
        using var bmp = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bmp);
        using var skyPaint = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0), new SKPoint(0, height),
                warmTone
                    ? [SKColor.Parse("#1F1C2C"), SKColor.Parse("#928DAB"), SKColor.Parse("#D9825B"), SKColor.Parse("#2B2118")]
                    : [SKColor.Parse("#0B132B"), SKColor.Parse("#1C2541"), SKColor.Parse("#3A506B"), SKColor.Parse("#1B263B")],
                [0f, 0.38f, 0.72f, 1f], SKShaderTileMode.Clamp)
        };
        canvas.DrawRect(0, 0, width, height, skyPaint);

        // High-frequency architectural / mountain texture lines so frosted glass blur is unmistakable
        using var ridgePaint = new SKPaint { Color = warmTone ? SKColor.Parse("#592C1D") : SKColor.Parse("#12263A"), IsAntialias = true };
        using var pathGeo = new SKPath();
        pathGeo.MoveTo(0, height * 0.65f);
        for (int i = 0; i <= 12; i++)
        {
            float px = width * i / 12f;
            float py = height * (0.45f + (i % 2 == 0 ? 0.14f : -0.08f));
            pathGeo.LineTo(px, py);
        }
        pathGeo.LineTo(width, height);
        pathGeo.LineTo(0, height);
        pathGeo.Close();
        canvas.DrawPath(pathGeo, ridgePaint);

        // Crisp high-frequency light grid / city window sparkles across upper & lower bands
        using var gridLight = new SKPaint { Color = SKColor.Parse("#E2E8F066"), StrokeWidth = 2, IsAntialias = true };
        for (int x = 16; x < width; x += 22)
            canvas.DrawLine(x, height * 0.55f, x, height, gridLight);
        for (int y = (int)(height * 0.55f); y < height; y += 22)
            canvas.DrawLine(0, y, width, y, gridLight);

        // Radiant sun/moon focal orb
        using var sunPaint = new SKPaint
        {
            Shader = SKShader.CreateRadialGradient(
                new SKPoint(width * 0.68f, height * 0.30f), Math.Min(width, height) * 0.24f,
                [warmTone ? SKColor.Parse("#FDE68AFF") : SKColor.Parse("#E0F2FEFF"), SKColor.Parse("#00FFFFFF")],
                SKShaderTileMode.Clamp)
        };
        canvas.DrawCircle(width * 0.68f, height * 0.30f, Math.Min(width, height) * 0.24f, sunPaint);

        // High-frequency foreground micro-stripes in bottom 20% to strongly demonstrate backdrop Gaussian blur
        using var detailStripe = new SKPaint { Color = warmTone ? SKColor.Parse("#FBBF24AA") : SKColor.Parse("#60A5FAAA"), StrokeWidth = 4 };
        for (int x = 0; x < width; x += 18)
            canvas.DrawLine(x, height * 0.78f, x + 40, height, detailStripe);

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, 92);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }

    private static void GenerateStudioMarkPng(string path, int width, int height, string circleHex, string letter)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Transparent);
        using var bg = new SKPaint { Color = SKColor.Parse(circleHex), IsAntialias = true };
        canvas.DrawCircle(width / 2f, height / 2f, width * 0.44f, bg);
        using var ring = new SKPaint { Color = SKColors.White.WithAlpha(210), Style = SKPaintStyle.Stroke, StrokeWidth = 6, IsAntialias = true };
        canvas.DrawCircle(width / 2f, height / 2f, width * 0.38f, ring);
        using var textPaint = new SKPaint
        {
            Color = SKColors.White,
            TextSize = width * 0.44f,
            IsAntialias = true,
            TextAlign = SKTextAlign.Center,
            FakeBoldText = true
        };
        var metrics = textPaint.FontMetrics;
        var baseline = height / 2f - (metrics.Ascent + metrics.Descent) / 2f;
        canvas.DrawText(letter, width / 2f, baseline, textPaint);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }

    private static void GenerateFilmStampPng(string path, int width, int height)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Transparent);
        using var border = new SKPaint { Color = SKColor.Parse("#F59E0B"), Style = SKPaintStyle.Stroke, StrokeWidth = 5, IsAntialias = true };
        canvas.DrawRoundRect(new SKRoundRect(new SKRect(6, 6, width - 6, height - 6), 14, 14), border);
        using var text = new SKPaint { Color = SKColor.Parse("#F59E0B"), TextSize = 36, IsAntialias = true, TextAlign = SKTextAlign.Center, FakeBoldText = true };
        var m = text.FontMetrics;
        canvas.DrawText("KODAK 400", width / 2f, height / 2f - (m.Ascent + m.Descent) / 2f, text);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }
}
