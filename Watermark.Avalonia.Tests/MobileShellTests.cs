using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobilePageNavigatorTests
{
    [AvaloniaFact]
    public async Task PendingNavigation_CannotRaceAnotherRouteOrOutliveDisposal()
    {
        using var shell = new MobilePageNavigator(new Page()); var initial = shell.CurrentPage;
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var draft = new Page(); shell.Push(draft, () => answer.Task);
        var pending = shell.BackAsync();
        Assert.True(shell.IsNavigating); Assert.False(await shell.BackAsync());
        Assert.False(shell.Push(new Page())); answer.SetResult(false); Assert.False(await pending);
        Assert.Same(draft, shell.CurrentPage); Assert.Equal(0, draft.Disposals);
        answer = new(TaskCreationOptions.RunContinuationsAsynchronously); pending = shell.BackAsync();
        shell.Dispose(); answer.SetResult(true); Assert.False(await pending); Assert.Equal(1, draft.Disposals);
        Assert.Equal(1, ((Page)initial).Disposals);
    }

    [AvaloniaFact]
    public async Task OverlayStack_ConsumesSystemBackAndProtectsBusyParentsWithoutDesktopWindows()
    {
        var dispatcher = new WMSystemBackDispatcher(); using var shell = new MobilePageNavigator(new Page(), dispatcher);
        var window = new Window { Width = 390, Height = 844, Content = shell }; window.Show();
        try
        {
            var firstInput = new TextBox { Text = "first" }; var secondInput = new TextBox { Text = "second" };
            var first = shell.Dialogs.Show<string>(firstInput);
            var busy = true; var second = shell.Dialogs.Show<string>(secondInput, canDismiss: () => !busy);
            await Until(() => secondInput.IsFocused);
            Assert.Empty(window.OwnedWindows); Assert.False(shell.CurrentPage.IsEffectivelyEnabled);
            Assert.False(first.Close("wrong")); Assert.True(dispatcher.TryDispatch()); Assert.Equal(2, shell.Dialogs.Count);
            busy = false; Assert.True(second.Close("accepted")); Assert.Equal("accepted", await second.Result); Assert.True(firstInput.IsFocused);
            Assert.True(dispatcher.TryDispatch()); Assert.Null(await first.Result); Assert.Equal(0, shell.Dialogs.Count);
            Assert.True(shell.CurrentPage.IsEffectivelyEnabled); Assert.False(dispatcher.TryDispatch());
            var abandoned = shell.Dialogs.Show<string>(new TextBox()); shell.Dispose();
            Assert.Null(await abandoned.Result); Assert.False(dispatcher.TryDispatch());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Confirmation_RequiresAffirmationAndEscapeRestoresFocus()
    {
        var input = new TextBox { Text = "retained" }; using var shell = new MobilePageNavigator(input);
        var window = new Window { Width = 390, Height = 844, Content = shell }; window.Show();
        try
        {
            input.Focus(); var canceled = shell.Dialogs.ConfirmAsync("离开编辑", "保留当前草稿？"); await Task.Delay(20);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.False(await canceled); Assert.True(input.IsFocused);
            var confirmed = shell.Dialogs.ConfirmAsync("操作确认", "继续执行？");
            Click(ByName(shell.Dialogs, "确定")); Assert.True(await confirmed);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task LaterBackHandlers_GetPriorityBeforeTheShellStack()
    {
        var dispatcher = new WMSystemBackDispatcher(); using var shell = new MobilePageNavigator(new Page(), dispatcher);
        var child = new Page(); shell.Push(child); var calls = 0;
        using (dispatcher.Register(() => { calls++; return true; }))
        { Assert.True(dispatcher.TryDispatch()); Assert.Equal(1, calls); Assert.Equal(1, shell.NavigationDepth); }
        Assert.True(dispatcher.TryDispatch()); await Task.Delay(10); Assert.Equal(0, shell.NavigationDepth); Assert.Equal(1, child.Disposals);
    }

    [AvaloniaFact]
    public async Task PushedPage_ReceivesKeyboardBackWithoutAnExtraTap_AndRestoresTheLaunchingControl()
    {
        var launch=new Button { Content="打开编辑" }; using var shell=new MobilePageNavigator(new Border { Child=launch });
        var window=new Window { Width=393,Height=800,Content=shell }; window.Show(); window.UpdateLayout();
        try
        {
            launch.Focus(); var child=new Border { Child=new TextBlock { Text="新页面" } }; Assert.True(shell.Push(child));
            await Until(()=>child.IsFocused); window.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            await Until(()=>shell.NavigationDepth==0 && launch.IsFocused); Assert.True(launch.IsEffectivelyVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PageStage_KeepsUnderlyingPageStationaryDuringPushAndPop()
    {
        var previous = MobileMotion.PageTransitionsEnabled;
        MobileMotion.PageTransitionsEnabled = true;
        try
        {
            var stage = new MobilePageStage();
            var root = new Border { Name = "root" };
            var pushed = new Border { Name = "pushed" };
            var window = new Window { Width = 393, Height = 800, Content = stage };
            window.Show();
            try
            {
                stage.Show(root, direction: 0, targetPadding: default);
                window.UpdateLayout();
                Assert.Same(root, stage.ActiveChild);

                stage.Show(pushed, direction: 1, targetPadding: default);
                Assert.True(stage.IsTransitioning);
                var rootSlot = Assert.IsType<Border>(root.Parent);
                var pushedSlot = Assert.IsType<Border>(pushed.Parent);
                Assert.Equal(0, ((global::Avalonia.Media.TranslateTransform)rootSlot.RenderTransform!).X);
                Assert.Equal(393, ((global::Avalonia.Media.TranslateTransform)pushedSlot.RenderTransform!).X, 1);

                Control? disposed = null;
                stage.Show(root, direction: -1, targetPadding: default, onOutgoingFinished: c => disposed = c);
                Assert.True(stage.IsTransitioning);
                var underSlot = Assert.IsType<Border>(root.Parent);
                var outgoingSlot = Assert.IsType<Border>(pushed.Parent);
                Assert.Equal(0, ((global::Avalonia.Media.TranslateTransform)underSlot.RenderTransform!).X);
                Assert.Equal(0, ((global::Avalonia.Media.TranslateTransform)outgoingSlot.RenderTransform!).X);

                stage.Clear();
                Assert.Same(pushed, disposed);
            }
            finally { window.Close(); }
        }
        finally { MobileMotion.PageTransitionsEnabled = previous; }
    }

    [AvaloniaFact]
    public void PageStage_RetainedUnderlayStaysAttachedAndReturnsWithoutRebuilding()
    {
        var previous = MobileMotion.PageTransitionsEnabled;
        MobileMotion.PageTransitionsEnabled = false;
        try
        {
            var stage = new MobilePageStage();
            var root = new Border { Name = "root" };
            var page = new Border { Name = "page" };
            var window = new Window { Width = 393, Height = 800, Content = stage };
            window.Show();
            try
            {
                stage.Show(root, direction: 0, targetPadding: default);
                window.UpdateLayout();
                var rootSlot = Assert.IsType<Border>(root.Parent);

                stage.Show(page, direction: 1, targetPadding: default, retainUnderlay: true);
                window.UpdateLayout();
                Assert.Same(page, stage.ActiveChild);
                Assert.Same(rootSlot, root.Parent);
                Assert.Same(window, TopLevel.GetTopLevel(root));

                Control? removed = null;
                stage.Show(root, direction: -1, targetPadding: default, onOutgoingFinished: c => removed = c);
                window.UpdateLayout();
                Assert.Same(page, removed);
                Assert.Same(root, stage.ActiveChild);
                Assert.Same(rootSlot, root.Parent);
                Assert.Same(window, TopLevel.GetTopLevel(root));
            }
            finally { window.Close(); }
        }
        finally { MobileMotion.PageTransitionsEnabled = previous; }
    }

    [AvaloniaFact]
    public async Task ComposedPageStage_ResetsTheReusedSlotAfterInterruptedPop()
    {
        var previous = MobileMotion.PageTransitionsEnabled;
        MobileMotion.PageTransitionsEnabled = true;
        var stage = new MobilePageStage();
        var root = new Border { Background = global::Avalonia.Media.Brushes.Red };
        var page = new Border { Background = global::Avalonia.Media.Brushes.Blue };
        var next = new Border { Background = global::Avalonia.Media.Brushes.Green };
        var window = new Window { Width = 393, Height = 800, Content = stage };
        try
        {
            window.Show();
            stage.Show(root, 0, default);
            window.UpdateLayout();
            stage.Show(page, 1, default);
            await FinishSlideAsync();

            Control? removed = null;
            stage.Show(root, -1, default, outgoing => removed = outgoing);
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            stage.Show(next, 1, default);
            await FinishSlideAsync();

            Assert.Same(page, removed);
            Assert.Same(next, stage.ActiveChild);
            using var frame = window.CaptureRenderedFrame()!;
            using var stream = new MemoryStream();
            frame.Save(stream);
            using var pixels = SkiaSharp.SKBitmap.Decode(stream.ToArray());
            Assert.Equal(new SkiaSharp.SKColor(0, 128, 0), pixels.GetPixel(10, 100));
            Assert.Equal(new SkiaSharp.SKColor(0, 128, 0), pixels.GetPixel(380, 100));
        }
        finally
        {
            window.Close();
            MobileMotion.PageTransitionsEnabled = previous;
        }

        async Task FinishSlideAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            while (stage.IsTransitioning)
            {
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                await Task.Delay(15, timeout.Token);
            }
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static Button ByName(Control owner, string name) => Assert.Single(owner.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name);
    private static async Task Until(Func<bool> ready) { var end = DateTime.UtcNow.AddSeconds(10); while (!ready() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(ready()); }
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private sealed class Page : UserControl, IDisposable
    { public int Disposals; public void Dispose() => Disposals++; }
}
