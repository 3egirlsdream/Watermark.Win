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
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeAppliedInspectorTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "wm-applied-inspector-" + Guid.NewGuid().ToString("N"));

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TextDialog_CancelsOrCommitsOnceAndDraftHistoryStaysSeparateFromImageHistory(bool complete)
    {
        await using var context = await OpenAsync(); var editor = context.Editor;
        await context.SelectAsync("TEXT");
        var history = editor.HistoryCount; var imageHistory = context.Host.Controller.State.History.Count;
        var before = context.Host.Metrics.Snapshot(); ByName<Button>(context.Inspector,"编辑文字内容").Focus(); Click(context.Inspector, "编辑文字内容");
        await Until(() => context.Window.GetVisualDescendants().OfType<DesktopTextContentDialog>().Any()); var dialog = Assert.Single(context.Window.GetVisualDescendants().OfType<DesktopTextContentDialog>());
        Assert.Empty(context.Window.OwnedWindows);
        context.Window.UpdateLayout(); var view = dialog.Form;
        var literal = ByName<TextBox>(view, "自定义文字"); literal.Focus(); literal.SelectAll(); context.Window.KeyTextInput("AFTER");
        Assert.Equal("AFTER", view.PreviewText);
        AssertStages(before, context.Host.Metrics.Snapshot(), 0);
        Assert.False(ByName<Button>(context.Window, "应用模板").IsEffectivelyEnabled);
        Click(context.Window, "应用模板"); Click(context.Window, "退出"); Click(context.Inspector, "复制");
        context.Window.Close(); await Task.Delay(20);
        Assert.True(context.Window.IsVisible); Assert.True(dialog.IsVisible); Assert.Equal(history, editor.HistoryCount);
        Click(view, complete ? "完成" : "取消"); await Until(() => !dialog.IsVisible && !Field<bool>(context.Window, "editingApplied"));
        await context.Session.WaitForPreviewAsync();
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();context.Window.UpdateLayout();
        Assert.True(ByName<Button>(context.Inspector,"编辑文字内容").IsFocused);
        Assert.Equal(complete ? "AFTER" : "BEFORE", ((WMText)WMControlTree.Find(editor.Draft, "TEXT")!).Exifs[0].Prefix);
        Assert.Equal(history + (complete ? 1 : 0), editor.HistoryCount);
        Assert.Equal(imageHistory, context.Host.Controller.State.History.Count);
        AssertStages(before, context.Host.Metrics.Snapshot(), 0);
        Assert.Equal("BEFORE", ((WMText)WMControlTree.Find(context.Original, "TEXT")!).Exifs[0].Prefix);
        if (!complete) return;

        await EditHistoryAsync(context);
        Assert.Equal("BEFORE", ((WMText)WMControlTree.Find(editor.Draft, "TEXT")!).Exifs[0].Prefix);
        Assert.True(context.Host.Controller.State.HasTransientEdits); Assert.Equal(imageHistory, context.Host.Controller.State.History.Count);
        await EditHistoryAsync(context, redo: true);
        Assert.Equal("AFTER", ((WMText)WMControlTree.Find(editor.Draft, "TEXT")!).Exifs[0].Prefix);
        var ready = context.Host.Metrics.Snapshot();
        Click(context.Window, "应用模板");
        await Until(() => !context.Host.Controller.State.HasTransientEdits && !context.Session.IsBusy);
        Assert.Empty(context.Host.Controller.State.History);
        var persisted = Global.ReadConfig(context.Host.Controller.State.TemplateEdit!.CanvasJson!);
        Assert.Equal("AFTER", Assert.IsType<WMText>(WMControlTree.Find(persisted, "TEXT")).Exifs[0].Prefix);
        AssertStages(ready, context.Host.Metrics.Snapshot(), 1);
    }

    [AvaloniaFact]
    public async Task DuplicateAndLeafDelete_UseCanonicalSlotsAndEditorUndoRedo()
    {
        await using var context = await OpenAsync(); var editor = context.Editor;
        await context.SelectAsync("LOGO"); var history = editor.HistoryCount; var imageHistory = context.Host.Controller.State.History.Count;
        var slots = editor.Draft.PosterManifest.AssetSlots.Count;
        Click(context.Inspector, "复制"); var copyId = editor.SelectedControlId;
        Assert.NotNull(copyId); Assert.NotEqual("LOGO", copyId);
        Assert.Equal(history + 1, editor.HistoryCount); Assert.Equal(slots + 1, editor.Draft.PosterManifest.AssetSlots.Count);
        var copy = Assert.IsType<WMLogo>(WMControlTree.Find(editor.Draft, copyId!));
        var original = WMControlTree.Find(editor.Draft, "LOGO")!;
        Assert.NotNull(original.PosterMetadata); Assert.NotNull(copy.PosterMetadata);
        Assert.NotEqual(original.PosterMetadata.AssetSlotId, copy.PosterMetadata.AssetSlotId);
        Assert.NotSame(original, copy); Assert.NotSame(original.Style, copy.Style); Assert.NotSame(original.PosterMetadata, copy.PosterMetadata);
        await context.SelectAsync(copyId!); await context.Session.WaitForPreviewAsync();
        var before = context.Host.Metrics.Snapshot(); Click(context.Inspector, "删除");
        await Until(() => !Field<bool>(context.Window, "editingApplied")); await context.Session.WaitForPreviewAsync();
        Assert.Null(WMControlTree.Find(editor.Draft, copyId!)); Assert.Equal(slots, editor.Draft.PosterManifest.AssetSlots.Count);
        Assert.Equal(history + 2, editor.HistoryCount); Assert.Empty(context.Window.OwnedWindows);
        Assert.Equal(imageHistory, context.Host.Controller.State.History.Count);
        AssertStages(before, context.Host.Metrics.Snapshot(), 0); // The original graph is already cached.
        await EditHistoryAsync(context);
        Assert.NotNull(WMControlTree.Find(editor.Draft, copyId!)); Assert.Equal(slots + 1, editor.Draft.PosterManifest.AssetSlots.Count);
        await EditHistoryAsync(context, redo: true); Assert.Null(WMControlTree.Find(editor.Draft, copyId!));
        Assert.True(context.Host.Controller.State.HasTransientEdits); Assert.Equal(imageHistory, context.Host.Controller.State.History.Count);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedV2ContainerDelete_ConfirmsItsSubtreeAndCanBeUndone(bool approve)
    {
        await using var context = await OpenAsync();
        var editor = context.Editor;
        Assert.Equal(WMLayoutMigration.CurrentSchemaVersion, editor.Draft.LayoutSchemaVersion);
        await context.SelectAsync("GROUP");
        var history = editor.HistoryCount;
        var before = context.Host.Metrics.Snapshot();
        Click(context.Inspector, "删除");
        await Until(() => DeleteDialogs(context.Window).Any());
        Dispatcher.UIThread.RunJobs();
        context.Window.UpdateLayout();
        var dialog = Assert.Single(DeleteDialogs(context.Window));
        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Text?.Contains("1 个子图层", StringComparison.Ordinal) == true);
        Assert.NotNull(WMControlTree.Find(editor.Draft, "TEXT"));
        Assert.Equal(history, editor.HistoryCount);

        Click(dialog, approve ? "删除" : "取消");
        await Until(() => !dialog.IsVisible && !Field<bool>(context.Window, "editingApplied"));
        Assert.Equal(history + (approve ? 1 : 0), editor.HistoryCount);
        Assert.Equal(!approve, WMControlTree.Find(editor.Draft, "GROUP") is not null);
        Assert.Equal(!approve, WMControlTree.Find(editor.Draft, "TEXT") is not null);
        AssertStages(before, context.Host.Metrics.Snapshot(), 0);

        if (approve) await EditHistoryAsync(context);
        var restored = Assert.IsType<WMContainer>(WMControlTree.Find(editor.Draft, "GROUP"));
        Assert.Equal("TEXT", Assert.Single(restored.Controls).ID);
    }


    [AvaloniaTheory]
    [InlineData("undo")]
    [InlineData("edit")]
    [InlineData("selection")]
    [InlineData("transaction")]
    [InlineData("detach")]
    public async Task TextDialog_DiscardsLateCompletionWhenItsOriginHasChanged(string change)
    {
        await using var context = await OpenAsync(); var editor = context.Editor;
        if (change == "undo") editor.Mutate("预先编辑", () => editor.Draft.Name = "Changed", WMTemplateChangeKind.Selection);
        await context.SelectAsync("TEXT"); Click(context.Inspector, "编辑文字内容");
        await Until(() => context.Window.GetVisualDescendants().OfType<DesktopTextContentDialog>().Any()); var dialog = Assert.Single(context.Window.GetVisualDescendants().OfType<DesktopTextContentDialog>());
        Assert.Empty(context.Window.OwnedWindows);
        context.Window.UpdateLayout(); var view = dialog.Form; var literal = ByName<TextBox>(view, "自定义文字"); literal.Focus(); literal.SelectAll(); context.Window.KeyTextInput("STALE");
        if (change == "undo") editor.Undo();
        else if (change == "edit") editor.Mutate("外部变化", () => editor.Draft.Name = "Latest", WMTemplateChangeKind.Selection);
        else if (change == "selection") editor.Select("LOGO");
        else if (change == "transaction") editor.BeginTransaction("外部事务");
        else await context.Host.Controller.DiscardTransientEditsAsync();
        if (change == "detach") await Until(() => context.Session.Editor is null);
        var history = editor.HistoryCount; Click(view, "完成"); await Until(() => !dialog.IsVisible && !Field<bool>(context.Window, "editingApplied"));
        Assert.Equal(history, editor.HistoryCount);
        Assert.Equal("BEFORE", ((WMText)WMControlTree.Find(editor.Draft, "TEXT")!).Exifs[0].Prefix);
        if (editor.IsTransactionActive) editor.CancelTransaction();
    }

    [AvaloniaTheory]
    [InlineData("undo")]
    [InlineData("edit")]
    [InlineData("selection")]
    [InlineData("transaction")]
    [InlineData("detach")]
    public async Task DeleteConfirmation_CannotRemoveAChangedOrDetachedDraft(string change)
    {
        await using var context = await OpenAsync(); var editor = context.Editor;
        if (change == "undo") editor.Mutate("预先编辑", () => editor.Draft.Name = "Changed", WMTemplateChangeKind.Selection);
        await context.SelectAsync("GROUP"); Click(context.Inspector, "删除"); context.Window.UpdateLayout();
        await Until(() => DeleteDialogs(context.Window).Any()); var dialog = Assert.Single(DeleteDialogs(context.Window));
        if (change == "undo") editor.Undo();
        else if (change == "edit") editor.Mutate("外部变化", () => editor.Draft.Name = "Latest", WMTemplateChangeKind.Selection);
        else if (change == "selection") editor.Select("LOGO");
        else if (change == "transaction") editor.BeginTransaction("外部事务");
        else await context.Host.Controller.DiscardTransientEditsAsync();
        if (change == "detach") await Until(() => context.Session.Editor is null);
        var history = editor.HistoryCount; Click(dialog, "删除"); await Until(() => !dialog.IsVisible && !Field<bool>(context.Window, "editingApplied"));
        Assert.Equal(history, editor.HistoryCount); Assert.NotNull(WMControlTree.Find(editor.Draft, "GROUP"));
        Assert.NotNull(WMControlTree.Find(editor.Draft, "TEXT"));
        if (editor.IsTransactionActive) editor.CancelTransaction();
    }

    [AvaloniaFact]
    public async Task ResourceArrivalRefreshesTheAffectedComponentAndUpdatesCanonicalPixelsOnCommit()
    {
        await using var context = await OpenAsync(); var editor = context.Editor;
        var history = editor.HistoryCount; var json = Global.CanvasSerialize(editor.Draft);
        var before = context.Host.Metrics.Snapshot(); var oldPixels = Preview(context.Host);
        var path = ((WMLogo)WMControlTree.Find(editor.Draft, "LOGO")!).Path;
        using (var bitmap = new SKBitmap(64, 64)) { bitmap.Erase(SKColors.LimeGreen); using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, png.ToArray()); }
        var host = Field<ComponentDesignHost>(context.Window, "appliedDesignHost");
        var rasters = context.Window.AppliedDesignEngine.GetMetrics().NodeRasterCount;
        editor.NotifyResourceAvailable("LOGO");
        await host.WaitForIdleAsync();
        Assert.Equal(json, Global.CanvasSerialize(editor.Draft));
        Assert.Equal(history, editor.HistoryCount);
        Assert.Equal(rasters + 1, context.Window.AppliedDesignEngine.GetMetrics().NodeRasterCount);
        Assert.Equal(oldPixels, Preview(context.Host));
        AssertStages(before, context.Host.Metrics.Snapshot(), 0);
        await context.Session.CommitAsync();
        Assert.NotEqual(oldPixels, Preview(context.Host));
        AssertStages(before, context.Host.Metrics.Snapshot(), 1);
    }

    [AvaloniaFact]
    public async Task FocusedTextField_KeepsItsOwnUndoAndLockedLayersCannotBeDeleted()
    {
        await using var context = await OpenAsync(); var editor = context.Editor;
        await context.SelectAsync("TEXT"); var before = editor.HistoryCount;
        var input = context.Inspector.GetVisualDescendants().OfType<TextBox>().First(); input.Focus();
        context.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(before, editor.HistoryCount); Assert.True(context.Host.Controller.State.HasTransientEdits);
        editor.Mutate("锁定", () => WMControlTree.Find(editor.Draft, "TEXT")!.IsLocked = true, WMTemplateChangeKind.Selection);
        await context.SelectAsync("TEXT"); var history = editor.HistoryCount; Click(context.Inspector, "删除");
        Assert.NotNull(WMControlTree.Find(editor.Draft, "TEXT")); Assert.Equal(history, editor.HistoryCount);
        Assert.Empty(context.Window.OwnedWindows);
    }

    [AvaloniaFact]
    public async Task WorkbenchCancelDisablesAppliedActionsUntilPendingPreviewFinishes()
    {
        await using var context = await OpenAsync();
        var state = context.Host.Controller.State;
        var history = state.History.Count;
        var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var footer = context.Window.GetVisualDescendants().OfType<DesktopAppliedTemplateFooter>().Single();
        var commands = footer.GetVisualDescendants().OfType<Button>()
            .Where(command => AutomationProperties.GetAutomationId(command) is "applied-cancel" or "applied-save-template" or "applied-apply").ToArray();
        Assert.Equal(3, commands.Length);
        Assert.All(commands, command => Assert.True(command.IsEffectivelyEnabled));
        var pending = Field<HashSet<Task>>(context.Session, "pending");
        lock (Field<object>(context.Session, "gate")) pending.Add(settled.Task);
        try
        {
            Click(footer, "退出");
            await Until(() => commands.All(command => !command.IsEffectivelyEnabled));
            var scope = footer.GetVisualDescendants().OfType<CheckBox>().Single();
            Assert.True(scope.IsEffectivelyEnabled);
            scope.IsChecked = scope.IsChecked != true;
            Assert.Equal(scope.IsChecked == true ? WMApplyScope.Selected : WMApplyScope.Current,
                context.Host.Controller.State.ApplyScope);
            Assert.True(context.Host.Controller.State.HasTransientEdits);
            Assert.Equal(history, context.Host.Controller.State.History.Count);
            // A click already queued before disabling the footer must not apply the cancelled draft.
            commands.Single(command => AutomationProperties.GetAutomationId(command) == "applied-apply")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(state.TemplateEdit, context.Host.Controller.State.TemplateEdit);
        }
        finally { settled.TrySetResult(); }
        await Until(() => !context.Host.Controller.State.HasTransientEdits);
        Assert.Equal(history, context.Host.Controller.State.History.Count);
        Assert.Null(context.Host.Controller.State.TemplateId);
    }

    [AvaloniaFact]
    public async Task FullInstanceEditor_ReusesTheWorkspaceBitmapAndOnlyRendersTheCommittedEdit()
    {
        await using var context=await OpenAsync(); var state=context.Host.Controller.State; var metrics=context.Host.Metrics.Snapshot();
        var pixels=Field<NativePreviewBitmapCache>(context.Window,"previewPixels"); var decoded=pixels.DecodeCount;
        NativeDesignerTestAccess.OpenWorkspaceInstanceDesigner(context.Window); await Until(()=>context.Window.GetVisualDescendants().OfType<DesktopTemplateDesigner>().Any()); var designer=Assert.Single(context.Window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());
        try
        {
            await Until(()=>Field<Task>(designer,"renderTask").IsCompleted && Field<TemplateCanvas>(designer,"canvas").CurrentFrame is not null);
            var surface=Field<TemplateCanvas>(designer,"canvas"); Assert.Equal(context.Surface.CurrentFrame!.CanvasWidth,surface.CurrentFrame!.CanvasWidth);
            Assert.Equal(context.Surface.CurrentFrame.CanvasHeight,surface.CurrentFrame.CanvasHeight); Assert.Equal(decoded,pixels.DecodeCount); AssertStages(metrics,context.Host.Metrics.Snapshot(),0);
            Assert.Same(state,context.Host.Controller.State);
            var initialFrame = surface.CurrentFrame;
            var editor = Field<WMTemplateEditorState>(designer, "editor");
            editor.Mutate("实例边距", () => editor.Draft.BorderThickness.Bottom = 17);
            await Until(() => !ReferenceEquals(initialFrame, surface.CurrentFrame));
            var ready = context.Host.Metrics.Snapshot();
            AssertStages(metrics, ready, 0);
            Assert.Equal(decoded, pixels.DecodeCount);
            Assert.Same(state, context.Host.Controller.State);
            Click(designer, "应用到工作台");
            await Until(() => !designer.IsVisible);
            AssertStages(ready, context.Host.Metrics.Snapshot(), 1);
            Assert.False(context.Host.Controller.State.HasTransientEdits); Assert.Empty(context.Host.Controller.State.History);
            Assert.Equal(17,Global.ReadConfig(context.Host.Controller.State.TemplateEdit!.CanvasJson!).BorderThickness.Bottom);
        }
        finally { if(designer.IsVisible){Field<WMTemplateEditorState>(designer,"editor").MarkSaved();await designer.RequestCloseAsync();} }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FullInstanceEditor_ReturnsToTheCurrentPreviewAfterRenameOrReplacement(bool replaceDraft)
    {
        await using var context = await OpenAsync();
        var initial = context.Host.Controller.State;
        NativeDesignerTestAccess.OpenWorkspaceInstanceDesigner(context.Window);
        await Until(() => context.Window.GetVisualDescendants().OfType<DesktopTemplateDesigner>().Any());
        var designer = Assert.Single(context.Window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());
        var editor = Field<WMTemplateEditorState>(designer, "editor");
        try
        {
            await Until(() => Field<Task>(designer, "renderTask").IsCompleted && Field<TemplateCanvas>(designer, "canvas").CurrentFrame is not null);
            if (replaceDraft)
            {
                var newer = Global.ReadConfig(initial.TemplateEdit!.CanvasJson!);
                newer.BorderThickness.Bottom = 23;
                await context.Host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(newer), initial.ApplyScope);
                await Until(() => context.Editor.Draft.BorderThickness.Bottom == 23);
                var replacement = context.Host.Controller.State;
                var rendered = context.Host.Metrics.Snapshot();

                Click(designer, "应用到工作台");
                await Until(() => designer.GetVisualDescendants().OfType<NativeToast>().Any(toast => toast.IsVisible));
                Assert.True(designer.IsVisible);
                Assert.Same(replacement, context.Host.Controller.State);
                AssertStages(rendered, context.Host.Metrics.Snapshot(), 0);
                Click(designer, "返回上一页");
                await Until(() => !designer.IsVisible);
                Assert.Same(replacement, context.Host.Controller.State);
                Assert.Equal(initial.History.Count, replacement.History.Count);
            }
            else
            {
                var initialPixels = Preview(context.Host);
                var rendered = context.Host.Metrics.Snapshot();
                var name = ByName<TextBox>(designer, "名称");
                name.Text = "实例改名";
                name.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Assert.Equal("实例改名", editor.Draft.Name);
                AssertStages(rendered, context.Host.Metrics.Snapshot(), 0);

                Click(designer, "应用到工作台");
                await Until(() => !designer.IsVisible);
                var applied = context.Host.Controller.State;
                Assert.Empty(applied.History);
                Assert.Equal("实例改名", Global.ReadConfig(applied.TemplateEdit!.CanvasJson!).Name);
                Assert.Equal(initialPixels, Preview(context.Host));
                AssertStages(rendered, context.Host.Metrics.Snapshot(), 1);
            }
        }
        finally
        {
            if (designer.IsVisible)
            {
                editor.MarkSaved();
                await designer.RequestCloseAsync();
            }
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FullInstanceEditor_PreviewsTheAppliedLogoAndRendersOnceOnApply(bool resize)
    {
        await using var context = await OpenAsync();
        var initialState = context.Host.Controller.State;
        NativeDesignerTestAccess.OpenWorkspaceInstanceDesigner(context.Window);
        await Until(() => context.Window.GetVisualDescendants().OfType<DesktopTemplateDesigner>().Any());
        var designer = Assert.Single(context.Window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());
        var editor = Field<WMTemplateEditorState>(designer, "editor");
        var canvas = Field<TemplateCanvas>(designer, "canvas");
        try
        {
            await Until(() => Field<Task>(designer, "renderTask").IsCompleted && canvas.CurrentFrame is not null);
            editor.Select("LOGO");
            canvas.SnappingEnabled = false;
            canvas.SetZoom(.55);
            context.Window.UpdateLayout();
            var before = canvas.CurrentFrame!;
            var logo = Assert.Single(before.Layers, layer => layer.NodeId == "LOGO").Bounds;
            var local = new Point(logo.X + (resize ? 0 : logo.Width / 2), logo.Y + logo.Height / 2);
            var start = canvas.TranslatePoint(local.Transform(canvas.ViewTransform), context.Window)!.Value;
            var metrics = context.Host.Metrics.Snapshot();
            context.Window.MouseDown(start, MouseButton.Left);
            Assert.True(canvas.IsInteracting);
            foreach (var offset in new[] { 12, 24 })
            {
                context.Window.MouseMove(start - new Vector(offset, 0), RawInputModifiers.LeftMouseButton);
                await Field<Task>(designer, "renderTask").WaitAsync(TimeSpan.FromSeconds(15));
                Assert.True(editor.IsTransactionActive);
                Assert.True(canvas.IsInteracting);
                Assert.Same(before, canvas.CurrentFrame);
                AssertStages(metrics, context.Host.Metrics.Snapshot(), 0);
            }

            context.Window.MouseUp(start - new Vector(24, 0), MouseButton.Left);
            await Field<Task>(designer, "renderTask").WaitAsync(TimeSpan.FromSeconds(15));
            var finalLogo = Assert.Single(canvas.CurrentFrame!.Layers, layer => layer.NodeId == "LOGO").Bounds;
            Assert.Equal(2, editor.HistoryCount);
            if (resize) Assert.True(finalLogo.Width > logo.Width);
            else Assert.True(finalLogo.Transform.OffsetXPercent < logo.Transform.OffsetXPercent);
            AssertStages(metrics, context.Host.Metrics.Snapshot(), 0);
            var settled = context.Host.Metrics.Snapshot();
            Click(designer, "应用到工作台");
            await Until(() => !designer.IsVisible);
            Assert.Empty(context.Host.Controller.State.History);
            AssertStages(settled, context.Host.Metrics.Snapshot(), 1);
        }
        finally
        {
            if (designer.IsVisible)
            {
                canvas.CancelGesture();
                editor.MarkSaved();
                await designer.RequestCloseAsync();
            }
        }
    }

    [AvaloniaFact]
    public async Task FullInstanceEditor_FindsPackagedAssetsInTheIndexedTemplateFolder()
    {
        await using var context = await OpenAsync();
        var library = Field<WMNativeTemplateLibraryHost>(context.Window, "templateLibrary");
        var document = Global.ReadConfig(Global.CanvasSerialize(context.Original));
        document.ID = "REBUNDLED-TEMPLATE";
        document.Name = "改名目录的套用模板";
        document.Path = Path.Combine(root, "source.png");
        const string folder = "renamed-poster-package";
        await library.Store.SaveAsync(document, library.TemplatesRoot, folder, () => Task.CompletedTask);
        var config = Path.Combine(library.TemplatesRoot, folder, "config.json");
        var configBytes = await File.ReadAllBytesAsync(config);
        const string assetName = "from-renamed-package.png";
        var asset = Path.Combine(library.TemplatesRoot, folder, assetName);
        using (var bitmap = new SKBitmap(110, 60))
        {
            bitmap.Erase(SKColors.DeepSkyBlue);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(asset, png.ToArray());
        }
        await library.Library.RefreshChangedAsync();
        Click(context.Window, "退出");
        await Until(() => !context.Host.Controller.State.HasTransientEdits);
        var sidebar = Field<TemplateLibraryControls>(context.Window, "templateSidebar");
        await Until(() => sidebar.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "应用模板 改名目录的套用模板"));
        Click(sidebar, "应用模板 改名目录的套用模板");
        await Until(() => context.Session.Editor?.Draft.ID == document.ID && context.Surface.CurrentFrame is not null);
        var original = context.Host.Controller.State;
        var before = context.Host.Metrics.Snapshot();
        NativeDesignerTestAccess.OpenWorkspaceInstanceDesigner(context.Window);
        await Until(() => context.Window.GetVisualDescendants().OfType<DesktopTemplateDesigner>().Any());
        var designer = Assert.Single(context.Window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());
        var editor = Field<WMTemplateEditorState>(designer, "editor");
        try
        {
            await Until(() => Field<Task>(designer, "renderTask").IsCompleted && Field<TemplateCanvas>(designer, "canvas").CurrentFrame is not null);
            editor.Select("LOGO");
            NativeDesignerTestAccess.OpenFullProperties(designer);
            var chooser = ByName<Button>(designer, "选择图片素材");
            Assert.True(chooser.Focus(NavigationMethod.Tab));
            Click(designer, "选择图片素材");
            var panel = Assert.Single(designer.GetVisualDescendants().OfType<DesktopPosterAssetEditor>());
            Click(panel, "模板素材");
            await Until(() => !Field<bool>(panel, "loading"));
            var card = ByName<Button>(panel, "选择素材 " + Path.GetFileNameWithoutExtension(assetName));
            Assert.Same(original, context.Host.Controller.State);
            AssertStages(before, context.Host.Metrics.Snapshot(), 0);

            var originalLogoPath = Assert.IsType<WMLogo>(WMControlTree.Find(editor.Draft, "LOGO")).Path;
            card.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(asset, Assert.IsType<WMLogo>(WMControlTree.Find(editor.Draft, "LOGO")).Path);
            Click(panel, "取消替换素材");
            await Until(() => !chooser.IsAttachedToVisualTree());
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Equal(originalLogoPath, Assert.IsType<WMLogo>(WMControlTree.Find(editor.Draft, "LOGO")).Path);
            Assert.Same(original, context.Host.Controller.State);
            Assert.True(ByName<Button>(designer, "选择图片素材").IsFocused);

            context.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            context.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            panel = Assert.Single(designer.GetVisualDescendants().OfType<DesktopPosterAssetEditor>());
            Click(panel, "模板素材");
            await Until(() => !Field<bool>(panel, "loading"));
            Click(panel, "选择素材 " + Path.GetFileNameWithoutExtension(assetName));
            Click(panel, "下一步");
            Click(panel, "完成");
            await Until(() => !designer.GetVisualDescendants().OfType<DesktopPosterAssetEditor>().Any() && Field<Task>(designer, "renderTask").IsCompleted);
            Assert.Same(original, context.Host.Controller.State);
            var rendered = context.Host.Metrics.Snapshot();
            Click(designer, "应用到工作台");
            await Until(() => !designer.IsVisible);

            var applied = context.Host.Controller.State;
            Assert.Equal(original.CurrentMediaId, applied.CurrentMediaId);
            Assert.Empty(applied.History);
            AssertStages(rendered, context.Host.Metrics.Snapshot(), 0);
            var saved = Global.ReadConfig(applied.TemplateEdit!.CanvasJson!);
            var savedLogo = Assert.IsType<WMLogo>(WMControlTree.Find(saved, "LOGO"));
            Assert.Equal(await File.ReadAllBytesAsync(asset), await File.ReadAllBytesAsync(savedLogo.Path));
            Assert.Equal(configBytes, await File.ReadAllBytesAsync(config));
            Assert.False(File.Exists(library.ConfigPath(document.ID)));
        }
        finally
        {
            if (designer.IsVisible)
            {
                editor.MarkSaved();
                await designer.RequestCloseAsync();
            }
        }
    }

    [AvaloniaFact]
    public async Task InstanceEditor_UsesTheChosenPackageWhenLocalTemplatesShareAnId()
    {
        const string chosen = "chosen-folder";
        const string otherCommand = "应用模板 A other package";
        const string chosenCommand = "应用模板 Z chosen package";
        string sessionId, selectedMediaId;
        byte[] committedPreview;
        await using (var context = await OpenAsync())
        {
            var library = Field<WMNativeTemplateLibraryHost>(context.Window, "templateLibrary");
            var document = Global.ReadConfig(Global.CanvasSerialize(context.Original));
            document.ID = "DUPLICATE-LOCAL-TEMPLATE";
            document.Name = "A other package";
            document.Path = Path.Combine(root, "source.png");
            await library.Store.SaveAsync(document, library.TemplatesRoot, "other-folder", () => Task.CompletedTask);
            document.Name = "Z chosen package";
            await library.Store.SaveAsync(document, library.TemplatesRoot, chosen, () => Task.CompletedTask);
            File.Copy(document.Path, Path.Combine(library.TemplatesRoot, "other-folder", "other-image.png"));
            var bluePhoto = Path.Combine(library.TemplatesRoot, chosen, "chosen-image.png");
            using (var bitmap = new SKBitmap(110, 60))
            {
                bitmap.Erase(SKColors.DeepSkyBlue);
                using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                await File.WriteAllBytesAsync(bluePhoto, png.ToArray());
            }
            await library.Library.RefreshChangedAsync();
            Assert.Equal("A other package", library.Library.Templates.First(item => item.ID == document.ID).Canvas.Name);
            var controller = context.Host.Controller;
            await controller.ImportMediaAsync([new WMPhotoImportSource("second.png", _ => Task.FromResult<Stream>(File.OpenRead(bluePhoto)))]);
            controller.SetApplyScope(WMApplyScope.Current);
            var sidebar = Field<TemplateLibraryControls>(context.Window, "templateSidebar");
            Click(context.Window, "更换模板");
            await Until(() => sidebar.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == chosenCommand));
            Click(sidebar, chosenCommand);
            await Until(() => context.Session.Editor?.Draft.Name == "Z chosen package" && context.Surface.CurrentFrame is not null);
            Assert.Equal("#ff3b82f6", Card(chosenCommand).BorderBrush?.ToString());
            Assert.Equal("#2964748b", Card(otherCommand).BorderBrush?.ToString());

            var editor = context.Editor;
            editor.Mutate("改名", () => editor.Draft.Name = "Edited instance", WMTemplateChangeKind.Selection);
            await context.Session.WaitForPreviewAsync();
            Assert.Equal(chosen, controller.State.TemplateEdit!.LibraryFolder);
            var before = controller.State;
            await InspectAssetsAsync(context.Window, apply: true);
            Assert.Empty(controller.State.History);
            Assert.Equal(chosen, controller.State.TemplateEdit!.LibraryFolder);
            sessionId = Assert.IsType<string>(controller.State.SessionId);
            selectedMediaId = Assert.IsType<string>(controller.State.CurrentMediaId);
            committedPreview = Preview(context.Host);
            await controller.SelectMediaAsync(controller.State.Media.Single(media => media.Id != selectedMediaId).Id);
            Assert.Null(controller.State.TemplateEdit);
            await controller.SelectMediaAsync(selectedMediaId);
            Assert.Equal(chosen, controller.State.TemplateEdit!.LibraryFolder);
            Assert.Equal(committedPreview, Preview(context.Host));

            Border Card(string command) => ByName<Button>(sidebar, command).GetVisualAncestors().OfType<Border>()
                .First(border => AutomationProperties.GetAutomationId(border) == "template-sidebar-card");
        }

        var reopened = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "workbench"));
        reopened.Show();
        try
        {
            await Until(() => Field<bool>(reopened, "initialized"));
            var host = Field<WMNativeWorkspaceHost>(reopened, "host");
            Assert.True(await host.OpenAsync(sessionId));
            Assert.Equal(selectedMediaId, host.Controller.State.CurrentMediaId);
            Assert.Equal(chosen, host.Controller.State.TemplateEdit!.LibraryFolder);
            Assert.Equal(committedPreview, Preview(host));
            Click(reopened, "调整水印");
            var session = Field<WMNativeAppliedTemplateSession>(reopened, "appliedSession");
            await Until(() => session.Editor?.Draft.Name == "Edited instance" && Field<TemplateCanvas>(reopened, "appliedCanvas").CurrentFrame is not null);
            await InspectAssetsAsync(reopened);

            var library = Field<WMNativeTemplateLibraryHost>(reopened, "templateLibrary");
            Directory.Move(Path.Combine(library.TemplatesRoot, chosen), Path.Combine(root, "offline-package"));
            await library.Library.RefreshChangedAsync();
            Assert.Single(library.Library.Templates, item => item.ID == host.Controller.State.TemplateId);
            await InspectAssetsAsync(reopened, assetsExpected: false);
            Assert.Equal(committedPreview, Preview(host));
        }
        finally { reopened.Close(); await Until(() => !reopened.IsVisible); }

        async Task InspectAssetsAsync(PhotoWorkspaceWindow window, bool apply = false, bool assetsExpected = true)
        {
            await Until(() => Field<DesktopTemplateDesignerDialog?>(window, "designerDialog") is null);
            NativeDesignerTestAccess.OpenWorkspaceInstanceDesigner(window);
            await Until(() => window.GetVisualDescendants().OfType<DesktopTemplateDesigner>().Any());
            var designer = Assert.Single(window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());
            var editor = Field<WMTemplateEditorState>(designer, "editor");
            try
            {
                await Until(() => Field<Task>(designer, "renderTask").IsCompleted && Field<TemplateCanvas>(designer, "canvas").CurrentFrame is not null);
                editor.Select("LOGO");
                NativeDesignerTestAccess.OpenFullProperties(designer);
                Click(designer, "选择图片素材");
                var panel = Assert.Single(designer.GetVisualDescendants().OfType<DesktopPosterAssetEditor>());
                Click(panel, "模板素材");
                await Until(() => !Field<bool>(panel, "loading"));
                var assetCommands = panel.GetVisualDescendants().OfType<Button>()
                    .Select(button => AutomationProperties.GetName(button)).Where(name => name?.StartsWith("选择素材 ") == true).ToArray();
                Assert.DoesNotContain("选择素材 other-image", assetCommands);
                if (assetsExpected) Assert.Contains("选择素材 chosen-image", assetCommands);
                else Assert.Empty(assetCommands);
                if (apply)
                {
                    Click(panel, "取消替换素材");
                    await Until(() => Field<Task>(designer, "renderTask").IsCompleted);
                    Click(designer, "应用到工作台");
                    await Until(() => !designer.IsVisible);
                }
            }
            finally
            {
                if (designer.IsVisible)
                {
                    editor.MarkSaved();
                    await designer.RequestCloseAsync();
                }
            }
        }
    }

    [AvaloniaFact]
    public async Task FullInstanceEditor_DoesNotAttachAnOlderDraftToAReplacementPreview()
    {
        await using var context = await OpenAsync();
        var controller = context.Host.Controller;
        var original = controller.State;
        var oldEditor = context.Editor;
        var footer = Field<DesktopAppliedTemplateFooter>(context.Window, "appliedFooter");
        var button = ByName<Button>(footer, "保存为模板");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (Field<object>(context.Session, "gate")) Field<HashSet<Task>>(context.Session, "pending").Add(release.Task);
        Assert.True(button.Focus(NavigationMethod.Tab));
        NativeDesignerTestAccess.OpenWorkspaceInstanceDesigner(context.Window);
        Assert.True(Field<bool>(context.Window, "openingDesigner"));

        // Publish a new preview before the queued UI refresh can replace the original editor.
        await Until(() => Field<int>(context.Window, "refreshQueued") == 0);
        var queued = typeof(PhotoWorkspaceWindow).GetField("refreshQueued", BindingFlags.Instance | BindingFlags.NonPublic)!;
        queued.SetValue(context.Window, 1);
        DesktopTemplateDesignerDialog? openedFromStaleRequest;
        try
        {
            var replacement = Global.ReadConfig(original.TemplateEdit!.CanvasJson!);
            replacement.Name = "同照片的新模板预览";
            replacement.BorderThickness.Bottom = 23;
            await controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(replacement), original.ApplyScope);
            Assert.Same(oldEditor, context.Editor);
            var state = controller.State;
            var metrics = context.Host.Metrics.Snapshot();

            release.TrySetResult();
            await Until(() => !Field<bool>(context.Window, "openingDesigner"));
            openedFromStaleRequest = Field<DesktopTemplateDesignerDialog?>(context.Window, "designerDialog");
            Assert.Same(state, controller.State);
            AssertStages(metrics, context.Host.Metrics.Snapshot(), 0);
        }
        finally
        {
            release.TrySetResult();
            queued.SetValue(context.Window, 0);
            if (Field<DesktopTemplateDesignerDialog?>(context.Window, "designerDialog") is { IsOpen: true } unintended)
            {
                Field<WMTemplateEditorState>(unintended.Designer, "editor").MarkSaved();
                await unintended.Designer.RequestCloseAsync();
            }
            typeof(PhotoWorkspaceWindow).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(context.Window, null);
        }

        Assert.Null(openedFromStaleRequest);
        Assert.Equal("同照片的新模板预览", context.Editor.Draft.Name);
        var ready = controller.State;
        var readyPixels = Preview(context.Host);
        var readyMetrics = context.Host.Metrics.Snapshot();
        Assert.True(button.Focus(NavigationMethod.Tab));
        NativeDesignerTestAccess.OpenWorkspaceInstanceDesigner(context.Window);
        await Until(() => Field<DesktopTemplateDesignerDialog?>(context.Window, "designerDialog") is { IsOpen: true });
        var current = Field<DesktopTemplateDesignerDialog>(context.Window, "designerDialog").Designer;
        await Until(() => Field<TemplateCanvas>(current, "canvas").CurrentFrame is not null);
        Assert.Equal("同照片的新模板预览", Field<WMTemplateEditorState>(current, "editor").Draft.Name);

        Click(current, "返回上一页");
        await Until(() => !current.IsVisible && button.IsFocused);
        Assert.Same(ready, controller.State);
        Assert.Equal(original.History.Count, controller.State.History.Count);
        Assert.Equal(readyPixels, Preview(context.Host));
        AssertStages(readyMetrics, context.Host.Metrics.Snapshot(), 0);
    }

    [AvaloniaFact]
    public async Task AppliedCanvas_EnterFocusesTheSelectedNameAndCtrlSCommitsOnce()
    {
        await using var context = await OpenAsync();
        await context.SelectAsync("LOGO");
        context.Window.UpdateLayout();
        var editor = context.Editor;
        Assert.True(context.Surface.Focus());
        context.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Until(() => ByName<TextBox>(context.Inspector, "名称").IsFocused);
        Assert.True(context.Surface.Focus());
        context.Window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        await Until(() => WMControlTree.Find(editor.Draft, "LOGO") is null);
        await context.Session.WaitForPreviewAsync();
        var ready = context.Host.Metrics.Snapshot();

        Assert.True(context.Surface.Focus());
        context.Window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
        await Until(() => !context.Host.Controller.State.HasTransientEdits && !context.Session.IsBusy);
        Assert.Empty(context.Host.Controller.State.History);
        var persisted = Global.ReadConfig(context.Host.Controller.State.TemplateEdit!.CanvasJson!);
        Assert.Null(WMControlTree.Find(persisted, "LOGO"));
        AssertStages(ready, context.Host.Metrics.Snapshot(), 1);
        Assert.NotNull(WMControlTree.Find(context.Original, "LOGO"));
    }

    [AvaloniaFact]
    public async Task AppliedCanvas_FocusOutlineDoesNotChangeThePreviewOrHistory()
    {
        await using var context = await OpenAsync();
        await context.SelectAsync("LOGO");
        await context.Session.WaitForPreviewAsync();
        await Until(() => context.Surface.CurrentFrame is not null && context.Surface.IsHitTestVisible);
        context.Window.UpdateLayout();
        var preview = context.Host.Controller.State.PreviewUrl;
        var frame = context.Surface.CurrentFrame;
        var ready = context.Host.Metrics.Snapshot();
        var original = Global.CanvasSerialize(context.Editor.Draft);
        Assert.True(context.Surface.Focus(NavigationMethod.Tab));
        DesktopDesignerCanvasFocusTests.CheckBorderPixels(context.Surface, visible: true);
        context.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Until(() => ByName<TextBox>(context.Inspector, "名称").IsFocused);
        DesktopDesignerCanvasFocusTests.CheckBorderPixels(context.Surface, visible: false);
        Assert.Equal(preview, context.Host.Controller.State.PreviewUrl);
        Assert.Same(frame, context.Surface.CurrentFrame);
        Assert.Equal(original, Global.CanvasSerialize(context.Editor.Draft));
        Assert.Equal(1, context.Editor.HistoryCount);
        AssertStages(ready, context.Host.Metrics.Snapshot(), 0);
    }

    [AvaloniaFact]
    public async Task AppliedV2Template_KeepsItsNestedFlexLayoutAndCommitsFromTheCombinedPanel()
    {
        await using var context = await OpenAsync(document =>
        {
            var group = Assert.IsType<WMContainer>(WMControlTree.Find(document, "GROUP"));
            group.Controls.Add(new WMText
            {
                ID = "SECOND",
                Name = "第二行",
                FontSize = 4,
                Exifs = [new() { Prefix = "SECOND" }]
            });
        });
        var editor = context.Editor;
        Assert.False(editor.IsDirty);
        Assert.Equal(WMLayoutMigration.CurrentSchemaVersion, editor.Draft.LayoutSchemaVersion);
        var container = Assert.IsType<WMContainer>(WMControlTree.Find(editor.Draft, "GROUP"));
        Assert.Equal(new[] { "TEXT", "SECOND" }, container.Controls.Select(child => child.ID));
        Assert.All(container.Controls, child =>
        {
            Assert.Equal("GROUP", child.PNode.PID);
            Assert.Equal(WMPosition.Static, child.Style.Position);
        });
        await context.SelectAsync("GROUP");
        Assert.Contains(context.Inspector.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "容器");
        Assert.DoesNotContain(context.Inspector.GetVisualDescendants().OfType<Control>(),
            control => AutomationProperties.GetName(control) is "定位方式" or "排列方向" or "统一间距");

        var palette = Assert.Single(context.Window.GetVisualDescendants().OfType<TemplateComponentPalette>());
        var initialFrame = context.Surface.CurrentFrame!;
        var initialSecond = Assert.Single(initialFrame.Layers, layer => layer.NodeId == "SECOND").Bounds;
        Assert.Equal("GROUP", initialSecond.ParentId);
        var before = context.Host.Metrics.Snapshot();
        var history = editor.HistoryCount;
        Assert.False(palette.IsExpanded);
        Click(palette, "组件、图层和布局");
        Dispatcher.UIThread.RunJobs();
        context.Window.UpdateLayout();
        var layout = Assert.Single(palette.GetVisualDescendants().OfType<TemplateLayoutPanel>());
        var layers = Assert.Single(palette.GetVisualDescendants().OfType<DesignerLayerTree>());
        Assert.True(palette.IsExpanded);
        Assert.True(layers.IsEffectivelyVisible);
        Assert.True(layout.IsEffectivelyVisible);
        var panel = Assert.Single(palette.GetVisualDescendants().OfType<Border>(),
            border => AutomationProperties.GetAutomationId(border) == "template-components-panel");
        Assert.True(panel.IsVisualAncestorOf(layout));
        Assert.True(panel.IsVisualAncestorOf(layers));
        Assert.True(layers.TranslatePoint(default, panel)!.Value.X < layout.TranslatePoint(default, panel)!.Value.X);
        Assert.Empty(context.Window.GetVisualDescendants().OfType<TemplateLayoutOverlay>());
        Assert.True(context.Surface.IsEffectivelyEnabled);
        Assert.Contains(layout.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "连续布局");

        var gap = ByName<NumericUpDown>(layout, "统一间距");
        gap.Value = 2m;
        gap.Value = 4m;
        Assert.True(editor.IsTransactionActive);
        Assert.Equal(history, editor.HistoryCount);
        Assert.Equal(4, container.Style.Gap);
        await Until(() => !ReferenceEquals(initialFrame, context.Surface.CurrentFrame));
        var updated = Assert.Single(context.Surface.CurrentFrame!.Layers, layer => layer.NodeId == "SECOND").Bounds;
        Assert.Equal("GROUP", updated.ParentId);
        Assert.Equal(0.04 * Math.Min(initialFrame.ContentViewport.Width, initialFrame.ContentViewport.Height),
            updated.X - initialSecond.X, 6);
        Assert.True(layout.CommitPendingInputs());
        Assert.False(editor.IsTransactionActive);
        Assert.Equal(history + 1, editor.HistoryCount);
        AssertStages(before, context.Host.Metrics.Snapshot(), 0);

        Click(context.Window, "应用模板");
        await Until(() => !context.Host.Controller.State.HasTransientEdits && !context.Session.IsBusy);
        var saved = Global.ReadConfig(context.Host.Controller.State.TemplateEdit!.CanvasJson!);
        Assert.Equal(WMLayoutMigration.CurrentSchemaVersion, saved.LayoutSchemaVersion);
        var savedGroup = Assert.IsType<WMContainer>(WMControlTree.Find(saved, "GROUP"));
        Assert.Equal(4, savedGroup.Style.Gap);
        Assert.Equal(new[] { "TEXT", "SECOND" }, savedGroup.Controls.Select(child => child.ID));
        Assert.Equal(0, Assert.IsType<WMContainer>(WMControlTree.Find(context.Original, "GROUP")).Style.Gap);
        AssertStages(before, context.Host.Metrics.Snapshot(), 1);
    }

    [AvaloniaFact]
    public async Task AppliedTemplate_LineKeepsAppearanceInTheInspectorAndPositionInTheCombinedPanel()
    {
        await using var context = await OpenAsync(document => document.Children.Add(new WMLine
        {
            ID = "LINE", Name = "分割线", PNode = new(2, "0"), Thickness = 2,
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(15), Top = WMStyleLength.Percent(90) }, LengthPercent = 40
        }));
        await context.SelectAsync("LINE");
        var inspector = context.Inspector;
        Assert.Contains(inspector.GetVisualDescendants().OfType<NumericUpDown>(), field => AutomationProperties.GetName(field) == "粗细");
        Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<NumericUpDown>(),
            field => AutomationProperties.GetName(field) is "水平坐标" or "上外边距");
        var palette = Assert.Single(context.Window.GetVisualDescendants().OfType<TemplateComponentPalette>());
        var before = context.Host.Metrics.Snapshot();
        var frame = context.Surface.CurrentFrame;
        context.Window.UpdateLayout();
        var canvasCorner = context.Surface.TranslatePoint(
            new Point(context.Surface.Bounds.Width - 16, context.Surface.Bounds.Height - 16), context.Window)!.Value;
        context.Window.MouseDown(canvasCorner, MouseButton.Right);
        context.Window.MouseUp(canvasCorner, MouseButton.Right);
        context.Window.UpdateLayout();
        var layout = Assert.Single(palette.GetVisualDescendants().OfType<TemplateLayoutPanel>());
        Assert.True(palette.IsExpanded);
        Assert.True(layout.IsEffectivelyVisible);
        Assert.True(context.Surface.IsEffectivelyEnabled);
        var advanced = ByName<Expander>(layout, "高级布局");
        advanced.IsExpanded = true;
        context.Window.UpdateLayout();
        Assert.NotNull(ByName<NumericUpDown>(layout, "水平坐标"));
        Assert.NotNull(ByName<NumericUpDown>(layout, "垂直坐标"));
        await context.SelectAsync("LOGO");
        Dispatcher.UIThread.RunJobs();
        context.Window.UpdateLayout();
        Assert.True(layout.IsEffectivelyVisible);
        var offset = ByName<NumericUpDown>(layout, "水平坐标");
        var logo = Assert.IsType<WMLogo>(WMControlTree.Find(context.Editor.Draft, "LOGO"));
        Assert.Equal((decimal)logo.Style.Transform.OffsetXPercent, offset.Value);
        Assert.Same(frame, context.Surface.CurrentFrame);
        Assert.Equal(1, context.Editor.HistoryCount);
        var original = Assert.Single(frame!.Layers, layer => layer.NodeId == "LOGO").Bounds;
        var value = offset.Value!.Value;
        offset.Value = value + 2;
        offset.Value = value + 3;
        Assert.True(context.Editor.IsTransactionActive);
        Assert.Equal(1, context.Editor.HistoryCount);
        var adjusted = Assert.Single(context.Surface.CurrentFrame!.Layers, layer => layer.NodeId == "LOGO").Bounds;
        Assert.Equal(3, adjusted.Transform.OffsetXPercent - original.Transform.OffsetXPercent, 6);
        Assert.True(layout.CommitPendingInputs());
        Assert.False(context.Editor.IsTransactionActive);
        Assert.Equal(2, context.Editor.HistoryCount);
        context.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        context.Window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(palette.IsExpanded);
        Assert.False(layout.IsEffectivelyVisible);
        await EditHistoryAsync(context);
        var undone = Assert.Single(context.Surface.CurrentFrame!.Layers, layer => layer.NodeId == "LOGO").Bounds;
        Assert.Equal(original.Transform.OffsetXPercent, undone.Transform.OffsetXPercent, 6);
        AssertStages(before, context.Host.Metrics.Snapshot(), 0);
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AppliedCanvas_FlowResizePreviewsSelectionWithoutReplayingImageUntilRelease(bool vertical, bool cancel)
    {
        await using var context = await OpenAsync(document =>
        {
            document.Children.Clear();
            document.Children.Add(new WMContainer
            {
                ID = "PARENT", Name = "排列容器", PNode = new(0, "0"), BackgroundColor = "#DFF0FFFF",
                Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(10), Top = WMStyleLength.Percent(10),
                    Width = WMStyleLength.Percent(75), Height = WMStyleLength.Percent(75), FlexDirection = vertical
                        ? Watermark.Shared.Enums.Orientation.Vertical : Watermark.Shared.Enums.Orientation.Horizontal,
                    AlignItems = WMAlignItems.Start, Gap = 1, Padding = new WMThickness(.75) },
                Controls = [Child("NODE", 0, "#5C8FFFFF"), Child("AFTER", 1, "#F08A5DFF")]
            });
        });
        await context.SelectAsync("NODE");
        var canvas = context.Surface;
        var editor = context.Editor;
        context.Window.UpdateLayout();
        canvas.SnappingEnabled = false;
        canvas.SetZoom(.46);
        var frame = canvas.CurrentFrame!;
        var selected = Assert.Single(frame.Layers, layer => layer.NodeId == "NODE").Bounds;
        var parent = Assert.Single(frame.Layers, layer => layer.NodeId == "PARENT").Bounds;
        var sibling = Assert.Single(frame.Layers, layer => layer.NodeId == "AFTER").Bounds;
        var grip = new Point(parent.X + selected.X + (vertical ? selected.Width / 2 : selected.Width),
            parent.Y + selected.Y + (vertical ? selected.Height : selected.Height / 2));
        var from = canvas.TranslatePoint(grip.Transform(canvas.ViewTransform), context.Window)!.Value;
        var to = from + (vertical ? new Vector(0, 16) : new Vector(16, 0));
        var original = Global.CanvasSerialize(editor.Draft);
        var initial = context.Host.Metrics.Snapshot();
        var preview = context.Host.Controller.State.PreviewUrl;

        context.Window.MouseDown(from, MouseButton.Left);
        context.Window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        await context.Session.WaitForPreviewAsync();
        Assert.True(editor.IsTransactionActive);
        Assert.Equal("NODE", editor.SelectedControlId);
        Assert.Equal(vertical ? "s" : "e", Field<string>(canvas, "handle"));
        Assert.NotEqual(original, Global.CanvasSerialize(editor.Draft));
        Assert.Same(frame, canvas.CurrentFrame);
        Assert.Equal(preview, context.Host.Controller.State.PreviewUrl);
        AssertStages(initial, context.Host.Metrics.Snapshot(), 0);
        var liveSelection = Assert.IsType<WMDesignSceneLayer>(typeof(TemplateCanvas)
            .GetMethod("SelectionLayer", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(canvas, null));
        var originalSize = vertical ? selected.Height : selected.Width;
        var liveSize = vertical ? liveSelection.Bounds.Height : liveSelection.Bounds.Width;
        Assert.InRange((liveSize - originalSize) * canvas.Zoom, 14, 17);

        if (cancel) canvas.CancelGesture();
        else context.Window.MouseUp(to, MouseButton.Left);
        await context.Session.WaitForPreviewAsync();
        Assert.False(editor.IsTransactionActive);
        Assert.Equal(cancel ? 1 : 2, editor.HistoryCount);
        AssertStages(initial, context.Host.Metrics.Snapshot(), 0);
        if (cancel)
        {
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            var restored = Assert.Single(canvas.CurrentFrame!.Layers, layer => layer.NodeId == "NODE").Bounds;
            Assert.Equal((selected.X, selected.Y, selected.Width, selected.Height),
                (restored.X, restored.Y, restored.Width, restored.Height));
            return;
        }

        await Until(() => !ReferenceEquals(frame, canvas.CurrentFrame));
        var final = Assert.Single(canvas.CurrentFrame!.Layers, layer => layer.NodeId == "NODE").Bounds;
        var finalSize = vertical ? final.Height : final.Width;
        Assert.Equal(vertical ? selected.Y : selected.X, vertical ? final.Y : final.X, 6);
        Assert.Equal(liveSize, finalSize, 6);
        var finalSibling = Assert.Single(canvas.CurrentFrame.Layers, layer => layer.NodeId == "AFTER").Bounds;
        Assert.Equal(vertical ? sibling.Y : sibling.X, vertical ? finalSibling.Y : finalSibling.X, 6);
        var settled = context.Host.Metrics.Snapshot();
        await context.Session.CommitAsync();
        AssertStages(settled, context.Host.Metrics.Snapshot(), 1);
        Assert.False(context.Host.Controller.State.HasTransientEdits);

        static WMContainer Child(string id, int order, string color) => new()
        {
            ID = id, Name = id, PNode = new(order, "PARENT"), BackgroundColor = color,
            Style = new() { Position = WMPosition.Static, Flex = WMFlex.None,
                Width = WMStyleLength.Percent(28), Height = WMStyleLength.Percent(28) }
        };
    }

    [AvaloniaTheory]
    [InlineData("logo", false)]
    [InlineData("line", false)]
    [InlineData("text", false)]
    [InlineData("logo", true)]
    public async Task AppliedCanvas_LeafResizeKeepsTheBorrowedPreviewUntilRelease(string kind, bool cancel)
    {
        await using var context = await OpenAsync(document =>
        {
            IWMControl node = kind switch
            {
                "logo" => document.Children.OfType<WMLogo>().Single(),
                "line" => new WMLine { Thickness = 2, LengthPercent = 25 },
                _ => new WMText { FontSize = 6, Exifs = [new() { Prefix = "文字预览" }] }
            };
            document.Children.Clear();
            node.ID = "NODE";
            node.Name = "尺寸调整";
            node.PNode = new(0, "0");
            node.Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(35),
                Width = WMStyleLength.Percent(25), Height = kind == "logo" ? WMStyleLength.Percent(24) : WMStyleLength.Auto() };
            document.Children.Add(node);
        });
        await context.SelectAsync("NODE");
        var canvas = context.Surface;
        canvas.SnappingEnabled = false;
        canvas.SetZoom(.55);
        context.Window.UpdateLayout();
        var frame = canvas.CurrentFrame!;
        var initial = context.Host.Metrics.Snapshot();
        var preview = context.Host.Controller.State.PreviewUrl;
        var draft = Global.CanvasSerialize(context.Editor.Draft);
        var bounds = Assert.Single(frame.Layers, layer => layer.NodeId == "NODE").Bounds;
        var edge = new Point(bounds.X + bounds.Width, bounds.Y + bounds.Height / 2);
        var from = canvas.TranslatePoint(edge.Transform(canvas.ViewTransform), context.Window)!.Value;

        context.Window.MouseDown(from, MouseButton.Left);
        foreach (var offset in new[] { 12, 24 })
        {
            context.Window.MouseMove(from + new Vector(offset, 0), RawInputModifiers.LeftMouseButton);
            await context.Session.WaitForPreviewAsync();
            Assert.True(context.Editor.IsTransactionActive);
            Assert.Same(frame, canvas.CurrentFrame);
            Assert.Equal(preview, context.Host.Controller.State.PreviewUrl);
            AssertStages(initial, context.Host.Metrics.Snapshot(), 0);
            var selection = Assert.IsType<WMDesignSceneLayer>(typeof(TemplateCanvas)
                .GetMethod("SelectionLayer", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(canvas, null));
            Assert.True(selection.Bounds.Width > bounds.Width);
        }

        if (cancel) canvas.CancelGesture();
        else context.Window.MouseUp(from + new Vector(24, 0), MouseButton.Left);
        await context.Session.WaitForPreviewAsync();
        Assert.False(context.Editor.IsTransactionActive);
        Assert.Equal(cancel ? 1 : 2, context.Editor.HistoryCount);
        AssertStages(initial, context.Host.Metrics.Snapshot(), 0);
        if (cancel)
        {
            Assert.Equal(draft, Global.CanvasSerialize(context.Editor.Draft));
            var restored = Assert.Single(canvas.CurrentFrame!.Layers, layer => layer.NodeId == "NODE").Bounds;
            Assert.Equal((bounds.X, bounds.Y, bounds.Width, bounds.Height),
                (restored.X, restored.Y, restored.Width, restored.Height));
            return;
        }

        await Until(() => !ReferenceEquals(frame, canvas.CurrentFrame));
        Assert.True(Assert.Single(canvas.CurrentFrame!.Layers, layer => layer.NodeId == "NODE").Bounds.Width > bounds.Width);
        var settled = context.Host.Metrics.Snapshot();
        await context.Session.CommitAsync();
        AssertStages(settled, context.Host.Metrics.Snapshot(), 1);
    }

    [AvaloniaTheory]
    [InlineData("e", false, 95, 105)]
    [InlineData("e", true, 95, 103)]
    [InlineData("w", false, 95, 103)]
    [InlineData("w", true, 95, 103)]
    [InlineData("n", false, 66, 74)]
    [InlineData("n", true, 66, 74)]
    [InlineData("s", false, 66, 74)]
    [InlineData("s", true, 66, 74)]
    public async Task AppliedCanvas_LineResizeMatchesTheWebViewCommitAndKeepsTheOppositeEnd(
        string handle, bool alt, double halfwayLength, double finalLength)
    {
        var vertical = handle is "n" or "s";
        var leading = handle is "n" or "w";
        await using var context = await OpenAsync(document =>
        {
            document.Children.Clear();
            document.Children.Add(new WMLine
            {
                ID = "NODE", Name = "分割线", PNode = new(0, "0"), Thickness = 4,
                Orientation = vertical ? Watermark.Shared.Enums.Orientation.Vertical : Watermark.Shared.Enums.Orientation.Horizontal,
                Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(35),
                    Width = vertical ? WMStyleLength.Auto() : WMStyleLength.Percent(25),
                    Height = vertical ? WMStyleLength.Percent(25) : WMStyleLength.Auto() }
            });
        });
        await context.SelectAsync("NODE");
        var canvas = context.Surface;
        Assert.True(canvas.SnappingEnabled);
        const double zoom = .729;
        canvas.SetZoom(zoom);
        context.Window.UpdateLayout();
        var frame = canvas.CurrentFrame!;
        var bounds = Assert.Single(frame.Layers, layer => layer.NodeId == "NODE").Bounds;
        var grip = vertical ? new Point(bounds.X + bounds.Width / 2, bounds.Y + (leading ? 0 : bounds.Height))
            : new Point(bounds.X + (leading ? 0 : bounds.Width), bounds.Y + bounds.Height / 2);
        var start = canvas.TranslatePoint(grip.Transform(canvas.ViewTransform), context.Window)!.Value;
        var direction = leading ? -1 : 1;
        var modifiers = alt ? RawInputModifiers.Alt : RawInputModifiers.None;
        var selectionLayer = typeof(TemplateCanvas).GetMethod("SelectionLayer", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var preview = context.Host.Controller.State.PreviewUrl;
        var metrics = context.Host.Metrics.Snapshot();
        var history = context.Editor.HistoryCount;
        var imageHistory = context.Host.Controller.State.History.Count;
        var trail = vertical ? bounds.ParentHeight : bounds.ParentWidth;

        context.Window.MouseDown(start, MouseButton.Left, modifiers);
        foreach (var (distance, length) in new[] { (8, halfwayLength), (16, finalLength) })
        {
            context.Window.MouseMove(DragPoint(distance), RawInputModifiers.LeftMouseButton | modifiers);
            await context.Session.WaitForPreviewAsync();
            var selection = Assert.IsType<WMDesignSceneLayer>(selectionLayer.Invoke(canvas, null)).Bounds;
            CheckGeometry(selection, length);
            Assert.True(context.Editor.IsTransactionActive);
            Assert.Equal(history, context.Editor.HistoryCount);
            Assert.Same(frame, canvas.CurrentFrame);
            Assert.Equal(preview, context.Host.Controller.State.PreviewUrl);
            AssertStages(metrics, context.Host.Metrics.Snapshot(), 0);
        }

        context.Window.MouseUp(DragPoint(16), MouseButton.Left, modifiers);
        await context.Session.WaitForPreviewAsync();
        await Until(() => !ReferenceEquals(frame, canvas.CurrentFrame));
        CheckGeometry(Assert.Single(canvas.CurrentFrame!.Layers, layer => layer.NodeId == "NODE").Bounds, finalLength);
        Assert.False(context.Editor.IsTransactionActive);
        Assert.Equal(history + 1, context.Editor.HistoryCount);
        var prepared = context.Host.Controller.State.PreviewUrl;
        var settled = context.Host.Metrics.Snapshot();
        AssertStages(metrics, settled, 0);
        await context.Session.CommitAsync();
        Assert.Empty(context.Host.Controller.State.History);
        Assert.NotEqual(prepared, context.Host.Controller.State.PreviewUrl);
        AssertStages(settled, context.Host.Metrics.Snapshot(), 1);
        var restored = Global.ReadConfig(context.Host.Controller.State.TemplateEdit!.CanvasJson!);
        Assert.Equal(2, restored.LayoutSchemaVersion);
        var line = Assert.IsType<WMLine>(Assert.Single(restored.Children));
        Assert.Equal("0", line.PNode.PID);
        Assert.Equal(0, line.PNode.SEQ);
        Assert.Equal(4, line.Thickness);
        var crossAxis = vertical ? line.Style.Width : line.Style.Height;
        var resizeAxis = vertical ? line.Style.Height : line.Style.Width;
        Assert.True(crossAxis.IsAuto);
        Assert.Equal(0, crossAxis.Value);
        Assert.Equal(WMStyleLength.Percent(0).Unit, resizeAxis.Unit);
        Assert.Equal(finalLength, resizeAxis.Value * trail * zoom / 100, 6);

        Point DragPoint(int distance) => start + (vertical ? new Vector(0, distance * direction) : new Vector(distance * direction, 0));
        double FixedEnd(WMDesignBounds box) => vertical ? box.Y + (leading ? box.Height : 0) : box.X + (leading ? box.Width : 0);
        void CheckGeometry(WMDesignBounds box, double length)
        {
            Assert.Equal(length, (vertical ? box.Height : box.Width) * zoom, 6);
            Assert.Equal(FixedEnd(bounds), FixedEnd(box), 6);
            Assert.Equal(vertical ? bounds.X : bounds.Y, vertical ? box.X : box.Y, 6);
            Assert.Equal(vertical ? bounds.Width : bounds.Height, vertical ? box.Width : box.Height, 6);
        }
    }

    [AvaloniaTheory]
    [InlineData("absolute", "commit")]
    [InlineData("flow", "commit")]
    [InlineData("rotate", "commit")]
    [InlineData("rotate", "cancel")]
    [InlineData("absolute", "return")]
    public async Task AppliedCanvas_TransformMovesTheSelectionAndKeepsThePreviewUntilRelease(string gesture, string outcome)
    {
        var flow = gesture == "flow";
        var rotate = gesture == "rotate";
        await using var context = await OpenAsync(document =>
        {
            var logo = document.Children.OfType<WMLogo>().Single();
            document.Children.Clear();
            logo.ID = "NODE";
            logo.Name = "图标变换";
            logo.Style = new() { Position = flow ? WMPosition.Static : WMPosition.Absolute, Left = WMStyleLength.Percent(20),
                Top = WMStyleLength.Percent(35), Width = WMStyleLength.Percent(25), Height = WMStyleLength.Percent(24) };
            logo.PNode = new(0, flow ? "PARENT" : "0");
            if (flow)
            {
                document.Children.Add(new WMContainer
                {
                    ID = "PARENT", PNode = new(0, "0"), BackgroundColor = "#DFF0FFFF",
                    Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(10), Top = WMStyleLength.Percent(25),
                        Width = WMStyleLength.Percent(70), Height = WMStyleLength.Percent(70), Gap = 5 },
                    Controls = [logo, new WMContainer { ID = "AFTER", PNode = new(1, "PARENT"),
                        Style = new() { Width = WMStyleLength.Percent(25), Height = WMStyleLength.Percent(25) } }]
                });
            }
            else document.Children.Add(logo);
        });
        await context.SelectAsync("NODE");
        var canvas = context.Surface;
        canvas.SnappingEnabled = false;
        canvas.SetZoom(.6);
        context.Window.UpdateLayout();
        var frame = canvas.CurrentFrame!;
        var bounds = Bounds(frame, "NODE");
        var parentOffset = flow ? new Vector(Bounds(frame, "PARENT").X, Bounds(frame, "PARENT").Y) : default;
        var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2) + parentOffset;
        var centerInWindow = canvas.TranslatePoint(center.Transform(canvas.ViewTransform), context.Window)!.Value;
        var from = rotate ? centerInWindow - new Vector(0, bounds.Height * canvas.Zoom / 2 + 40) : centerInWindow;
        var before = Global.CanvasSerialize(context.Editor.Draft);
        var preview = context.Host.Controller.State.PreviewUrl;
        var metrics = context.Host.Metrics.Snapshot();

        context.Window.MouseDown(from, MouseButton.Left);
        var destination = from;
        double? flowReleaseX = null;
        foreach (var offset in flow ? new[] { 48, 74 } : new[] { 8, 16 })
        {
            destination = rotate
                ? centerInWindow + (Vector)Matrix.CreateRotation(offset * Math.PI / 48).Transform((Point)(from - centerInWindow))
                : from + new Vector(offset, 0);
            context.Window.MouseMove(destination, RawInputModifiers.LeftMouseButton);
            await context.Session.WaitForPreviewAsync();
            Assert.True(context.Editor.IsTransactionActive);
            Assert.Same(frame, canvas.CurrentFrame);
            Assert.Equal(preview, context.Host.Controller.State.PreviewUrl);
            AssertStages(metrics, context.Host.Metrics.Snapshot(), 0);
            var selection = Assert.IsType<WMDesignSceneLayer>(typeof(TemplateCanvas)
                .GetMethod("SelectionLayer", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(canvas, null));
            if (flow)
            {
                Assert.Equal(0, selection.Bounds.Transform.OffsetXPercent);
                flowReleaseX = selection.Bounds.X;
            }
            else Verify(selection.Bounds, offset);
        }

        if (outcome == "cancel") canvas.CancelGesture();
        else
        {
            if (outcome == "return") context.Window.MouseMove(destination = from, RawInputModifiers.LeftMouseButton);
            context.Window.MouseUp(destination, MouseButton.Left);
        }
        await context.Session.WaitForPreviewAsync();
        var committed = outcome == "commit";
        Assert.False(context.Editor.IsTransactionActive);
        Assert.Equal(committed ? 2 : 1, context.Editor.HistoryCount);
        AssertStages(metrics, context.Host.Metrics.Snapshot(), 0);
        if (committed)
        {
            await Until(() => !ReferenceEquals(frame, canvas.CurrentFrame));
            var final = Bounds(canvas.CurrentFrame!, "NODE");
            if (flow)
            {
                var parent = Assert.IsType<WMContainer>(WMControlTree.Find(context.Editor.Draft, "PARENT"));
                Assert.Equal(new[] { "AFTER", "NODE" }, parent.Controls.Select(child => child.ID));
                Assert.Equal(0, final.Transform.OffsetXPercent);
                Assert.True(final.X > bounds.X);
                Assert.Equal(flowReleaseX!.Value, final.X, 6);
            }
            else Verify(final, 16);
            var settled = context.Host.Metrics.Snapshot();
            await context.Session.CommitAsync();
            AssertStages(settled, context.Host.Metrics.Snapshot(), 1);
        }
        else
        {
            Assert.Equal(before, Global.CanvasSerialize(context.Editor.Draft));
            Verify(Bounds(canvas.CurrentFrame!, "NODE"), 0);
            context.Window.MouseMove(from);
            context.Window.MouseDown(from, MouseButton.Left);
            Assert.True(context.Editor.IsTransactionActive);
            context.Window.MouseUp(from, MouseButton.Left);
        }

        void Verify(WMDesignBounds geometry, int offset)
        {
            if (rotate) Assert.InRange(geometry.Transform.Rotation, offset * 3.75 - 1, offset * 3.75 + 1);
            else Assert.Equal(offset, geometry.Transform.OffsetXPercent * bounds.ParentWidth / 100 * canvas.Zoom, 4);
        }

        static WMDesignBounds Bounds(WMDesignSceneFrame scene, string id) => Assert.Single(scene.Layers, layer => layer.NodeId == id).Bounds;
    }

    private async Task<Context> OpenAsync(Action<WMCanvas>? configure = null)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "source.png");
        using (var bitmap = new SKBitmap(480, 320)) { bitmap.Erase(SKColors.Coral); using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, png.ToArray()); }
        var logoPath = Path.Combine(root, "graphic.png"); File.Copy(path, logoPath);
        var document = new WMCanvas { ID = "QUICK-TEMPLATE", Name = "快捷属性验收", LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary }, ImageProperties = new() { Show = true } };
        WMPosterAssetSlots.EnsurePrimary(document);
        document.Children.Add(new WMContainer { ID = "GROUP", Name = "文字分组", Style = new() { Position = WMPosition.Absolute,
            Width = WMStyleLength.Percent(80), Height = WMStyleLength.Percent(35), Top = WMStyleLength.Percent(20), Left = WMStyleLength.Percent(10) },
            Controls = [new WMText { ID = "TEXT", FontSize = 6, Exifs = [new() { Prefix = "BEFORE" }] }] });
        var logo = new WMLogo { ID = "LOGO", Name = "图标", Path = logoPath, AutoSetLogo = false, Style = new() { Position = WMPosition.Absolute,
            Width = WMStyleLength.Percent(10), Height = WMStyleLength.Percent(10), Left = WMStyleLength.Percent(80), Top = WMStyleLength.Percent(75) } };
        document.Children.Add(logo); WMPosterAssetSlots.SetReplaceable(document, logo, true);
        configure?.Invoke(document);
        var window = new PhotoWorkspaceWindow(() => document, Path.Combine(root, "workbench")); window.Show();
        try
        {
            await Until(() => Field<bool>(window, "initialized")); var host = Field<WMNativeWorkspaceHost>(window, "host");
            await host.Controller.ImportMediaAsync([new WMPhotoImportSource("source.png", _ => Task.FromResult<Stream>(File.OpenRead(path)))]);
            Click(window, "应用编辑器模板"); var session = Field<WMNativeAppliedTemplateSession>(window, "appliedSession");
            var surface = Field<TemplateCanvas>(window, "appliedCanvas");
            await Until(() => session.Editor is not null && surface.CurrentFrame is not null && surface.IsHitTestVisible);
            return new(window, host, session, Field<TemplateInspector>(window, "appliedInspector"), surface, document);
        }
        catch { window.Close(); await Until(() => !window.IsVisible); throw; }
    }
    private sealed record Context(PhotoWorkspaceWindow Window, WMNativeWorkspaceHost Host, WMNativeAppliedTemplateSession Session,
        TemplateInspector Inspector, TemplateCanvas Surface, WMCanvas Original) : IAsyncDisposable
    {
        public WMTemplateEditorState Editor => Session.Editor!;
        public async Task SelectAsync(string id)
        {
            Editor.Select(id); await Task.Delay(20);
            await Until(() => Inspector.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Text == WMControlTree.Find(Editor.Draft, id)?.Name
                || id == "TEXT" && Inspector.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "编辑文字内容"));
        }
        public async ValueTask DisposeAsync()
        {
            foreach (var dialog in DeleteDialogs(Window).ToArray()) await dialog.DisposeAsync();
            foreach (var dialog in Window.GetVisualDescendants().OfType<DesktopTextContentDialog>().ToArray()) await dialog.DisposeAsync();
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close(false);
            await Until(() => !Field<bool>(Window, "editingApplied")); Window.Close(); await Until(() => !Window.IsVisible);
        }
    }
    private static async Task EditHistoryAsync(Context context, bool redo = false)
    {
        Assert.True(context.Surface.Focus());
        RawInputModifiers modifiers = RawInputModifiers.Control;
        if (redo) modifiers |= RawInputModifiers.Shift;
        context.Window.KeyPressQwerty(PhysicalKey.Z, modifiers);
        context.Window.KeyReleaseQwerty(PhysicalKey.Z, modifiers);
        await context.Session.WaitForPreviewAsync();
    }

    private static IEnumerable<DesktopModalDialog<bool>> DeleteDialogs(Window window) => window.GetVisualDescendants()
        .OfType<DesktopModalDialog<bool>>().Where(dialog => AutomationProperties.GetAutomationId(dialog) == "desktop-layer-delete-overlay");
    private static T Field<T>(object value, string name) => (T)NativeDesignerTestAccess.Field(value, name);
    private static byte[] Preview(WMNativeWorkspaceHost host)
    { using var stream = host.Surfaces.OpenRead(host.Controller.State.PreviewUrl!); using var buffer = new MemoryStream(); stream!.CopyTo(buffer); return buffer.ToArray(); }
    private static T ByName<T>(Control owner, string name) where T : Control => Assert.Single(owner.GetVisualDescendants().OfType<T>(), control => AutomationProperties.GetName(control) == name);
    private static void Click(Control owner, string name) => Assert.Single(owner.GetVisualDescendants().OfType<Button>(),
        button => AutomationProperties.GetName(button) == name || button.Content as string == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Until(Func<bool> ready) { var end = DateTime.UtcNow.AddSeconds(15); while (!ready() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(ready()); }
    private static void AssertStages(WMWorkspaceMetricSnapshot before, WMWorkspaceMetricSnapshot after, int count)
    { foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }) Assert.Equal(count, after.Calls.GetValueOrDefault(stage) - before.Calls.GetValueOrDefault(stage)); }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
