using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeAppliedTemplateTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-native-applied-tests", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreviewAndCommit_ReuseTheSamePixelsAndRenderingStages(bool resource)
    {
        await using var host = await HostAsync();
        var template = Template();
        if (resource) template.Children.Add(new WMLogo { ID = "LOGO", Path = Photo("logo.png", SKColors.LimeGreen),
            Style = new WMStyle { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(60), Top = WMStyleLength.Percent(30),
                Width = WMStyleLength.Percent(20), Height = WMStyleLength.Percent(20) } });
        await host.Controller.PreviewTemplateAsync(new(template.ID, Global.CanvasSerialize(template)), WMApplyScope.Current);
        Assert.NotNull(host.Controller.State.TemplateLayout);
        await using var session = new WMNativeAppliedTemplateSession(host.Controller);
        Assert.True(session.Present(host.Controller.State));
        var editor = session.Editor!;
        var history = host.Controller.State.History.Count;
        var before = host.Metrics.Snapshot();
        editor.Select("LINE");
        await session.WaitForPreviewAsync();
        AssertStages(before, host.Metrics.Snapshot(), 0);
        editor.BeginTransaction("修改线条颜色");
        for (var i = 0; i < 40; i++)
            editor.Mutate("修改线条颜色", () => ((WMLine)editor.Draft.Children[0]).Thickness = 2 + i);
        editor.CommitTransaction();
        // An unrelated UI refresh during the debounce must preserve the edited draft and undo state.
        Assert.True(session.Present(host.Controller.State)); Assert.Same(editor, session.Editor);
        await session.WaitForPreviewAsync();
        Assert.Equal(history, host.Controller.State.History.Count);
        AssertStages(before, host.Metrics.Snapshot(), 1);
        var previewUrl = host.Controller.State.PreviewUrl!;
        var bytes = ReadPreview(host);
        var rendered = host.Metrics.Snapshot();
        await session.CommitAsync();
        Assert.False(host.Controller.State.HasTransientEdits);
        Assert.Equal(history + 1, host.Controller.State.History.Count);
        Assert.Equal(bytes, ReadPreview(host));
        Assert.Equal(previewUrl, host.Controller.State.PreviewUrl);
        AssertStages(rendered, host.Metrics.Snapshot(), 0);
        Assert.Equal(rendered.Calls.GetValueOrDefault(WMWorkspaceMetricStage.BlobCreate), host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.BlobCreate));
        await host.Controller.UndoAsync(); Assert.Null(host.Controller.State.TemplateId);
        await host.Controller.RedoAsync(); Assert.Equal(bytes, ReadPreview(host));
        AssertStages(rendered, host.Metrics.Snapshot(), 0);
    }

    [Fact]
    public async Task LocalAssetChanges_InvalidatePreviewButDurableSnapshotKeepsItsOwnPixels()
    {
        await using var host = await HostAsync(); var template = Template();
        var path = Photo("logo.png", SKColors.LimeGreen);
        template.Children.Add(new WMLogo { Path = path, ID = "LOGO", Style = new WMStyle { Position = WMPosition.Absolute,
            Width = WMStyleLength.Percent(20), Height = WMStyleLength.Percent(20) } });
        var edit = new WMWorkspaceTemplateEdit(template.ID, Global.CanvasSerialize(template));
        await host.Controller.PreviewTemplateAsync(edit, WMApplyScope.Current);
        var before = ReadPreview(host); var metrics = host.Metrics.Snapshot();
        Photo("logo.png", SKColors.RoyalBlue);
        await host.Controller.PreviewTemplateAsync(edit, WMApplyScope.Current);
        Assert.NotEqual(before, ReadPreview(host)); AssertStages(metrics, host.Metrics.Snapshot(), 1);
        await host.Controller.CommitTemplateAsync(edit, WMApplyScope.Current);
        var committed = ReadPreview(host); File.Delete(path);
        await host.Controller.UndoAsync(); await host.Controller.RedoAsync();
        Assert.Equal(committed, ReadPreview(host));
        Assert.True(await host.OpenAsync(host.Controller.State.SessionId!)); Assert.Equal(committed, ReadPreview(host));
    }

    [Fact]
    public async Task CancelPendingEdit_DoesNotCommitOrRepublishAfterDiscardOrClose()
    {
        await using var host = await HostAsync(); var template = Template();
        await host.Controller.PreviewTemplateAsync(new(template.ID, Global.CanvasSerialize(template)), WMApplyScope.Current);
        var history = host.Controller.State.History.Count;
        await using var session = new WMNativeAppliedTemplateSession(host.Controller);
        Assert.True(session.Present(host.Controller.State));
        var editor = session.Editor!;
        var before = host.Metrics.Snapshot();
        editor.Mutate("移动", () => editor.Draft.Children[0].Style.Transform.OffsetXPercent = 10);
        await session.DiscardAsync(); await session.WaitForPreviewAsync();
        Assert.False(host.Controller.State.HasTransientEdits);
        Assert.Null(host.Controller.State.TemplateId);
        Assert.False(session.Present(host.Controller.State)); Assert.Null(session.Editor);
        editor.Mutate("已分离编辑器", () => editor.Draft.BackgroundColor = "#000000FF");
        await session.WaitForPreviewAsync();
        Assert.Equal(history, host.Controller.State.History.Count);
        AssertStages(before, host.Metrics.Snapshot(), 0);
    }

    [Theory]
    [InlineData(WMApplyScope.Current, 1)]
    [InlineData(WMApplyScope.Selected, 2)]
    public async Task CommitCurrentOrSelected_RestoresScopeHistoryAndImmutableDraft(WMApplyScope scope, int applied)
    {
        await using var host = await HostAsync();
        await host.Controller.ImportMediaAsync([Source(Photo("second.png", SKColors.CornflowerBlue))]);
        var template = Template(); host.Controller.SetApplyScope(scope);
        await host.Controller.PreviewTemplateAsync(new(template.ID, Global.CanvasSerialize(template)), scope);
        await using var session = new WMNativeAppliedTemplateSession(host.Controller);
        Assert.True(session.Present(host.Controller.State)); var editor = session.Editor!;
        editor.Mutate("颜色", () => ((WMLine)editor.Draft.Children[0]).Color = "#FF0000FF");
        await session.CommitAsync();
        var persisted = await host.Sessions.OpenAsync(host.Controller.State.SessionId!);
        Assert.Equal(applied, persisted.Session!.TemplateIdsByMediaId.Values.Count(id => id == template.ID));
        editor.Mutate("已提交后修改", () => ((WMLine)editor.Draft.Children[0]).Color = "#0000FFFF");
        // The view detaches on the commit state, before opening another document.
        Assert.False(session.Present(host.Controller.State));
        await session.WaitForPreviewAsync();
        await host.Controller.UndoAsync(); Assert.Null(host.Controller.State.TemplateId);
        await host.Controller.RedoAsync();
        Assert.Equal("#FF0000FF", ((WMLine)Global.ReadConfig(host.Controller.State.TemplateEdit!.CanvasJson!).Children[0]).Color);
    }

    [AvaloniaFact]
    public async Task WorkspaceCanvas_DragsCanonicalLayoutWithoutOwningOrDecodingThePreview()
    {
        await using var host = await HostAsync();
        var template = Template();
        await host.Controller.PreviewTemplateAsync(new(template.ID, Global.CanvasSerialize(template)), WMApplyScope.Current);
        await using var session = new WMNativeAppliedTemplateSession(host.Controller);
        Assert.True(session.Present(host.Controller.State));
        var editor = session.Editor!;
        Assert.Equal(WMLayoutMigration.CurrentSchemaVersion, editor.Draft.LayoutSchemaVersion);
        var layout = host.Controller.State.TemplateLayout!;
        using var cache = new NativePreviewBitmapCache();
        using var preview = cache.AcquirePublished(host, host.Controller.State)!;
        using var surface = new TemplateCanvas { Editor = editor, SnappingEnabled = false };
        surface.PresentPreview(preview.Bitmap, layout, host.Controller.State.PreviewVersion);
        var window = new Window { Width = 800, Height = 600, Content = surface };
        window.Show();
        try
        {
            var bounds = Assert.Single(layout.Bounds);
            var view = surface.ViewTransform;
            var start = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2).Transform(view);
            var displacement = new Vector(60, 40);
            var inverse = view.Invert();
            var canvasDisplacement = (start + displacement).Transform(inverse) - start.Transform(inverse);
            var before = host.Metrics.Snapshot();
            var count = editor.HistoryCount;
            var initialTransform = Assert.Single(editor.Draft.Children).Style.Transform;
            var initialX = initialTransform.OffsetXPercent;
            var initialY = initialTransform.OffsetYPercent;

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + displacement / 2, RawInputModifiers.LeftMouseButton);
            window.MouseMove(start + displacement, RawInputModifiers.LeftMouseButton);
            Assert.Equal(count, editor.HistoryCount);
            window.MouseUp(start + displacement, MouseButton.Left);

            Assert.Equal(count + 1, editor.HistoryCount);
            Assert.False(editor.IsTransactionActive);
            var moved = Assert.Single(editor.Draft.Children);
            Assert.Equal(initialX + canvasDisplacement.X * 100 / bounds.ParentWidth, moved.Style.Transform.OffsetXPercent, 6);
            Assert.Equal(initialY + canvasDisplacement.Y * 100 / bounds.ParentHeight, moved.Style.Transform.OffsetYPercent, 6);
            Assert.Equal(10, moved.Style.Left!.Value);
            Assert.Equal(20, moved.Style.Top!.Value);

            await session.WaitForPreviewAsync();
            var movedBounds = Assert.Single(host.Controller.State.TemplateLayout!.Bounds);
            Assert.Equal(bounds.X + canvasDisplacement.X,
                movedBounds.X + movedBounds.Transform.OffsetXPercent * movedBounds.ParentWidth / 100, 6);
            Assert.Equal(bounds.Y + canvasDisplacement.Y,
                movedBounds.Y + movedBounds.Transform.OffsetYPercent * movedBounds.ParentHeight / 100, 6);
            AssertStages(before, host.Metrics.Snapshot(), 1);
            Assert.Equal(1, cache.DecodeCount);

            surface.ClearPreview();
            using var preserved = new MemoryStream();
            preview.Bitmap.Save(preserved);
            Assert.True(preserved.Length > 0);
            Assert.True(editor.Undo());
            var restored = Assert.Single(editor.Draft.Children).Style.Transform;
            Assert.Equal(initialX, restored.OffsetXPercent);
            Assert.Equal(initialY, restored.OffsetYPercent);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task AssignmentDialog_ReordersByDragAndReplacesWithoutDoubleDisposingPickedSources()
    {
        var first = new CountedSource("first.png"); var second = new CountedSource("second.png"); var replacement = new CountedSource("replacement.png");
        var extra = new CountedSource("extra.png");
        await using var selection = new WMNativePhotoSelection([first, second]);
        var window = new PosterPhotoAssignmentWindow(selection, 3, () => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([replacement, extra]));
        window.Show();
        try
        {
            var grips = window.GetVisualDescendants().OfType<Border>().Where(item => global::Avalonia.Automation.AutomationProperties.GetName(item)?.StartsWith("拖动照片槽") == true).ToArray();
            var from = grips[0].TranslatePoint(new Point(10, 20), window)!.Value;
            var to = grips[1].TranslatePoint(new Point(10, 20), window)!.Value;
            window.MouseDown(from, MouseButton.Left); window.MouseMove(to); window.MouseUp(to, MouseButton.Left);
            Assert.Equal("second.png", selection.Sources[0].DisplayName);
            var replace = window.GetVisualDescendants().OfType<Button>().First(item => item.Content as string == "替换");
            replace.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("replacement.png", selection.Sources[0].DisplayName); Assert.Equal(1, second.Disposes); Assert.Equal(1, extra.Disposes);
            // The controller releases these leases after import; the parent still disposes on failure/cancel.
            foreach (var source in selection.Sources) await source.DisposeAsync();
            await selection.DisposeAsync();
            Assert.Equal(1, first.Disposes); Assert.Equal(1, replacement.Disposes); Assert.Equal(1, second.Disposes);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Workbench_EditsAndAppliesTheTemplateInItsPreviewWithoutWritingTheLibrary()
    {
        var template = Template();
        var window = new PhotoWorkspaceWindow(() => template, Path.Combine(root, "workbench")); window.Show();
        var host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;
        static Button Command(Control owner, string label) => Assert.Single(owner.GetVisualDescendants().OfType<Button>(), item =>
            global::Avalonia.Automation.AutomationProperties.GetName(item) == label || item.Content is StackPanel stack && stack.Children.OfType<TextBlock>().Any(text => text.Text == label));
        static void Click(Button button) => button.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        try
        {
            await UntilAsync(() => typeof(PhotoWorkspaceWindow).GetField("initialized", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(window) is true);
            await host.Controller.ImportMediaAsync([Source(Photo("workbench.png", SKColors.Coral))]);
            Click(Command(window, "应用编辑器模板"));
            await UntilAsync(() => host.Controller.State.HasTransientEdits && window.GetVisualDescendants().OfType<TemplateCanvas>().Any(canvas => canvas.IsVisible && canvas.CurrentFrame is not null));
            Click(Command(window, "组件、图层和布局"));
            var layers = Assert.Single(window.GetVisualDescendants().OfType<DesignerLayerTree>());
            await UntilAsync(() => layers.IsEffectivelyVisible);
            Assert.Empty(window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());
            window.UpdateLayout();
            Click(Command(window, "添加分割线"));
            Click(Command(window, "应用模板"));
            await UntilAsync(() => !host.Controller.State.HasTransientEdits && !layers.IsEffectivelyVisible);
            Assert.False(host.Controller.State.HasTransientEdits); Assert.Empty(host.Controller.State.History);
            var saved = Global.ReadConfig(host.Controller.State.TemplateEdit!.CanvasJson!);
            Assert.Equal(WMLayoutMigration.CurrentSchemaVersion, saved.LayoutSchemaVersion);
            Assert.Equal(2, saved.Children.Count);
            Assert.Single(template.Children);
            var libraryRoot = Path.Combine(root, "workbench", "native-resources", "Templates");
            Assert.Empty(Directory.Exists(libraryRoot) ? Directory.GetFiles(libraryRoot, "config.json", SearchOption.AllDirectories) : []);
        }
        finally { window.Close(); await UntilAsync(() => !window.IsVisible); }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task OldAppliedSession_CannotCommitOrDiscardAfterReopenOrMediaSwitch(bool commit, bool reopen)
    {
        await using var host = await HostAsync(); await host.Controller.ImportMediaAsync([Source(Photo("other.png", SKColors.Blue))]); var template = Template();
        await host.Controller.PreviewTemplateAsync(new(template.ID, Global.CanvasSerialize(template)), WMApplyScope.Current);
        await using var session = new WMNativeAppliedTemplateSession(host.Controller); session.Present(host.Controller.State, includeCommitted: true);
        session.Editor!.Mutate("未完成的边距", () => session.Editor.Draft.BorderThickness.Bottom = 25);
        var id = host.Controller.State.SessionId!;
        if (reopen) await host.OpenAsync(id); else await host.Controller.SelectMediaAsync(host.Controller.State.Media.First(item => item.Id != host.Controller.State.CurrentMediaId).Id);
        var before = host.Controller.State; var metrics = host.Metrics.Snapshot();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => commit ? session.CommitAsync() : session.DiscardAsync()); await session.WaitForPreviewAsync();
        Assert.Equal(before.SessionGeneration, host.Controller.State.SessionGeneration); Assert.Equal(before.CurrentMediaId, host.Controller.State.CurrentMediaId); Assert.Equal(before.HistoryCursor, host.Controller.State.HistoryCursor); Assert.Equal(before.TemplateEdit, host.Controller.State.TemplateEdit); AssertStages(metrics, host.Metrics.Snapshot(), 0);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AnOlderAppliedEditorCannotSettleAnotherPreviewOfTheSamePhoto(bool commit, bool reuseTemplateId)
    {
        await using var host = await HostAsync();
        var template = Template();
        var initial = WMWorkspaceTemplateEdit.FromCanvas(template);
        await host.Controller.PreviewTemplateAsync(initial, WMApplyScope.Current);
        await using var session = new WMNativeAppliedTemplateSession(host.Controller);
        Assert.True(session.Present(host.Controller.State));

        var replacement = Template();
        if (reuseTemplateId) replacement.ID = template.ID;
        ((WMLine)replacement.Children.Single()).Color = "#00FF00FF";
        var next = WMWorkspaceTemplateEdit.FromCanvas(replacement);
        await host.Controller.PreviewTemplateAsync(next, WMApplyScope.Current);
        var before = host.Controller.State;
        var bytes = ReadPreview(host);
        var metrics = host.Metrics.Snapshot();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => commit ? session.CommitAsync() : session.DiscardAsync());
        Assert.Same(before, host.Controller.State);
        Assert.Equal(bytes, ReadPreview(host));
        AssertStages(metrics, host.Metrics.Snapshot(), 0);
        Assert.True(host.Controller.State.HasTransientEdits);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AReplacementPublishedWhileAnAppliedCommandWaitsKeepsItsPreview(bool commit, bool refreshView)
    {
        await using var host = await HostAsync();
        var document = Template();
        await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(document), WMApplyScope.Current);
        await using var session = new WMNativeAppliedTemplateSession(host.Controller);
        Assert.True(session.Present(host.Controller.State));
        var originalEditor = session.Editor!;
        var history = host.Controller.State.History.Count;
        var completing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = (HashSet<Task>)NativeDesignerTestAccess.Field(session, "pending");
        lock (NativeDesignerTestAccess.Field(session, "gate")) pending.Add(completing.Task);
        var settlement = commit ? session.CommitAsync() : session.DiscardAsync();
        try
        {
            Assert.False(settlement.IsCompleted);

            ((WMLine)document.Children.Single()).Color = "#00FF00FF";
            var replacement = WMWorkspaceTemplateEdit.FromCanvas(document);
            await host.Controller.PreviewTemplateAsync(replacement, WMApplyScope.Current);
            if (refreshView)
            {
                Assert.True(session.Present(host.Controller.State));
                Assert.NotSame(originalEditor, session.Editor);
            }
            var replacementEditor = session.Editor;
            var pixels = ReadPreview(host);
            var metrics = host.Metrics.Snapshot();
            completing.TrySetResult();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => settlement);
            Assert.Same(replacementEditor, session.Editor);
            Assert.Equal(replacement, host.Controller.State.TemplateEdit);
            Assert.Equal(history, host.Controller.State.History.Count);
            Assert.True(host.Controller.State.HasTransientEdits);
            Assert.NotNull(host.Controller.State.TemplateLayout);
            Assert.Equal(pixels, ReadPreview(host));
            AssertStages(metrics, host.Metrics.Snapshot(), 0);
        }
        finally
        {
            completing.TrySetResult();
            try { await settlement; }
            catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Presentation_ReplacesTheEditorWhenTheConfigAndPrimaryPathAreFromDifferentDrafts()
    {
        await using var host = await HostAsync();
        var template = Template();
        template.Path = Photo("first-primary.png", SKColors.LimeGreen);
        var initial = WMWorkspaceTemplateEdit.FromCanvas(template);
        await host.Controller.PreviewTemplateAsync(initial, WMApplyScope.Current);
        await using var session = new WMNativeAppliedTemplateSession(host.Controller);
        Assert.True(session.Present(host.Controller.State));
        var oldEditor = session.Editor!;
        var replacementPath = Photo("second-primary.png", SKColors.CornflowerBlue);

        oldEditor.Mutate("旧草稿内的主图和名称", () =>
        {
            oldEditor.Draft.Name = "未提交的名称";
            oldEditor.Draft.Path = replacementPath;
        });
        await session.StopPendingPreviewAsync();
        var replacement = initial with { DefaultPrimaryPath = replacementPath };
        await host.Controller.PreviewTemplateAsync(replacement, WMApplyScope.Current);
        var history = host.Controller.State.History.Count;
        var metrics = host.Metrics.Snapshot();

        Assert.True(session.Present(host.Controller.State));
        var editor = Assert.IsType<WMTemplateEditorState>(session.Editor);
        Assert.NotSame(oldEditor, editor);
        Assert.Equal(template.Name, editor.Draft.Name);
        Assert.Equal(replacementPath, editor.Draft.Path);
        Assert.Equal(1, editor.HistoryCount);
        await session.WaitForPreviewAsync();
        Assert.Equal(history, host.Controller.State.History.Count);
        Assert.Same(replacement, host.Controller.State.TemplateEdit);
        AssertStages(metrics, host.Metrics.Snapshot(), 0);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.True(condition());
    }
    private async Task<WMNativeWorkspaceHost> HostAsync()
    {
        Directory.CreateDirectory(root); var photo = Photo("source.png", SKColors.Coral);
        var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions")); await host.CreateAsync();
        await host.Controller.ImportMediaAsync([Source(photo)]); return host;
    }
    private string Photo(string name, SKColor color)
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, name);
        using var bitmap = new SKBitmap(480, 320); bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap); using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, encoded.ToArray()); return path;
    }
    private static IWMPhotoImportSource Source(string path) => new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path)));
    private static byte[] ReadPreview(WMNativeWorkspaceHost host)
    { using var stream = host.Surfaces.OpenRead(host.Controller.State.PreviewUrl!); using var buffer = new MemoryStream(); stream!.CopyTo(buffer); return buffer.ToArray(); }
    private static void AssertStages(WMWorkspaceMetricSnapshot before, WMWorkspaceMetricSnapshot after, int delta)
    {
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(delta, after.Calls.GetValueOrDefault(stage) - before.Calls.GetValueOrDefault(stage));
    }
    private static WMCanvas Template()
    {
        var canvas = new WMCanvas { Name = "原生应用编辑", LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary }, ImageProperties = new WMImage { Show = true } };
        WMPosterAssetSlots.EnsurePrimary(canvas);
        canvas.Children.Add(new WMLine { ID = "LINE", Thickness = 2, Color = "#000000FF",
            Style = new WMStyle { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(10), Top = WMStyleLength.Percent(20), Width = WMStyleLength.Percent(40) } });
        return canvas;
    }
    private sealed class CountedSource(string name) : IWMPhotoImportSource
    {
        public int Disposes; public string DisplayName => name; public string? MimeType => "image/png";
        public ValueTask<Stream> OpenReadAsync(CancellationToken token) => ValueTask.FromResult<Stream>(new MemoryStream());
        public ValueTask DisposeAsync() { Disposes++; return ValueTask.CompletedTask; }
    }

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
