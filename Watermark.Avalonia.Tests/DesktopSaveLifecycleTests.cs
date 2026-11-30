using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopSaveLifecycleTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-desktop-save-" + Guid.NewGuid().ToString("N"));

    [AvaloniaTheory]
    [InlineData("名称", "关闭前的新名称", true)]
    [InlineData("画布比例", "3:2", true)]
    [InlineData("背景颜色", "#102030FF", true)]
    [InlineData("宽度（像素）", "512", true)]
    [InlineData("画布比例", "not-a-value", false)]
    [InlineData("背景颜色", "not-a-value", false)]
    public async Task Close_OffersContinueOrDiscardForTheFocusedInputWithoutWriting(string label, string value, bool valid)
    {
        await using var fixture = await CreateAsync();
        var input = Input(fixture.Window, label); input.BringIntoView(); fixture.Window.UpdateLayout(); Assert.True(input.Focus());
        var snapshot = Global.CanvasSerialize(fixture.Editor.Draft);
        input.Text = value;
        fixture.Window.Close();
        await Until(() => !fixture.Window.IsVisible || ExitPrompts(fixture.Window).Any());
        Assert.True(fixture.Window.IsVisible, "Closing must not silently discard a focused editor.");
        var dialog = Assert.Single(ExitPrompts(fixture.Window));
        Assert.Equal(valid ? 2 : 1, fixture.Editor.HistoryCount);
        if (!valid)
        {
            Assert.Equal(snapshot, Global.CanvasSerialize(fixture.Editor.Draft));
            Assert.Contains(fixture.Window.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible
                && (text.Text?.Contains("正数") == true || text.Text?.Contains("十六进制") == true));
        }
        dialog.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "继续编辑")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => !ExitPrompts(fixture.Window).Any());
        Assert.True(fixture.Window.IsVisible); Assert.Equal(0, fixture.Calls);
        fixture.Window.Close();
        await Until(() => ExitPrompts(fixture.Window).Any());
        dialog = Assert.Single(ExitPrompts(fixture.Window));
        dialog.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "放弃更改")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => !fixture.Window.IsVisible);
        Assert.Equal(0, fixture.Calls); Assert.False(File.Exists(fixture.Config));
    }

    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Save_CommitsTheFocusedLayerRenameBeforeDisablingTheEditor(bool keyboard)
    {
        await using var fixture = await CreateAsync(configure: AddRenameLayer);
        var input = await FocusLayerRenameAsync(fixture, "  保存前的图层名  ");
        Assert.True(input.IsFocused);
        Assert.False(fixture.Editor.IsDirty);
        var metrics = fixture.Metrics;

        Save(fixture.Window, keyboard);
        await fixture.Saved.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await fixture.Settled();

        var loaded = await WMTemplateDocument.LoadAsync(fixture.Config);
        Assert.Equal("保存前的图层名", Assert.Single(loaded.Children).Name);
        Assert.Equal("保存前的图层名", Assert.Single(fixture.Editor.Draft.Children).Name);
        Assert.Equal(2, fixture.Editor.HistoryCount);
        Assert.False(fixture.Editor.IsDirty);
        Assert.Equal(1, fixture.Calls);
        Assert.Equal(metrics, fixture.Metrics);
        Assert.True(fixture.Editor.Undo());
        Assert.Equal("原图层名", Assert.Single(fixture.Editor.Draft.Children).Name);
        Assert.True(fixture.Editor.Redo());
        Assert.Equal("保存前的图层名", Assert.Single(fixture.Editor.Draft.Children).Name);
    }

    [AvaloniaFact]
    public async Task Close_PromptsForTheFocusedLayerRenameAndSavesItAfterContinuing()
    {
        await using var fixture = await CreateAsync(configure: AddRenameLayer);
        var input = await FocusLayerRenameAsync(fixture, "关闭前的图层名");
        Assert.True(input.IsFocused);
        Assert.False(fixture.Editor.IsDirty);
        var metrics = fixture.Metrics;

        var closing = fixture.Window.RequestCloseAsync();
        await Until(() => closing.IsCompleted || ExitPrompts(fixture.Window).Any());
        Assert.False(closing.IsCompleted);
        Assert.Equal(0, fixture.Calls);
        Assert.False(File.Exists(fixture.Config));
        var prompt = Assert.Single(ExitPrompts(fixture.Window));
        prompt.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "继续编辑")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(await closing.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal("关闭前的图层名", Assert.Single(fixture.Editor.Draft.Children).Name);
        Assert.Equal(2, fixture.Editor.HistoryCount);
        var row = fixture.Window.GetVisualDescendants().OfType<Border>()
            .Single(control => AutomationProperties.GetAutomationId(control) == "layer-row-RENAME");
        await Until(() => row.IsFocused);
        Assert.Equal(metrics, fixture.Metrics);

        closing = fixture.Window.RequestCloseAsync();
        prompt = Assert.Single(ExitPrompts(fixture.Window));
        prompt.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "保存并退出")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(await closing.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.False(fixture.Window.IsVisible);
        Assert.Equal(1, fixture.Calls);
        var final = fixture.Metrics;
        Assert.Equal((metrics.DecodeCount, metrics.LayoutCount, metrics.CompositeCount, metrics.EncodeCount),
            (final.DecodeCount, final.LayoutCount, final.CompositeCount, final.EncodeCount));
        Assert.Equal("关闭前的图层名", Assert.Single((await WMTemplateDocument.LoadAsync(fixture.Config)).Children).Name);
    }

    private static void AddRenameLayer(WMCanvas canvas) => canvas.Children.Add(new WMLine
    {
        ID = "RENAME", Name = "原图层名", Thickness = 2, Color = "#123456FF",
        Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(30), Width = WMStyleLength.Percent(40) }
    });

    private static async Task<TextBox> FocusLayerRenameAsync(Fixture fixture, string value)
    {
        var tree = fixture.Window.GetVisualDescendants().OfType<DesignerLayerTree>().Single();
        tree.BeginRename("RENAME");
        var input = tree.GetVisualDescendants().OfType<TextBox>().Single();
        await Until(() => input.IsFocused);
        input.Text = value;
        return input;
    }

    [AvaloniaFact]
    public async Task SavingWhilePersistenceIsPending_CannotStartAnotherWrite()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = await CreateAsync(() => release.Task);
        try
        {
            Assert.True(Input(fixture.Window, "名称").Focus());
            Save(fixture.Window, keyboard: true);
            Assert.True(fixture.Saving); Assert.Equal(1, fixture.Calls);
            Save(fixture.Window, keyboard: false); Save(fixture.Window, keyboard: true);
            Assert.Equal(1, fixture.Calls);
        }
        finally { release.TrySetResult(); }
        await fixture.Saved.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await fixture.WaitForSaveCount(1);
        Assert.False(fixture.Editor.IsDirty);
    }

    [AvaloniaFact]
    public async Task OwnerClose_WaitsForTheSingleTemplateSaveBeforeClosing()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = await CreateAsync(() => release.Task);
        Input(fixture.Window, "名称").Text = "等待保存完成";
        Save(fixture.Window, keyboard: false);
        Assert.True(fixture.Saving); Assert.Equal(1, fixture.Calls);
        Assert.False(await fixture.Window.RequestCloseAsync());
        var closing = fixture.Window.RequestCloseAsync(waitForSave: true);
        Assert.False(closing.IsCompleted); Assert.True(fixture.Window.IsVisible);
        release.TrySetResult();
        Assert.True(await closing.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.False(fixture.Window.IsVisible); Assert.False(fixture.Saving);
        Assert.Equal(1, fixture.Calls);
        Assert.Equal("等待保存完成", Global.ReadConfig(await File.ReadAllTextAsync(fixture.Config)).Name);
    }

    [AvaloniaFact]
    public async Task OwnerClose_AfterFailedSaveStillOffersContinueEditing()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = await CreateAsync(async () => { await release.Task; throw new IOException("保存失败"); });
        Input(fixture.Window, "名称").Text = "保存失败仍保留的修改";
        Save(fixture.Window, keyboard: false);
        var closing = fixture.Window.RequestCloseAsync(waitForSave: true);
        Assert.False(closing.IsCompleted); release.TrySetResult();
        await Until(() => ExitPrompts(fixture.Window).Any());
        var dialog = Assert.Single(ExitPrompts(fixture.Window));
        dialog.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "继续编辑")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(await closing.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.True(fixture.Window.IsVisible); Assert.True(fixture.Editor.IsDirty);
        Assert.Equal("保存失败仍保留的修改", fixture.Editor.Draft.Name); Assert.Equal(1, fixture.Calls);
    }

    [AvaloniaFact]
    public async Task SaveAndExit_FailedWriteKeepsTheSamePromptAndRetriesOneWriteWithoutRenderingAgain()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempt = 0;
        await using var fixture = await CreateAsync(async () =>
        {
            if (++attempt != 1) return;
            await release.Task;
            throw new IOException("磁盘不可写");
        });
        fixture.Editor.Mutate("名称", () => fixture.Editor.Draft.Name = "保存并退出的新名称");
        await fixture.Settled();
        var version = fixture.Editor.CurrentRevision;
        var metrics = fixture.Metrics;
        var closing = fixture.Window.RequestCloseAsync();
        var prompt = Assert.Single(ExitPrompts(fixture.Window));
        var save = prompt.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "保存并退出");
        var discard = prompt.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "放弃更改");
        try
        {
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, fixture.Calls); Assert.True(fixture.Saving);
            Assert.False(save.IsEffectivelyEnabled); Assert.False(discard.IsEffectivelyEnabled);
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            discard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(closing.IsCompleted); Assert.Equal(1, fixture.Calls);
        }
        finally { release.TrySetResult(); }
        await Until(() => save.IsEffectivelyEnabled);
        Assert.Same(prompt, Assert.Single(ExitPrompts(fixture.Window)));
        Assert.True(fixture.Editor.IsDirty); Assert.False(closing.IsCompleted);
        Assert.False(File.Exists(fixture.Config)); Assert.Equal(version, fixture.Editor.CurrentRevision);
        Assert.Equal(metrics.CompositeCount, fixture.Metrics.CompositeCount);
        Assert.Equal(metrics.DecodeCount, fixture.Metrics.DecodeCount);
        Assert.Equal(metrics.EncodeCount, fixture.Metrics.EncodeCount);
        var editor = fixture.Editor;
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(await closing.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.False(fixture.Window.IsVisible); Assert.False(editor.IsDirty); Assert.Equal(2, fixture.Calls);
        Assert.Equal("保存并退出的新名称", Global.ReadConfig(await File.ReadAllTextAsync(fixture.Config)).Name);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TemplateValidation_SelectsTheLayerWithTheMissingAssetAndPreservesTheSavedTemplate(bool saveAndExit)
    {
        const string brokenId = "invalid-background-layer";
        const string otherId = "other-layer";
        await using var fixture = await CreateAsync(configure: canvas =>
        {
            var first = Assert.IsType<WMContainer>(WMControlTree.Add(canvas, typeof(WMContainer), null));
            first.ID = brokenId;
            first.BackgroundColor = "#FFE4D6FF";
            var other = Assert.IsType<WMContainer>(WMControlTree.Add(canvas, typeof(WMContainer), null));
            other.ID = otherId;
            other.BackgroundColor = "#EFF6FFFF";
        });
        var window = fixture.Window;
        var editor = fixture.Editor;
        await new WMTemplateStore().SaveAsync(editor.Draft, root);
        var saved = await File.ReadAllBytesAsync(fixture.Config);
        var broken = Assert.IsType<WMContainer>(WMControlTree.Find(editor.Draft, brokenId));
        editor.Mutate("更换背景图片", () => broken.Path = Path.Combine(root, "missing-background.png"));
        editor.Select(otherId);
        await fixture.Settled();
        var invalid = Global.CanvasSerialize(editor.Draft);
        var history = editor.HistoryCount;
        var metrics = fixture.Metrics;
        Task<bool>? closing = null;
        Control? prompt = null;

        if (saveAndExit)
        {
            closing = window.RequestCloseAsync();
            prompt = Assert.Single(ExitPrompts(window));
            Click(prompt, "保存并退出");
        }
        else
        {
            Assert.True(window.GetVisualDescendants().OfType<TemplateCanvas>().Single().Focus());
            Save(window, keyboard: true);
        }

        await fixture.WaitForSaveCount(1);
        Assert.Equal(brokenId, editor.SelectedControlId);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible
            && text.Text == "必需图片资源不存在或路径无效。");
        Assert.Equal(saved, await File.ReadAllBytesAsync(fixture.Config));
        Assert.True(editor.IsDirty);
        Assert.Equal(history, editor.HistoryCount);
        Assert.Equal(invalid, Global.CanvasSerialize(editor.Draft));
        Assert.Equal(metrics.CompositeCount, fixture.Metrics.CompositeCount);
        Assert.Equal(metrics.DecodeCount, fixture.Metrics.DecodeCount);
        Assert.Equal(metrics.EncodeCount, fixture.Metrics.EncodeCount);
        if (prompt is not null)
        {
            Assert.Same(prompt, Assert.Single(ExitPrompts(window)));
            Click(prompt, "继续编辑");
            Assert.False(await closing!.WaitAsync(TimeSpan.FromSeconds(15)));
        }

        await fixture.Settled();
        var inspector = window.GetVisualDescendants().OfType<TemplateInspector>().Single();
        Click(inspector, "清除背景图片");
        await fixture.Settled();
        Save(window, keyboard: false);
        await fixture.Saved.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(2, fixture.Calls);
        Assert.False(editor.IsDirty);
        var reopened = await WMTemplateDocument.LoadAsync(fixture.Config);
        Assert.Empty(Assert.IsType<WMContainer>(WMControlTree.Find(reopened, brokenId)).Path ?? "");
        Assert.NotNull(WMControlTree.Find(reopened, otherId));

        static void Click(Control root, string name) => root.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    [AvaloniaFact]
    public async Task ExitPrompt_MatchesTheOriginalLayoutAndKeepsKeyboardFocusInside()
    {
        await using var fixture = await CreateAsync();
        var window = fixture.Window;
        var input = Input(window, "名称");
        Assert.True(input.Focus());
        input.Text = "键盘确认测试";
        var closing = window.RequestCloseAsync();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var prompt = Assert.Single(ExitPrompts(window));
        var frame = prompt.GetVisualDescendants().OfType<Border>().Single(x => AutomationProperties.GetAutomationId(x) == "desktop-designer-exit-frame");
        Assert.Equal(420d, frame.Bounds.Width);
        Assert.Equal(145.55, frame.Bounds.Height, 2);
        Assert.Equal(window.ClientSize.Width / 2, frame.Bounds.Center.X, 3);
        Assert.Equal(window.ClientSize.Height / 2, frame.Bounds.Center.Y, 3);
        Assert.Empty(window.OwnedWindows);
        var buttons = frame.GetVisualDescendants().OfType<Button>().ToArray();
        Assert.Equal(new[] { "保存并退出", "放弃更改", "继续编辑" }, buttons.Select(AutomationProperties.GetName));
        Assert.All(buttons, button =>
        {
            Assert.Equal(28, button.Bounds.Height);
            Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment);
            Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment);
        });
        Press(PhysicalKey.Escape);
        Assert.False(closing.IsCompleted);
        foreach (var button in buttons.Append(buttons[0]))
        {
            Press(PhysicalKey.Tab);
            Assert.Same(button, window.FocusManager!.GetFocusedElement());
        }
        Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Same(buttons[^1], window.FocusManager!.GetFocusedElement());
        buttons[^1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(await closing.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.True(input.IsFocused); Assert.True(fixture.Editor.IsDirty); Assert.Equal(0, fixture.Calls);

        void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, modifiers);
            window.KeyReleaseQwerty(key, modifiers);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task TextEditingShortcuts_RemainLocalToTheFocusedInspector()
    {
        await using var fixture = await CreateAsync();
        var node = "";
        fixture.Editor.Mutate("添加容器", () => node = WMControlTree.Add(fixture.Editor.Draft, typeof(WMContainer), null).ID);
        fixture.Editor.Select(node); await fixture.Settled();
        var input = Input(fixture.Window, "名称"); Assert.True(input.Focus()); input.Text = "尚未提交的图层名";
        var snapshot = Global.CanvasSerialize(fixture.Editor.Draft); var history = fixture.Editor.HistoryCount;
        fixture.Window.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Control);
        fixture.Window.KeyReleaseQwerty(PhysicalKey.D, RawInputModifiers.Control);
        fixture.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        fixture.Window.KeyReleaseQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(snapshot, Global.CanvasSerialize(fixture.Editor.Draft));
        Assert.Single(fixture.Editor.Draft.Children); Assert.Equal(history, fixture.Editor.HistoryCount);
        Assert.Equal(0, fixture.Calls);
    }

    [AvaloniaFact]
    public async Task ActiveCanvasPointerGesture_CannotBeSavedOrCanceledByTheSaveShortcut()
    {
        await using var fixture = await CreateAsync();
        var canvas = fixture.Window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
        Assert.True(canvas.Focus());
        fixture.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        var point = canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), fixture.Window)!.Value;
        fixture.Window.MouseDown(point, MouseButton.Left);
        try
        {
            Assert.True(canvas.IsInteracting);
            Save(fixture.Window, keyboard: true);
            Assert.Equal(0, fixture.Calls); Assert.True(canvas.IsInteracting);
            Assert.False(File.Exists(fixture.Config));
        }
        finally
        {
            fixture.Window.MouseUp(point, MouseButton.Left);
            fixture.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        }
        Assert.False(canvas.IsInteracting);
        Save(fixture.Window, keyboard: true);
        await fixture.Saved.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(1, fixture.Editor.HistoryCount);
    }

    [AvaloniaTheory]
    [InlineData("名称", "最后的名称", true)]
    [InlineData("名称", "最后的名称", false)]
    [InlineData("画布比例", "3:2", true)]
    [InlineData("画布比例", "3:2", false)]
    [InlineData("背景颜色", "#102030FF", true)]
    [InlineData("背景颜色", "#102030FF", false)]
    [InlineData("宽度（像素）", "512", true)]
    [InlineData("宽度（像素）", "512", false)]
    public async Task Save_CommitsTheFocusedInputOnceAndReusesTheSettledScene(string label, string value, bool keyboard)
    {
        await using var fixture = await CreateAsync();
        var input = Input(fixture.Window, label);
        input.BringIntoView(); fixture.Window.UpdateLayout(); Assert.True(input.Focus()); input.Text = value;
        var before = fixture.Metrics;
        Save(fixture.Window, keyboard);
        Assert.True(fixture.Saving || fixture.Saved.Task.IsCompleted, "Focused Ctrl+S must reach the window save command.");
        await fixture.Saved.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await fixture.Settled();
        var loaded = await WMTemplateDocument.LoadAsync(fixture.Config);
        if (label == "名称") Assert.Equal(value, loaded.Name);
        if (label == "画布比例") { Assert.Equal(6000, loaded.CanvasSizing.ReferenceWidth); Assert.Equal(4000, loaded.CanvasSizing.ReferenceHeight); }
        if (label == "背景颜色") Assert.Equal(value, loaded.BackgroundColor);
        if (label == "宽度（像素）") Assert.Equal(512, loaded.CanvasSizing.ReferenceWidth);
        Assert.Equal(2, fixture.Editor.HistoryCount);
        Assert.False(fixture.Editor.IsDirty);
        if (label == "名称") Assert.Equal(before, fixture.Metrics);
        var settled = fixture.Metrics;
        Save(fixture.Window, keyboard: false);
        await fixture.WaitForSaveCount(2);
        Assert.Equal(settled, fixture.Metrics);
        Assert.Equal(2, fixture.Editor.HistoryCount);
    }

    [AvaloniaTheory]
    [InlineData("画布比例", "400:300", true)]
    [InlineData("画布比例", "400:300", false)]
    [InlineData("背景颜色", "#FFFFFFFF", true)]
    [InlineData("背景颜色", "#FFFFFFFF", false)]
    public async Task InvalidFocusedInput_PreventsPersistenceAndCanBeRestoredWithoutHistory(string label, string original, bool keyboard)
    {
        await using var fixture = await CreateAsync();
        var input = Input(fixture.Window, label); input.BringIntoView(); fixture.Window.UpdateLayout(); Assert.True(input.Focus());
        input.Text = "not-a-value";
        var snapshot = Global.CanvasSerialize(fixture.Editor.Draft);
        Save(fixture.Window, keyboard);
        Assert.Equal(0, fixture.Calls);
        Assert.False(File.Exists(fixture.Config));
        Assert.Contains(fixture.Window.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible
            && (text.Text?.Contains("正数") == true || text.Text?.Contains("十六进制") == true));
        Assert.Equal(snapshot, Global.CanvasSerialize(fixture.Editor.Draft));
        Assert.Equal(1, fixture.Editor.HistoryCount);
        input.Text = original;
        Save(fixture.Window, keyboard);
        await fixture.Saved.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(1, fixture.Calls);
        Assert.Equal(1, fixture.Editor.HistoryCount);
        Assert.False(fixture.Editor.IsDirty);
    }

    private async Task<Fixture> CreateAsync(Func<Task>? beforePersist = null, Action<WMCanvas>? configure = null)
    {
        var document = new WMCanvas
        {
            Name = "原名称", LayoutSchemaVersion = 2, BackgroundColor = "#FFFFFFFF",
            ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }
        };
        configure?.Invoke(document);
        var fixture = new Fixture(root, document, beforePersist);
        fixture.Window.Show();
        await fixture.Settled();
        return fixture;
    }

    private static TextBox Input(MainWindow window, string label)
    {
        Control owner;
        if (label is "画布比例" or "宽度（像素）" or "高度（像素）" or "外层画幅比例")
        {
            var overlay = window.GetVisualDescendants().OfType<TemplateLayoutOverlay>().Single();
            overlay.Open();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            owner = overlay;
        }
        else owner = window.GetVisualDescendants().OfType<TemplateInspector>().Single();
        return owner.GetVisualDescendants().OfType<TextBox>().Single(input => AutomationProperties.GetName(input) == label);
    }

    private static IEnumerable<Control> ExitPrompts(MainWindow window) => window.GetVisualDescendants().OfType<Control>()
        .Where(control => AutomationProperties.GetAutomationId(control) == "desktop-designer-exit-overlay");

    private static void Save(MainWindow window, bool keyboard)
    {
        if (keyboard)
        {
            window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
            window.KeyReleaseQwerty(PhysicalKey.S, RawInputModifiers.Control);
        }
        else window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "保存")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public MainWindow Window { get; }
        public WMTemplateEditorState Editor => Window.GetVisualDescendants().OfType<TemplateCanvas>().Single().Editor!;
        public WMDesignSceneMetricsSnapshot Metrics => ((WMNativeDesignerSession)Field("renderer")).Metrics!;
        public bool Saving => (bool)Field("saving");
        public string Config { get; }
        public int Calls;
        public TaskCompletionSource Saved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Fixture(string root, WMCanvas document, Func<Task>? beforePersist)
        {
            Config = Path.Combine(root, document.ID, "config.json");
            Window = new MainWindow(document, defaultTemplatesRoot: root, saveTemplate: async (canvas, target) =>
            {
                Calls++;
                if (beforePersist is not null) await beforePersist();
                await new WMTemplateStore().SaveAsync(canvas, target);
            });
            Window.TemplateSaved += _ => Saved.TrySetResult();
        }
        private object Field(string name) => NativeDesignerTestAccess.Field(Window, name);
        public async Task Settled()
        {
            while (true)
            {
                var render = (Task)Field("renderTask"); await render.WaitAsync(TimeSpan.FromSeconds(15));
                Dispatcher.UIThread.RunJobs();
                if (ReferenceEquals(render, Field("renderTask"))) return;
            }
        }
        public async Task WaitForSaveCount(int count)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (Calls < count || Saving) await Task.Delay(10, timeout.Token);
        }
        public async ValueTask DisposeAsync()
        {
            await WaitForSaveCount(Calls);
            if (!Window.IsVisible) return;
            await Window.Designer.DisposeAsync();
            await Until(() => !Window.IsVisible);
        }
    }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
