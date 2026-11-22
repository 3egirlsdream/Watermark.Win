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

public sealed class MobileShellTests
{
    [AvaloniaTheory]
    [InlineData(320, 700)]
    [InlineData(430, 932)]
    public async Task Shell_RetainsRootPagesAndProtectsNavigationSafeAreas(int width, int height)
    {
        var made = new Dictionary<MobileSection, Page>();
        using var shell = new MobileShell(section => made[section] = new Page());
        var window = new Window { Width = width, Height = height, Content = shell }; window.Show();
        try
        {
            shell.ApplySafeArea(new Thickness(8, 59, 12, 34)); window.UpdateLayout();
            Assert.False(TopLevel.GetAutoSafeAreaPadding(shell));
            var create = ByName(shell, "创作");
            Assert.True(create.Bounds.Height >= 70); Assert.Equal(VerticalAlignment.Center, create.VerticalContentAlignment);
            Assert.All(create.GetVisualDescendants().OfType<PhosphorIcon>(), icon => Assert.Equal(30, icon.Bounds.Height));
            var nav = Assert.IsType<Border>(create.GetVisualAncestors().OfType<Border>().First());
            Assert.Equal(108, nav.Bounds.Height); Assert.Equal(34, nav.Padding.Bottom);
            var sheet = shell.Dialogs.Show<bool>(new TextBox()); window.UpdateLayout();
            var sheetFrame = Assert.Single(shell.Dialogs.GetVisualDescendants().OfType<Border>(), border => border.Child is TextBox);
            Assert.Equal(34, sheetFrame.Padding.Bottom); Assert.Equal(0, shell.Dialogs.Margin.Bottom); sheet.Close(false);
            Assert.True(await shell.NavigateAsync(MobileSection.Templates)); Assert.True(await shell.NavigateAsync(MobileSection.Create));
            Assert.Same(made[MobileSection.Create], shell.CurrentPage); Assert.Equal(2, made.Count);
            var pushed = new Page(); Assert.True(shell.Push(pushed)); window.UpdateLayout(); Assert.False(create.IsEffectivelyVisible);
            Assert.True(await shell.BackAsync()); Assert.Equal(1, pushed.Disposals); Assert.True(create.IsEffectivelyVisible);
            Assert.Equal(0, made[MobileSection.Create].Disposals); shell.Dispose();
            Assert.All(made.Values, page => Assert.Equal(1, page.Disposals));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task PendingNavigation_CannotRaceAnotherRouteOrOutliveDisposal()
    {
        using var shell = new MobileShell(_ => new Page()); var initial = shell.CurrentPage;
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var draft = new Page(); shell.Push(draft, () => answer.Task);
        var pending = shell.NavigateAsync(MobileSection.Profile);
        Assert.True(shell.IsNavigating); Assert.False(await shell.NavigateAsync(MobileSection.Templates));
        Assert.False(shell.Push(new Page())); answer.SetResult(false); Assert.False(await pending);
        Assert.Same(draft, shell.CurrentPage); Assert.Equal(0, draft.Disposals);
        answer = new(TaskCreationOptions.RunContinuationsAsynchronously); pending = shell.BackAsync();
        shell.Dispose(); answer.SetResult(true); Assert.False(await pending); Assert.Equal(1, draft.Disposals);
        Assert.Equal(1, ((Page)initial).Disposals);
    }

    [AvaloniaFact]
    public async Task OverlayStack_ConsumesSystemBackAndProtectsBusyParentsWithoutDesktopWindows()
    {
        var dispatcher = new WMSystemBackDispatcher(); using var shell = new MobileShell(_ => new Page(), dispatcher);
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
        var input = new TextBox { Text = "retained" }; using var shell = new MobileShell(_ => input);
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
        var dispatcher = new WMSystemBackDispatcher(); using var shell = new MobileShell(_ => new Page(), dispatcher);
        var child = new Page(); shell.Push(child); var calls = 0;
        using (dispatcher.Register(() => { calls++; return true; }))
        { Assert.True(dispatcher.TryDispatch()); Assert.Equal(1, calls); Assert.Equal(1, shell.NavigationDepth); }
        Assert.True(dispatcher.TryDispatch()); await Task.Delay(10); Assert.Equal(0, shell.NavigationDepth); Assert.Equal(1, child.Disposals);
    }

    [AvaloniaFact]
    public async Task PushedPage_ReceivesKeyboardBackWithoutAnExtraTap_AndRestoresTheLaunchingControl()
    {
        var launch=new Button { Content="打开编辑" }; using var shell=new MobileShell(_=>new Border { Child=launch });
        var window=new Window { Width=393,Height=800,Content=shell }; window.Show(); window.UpdateLayout();
        try
        {
            launch.Focus(); var child=new Border { Child=new TextBlock { Text="新页面" } }; Assert.True(shell.Push(child));
            await Until(()=>child.IsFocused); window.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            await Until(()=>shell.NavigationDepth==0 && launch.IsFocused); Assert.True(launch.IsEffectivelyVisible);
        }
        finally { window.Close(); }
    }

    private static Button ByName(Control owner, string name) => Assert.Single(owner.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name);
    private static async Task Until(Func<bool> ready) { var end = DateTime.UtcNow.AddSeconds(10); while (!ready() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(ready()); }
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private sealed class Page : UserControl, IDisposable
    { public int Disposals; public void Dispose() => Disposals++; }
}
