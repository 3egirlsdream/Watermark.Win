using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using SkiaSharp;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileProfileAccountTests
{
    private static string PrivacyFile()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, "Watermark.Web", "Watermark.Web", "wwwroot", "legal", "privacy-policy.html");
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("Missing canonical privacy document");
    }
    private static string Normal(string value) => Regex.Replace(value, @"\s+", " ").Trim();
    private static async Task<MobilePrivacyPolicyPage> OpenPrivacy(Fixture f)
    {
        f.Hub.OpenSettings(); var settings = Assert.IsType<MobileSettingsPage>(f.Shell.CurrentPage); await settings.PendingLoad;
        Click(settings, "隐私协议"); var page = Assert.IsType<MobilePrivacyPolicyPage>(f.Shell.CurrentPage); Dispatcher.UIThread.RunJobs(); f.Window.UpdateLayout(); return page;
    }

    [AvaloniaTheory]
    [InlineData(320, 700)]
    [InlineData(393, 870)]
    [InlineData(932, 430)]
    [InlineData(1100, 900)]
    public async Task MobilePrivacy_LocalDocumentPreservesEveryCanonicalTextSegmentTablesAndLinksAtAllWidths(int width, int height)
    {
        await using var f = await Fixture.CreateAsync(width, height); var page = await OpenPrivacy(f); f.Shell.ApplySafeArea(new(0, 24, 0, 20)); f.Window.UpdateLayout();
        using var asset = AssetLoader.Open(new Uri(MobilePrivacyPolicyPage.DocumentResource)); using var bytes = new MemoryStream(); await asset.CopyToAsync(bytes);
        Assert.Equal(SHA256.HashData(File.ReadAllBytes(PrivacyFile())), SHA256.HashData(bytes.ToArray()));
        var html = File.ReadAllText(PrivacyFile()); var body = html[(html.IndexOf("<body>", StringComparison.Ordinal) + 6)..html.IndexOf("</body>", StringComparison.Ordinal)];
        var segments = Regex.Split(body, "<[^>]+>").Select(x => Normal(WebUtility.HtmlDecode(x))).Where(x => x.Length > 0).ToArray();
        var paragraphs = page.GetVisualDescendants().OfType<SelectableTextBlock>().ToArray(); Assert.NotEmpty(paragraphs);
        var actual = Normal(string.Join(" ", paragraphs.Select(AutomationProperties.GetName))); var cursor = 0;
        foreach (var text in segments) { var index = actual.IndexOf(text, cursor, StringComparison.Ordinal); Assert.True(index >= 0, "Missing or reordered policy text: " + text); cursor = index + text.Length; }
        var tableCells = Regex.Matches(body, "<(?:th|td)>").Count;
        Assert.Equal(tableCells, paragraphs.Count(x => x.Parent is Border { Parent: Grid table } && table.RowDefinitions.Count >= 3));
        Assert.Equal(3, page.GetVisualDescendants().OfType<Button>().Count(x => AutomationProperties.GetHelpText(x) == "mailto:1002033394@qq.com"));
        Assert.Equal(40, Button(page, "返回").Bounds.Height); Assert.Equal(22, Button(page, "返回").GetVisualDescendants().OfType<PhosphorIcon>().Single().Bounds.Width);
        foreach (var paragraph in paragraphs)
        {
            var point = paragraph.TranslatePoint(default, f.Window)!.Value; Assert.True(point.X >= 0 && point.X + paragraph.Bounds.Width <= width);
        }
        Assert.All(page.GetVisualDescendants().OfType<Button>(), button => { Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment); Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment); });
        foreach (var link in page.GetVisualDescendants().OfType<Button>().Where(x => AutomationProperties.GetHelpText(x)?.StartsWith("mailto:", StringComparison.Ordinal) == true))
        {
            var label = Assert.IsType<TextBlock>(link.Content); var paragraph = link.GetVisualAncestors().OfType<SelectableTextBlock>().First();
            var baseline = label.TranslatePoint(new Point(0, label.TextLayout.TextLines[0].Baseline), paragraph)!.Value.Y;
            var lineTop = 0d; var closest = double.PositiveInfinity;
            foreach (var line in paragraph.TextLayout.TextLines) { closest = Math.Min(closest, Math.Abs(baseline - lineTop - line.Baseline)); lineTop += line.Height; }
            Assert.InRange(closest, 0, 1.5);
        }
        var backY = Button(page, "返回").TranslatePoint(default, f.Window)!.Value.Y;
        var scroll = page.GetVisualDescendants().OfType<ScrollViewer>().Single(x => AutomationProperties.GetName(x) == "水印相框软件隐私政策"); scroll.Offset = new(0, scroll.Extent.Height); f.Window.UpdateLayout();
        Assert.True(scroll.Offset.Y > 0); Assert.Equal(backY, Button(page, "返回").TranslatePoint(default, f.Window)!.Value.Y);
        Assert.Empty(f.External.Opened); Assert.Empty(f.Settings.Consents); Assert.Equal(0, f.Settings.Revocations);  Assert.Empty(f.Window.OwnedWindows);
        var settingsPage = f.Shell.NavigationDepth; page.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape }); await page.PendingAction; await page.PendingDisposal;
        Assert.IsType<MobileSettingsPage>(f.Shell.CurrentPage); Assert.Equal(settingsPage - 1, f.Shell.NavigationDepth);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_ContactLinksUseTheExistingServiceAndFailuresUseTheCompactToast()
    {
        await using var f = await Fixture.CreateAsync(); var page = await OpenPrivacy(f);
        var email = page.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == "1002033394@qq.com");
        email.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent)); await page.PendingAction;
        Assert.Equal("mailto:1002033394@qq.com", Assert.Single(f.External.Opened));
        f.External.Open = _ => Task.FromException(new IOException("没有可用的邮件应用")); email.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent)); await page.PendingAction;
        Assert.Contains("没有可用的邮件应用", Texts(f.Shell)); Assert.Equal(2, f.External.Opened.Count); Assert.Same(page, f.Shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_ClosingWaitsForAnOutstandingExternalActionAndSuppressesItsLateFailure()
    {
        await using var f = await Fixture.CreateAsync(); var page = await OpenPrivacy(f); var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); f.External.Open = _ => result.Task;
        page.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == "1002033394@qq.com").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        Assert.True(await f.Shell.BackAsync()); Assert.False(page.PendingDisposal.IsCompleted); result.SetException(new IOException("late external error")); await page.PendingDisposal; await page.PendingAction;
        Assert.DoesNotContain("late external error", Texts(f.Shell)); Assert.IsType<MobileSettingsPage>(f.Shell.CurrentPage); Assert.Empty(f.Settings.Consents);
    }

    private sealed class PrivacyStartup : IWMApplicationStartupService
    {
        public int Calls; public CancellationToken Token; public Func<CancellationToken, Task> Initialize = _ => Task.CompletedTask;
        public Task InitializeAfterPrivacyConsentAsync(CancellationToken cancellationToken = default) { Calls++; Token = cancellationToken; return Initialize(cancellationToken); }
    }
    private sealed class PrivacyApplication : Border, IMobileSafeAreaAware, IAsyncDisposable
    {
        public int Disposals; public Thickness Safe; public Func<Task> Release = () => Task.CompletedTask;
        public void ApplySafeArea(Thickness padding) => Safe = padding;
        public async ValueTask DisposeAsync() { Disposals++; await Release(); }
    }
    private sealed class PrivacyFixture : IAsyncDisposable
    {
        public Settings Settings = new(); public External External = new(); public PrivacyStartup Startup = new(); public PrivacyApplication Application = new(); public WMSystemBackDispatcher Back = new();
        public MobilePrivacyStartupGate Gate = null!; public Window Window = null!; public int Creates; public Func<Control>? Factory; public bool AllowDisposalError;
        public static async Task<PrivacyFixture> CreateAsync(int width = 393, int height = 870, bool accepted = false, Action<PrivacyFixture>? configure = null, bool wait = true)
        {
            var f = new PrivacyFixture(); f.Settings.Load = (_, _) => Task.FromResult(new WMAppSettingsState(false, 3, 8, accepted)); configure?.Invoke(f);
            f.Gate = new(f.Settings, f.Startup, f.External, () => { f.Creates++; return f.Factory?.Invoke() ?? f.Application; }, f.Back);
            f.Window = new() { Content = f.Gate, Width = width, Height = height }; f.Window.Show(); if (wait) await f.Gate.PendingLoad; Dispatcher.UIThread.RunJobs(); f.Window.UpdateLayout(); return f;
        }
        public async ValueTask DisposeAsync() { Window.Close(); Gate.Dispose(); try { await Gate.PendingDisposal; } catch (IOException) when (AllowDisposalError) { } }
    }

    [AvaloniaTheory]
    [InlineData(320, 700)]
    [InlineData(393, 870)]
    [InlineData(932, 430)]
    [InlineData(1100, 900)]
    public async Task MobilePrivacy_OnboardingMatchesOriginalResponsiveLayoutAndFixedCenteredChoices(int width, int height)
    {
        await using var f = await PrivacyFixture.CreateAsync(width, height); f.Gate.ApplySafeArea(new(0, 24, 0, 20)); f.Window.UpdateLayout();
        var view = Assert.Single(f.Gate.GetVisualDescendants().OfType<MobilePrivacyOnboardingView>());
        var accept = Button(view, "同意并开始使用"); var decline = Button(view, "暂不同意"); Assert.Equal(48, accept.Bounds.Height); Assert.Equal(38, decline.Bounds.Height);
        Assert.All(view.GetVisualDescendants().OfType<Button>(), button => { Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment); Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment); });
        foreach (var label in view.GetVisualDescendants().OfType<TextBlock>()) { var point = label.TranslatePoint(default, f.Window)!.Value; Assert.True(point.X >= 0 && point.X + label.Bounds.Width <= width, label.Text); }
        foreach (var label in view.GetVisualDescendants().OfType<TextBlock>())
        {
            using var styles = SKFontManager.Default.GetFontStyles(label.FontFamily.Name); var weights = new List<int>();
            for (var i = 0; i < styles.Count; i++) { using var style = styles[i]; if (style.Slant == SKFontStyleSlant.Upright) weights.Add(style.Weight); }
            if (weights.Any(x => x >= 600) || (int)label.FontWeight < 600) Assert.Contains((int)label.FontWeight, weights);
            else Assert.Equal(FontWeight.Bold, label.FontWeight);
        }
        var hero = view.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text == "你的照片，只留在设备里");
        Assert.Equal(TextWrapping.Wrap, hero.TextWrapping);
        using var naturalTitle = new TextLayout(hero.Text, new Typeface(hero.FontFamily, hero.FontStyle, hero.FontWeight, hero.FontStretch),
            hero.FontSize, hero.Foreground, textWrapping: TextWrapping.Wrap, maxWidth: hero.Bounds.Width, letterSpacing: hero.LetterSpacing);
        Assert.Equal(naturalTitle.TextLines.Select(line => line.Height), hero.TextLayout.TextLines.Select(line => line.Height));
        Assert.True(hero.Bounds.Height >= naturalTitle.Height);
        var introduction = view.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text == "模板、调色与导出默认在本机完成，不会为了处理照片而上传原图。");
        Assert.True(hero.TranslatePoint(new(0, hero.Bounds.Height), view)!.Value.Y < introduction.TranslatePoint(default, view)!.Value.Y);
        var card = view.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text == "按需授权"); Assert.Equal(width >= 720, card.TranslatePoint(default, view)!.Value.X > hero.TranslatePoint(default, view)!.Value.X + 100);
        var image = Assert.Single(view.GetVisualDescendants().OfType<Image>()); Assert.Equal(height <= 700 ? 38 : 44, image.Bounds.Width); Assert.Equal(92, Assert.IsType<Bitmap>(image.Source).PixelSize.Width);
        var buttonY = accept.TranslatePoint(default, f.Window)!.Value.Y;
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        Assert.True(scroll.TranslatePoint(new(0, scroll.Bounds.Height), f.Window)!.Value.Y < buttonY);
        scroll.Offset = new(0, 500); f.Window.UpdateLayout(); Assert.Equal(buttonY, accept.TranslatePoint(default, f.Window)!.Value.Y);
        Assert.True(f.Back.TryDispatch()); Assert.True(f.Gate.RequiresConsent); Assert.Empty(f.Settings.Consents); Assert.Equal(0, f.Creates); Assert.Equal(0, f.Startup.Calls); Assert.Empty(f.Window.OwnedWindows);
    }

    [AvaloniaTheory]
    [InlineData(48, 24)]
    [InlineData(66, 72)]
    public async Task MobilePrivacy_PreservesSystemInsetsLargerThanIPhoneDefaults(int bottom, int top)
    {
        await using var f = await PrivacyFixture.CreateAsync(393, 851);
        f.Gate.ApplySafeArea(new(0, top, 0, bottom)); f.Window.UpdateLayout();
        var view = Assert.Single(f.Gate.GetVisualDescendants().OfType<MobilePrivacyOnboardingView>());
        var decline = Button(view, "暂不同意");
        Assert.Equal(851 - bottom, decline.TranslatePoint(new(0, decline.Bounds.Height), f.Window)!.Value.Y);
        var logo = Assert.Single(view.GetVisualDescendants().OfType<Image>());
        var logoSurface = Assert.IsType<Border>(logo.Parent);
        Assert.Equal(top, logoSurface.TranslatePoint(default, view)!.Value.Y);
        Assert.Empty(f.Settings.Consents); Assert.Equal(0, f.Creates); Assert.Equal(0, f.Startup.Calls);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MobilePrivacy_ChoicePersistsExactlyOnceBeforeApplicationCreationAndOnlyAcceptanceStartsInitialization(bool accepted)
    {
        await using var f = await PrivacyFixture.CreateAsync(); Assert.Empty(f.Settings.Consents);
        var savedBeforeCreation = false; f.Factory = () => { savedBeforeCreation = f.Settings.Consents.SequenceEqual([accepted]); return f.Application; };
        await f.Gate.ChooseAsync(accepted); await f.Gate.PendingStartup; Dispatcher.UIThread.RunJobs();
        Assert.True(savedBeforeCreation); Assert.Same(f.Application, f.Gate.ApplicationContent); Assert.Equal(1, f.Creates); Assert.Equal(accepted ? 1 : 0, f.Startup.Calls); Assert.False(f.Gate.RequiresConsent);
        await f.Gate.ChooseAsync(!accepted); await f.Gate.InitializeAsync(); Assert.Single(f.Settings.Consents); Assert.Equal(1, f.Settings.Loads); Assert.Equal(1, f.Creates);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_SavedAcceptanceSkipsTheGateAndReattachmentDoesNotRepeatStartup()
    {
        await using var f = await PrivacyFixture.CreateAsync(accepted: true); await f.Gate.PendingStartup; f.Gate.ApplySafeArea(new(4, 24, 5, 20));
        Assert.Same(f.Application, f.Gate.ApplicationContent); Assert.Equal(new Thickness(4, 24, 5, 20), f.Application.Safe); Assert.Empty(f.Settings.Consents); Assert.Equal(1, f.Startup.Calls);
        f.Window.Content = null; f.Window.Content = f.Gate; await f.Gate.PendingLoad; Assert.Equal(1, f.Settings.Loads); Assert.Equal(1, f.Creates); Assert.Equal(1, f.Startup.Calls);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_UnreadableLocalSettingsFallBackToOnboardingWithoutNetworkStartup()
    {
        await using var f = await PrivacyFixture.CreateAsync(configure: f => f.Settings.Load = (_, _) => Task.FromException<WMAppSettingsState>(new IOException("local failure")));
        Assert.True(f.Gate.RequiresConsent); Assert.Equal(0, f.Creates); Assert.Equal(0, f.Startup.Calls); Assert.DoesNotContain("local failure", Texts(f.Gate));
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_DuplicateChoicesAndBackDuringSavingCannotSkipOrRaceThePersistedDecision()
    {
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var f = await PrivacyFixture.CreateAsync(configure: f => f.Settings.Consent = (_, _) => saved.Task);
        var first = f.Gate.ChooseAsync(true); Assert.Same(first, f.Gate.ChooseAsync(false)); Assert.Equal([true], f.Settings.Consents); Assert.Equal(0, f.Creates); Assert.Equal(0, f.Startup.Calls);
        Assert.True(f.Back.TryDispatch()); Assert.True(f.Gate.IsBusy); Assert.False(Button(f.Gate, "暂不同意").IsEnabled);
        saved.SetResult(); await first; await f.Gate.PendingStartup; Assert.Equal(1, f.Creates); Assert.Equal(1, f.Startup.Calls);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_FailedSaveStaysOnTheSamePageAndCanRetryWithOneBottomToast()
    {
        await using var f = await PrivacyFixture.CreateAsync(configure: f => f.Settings.Consent = (_, _) => Task.FromException(new IOException("保存隐私选择失败")));
        var view = Assert.Single(f.Gate.GetVisualDescendants().OfType<MobilePrivacyOnboardingView>()); await f.Gate.ChooseAsync(true); Dispatcher.UIThread.RunJobs();
        Assert.True(f.Gate.RequiresConsent); Assert.Same(view, Assert.Single(f.Gate.GetVisualDescendants().OfType<MobilePrivacyOnboardingView>())); Assert.Contains("保存隐私选择失败", Texts(f.Gate)); Assert.Equal(0, f.Creates);
        Assert.True(Button(f.Gate, "同意并开始使用").IsEnabled); f.Settings.Consent = (_, _) => Task.CompletedTask; await f.Gate.ChooseAsync(true); await f.Gate.PendingStartup; Assert.Equal(1, f.Creates); Assert.Equal(1, f.Startup.Calls);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_ClosingDuringLocalReadWaitsForLateResultsWithoutCreatingTheApplication()
    {
        var read = new TaskCompletionSource<WMAppSettingsState>(TaskCreationOptions.RunContinuationsAsynchronously); CancellationToken token = default;
        await using var f = await PrivacyFixture.CreateAsync(configure: f => f.Settings.Load = (_, t) => { token = t; return read.Task; }, wait: false);
        Assert.True(f.Back.TryDispatch()); f.Gate.Dispose(); Assert.True(token.IsCancellationRequested); Assert.False(f.Gate.PendingDisposal.IsCompleted);
        read.SetResult(new(false, 3, 8, true)); await f.Gate.PendingDisposal; await f.Gate.PendingLoad; Assert.Equal(0, f.Creates); Assert.Equal(0, f.Startup.Calls);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_ClosingDuringSaveWaitsForAnUncooperativeServiceAndRejectsItsLateSuccess()
    {
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); await using var f = await PrivacyFixture.CreateAsync(configure: f => f.Settings.Consent = (_, _) => saved.Task);
        var saving = f.Gate.ChooseAsync(true); f.Gate.Dispose(); Assert.True(f.Settings.ConsentToken.IsCancellationRequested); Assert.False(f.Gate.PendingDisposal.IsCompleted);
        saved.SetResult(); await f.Gate.PendingDisposal; await saving; Assert.Equal(0, f.Creates); Assert.Equal(0, f.Startup.Calls); Assert.False(f.Gate.IsBusy); await f.Gate.ChooseAsync(false); Assert.Single(f.Settings.Consents);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_ReentrantDisposalDuringSaveIsRegisteredBeforeTheServiceRuns()
    {
        await using var f = await PrivacyFixture.CreateAsync(); f.Settings.Consent = (_, _) => { f.Gate.Dispose(); return Task.CompletedTask; };
        await f.Gate.ChooseAsync(true); await f.Gate.PendingDisposal; Assert.Equal(0, f.Creates); Assert.Equal(0, f.Startup.Calls);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_ReentrantDisposalDuringApplicationCreationDrainsTheNewAsyncOwner()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var f = await PrivacyFixture.CreateAsync(accepted: true, configure: f => { f.Application.Release = () => release.Task; f.Factory = () => { f.Gate.Dispose(); return f.Application; }; }, wait: false);
        Assert.Equal(1, f.Application.Disposals); Assert.False(f.Gate.PendingDisposal.IsCompleted); release.SetResult(); await f.Gate.PendingDisposal; await f.Gate.PendingLoad; Assert.Null(f.Gate.ApplicationContent); Assert.Equal(0, f.Startup.Calls);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_StartupFailureDoesNotGateAnAlreadyConsentedApplicationAgain()
    {
        await using var f = await PrivacyFixture.CreateAsync(accepted: true, configure: f => f.Startup.Initialize = _ => Task.FromException(new IOException("startup offline")));
        await f.Gate.PendingStartup; Assert.Same(f.Application, f.Gate.ApplicationContent); Assert.False(f.Gate.RequiresConsent); Assert.DoesNotContain("startup offline", Texts(f.Gate)); Assert.Equal(1, f.Startup.Calls);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_ClosingCancelsTheOwnedStartupWaitAndWaitsForALateTask()
    {
        var startup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var f = await PrivacyFixture.CreateAsync(accepted: true, configure: f => f.Startup.Initialize = _ => startup.Task); await Until(() => f.Startup.Calls == 1);
        f.Gate.Dispose(); Assert.True(f.Startup.Token.IsCancellationRequested); Assert.Equal(1, f.Application.Disposals); Assert.False(f.Gate.PendingDisposal.IsCompleted);
        startup.SetException(new IOException("late startup error")); await f.Gate.PendingDisposal; Assert.Equal(1, f.Startup.Calls);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_ProtocolAndPolicyKeepTheOriginalDestinationsAndNeverRecordConsentByReading()
    {
        await using var f = await PrivacyFixture.CreateAsync(); Click(f.Gate, "《用户协议》"); await f.Gate.PendingAction; Click(f.Gate, "《隐私协议》"); await f.Gate.PendingAction;
        Assert.Equal(["https://thankful.top/protocol", "https://thankful.top/private"], f.External.Opened); Assert.Empty(f.Settings.Consents); Assert.Equal(0, f.Startup.Calls); Assert.Equal(0, f.Creates);
        await f.Gate.OpenLinkAsync("https://unrelated.invalid"); Assert.Equal(2, f.External.Opened.Count);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_LateExternalFailureAfterBrowsingBeginsDoesNotAppearOnTheApplication()
    {
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); await using var f = await PrivacyFixture.CreateAsync(configure: f => f.External.Open = _ => opened.Task);
        var opening = f.Gate.OpenLinkAsync("https://thankful.top/private"); Assert.Same(opening, f.Gate.OpenLinkAsync("https://thankful.top/private"));
        await f.Gate.ChooseAsync(false); opened.SetException(new IOException("late browser error")); await opening; Assert.DoesNotContain("late browser error", Texts(f.Gate)); Assert.DoesNotContain(true, f.Settings.Consents); Assert.Equal(0, f.Startup.Calls);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_ReentrantStartupDisposalHasAnOwnedTaskBeforeCallingTheBorrowedService()
    {
        await using var f = await PrivacyFixture.CreateAsync(accepted: true, configure: f => f.Startup.Initialize = _ => { f.Gate.Dispose(); return Task.CompletedTask; });
        await f.Gate.PendingDisposal; await f.Gate.PendingStartup; Assert.Equal(1, f.Application.Disposals); Assert.Null(f.Gate.ApplicationContent); Assert.Equal(1, f.Startup.Calls);
    }

    [AvaloniaFact]
    public async Task MobilePrivacy_AFailedApplicationDisposeStillDrainsOutstandingStartupWork()
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var f = await PrivacyFixture.CreateAsync(accepted: true, configure: f => { f.Startup.Initialize = _ => pending.Task; f.Application.Release = () => Task.FromException(new IOException("owned release failed")); f.AllowDisposalError = true; });
        await Until(() => f.Startup.Calls == 1); f.Gate.Dispose(); Assert.False(f.Gate.PendingDisposal.IsCompleted);
        pending.SetResult(); var error = await Assert.ThrowsAsync<IOException>(() => f.Gate.PendingDisposal); Assert.Equal("owned release failed", error.Message); Assert.Equal(1, f.Application.Disposals);
    }
}
