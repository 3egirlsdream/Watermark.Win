using Avalonia;
using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopToolbarTests
{
    [AvaloniaTheory]
    [InlineData(1000)]
    [InlineData(1120)]
    [InlineData(1360)]
    public async Task TitleMenusRemainAccessibleAtSupportedWindowWidths(int width)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-toolbar", Guid.NewGuid().ToString("N"));
        var window = new PhotoWorkspaceWindow(workingRoot: root) { Width = width };
        try
        {
            window.Show(); window.UpdateLayout();
            foreach (var name in new[] { "文件", "模板", "图片", "视图", "帮助" })
            {
                var button = ByName(window, name);
                Assert.True(button.IsEffectivelyVisible && button.Bounds.Width > 0);
                Assert.NotNull(button.ContextMenu);
                Assert.InRange(button.TranslatePoint(default, window)!.Value.X, 0, width - button.Bounds.Width);
            }
        }
        finally
        {
            window.Close();
            var end = DateTime.UtcNow.AddSeconds(10);
            while (window.IsVisible && DateTime.UtcNow < end) await Task.Delay(10);
            Assert.False(window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static Button ByName(Control parent, string name)
    {
        var toolbar = Assert.Single(parent.GetVisualDescendants(), control =>
            AutomationProperties.GetAutomationId(control) == "desktop-workspace-toolbar");
        return Assert.Single(toolbar.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name);
    }

    [AvaloniaFact]
    public async Task PointerHoverPreservesTitleMenuFocusAndPreview()
    {
        await using var fixture = await WorkbenchFixture.OpenAsync();
        var window = fixture.Window;
        window.Width = 982;
        window.UpdateLayout();
        window.MouseMove(new Point(530, 150));
        var menu = ByName(window, "模板");
        Assert.True(menu.Focus(NavigationMethod.Tab));
        var before = menu.Bounds;
        var metrics = fixture.Host.Metrics.Snapshot().Calls;
        window.MouseMove(menu.TranslatePoint(new Rect(menu.Bounds.Size).Center, window)!.Value);
        window.UpdateLayout();
        Assert.True(menu.IsFocused);
        Assert.Equal(before, menu.Bounds);
        Assert.Equal(metrics, fixture.Host.Metrics.Snapshot().Calls);
    }

    [AvaloniaFact]
    public async Task WorkbenchMenu_RemovesSelectedMediaWithoutHistory()
    {
        await using var fixture = await WorkbenchFixture.OpenAsync();
        var controller = fixture.Host.Controller;
        var prior = controller.State;
        var media = Assert.Single(prior.Media);
        Assert.True(media.IsSelected);
        DesktopMenuTestAccess.Invoke(fixture.Window, "desktop-titlebar-menu-media", "移除选中图片");
        await UntilAsync(() => controller.State.Media.Count == 0);
        Assert.False(controller.State.CanUndo);
        Assert.False(controller.State.CanRedo);
        Assert.Empty(controller.State.History);
    }

    [AvaloniaFact]
    public async Task EmptyWorkspace_ClearsPhotoPresentationAndReleasesPreviewSurfaces()
    {
        await using var fixture = await WorkbenchFixture.OpenAsync();
        var host = fixture.Host;
        var controller = host.Controller;
        var before = controller.State;
        var photo = Assert.Single(before.Media);
        await UntilAsync(() => fixture.Field<string?>("displayedUrl") == before.PreviewUrl);
        await controller.SetCompareOriginalAsync(true);
        var original = controller.State.PreviewUrl;
        Assert.NotEqual(before.PreviewUrl, original);
        await UntilAsync(() => fixture.Field<string?>("displayedUrl") == original);
        var metrics = PhotoStages();

        var firstEmpty = new TaskCompletionSource<WMWorkspaceState>(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.Changed += ObserveEmpty;
        try
        {
            await controller.RemoveMediaAsync([photo.Id]);
            var empty = await firstEmpty.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Null(empty.CurrentMediaId);
            Assert.Null(empty.PreviewUrl);
            Assert.Equal(WMWorkspacePreviewPresentation.Empty, empty.PreviewPresentation);
            Assert.Equal(WMWorkspaceActivity.Idle, empty.Activity);
            Assert.False(empty.IsComparingOriginal);
            Assert.Empty(controller.State.Media);
            Assert.Null(controller.GetMediaPreviewUrl(photo.Id));
            Assert.False(host.Surfaces.TryGet(original!, out _));
            Assert.False(host.Surfaces.TryGet(before.PreviewUrl!, out _));
            Assert.Equal(0, host.Surfaces.Count);
            await UntilAsync(() => fixture.Field<Button>("emptyPreview").IsEffectivelyVisible);
            Assert.Null(fixture.Field<string?>("displayedUrl"));
            Assert.Equal(metrics, PhotoStages());
        }
        finally { controller.Changed -= ObserveEmpty; }

        void ObserveEmpty(WMWorkspaceState value)
        {
            if (value.Media.Count == 0) firstEmpty.TrySetResult(value);
        }
        long[] PhotoStages()
        {
            var calls = host.Metrics.Snapshot().Calls;
            return [calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode), calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay),
                calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode)];
        }
    }

    private static WMCanvas Document(string name, string background) => new()
    {
        ID = "WORKSPACE-TOOLBAR-TEMPLATE", Name = name, BackgroundColor = background, LayoutSchemaVersion = 2,
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 240, ReferenceHeight = 180 },
        ImageProperties = new() { Show = false }
    };

    private static T Field<T>(object owner, string field) =>
        (T)owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static void Click(Control control) => control.RaiseEvent(new RoutedEventArgs(control is MenuItem ? MenuItem.ClickEvent : Button.ClickEvent));
    private static async Task UntilAsync(Func<bool> ready)
    {
        var end = DateTime.UtcNow.AddSeconds(15);
        while (!ready() && DateTime.UtcNow < end) await Task.Delay(10);
        Assert.True(ready(), "Native workspace operation did not finish");
    }
    private sealed class WorkbenchFixture : IAsyncDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-toolbar-workspace", Guid.NewGuid().ToString("N"));
        public PhotoWorkspaceWindow Window { get; private set; } = null!;
        public WMNativeWorkspaceHost Host { get; private set; } = null!;
        private static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        public static async Task<WorkbenchFixture> OpenAsync()
        {
            var fixture = new WorkbenchFixture();
            try
            {
                fixture.Window = new PhotoWorkspaceWindow(workingRoot: fixture.root); fixture.Window.Show();
                await UntilAsync(() => (bool)typeof(PhotoWorkspaceWindow).GetField("initialized", Private)!.GetValue(fixture.Window)!);
                fixture.Host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", Private)!.GetValue(fixture.Window)!;
                using var bitmap = new SKBitmap(400, 300);
                for (var y = 0; y < bitmap.Height; y++) for (var x = 0; x < bitmap.Width; x++) bitmap.SetPixel(x, y, new SKColor((byte)(x % 256), (byte)(y % 256), 100));
                using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100); var bytes = png.ToArray();
                await fixture.Host.Controller.ImportMediaAsync([new WMPhotoImportSource("synthetic.png", _ => Task.FromResult<Stream>(new MemoryStream(bytes, false)))]);
                var watermark = WMWorkspaceTemplateEdit.FromCanvas(Document("工具栏水印", "#FF405070"));
                await fixture.Host.Controller.CommitTemplateAsync(watermark, WMApplyScope.Current);
                fixture.Window.UpdateLayout();
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }
        public T Field<T>(string name) => DesktopToolbarTests.Field<T>(Window, name);
        public async ValueTask DisposeAsync()
        {
            if (Window is not null) { Window.Close(); await UntilAsync(() => !Window.IsVisible); }
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
