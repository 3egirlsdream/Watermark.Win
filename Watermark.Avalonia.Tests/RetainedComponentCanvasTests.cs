using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class RetainedComponentCanvasTests
{
    [AvaloniaFact]
    public void QueuedCanvasFrameKeepsItsSkiaImagesUntilTheCompositorReleasesIt()
    {
        using var engine = new WMComponentDesignEngine(isPreview: true);
        var draft = WMCollageTemplate.Create();
        var node = WMCollageTemplate.AddFrame(draft);
        node.BackgroundColor = "#1D4ED8FF";
        engine.Sync(draft);
        using var canvas = new TemplateCanvas();
        var window = new Window { Width = 320, Height = 240, Content = canvas };
        try
        {
            var first = engine.CreatePresentation()!;
            var image = first.Layers[node.ID];
            canvas.PresentScene(first);
            window.Show();
            using (var displayed = window.CaptureRenderedFrame()) Assert.NotNull(displayed);
            node.BackgroundColor = "#32A86FFF";
            engine.Sync(draft);
            canvas.PresentScene(engine.CreatePresentation()!);
            // The UI has published a new scene, but the compositor still owns the old draw list.
            Assert.NotEqual(IntPtr.Zero, image.Handle);
            using (var displayed = window.CaptureRenderedFrame()) Assert.NotNull(displayed);
            Assert.Equal(IntPtr.Zero, image.Handle);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(WMPosterAssetFit.Cover, false)]
    [InlineData(WMPosterAssetFit.Cover, true)]
    [InlineData(WMPosterAssetFit.Contain, false)]
    [InlineData(WMPosterAssetFit.Contain, true)]
    public async Task PanningCollagePhotoShowsTheCurrentCropOnEveryFrame(WMPosterAssetFit fit, bool preview)
    {
        var path = Path.Combine(Path.GetTempPath(), $"collage-drag-{Guid.NewGuid():N}.png");
        using (var gradient = new SKBitmap(240, 80))
        {
            for (var y = 0; y < gradient.Height; y++)
            for (var x = 0; x < gradient.Width; x++)
                gradient.SetPixel(x, y, new SKColor((byte)x, 0, 255));
            using var data = gradient.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, data.ToArray());
        }

        var draft = WMCollageTemplate.Create();
        draft.CanvasSizing.SetRatio(4, 3, 320);
        var box = WMCollageTemplate.AddFrame(draft);
        WMCollageTemplate.Assign(draft, box, path);
        var slot = WMPosterAssetSlots.Find(draft, box)!;
        slot.Fit = fit;
        if (fit == WMPosterAssetFit.Contain) slot.ContainedPhotoView = new(3);
        var editor = WMTemplateEditorState.Create(draft, false);
        using var canvas = new TemplateCanvas { Editor = editor, DesktopDesignerViewport = true, CollagePhotoPreview = preview };
        using var host = new ComponentDesignHost();
        var window = new Window { Width = 500, Height = 360, Content = canvas };
        try
        {
            window.Show();
            host.Attach(editor, canvas);
            await host.WaitForIdleAsync();
            Dispatcher.UIThread.RunJobs();
            canvas.Fit();
            var bounds = canvas.CurrentFrame!.Layers.Single().Bounds;
            var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2).Transform(canvas.ViewTransform);
            var point = canvas.TranslatePoint(center, window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            var previous = RedAtCenter();
            for (var offset = 8; offset <= 40; offset += 4)
            {
                window.MouseMove(point + new Vector(offset, 0), RawInputModifiers.LeftMouseButton);
                var current = RedAtCenter();
                Assert.True(current < previous, $"Drag {offset}: previous red {previous}, current {current}");
                previous = current;
            }
            window.MouseUp(point + new Vector(40, 0), MouseButton.Left);
            Assert.Equal(previous, RedAtCenter());
            Assert.True(editor.Undo());
            Assert.InRange(RedAtCenter(), (byte)117, (byte)122);

            byte RedAtCenter()
            {
                using var captured = window.CaptureRenderedFrame()!;
                using var buffer = new MemoryStream();
                captured.Save(buffer);
                using var rendered = SKBitmap.Decode(buffer.ToArray());
                var color = rendered.GetPixel((int)(point.X * window.RenderScaling), (int)(point.Y * window.RenderScaling));
                Assert.Equal(0, color.Green);
                Assert.Equal(255, color.Blue);
                return color.Red;
            }
        }
        finally { canvas.CancelGesture(); window.Close(); File.Delete(path); }
    }

    [AvaloniaFact]
    public async Task DraggingRotatedBackgroundedContainer_MovesChromeAndChildrenTogetherInRealTimeWithZeroMidDragRenders()
    {
        var childBlock = new WMContainer
        {
            ID = "CHILD_RED",
            PNode = new(0, "PARENT"),
            BackgroundColor = "#E6192EFF",
            Style = new()
            {
                Position = WMPosition.Absolute,
                Left = WMStyleLength.Percent(20),
                Top = WMStyleLength.Percent(25),
                Width = WMStyleLength.Percent(50),
                Height = WMStyleLength.Percent(50)
            }
        };
        var parent = new WMContainer
        {
            ID = "PARENT",
            PNode = new(0, "0"),
            BackgroundColor = "#1D4ED8FF",
            ContainerProperties = new() { Show = false, EnableRadius = true, CornerRadius = 10, EnableShadow = true, ShadowRange = 6, ShadowColor = "#44000000" },
            Style = new()
            {
                Position = WMPosition.Absolute,
                Left = WMStyleLength.Percent(15),
                Top = WMStyleLength.Percent(15),
                Width = WMStyleLength.Percent(35),
                Height = WMStyleLength.Percent(30),
                Overflow = WMOverflow.Hidden,
                Transform = new() { Rotation = 12 }
            },
            Controls = [childBlock]
        };
        var doc = new WMCanvas
        {
            Name = "容器子组件同步拖动",
            LayoutSchemaVersion = 2,
            BackgroundColor = "#FFFFFFFF",
            ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 800, ReferenceHeight = 600 },
            Children = [parent]
        };

        var window = NativeDesignerTestAccess.LegacyLayoutWindow(doc, width: 1100, height: 720);
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await SettledAsync(window);
            canvas.SetZoom(0.5);
            canvas.SnappingEnabled = false;
            editor.Select("PARENT");

            var engine = window.Designer.DesignEngine;
            engine.ResetMetrics();
            Assert.True(canvas.CurrentFrame!.Layers.Single(l => l.NodeId == "CHILD_RED").HasSurface);

            using var beforeImg = CaptureCanvas(canvas);
            var redBefore = FindRedCentroid(beforeImg);
            var blueBefore = FindBlueCentroid(beforeImg);
            Assert.NotNull(redBefore);
            Assert.NotNull(blueBefore);

            var parentBounds = canvas.CurrentFrame.Layers.Single(l => l.NodeId == "PARENT").Bounds;
            var grabPoint = new Point(parentBounds.X + parentBounds.Width * 0.1, parentBounds.Y + parentBounds.Height * 0.1)
                .Transform(canvas.ViewTransform);
            var start = canvas.TranslatePoint(grabPoint, window)!.Value;
            var dragDelta = new Vector(70, 50);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Vector(20, 15), RawInputModifiers.LeftMouseButton);
            window.MouseMove(start + dragDelta, RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();

            // ZERO base builds and ZERO component rasterizations during the entire drag!
            Assert.True(canvas.DefersLayerTransformRender);
            var duringMetrics = engine.GetMetrics();
            Assert.Equal(0, duringMetrics.BaseBuildCount);
            Assert.Equal(0, duringMetrics.NodeRasterCount);

            // BOTH container chrome (blue) AND internal child (red) moved together in real time!
            using var duringImg = CaptureCanvas(canvas);
            var redDuring = FindRedCentroid(duringImg);
            var blueDuring = FindBlueCentroid(duringImg);
            Assert.NotNull(redDuring);
            Assert.NotNull(blueDuring);
            Assert.InRange(Math.Abs((redDuring.Value.X - redBefore.Value.X) - dragDelta.X), 0, 3.5);
            Assert.InRange(Math.Abs((redDuring.Value.Y - redBefore.Value.Y) - dragDelta.Y), 0, 3.5);
            Assert.InRange(Math.Abs((blueDuring.Value.X - blueBefore.Value.X) - dragDelta.X), 0, 3.5);
            Assert.InRange(Math.Abs((blueDuring.Value.Y - blueBefore.Value.Y) - dragDelta.Y), 0, 3.5);

            // Release -> synchronous layout commit with 0 base rebuilds and 0 rasterizations!
            window.MouseUp(start + dragDelta, MouseButton.Left);
            await SettledAsync(window);
            using var afterImg = CaptureCanvas(canvas);
            var redAfter = FindRedCentroid(afterImg);
            Assert.NotNull(redAfter);
            Assert.InRange(Math.Abs(redAfter.Value.X - redDuring.Value.X), 0, 2.0);
            Assert.InRange(Math.Abs(redAfter.Value.Y - redDuring.Value.Y), 0, 2.0);
            var afterMetrics = engine.GetMetrics();
            Assert.Equal(0, afterMetrics.BaseBuildCount);
            Assert.Equal(0, afterMetrics.NodeRasterCount);
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaFact]
    public async Task DraggingChildInsideBackgroundedClippedContainer_MovesOnlyChildInRealTime()
    {
        var childA = new WMContainer
        {
            ID = "CHILD_A",
            PNode = new(0, "PARENT"),
            BackgroundColor = "#E6192EFF",
            Style = new()
            {
                Position = WMPosition.Absolute,
                Left = WMStyleLength.Percent(10),
                Top = WMStyleLength.Percent(20),
                Width = WMStyleLength.Percent(20),
                Height = WMStyleLength.Percent(40)
            }
        };
        var childB = new WMContainer
        {
            ID = "CHILD_B",
            PNode = new(1, "PARENT"),
            BackgroundColor = "#16A34AFF",
            Style = new()
            {
                Position = WMPosition.Absolute,
                Left = WMStyleLength.Percent(70),
                Top = WMStyleLength.Percent(20),
                Width = WMStyleLength.Percent(20),
                Height = WMStyleLength.Percent(40)
            }
        };
        var parent = new WMContainer
        {
            ID = "PARENT",
            PNode = new(0, "0"),
            BackgroundColor = "#E2E8F0FF",
            Style = new()
            {
                Position = WMPosition.Absolute,
                Left = WMStyleLength.Percent(10),
                Top = WMStyleLength.Percent(15),
                Width = WMStyleLength.Percent(80),
                Height = WMStyleLength.Percent(60),
                Overflow = WMOverflow.Hidden
            },
            Controls = [childA, childB]
        };
        var doc = new WMCanvas
        {
            Name = "容器内子组件独立拖动",
            LayoutSchemaVersion = 2,
            BackgroundColor = "#FFFFFFFF",
            ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 800, ReferenceHeight = 600 },
            Children = [parent]
        };

        var window = NativeDesignerTestAccess.LegacyLayoutWindow(doc, width: 1100, height: 720);
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await SettledAsync(window);
            canvas.SetZoom(0.5);
            canvas.SnappingEnabled = false;
            editor.Select("CHILD_A");

            var engine = window.Designer.DesignEngine;
            engine.ResetMetrics();

            using var beforeImg = CaptureCanvas(canvas);
            var redBefore = FindRedCentroid(beforeImg)!.Value;
            var greenBefore = FindGreenCentroid(beforeImg)!.Value;

            var parentBounds = canvas.CurrentFrame!.Layers.Single(l => l.NodeId == "PARENT").Bounds;
            var childBounds = canvas.CurrentFrame.Layers.Single(l => l.NodeId == "CHILD_A").Bounds;
            var childCenter = new Point(
                parentBounds.X + childBounds.X + childBounds.Width / 2,
                parentBounds.Y + childBounds.Y + childBounds.Height / 2).Transform(canvas.ViewTransform);
            var start = canvas.TranslatePoint(childCenter, window)!.Value;
            var dragDelta = new Vector(55, 25);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + dragDelta, RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(0, engine.GetMetrics().NodeRasterCount);

            using var duringImg = CaptureCanvas(canvas);
            var redDuring = FindRedCentroid(duringImg)!.Value;
            var greenDuring = FindGreenCentroid(duringImg)!.Value;

            // CHILD_A (red) moved smoothly by dragDelta; CHILD_B (green) stayed completely stationary!
            Assert.InRange(Math.Abs((redDuring.X - redBefore.X) - dragDelta.X), 0, 3.0);
            Assert.InRange(Math.Abs((redDuring.Y - redBefore.Y) - dragDelta.Y), 0, 3.0);
            Assert.InRange(Math.Abs(greenDuring.X - greenBefore.X), 0, 1.0);
            Assert.InRange(Math.Abs(greenDuring.Y - greenBefore.Y), 0, 1.0);

            window.MouseUp(start + dragDelta, MouseButton.Left);
            await SettledAsync(window);
            Assert.Equal(0, engine.GetMetrics().NodeRasterCount);
            Assert.Equal(0, engine.GetMetrics().BaseBuildCount);
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaFact]
    public async Task ResizingFlexContainer_ReflowsChildrenInRealTimeWithoutStretchingOrMidDragRenders()
    {
        var child = new WMContainer
        {
            ID = "FLEX_CHILD",
            PNode = new(0, "FLEX_PARENT"),
            BackgroundColor = "#E6192EFF",
            Style = new()
            {
                Position = WMPosition.Static,
                Width = WMStyleLength.Percent(25),
                Height = WMStyleLength.Percent(50)
            }
        };
        var parent = new WMContainer
        {
            ID = "FLEX_PARENT",
            PNode = new(0, "0"),
            BackgroundColor = "#CBD5E1FF",
            Style = new()
            {
                Position = WMPosition.Absolute,
                Left = WMStyleLength.Percent(10),
                Top = WMStyleLength.Percent(20),
                Width = WMStyleLength.Percent(40),
                Height = WMStyleLength.Percent(30),
                FlexDirection = Orientation.Horizontal,
                JustifyContent = WMJustifyContent.End,
                AlignItems = WMAlignItems.Center
            },
            Controls = [child]
        };
        var doc = new WMCanvas
        {
            Name = "容器缩放实时重排",
            LayoutSchemaVersion = 2,
            BackgroundColor = "#FFFFFFFF",
            ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 800, ReferenceHeight = 600 },
            Children = [parent]
        };

        var window = NativeDesignerTestAccess.LegacyLayoutWindow(doc, width: 1100, height: 720);
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await SettledAsync(window);
            canvas.SetZoom(0.5);
            canvas.SnappingEnabled = false;
            editor.Select("FLEX_PARENT");

            var engine = window.Designer.DesignEngine;
            engine.ResetMetrics();
            using var beforeImg = CaptureCanvas(canvas);
            var redBefore = FindRedCentroid(beforeImg)!.Value;

            var parentBounds = canvas.CurrentFrame!.Layers.Single(l => l.NodeId == "FLEX_PARENT").Bounds;
            var eastHandle = new Point(parentBounds.X + parentBounds.Width, parentBounds.Y + parentBounds.Height / 2)
                .Transform(canvas.ViewTransform);
            var start = canvas.TranslatePoint(eastHandle, window)!.Value;
            var expand = new Vector(80, 0);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + expand, RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();

            // ZERO rasterizations while resizing!
            Assert.Equal(0, engine.GetMetrics().NodeRasterCount);

            // Child aligned to JustifyContent.End must have reflowed rightward during the drag!
            using var duringImg = CaptureCanvas(canvas);
            var redDuring = FindRedCentroid(duringImg)!.Value;
            Assert.True(redDuring.X > redBefore.X + 45,
                $"Expected right-aligned flex child to reflow right during resize (before={redBefore.X:0.0}, during={redDuring.X:0.0})");

            window.MouseUp(start + expand, MouseButton.Left);
            await SettledAsync(window);
            var after = engine.GetMetrics();
            Assert.Equal(0, after.BaseBuildCount);
            Assert.Equal(1, after.LayoutPassCount);
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaFact]
    public async Task ConsecutiveRapidDrags_NeverDropInputAfterMouseRelease()
    {
        var boxA = new WMContainer
        {
            ID = "BOX_A",
            PNode = new(0, "0"),
            BackgroundColor = "#E6192EFF",
            Style = new()
            {
                Position = WMPosition.Absolute,
                Left = WMStyleLength.Percent(10),
                Top = WMStyleLength.Percent(15),
                Width = WMStyleLength.Percent(20),
                Height = WMStyleLength.Percent(20)
            }
        };
        var boxB = new WMContainer
        {
            ID = "BOX_B",
            PNode = new(1, "0"),
            BackgroundColor = "#16A34AFF",
            Style = new()
            {
                Position = WMPosition.Absolute,
                Left = WMStyleLength.Percent(55),
                Top = WMStyleLength.Percent(50),
                Width = WMStyleLength.Percent(20),
                Height = WMStyleLength.Percent(20)
            }
        };
        var doc = new WMCanvas
        {
            Name = "连续快速拖动不丢输入",
            LayoutSchemaVersion = 2,
            BackgroundColor = "#FFFFFFFF",
            ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 800, ReferenceHeight = 600 },
            Children = [boxA, boxB]
        };

        var window = new MainWindow(doc) { Width = 1100, Height = 720 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await SettledAsync(window);
            canvas.SetZoom(0.5);
            canvas.SnappingEnabled = false;

            var boundsA = canvas.CurrentFrame!.Layers.Single(l => l.NodeId == "BOX_A").Bounds;
            var boundsB = canvas.CurrentFrame.Layers.Single(l => l.NodeId == "BOX_B").Bounds;
            var startA = canvas.TranslatePoint(new Point(boundsA.X + boundsA.Width / 2, boundsA.Y + boundsA.Height / 2).Transform(canvas.ViewTransform), window)!.Value;
            var startB = canvas.TranslatePoint(new Point(boundsB.X + boundsB.Width / 2, boundsB.Y + boundsB.Height / 2).Transform(canvas.ViewTransform), window)!.Value;

            // Drag Box A, release, and IMMEDIATELY (0ms, no await!) drag Box B!
            window.MouseDown(startA, MouseButton.Left);
            window.MouseMove(startA + new Vector(30, 20), RawInputModifiers.LeftMouseButton);
            window.MouseUp(startA + new Vector(30, 20), MouseButton.Left);

            window.MouseDown(startB, MouseButton.Left);
            window.MouseMove(startB + new Vector(-25, 30), RawInputModifiers.LeftMouseButton);
            window.MouseUp(startB + new Vector(-25, 30), MouseButton.Left);

            await SettledAsync(window);

            Assert.Equal(3, editor.HistoryCount); // Initial + Box A move + Box B move
            var finalA = WMControlTree.Find(editor.Draft, "BOX_A")!;
            var finalB = WMControlTree.Find(editor.Draft, "BOX_B")!;
            Assert.True(finalA.Style.Transform.OffsetXPercent > 5);
            Assert.True(finalB.Style.Transform.OffsetXPercent < -4);
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaFact]
    public async Task DesktopTemplateDesigner_LayoutChangesRasterizeZeroComponentsAndSingleEditRasterizesOne()
    {
        var childA = new WMContainer
        {
            ID = "CARD_A",
            PNode = new(0, "ROW"),
            BackgroundColor = "#E6192EFF",
            Style = new() { Position = WMPosition.Static, Width = WMStyleLength.Percent(30), Height = WMStyleLength.Percent(60) }
        };
        var childB = new WMContainer
        {
            ID = "CARD_B",
            PNode = new(1, "ROW"),
            BackgroundColor = "#16A34AFF",
            Style = new() { Position = WMPosition.Static, Width = WMStyleLength.Percent(30), Height = WMStyleLength.Percent(60) }
        };
        var row = new WMContainer
        {
            ID = "ROW",
            PNode = new(0, "0"),
            BackgroundColor = "#E2E8F0FF",
            Style = new()
            {
                Position = WMPosition.Absolute,
                Left = WMStyleLength.Percent(10),
                Top = WMStyleLength.Percent(20),
                Width = WMStyleLength.Percent(80),
                Height = WMStyleLength.Percent(40),
                FlexDirection = Orientation.Horizontal,
                JustifyContent = WMJustifyContent.Start,
                AlignItems = WMAlignItems.Center,
                Gap = 2
            },
            Controls = [childA, childB]
        };
        var doc = new WMCanvas
        {
            Name = "零重绘布局与单组件增量更新",
            LayoutSchemaVersion = 2,
            BackgroundColor = "#FFFFFFFF",
            ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 800, ReferenceHeight = 600 },
            Children = [row]
        };

        var window = new MainWindow(doc) { Width = 1100, Height = 720 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await SettledAsync(window);
            var engine = window.Designer.DesignEngine;
            engine.ResetMetrics();

            // Pure layout edits: JustifyContent + Gap + Transform + ZIndex -> 0 base builds, 0 component rasterizations!
            editor.Mutate("修改对齐", () =>
            {
                var r = (WMContainer)WMControlTree.Find(editor.Draft, "ROW")!;
                r.Style.JustifyContent = WMJustifyContent.End;
                r.Style.Gap = 6;
            }, WMTemplateChangeKind.Layout, ["ROW"]);

            editor.Mutate("修改层级", () =>
            {
                var r = (WMContainer)WMControlTree.Find(editor.Draft, "ROW")!;
                r.Style.ZIndex = 3;
            }, WMTemplateChangeKind.Order, ["ROW"]);

            var layoutMetrics = engine.GetMetrics();
            Assert.Equal(0, layoutMetrics.BaseBuildCount);
            Assert.Equal(0, layoutMetrics.NodeRasterCount);
            Assert.Equal(2, layoutMetrics.LayoutPassCount);

            // Single component style edit -> strictly 1 component rasterized (CARD_A only), 0 base builds!
            editor.Mutate("修改单组件背景", () =>
            {
                var a = (WMContainer)WMControlTree.Find(editor.Draft, "CARD_A")!;
                a.BackgroundColor = "#2563EBFF";
            }, WMTemplateChangeKind.Paint, ["CARD_A"]);

            var singleEditMetrics = engine.GetMetrics();
            Assert.Equal(0, singleEditMetrics.BaseBuildCount);
            Assert.Equal(1, singleEditMetrics.NodeRasterCount);
        }
        finally
        {
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaFact]
    public async Task PhotoWorkspaceWindow_AppliedCanvas_DiskCacheHitAndV2Template_MovesActualPixelsWithZeroMonolithicRendersUntilApply()
    {
        var root = Path.Combine(Path.GetTempPath(), $"wm-ws-live-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var photoPath = Path.Combine(root, "photo.png");
            using (var bmp = new SKBitmap(800, 540))
            {
                bmp.Erase(new SKColor(68, 96, 74)); // Greenish photo matching user screenshot
                using var img = SKImage.FromBitmap(bmp);
                using var data = img.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(photoPath, data.ToArray());
            }

            // Build a white-bottom-border camera template matching the user's screenshot layout
            // (with a distinct bright red inner child inside a bottom-left footer container).
            var innerLabelBlock = new WMContainer
            {
                ID = "CAM_TEXT_BLOCK",
                PNode = new(0, "BOTTOM_LEFT_BOX"),
                BackgroundColor = "#E6192EFF",
                Style = new()
                {
                    Position = WMPosition.Static,
                    Width = WMStyleLength.Percent(70),
                    Height = WMStyleLength.Percent(60)
                }
            };
            var bottomLeftBox = new WMContainer
            {
                ID = "BOTTOM_LEFT_BOX",
                PNode = new(0, "0"),
                BackgroundColor = "#1D4ED8FF",
                Style = new()
                {
                    Position = WMPosition.Absolute,
                    Left = WMStyleLength.Percent(4),
                    Top = WMStyleLength.Percent(84),
                    Width = WMStyleLength.Percent(40),
                    Height = WMStyleLength.Percent(12),
                    FlexDirection = Orientation.Horizontal,
                    JustifyContent = WMJustifyContent.Center,
                    AlignItems = WMAlignItems.Center
                },
                Controls = [innerLabelBlock]
            };
            var template = new WMCanvas
            {
                ID = "WS-FOOTER-TPL",
                Name = "底部白边模板",
                LayoutSchemaVersion = 2,
                BackgroundColor = "#FFFFFFFF",
                BorderThickness = new WMThickness(3, 3, 3, 18),
                ImageProperties = new() { Show = true },
                CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary },
                Children = [bottomLeftBox]
            };

            // Warm the persistent disk cache using a first host (then dispose it so in-memory sceneSnapshots is EMPTY!)
            var sessionsRoot = Path.Combine(root, "sessions");
            var libraryRoot = Path.Combine(root, "library");
            var window = new PhotoWorkspaceWindow(workingRoot: sessionsRoot, libraryRoot: libraryRoot) { Width = 1280, Height = 820 };
            window.Show();
            try
            {
                var host = (WMNativeWorkspaceHost)NativeDesignerTestAccess.Field(window, "host");
                var appliedCanvas = (TemplateCanvas)NativeDesignerTestAccess.Field(window, "appliedCanvas");
                var appliedSession = (WMNativeAppliedTemplateSession)NativeDesignerTestAccess.Field(window, "appliedSession");

                await WaitUntilAsync(() => host.Controller.State.SessionId is not null);
                await host.Controller.ImportMediaAsync([new WMPhotoImportSource("photo.png", _ => Task.FromResult<Stream>(File.OpenRead(photoPath)))]);
                await host.Controller.SelectMediaAsync(host.Controller.State.Media[0].Id);
                await host.Controller.SetModeAsync(WMWorkspaceMode.Template);

                // Preview template once so disk cache has the artifact, then CLEAR in-memory sceneSnapshots
                // to simulate reopening a cached session (exact root cause of the user's screenshot!).
                await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(template), WMApplyScope.Current);
                var previewService = NativeDesignerTestAccess.Field(host.Controller, "previewService");
                var sceneSnapshotsField = previewService.GetType().GetField("sceneSnapshots", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                var dict = (System.Collections.IDictionary)sceneSnapshotsField.GetValue(previewService)!;
                dict.Clear();
                Assert.Null(host.Controller.TryAcquireTemplateScenePresentation(host.Controller.CurrentPreviewArtifact?.Fingerprint));

                // Wait for PhotoWorkspaceWindow's ComponentDesignHost to acquire the pre-template proxy and mount the live scene!
                await WaitUntilAsync(() =>
                    appliedCanvas.IsVisible
                    && window.AppliedDesignEngine.CurrentFrame is not null
                    && appliedCanvas.CurrentFrame?.Layers.Any(l => l.NodeId == "CAM_TEXT_BLOCK" && l.HasSurface) == true);

                appliedCanvas.SnappingEnabled = false;
                var editor = appliedSession.Editor!;
                editor.Select("BOTTOM_LEFT_BOX");
                Dispatcher.UIThread.RunJobs();

                var wsMetricsBefore = host.Metrics.Snapshot();
                window.AppliedDesignEngine.ResetMetrics();

                using var beforeImg = CaptureCanvas(appliedCanvas);
                var redBefore = FindRedCentroid(beforeImg);
                var blueBefore = FindBlueCentroid(beforeImg);
                Assert.NotNull(redBefore);
                Assert.NotNull(blueBefore);

                // Drag BOTTOM_LEFT_BOX upward onto the photo (exact gesture from user's screenshot!)
                var boxBounds = appliedCanvas.CurrentFrame!.Layers.Single(l => l.NodeId == "BOTTOM_LEFT_BOX").Bounds;
                var grabPoint = new Point(boxBounds.X + boxBounds.Width * 0.12, boxBounds.Y + boxBounds.Height * 0.5)
                    .Transform(appliedCanvas.ViewTransform);
                var start = appliedCanvas.TranslatePoint(grabPoint, window)!.Value;
                var dragUp = new Vector(20, -90);

                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(start + dragUp, RawInputModifiers.LeftMouseButton);
                Dispatcher.UIThread.RunJobs();

                // Real pixels (both blue container AND red child!) moved UP onto the photo in real time!
                Assert.True(appliedCanvas.DefersLayerTransformRender);
                using var duringImg = CaptureCanvas(appliedCanvas);
                var redDuring = FindRedCentroid(duringImg);
                var blueDuring = FindBlueCentroid(duringImg);
                Assert.NotNull(redDuring);
                Assert.NotNull(blueDuring);
                Assert.True(redDuring.Value.Y < redBefore.Value.Y - 60,
                    $"Expected actual child pixels to move upward with selection box (before={redBefore.Value.Y:0.0}, during={redDuring.Value.Y:0.0})");
                Assert.True(blueDuring.Value.Y < blueBefore.Value.Y - 60,
                    $"Expected actual container pixels to move upward with selection box (before={blueBefore.Value.Y:0.0}, during={blueDuring.Value.Y:0.0})");

                // Release -> pixels STAY moved, 0 base rebuilds, 0 component rasterizations!
                window.MouseUp(start + dragUp, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                using var afterImg = CaptureCanvas(appliedCanvas);
                var redAfter = FindRedCentroid(afterImg);
                Assert.NotNull(redAfter);
                Assert.InRange(Math.Abs(redAfter.Value.Y - redDuring.Value.Y), 0, 3.5);

                // Single component edit in workspace -> strictly 1 node rasterized, 0 base builds!
                editor.Mutate("修改内部组件颜色", () =>
                {
                    var child = (WMContainer)WMControlTree.Find(editor.Draft, "CAM_TEXT_BLOCK")!;
                    child.BackgroundColor = "#16A34AFF";
                }, WMTemplateChangeKind.Paint, ["CAM_TEXT_BLOCK"]);
                Dispatcher.UIThread.RunJobs();

                var engineMetrics = window.AppliedDesignEngine.GetMetrics();
                Assert.Equal(0, engineMetrics.BaseBuildCount);
                Assert.Equal(1, engineMetrics.NodeRasterCount);

                // CRITICAL: ZERO monolithic workspace preview encodes during ALL drags + edits!
                var wsMetricsDuringEdit = host.Metrics.Snapshot();
                Assert.Equal(
                    wsMetricsBefore.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode),
                    wsMetricsDuringEdit.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));

                // ONLY when clicking Apply (CommitAsync) does the workspace run full unified output rendering!
                await appliedSession.CommitAsync();
                var wsMetricsAfterCommit = host.Metrics.Snapshot();
                Assert.True(
                    wsMetricsAfterCommit.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode)
                    > wsMetricsBefore.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode),
                    "Expected full unified workspace render to execute on Apply/Commit.");
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        }
    }

    [AvaloniaFact]
    public async Task DraggingStaticFlowChildInsidePaddedContainer_LandsAtExactReleasePositionWithZeroJump()
    {
        var childA = new WMContainer
        {
            ID = "FLOW_A",
            PNode = new(0, "PADDED_PARENT"),
            BackgroundColor = "#E6192EFF",
            Style = new()
            {
                Position = WMPosition.Static,
                Width = WMStyleLength.Percent(18),
                Height = WMStyleLength.Percent(40)
            }
        };
        var childB = new WMContainer
        {
            ID = "FLOW_B",
            PNode = new(1, "PADDED_PARENT"),
            BackgroundColor = "#16A34AFF",
            Style = new()
            {
                Position = WMPosition.Static,
                Width = WMStyleLength.Percent(18),
                Height = WMStyleLength.Percent(40)
            }
        };
        var parent = new WMContainer
        {
            ID = "PADDED_PARENT",
            PNode = new(0, "0"),
            BackgroundColor = "#E2E8F0FF",
            Style = new()
            {
                Position = WMPosition.Absolute,
                Left = WMStyleLength.Percent(8),
                Top = WMStyleLength.Percent(20),
                Width = WMStyleLength.Percent(84),
                Height = WMStyleLength.Percent(45),
                Padding = new WMThickness(4, 3, 4, 3),
                FlexDirection = Orientation.Horizontal,
                JustifyContent = WMJustifyContent.Center,
                AlignItems = WMAlignItems.Center,
                Gap = 3
            },
            Controls = [childA, childB]
        };
        var doc = new WMCanvas
        {
            Name = "容器内流式子组件松手精准落位",
            LayoutSchemaVersion = 2,
            BackgroundColor = "#FFFFFFFF",
            ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 800, ReferenceHeight = 600 },
            Children = [parent]
        };

        var window = NativeDesignerTestAccess.LegacyLayoutWindow(doc, width: 1100, height: 720);
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await SettledAsync(window);
            canvas.SetZoom(0.5);
            canvas.SnappingEnabled = false;
            editor.Select("FLOW_A");

            // 1. Sub-slot drag inside padded centered container: must follow 1:1 and land with 0 jump!
            using var beforeImg = CaptureCanvas(canvas);
            var redBefore = FindRedCentroid(beforeImg)!.Value;
            var greenBefore = FindGreenCentroid(beforeImg)!.Value;

            var parentBounds = canvas.CurrentFrame!.Layers.Single(l => l.NodeId == "PADDED_PARENT").Bounds;
            var childBounds = canvas.CurrentFrame.Layers.Single(l => l.NodeId == "FLOW_A").Bounds;
            var start = canvas.TranslatePoint(
                new Point(parentBounds.X + childBounds.X + childBounds.Width / 2,
                    parentBounds.Y + childBounds.Y + childBounds.Height / 2).Transform(canvas.ViewTransform), window)!.Value;
            var delta = new Vector(-32, -16);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + delta, RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();

            using var duringImg = CaptureCanvas(canvas);
            var redDuring = FindRedCentroid(duringImg)!.Value;
            var greenDuring = FindGreenCentroid(duringImg)!.Value;
            Assert.InRange(Math.Abs((redDuring.X - redBefore.X) - delta.X), 0, 2.5);
            Assert.InRange(Math.Abs((redDuring.Y - redBefore.Y) - delta.Y), 0, 2.5);
            Assert.InRange(Math.Abs(greenDuring.X - greenBefore.X), 0, 1.5);

            window.MouseUp(start + delta, MouseButton.Left);
            await SettledAsync(window);

            using var afterImg = CaptureCanvas(canvas);
            var redAfter = FindRedCentroid(afterImg)!.Value;
            var greenAfter = FindGreenCentroid(afterImg)!.Value;
            // Release position MUST match actual final position (previously jumped halfway back!).
            Assert.InRange(Math.Abs(redAfter.X - redDuring.X), 0, 2.0);
            Assert.InRange(Math.Abs(redAfter.Y - redDuring.Y), 0, 2.0);
            Assert.InRange(Math.Abs(greenAfter.X - greenBefore.X), 0, 1.5);

            // 2. Cross-sibling reorder drag: preview and post-release positions must ALSO match!
            var childBounds2 = canvas.CurrentFrame!.Layers.Single(l => l.NodeId == "FLOW_A").Bounds;
            var start2 = canvas.TranslatePoint(
                new Point(parentBounds.X + childBounds2.X + childBounds2.Width / 2,
                    parentBounds.Y + childBounds2.Y + childBounds2.Height / 2).Transform(canvas.ViewTransform), window)!.Value;
            var crossDelta = new Vector(120, 18);

            window.MouseDown(start2, MouseButton.Left);
            window.MouseMove(start2 + crossDelta, RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();

            using var crossDuringImg = CaptureCanvas(canvas);
            var redCrossDuring = FindRedCentroid(crossDuringImg)!.Value;

            window.MouseUp(start2 + crossDelta, MouseButton.Left);
            await SettledAsync(window);

            using var crossAfterImg = CaptureCanvas(canvas);
            var redCrossAfter = FindRedCentroid(crossAfterImg)!.Value;
            Assert.InRange(Math.Abs(redCrossAfter.X - redCrossDuring.X), 0, 2.0);
            Assert.InRange(Math.Abs(redCrossAfter.Y - redCrossDuring.Y), 0, 2.0);
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaFact]
    public async Task ResizingNestedStaticSubContainer_AnchorsOppositeEdgeAndMovesDraggedEdgeWithZeroReleaseJump()
    {
        var logoSibling = new WMContainer
        {
            ID = "LOGO_SIBLING",
            PNode = new(0, "PARENT_BAR"),
            BackgroundColor = "#E6192EFF",
            Style = new()
            {
                Position = WMPosition.Static,
                Width = WMStyleLength.Percent(15),
                Height = WMStyleLength.Percent(60)
            }
        };
        var innerLine = new WMLine
        {
            ID = "SUB_INNER_LINE",
            PNode = new(0, "SUB_BOX"),
            Orientation = Orientation.Horizontal,
            Thickness = 14,
            Percent = 60,
            Color = "#16A34AFF",
            Style = new()
            {
                Position = WMPosition.Static,
                Width = WMStyleLength.Percent(60),
                Height = WMStyleLength.Auto()
            }
        };
        var subBox = new WMContainer
        {
            ID = "SUB_BOX",
            PNode = new(1, "PARENT_BAR"),
            BackgroundColor = "#1D4ED8FF",
            Style = new()
            {
                Position = WMPosition.Static,
                Width = WMStyleLength.Percent(35),
                Height = WMStyleLength.Percent(80),
                Margin = new WMThickness(0, 0, 8, 0),
                FlexDirection = Orientation.Vertical,
                JustifyContent = WMJustifyContent.Center,
                AlignItems = WMAlignItems.Center
            },
            Controls = [innerLine]
        };
        var parentBar = new WMContainer
        {
            ID = "PARENT_BAR",
            PNode = new(0, "0"),
            BackgroundColor = "#F1F5F9FF",
            Style = new()
            {
                Position = WMPosition.Absolute,
                Left = WMStyleLength.Percent(10),
                Top = WMStyleLength.Percent(70),
                Width = WMStyleLength.Percent(80),
                Height = WMStyleLength.Percent(20),
                FlexDirection = Orientation.Horizontal,
                JustifyContent = WMJustifyContent.End,
                AlignItems = WMAlignItems.Center,
                Gap = 3
            },
            Controls = [logoSibling, subBox]
        };
        var doc = new WMCanvas
        {
            Name = "嵌套子容器边缘锚定缩放",
            LayoutSchemaVersion = 2,
            BackgroundColor = "#FFFFFFFF",
            ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 800, ReferenceHeight = 600 },
            Children = [parentBar]
        };

        var window = NativeDesignerTestAccess.LegacyLayoutWindow(doc, width: 1100, height: 720);
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await SettledAsync(window);
            canvas.SetZoom(0.5);
            canvas.SnappingEnabled = false;
            editor.Select("SUB_BOX");

            using var beforeImg = CaptureCanvas(canvas);
            var redBefore = FindRedCentroid(beforeImg)!.Value;
            var greenBefore = FindGreenCentroid(beforeImg)!.Value;

            var parentBounds = canvas.CurrentFrame!.Layers.Single(l => l.NodeId == "PARENT_BAR").Bounds;
            var subBefore = canvas.CurrentFrame.Layers.Single(l => l.NodeId == "SUB_BOX").Bounds;
            var eastHandle = new Point(
                parentBounds.X + subBefore.X + subBefore.Width,
                parentBounds.Y + subBefore.Y + subBefore.Height / 2).Transform(canvas.ViewTransform);
            var start = canvas.TranslatePoint(eastHandle, window)!.Value;
            var shrinkRight = new Vector(-30, 0);

            // 1. Drag RIGHT handle ("e") leftward: LEFT edge must stay pinned, RIGHT edge must move left!
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + shrinkRight, RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();

            using var duringImg = CaptureCanvas(canvas);
            var redDuring = FindRedCentroid(duringImg)!.Value;
            var greenDuring = FindGreenCentroid(duringImg)!.Value;
            // Sibling (red) stays stationary while sub-container shrinks from the RIGHT!
            Assert.InRange(Math.Abs(redDuring.X - redBefore.X), 0, 2.0);
            // Green centered child shifts LEFT (by half of shrinkRight) because right edge moved left while left edge stayed pinned!
            Assert.True(greenDuring.X < greenBefore.X - 8,
                $"Expected centered child to shift left when shrinking from right handle (before={greenBefore.X:0.0}, during={greenDuring.X:0.0})");

            window.MouseUp(start + shrinkRight, MouseButton.Left);
            await SettledAsync(window);

            var subAfterEast = canvas.CurrentFrame!.Layers.Single(l => l.NodeId == "SUB_BOX").Bounds;
            // LEFT edge stayed pinned at subBefore.X; RIGHT edge moved left by ~60 canvas px (30px / 0.5 zoom)!
            Assert.InRange(Math.Abs(subAfterEast.X - subBefore.X), 0, 2.0);
            Assert.True(subAfterEast.Width < subBefore.Width - 45,
                $"Expected width to shrink from right handle (before={subBefore.Width:0.0}, after={subAfterEast.Width:0.0})");

            using var afterImg = CaptureCanvas(canvas);
            var greenAfter = FindGreenCentroid(afterImg)!.Value;
            Assert.InRange(Math.Abs(greenAfter.X - greenDuring.X), 0, 2.5);

            // 2. Drag LEFT handle ("w") leftward: RIGHT edge must stay pinned, LEFT edge must move left!
            var westHandle = new Point(
                parentBounds.X + subAfterEast.X,
                parentBounds.Y + subAfterEast.Y + subAfterEast.Height / 2).Transform(canvas.ViewTransform);
            var westStart = canvas.TranslatePoint(westHandle, window)!.Value;
            var expandLeft = new Vector(-24, 0);

            window.MouseDown(westStart, MouseButton.Left);
            window.MouseMove(westStart + expandLeft, RawInputModifiers.LeftMouseButton);
            window.MouseUp(westStart + expandLeft, MouseButton.Left);
            await SettledAsync(window);

            var subAfterWest = canvas.CurrentFrame!.Layers.Single(l => l.NodeId == "SUB_BOX").Bounds;
            var rightBeforeWest = subAfterEast.X + subAfterEast.Width;
            var rightAfterWest = subAfterWest.X + subAfterWest.Width;
            Assert.InRange(Math.Abs(rightAfterWest - rightBeforeWest), 0, 2.0);
            Assert.True(subAfterWest.X < subAfterEast.X - 35,
                $"Expected left edge to move left when dragging west handle (before={subAfterEast.X:0.0}, after={subAfterWest.X:0.0})");
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    private static async Task SettledAsync(MainWindow window)
    {
        for (var i = 0; i < 60; i++)
        {
            Dispatcher.UIThread.RunJobs();
            var host = (ComponentDesignHost)NativeDesignerTestAccess.Field(window.Designer, "designHost");
            await host.WaitForIdleAsync();
            Dispatcher.UIThread.RunJobs();
            var canvas = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
            if (canvas.CurrentFrame is not null && host.HasPresentedScene)
                return;
            await Task.Delay(10);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 8000)
    {
        var started = Environment.TickCount64;
        while (Environment.TickCount64 - started < timeoutMs)
        {
            Dispatcher.UIThread.RunJobs();
            if (predicate()) return;
            await Task.Delay(15);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(predicate(), "Timed out waiting for expected UI condition.");
    }

    private static SKBitmap CaptureCanvas(TemplateCanvas canvas)
    {
        using var target = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, 1));
        using (var ctx = target.CreateDrawingContext())
            canvas.Render(ctx);
        using var stream = new MemoryStream();
        target.Save(stream);
        return SKBitmap.Decode(stream.ToArray())!;
    }

    private static Point? FindRedCentroid(SKBitmap bitmap) => FindColorCentroid(bitmap, c => c.Red > 200 && c.Green < 60 && c.Blue < 80);
    private static Point? FindBlueCentroid(SKBitmap bitmap) => FindColorCentroid(bitmap, c => c.Blue > 180 && c.Red < 60 && c.Green < 110);
    private static Point? FindGreenCentroid(SKBitmap bitmap) => FindColorCentroid(bitmap, c => c.Green > 140 && c.Red < 60 && c.Blue < 100);

    private static Point? FindColorCentroid(SKBitmap bitmap, Func<SKColor, bool> match)
    {
        double sumX = 0, sumY = 0;
        long count = 0;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            if (match(bitmap.GetPixel(x, y)))
            {
                sumX += x;
                sumY += y;
                count++;
            }
        }
        return count == 0 ? null : new Point(sumX / count, sumY / count);
    }
}
