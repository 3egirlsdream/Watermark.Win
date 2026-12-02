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

public sealed class DesktopHelpAndAccountMenuTests
{
    [AvaloniaFact]
    public async Task OriginalLinksAndAccountEntries_UseExistingServicesWithoutSubmittingAccountChanges()
    {
        await using var fixture = await Fixture.OpenAsync();
        fixture.Click("官方网站"); fixture.Click("提交反馈");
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
        Assert.True(fixture.DefaultMenuButton.IsFocused);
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
        public Button DefaultMenuButton => Window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "desktop-titlebar-menu-file");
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
            var menu = name is "注册账号" or "注销账号" ? "desktop-titlebar-menu-manage" : "desktop-titlebar-menu-help";
            DesktopMenuTestAccess.Invoke(Window, menu, name);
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
