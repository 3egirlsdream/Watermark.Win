using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileCreateTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "wm-mobile-create-" + Guid.NewGuid().ToString("N"));

    [AvaloniaTheory]
    [InlineData("套用模板", WMWorkspaceMode.Template)]
    [InlineData("照片调色", WMWorkspaceMode.ColorGrade)]
    [InlineData("多帧合成", WMWorkspaceMode.MultiFrame)]
    [InlineData("照片拼图", WMWorkspaceMode.Collage)]
    public async Task EveryCreationMode_UsesTheCanonicalLauncherAndTransfersEachPickedStreamOnce(string name, WMWorkspaceMode mode)
    {
        await using var host = new WMNativeWorkspaceHost(root);
        var source = new Source(); var picker = new Picker(() => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([source]));
        var opened = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var view = new MobileCreateControls(picker, new WMWorkspaceLauncher(host.Sessions, host.Traces), host.Sessions,
            id => { opened.SetResult(id); return Task.CompletedTask; });
        var window = new Window { Width = 390, Height = 844, Content = view }; window.Show();
        try
        {
            Click(view, name); var id = await opened.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var session = await host.Sessions.OpenAsync(id);
            Assert.True(session.IsOpened); Assert.Equal(mode, session.Session!.Mode); Assert.Single(session.Session.Media);
            Assert.Equal(1, picker.Calls); Assert.Equal(1, source.Reads); Assert.Equal(1, source.Disposals);
            await Until(() => !view.IsBusy); Assert.True(await view.CanLeaveAsync());
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(320)]
    [InlineData(430)]
    [InlineData(1000)]
    public void CreationCards_KeepOriginalAssetsProportionsAndCenteredActions(int width)
    {
        var store = new Store(); using var view = new MobileCreateControls(new Picker(() => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([])),
            new WMWorkspaceLauncher(store), store, _ => Task.CompletedTask);
        var window = new Window { Width = width, Height = 1000, Content = view }; window.Show();
        try
        {
            window.UpdateLayout(); var cards = view.GetVisualDescendants().OfType<Button>().Where(button => new[] { "套用模板", "照片调色", "多帧合成", "照片拼图" }.Contains(AutomationProperties.GetName(button))).ToArray();
            Assert.Equal(4, cards.Length);
            foreach (var card in cards)
            {
                var image = Assert.Single(card.GetVisualDescendants().OfType<Image>());
                Assert.NotNull(image.Source); Assert.InRange(Math.Abs(image.Bounds.Height - image.Bounds.Width / 1.5), 0, 1); // Device-pixel rounding.
                Assert.True(card.Bounds.Right <= width - 19); Assert.True(card.Bounds.Width > 100);
                Assert.Equal(VerticalAlignment.Center, card.VerticalContentAlignment);
            }
            Assert.True(ByName(view, "导入照片开始创作").Bounds.Height >= 92);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CancelAndFailure_DoNotLeakSourcesOrCreatePhantomNavigation()
    {
        var store = new Store { FailCreate = true }; var source = new Source();
        var picker = new Picker(() => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([])); var opens = 0;
        using var view = new MobileCreateControls(picker, new WMWorkspaceLauncher(store), store, _ => { opens++; return Task.CompletedTask; });
        var notices = new List<string>(); view.Notice += (text, _) => notices.Add(text);
        var window = new Window { Width = 390, Height = 844, Content = view }; window.Show();
        try
        {
            Click(view, "导入照片开始创作"); Assert.False(view.IsBusy); Assert.Equal(0, opens); Assert.Empty(notices);
            picker.Pick = () => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([source]);
            Click(view, "导入照片开始创作"); await Until(() => !view.IsBusy);
            Assert.Equal(1, source.Disposals); Assert.Equal(0, opens); Assert.Single(notices);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(24, 32)]
    [InlineData(59, 67)]
    public void Header_AlignsLeftAndConsumesTheTopSafeAreaOnlyOnce(double top, double expectedTop)
    {
        var store = new Store(); using var view = new MobileCreateControls(new Picker(() => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([])),
            new WMWorkspaceLauncher(store), store, _ => Task.CompletedTask);
        using var shell = new MobileShell(_ => view); var window = new Window { Width = 390, Height = 844, Content = shell }; window.Show();
        try
        {
            shell.ApplySafeArea(new Thickness(0, top, 0, 34)); window.UpdateLayout();
            var eyebrow = Assert.Single(view.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "轻影工作台");
            var title = Assert.Single(view.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "让照片保留现场感");
            var eyePosition = eyebrow.TranslatePoint(default, shell)!.Value; var titlePosition = title.TranslatePoint(default, shell)!.Value;
            Assert.Equal(expectedTop, eyePosition.Y); Assert.Equal(eyePosition.X, titlePosition.X);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task LatePickerAfterDisposal_ReleasesItsLeaseAndCannotNavigate()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var picker = new Picker(() => pending.Task); var store = new Store(); var opens = 0;
        using var view = new MobileCreateControls(picker, new WMWorkspaceLauncher(store), store, _ => { opens++; return Task.CompletedTask; });
        using var shell = new MobileShell(_ => view); var window = new Window { Width = 390, Height = 844, Content = shell }; window.Show();
        try
        {
            Click(view, "套用模板"); Click(view, "照片调色"); Assert.Equal(1, picker.Calls);
            Assert.False(await view.CanLeaveAsync()); Assert.False(await shell.NavigateAsync(MobileSection.Profile)); Assert.True(shell.TryHandleBack());
            view.Dispose(); var source = new Source(); pending.SetResult([source]); await Until(() => source.Disposals == 1);
            Assert.Equal(0, opens); Assert.Equal(0, store.Creates);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task RecentSessions_RejectLateReloadsAndOpenThePersistedSession()
    {
        var first = new TaskCompletionSource<IReadOnlyList<WMWorkspaceSession>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<IReadOnlyList<WMWorkspaceSession>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new Store(); var queue = new Queue<Task<IReadOnlyList<WMWorkspaceSession>>>([first.Task, second.Task]);
        string? opened = null;
        using var view = new MobileCreateControls(new Picker(() => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([])), new WMWorkspaceLauncher(store), store,
            id => { opened = id; return Task.CompletedTask; });
        var window = new Window { Width = 390, Height = 844, Content = view }; window.Show();
        try
        {
            store.Recent = () => queue.Dequeue();
            var old = view.ReloadRecentAsync(); var latest = view.ReloadRecentAsync();
            second.SetResult([new() { Id = "NEW", TemplateId = "新的会话", UpdatedAtUtc = DateTime.UtcNow }]); await latest;
            first.SetResult([new() { Id = "OLD", TemplateId = "旧的会话", UpdatedAtUtc = DateTime.UtcNow }]); await old;
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "旧的会话");
            Click(view, "继续创作 新的会话"); Assert.Equal("NEW", opened);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ReturningToTheRetainedHome_RefreshesRecentSessions()
    {
        var store = new Store(); IReadOnlyList<WMWorkspaceSession> recent = []; store.Recent = () => Task.FromResult(recent);
        using var home = new MobileCreateControls(new Picker(() => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([])), new WMWorkspaceLauncher(store), store, _ => Task.CompletedTask);
        using var shell = new MobileShell(section => section == MobileSection.Create ? home : new TextBox());
        var window = new Window { Width = 390, Height = 844, Content = shell }; window.Show();
        try
        {
            await shell.NavigateAsync(MobileSection.Templates);
            recent = [new() { Id = "RECENT", TemplateId = "刚创建的会话", UpdatedAtUtc = DateTime.UtcNow }];
            await shell.NavigateAsync(MobileSection.Create);
            Assert.Same(home, shell.CurrentPage); Assert.NotNull(ByName(home, "继续创作 刚创建的会话"));
        }
        finally { window.Close(); }
    }

    private static Button ByName(Control owner, string name) => Assert.Single(owner.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name);
    private static void Click(Control owner, string name) => ByName(owner, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Until(Func<bool> ready) { var end = DateTime.UtcNow.AddSeconds(15); while (!ready() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(ready()); }
    private sealed class Picker(Func<Task<IReadOnlyList<IWMPhotoImportSource>>> pick) : IWMPhotoPicker
    {
        public int Calls; public Func<Task<IReadOnlyList<IWMPhotoImportSource>>> Pick = pick;
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken cancellationToken = default, WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker)
        { Calls++; return Pick(); }
    }
    private sealed class Source : IWMPhotoImportSource
    {
        public int Reads, Disposals; public string DisplayName => "mobile.png"; public string? MimeType => "image/png";
        public ValueTask<Stream> OpenReadAsync(CancellationToken token)
        { Reads++; using var bitmap = new SKBitmap(64, 48); bitmap.Erase(SKColors.CornflowerBlue); using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100); return ValueTask.FromResult<Stream>(new MemoryStream(png.ToArray())); }
        public ValueTask DisposeAsync() { Disposals++; return ValueTask.CompletedTask; }
    }
    private sealed class Store : IWMWorkspaceSessionStore
    {
        public int Creates; public bool FailCreate; public Func<Task<IReadOnlyList<WMWorkspaceSession>>> Recent = () => Task.FromResult<IReadOnlyList<WMWorkspaceSession>>([]);
        public IDisposable AcquireLease(string id) => throw new NotSupportedException();
        public string GetSessionDirectory(string id) => throw new NotSupportedException();
        public Task<string> CreateAsync(WMWorkspaceCreateRequest request, CancellationToken token = default) => throw new NotSupportedException();
        public Task<string> CreateAsync(WMWorkspaceMode mode, IReadOnlyList<IWMPhotoImportSource> sources, string? templateId = null, CancellationToken token = default, string? returnPath = null)
        { Creates++; if (FailCreate) throw new IOException("无法创建会话"); return Task.FromResult("SESSION"); }
        public Task<WMWorkspaceOpenResult> OpenAsync(string id, CancellationToken token = default) => Task.FromResult(WMWorkspaceOpenResult.Opened(new WMWorkspaceSession { Id = id }));
        public Task<WMWorkspaceOpenResult> RecoverAsync(string id, WMWorkspaceRecoveryAction action, IReadOnlyList<string> affected, CancellationToken token = default) => throw new NotSupportedException();
        public Task SaveAsync(WMWorkspaceSession session, CancellationToken token = default) => throw new NotSupportedException();
        public Task DeleteAsync(string id) => Task.CompletedTask;
        public Task<IReadOnlyList<WMWorkspaceSession>> ListRecentAsync(int take = 5, CancellationToken token = default) => Recent();
        public Task CleanupExpiredAsync(CancellationToken token = default) => Task.CompletedTask;
    }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
