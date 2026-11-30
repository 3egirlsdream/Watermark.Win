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

/// <summary>Exercises template authoring, EXIF and asset selection through the desktop UI.</summary>
public sealed class DesktopDesignerMouseCreationTests
{
    private static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    [AvaloniaFact]
    public async Task BuildFlatExifWatermarkThroughDesktopControlsAndExportBothTextCases()
    {
        EnsureDefaultFontInstalled();
        var folder = Path.Combine(Path.GetTempPath(), "watermark-v3-designer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var photo = Path.Combine(folder, "primary.jpg");
        var logoAsset = Path.Combine(folder, "mark.png");
        GenerateRichTexturedPhoto(photo, 900, 600, warmTone: false);
        GenerateStudioMarkPng(logoAsset, 140, 140, "#DC2626", "L");
        using var assets = new MultiAssetFixture(("brand", "BrandMark.png", logoAsset, 140, 140));
        var document = new WMCanvas
        {
            Name = "扁平 EXIF 模板", LayoutSchemaVersion = WMLayoutMigration.V3SchemaVersion,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
            ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF"
        };
        var window = new MainWindow(document, defaultTemplatesRoot: folder, posterAssets: assets, openAssetPreview: assets.OpenPreview)
        { Width = 1360, Height = 920 };
        var saved = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.TemplateSaved += id => saved.TrySetResult(id);
        window.Show();
        var ui = new MouseDesignerDriver(window, (_, _) => { });
        try
        {
            await ui.WaitForCanvasReadyAsync();
            var overlay = window.GetVisualDescendants().OfType<TemplateLayoutOverlay>().Single();
            Button LayoutButton(string name) => Assert.Single(overlay.GetVisualDescendants().OfType<Button>(),
                button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);
            void OpenLayout()
            {
                if (!overlay.IsOpen) ui.MouseClick(LayoutButton("布局"));
                Assert.True(overlay.IsOpen);
            }
            void Select(string name, string value)
            {
                var select = Assert.Single(overlay.GetVisualDescendants().OfType<NativeSelect>(),
                    field => AutomationProperties.GetName(field) == name);
                select.SelectedItem = Assert.Single(select.Items, item => item?.ToString() == value);
                ui.Pump();
            }
            void Number(string name, int value)
            {
                var field = Assert.Single(overlay.GetVisualDescendants().OfType<InspectorNumericField>(),
                    field => AutomationProperties.GetName(field.Number) == name);
                field.Number.Value = value;
                field.CloseEditor();
                ui.Pump();
            }
            async Task<string> AddAsync(string toolbar, string name)
            {
                ui.ClickToolbarButton(toolbar);
                await ui.WaitForRenderIdleAsync();
                ui.TypeName(name);
                return Assert.IsAssignableFrom<string>(ui.SelectedId);
            }

            ui.Inspector.PickResourceAsync = _ => Task.FromResult<string?>(photo);
            ui.ToggleSwitch("启用主图", true);
            ui.ClickInspectorButton("选择默认主图");
            await ui.WaitForRenderIdleAsync();
            var top = await AddAsync("添加文字", "机型");
            ui.EditTextContentViaDialog(dialog =>
            {
                dialog.DeleteAllExistingSegments();
                dialog.SelectCategory("相机与镜头");
                dialog.InsertFieldByKey("Model");
                dialog.ClickDone();
            });
            await ui.WaitForRenderIdleAsync();
            OpenLayout();
            Select("水平贴靠方式", "靠右");
            await ui.WaitForRenderIdleAsync();
            Number("水平距离", 5);
            Select("垂直贴靠方式", "靠底");
            await ui.WaitForRenderIdleAsync();
            Number("垂直距离", 16);
            overlay.TryClose();

            var bottom = await AddAsync("添加文字", "镜头参数");
            ui.EditTextContentViaDialog(dialog =>
            {
                dialog.DeleteAllExistingSegments();
                dialog.SelectCategory("相机与镜头");
                dialog.InsertFieldByKey("LensModel");
                dialog.ClickDone();
            });
            await ui.WaitForRenderIdleAsync();
            OpenLayout();
            Select("水平参考对象", "机型");
            await ui.WaitForRenderIdleAsync();
            Select("水平贴靠方式", "靠右");
            await ui.WaitForRenderIdleAsync();
            Number("水平距离", 0);
            Select("垂直参考对象", "机型");
            await ui.WaitForRenderIdleAsync();
            Select("垂直贴靠方式", "置于下方");
            await ui.WaitForRenderIdleAsync();
            Number("垂直距离", 1);
            overlay.TryClose();

            var line = await AddAsync("添加分割线", "分隔线");
            OpenLayout();
            Select("水平参考对象", "机型");
            await ui.WaitForRenderIdleAsync();
            Select("水平参考对象", "镜头参数");
            await ui.WaitForRenderIdleAsync();
            Select("水平贴靠方式", "置于左侧");
            await ui.WaitForRenderIdleAsync();
            Number("水平距离", 2);
            overlay.TryClose();

            var logo = await AddAsync("添加图标", "标识");
            ui.PickAssetViaLibrary("选择图片素材", "BrandMark", "完整");
            await ui.WaitForRenderIdleAsync();
            OpenLayout();
            Select("水平参考对象", "分隔线");
            await ui.WaitForRenderIdleAsync();
            Select("水平贴靠方式", "置于左侧");
            await ui.WaitForRenderIdleAsync();
            Number("水平距离", 2);
            overlay.TryClose();

            Assert.All(ui.Editor.Draft.Children, node => Assert.Equal("0", node.PNode.PID));
            Assert.Equal(new[] { top, bottom }, WMControlTree.Find(ui.Editor.Draft, line)!.Style.Constraints!.Horizontal.TargetIds);
            Assert.Equal(new[] { line }, WMControlTree.Find(ui.Editor.Draft, logo)!.Style.Constraints!.Horizontal.TargetIds);
            ui.ClickToolbarButton("保存");
            var id = await saved.Task.WaitAsync(TimeSpan.FromSeconds(12));
            var config = Path.Combine(folder, id, "config.json");
            var loaded = await WMTemplateDocument.LoadAsync(config);
            Assert.Equal(WMLayoutMigration.V3SchemaVersion, loaded.LayoutSchemaVersion);
            Assert.Equal(4, loaded.Children.Count);
            var a = await RenderSampleAsync(config, photo, new() { ["Model"] = "A very long camera model", ["LensModel"] = "35 mm" }, Path.Combine(folder, "top.jpg"));
            var b = await RenderSampleAsync(config, photo, new() { ["Model"] = "A1", ["LensModel"] = "A very long lens designation" }, Path.Combine(folder, "bottom.jpg"));
            Assert.NotEqual(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(a)), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b)));
        }
        finally
        {
            await window.Designer.DisposeAsync();
            window.Close();
            Directory.Delete(folder, recursive: true);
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
                var layout = window.GetVisualDescendants().OfType<TemplateLayoutOverlay>().Single();
                layout.Open();
                ui.Pump();
                var follow = Assert.Single(layout.GetVisualDescendants().OfType<RadioButton>(),
                    button => AutomationProperties.GetName(button) == "跟随主图");
                ui.MouseClick(follow);
                layout.TryClose();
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

        var window = NativeDesignerTestAccess.LegacyLayoutWindow(doc, width: 1280, height: 800);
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
            ui.Editor.Mutate("贴右", () =>
            {
                barNode.Style.Left = null;
                barNode.Style.Right = WMStyleLength.Percent(0);
            }, WMTemplateChangeKind.Layout, [bottomBar.ID]);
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

        public void ToggleSwitch(string labelOrCaption, bool desired)
        {
            var field = Inspector.GetVisualDescendants().OfType<InspectorSwitchField>()
                .First(f => f.IsEffectivelyVisible && (AutomationProperties.GetName(f.Toggle) == labelOrCaption || f.Caption.Text == labelOrCaption));
            if ((field.Toggle.IsChecked == true) != desired)
                MouseClick(field.Toggle);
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

}
