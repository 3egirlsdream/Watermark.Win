using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileTemplateTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-mobile-template-" + Guid.NewGuid().ToString("N"));
    [AvaloniaFact]
    public async Task EqualBorders_UseOriginalSharedCropAndReuseAppliedPreviewAndExport()
    {
        await using var library = await LibraryAsync(); await using var host = await HostAsync();
        var haptic = new Haptic(); using var category = new MobileTemplateCategory(host, library, new Assets(), haptic);
        var window = Show(category, 320, 700);
        try
        {
            Assert.True(await category.SelectTemplateAsync(library.Library.Templates[0].ID));
            category.SelectTool(WMMobileEditorTool.TemplateCanvasInsets);
            var editor = category.AppliedTemplateSession.Editor!;
            category.Settings.Mutate("不等边距", c => c.BorderThickness = new WMThickness(30, 10, 40, 20));
            await category.AppliedTemplateSession.WaitForPreviewAsync(); window.UpdateLayout();
            var field = Assert.Single(category.GetVisualDescendants().OfType<CanvasBorderWidthField>());
            Assert.True(field.IsEffectivelyVisible);
            var inputs = field.GetVisualDescendants().OfType<CheckBox>().ToArray();
            Assert.Equal(4, inputs.Length); var feedback = haptic.Calls;
            foreach (var input in inputs)
            {
                Assert.True(input.IsEffectivelyVisible); Assert.True(input.Bounds.Height >= 40);
                var point = input.TranslatePoint(new Point(), field)!.Value;
                Assert.InRange(point.X, 0, field.Bounds.Width - input.Bounds.Width);
                var stages = host.Metrics.Snapshot(); var history = editor.HistoryCount;
                input.IsChecked = true;
                await category.AppliedTemplateSession.WaitForPreviewAsync();
                AssertStages(stages, host.Metrics.Snapshot(), 1);
                Assert.Equal(history + 1, editor.HistoryCount); Assert.False(editor.IsTransactionActive);
            }
            Assert.True(editor.Draft.BorderSameWidth.AllTrue); Assert.Equal(feedback + 4, haptic.Calls);
            var preview = Bytes(host);
            Assert.True(editor.Undo()); category.Settings.Present(); await category.AppliedTemplateSession.WaitForPreviewAsync();
            Assert.False(editor.Draft.BorderSameWidth.Right); Assert.False(inputs[3].IsChecked);
            Assert.True(editor.Redo()); category.Settings.Present(); await category.AppliedTemplateSession.WaitForPreviewAsync();
            Assert.True(inputs[3].IsChecked); Assert.Equal(preview, Bytes(host)); Assert.Equal(feedback + 4, haptic.Calls);
            var ready = host.Metrics.Snapshot(); Assert.True(await category.ApplyAsync());
            AssertStages(ready, host.Metrics.Snapshot(), 0); Assert.Equal(preview, Bytes(host));
            Assert.True(Global.ReadConfig(host.Controller.State.TemplateEdit!.CanvasJson!).BorderSameWidth.AllTrue);
            var request = new WMExportRequest([host.Controller.State.CurrentMediaId!], WMExportFormat.Png16, null, 100, WMExportDestinationKind.SystemPicker)
            { DestinationDirectory = Path.Combine(root, "exports") };
            var result = await host.Controller.ExportAsync(request); Assert.True(result.IsSuccess, host.Controller.State.ErrorMessage);
            using var bitmap = SKBitmap.Decode(Assert.Single(result.Items).DestinationHandle!);
            Assert.Equal(136, bitmap.Width); Assert.Equal(96, bitmap.Height); Assert.Equal(SKColors.Red, bitmap.GetPixel(68, 48));
            var exported = host.Metrics.Snapshot(); Assert.True((await host.Controller.ExportAsync(request)).IsSuccess);
            AssertStages(exported, host.Metrics.Snapshot(), 0);
        }
        finally { window.Close(); category.Dispose(); await category.PendingDisposal; }
    }

    [AvaloniaTheory]
    [InlineData(320, 700, false)]
    [InlineData(932, 430, false)]
    [InlineData(1000, 900, true)]
    public async Task TemplateTools_MatchOriginalCardsSpacesAndConditionalCanvasSettings(int width, int height, bool sidebar)
    {
        await using var library = await LibraryAsync(); await using var host = await HostAsync(); using var category = new MobileTemplateCategory(host, library, new Assets()); category.SetLayout(sidebar); var window = Show(category, width, height);
        try
        {
            category.SetLayout(sidebar); window.UpdateLayout(); Assert.Equal(6, category.Tools.Count); Assert.Equal(WMMobileEditorSpace.Medium, category.Presentation.Space);
            var card = Button(category, "预览模板 原始模板"); Assert.Equal(width > height && !sidebar ? 74 : 86, card.Bounds.Width); Assert.Equal(HorizontalAlignment.Center, card.HorizontalContentAlignment);
            Assert.True(await category.SelectTemplateAsync(library.Library.Templates[0].ID)); category.SelectTool(WMMobileEditorTool.TemplateCanvas); window.UpdateLayout();
            Assert.NotEmpty(category.GetVisualDescendants().OfType<PhosphorIcon>()); Assert.Contains(category.GetVisualDescendants().OfType<InspectorColorField>(), field => field.IsEffectivelyVisible);
            category.SelectTool(WMMobileEditorTool.TemplateCanvasSize); window.UpdateLayout(); Assert.Equal(WMMobileEditorSpace.Small, category.Presentation.Space); Assert.Contains(category.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "最终尺寸由每张主图决定，并保留现有图片边距扩展。");
            category.SelectTool(WMMobileEditorTool.TemplateCanvasFrame); Assert.Equal(WMMobileEditorSpace.Large, category.Presentation.Space); Assert.Empty(window.OwnedWindows);
        }
        finally { window.Close(); category.Dispose(); await category.PendingDisposal; }
    }
    [AvaloniaFact]
    public async Task InsetsFitOriginalMediumPanelAndColorPopupUsesTheSingleViewOverlay()
    {
        await using var library = await LibraryAsync(); await using var host = await HostAsync(); using var shell = new MobileShell(_ => new Border()); using var cache = new MobileWorkspaceThumbnailCache(host); using var dock = Dock(host, library, cache, new Assets()); using var page = new MobileWorkspacePage(host, shell, dock, thumbnailCache: cache); shell.Push(page); var window = Show(shell,390,870);
        try
        {
            page.ApplySafeArea(new Thickness(0,24,0,20)); var category = (MobileTemplateCategory)dock.CurrentCategory; await category.SelectTemplateAsync(library.Library.Templates[0].ID); category.SelectTool(WMMobileEditorTool.TemplateCanvasInsets); window.UpdateLayout();
            var railTop = Button(dock,"边距工具").TranslatePoint(new Point(),window)!.Value.Y;
            foreach (var field in category.GetVisualDescendants().OfType<MobileNumericField>()) Assert.True(field.Trigger.TranslatePoint(new Point(0,field.Trigger.Bounds.Height),window)!.Value.Y <= railTop);
            category.SelectTool(WMMobileEditorTool.TemplateCanvas); window.UpdateLayout(); var color = Assert.Single(category.GetVisualDescendants().OfType<InspectorColorField>()); color.Swatch.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent)); window.UpdateLayout(); Assert.True(color.IsPaletteOpen);
            var popup = Assert.Single(color.GetLogicalChildren().OfType<global::Avalonia.Controls.Primitives.Popup>()); Assert.True(popup.IsUsingOverlayLayer); Assert.Empty(window.OwnedWindows);
            window.Width=932; window.Height=430; await Task.Delay(20); window.UpdateLayout(); Assert.True(color.IsPaletteOpen, "Landscape palette closed"); Assert.True(popup.Child!.Bounds.Width <= 932, $"Landscape width {popup.Child.Bounds.Width}"); Assert.True(popup.Child.Bounds.Height <= 430, $"Landscape height {popup.Child.Bounds.Height}");
            window.Width=320; window.Height=700; await Task.Delay(20); window.UpdateLayout(); Assert.True(color.IsPaletteOpen, "Portrait palette closed"); Assert.True(popup.Child.Bounds.Width <= 320, $"Portrait width {popup.Child.Bounds.Width}, view {color.Palette.GetVisualAncestors().OfType<Viewbox>().Single().Width}, client {window.ClientSize}, field {color.Bounds.Width}"); Assert.True(popup.Child.Bounds.Height <= 700, $"Portrait height {popup.Child.Bounds.Height}");
            Assert.True(page.TryHandleBack()); Assert.False(color.IsPaletteOpen);
            window.Width=1000; window.Height=900; await Task.Delay(20); window.UpdateLayout();
            foreach (var input in category.GetVisualDescendants().OfType<TextBox>())
                Assert.True(input.TranslatePoint(new Point(input.Bounds.Width,0),window)!.Value.X <= window.ClientSize.Width-14,
                    $"{AutomationProperties.GetName(input)} right={input.TranslatePoint(new Point(input.Bounds.Width,0),window)} client={window.ClientSize} ancestors=" + string.Join(";", input.GetVisualAncestors().OfType<Control>().Select(control => control.GetType().Name+":"+control.Bounds+" desired "+control.DesiredSize)));
            Assert.All(category.GetVisualDescendants().OfType<ToggleSwitch>(), toggle => { Assert.Null(toggle.OnContent); Assert.Null(toggle.OffContent); });
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ImmediateApply_PersistsLatestCanvasAndGroupedNumericUndoWithoutWritingTemplateLibrary()
    {
        await using var library = await LibraryAsync(); await using var host = await HostAsync(); using var shell = new MobileShell(_ => new Border()); using var cache = new MobileWorkspaceThumbnailCache(host); var haptic = new Haptic();
        using var dock = Dock(host, library, cache, new Assets(), haptic); using var page = new MobileWorkspacePage(host, shell, dock, haptic, thumbnailCache: cache); shell.Push(page); var window = Show(shell);
        try
        {
            var category = Assert.IsType<MobileTemplateCategory>(dock.CurrentCategory); var template = library.Library.Templates[0]; var original = await File.ReadAllTextAsync(template.Path);
            Assert.True(await category.SelectTemplateAsync(template.ID)); category.SelectTool(WMMobileEditorTool.TemplateCanvasInsets); window.UpdateLayout();
            var editor = category.AppliedTemplateSession.Editor!; var before = host.Controller.State.HistoryCursor; var field = Number(category, "下"); var feedback = haptic.Calls;
            field.OpenPicker(); Assert.True(page.TryHandleBack()); Assert.False(field.IsPickerOpen); Assert.True(host.Controller.State.HasTransientEdits);
            KeyStep(field, Key.Up); Assert.Equal(1, editor.Draft.BorderThickness.Bottom); Assert.Equal(feedback + 1, haptic.Calls); Assert.True(editor.CanUndo); Assert.False(editor.IsTransactionActive);
            Assert.True(await page.UndoAsync()); Assert.Equal(0, editor.Draft.BorderThickness.Bottom); Assert.True(await page.RedoAsync()); Assert.Equal(1, editor.Draft.BorderThickness.Bottom);
            // Apply before the 100ms editor preview debounce has fired.
            category.Settings.Mutate("最后输入", c => c.BorderThickness.Bottom = 10); Assert.True(await page.ApplyCurrentEditAsync());
            Assert.Equal(before + 1, host.Controller.State.HistoryCursor); Assert.Equal(10, Global.ReadConfig(host.Controller.State.TemplateEdit!.CanvasJson!).BorderThickness.Bottom); Assert.False(host.Controller.State.HasTransientEdits);
            Assert.Equal(original, await File.ReadAllTextAsync(template.Path)); await category.AppliedTemplateSession.WaitForPreviewAsync();
            Assert.True(await page.UndoAsync()); Assert.Null(host.Controller.State.TemplateId); Assert.True(await page.RedoAsync()); Assert.Equal(10, Global.ReadConfig(host.Controller.State.TemplateEdit!.CanvasJson!).BorderThickness.Bottom);
            Assert.True(await category.SelectTemplateAsync(null)); Assert.True(await page.ApplyCurrentEditAsync()); Assert.Null(host.Controller.State.TemplateId);
        }
        finally { window.Close(); }
    }
    [AvaloniaFact]
    public async Task CommittedTemplate_RemainsEditableAndPendingLocalDraftProtectsNavigationAndCancel()
    {
        await using var library = await LibraryAsync(); await using var host = await HostAsync(); using var shell = new MobileShell(_ => new Border()); using var cache = new MobileWorkspaceThumbnailCache(host); using var dock = Dock(host, library, cache, new Assets()); using var page = new MobileWorkspacePage(host, shell, dock, thumbnailCache: cache); shell.Push(page); var window = Show(shell);
        try
        {
            var category = (MobileTemplateCategory)dock.CurrentCategory; await category.SelectTemplateAsync(library.Library.Templates[0].ID); await page.ApplyCurrentEditAsync();
            category.Present(host.Controller.State); Assert.NotNull(category.AppliedTemplateSession.Editor); Assert.False(host.Controller.State.HasTransientEdits); var history = host.Controller.State.HistoryCursor;
            category.Settings.Mutate("还没预览的值", c => c.BorderThickness.Top = 20); Assert.True(category.AppliedTemplateSession.HasEdits); Assert.False(await dock.SwitchModeAsync(WMWorkspaceMode.ColorGrade)); Assert.False(await page.OpenExportAsync());
            Assert.True(await page.UndoAsync()); Assert.True(await page.RedoAsync()); Assert.True(await page.CancelCurrentEditAsync()); await category.AppliedTemplateSession.WaitForPreviewAsync();
            Assert.Equal(history, host.Controller.State.HistoryCursor); Assert.Equal(0, Global.ReadConfig(host.Controller.State.TemplateEdit!.CanvasJson!).BorderThickness.Top); Assert.True(await dock.SwitchModeAsync(WMWorkspaceMode.ColorGrade));
        }
        finally { window.Close(); }
    }
    [AvaloniaFact]
    public async Task CanvasOptionsAndFields_PersistFixedSizingPrimaryFitFrameAndImageEffects()
    {
        await using var library = await LibraryAsync(); await using var host = await HostAsync(); using var category = new MobileTemplateCategory(host, library, new Assets()); category.SetLayout(true); var window = Show(new ScrollViewer { Content = category });
        try
        {
            await category.SelectTemplateAsync(library.Library.Templates[0].ID); category.Present(host.Controller.State); Click(category, "尺寸策略 固定画布"); Click(category, "主图填充 包含");
            var editor = category.AppliedTemplateSession.Editor!; Assert.Equal(WMCanvasSizingMode.Fixed, editor.Draft.CanvasSizing.Mode); Assert.Equal(WMPosterAssetFit.Contain, WMPosterAssetSlots.FindPrimary(editor.Draft)!.Fit);
            KeyStep(Number(category, "裁切比例（0 为自由）"), Key.Up); KeyStep(Number(category, "微调旋转"), Key.Up);
            Assert.NotNull(WMPosterAssetSlots.FindPrimary(editor.Draft)!.Crop.Settings); Assert.Equal(0, WMPosterAssetSlots.FindPrimary(editor.Draft)!.Crop.AspectRatio); Assert.Equal(0, WMPosterAssetSlots.FindPrimary(editor.Draft)!.Crop.RotationDegrees);
            var ratio = Text(category, "画布比例"); ratio.Text = "3:2"; ratio.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter }); Assert.Equal(6000, editor.Draft.CanvasSizing.ReferenceWidth); Assert.Equal(4000, editor.Draft.CanvasSizing.ReferenceHeight);
            ratio.Text = "invalid"; ratio.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter }); Assert.NotNull(category.Settings.ValidationMessage); Assert.Equal(6000, editor.Draft.CanvasSizing.ReferenceWidth);
            Toggle(category, "启用外框", true); Toggle(category, "外框圆角", true); Toggle(category, "外框阴影", true); Toggle(category, "外框背景模糊", true); Toggle(category, "图片圆角", true); Toggle(category, "图片阴影", true); Toggle(category, "图片背景模糊", true);
            KeyStep(Number(category, "外框圆角半径"), Key.Up); KeyStep(Number(category, "图片模糊强度"), Key.Up); Assert.True(editor.Draft.FrameProperties.EnableRadius); Assert.True(editor.Draft.ImageProperties.EnableShadow);
            var background = category.GetVisualDescendants().OfType<InspectorColorField>().Single(field => AutomationProperties.GetName(field.Hex) == "背景颜色"); background.Hex.Text = "#20406080"; background.Hex.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter }); Assert.Equal("#20406080", editor.Draft.BackgroundColor); Assert.Equal(VerticalAlignment.Center, background.Hex.VerticalContentAlignment); Assert.Equal(TextAlignment.Center, background.Hex.TextAlignment);
            Toggle(category, "启用主图", false); Assert.False(editor.Draft.HasPrimaryImage); Click(category, "尺寸策略 跟随主图"); Assert.True(editor.Draft.HasPrimaryImage);
            category.Present(host.Controller.State); Assert.False(category.GetVisualDescendants().OfType<ToggleSwitch>().Single(control => AutomationProperties.GetName(control) == "启用主图").IsEnabled);
        }
        finally { window.Close(); category.Dispose(); await category.PendingDisposal; }
    }
    [AvaloniaFact]
    public async Task NumericDraftPreviewApplyAndPng16Export_ReuseCanonicalPixelsAndCache()
    {
        await using var library = await LibraryAsync(); await using var host = await HostAsync(); using var category = new MobileTemplateCategory(host, library, new Assets()); await category.SelectTemplateAsync(library.Library.Templates[0].ID);
        var initial = host.Metrics.Snapshot(); for (var i = 0; i < 40; i++) category.Settings.Mutate("连续边距", c => c.BorderThickness.Bottom = 1 + i);
        await category.AppliedTemplateSession.WaitForPreviewAsync(); AssertStages(initial, host.Metrics.Snapshot(), 1); var preview = Bytes(host); var before = host.Metrics.Snapshot(); Assert.True(await category.ApplyAsync()); AssertStages(before, host.Metrics.Snapshot(), 0); Assert.Equal(preview, Bytes(host));
        var request = new WMExportRequest([host.Controller.State.CurrentMediaId!], WMExportFormat.Png16, null, 100, WMExportDestinationKind.SystemPicker) { DestinationDirectory = Path.Combine(root, "exports") };
        var result = await host.Controller.ExportAsync(request); Assert.True(result.IsSuccess, host.Controller.State.ErrorMessage); var output = Assert.Single(result.Items).DestinationHandle!; var data = await File.ReadAllBytesAsync(output); Assert.Equal(16, data[24]); using var bitmap = SKBitmap.Decode(output); Assert.Equal(120, bitmap.Width); Assert.Equal(112, bitmap.Height); Assert.Equal(SKColors.Red, bitmap.GetPixel(60, 40));
        var exported = host.Metrics.Snapshot(); Assert.True((await host.Controller.ExportAsync(request)).IsSuccess); AssertStages(exported, host.Metrics.Snapshot(), 0); category.Dispose(); await category.PendingDisposal;
    }
    [AvaloniaTheory]
    [InlineData("deactivate")]
    [InlineData("dispose")]
    [InlineData("session")]
    public async Task DefaultImageImport_LateAssetCannotMutateAnInactiveEditor(string action)
    {
        await using var library = await LibraryAsync(); await using var host = await HostAsync(); var assets = new Assets { Pending = new(TaskCreationOptions.RunContinuationsAsynchronously) }; using var category = new MobileTemplateCategory(host, library, assets); await category.SelectTemplateAsync(library.Library.Templates[0].ID); var editor = category.AppliedTemplateSession.Editor!; var path = editor.Draft.Path;
        var importing = category.ChoosePrimaryAsync(); Assert.True(category.IsBusy); if (action == "deactivate") category.Deactivate(); if (action == "dispose") category.Dispose(); if (action == "session") await host.CreateAsync();
        assets.Pending.SetResult([new("asset", WMPosterAssetSource.Device, "image/png", "new.png", Photo("new.png", SKColors.Blue), "", 1)]); Assert.False(await importing); Assert.Equal(path, editor.Draft.Path); Assert.Equal(0, assets.Remembered); category.Dispose(); await category.PendingDisposal;
    }
    [AvaloniaFact]
    public async Task DefaultImage_UsesCanonicalAssetLibraryAndCanClearThenUndo()
    {
        await using var library = await LibraryAsync(); await using var host = await HostAsync(); var assets = new Assets { Items = [new("asset", WMPosterAssetSource.Device, "image/png", "new.png", Photo("new.png", SKColors.Blue), "", 1)] }; using var category = new MobileTemplateCategory(host, library, assets); var window = Show(category);
        try
        {
            await category.SelectTemplateAsync(library.Library.Templates[0].ID); Assert.True(await category.ChoosePrimaryAsync()); var editor = category.AppliedTemplateSession.Editor!; Assert.Equal(assets.Items[0].ResourcePath, editor.Draft.Path); Assert.Equal("default", WMPosterAssetSlots.FindPrimary(editor.Draft)!.DefaultAssetId); Assert.Equal(1, assets.Remembered);
            category.SelectTool(WMMobileEditorTool.TemplateCanvas); window.UpdateLayout(); Click(category, "清除默认主图"); Assert.Equal("", editor.Draft.Path); Assert.Null(WMPosterAssetSlots.FindPrimary(editor.Draft)!.DefaultAssetId); editor.Undo(); Assert.Equal(assets.Items[0].ResourcePath, editor.Draft.Path);
        }
        finally { window.Close(); category.Dispose(); await category.PendingDisposal; }
    }
    [AvaloniaFact]
    public async Task Sidebar_NoneTemplateCanBeAppliedWithoutAnEditor()
    {
        await using var library = await LibraryAsync(); await using var host = await HostAsync(); using var category = new MobileTemplateCategory(host, library, new Assets()); category.SetLayout(true); var window = Show(new ScrollViewer { Content = category }, 360, 800);
        try { await category.SelectTemplateAsync(library.Library.Templates[0].ID); Assert.True(await category.ApplyAsync()); await category.SelectTemplateAsync(null); category.Present(host.Controller.State); Assert.Null(category.AppliedTemplateSession.Editor); Assert.True(Button(category, "应用模板设置").IsEffectivelyVisible); Assert.True(await category.ApplyAsync()); Assert.Null(host.Controller.State.TemplateId); }
        finally { window.Close(); category.Dispose(); await category.PendingDisposal; }
    }
    [AvaloniaTheory]
    [InlineData(WMApplyScope.Current)]
    [InlineData(WMApplyScope.Selected)]
    public async Task DefaultPrimaryReplacement_ImmediateApplyReopenUndoClearAndExportKeepOwnedResources(WMApplyScope scope)
    {
        await using var library = await LibraryAsync(); await using var host = await HostAsync();
        await host.Controller.ImportMediaAsync([Source(Photo("second-target.png", SKColors.Green))]);
        await host.Controller.SelectMediaAsync(host.Controller.State.Media.Single(item => item.DisplayName == "second-target.png").Id);
        var imported = Photo("picked-primary.png", SKColors.Blue);
        var assets = new Assets { Items = [new("asset", WMPosterAssetSource.Device, "image/png", "picked.png", imported, "", 1)] };
        var sessionId = host.Controller.State.SessionId!;
        string originalSnapshot, blueSnapshot;
        using (var category = new MobileTemplateCategory(host, library, assets))
        {
            await category.SelectTemplateAsync(library.Library.Templates[0].ID);
            category.Settings.Mutate("已有默认主图", canvas => WMPosterAssetSlots.FindPrimary(canvas)!.DefaultAssetId = "default");
            await category.ApplyAsync();
            originalSnapshot = host.Controller.State.TemplateEdit!.DefaultPrimaryPath!;
            Assert.True(File.Exists(originalSnapshot));
            Assert.Equal(originalSnapshot, category.AppliedTemplateSession.Editor!.Draft.Path);
            var json = host.Controller.State.TemplateEdit.CanvasJson;
            Assert.True(await category.ChoosePrimaryAsync());
            Assert.Equal(json, Global.CanvasSerialize(category.AppliedTemplateSession.Editor!.Draft));
            Assert.False(category.AppliedTemplateSession.Editor.IsDirty); // Existing runtime-only editor contract.
            Assert.True(category.AppliedTemplateSession.HasEdits);
            Assert.True(await category.SetScopeAsync(scope) || scope == WMApplyScope.Current);
            var before = host.Metrics.Snapshot();
            Assert.True(await category.ApplyAsync()); // Before the 100ms preview task can publish.
            AssertStages(before, host.Metrics.Snapshot(), 0);
            blueSnapshot = host.Controller.State.TemplateEdit!.DefaultPrimaryPath!;
            Assert.NotEqual(imported, blueSnapshot);
            Assert.StartsWith(Path.Combine(root, "sessions", sessionId, "snapshots"), blueSnapshot);
            Assert.Equal(await File.ReadAllBytesAsync(imported), await File.ReadAllBytesAsync(blueSnapshot));
            Assert.Equal(blueSnapshot, category.AppliedTemplateSession.Editor!.Draft.Path);
            var session = (await host.Sessions.OpenAsync(sessionId)).Session!;
            var selection = System.Text.Json.JsonSerializer.Deserialize<WMWorkspaceTemplateSelection>(session.Transactions[^1].EffectiveOperations.Single().ParametersJson)!;
            Assert.StartsWith("snapshots/templates/", selection.DefaultPrimaryResource);
            Assert.DoesNotContain('\\', selection.DefaultPrimaryResource!);
            var editor = category.AppliedTemplateSession.Editor!;
            var settled = host.Metrics.Snapshot();
            category.Settings.Mutate("仅改运行时资源", canvas => canvas.Path = originalSnapshot);
            await category.AppliedTemplateSession.WaitForPreviewAsync(); category.Present(host.Controller.State);
            Assert.Same(editor, category.AppliedTemplateSession.Editor);
            Assert.Equal(originalSnapshot, host.Controller.State.TemplateEdit!.DefaultPrimaryPath);
            editor.Undo(); await category.AppliedTemplateSession.WaitForPreviewAsync(); category.Present(host.Controller.State);
            Assert.Same(editor, category.AppliedTemplateSession.Editor);
            Assert.Equal(blueSnapshot, host.Controller.State.TemplateEdit!.DefaultPrimaryPath);
            AssertStages(settled, host.Metrics.Snapshot(), 0);
            await category.AppliedTemplateSession.DiscardAsync();
            category.Dispose(); await category.PendingDisposal;
        }
        File.Delete(imported);
        await host.Controller.CloseAsync(); Assert.True(await host.OpenAsync(sessionId));
        Assert.Equal(blueSnapshot, host.Controller.State.TemplateEdit!.DefaultPrimaryPath);
        await host.Controller.UndoAsync(); Assert.Equal(originalSnapshot, host.Controller.State.TemplateEdit!.DefaultPrimaryPath);
        await host.Controller.RedoAsync(); Assert.Equal(blueSnapshot, host.Controller.State.TemplateEdit!.DefaultPrimaryPath);
        var current = host.Controller.State.CurrentMediaId!;
        if (scope == WMApplyScope.Selected)
        {
            await host.Controller.SelectMediaAsync(host.Controller.State.Media.First(item => item.Id != current).Id);
            Assert.Equal(blueSnapshot, host.Controller.State.TemplateEdit!.DefaultPrimaryPath);
            await host.Controller.SelectMediaAsync(current);
        }
        await host.Controller.RemoveMediaAsync([host.Controller.State.Media.First(item => item.Id != current).Id]);
        Assert.Equal(blueSnapshot, host.Controller.State.TemplateEdit!.DefaultPrimaryPath);
        using (var category = new MobileTemplateCategory(host, library, assets))
        {
            Assert.Equal(blueSnapshot, category.AppliedTemplateSession.Editor!.Draft.Path);
            category.Settings.Mutate("清除默认主图", canvas => { canvas.Path = ""; WMPosterAssetSlots.FindPrimary(canvas)!.DefaultAssetId = null; });
            Assert.True(await category.ApplyAsync());
            category.Dispose(); await category.PendingDisposal;
        }
        await host.Controller.CloseAsync(); Assert.True(await host.OpenAsync(sessionId));
        Assert.Equal("", host.Controller.State.TemplateEdit!.DefaultPrimaryPath);
        await host.Controller.UndoAsync(); Assert.Equal(blueSnapshot, host.Controller.State.TemplateEdit!.DefaultPrimaryPath);
        var request = new WMExportRequest([current], WMExportFormat.Png16, null, 100, WMExportDestinationKind.SystemPicker)
        { DestinationDirectory = Path.Combine(root, "default-primary-exports") };
        var exported = await host.Controller.ExportAsync(request); Assert.True(exported.IsSuccess, host.Controller.State.ErrorMessage);
        var output = Assert.Single(exported.Items).DestinationHandle!;
        using var bitmap = SKBitmap.Decode(output);
        Assert.Equal(120, bitmap.Width); Assert.Equal(80, bitmap.Height);
        Assert.Equal(SKColors.Green, bitmap.GetPixel(60, 40)); // Source photo still owns the primary binding.
        var completed = host.Metrics.Snapshot(); Assert.True((await host.Controller.ExportAsync(request)).IsSuccess);
        AssertStages(completed, host.Metrics.Snapshot(), 0);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FullInstanceEditor_NavigatesFromTheRealDock_AndReturnsWithoutDuplicateRenderingOrBitmapDecode(bool complete)
    {
        await using var library=await LibraryAsync(); await using var host=await HostAsync(); using var shell=new MobileShell(_=>new Border()); using var cache=new MobileWorkspaceThumbnailCache(host);
        using var dock=Dock(host,library,cache,new Assets()); using var workspace=new MobileWorkspacePage(host,shell,dock,thumbnailCache:cache); shell.Push(workspace,handlesBottomSafeArea:true); var window=Show(shell,393,870);
        MobileTemplateDesignerPage? designer=null;
        try
        {
            var category=Assert.IsType<MobileTemplateCategory>(dock.CurrentCategory); var id=library.Library.Templates[0].ID;
            Assert.True(await category.SelectTemplateAsync(id));
            var painted=DateTime.UtcNow.AddSeconds(10); while(workspace.Preview.DisplayedUrl!=host.Controller.State.PreviewUrl && DateTime.UtcNow<painted)await Task.Delay(10); window.UpdateLayout();
            Assert.Equal(host.Controller.State.PreviewUrl,workspace.Preview.DisplayedUrl);
            var config=File.ReadAllBytes(library.ConfigPath(id)); var state=host.Controller.State; var metrics=host.Metrics.Snapshot(); var decoded=workspace.Preview.DecodeCount;
            Click(category,"完整编辑当前图片模板");
            var deadline=DateTime.UtcNow.AddSeconds(10); while(shell.CurrentPage is not MobileTemplateDesignerPage && DateTime.UtcNow<deadline)await Task.Delay(10);
            designer=Assert.IsType<MobileTemplateDesignerPage>(shell.CurrentPage); await designer.WaitForRenderAsync(); window.UpdateLayout();
            Assert.Equal(2,shell.NavigationDepth); Assert.False(workspace.TryHandleBack()); Assert.Empty(window.OwnedWindows);
            Assert.Equal(decoded,workspace.Preview.DecodeCount); AssertStages(metrics,host.Metrics.Snapshot(),0); Assert.Same(state,host.Controller.State);
            designer.Editor.Mutate("实例留白",()=>designer.Editor.Draft.BorderThickness.Bottom=13); await designer.WaitForRenderAsync();
            Assert.Same(state,host.Controller.State); AssertStages(metrics,host.Metrics.Snapshot(),1); var settled=host.Metrics.Snapshot(); var settledDecode=workspace.Preview.DecodeCount;
            if(complete)Assert.True(await designer.SaveAsync());
            else { var leaving=shell.BackAsync(); Click(shell.Dialogs,"放弃更改"); Assert.True(await leaving); }
            await designer.PendingDisposal; await Task.Delay(20); window.UpdateLayout();
            Assert.Same(workspace,shell.CurrentPage); Assert.Equal(1,shell.NavigationDepth); Assert.Equal(config,File.ReadAllBytes(library.ConfigPath(id)));
            Assert.Equal(settledDecode,workspace.Preview.DecodeCount); AssertStages(settled,host.Metrics.Snapshot(),0);
            Assert.Equal(state.History.Count+(complete?1:0),host.Controller.State.History.Count);
            if(complete)
            {
                Assert.False(host.Controller.State.HasTransientEdits); Assert.Equal(13,Global.ReadConfig(host.Controller.State.TemplateEdit!.CanvasJson!).BorderThickness.Bottom);
                var committed=host.Controller.State; var reused=host.Metrics.Snapshot(); var decodedAfterCommit=workspace.Preview.DecodeCount;
                Assert.True(await workspace.OpenTemplateDesignerAsync()); designer=Assert.IsType<MobileTemplateDesignerPage>(shell.CurrentPage); await designer.WaitForRenderAsync();
                Assert.Equal(decodedAfterCommit,workspace.Preview.DecodeCount); AssertStages(reused,host.Metrics.Snapshot(),0); Assert.True(await shell.BackAsync()); await designer.PendingDisposal;
                Assert.Same(committed,host.Controller.State); Assert.Same(workspace,shell.CurrentPage);
            }
            else Assert.Same(state,host.Controller.State);
        }
        finally { designer?.Dispose(); if(designer is not null)await designer.PendingDisposal; window.Close(); }
    }

    private MobileWorkspaceDock Dock(WMNativeWorkspaceHost host, WMNativeTemplateLibraryHost library, MobileWorkspaceThumbnailCache cache, Assets assets, IWMHapticFeedback? haptic = null) => new(host, new Dictionary<WMWorkspaceMode,Func<MobileWorkspaceCategory>>
    { [WMWorkspaceMode.Template] = () => new MobileTemplateCategory(host, library, assets, haptic), [WMWorkspaceMode.ColorGrade] = () => new MobileColorCategory(host, new EmptyPicker(), new MobileOverlayHost()), [WMWorkspaceMode.MultiFrame] = () => new MobileMultiFrameCategory(host, cache), [WMWorkspaceMode.Collage] = () => new MobileCollageCategory(host, cache) }, haptic);
    private async Task<WMNativeTemplateLibraryHost> LibraryAsync()
    {
        var library = new WMNativeTemplateLibraryHost(Path.Combine(root, "library")); var template = new WMCanvas { ID = Guid.NewGuid().ToString("N").ToUpperInvariant(), Name = "原始模板", LayoutSchemaVersion = 2, Path = Photo("default.png", SKColors.Coral), ImageProperties = new() { Show = true }, CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary } }; WMPosterAssetSlots.EnsurePrimary(template);
        await library.Store.SaveAsync(template, library.TemplatesRoot); await library.Library.RefreshChangedAsync(); await library.Library.EnsurePreviewAsync(template.ID); return library;
    }
    private async Task<WMNativeWorkspaceHost> HostAsync()
    { var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions")); await host.CreateAsync(); await host.Controller.ImportMediaAsync([Source(Photo("target.png", SKColors.Red))]); host.Controller.SetApplyScope(WMApplyScope.Current); return host; }
    private string Photo(string name, SKColor color) { Directory.CreateDirectory(root); var path = Path.Combine(root, name); using var bitmap = new SKBitmap(120, 80); bitmap.Erase(color); using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, data.ToArray()); return path; }
    private static IWMPhotoImportSource Source(string path) => new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path)));
    private static Window Show(Control control, int width = 390, int height = 844) { var window = new Window { Content = control, Width = width, Height = height }; window.Show(); window.UpdateLayout(); return window; }
    private static Button Button(Control control, string name) { control.UpdateLayout(); return Assert.Single(control.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name); }
    private static void Click(Control control, string name) => Button(control, name).RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    private static TextBox Text(Control control, string name) => Assert.Single(control.GetVisualDescendants().OfType<TextBox>(), field => AutomationProperties.GetName(field) == name);
    private static MobileNumericField Number(Control control, string label) => Assert.Single(control.GetVisualDescendants().OfType<MobileNumericField>(), field => field.Label == label);
    private static void Toggle(Control control, string name, bool value) => Assert.Single(control.GetVisualDescendants().OfType<ToggleSwitch>(), field => AutomationProperties.GetName(field) == name).IsChecked = value;
    private static void KeyStep(Control control, Key key) { control.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key }); control.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key }); }
    private static byte[] Bytes(WMNativeWorkspaceHost host) { using var stream = host.Surfaces.OpenRead(host.Controller.State.PreviewUrl!); using var memory = new MemoryStream(); stream!.CopyTo(memory); return memory.ToArray(); }
    private static void AssertStages(WMWorkspaceMetricSnapshot before, WMWorkspaceMetricSnapshot after, int count) { foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }) Assert.Equal(count, after.Calls.GetValueOrDefault(stage)-before.Calls.GetValueOrDefault(stage)); }
    private sealed class Assets : IWMPosterAssetLibrary
    { public IReadOnlyList<WMPosterAssetReference> Items = []; public int Remembered; public TaskCompletionSource<IReadOnlyList<WMPosterAssetReference>>? Pending; public Task<IReadOnlyList<WMPosterAssetReference>> ImportFromDeviceAsync(CancellationToken cancellationToken = default) => Pending?.Task ?? Task.FromResult(Items); public Task<IReadOnlyList<WMPosterAssetReference>> ListAsync(WMPosterAssetSource source,string templateId,CancellationToken cancellationToken=default) => Task.FromResult(Items); public Task RememberUseAsync(WMPosterAssetReference asset,CancellationToken cancellationToken=default) { Remembered++; return Task.CompletedTask; } }
    private sealed class EmptyPicker : IWMPhotoPicker { public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken cancellationToken = default, WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker) => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([]); }
    private sealed class Haptic : IWMHapticFeedback { public int Calls; public void Perform() => Calls++; }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
