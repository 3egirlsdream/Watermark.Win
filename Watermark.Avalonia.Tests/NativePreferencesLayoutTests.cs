using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Interactivity;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativePreferencesTests
{
    [AvaloniaFact]
    public async Task Preferences_ReentryDuringSaveLoadsTheCommittedSettings()
    {
        var commit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var current = new WMAppSettingsState(true, 2, 4, true); var loads = 0;
        var settings = new Settings { Load = _ => { loads++; return Task.FromResult(current); }, Update = async (enhanced, count, _) => { await commit.Task; return current = new(enhanced, count, 4, true); } };
        await using var view = Preferences(settings: settings); var window = new Window { Content = view, Width = 1100, Height = 800 }; window.Show();
        try
        {
            await view.LoadAsync(); var number = view.GetVisualDescendants().OfType<NumericUpDown>().Single(); number.Value = 3; view.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = false;
            Click(view, "保存处理设置"); var save = view.PendingAction; var reload = view.LoadAsync(); Assert.Equal(1, loads); Assert.False(reload.IsCompleted);
            commit.SetResult(); await save; await reload; Assert.Equal(2, loads); Assert.Equal(3, number.Value); Assert.False(view.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked);
        }
        finally { commit.TrySetResult(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task Preferences_LateCacheMeasurementCannotReplaceTheNewerSummary()
    {
        var old = new TaskCompletionSource<WMCacheSummary>(TaskCreationOptions.RunContinuationsAsynchronously); var calls = 0;
        var cache = new Cache { Measure = _ => ++calls == 1 ? old.Task : Task.FromResult(new WMCacheSummary(32 * 1024 * 1024, 0, 0)) };
        await using var view = Preferences(cache: cache); var window = new Window { Content = view, Width = 1100, Height = 800 }; window.Show();
        try
        {
            var previous = view.LoadAsync(); await view.LoadAsync(); old.SetResult(new(1024, 0, 0)); await previous; window.UpdateLayout();
            Assert.Contains(Button(view, "清理临时缓存").GetVisualDescendants().OfType<TextBlock>(), text => text.Text?.Contains("32 MB") == true);
        }
        finally { old.TrySetResult(new(0, 0, 0)); window.Close(); }
    }

    [AvaloniaFact]
    public async Task Preferences_ConfirmationIsSingleFlight_AndDisposalPreventsLateDestruction()
    {
        var confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously); var calls = 0; var cache = new Cache();
        var view = Preferences(cache: cache, confirm: (_, _) => { calls++; return confirmation.Task; }); var window = new Window { Content = view, Width = 1100, Height = 800 }; window.Show();
        try
        {
            await view.LoadAsync(); var original = Button(view, "重置图标库"); Click(original); var action = view.PendingAction;
            original.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent)); Assert.Equal(1, calls); Assert.Empty(cache.Cleared);
            var disposing = view.DisposeAsync().AsTask(); Assert.False(disposing.IsCompleted); confirmation.SetResult(true); await action; await disposing; Assert.Empty(cache.Cleared);
        }
        finally { confirmation.TrySetResult(false); window.Close(); await view.DisposeAsync(); }
    }

    [AvaloniaFact]
    public async Task Preferences_InitialFailureKeepsRetryVisible_AndSuccessClearsTheFailureState()
    {
        var calls = 0; var settings = new Settings { Load = _ => ++calls == 1 ? Task.FromException<WMAppSettingsState>(new IOException("offline")) : Task.FromResult(new WMAppSettingsState(true, 2, 4, true)) };
        await using var view = Preferences(settings: settings); var window = new Window { Content = view, Width = 1100, Height = 800 }; window.Show(); var notices = new List<(string, bool)>(); view.Notice += (text, error) => notices.Add((text, error));
        try
        {
            await view.LoadAsync(); window.UpdateLayout(); var retry = Button(view, "重新加载设置"); Assert.True(retry.IsEffectivelyVisible); Assert.Equal(("offline", true), Assert.Single(notices));
            Click(retry); await view.PendingAction; window.UpdateLayout(); Assert.False(retry.IsEffectivelyVisible); Assert.Equal(2, calls);
            Assert.True(Button(view, "保存处理设置").IsEffectivelyVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Preferences_DeactivationCancelsLoading_AndDoesNotPublishAnOldDraft()
    {
        var late = new TaskCompletionSource<WMAppSettingsState>(TaskCreationOptions.RunContinuationsAsynchronously); CancellationToken cancellation = default;
        var settings = new Settings { Load = token => { cancellation = token; return late.Task; } }; await using var view = Preferences(settings: settings);
        var window = new Window { Content = view, Width = 1100, Height = 800 }; window.Show();
        try
        {
            var pending = view.LoadAsync(); view.Deactivate(); Assert.True(cancellation.IsCancellationRequested);
            late.SetResult(new(false, 3, 8, true)); await pending; window.UpdateLayout();
            Assert.False(view.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetName(x) == "保存处理设置").IsEffectivelyVisible);
            Assert.Equal(1, view.GetVisualDescendants().OfType<NumericUpDown>().Single().Maximum);
        }
        finally { late.TrySetResult(new(true, 1, 4, true)); window.Close(); }
    }

    [AvaloniaFact]
    public async Task Preferences_DisposalWaitsForEveryCanceledLoad_IncludingAReplacedOne()
    {
        var first = new TaskCompletionSource<WMAppSettingsState>(TaskCreationOptions.RunContinuationsAsynchronously); var second = new TaskCompletionSource<WMAppSettingsState>(TaskCreationOptions.RunContinuationsAsynchronously); var tokens = new List<CancellationToken>();
        var settings = new Settings { Load = token => { tokens.Add(token); return tokens.Count == 1 ? first.Task : second.Task; } }; var view = Preferences(settings: settings);
        var older = view.LoadAsync(); var latest = view.LoadAsync(); var disposing = view.DisposeAsync().AsTask(); Assert.All(tokens, token => Assert.True(token.IsCancellationRequested)); Assert.False(disposing.IsCompleted);
        second.SetResult(new(true, 2, 4, true)); await latest; Assert.False(disposing.IsCompleted);
        first.SetResult(new(true, 1, 4, true)); await disposing; await older; await view.LoadAsync(); Assert.Equal(2, tokens.Count);
    }

    [AvaloniaFact]
    public async Task Preferences_SaveShowsHeadingProgress_AndPreventsDuplicateRequests()
    {
        var completion = new TaskCompletionSource<WMAppSettingsState>(TaskCreationOptions.RunContinuationsAsynchronously); var calls = 0;
        var settings = new Settings { Update = (_, _, _) => { calls++; return completion.Task; } }; await using var view = Preferences(settings: settings);
        var window = new Window { Content = view, Width = 1100, Height = 800 }; window.Show();
        try
        {
            await view.LoadAsync(); Click(view, "保存处理设置"); var saving = view.GetVisualDescendants().OfType<StackPanel>().Single(x => AutomationProperties.GetAutomationId(x) == "settings-saving-state"); Assert.True(saving.IsEffectivelyVisible); Assert.False(Button(view, "保存处理设置").IsEnabled);
            Click(view, "保存处理设置"); Assert.Equal(1, calls); completion.SetResult(new(true, 2, 4, true)); await view.PendingAction;
            Assert.False(saving.IsVisible); Assert.True(Button(view, "保存处理设置").IsEnabled);
        }
        finally { completion.TrySetResult(new(true, 2, 4, true)); window.Close(); }
    }

    [AvaloniaFact]
    public async Task WorkspaceClose_DrainsASettingsLoadBeforeReleasingItsContent()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-settings-lifetime", Guid.NewGuid().ToString("N"));
        var completion = new TaskCompletionSource<WMAppSettingsState>(TaskCreationOptions.RunContinuationsAsynchronously); CancellationToken cancellation = default;
        var settings = new Settings { Load = token => { cancellation = token; return completion.Task; } }; var services = new NativeApplicationServices(new Membership(), settings, new Cache(), new Updates(), new Resources(), new External());
        var window = new PhotoWorkspaceWindow(workingRoot: root, accounts: new Accounts(), applicationServices: services); window.Show();
        try
        {
            var view = window.GetVisualDescendants().OfType<PreferencesControls>().Single(); var load = view.LoadAsync(); window.Close();
            Assert.True(cancellation.IsCancellationRequested); Assert.True(window.IsVisible); Assert.NotNull(window.Content);
            completion.SetResult(new(true, 2, 4, true)); await load; await WaitAsync(() => !window.IsVisible); Assert.Null(window.Content);
        }
        finally { completion.TrySetResult(new(true, 2, 4, true)); window.Close(); await WaitAsync(() => !window.IsVisible); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [AvaloniaTheory]
    [InlineData(980, 1)] [InlineData(981, 2)] [InlineData(1100, 2)] [InlineData(1360, 2)]
    public async Task Preferences_UsesOriginalWindowBreakpoint_WhenSidebarConsumesContentWidth(int width, int columns)
    {
        using var view = Preferences(); var grid = new Grid { ColumnDefinitions = new("240,*") }; Grid.SetColumn(view, 1); grid.Children.Add(view);
        var window = new Window { Width = width, Height = 900, Content = grid }; window.Show();
        try
        {
            await view.LoadAsync(); window.UpdateLayout();
            var cards = view.GetVisualDescendants().OfType<Grid>().Single(x => x.MaxWidth is 680 or 1060);
            Assert.Equal(columns, cards.ColumnDefinitions.Count);
            Assert.All(cards.Children, card => { var right = card.TranslatePoint(new(card.Bounds.Width, 0), view)!.Value.X; Assert.True(right <= view.Bounds.Width); });
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Preferences_RestoresOriginalHeaderAndRowIconSizes_AndCentersThem()
    {
        using var view = Preferences(); var window = new Window { Width = 1200, Height = 1000, Content = view }; window.Show();
        try
        {
            await view.LoadAsync(); window.UpdateLayout(); var headers = view.GetVisualDescendants().OfType<Border>().Where(x => x.Width == 32 && x.Height == 32).ToArray();
            Assert.Equal(4, headers.Length);
            foreach (var frame in headers)
            {
                var icon = Assert.IsType<PhosphorIcon>(frame.Child); Assert.Equal(24, icon.Bounds.Width); Assert.Equal(24, icon.Bounds.Height);
                var center = icon.TranslatePoint(new(12, 12), frame)!.Value; Assert.InRange(Math.Abs(center.X - 16), 0, .5); Assert.InRange(Math.Abs(center.Y - 16), 0, .5);
            }
            foreach (var button in view.GetVisualDescendants().OfType<Button>())
                foreach (var icon in button.GetVisualDescendants().OfType<PhosphorIcon>()) Assert.Equal(16, icon.Bounds.Width);
            var number = view.GetVisualDescendants().OfType<NumericUpDown>().Single(); Assert.Equal(28, number.Bounds.Width); Assert.Equal(22, number.Bounds.Height);
            var value = number.GetVisualDescendants().OfType<TextPresenter>().Single(); var valueCenter = value.TranslatePoint(new(value.Bounds.Width / 2, value.Bounds.Height / 2), number)!.Value;
            Assert.InRange(Math.Abs(valueCenter.Y - 11), 0, 1); Assert.True(value.TranslatePoint(default, number)!.Value.Y >= 0);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Preferences_LatestLoadWins_WhenOldSettingsIgnoreCancellation()
    {
        var old = new TaskCompletionSource<WMAppSettingsState>(TaskCreationOptions.RunContinuationsAsynchronously); var calls = 0; CancellationToken oldToken = default;
        var settings = new Settings { Load = token => { if (++calls == 1) { oldToken = token; return old.Task; } return Task.FromResult(new WMAppSettingsState(false, 3, 8, true)); } };
        using var view = Preferences(settings: settings); var window = new Window { Width = 1100, Height = 900, Content = view }; window.Show();
        try
        {
            var previous = view.LoadAsync(); await view.LoadAsync();
            old.SetResult(new(true, 1, 4, true)); await previous; window.UpdateLayout();
            Assert.True(oldToken.IsCancellationRequested);
            var number = view.GetVisualDescendants().OfType<NumericUpDown>().Single(); Assert.Equal(8, number.Maximum); Assert.Equal(3, number.Value);
            Assert.False(view.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked);
        }
        finally { old.TrySetResult(new(true, 1, 4, true)); window.Close(); }
    }
}
