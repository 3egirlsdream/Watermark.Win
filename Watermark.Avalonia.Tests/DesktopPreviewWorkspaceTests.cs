using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed partial class DesktopPreviewWorkspaceTests
{
    [AvaloniaTheory]
    [InlineData("empty-274-390")][InlineData("empty-421-390")][InlineData("empty-580-673")][InlineData("empty-660-650")][InlineData("empty-1024-700")]
    [InlineData("image-274-390")][InlineData("image-300-390")][InlineData("image-320-390")][InlineData("image-334-390")]
    [InlineData("image-348-390")][InlineData("image-369-390")][InlineData("image-370-390")]
    [InlineData("image-580-673")][InlineData("image-660-650")][InlineData("busy-660-650")][InlineData("original-660-650")][InlineData("color-660-650")]
    public async Task Preview_MatchesOriginalBrowserGeometry(string name)
    {
        using var stream = typeof(DesktopPreviewWorkspaceTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopPreviewBrowserBaseline.json")!;
        using var json = await JsonDocument.ParseAsync(stream); var sample = json.RootElement.GetProperty("cases").EnumerateArray().Single(item => item.GetProperty("name").GetString() == name);
        using var pixels = Bitmap(); var image = new Image { Source = pixels, Stretch = global::Avalonia.Media.Stretch.Uniform };
        var scene = sample.GetProperty("scenario").GetString();
        using var view = new DesktopPreviewControls(image, new Control { IsVisible = false }, new Control { IsVisible = false });
        view.Present("fixture", scene != "empty", scene == "color" ? "调色预览" : "模板预览", scene == "busy", scene == "original", true);
        var window = new Window { Width = sample.GetProperty("width").GetDouble(), Height = sample.GetProperty("height").GetDouble(), Content = view }; window.Show(); window.UpdateLayout(); await Task.Delay(20); window.UpdateLayout();
        try
        {
            var failures = new List<string>(); var measured = new Dictionary<string, Rect[]>();
            Control Id(string id) => view.GetVisualDescendants().OfType<Control>().Single(control => AutomationProperties.GetAutomationId(control) == id);
            Rect Bounds(Control control) => new(control.TranslatePoint(default, view)!.Value, control.Bounds.Size);
            void CompareBounds(string selector, Rect[] actual)
            {
                measured[selector] = actual;
                var expected = sample.GetProperty("rects").GetProperty(selector).EnumerateArray().ToArray();
                if (actual.Length != expected.Length) { failures.Add($"{selector}: expected {expected.Length}, actual {actual.Length}"); return; }
                for (var i = 0; i < actual.Length; i++) foreach (var (axis, value) in new[] { ("x", actual[i].X), ("y", actual[i].Y), ("width", actual[i].Width), ("height", actual[i].Height) })
                    if (Math.Abs(value - expected[i].GetProperty(axis).GetDouble()) > .6) failures.Add($"{selector}[{i}].{axis}: expected {expected[i].GetProperty(axis)}, actual {value:F3}");
            }
            void Compare(string selector, IEnumerable<Control> controls) => CompareBounds(selector, controls.Select(Bounds).ToArray());
            Compare(".preview-empty", scene == "empty" ? [Id("desktop-preview-empty")] : []);
            Compare(".preview-empty svg", scene == "empty" ? view.GetVisualDescendants().OfType<PhosphorIcon>().Where(icon => icon.Width == 128) : []);
            Compare(".preview-empty span", scene == "empty" ? [view.EmptyCaption] : []);
            Compare(".preview-toolbar", scene != "empty" ? [Id("desktop-preview-toolbar")] : []);
            Compare(".compare-hold", scene != "empty" ? [Button(view, "按住看原图")] : []);
            Compare(".preview-action", scene != "empty" ? [Button(view, "查看 EXIF")] : []);
            Compare(".preview-stage", scene != "empty" ? [view.ImageViewport] : []);
            Compare(".preview-loading", scene == "busy" ? [Id("desktop-preview-busy")] : []);
            Compare(".original-badge", scene == "original" ? [Id("desktop-preview-original")] : []);
            if (scene != "empty")
            {
                var toolbar = Id("desktop-preview-toolbar");
                var mode = toolbar.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == (scene == "color" ? "调色预览" : "模板预览"));
                var hold = Button(view, "按住看原图");
                var holdText = Assert.IsAssignableFrom<TextBlock>(hold.Content);
                var exif = Button(view, "查看 EXIF");
                var modeBounds = Bounds(mode);
                CompareBounds(".mode-pill", [new Rect(modeBounds.X - mode.Margin.Left, modeBounds.Y, modeBounds.Width + mode.Margin.Left + mode.Margin.Right, modeBounds.Height)]);
                Compare(".preview-action svg", [Assert.IsType<PhosphorIcon>(exif.Content)]);
                Assert.Equal(Bounds(hold).Center, Bounds(holdText).Center);
                var counts = sample.GetProperty("toolbarLineCounts");
                Assert.Equal(counts.GetProperty(".mode-pill").GetInt32(), mode.TextLayout.TextLines.Count);
                Assert.Equal(counts.GetProperty(".compare-hold").GetInt32(), holdText.TextLayout.TextLines.Count);
            }
            var output = Path.Combine(Repository(), "artifacts/test-results/native-preview-geometry-" + name + ".json"); Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.WriteAllText(output, JsonSerializer.Serialize(new { name, measured, failures }));
            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task NarrowToolbar_UsesOriginalFocusAndHoverWithoutShiftingContent()
    {
        using var stream = typeof(DesktopPreviewWorkspaceTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopPreviewBrowserBaseline.json")!;
        using var json = await JsonDocument.ParseAsync(stream);
        var original = json.RootElement.GetProperty("toolbarInteraction");
        using var view = new DesktopPreviewControls(new Image(), new Control { IsVisible = false }, new Control { IsVisible = false });
        view.Present("fixture", true, "模板预览", false, false, true);
        var window = new Window { Width = 369, Height = 390, Content = view };
        window.Show(); window.UpdateLayout();
        try
        {
            var hold = Button(view, "按住看原图");
            var exif = Button(view, "查看 EXIF");
            var holdText = Assert.IsAssignableFrom<TextBlock>(hold.Content);
            var exifIcon = Assert.IsType<PhosphorIcon>(exif.Content);
            var pristineCenters = new[] { Center(holdText, window), Center(exifIcon, window) };
            var presenter = exif.GetVisualDescendants().OfType<ContentPresenter>().Single();
            void Overlay(string state)
            {
                var sample = original.GetProperty(state);
                var opacity = double.Parse(sample.GetProperty("overlayOpacity").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
                var background = Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background);
                Assert.Equal((byte)Math.Round(opacity * 255), background.Color.A);
                if (opacity > 0)
                {
                    Assert.Equal("rgb(100, 116, 139)", sample.GetProperty("overlayColor").GetString());
                    Assert.Equal(Color.Parse("#64748B"), new Color(255, background.Color.R, background.Color.G, background.Color.B));
                }
                Assert.Equal(pristineCenters, new[] { Center(holdText, window), Center(exifIcon, window) });
            }

            Overlay("exif-idle");
            Assert.True(hold.Focus(NavigationMethod.Tab)); window.UpdateLayout();
            var ring = window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "PreviewCompareFocusRing");
            var outline = original.GetProperty("hold-focus").GetProperty("outline").GetString();
            Assert.Equal("rgb(16, 16, 16) auto 1px", outline);
            Assert.Equal(Color.Parse("#101010"), Assert.IsAssignableFrom<ISolidColorBrush>(ring.BorderBrush).Color);
            Assert.Equal(new Thickness(2), ring.BorderThickness);
            Assert.InRange(Math.Abs(hold.Bounds.Width - ring.Bounds.Width), 0, 1 / window.RenderScaling);
            Assert.InRange(Math.Abs(hold.Bounds.Height - ring.Bounds.Height), 0, 1 / window.RenderScaling);
            Assert.Equal(pristineCenters[0], Center(holdText, window));

            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None); window.UpdateLayout();
            Assert.Same(exif, window.FocusManager!.GetFocusedElement());
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Border>(), border => border.Name == "PreviewCompareFocusRing");
            Overlay("exif-focus");

            window.MouseMove(Center(exif, window)); window.UpdateLayout();
            Overlay("exif-hover");
            window.MouseMove(new Point(5, 100)); window.UpdateLayout();
            Overlay("exif-focus");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void HoldComparison_EndsOnLeaveReleaseFocusLossAndMediaChange_AndDoesNotStealOverlayInput()
    {
        var image = new Image(); var overlay = new Border { Background = global::Avalonia.Media.Brushes.Transparent, IsVisible = false };
        using var view = new DesktopPreviewControls(image, new Control { IsVisible = false }, overlay); var events = new List<bool>(); view.ComparisonRequested += events.Add;
        view.Present("one", true, "模板预览", false, false, true); var window = new Window { Width = 660, Height = 650, Content = view }; window.Show(); window.UpdateLayout();
        try
        {
            var button = Button(view, "按住看原图"); var point = Center(button, window);
            window.MouseDown(point, MouseButton.Left); Assert.Equal([true], events);
            window.MouseMove(new Point(10, 640)); Assert.Equal(new[] { true, false }, events); window.MouseUp(new Point(10, 640), MouseButton.Left);
            events.Clear(); window.MouseDown(Center(view.ImageViewport, window), MouseButton.Left); Assert.Equal([true], events);
            view.Present("two", true, "模板预览", false, false, true); Assert.Equal(new[] { true, false }, events); window.MouseUp(point, MouseButton.Left);
            events.Clear(); button.Focus(); window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None); Assert.Equal([true], events);
            Button(view, "查看 EXIF").Focus(); Assert.Equal(new[] { true, false }, events); window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            events.Clear(); overlay.IsVisible = true; window.UpdateLayout(); window.MouseDown(Center(overlay, window), MouseButton.Left); window.MouseUp(Center(overlay, window), MouseButton.Left); Assert.Empty(events);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_CompareReusesPixelsRestoresPinnedStateAndEndsWhenSwitchingMedia()
    {
        await using var fixture = await Fixture.Open(); var window = fixture.Window; var host = fixture.Host;
        await host.Controller.BeginCropEditAsync(); await host.Controller.UpdateCropDraftAsync(WMCropSettings.Identity with { VisibleWidth = .6 }); await host.Controller.CommitCropDraftAsync();
        await Until(() => !host.Controller.State.HasTransientEdits && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        await Until(() => Button(window, "按住看原图").IsEffectivelyVisible && Button(window, "按住看原图").IsEnabled && !Field<CropCanvas>(window, "cropCanvas").IsVisible);
        window.UpdateLayout(); var button = Button(window, "按住看原图");
        async Task Hold(bool original)
        {
            var point = Center(button, window); if (original) window.MouseDown(point, MouseButton.Left); else window.MouseUp(point, MouseButton.Left);
            await Until(() => host.Controller.State.IsComparingOriginal == original);
            window.UpdateLayout(); await Task.Delay(10);
        }
        await Hold(true); await Hold(false); var before = host.Metrics.Snapshot(); var cache = Field<NativePreviewBitmapCache>(window, "previewPixels"); var decodes = cache.DecodeCount;
        var stable = Read(host);
        for (var i = 0; i < 5; i++) { await Hold(true); Assert.NotEqual(stable, Read(host)); await Hold(false); Assert.Equal(stable, Read(host)); }
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Scale, WMWorkspaceMetricStage.Encode, WMWorkspaceMetricStage.BlobCreate }) Assert.Equal(before.Calls.GetValueOrDefault(stage), host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
        Assert.Equal(decodes, cache.DecodeCount);
        var more = Button(window, "更多");
        more.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        var workspace = more.ContextMenu!.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == "工作台");
        var pinned = workspace.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == "对比原图");
        Assert.True(pinned.IsEnabled);
        pinned.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        more.ContextMenu.Close();
        await Until(() => host.Controller.State.IsComparingOriginal && pinned.IsChecked);
        window.MouseDown(Center(button, window), MouseButton.Left); window.MouseUp(Center(button, window), MouseButton.Left); await Task.Delay(20); Assert.True(host.Controller.State.IsComparingOriginal);
        window.MouseDown(Center(button, window), MouseButton.Left); await host.Controller.SelectMediaAsync(host.Controller.State.Media[1].Id);
        await Until(() => !host.Controller.State.IsComparingOriginal); window.MouseUp(Center(button, window), MouseButton.Left); Assert.Null(Field<object?>(window, "heldComparison"));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_MediaResizePreservesOriginalLimitsAndSurvivesCropWithoutRendering()
    {
        await using var fixture = await Fixture.Open(); var window = fixture.Window; var column = Field<Grid>(window, "previewColumn"); var splitter = Field<GridSplitter>(window, "mediaSplitter");
        Assert.Equal(7, splitter.Bounds.Height); Assert.Equal(126, column.RowDefinitions[2].ActualHeight);
        var before = fixture.Host.Metrics.Snapshot();
        foreach (var (movement, expected) in new[] { (-300d, 220d), (300d, 96d), (-70d, 166d) })
        {
            var from = Center(splitter, window); var to = from + new Vector(0, movement); window.MouseDown(from, MouseButton.Left); window.MouseMove(to); window.MouseUp(to, MouseButton.Left); window.UpdateLayout();
            Assert.InRange(Math.Abs(column.RowDefinitions[2].ActualHeight - expected), 0, .5);
        }
        var saved = column.RowDefinitions[2].ActualHeight;
        await fixture.Host.Controller.BeginCropEditAsync(); await Until(() => Field<CropCanvas>(window, "cropCanvas").IsVisible); window.UpdateLayout(); Assert.Equal(0, column.RowDefinitions[2].ActualHeight);
        await fixture.Host.Controller.DiscardTransientEditsAsync(); await Until(() => !Field<CropCanvas>(window, "cropCanvas").IsVisible); window.UpdateLayout(); Assert.Equal(saved, column.RowDefinitions[2].ActualHeight);
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }) Assert.Equal(before.Calls.GetValueOrDefault(stage), fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_MediaHeightStaysStableWhenEnteringAndLeavingTemplatePreview()
    {
        await using var fixture = await Fixture.Open();
        var window = fixture.Window;
        var strip = Field<DesktopMediaStrip>(window, "mediaPane");
        var splitter = Field<GridSplitter>(window, "mediaSplitter");
        var inspector = Field<Border>(window, "appliedSettings");
        var template = new WMCanvas
        {
            LayoutSchemaVersion = 2,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary },
            ImageProperties = new() { Show = true }
        };
        WMPosterAssetSlots.EnsurePrimary(template);

        ResizeMedia(-40);
        Assert.Equal(166, strip.Bounds.Height, .5);

        await fixture.Host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(template), WMApplyScope.Current);
        await Until(() => inspector.IsEffectivelyVisible);
        window.UpdateLayout();
        Assert.Equal(166, strip.Bounds.Height, .5);

        ResizeMedia(25);
        Assert.Equal(141, strip.Bounds.Height, .5);

        await fixture.Host.Controller.DiscardTransientEditsAsync();
        await Until(() => !inspector.IsEffectivelyVisible);
        window.UpdateLayout();
        Assert.Equal(141, strip.Bounds.Height, .5);

        void ResizeMedia(double movement)
        {
            var from = Center(splitter, window);
            var to = from + new Vector(0, movement);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left);
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_FilmstripGripDoesNotCaptureKeyboardFocus()
    {
        await using var fixture = await Fixture.Open();
        var window = fixture.Window;
        var splitter = Field<GridSplitter>(window, "mediaSplitter");
        var search = Field<TemplateLibraryControls>(window, "templateSidebar").GetVisualDescendants().OfType<TextBox>().Single();
        Assert.True(search.Focus(NavigationMethod.Tab));
        Assert.False(splitter.Focus(NavigationMethod.Tab));
        window.MouseDown(Center(splitter, window), MouseButton.Left);
        window.MouseUp(Center(splitter, window), MouseButton.Left);
        Assert.False(splitter.IsFocused);
    }

    [AvaloniaFact]
    public async Task RealWorkbench_MediaGripUsesTheSameDividerAndHoverAcrossPreviewModes()
    {
        await using var fixture = await Fixture.Open();
        var window = fixture.Window;
        var host = fixture.Host;
        var splitter = Field<GridSplitter>(window, "mediaSplitter");
        var divider = Field<Border>(window, "mediaDivider");
        var grip = Field<Border>(window, "mediaGrip");
        var idle = Color.Parse("#5C64748B");
        var hover = Color.Parse("#C72F81FF");
        var before = host.Metrics.Snapshot();

        AssertChrome();
        await host.Controller.BeginCropEditAsync();
        await Until(() => !splitter.IsEffectivelyVisible);
        Assert.False(divider.IsEffectivelyVisible);
        Assert.False(grip.IsEffectivelyVisible);
        await host.Controller.DiscardTransientEditsAsync();
        await Until(() => splitter.IsEffectivelyVisible);
        AssertChrome();
        Assert.Equal(before.Calls.OrderBy(pair => pair.Key), host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));

        void AssertChrome()
        {
            window.UpdateLayout();
            Assert.True(divider.IsEffectivelyVisible);
            Assert.Equal(1, divider.Bounds.Height);
            Assert.Equal(44, grip.Bounds.Width);
            Assert.Equal(.5, grip.CornerRadius.TopLeft);
            Assert.Equal(Center(splitter, window) + new Vector(0, .5), Center(grip, window));
            window.MouseMove(Center(splitter, window) - new Vector(70, 0));
            Assert.Equal(hover, Assert.IsAssignableFrom<ISolidColorBrush>(grip.Background).Color);
            window.MouseMove(new Point(8, 85));
            Assert.Equal(idle, Assert.IsAssignableFrom<ISolidColorBrush>(grip.Background).Color);
        }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_CropInspectorKeepsActionsVisibleResetsItsPresentationAndCommitsOnce()
    {
        await using var fixture=await Fixture.Open();var window=fixture.Window;var host=fixture.Host;window.Width=900;window.Height=600;window.UpdateLayout();
        await host.Controller.BeginCropEditAsync();var canvas=Field<CropCanvas>(window,"cropCanvas");var tools=Field<CropControls>(window,"cropControls");await Until(()=>canvas.IsEffectivelyVisible);window.UpdateLayout();
        void Click(Button button){var point=Center(button,window);window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);}
        Control Id(string id)=>tools.GetVisualDescendants().OfType<Control>().Single(control=>AutomationProperties.GetAutomationId(control)==id);
        var metrics=host.Metrics.Snapshot();var history=host.Controller.State.History.Count;var decodes=canvas.SourceDecodeCount;var previewDecodes=Field<NativePreviewBitmapCache>(window,"previewPixels").DecodeCount;
        Click(Button(tools,"拉直"));window.UpdateLayout();var angle=tools.GetVisualDescendants().OfType<NumericUpDown>().Single();
        for(var i=1;i<=20;i++)angle.Value=i/10m;
        await Until(()=>Math.Abs(host.Controller.State.CropTool.Draft.StraightenDegrees-2)<.001);window.UpdateLayout();
        Assert.Equal(metrics.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));Assert.Equal(decodes,canvas.SourceDecodeCount);Assert.Equal(previewDecodes,Field<NativePreviewBitmapCache>(window,"previewPixels").DecodeCount);
        ((ScrollViewer)Id("crop-inspector-scroll")).Offset=new Vector(0,80);window.UpdateLayout();var cancel=Button(tools,"取消");Assert.True(cancel.IsEffectivelyVisible);Click(cancel);
        await Until(()=>!canvas.IsVisible&&!host.Controller.State.HasTransientEdits);Assert.Equal(history,host.Controller.State.History.Count);
        await host.Controller.BeginCropEditAsync();await Until(()=>canvas.IsEffectivelyVisible);window.UpdateLayout();Assert.False(Id("crop-straighten").IsVisible);Assert.Equal(0,((ScrollViewer)Id("crop-inspector-scroll")).Offset.Y);Assert.Equal(decodes,canvas.SourceDecodeCount);
        Click(Button(tools,"水平翻转"));await Until(()=>host.Controller.State.CropTool.Draft.FlipHorizontal);window.UpdateLayout();
        var beforeApply=host.Metrics.Snapshot();var apply=Button(tools,"应用裁切");Click(apply);await Until(()=>!canvas.IsVisible&&!host.Controller.State.HasTransientEdits&&host.Controller.State.Activity==WMWorkspaceActivity.PreviewReady);
        Assert.Equal(history+1,host.Controller.State.History.Count);foreach(var stage in new[]{WMWorkspaceMetricStage.Decode,WMWorkspaceMetricStage.Replay,WMWorkspaceMetricStage.Encode})Assert.Equal(beforeApply.Calls.GetValueOrDefault(stage)+1,host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
        var committed=host.Metrics.Snapshot();apply.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));await Task.Delay(20);Assert.Equal(history+1,host.Controller.State.History.Count);Assert.Equal(committed.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_BusyChromeFramesReusePublishedPixelsWithoutPhotoWork()
    {
        await using var fixture = await Fixture.Open(); var window = fixture.Window; var host = fixture.Host;
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var view = Field<DesktopPreviewControls>(window, "previewPane");
        var image = view.ImageViewport.GetVisualDescendants().OfType<Image>().Single(); var pixels = image.Source;
        var before = host.Metrics.Snapshot(); var decodes = Field<NativePreviewBitmapCache>(window, "previewPixels").DecodeCount;
        var url = host.Controller.State.PreviewUrl; var history = host.Controller.State.History.Count;
        view.Present("busy-chrome", true, "模板预览", true, false, true); window.UpdateLayout();
        var backdrop = view.GetVisualDescendants().OfType<Control>().Single(c => AutomationProperties.GetAutomationId(c) == "desktop-preview-backdrop");
        long Frames() => (long)backdrop.GetType().GetProperty("Frames")!.GetValue(backdrop)!;
        var initialFrames = Frames();
        for (var i = 0; i < 20; i++)
        {
            var previous = Frames();
            await Until(() =>
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                return Frames() > previous;
            });
        }
        Assert.True(Frames() - initialFrames >= 10); Assert.Same(pixels, image.Source); Assert.Equal(decodes, Field<NativePreviewBitmapCache>(window, "previewPixels").DecodeCount);
        Assert.Equal(url, host.Controller.State.PreviewUrl); Assert.Equal(history, host.Controller.State.History.Count);
        Assert.Equal(before.Calls.OrderBy(p => p.Key), host.Metrics.Snapshot().Calls.OrderBy(p => p.Key));
        view.Present("busy-chrome", true, "模板预览", false, false, true);
    }

    [AvaloniaFact]
    public async Task RealWorkbench_ColorInspectorLatestDraftAppliesOnceAndSavesWithoutRendering()
    {
        await using var fixture=await Fixture.Open(presets:new SidebarPresets());var window=fixture.Window;var host=fixture.Host;Assert.True(host.ColorEngine.Capability.IsAvailable);
        await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade);host.Controller.SetApplyScope(WMApplyScope.Current);var tools=Field<ColorGradeControls>(window,"colorControls");await Until(()=>tools.IsEffectivelyVisible);window.UpdateLayout();
        var history=host.Controller.State.History.Count;var url=host.Controller.State.PreviewUrl;var before=host.Metrics.Snapshot();
        var exposure=tools.GetVisualDescendants().OfType<NumericUpDown>().Single(n=>AutomationProperties.GetName(n)=="曝光");for(var i=1;i<=20;i++)exposure.Value=i/20m;
        await Until(()=>host.Controller.State.ColorGradeTool.Draft.Grade.Exposure==1&&host.Controller.State.Activity==WMWorkspaceActivity.PreviewReady&&host.Controller.State.PreviewUrl!=url);Assert.Equal(history,host.Controller.State.History.Count);
        var preview=host.Metrics.Snapshot();foreach(var stage in new[]{WMWorkspaceMetricStage.Decode,WMWorkspaceMetricStage.Replay,WMWorkspaceMetricStage.Encode})Assert.Equal(before.Calls.GetValueOrDefault(stage)+1,preview.Calls.GetValueOrDefault(stage));
        void Click(string name){var p=Center(Button(tools,name),window);window.MouseDown(p,MouseButton.Left);window.MouseUp(p,MouseButton.Left);}
        await Until(()=>Button(tools,"应用到当前照片").IsEnabled);Click("应用到当前照片");await Until(()=>!host.Controller.State.HasTransientEdits&&host.Controller.State.History.Count==history+1&&host.Controller.State.Activity==WMWorkspaceActivity.PreviewReady);Assert.Equal(preview.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));
        var nameBeforeSave=host.Controller.State.ColorGradeTool.Draft.Name;Click("保存调色风格");await Until(()=>host.Controller.State.ColorGradeTool.Presets.Count==1);var saved=Assert.Single(host.Controller.State.ColorGradeTool.Presets);Assert.Equal(nameBeforeSave,saved.Name);Assert.Equal(1,saved.Grade.Exposure);Assert.Equal(history+1,host.Controller.State.History.Count);Assert.Equal(preview.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));
        Click("重置人工调整");await Until(()=>host.Controller.State.ColorGradeTool.Draft.Grade.Exposure==0&&host.Controller.State.HasTransientEdits);Assert.Equal(history+1,host.Controller.State.History.Count);
        var cancel=tools.ContextMenu!.Items.OfType<MenuItem>().Single(m=>AutomationProperties.GetName(m)=="取消未应用调整");await Until(()=>cancel.IsEnabled);cancel.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await Until(()=>!host.Controller.State.HasTransientEdits);Assert.Equal(history+1,host.Controller.State.History.Count);
        var apply=Button(tools,"应用到当前照片");await host.Controller.SetModeAsync(WMWorkspaceMode.Template);await Until(()=>!tools.IsEffectivelyVisible);var settled=host.Metrics.Snapshot();apply.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));await Task.Delay(20);Assert.Equal(history+1,host.Controller.State.History.Count);Assert.Equal(settled.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_MultiInspectorSavesAndDiscardsDraftWithoutRenderingAndAppliesNativeMaster()
    {
        await using var fixture=await Fixture.Open();var window=fixture.Window;var host=fixture.Host;
        Assert.True(host.Capabilities.Probe(WMImagingFeature.StarTrail).IsAvailable);
        await host.Controller.SetModeAsync(WMWorkspaceMode.MultiFrame);var tools=Field<MultiFrameControls>(window,"multiFrameControls");await Until(()=>tools.IsEffectivelyVisible);window.UpdateLayout();
        void Click(Button button){var p=Center(button,window);window.MouseDown(p,MouseButton.Left);window.MouseUp(p,MouseButton.Left);}
        MenuItem Menu(string label)=>tools.ContextMenu!.Items.OfType<MenuItem>().Single(m=>AutomationProperties.GetName(m)==label);
        var metrics=host.Metrics.Snapshot();var history=host.Controller.State.History.Count;var preview=host.Controller.State.PreviewUrl;var decodes=Field<NativePreviewBitmapCache>(window,"previewPixels").DecodeCount;
        Click(Button(tools,"高级设置"));window.UpdateLayout();var sigma=tools.GetVisualDescendants().OfType<NumericUpDown>().Single(n=>AutomationProperties.GetName(n)=="Sigma Low");
        for(var i=0;i<20;i++)sigma.Value=1+i/10m;
        await Until(()=>Math.Abs(host.Controller.State.MultiFrameTool.Draft.Advanced!.SigmaLow-2.9)<.001);
        Assert.Equal(history,host.Controller.State.History.Count);Assert.Equal(preview,host.Controller.State.PreviewUrl);Assert.Equal(metrics.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));Assert.Equal(decodes,Field<NativePreviewBitmapCache>(window,"previewPixels").DecodeCount);
        await Until(()=>Menu("取消未保存配置").IsEnabled&&tools.IsEffectivelyEnabled);Menu("取消未保存配置").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await Until(()=>!host.Controller.State.HasTransientEdits);Assert.Equal(history,host.Controller.State.History.Count);Assert.Equal(preview,host.Controller.State.PreviewUrl);
        sigma.Value=2.4m;await Until(()=>host.Controller.State.HasTransientEdits&&Menu("保存素材角色与参数").IsEnabled&&tools.IsEffectivelyEnabled);Menu("保存素材角色与参数").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await Until(()=>!host.Controller.State.HasTransientEdits);Assert.Equal(history,host.Controller.State.History.Count);Assert.Equal(metrics.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));
        WMWorkspaceSession? savedSession=null;for(var i=0;i<100;i++){savedSession=(await host.Sessions.OpenAsync(host.Controller.State.SessionId!)).Session;if(savedSession?.MultiFrameConfiguration?.Advanced?.SigmaLow==2.4)break;await Task.Delay(10);}Assert.NotNull(savedSession?.MultiFrameConfiguration);Assert.Equal(2.4,savedSession.MultiFrameConfiguration.Advanced!.SigmaLow);
        var scroll=tools.GetVisualDescendants().OfType<ScrollViewer>().Single(s=>AutomationProperties.GetAutomationId(s)=="multi-scroll");scroll.Offset=default;window.UpdateLayout();
        foreach(var media in host.Controller.State.Media){Click(Button(tools,media.DisplayName+" Light"));await Until(()=>host.Controller.State.MultiFrameTool.Draft.Roles.GetValueOrDefault(media.Id)==WMFrameRole.Light);}
        await Until(()=>Button(tools,"预览合成").IsEnabled);scroll.ScrollToEnd();window.UpdateLayout();
        Click(Button(tools,"预览合成"));await Until(()=>!host.Controller.State.MultiFrameTool.IsBusy&&host.Controller.State.HasTransientEdits&&host.Controller.State.PreviewUrl!=preview);Assert.Equal(history,host.Controller.State.History.Count);
        await Until(() => Field<string?>(window, "displayedUrl") == host.Controller.State.PreviewUrl);
        using (var canvasPixels = new MemoryStream())
        {
            Field<global::Avalonia.Media.Imaging.Bitmap>(window, "displayed").Save(canvasPixels);
            using var shown = SKBitmap.Decode(canvasPixels.ToArray());
            using var expected = SKBitmap.Decode(Read(host));
            Assert.Equal(expected.GetPixel(expected.Width / 2, expected.Height / 2), shown.GetPixel(shown.Width / 2, shown.Height / 2));
        }
        scroll.ScrollToEnd();window.UpdateLayout();Click(Button(tools,"应用合成"));await Until(()=>!host.Controller.State.MultiFrameTool.IsBusy&&!host.Controller.State.HasTransientEdits&&host.Controller.State.Media.Any(m=>m.Artifact.HighPrecision is not null));
        Assert.Equal(history+1,host.Controller.State.History.Count);var artifact=host.Controller.State.Media.First(m=>m.Artifact.HighPrecision is not null).Artifact;Assert.True(File.Exists(artifact.HighPrecision!.FilePath));
        var manifest=JsonSerializer.Deserialize<WMMultiFrameManifest>(await File.ReadAllTextAsync(artifact.ProcessingManifestPath!))!;Assert.Equal(2,manifest.Frames.Count);Assert.True(manifest.StageDurationsMs["Decode"]>0);Assert.True(manifest.StageDurationsMs["Stack"]>0);
    }

    [AvaloniaFact]
    public async Task RealWorkbench_SelectPopupChangesAndSavesConfigurationWithoutPhotoWork()
    {
        await using var fixture=await Fixture.Open();var window=fixture.Window;var host=fixture.Host;
        await host.Controller.SetModeAsync(WMWorkspaceMode.MultiFrame);var tools=Field<MultiFrameControls>(window,"multiFrameControls");await Until(()=>tools.IsEffectivelyVisible);window.UpdateLayout();
        var history=host.Controller.State.History.Count;var metrics=host.Metrics.Snapshot();var preview=host.Controller.State.PreviewUrl;var decodes=Field<NativePreviewBitmapCache>(window,"previewPixels").DecodeCount;
        void Tap(Control c){var p=Center(c,window);window.MouseDown(p,MouseButton.Left);window.MouseUp(p,MouseButton.Left);global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
        Tap(Button(tools,"高级设置"));var scroll=tools.GetVisualDescendants().OfType<ScrollViewer>().Single(s=>AutomationProperties.GetAutomationId(s)=="multi-scroll");scroll.ScrollToEnd();window.UpdateLayout();
        var select=tools.GetVisualDescendants().OfType<NativeSelect>().Single(c=>AutomationProperties.GetName(c)=="多帧合成算法");
        var trigger=select.GetVisualDescendants().OfType<Button>().Single();Tap(trigger);Assert.True(select.IsDropDownOpen);
        var popup=select.GetVisualDescendants().OfType<global::Avalonia.Controls.Primitives.Popup>().Single();
        Tap(popup.Child!.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="变亮 Lighten"));
        await Until(()=>host.Controller.State.MultiFrameTool.Draft.Advanced!.Reduction==WMReductionMode.Lighten&&tools.IsEffectivelyEnabled);
        Assert.False(select.IsDropDownOpen);Assert.False(host.Controller.State.MultiFrameTool.Draft.Advanced!.AutomaticReduction);
        var save=tools.ContextMenu!.Items.OfType<MenuItem>().Single(m=>AutomationProperties.GetName(m)=="保存素材角色与参数");await Until(()=>save.IsEnabled);save.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await Until(()=>!host.Controller.State.HasTransientEdits);
        WMWorkspaceSession? saved=null;for(var i=0;i<100;i++){saved=(await host.Sessions.OpenAsync(host.Controller.State.SessionId!)).Session;if(saved?.MultiFrameConfiguration?.Advanced?.Reduction==WMReductionMode.Lighten)break;await Task.Delay(10);}
        Assert.Equal(WMReductionMode.Lighten,saved!.MultiFrameConfiguration!.Advanced!.Reduction);Assert.False(saved.MultiFrameConfiguration.Advanced.AutomaticReduction);
        Assert.Equal(history,host.Controller.State.History.Count);Assert.Equal(preview,host.Controller.State.PreviewUrl);Assert.Equal(metrics.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));Assert.Equal(decodes,Field<NativePreviewBitmapCache>(window,"previewPixels").DecodeCount);
    }

    [AvaloniaFact]
    public async Task RealWorkbench_QueuedStackApplyCannotStartAnotherApplyOrPreview()
    {
        await using var fixture = await Fixture.Open();
        var controller = fixture.Host.Controller;
        await controller.SetModeAsync(WMWorkspaceMode.MultiFrame);
        var tools = Field<MultiFrameControls>(fixture.Window, "multiFrameControls");
        var draft = controller.State.MultiFrameTool.Draft;
        await controller.UpdateMultiFrameDraftAsync(draft with
        {
            Roles = controller.State.Media.ToDictionary(media => media.Id, _ => (WMFrameRole?)WMFrameRole.Light)
        });
        await Until(() =>
        {
            fixture.Window.UpdateLayout();
            return tools.IsEffectivelyVisible
                && tools.GetVisualDescendants().OfType<Button>().Count(button => button.IsEffectivelyEnabled
                    && AutomationProperties.GetName(button) is "应用合成" or "预览合成") == 2;
        });
        var apply = Button(tools, "应用合成");
        var preview = Button(tools, "预览合成");
        var before = controller.State;
        var queue = Field<WMDurableCommandQueue>(controller, "durableCommands");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holding = queue.RunAsync(() => release.Task);
        try
        {
            apply.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            apply.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            preview.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            Assert.Equal(before.PreviewUrl, controller.State.PreviewUrl);
            Assert.False(controller.State.MultiFrameTool.IsBusy);
            Assert.Equal(before.HistoryCursor, controller.State.HistoryCursor);
            release.SetResult();
            await Until(() => Field<CancellationTokenSource?>(fixture.Window, "multiFrameCancellation") is null);
            await queue.DrainAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(before.HistoryCursor + 1, controller.State.HistoryCursor);
            Assert.Single(controller.State.Media, media => media.Artifact.HighPrecision is not null);
            Assert.Equal(WMWorkspaceJobStatus.Completed, controller.State.ActiveJob.Status);
            Assert.Null(controller.State.ErrorMessage);
        }
        finally
        {
            release.TrySetResult();
            await holding;
        }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_AppliedCanvasDragRetainsItsPointerAndNeverStartsComparison()
    {
        await using var fixture = await Fixture.Open(); var window = fixture.Window;
        var template = new WMCanvas { LayoutSchemaVersion = 2, CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary }, ImageProperties = new WMImage { Show = true } }; WMPosterAssetSlots.EnsurePrimary(template);
        template.Children.Add(new WMLine { ID = "LINE", Thickness = 2, Color = "#000000FF", Style = new WMStyle { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(10), Top = WMStyleLength.Percent(20), Width = WMStyleLength.Percent(40) } });
        await fixture.Host.Controller.PreviewTemplateAsync(new WMWorkspaceTemplateEdit(template.ID, Global.CanvasSerialize(template)), WMApplyScope.Current);
        var canvas = Field<TemplateCanvas>(window, "appliedCanvas"); await Until(() => canvas.IsEffectivelyVisible && canvas.CurrentFrame is not null); window.UpdateLayout();
        var layer = canvas.CurrentFrame!.Layers.Single(item => item.NodeId == "LINE"); var position = canvas.ViewTransform.Transform(new Point(layer.Bounds.X + layer.Bounds.Width / 2, layer.Bounds.Y + layer.Bounds.Height / 2));
        var from = canvas.TranslatePoint(position, window)!.Value; var events = new List<bool>(); Field<DesktopPreviewControls>(window, "previewPane").ComparisonRequested += events.Add;
        var editor = canvas.Editor!; var before = Global.CanvasSerialize(editor.Draft); window.MouseDown(from, MouseButton.Left); Assert.True(canvas.IsInteracting); window.MouseMove(from + new Vector(12, 8), RawInputModifiers.LeftMouseButton); window.MouseUp(from + new Vector(12, 8), MouseButton.Left);
        Assert.False(canvas.IsInteracting); Assert.Empty(events); Assert.False(fixture.Host.Controller.State.IsComparingOriginal); Assert.NotEqual(before, Global.CanvasSerialize(editor.Draft));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_ExifViewerUsesExistingMetadataAndNeverRendersOrDecodes()
    {
        await using var fixture = await Fixture.Open(); var window = fixture.Window;
        var preview = Assert.IsType<string>(fixture.Host.Controller.State.PreviewUrl);
        await Until(() => Field<string?>(window, "displayedUrl") == preview && Field<Bitmap?>(window, "displayed") is not null);
        var before = fixture.Host.Metrics.Snapshot(); var cache = Field<NativePreviewBitmapCache>(window, "previewPixels"); var decodes = cache.DecodeCount;
        Button(window, "查看 EXIF").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        await Until(() => window.OwnedWindows.OfType<PhotoMetadataWindow>().Any()); var dialog = window.OwnedWindows.OfType<PhotoMetadataWindow>().Single();
        Assert.All(dialog.GetVisualDescendants().OfType<TextBox>(), field => Assert.True(field.IsReadOnly));
        dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); await Until(() => !dialog.IsVisible); window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.Equal(decodes, cache.DecodeCount); Assert.Equal(before.Calls.OrderBy(pair => pair.Key), fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_MediaSelectionAndStackBadgesReuseCachedThumbnails()
    {
        await using var fixture = await Fixture.Open(); var window = fixture.Window; var host = fixture.Host;
        var ids = host.Controller.State.Media.Select(item => item.Id).ToArray();
        await host.Controller.SelectMediaAsync(ids[1]); await host.Controller.SelectMediaAsync(ids[0]);
        await Until(() => host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        var strip = Field<DesktopMediaStrip>(window, "mediaPane");
        await Until(() => strip.GetVisualDescendants().OfType<CheckBox>().Count() == 2); window.UpdateLayout();
        var thumbnails = Field<Dictionary<string, (string Url, Bitmap Bitmap)>>(window, "thumbnails");
        var cached = thumbnails.ToDictionary(pair => pair.Key, pair => pair.Value.Bitmap); var before = host.Metrics.Snapshot();
        var check = strip.GetVisualDescendants().OfType<CheckBox>().ElementAt(1); var point = Center(check, window);
        window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
        await Until(() => !host.Controller.State.Media[1].IsSelected); Assert.Equal(ids[0], host.Controller.State.CurrentMediaId);
        window.UpdateLayout();
        var image = strip.GetVisualDescendants().OfType<Button>().Where(button => button is not CheckBox).ElementAt(1); point = Center(image, window);
        window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left); await Until(() => host.Controller.State.CurrentMediaId == ids[1]);
        var roles = new Dictionary<string, WMFrameRole?> { [ids[0]] = WMFrameRole.Light, [ids[1]] = WMFrameRole.Dark };
        int Badges() => strip.GetVisualDescendants().OfType<Border>().Count(control => AutomationProperties.GetAutomationId(control) == "desktop-media-star" && control.IsVisible);
        await host.Controller.UpdateMultiFrameDraftAsync(host.Controller.State.MultiFrameTool.Draft with { Roles = roles }); await Until(() => Badges() == 2);
        roles[ids[1]] = null; await host.Controller.UpdateMultiFrameDraftAsync(host.Controller.State.MultiFrameTool.Draft with { Roles = roles }); await Until(() => Badges() == 1);
        await host.Controller.CommitMultiFrameDraftAsync();
        foreach(var pair in cached) Assert.Same(pair.Value, thumbnails[pair.Key].Bitmap);
        foreach(var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Scale, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }) Assert.Equal(before.Calls.GetValueOrDefault(stage), host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
        var rail = Field<DesktopFeatureRail>(window, "featureRail");
        window.Width = 1120; window.UpdateLayout(); await Until(() => rail.ModeButtons.Values.All(button => button.Width == 40)); window.UpdateLayout(); Assert.All(rail.ModeButtons.Values, button => Assert.Equal(40, button.Bounds.Width));
        window.Width = 1121; window.UpdateLayout(); await Until(() => rail.ModeButtons.Values.All(button => button.Width == 42)); window.UpdateLayout(); Assert.All(rail.ModeButtons.Values, button => Assert.Equal(42, button.Bounds.Width));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_SharedScopeSelectorSynchronizesWithoutRenderingOrHistoryChanges()
    {
        await using var fixture = await Fixture.Open();
        var window = fixture.Window;
        var host = fixture.Host;
        var scope = Field<NativeSelect>(window, "scope");
        Assert.Equal(new[] { "选中图片", "当前图片" }, scope.Items.Cast<object>().Select(item => item.ToString()));

        // PreviewReady precedes the dispatched update that decodes the bitmap for display.
        var preview = Assert.IsType<string>(host.Controller.State.PreviewUrl);
        await Until(() => Field<string?>(window, "displayedUrl") == preview && Field<Bitmap?>(window, "displayed") is not null);
        var before = host.Metrics.Snapshot();
        var history = host.Controller.State.History.Count;
        var cache = Field<NativePreviewBitmapCache>(window, "previewPixels");
        var decoded = cache.DecodeCount;

        scope.SelectedIndex = 1;
        await Until(() => host.Controller.State.ApplyScope == WMApplyScope.Current);
        host.Controller.SetApplyScope(WMApplyScope.Selected);
        await Until(() => scope.SelectedIndex == 0);
        scope.SelectedIndex = 1;
        await Until(() => host.Controller.State.ApplyScope == WMApplyScope.Current);
        await Task.Delay(100);
        window.UpdateLayout();

        Assert.Equal(preview, host.Controller.State.PreviewUrl);
        Assert.Equal(history, host.Controller.State.History.Count);
        Assert.Equal(decoded, cache.DecodeCount);
        Assert.Equal(before.Calls.OrderBy(pair => pair.Key), host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_ColorSidebarResetsAppliesPresetsAndSharesTheReferenceBitmap()
    {
        await using var fixture = await Fixture.Open(new SidebarPresets()); var window = fixture.Window; var host = fixture.Host;
        Assert.True(host.ColorEngine.Capability.IsAvailable, host.ColorEngine.Capability.Error);
        Button(window, "工作模式 调色").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        var pane = Field<DesktopModeSidebar>(window, "modeSidebar"); await Until(() => host.Controller.State.Mode == WMWorkspaceMode.ColorGrade && pane.IsEffectivelyVisible);
        var history = host.Controller.State.History.Count; var initial = host.Controller.State.PreviewUrl;
        await host.Controller.UpdateColorDraftAsync(new WMColorRecipe { Name = "侧栏风格", Grade = new WMColorGradeSettings { Exposure = .6f } });
        await Until(() => host.Controller.State.PreviewUrl != initial && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        await host.Controller.SaveColorPresetAsync("侧栏风格");
        await Until(() => pane.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "应用调色风格 侧栏风格"));
        var changed = host.Controller.State.PreviewUrl; window.UpdateLayout();
        void Click(Button button) { var point = Center(button, window); window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left); }
        Click(Button(pane, "新建空白调色")); await Until(() => host.Controller.State.ColorGradeTool.Draft.Name == "桌面调整" && host.Controller.State.PreviewUrl != changed && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        Assert.Equal(0, host.Controller.State.ColorGradeTool.Draft.Grade.Exposure); Assert.Equal(history, host.Controller.State.History.Count);
        window.UpdateLayout(); Click(Button(pane, "应用调色风格 侧栏风格"));
        await Until(() => host.Controller.State.History.Count == history + 1 && !host.Controller.State.HasTransientEdits && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        Assert.Equal(.6f, host.Controller.State.ColorGradeTool.Draft.Grade.Exposure);
        var path = Path.Combine(fixture.Root, "source-1.png"); await using var source = new WMPhotoImportSource("reference.png", _ => Task.FromResult<Stream>(File.OpenRead(path)));
        await host.Controller.ImportColorReferenceAsync(source);
        await Until(() => Field<Bitmap?>(window, "referenceBitmap") is { } current && pane.GetVisualDescendants().OfType<Image>().Any(image => ReferenceEquals(image.Source, current)));
        var reference = Field<Bitmap>(window, "referenceBitmap");
        Assert.Equal(2, window.GetVisualDescendants().OfType<Image>().Count(image => ReferenceEquals(image.Source, reference)));
        var before = host.Metrics.Snapshot(); var decodes = Field<NativePreviewBitmapCache>(window, "previewPixels").DecodeCount;
        for(var i=0;i<10;i++) host.Controller.SetApplyScope(i % 2 == 0 ? WMApplyScope.Selected : WMApplyScope.Current);
        await Task.Delay(150); window.UpdateLayout();
        Assert.Same(reference, Field<Bitmap>(window, "referenceBitmap")); Assert.Equal(decodes, Field<NativePreviewBitmapCache>(window, "previewPixels").DecodeCount);
        Assert.Equal(before.Calls.OrderBy(pair => pair.Key), host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_ColorPresetNameSurvivesRefreshAndDelayedSaveDoesNotSelectAnOldDraft()
    {
        var library = new SidebarPresets
        {
            SaveEntered = new TaskCompletionSource<WMColorRecipe>(TaskCreationOptions.RunContinuationsAsynchronously),
            SaveRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        await using var fixture = await Fixture.Open(library);
        var window = fixture.Window;
        var host = fixture.Host;
        await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade);
        var inspector = Field<ColorGradeControls>(window, "colorControls");
        await Until(() => inspector.IsEffectivelyVisible);
        var first = new WMColorRecipe { Name = "桌面调整", Grade = new WMColorGradeSettings { Exposure = .5f } };
        await host.Controller.UpdateColorDraftAsync(first);
        await Until(() => host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        var field = Field<TextBox>(inspector, "presetName");
        await Until(() => field.Text == "桌面调整");
        field.Text = "  窗边暖色  ";
        host.Controller.SetApplyScope(WMApplyScope.Selected);
        host.Controller.SetApplyScope(WMApplyScope.Current);
        await Until(() => inspector.GetVisualDescendants().OfType<Button>().Any(button =>
            button.IsEnabled && AutomationProperties.GetName(button) == "应用到当前照片"));
        Assert.Equal("  窗边暖色  ", field.Text);

        var save = Button(inspector, "保存调色风格");
        field.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        try
        {
            var draft = await library.SaveEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("窗边暖色", draft.Name);
            Assert.Equal(.5f, draft.Grade.Exposure);
            Assert.False(save.IsEnabled);
            save.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            var replacement = new WMColorRecipe { Name = "桌面调整" };
            await host.Controller.UpdateColorDraftAsync(replacement);
            await Until(() => host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
            await Until(() => field.Text == replacement.Name);
            var url = host.Controller.State.PreviewUrl;
            var calls = host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).ToArray();
            library.SaveRelease.SetResult();
            await Until(() => save.IsEnabled && host.Controller.State.ColorGradeTool.Presets.Count == 1);
            Assert.Equal(1, library.SaveCalls);
            Assert.Equal(first.Id, Assert.Single(host.Controller.State.ColorGradeTool.Presets).Id);
            Assert.Equal(replacement.Id, host.Controller.State.ColorGradeTool.Draft.Id);
            Assert.Null(host.Controller.State.ColorGradeTool.SelectedPresetId);
            Assert.Equal("桌面调整", field.Text);
            Assert.Equal(url, host.Controller.State.PreviewUrl);
            Assert.Equal(calls, host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
        }
        finally { library.SaveRelease.TrySetResult(); }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_ColorPresetSelectionFollowsReopenResetAndDeleteWithoutRegeneratingThePreview()
    {
        var library = new SidebarPresets();
        var target = new WMColorRecipe { Name = "实际风格", Grade = new WMColorGradeSettings { Exposure = .6f } };
        var other = new WMColorRecipe { Name = "另一风格" };
        await library.SaveAsync(target, null);
        await library.SaveAsync(other, null);
        await using var fixture = await Fixture.Open(library);
        var window = fixture.Window;
        var host = fixture.Host;
        await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade);
        await host.Controller.ApplyColorPresetAsync(target.Id);
        Assert.Equal(target.Id, host.Controller.State.ColorGradeTool.SelectedPresetId);
        var sessionId = host.Controller.State.SessionId!;
        Assert.True(await host.OpenAsync(sessionId));
        Assert.Equal(target.Id, host.Controller.State.ColorGradeTool.SelectedPresetId);
        await host.Controller.UpdateColorDraftAsync(new WMColorRecipe { Name = "桌面调整" });
        Assert.Null(host.Controller.State.ColorGradeTool.SelectedPresetId);
        await host.Controller.DiscardTransientEditsAsync();
        Assert.Equal(target.Id, host.Controller.State.ColorGradeTool.SelectedPresetId);

        var inspector = Field<ColorGradeControls>(window, "colorControls");
        var delete = inspector.ContextMenu!.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == "删除所选风格");
        await Until(() => inspector.IsEffectivelyVisible && delete.IsEnabled && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        var preview = host.Controller.State.PreviewUrl;
        var history = host.Controller.State.History.Count;
        var metrics = host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).ToArray();
        await host.Controller.DeleteColorPresetAsync(other.Id);
        Assert.Equal(target.Id, host.Controller.State.ColorGradeTool.SelectedPresetId);
        try
        {
            delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(() => Modal() is { IsOpen: true });
            var warning = Modal()!;
            window.UpdateLayout();
            Assert.Empty(window.OwnedWindows);
            Assert.Contains(warning.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "确定删除“实际风格”？");
            Assert.Equal(Color.Parse("#FB8C00"), Assert.IsAssignableFrom<ISolidColorBrush>(Button(warning, "确定").Background).Color);
            Button(warning, "取消").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            await Until(() => Modal() is null && delete.IsEnabled);
            Assert.Equal(target.Id, host.Controller.State.ColorGradeTool.SelectedPresetId);
            Assert.Single(library.Load());

            delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(() => Modal() is { IsOpen: true });
            window.UpdateLayout();
            Button(Modal()!, "确定").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            await Until(() => Modal() is null && host.Controller.State.ColorGradeTool.Presets.Count == 0);
            Assert.Null(host.Controller.State.ColorGradeTool.SelectedPresetId);
            Assert.Equal(.6f, host.Controller.State.ColorGradeTool.Draft.Grade.Exposure);
            Assert.Equal(preview, host.Controller.State.PreviewUrl);
            Assert.Equal(history, host.Controller.State.History.Count);
            Assert.Equal(metrics, host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
            Assert.Empty(library.Load());
        }
        finally { Modal()?.RequestClose(); }

        DesktopModalDialog<bool>? Modal() => window.GetVisualDescendants().OfType<DesktopModalDialog<bool>>()
            .SingleOrDefault(control => AutomationProperties.GetAutomationId(control) == "desktop-confirm-overlay");
    }

    [AvaloniaFact]
    public async Task RealWorkbench_TemplateSidebarMarketAndLibraryReturnPreserveSessionAndPreview_AndApplyOnce()
    {
        var market = new SidebarMarket(); await using var fixture = await Fixture.Open(marketplace: market);
        var window = fixture.Window; var host = fixture.Host; var sidebar = Field<TemplateLibraryControls>(window, "templateSidebar");
        var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
        var canvas = new WMCanvas { ID = "SIDEBAR-APPLY", Name = "侧栏应用", LayoutSchemaVersion = 2, Path = Path.Combine(fixture.Root, "source-0.png"), BackgroundColor = "#FFFFFFFF", ImageProperties = new() { Show = true }, CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary } }; WMPosterAssetSlots.EnsurePrimary(canvas);
        await library.Store.SaveAsync(canvas, library.TemplatesRoot); await library.Library.RefreshChangedAsync(); await library.Library.EnsurePreviewAsync(canvas.ID);
        await Until(() => sidebar.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "应用模板 侧栏应用")); window.UpdateLayout();
        await Until(() => sidebar.GetVisualDescendants().OfType<Image>().Count() == 1);
        var session = host.Controller.State.SessionId; var generation = host.Controller.State.SessionGeneration; var preview = host.Controller.State.PreviewUrl; var history = host.Controller.State.History.Count; var metrics = host.Metrics.Snapshot();
        var bitmap = sidebar.GetVisualDescendants().OfType<Image>().Single().Source; var libraryMetrics = library.Metrics.Snapshot(); var cached = Field<Dictionary<string, Bitmap>>(window, "templateBitmaps").ToDictionary(pair=>pair.Key,pair=>pair.Value);
        void Click(Button button) { var point = Center(button, window); window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left); }
        Click(Button(sidebar, "模板市场")); await Until(() => Field<TemplateMarketControls>(window, "marketPage").IsEffectivelyVisible && market.Searches == 1);
        window.UpdateLayout(); Click(window.GetVisualDescendants().OfType<Button>().Single(button=>button.IsEffectivelyVisible && AutomationProperties.GetName(button)=="返回工作台")); await Until(() => sidebar.IsEffectivelyVisible); window.UpdateLayout();
        Click(Button(sidebar, "我的模板")); await Until(() => Field<TemplateLibraryControls>(window, "templatePage").IsEffectivelyVisible);
        window.UpdateLayout(); Click(window.GetVisualDescendants().OfType<Button>().Single(button=>button.IsEffectivelyVisible && AutomationProperties.GetName(button)=="返回工作台")); await Until(() => sidebar.IsEffectivelyVisible); window.UpdateLayout();
        Assert.Equal(session, host.Controller.State.SessionId); Assert.Equal(generation, host.Controller.State.SessionGeneration); Assert.Equal(preview, host.Controller.State.PreviewUrl); Assert.Equal(history, host.Controller.State.History.Count);
        Assert.Same(bitmap, sidebar.GetVisualDescendants().OfType<Image>().Single().Source); Assert.Equal(metrics.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));
        Assert.Equal(libraryMetrics.Calls.OrderBy(p=>p.Key),library.Metrics.Snapshot().Calls.OrderBy(p=>p.Key)); Assert.Equal(cached.Count,Field<Dictionary<string, Bitmap>>(window,"templateBitmaps").Count); foreach(var pair in cached) Assert.Same(pair.Value,Field<Dictionary<string, Bitmap>>(window,"templateBitmaps")[pair.Key]);
        Click(Button(sidebar, "应用模板 侧栏应用")); await Until(() => host.Controller.State.TemplateId == canvas.ID && host.Controller.State.HasTransientEdits && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        var afterPreview = host.Metrics.Snapshot(); await host.Controller.CommitTemplateAsync(host.Controller.State.TemplateEdit!, WMApplyScope.Selected);
        Assert.Equal(history + 1, host.Controller.State.History.Count); Assert.Equal(afterPreview.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_PosterCardAppliesToTheCurrentPhotoWithoutAddingMedia()
    {
        await using var fixture = await Fixture.Open();
        var window = fixture.Window;
        var host = fixture.Host;
        var controller = host.Controller;
        var media = controller.State.Media.ToArray();
        await controller.SelectMediaAsync(media[1].Id);
        if (controller.State.CurrentMedia!.IsSelected)
            await controller.ToggleMediaSelectionAsync(media[1].Id);
        controller.SetApplyScope(WMApplyScope.Selected);

        var canvas = new WMCanvas
        {
            Name = "无主图侧栏模板",
            LayoutSchemaVersion = 2,
            BackgroundColor = "#FFFFFFFF",
            ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 240, ReferenceHeight = 240 }
        };
        canvas.Children.Add(new WMLine
        {
            PNode = new(0, "0"),
            Thickness = 120,
            Style = new()
            {
                Position = WMPosition.Absolute,
                Top = WMStyleLength.Percent(25),
                Left = WMStyleLength.Percent(20),
                Width = WMStyleLength.Percent(60)
            }
        });
        var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
        await library.Store.SaveAsync(canvas, library.TemplatesRoot);
        await library.Library.RefreshChangedAsync();
        var sidebar = Field<TemplateLibraryControls>(window, "templateSidebar");
        await Until(() => sidebar.GetVisualDescendants().OfType<Button>()
            .Any(button => AutomationProperties.GetName(button) == "应用模板 无主图侧栏模板"));
        window.UpdateLayout();
        var applyCard = Button(sidebar, "应用模板 无主图侧栏模板");
        var historyCount = controller.State.History.Count;

        Click(applyCard);
        await Until(() => controller.State.HasTransientEdits && controller.State.TemplateId == canvas.ID
            && controller.State.TemplateLayout is not null && controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        AssertCurrentPhoto();
        Assert.Equal(historyCount, controller.State.History.Count);
        Assert.False(Field<bool>(window, "showingExport"));
        using (var preview = SKBitmap.Decode(Read(host)))
            AssertPhotoAndLine(preview);

        var footer = Field<DesktopAppliedTemplateFooter>(window, "appliedFooter");
        var commit = Button(footer, "应用模板");
        await Until(() => commit.IsEffectivelyVisible && commit.IsEnabled);
        window.UpdateLayout();
        Click(commit);
        await Until(() => !controller.State.HasTransientEdits && controller.State.History.Count == historyCount + 1);
        AssertCurrentPhoto();

        var result = Assert.Single((await controller.ExportAsync(new WMExportRequest(
            [media[1].Id], WMExportFormat.Jpeg8, null, 100, WMExportDestinationKind.SystemPicker)
            { DestinationDirectory = Path.Combine(fixture.Root, "output") })).Items);
        Assert.Equal(WMExportItemStatus.Succeeded, result.Status);
        using (var export = SKBitmap.Decode(result.RenderedPath))
        {
            Assert.Equal((240, 240), (export.Width, export.Height));
            AssertPhotoAndLine(export);
        }

        var stored = Global.ReadConfig(await File.ReadAllTextAsync(library.ConfigPath(canvas.ID)));
        Assert.False(stored.HasPrimaryImage);
        await controller.SelectMediaAsync(media[0].Id);
        Assert.Null(controller.State.TemplateId);

        void Click(Button button)
        {
            var point = Center(button, window);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
        }

        void AssertCurrentPhoto()
        {
            Assert.Equal(media.Select(item => item.Id), controller.State.Media.Select(item => item.Id));
            Assert.Equal(media[1].Id, controller.State.CurrentMediaId);
            Assert.False(controller.State.CurrentMedia!.IsSelected);
            Assert.Equal(WMApplyScope.Current, controller.State.ApplyScope);
        }

        static void AssertPhotoAndLine(SKBitmap bitmap)
        {
            var center = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
            Assert.True(center.Blue > 140 && center.Red < 100);
            Assert.Contains(Enumerable.Range(bitmap.Height / 4, Math.Max(1, bitmap.Height / 40)),
                y => bitmap.GetPixel(bitmap.Width / 2, y).Blue < 50);
        }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_TemplateCardsFollowTheCurrentPhotoAndCancelWithoutRefreshingTheirImages()
    {
        await using var fixture = await Fixture.Open();
        var window = fixture.Window;
        var host = fixture.Host;
        var sidebar = Field<TemplateLibraryControls>(window, "templateSidebar");
        var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
        var overview = Field<DesktopTemplateOverview>(window, "normalSettings");
        var media = host.Controller.State.Media.ToArray();
        var first = Document("SIDEBAR-FIRST", "第一套模板");
        var second = Document("SIDEBAR-SECOND", "第二套模板");
        await library.Store.SaveAsync(first, library.TemplatesRoot);
        await library.Store.SaveAsync(second, library.TemplatesRoot);
        await library.Library.RefreshChangedAsync();
        await library.Library.EnsurePreviewAsync(first.ID);
        await library.Library.EnsurePreviewAsync(second.ID);
        await Until(() => sidebar.GetVisualDescendants().OfType<Image>().Count() == 2);
        window.UpdateLayout();

        var firstButton = Button(sidebar, "应用模板 第一套模板");
        var secondButton = Button(sidebar, "应用模板 第二套模板");
        var firstCard = Card(firstButton);
        var secondCard = Card(secondButton);
        var images = sidebar.GetVisualDescendants().OfType<Image>().ToArray();
        var libraryMetrics = library.Metrics.Snapshot();
        host.Controller.SetApplyScope(WMApplyScope.Current);
        await host.Controller.SelectMediaAsync(media[0].Id);

        Click(firstButton);
        await Until(() => host.Controller.State.TemplateId == first.ID
            && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady && Active(firstCard));
        Assert.True(Active(firstCard));
        var pendingHistory = host.Controller.State.History.Count;
        Click(Button(window, "取消预览"));
        await Until(() => !host.Controller.State.HasTransientEdits && overview.IsEffectivelyVisible && !Active(firstCard));
        Assert.Null(host.Controller.State.TemplateId);
        Assert.False(Active(firstCard));
        Assert.Equal(pendingHistory, host.Controller.State.History.Count);
        Assert.Contains(overview.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == "未选择模板");

        Click(firstButton);
        await Until(() => host.Controller.State.TemplateId == first.ID && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        await host.Controller.CommitTemplateAsync(host.Controller.State.TemplateEdit!, WMApplyScope.Current);
        Assert.True(Active(firstCard));
        await host.Controller.SelectMediaAsync(media[1].Id);
        await Until(() => host.Controller.State.CurrentMediaId == media[1].Id && !Active(firstCard));
        Assert.Null(host.Controller.State.TemplateId);

        // A preview may arrive through the controller instead of a sidebar click.
        await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(second), WMApplyScope.Current);
        await Until(() => Active(secondCard));
        Assert.False(Active(firstCard));
        await host.Controller.SelectMediaAsync(media[0].Id);
        await Until(() => Active(firstCard) && !Active(secondCard));
        Assert.Equal(first.ID, host.Controller.State.TemplateId);
        Assert.Same(firstButton, Button(sidebar, "应用模板 第一套模板"));
        Assert.Same(secondButton, Button(sidebar, "应用模板 第二套模板"));
        Assert.Equal(images, sidebar.GetVisualDescendants().OfType<Image>().ToArray());
        Assert.Equal(libraryMetrics.Calls.OrderBy(pair => pair.Key), library.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));

        WMCanvas Document(string id, string name)
        {
            var canvas = new WMCanvas
            {
                ID = id, Name = name, LayoutSchemaVersion = 2, Path = Path.Combine(fixture.Root, "source-0.png"),
                BackgroundColor = "#FFFFFFFF", ImageProperties = new() { Show = true }, CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary }
            };
            WMPosterAssetSlots.EnsurePrimary(canvas);
            return canvas;
        }
        static Border Card(Control button) => button.GetVisualAncestors().OfType<Border>()
            .First(border => AutomationProperties.GetAutomationId(border) == "template-sidebar-card");
        static bool Active(Border card) => card.BorderBrush?.ToString() == "#ff3b82f6";
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    }

    [AvaloniaTheory]
    [InlineData("switch")]
    [InlineData("remove-current")]
    [InlineData("remove-other")]
    [InlineData("import")]
    public async Task RealWorkbench_MediaChangesRestoreTheCurrentPhotosCommittedSettings(string action)
    {
        await using var fixture = await Fixture.Open();
        var window = fixture.Window;
        var host = fixture.Host;
        var controller = host.Controller;
        var media = controller.State.Media.ToArray();
        var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
        var applied = Field<WMNativeAppliedTemplateSession>(window, "appliedSession");
        var canvasA = Document("PHOTO-SETTINGS-1", "第一张模板", 320);
        var canvasB = Document("PHOTO-SETTINGS-2", "第二张模板", 360);
        await library.Store.SaveAsync(canvasA, library.TemplatesRoot);
        await library.Store.SaveAsync(canvasB, library.TemplatesRoot);
        await library.Library.RefreshChangedAsync();
        controller.SetApplyScope(WMApplyScope.Current);
        await CommitSettings(0, canvasA, .72, .25f);
        var first = controller.State;
        var firstPixels = Read(host);
        await CommitSettings(1, canvasB, .85, -.25f);
        var second = controller.State;
        var secondPixels = Read(host);

        await controller.SelectMediaAsync(media[0].Id);
        await controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(Document(canvasA.ID, "第一张临时预览", 260)), WMApplyScope.Current);
        await Until(() => applied.Editor?.Draft.Name == "第一张临时预览");
        var snapshot = controller.State;
        var metrics = PhotoStages();
        var changesPhoto = action is "switch" or "remove-current";
        var expected = changesPhoto ? second : first;
        var expectedPixels = changesPhoto ? secondPixels : firstPixels;
        var expectedCount = action == "import" ? 3 : action == "switch" ? 2 : 1;
        var transition = new TaskCompletionSource<WMWorkspaceState>(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.Changed += Observe;
        try
        {
            switch (action)
            {
                case "switch":
                    var strip = Field<DesktopMediaStrip>(window, "mediaPane");
                    Button(strip, media[1].DisplayName).RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
                    break;
                case "import":
                    var path = Path.Combine(fixture.Root, "source-0.png");
                    await controller.ImportMediaAsync([new WMPhotoImportSource("third.png", _ => Task.FromResult<Stream>(File.OpenRead(path)))]);
                    break;
                default:
                    await controller.RemoveMediaAsync([action == "remove-current" ? media[0].Id : media[1].Id]);
                    break;
            }

            var firstPublication = await transition.Task.WaitAsync(TimeSpan.FromSeconds(15));
            AssertSettings(firstPublication);
            Assert.Equal(WMWorkspaceActivity.Previewing, firstPublication.Activity);
            Assert.Null(firstPublication.TemplateLayout);
            var overview = Field<DesktopTemplateOverview>(window, "normalSettings");
            var title = overview.GetVisualDescendants().OfType<TextBlock>().Single(control => AutomationProperties.GetAutomationId(control) == "template-overview-title");
            var name = changesPhoto ? canvasB.Name : canvasA.Name;
            await Until(() => controller.State.Activity == WMWorkspaceActivity.PreviewReady && applied.Editor is null
                && title.IsEffectivelyVisible && title.Text == name && Field<string?>(window, "displayedUrl") == controller.State.PreviewUrl);
            AssertSettings(controller.State);
            Assert.Equal(expectedPixels, Read(host));
            Assert.Equal(snapshot.HistoryCursor + (action == "switch" ? 0 : 1), controller.State.HistoryCursor);
            var after = PhotoStages();
            var imports = action == "import" ? 1 : 0;
            Assert.Equal((metrics.Decode + imports, metrics.Replay, metrics.Encode + imports), after);
        }
        finally { controller.Changed -= Observe; }

        void Observe(WMWorkspaceState state)
        {
            if (state.CurrentMediaId == expected.CurrentMediaId && state.Media.Count == expectedCount) transition.TrySetResult(state);
        }

        void AssertSettings(WMWorkspaceState state)
        {
            Assert.False(state.HasTransientEdits);
            Assert.Null(state.TransientEditMode);
            Assert.Equal(expected.TemplateId, state.TemplateId);
            Assert.Equal(expected.TemplateEdit, state.TemplateEdit);
            Assert.Equal(expected.CropTool.Committed, state.CropTool.Committed);
            Assert.Equal(expected.ColorRecipe!.Grade.Exposure, state.ColorGradeTool.Draft.Grade.Exposure);
            Assert.Equal(expected.ColorRecipe.Grade.Exposure, state.ColorRecipe!.Grade.Exposure);
        }

        async Task CommitSettings(int index, WMCanvas document, double width, float exposure)
        {
            await controller.SelectMediaAsync(media[index].Id);
            await controller.BeginCropEditAsync();
            await controller.UpdateCropDraftAsync(WMCropSettings.Identity with { VisibleWidth = width, VisibleHeight = .8, AspectPreset = WMCropAspectPreset.Free });
            await controller.CommitCropDraftAsync();
            var recipe = new WMColorRecipe { Name = document.Name };
            recipe.Grade.Exposure = exposure;
            await controller.UpdateColorGradeAsync(recipe, createHistoryEntry: true, WMApplyScope.Current);
            await controller.CommitTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(document), WMApplyScope.Current);
        }

        WMCanvas Document(string id, string name, int width)
        {
            var document = new WMCanvas
            {
                ID = id, Name = name, LayoutSchemaVersion = 2, Path = Path.Combine(fixture.Root, "source-0.png"),
                ImageProperties = new() { Show = true }, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = width, ReferenceHeight = 200 }
            };
            WMPosterAssetSlots.EnsurePrimary(document);
            return document;
        }

        (long Decode, long Replay, long Encode) PhotoStages()
        {
            var calls = host.Metrics.Snapshot().Calls;
            return (calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode), calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay), calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));
        }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_MultiSidebarDeselectsDarkAndShowsNewMediaWithoutRedecodingThumbnails()
    {
        await using var fixture = await Fixture.Open(); var window = fixture.Window; var host = fixture.Host; var ids = host.Controller.State.Media.Select(item => item.Id).ToArray();
        await host.Controller.SetModeAsync(WMWorkspaceMode.MultiFrame); var pane = Field<DesktopModeSidebar>(window, "modeSidebar");
        await Until(() => pane.IsEffectivelyVisible && pane.GetVisualDescendants().OfType<Button>().Count(button => AutomationProperties.GetAutomationId(button) == "sidebar-frame") == 2);
        var roles = new Dictionary<string, WMFrameRole?> { [ids[0]] = WMFrameRole.Light, [ids[1]] = WMFrameRole.Dark };
        await host.Controller.UpdateMultiFrameDraftAsync(host.Controller.State.MultiFrameTool.Draft with { Roles = roles });
        await Until(() => pane.GetVisualDescendants().OfType<Border>().Count(control => AutomationProperties.GetAutomationId(control) == "sidebar-frame-order" && control.IsVisible) == 2); window.UpdateLayout();
        var before = host.Metrics.Snapshot(); var history = host.Controller.State.History.Count; var cached = Field<Dictionary<string, (string Url, Bitmap Bitmap)>>(window, "thumbnails").ToDictionary(pair => pair.Key, pair => pair.Value.Bitmap);
        var button = Button(pane, "合成帧 source-1.png"); var point = Center(button, window); window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
        await Until(() => host.Controller.State.MultiFrameTool.Draft.Roles.GetValueOrDefault(ids[1]) is null);
        Assert.Equal(WMFrameRole.Light, host.Controller.State.MultiFrameTool.Draft.Roles[ids[0]]); Assert.Equal(history, host.Controller.State.History.Count);
        await host.Controller.CommitMultiFrameDraftAsync();
        Assert.Equal(before.Calls.OrderBy(pair => pair.Key), host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
        foreach(var pair in cached) { Assert.Same(pair.Value, Field<Dictionary<string, (string Url, Bitmap Bitmap)>>(window, "thumbnails")[pair.Key].Bitmap); Assert.Contains(pane.GetVisualDescendants().OfType<Image>(), image => ReferenceEquals(image.Source, pair.Value)); }
        var path = Path.Combine(fixture.Root, "source-0.png"); await using var source = new WMPhotoImportSource("added-frame.png", _ => Task.FromResult<Stream>(File.OpenRead(path))); await host.Controller.ImportMediaAsync([source]);
        await Until(() => pane.GetVisualDescendants().OfType<Button>().Count(control => AutomationProperties.GetAutomationId(control) == "sidebar-frame") == 3);
    }

    [AvaloniaFact]
    public void ExifViewer_CopiesItsSnapshotPreservesValuesAndOffersAUsefulEmptyState()
    {
        var values = new Dictionary<string, string> { ["Z"] = "line 1\nline 2", ["A"] = "相机 · 50mm" };
        var media = new WMWorkspaceMedia { Id = "fixture", DisplayName = "fixture.jpg", OriginalReference = "missing-do-not-read.jpg", Artifact = new WMImageArtifact { Id = "fixture", FilePath = "missing-do-not-read.jpg", Exif = values } };
        var window = new PhotoMetadataWindow(media); values["A"] = "changed"; window.Show(); window.UpdateLayout();
        try { var fields = window.GetVisualDescendants().OfType<TextBox>().ToArray(); Assert.Equal(new[] { "A", "Z" }, fields.Select(AutomationProperties.GetName)); Assert.Equal("相机 · 50mm", fields[0].Text); Assert.Equal("line 1\nline 2", fields[1].Text); }
        finally { window.Close(); }
        var empty = new PhotoMetadataWindow(media with { Artifact = media.Artifact with { Exif = new Dictionary<string, string>() } }); empty.Show();
        try { Assert.Contains(empty.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "这张照片没有可用的 EXIF 信息"); } finally { empty.Close(); }
    }

    private static Button Button(Control root, string name) => root.GetVisualDescendants().OfType<Button>().Single(control => AutomationProperties.GetName(control) == name);
    private static Point Center(Control control, Control root) => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), root)!.Value;
    private static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
    private static byte[] Read(WMNativeWorkspaceHost host) { using var stream = host.Surfaces.OpenRead(host.Controller.State.PreviewUrl!); using var buffer = new MemoryStream(); stream!.CopyTo(buffer); return buffer.ToArray(); }
    private static global::Avalonia.Media.Imaging.Bitmap Bitmap() { using var bitmap = new SKBitmap(240, 160); bitmap.Erase(SKColors.Coral); using var bytes = bitmap.Encode(SKEncodedImageFormat.Png, 100); using var stream = new MemoryStream(bytes.ToArray()); return new global::Avalonia.Media.Imaging.Bitmap(stream); }
    private static async Task Until(Func<bool> condition) { var deadline = DateTime.UtcNow.AddSeconds(15); while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10); Assert.True(condition()); }
    private static string Repository() { for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent) if (File.Exists(Path.Combine(dir.FullName, "Watermark.Avalonia.slnx"))) return dir.FullName; throw new DirectoryNotFoundException(); }
    private sealed class Fixture : IAsyncDisposable
    {
        public string Root = Path.Combine(Path.GetTempPath(), "watermark-desktop-preview", Guid.NewGuid().ToString("N"));
        public PhotoWorkspaceWindow Window = null!; public WMNativeWorkspaceHost Host = null!;
        public static async Task<Fixture> Open(IWMColorPresetLibrary? presets = null, IWMTemplateMarketplaceService? marketplace = null,Func<string,bool,IWMPhotoPicker>? photoPickerFactory=null, WMCanvas? emptyWorkspaceTemplate = null)
        {
            var fixture = new Fixture(); fixture.Window = new PhotoWorkspaceWindow(getTemplate: emptyWorkspaceTemplate is null ? null : () => emptyWorkspaceTemplate, workingRoot: fixture.Root, libraryRoot: emptyWorkspaceTemplate is null ? null : Path.Combine(fixture.Root, "templates"), accounts: new Accounts(), colorPresetLibrary: presets, marketplace: marketplace,photoPickerFactory:photoPickerFactory); fixture.Window.Show();
            await Until(() => Field<bool>(fixture.Window, "initialized")); fixture.Host = Field<WMNativeWorkspaceHost>(fixture.Window, "host");
            if (emptyWorkspaceTemplate is not null) { fixture.Window.UpdateLayout(); return fixture; }
            var sources = new List<IWMPhotoImportSource>();
            for (var i = 0; i < 2; i++) { var path = Path.Combine(fixture.Root, $"source-{i}.png"); using var bitmap = new SKBitmap(240, 160); bitmap.Erase(i == 0 ? SKColors.Coral : SKColors.RoyalBlue); using var bytes = bitmap.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, bytes.ToArray()); sources.Add(new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path)))); }
            await fixture.Host.Controller.ImportMediaAsync(sources); await Until(() => fixture.Host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady); fixture.Window.UpdateLayout(); await Task.Delay(20); return fixture;
        }
        public async ValueTask DisposeAsync() { foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close(); Window.Close(); await Until(() => !Window.IsVisible); if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }
    private sealed class SidebarPresets : IWMColorPresetLibrary
    {
        private readonly List<WMColorRecipe> items = [];
        public TaskCompletionSource<WMColorRecipe>? SaveEntered { get; init; }
        public TaskCompletionSource? SaveRelease { get; init; }
        public int SaveCalls { get; private set; }
        public IReadOnlyList<WMColorRecipe> Load() => items.Select(item => WMColorRecipeSnapshot.Copy(item)!).ToArray();
        public async Task SaveAsync(WMColorRecipe recipe, string? referenceImagePath, CancellationToken token = default)
        {
            SaveCalls++;
            SaveEntered?.TrySetResult(recipe);
            if (SaveRelease is not null) await SaveRelease.Task.WaitAsync(token);
            items.RemoveAll(item => item.Id == recipe.Id);
            items.Add(WMColorRecipeSnapshot.Copy(recipe)!);
        }
        public bool Delete(string id) => items.RemoveAll(item => item.Id == id) > 0;
        public string? GetReferenceThumbnailPath(WMColorRecipe recipe) => null;
    }
    private sealed class SidebarMarket : IWMTemplateMarketplaceService
    {
        public int Searches;
        public Task<WMTemplateMarketplacePageResult> SearchAsync(WMTemplateMarketplaceQuery query,CancellationToken token=default) { Searches++; return Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded,[])); }
        public Task<WMTemplateMarketplacePageResult> GetFavoritesAsync(CancellationToken token=default)=>throw new NotSupportedException();
        public Task<WMTemplateMarketplaceResult> SetFavoriteAsync(WMZipedTemplate template,bool favorite,CancellationToken token=default)=>throw new NotSupportedException();
        public Task<WMTemplateMarketplaceResult> SetRecommendedAsync(WMZipedTemplate template,bool recommended,CancellationToken token=default)=>throw new NotSupportedException();
        public Task<WMTemplateMarketplaceResult> DownloadAsync(WMZipedTemplate template,CancellationToken token=default)=>throw new NotSupportedException();
        public Task<WMLocalTemplateResult> CreateLocalAsync(IWMPhotoImportSource source,string name,CancellationToken token=default)=>throw new NotSupportedException();
        public Task<WMTemplateMarketplaceResult> UploadLocalAsync(WMTemplateUploadRequest request,CancellationToken token=default)=>throw new NotSupportedException();
        public Task<WMTemplateUploadDefaults?> GetUploadDefaultsAsync(string id,CancellationToken token=default)=>throw new NotSupportedException();
        public Task<WMLocalTemplateResult> DeleteLocalAsync(WMTemplateList template,CancellationToken token=default)=>throw new NotSupportedException();
        public Task<WMLocalTemplateResult> UndoDeleteLocalAsync(string undoToken,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
    }
    private sealed class Accounts : IWMAccountService
    {
        public WMAccountState State { get; } = new(false, null, "", "", null, false, 0, null); public event Action? Changed { add { } remove { } }
        public Task RefreshAsync(CancellationToken token = default) => Task.CompletedTask; public Task SignOutAsync() => throw new InvalidOperationException();
        public Task<WMAccountResult> LoginAsync(WMLoginRequest value, CancellationToken token) => throw new InvalidOperationException(); public Task<WMAccountResult> RegisterAsync(WMRegisterRequest value, CancellationToken token) => throw new InvalidOperationException();
        public Task<WMAccountResult> RecoverPasswordAsync(WMRecoverPasswordRequest value, CancellationToken token) => throw new InvalidOperationException(); public Task<WMAccountResult> ChangePasswordAsync(WMChangePasswordRequest value, CancellationToken token) => throw new InvalidOperationException(); public Task<WMAccountResult> DeleteAccountAsync(WMDeleteAccountRequest value, CancellationToken token) => throw new InvalidOperationException(); public Task<WMAccountResult> SendVerificationCodeAsync(string email, CancellationToken token) => throw new InvalidOperationException();
    }
}
