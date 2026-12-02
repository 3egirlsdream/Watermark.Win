using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTemplateDropTests
{
    [AvaloniaFact]
    public async Task LibraryDrop_ImportsConfigurationsAndFoldersOnceWithTheirRelativeAssets()
    {
        await using var fixture = await Workbench.OpenAsync();
        var first = fixture.WriteTemplate("模板目录", "FIRST", "目录模板");
        var second = fixture.WriteTemplate("模板文件", "SECOND", "文件模板", "custom.JSON");
        var ordinary = Directory.CreateDirectory(Path.Combine(fixture.Root, "普通文件夹"));
        var unrelated = Path.Combine(ordinary.FullName, "readme.txt");
        File.WriteAllText(unrelated, "plain text");
        var folder = Storage<IStorageFolder>(Path.GetDirectoryName(first)!);
        var duplicate = Storage<IStorageFile>(first);
        var file = Storage<IStorageFile>(second);
        var ignoredFolder = Storage<IStorageFolder>(ordinary.FullName);
        var ignoredFile = Storage<IStorageFile>(unrelated);
        var workspace = fixture.Host.Controller.State;
        var metrics = fixture.Host.Metrics.Snapshot();

        using var transfer = Transfer(folder, duplicate, file, ignoredFolder, ignoredFile, folder);
        Assert.Equal(DragDropEffects.Copy, fixture.Drag(transfer, RawDragEventType.DragEnter, DragDropEffects.Copy | DragDropEffects.Move));
        Assert.All(new IStorageItem[] { folder, duplicate, file, ignoredFolder, ignoredFile }, item => Assert.Equal(0, State(item).PathReads));
        Assert.Equal(DragDropEffects.Copy, fixture.Drag(transfer, RawDragEventType.Drop, DragDropEffects.Copy | DragDropEffects.Move));
        Assert.All(new IStorageItem[] { folder, duplicate, file, ignoredFolder, ignoredFile }, item => Assert.Equal(1, State(item).Disposals));
        await fixture.WaitForImportAsync();

        Assert.Equal(new[] { "FIRST", "SECOND" }, fixture.Library.Library.Templates.Select(item => item.ID).Order());
        Assert.Equal("目录模板", await AssertStoredAsync(fixture.Library.ConfigPath("FIRST"), first));
        Assert.Equal("文件模板", await AssertStoredAsync(fixture.Library.ConfigPath("SECOND"), second));
        Assert.Empty(fixture.Window.OwnedWindows);
        Assert.Equal(workspace.History, fixture.Host.Controller.State.History);
        Assert.Equal(workspace.Media, fixture.Host.Controller.State.Media);
        Assert.Equal(metrics.Calls.OrderBy(pair => pair.Key), fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LibraryDrop_ReplacingAnExistingTemplateUsesTheNativeConfirmation(bool replacementAccepted)
    {
        await using var fixture = await Workbench.OpenAsync();
        var original = fixture.WriteTemplate("初版", "SAME", "已安装");
        await fixture.Library.ImportAsync(original);
        var installed = fixture.Library.ConfigPath("SAME");
        var originalBytes = File.ReadAllBytes(installed);
        var incoming = fixture.WriteTemplate("新版", "SAME", "拖入替换");
        var file = Storage<IStorageFile>(incoming);
        using var transfer = Transfer(file);
        Assert.Equal(DragDropEffects.Copy, fixture.Drag(transfer, RawDragEventType.Drop, DragDropEffects.Copy));
        Button? action = null;
        try
        {
            await Until(() => (action = fixture.Window.GetVisualDescendants().OfType<DesktopConfirmDialog>().Where(dialog => dialog.IsOpen)
                .SelectMany(child => child.GetVisualDescendants().OfType<Button>())
                .SingleOrDefault(button => AutomationProperties.GetAutomationId(button) ==
                    (replacementAccepted ? "desktop-confirm-accept" : "desktop-confirm-cancel"))) is { Bounds.Width: > 0 });
            Assert.Equal(1, State(file).Disposals);
            Assert.Equal(originalBytes, File.ReadAllBytes(installed));
            Assert.Single(fixture.Window.GetVisualDescendants().OfType<DesktopConfirmDialog>());
            action!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await fixture.WaitForImportAsync();
            Assert.Empty(fixture.Window.GetVisualDescendants().OfType<DesktopConfirmDialog>());
            if (replacementAccepted) Assert.Equal("拖入替换", await AssertStoredAsync(installed, incoming));
            else Assert.Equal(originalBytes, File.ReadAllBytes(installed));
        }
        finally { foreach (var modal in fixture.Window.GetVisualDescendants().OfType<DesktopConfirmDialog>().ToArray()) modal.RequestClose(); }
    }

    [AvaloniaFact]
    public async Task LibraryDrop_RejectsMoveOnlyAndUnrelatedItemsBeforeOpeningAnyFiles()
    {
        await using var fixture = await Workbench.OpenAsync();
        var source = fixture.WriteTemplate("模板", "MOVE", "待导入");
        var valid = Storage<IStorageFile>(source);
        using (var transfer = Transfer(valid))
        {
            Assert.Equal(DragDropEffects.None, fixture.Drag(transfer, RawDragEventType.Drop, DragDropEffects.Move));
            Assert.Equal(0, State(valid).PathReads + State(valid).Disposals);
        }
        var folder = Storage<IStorageFolder>(Directory.CreateDirectory(Path.Combine(fixture.Root, "空目录")).FullName);
        var photo = Storage<IStorageFile>(Path.Combine(fixture.Root, "photo.png"));
        using (var transfer = Transfer(folder, photo))
            Assert.Equal(DragDropEffects.None, fixture.Drag(transfer, RawDragEventType.Drop, DragDropEffects.Copy));
        Assert.Equal(1, State(folder).Disposals);
        Assert.Equal(1, State(photo).Disposals);
        await fixture.WaitForImportAsync();
        Assert.Empty(fixture.Library.Library.Templates);
        Assert.Empty(fixture.Host.Controller.State.Media);
    }

    [AvaloniaTheory]
    [InlineData(false, "已导入 1 个模板，跳过 1 个，失败 1 个。")]
    [InlineData(true, "已导入 2 个模板，失败 1 个。")]
    public async Task LibraryDrop_MixedBatchRetainsFailuresAfterLaterImports(bool replace, string summary)
    {
        await using var fixture = await Workbench.OpenAsync();
        var existing = fixture.WriteTemplate("初版", "SAME", "已安装");
        await fixture.Library.ImportAsync(existing);
        var installed = fixture.Library.ConfigPath("SAME");
        var originalConfig = File.ReadAllBytes(installed);
        var malformed = Path.Combine(fixture.Root, "无效模板.json");
        File.WriteAllText(malformed, "{}");
        var replacement = fixture.WriteTemplate("新版", "SAME", "拖入替换");
        var next = fixture.WriteTemplate("新模板", "NEXT", "随后导入");
        using var transfer = Transfer(Storage<IStorageFile>(malformed), Storage<IStorageFile>(replacement), Storage<IStorageFile>(next));
        Assert.Equal(DragDropEffects.Copy, fixture.Drag(transfer, RawDragEventType.Drop, DragDropEffects.Copy));
        var toast = Field<NativeToast>(fixture.Window, "toast");

        try
        {
            var actionId = replace ? "desktop-confirm-accept" : "desktop-confirm-cancel";
            Button? action = null;
            await Until(() => (action = fixture.Window.GetVisualDescendants().OfType<DesktopConfirmDialog>().Where(dialog => dialog.IsOpen)
                .SelectMany(child => child.GetVisualDescendants().OfType<Button>())
                .SingleOrDefault(button => AutomationProperties.GetAutomationId(button) == actionId)) is { Bounds.Width: > 0 });
            Assert.Equal(originalConfig, File.ReadAllBytes(installed));
            Assert.False(File.Exists(fixture.Library.ConfigPath("NEXT")));
            Assert.False(toast.IsVisible);
            action!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await fixture.WaitForImportAsync();

            if (replace) Assert.Equal("拖入替换", await AssertStoredAsync(installed, replacement));
            else Assert.Equal(originalConfig, File.ReadAllBytes(installed));
            Assert.Equal("随后导入", await AssertStoredAsync(fixture.Library.ConfigPath("NEXT"), next));
            Assert.Equal(new[] { "NEXT", "SAME" }, fixture.Library.Library.Templates.Select(item => item.ID).Order());
            Assert.True(toast.IsVisible);
            var icon = Assert.Single(toast.GetVisualDescendants().OfType<PhosphorIcon>());
            Assert.Equal(Color.Parse("#E52636"), Assert.IsAssignableFrom<ISolidColorBrush>(global::Avalonia.Controls.Documents.TextElement.GetForeground(icon)).Color);
            Assert.Equal(summary + "首个失败文件为“无效模板.json”。模板配置缺少 ID。", Assert.Single(toast.GetVisualDescendants().OfType<NativeCssTextBlock>()).Text);
            Assert.Empty(fixture.Host.Controller.State.History);
        }
        finally { foreach (var modal in fixture.Window.GetVisualDescendants().OfType<DesktopConfirmDialog>().ToArray()) modal.RequestClose(); }
    }

    [AvaloniaFact]
    public async Task LibraryDrop_ShutdownWaitsForAnAcceptedImportAndIgnoresFurtherDrops()
    {
        await using var fixture = await Workbench.OpenAsync();
        var source = fixture.WriteTemplate("模板", "FINISH", "等待写入");
        var next = fixture.WriteTemplate("另一个", "NEXT", "关闭后拖入");
        using var first = Transfer(Storage<IStorageFile>(source));
        using var second = Transfer(Storage<IStorageFile>(next));
        var refreshLock = Field<SemaphoreSlim>(fixture.Library.Library, "refreshLock");
        await refreshLock.WaitAsync();
        try
        {
            Assert.Equal(DragDropEffects.Copy, fixture.Drag(first, RawDragEventType.Drop, DragDropEffects.Copy));
            Assert.True(Field<bool>(fixture.Window, "importingTemplate"));
            Assert.Equal(DragDropEffects.None, fixture.Drag(second, RawDragEventType.Drop, DragDropEffects.Copy));
            fixture.Window.Close();
            await Until(() => Field<bool>(fixture.Window, "closing"));
            Assert.True(fixture.Window.IsVisible);
            Assert.False(File.Exists(fixture.Library.ConfigPath("FINISH")));
        }
        finally { refreshLock.Release(); }
        await Until(() => !fixture.Window.IsVisible);
        Assert.Equal("等待写入", await AssertStoredAsync(fixture.Library.ConfigPath("FINISH"), source));
        Assert.False(File.Exists(fixture.Library.ConfigPath("NEXT")));
    }

    private static async Task<string> AssertStoredAsync(string installed, string source)
    {
        var document = await WMTemplateDocument.LoadAsync(installed);
        Assert.Equal(2, document.LayoutSchemaVersion);
        var logo = Assert.IsType<WMLogo>(Assert.Single(document.Children));
        Assert.Equal("0", logo.PNode.PID);
        Assert.Equal(0, logo.PNode.SEQ);
        Assert.Equal(30, logo.Style.Left!.Value);
        Assert.Equal(25, logo.Style.Width.Value);
        Assert.Equal(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(source)!, "assets", "logo.png")), File.ReadAllBytes(logo.Path));
        Assert.StartsWith(Path.GetDirectoryName(installed)! + Path.DirectorySeparatorChar, Path.GetFullPath(logo.Path), StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(source));
        return document.Name;
    }

    private static DataTransfer Transfer(params IStorageItem[] items)
    {
        var data = new DataTransfer();
        foreach (var item in items) data.Add(DataTransferItem.CreateFile(item));
        return data;
    }

    private static T Storage<T>(string path) where T : class, IStorageItem
    {
        var item = DispatchProxy.Create<T, DropStorage>();
        State(item).Path = new Uri(path);
        return item;
    }

    private static DropStorage State(IStorageItem item) => (DropStorage)(object)item;

    public class DropStorage : DispatchProxy
    {
        public Uri Path = null!;
        public int PathReads;
        public int Disposals;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            switch (method?.Name)
            {
                case "get_Path": PathReads++; return Path;
                case "Dispose": Disposals++; return null;
                default: throw new InvalidOperationException($"Unexpected storage call to {method?.Name}");
            }
        }
    }

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static async Task Until(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(12);
        while (!ready() && DateTime.UtcNow < deadline) await Task.Delay(15);
        Assert.True(ready());
    }

    private sealed class Workbench : IAsyncDisposable
    {
        private readonly TemplateLibraryControls page;
        private DragDropEffects effect;
        public string Root { get; } = Directory.CreateTempSubdirectory("wm-template-drop-").FullName;
        public PhotoWorkspaceWindow Window { get; }
        public WMNativeTemplateLibraryHost Library => Field<WMNativeTemplateLibraryHost>(Window, "templateLibrary");
        public WMNativeWorkspaceHost Host => Field<WMNativeWorkspaceHost>(Window, "host");

        private Workbench()
        {
            Window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(Root, "workspace"), libraryRoot: Path.Combine(Root, "library"))
            { Width = 1020, Height = 700 };
            page = Field<TemplateLibraryControls>(Window, "templatePage");
            page.AddHandler(DragDrop.DragEnterEvent, (_, e) => effect = e.DragEffects);
            page.AddHandler(DragDrop.DropEvent, (_, e) => effect = e.DragEffects);
        }

        public static async Task<Workbench> OpenAsync()
        {
            var fixture = new Workbench();
            fixture.Window.Show();
            await Until(() => Field<bool>(fixture.Window, "initialized"));
            typeof(PhotoWorkspaceWindow).GetMethod("ShowLibrary", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(fixture.Window, [true]);
            fixture.Window.UpdateLayout();
            return fixture;
        }

        public DragDropEffects Drag(DataTransfer data, RawDragEventType kind, DragDropEffects allowed)
        {
            effect = DragDropEffects.None;
            var position = page.TranslatePoint(new Point(page.Bounds.Width / 2, page.Bounds.Height - 40), Window)!.Value;
            if (kind == RawDragEventType.Drop)
            {
                Window.DragDrop(position, RawDragEventType.DragEnter, data, allowed);
                effect = DragDropEffects.None;
            }
            Window.DragDrop(position, kind, data, allowed);
            return effect;
        }

        public Task WaitForImportAsync() => Until(() => !Field<bool>(Window, "importingTemplate"));

        public string WriteTemplate(string folder, string id, string name, string configName = "config.json")
        {
            var directory = Directory.CreateDirectory(Path.Combine(Root, folder, "assets"));
            using var image = new SKBitmap(32, 24);
            image.Erase(SKColors.Coral);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(directory.FullName, "logo.png"), png.ToArray());
            var canvas = new WMCanvas
            {
                ID = id, Name = name, LayoutSchemaVersion = 2, ImageProperties = new() { Show = false },
                CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 640, ReferenceHeight = 480 }
            };
            canvas.Children.Add(new WMLogo
            {
                ID = "LOGO", Name = "图标", PNode = new(0, "0"), Path = "assets/logo.png", Percent = 12,
                Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(30), Top = WMStyleLength.Percent(30),
                    Width = WMStyleLength.Percent(25), Height = WMStyleLength.Percent(25) }
            });
            var path = Path.Combine(directory.Parent!.FullName, configName);
            File.WriteAllText(path, Global.CanvasSerializeTemplateFile(canvas));
            return path;
        }

        public async ValueTask DisposeAsync()
        {
            if (Window.IsVisible) Window.Close();
            await Until(() => !Window.IsVisible);
            Directory.Delete(Root, recursive: true);
        }
    }
}
