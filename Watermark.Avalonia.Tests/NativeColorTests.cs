using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeColorTests(ITestOutputHelper output) : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-native-color", Guid.NewGuid().ToString("N"));

    [AvaloniaFact]
    public async Task GalleryComparison_KeepsTheGpuFrameWhenOriginalIsHeldAndReleased()
    {
        Directory.CreateDirectory(root);
        await using var tool = new DesktopGalleryImageTool(true, null, null, () => Task.FromResult<WMNativePhotoSelection?>(null),
            () => Task.CompletedTask, action => action(), new Presets());
        await tool.InitializeAsync([Photo("comparison.png", SKColors.CadetBlue)]);
        var controller = tool.Host.Controller;
        var gpu = tool.PreviewSurface.Children.OfType<NativeColorPreview>().Single();
        var image = tool.PreviewSurface.Children.OfType<Image>().Single();
        await controller.SetColorPreviewCapabilityAsync(new(true, Validated: true, Backend: WMInteractivePreviewBackend.NativeOpenGl));
        var recipe = new WMColorRecipe();
        recipe.Grade.Exposure = 1;
        await controller.UpdateColorDraftAsync(recipe);
        await Until(() => controller.State.PreviewPresentation.ColorProgram is not null);
        await tool.CompareAsync(true);
        await Until(() => !gpu.IsVisible && image.IsVisible && image.Source is not null);
        Assert.True(controller.State.IsComparingOriginal);
        var original = image.Source;
        // The headless backend has no GL driver. Deliver a frame-ready notification
        // while the original is held, just as a queued GL render can do.
        var frameReady = typeof(NativeColorPreview).GetMethod("SetHasFrame",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        frameReady.Invoke(gpu, [true]);
        await Until(() => gpu.Opacity == 1);
        Assert.True(image.IsVisible);
        await tool.CompareAsync(false);
        await Until(() => gpu.IsVisible && !image.IsVisible);
        Assert.True(gpu.HasFrame);
        await tool.CompareAsync(true);
        await Until(() => !gpu.IsVisible && image.IsVisible);
        Assert.Same(original, image.Source);
        Assert.True(gpu.HasFrame);
    }

    [AvaloniaFact]
    public async Task GallerySplitComparison_DragsWithoutTriggeringHoldCompareAndCoexistsWithOriginalHold()
    {
        Directory.CreateDirectory(root);
        await using var tool = new DesktopGalleryImageTool(true, null, null, () => Task.FromResult<WMNativePhotoSelection?>(null),
            () => Task.CompletedTask, action => action(), new Presets());
        using var preview = new DesktopPreviewControls(new Image(), new Control { IsVisible = false }, new Control { IsVisible = false });
        var holdEvents = new List<bool>();
        preview.ComparisonRequested += holdEvents.Add;
        preview.SplitComparisonChanged += active => tool.SetSplitComparison(active);
        preview.SetImageToolContent(tool.PreviewSurface);

        var window = new Window { Content = preview, Width = 800, Height = 560 };
        window.Show();
        try
        {
            await tool.InitializeAsync([Photo("split.png", SKColors.CadetBlue)]);
            preview.Present(tool.Host.Controller.State.CurrentMediaId, true, tool.ToolTitle, false, false, true,
                splitCompareAvailable: true, splitCompareActive: tool.IsSplitComparing);
            window.UpdateLayout();

            var splitButton = preview.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "preview-split-compare");
            Assert.True(splitButton.IsVisible);
            Assert.False(tool.IsSplitComparing);

            // Toggle split comparison ON via preview toolbar button
            splitButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.True(tool.IsSplitComparing);

            var splitLayer = tool.PreviewSurface.GetVisualDescendants().OfType<Grid>()
                .Single(g => AutomationProperties.GetAutomationId(g) == "color-split-layer");
            var handle = tool.PreviewSurface.GetVisualDescendants().OfType<Grid>()
                .Single(g => AutomationProperties.GetAutomationId(g) == "color-split-handle");
            Assert.True(splitLayer.IsVisible);
            Assert.Equal(0.5, tool.SplitFraction, 3);

            // Dragging the split handle adjusts fraction without triggering hold-to-compare
            var handleCenter = handle.TranslatePoint(new Point(handle.Bounds.Width / 2, handle.Bounds.Height / 2), window)!.Value;
            window.MouseDown(handleCenter, MouseButton.Left);
            window.MouseMove(handleCenter + new Vector(80, 0), RawInputModifiers.LeftMouseButton);
            window.MouseUp(handleCenter + new Vector(80, 0), MouseButton.Left);
            Assert.Empty(holdEvents);
            Assert.True(tool.SplitFraction > 0.55);

            // Keyboard nudge adjusts fraction cleanly
            var beforeKey = tool.SplitFraction;
            handle.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left });
            Assert.Equal(beforeKey - 0.01, tool.SplitFraction, 3);

            // Holding original temporarily hides split layer and releasing restores it at the same fraction
            var savedFraction = tool.SplitFraction;
            await tool.CompareAsync(true);
            await Until(() => !splitLayer.IsVisible);
            await tool.CompareAsync(false);
            await Until(() => splitLayer.IsVisible);
            Assert.Equal(savedFraction, tool.SplitFraction, 3);

            // Toggle split comparison OFF
            splitButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.False(tool.IsSplitComparing);
            Assert.False(splitLayer.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task GalleryPresets_ReselectRestoresTheGradeAndRenamingCreatesAnIndependentPreset()
    {
        Directory.CreateDirectory(root);
        var library = new Presets();
        var original = new WMColorRecipe { Name = "原风格" };
        original.Grade.Exposure = .5f;
        await library.SaveAsync(original, null);
        TaskCompletionSource? pause = null;
        var pendingCommands = 0;
        async Task Run(Func<Task> action)
        {
            if (pause is not null) { pendingCommands++; await pause.Task; }
            await action();
        }
        await using var tool = new DesktopGalleryImageTool(true, null, null, () => Task.FromResult<WMNativePhotoSelection?>(null),
            () => Task.CompletedTask, Run, library);
        var window = new Window { Content = tool, Width = 400, Height = 800 };
        window.Show();
        try
        {
            await tool.InitializeAsync([Photo("preset.png", SKColors.Coral)]);
            var controller = tool.Host.Controller;
            var select = tool.GetVisualDescendants().OfType<NativeSelect>().Single();
            var exposure = tool.GetVisualDescendants().OfType<Slider>().Single(s => AutomationProperties.GetName(s) == "曝光");
            void SwitchTab(string id)
            {
                tool.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == id)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
            }
            SwitchTab("color-tab-style");
            select.IsDropDownOpen = true;
            Assert.True(tool.TryCloseDropDown());
            Assert.False(select.IsDropDownOpen);
            void ChooseOriginal()
            {
                SwitchTab("color-tab-style");
                select.IsDropDownOpen = true;
                window.UpdateLayout();
                var popup = select.GetVisualDescendants().OfType<global::Avalonia.Controls.Primitives.Popup>().Single();
                popup.Child!.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == original.Name)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            ChooseOriginal();
            await Until(() => exposure.Value == .5);
            SwitchTab("color-tab-tone");
            exposure.Value = 2;
            Assert.Equal(2, controller.State.ColorGradeTool.Draft.Grade.Exposure);
            ChooseOriginal();
            await Until(() => exposure.Value == .5);
            SwitchTab("color-tab-tone");
            exposure.Value = 1;
            await controller.SaveColorPresetAsync("副本");
            var copy = library.Load().Single(p => p.Name == "副本");
            Assert.NotEqual(original.Id, copy.Id);
            Assert.Equal(.5f, library.Load().Single(p => p.Id == original.Id).Grade.Exposure);
            await Until(() => controller.State.Activity == WMWorkspaceActivity.PreviewReady && select.SelectedItem?.ToString() == copy.Name);
            exposure.Value = 2;
            await controller.SaveColorPresetAsync(copy.Name);
            Assert.Equal(2, library.Load().Count);
            Assert.Equal(2, library.Load().Single(p => p.Id == copy.Id).Grade.Exposure);
            var inspector = tool.GetVisualDescendants().OfType<ColorGradeControls>().Single();
            var save = inspector.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "保存调色风格");
            var delete = inspector.ContextMenu!.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "删除所选风格"));
            pause = new(TaskCreationOptions.RunContinuationsAsynchronously);
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(save.IsEnabled);
            Assert.False(delete.IsEnabled);
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(1, pendingCommands);
            pause.SetResult();
            await Until(() => save.IsEnabled && delete.IsEnabled);
            pause = new(TaskCreationOptions.RunContinuationsAsynchronously);
            delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(2, pendingCommands);
            Assert.False(save.IsEnabled);
            pause.SetResult();
            await Until(() => save.IsEnabled && library.Load().Count == 1);
            Assert.Equal(original.Id, library.Load().Single().Id);
        }
        finally { pause?.TrySetResult(); window.Close(); }
    }

    [AvaloniaFact]
    public void CurvePointerFocus_DoesNotScrollTheGraphAwayFromTheDraggedNode()
    {
        var curve = new ColorCurveEditor();
        var stack = new StackPanel(); stack.Children.Add(new Border { Height = 100 }); stack.Children.Add(curve);
        var scroll = new ScrollViewer { Content = stack };
        var window = new Window { Width = 340, Height = 260, Content = scroll }; window.Show();
        try
        {
            var before = scroll.Offset;
            var center = curve.TranslatePoint(curve.PlotBounds.Center, window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseMove(center - new Vector(0, 20)); window.MouseUp(center - new Vector(0, 20), MouseButton.Left);
            Assert.Equal(before, scroll.Offset);
            Assert.Equal(.5 + 20 / curve.PlotBounds.Height, curve.Points[2].Y, 5);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ColorControls_CopyBasicHslAndChannelEditsWithoutChangingTheCommittedRecipe()
    {
        var source = new WMColorRecipe { Name = "测试配方" }; source.Grade.Saturation = 20;
        source.UserAdjustments = WMColorRecipeSnapshot.Copy(source.Grade);
        var controls = new ColorGradeControls(); var changes = new List<WMColorRecipe>(); controls.RecipeChanged += changes.Add;
        var state = new WMWorkspaceState { Mode = WMWorkspaceMode.ColorGrade, ColorGradeTool = new(source, [], null, new(null, null), false) };
        controls.Present(state, true, null);
        var window = new Window { Width = 320, Height = 800, Content = controls }; window.Show();
        try
        {
            NumericUpDown Number(string name) => Assert.Single(controls.GetVisualDescendants().OfType<NumericUpDown>(), control => AutomationProperties.GetName(control) == name);
            void Click(string name) => Assert.Single(controls.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(changes);
            Number("曝光").Value = 1.25m;
            Assert.Equal(1.25f, changes[^1].Grade.Exposure); Assert.Equal(1.25f, changes[^1].UserAdjustments!.Exposure);
            Assert.Equal(20, changes[^1].Grade.Saturation); Assert.Equal(0, source.Grade.Exposure);
            var count = changes.Count;
            Click("工具页签：色彩"); Click("蓝色 HSL"); Assert.Equal(count, changes.Count);
            Number("HSL 色相").Value = -25;
            Assert.Equal(-25, changes[^1].Grade.Hsl[WMHslBand.Blue].Hue);
            Assert.Equal(0, changes[^1].Grade.Hsl[WMHslBand.Red].Hue); Assert.Equal(0, source.Grade.Hsl[WMHslBand.Blue].Hue);
            count = changes.Count; Click("工具页签：曲线"); Click("R 曲线"); Assert.Equal(count, changes.Count);
            Click("重置当前曲线");
            Assert.Equal(2, changes[^1].Grade.RedCurve.Count);
            Assert.Equal(0, source.Grade.Exposure);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("RGB")]
    [InlineData("R")]
    [InlineData("G")]
    [InlineData("B")]
    public void Curves_KeepEndpointsAndMonotonicityDuringPointerAndKeyboardEdits(string channel)
    {
        var source = WMCurvePoint.Identity(); var curve = new ColorCurveEditor(); curve.SetPoints(source, channel);
        var changes = new List<IReadOnlyList<WMCurvePoint>>(); curve.PointsChanged += changes.Add;
        var window = new Window { Width = 340, Height = 270, Content = curve }; window.Show();
        try
        {
            Assert.Equal(5, curve.Points.Count); Assert.Empty(changes);
            var plot = curve.PlotBounds;
            var middle = curve.TranslatePoint(plot.Center, window)!.Value;
            window.MouseDown(middle, MouseButton.Left);
            window.MouseMove(middle + new Vector(500, -500)); window.MouseUp(middle + new Vector(500, -500), MouseButton.Left);
            Assert.NotEmpty(changes);
            var next = changes[^1]; Assert.Equal(0, next[0].X); Assert.Equal(1, next[^1].X);
            Assert.InRange(next[2].X, next[1].X + .019f, next[3].X - .019f);
            Assert.InRange(next[2].Y, next[1].Y, next[3].Y);
            curve.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
            Assert.True(changes[^1][2].Y < next[2].Y);
            Assert.Equal(2, source.Count); Assert.Equal(0, source[0].Y); Assert.Equal(1, source[1].Y);
        }
        finally { window.Close(); }
    }

    [Fact]
    public async Task NativeColorPreview_LatestDraftWins_ApplyAndRepeatExportReuseTheirProducts()
    {
        Directory.CreateDirectory(root); var photo = Photo("source.png", new SKColor(70, 90, 130));
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"), colorPresetLibrary: new Presets());
        if (!CheckEngine(host)) return;
        await host.CreateAsync(); await host.Controller.ImportMediaAsync([Source(photo)]);
        await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade); host.Controller.SetApplyScope(WMApplyScope.Current);
        var initial = host.Controller.State; var before = host.Metrics.Snapshot();
        WMColorRecipe? latest = null;
        for (var i = 0; i < 100; i++)
        {
            latest = new WMColorRecipe { Name = "连续调整", Grade = new WMColorGradeSettings { Exposure = i / 100f, Contrast = 12 } };
            await host.Controller.UpdateColorDraftAsync(latest);
        }
        await Until(() => host.Controller.State.PreviewUrl != initial.PreviewUrl && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        Assert.Equal(.99f, host.Controller.State.ColorGradeTool.Draft.Grade.Exposure);
        Assert.Equal(initial.History.Count, host.Controller.State.History.Count);
        var preview = host.Metrics.Snapshot();
        foreach (var stage in Stages) Assert.Equal(1, Count(preview, stage) - Count(before, stage));
        await host.Controller.CommitColorDraftAsync(WMApplyScope.Current);
        Assert.Equal(initial.History.Count + 1, host.Controller.State.History.Count);
        Assert.False(host.Controller.State.HasTransientEdits);
        foreach (var stage in Stages) Assert.Equal(Count(preview, stage), Count(host.Metrics.Snapshot(), stage));
        var id = Assert.Single(host.Controller.State.Media).Id;
        var request = new WMExportRequest([id], WMExportFormat.Jpeg8, null, 100, WMExportDestinationKind.SystemPicker)
            { DestinationDirectory = Path.Combine(root, "exports") };
        var result = await host.Controller.ExportAsync(request); Assert.True(result.IsSuccess, host.Controller.State.ErrorMessage);
        using var actual = SKBitmap.Decode(Assert.Single(result.Items).DestinationHandle!);
        using var decoded = SKBitmap.Decode(photo); using var srgb = WMImageBitmap.NormalizeToSrgb(decoded);
        using var expected = ColorGradeApplier.Apply(srgb, latest!);
        Assert.Equal(480, actual.Width); Assert.Equal(240, actual.Height);
        var a = actual.GetPixel(240, 120); var b = expected.GetPixel(240, 120);
        Assert.InRange(Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue), 0, 12);
        var exported = host.Metrics.Snapshot();
        foreach (var stage in Stages) Assert.Equal(1, Count(exported, stage) - Count(preview, stage));
        Assert.True((await host.Controller.ExportAsync(request)).IsSuccess);
        foreach (var stage in Stages) Assert.Equal(Count(exported, stage), Count(host.Metrics.Snapshot(), stage));
        await host.Controller.UndoAsync(); Assert.Equal(0, host.Controller.State.ColorGradeTool.Draft.Grade.Exposure);
        await host.Controller.RedoAsync(); Assert.Equal(.99f, host.Controller.State.ColorGradeTool.Draft.Grade.Exposure);
    }

    [Fact]
    public async Task ReferenceAndPresets_UseTheActiveNativeSessionRootAndRoundTripTheRecipe()
    {
        Directory.CreateDirectory(root); var target = Photo("target.png", SKColors.Coral); var reference = Photo("reference.png", SKColors.CadetBlue);
        var library = new Presets();
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"), colorPresetLibrary: library);
        if (!CheckEngine(host)) return;
        var id = await host.CreateAsync(); await host.Controller.ImportMediaAsync([Source(target)]);
        await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade); host.Controller.SetApplyScope(WMApplyScope.Current);
        await host.Controller.ImportColorReferenceAsync(Source(reference));
        var state = host.Controller.State; Assert.Null(state.ErrorMessage);
        Assert.True(state.ColorGradeTool.Draft.ReferenceMapping.Enabled);
        Assert.NotNull(state.ColorGradeTool.Draft.ReferenceProfile); Assert.NotNull(state.ColorGradeTool.Reference.PreviewUrl);
        Assert.Single(Directory.EnumerateFiles(Path.Combine(host.Sessions.GetSessionDirectory(id), "references")));
        await host.Controller.SaveColorPresetAsync("参考风格测试");
        var saved = Assert.Single(host.Controller.State.ColorGradeTool.Presets); Assert.Equal("参考风格测试", saved.Name);
        Assert.StartsWith(host.Sessions.GetSessionDirectory(id), library.ReferencePath);
        await host.Controller.ClearColorReferenceAsync(); Assert.Null(host.Controller.State.ColorGradeTool.Draft.ReferenceProfile);
        await host.Controller.ApplyColorPresetAsync(saved.Id);
        Assert.NotNull(host.Controller.State.ColorGradeTool.Draft.ReferenceProfile);
        Assert.False(host.Controller.State.HasTransientEdits);
        var export = await host.Controller.ExportAsync(new WMExportRequest([Assert.Single(state.Media).Id], WMExportFormat.Png16, null, 100, WMExportDestinationKind.SystemPicker)
            { DestinationDirectory = Path.Combine(root, "exports") });
        Assert.True(export.IsSuccess, host.Controller.State.ErrorMessage);
        var bytes = await File.ReadAllBytesAsync(Assert.Single(export.Items).DestinationHandle!); Assert.Equal(16, bytes[24]);
        await host.Controller.DeleteColorPresetAsync(saved.Id); Assert.Empty(host.Controller.State.ColorGradeTool.Presets);
    }

    private bool CheckEngine(WMNativeWorkspaceHost host)
    {
        var capability = host.ColorEngine.Capability; output.WriteLine($"Native OCIO: {capability}");
        if (OperatingSystem.IsWindows()) Assert.True(capability.IsAvailable, capability.Error);
        if (!capability.IsAvailable) Assert.False(string.IsNullOrWhiteSpace(capability.Error));
        return capability.IsAvailable;
    }
    private static readonly WMWorkspaceMetricStage[] Stages = [WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode];
    private static int Count(WMWorkspaceMetricSnapshot snapshot, WMWorkspaceMetricStage stage) => snapshot.Calls.GetValueOrDefault(stage);
    private static async Task Until(Func<bool> condition)
    { var end = DateTime.UtcNow.AddSeconds(10); while (!condition() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(condition()); }
    private string Photo(string name, SKColor color)
    {
        var path = Path.Combine(root, name); using var bitmap = new SKBitmap(480, 240); bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, data.ToArray()); return path;
    }
    private static IWMPhotoImportSource Source(string path) => new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path)));
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
    private sealed class Presets : IWMColorPresetLibrary
    {
        private readonly List<WMColorRecipe> items = [];
        public string? ReferencePath { get; private set; }
        public IReadOnlyList<WMColorRecipe> Load() => items.Select(item => WMColorRecipeSnapshot.Copy(item)!).ToArray();
        public Task SaveAsync(WMColorRecipe recipe, string? referenceImagePath, CancellationToken cancellationToken = default)
        { ReferencePath = referenceImagePath; items.RemoveAll(item => item.Id == recipe.Id); items.Add(WMColorRecipeSnapshot.Copy(recipe)!); return Task.CompletedTask; }
        public bool Delete(string id) => items.RemoveAll(item => item.Id == id) > 0;
        public string? GetReferenceThumbnailPath(WMColorRecipe recipe) => null;
    }
}
