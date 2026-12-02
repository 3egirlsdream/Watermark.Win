using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed partial class DesktopTemplateDeletionTests
{
    [AvaloniaFact]
    public async Task OwnedDeletionConfirmationUsesTheClientAreaAndRestoresKeyboardFocusOnCancel()
    {
        await using var fixture = await Fixture.CreateAsync();
        var window = fixture.Window;
        var trigger = Button(fixture.Page, "删除模板 甲模板");
        Assert.True(trigger.Focus(NavigationMethod.Tab));
        Click(trigger);
        await UntilAsync(() => fixture.Confirmations().Length == 1);
        var modal = Assert.Single(fixture.Confirmations());
        Assert.Same(window, TopLevel.GetTopLevel(modal));
        Assert.Empty(window.OwnedWindows);
        Assert.Equal(window.ClientSize, modal.Bounds.Size);
        var frame = modal.GetVisualDescendants().OfType<Border>()
            .Single(control => AutomationProperties.GetAutomationId(control) == "desktop-confirm-frame");
        Assert.Equal(new Size(420, 132), frame.Bounds.Size);
        Assert.Equal(window.ClientSize.Width / 2, frame.Bounds.Center.X, 2);
        Assert.Equal(window.ClientSize.Height / 2, frame.Bounds.Center.Y, 2);
        void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, modifiers);
            if (modal.IsOpen) window.KeyReleaseQwerty(key, modifiers);
            Dispatcher.UIThread.RunJobs();
        }
        window.MouseDown(new Point(10, 20), MouseButton.Left);
        window.MouseUp(new Point(10, 20), MouseButton.Left);
        Press(PhysicalKey.Escape);
        Assert.True(modal.IsVisible);
        window.Close();
        Assert.True(window.IsVisible);
        Press(PhysicalKey.Tab);
        Assert.Same(Button(modal, "取消"), window.FocusManager!.GetFocusedElement());
        Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Same(Button(modal, "确定"), window.FocusManager.GetFocusedElement());
        Press(PhysicalKey.Tab);
        Press(PhysicalKey.Enter);
        await UntilAsync(() => !modal.IsVisible && trigger.IsFocused);
        Assert.True(File.Exists(fixture.Config("DELETE-A")));
        Assert.False(fixture.Toast.IsVisible);
    }

    [AvaloniaFact]
    public async Task DeleteAndToastUndo_RestoreExactConfigurationAndReuseCachedPreviewOnce()
    {
        await using var fixture = await Fixture.CreateAsync();
        var json = await File.ReadAllBytesAsync(fixture.Config("DELETE-A"));
        var old = fixture.Host.Library.Templates.Single(item => item.ID == "DELETE-A").Src;
        await fixture.DeleteAsync("甲模板");
        Assert.False(File.Exists(fixture.Config("DELETE-A")));
        var action = fixture.ToastAction();
        Assert.DoesNotContain(fixture.Page.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "撤销删除");
        Assert.False(fixture.Host.Surfaces.TryGet(old, out _));
        var before = fixture.Host.Metrics.Snapshot();
        Click(action); Click(action);
        await UntilAsync(() => File.Exists(fixture.Config("DELETE-A")) && fixture.Host.Library.Templates.Count == 2 && fixture.Host.Library.Templates.All(item => item.Src.Length > 0));
        await UntilAsync(() => fixture.Message == "模板已恢复");
        Assert.Equal(json, await File.ReadAllBytesAsync(fixture.Config("DELETE-A")));
        var after = fixture.Host.Metrics.Snapshot();
        foreach (var stage in new[] { WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(before.Calls.GetValueOrDefault(stage), after.Calls.GetValueOrDefault(stage));
        Assert.Equal(before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.BlobCreate) + 1, after.Calls.GetValueOrDefault(WMWorkspaceMetricStage.BlobCreate));
        Assert.Equal(2, fixture.Host.Surfaces.Count);
    }

    [AvaloniaFact]
    public async Task IndexedTemplateInARenamedFolder_CanBeEditedSavedDeletedAndRestoredInPlace()
    {
        await using var fixture = await Fixture.CreateAsync(renameFirstFolder: true);
        var source = fixture.Host.Library.Templates.Single(item => item.ID == "DELETE-A");
        Assert.NotEqual(fixture.Config(source.ID), source.Path);
        var directory = Path.GetDirectoryName(source.Path)!;
        var logoPath = Assert.IsType<WMLogo>(source.Canvas.Children.Single()).Path;
        var logoBytes = await File.ReadAllBytesAsync(logoPath);
        var other = await File.ReadAllBytesAsync(fixture.Config("DELETE-B"));

        Click(Button(fixture.Page, "编辑模板 甲模板"));
        await UntilAsync(() => fixture.Window.GetVisualDescendants().OfType<TemplateCanvas>()
            .Any(canvas => canvas.IsEffectivelyVisible && canvas.Editor?.Draft.ID == source.ID && canvas.CurrentFrame is not null));
        var editor = Assert.Single(fixture.Window.GetVisualDescendants().OfType<TemplateCanvas>(), canvas => canvas.IsEffectivelyVisible).Editor!;
        Assert.Equal(logoPath, Assert.IsType<WMLogo>(editor.Draft.Children.Single()).Path);
        var name = Assert.Single(fixture.Window.GetVisualDescendants().OfType<TextBox>(), input => input.IsEffectivelyVisible && AutomationProperties.GetName(input) == "名称");
        Assert.True(name.Focus());
        name.Text = "归档模板已编辑";
        Click(Button(fixture.Window, "保存模板"));
        await UntilAsync(() => fixture.Host.Library.Templates.Any(item => item.ID == source.ID && item.Canvas.Name == "归档模板已编辑") && !editor.IsDirty);
        Assert.False(File.Exists(fixture.Config(source.ID)));
        Assert.Equal(logoBytes, await File.ReadAllBytesAsync(logoPath));
        var bytes = await File.ReadAllBytesAsync(source.Path);
        var reopened = await WMTemplateDocument.LoadAsync(source.Path);
        Assert.Equal("归档模板已编辑", reopened.Name);
        Assert.Equal(logoPath, Assert.IsType<WMLogo>(reopened.Children.Single()).Path);
        Click(Button(fixture.Window, "退出模板编辑"));
        fixture.OpenLibrary();
        await UntilAsync(() => fixture.Page.IsEffectivelyVisible && fixture.Host.Library.Templates.Any(item => item.Path == source.Path && item.Canvas.Name == reopened.Name && item.Src.Length > 0));
        await UntilAsync(() => fixture.Page.GetVisualDescendants().OfType<Button>().Any(button => button.IsEffectivelyVisible
            && AutomationProperties.GetName(button) == "删除模板 " + reopened.Name));

        var before = fixture.Host.Metrics.Snapshot();
        await fixture.DeleteAsync(reopened.Name);
        Assert.False(Directory.Exists(directory));
        Click(fixture.ToastAction());
        await UntilAsync(() => fixture.Host.Library.Templates.Any(item => item.Path == source.Path && item.Src.Length > 0));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(source.Path));
        Assert.Equal(logoBytes, await File.ReadAllBytesAsync(logoPath));
        Assert.False(File.Exists(fixture.Config(source.ID)));
        Assert.Equal(other, await File.ReadAllBytesAsync(fixture.Config("DELETE-B")));
        var after = fixture.Host.Metrics.Snapshot();
        foreach (var stage in new[] { WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(before.Calls.GetValueOrDefault(stage), after.Calls.GetValueOrDefault(stage));
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task RepeatedDeleteClick_UsesOneConfirmationAndRespectsTheChoice(bool confirm, bool otherTemplate)
    {
        await using var fixture = await Fixture.CreateAsync();
        var json = await File.ReadAllBytesAsync(fixture.Config("DELETE-A"));
        var button = Button(fixture.Page, "删除模板 甲模板"); Click(button); Click(otherTemplate ? Button(fixture.Page, "删除模板 乙模板") : button);
        await UntilAsync(() => fixture.Confirmations().Length > 0);
        var confirmation = Assert.Single(fixture.Confirmations());
        fixture.Window.Close();
        Assert.True(fixture.Window.IsVisible);
        Assert.True(confirmation.IsOpen);
        Assert.Contains(confirmation.GetVisualDescendants().OfType<TextBlock>(), text => text.Text?.Contains("甲模板") == true);
        Assert.False(button.IsEnabled); Assert.False(Button(fixture.Page, "上传模板 乙模板").IsEnabled); Assert.False(Button(fixture.Page, "刷新").IsEnabled);
        Assert.True(Button(fixture.Page, "编辑模板 乙模板").IsEnabled); Assert.True(Button(fixture.Page, "新建模板").IsEnabled);
        fixture.Answer(confirm); await UntilAsync(() => fixture.Confirmations().Length == 0);
        if (confirm) await UntilAsync(() => !File.Exists(fixture.Config("DELETE-A")) && fixture.Toast.IsVisible);
        else
        {
            Assert.Equal(json, await File.ReadAllBytesAsync(fixture.Config("DELETE-A")));
            Assert.False(fixture.Toast.IsVisible);
            await fixture.DeleteAsync("甲模板"); Assert.False(File.Exists(fixture.Config("DELETE-A")));
        }
        Assert.True(File.Exists(fixture.Config("DELETE-B")));
        await UntilAsync(() => Button(fixture.Page, "删除模板 乙模板").IsEnabled && Button(fixture.Page, "刷新").IsEnabled);
    }

    [AvaloniaFact]
    public async Task ConsecutiveDeletes_InvalidateTheOldToastAndRestoreOnlyTheCurrentTemplate()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.DeleteAsync("甲模板"); var old = fixture.ToastAction();
        await fixture.DeleteAsync("乙模板"); var current = fixture.ToastAction();
        Click(old); Assert.False(File.Exists(fixture.Config("DELETE-A"))); Assert.False(File.Exists(fixture.Config("DELETE-B")));
        Click(current); await UntilAsync(() => File.Exists(fixture.Config("DELETE-B")) && fixture.Message == "模板已恢复");
        Assert.False(File.Exists(fixture.Config("DELETE-A")));
        Assert.Equal("乙模板", (await WMTemplateDocument.LoadAsync(fixture.Config("DELETE-B"))).Name);
        Click(old); Assert.False(File.Exists(fixture.Config("DELETE-A")));
    }

    [AvaloniaFact]
    public async Task RestoreConflict_PreservesTheReplacementAndKeepsTheSidebarRetryToken()
    {
        await using var fixture = await Fixture.CreateAsync();
        var original = await File.ReadAllBytesAsync(fixture.Config("DELETE-A"));
        await fixture.DeleteAsync("甲模板"); var action = fixture.ToastAction();
        await fixture.Host.SaveAsync(Document("DELETE-A", "新的同 ID 模板"));
        var replacement = await File.ReadAllBytesAsync(fixture.Config("DELETE-A"));
        Click(action); await UntilAsync(() => fixture.Message.Contains("同 ID", StringComparison.Ordinal));
        Assert.Equal(replacement, await File.ReadAllBytesAsync(fixture.Config("DELETE-A")));
        Assert.Equal(Color.Parse("#B34434"), Assert.IsAssignableFrom<ISolidColorBrush>(fixture.Toast.Background).Color);
        await fixture.Host.Library.UpdateFilesAsync(_ => { Directory.Delete(Path.GetDirectoryName(fixture.Config("DELETE-A"))!, true); return Task.CompletedTask; });
        await fixture.OpenTemplateSidebarAsync();
        Click(Button(fixture.Sidebar, "撤销删除"));
        await UntilAsync(() => File.Exists(fixture.Config("DELETE-A")) && fixture.Message == "模板已恢复");
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.Config("DELETE-A")));
    }

    [AvaloniaFact]
    public async Task RestoreConflict_DetectsAnUnindexedCopyAndCanRetryAfterItsIdChanges()
    {
        await using var fixture = await Fixture.CreateAsync(renameFirstFolder: true);
        var original = fixture.Host.Library.Templates.Single(item => item.ID == "DELETE-A");
        var originalBytes = await File.ReadAllBytesAsync(original.Path);
        var logoPath = Assert.IsType<WMLogo>(original.Canvas.Children.Single()).Path;
        var logoBytes = await File.ReadAllBytesAsync(logoPath);
        await fixture.DeleteAsync("甲模板");

        var otherFolder = Path.Combine(fixture.Host.TemplatesRoot, "从资源管理器拷入的模板");
        Directory.CreateDirectory(otherFolder);
        var otherConfig = Path.Combine(otherFolder, "config.json");
        var duplicate = Global.CanvasSerialize(Document(original.ID, "新的同 ID 模板"));
        await File.WriteAllTextAsync(otherConfig, duplicate);
        Assert.Null(fixture.Host.Library.FindPackage(original.ID, null));

        Click(fixture.ToastAction());
        await UntilAsync(() => fixture.Message.Contains("同 ID", StringComparison.Ordinal) || File.Exists(original.Path));
        Assert.Contains("同 ID", fixture.Message);
        Assert.False(File.Exists(original.Path));
        Assert.Equal(duplicate, await File.ReadAllTextAsync(otherConfig));

        await fixture.Host.Library.RefreshChangedAsync();
        Assert.Equal(otherConfig, fixture.Host.Library.FindPackage(original.ID, null)?.Path);
        var unrelated = Global.CanvasSerialize(Document("RESTORE-OTHER", "另一个模板"));
        await File.WriteAllTextAsync(otherConfig, unrelated);
        Assert.Equal(otherConfig, fixture.Host.Library.FindPackage(original.ID, null)?.Path);

        await fixture.OpenTemplateSidebarAsync();
        Click(Button(fixture.Sidebar, "撤销删除"));
        await UntilAsync(() => File.Exists(original.Path) && fixture.Message == "模板已恢复");
        Assert.Equal(original.Path, fixture.Host.Library.FindPackage(original.ID, null)?.Path);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(original.Path));
        Assert.Equal(logoBytes, await File.ReadAllBytesAsync(logoPath));
        Assert.Equal(unrelated, await File.ReadAllTextAsync(otherConfig));
        Assert.False(File.Exists(fixture.Config(original.ID)));
    }

    [AvaloniaFact]
    public async Task RestoreToAnArchivedFolder_PreservesAnUnrelatedPackageInTheStandardFolder()
    {
        await using var fixture = await Fixture.CreateAsync(renameFirstFolder: true);
        var original = fixture.Host.Library.Templates.Single(item => item.ID == "DELETE-A");
        var originalBytes = await File.ReadAllBytesAsync(original.Path);
        await fixture.DeleteAsync("甲模板");

        var occupied = fixture.Config(original.ID);
        Directory.CreateDirectory(Path.GetDirectoryName(occupied)!);
        var unrelated = Global.CanvasSerialize(Document("RESTORE-OTHER", "不同 ID 的模板"));
        await File.WriteAllTextAsync(occupied, unrelated);

        Click(fixture.ToastAction());
        await UntilAsync(() => fixture.Message == "模板已恢复" || fixture.Message.Contains("同 ID", StringComparison.Ordinal));
        Assert.Equal("模板已恢复", fixture.Message);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(original.Path));
        Assert.Equal(unrelated, await File.ReadAllTextAsync(occupied));
    }

    [AvaloniaTheory]
    [InlineData(760)]
    [InlineData(1100)]
    public void ActionToast_MatchesTheOriginalCompactHeightAndCenteredAction(int width)
    {
        using var toast = new NativeToast(); var root = new Grid(); root.Children.Add(toast);
        var window = new Window { Width = width, Height = 700, Content = root }; window.Show();
        try
        {
            toast.Show("模板已移到回收区。", false, "撤销删除", () => { }); window.UpdateLayout();
            Assert.Equal(34, toast.Bounds.Height); Assert.Equal(7, toast.CornerRadius.TopLeft);
            Assert.InRange(Math.Abs(toast.Bounds.Center.X - root.Bounds.Width / 2), 0, .5);
            Assert.Equal(18, root.Bounds.Height - toast.Bounds.Bottom);
            var action = toast.GetVisualDescendants().OfType<Button>().Single(); Assert.Equal(28, action.Bounds.Height);
            Assert.Equal(new Thickness(8, 0), action.Padding); Assert.Equal(11, action.FontSize);
            Assert.Equal(Color.Parse("#DCEAFF"), Assert.IsAssignableFrom<ISolidColorBrush>(action.Foreground).Color);
            var rect = new Rect(action.TranslatePoint(default, toast)!.Value, action.Bounds.Size);
            Assert.InRange(Math.Abs(rect.Center.Y - toast.Bounds.Height / 2), 0, .5);
            toast.Show("模板已恢复"); window.UpdateLayout(); Assert.Equal(34, toast.Bounds.Height);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(900, "当前已是最新版本", false, false, 390.5, 308, 119, 34, 88, 0, 0)]
    [InlineData(900, "无法打开导出目录。", true, false, 385, 308, 130, 34, 99, 0, 0)]
    [InlineData(900, "模板已移到回收区。", false, true, 352.546875, 308, 194.90625, 34, 99, 0, 0)]
    [InlineData(280, "暂时无法完成导出，文件夹可能已被移走或无法访问。请选择其他目录，然后重新导出当前工作台的照片。", true, false,
        16, 276, 248, 66, 209, 209, 99)]
    public void Toast_MatchesWebView2MessageAndActionGeometry(int width, string message, bool error, bool hasAction,
        double x, double y, double bodyWidth, double bodyHeight, int firstLine, int secondLine, int thirdLine)
    {
        using var toast = new NativeToast();
        var host = new Grid { Children = { toast } };
        var window = new Window { Width = width, Height = 360, Content = host };
        window.Show();
        try
        {
            toast.Show(message, error, hasAction ? "撤销删除" : null, hasAction ? () => { } : null);
            window.UpdateLayout();

            Matches(toast, new Rect(x, y, bodyWidth, bodyHeight));
            Assert.Equal(Color.Parse(error ? "#B34434" : "#263447"), Assert.IsAssignableFrom<ISolidColorBrush>(toast.Background).Color);
            var copy = toast.GetVisualDescendants().OfType<TextBlock>().First();
            Assert.Equal(message, copy.Text);
            var lineWidths = copy.TextLayout.TextLines.Select(line => line.Width).ToArray();
            Assert.Equal(new[] { firstLine, secondLine, thirdLine }.Where(line => line > 0).Select(line => (double)line), lineWidths);
            Matches(copy, new Rect(x + 13, y + 9, thirdLine > 0 ? 217 : firstLine, bodyHeight - 18));
            if (hasAction)
            {
                var button = Assert.Single(toast.GetVisualDescendants().OfType<Button>());
                Assert.True(button.Focus(NavigationMethod.Tab));
                Assert.Null(button.FocusAdorner);
                window.UpdateLayout();
                Matches(button, new Rect(477.546875, 311, 64.90625, 28));
                var label = Assert.IsAssignableFrom<TextBlock>(button.Content);
                Matches(label, new Rect(485.546875, 317.75, 48.90625, 14.5));
            }
        }
        finally { window.Close(); }

        // The original WPF WebView2 host measures CSS dimensions in fractional DIP.
        void Matches(Control control, Rect reference)
        {
            var position = control.TranslatePoint(default, host)!.Value;
            Assert.InRange(Math.Abs(position.X - reference.X), 0, .015);
            Assert.InRange(Math.Abs(position.Y - reference.Y), 0, .015);
            Assert.InRange(Math.Abs(control.Bounds.Width - reference.Width), 0, .015);
            Assert.InRange(Math.Abs(control.Bounds.Height - reference.Height), 0, .015);
        }
    }

    private static WMCanvas Document(string id, string name) => new() { ID = id, Name = name, LayoutSchemaVersion = 2, BackgroundColor = "#FFFFFFFF", ImageProperties = new() { Show = false }, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 } };
    private static Button Button(Control root, string name) => root.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.True(condition());
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string root;
        public PhotoWorkspaceWindow Window { get; }
        public WMNativeTemplateLibraryHost Host { get; }
        public TemplateLibraryControls Page { get; }
        public TemplateLibraryControls Sidebar { get; }
        public NativeToast Toast { get; }
        public string Message => Toast.GetVisualDescendants().OfType<NativeCssTextBlock>().Single().Text ?? "";
        private Fixture(string root, PhotoWorkspaceWindow window)
        {
            this.root = root; Window = window;
            T Field<T>(string name) => (T)typeof(PhotoWorkspaceWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Host = Field<WMNativeTemplateLibraryHost>("templateLibrary"); Page = Field<TemplateLibraryControls>("templatePage"); Sidebar = Field<TemplateLibraryControls>("templateSidebar"); Toast = Field<NativeToast>("toast");
        }
        public string Config(string id) => Host.ConfigPath(id);
        public Button ToastAction() => Toast.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "撤销删除");
        public static async Task<Fixture> CreateAsync(bool renameFirstFolder = false)
        {
            var root = Path.Combine(Path.GetTempPath(), "watermark-desktop-delete", Guid.NewGuid().ToString("N"));
            var library = Path.Combine(root, "library"); var templates = Path.Combine(library, "Templates");
            var first = Document("DELETE-A", "甲模板");
            if (renameFirstFolder)
            {
                Directory.CreateDirectory(root);
                var imagePath = Path.Combine(root, "测试图标.png");
                using var image = new SKBitmap(48, 30);
                image.Erase(SKColors.Coral);
                using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                await File.WriteAllBytesAsync(imagePath, png.ToArray());
                first.Children.Add(new WMLogo { ID = "LOGO", Path = imagePath, AutoSetLogo = false, PNode = new WMPNode(0, "0"),
                    Style = new WMStyle { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(25), Height = WMStyleLength.Percent(20) } });
            }
            var store = new WMTemplateStore(); await store.SaveAsync(first, templates); await store.SaveAsync(Document("DELETE-B", "乙模板"), templates);
            if (renameFirstFolder) Directory.Move(Path.Combine(templates, first.ID), Path.Combine(templates, "归档中的旧模板"));
            var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "sessions"), libraryRoot: library);
            var fixture = new Fixture(root, window); window.Show();
            fixture.OpenLibrary();
            await UntilAsync(() => fixture.Page.IsEffectivelyVisible);
            await UntilAsync(() => fixture.Host.Library.Templates.Count == 2 && fixture.Host.Library.Templates.All(item => item.Src.Length > 0));
            await UntilAsync(() => fixture.Page.GetVisualDescendants().OfType<Button>().Count(button => AutomationProperties.GetName(button)?.StartsWith("删除模板 ") == true) == 2);
            return fixture;
        }
        public void OpenLibrary()
        {
            var templatesButton = Button(Window, "模板");
            Click(templatesButton);
            var command = Assert.Single(templatesButton.ContextMenu!.Items.OfType<MenuItem>(), item => (string?)item.Header == "我的模板");
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        public async Task OpenTemplateSidebarAsync()
        {
            Click(Button(Page, "编辑模板 乙模板"));
            await UntilAsync(() => Window.GetVisualDescendants().OfType<Button>()
                .Any(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "退出模板编辑"));
            Click(Button(Window, "退出模板编辑"));
            await UntilAsync(() =>
            {
                Window.UpdateLayout();
                return Sidebar.IsEffectivelyVisible && Sidebar.GetVisualRoot() == Window;
            });
        }
        public DesktopConfirmDialog[] Confirmations()
        {
            Window.UpdateLayout();
            return Window.GetVisualDescendants().OfType<DesktopConfirmDialog>()
                .Where(dialog => dialog.IsOpen && dialog.GetVisualDescendants().OfType<Border>()
                    .Any(border => AutomationProperties.GetName(border) == "删除模板")).ToArray();
        }
        private static IEnumerable<Window> Descendants(Window parent) => parent.OwnedWindows.SelectMany(window => new[] { window }.Concat(Descendants(window)));
        public void Answer(bool confirm)
        {
            var dialog = Assert.Single(Confirmations()); var label = confirm ? "确定" : "取消";
            Click(dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == label));
        }
        public async Task DeleteAsync(string name)
        {
            var path = Host.Library.Templates.Single(item => item.Canvas.Name == name).Path;
            var previousAction = Toast.GetVisualDescendants().OfType<Button>()
                .SingleOrDefault(button => AutomationProperties.GetName(button) == "撤销删除");
            Click(Button(Page, "删除模板 " + name)); await UntilAsync(() => Confirmations().Length > 0); Answer(true);
            await UntilAsync(() => Confirmations().Length == 0 && !File.Exists(path) && Toast.IsVisible && Message.Contains("回收区", StringComparison.Ordinal)
                && !ReferenceEquals(previousAction, ToastAction()));
        }
        public async ValueTask DisposeAsync()
        {
            foreach (var dialog in Confirmations()) dialog.RequestClose();
            foreach (var dialog in Descendants(Window).Reverse().ToArray()) dialog.Close(false);
            Window.Close(); await UntilAsync(() => !Window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
