using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class DesktopPreviewWorkspaceTests
{
    [AvaloniaFact]
    public async Task RealWorkbench_CurrentPhotoCreatesAndReopensATemplateInTheSamePreviewEditor()
    {
        await using var fixture = await Fixture.Open();
        var window = fixture.Window;
        var host = fixture.Host;
        var mediaId = host.Controller.State.Media.Last().Id;
        var sessionId = host.Controller.State.SessionId!;
        await host.Controller.CloseAsync();
        var session = (await host.Sessions.OpenAsync(sessionId)).Session!;
        WMImageArtifact AddCamera(WMImageArtifact artifact) => artifact with { Exif = new Dictionary<string, string> { ["Make"] = "Actual camera" } };
        WMWorkspaceMedia TagPhoto(WMWorkspaceMedia item) => item.Id == mediaId ? item with { Artifact = AddCamera(item.Artifact) } : item;
        var artifactId = session.Media.Single(item => item.Id == mediaId).Artifact.Id;
        await host.Sessions.SaveAsync(session with
        {
            Revision = session.Revision + 1,
            Media = session.Media.Select(TagPhoto).ToArray(),
            MediaCatalog = session.MediaCatalog.Select(TagPhoto).ToArray(),
            Artifacts = session.Artifacts.Select(artifact => artifact.Id == artifactId ? AddCamera(artifact) : artifact).ToArray()
        });
        await host.OpenAsync(session.Id);
        await host.Controller.SelectMediaAsync(mediaId);
        await Until(() => host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        var photo = host.Controller.State.CurrentMedia!;
        Assert.Equal("Actual camera", photo.Artifact.Exif["Make"]);
        var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
        var originalCount = library.Library.Templates.Count;
        var canvas = Field<TemplateCanvas>(window, "appliedCanvas");
        var preview = Field<DesktopPreviewControls>(window, "previewPane");
        var layers = Field<DesignerLayerTree>(window, "appliedLayers");
        var tour = Field<DesktopTourOverlay>(window, "tourOverlay");

        // Trigger new template from sidebar "+" while a photo is already selected -> enters inline design + non-blocking coachmark.
        DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "新建水印模板");
        await Until(() => canvas is { CurrentFrame: not null, IsEffectivelyVisible: true, IsHitTestVisible: true }
            && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        await Until(() => tour.IsActive && tour.Mode == DesktopTourMode.Coachmark);
        Assert.Contains(canvas, preview.GetVisualDescendants());
        Assert.Empty(window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());
        Assert.Equal("Actual camera", Field<WMPreTemplateProxy>(window, "appliedProxy").Exif["Make"]);
        Assert.Equal(originalCount, library.Library.Templates.Count);
        var draft = canvas.Editor!;
        Assert.Equal(WMCanvasSizingMode.FollowPrimary, draft.Draft.CanvasSizing.Mode);
        draft.Mutate("重命名模板", () => draft.Draft.Name = "从当前照片建立");

        // The template panel opens immediately and dismisses the coachmark.
        Click(Button(window, "组件、图层和布局"));
        await Until(() => layers.IsEffectivelyVisible && !tour.IsActive);
        Click(Button(window, "添加分割线"));
        Assert.Single(draft.Draft.Children.OfType<WMLine>());
        var beforeSave = host.Controller.State;
        var beforeMetrics = host.Metrics.Snapshot();

        Click(Button(window, "保存为模板"));
        await Until(() => library.Library.Templates.Any(item => item.Canvas.Name == "从当前照片建立"));
        await Until(() => !Field<bool>(window, "editingApplied"));
        var entry = Assert.Single(library.Library.Templates, item => item.Canvas.Name == "从当前照片建立");
        Assert.NotEqual(draft.Draft.ID, entry.ID);
        var saved = await WMTemplateDocument.LoadAsync(entry.Path);
        Assert.Equal(await File.ReadAllBytesAsync(photo.Artifact.FilePath), await File.ReadAllBytesAsync(saved.Path));
        Assert.Equal("Actual camera", saved.Exif[saved.ID]["Make"]);
        Assert.Single(saved.Children.OfType<WMLine>());
        Assert.Same(draft, canvas.Editor);
        Assert.Same(beforeSave, host.Controller.State);
        Assert.Equal(beforeMetrics.Calls, host.Metrics.Snapshot().Calls);

        var exit = Button(window, "退出");
        Assert.Equal("退出", Assert.IsAssignableFrom<TextBlock>(exit.Content).Text);
        Click(exit);
        await Until(() => !canvas.IsEffectivelyVisible);
        var sidebar = Field<TemplateLibraryControls>(window, "templateSidebar");
        const string savedTemplateAction = "应用模板 从当前照片建立";
        await Until(() => sidebar.GetVisualDescendants().OfType<Button>()
            .Any(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == savedTemplateAction));
        Click(Button(sidebar, savedTemplateAction));
        await Until(() => canvas.IsEffectivelyVisible && canvas.Editor?.Draft.ID == saved.ID && canvas.CurrentFrame is not null);
        Assert.Equal("Actual camera", Field<WMPreTemplateProxy>(window, "appliedProxy").Exif["Make"]);
        Assert.Single(canvas.Editor!.Draft.Children.OfType<WMLine>());

        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_ComponentPaletteHoversAndDropsIntoZoomedCanvasAndContainer()
    {
        await using var fixture = await Fixture.Open();
        var window = fixture.Window;
        var host = fixture.Host;
        var canvas = Field<TemplateCanvas>(window, "appliedCanvas");
        var layers = Field<DesignerLayerTree>(window, "appliedLayers");
        var preview = Field<DesktopPreviewControls>(window, "previewPane");
        Assert.True(preview.DesignTemplateButton.IsEffectivelyVisible);
        Assert.Equal("设计模板", AutomationProperties.GetName(preview.DesignTemplateButton));
        preview.DesignTemplateButton.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        await Until(() => canvas is { CurrentFrame: not null, IsEffectivelyVisible: true, IsHitTestVisible: true }
            && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        var editor = canvas.Editor!;
        var palette = Assert.Single(window.GetVisualDescendants().OfType<TemplateComponentPalette>());
        var toggle = ById<Button>(palette, "template-components-toggle");
        window.UpdateLayout();
        Assert.False(palette.IsExpanded);
        Assert.False(layers.IsEffectivelyVisible);
        var before = host.Metrics.Snapshot();

        window.MouseMove(Center(toggle, window));
        await Until(() => palette.IsExpanded && layers.IsEffectivelyVisible);
        window.UpdateLayout();
        var tile = ById<Button>(palette, "template-component-container");
        Assert.Equal("添加容器", AutomationProperties.GetName(tile));
        window.MouseMove(Center(tile, window));
        Assert.True(palette.IsExpanded);
        window.MouseMove(canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height - 16), window)!.Value);
        await Until(() => !palette.IsExpanded);

        Assert.True(toggle.Focus());
        Press(PhysicalKey.Enter);
        await Until(() => palette.IsExpanded);
        Press(PhysicalKey.Escape);
        await Until(() => !palette.IsExpanded);

        var frame = canvas.CurrentFrame!;
        var viewport = frame.ContentViewport;
        canvas.SetZoom(Math.Min(canvas.Bounds.Width / frame.CanvasWidth, canvas.Bounds.Height / frame.CanvasHeight) * .7);
        var pointOnPaper = new Point(viewport.X + viewport.Width * .32, viewport.Y + viewport.Height * .41);
        var pointOnCanvas = canvas.ViewTransform.Transform(pointOnPaper);
        var count = editor.HistoryCount;
        Drop(typeof(WMContainer), canvas.TranslatePoint(pointOnCanvas, window)!.Value);
        await Until(() => editor.HistoryCount == count + 1);
        var container = Assert.IsType<WMContainer>(Assert.Single(editor.Draft.Children));
        Assert.Equal(WMPosition.Absolute, container.Style.Position);
        Assert.Equal(32, container.Style.Left!.Value, 5);
        Assert.Equal(41, container.Style.Top!.Value, 5);
        Assert.Equal(container.ID, editor.SelectedControlId);

        toggle.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        await Until(() => palette.IsExpanded && layers.IsEffectivelyVisible);
        window.UpdateLayout();
        var row = ById<Border>(layers, $"layer-row-{container.ID}");
        Drop(typeof(WMLine), Center(row, window));
        await Until(() => editor.HistoryCount == count + 2);
        var child = Assert.IsType<WMLine>(Assert.Single(container.Controls));
        Assert.Equal(container.ID, child.PNode!.PID);
        Assert.Equal(0, child.PNode.SEQ);
        Assert.Equal(WMPosition.Static, child.Style.Position);
        Assert.Equal(child.ID, editor.SelectedControlId);
        await Until(() => canvas.CurrentFrame?.Layers.Any(layer => layer.NodeId == child.ID) == true);
        Assert.False(editor.IsTransactionActive);
        Assert.True(editor.Undo());
        Assert.Empty(Assert.IsType<WMContainer>(Assert.Single(editor.Draft.Children)).Controls);
        Assert.Equal(before.Calls, host.Metrics.Snapshot().Calls);

        static T ById<T>(Control owner, string id) where T : Control =>
            Assert.Single(owner.GetVisualDescendants().OfType<T>(), control => AutomationProperties.GetAutomationId(control) == id);

        void Press(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
        }

        void Drop(Type type, Point position)
        {
            var transfer = TemplateComponentDrag.Create(type);
            window.DragDrop(position, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(position, RawDragEventType.Drop, transfer, DragDropEffects.Copy);
        }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_EmptyWorkspaceNewTemplateRunsFourStepSpotlightTourAndSupportsEscape()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "watermark-tour-test", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var photoPath = Path.Combine(tempDir, "tour-photo.png");
        using (var bitmap = new SkiaSharp.SKBitmap(240, 160))
        {
            bitmap.Erase(SkiaSharp.SKColors.CornflowerBlue);
            using var bytes = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(photoPath, bytes.ToArray());
        }
        try
        {
            var picker = new SingleFilePhotoPicker(photoPath);
            await using var fixture = await Fixture.Open(
                photoPickerFactory: (_, _) => picker,
                startEmpty: true);
            var window = fixture.Window;
            var host = fixture.Host;
            var sidebar = Field<TemplateLibraryControls>(window, "templateSidebar");
            var tour = Field<DesktopTourOverlay>(window, "tourOverlay");
            var canvas = Field<TemplateCanvas>(window, "appliedCanvas");
            var palette = Assert.Single(window.GetVisualDescendants().OfType<TemplateComponentPalette>());
            window.UpdateLayout();
            var beforeMetrics = host.Metrics.Snapshot();
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "新建水印模板");
            await Until(() => tour.IsActive && tour.Mode == DesktopTourMode.Spotlight && tour.CurrentStepId == "import");
            Assert.Empty(window.OwnedWindows);
            Assert.Empty(window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());

            // Pressing Escape dismisses the tour cleanly without mutating photo state.
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            await Until(() => !tour.IsActive);
            Assert.Equal(beforeMetrics.Calls.OrderBy(p => p.Key), host.Metrics.Snapshot().Calls.OrderBy(p => p.Key));

            // Walk through all 4 steps: 导入图片 -> 选择图片 -> 编辑 -> 触发模板设计.
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "新建水印模板");
            await Until(() => tour.IsActive && tour.CurrentStepId == "import");

            // Step 1: 导入图片
            Click(ById<Button>(tour, "tour-primary-action"));
            await Until(() => host.Controller.State.Media.Count == 1
                && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady
                && tour.CurrentStepId == "select"
                && ById<Button>(tour, "tour-primary-action").IsEnabled);

            // Step 2: 选择图片
            Click(ById<Button>(tour, "tour-primary-action"));
            await Until(() => tour.CurrentStepId == "edit" && ById<Button>(tour, "tour-primary-action").IsEnabled);

            // Step 3: 编辑 (enters live workspace template editing)
            Click(ById<Button>(tour, "tour-primary-action"));
            await Until(() => canvas is { CurrentFrame: not null, IsEffectivelyVisible: true }
                && tour.CurrentStepId == "design"
                && ById<Button>(tour, "tour-primary-action").IsEnabled);
            Assert.Empty(window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());

            // Step 4: 触发模板设计 -> expands component palette & dismisses tour
            Click(ById<Button>(tour, "tour-primary-action"));
            await Until(() => !tour.IsActive && palette.IsExpanded);

            static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            static T ById<T>(Control owner, string id) where T : Control =>
                Assert.Single(owner.GetVisualDescendants().OfType<T>(), control => AutomationProperties.GetAutomationId(control) == id);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_TemplateMenuOmitsStandaloneDesignersAndUsesUnifiedEntries()
    {
        await using var fixture = await Fixture.Open();
        var window = fixture.Window;
        var templateMenuButton = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
            button => AutomationProperties.GetAutomationId(button) == "desktop-titlebar-menu-templates");
        var headers = templateMenuButton.ContextMenu!.Items.OfType<MenuItem>().Select(item => item.Header as string).ToArray();
        Assert.Equal(new[] { "新建水印模板", "新建拼图模板", "导入模板…", "我的模板", "模板市场", "模板收藏", "图标库" }, headers);
        Assert.DoesNotContain("模板设计器", headers);
        Assert.DoesNotContain("空白模板编辑器", headers);
        Assert.DoesNotContain("单独打开当前模板编辑器", headers);
    }

    [AvaloniaFact]
    public void TourOverlay_PillCutoutClampsRadiusAndDimsOutsideUniformly()
    {
        var target = new Border
        {
            Width = 96, Height = 28,
            HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top,
            Margin = new Thickness(0, 14, 0, 0),
            Background = global::Avalonia.Media.Brushes.White
        };
        var tour = new DesktopTourOverlay();
        var root = new Grid
        {
            Width = 800, Height = 500,
            Background = global::Avalonia.Media.Brushes.White,
            Children = { target, tour }
        };
        var window = new Window { Width = 800, Height = 500, Content = root };
        window.Show();
        try
        {
            tour.ShowTour([
                new DesktopTourStep(
                    "edit", "编辑", "第 3 步 · 进入模板编辑", "测试胶囊按钮聚光镂空",
                    () => target, "进入模板编辑", CutoutPadding: 6, CutoutRadius: 999)
            ], 0);
            window.UpdateLayout();
            tour.RefreshLayout();
            window.UpdateLayout();

            var card = tour.GetVisualDescendants().OfType<Border>()
                .Single(border => AutomationProperties.GetAutomationId(border) == "tour-card");
            card.Opacity = 0;

            using var rtb = new global::Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(800, 500), new Vector(96, 96));
            rtb.Render(root);
            using var stream = new MemoryStream();
            rtb.Save(stream);
            stream.Position = 0;
            using var sk = SkiaSharp.SKBitmap.Decode(stream);
            Assert.NotNull(sk);

            // Center of pill cutout (400, 28) must remain bright white (un-dimmed).
            var inside = sk!.GetPixel(400, 28);
            Assert.True(inside.Red > 245 && inside.Green > 245 && inside.Blue > 245, $"Expected white inside cutout, got {inside}");

            // Sample the backdrop independently of the card's position and shadow.
            var scrim = sk.GetPixel(400, 420);
            Assert.True(scrim.Red < 200 && scrim.Green < 200 && scrim.Blue < 200,
                $"Expected a dimmed backdrop, got {scrim}");
            foreach (var (x, y) in new[] { (400, 220), (120, 350), (680, 420), (260, 180) })
                Assert.Equal(scrim, sk.GetPixel(x, y));
        }
        finally { window.Close(); }
    }

    private sealed class SingleFilePhotoPicker(string path) : IWMPhotoPicker
    {
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken cancellationToken = default,
            WMPhotoPickerPresentation presentation = default) =>
            Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([
                new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path)))
            ]);
    }
}
