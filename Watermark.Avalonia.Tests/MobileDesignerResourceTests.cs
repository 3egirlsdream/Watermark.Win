using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileDesignerResourceTests
{
    [AvaloniaFact]
    public async Task AssetSources_LatestResponseWins_AndSearchingOrReselectingReusesOwnedPreview()
    {
        var old = new TaskCompletionSource<IReadOnlyList<WMPosterAssetReference>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = new TaskCompletionSource<IReadOnlyList<WMPosterAssetReference>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var assets = new Library { List = source => source == WMPosterAssetSource.Recent ? old.Task : current.Task }; var opens = 0;
        using var browser = new MobileDesignerAssets("template", "image", assets, _ => { opens++; return Image(); }); var window = new Window { Width = 393, Height = 600, Content = browser }; window.Show(); window.UpdateLayout();
        try
        {
            var first = browser.LoadAsync(WMPosterAssetSource.Recent); var second = browser.LoadAsync(WMPosterAssetSource.Template);
            current.SetResult([Asset("current")]); await second; old.SetResult([Asset("old")]); await first; window.UpdateLayout();
            Assert.Contains(Buttons(browser), button => AutomationProperties.GetName(button) == "选择素材 current"); Assert.DoesNotContain(Buttons(browser), button => AutomationProperties.GetName(button) == "选择素材 old"); Assert.Equal(1, opens);
            browser.Select(Asset("current")); var search = Assert.Single(browser.GetVisualDescendants().OfType<TextBox>()); search.Text = "none"; search.Text = "current";
            Assert.Equal(1, opens); Assert.Equal(0, assets.Remembered); Assert.Empty(window.OwnedWindows);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateDeviceImport_AfterCancelOrDisposalCannotPreviewOrRemember(bool dispose)
    {
        var pending = new TaskCompletionSource<IReadOnlyList<WMPosterAssetReference>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var assets = new Library { Import = () => pending.Task }; using var browser = new MobileDesignerAssets("template", "image", assets, _ => Image()); var previews = 0; browser.PreviewRequested += _ => previews++;
        var importing = browser.ImportAsync(); Assert.True(browser.IsBusy); if (dispose) browser.Dispose(); else Assert.True(browser.TryHandleBack());
        pending.SetResult([Asset("late")]); await importing; Assert.Null(browser.SelectedAsset); Assert.Equal(0, previews); Assert.Equal(0, assets.Remembered);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void NumericCrop_UsesCanonicalSettingsAndRotatedSourceDimensions(int turns)
    {
        var crop = new WMPosterAssetCrop { AspectRatio = .5, RotationDegrees = 7 };
        var settings = crop.ResolveSettings(1200, 800) with { QuarterTurns = turns, FlipHorizontal = true, FlipVertical = true, CenterX = .6, CenterY = .45 };
        crop.SetSettings(settings, 1200, 800);
        WMPosterCropEditor.SetAspect(crop, 1200, 800, 1.2); WMPosterCropEditor.SetRotation(crop, 1200, 800, -12.3);
        Assert.Equal(0, crop.AspectRatio); Assert.Equal(0, crop.RotationDegrees); Assert.NotNull(crop.Settings); Assert.Equal(turns, crop.Settings.QuarterTurns);
        Assert.True(crop.Settings.FlipHorizontal); Assert.True(crop.Settings.FlipVertical); Assert.Equal(-12.3, crop.Settings.StraightenDegrees);
        Assert.Equal(1.2, WMPosterCropEditor.ReadAspect(crop, 1200, 800), 7);
        var plan = WMCropPlanner.CreatePlan(crop.Settings, 1200, 800);
        Assert.Equal(turns % 2 == 0 ? 1200 : 800, plan.PlaneWidth); Assert.Equal(turns % 2 == 0 ? 800 : 1200, plan.PlaneHeight);
        Assert.Equal(WMCropPlanner.Normalize(crop.Settings, 1200, 800), crop.Settings);
    }

    [AvaloniaFact]
    public void InspectorNumericCrop_UsesImageMetadataInsteadOfFixedCanvasRatio_AndPreservesGeometry()
    {
        var folder = Path.Combine(Path.GetTempPath(), "watermark-crop-metadata-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder); var path = Path.Combine(folder, "photo.png"); using(var stream=Image()) using(var output=File.Create(path)) stream.CopyTo(output);
        var node = new WMLogo { ID = "LOGO", Path = path, Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(50) } }; var editor = WMTemplateEditorState.Create(new WMCanvas { LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 400 }, Children = [node] }); editor.Select("LOGO");
        var slot = WMPosterAssetSlots.Ensure(editor.Draft, WMControlTree.Find(editor.Draft,"LOGO")!); slot.Crop.SetSettings(new WMCropSettings { QuarterTurns = 1, FlipHorizontal = true, StraightenDegrees = 8, VisibleWidth = .9, VisibleHeight = .5, AspectPreset = WMCropAspectPreset.Free },120,80);
        using var inspector = new TemplateInspector { MobileStyle = true, NumericFactory = request => { var field = new MobileNumericField { Label = request.Label, Minimum = request.Minimum, Maximum = request.Maximum, Step = request.Step, Value = request.Value }; field.InteractionStarted += request.Begin; field.InteractionEnded += request.End; field.ValueChanged += request.Changed; return field; } }; inspector.Display(editor);
        var window = new Window { Width = 393, Height = 800, Content = inspector }; window.Show(); window.UpdateLayout();
        try
        {
            var field = Assert.Single(inspector.GetVisualDescendants().OfType<MobileNumericField>(), input => input.Label == "裁切比例");
            field.Trigger.Focus(); field.Trigger.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up }); field.Trigger.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Up });
            Assert.Equal(1.21, WMPosterCropEditor.ReadAspect(slot.Crop,120,80),7); Assert.Equal(1,slot.Crop.Settings!.QuarterTurns); Assert.True(slot.Crop.Settings.FlipHorizontal); Assert.Equal(8,slot.Crop.Settings.StraightenDegrees); Assert.Equal(2,editor.HistoryCount);
        }
        finally { window.Close(); Directory.Delete(folder,true); }
    }
    private static IEnumerable<Button> Buttons(Control control) => control.GetVisualDescendants().OfType<Button>();
    private static WMPosterAssetReference Asset(string id) => new(id, WMPosterAssetSource.Device, "image/png", id, "resource.png", "preview://" + id, 1) { PixelWidth = 120, PixelHeight = 80 };
    private static Stream Image() { using var image = new SKBitmap(120, 80); image.Erase(SKColors.Blue); using var data = image.Encode(SKEncodedImageFormat.Png,100); return new MemoryStream(data.ToArray()); }
    private sealed class Library : IWMPosterAssetLibrary
    { public Func<WMPosterAssetSource,Task<IReadOnlyList<WMPosterAssetReference>>> List = _ => Task.FromResult<IReadOnlyList<WMPosterAssetReference>>([]); public Func<Task<IReadOnlyList<WMPosterAssetReference>>> Import = () => Task.FromResult<IReadOnlyList<WMPosterAssetReference>>([]); public int Remembered; public Task<IReadOnlyList<WMPosterAssetReference>> ListAsync(WMPosterAssetSource source,string templateId,CancellationToken cancellationToken=default)=>List(source); public Task<IReadOnlyList<WMPosterAssetReference>> ImportFromDeviceAsync(CancellationToken cancellationToken=default)=>Import(); public Task RememberUseAsync(WMPosterAssetReference asset,CancellationToken cancellationToken=default){Remembered++;return Task.CompletedTask;} }
}
