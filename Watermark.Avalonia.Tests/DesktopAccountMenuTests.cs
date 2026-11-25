using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using System.Xml.Linq;
using System.Reflection;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopAccountMenuTests
{
    [AvaloniaTheory]
    [InlineData("Vip", 22, 1)] [InlineData("Vip", 22, 2)]
    [InlineData("Expired", 22, 1)] [InlineData("Expired", 22, 2)]
    [InlineData("Coin", 20, 1)] [InlineData("Coin", 20, 2)]
    public void ProductMarks_RenderOriginalSvgPathsColorsAndWinding(string kind, int size, int scale)
    {
        var badge = new DesktopAccountBadge(kind, size); badge.Measure(new(size, size)); badge.Arrange(new Rect(0, 0, size, size));
        using var actual = new RenderTargetBitmap(new PixelSize(size * scale, size * scale), new Vector(96 * scale, 96 * scale)); actual.Render(badge);
        using var png = new MemoryStream(); actual.Save(png); png.Position = 0; using var pixels = SKBitmap.Decode(png);
        using var expected = new SKBitmap(size * scale, size * scale, SKColorType.Bgra8888, SKAlphaType.Premul); using var canvas = new SKCanvas(expected); canvas.Clear(SKColors.Transparent); canvas.Scale(size * scale / 1024f);
        using var svg = typeof(DesktopAccountBadge).Assembly.GetManifestResourceStream("Account." + kind + ".svg")!;
        foreach (var element in XDocument.Load(svg).Root!.Elements())
        {
            using var path = SKPath.ParseSvgPathData((string)element.Attribute("d")!); path.FillType = SKPathFillType.Winding;
            using var paint = new SKPaint { Color = SKColor.Parse((string)element.Attribute("fill")!), IsAntialias = true }; canvas.DrawPath(path, paint);
        }
        for (var y = 0; y < pixels.Height; y++) for (var x = 0; x < pixels.Width; x++)
        {
            var a = pixels.GetPixel(x, y); var e = expected.GetPixel(x, y);
            Assert.InRange(Math.Abs(a.Alpha - e.Alpha), 0, 2);
            if (a.Alpha > 32 && e.Alpha > 32) { Assert.InRange(Math.Abs(a.Red - e.Red), 0, 8); Assert.InRange(Math.Abs(a.Green - e.Green), 0, 8); Assert.InRange(Math.Abs(a.Blue - e.Blue), 0, 8); }
        }
    }

    private static WMAccountState Anonymous => new(false, null, "", null, null, false, 0, null);
    private static WMAccountState User(bool vip = false, string? url = null, string id = "synthetic") => new(true, id, "摄影师", "studio@example.test", url, vip, 12345, vip ? new DateTime(2027, 12, 31) : null);

    [AvaloniaFact]
    public async Task CardActions_RejectQueuedDoubleClick_AndIgnoreClicksAfterClose()
    {
        await using var menu = new DesktopAccountMenu(); var window = Host(menu); var pending = new TaskCompletionSource(); var calls = 0;
        menu.Execute = (_, _) => { calls++; return pending.Task; };
        try
        {
            menu.Open(); var login = Buttons(menu).Single(x => AutomationProperties.GetName(x) == "登录");
            Click(login); Click(login); Assert.Equal(1, calls); Assert.False(menu.IsOpen);
            menu.Open(); Click(login); Assert.Equal(1, calls);
            pending.SetResult(); await menu.PendingAction; menu.Close(); Click(login); Assert.Equal(1, calls);
            menu.Open(); Click(login); Assert.Equal(2, calls);
        }
        finally { pending.TrySetResult(); window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(1000)] [InlineData(1600)]
    public async Task LongIdentity_StaysWithinDesktopViewport_WithCenteredCaptions(int width)
    {
        await using var menu = new DesktopAccountMenu(); menu.Refresh(User(true) with { DisplayName = new string('摄', 150), UserName = new string('a', 200) + "@example.test" });
        var window = Host(menu); window.Width = width; window.UpdateLayout();
        try
        {
            menu.Open(); window.UpdateLayout(); Assert.True(menu.Card.Bounds.Width <= width - 24);
            foreach (var button in Buttons(menu))
            {
                var caption = Assert.IsType<TextBlock>(button.Content); var center = caption.TranslatePoint(new(caption.Bounds.Width / 2, caption.Bounds.Height / 2), button)!.Value;
                Assert.InRange(Math.Abs(center.X - button.Bounds.Width / 2), 0, 1); Assert.InRange(Math.Abs(center.Y - button.Bounds.Height / 2), 0, 1);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task WorkspaceClose_WaitsForEveryAvatarBeforeReleasingItsContent()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-account-lifetime", Guid.NewGuid().ToString("N"));
        var account = DispatchProxy.Create<IWMAccountService, AccountProxy>(); ((AccountProxy)account).Value = User(url: "https://avatar.example.test/one");
        var first = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously); var second = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously); var tokens = new List<CancellationToken>();
        var window = new PhotoWorkspaceWindow(workingRoot: root, accounts: account, commonImageLoader: (url, token) => { tokens.Add(token); return url.EndsWith("one") ? first.Task : second.Task; }); window.Show();
        try
        {
            var menu = window.GetVisualDescendants().OfType<DesktopAccountMenu>().Single();
            menu.Refresh(User(url: "https://avatar.example.test/two", id: "other"));
            window.Close(); Assert.True(window.IsVisible); Assert.NotNull(window.Content); Assert.All(tokens, token => Assert.True(token.IsCancellationRequested));
            var one = NativeImageWindowTests.Pixels(); var two = NativeImageWindowTests.Pixels(); second.SetResult(two); await menu.PendingAvatar;
            Assert.True(window.IsVisible); Assert.NotNull(window.Content);
            first.SetResult(one); await menu.DisposeAsync();
            var until = DateTime.UtcNow.AddSeconds(10); while (window.IsVisible && DateTime.UtcNow < until) await Task.Delay(10);
            Assert.False(window.IsVisible); Assert.Null(window.Content); Assert.Equal(1, one.DisposeCalls); Assert.Equal(1, two.DisposeCalls);
        }
        finally { first.TrySetResult(null); second.TrySetResult(null); window.Close(); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    public class AccountProxy : DispatchProxy
    {
        public WMAccountState Value = Anonymous;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch { "get_State" => Value, "add_Changed" or "remove_Changed" => null, "RefreshAsync" => Task.CompletedTask, _ => throw new InvalidOperationException("Unexpected account call: " + method?.Name) };
    }

    [AvaloniaFact]
    public async Task Anonymous_OpensOriginalThreeActions_AndClosesBeforeDispatch()
    {
        await using var menu = new DesktopAccountMenu(); var window = Host(menu); var actions = new List<DesktopAccountAction>();
        menu.Execute = (action, state) => { Assert.False(menu.IsOpen); Assert.False(state.IsAuthenticated); actions.Add(action); return Task.CompletedTask; };
        try
        {
            foreach (var label in new[] { "开通会员", "登录", "注册" })
            {
                Click(menu.Trigger); Assert.True(menu.IsOpen); window.UpdateLayout();
                Assert.Equal(new[] { "开通会员", "登录", "注册" }, Buttons(menu).Select(AutomationProperties.GetName));
                Assert.True(menu.Card.Bounds.Width >= 280); Assert.Empty(menu.Trigger.GetVisualDescendants().OfType<PhosphorIcon>());
                Click(Buttons(menu).Single(x => AutomationProperties.GetName(x) == label)); await menu.PendingAction;
            }
            Assert.Equal(new[] { DesktopAccountAction.Membership, DesktopAccountAction.Login, DesktopAccountAction.Register }, actions);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public async Task Identity_PreservesOriginalCopyMarksAndCenteredButtons(bool vip)
    {
        await using var menu = new DesktopAccountMenu(); menu.Refresh(User(vip)); var window = Host(menu);
        try
        {
            Click(menu.Trigger); window.UpdateLayout();
            var text = menu.Card.GetVisualDescendants().OfType<TextBlock>().Select(x => x.Text).ToArray();
            Assert.Contains("摄影师", text); Assert.Contains("studio@example.test", text); Assert.Contains("硬币：", text); Assert.Contains("12345", text);
            Assert.Contains(vip ? "会员到期时间：2027-12-31" : "会员已过期", text);
            Assert.Equal(new[] { vip ? "续费会员" : "开通会员", "退出登录" }, Buttons(menu).Select(AutomationProperties.GetName));
            Assert.Equal(new[] { vip ? "Vip" : "Expired", "Coin" }, menu.Card.GetVisualDescendants().OfType<DesktopAccountBadge>().Select(x => x.Kind));
            Assert.All(Buttons(menu), button => { Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment); Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment); });
            var renew = Buttons(menu).First(); Assert.Equal(28, renew.Bounds.Height); Assert.True(renew.Bounds.Width >= 74);
            Assert.Equal(26, Assert.IsType<Border>(menu.Trigger.Content).Bounds.Width);
            var stale = renew; var calls = 0; menu.Execute = (_, _) => { calls++; return Task.CompletedTask; };
            menu.Refresh(Anonymous); Click(stale); Assert.Equal(0, calls);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Escape_ReturnsFocusToTrigger_AndTriggerCanOpenAgain()
    {
        await using var menu = new DesktopAccountMenu(); var window = Host(menu);
        try
        {
            Click(menu.Trigger); Assert.True(menu.IsOpen); Assert.True(menu.Card.IsFocused);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.False(menu.IsOpen); Assert.True(menu.Trigger.IsFocused);
            Assert.Contains(":focus-visible", menu.Trigger.Classes);
            Click(menu.Trigger); Assert.True(menu.IsOpen); menu.Refresh(User()); Assert.True(menu.Card.IsFocused);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Avatar_SharesOneDecodeForBothSizes_AndUnchangedRefreshDoesNotDecodeAgain()
    {
        var calls = 0; var bitmap = NativeImageWindowTests.Pixels();
        var menu = new DesktopAccountMenu((_, _) => { calls++; return Task.FromResult<Bitmap?>(bitmap); });
        menu.Refresh(User(url: "https://avatar.example.test/one")); await menu.PendingAvatar; var window = Host(menu);
        try
        {
            Click(menu.Trigger); window.UpdateLayout();
            var images = menu.Card.GetVisualDescendants().OfType<Image>().Concat(menu.Trigger.GetVisualDescendants().OfType<Image>()).ToArray();
            Assert.Equal(2, images.Length); Assert.All(images, image => Assert.Same(bitmap, image.Source));
            var avatar = menu.Card.GetVisualDescendants().OfType<Border>().Single(x => x.Width == 40 && x.Height == 40);
            using (var render = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(menu.Card.Bounds.Width), (int)Math.Ceiling(menu.Card.Bounds.Height))))
            {
                render.Render(menu.Card); using var png = new MemoryStream(); render.Save(png); png.Position = 0; using var pixels = SKBitmap.Decode(png);
                var top = avatar.TranslatePoint(new(20, 3), menu.Card)!.Value; var center = avatar.TranslatePoint(new(20, 20), menu.Card)!.Value;
                Assert.Equal(SKColors.White, pixels.GetPixel((int)top.X, (int)top.Y));
                Assert.Equal(SKColors.Red, pixels.GetPixel((int)center.X, (int)center.Y));
            }
            menu.Refresh(User(url: "https://avatar.example.test/one")); menu.Close(); menu.Open(); Assert.Equal(1, calls);
            menu.Refresh(Anonymous); Assert.All(images, image => Assert.Null(image.Source)); Assert.Equal(1, bitmap.DisposeCalls);
        }
        finally { window.Close(); await menu.DisposeAsync(); }
        Assert.Equal(1, bitmap.DisposeCalls);
    }

    [AvaloniaFact]
    public async Task Avatar_AccountSwitchAndDisposalDrainEveryLateLoad_WithoutPublishingOldPixels()
    {
        var first = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tokens = new List<CancellationToken>(); var menu = new DesktopAccountMenu((url, token) => { tokens.Add(token); return url.EndsWith("one") ? first.Task : second.Task; });
        menu.Refresh(User(url: "https://avatar.example.test/one")); var old = menu.PendingAvatar;
        menu.Refresh(User(url: "https://avatar.example.test/two", id: "other")); Assert.True(tokens[0].IsCancellationRequested);
        var disposing = menu.DisposeAsync().AsTask(); Assert.True(tokens[1].IsCancellationRequested); Assert.False(disposing.IsCompleted);
        var one = NativeImageWindowTests.Pixels(); var two = NativeImageWindowTests.Pixels();
        second.SetResult(two); await menu.PendingAvatar; Assert.False(disposing.IsCompleted);
        first.SetResult(one); await disposing; await old;
        Assert.Equal(1, one.DisposeCalls); Assert.Equal(1, two.DisposeCalls);
        Assert.All(menu.Trigger.GetVisualDescendants().OfType<Image>(), image => Assert.Null(image.Source));
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public async Task Avatar_FailureKeepsInitial_AndRefreshCanRetry(bool throws)
    {
        var calls = 0; await using var menu = new DesktopAccountMenu((_, _) => ++calls == 1
            ? throws ? Task.FromException<Bitmap?>(new IOException("offline")) : Task.FromResult<Bitmap?>(null)
            : Task.FromResult<Bitmap?>(NativeImageWindowTests.Pixels()));
        menu.Refresh(User(url: "https://avatar.example.test/retry")); await menu.PendingAvatar; var window = Host(menu);
        try
        {
            Assert.Contains(menu.Trigger.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "摄" && text.IsVisible);
            menu.Refresh(User(url: "https://avatar.example.test/retry")); await menu.PendingAvatar;
            Assert.Equal(2, calls); Assert.NotNull(Assert.Single(menu.Trigger.GetVisualDescendants().OfType<Image>()).Source);
        }
        finally { window.Close(); }
    }

    private static Window Host(DesktopAccountMenu menu) { var window = new Window { Width = 700, Height = 500, Content = new Grid { Children = { menu } } }; menu.HorizontalAlignment = HorizontalAlignment.Right; menu.VerticalAlignment = VerticalAlignment.Top; window.Show(); window.UpdateLayout(); return window; }
    private static Button[] Buttons(DesktopAccountMenu menu) => menu.Card.GetVisualDescendants().OfType<Button>().ToArray();
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
