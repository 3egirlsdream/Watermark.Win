using System.Reflection;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativePreferencesTests
{
    [Fact]
    public async Task ResourceDownloads_UseTheChosenDirectories_AndReuseTheSharedDownloadImplementation()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-native-downloads", Guid.NewGuid().ToString("N")); var paths = Paths(root);
        var png = Convert.FromBase64String(PngData(SKColors.Gold).Split(',')[1]); using var zipBytes = new MemoryStream();
        using (var zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, true)) { using var entry = zip.CreateEntry("logo.png").Open(); entry.Write(png); }
        var handler = new DownloadHandler(zipBytes.ToArray()); using var http = new HttpClient(handler); var api = new APIHelper(); typeof(APIHelper).GetField("client", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(api, http);
        try
        {
            await api.DownloadLogoes(paths.LogoesFolder); Assert.Equal(png, await File.ReadAllBytesAsync(Path.Combine(paths.LogoesFolder, "logo.png"))); Assert.Equal(1, handler.Calls);
            await api.DownloadLogoes(paths.LogoesFolder); Assert.Equal(1, handler.Calls);
            var service = new WMResourceLibraryService(api, paths); Assert.True((await service.DownloadFontAsync("native-test.ttf")).Succeeded); Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(Path.Combine(paths.FontFolder, "native-test.ttf"))); Assert.Equal(2, handler.Calls);
            var sessions = DispatchProxy.Create<IWMWorkspaceSessionStore, SessionProxy>(); var cache = new WMCacheMaintenanceService(sessions, api, pathConfiguration: paths); Assert.True((await cache.ClearAsync(WMCacheArea.LogoLibrary)).Succeeded); Assert.Equal(3, handler.Calls); Assert.Equal(png, await File.ReadAllBytesAsync(Path.Combine(paths.LogoesFolder, "logo.png")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    private sealed class DownloadHandler(byte[] logos) : HttpMessageHandler
    {
        public int Calls;
        public Func<CancellationToken, Task<HttpResponseMessage>>? Respond { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { Calls++; return Respond?.Invoke(token) ?? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(request.RequestUri!.AbsolutePath.EndsWith(".zip", StringComparison.Ordinal) ? logos : [1, 2, 3, 4]) }); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LogoLibrary_StartupAndFirstVisitShareThePackAndPreserveExistingImages(bool existingLibrary)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-logo-bootstrap", Guid.NewGuid().ToString("N"));
        var paths = Paths(root);
        var preset = Convert.FromBase64String(PngData(SKColors.Blue).Split(',')[1]);
        var personal = Convert.FromBase64String(PngData(SKColors.Red).Split(',')[1]);
        var archive = LogoArchive(preset, preset);
        var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new DownloadHandler(archive) { Respond = token => response.Task.WaitAsync(token) };
        using var http = new HttpClient(handler);
        var api = new APIHelper();
        typeof(APIHelper).GetField("client", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(api, http);
        try
        {
            Directory.CreateDirectory(paths.LogoesFolder);
            if (existingLibrary)
            {
                await File.WriteAllBytesAsync(Path.Combine(paths.LogoesFolder, "personal.png"), personal);
                await File.WriteAllBytesAsync(Path.Combine(paths.LogoesFolder, "brand.png"), personal);
            }
            var workbench = new WMResourceLibraryService(api, paths, installDefaultLogos: true);
            var picker = new WMResourceLibraryService(api, paths, installDefaultLogos: true);
            var startup = workbench.EnsureDefaultLogosAsync();
            var opening = picker.ListAsync(WMResourceKind.Logo);
            Assert.False(opening.IsCompleted);
            response.SetResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) });
            await startup;
            var items = await opening;
            Assert.Equal(existingLibrary ? 3 : 2, items.Count);
            Assert.All(items, item => Assert.StartsWith("data:image/", item.PreviewUrl));
            Assert.Equal(existingLibrary ? personal : preset, await File.ReadAllBytesAsync(Path.Combine(paths.LogoesFolder, "brand.png")));

            foreach (var item in items) Assert.True((await picker.DeleteAsync(WMResourceKind.Logo, item.Id)).Succeeded);
            var reopened = new WMResourceLibraryService(api, paths, installDefaultLogos: true);
            Assert.Empty(await reopened.ListAsync(WMResourceKind.Logo));
            Assert.Equal(1, handler.Calls);
        }
        finally
        {
            response.TrySetCanceled();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task LogoLibrary_RetriesOnOpenAndKeepsLocalImagesAvailableOffline()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-logo-retry", Guid.NewGuid().ToString("N"));
        var paths = Paths(root);
        var png = Convert.FromBase64String(PngData(SKColors.Blue).Split(',')[1]);
        var handler = new DownloadHandler(LogoArchive(png))
        {
            Respond = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))
        };
        using var http = new HttpClient(handler);
        var api = new APIHelper();
        typeof(APIHelper).GetField("client", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(api, http);
        var library = new WMResourceLibraryService(api, paths, installDefaultLogos: true);
        try
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => library.ListAsync(WMResourceKind.Logo));
            using var image = new MemoryStream(png);
            Assert.True((await library.ImportAsync(WMResourceKind.Logo, "custom.png", image)).Succeeded);
            var local = Assert.Single(await library.ListAsync(WMResourceKind.Logo));
            handler.Respond = null;
            var items = await library.ListAsync(WMResourceKind.Logo);
            Assert.Equal(2, items.Count);
            Assert.Contains(local, items);
            Assert.Contains(items, item => item.Id == "brand.png");
            Assert.Equal(3, handler.Calls);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("offline")]
    [InlineData("invalid-archive")]
    [InlineData("no-icons")]
    [InlineData("corrupt-icon")]
    [InlineData("cancelled")]
    public async Task CacheMaintenance_LogoResetLeavesExistingFilesIntactUntilAUsableDownload(string interruption)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-logo-reset", Guid.NewGuid().ToString("N"));
        var paths = Paths(root);
        paths.LogoesFolder += Path.DirectorySeparatorChar;
        var oldLogo = Path.Combine(paths.LogoesFolder, "personal.png");
        var oldBytes = Convert.FromBase64String(PngData(SKColors.Red).Split(',')[1]);
        var newBytes = Convert.FromBase64String(PngData(SKColors.Blue).Split(',')[1]);
        using var legacyLogo = new SKBitmap(4, 4);
        legacyLogo.Erase(SKColors.Gold);
        using var legacyData = legacyLogo.Encode(SKEncodedImageFormat.Jpeg, 85);
        var legacyBytes = legacyData.ToArray();
        var validArchive = LogoArchive(newBytes, legacyBytes);
        var handler = new DownloadHandler(validArchive);
        using var http = new HttpClient(handler);
        var api = new APIHelper();
        typeof(APIHelper).GetField("client", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(api, http);
        var sessions = DispatchProxy.Create<IWMWorkspaceSessionStore, SessionProxy>();
        var cache = new WMCacheMaintenanceService(sessions, api, pathConfiguration: paths);
        using var resetCancellation = new CancellationTokenSource();
        var downloadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.Respond = token => { downloadStarted.TrySetResult(); return response.Task.WaitAsync(token); };
        try
        {
            Directory.CreateDirectory(paths.LogoesFolder);
            await File.WriteAllBytesAsync(oldLogo, oldBytes);
            var reset = cache.ClearAsync(WMCacheArea.LogoLibrary, resetCancellation.Token);
            await downloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var preservedWhileDownloading = File.Exists(oldLogo);
            if (interruption == "cancelled") resetCancellation.Cancel();
            else response.SetResult(interruption switch
            {
                "offline" => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
                "invalid-archive" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) },
                "corrupt-icon" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(LogoArchive([1, 2, 3])) },
                _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(LogoArchive(null)) }
            });
            var failed = await reset.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(preservedWhileDownloading);
            Assert.False(failed.Succeeded);
            Assert.Equal(oldBytes.LongLength, failed.Summary.LogoBytes);
            Assert.Equal(oldBytes, await File.ReadAllBytesAsync(oldLogo));
            Assert.Equal("logos", Path.GetFileName(Assert.Single(Directory.GetDirectories(root))));

            var retryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var retryResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            handler.Respond = token => { retryStarted.TrySetResult(); return retryResponse.Task.WaitAsync(token); };
            var retry = cache.ClearAsync(WMCacheArea.LogoLibrary);
            await retryStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var resources = new WMResourceLibraryService(api, paths);
            await using var importStream = new MemoryStream(oldBytes);
            var import = resources.ImportAsync(WMResourceKind.Logo, "new-personal.png", importStream);
            var importWaitedForReset = !import.IsCompleted;
            retryResponse.SetResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(validArchive) });
            var retried = await retry.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True((await import.WaitAsync(TimeSpan.FromSeconds(5))).Succeeded);
            Assert.True(importWaitedForReset);
            Assert.True(retried.Succeeded, retried.Message);
            Assert.False(File.Exists(oldLogo));
            Assert.Equal(newBytes, await File.ReadAllBytesAsync(Path.Combine(paths.LogoesFolder, "brand.png")));
            Assert.Equal(legacyBytes, await File.ReadAllBytesAsync(Path.Combine(paths.LogoesFolder, "legacy.png")));
            var imported = Assert.Single(await resources.ListAsync(WMResourceKind.Logo), item => item.Id is not ("brand.png" or "legacy.png"));
            Assert.Equal(oldBytes, await File.ReadAllBytesAsync(Path.Combine(paths.LogoesFolder, imported.Id)));
            Assert.Equal(newBytes.LongLength + legacyBytes.LongLength + oldBytes.LongLength, (await cache.MeasureAsync()).LogoBytes);
            Assert.Equal("logos", Path.GetFileName(Assert.Single(Directory.GetDirectories(root))));
        }
        finally
        {
            response.TrySetCanceled();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static byte[] LogoArchive(byte[]? logo, byte[]? legacy = null)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
        {
            if (logo is not null)
            {
                using var entry = zip.CreateEntry("brand.png").Open();
                entry.Write(logo);
            }
            if (legacy is not null)
            {
                using var entry = zip.CreateEntry("legacy.png").Open();
                entry.Write(legacy);
            }
        }
        return bytes.ToArray();
    }

    [AvaloniaFact]
    public async Task Membership_UsesSelectedPlanOnce_OpensNoSecondCheckout_AndClosesAfterPaid()
    {
        var pending = new TaskCompletionSource<WMMembershipResult>(); var membership = new Membership { Purchase = _ => pending.Task };
        var opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var external = new External { Open = _ => opening.Task };
        var clock = new Clock(); var window = new MembershipWindow(membership, new Accounts(), external, clock); window.Show();
        try
        {
            Click(window, "会员套餐 季度会员"); var purchase = Button(window, "前往支付宝付款"); Click(purchase); Click(purchase);
            Assert.Equal("quarter", Assert.Single(membership.Purchased)); window.Close(); Assert.True(window.IsVisible);
            pending.SetResult(new(WMMembershipPaymentState.Pending, "等待支付", "ORDER-1", "https://pay.example.test/1"));
            await WaitAsync(() => clock.Waiting.Count == 1); Assert.Empty(external.Opened); Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text?.Contains("ORDER-1") == true);
            Assert.NotEmpty(((StackPanel)purchase.Content!).Children.OfType<PhosphorIcon>());
            Click(window, "重新打开支付页"); Assert.Equal("https://pay.example.test/1", Assert.Single(external.Opened));
            var paid = 0; window.Paid += () => paid++; membership.Query = _ => Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Paid, "完成")); clock.Tick();
            await WaitAsync(() => !window.IsVisible); Assert.Equal(1, paid); Assert.Equal("ORDER-1", Assert.Single(membership.Queried)); Assert.True(clock.LastToken.IsCancellationRequested);
        }
        finally { opening.TrySetResult(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task Membership_FailureCanBeRetried_AndClosingRejectsALatePaidResponse()
    {
        var membership = new Membership { Purchase = _ => Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Failed, "创建失败")) };
        var clock = new Clock(); var window = new MembershipWindow(membership, new Accounts(), new External(), clock); window.Show(); var paid = 0; window.Paid += () => paid++;
        try
        {
            Click(window, "前往支付宝付款"); Assert.True(Button(window, "前往支付宝付款").IsEnabled); Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "创建失败");
            membership.Purchase = _ => Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Pending, "等待", "ORDER", "https://pay.example.test/1"));
            var late = new TaskCompletionSource<WMMembershipResult>(); membership.Query = _ => late.Task; Click(window, "前往支付宝付款"); clock.Tick(); await WaitAsync(() => membership.Queried.Count == 1);
            window.Close(); Assert.False(window.IsVisible); Assert.True(clock.LastToken.IsCancellationRequested); late.SetResult(new(WMMembershipPaymentState.Paid, "完成")); await Task.Delay(20); Assert.Equal(0, paid);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Membership_UnauthenticatedUserReturnsToLogin_WithoutCreatingAnOrder()
    {
        var membership = new Membership(); var window = new MembershipWindow(membership, new Accounts(false), new External()); var requested = 0; window.LoginRequested += () => requested++; window.Show();
        try { Click(window, "前往支付宝付款"); Assert.Equal(1, requested); Assert.Empty(membership.Purchased); Assert.False(window.IsVisible); }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Membership_TerminalOrderStopsPolling_AndPlanChangeClearsPreviousOrder()
    {
        var membership = new Membership(); var clock = new Clock(); var window = new MembershipWindow(membership, new Accounts(), new External(), clock); window.Show();
        try
        {
            Click(window, "前往支付宝付款"); membership.Query = _ => Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Cancelled, "订单取消", "ORDER")); clock.Tick();
            await WaitAsync(() => window.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "重新创建订单" && button.IsEnabled)); Assert.True(clock.LastToken.IsCancellationRequested);
            Click(window, "会员套餐 月度会员"); Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "刷新状态"); Assert.True(Button(window, "前往支付宝付款").IsEnabled);
            Assert.All(window.GetVisualDescendants().OfType<Button>(), button => Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Preferences_LoadingSpinnerStopsWhenLeavingWithAReadInFlight()
    {
        var response = new TaskCompletionSource<WMAppSettingsState>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var view = Preferences(settings: new Settings { Load = _ => response.Task });
        var window = new Window { Content = view, Width = 1100, Height = 760 };
        window.Show();
        try
        {
            Assert.Empty(Animated());
            var loading = view.LoadAsync();
            Assert.Single(Animated());
            view.Deactivate();
            Assert.Empty(Animated());
            response.SetResult(new WMAppSettingsState(true, 2, 4, true));
            await loading;
            Assert.Empty(Animated());
        }
        finally
        {
            response.TrySetCanceled();
            window.Close();
        }

        IEnumerable<Control> Animated() => view.GetVisualDescendants().OfType<Control>()
            .Where(control => control.Classes.Contains("diagnostic-spinner"));
    }

    [AvaloniaFact]
    public async Task Preferences_LoadsAndSavesSharedSettings_AndKeepsSliderAndNumberSynchronized()
    {
        var settings = new Settings(); using var view = Preferences(settings: settings); var window = new Window { Content = view, Width = 1100, Height = 760 }; window.Show();
        try
        {
            await view.LoadAsync(); var number = Assert.Single(view.GetVisualDescendants().OfType<NumericUpDown>()); var slider = Assert.Single(view.GetVisualDescendants().OfType<Slider>());
            Assert.Equal(4, number.Maximum); number.Value = 2; Assert.Equal(2, slider.Value); slider.Value = 3; Assert.Equal(3, number.Value);
            window.UpdateLayout(); var thumb = Assert.Single(slider.GetVisualDescendants().OfType<global::Avalonia.Controls.Primitives.Thumb>());
            var top = thumb.TranslatePoint(new global::Avalonia.Point(0, 0), slider)!.Value.Y;
            Assert.InRange(top, 0, slider.Bounds.Height); Assert.InRange(top + thumb.Bounds.Height, 0, slider.Bounds.Height);
            view.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = false; Click(view, "保存处理设置"); Assert.Equal((false, 3), settings.Saved);
            Assert.All(view.GetVisualDescendants().OfType<Button>(), button => Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment));
            window.Width = 850; await Task.Delay(20); window.UpdateLayout(); var cardGrid = Assert.Single(view.GetVisualDescendants().OfType<Grid>(), grid => grid.MaxWidth == 680); Assert.Single(cardGrid.ColumnDefinitions);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Preferences_ConfirmationProtectsResetsAndPrivacy_AndSuccessfulResetInvalidatesItsOwner()
    {
        var settings = new Settings(); var cache = new Cache(); var confirmed = false;
        using var view = Preferences(settings: settings, cache: cache, confirm: (_, _) => Task.FromResult(confirmed)); var window = new Window { Content = view, Width = 1100, Height = 900 }; window.Show();
        try
        {
            await view.LoadAsync();
            var reset = Button(view, "重置图标库");
            reset.Focus();
            Click(reset);
            Assert.Same(reset, Button(view, "重置图标库"));
            Assert.Same(reset, window.FocusManager!.GetFocusedElement());
            Click(view, "撤回本地隐私授权"); Assert.Empty(cache.Cleared); Assert.Equal(0, settings.Revoked);
            var invalidated = new List<WMCacheArea>(); view.CacheCleared += area => { invalidated.Add(area); return Task.CompletedTask; }; confirmed = true;
            Click(view, "重置图标库"); Assert.Equal(WMCacheArea.LogoLibrary, Assert.Single(cache.Cleared)); Assert.Equal(cache.Cleared, invalidated);
            Click(view, "撤回本地隐私授权"); Assert.Equal(1, settings.Revoked);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Preferences_ConnectsUpdateAndHelpCommands_ToTheExistingServices()
    {
        var download = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var updates = new Updates { Download = download.Task }; var external = new External(); using var view = Preferences(updates: updates, external: external); var window = new Window { Content = view, Width = 1100, Height = 900 }; window.Show();
        try
        {
            await view.LoadAsync();
            var action = Button(view, "检查更新");
            var progress = Assert.Single(view.GetVisualDescendants().OfType<ProgressBar>(), bar =>
                AutomationProperties.GetAutomationId(bar) == "settings-version-progress");
            Click(action);
            await WaitAsync(() => AutomationProperties.GetName(action) == "立即更新");
            Assert.Same(action, Button(view, "立即更新"));
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(), button =>
                AutomationProperties.GetName(button)?.StartsWith("获取版本", StringComparison.Ordinal) == true);
            Assert.False(progress.IsVisible);

            Click(action);
            await WaitAsync(() => progress.IsVisible);
            Assert.Equal(1, updates.Started);
            Assert.Same(action, Button(view, "取消下载"));
            Assert.True(progress.IsIndeterminate);
            updates.SetDownloadProgress(40);
            await WaitAsync(() => progress.Value == 40);
            Assert.False(progress.IsIndeterminate);
            download.SetResult();
            await view.PendingAction;
            await WaitAsync(() => !progress.IsVisible);

            Click(view, "交流群：836325187"); Assert.Equal("836325187", Assert.Single(external.Copied));
            Click(view, "用户协议"); Assert.Equal("https://thankful.top/protocol", Assert.Single(external.Opened));
        }
        finally { download.TrySetResult(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task Preferences_CancelsDownloadAndLetsTheSameButtonRetry()
    {
        var unfinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var updates = new Updates { Download = unfinished.Task };
        await updates.CheckAsync();
        using var view = Preferences(updates: updates);
        var window = new Window { Content = view, Width = 1100, Height = 900 };
        window.Show();
        try
        {
            await view.LoadAsync();
            var action = Button(view, "立即更新");
            Click(action);
            await WaitAsync(() => AutomationProperties.GetName(action) == "取消下载");
            var firstDownload = view.PendingAction;
            Click(action);
            await firstDownload.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, updates.Cancelled);
            Assert.Equal("更新下载已取消。", updates.State.Message);
            Assert.Same(action, Button(view, "立即更新"));

            Click(action);
            Assert.Equal(2, updates.Started);
            unfinished.SetResult();
            await view.PendingAction.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(100, updates.State.DownloadProgress);
        }
        finally { unfinished.TrySetResult(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task ResourceLibrary_DownloadsCloudFont_AndConfirmsInstalledResourceDeletion()
    {
        var resources = new Resources { Items = [new("font.otf", "font.otf", WMResourceKind.Font, false)] }; var confirmed = false;
        using var view = new ResourceLibraryControls(resources, (_, _) => Task.FromResult(confirmed)); var window = new Window { Content = view, Width = 1100, Height = 700 }; window.Show();
        try
        {
            await view.SelectKindAsync(WMResourceKind.Font); Click(view, "下载字体 font.otf"); await WaitAsync(() => resources.Downloaded.Count == 1); Assert.Equal("font.otf", Assert.Single(resources.Downloaded));
            Click(view, "删除资源 font.otf"); Assert.Empty(resources.Deleted); confirmed = true; Click(view, "删除资源 font.otf"); Assert.Equal("font.otf", Assert.Single(resources.Deleted));
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "删除资源 font.otf");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ResourceLibrary_RejectsCanceledLists_AndReusesUnchangedDecodedPreviews()
    {
        var old = new TaskCompletionSource<IReadOnlyList<WMResourceItem>>(); var preview = PngData(SKColors.Blue);
        var resources = new Resources { List = (kind, _) => kind == WMResourceKind.Logo ? old.Task : Task.FromResult<IReadOnlyList<WMResourceItem>>([new("font", "font.otf", kind, true, preview)]) };
        using var view = new ResourceLibraryControls(resources, (_, _) => Task.FromResult(false)); var window = new Window { Content = view, Width = 1100, Height = 700 }; window.Show();
        try
        {
            var previous = view.SelectKindAsync(WMResourceKind.Logo); await view.SelectKindAsync(WMResourceKind.Font); old.SetResult([new("old", "old.png", WMResourceKind.Logo, true)]); await previous;
            Assert.Contains(view.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "删除资源 font.otf"); Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "删除资源 old.png");
            var bitmap = Assert.Single(view.GetVisualDescendants().OfType<Image>()).Source; await view.ReloadAsync(); Assert.Same(bitmap, Assert.Single(view.GetVisualDescendants().OfType<Image>()).Source);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResourceLibrary_CancelingAnImportAllowsTheInitialListToFinish(bool listFinishesBeforePicker)
    {
        var firstList = new TaskCompletionSource<IReadOnlyList<WMResourceItem>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var selection = new TaskCompletionSource<IReadOnlyList<IStorageFile>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pickerShown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var original = new WMResourceItem("logo.png", "logo.png", WMResourceKind.Logo, true, PngData(SKColors.Coral));
        var requests = 0;
        CancellationToken listToken = default;
        var resources = new Resources
        {
            List = (_, token) =>
            {
                requests++;
                listToken = token;
                return firstList.Task;
            }
        };
        await using var view = new ResourceLibraryControls(resources, (_, _) => Task.FromResult(false));
        var window = new Window { Content = view, Width = 950, Height = 650 };
        var storage = DispatchProxy.Create<IStorageProvider, DesktopDesignerPreviewExportTests.Picker>();
        ((DesktopDesignerPreviewExportTests.Picker)storage).Open = () =>
        {
            pickerShown.TrySetResult();
            return selection.Task;
        };
        typeof(TopLevel).GetField("_storageProvider", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, storage);
        window.Show();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var loading = view.ActivateAsync();
            var import = Button(view, "导入图标");
            Click(import);
            await pickerShown.Task.WaitAsync(timeout.Token);
            Assert.False(import.IsEnabled);
            if (listFinishesBeforePicker)
            {
                firstList.SetResult([original]);
                await loading.WaitAsync(timeout.Token);
            }

            selection.SetResult([]);
            await WaitAsync(() => import.IsEnabled);
            if (!listFinishesBeforePicker) firstList.SetResult([original]);
            await loading.WaitAsync(timeout.Token);
            window.UpdateLayout();

            Assert.Equal(1, requests);
            Assert.False(listToken.IsCancellationRequested);
            Assert.True(Button(view, "删除资源 logo.png").IsEffectivelyEnabled);
            Assert.NotNull(Assert.Single(view.GetVisualDescendants().OfType<Image>()).Source);
        }
        finally
        {
            firstList.TrySetResult([]);
            selection.TrySetResult([]);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ResourceLibrary_ReselectingActiveTabsKeepsTheListAndFocusUntilExplicitRefresh()
    {
        var requests = new List<WMResourceKind>();
        var cloud = new TaskCompletionSource<IReadOnlyList<WMResourceItem>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var logo = new WMResourceItem("logo", "logo.png", WMResourceKind.Logo, true, PngData(SKColors.Coral));
        var font = new WMResourceItem("font", "font.otf", WMResourceKind.Font, false);
        var resources = new Resources
        {
            List = (kind, _) =>
            {
                requests.Add(kind);
                return kind == WMResourceKind.Logo ? Task.FromResult<IReadOnlyList<WMResourceItem>>([logo]) : cloud.Task;
            }
        };
        await using var view = new ResourceLibraryControls(resources, (_, _) => Task.FromResult(false));
        var window = new Window { Content = view, Width = 950, Height = 650 };
        window.Show();
        try
        {
            await view.ActivateAsync();
            var logoTab = Button(view, "个人图标");
            var bitmap = Assert.Single(view.GetVisualDescendants().OfType<Image>()).Source;
            Assert.True(logoTab.Focus(NavigationMethod.Tab));
            Click(logoTab);
            Assert.Equal(WMResourceKind.Logo, Assert.Single(requests));
            Assert.True(logoTab.IsFocused);
            Assert.Same(bitmap, Assert.Single(view.GetVisualDescendants().OfType<Image>()).Source);

            var fontTab = Button(view, "字体库");
            Assert.True(fontTab.Focus(NavigationMethod.Tab));
            Click(fontTab);
            Click(fontTab);
            Assert.Equal([WMResourceKind.Logo, WMResourceKind.Font], requests);
            cloud.SetResult([font]);
            await WaitAsync(() => view.GetVisualDescendants().OfType<Button>().Any(b =>
                b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "下载字体 font.otf"));
            var download = Button(view, "下载字体 font.otf");

            Click(fontTab);
            Assert.Equal(2, requests.Count);
            Assert.True(fontTab.IsFocused);
            Assert.Same(download, Button(view, "下载字体 font.otf"));
            Click(view, "刷新资源");
            Assert.Equal([WMResourceKind.Logo, WMResourceKind.Font, WMResourceKind.Font], requests);
            Assert.Same(download, Button(view, "下载字体 font.otf"));
        }
        finally
        {
            cloud.TrySetResult([]);
            window.Close();
        }
    }

    [Fact]
    public async Task CacheMaintenance_MeasuresTheClearedAreas_AndPreservesLiveOrRecoverableData()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-native-cache", Guid.NewGuid().ToString("N")); var paths = Paths(root);
        var previews = Path.Combine(root, "Cache", "template-previews"); var backup = Path.Combine(root, "Cache", "market-download-backups");
        try
        {
            foreach (var folder in new[] { previews, paths.MarketFolder, paths.LogoesFolder, backup }) Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(Path.Combine(previews, "one.jpg"), new byte[10]); await File.WriteAllBytesAsync(Path.Combine(paths.MarketFolder, "one.jpg"), new byte[20]); await File.WriteAllBytesAsync(Path.Combine(paths.LogoesFolder, "one.png"), new byte[30]); await File.WriteAllTextAsync(Path.Combine(backup, "recover.json"), "preserved");
            var sessions = DispatchProxy.Create<IWMWorkspaceSessionStore, SessionProxy>(); var service = new WMCacheMaintenanceService(sessions, new APIHelper(), pathConfiguration: paths);
            Assert.Equal(new WMCacheSummary(10, 20, 30), await service.MeasureAsync()); Assert.True((await service.ClearAsync(WMCacheArea.Temporary)).Succeeded);
            Assert.Equal(new WMCacheSummary(0, 20, 30), await service.MeasureAsync()); Assert.Equal("preserved", await File.ReadAllTextAsync(Path.Combine(backup, "recover.json")));
            Assert.True((await service.ClearAsync(WMCacheArea.MarketPreviews)).Succeeded); Assert.Equal(new WMCacheSummary(0, 0, 30), await service.MeasureAsync()); Assert.Equal(1, ((SessionProxy)(object)sessions).Cleanups);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ResourceService_AtomicallyImportsAndListsAnIcon_AndDeletesOnlyTheChosenResource()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-native-assets", Guid.NewGuid().ToString("N")); var paths = Paths(root);
        try
        {
            var service = new WMResourceLibraryService(new APIHelper(), paths); var bytes = Convert.FromBase64String(PngData(SKColors.Coral).Split(',')[1]);
            await using var stream = new MemoryStream(bytes); Assert.True((await service.ImportAsync(WMResourceKind.Logo, "outside.png", stream)).Succeeded);
            var item = Assert.Single(await service.ListAsync(WMResourceKind.Logo)); Assert.StartsWith("data:image/", item.PreviewUrl); Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(paths.LogoesFolder, item.Id))); Assert.Empty(Directory.GetFiles(paths.LogoesFolder, "*.tmp"));
            Assert.True((await service.DeleteAsync(WMResourceKind.Logo, item.Id)).Succeeded); Assert.Empty(await service.ListAsync(WMResourceKind.Logo));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task NativeUpdates_UseTheConfiguredChannel_AndTheSharedUpdateStateMachine()
    {
        var external = new External(); string? query = null; string? installerVersion = null;
        var host = new NativeDesktopUpdateHost(external, "WatermarkV3", new Version(1, 2, 26), url => { query = url; return Task.FromResult(new API<WMClientVersion> { success = true, data = new() { VERSION = "1.2.27", MEMO = "更新说明", PATH = "https://example.test/update" } }); }, v => { installerVersion = v; return Task.CompletedTask; });
        var updates = new WMAppUpdateService(host); var state = await updates.CheckAsync(); Assert.Contains("Client=WatermarkV3", query); Assert.True(state.UpdateAvailable); Assert.Equal("更新说明", state.ReleaseNotes); Assert.Empty(external.Opened);
        Assert.True((await updates.StartUpdateAsync()).Succeeded); Assert.Equal("1.2.27", installerVersion); Assert.Empty(external.Opened); Assert.False(updates.State.IsDownloading); Assert.Equal(100, updates.State.DownloadProgress);
    }

    [Fact]
    public async Task NativeUpdates_RejectMalformedReleaseLinks_AndRetainTheOriginalHostConstructor()
    {
        var host = new NativeDesktopUpdateHost(new External(), version: new Version(1, 0), query: _ => Task.FromResult(new API<WMClientVersion> { success = true, data = new() { VERSION = "2.0", PATH = "file:///bad" } }));
        Assert.True((await new WMAppUpdateService(host).CheckAsync()).HasError); Assert.Equal("", host.LinkPath);
        var services = new ServiceCollection(); services.AddSingleton(DispatchProxy.Create<IClientInstance, VersionClient>()); services.AddScoped<IWMAppUpdateService, WMAppUpdateService>(); using var provider = services.BuildServiceProvider(); using var scope = provider.CreateScope(); Assert.Equal("1.2.26", scope.ServiceProvider.GetRequiredService<IWMAppUpdateService>().State.CurrentVersion);
    }

    [AvaloniaFact]
    public async Task Workbench_NavigatesSettingsResourcesAndTemplates_WithoutLeavingAnOldPageOnTop()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-native-settings-window", Guid.NewGuid().ToString("N")); var accounts = new Accounts();
        var services = new NativeApplicationServices(new Membership(), new Settings(), new Cache(), new Updates(), new Resources(), new External());
        var window = new PhotoWorkspaceWindow(workingRoot: root, accounts: accounts, applicationServices: services); window.Show();
        try
        {
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板"); Click(window, "设置"); await WaitAsync(() => window.GetVisualDescendants().OfType<PreferencesControls>().Single().IsEffectivelyVisible);
            var preferences = window.GetVisualDescendants().OfType<PreferencesControls>().Single();
            window.UpdateLayout(); await WaitAsync(() => preferences.GetVisualDescendants().OfType<Button>().Any(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "图标与字体"));
            Click(preferences, "图标与字体"); await WaitAsync(() => window.GetVisualDescendants().OfType<ResourceLibraryControls>().Single().IsEffectivelyVisible);
            Click(window, "设置"); Assert.False(window.GetVisualDescendants().OfType<ResourceLibraryControls>().Single().IsEffectivelyVisible);
            var shell = window.GetVisualDescendants().OfType<DesktopAuxiliaryShell>().Single();
            Click(shell.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("auxiliary-route") && AutomationProperties.GetName(button) == "图标与字体"));
            await WaitAsync(() => window.GetVisualDescendants().OfType<ResourceLibraryControls>().Single().IsEffectivelyVisible);
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板"); Assert.False(window.GetVisualDescendants().OfType<PreferencesControls>().Single().IsEffectivelyVisible);
        }
        finally { window.Close(); await WaitAsync(() => !window.IsVisible); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkbenchStartup_SettingsReadFailureStillStartsCleanBlankSession(bool hasPreviousSession)
    {
        var root = Path.Combine(Path.GetTempPath(), "wm-startup-settings", Guid.NewGuid().ToString("N"));
        string? savedId = null;
        if (hasPreviousSession)
        {
            await using var previous = new WMNativeWorkspaceHost(root);
            savedId = await previous.CreateAsync();
        }

        var settingsRead = new TaskCompletionSource<WMAppSettingsState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var settings = new Settings { Load = _ => settingsRead.Task };
        var services = new NativeApplicationServices(new Membership(), settings, new Cache(), new Updates(), new Resources(), new External());
        var photo = Convert.FromBase64String(PngData(SKColors.Coral).Split(',')[1]);
        var window = new PhotoWorkspaceWindow(workingRoot: root, accounts: new Accounts(false), applicationServices: services);
        var host = (WMNativeWorkspaceHost)NativeDesignerTestAccess.Field(window, "host");
        var startupMethod = typeof(PhotoWorkspaceWindow).GetMethod("InitializeWorkbenchAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        // Use the installed app's startup path with an isolated workspace and settings service.
        var startup = (Task)startupMethod.Invoke(window, [true])!;
        window.Show();
        try
        {
            settingsRead.SetException(new IOException("设置文件读取失败"));
            await startup.WaitAsync(TimeSpan.FromSeconds(15));
            var current = host.Controller.State;
            Assert.NotNull(current.SessionId);
            if (hasPreviousSession) Assert.NotEqual(savedId, current.SessionId);
            Assert.Empty(current.Media);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text =>
                text.IsEffectivelyVisible && text.Text?.Contains("设置文件读取失败", StringComparison.Ordinal) == true);

            var path = Path.Combine(root, "启动验收.png");
            await File.WriteAllBytesAsync(path, photo);
            await window.EditGalleryPhotosAsync([path]);
            await WaitAsync(() => host.Controller.State.Media.Count == 1 && host.Controller.State.PreviewUrl is not null);
            Assert.Equal(current.SessionId, host.Controller.State.SessionId);
            Assert.Equal("启动验收.png", Assert.Single(host.Controller.State.Media).DisplayName);
        }
        finally
        {
            settingsRead.TrySetCanceled();
            window.Close();
            await WaitAsync(() => !window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static PreferencesControls Preferences(Settings? settings = null, Cache? cache = null, Updates? updates = null, External? external = null, Func<string, string, Task<bool>>? confirm = null) => new(new Accounts(), settings ?? new(), cache ?? new(), updates ?? new(), external ?? new(), confirm ?? ((_, _) => Task.FromResult(true)));
    private static Button Button(Control view, string name) => Assert.Single(view.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);
    private static void Click(Control view, string name) => Click(Button(view, name));
    private static void Click(Button button) { if (button.IsEnabled) button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent)); }
    private static async Task WaitAsync(Func<bool> condition) { var deadline = DateTime.UtcNow.AddSeconds(5); while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10); Assert.True(condition()); }
    private static string PngData(SKColor color) { using var bitmap = new SKBitmap(12, 8); bitmap.Erase(color); using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 90); return "data:image/png;base64," + Convert.ToBase64String(data.ToArray()); }
    private static WMAppPath Paths(string root) => new() { BasePath = root, LogoesFolder = Path.Combine(root, "logos"), FontFolder = Path.Combine(root, "fonts"), MarketFolder = Path.Combine(root, "market") };
    public class SessionProxy : DispatchProxy { public int Cleanups; protected override object? Invoke(MethodInfo? method, object?[]? args) { Assert.Equal("CleanupExpiredAsync", method?.Name); Cleanups++; return Task.CompletedTask; } }
    public class VersionClient : DispatchProxy { protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name == "GetVersion" ? new Version(1, 2, 26) : throw new InvalidOperationException("Unexpected native client call"); }
    private sealed class Accounts(bool authenticated = true) : IWMAccountService
    {
        public WMAccountState State { get; private set; } = new(authenticated, authenticated ? "USER" : null, "摄影师", "user@example.test", null, false, 2, null);
        public event Action? Changed;
        public void Replace(WMAccountState state) { State = state; Changed?.Invoke(); }
        public Task RefreshAsync(CancellationToken token = default) { Changed?.Invoke(); return Task.CompletedTask; }
        public Task SignOutAsync() { State = State with { IsAuthenticated = false, UserId = null }; Changed?.Invoke(); return Task.CompletedTask; }
        public Task<WMAccountResult> LoginAsync(WMLoginRequest request, CancellationToken token) => Fail(); public Task<WMAccountResult> RegisterAsync(WMRegisterRequest request, CancellationToken token) => Fail(); public Task<WMAccountResult> RecoverPasswordAsync(WMRecoverPasswordRequest request, CancellationToken token) => Fail(); public Task<WMAccountResult> ChangePasswordAsync(WMChangePasswordRequest request, CancellationToken token) => Fail(); public Task<WMAccountResult> DeleteAccountAsync(WMDeleteAccountRequest request, CancellationToken token) => Fail(); public Task<WMAccountResult> SendVerificationCodeAsync(string email, CancellationToken token) => Fail(); private static Task<WMAccountResult> Fail() => Task.FromResult(new WMAccountResult(false));
    }
    private sealed class Membership : IWMMembershipService
    {
        public IReadOnlyList<WMMembershipPlan> Plans { get; init; } = [new("year", "年度会员", 28, "长期", true), new("quarter", "季度会员", 18, "阶段"), new("month", "月度会员", 8, "体验")];
        public List<string> Purchased = []; public List<string> Queried = [];
        public Func<string, Task<WMMembershipResult>> Purchase = _ => Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Pending, "等待", "ORDER", "https://pay.example.test/1")); public Func<string, Task<WMMembershipResult>> Query = _ => Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Pending, "等待", "ORDER"));
        public Task<WMMembershipResult> PurchaseAsync(string planId, CancellationToken token = default) { Purchased.Add(planId); return Purchase(planId); }
        public Task<WMMembershipResult> RefreshAsync(string orderId, CancellationToken token = default) { Queried.Add(orderId); return Query(orderId); }
        public Task<WMMembershipResult?> ReconcilePendingAsync(CancellationToken token = default) => Task.FromResult<WMMembershipResult?>(null);
    }
    private sealed class Clock : IWMMembershipPaymentClock
    {
        public DateTime UtcNow => DateTime.UtcNow; public Queue<TaskCompletionSource> Waiting = new(); public CancellationToken LastToken;
        public Task DelayAsync(TimeSpan delay, CancellationToken token) { var task = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); LastToken = token; token.Register(() => task.TrySetCanceled(token)); Waiting.Enqueue(task); return task.Task; }
        public void Tick() => Waiting.Dequeue().TrySetResult();
    }
    private sealed class External : IWMExternalActionService
    {
        public List<string> Opened = [];
        public List<string> Copied = [];
        public Func<string, Task>? Open { get; init; }
        public Task OpenUrlAsync(string url) { Opened.Add(url); return Open?.Invoke(url) ?? Task.CompletedTask; }
        public Task CopyTextAsync(string text) { Copied.Add(text); return Task.CompletedTask; }
    }
    private sealed class Settings : IWMAppSettingsService
    {
        public Func<CancellationToken, Task<WMAppSettingsState>>? Load;
        public Func<bool, int, CancellationToken, Task<WMAppSettingsState>>? Update;
        public (bool, int)? Saved; public int Revoked;
        public Task<WMAppSettingsState> LoadAsync(CancellationToken token = default) => Load?.Invoke(token) ?? Task.FromResult(new WMAppSettingsState(true, 2, 4, true));
        public Task<WMAppSettingsState> UpdateAsync(bool enhancedExif, int maximumThreads, CancellationToken token = default) { Saved = (enhancedExif, maximumThreads); return Update?.Invoke(enhancedExif, maximumThreads, token) ?? Task.FromResult(new WMAppSettingsState(enhancedExif, maximumThreads, 4, true)); }
        public Task SetPrivacyConsentAsync(bool accepted, CancellationToken token = default) => Task.CompletedTask; public Task RevokePrivacyConsentAsync(CancellationToken token = default) { Revoked++; return Task.CompletedTask; }
    }
    private sealed class Cache : IWMCacheMaintenanceService
    { public Func<CancellationToken, Task<WMCacheSummary>>? Measure; public List<WMCacheArea> Cleared = []; public Task<WMCacheSummary> MeasureAsync(CancellationToken token = default) => Measure?.Invoke(token) ?? Task.FromResult(new WMCacheSummary(1024, 2048, 3072)); public Task<WMCacheResult> ClearAsync(WMCacheArea area, CancellationToken token = default) { Cleared.Add(area); return Task.FromResult(new WMCacheResult(true, "完成", new(0, 0, 0))); } }
    private sealed class Updates : IWMAppUpdateService
    {
        public WMUpdateState State { get; private set; } = new("1.2.26"); public int Started; public event Action? Changed;
        public int Cancelled { get; private set; }
        public Task Download { get; init; } = Task.CompletedTask;
        public Task<WMUpdateState> CheckAsync(CancellationToken token = default) { State = State with { HasChecked = true, UpdateAvailable = true, AvailableVersion = "1.2.27" }; Changed?.Invoke(); return Task.FromResult(State); }
        public async Task<WMResourceResult> StartUpdateAsync(CancellationToken token = default)
        {
            Started++;
            SetDownloadProgress(0);
            try { await Download.WaitAsync(token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Cancelled++;
                State = State with { IsDownloading = false, DownloadProgress = 0, Message = "更新下载已取消。" };
                Changed?.Invoke();
                throw;
            }
            State = State with { IsDownloading = false, DownloadProgress = 100, Message = "已打开" };
            Changed?.Invoke();
            return new WMResourceResult(true, "已打开");
        }
        public void SetDownloadProgress(int progress)
        {
            State = State with { IsDownloading = true, DownloadProgress = progress, Message = $"正在下载更新… {progress}%" };
            Changed?.Invoke();
        }
    }
    private sealed class Resources : IWMResourceLibraryService
    {
        public IReadOnlyList<WMResourceItem> Items = []; public Func<WMResourceKind, CancellationToken, Task<IReadOnlyList<WMResourceItem>>>? List; public List<string> Downloaded = []; public List<string> Deleted = [];
        public Task<IReadOnlyList<WMResourceItem>> ListAsync(WMResourceKind kind, CancellationToken token = default) => List?.Invoke(kind, token) ?? Task.FromResult(Items);
        public Task<WMResourceResult> ImportAsync(WMResourceKind kind, string fileName, Stream content, CancellationToken token = default) => throw new InvalidOperationException("Use isolated file-service tests instead of an OS picker.");
        public Task<WMResourceResult> DownloadFontAsync(string name, CancellationToken token = default) { Downloaded.Add(name); Items = Items.Select(item => item.Name == name ? item with { Installed = true } : item).ToArray(); return Task.FromResult(new WMResourceResult(true, "完成")); }
        public Task<WMResourceResult> DeleteAsync(WMResourceKind kind, string id, CancellationToken token = default) { Deleted.Add(id); Items = Items.Where(item => item.Id != id).ToArray(); return Task.FromResult(new WMResourceResult(true, "完成")); }
    }
}
