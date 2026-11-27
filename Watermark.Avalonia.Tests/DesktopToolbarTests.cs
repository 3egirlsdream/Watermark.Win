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
    public async Task Toolbar_PreservesOriginalCompactCommandsAndTwoLineModeHeading(int width)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-toolbar", Guid.NewGuid().ToString("N"));
        var window = new PhotoWorkspaceWindow(workingRoot: root) { Width = width };
        try
        {
            window.Show(); window.UpdateLayout();
            var history = ByName(window, "历史");
            Assert.False(history.IsEnabled);
            foreach (var name in new[] { "撤销", "重做", "历史", "导出", "更多" })
            {
                var button = ByName(window, name);
                Assert.Equal(28, button.Bounds.Height);
                Assert.Equal(7, button.CornerRadius.TopLeft);
                Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment);
                Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment);
                Assert.True(button.TranslatePoint(new(0, 0), window)!.Value.X >= 0);
                Assert.True(button.TranslatePoint(new(button.Bounds.Width, 0), window)!.Value.X <= width);
                if (name is "撤销" or "重做") Assert.Empty(button.GetVisualDescendants().OfType<TextBlock>());
            }
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "统一海报模板");
            Assert.Equal(44, window.GetVisualDescendants().Single(control => AutomationProperties.GetAutomationId(control) == "desktop-workspace-toolbar").Bounds.Height);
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

    private static Button ByName(Control parent, string name) => Assert.Single(parent.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name);

    [AvaloniaFact]
    public async Task ModeRail_ReusesReadyPreviewAndHistoryAcrossPointerKeyboardAndCropCancel()
    {
        await using var fixture = await HistoryFixture.OpenAsync();
        var host = fixture.Host;
        var window = fixture.Window;
        var rail = Assert.Single(window.GetVisualDescendants().OfType<DesktopFeatureRail>());
        await UntilAsync(() => host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        var original = host.Controller.State;
        Assert.Equal(WMWorkspaceMode.Template, original.Mode);
        var counters = host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).ToArray();

        var multi = rail.ModeButtons[WMWorkspaceMode.MultiFrame];
        var p = multi.TranslatePoint(new Point(multi.Bounds.Width / 2, multi.Bounds.Height / 2), window)!.Value;
        window.MouseDown(p, MouseButton.Left);
        window.MouseUp(p, MouseButton.Left);
        await ModeReady(WMWorkspaceMode.MultiFrame);
        Assert.Equal(original.MultiFrameTool.Draft.Mode, host.Controller.State.MultiFrameTool.Draft.Mode);
        WindowKey(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Same(rail.ModeButtons[WMWorkspaceMode.ColorGrade], window.FocusManager!.GetFocusedElement());
        WindowKey(PhysicalKey.Space);
        await ModeReady(WMWorkspaceMode.ColorGrade);
        WindowKey(PhysicalKey.Tab, RawInputModifiers.Shift);
        WindowKey(PhysicalKey.Enter);
        await ModeReady(WMWorkspaceMode.Template);

        WindowKey(PhysicalKey.Tab, RawInputModifiers.Shift);
        WindowKey(PhysicalKey.Space);
        await ModeReady(WMWorkspaceMode.Crop);
        Assert.True(host.Controller.State.HasTransientEdits);
        WindowKey(PhysicalKey.Escape);
        await ModeReady(WMWorkspaceMode.Template);
        var restored = host.Controller.State;
        Assert.False(restored.HasTransientEdits);
        Assert.Equal(original.CurrentMediaId, restored.CurrentMediaId);
        Assert.Equal(original.PreviewUrl, restored.PreviewUrl);
        Assert.Equal(original.HistoryCursor, restored.HistoryCursor);
        Assert.Equal(original.History, restored.History);
        Assert.Equal(counters, host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));

        async Task ModeReady(WMWorkspaceMode mode)
        {
            await UntilAsync(() => host.Controller.State.Mode == mode && rail.ModeButtons[mode].Classes.Contains("active"));
            window.UpdateLayout();
            Assert.Single(rail.ModeButtons.Values, button => button.Classes.Contains("active"));
        }
        void WindowKey(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, modifiers);
            window.KeyReleaseQwerty(key, modifiers);
        }
    }

    [AvaloniaTheory]
    [InlineData(900, false, 488.1640625)]
    [InlineData(982, false, 570.1640625)]
    [InlineData(1280, true, 892.1640625)]
    public async Task Toolbar_MatchesWebView2ButtonAndIconPositions(int width, bool signedIn, double actionsLeft)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-toolbar-geometry", Guid.NewGuid().ToString("N"));
        var accounts = DispatchProxy.Create<IWMAccountService, DesktopAccountMenuTests.AccountProxy>();
        if (signedIn)
            ((DesktopAccountMenuTests.AccountProxy)accounts).Value = new(true, "toolbar-fixture", "验收账号", "sample", null, false, 0, null);
        var window = new PhotoWorkspaceWindow(accounts: accounts, workingRoot: root) { Width = width };
        try
        {
            window.Show();
            await UntilAsync(() => (bool)typeof(PhotoWorkspaceWindow).GetField("initialized", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!);
            window.UpdateLayout();
            Near(new Rect(4, 8, 99.9453125, 28), Bounds(ByName(window, "导入图片"), window));
            var runs = new[] { ("撤销", 50d), ("重做", 50d), ("历史", 75.9453125), ("导出", 75.9453125), ("更多", 75.9453125) };
            var x = actionsLeft;
            foreach (var (name, commandWidth) in runs)
            {
                var button = ByName(window, name);
                Near(new Rect(x, 8, commandWidth, 28), Bounds(button, window));
                var icon = Assert.Single(button.GetVisualDescendants().OfType<PhosphorIcon>());
                Near(commandWidth == 50 ? new Rect(17, 6, 16, 16) : new Rect(12.4375, 5, 18, 18), Bounds(icon, button));
                if (commandWidth != 50)
                {
                    var caption = Assert.Single(button.GetVisualDescendants().OfType<TextBlock>());
                    Near(new Rect(39.5078125, 6, 24, 16), Bounds(caption, button));
                }
                x += commandWidth + 4;
            }
            var trigger = Assert.Single(window.GetVisualDescendants().OfType<DesktopAccountMenu>()).Trigger;
            Near(signedIn ? new Rect(width - 34, 9, 26, 26) : new Rect(width - 58, 8, 50, 28), Bounds(trigger, window));
            if (!signedIn)
                Near(new Rect(13.53125, 6, 24, 16), Bounds(Assert.Single(trigger.GetVisualDescendants().OfType<TextBlock>()), trigger));
            var headings = window.GetVisualDescendants().OfType<TextBlock>().ToArray();
            var title = Assert.Single(headings, label => label.Text == "模板预设");
            var subtitle = Assert.Single(headings, label => label.Text == "统一海报模板");
            Assert.InRange(Math.Abs(Bounds(title, window).Y - 8.3046875), 0, .03);
            Assert.InRange(Math.Abs(Bounds(subtitle, window).Y - 23.6015625), 0, .03);
            Assert.False(ByName(window, "取消任务").IsVisible);
            Assert.Equal(global::Avalonia.Media.Color.Parse("#4318FF"), Assert.IsAssignableFrom<ISolidColorBrush>(ByName(window, "导出").Background).Color);

            var host = (WMNativeWorkspaceHost)NativeDesignerTestAccess.Field(window, "host");
            await host.Controller.SetModeAsync(WMWorkspaceMode.MultiFrame);
            await UntilAsync(() => title.Text == "多帧合成");
            window.UpdateLayout();
            var subtitleBounds = Bounds(subtitle, window);
            Assert.InRange(Math.Abs(subtitleBounds.Width - subtitle.TextLayout.WidthIncludingTrailingWhitespace), 0, .01);
            Assert.InRange(Math.Abs(Bounds(title, window).Center.X - subtitleBounds.Center.X), 0, .01);
            Assert.InRange(Math.Abs(Bounds(title, window).Y - 8.3046875), 0, .03);
            Assert.InRange(Math.Abs(subtitleBounds.Y - 23.6015625), 0, .03);
        }
        finally
        {
            window.Close(); await UntilAsync(() => !window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        static Rect Bounds(Control control, Control relative) => new(control.TranslatePoint(default, relative)!.Value, control.Bounds.Size);
        static void Near(Rect expected, Rect actual)
        {
            Assert.InRange(Math.Abs(expected.X - actual.X), 0, .03);
            Assert.InRange(Math.Abs(expected.Y - actual.Y), 0, .03);
            Assert.InRange(Math.Abs(expected.Width - actual.Width), 0, .03);
            Assert.InRange(Math.Abs(expected.Height - actual.Height), 0, .03);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Toolbar_TabAndHoverMatchWebView2TintWithoutMovingIconsOrText(bool hasHistory)
    {
        await using var fixture = await HistoryFixture.OpenAsync();
        var window = fixture.Window;
        window.Width = 982;
        if (hasHistory) await fixture.Host.Controller.UndoAsync();
        else await fixture.Host.CreateAsync();
        await UntilAsync(() => ByName(window, "重做").IsEnabled == hasHistory && ByName(window, "历史").IsEnabled == hasHistory);
        window.UpdateLayout();
        window.MouseMove(new Point(530, 150));
        string[] names = hasHistory
            ? ["导入图片", "撤销", "重做", "历史", "导出", "更多", "登录"]
            : ["导入图片", "导出", "更多", "登录"];
        var buttons = names.Select(name => ByName(window, name)).ToArray();
        var geometry = buttons.Select(Geometry).ToArray();
        var counters = fixture.Host.Metrics.Snapshot().Calls;

        Assert.True(buttons[0].Focus(NavigationMethod.Tab));
        for (var i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];
            Assert.Same(button, window.FocusManager!.GetFocusedElement());
            Assert.Null(button.FocusAdorner);
            var tint = Tint(button);
            await UntilAsync(() => Math.Abs(tint.Opacity - .12) < .001
                && Math.Abs(button.GetVisualDescendants().OfType<ContentPresenter>().Single().Opacity - 1) < .001);
            Assert.Equal(new Rect(button.Bounds.Size), new Rect(tint.TranslatePoint(default, button)!.Value, tint.Bounds.Size));
            Assert.Equal(7, tint.CornerRadius.TopLeft);
            var expected = names[i] == "导出" ? Colors.White : global::Avalonia.Media.Color.Parse("#334155");
            Assert.Equal(expected, Assert.IsAssignableFrom<ISolidColorBrush>(tint.Background).Color);
            Assert.Equal(geometry[i], Geometry(button));
            if (i + 1 < buttons.Length)
                window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        }

        var more = ByName(window, "更多");
        var moreCenter = more.TranslatePoint(new Point(more.Bounds.Width / 2, more.Bounds.Height / 2), window)!.Value;
        window.MouseMove(moreCenter);
        await UntilAsync(() => Math.Abs(Tint(more).Opacity - .04) < .001);
        Assert.Same(buttons[^1], window.FocusManager!.GetFocusedElement());
        Assert.Equal(geometry[^2], Geometry(more));
        window.MouseMove(new Point(530, 150));
        await UntilAsync(() => Tint(more).Opacity < .001);
        Assert.Equal(counters.OrderBy(pair => pair.Key), fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));

        static Border Tint(Button button) =>
            Assert.Single(button.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_InteractionTint");

        static (Rect Button, Rect? Icon, Rect? Label) Geometry(Button button) =>
            (button.Bounds, Inside(button.GetVisualDescendants().OfType<PhosphorIcon>().FirstOrDefault(), button),
                Inside(button.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(), button));

        static Rect? Inside(Control? child, Button button) =>
            child?.TranslatePoint(default, button) is { } origin ? new Rect(origin, child.Bounds.Size) : null;
    }

    [AvaloniaFact]
    public async Task WorkbenchMenu_RemovesSelectedMediaThroughTheUndoableWorkspaceCommand()
    {
        await using var fixture = await HistoryFixture.OpenAsync();
        var controller = fixture.Host.Controller;
        var prior = controller.State;
        var media = Assert.Single(prior.Media);
        Assert.True(media.IsSelected);
        var more = ByName(fixture.Window, "更多");
        Click(more);
        var workbench = more.ContextMenu!.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == "工作台");
        var remove = workbench.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == "移除选中图片");
        Assert.True(remove.IsEnabled);
        Click(remove);
        more.ContextMenu.Close();
        await UntilAsync(() => controller.State.Media.Count == 0 && !remove.IsEnabled);
        Assert.Equal(prior.HistoryCursor + 1, controller.State.HistoryCursor);
        Assert.Equal("移除素材", controller.State.History[^1].Label);
        await controller.UndoAsync();
        Assert.Equal(media.Id, Assert.Single(controller.State.Media).Id);
        Assert.Equal(prior.HistoryCursor, controller.State.HistoryCursor);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyWorkspace_ClearsPhotoPresentationAndRestoresCachedPreviewFromHistory(bool removePhoto)
    {
        await using var fixture = await HistoryFixture.OpenAsync();
        var host = fixture.Host;
        var controller = host.Controller;
        var before = controller.State;
        var photo = Assert.Single(before.Media);
        var edited = Preview(host);
        var cache = fixture.Field<NativePreviewBitmapCache>("previewPixels");
        await UntilAsync(() => fixture.Field<string?>("displayedUrl") == before.PreviewUrl);
        await controller.SetCompareOriginalAsync(true);
        var original = controller.State.PreviewUrl;
        Assert.NotEqual(before.PreviewUrl, original);
        await UntilAsync(() => fixture.Field<string?>("displayedUrl") == original);
        var bitmapReads = cache.DecodeCount;
        var metrics = PhotoStages();

        var firstEmpty = new TaskCompletionSource<WMWorkspaceState>(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.Changed += ObserveEmpty;
        try
        {
            if (removePhoto) await controller.RemoveMediaAsync([photo.Id]);
            else await controller.SetHistoryCursorAsync(0);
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

        if (removePhoto) await controller.UndoAsync();
        else await controller.SetHistoryCursorAsync(before.HistoryCursor);
        await UntilAsync(() => !fixture.Field<Button>("emptyPreview").IsEffectivelyVisible
            && fixture.Field<string?>("displayedUrl") == controller.State.PreviewUrl);
        Assert.Equal(photo.Id, Assert.Single(controller.State.Media).Id);
        Assert.Equal(edited, Preview(host));
        Assert.Equal(bitmapReads, cache.DecodeCount);
        Assert.Equal(metrics, PhotoStages());
        if (removePhoto) await controller.RedoAsync();
        else await controller.SetHistoryCursorAsync(0);
        Assert.Null(controller.State.PreviewUrl);
        Assert.Equal(0, host.Surfaces.Count);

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

    [AvaloniaTheory]
    [InlineData(625, 3, 220, 166)]
    [InlineData(360, 8, 231, 324)]
    public async Task HistoryMenu_MatchesWebView2RowsAndKeepsTheLastRecordVisible(int height, int rowCount, int width, int visibleHeight)
    {
        await using var fixture = await HistoryFixture.OpenAsync();
        var window = fixture.Window;
        window.Width = 982;
        window.MinHeight = 200;
        window.Height = height;
        for (var i = 3; i < rowCount; i++) await fixture.CropAsync(.6 - (i - 2) * .04);
        await fixture.Host.Controller.UndoAsync();
        await UntilAsync(() => ByName(window, "重做").IsEnabled);
        var counters = fixture.Host.Metrics.Snapshot().Calls;

        var button = ByName(window, "历史");
        Click(button);
        window.UpdateLayout();
        var menu = button.ContextMenu!;
        var panel = Assert.Single(menu.GetVisualDescendants().OfType<Border>(),
            control => AutomationProperties.GetAutomationId(control) == "desktop-history-menu-panel");
        var scroll = Assert.Single(panel.GetVisualDescendants().OfType<ScrollViewer>());
        Assert.Equal(new Size(width, visibleHeight), panel.Bounds.Size);
        var items = menu.Items.OfType<MenuItem>().ToArray();
        Assert.Equal(rowCount, items.Length);
        Assert.Equal(rowCount * 50 + 16, scroll.Extent.Height);
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var icon = Assert.IsType<PhosphorIcon>(item.Icon);
            var copy = Assert.IsType<StackPanel>(item.Header).Children.OfType<TextBlock>().ToArray();
            Assert.Equal(new Size(220, 50), item.Bounds.Size);
            Assert.Equal(new Point(0, 8 + i * 50), item.TranslatePoint(default, panel));
            Assert.Equal(new Point(16, 8), icon.TranslatePoint(default, item));
            Assert.Equal(new Size(24, 24), icon.Bounds.Size);
            Assert.Equal(new Point(72, 8), copy[0].TranslatePoint(default, item));
            Assert.Equal(new Point(72, 26), copy[1].TranslatePoint(default, item));
            Assert.All(copy, text =>
            {
                Assert.Equal(new Size(132, 16), text.Bounds.Size);
                Assert.Equal(13, text.FontSize);
                Assert.Equal(FontWeight.Medium, text.FontWeight);
            });
        }
        Assert.Equal("已撤销", ((TextBlock)((StackPanel)items[0].Header!).Children[1]).Text);

        scroll.Offset = new Vector(0, scroll.Extent.Height);
        window.UpdateLayout();
        Assert.InRange(items[^1].TranslatePoint(new Point(0, 50), panel)!.Value.Y, 0, visibleHeight - 8);
        menu.Close();
        Assert.Equal(counters.OrderBy(pair => pair.Key), fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
    }

    [AvaloniaFact]
    public async Task HistoryMenu_UsesRealCursorAndPixels_AndOpeningNeverReplaysImages()
    {
        await using var fixture = await HistoryFixture.OpenAsync();
        var window = fixture.Window; var host = fixture.Host; var button = ByName(window, "历史");
        var latest = host.Controller.State; var counters = host.Metrics.Snapshot();
        var preview = host.Surfaces.TryGet(latest.PreviewUrl!, out var original) ? original.ToArray() : throw new Exception("Missing preview");
        for (var i = 0; i < 4; i++)
        {
            Click(button); window.UpdateLayout(); Assert.True(button.ContextMenu!.IsOpen);
            Assert.Equal(latest.History.Reverse().Select(item => item.Label), button.ContextMenu.Items.OfType<MenuItem>().Select(item => AutomationProperties.GetName(item)));
            Assert.All(button.ContextMenu.Items.OfType<MenuItem>().SelectMany(item => Assert.IsType<StackPanel>(item.Header).Children.OfType<TextBlock>()), text => Assert.Equal(window.FontFamily, text.FontFamily));
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None); window.UpdateLayout();
            Assert.False(button.ContextMenu.IsOpen);
        }
        Assert.Equal(counters.Calls.OrderBy(pair => pair.Key), host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
        Click(button); window.UpdateLayout();
        // The second most recent transaction restores the first crop, through the menu click itself.
        Click(button.ContextMenu!.Items.OfType<MenuItem>().ElementAt(1));
        await UntilAsync(() => host.Controller.State.HistoryCursor == latest.History[^2].Cursor && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        await UntilAsync(() => ByName(window, "重做").IsEnabled);
        window.UpdateLayout(); Assert.Equal(.8, host.Controller.State.CropTool.Committed.VisibleWidth, 6);
        Assert.True(ByName(window, "重做").IsEnabled);
        Click(button); window.UpdateLayout();
        Assert.Contains(Assert.IsType<StackPanel>(button.ContextMenu.Items.OfType<MenuItem>().First().Header).Children.OfType<TextBlock>(), text => text.Text == "已撤销");
        await fixture.SelectAsync(host.Controller.State, host.Controller.State.History[^1]);
        Assert.Equal(.6, host.Controller.State.CropTool.Committed.VisibleWidth, 6);
        Assert.True(host.Surfaces.TryGet(host.Controller.State.PreviewUrl!, out var restored)); Assert.Equal(preview, restored.ToArray());
        Assert.Equal(counters.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode), host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
    }

    [AvaloniaFact]
    public async Task HistoryMenu_RejectsEntriesFromThePreviousWorkspace()
    {
        await using var fixture = await HistoryFixture.OpenAsync(); var previous = fixture.Host.Controller.State;
        Click(ByName(fixture.Window, "历史")); fixture.Window.UpdateLayout();
        await fixture.Host.CreateAsync(); fixture.Window.UpdateLayout();
        await fixture.SelectAsync(previous, previous.History[0]);
        Assert.Empty(fixture.Host.Controller.State.Media); Assert.Empty(fixture.Host.Controller.State.History);
        Assert.NotEqual(previous.SessionGeneration, fixture.Host.Controller.State.SessionGeneration);
        await UntilAsync(() => !ByName(fixture.Window, "历史").ContextMenu!.IsOpen);
        Assert.False(ByName(fixture.Window, "历史").ContextMenu!.IsOpen);
    }

    [AvaloniaFact]
    public async Task HistoryMenu_RejectsAReplacedBranchAtTheSameCursor_AndBlocksDuringCrop()
    {
        await using var fixture = await HistoryFixture.OpenAsync(); var previous = fixture.Host.Controller.State;
        await fixture.Host.Controller.UndoAsync();
        await fixture.CropAsync(.4);
        var current = fixture.Host.Controller.State;
        Assert.Equal(previous.HistoryCursor, current.HistoryCursor);
        Assert.NotEqual(previous.History[^1].TransactionId, current.History[^1].TransactionId);
        await fixture.SelectAsync(previous, previous.History[^1]); Assert.Equal(.4, fixture.Host.Controller.State.CropTool.Committed.VisibleWidth, 6);
        await fixture.Host.Controller.BeginCropEditAsync();
        await UntilAsync(() => !ByName(fixture.Window, "历史").IsEnabled); fixture.Window.UpdateLayout();
        Assert.False(ByName(fixture.Window, "历史").IsEnabled);
        await fixture.SelectAsync(current, current.History[0]); Assert.Equal(current.HistoryCursor, fixture.Host.Controller.State.HistoryCursor);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoryMenu_DoesNotDismissAReplacementPreviewOfTheSamePhoto(bool waitInDurableQueue)
    {
        await using var fixture = await HistoryFixture.OpenAsync();
        var host = fixture.Host;
        var controller = host.Controller;
        var applied = fixture.Field<WMNativeAppliedTemplateSession>("appliedSession");
        var initial = WMWorkspaceTemplateEdit.FromCanvas(Document("旧预览", "#AA2121FF"));
        await controller.PreviewTemplateAsync(initial, WMApplyScope.Current);
        await UntilAsync(() => applied.Editor?.Draft.Name == "旧预览");
        var origin = controller.State;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? blockingCommand = null;
        if (waitInDurableQueue)
        {
            var queue = Field<WMDurableCommandQueue>(controller, "durableCommands");
            blockingCommand = queue.RunAsync(() => release.Task);
        }
        else
        {
            lock (Field<object>(applied, "gate")) Field<HashSet<Task>>(applied, "pending").Add(release.Task);
        }

        var restoring = fixture.SelectAsync(origin, origin.History[^2]);
        try
        {
            Assert.False(restoring.IsCompleted);
            var replacement = WMWorkspaceTemplateEdit.FromCanvas(Document("新预览", "#296E39FF"));
            await controller.PreviewTemplateAsync(replacement, WMApplyScope.Current);
            await UntilAsync(() => applied.Editor?.Draft.Name == "新预览");
            var current = controller.State;
            var editor = applied.Editor;
            var pixels = Preview(host);
            var metrics = host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).ToArray();
            Assert.Equal(origin.CurrentMediaId, current.CurrentMediaId);
            Assert.Equal(origin.TemplateId, current.TemplateId);
            Assert.Equal(origin.History, current.History);
            release.TrySetResult();
            await restoring;
            Assert.Same(current, controller.State);
            Assert.Same(editor, applied.Editor);
            Assert.Equal(pixels, Preview(host));
            Assert.Equal(metrics, host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
        }
        finally
        {
            release.TrySetResult();
            if (blockingCommand is not null) await blockingCommand;
            await restoring;
        }
    }

    [AvaloniaFact]
    public async Task HistoryMenu_ResolvesTheCurrentDraftToACachedWorkspaceEntry()
    {
        await using var fixture = await HistoryFixture.OpenAsync();
        var host = fixture.Host;
        var controller = host.Controller;
        await controller.UndoAsync();
        var restored = controller.State;
        var croppedPixels = Preview(host);
        await controller.RedoAsync();
        await controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(Document("待应用", "#AA2121FF")), WMApplyScope.Current);
        await UntilAsync(() => fixture.Field<WMNativeAppliedTemplateSession>("appliedSession").Editor is not null);
        var origin = controller.State;
        var metrics = host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).ToArray();

        var publication = new TaskCompletionSource<WMWorkspaceState>(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.Changed += ObserveHistory;
        try
        {
            var history = ByName(fixture.Window, "历史");
            Click(history);
            Click(history.ContextMenu!.Items.OfType<MenuItem>().ElementAt(1));
            Assert.Equal(WMWorkspaceActivity.Previewing, (await publication.Task.WaitAsync(TimeSpan.FromSeconds(15))).Activity);
            await UntilAsync(() => controller.State.HistoryCursor == restored.HistoryCursor && controller.State.Activity == WMWorkspaceActivity.PreviewReady
                && fixture.Field<WMNativeAppliedTemplateSession>("appliedSession").Editor is null);
        }
        finally { controller.Changed -= ObserveHistory; }
        Assert.False(controller.State.HasTransientEdits);
        Assert.Equal(origin.History.Select(entry => entry.TransactionId), controller.State.History.Select(entry => entry.TransactionId));
        Assert.Equal(croppedPixels, Preview(host));
        Assert.Equal(metrics.Where(pair => pair.Key is WMWorkspaceMetricStage.Decode or WMWorkspaceMetricStage.Replay or WMWorkspaceMetricStage.Encode),
            host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).Where(pair => pair.Key is WMWorkspaceMetricStage.Decode or WMWorkspaceMetricStage.Replay or WMWorkspaceMetricStage.Encode));

        void ObserveHistory(WMWorkspaceState state)
        {
            if (state.HistoryCursor == restored.HistoryCursor && !state.HasTransientEdits) publication.TrySetResult(state);
        }
    }

    private static WMCanvas Document(string name, string background) => new()
    {
        ID = "WORKSPACE-HISTORY-TEMPLATE", Name = name, BackgroundColor = background, LayoutSchemaVersion = 2,
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 240, ReferenceHeight = 180 },
        ImageProperties = new() { Show = false }
    };

    private static byte[] Preview(WMNativeWorkspaceHost host) => host.Surfaces.TryGet(host.Controller.State.PreviewUrl!, out var pixels)
        ? pixels.ToArray() : throw new InvalidOperationException("Missing preview");

    private static T Field<T>(object owner, string field) =>
        (T)owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static void Click(Control control) => control.RaiseEvent(new RoutedEventArgs(control is MenuItem ? MenuItem.ClickEvent : Button.ClickEvent));
    private static async Task UntilAsync(Func<bool> ready)
    {
        var end = DateTime.UtcNow.AddSeconds(15);
        while (!ready() && DateTime.UtcNow < end) await Task.Delay(10);
        Assert.True(ready(), "Native workspace operation did not finish");
    }
    private sealed class HistoryFixture : IAsyncDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-history-toolbar", Guid.NewGuid().ToString("N"));
        public PhotoWorkspaceWindow Window { get; private set; } = null!;
        public WMNativeWorkspaceHost Host { get; private set; } = null!;
        private static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        public static async Task<HistoryFixture> OpenAsync()
        {
            var fixture = new HistoryFixture();
            try
            {
                fixture.Window = new PhotoWorkspaceWindow(workingRoot: fixture.root); fixture.Window.Show();
                await UntilAsync(() => (bool)typeof(PhotoWorkspaceWindow).GetField("initialized", Private)!.GetValue(fixture.Window)!);
                fixture.Host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", Private)!.GetValue(fixture.Window)!;
                using var bitmap = new SKBitmap(400, 300);
                for (var y = 0; y < bitmap.Height; y++) for (var x = 0; x < bitmap.Width; x++) bitmap.SetPixel(x, y, new SKColor((byte)(x % 256), (byte)(y % 256), 100));
                using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100); var bytes = png.ToArray();
                await fixture.Host.Controller.ImportMediaAsync([new WMPhotoImportSource("synthetic.png", _ => Task.FromResult<Stream>(new MemoryStream(bytes, false)))]);
                await fixture.CropAsync(.8); await fixture.CropAsync(.6); fixture.Window.UpdateLayout();
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }
        public async Task CropAsync(double width)
        {
            await Host.Controller.BeginCropEditAsync();
            await Host.Controller.UpdateCropDraftAsync(new WMCropSettings { VisibleWidth = width, VisibleHeight = .8, AspectPreset = WMCropAspectPreset.Free });
            await Host.Controller.CommitCropDraftAsync(); Window.UpdateLayout();
        }
        public Task SelectAsync(WMWorkspaceState snapshot, WMWorkspaceHistoryItem item)
            => (Task)typeof(PhotoWorkspaceWindow).GetMethod("SelectHistoryAsync", Private)!.Invoke(Window, [snapshot, item])!;
        public T Field<T>(string name) => DesktopToolbarTests.Field<T>(Window, name);
        public async ValueTask DisposeAsync()
        {
            if (Window is not null) { Window.Close(); await UntilAsync(() => !Window.IsVisible); }
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
