using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileColorTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-mobile-color-" + Guid.NewGuid().ToString("N"));

    [AvaloniaTheory]
    [InlineData(320, 700, false)]
    [InlineData(932, 430, false)]
    [InlineData(1000, 900, true)]
    public async Task ColorTools_KeepOriginalOrderSpaceAndCenteredOriginalControls(int width, int height, bool sidebar)
    {
        await using var host = await HostAsync(); using var overlays = new MobileOverlayHost(); using var category = new MobileColorCategory(host, new Picker(), overlays);
        category.SetLayout(sidebar); var window = Show(category, width, height);
        try
        {
            category.SetLayout(sidebar); window.UpdateLayout(); Assert.Equal(18, category.Tools.Count);
            Assert.Equal(WMMobileEditorTool.ColorStyle, category.ActiveTool);
            var before = host.Metrics.Snapshot(); var cards = category.GetVisualDescendants().OfType<Button>().Where(button => AutomationProperties.GetName(button) is "自然" or "清透" or "电影" or "明亮").ToArray();
            Assert.Equal(4, cards.Length); Assert.All(cards, button => { Assert.Equal(48, button.Bounds.Height); Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment); Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment); });
            category.SelectTool(WMMobileEditorTool.ColorExposure); window.UpdateLayout(); var exposure = category.GetVisualDescendants().OfType<MobileNumericField>().Single(field => field.Label == "曝光");
            Assert.Equal(-5, exposure.Minimum); Assert.Equal(5, exposure.Maximum); Assert.Equal(.05, exposure.Step); Assert.Equal("EV", exposure.Unit); Assert.Equal(40, exposure.Trigger.Bounds.Height);
            category.SelectTool(WMMobileEditorTool.ColorHslHue); window.UpdateLayout(); Assert.Equal(8, category.GetVisualDescendants().OfType<Button>().Count(button => AutomationProperties.GetName(button)?.EndsWith(" HSL") == true) / (sidebar ? 3 : 1));
            category.SelectTool(WMMobileEditorTool.ColorCurve); window.UpdateLayout(); Assert.Equal(WMMobileEditorSpace.Large, category.Presentation.Space); Assert.Single(category.GetVisualDescendants().OfType<ColorCurveEditor>());
            category.SelectTool(WMMobileEditorTool.ColorPresets); Assert.Equal(WMMobileEditorSpace.Medium, category.Presentation.Space);
            AssertStages(before, host.Metrics.Snapshot(), 0); Assert.False(host.Controller.State.HasTransientEdits); Assert.Empty(window.OwnedWindows);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(320, 700)]
    [InlineData(390, 870)]
    [InlineData(932, 430)]
    public async Task CurveInWorkspace_FitsTheScrollablePhonePanel(int width, int height)
    {
        await using var host = await HostAsync(); using var shell = new MobileShell(_ => new Border()); using var cache = new MobileWorkspaceThumbnailCache(host);
        using var dock = new MobileWorkspaceDock(host, new Dictionary<WMWorkspaceMode, Func<MobileWorkspaceCategory>>
        {
            [WMWorkspaceMode.Template] = () => throw new InvalidOperationException(), [WMWorkspaceMode.ColorGrade] = () => new MobileColorCategory(host, new Picker(), shell.Dialogs),
            [WMWorkspaceMode.MultiFrame] = () => new MobileMultiFrameCategory(host, cache), [WMWorkspaceMode.Collage] = () => new MobileCollageCategory(host, cache)
        });
        using var page = new MobileWorkspacePage(host, shell, dock, thumbnailCache: cache); shell.Push(page); var window = Show(shell, width, height);
        try
        {
            dock.CurrentCategory.SelectTool(WMMobileEditorTool.ColorCurve); window.UpdateLayout();
            var curve = Assert.Single(dock.GetVisualDescendants().OfType<ColorCurveEditor>()); var topLeft = curve.TranslatePoint(new Point(), window)!.Value; var bottomRight = curve.TranslatePoint(new Point(curve.Bounds.Width, curve.Bounds.Height), window)!.Value;
            Assert.True(bottomRight.X <= width-14 && bottomRight.Y <= height-130, $"graph {topLeft}..{bottomRight}; ancestors " + string.Join("; ",curve.GetVisualAncestors().OfType<Control>().Select(control => control.GetType().Name+":"+control.Bounds+" desired "+control.DesiredSize)));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task SidebarApply_PersistsCurveDraftAndScopeOnceThroughTheSameController()
    {
        await using var host = await HostAsync(); using var overlays = new MobileOverlayHost(); using var category = new MobileColorCategory(host, new Picker(), overlays);
        category.SetLayout(true); var window = Show(new ScrollViewer { Content = category }, 360, 900);
        try
        {
            var source = host.Controller.State.ColorGradeTool.Draft; Assert.True(await category.SetCurvePresetAsync("soft")); await category.SetScopeAsync(WMApplyScope.Current);
            var expected = WMColorCurvePresets.Points("soft"); Assert.Equal(expected.Select(point => (point.X, point.Y)), host.Controller.State.ColorGradeTool.Draft.Grade.MasterCurve.Select(point => (point.X, point.Y)));
            Assert.Equal(2, source.Grade.MasterCurve.Count); category.Present(host.Controller.State); var apply = Assert.Single(category.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "应用调色设置");
            Assert.True(apply.IsVisible); Assert.True(apply.IsEnabled); Assert.True(await category.ApplyAsync()); Assert.Equal(2, host.Controller.State.HistoryCursor); Assert.False(host.Controller.State.HasTransientEdits); Assert.False(await category.ApplyAsync());
            Assert.Equal(expected.Select(point => (point.X, point.Y)), host.Controller.State.ColorGradeTool.Draft.Grade.MasterCurve.Select(point => (point.X, point.Y)));
            await host.Controller.UndoAsync(); Assert.Equal(2, host.Controller.State.ColorGradeTool.Draft.Grade.MasterCurve.Count);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("自然", 0, 0, 0, 0)]
    [InlineData("清透", .2, 12, 8, 10)]
    [InlineData("电影", -.1, 18, -10, 8)]
    [InlineData("明亮", .35, -5, 16, 10)]
    public async Task QuickLook_PreviewsExactOriginalRecipeThenCancelRestoresCommittedState(string name, float exposure, float contrast, float temperature, float vibrance)
    {
        await using var host = await HostAsync(); using var overlays = new MobileOverlayHost(); var haptic = new Haptic(); using var category = new MobileColorCategory(host, new Picker(), overlays, haptic);
        Assert.True(await category.ApplyLookAsync(name)); var recipe = host.Controller.State.ColorGradeTool.Draft;
        Assert.Equal(exposure, recipe.Grade.Exposure); Assert.Equal(contrast, recipe.Grade.Contrast); Assert.Equal(temperature, recipe.Grade.Temperature); Assert.Equal(vibrance, recipe.Grade.Vibrance);
        Assert.Equal(recipe.Grade.Exposure, recipe.UserAdjustments!.Exposure); Assert.True(host.Controller.State.HasTransientEdits); Assert.Equal(1, host.Controller.State.HistoryCursor); Assert.Equal(1, haptic.Calls);
        await host.Controller.DiscardTransientEditsAsync(); category.Present(host.Controller.State); Assert.False(host.Controller.State.HasTransientEdits); Assert.Equal(0, host.Controller.State.ColorGradeTool.Draft.Grade.Exposure);
    }

    [AvaloniaFact]
    public async Task NumericAndHsl_KeepOtherChannelsImmutableAndHapticOnlyOncePerActualWheelStep()
    {
        await using var host = await HostAsync(); using var overlays = new MobileOverlayHost(); var haptic = new Haptic(); using var category = new MobileColorCategory(host, new Picker(), overlays, haptic);
        var source = host.Controller.State.ColorGradeTool.Draft; var window = Show(category);
        try
        {
            category.SelectTool(WMMobileEditorTool.ColorExposure); var field = Assert.Single(category.GetVisualDescendants().OfType<MobileNumericField>()); var before = haptic.Calls;
            field.Value = .3; KeyStep(field, Key.Up); Assert.Equal(before + 1, haptic.Calls); Assert.Equal(.35f, host.Controller.State.ColorGradeTool.Draft.Grade.Exposure);
            category.SelectTool(WMMobileEditorTool.ColorHslHue); Assert.True(category.SelectBand(WMHslBand.Blue)); field = Assert.Single(category.GetVisualDescendants().OfType<MobileNumericField>()); before = haptic.Calls;
            field.Value = -24; KeyStep(field, Key.Down); Assert.Equal(before + 1, haptic.Calls);
            category.SelectTool(WMMobileEditorTool.ColorHslSaturation); field = Assert.Single(category.GetVisualDescendants().OfType<MobileNumericField>()); field.Value = 11; KeyStep(field, Key.Up);
            category.SelectTool(WMMobileEditorTool.ColorHslLuminance); field = Assert.Single(category.GetVisualDescendants().OfType<MobileNumericField>()); field.Value = 6; KeyStep(field, Key.Up);
            var actual = host.Controller.State.ColorGradeTool.Draft; Assert.Equal(-25, actual.Grade.Hsl[WMHslBand.Blue].Hue); Assert.Equal(12, actual.Grade.Hsl[WMHslBand.Blue].Saturation); Assert.Equal(7, actual.Grade.Hsl[WMHslBand.Blue].Luminance);
            Assert.Equal(.35f, actual.Grade.Exposure); Assert.Equal(-25, actual.UserAdjustments!.Hsl[WMHslBand.Blue].Hue); Assert.Equal(0, source.Grade.Exposure); Assert.Equal(0, source.Grade.Hsl[WMHslBand.Blue].Hue); Assert.Equal(0, actual.Grade.Hsl[WMHslBand.Red].Hue);
            field.OpenPicker(); Assert.True(category.TryHandleBack()); Assert.False(field.IsPickerOpen); Assert.False(category.TryHandleBack());
            await category.SetScopeAsync(WMApplyScope.Current); Assert.Equal(WMApplyScope.Current, host.Controller.State.ApplyScope); Assert.Equal(1, host.Controller.State.HistoryCursor);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ContinuousColorPreview_AndApplyShareOneRenderAndRepeatedExportSharesOneArtifact()
    {
        var library = new Presets(); await using var host = await HostAsync(library); using var overlays = new MobileOverlayHost(); using var category = new MobileColorCategory(host, new Picker(), overlays);
        await category.SetScopeAsync(WMApplyScope.Current); var original = host.Controller.State.PreviewUrl; var before = host.Metrics.Snapshot();
        for (var i = 0; i < 100; i++) Assert.True(await category.ChangeNumberAsync(WMMobileEditorTool.ColorExposure, i / 100d));
        await Until(() => host.Controller.State.PreviewUrl != original && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        AssertStages(before, host.Metrics.Snapshot(), 1); var preview = host.Metrics.Snapshot(); await host.Controller.CommitColorDraftAsync(host.Controller.State.ApplyScope);
        AssertStages(preview, host.Metrics.Snapshot(), 0); Assert.Equal(2, host.Controller.State.HistoryCursor); Assert.False(host.Controller.State.HasTransientEdits);
        var request = new WMExportRequest([host.Controller.State.CurrentMediaId!], WMExportFormat.Png16, null, 100, WMExportDestinationKind.SystemPicker) { DestinationDirectory = Path.Combine(root, "exports") };
        var result = await host.Controller.ExportAsync(request); Assert.True(result.IsSuccess, host.Controller.State.ErrorMessage); var after = host.Metrics.Snapshot(); AssertStages(preview, after, 1);
        var bytes = await File.ReadAllBytesAsync(Assert.Single(result.Items).DestinationHandle!); Assert.Equal(16, bytes[24]); Assert.True((await host.Controller.ExportAsync(request)).IsSuccess); AssertStages(after, host.Metrics.Snapshot(), 0);
        await host.Controller.UndoAsync(); Assert.Equal(0, host.Controller.State.ColorGradeTool.Draft.Grade.Exposure); await host.Controller.RedoAsync(); Assert.Equal(.99f, host.Controller.State.ColorGradeTool.Draft.Grade.Exposure);
    }

    [AvaloniaFact]
    public async Task Presets_NameDialogPreviewAndConfirmedDeletionUseSharedLibraryAndLeaveHistoryUntouched()
    {
        var library = new Presets(); await using var host = await HostAsync(library); using var overlays = new MobileOverlayHost(); using var category = new MobileColorCategory(host, new Picker(), overlays); var rootPanel = new Grid(); rootPanel.Children.Add(category); rootPanel.Children.Add(overlays); var window = Show(rootPanel);
        try
        {
            await category.ApplyLookAsync("电影"); var saving = category.PromptSavePresetAsync(); Assert.True(category.IsBusy); Assert.Equal(1, overlays.Count);
            var input = Assert.Single(overlays.GetVisualDescendants().OfType<TextBox>()); Assert.Equal(VerticalAlignment.Center, input.VerticalContentAlignment); Assert.Equal(TextAlignment.Center, input.TextAlignment); input.Text = "  电影预设  ";
            Click(overlays, "确认保存预设"); Assert.True(await saving); Assert.Equal("电影预设", Assert.Single(library.Items).Name); Assert.Equal(1, host.Controller.State.HistoryCursor);
            await category.ResetAsync(); Assert.True(await category.PreviewPresetAsync(library.Items[0].Id)); Assert.Equal(18, host.Controller.State.ColorGradeTool.Draft.Grade.Contrast); Assert.True(host.Controller.State.HasTransientEdits); Assert.Equal(library.Items[0].Id, host.Controller.State.ColorGradeTool.SelectedPresetId); Assert.Equal(1, host.Controller.State.HistoryCursor);
            var deletion = category.DeleteSelectedPresetAsync(); Click(overlays, "取消删除预设"); Assert.False(await deletion); Assert.Single(library.Items);
            deletion = category.DeleteSelectedPresetAsync(); Click(overlays, "确认删除预设"); Assert.True(await deletion); Assert.Empty(library.Items); Assert.Null(host.Controller.State.ColorGradeTool.SelectedPresetId); Assert.Equal(1, host.Controller.State.HistoryCursor);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("back")]
    [InlineData("deactivate")]
    [InlineData("dispose")]
    [InlineData("new-session")]
    public async Task ReferencePicker_LateReturnDisposesAllSourcesAndCannotEditAfterCancellation(string action)
    {
        await using var host = await HostAsync(); using var overlays = new MobileOverlayHost(); var picker = new Picker { Pending = new(TaskCreationOptions.RunContinuationsAsynchronously) }; using var category = new MobileColorCategory(host, picker, overlays);
        var operation = category.PickReferenceAsync(); Assert.True(category.IsBusy); Assert.False(await category.ApplyLookAsync("清透"));
        if (action == "back") Assert.True(category.TryHandleBack()); if (action == "deactivate") category.Deactivate(); if (action == "dispose") category.Dispose(); if (action == "new-session") await host.CreateAsync();
        var first = new PhotoSource("first.png"); var extra = new PhotoSource("extra.png"); picker.Pending.SetResult([first, extra]); Assert.False(await operation);
        Assert.Equal(1, first.Disposals); Assert.Equal(1, extra.Disposals); Assert.Equal(0, first.Reads); Assert.Equal(0, extra.Reads); Assert.False(host.Controller.State.HasTransientEdits); Assert.Null(host.Controller.State.ColorGradeTool.Reference.PreviewUrl);
    }

    [AvaloniaFact]
    public async Task ReferencePicker_AnalyzesOnlyFirstSourceAndClearProducesDraftWithoutExtraHistory()
    {
        await using var host = await HostAsync(); using var overlays = new MobileOverlayHost(); var first = new PhotoSource("reference.png"); var extra = new PhotoSource("unused.png"); var picker = new Picker { Sources = [first, extra] }; var haptic = new Haptic(); using var category = new MobileColorCategory(host, picker, overlays, haptic);
        var notices = new List<string>(); category.Notice += (message, error) => { Assert.False(error); notices.Add(message); };
        Assert.True(await category.PickReferenceAsync()); Assert.Equal(1, first.Reads); Assert.Equal(0, extra.Reads); Assert.Equal(1, first.Disposals); Assert.Equal(1, extra.Disposals); Assert.Single(notices); Assert.Equal(1, haptic.Calls);
        var url = host.Controller.State.ColorGradeTool.Reference.PreviewUrl; Assert.NotNull(url); Assert.NotNull(host.Controller.State.ColorGradeTool.Draft.ReferenceProfile); Assert.Equal(1, host.Controller.State.HistoryCursor);
        category.SelectTool(WMMobileEditorTool.ColorReference); var window = Show(category); try { Assert.Single(category.GetVisualDescendants().OfType<Image>(), image => image.Source is not null); Assert.True(await category.ClearReferenceAsync()); Assert.Null(host.Controller.State.ColorGradeTool.Draft.ReferenceProfile); Assert.Null(host.Surfaces.OpenRead(url!)); Assert.Equal(1, host.Controller.State.HistoryCursor); } finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CurveTouch_OwnsOnlyFirstPointerPreservesEchoAndEscapeReleasesCaptureAndRestoresPoints()
    {
        using var curve = new ColorCurveEditor { MobileStyle = true }; var window = Show(curve, 340, 270); using var first = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true); using var second = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, false);
        try
        {
            var center = curve.TranslatePoint(curve.PlotBounds.Center, window)!.Value; var changes = 0; curve.PointsChanged += _ => changes++;
            Touch(curve, first, window, center + new Vector(20, 0), InputElement.PointerPressedEvent); Assert.Same(curve, first.Captured);
            Touch(curve, second, window, center, InputElement.PointerPressedEvent); Touch(curve, second, window, center - new Vector(0, 30), InputElement.PointerMovedEvent); Touch(curve, second, window, center, InputElement.PointerReleasedEvent); Assert.Equal(0, changes); Assert.Same(curve, first.Captured);
            Touch(curve, first, window, center - new Vector(0, 25), InputElement.PointerMovedEvent); Assert.Equal(1, changes); var points = curve.Points; curve.SetPoints(points, "RGB"); Assert.Same(curve, first.Captured);
            curve.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape }); Assert.Null(first.Captured); Assert.Equal(.5f, curve.Points[2].Y); Assert.Equal(2, changes);
            Touch(curve, first, window, center, InputElement.PointerReleasedEvent); Assert.Equal(2, changes);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("external")]
    [InlineData("channel")]
    [InlineData("disabled")]
    [InlineData("detach")]
    [InlineData("dispose")]
    public void CurveTouch_LifetimeChangesReleaseCaptureAndIgnoreOldPointer(string action)
    {
        using var curve = new ColorCurveEditor { MobileStyle = true }; var window = Show(curve); using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
        try
        {
            var center = curve.TranslatePoint(curve.PlotBounds.Center, window)!.Value; Touch(curve, pointer, window, center, InputElement.PointerPressedEvent); Assert.Same(curve, pointer.Captured);
            if (action == "external") curve.SetPoints(WMColorCurvePresets.Points("soft"), "RGB"); if (action == "channel") curve.SetPoints(WMCurvePoint.Identity(), "R"); if (action == "disabled") curve.IsEnabled = false; if (action == "detach") window.Content = null; if (action == "dispose") curve.Dispose();
            Assert.Null(pointer.Captured); var points = curve.Points.Select(point => (point.X, point.Y)).ToArray(); Touch(curve, pointer, window, center - new Vector(0, 25), InputElement.PointerMovedEvent); Assert.Equal(points, curve.Points.Select(point => (point.X, point.Y)));
        }
        finally { window.Close(); }
    }

    private async Task<WMNativeWorkspaceHost> HostAsync(Presets? presets = null)
    {
        Directory.CreateDirectory(root); var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"), colorPresetLibrary: presets ?? new Presets());
        Assert.True(host.ColorEngine.Capability.IsAvailable, host.ColorEngine.Capability.Error); await host.CreateAsync(); await host.Controller.ImportMediaAsync([new PhotoSource("target.png")]); await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade); return host;
    }
    private static Window Show(Control control, int width = 390, int height = 844) { var window = new Window { Content = control, Width = width, Height = height }; window.Show(); window.UpdateLayout(); return window; }
    private static void Click(Control control, string name) => Assert.Single(control.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Until(Func<bool> ready) { var deadline = DateTime.UtcNow.AddSeconds(15); while (!ready() && DateTime.UtcNow < deadline) await Task.Delay(10); Assert.True(ready()); }
    private static void AssertStages(WMWorkspaceMetricSnapshot before, WMWorkspaceMetricSnapshot after, int count) { foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }) Assert.Equal(count, after.Calls.GetValueOrDefault(stage) - before.Calls.GetValueOrDefault(stage)); }
    private static void KeyStep(Control field, Key key) { field.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key }); field.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key }); }
    private static void Touch(Control control, IPointer pointer, Window window, Point point, RoutedEvent routedEvent)
    {
        var properties = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        control.RaiseEvent(routedEvent == InputElement.PointerPressedEvent ? new PointerPressedEventArgs(control, pointer, window, point, 0, properties, KeyModifiers.None)
            : routedEvent == InputElement.PointerReleasedEvent ? new PointerReleasedEventArgs(control, pointer, window, point, 1, new PointerPointProperties(), KeyModifiers.None, MouseButton.Left)
            : new PointerEventArgs(routedEvent, control, pointer, window, point, 1, properties, KeyModifiers.None));
    }
    private sealed class PhotoSource(string name) : IWMPhotoImportSource
    {
        public int Reads, Disposals; public string DisplayName => name; public string? MimeType => "image/png";
        public ValueTask<Stream> OpenReadAsync(CancellationToken token = default)
        { Reads++; using var bitmap = new SKBitmap(480, 240); bitmap.Erase(SKColors.Coral); using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); return ValueTask.FromResult<Stream>(new MemoryStream(data.ToArray())); }
        public ValueTask DisposeAsync() { Disposals++; return ValueTask.CompletedTask; }
    }
    private sealed class Picker : IWMPhotoPicker
    {
        public IReadOnlyList<IWMPhotoImportSource> Sources = []; public TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>? Pending;
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken cancellationToken = default, WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker) => Pending?.Task ?? Task.FromResult(Sources);
    }
    private sealed class Presets : IWMColorPresetLibrary
    {
        public List<WMColorRecipe> Items = [];
        public IReadOnlyList<WMColorRecipe> Load() => Items.Select(recipe => WMColorRecipeSnapshot.Copy(recipe)!).ToArray();
        public Task SaveAsync(WMColorRecipe recipe, string? referenceImagePath, CancellationToken cancellationToken = default) { Items.RemoveAll(item => item.Id == recipe.Id); Items.Add(WMColorRecipeSnapshot.Copy(recipe)!); return Task.CompletedTask; }
        public bool Delete(string id) => Items.RemoveAll(item => item.Id == id) > 0;
        public string? GetReferenceThumbnailPath(WMColorRecipe recipe) => null;
    }
    private sealed class Haptic : IWMHapticFeedback { public int Calls; public void Perform() => Calls++; }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
