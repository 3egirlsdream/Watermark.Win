using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Watermark.Editor;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileProfileAccountTests
{
    private static WMCanvas DraftDocument() => new()
    {
        ID = Guid.NewGuid().ToString("N").ToUpperInvariant(), Name = "已保存模板", LayoutSchemaVersion = 2,
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 80, ReferenceHeight = 60 },
        ImageProperties = new() { Show = false }, BackgroundColor = "#204080FF",
        Children = [new WMLine { ID = "LINE", Name = "分割线", PNode = new(0, "0"), Thickness = 2,
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(10), Top = WMStyleLength.Percent(50), Width = WMStyleLength.Percent(50) } }]
    };
    private static async Task<(string Id, WMCanvas Original)> LegacyTemplateDraftAsync(ApplicationFixture f, bool broken = false)
    {
        var document = DraftDocument(); await f.Templates.Store.SaveAsync(document, f.Templates.TemplatesRoot);
        var original = await WMTemplateDocument.LoadAsync(f.Templates.ConfigPath(document.ID));
        var editor = WMTemplateEditorState.Create(original); editor.Select("LINE");
        editor.Mutate("名称", () => editor.Draft.Name = "未保存的草稿");
        editor.Mutate("移动", () => WMControlTree.Find(editor.Draft, "LINE")!.Style.Left = WMStyleLength.Percent(25)); editor.Undo();
        Assert.True(editor.TryExportDraftState(out var exported));
        if (broken) exported = exported! with { History = [exported!.History[0] with { Json = "{broken" }] };
        var id = await f.Workspace.Sessions.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.TemplateDesign, [], document.ID, "/mobile/templates"));
        Assert.True(await f.Workspace.OpenAsync(id));
        await f.Workspace.Controller.SaveTemplateDraftAsync(new(document.ID, Global.CanvasSerialize(original), exported!, DateTime.UtcNow));
        await f.Workspace.Controller.CloseAsync(); return (id, original);
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_LegacyRecentSessionRestoresTheFullDesignerHistorySelectionAndOneScene()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, original) = await LegacyTemplateDraftAsync(f); await f.View.OpenWorkspaceAsync(id);
        var page = Assert.IsType<MobileTemplateDesignerPage>(f.View.Shell!.CurrentPage); await page.WaitForRenderAsync();
        Assert.Equal("未保存的草稿", page.Editor.Draft.Name); Assert.Equal("LINE", page.Editor.SelectedControlId);
        Assert.True(page.Editor.CanUndo); Assert.True(page.Editor.CanRedo); Assert.True(page.IsDirty);
        Assert.Equal(10, WMControlTree.Find(page.Editor.Draft, "LINE")!.Style.Left!.Value);
        var before = page.Metrics; await page.FlushDraftAsync(); Assert.Equal(before, page.Metrics);
        Assert.Equal(0, f.Workspace.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
        Assert.Equal(original.Name, (await WMTemplateDocument.LoadAsync(f.Templates.ConfigPath(original.ID))).Name);
        page.Redo(); await page.WaitForRenderAsync(); Assert.Equal(25, WMControlTree.Find(page.Editor.Draft, "LINE")!.Style.Left!.Value);
        Assert.NotNull(page.Canvas.CurrentFrame);
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_LibraryEditorStartsWithoutAWorkspaceThenCoalescesEditsIntoTheCanonicalManifest()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var document = DraftDocument(); await f.Templates.Store.SaveAsync(document, f.Templates.TemplatesRoot);
        Assert.True(await f.View.Shell!.NavigateAsync(MobileSection.Templates)); var library = Assert.IsType<MobileTemplatesPage>(f.View.Shell.CurrentPage);
        await library.PendingLoad; await library.EditLocalAsync(document.ID); var page = Assert.IsType<MobileTemplateDesignerPage>(f.View.Shell.CurrentPage);
        Assert.Empty(await f.Workspace.Sessions.ListRecentAsync());
        for (var i = 0; i < 40; i++) { var value = i; page.Editor.Mutate("名称", () => page.Editor.Draft.Name = "编辑 " + value); }
        await page.WaitForRenderAsync(); var before = page.Metrics; await page.FlushDraftAsync(); Assert.Equal(before, page.Metrics);
        var session = Assert.Single(await f.Workspace.Sessions.ListRecentAsync()); Assert.Equal(WMWorkspaceMode.TemplateDesign, session.Mode);
        Assert.Equal(1, session.Revision); Assert.Equal("编辑 39", WMTemplateEditorState.Restore(document, session.TemplateDraft!.EditorState).Draft.Name);
        Assert.True(await page.SaveAsync()); Assert.False(page.IsDirty); await page.FlushDraftAsync();
        Assert.Null((await f.Workspace.Sessions.OpenAsync(session.Id)).Session!.TemplateDraft);
        Assert.Equal("编辑 39", (await WMTemplateDocument.LoadAsync(f.Templates.ConfigPath(document.ID))).Name);
        Assert.True(await f.View.Shell.BackAsync()); await page.PendingDisposal; Assert.Same(library, f.View.Shell.CurrentPage);
        Assert.False(f.Workspace.Controller.IsSessionOpen(session.Id));
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_ApplicationShutdownFlushesTheLatestStableEditBeforeClosingTheWorkspace()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, _) = await LegacyTemplateDraftAsync(f); await f.View.OpenWorkspaceAsync(id);
        var page = Assert.IsType<MobileTemplateDesignerPage>(f.View.Shell!.CurrentPage);
        page.Editor.Mutate("最后一次修改", () => page.Editor.Draft.Name = "关闭前的最后修改");
        f.View.Dispose(); await f.View.PendingDisposal;
        var persisted = (await f.Workspace.Sessions.OpenAsync(id)).Session!.TemplateDraft!;
        Assert.Equal("关闭前的最后修改", WMTemplateEditorState.Restore(DraftDocument(), persisted.EditorState).Draft.Name);
        Assert.Equal(1, f.Assets.Disposals);
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_ContinuePreservesDraftAndDiscardCannotBeUndoneByThePendingAutosave()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, original) = await LegacyTemplateDraftAsync(f); await f.View.OpenWorkspaceAsync(id);
        var shell = f.View.Shell!; var page = Assert.IsType<MobileTemplateDesignerPage>(shell.CurrentPage);
        var leaving = shell.BackAsync(); Click(shell.Dialogs, "继续编辑"); Assert.False(await leaving); Assert.Same(page, shell.CurrentPage);
        page.Editor.Mutate("名称", () => page.Editor.Draft.Name = "待放弃修改");
        leaving = shell.BackAsync(); Click(shell.Dialogs, "放弃更改"); Assert.True(await leaving); await page.PendingDisposal;
        Assert.Null((await f.Workspace.Sessions.OpenAsync(id)).Session!.TemplateDraft);
        Assert.Equal(original.Name, (await WMTemplateDocument.LoadAsync(f.Templates.ConfigPath(original.ID))).Name);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MobileTemplateDraft_RetiredDesignerCannotSaveClearOrCloseAReplacementGeneration(bool sameId)
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, _) = await LegacyTemplateDraftAsync(f); Assert.True(await f.Workspace.OpenAsync(id));
        await using var draft = await WMNativeTemplateDraftSession.OpenAsync(f.Workspace, f.Templates); var oldGeneration = draft.SessionGeneration;
        var replacement = sameId ? id : (await LegacyTemplateDraftAsync(f)).Id;
        Assert.True(await f.Workspace.OpenAsync(replacement)); var generation = f.Workspace.Controller.State.SessionGeneration;
        draft.Editor.Mutate("旧修改", () => draft.Editor.Draft.Name = "不允许写入"); await draft.FlushAsync(); await draft.DiscardAsync(); await draft.DisposeAsync();
        Assert.False(await f.Workspace.Controller.TrySetTemplateDraftAsync(id, oldGeneration, null));
        Assert.True(f.Workspace.Controller.IsSessionOpen(replacement, generation));
        Assert.NotNull((await f.Workspace.Sessions.OpenAsync(replacement)).Session!.TemplateDraft);
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_DeferredFirstAutosaveCannotReplaceANewerPhotoWorkspace()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        await using var draft = WMNativeTemplateDraftSession.Create(f.Workspace, DraftDocument());
        draft.Editor.Mutate("名称", () => draft.Editor.Draft.Name = "未启动的旧草稿"); var replacement = await f.Workspace.CreateAsync();
        await draft.FlushAsync(); await draft.DisposeAsync(); Assert.True(f.Workspace.Controller.IsSessionOpen(replacement));
        Assert.Single(await f.Workspace.Sessions.ListRecentAsync());
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_FailedTemplateSaveKeepsTheDraftAndCanBeRetriedWithoutLosingHistory()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, _) = await LegacyTemplateDraftAsync(f); Assert.True(await f.Workspace.OpenAsync(id));
        await using var draft = await WMNativeTemplateDraftSession.OpenAsync(f.Workspace, f.Templates);
        draft.Editor.Mutate("名称", () => draft.Editor.Draft.Name = "保存失败后保留");
        await Assert.ThrowsAsync<IOException>(() => draft.SaveAsync(() => Task.FromException(new IOException("disk busy"))));
        await draft.FlushAsync(); Assert.True(draft.Editor.IsDirty);
        Assert.Equal("保存失败后保留", WMTemplateEditorState.Restore(draft.Document, (await f.Workspace.Sessions.OpenAsync(id)).Session!.TemplateDraft!.EditorState).Draft.Name);
        await draft.SaveAsync(() => f.Templates.Store.SaveAsync(draft.Editor.Draft, f.Templates.TemplatesRoot)); await draft.FlushAsync();
        Assert.False(draft.Editor.IsDirty); Assert.Null((await f.Workspace.Sessions.OpenAsync(id)).Session!.TemplateDraft);
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_AutosaveStoresTheLastCommittedStateDuringAnUnfinishedGesture()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        await using var draft = WMNativeTemplateDraftSession.Create(f.Workspace, DraftDocument());
        draft.Editor.Mutate("已提交名称", () => draft.Editor.Draft.Name = "已提交");
        draft.Editor.BeginTransaction("未提交手势"); draft.Editor.Draft.Name = "不得保存的中间态"; await draft.FlushAsync();
        var manifest = Assert.Single(await f.Workspace.Sessions.ListRecentAsync());
        Assert.Equal("已提交", WMTemplateEditorState.Restore(draft.Document, manifest.TemplateDraft!.EditorState).Draft.Name);
        draft.Editor.CancelTransaction();
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_BrokenHistoryRequiresAChoiceAndCanReopenTheSavedTemplateWithoutSilentLoss()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, original) = await LegacyTemplateDraftAsync(f, broken: true); var shell = f.View.Shell!;
        var opening = f.View.OpenWorkspaceAsync(id); await Until(() => shell.Dialogs.Count == 1); Click(shell.Dialogs, "取消"); await opening;
        Assert.IsType<MobileCreateControls>(shell.CurrentPage); Assert.Equal("{broken", (await f.Workspace.Sessions.OpenAsync(id)).Session!.TemplateDraft!.EditorState.History[0].Json);
        opening = f.View.OpenWorkspaceAsync(id); await Until(() => shell.Dialogs.Count == 1); Click(shell.Dialogs, "打开已保存模板"); await opening;
        var page = Assert.IsType<MobileTemplateDesignerPage>(shell.CurrentPage); Assert.Equal(original.Name, page.Editor.Draft.Name); Assert.False(page.IsDirty);
        Assert.Null((await f.Workspace.Sessions.OpenAsync(id)).Session!.TemplateDraft);
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_CancelingBrokenDraftRecoveryClosesOnlyItsDialogAndPreservesTheManifest()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, _) = await LegacyTemplateDraftAsync(f, broken: true); using var cancel = new CancellationTokenSource();
        var opening = f.View.OpenWorkspaceAsync(id, cancel.Token); await Until(() => f.View.Shell!.Dialogs.Count == 1); cancel.Cancel(); await opening;
        Assert.Equal(0, f.View.Shell!.Dialogs.Count); Assert.IsType<MobileCreateControls>(f.View.Shell.CurrentPage);
        Assert.NotNull((await f.Workspace.Sessions.OpenAsync(id)).Session!.TemplateDraft);
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_MissingLibraryConfigCanRecoverTheOwnedOriginalAndSaveItAgain()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, original) = await LegacyTemplateDraftAsync(f); File.Delete(f.Templates.ConfigPath(original.ID));
        await f.View.OpenWorkspaceAsync(id); var page = Assert.IsType<MobileTemplateDesignerPage>(f.View.Shell!.CurrentPage);
        Assert.Equal("未保存的草稿", page.Editor.Draft.Name); Assert.True(await page.SaveAsync());
        Assert.Equal("未保存的草稿", (await WMTemplateDocument.LoadAsync(f.Templates.ConfigPath(original.ID))).Name);
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_TemplateLookupDoesNotLoseTheDraftBehindTwentyNewerPhotoSessions()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, original) = await LegacyTemplateDraftAsync(f);
        Directory.SetLastWriteTimeUtc(f.Workspace.Sessions.GetSessionDirectory(id), DateTime.UtcNow.AddHours(-1));
        for (var i = 0; i < 21; i++) await f.Workspace.Sessions.CreateEmptyAsync();
        Assert.DoesNotContain(await f.Workspace.Sessions.ListRecentAsync(20), item => item.Id == id);
        Assert.Equal(id, (await f.Workspace.Sessions.FindTemplateDesignAsync(original.ID))!.Id);
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_PrimaryImageAndExifStayWithTheirUndoSnapshotsAcrossReopening()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var source = Path.Combine(f.Root, "source.png"); var replacement = Path.Combine(f.Root, "replacement.png");
        await File.WriteAllBytesAsync(source, Png()); await File.WriteAllBytesAsync(replacement, Png());
        var document = DraftDocument(); document.Path = source; document.ImageProperties.Show = true; WMPosterAssetSlots.SetPrimaryEnabled(document, true);
        await f.Templates.Store.SaveAsync(document, f.Templates.TemplatesRoot); var original = await WMTemplateDocument.LoadAsync(f.Templates.ConfigPath(document.ID));
        var editor = WMTemplateEditorState.Create(original);
        editor.Mutate("主图与 EXIF", () => { editor.Draft.Path = replacement; editor.Draft.Exif = new() { [document.ID] = new() { ["Model"] = "草稿相机" } }; });
        Assert.True(editor.TryExportDraftState(out var exported));
        var id = await f.Workspace.Sessions.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.TemplateDesign, [], document.ID));
        Assert.True(await f.Workspace.OpenAsync(id)); await f.Workspace.Controller.SaveTemplateDraftAsync(new(document.ID, Global.CanvasSerialize(original), exported!, DateTime.UtcNow));
        await f.Workspace.Controller.CloseAsync(); await f.View.OpenWorkspaceAsync(id); var page = Assert.IsType<MobileTemplateDesignerPage>(f.View.Shell!.CurrentPage);
        await page.WaitForRenderAsync(); Assert.Equal(replacement, page.Editor.Draft.Path); Assert.Equal("草稿相机", page.Editor.Draft.Exif[document.ID]["Model"]);
        page.Undo(); await page.WaitForRenderAsync(); Assert.Equal(original.Path, page.Editor.Draft.Path);
        page.Redo(); await page.WaitForRenderAsync(); Assert.Equal(replacement, page.Editor.Draft.Path); Assert.Equal("草稿相机", page.Editor.Draft.Exif[document.ID]["Model"]);
        var settled = page.Metrics; await page.FlushDraftAsync(); Assert.Equal(settled, page.Metrics);
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_DisposalWaitsForTheActualTemplateSaveBeforeReleasingItsWorkspace()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, _) = await LegacyTemplateDraftAsync(f); Assert.True(await f.Workspace.OpenAsync(id));
        await using var draft = await WMNativeTemplateDraftSession.OpenAsync(f.Workspace, f.Templates);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var save = draft.SaveAsync(async () => { await release.Task; await f.Templates.Store.SaveAsync(draft.Editor.Draft, f.Templates.TemplatesRoot); });
        var closing = draft.DisposeAsync().AsTask(); Assert.False(closing.IsCompleted); Assert.True(f.Workspace.Controller.IsSessionOpen(id));
        release.SetResult(); await save; await closing;
        Assert.False(f.Workspace.Controller.IsSessionOpen(id)); Assert.Null((await f.Workspace.Sessions.OpenAsync(id)).Session!.TemplateDraft);
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_AHistoryFromAnotherTemplateCannotSilentlyBecomeTheCurrentLibraryDocument()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, original) = await LegacyTemplateDraftAsync(f); Assert.True(await f.Workspace.OpenAsync(id));
        var persisted = f.Workspace.Controller.TemplateDraft!; var foreign = DraftDocument();
        await f.Workspace.Controller.SaveTemplateDraftAsync(persisted with { EditorState = persisted.EditorState with { History = [persisted.EditorState.History[0] with { Json = Global.CanvasSerialize(foreign) }] } });
        await Assert.ThrowsAsync<InvalidDataException>(() => WMNativeTemplateDraftSession.OpenAsync(f.Workspace, f.Templates));
        Assert.NotNull((await f.Workspace.Sessions.OpenAsync(id)).Session!.TemplateDraft);
        Assert.Equal(original.ID, (await WMTemplateDocument.LoadAsync(f.Templates.ConfigPath(original.ID))).ID);
        Assert.False(File.Exists(f.Templates.ConfigPath(foreign.ID)));
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_AutosaveFailureReportsOnceAndFlushRetriesTheSameLatestStableState()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, _) = await LegacyTemplateDraftAsync(f); Assert.True(await f.Workspace.OpenAsync(id));
        await using var draft = await WMNativeTemplateDraftSession.OpenAsync(f.Workspace, f.Templates);
        var path = Path.Combine(f.Workspace.Sessions.GetSessionDirectory(id), "manifest.json"); var bytes = await File.ReadAllBytesAsync(path);
        File.Delete(path); Directory.CreateDirectory(path); var reported = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously); var reports = 0;
        draft.Failed += message => { reports++; reported.TrySetResult(message); };
        draft.Editor.Mutate("名称", () => draft.Editor.Draft.Name = "写入重试保留");
        Assert.Contains("草稿保存失败", await reported.Task.WaitAsync(TimeSpan.FromSeconds(10))); Assert.Equal(1, reports);
        Directory.Delete(path); await File.WriteAllBytesAsync(path, bytes); await draft.FlushAsync();
        var manifest = (await f.Workspace.Sessions.OpenAsync(id)).Session!;
        Assert.Equal("写入重试保留", WMTemplateEditorState.Restore(draft.Document, manifest.TemplateDraft!.EditorState).Draft.Name); Assert.Equal(1, reports);
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_RuntimePrimaryOnlyEditsPublishDirtyStateAndSavingUpdatesItsBaseline()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        await using var draft = WMNativeTemplateDraftSession.Create(f.Workspace, DraftDocument());
        draft.Editor.Mutate("仅替换主图", () => draft.Editor.Draft.Path = Path.Combine(f.Root, "new-primary.png"));
        Assert.True(draft.IsDirty); await draft.FlushAsync(); Assert.True(f.Workspace.Controller.State.TemplateDesign!.IsDirty);
        await draft.SaveAsync(() => Task.CompletedTask); Assert.False(draft.IsDirty); Assert.False(f.Workspace.Controller.State.TemplateDesign!.IsDirty);
    }

    [AvaloniaFact]
    public async Task MobileTemplateDraft_RestoredSelectionKeepsItsFirstNumericPanelOpenAndCommitsTheValue()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, _) = await LegacyTemplateDraftAsync(f); await f.View.OpenWorkspaceAsync(id);
        var page = Assert.IsType<MobileTemplateDesignerPage>(f.View.Shell!.CurrentPage);
        Assert.True(await page.OpenToolAsync("position")); f.Window.UpdateLayout();
        var field = page.GetVisualDescendants().OfType<MobileNumericField>().Single(item => item.Label == "上 %");
        field.Trigger.Focus(); field.RaiseEvent(new KeyEventArgs { RoutedEvent = global::Avalonia.Input.InputElement.KeyDownEvent, Key = Key.Up });
        field.RaiseEvent(new KeyEventArgs { RoutedEvent = global::Avalonia.Input.InputElement.KeyUpEvent, Key = Key.Up });
        Assert.Equal(WMPosterMobilePanel.Properties, page.Panel); Assert.Equal("position", page.ActiveToolId);
        Assert.Equal(50.1, WMControlTree.Find(page.Editor.Draft, "LINE")!.Style.Top!.Value, 6);
        await page.FlushDraftAsync(); var persisted = (await f.Workspace.Sessions.OpenAsync(id)).Session!.TemplateDraft!;
        Assert.Equal(50.1, WMControlTree.Find(WMTemplateEditorState.Restore(DraftDocument(), persisted.EditorState).Draft, "LINE")!.Style.Top!.Value, 6);
    }
}
