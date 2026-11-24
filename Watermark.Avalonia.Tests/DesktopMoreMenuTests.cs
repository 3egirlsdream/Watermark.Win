using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopMoreMenuTests
{
    [AvaloniaTheory]
    [InlineData(640, 0)]
    [InlineData(250, 11)]
    public async Task MoreMenu_RestoresOriginalCommandsIconsAndAlignment_WithoutRemovingRecentSessions(int height, int scrollbar)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-more", Guid.NewGuid().ToString("N"));
        var window = new PhotoWorkspaceWindow(workingRoot: root) { Width = 1000, MinHeight = 200, Height = height }; window.Show();
        try
        {
            var more = window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "更多");
            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout();
            var menu = more.ContextMenu!; var items = menu.Items.OfType<MenuItem>().Where(item => item.IsVisible).ToArray();
            Assert.Equal(new[] { "新建模板", "我的模板", "模板市场", "图标库" }, items.Take(4).Select(item => item.Header as string));
            foreach (var name in new[] { "注册账号", "注销账号", "设置", "官网", "提交反馈", "安卓版", "交流群：836325187", "最近工作台", "新建工作台" })
                Assert.Contains(items, item => item.Header as string == name);
            Assert.Equal(window.FontFamily, menu.FontFamily);
            var panel = Assert.Single(menu.GetVisualDescendants().OfType<Border>(), control => AutomationProperties.GetAutomationId(control) == "desktop-more-menu-panel");
            Assert.True(panel.Bounds.Height <= window.Height - 36);
            Assert.Equal(192.6328125 + scrollbar, panel.Bounds.Width);
            var firstRows = new Dictionary<string, int>
            {
                ["新建模板"] = 8, ["我的模板"] = 48, ["模板市场"] = 88, ["图标库"] = 128,
                ["注册账号"] = 169, ["注销账号"] = 209, ["设置"] = 250, ["官网"] = 290,
                ["提交反馈"] = 330, ["安卓版"] = 370, ["交流群：836325187"] = 411
            };
            foreach (var item in items.Where(item => item.Header is string caption && firstRows.ContainsKey(caption)))
            {
                var icon = Assert.IsType<PhosphorIcon>(item.Icon);
                Assert.Equal(40, item.Bounds.Height); Assert.Equal(24, icon.Bounds.Height);
                Assert.InRange(Math.Abs(icon.TransformToVisual(item)!.Value.M11), .999, 1.001);
                Assert.InRange(Math.Abs(icon.TranslatePoint(new(12, 12), item)!.Value.Y - item.Bounds.Height / 2), 0, 1);
                var caption = item.GetVisualDescendants().OfType<ContentPresenter>().Single(control => control.Name == "PART_HeaderPresenter");
                Assert.InRange(Math.Abs(caption.TranslatePoint(new(0, caption.Bounds.Height / 2), item)!.Value.Y - 20), 0, 1);
                Assert.Equal(firstRows[(string)item.Header!], item.TranslatePoint(default, panel)!.Value.Y);
                Assert.Equal(16, caption.TranslatePoint(default, panel)!.Value.X);
                Assert.Equal(152.6328125, icon.TranslatePoint(default, panel)!.Value.X);
            }
            menu.Close();
        }
        finally
        {
            window.Close(); var end = DateTime.UtcNow.AddSeconds(10);
            while (window.IsVisible && DateTime.UtcNow < end) await Task.Delay(10);
            Assert.False(window.IsVisible); if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    public async Task OriginalLinksAndAccountEntries_UseExistingServicesWithoutSubmittingAccountChanges()
    {
        await using var fixture = await Fixture.OpenAsync();
        fixture.Click("官网"); fixture.Click("提交反馈");
        Assert.Equal(new[] { "https://thankful.top/", "https://github.com/3egirlsdream/Watermark.Win/issues" }, fixture.External.Opened);
        fixture.Click("注册账号"); await UntilAsync(() => AccountDialogs().Any());
        var register = Assert.Single(AccountDialogs()); Assert.Equal(NativeAccountMode.Register, register.Form.Mode);
        Assert.Empty(fixture.Window.OwnedWindows);
        register.RequestClose(); await UntilAsync(() => !AccountDialogs().Any());
        fixture.Click("注销账号"); await UntilAsync(() => AccountDialogs().Any());
        var delete = Assert.Single(AccountDialogs()); Assert.Equal(NativeAccountMode.Delete, delete.Form.Mode); delete.RequestClose();
        await UntilAsync(() => !AccountDialogs().Any()); Assert.Equal(0, fixture.Accounts.Submissions);

        IEnumerable<DesktopAccountDialog> AccountDialogs() =>
            fixture.Window.GetVisualDescendants().OfType<DesktopAccountDialog>();
    }

    [AvaloniaFact]
    public async Task AndroidMenu_OpensTheOriginalImageOnce_AndReleasesItWhenClosed()
    {
        var calls = 0; string? requested = null; var bitmap = NativeImageWindowTests.Pixels();
        await using var fixture = await Fixture.OpenAsync((url, _) => { calls++; requested = url; return Task.FromResult<global::Avalonia.Media.Imaging.Bitmap?>(bitmap); });
        fixture.Click("安卓版"); await UntilAsync(() => fixture.ImageDialogs().Any());
        var dialog = Assert.Single(fixture.ImageDialogs()); await dialog.PendingLoad;
        Assert.Equal("https://cdn.thankful.top/andorid.png", requested); Assert.Equal(1, calls);
        Assert.Empty(fixture.Window.OwnedWindows);
        fixture.Click("安卓版"); Assert.Single(fixture.ImageDialogs()); Assert.Equal(1, calls);
        fixture.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        fixture.Window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(dialog.IsOpen);
        await dialog.DisposeAsync(); await UntilAsync(() => !fixture.ImageDialogs().Any());
        Assert.True(fixture.MoreButton.IsFocused);
        Assert.Equal(1, bitmap.DisposeCalls); Assert.Empty(fixture.External.Opened);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnerClose_DrainsTheAlreadyClosedImageDialogBeforeReleasingTheWorkbench(bool reopen)
    {
        var late = new TaskCompletionSource<global::Avalonia.Media.Imaging.Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pixels = NativeImageWindowTests.Pixels(); var calls = 0;
        await using var fixture = await Fixture.OpenAsync((_, _) => ++calls == 1 ? late.Task : Task.FromResult<global::Avalonia.Media.Imaging.Bitmap?>(NativeImageWindowTests.Pixels()));
        fixture.Click("安卓版"); await UntilAsync(() => fixture.ImageDialogs().Any());
        var dialog = Assert.Single(fixture.ImageDialogs());
        dialog.RequestClose();
        if (reopen)
        {
            fixture.Click("安卓版"); await UntilAsync(() => fixture.ImageDialogs().Any());
            var second = Assert.Single(fixture.ImageDialogs()); Assert.NotSame(dialog, second);
            await second.PendingLoad; second.RequestClose(); await second.DisposeAsync();
        }
        fixture.Window.Close();
        try { Assert.True(fixture.Window.IsVisible); Assert.NotNull(fixture.Window.Content); }
        finally { late.TrySetResult(pixels); }
        await dialog.DisposeAsync(); await UntilAsync(() => !fixture.Window.IsVisible);
        Assert.Equal(1, pixels.DisposeCalls);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < end) await Task.Delay(10);
        Assert.True(condition(), "Native menu operation did not finish");
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-more-actions", Guid.NewGuid().ToString("N"));
        public PhotoWorkspaceWindow Window { get; private set; } = null!;
        public External External { get; } = new();
        public Accounts Accounts { get; } = new();
        public Button MoreButton => Window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "更多");
        public IEnumerable<DesktopCommonImageDialog> ImageDialogs() => Window.GetVisualDescendants().OfType<DesktopCommonImageDialog>().Where(dialog => dialog.IsOpen);
        public static async Task<Fixture> OpenAsync(Func<string, CancellationToken, Task<global::Avalonia.Media.Imaging.Bitmap?>>? loader = null)
        {
            var fixture = new Fixture();
            try
            {
                var services = NativeApplicationServices.Create(new Window(), fixture.Accounts, System.Reflection.DispatchProxy.Create<IWMWorkspaceSessionStore, UnusedSessions>()) with { External = fixture.External };
                fixture.Window = new PhotoWorkspaceWindow(workingRoot: fixture.root, accounts: fixture.Accounts, applicationServices: services, commonImageLoader: loader);
                fixture.Window.Show();
                await UntilAsync(() => typeof(PhotoWorkspaceWindow).GetField("initialized", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(fixture.Window) is true);
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }
        public void Click(string name)
        {
            var item = MoreButton.ContextMenu!.Items.OfType<MenuItem>().Single(item => item.Header as string == name);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Window.UpdateLayout();
        }
        public async ValueTask DisposeAsync()
        {
            if (Window is not null)
            {
                foreach (var owned in Window.OwnedWindows.ToArray()) owned.Close();
                foreach (var dialog in ImageDialogs().ToArray()) dialog.RequestClose();
                Window.Close(); await UntilAsync(() => !Window.IsVisible);
            }
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
    private sealed class External : IWMExternalActionService
    {
        public List<string> Opened { get; } = [];
        public Task OpenUrlAsync(string url) { Opened.Add(url); return Task.CompletedTask; }
        public Task CopyTextAsync(string text) => throw new InvalidOperationException("Unexpected clipboard request");
    }
    private sealed class Accounts : IWMAccountService
    {
        public int Submissions { get; private set; }
        public WMAccountState State { get; } = new(false, null, "", "", null, false, 0, null);
        public event Action? Changed { add { } remove { } }
        public Task RefreshAsync(CancellationToken token = default) => Task.CompletedTask;
        public Task SignOutAsync() => Unexpected();
        public Task<WMAccountResult> LoginAsync(WMLoginRequest request, CancellationToken token) => Unexpected();
        public Task<WMAccountResult> RegisterAsync(WMRegisterRequest request, CancellationToken token) => Unexpected();
        public Task<WMAccountResult> RecoverPasswordAsync(WMRecoverPasswordRequest request, CancellationToken token) => Unexpected();
        public Task<WMAccountResult> ChangePasswordAsync(WMChangePasswordRequest request, CancellationToken token) => Unexpected();
        public Task<WMAccountResult> DeleteAccountAsync(WMDeleteAccountRequest request, CancellationToken token) => Unexpected();
        public Task<WMAccountResult> SendVerificationCodeAsync(string email, CancellationToken token) => Unexpected();
        private Task<WMAccountResult> Unexpected() { Submissions++; throw new InvalidOperationException("The menu must not submit account changes"); }
    }
    public class UnusedSessions : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args) => throw new InvalidOperationException("Unexpected cache-maintenance request");
    }
}
