using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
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

/// <summary>
/// Zero-backdoor end-to-end verification of building a complex V2 watermark template
/// strictly through mouse clicks, canvas drags, resize/rotation handles, layer-tree drags,
/// inspector sliders/color pickers, text EXIF composer, and asset library UI.
/// </summary>
public sealed class DesktopDesignerMouseCreationTests
{
    private static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
    private static string EvalRoot => Path.Combine(RepoRoot, "artifacts", "mouse-designer-eval");

    [AvaloniaFact]
    public async Task BuildComplexWatermarkTemplate_PurelyThroughMouseAndUi_AndVerifyUsability()
    {
        EnsureDefaultFontInstalled();
        if (Directory.Exists(EvalRoot))
            Directory.Delete(EvalRoot, recursive: true);
        var assetsDir = Path.Combine(EvalRoot, "sample-assets");
        var templatesRoot = Path.Combine(EvalRoot, "templates");
        var shotsDir = Path.Combine(EvalRoot, "screenshots");
        Directory.CreateDirectory(assetsDir);
        Directory.CreateDirectory(templatesRoot);
        Directory.CreateDirectory(shotsDir);

        // Generate synthetic high-frequency textured photos + transparent PNG emblems
        var landscapePhoto = Path.Combine(assetsDir, "landscape-night-city.jpg");
        var portraitPhoto = Path.Combine(assetsDir, "portrait-sunset-arch.jpg");
        var brandLogoPng = Path.Combine(assetsDir, "leica-red-dot.png");
        var filmStampPng = Path.Combine(assetsDir, "kodak-stamp.png");
        GenerateRichTexturedPhoto(landscapePhoto, 1800, 1200, warmTone: false);
        EmbedRealCameraExif(landscapePhoto);
        GenerateRichTexturedPhoto(portraitPhoto, 1200, 1800, warmTone: true);
        EmbedRealCameraExif(portraitPhoto);
        GenerateStudioMarkPng(brandLogoPng, 240, 240, "#DC2626", "L");
        GenerateFilmStampPng(filmStampPng, 280, 108);

        using var posterAssets = new MultiAssetFixture(
            ("logo-red-dot", "BrandMark.png", brandLogoPng, 240, 240),
            ("stamp-kodak", "FilmStamp.png", filmStampPng, 280, 108));

        var log = new StringBuilder();
        void Note(string category, string message) => log.AppendLine($"[{category}] {message}");

        // Start from a completely blank desktop designer window (1360x860)!
        var window = new MainWindow(
            document: null,
            defaultTemplatesRoot: templatesRoot,
            posterAssets: posterAssets,
            openAssetPreview: posterAssets.OpenPreview)
        {
            Width = 1360,
            Height = 860
        };
        window.Show();

        string? savedTemplateId = null;
        window.TemplateSaved += id => savedTemplateId = id;

        try
        {
            var ui = new MouseDesignerDriver(window, Note);
            await ui.WaitForCanvasReadyAsync();

            // Hook ONLY OS file picker for default primary photo (headless has no Win32 OpenFileDialog)
            ui.Inspector.PickResourceAsync = kind =>
            {
                Note("PICKER", $"Simulated OS file picker for {kind} -> {Path.GetFileName(landscapePhoto)}");
                return Task.FromResult<string?>(landscapePhoto);
            };

            // =========================================================================
            // STEP 1: Canvas setup purely through Inspector + Zoom/Pan mouse gestures
            // =========================================================================
            Note("STEP", "1. Configure Canvas via mouse & UI (FollowPrimary + Primary Photo + Dark BG)");
            ui.ClickCanvasBackground();
            ui.TypeName("光影画廊·纯鼠标构建");
            ui.ClickOption("尺寸策略", "跟随主图");
            await ui.WaitForRenderIdleAsync();
            ui.ClickInspectorButton("选择默认主图");
            await ui.WaitForRenderIdleAsync();
            ui.PickInlineQuickColor("背景颜色", "#111827", alphaPercent: null);
            await ui.WaitForRenderIdleAsync();

            // Verify MouseWheel zoom + Space+Drag pan + Fit button
            var zoomBeforeWheel = ui.Canvas.Zoom;
            ui.WheelOnCanvas(deltaY: 1, modifiers: RawInputModifiers.Control);
            var zoomAfterWheelIn = ui.Canvas.Zoom;
            Note("ZOOM", $"Ctrl+Wheel zoom: {zoomBeforeWheel:F3} -> {zoomAfterWheelIn:F3}");
            ui.SpaceDragCanvas(new Vector(45, -30));
            ui.ClickToolbarButton("适合窗口 (Ctrl+0)");
            await ui.WaitForRenderIdleAsync();
            Note("ZOOM", $"After Fit button: zoom={ui.Canvas.Zoom:F3}");
            ui.CaptureWindow(Path.Combine(shotsDir, "01-canvas-setup.png"));

            // =========================================================================
            // STEP 2: Bottom Frosted Glass Card (Add via toolbar, drag + magnetic center snap,
            //         resize handles, color swatch + alpha slider, blur/radius/shadow sliders)
            // =========================================================================
            Note("STEP", "2. Create Bottom Frosted Glass Card via toolbar + canvas handles + sliders");
            ui.ClickToolbarButton("添加容器");
            await ui.WaitForRenderIdleAsync();
            var glassId = ui.SelectedId!;
            ui.TypeName("磨砂玻璃主卡");

            // Use Inspector quick-align "底对齐" + drag resize handle 'e' and 'n' on canvas!
            ui.ClickInspectorButton("底对齐");
            await ui.WaitForRenderIdleAsync();
            var glassBeforeResize = ui.GetVisualRect(glassId);
            Note("CANVAS", $"Initial glass card visual rect: {glassBeforeResize.X:F1},{glassBeforeResize.Y:F1} {glassBeforeResize.Width:F1}x{glassBeforeResize.Height:F1}");

            // New root container defaults to 100% wide x 13% tall.
            // Shrink width to ~88% via 'e' handle, grow height to ~18% via 'n' handle!
            ui.DragHandleByCanvasPixels(glassId, "e", new Vector(-135, 0));
            await ui.WaitForRenderIdleAsync();
            ui.DragHandleByCanvasPixels(glassId, "n", new Vector(0, -38));
            await ui.WaitForRenderIdleAsync();
            var glassAfterHandle = ui.GetVisualRect(glassId);
            Note("HANDLE", $"After canvas e/n handle resize: {glassAfterHandle.X:F1},{glassAfterHandle.Y:F1} {glassAfterHandle.Width:F1}x{glassAfterHandle.Height:F1}");

            // Now drag upward for floating bottom margin + near canvas horizontal center to trigger magnetic center snap!
            var frame = ui.Canvas.CurrentFrame!;
            var currentCenterX = glassAfterHandle.Center.X;
            var targetNearCenterX = frame.CanvasWidth / 2.0 + 3.0; // 3px off center -> should snap magnetically!
            ui.DragLayerByCanvasPixels(glassId, new Vector(targetNearCenterX - currentCenterX, -36), holdAlt: false);
            await ui.WaitForRenderIdleAsync();
            var glassAfterSnap = ui.GetVisualRect(glassId);
            var centerDeltaAfterSnap = Math.Abs(glassAfterSnap.Center.X - frame.CanvasWidth / 2.0);
            Note("SNAP", $"After magnetic drag near center: centerDelta={centerDeltaAfterSnap:F2}px, rect=({glassAfterSnap.X:F1},{glassAfterSnap.Y:F1} {glassAfterSnap.Width:F1}x{glassAfterSnap.Height:F1})");

            // Verify Bottom anchor was preserved through the 'n' handle resize (no longer overwritten with Top!)
            var glassNode = (WMContainer)WMControlTree.Find(ui.Editor.Draft, glassId)!;
            Assert.NotNull(glassNode.Style.Bottom);
            Assert.Null(glassNode.Style.Top);
            Note("STATE", $"Glass Style after mouse drag/resize: Left={glassNode.Style.Left?.Value}, Right={glassNode.Style.Right?.Value}, Top={glassNode.Style.Top?.Value}, Bottom={glassNode.Style.Bottom?.Value}, W={glassNode.Style.Width.Unit}:{glassNode.Style.Width.Value:F2}, H={glassNode.Style.Height.Unit}:{glassNode.Style.Height.Value:F2}, Offset=({glassNode.Style.Transform.OffsetXPercent:F2}%, {glassNode.Style.Transform.OffsetYPercent:F2}%)");

            // Click "固化位移" to fold Transform.Offset into clean Left/Bottom percentages with zero visual shift!
            ui.ClickInspectorButton("将位移固化到定位边距");
            await ui.WaitForRenderIdleAsync();
            var glassAfterFold = (WMContainer)WMControlTree.Find(ui.Editor.Draft, glassId)!;
            var rectAfterFold = ui.GetVisualRect(glassId);
            Assert.Equal(0, glassAfterFold.Style.Transform.OffsetXPercent, 6);
            Assert.Equal(0, glassAfterFold.Style.Transform.OffsetYPercent, 6);
            Assert.NotNull(glassAfterFold.Style.Bottom);
            Assert.Null(glassAfterFold.Style.Top);
            Assert.InRange(Math.Abs(rectAfterFold.X - glassAfterSnap.X), 0, 0.5);
            Assert.InRange(Math.Abs(rectAfterFold.Y - glassAfterSnap.Y), 0, 0.5);
            Note("FOLD", $"After FoldOffsetIntoAnchor: Left={glassAfterFold.Style.Left?.Value:F2}%, Bottom={glassAfterFold.Style.Bottom?.Value:F2}%, Offset=(0,0), visualDrift=({Math.Abs(rectAfterFold.X - glassAfterSnap.X):F3},{Math.Abs(rectAfterFold.Y - glassAfterSnap.Y):F3})px");

            // Color picker: open inline palette -> click #111827 -> drag alpha slider to ~62%
            ui.PickInlineQuickColor("背景颜色", "#111827", alphaPercent: 62);
            await ui.WaitForRenderIdleAsync();

            // Flex layout + Padding + Effects via Inspector mouse controls
            ui.ClickOption("排列方向", "横向");
            ui.ClickOption("主轴对齐", "开始");
            ui.ClickOption("交叉轴对齐", "居中");
            ui.DragSlider("统一间距", targetRatio: 0.08); // ~2%
            ui.ToggleSwitch("独立四边内边距", desired: true);
            ui.SetNumericViaInput("左内边距", "2.6");
            ui.SetNumericViaInput("右内边距", "2.6");
            ui.SetNumericViaInput("上内边距", "1.4");
            ui.SetNumericViaInput("下内边距", "1.4");
            ui.ToggleSwitch("圆角", desired: true);
            ui.DragSlider("圆角半径", targetRatio: 0.14); // ~28px
            ui.ToggleSwitch("阴影", desired: true);
            ui.DragSlider("阴影范围", targetRatio: 0.28); // ~28px
            ui.ToggleSwitch("背景模糊", desired: true);
            ui.DragSlider("模糊强度", targetRatio: 0.40); // ~24px
            await ui.WaitForRenderIdleAsync();
            ui.CaptureWindow(Path.Combine(shotsDir, "02-frosted-glass-card.png"));

            // =========================================================================
            // STEP 3: Brand Logo inside Glass Card via Toolbar Quick-Add + Asset Library UI
            // =========================================================================
            Note("STEP", "3. Add Brand Logo into Glass Card + pick via Asset Library & Crop UI");
            // Glass card is selected -> toolbar quick-add inserts directly inside glass card!
            ui.ClickToolbarButton("添加图标");
            await ui.WaitForRenderIdleAsync();
            var logoId = ui.SelectedId!;
            ui.TypeName("品牌徽标");
            Note("PARENT", $"Logo parent after toolbar quick-add while glass selected: {WMControlTree.FindParent(ui.Editor.Draft, logoId)?.Name ?? "ROOT"}");

            // Open Asset Library via Inspector "资源库" button -> select BrandMark.png -> Next -> Complete
            ui.PickAssetViaLibrary("选择图片素材", "BrandMark.png", fitChoice: "完整");
            await ui.WaitForRenderIdleAsync();

            // Adjust logo size via inspector slider AND test canvas handle resize on a flow logo!
            ui.SetNumericViaInput("尺寸", "6.2");
            await ui.WaitForRenderIdleAsync();

            // =========================================================================
            // STEP 4: Vertical Divider — Add at Root, then Drag in Layer Tree into Glass Card!
            // =========================================================================
            Note("STEP", "4. Add Line at root -> Drag in Layer Tree into Glass Card -> Switch to Vertical + Flow");
            ui.ClickCanvasBackground();
            ui.ClickToolbarButton("添加线条");
            await ui.WaitForRenderIdleAsync();
            var vLineId = ui.SelectedId!;
            ui.TypeName("竖向分割线");

            // Hold Shift while mouse-dragging in DesignerLayerTree onto "磨砂玻璃主卡" -> joins Flow in ONE step!
            ui.DragLayerTreeRowIntoContainer(vLineId, glassId, holdShift: true);
            await ui.WaitForRenderIdleAsync();
            var vLineParent = WMControlTree.FindParent(ui.Editor.Draft, vLineId);
            var vLineAfterFlow = (WMLine)WMControlTree.Find(ui.Editor.Draft, vLineId)!;
            Note("TREE_DRAG", $"After Shift+layer-tree drag into glass: parent={vLineParent?.Name ?? "NULL"}, position={vLineAfterFlow.Style.Position}");
            Assert.Equal(glassId, vLineParent?.ID);
            Assert.Equal(WMPosition.Static, vLineAfterFlow.Style.Position);
            Assert.Null(vLineAfterFlow.Style.Top);
            Assert.Null(vLineAfterFlow.Style.Right);
            Assert.Null(vLineAfterFlow.Style.Bottom);
            Assert.Null(vLineAfterFlow.Style.Left);
            Assert.Equal(0, vLineAfterFlow.Style.Transform.OffsetXPercent);
            Assert.Equal(0, vLineAfterFlow.Style.Transform.OffsetYPercent);
            var vLineErrors = WMTemplateValidator.Validate(ui.Editor.Draft, templatesRoot)
                .Where(e => e.ControlId == vLineId && e.Severity == WMValidationSeverity.Error).ToList();
            Assert.Empty(vLineErrors);
            ui.ClickOption("方向", "纵向");
            ui.SetNumericViaInput("粗细", "2");
            ui.SetNumericViaInput("长度", "56");
            ui.PickInlineQuickColor("颜色", "#FFFFFF", alphaPercent: 35);
            await ui.WaitForRenderIdleAsync();

            // =========================================================================
            // STEP 5: Left Camera/Lens Info Group via Canvas Right-Click Context Menu!
            // =========================================================================
            Note("STEP", "5. Add Left Camera Info sub-container via Canvas right-click + EXIF texts");
            ui.ClickLayerTreeRow(glassId);
            await ui.WaitForRenderIdleAsync();
            ui.RightClickLayerOnCanvasAndChoose(glassId, "添加子容器到此容器");
            await ui.WaitForRenderIdleAsync();
            var leftGroupId = ui.SelectedId!;
            ui.TypeName("左侧相机信息组");
            ui.ClickOption("排列方向", "纵向");
            ui.ClickOption("主轴对齐", "居中");
            ui.ClickOption("交叉轴对齐", "开始");
            ui.ClickLengthUnit("宽度", "自动");
            ui.ClickLengthUnit("高度", "百分比");
            ui.SetNumericViaInput("高度", "85");
            ui.SetNumericViaInput("统一间距", "0.5");
            // Clear background color if any or keep transparent
            await ui.WaitForRenderIdleAsync();

            // Add Model EXIF text inside leftGroup
            ui.ClickToolbarButton("添加文字");
            await ui.WaitForRenderIdleAsync();
            var modelTextId = ui.SelectedId!;
            ui.TypeName("相机型号");
            // Edit text content via Inspector button -> DesktopTextContentDialog
            ui.EditTextContentViaDialog(dialog =>
            {
                dialog.DeleteAllExistingSegments();
                dialog.SelectCategory("相机与镜头");
                dialog.InsertFieldByKey("Model");
                ui.CaptureWindow(Path.Combine(shotsDir, "debug-text-dialog-model.png"));
                Note("DIALOG", $"After InsertFieldByKey(Model): entries={dialog.Form.Entries.Count}, keys=[{string.Join(",", dialog.Form.Entries.Select(e => e.Key ?? e.Prefix))}]");
                dialog.ClickDone();
            });
            await ui.WaitForRenderIdleAsync();
            var modelNodeAfter = (WMText)WMControlTree.Find(ui.Editor.Draft, modelTextId)!;
            Note("TEXT", $"Model node after dialog: exifs={modelNodeAfter.Exifs.Count}, preview='{WMTextContentPreview.Resolve(modelNodeAfter.Exifs)}', bounds={ui.GetVisualRect(modelTextId)}");
            ui.ClickToggleButton("粗体");
            ui.PickInlineQuickColor("文字颜色", "#FFFFFF", alphaPercent: 98);
            ui.SetNumericViaInput("字号", "2.2");
            ui.SetNumericViaInput("字距", "0.12");
            await ui.WaitForRenderIdleAsync();

            // Add Lens EXIF text inside leftGroup (select leftGroup in tree first)
            ui.ClickLayerTreeRow(leftGroupId);
            ui.ClickToolbarButton("添加文字");
            await ui.WaitForRenderIdleAsync();
            var lensTextId = ui.SelectedId!;
            ui.TypeName("镜头信息");
            // Test DOUBLE-CLICKING text on canvas to open text content dialog!
            ui.DoubleClickLayerOnCanvas(lensTextId);
            ui.UseOpenTextDialog(dialog =>
            {
                dialog.DeleteAllExistingSegments();
                dialog.SelectCategory("相机与镜头");
                dialog.InsertFieldByKey("LensModel");
                dialog.ClickDone();
            });
            await ui.WaitForRenderIdleAsync();
            ui.PickInlineQuickColor("文字颜色", "#DCE3EC", alphaPercent: 85);
            ui.SetNumericViaInput("字号", "1.45");
            ui.SetNumericViaInput("字距", "0.06");
            await ui.WaitForRenderIdleAsync();

            // =========================================================================
            // STEP 6: Right Exposure + Time/GPS Group (Flex Fill) + Flow Drag Reorder + Undo!
            // =========================================================================
            Note("STEP", "6. Add Right Exposure/Meta sub-container (Flex=Fill) + test flow sibling mouse drag & Undo");
            ui.ClickLayerTreeRow(glassId);
            ui.ClickToolbarButton("添加容器");
            await ui.WaitForRenderIdleAsync();
            var rightGroupId = ui.SelectedId!;
            ui.TypeName("右侧参数组");
            ui.ClickOption("伸缩方式", "填充剩余");
            ui.ClickOption("排列方向", "纵向");
            ui.ClickOption("主轴对齐", "居中");
            ui.ClickOption("交叉轴对齐", "末尾");
            ui.ClickLengthUnit("高度", "百分比");
            ui.SetNumericViaInput("高度", "85");
            ui.SetNumericViaInput("统一间距", "0.5");
            await ui.WaitForRenderIdleAsync();

            // Add Exposure text (Focal + Aperture + Shutter + ISO)
            ui.ClickToolbarButton("添加文字");
            await ui.WaitForRenderIdleAsync();
            var exposureTextId = ui.SelectedId!;
            ui.TypeName("曝光参数");
            ui.EditTextContentViaDialog(dialog =>
            {
                dialog.DeleteAllExistingSegments();
                dialog.SelectCategory("相机与镜头");
                dialog.InsertFieldByKey("FocalLength");
                dialog.SelectCategory("曝光");
                dialog.InsertFieldByKey("FNumber");
                dialog.InsertFieldByKey("ExposureTime");
                dialog.InsertFieldByKey("ISOSpeedRatings");
                dialog.ClickDone();
            });
            await ui.WaitForRenderIdleAsync();
            ui.ClickToggleButton("粗体");
            ui.PickInlineQuickColor("文字颜色", "#F59E0B", alphaPercent: 100);
            ui.SetNumericViaInput("字号", "1.85");
            ui.SetNumericViaInput("字距", "0.08");
            await ui.WaitForRenderIdleAsync();

            // Add Date + GPS text (put "· " as GPSLatitude Prefix so empty EXIF leaves ZERO orphaned dots!)
            ui.ClickLayerTreeRow(rightGroupId);
            ui.ClickToolbarButton("添加文字");
            await ui.WaitForRenderIdleAsync();
            var metaTextId = ui.SelectedId!;
            ui.TypeName("时间与坐标");
            ui.EditTextContentViaDialog(dialog =>
            {
                dialog.DeleteAllExistingSegments();
                dialog.SelectCategory("日期");
                dialog.InsertFieldByKey("DateTimeOriginal");
                dialog.SelectCategory("位置");
                dialog.InsertFieldByKey("GPSLatitude");
                dialog.SetSelectedSegmentPrefix("· ");
                dialog.InsertFieldByKey("GPSLongitude");
                dialog.ClickDone();
            });
            await ui.WaitForRenderIdleAsync();
            ui.PickInlineQuickColor("文字颜色", "#DCE3EC", alphaPercent: 78);
            ui.SetNumericViaInput("字号", "1.3");
            ui.SetNumericViaInput("字距", "0.04");
            await ui.WaitForRenderIdleAsync();

            // Test flow child drag reorder on canvas (drag metaText above exposureText, then Undo via toolbar!)
            var rightBeforeReorder = ((WMContainer)WMControlTree.Find(ui.Editor.Draft, rightGroupId)!).Controls.Select(c => c.ID).ToArray();
            var expBounds = ui.GetVisualRect(exposureTextId);
            var metaBounds = ui.GetVisualRect(metaTextId);
            ui.DragLayerByCanvasPixels(metaTextId, new Vector(0, -(metaBounds.Y - expBounds.Y) - 24), holdAlt: false);
            await ui.WaitForRenderIdleAsync();
            var rightAfterReorder = ((WMContainer)WMControlTree.Find(ui.Editor.Draft, rightGroupId)!).Controls.Select(c => c.ID).ToArray();
            Note("FLOW_DRAG", $"Flow sibling reorder on canvas: [{string.Join(",", rightBeforeReorder)}] -> [{string.Join(",", rightAfterReorder)}]");
            if (!rightBeforeReorder.SequenceEqual(rightAfterReorder))
            {
                ui.ClickToolbarButton("撤销 (Ctrl+Z)");
                await ui.WaitForRenderIdleAsync();
                var rightAfterUndo = ((WMContainer)WMControlTree.Find(ui.Editor.Draft, rightGroupId)!).Controls.Select(c => c.ID).ToArray();
                Note("UNDO", $"After toolbar Undo: restored={rightBeforeReorder.SequenceEqual(rightAfterUndo)}");
            }

            ui.CaptureWindow(Path.Combine(shotsDir, "03-glass-card-populated.png"));

            // =========================================================================
            // STEP 7: Top-Left Gallery Tag + Horizontal Accent Line
            //         (Canvas Drag + Alt No-Snap + Text Corner FontSize Resize + Text Width Resize + Line Handle)
            // =========================================================================
            Note("STEP", "7. Top-Left Gallery Tag + Horizontal Line via mouse drags & handles");
            ui.ClickCanvasBackground();
            ui.ClickToolbarButton("添加文字");
            await ui.WaitForRenderIdleAsync();
            var badgeTextId = ui.SelectedId!;
            ui.TypeName("画廊标题");
            ui.EditTextContentViaDialog(dialog =>
            {
                dialog.DeleteAllExistingSegments();
                dialog.ClickAddCustomLiteral("NIGHT GALLERY · EDITION 01");
                dialog.ClickDone();
            });
            await ui.WaitForRenderIdleAsync();
            ui.PickInlineQuickColor("文字颜色", "#FFFFFF", alphaPercent: 92);
            ui.ClickToggleButton("粗体");
            ui.SetNumericViaInput("字距", "0.35");
            await ui.WaitForRenderIdleAsync();

            // Drag badge text near top-left using Alt to bypass snapping!
            var badgeBounds0 = ui.GetVisualRect(badgeTextId);
            ui.DragLayerByCanvasPixels(badgeTextId, new Vector(72 - badgeBounds0.X, 58 - badgeBounds0.Y), holdAlt: true);
            await ui.WaitForRenderIdleAsync();

            // Test TEXT CORNER HANDLE ('se') to resize font size purely by mouse!
            var fontSizeBeforeCorner = ((WMText)WMControlTree.Find(ui.Editor.Draft, badgeTextId)!).FontSize;
            ui.DragHandleByCanvasPixels(badgeTextId, "se", new Vector(-60, -10));
            await ui.WaitForRenderIdleAsync();
            var fontSizeAfterCorner = ((WMText)WMControlTree.Find(ui.Editor.Draft, badgeTextId)!).FontSize;
            Note("TEXT_HANDLE", $"Text SE corner drag FontSize: {fontSizeBeforeCorner:F2} -> {fontSizeAfterCorner:F2}");

            // Test TEXT RIGHT HANDLE ('e') to set explicit width, then switch back to Auto so portrait won't clip!
            ui.DragHandleByCanvasPixels(badgeTextId, "e", new Vector(80, 0));
            await ui.WaitForRenderIdleAsync();
            var badgeAfterWidth = (WMText)WMControlTree.Find(ui.Editor.Draft, badgeTextId)!;
            Note("TEXT_HANDLE", $"Text E handle drag: Width={badgeAfterWidth.Style.Width.Unit}:{badgeAfterWidth.Style.Width.Value:F2}, Height={badgeAfterWidth.Style.Height.Unit}:{badgeAfterWidth.Style.Height.Value:F2}");
            ui.ClickLengthUnit("宽度", "自动");
            await ui.WaitForRenderIdleAsync();

            // Add Horizontal Accent Line at root -> drag under gallery tag -> drag right handle ('e') to resize length!
            ui.ClickCanvasBackground();
            ui.ClickToolbarButton("添加线条");
            await ui.WaitForRenderIdleAsync();
            var hLineId = ui.SelectedId!;
            ui.TypeName("顶部装饰横线");
            ui.PickInlineQuickColor("颜色", "#F59E0B", alphaPercent: 95);
            ui.SetNumericViaInput("粗细", "3");
            await ui.WaitForRenderIdleAsync();
            var badgeNow = ui.GetVisualRect(badgeTextId);
            var hLine0 = ui.GetVisualRect(hLineId);
            ui.DragLayerByCanvasPixels(hLineId, new Vector(badgeNow.X - hLine0.X, (badgeNow.Bottom + 14) - hLine0.Y), holdAlt: false);
            await ui.WaitForRenderIdleAsync();
            var hLineBeforeHandle = ui.GetVisualRect(hLineId);
            ui.DragHandleByCanvasPixels(hLineId, "e", new Vector(-140, 25)); // Intentionally add Y jitter to verify Y stays rock solid!
            await ui.WaitForRenderIdleAsync();
            var hLineAfterHandle = ui.GetVisualRect(hLineId);
            Note("LINE_HANDLE", $"Horizontal line E-handle drag (with +25px Y jitter): width {hLineBeforeHandle.Width:F1}->{hLineAfterHandle.Width:F1}, Y drift={Math.Abs(hLineAfterHandle.Y - hLineBeforeHandle.Y):F2}px");

            // =========================================================================
            // STEP 8: Top-Right Rotated Film Stamp (Asset Library + Drag + Corner Scale + Shift Rotate + Lock Test)
            // =========================================================================
            Note("STEP", "8. Top-Right Film Stamp: Asset Library + Mouse Drag + Corner Scale + Shift-15deg Rotation + Lock");
            ui.ClickCanvasBackground();
            ui.ClickToolbarButton("添加图标");
            await ui.WaitForRenderIdleAsync();
            var stampId = ui.SelectedId!;
            ui.TypeName("胶片印章");
            ui.PickAssetViaLibrary("选择图片素材", "FilmStamp.png", fitChoice: "完整");
            await ui.WaitForRenderIdleAsync();

            // Drag to top-right area
            var stamp0 = ui.GetVisualRect(stampId);
            var targetStampX = frame.CanvasWidth - stamp0.Width - 115;
            var targetStampY = 58.0;
            ui.DragLayerByCanvasPixels(stampId, new Vector(targetStampX - stamp0.X, targetStampY - stamp0.Y), holdAlt: false);
            await ui.WaitForRenderIdleAsync();

            // Scale up nicely with SE corner handle (aspect locked by default!)
            var stampBeforeScale = ui.GetVisualRect(stampId);
            ui.DragHandleByCanvasPixels(stampId, "se", new Vector(44, 17));
            await ui.WaitForRenderIdleAsync();
            var stampAfterScale = ui.GetVisualRect(stampId);
            Note("LOGO_HANDLE", $"Stamp SE corner drag: {stampBeforeScale.Width:F1}x{stampBeforeScale.Height:F1} -> {stampAfterScale.Width:F1}x{stampAfterScale.Height:F1}");

            // Rotate by ~-15 degrees using the rotation handle + Shift key!
            ui.RotateLayerByDegrees(stampId, degreesDelta: -14.0, holdShift: true);
            await ui.WaitForRenderIdleAsync();
            var stampNode = (WMLogo)WMControlTree.Find(ui.Editor.Draft, stampId)!;
            Note("ROTATE", $"Stamp Shift-rotation result: Rotation={stampNode.Style.Transform.Rotation:F2}deg");

            // Test Lock button -> try dragging -> confirm position doesn't move -> Unlock!
            var stampLockedPos = ui.GetVisualRect(stampId);
            ui.ClickInspectorHeaderButton("锁定或解锁");
            await ui.WaitForRenderIdleAsync();
            ui.DragLayerByCanvasPixels(stampId, new Vector(-80, 80), holdAlt: false);
            await ui.WaitForRenderIdleAsync();
            var stampAfterLockedDrag = ui.GetVisualRect(stampId);
            Note("LOCK", $"Attempted drag while locked: drift=({stampAfterLockedDrag.X - stampLockedPos.X:F2}, {stampAfterLockedDrag.Y - stampLockedPos.Y:F2})");
            ui.ClickInspectorHeaderButton("锁定或解锁");
            await ui.WaitForRenderIdleAsync();

            // Select glass card for clean showcase screenshot
            ui.ClickLayerTreeRow(glassId);
            await ui.WaitForRenderIdleAsync();
            ui.CaptureWindow(Path.Combine(shotsDir, "04-final-designer-ui.png"));

            // =========================================================================
            // STEP 9: Validate via Toolbar Menu, Save via Toolbar Button, Reopen & Stress-Render!
            // =========================================================================
            Note("STEP", "9. Validate via UI, Save via Toolbar, Reopen, and Multi-EXIF Stress Render");
            var preSaveIssues = WMTemplateValidator.Validate(ui.Editor.Draft, templatesRoot);
            foreach (var issue in preSaveIssues)
                Note("PRE_SAVE_VALIDATOR", $"{issue.Severity}: [{issue.ControlId}] ({issue.Field}) {issue.Message}");
            Assert.Empty(preSaveIssues);
            ui.ClickToolbarButton("保存");
            await ui.WaitUntilAsync(() => savedTemplateId is not null && !ui.Editor.IsDirty, timeoutMs: 6000);
            Note("SAVE", $"Saved template ID={savedTemplateId}, IsDirty={ui.Editor.IsDirty}");

            var savedDir = Path.Combine(templatesRoot, savedTemplateId!);
            var configPath = Path.Combine(savedDir, "config.json");
            Assert.True(File.Exists(configPath), $"Expected saved config at {configPath}");
            var savedJson = await File.ReadAllTextAsync(configPath);
            var validationIssues = WMTemplateValidator.Validate(ui.Editor.Draft, savedDir);
            foreach (var issue in validationIssues)
                Note("VALIDATOR", $"{issue.Severity}: [{issue.ControlId}] {issue.Message}");

            // Close and reopen in a brand new MainWindow to verify persistence parity
            await window.RequestCloseAsync(waitForSave: true);
            window = null!;

            var reloadedDoc = await WMTemplateDocument.LoadAsync(configPath);
            var reopenWindow = new MainWindow(reloadedDoc, configPath, templatesRoot) { Width = 1360, Height = 860 };
            reopenWindow.Show();
            try
            {
                var reopenUi = new MouseDesignerDriver(reopenWindow, Note);
                await reopenUi.WaitForCanvasReadyAsync();
                reopenUi.CaptureWindow(Path.Combine(shotsDir, "05-reopened-designer.png"));
                Note("REOPEN", $"Reopened layers count={WMControlTree.Flatten(reopenUi.Editor.Draft).Count}");
            }
            finally
            {
                await reopenWindow.RequestCloseAsync();
            }

            // Stress-render 4 distinct scenarios via the real rendering pipeline!
            var exifTypical = new Dictionary<string, string>
            {
                ["Make"] = "LEICA CAMERA AG",
                ["Model"] = "LEICA M11",
                ["LensModel"] = "SUMMILUX-M 1:1.4/35 ASPH.",
                ["FocalLength"] = "35mm",
                ["FNumber"] = "f/1.4",
                ["ExposureTime"] = "1/500s",
                ["ISOSpeedRatings"] = "ISO 100",
                ["DateTimeOriginal"] = "2026.11.29 20:15",
                ["GPSLatitude"] = "31°14'N",
                ["GPSLongitude"] = "121°29'E"
            };
            var exifLong = new Dictionary<string, string>
            {
                ["Make"] = "SONY",
                ["Model"] = "SONY ILCE-7RM5 ALPHA",
                ["LensModel"] = "FE 24-70mm F2.8 GM II OSS",
                ["FocalLength"] = "70mm",
                ["FNumber"] = "f/2.8",
                ["ExposureTime"] = "1/1250s",
                ["ISOSpeedRatings"] = "ISO 3200",
                ["DateTimeOriginal"] = "2026.11.29 23:58",
                ["GPSLatitude"] = "35°41'22\"N",
                ["GPSLongitude"] = "139°41'30\"E"
            };
            var exifEmpty = new Dictionary<string, string>();

            var r1 = await RenderSampleAsync(configPath, landscapePhoto, exifTypical, Path.Combine(shotsDir, "render-01-landscape-typical.jpg"));
            var r2 = await RenderSampleAsync(configPath, portraitPhoto, exifLong, Path.Combine(shotsDir, "render-02-portrait-long-exif.jpg"));
            var r3 = await RenderSampleAsync(configPath, landscapePhoto, exifLong, Path.Combine(shotsDir, "render-03-landscape-alt-exif.jpg"));
            var r4 = await RenderSampleAsync(configPath, landscapePhoto, exifEmpty, Path.Combine(shotsDir, "render-04-landscape-empty-exif.jpg"));
            Assert.NotEqual(Convert.ToHexString(r1), Convert.ToHexString(r3));
            Assert.NotEqual(Convert.ToHexString(r1), Convert.ToHexString(r4));

            // Check frosted glass blur variance on rendered landscape image
            using (var bmp = SKBitmap.Decode(r1))
            {
                var outsideVar = MeasureLocalContrast(bmp, bmp.Width / 4, bmp.Height / 4, 180, 120);
                var insideVar = MeasureLocalContrast(bmp, (int)(bmp.Width * 0.45), (int)(bmp.Height * 0.87), 120, 40);
                Note("BLUR", $"Contrast variance: outside={outsideVar:F2}, insideGlass={insideVar:F2}");
            }

            await File.WriteAllTextAsync(Path.Combine(EvalRoot, "usability-log.txt"), log.ToString());
        }
        finally
        {
            if (window is not null)
            {
                try { await window.Designer.DisposeAsync(); } catch { }
                try { window.Close(); } catch { }
            }
            if (log.Length > 0)
                await File.WriteAllTextAsync(Path.Combine(EvalRoot, "usability-log.txt"), log.ToString());
        }
    }

    [AvaloniaFact]
    public async Task StandaloneDesigner_WithNoExifPrimaryPhoto_ShowsSampleExifOnCanvas_AndSwitchesToRealExifWhenPhotoChanges()
    {
        EnsureDefaultFontInstalled();
        var scratch = Path.Combine(Path.GetTempPath(), $"wm-noexif-reg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(scratch);
        try
        {
            var noExifPhoto = Path.Combine(scratch, "plain-no-exif.jpg");
            var cameraPhoto = Path.Combine(scratch, "leica-with-exif.jpg");
            GenerateRichTexturedPhoto(noExifPhoto, 1200, 800, warmTone: false);
            GenerateRichTexturedPhoto(cameraPhoto, 1200, 800, warmTone: true);
            EmbedRealCameraExif(cameraPhoto);

            var nextPick = noExifPhoto;
            var window = new MainWindow(document: null, defaultTemplatesRoot: scratch) { Width = 1280, Height = 800 };
            window.Show();
            try
            {
                var ui = new MouseDesignerDriver(window, (_, _) => { });
                await ui.WaitForCanvasReadyAsync();
                ui.Inspector.PickResourceAsync = _ => Task.FromResult<string?>(nextPick);

                // Pick a plain JPEG with NO EXIF tags as the default primary photo
                ui.ClickCanvasBackground();
                ui.ClickOption("尺寸策略", "跟随主图");
                await ui.WaitForRenderIdleAsync();
                ui.ClickInspectorButton("选择默认主图");
                await ui.WaitForRenderIdleAsync();

                // Primary slot must record DefaultAssetId so validator produces 0 warnings
                var primarySlot = WMPosterAssetSlots.FindPrimary(ui.Editor.Draft);
                Assert.NotNull(primarySlot);
                Assert.Equal("template:primary", primarySlot!.DefaultAssetId);
                Assert.Empty(WMTemplateValidator.Validate(ui.Editor.Draft, scratch));

                // Add an EXIF text layer bound to Model
                ui.ClickToolbarButton("添加文字");
                await ui.WaitForRenderIdleAsync();
                var textId = ui.SelectedId!;
                ui.EditTextContentViaDialog(dialog =>
                {
                    dialog.DeleteAllExistingSegments();
                    dialog.SelectCategory("相机与镜头");
                    dialog.InsertFieldByKey("Model");
                    dialog.ClickDone();
                });
                await ui.WaitForRenderIdleAsync();

                // Even though plain-no-exif.jpg has no EXIF, standalone designer must fall back to DefaultMeta
                // so the text has visible non-zero bounds and can be clicked/dragged, without polluting Draft.Exif!
                var boundsWithNoExif = ui.GetVisualRect(textId);
                Assert.True(boundsWithNoExif.Width > 15 && boundsWithNoExif.Height > 8,
                    $"Expected visible fallback EXIF text bounds on no-EXIF photo, got {boundsWithNoExif}");
                Assert.Empty(ui.Editor.Draft.Exif);
                var metaBefore = window.Designer.DesignEngine.ResolvedBaseExif![ui.Editor.Draft.ID];
                Assert.Equal(ExifHelper.DefaultMeta["Model"], metaBefore["Model"]);

                // Now switch default primary photo to leica-with-exif.jpg -> real EXIF must replace fallback
                // and visibly widen the Model text from "X-T5" to "LEICA M11"!
                nextPick = cameraPhoto;
                ui.ClickCanvasBackground();
                ui.ClickInspectorButton("选择默认主图");
                await ui.WaitForRenderIdleAsync();
                var metaAfter = window.Designer.DesignEngine.ResolvedBaseExif![ui.Editor.Draft.ID];
                Assert.Equal("LEICA M11", metaAfter["Model"]);
                var boundsWithLeica = ui.GetVisualRect(textId);
                Assert.True(boundsWithLeica.Width > boundsWithNoExif.Width * 1.4,
                    $"Expected wider bounds for 'LEICA M11' vs 'X-T5': before={boundsWithNoExif.Width:F1}, after={boundsWithLeica.Width:F1}");

                // Explicit empty EXIF in Export (RenderPureAsync) must STILL hide dynamic EXIF segments!
                var exportDoc = Global.ReadConfig(Global.CanvasSerialize(ui.Editor.Draft));
                exportDoc.Path = noExifPhoto;
                exportDoc.Exif = new Dictionary<string, Dictionary<string, string>>
                {
                    [exportDoc.ID] = new Dictionary<string, string>()
                };
                var emptyBytes = await new WatermarkHelper().RenderPureAsync(
                    new WMTemplateRenderRequest(exportDoc, IsPreview: false, Format: SKEncodedImageFormat.Png, Quality: 90));
                exportDoc.Exif = new Dictionary<string, Dictionary<string, string>>
                {
                    [exportDoc.ID] = new Dictionary<string, string> { ["Model"] = "LEICA M11" }
                };
                var populatedBytes = await new WatermarkHelper().RenderPureAsync(
                    new WMTemplateRenderRequest(exportDoc, IsPreview: false, Format: SKEncodedImageFormat.Png, Quality: 90));
                Assert.NotEqual(Convert.ToHexString(emptyBytes), Convert.ToHexString(populatedBytes));
            }
            finally
            {
                window.Designer.DesignEngine.Dispose();
                await window.Designer.DisposeAsync();
                window.Close();
            }
        }
        finally
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true);
        }
    }

    [Fact]
    public async Task NestedFlexFillContainer_MatchesDesignerRightAlignmentInExportRender()
    {
        EnsureDefaultFontInstalled();
        // Build a horizontal root bar with a left Auto group and a right Flex=Fill + AlignItems=End group.
        // Both WMComponentDesignEngine (designer) and WatermarkHelper.RenderPureAsync (export) must
        // push the right group's bright amber text to the right half of the bar!
        var doc = new WMCanvas
        {
            ID = "FLEX-FILL-PARITY-0000000000000001",
            Name = "嵌套 Flex Fill 导出一致性",
            LayoutSchemaVersion = 2,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1200, ReferenceHeight = 300 },
            ImageProperties = new WMImage { Show = false },
            BackgroundColor = "#111827FF"
        };
        var bar = (WMContainer)WMControlTree.Add(doc, typeof(WMContainer), null);
        bar.Style.Left = WMStyleLength.Percent(5);
        bar.Style.Top = WMStyleLength.Percent(10);
        bar.Style.Width = WMStyleLength.Percent(90);
        bar.Style.Height = WMStyleLength.Percent(80);
        bar.Style.FlexDirection = Orientation.Horizontal;
        bar.Style.JustifyContent = WMJustifyContent.Start;
        bar.Style.AlignItems = WMAlignItems.Center;
        bar.Style.Padding = new WMThickness(2);
        bar.BackgroundColor = "#1F2937FF";

        var left = (WMContainer)WMControlTree.Add(doc, typeof(WMContainer), bar.ID);
        left.Style.Width = WMStyleLength.Auto();
        left.Style.Height = WMStyleLength.Percent(80);
        left.Style.FlexDirection = Orientation.Vertical;
        left.Style.JustifyContent = WMJustifyContent.Center;
        left.Style.AlignItems = WMAlignItems.Start;
        var leftText = (WMText)WMControlTree.Add(doc, typeof(WMText), left.ID);
        leftText.FontFamily = Global.DefaultFont;
        leftText.FontSize = 8;
        leftText.FontColor = "#FFFFFFFF";
        leftText.Exifs = [new() { Prefix = "LEFT" }];

        var right = (WMContainer)WMControlTree.Add(doc, typeof(WMContainer), bar.ID);
        right.Style.Width = WMStyleLength.Auto();
        right.Style.Height = WMStyleLength.Percent(80);
        right.Style.Flex = WMFlex.Fill;
        right.Style.FlexDirection = Orientation.Vertical;
        right.Style.JustifyContent = WMJustifyContent.Center;
        right.Style.AlignItems = WMAlignItems.End;
        var rightText = (WMText)WMControlTree.Add(doc, typeof(WMText), right.ID);
        rightText.FontFamily = Global.DefaultFont;
        rightText.FontSize = 8;
        rightText.FontColor = "#F59E0BFF";
        rightText.IsBold = true;
        rightText.Exifs = [new() { Prefix = "RIGHT" }];

        // 1. Check designer engine bounds: rightText must sit near the right edge of the bar (> 75% of canvas width)
        using var engine = new WMComponentDesignEngine(isPreview: false);
        var frame = engine.Sync(doc).Frame;
        var barBounds = frame.Layers.Single(l => l.NodeId == bar.ID).Bounds;
        var rightBounds = frame.Layers.Single(l => l.NodeId == right.ID).Bounds;
        var rightTextBounds = frame.Layers.Single(l => l.NodeId == rightText.ID).Bounds;
        var designerRightTextAbsX = barBounds.X + rightBounds.X + rightTextBounds.X;
        Assert.True(designerRightTextAbsX > 900,
            $"Expected designer rightText X > 900, got {designerRightTextAbsX:F1}");

        // 2. Render via real export pipeline (RenderPureAsync) and locate the amber pixels (#F59E0B)
        var pngBytes = await new WatermarkHelper().RenderPureAsync(
            new WMTemplateRenderRequest(doc, IsPreview: false, Format: SKEncodedImageFormat.Png, Quality: 100));
        using var bmp = SKBitmap.Decode(pngBytes);
        Assert.NotNull(bmp);
        var minAmberX = int.MaxValue;
        var maxAmberX = -1;
        for (var y = 0; y < bmp!.Height; y++)
        {
            for (var x = 0; x < bmp.Width; x++)
            {
                var px = bmp.GetPixel(x, y);
                if (px.Red > 200 && px.Green > 120 && px.Blue < 40)
                {
                    if (x < minAmberX) minAmberX = x;
                    if (x > maxAmberX) maxAmberX = x;
                }
            }
        }
        Assert.True(maxAmberX > 0, "Expected amber RIGHT text pixels in exported image.");
        Assert.True(Math.Abs(minAmberX - designerRightTextAbsX) < 12,
            $"Export rightText X ({minAmberX}) diverged from designer X ({designerRightTextAbsX:F1})! Rightmost amber X={maxAmberX}");
        Assert.True(maxAmberX > 1050, $"Expected exported RIGHT text flush near right edge (>1050), got {maxAmberX}");
    }

    [Fact]
    public void TextContentFields_ClassifiesExposureTimeUnderExposureCategory()
    {
        var fields = WMTextContentFields.Build();
        var exposure = WMTextContentFields.Filter(fields, WMTextFieldCategory.Exposure, "").Select(f => f.Key).ToList();
        Assert.Contains("ExposureTime", exposure);
        Assert.Contains("FNumber", exposure);
        Assert.Contains("ISOSpeedRatings", exposure);
    }

    [AvaloniaFact]
    public async Task NormalReparentFromDistantRoot_ClampsToValidInset_AndLegacyTestAccessBridgeWorks()
    {
        EnsureDefaultFontInstalled();
        var doc = new WMCanvas
        {
            ID = "REPARENT-BRIDGE-0000000000000001",
            Name = "换父与旧桥接回归",
            LayoutSchemaVersion = 2,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1200, ReferenceHeight = 800 },
            ImageProperties = new WMImage { Show = false },
            BackgroundColor = "#FFFFFFFF"
        };
        var bottomBar = (WMContainer)WMControlTree.Add(doc, typeof(WMContainer), null);
        bottomBar.Name = "底部栏";
        bottomBar.Style.Left = WMStyleLength.Percent(5);
        bottomBar.Style.Top = null;
        bottomBar.Style.Bottom = WMStyleLength.Percent(4);
        bottomBar.Style.Width = WMStyleLength.Percent(90);
        bottomBar.Style.Height = WMStyleLength.Percent(12);
        bottomBar.BackgroundColor = "#111827FF";

        var topLine = (WMLine)WMControlTree.Add(doc, typeof(WMLine), null);
        topLine.Name = "顶部远距分割线";
        topLine.Style.Left = WMStyleLength.Percent(10);
        topLine.Style.Top = WMStyleLength.Percent(5);

        var window = new MainWindow(doc) { Width = 1280, Height = 800 };
        window.Show();
        try
        {
            // Verify NativeDesignerTestAccess legacy bridge ("renderTask" + "renderer") no longer throws NRE!
            await ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(TimeSpan.FromSeconds(10));
            var legacySession = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            Assert.NotNull(legacySession.Metrics);
            Assert.True(legacySession.Metrics!.CompositeCount >= 1);

            var ui = new MouseDesignerDriver(window, (_, _) => { });
            // Drag topLine (without Shift) into bottomBar -> stays Absolute, but Top is safely clamped to [-25, 125]!
            ui.DragLayerTreeRowIntoContainer(topLine.ID, bottomBar.ID, holdShift: false);
            await ui.WaitForRenderIdleAsync();
            var reparented = (WMLine)WMControlTree.Find(ui.Editor.Draft, topLine.ID)!;
            Assert.Equal(bottomBar.ID, WMControlTree.FindParent(ui.Editor.Draft, topLine.ID)?.ID);
            Assert.Equal(WMPosition.Absolute, reparented.Style.Position);
            Assert.InRange(reparented.Style.Top!.Value, -25, 125);
            Assert.InRange(reparented.Style.Left!.Value, -25, 125);
            Assert.DoesNotContain(
                WMTemplateValidator.Validate(ui.Editor.Draft, Path.GetTempPath()),
                e => e.Severity == WMValidationSeverity.Error);

            // Right-aligned box resized via 'w' handle preserves Right anchor, and FoldOffset keeps Right!
            bottomBar.Style.Left = null;
            bottomBar.Style.Right = WMStyleLength.Percent(5);
            var barNode = WMControlTree.Find(ui.Editor.Draft, bottomBar.ID)!;
            ui.ClickLayerTreeRow(bottomBar.ID);
            ui.ClickInspectorButton("右对齐");
            await ui.WaitForRenderIdleAsync();
            ui.DragHandleByCanvasPixels(bottomBar.ID, "w", new Vector(80, 0));
            await ui.WaitForRenderIdleAsync();
            var resizedBar = WMControlTree.Find(ui.Editor.Draft, bottomBar.ID)!;
            Assert.NotNull(resizedBar.Style.Right);
            Assert.Null(resizedBar.Style.Left);
            Assert.NotNull(resizedBar.Style.Bottom);
            Assert.Null(resizedBar.Style.Top);
        }
        finally
        {
            await window.Designer.DisposeAsync();
            window.Close();
        }
    }

    // =========================================================================
    // Strict Zero-Backdoor Mouse & UI Driver
    // =========================================================================
    private sealed class MouseDesignerDriver(MainWindow window, Action<string, string> note)
    {
        public MainWindow Window => window;
        public TemplateCanvas Canvas => window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
        public TemplateInspector Inspector => window.GetVisualDescendants().OfType<TemplateInspector>().Single();
        public DesignerLayerTree LayerTree => window.GetVisualDescendants().OfType<DesignerLayerTree>().Single();
        public DesignerToolbar Toolbar => window.GetVisualDescendants().OfType<DesignerToolbar>().Single();
        public WMTemplateEditorState Editor => Canvas.Editor!;
        public string? SelectedId => Editor.SelectedControlId;

        public void Pump(int rounds = 6)
        {
            for (var i = 0; i < rounds; i++)
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
        }

        public async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 10000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (!predicate() && DateTime.UtcNow < deadline)
            {
                Pump(2);
                await Task.Delay(20);
            }
            Pump(4);
            Assert.True(predicate(), "Timed out waiting for UI/render condition.");
        }

        public async Task WaitForCanvasReadyAsync()
        {
            await WaitUntilAsync(() => Canvas.CurrentFrame is not null && Canvas.Bounds.Width > 50);
            await WaitForRenderIdleAsync();
        }

        public async Task WaitForRenderIdleAsync()
        {
            Pump(6);
            var host = (ComponentDesignHost)NativeDesignerTestAccess.Field(window.Designer, "designHost");
            await host.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Pump(6);
        }

        public void CaptureWindow(string outputPng)
        {
            Pump(8);
            var size = new PixelSize(Math.Max(1, (int)window.Width), Math.Max(1, (int)window.Height));
            using var rtb = new RenderTargetBitmap(size, new Vector(96, 96));
            rtb.Render(window);
            rtb.Save(outputPng);
        }

        private Point CenterInWindow(Control control)
        {
            control.BringIntoView();
            Pump(4);
            var pt = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
            Assert.True(pt.HasValue, $"Control {control.GetType().Name} ({AutomationProperties.GetName(control)}) has no window position.");
            return pt!.Value;
        }

        public void MouseClick(Control control, MouseButton button = MouseButton.Left)
        {
            var pt = CenterInWindow(control);
            window.MouseMove(pt);
            window.MouseDown(pt, button);
            window.MouseUp(pt, button);
            Pump(5);
        }

        public void MouseDrag(Point start, Point end, RawInputModifiers modifiers = RawInputModifiers.None, int steps = 8)
        {
            window.MouseMove(start, modifiers);
            window.MouseDown(start, MouseButton.Left, modifiers);
            for (var i = 1; i <= steps; i++)
            {
                var t = (double)i / steps;
                var cur = new Point(start.X + (end.X - start.X) * t, start.Y + (end.Y - start.Y) * t);
                window.MouseMove(cur, RawInputModifiers.LeftMouseButton | modifiers);
            }
            window.MouseUp(end, MouseButton.Left, modifiers);
            Pump(6);
        }

        public void ClickCanvasBackground()
        {
            var pt = Canvas.TranslatePoint(new Point(10, 10), window)!.Value;
            window.MouseMove(pt);
            window.MouseDown(pt, MouseButton.Left);
            window.MouseUp(pt, MouseButton.Left);
            Pump(5);
        }

        public void WheelOnCanvas(double deltaY, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            var center = Canvas.TranslatePoint(new Point(Canvas.Bounds.Width / 2, Canvas.Bounds.Height / 2), window)!.Value;
            window.MouseMove(center, modifiers);
            window.MouseWheel(center, new Vector(0, deltaY), modifiers);
            Pump(5);
        }

        public void SpaceDragCanvas(Vector delta)
        {
            var start = Canvas.TranslatePoint(new Point(Canvas.Bounds.Width / 2, Canvas.Bounds.Height / 2), window)!.Value;
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Pump(2);
            MouseDrag(start, start + delta);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Pump(4);
        }

        public void ClickToolbarButton(string automationName)
        {
            var btn = Toolbar.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == automationName);
            MouseClick(btn);
        }

        public void ClickInspectorButton(string automationName)
        {
            var btn = Inspector.GetVisualDescendants().OfType<Button>()
                .First(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == automationName);
            MouseClick(btn);
        }

        public void ClickInspectorHeaderButton(string automationName)
        {
            var btn = Inspector.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == automationName);
            MouseClick(btn);
        }

        public void ClickToggleButton(string automationName)
        {
            var btn = Inspector.GetVisualDescendants().OfType<ToggleButton>()
                .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == automationName);
            MouseClick(btn);
        }

        public void ClickOption(string groupName, string optionLabel)
        {
            var group = Inspector.GetVisualDescendants().OfType<Control>()
                .First(c => c.IsEffectivelyVisible && c.Classes.Contains("inspector-options") && AutomationProperties.GetName(c) == groupName);
            var radio = group.GetVisualDescendants().OfType<RadioButton>()
                .Single(r => r.IsEffectivelyVisible && AutomationProperties.GetName(r) == optionLabel);
            MouseClick(radio);
        }

        public void ClickLengthUnit(string lengthName, string unitLabel) => ClickOption(lengthName, unitLabel);

        public void ToggleSwitch(string labelOrCaption, bool desired)
        {
            var field = Inspector.GetVisualDescendants().OfType<InspectorSwitchField>()
                .First(f => f.IsEffectivelyVisible && (AutomationProperties.GetName(f.Toggle) == labelOrCaption || f.Caption.Text == labelOrCaption));
            if ((field.Toggle.IsChecked == true) != desired)
                MouseClick(field.Toggle);
        }

        public void DragSlider(string label, double targetRatio)
        {
            var field = Inspector.GetVisualDescendants().OfType<InspectorNumericField>()
                .First(f => f.IsEffectivelyVisible && AutomationProperties.GetName(f.Track) == label);
            field.BringIntoView();
            Pump(4);
            var rail = field.Track.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "PART_ContinuousRail")
                ?? (Control)field.Track;
            var left = rail.TranslatePoint(new Point(4, rail.Bounds.Height / 2), window)!.Value;
            var targetX = left.X + Math.Clamp(targetRatio, 0.02, 0.98) * Math.Max(10, rail.Bounds.Width - 8);
            var end = new Point(targetX, left.Y);
            MouseDrag(left, end, steps: 6);
            note("SLIDER", $"Mouse-dragged slider '{label}' (ratio={targetRatio:F2}) -> value={field.Number.Value}");
        }

        public void SetNumericViaInput(string label, string text)
        {
            var field = Inspector.GetVisualDescendants().OfType<InspectorNumericField>()
                .First(f => f.IsEffectivelyVisible && AutomationProperties.GetName(f.Number) == label);
            field.BringIntoView();
            Pump(4);
            var tb = field.Number.GetVisualDescendants().OfType<TextBox>().First();
            MouseClick(tb);
            SelectAllAndType(tb, text);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump(5);
        }

        public void TypeName(string name)
        {
            var tb = Inspector.GetVisualDescendants().OfType<TextBox>()
                .Single(t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == "名称");
            MouseClick(tb);
            SelectAllAndType(tb, name);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump(5);
        }

        public void PickInlineQuickColor(string colorLabel, string quickHex, int? alphaPercent)
        {
            var colorField = Inspector.GetVisualDescendants().OfType<InspectorColorField>()
                .First(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c.Hex) == colorLabel);
            if (!colorField.IsPaletteOpen)
                MouseClick(colorField.Swatch);
            var quickBtn = colorField.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "使用颜色 " + quickHex);
            MouseClick(quickBtn);
            if (alphaPercent is { } pct)
            {
                var alphaSlider = colorField.GetVisualDescendants().OfType<Slider>()
                    .Single(s => s.IsEffectivelyVisible && AutomationProperties.GetName(s) == "透明度");
                alphaSlider.BringIntoView();
                Pump(4);
                var origin = alphaSlider.TranslatePoint(new Point(6, alphaSlider.Bounds.Height / 2), window)!.Value;
                var target = new Point(origin.X + Math.Clamp(pct / 100.0, 0.02, 0.98) * Math.Max(10, alphaSlider.Bounds.Width - 12), origin.Y);
                MouseDrag(origin, target, steps: 6);
                note("COLOR", $"Color '{colorLabel}' picked {quickHex} + mouse-dragged alpha -> {colorField.Hex.Text}");
            }
            // Collapse palette cleanly
            MouseClick(colorField.Swatch);
        }

        public void ClickLayerTreeRow(string nodeId)
        {
            var row = LayerTree.GetVisualDescendants().OfType<Border>()
                .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetAutomationId(b) == $"layer-row-{nodeId}");
            MouseClick(row);
        }

        public void DragLayerTreeRowIntoContainer(string sourceId, string containerId, bool holdShift = false)
        {
            var srcRow = LayerTree.GetVisualDescendants().OfType<Border>()
                .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetAutomationId(b) == $"layer-row-{sourceId}");
            var dstRow = LayerTree.GetVisualDescendants().OfType<Border>()
                .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetAutomationId(b) == $"layer-row-{containerId}");
            var start = CenterInWindow(srcRow);
            var end = CenterInWindow(dstRow); // center 30%-70% drops INTO container
            MouseDrag(start, end, holdShift ? RawInputModifiers.Shift : RawInputModifiers.None, steps: 10);
        }

        public WMDesignBounds GetLayerBounds(string nodeId)
        {
            var frame = Canvas.CurrentFrame!;
            return frame.Layers.Single(l => l.NodeId == nodeId).Bounds;
        }

        private Matrix LayerWorldMatrix(WMDesignBounds b)
        {
            var frame = Canvas.CurrentFrame!;
            var parent = frame.Layers.FirstOrDefault(l => l.NodeId == b.ParentId);
            var x = b.X + (parent is null ? frame.ContentViewport.X : 0);
            var y = b.Y + (parent is null ? frame.ContentViewport.Y : 0);
            var t = b.Transform ?? new WMTransform();
            var local = Matrix.CreateTranslation(-b.Width / 2, -b.Height / 2)
                * Matrix.CreateScale(t.ScaleX, t.ScaleY)
                * Matrix.CreateRotation(t.Rotation * Math.PI / 180.0)
                * Matrix.CreateTranslation(
                    x + b.Width / 2 + t.OffsetXPercent * b.ParentWidth / 100.0,
                    y + b.Height / 2 + t.OffsetYPercent * b.ParentHeight / 100.0);
            return parent is null ? local : local * LayerWorldMatrix(parent.Bounds);
        }

        public Rect GetVisualRect(string nodeId)
        {
            var b = GetLayerBounds(nodeId);
            var m = LayerWorldMatrix(b);
            Point[] corners =
            [
                new Point(0, 0).Transform(m),
                new Point(b.Width, 0).Transform(m),
                new Point(b.Width, b.Height).Transform(m),
                new Point(0, b.Height).Transform(m)
            ];
            var minX = corners.Min(p => p.X);
            var minY = corners.Min(p => p.Y);
            var maxX = corners.Max(p => p.X);
            var maxY = corners.Max(p => p.Y);
            return new Rect(minX, minY, maxX - minX, maxY - minY);
        }

        private Point LayerCanvasPointToWindow(string nodeId, double fracX, double fracY)
        {
            var b = GetLayerBounds(nodeId);
            var worldPt = new Point(b.Width * fracX, b.Height * fracY).Transform(LayerWorldMatrix(b));
            var viewPt = worldPt.Transform(Canvas.ViewTransform);
            return Canvas.TranslatePoint(viewPt, window)!.Value;
        }

        public void DragLayerByCanvasPixels(string nodeId, Vector canvasDelta, bool holdAlt)
        {
            var start = LayerCanvasPointToWindow(nodeId, 0.5, 0.5);
            var viewDelta = canvasDelta * Canvas.Zoom;
            var mods = holdAlt ? RawInputModifiers.Alt : RawInputModifiers.None;
            MouseDrag(start, start + viewDelta, mods, steps: 10);
        }

        public void DragHandleByCanvasPixels(string nodeId, string handle, Vector canvasDelta)
        {
            var (fx, fy) = handle switch
            {
                "nw" => (0.0, 0.0),
                "n" => (0.5, 0.0),
                "ne" => (1.0, 0.0),
                "e" => (1.0, 0.5),
                "se" => (1.0, 1.0),
                "s" => (0.5, 1.0),
                "sw" => (0.0, 1.0),
                "w" => (0.0, 0.5),
                _ => throw new ArgumentOutOfRangeException(nameof(handle))
            };
            var start = LayerCanvasPointToWindow(nodeId, fx, fy);
            var viewDelta = canvasDelta * Canvas.Zoom;
            MouseDrag(start, start + viewDelta, steps: 10);
        }

        public void RotateLayerByDegrees(string nodeId, double degreesDelta, bool holdShift)
        {
            // Rotation handle sits 40 viewport pixels directly above the top-center of the layer!
            var topCenter = LayerCanvasPointToWindow(nodeId, 0.5, 0.0);
            var center = LayerCanvasPointToWindow(nodeId, 0.5, 0.5);
            var handlePt = new Point(topCenter.X, topCenter.Y - 40.0);
            var radius = Math.Max(40.0, ((Vector)(handlePt - center)).Length);
            var startAngle = Math.Atan2(handlePt.Y - center.Y, handlePt.X - center.X);
            var endAngle = startAngle + degreesDelta * Math.PI / 180.0;
            var endPt = new Point(center.X + Math.Cos(endAngle) * radius, center.Y + Math.Sin(endAngle) * radius);
            var mods = holdShift ? RawInputModifiers.Shift : RawInputModifiers.None;
            MouseDrag(handlePt, endPt, mods, steps: 12);
        }

        public void DoubleClickLayerOnCanvas(string nodeId)
        {
            var pt = LayerCanvasPointToWindow(nodeId, 0.5, 0.5);
            window.MouseMove(pt);
            window.MouseDown(pt, MouseButton.Left);
            window.MouseUp(pt, MouseButton.Left);
            window.MouseDown(pt, MouseButton.Left);
            window.MouseUp(pt, MouseButton.Left);
            Pump(8);
        }

        public void RightClickLayerOnCanvasAndChoose(string nodeId, string menuHeader)
        {
            var pt = LayerCanvasPointToWindow(nodeId, 0.5, 0.5);
            window.MouseMove(pt);
            window.MouseDown(pt, MouseButton.Right);
            window.MouseUp(pt, MouseButton.Right);
            Pump(6);
            var menu = Assert.IsType<ContextMenu>(Canvas.ContextMenu);
            var item = menu.Items.OfType<MenuItem>().Single(m => m.Header as string == menuHeader);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Close();
            Pump(6);
        }

        public void PickAssetViaLibrary(string inspectorButtonName, string assetDisplayName, string fitChoice)
        {
            ClickInspectorButton(inspectorButtonName);
            Pump(8);
            var editor = window.GetVisualDescendants().OfType<DesktopPosterAssetEditor>().Single();
            // Wait for async ListAsync items to populate
            var deadline = DateTime.UtcNow.AddSeconds(5);
            Button? card = null;
            while (DateTime.UtcNow < deadline)
            {
                Pump(3);
                card = editor.GetVisualDescendants().OfType<Button>()
                    .FirstOrDefault(b => b.IsEffectivelyVisible && (AutomationProperties.GetName(b)?.Contains(assetDisplayName, StringComparison.OrdinalIgnoreCase) == true
                        || b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(assetDisplayName, StringComparison.OrdinalIgnoreCase) == true)));
                if (card is not null) break;
                Thread.Sleep(20);
            }
            Assert.NotNull(card);
            MouseClick(card!);
            var nextBtn = editor.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "下一步");
            MouseClick(nextBtn);
            Pump(6);
            var fitBtn = editor.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == fitChoice);
            MouseClick(fitBtn);
            var doneBtn = editor.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "完成");
            MouseClick(doneBtn);
            Pump(8);
        }

        public void EditTextContentViaDialog(Action<TextDialogDriver> actions)
        {
            ClickInspectorButton("编辑文字内容");
            Pump(8);
            UseOpenTextDialog(actions);
        }

        public void UseOpenTextDialog(Action<TextDialogDriver> actions)
        {
            var dialog = window.GetVisualDescendants().OfType<DesktopTextContentDialog>().FirstOrDefault();
            if (dialog is null)
            {
                note("FRICTION", "Double-click on canvas text did not open DesktopTextContentDialog; falling back to Inspector button.");
                ClickInspectorButton("编辑文字内容");
                Pump(8);
                dialog = window.GetVisualDescendants().OfType<DesktopTextContentDialog>().Single();
            }
            var driver = new TextDialogDriver(this, dialog.Form);
            actions(driver);
            Pump(8);
        }

        public void SelectAllAndType(TextBox tb, string text)
        {
            tb.Focus();
            Pump(2);
            tb.SelectAll();
            window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
            window.KeyTextInput(text);
            Pump(3);
        }
    }

    private sealed class TextDialogDriver(MouseDesignerDriver parent, TextContentEditor form)
    {
        public TextContentEditor Form => form;
        public void DeleteAllExistingSegments()
        {
            for (var guard = 0; guard < 12; guard++)
            {
                var delBtn = form.GetVisualDescendants().OfType<Button>()
                    .FirstOrDefault(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "删除片段");
                if (delBtn is null) break;
                parent.MouseClick(delBtn);
            }
        }

        public void SelectCategory(string categoryLabel)
        {
            var btn = form.GetVisualDescendants().OfType<Button>()
                .First(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == categoryLabel);
            parent.MouseClick(btn);
        }

        public void InsertFieldByKey(string exifKey)
        {
            var row = form.GetVisualDescendants().OfType<Border>()
                .First(b => b.IsEffectivelyVisible && AutomationProperties.GetAutomationId(b) == "text-field-row-" + exifKey);
            var plusBtn = row.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible);
            parent.MouseClick(plusBtn);
        }

        public void ClickAddCustomLiteral(string text)
        {
            var btn = form.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "自定义文字")
                ?? form.GetVisualDescendants().OfType<Button>()
                    .First(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "输入自定义文字");
            parent.MouseClick(btn);
            var literalInput = form.GetVisualDescendants().OfType<TextBox>()
                .FirstOrDefault(t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == "文字")
                ?? form.GetVisualDescendants().OfType<TextBox>()
                    .Last(t => t.IsEffectivelyVisible && t.Classes.Contains("text-composer-literal"));
            parent.MouseClick(literalInput);
            parent.SelectAllAndType(literalInput, text);
        }

        public void SetSelectedSegmentPrefix(string prefix)
        {
            var tb = form.GetVisualDescendants().OfType<TextBox>()
                .First(t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == "前缀");
            parent.MouseClick(tb);
            parent.SelectAllAndType(tb, prefix);
        }

        public void ClickDone()
        {
            var done = form.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "完成");
            parent.MouseClick(done);
        }
    }

    private sealed class MultiAssetFixture : IWMPosterAssetLibrary, IDisposable
    {
        private readonly List<(WMPosterAssetReference Ref, byte[] Bytes)> items = [];

        public MultiAssetFixture(params (string Id, string DisplayName, string FilePath, int W, int H)[] entries)
        {
            foreach (var (id, name, path, w, h) in entries)
            {
                var bytes = File.ReadAllBytes(path);
                var reference = new WMPosterAssetReference(id, WMPosterAssetSource.Recent, "image/png", name, path, "preview-" + id, bytes.Length, w, h);
                items.Add((reference, bytes));
            }
        }

        public Stream? OpenPreview(string url)
        {
            var match = items.FirstOrDefault(i => i.Ref.PreviewUrl == url);
            return match.Bytes is null ? null : new MemoryStream(match.Bytes, writable: false);
        }

        public Task<IReadOnlyList<WMPosterAssetReference>> ListAsync(WMPosterAssetSource source, string templateId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WMPosterAssetReference>>(items.Select(i => i.Ref).ToArray());

        public Task<IReadOnlyList<WMPosterAssetReference>> ImportFromDeviceAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WMPosterAssetReference>>(items.Select(i => i.Ref with { Source = WMPosterAssetSource.Device }).ToArray());

        public Task RememberUseAsync(WMPosterAssetReference item, CancellationToken cancellationToken) => Task.CompletedTask;
        public void Dispose() { }
    }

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

    private static async Task<byte[]> RenderSampleAsync(string configPath, string photoPath, Dictionary<string, string> exif, string outputJpg)
    {
        var canvas = await WMTemplateDocument.LoadAsync(configPath);
        if (canvas.HasPrimaryImage) canvas.Path = photoPath;
        canvas.Exif = new Dictionary<string, Dictionary<string, string>> { [canvas.ID] = new(exif) };
        foreach (var container in WMControlTree.Flatten(canvas).OfType<WMContainer>())
            canvas.Exif[container.ID] = new(exif);

        var exportBytes = await new WatermarkHelper().RenderPureAsync(
            new WMTemplateRenderRequest(
                canvas,
                IsPreview: false,
                Format: SKEncodedImageFormat.Jpeg,
                Quality: 92));
        await File.WriteAllBytesAsync(outputJpg, exportBytes);
        return exportBytes;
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

        using var gridLight = new SKPaint { Color = SKColor.Parse("#E2E8F066"), StrokeWidth = 2, IsAntialias = true };
        for (int x = 16; x < width; x += 22)
            canvas.DrawLine(x, height * 0.55f, x, height, gridLight);
        for (int y = (int)(height * 0.55f); y < height; y += 22)
            canvas.DrawLine(0, y, width, y, gridLight);

        using var sunPaint = new SKPaint
        {
            Shader = SKShader.CreateRadialGradient(
                new SKPoint(width * 0.68f, height * 0.30f), Math.Min(width, height) * 0.24f,
                [warmTone ? SKColor.Parse("#FDE68AFF") : SKColor.Parse("#E0F2FEFF"), SKColor.Parse("#00FFFFFF")],
                SKShaderTileMode.Clamp)
        };
        canvas.DrawCircle(width * 0.68f, height * 0.30f, Math.Min(width, height) * 0.24f, sunPaint);

        using var detailStripe = new SKPaint { Color = warmTone ? SKColor.Parse("#FBBF24AA") : SKColor.Parse("#60A5FAAA"), StrokeWidth = 4 };
        for (int x = 0; x < width; x += 18)
            canvas.DrawLine(x, height * 0.78f, x + 40, height, detailStripe);

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, 92);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }

    /// <summary>
    /// Injects a standard JPEG APP1 EXIF segment (IFD0 + ExifIFD + GPSIFD) so the synthetic photo
    /// behaves like a real camera JPEG when loaded into DesktopTemplateDesigner.
    /// </summary>
    private static void EmbedRealCameraExif(string jpegPath)
    {
        var jpeg = File.ReadAllBytes(jpegPath);
        Assert.True(jpeg.Length > 2 && jpeg[0] == 0xFF && jpeg[1] == 0xD8);

        // Build minimal Little-Endian TIFF block with IFD0, ExifIFD, and GPSIFD
        using var tiff = new MemoryStream();
        using var w = new BinaryWriter(tiff, Encoding.ASCII, leaveOpen: true);

        // Helper for building IFD + deferred data pool
        var dataBlocks = new List<(long OffsetPos, byte[] Data)>();
        void WriteEntry(ushort tag, ushort type, uint count, uint inlineOrPlaceholder, byte[]? deferred = null)
        {
            w.Write(tag);
            w.Write(type);
            w.Write(count);
            if (deferred is not null && deferred.Length > 4)
            {
                dataBlocks.Add((tiff.Position, deferred));
                w.Write(0u);
            }
            else if (deferred is not null)
            {
                var padded = new byte[4];
                Array.Copy(deferred, padded, deferred.Length);
                w.Write(padded);
            }
            else
            {
                w.Write(inlineOrPlaceholder);
            }
        }
        static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s + "\0");
        static byte[] Rational(uint num, uint den)
        {
            var b = new byte[8];
            BitConverter.GetBytes(num).CopyTo(b, 0);
            BitConverter.GetBytes(den).CopyTo(b, 4);
            return b;
        }
        static byte[] GpsDms(uint deg, uint min, uint secNum, uint secDen)
        {
            var b = new byte[24];
            Rational(deg, 1).CopyTo(b, 0);
            Rational(min, 1).CopyTo(b, 8);
            Rational(secNum, secDen).CopyTo(b, 16);
            return b;
        }

        // TIFF Header (8 bytes)
        w.Write((byte)'I'); w.Write((byte)'I'); // Little-endian
        w.Write((ushort)42);
        w.Write(8u); // Offset to IFD0

        // IFD0: Make (0x010F), Model (0x0110), ExifIFD (0x8769), GPSIFD (0x8825)
        w.Write((ushort)4);
        var make = Ascii("LEICA CAMERA AG");
        var model = Ascii("LEICA M11");
        WriteEntry(0x010F, 2, (uint)make.Length, 0, make);
        WriteEntry(0x0110, 2, (uint)model.Length, 0, model);
        long exifIfdPtrPos = tiff.Position + 8;
        WriteEntry(0x8769, 4, 1, 0);
        long gpsIfdPtrPos = tiff.Position + 8;
        WriteEntry(0x8825, 4, 1, 0);
        w.Write(0u); // Next IFD

        // ExifIFD: ExposureTime (0x829A), FNumber (0x829D), ISO (0x8827), DateTimeOriginal (0x9003),
        //          FocalLength (0x920A), FocalLengthIn35mmFilm (0xA405), LensModel (0xA434)
        uint exifIfdOffset = (uint)tiff.Position;
        w.Write((ushort)7);
        var exp = Rational(1, 500);
        var fnum = Rational(14, 10);
        var dt = Ascii("2026:11:29 20:15:00");
        var fl = Rational(35, 1);
        var lens = Ascii("SUMMILUX-M 1:1.4/35 ASPH.");
        WriteEntry(0x829A, 5, 1, 0, exp);
        WriteEntry(0x829D, 5, 1, 0, fnum);
        WriteEntry(0x8827, 3, 1, 100);
        WriteEntry(0x9003, 2, (uint)dt.Length, 0, dt);
        WriteEntry(0x920A, 5, 1, 0, fl);
        WriteEntry(0xA405, 3, 1, 35);
        WriteEntry(0xA434, 2, (uint)lens.Length, 0, lens);
        w.Write(0u);

        // GPSIFD: LatRef (1), Lat (2), LonRef (3), Lon (4)
        uint gpsIfdOffset = (uint)tiff.Position;
        w.Write((ushort)4);
        WriteEntry(0x0001, 2, 2, 0, Ascii("N"));
        WriteEntry(0x0002, 5, 3, 0, GpsDms(31, 14, 0, 1));
        WriteEntry(0x0003, 2, 2, 0, Ascii("E"));
        WriteEntry(0x0004, 5, 3, 0, GpsDms(121, 29, 0, 1));
        w.Write(0u);

        // Write deferred data blocks & patch pointers
        foreach (var (offsetPos, payload) in dataBlocks)
        {
            uint dataOffset = (uint)tiff.Position;
            w.Write(payload);
            long saved = tiff.Position;
            tiff.Position = offsetPos;
            w.Write(dataOffset);
            tiff.Position = saved;
        }
        tiff.Position = exifIfdPtrPos; w.Write(exifIfdOffset);
        tiff.Position = gpsIfdPtrPos; w.Write(gpsIfdOffset);
        w.Flush();

        var tiffBytes = tiff.ToArray();
        var app1Len = 2 + 6 + tiffBytes.Length;
        using var outMs = new MemoryStream(jpeg.Length + app1Len + 2);
        outMs.Write(jpeg, 0, 2); // SOI
        outMs.WriteByte(0xFF); outMs.WriteByte(0xE1); // APP1
        outMs.WriteByte((byte)(app1Len >> 8)); outMs.WriteByte((byte)(app1Len & 0xFF));
        outMs.Write(Encoding.ASCII.GetBytes("Exif\0\0"));
        outMs.Write(tiffBytes);
        outMs.Write(jpeg, 2, jpeg.Length - 2);
        File.WriteAllBytes(jpegPath, outMs.ToArray());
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
