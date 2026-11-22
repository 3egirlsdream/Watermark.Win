using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using System.Reflection;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeResourcePickerTests
{
    [AvaloniaFact]
    public async Task FontChoice_ReusesTheCanonicalPreviewWithOneCompositeAndNoDecodeOrEncode()
    {
        var window = new MainWindow(Document()); window.Show();
        try
        {
            var surface = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
            await Until(() => surface.CurrentFrame is not null); await Settled(window); surface.Editor!.Select("TEXT");
            var renderer = (WMNativeDesignerSession)typeof(MainWindow).GetField("renderer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var inspector = Assert.Single(window.GetVisualDescendants().OfType<TemplateInspector>());
            await Until(() => inspector.GetVisualDescendants().OfType<ComboBox>().Any(box => AutomationProperties.GetName(box) == "字体"));
            var before = renderer.Metrics!; var history = surface.Editor.HistoryCount;
            var fonts = ByName<ComboBox>(inspector, "字体"); fonts.SelectedItem = fonts.Items.First(item => item!.ToString() == "默认字体");
            await Settled(window); Assert.Equal(history + 1, surface.Editor.HistoryCount);
            Assert.Equal(before.DecodeCount, renderer.Metrics!.DecodeCount); Assert.Equal(before.EncodeCount, renderer.Metrics.EncodeCount);
            Assert.Equal(before.CompositeCount + 1, renderer.Metrics.CompositeCount);
            var actual = await renderer.FlushAsync(); var expected = await new WatermarkHelper().GenerationDesignPreviewAsync(surface.Editor.Draft, null);
            using var a = SKBitmap.Decode(actual!.ImageBytes); using var b = SKBitmap.Decode(expected.ImageBytes); Assert.Equal(b.Pixels, a.Pixels);
        }
        finally { window.GetVisualDescendants().OfType<TemplateCanvas>().Single().Editor!.MarkSaved(); window.Close(); await Until(() => !window.IsVisible); }
    }

    [AvaloniaFact]
    public async Task InstallingAnAlreadyReferencedMissingFont_RefreshesResourcesWithoutAddingHistory()
    {
        var root = Path.Combine(Path.GetTempPath(), "wm-missing-font-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var old = Global.AppPath.FontFolder; Global.AppPath.FontFolder = root + Path.DirectorySeparatorChar;
        var editor = WMTemplateEditorState.Create(Document()); editor.Select("TEXT"); var changes = new List<WMTemplateChangeSet>(); editor.DetailedChanged += changes.Add;
        using var inspector = new TemplateInspector { FontNames = () => [] }; var window = Show(inspector, editor);
        try
        {
            inspector.PickResourceAsync = async _ => { await File.WriteAllBytesAsync(Path.Combine(root, "original.ttf"), [1, 2, 3]); return "original.ttf"; };
            var history = editor.HistoryCount; Click(inspector, "导入字体"); await Until(() => changes.Count > 0);
            var change = Assert.Single(changes); Assert.True(change.Kind.HasFlag(WMTemplateChangeKind.Resource)); Assert.Equal("TEXT", Assert.Single(change.NodeIds));
            Assert.Equal(history, editor.HistoryCount); Assert.False(editor.IsDirty);
        }
        finally { window.Close(); Global.AppPath.FontFolder = old; Directory.Delete(root, true); }
    }

    [Fact]
    public async Task FontImport_PreservesExistingTemplatesAndDeduplicatesIdenticalContent()
    {
        var root = Path.Combine(Path.GetTempPath(), "wm-native-font-import-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var paths = new WMAppPath { FontFolder = root + Path.DirectorySeparatorChar };
            var resources = new WMResourceLibraryService(new APIHelper(), paths);
            using var first = new MemoryStream([1, 2, 3]); var original = await NativeResourcePicker.ImportFontAsync(resources, "font.ttf", first, root);
            Assert.Equal("font.ttf", original);
            using var duplicate = new MemoryStream([1, 2, 3]); Assert.Equal(original, await NativeResourcePicker.ImportFontAsync(resources, "font.ttf", duplicate, root));
            using var changed = new MemoryStream([4, 5, 6]); var version = await NativeResourcePicker.ImportFontAsync(resources, "font.ttf", changed, root);
            Assert.NotEqual(original, version); Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(Path.Combine(root, original)));
            Assert.Equal(new byte[] { 4, 5, 6 }, await File.ReadAllBytesAsync(Path.Combine(root, version)));
            using var repeated = new MemoryStream([4, 5, 6]); Assert.Equal(version, await NativeResourcePicker.ImportFontAsync(resources, "font.ttf", repeated, root));
            Assert.Equal(2, Directory.GetFiles(root).Length);
        }
        finally { Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public async Task FontDropdown_UsesInstalledNamesAndImportCreatesOneUndoEntry()
    {
        var editor = WMTemplateEditorState.Create(Document()); editor.Select("TEXT");
        using var inspector = new TemplateInspector { FontNames = () => ["second.ttf", "first.otf", "first.otf"] };
        var window = Show(inspector, editor);
        try
        {
            var box = ByName<ComboBox>(inspector, "字体"); Assert.Equal(4, box.Items.Count);
            Assert.Equal(VerticalAlignment.Center, box.VerticalContentAlignment);
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<TextBox>(), input => AutomationProperties.GetName(input) == "字体");
            box.SelectedItem = box.Items.First(item => item!.ToString() == "first.otf");
            Assert.Equal("first.otf", ((WMText)editor.Draft.Children[0]).FontFamily); Assert.Equal(2, editor.HistoryCount);
            inspector.PickResourceAsync = kind => { Assert.Equal(InspectorResourceKind.Font, kind); return Task.FromResult<string?>("imported.ttf"); };
            await Until(() => ByName<ComboBox>(inspector, "字体").Items.Cast<object>().Any(item => item.ToString() == "first.otf"));
            Click(inspector, "导入字体"); await Until(() => ((WMText)editor.Draft.Children[0]).FontFamily == "imported.ttf");
            Assert.Equal(3, editor.HistoryCount); Assert.True(editor.Undo()); Assert.Equal("first.otf", ((WMText)editor.Draft.Children[0]).FontFamily);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("selection")]
    [InlineData("undo")]
    [InlineData("edit")]
    [InlineData("document")]
    [InlineData("dispose")]
    [InlineData("transaction")]
    public async Task DelayedResourceSelection_CannotWriteIntoChangedEditorState(string change)
    {
        var editor = WMTemplateEditorState.Create(Document()); editor.Select("TEXT");
        using var inspector = new TemplateInspector { FontNames = () => [] }; var window = Show(inspector, editor);
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        inspector.PickResourceAsync = _ => pending.Task;
        try
        {
            if (change == "undo") editor.Mutate("预先编辑", () => editor.Draft.Name = "Changed", WMTemplateChangeKind.Selection);
            Click(inspector, "导入字体");
            if (change == "selection") editor.Select("LOGO");
            else if (change == "undo") editor.Undo();
            else if (change == "edit") editor.Mutate("并发编辑", () => editor.Draft.Name = "Latest", WMTemplateChangeKind.Selection);
            else if (change == "document") inspector.Display(WMTemplateEditorState.Create(Document()));
            else if (change == "transaction") editor.BeginTransaction("另一项操作");
            else inspector.Dispose();
            var history = editor.HistoryCount; pending.SetResult("stale.ttf"); await Task.Delay(30);
            Assert.Equal("original.ttf", ((WMText)editor.Draft.Children[0]).FontFamily); Assert.Equal(history, editor.HistoryCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ImageSelection_UpdatesOnlyTheSelectedAssetSlotAndRemainsUndoable()
    {
        var editor = WMTemplateEditorState.Create(Document()); var logo = editor.Draft.Children[1]; WMPosterAssetSlots.SetReplaceable(editor.Draft, logo, true); editor.Select("LOGO");
        using var inspector = new TemplateInspector { FontNames = () => [], PickResourceAsync = kind => { Assert.Equal(InspectorResourceKind.Image, kind); return Task.FromResult<string?>("picked.png"); } };
        var window = Show(inspector, editor);
        try
        {
            Click(inspector, "选择图片素材"); await Until(() => ((WMLogo)editor.Draft.Children[1]).Path == "picked.png");
            Assert.False(((WMLogo)editor.Draft.Children[1]).AutoSetLogo); Assert.Equal("template:LOGO", WMPosterAssetSlots.Find(editor.Draft, editor.Draft.Children[1])!.DefaultAssetId);
            editor.Undo(); Assert.Equal("", ((WMLogo)editor.Draft.Children[1]).Path ?? "");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ResourceGallery_SelectsExistingImageAndCancellationStopsLoading()
    {
        var root = Path.Combine(Path.GetTempPath(), "wm-native-picker-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var old = Global.AppPath.LogoesFolder; Global.AppPath.LogoesFolder = root + Path.DirectorySeparatorChar;
        var owner = new Window { Width = 1000, Height = 800 }; owner.Show();
        try
        {
            using var bitmap = new SKBitmap(8, 8); bitmap.Erase(SKColors.Blue); using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            var bytes = png.ToArray(); await File.WriteAllBytesAsync(Path.Combine(root, "icon.png"), bytes);
            var service = new Resources([new("icon.png", "icon.png", WMResourceKind.Logo, true, "data:image/png;base64," + Convert.ToBase64String(bytes)),
                new("missing.png", "missing.png", WMResourceKind.Logo, true, null)]);
            var choosing = NativeResourcePicker.PickAsync(owner, InspectorResourceKind.Image, service);
            await Until(() => owner.OwnedWindows.Any()); var dialog = Assert.Single(owner.OwnedWindows);
            await Until(() => dialog.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "选择图片 icon.png"));
            Assert.DoesNotContain(dialog.GetVisualDescendants().OfType<Button>(), button => (AutomationProperties.GetName(button) ?? "").StartsWith("删除资源"));
            var placeholder = ByName<Button>(dialog, "选择图片 missing.png");
            await Until(() => placeholder.Bounds.Width > 100);
            Assert.InRange(Math.Abs(((Border)placeholder.Content!).Bounds.Width - placeholder.Bounds.Width), 0, 2);
            Click(dialog, "选择图片 icon.png"); Assert.Equal(Path.Combine(root, "icon.png"), await choosing); Assert.Equal(1, service.ListCalls);
            service.WaitForCancellation = true; choosing = NativeResourcePicker.PickAsync(owner, InspectorResourceKind.Image, service);
            await Until(() => owner.OwnedWindows.Any()); dialog = Assert.Single(owner.OwnedWindows);
            await Until(() => service.ListCalls == 2); dialog.Close(null); Assert.Null(await choosing); Assert.True(service.Cancelled);
        }
        finally { owner.Close(); Global.AppPath.LogoesFolder = old; Directory.Delete(root, true); }
    }

    private static WMCanvas Document()
    {
        var canvas = new WMCanvas { LayoutSchemaVersion = 2, Name = "资源选择", CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }, ImageProperties = new() { Show = false } };
        canvas.Children.Add(new WMText { ID = "TEXT", FontFamily = "original.ttf", FontSize = 3, Exifs = [new() { Prefix = "文字" }], Style = new() { Position = WMPosition.Absolute } });
        canvas.Children.Add(new WMLogo { ID = "LOGO", AutoSetLogo = true, Style = new() { Position = WMPosition.Absolute } }); return canvas;
    }
    private static Window Show(TemplateInspector view, WMTemplateEditorState editor) { view.Display(editor); var window = new Window { Width = 350, Height = 950, Content = view }; window.Show(); return window; }
    private static T ByName<T>(Control control, string name) where T : Control => Assert.Single(control.GetVisualDescendants().OfType<T>(), item => AutomationProperties.GetName(item) == name);
    private static void Click(Control control, string name) => ByName<Button>(control, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Until(Func<bool> ready) { var end = DateTime.UtcNow.AddSeconds(10); while (!ready() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(ready()); }
    private static async Task Settled(MainWindow window) => await Until(() => ((Task)typeof(MainWindow).GetField("renderTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!).IsCompleted);
    private sealed class Resources(IReadOnlyList<WMResourceItem> items) : IWMResourceLibraryService
    {
        public int ListCalls; public bool WaitForCancellation; public bool Cancelled;
        public async Task<IReadOnlyList<WMResourceItem>> ListAsync(WMResourceKind kind, CancellationToken token = default)
        { ListCalls++; Assert.Equal(WMResourceKind.Logo, kind); if (WaitForCancellation) { try { await Task.Delay(Timeout.Infinite, token); } catch (OperationCanceledException) { Cancelled = true; throw; } } return items; }
        public Task<WMResourceResult> ImportAsync(WMResourceKind kind, string fileName, Stream content, CancellationToken token = default) => throw new NotSupportedException();
        public Task<WMResourceResult> DownloadFontAsync(string fontName, CancellationToken token = default) => throw new NotSupportedException();
        public Task<WMResourceResult> DeleteAsync(WMResourceKind kind, string id, CancellationToken token = default) => throw new NotSupportedException();
    }
}
