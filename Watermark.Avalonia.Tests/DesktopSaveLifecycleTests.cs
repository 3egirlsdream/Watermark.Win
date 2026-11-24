using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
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
        await Until(() => !fixture.Window.IsVisible || fixture.Window.OwnedWindows.Any());
        Assert.True(fixture.Window.IsVisible, "Closing must not silently discard a focused editor.");
        var dialog = Assert.Single(fixture.Window.OwnedWindows);
        Assert.Equal(valid ? 2 : 1, fixture.Editor.HistoryCount);
        if (!valid)
        {
            Assert.Equal(snapshot, Global.CanvasSerialize(fixture.Editor.Draft));
            Assert.Contains(fixture.Window.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible
                && (text.Text?.Contains("正数") == true || text.Text?.Contains("十六进制") == true));
        }
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == "继续编辑")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => !fixture.Window.OwnedWindows.Any());
        Assert.True(fixture.Window.IsVisible); Assert.Equal(0, fixture.Calls);
        fixture.Window.Close();
        await Until(() => fixture.Window.OwnedWindows.Any());
        dialog = Assert.Single(fixture.Window.OwnedWindows);
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == "放弃修改")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => !fixture.Window.IsVisible);
        Assert.Equal(0, fixture.Calls); Assert.False(File.Exists(fixture.Config));
    }

    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!condition()) await Task.Delay(10, timeout.Token);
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
        await Until(() => fixture.Window.OwnedWindows.Any());
        var dialog = Assert.Single(fixture.Window.OwnedWindows);
        dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "继续编辑")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(await closing.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.True(fixture.Window.IsVisible); Assert.True(fixture.Editor.IsDirty);
        Assert.Equal("保存失败仍保留的修改", fixture.Editor.Draft.Name); Assert.Equal(1, fixture.Calls);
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

    private async Task<Fixture> CreateAsync(Func<Task>? beforePersist = null)
    {
        var document = new WMCanvas
        {
            Name = "原名称", LayoutSchemaVersion = 2, BackgroundColor = "#FFFFFFFF",
            ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }
        };
        var fixture = new Fixture(root, document, beforePersist);
        fixture.Window.Show();
        await fixture.Settled();
        return fixture;
    }

    private static TextBox Input(MainWindow window, string label)
    {
        var inspector = window.GetVisualDescendants().OfType<TemplateInspector>().Single();
        if (label == "宽度（像素）")
            return inspector.GetVisualDescendants().OfType<InspectorNumericField>().Single(field => AutomationProperties.GetName(field.Number) == label)
                .Number.GetVisualDescendants().OfType<TextBox>().Single();
        return inspector.GetVisualDescendants().OfType<TextBox>().Single(input => AutomationProperties.GetName(input) == label);
    }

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
        private object Field(string name) => typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Window)!;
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
            // Approve only fixture teardown; the cases above exercise the real dialog choices.
            typeof(MainWindow).GetField("ownerCloseApproved", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Window, true);
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close(true);
            Window.Close();
            await Until(() => !Window.IsVisible);
        }
    }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
