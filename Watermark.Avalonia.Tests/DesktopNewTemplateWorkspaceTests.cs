using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class DesktopPreviewWorkspaceTests
{
    [AvaloniaFact]
    public async Task RealWorkbench_CurrentPhotoCreatesAndReopensATemplateInTheSamePreviewEditor()
    {
        await using var fixture = await Fixture.Open();
        var window = fixture.Window;
        var host = fixture.Host;
        var mediaId = host.Controller.State.Media.Last().Id;
        var sessionId = host.Controller.State.SessionId!;
        await host.Controller.CloseAsync();
        var session = (await host.Sessions.OpenAsync(sessionId)).Session!;
        WMImageArtifact AddCamera(WMImageArtifact artifact) => artifact with { Exif = new Dictionary<string, string> { ["Make"] = "Actual camera" } };
        WMWorkspaceMedia TagPhoto(WMWorkspaceMedia item) => item.Id == mediaId ? item with { Artifact = AddCamera(item.Artifact) } : item;
        var artifactId = session.Media.Single(item => item.Id == mediaId).Artifact.Id;
        await host.Sessions.SaveAsync(session with
        {
            Revision = session.Revision + 1,
            Media = session.Media.Select(TagPhoto).ToArray(),
            MediaCatalog = session.MediaCatalog.Select(TagPhoto).ToArray(),
            Artifacts = session.Artifacts.Select(artifact => artifact.Id == artifactId ? AddCamera(artifact) : artifact).ToArray()
        });
        await host.OpenAsync(session.Id);
        await host.Controller.SelectMediaAsync(mediaId);
        var photo = host.Controller.State.CurrentMedia!;
        Assert.Equal("Actual camera", photo.Artifact.Exif["Make"]);
        var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
        var originalCount = library.Library.Templates.Count;
        var canvas = Field<TemplateCanvas>(window, "appliedCanvas");
        var preview = Field<DesktopPreviewControls>(window, "previewPane");
        var layers = Field<DesignerLayerTree>(window, "appliedLayers");

        Click(Button(window, "模板设计器"));
        await Until(() => canvas is { CurrentFrame: not null, IsEffectivelyVisible: true, IsHitTestVisible: true }
            && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        Assert.Contains(canvas, preview.GetVisualDescendants());
        Assert.Empty(window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());
        Assert.Equal("Actual camera", Field<WMPreTemplateProxy>(window, "appliedProxy").Exif["Make"]);
        Assert.Equal(originalCount, library.Library.Templates.Count);
        var draft = canvas.Editor!;
        Assert.Equal(WMCanvasSizingMode.FollowPrimary, draft.Draft.CanvasSizing.Mode);
        draft.Mutate("重命名模板", () => draft.Draft.Name = "从当前照片建立");
        Click(Button(window, "组件和图层"));
        await Until(() => layers.IsEffectivelyVisible);
        Click(Button(window, "添加分割线"));
        Assert.Single(draft.Draft.Children.OfType<WMLine>());
        var beforeSave = host.Controller.State;
        var beforeMetrics = host.Metrics.Snapshot();

        Click(Button(window, "保存为模板"));
        await Until(() => library.Library.Templates.Any(item => item.Canvas.Name == "从当前照片建立"));
        await Until(() => !Field<bool>(window, "editingApplied"));
        var entry = Assert.Single(library.Library.Templates, item => item.Canvas.Name == "从当前照片建立");
        Assert.NotEqual(draft.Draft.ID, entry.ID);
        var saved = await WMTemplateDocument.LoadAsync(entry.Path);
        Assert.Equal(await File.ReadAllBytesAsync(photo.Artifact.FilePath), await File.ReadAllBytesAsync(saved.Path));
        Assert.Equal("Actual camera", saved.Exif[saved.ID]["Make"]);
        Assert.Single(saved.Children.OfType<WMLine>());
        Assert.Same(draft, canvas.Editor);
        Assert.Same(beforeSave, host.Controller.State);
        Assert.Equal(beforeMetrics.Calls, host.Metrics.Snapshot().Calls);

        Click(Button(window, "取消预览"));
        await Until(() => !canvas.IsEffectivelyVisible);
        var sidebar = Field<TemplateLibraryControls>(window, "templateSidebar");
        Click(Button(sidebar, "应用模板 从当前照片建立"));
        await Until(() => canvas.IsEffectivelyVisible && canvas.Editor?.Draft.ID == saved.ID && canvas.CurrentFrame is not null);
        Assert.Equal("Actual camera", Field<WMPreTemplateProxy>(window, "appliedProxy").Exif["Make"]);
        Assert.Single(canvas.Editor!.Draft.Children.OfType<WMLine>());

        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    }

    [AvaloniaFact]
    public async Task RealWorkbench_ComponentPaletteHoversAndDropsIntoZoomedCanvasAndContainer()
    {
        await using var fixture = await Fixture.Open();
        var window = fixture.Window;
        var host = fixture.Host;
        var canvas = Field<TemplateCanvas>(window, "appliedCanvas");
        var layers = Field<DesignerLayerTree>(window, "appliedLayers");
        Button(window, "模板设计器").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        await Until(() => canvas is { CurrentFrame: not null, IsEffectivelyVisible: true, IsHitTestVisible: true }
            && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        var editor = canvas.Editor!;
        var palette = Assert.Single(window.GetVisualDescendants().OfType<TemplateComponentPalette>());
        var toggle = ById<Button>(palette, "template-components-toggle");
        window.UpdateLayout();
        Assert.False(palette.IsExpanded);
        Assert.False(layers.IsEffectivelyVisible);
        var before = host.Metrics.Snapshot();

        window.MouseMove(Center(toggle, window));
        await Until(() => palette.IsExpanded && layers.IsEffectivelyVisible);
        window.UpdateLayout();
        var tile = ById<Button>(palette, "template-component-container");
        Assert.Equal("添加容器", AutomationProperties.GetName(tile));
        window.MouseMove(Center(tile, window));
        Assert.True(palette.IsExpanded);
        window.MouseMove(Center(canvas, window));
        await Until(() => !palette.IsExpanded);

        Assert.True(toggle.Focus());
        Press(PhysicalKey.Enter);
        await Until(() => palette.IsExpanded);
        Press(PhysicalKey.Escape);
        await Until(() => !palette.IsExpanded);

        var frame = canvas.CurrentFrame!;
        var viewport = frame.ContentViewport;
        canvas.SetZoom(Math.Min(canvas.Bounds.Width / frame.CanvasWidth, canvas.Bounds.Height / frame.CanvasHeight) * .7);
        var pointOnPaper = new Point(viewport.X + viewport.Width * .32, viewport.Y + viewport.Height * .41);
        var pointOnCanvas = canvas.ViewTransform.Transform(pointOnPaper);
        var count = editor.HistoryCount;
        Drop(typeof(WMContainer), canvas.TranslatePoint(pointOnCanvas, window)!.Value);
        await Until(() => editor.HistoryCount == count + 1);
        var container = Assert.IsType<WMContainer>(Assert.Single(editor.Draft.Children));
        Assert.Equal(WMPosition.Absolute, container.Style.Position);
        Assert.Equal(32, container.Style.Left!.Value, 5);
        Assert.Equal(41, container.Style.Top!.Value, 5);
        Assert.Equal(container.ID, editor.SelectedControlId);

        toggle.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        await Until(() => palette.IsExpanded && layers.IsEffectivelyVisible);
        window.UpdateLayout();
        var row = ById<Border>(layers, $"layer-row-{container.ID}");
        Drop(typeof(WMLine), Center(row, window));
        await Until(() => editor.HistoryCount == count + 2);
        var child = Assert.IsType<WMLine>(Assert.Single(container.Controls));
        Assert.Equal(container.ID, child.PNode!.PID);
        Assert.Equal(0, child.PNode.SEQ);
        Assert.Equal(WMPosition.Static, child.Style.Position);
        Assert.Equal(child.ID, editor.SelectedControlId);
        await Until(() => canvas.CurrentFrame?.Layers.Any(layer => layer.NodeId == child.ID) == true);
        Assert.False(editor.IsTransactionActive);
        Assert.True(editor.Undo());
        Assert.Empty(Assert.IsType<WMContainer>(Assert.Single(editor.Draft.Children)).Controls);
        Assert.Equal(before.Calls, host.Metrics.Snapshot().Calls);

        static T ById<T>(Control owner, string id) where T : Control =>
            Assert.Single(owner.GetVisualDescendants().OfType<T>(), control => AutomationProperties.GetAutomationId(control) == id);

        void Press(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
        }

        void Drop(Type type, Point position)
        {
            var transfer = TemplateComponentDrag.Create(type);
            window.DragDrop(position, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
            window.DragDrop(position, RawDragEventType.Drop, transfer, DragDropEffects.Copy);
        }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_NewTemplateUsesInClientModalAndReturnsWithoutPhotoProcessing()
    {
        await using var fixture=await Fixture.Open(startEmpty: true);var window=fixture.Window;var host=fixture.Host;
        var sidebar=Field<TemplateLibraryControls>(window,"templateSidebar");await Until(()=>sidebar.IsEffectivelyVisible);window.UpdateLayout();var trigger=Button(sidebar,"新建模板");trigger.Focus();var preview=host.Controller.State.PreviewUrl;var history=host.Controller.State.History.ToArray();var metrics=host.Metrics.Snapshot();var library=Field<WMNativeTemplateLibraryHost>(window,"templateLibrary");var libraryMetrics=library.Metrics.Snapshot();
        Click(trigger);await Until(()=>Field<DesktopNewTemplateDialog?>(window,"newTemplateDialog")is{IsOpen:true});var dialog=Field<DesktopNewTemplateDialog>(window,"newTemplateDialog");window.UpdateLayout();
        var background=Field<Control>(window,"applicationContent");Assert.Empty(window.OwnedWindows);Assert.Equal(background.Bounds.Size,dialog.Bounds.Size);Assert.True(background.IsEnabled);Assert.False(background.IsHitTestVisible);
        Button(dialog,"关闭新建模板").Focus();window.KeyPressQwerty(PhysicalKey.Z,RawInputModifiers.Control);window.KeyReleaseQwerty(PhysicalKey.Z,RawInputModifiers.Control);await Task.Delay(30);
        Assert.Equal(preview,host.Controller.State.PreviewUrl);Assert.Equal(history,host.Controller.State.History);Assert.True(dialog.IsOpen);
        // Escape belongs to the popup before it belongs to the dialog.
        var mode=dialog.Form.GetVisualDescendants().OfType<NativeSelect>().Single(s=>AutomationProperties.GetName(s)=="画布策略");mode.IsDropDownOpen=true;window.UpdateLayout();Escape();Assert.False(mode.IsDropDownOpen);Assert.True(dialog.IsOpen);Escape();
        await Until(()=>Field<DesktopNewTemplateDialog?>(window,"newTemplateDialog")is null);window.UpdateLayout();Assert.True(trigger.IsFocused);Assert.True(background.IsHitTestVisible);Assert.Empty(window.OwnedWindows);
        Assert.Equal(metrics.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));Assert.Equal(libraryMetrics.Calls.OrderBy(p=>p.Key),library.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));
        void Click(Control control){var point=Center(control,window);window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);}
        void Escape(){window.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
    }

    [AvaloniaFact]
    public async Task RealWorkbench_NewTemplateCreatesCanonicalV2OpensDesignerAndOwnerCloseDisposesModal()
    {
        await using var fixture=await Fixture.Open(startEmpty: true);var window=fixture.Window;var sidebar=Field<TemplateLibraryControls>(window,"templateSidebar");await Until(()=>sidebar.IsEffectivelyVisible);window.UpdateLayout();
        Click(Button(sidebar,"新建模板"));await Until(()=>Field<DesktopNewTemplateDialog?>(window,"newTemplateDialog")is{IsOpen:true});var dialog=Field<DesktopNewTemplateDialog>(window,"newTemplateDialog");
        dialog.Form.GetVisualDescendants().OfType<TextBox>().Single().Text="桌面弹层创建";var selects=dialog.Form.GetVisualDescendants().OfType<NativeSelect>().ToArray();selects.Single(s=>AutomationProperties.GetName(s)=="画布策略").SelectedIndex=1;selects.Single(s=>AutomationProperties.GetName(s)=="画布比例").SelectedItem="3:4";dialog.Form.GetVisualDescendants().OfType<ToggleSwitch>().Single().IsChecked=false;window.UpdateLayout();
        Click(Button(dialog,"创建并编辑"));await Until(()=>Field<DesktopNewTemplateDialog?>(window,"newTemplateDialog")is null&&window.GetVisualDescendants().OfType<DesktopTemplateDesigner>().Any());var id=await dialog.Result;Assert.NotNull(id);
        var library=Field<WMNativeTemplateLibraryHost>(window,"templateLibrary");var saved=await WMTemplateDocument.LoadAsync(library.ConfigPath(id!));Assert.Equal(WMLayoutMigration.CurrentSchemaVersion,saved.LayoutSchemaVersion);Assert.Equal("桌面弹层创建",saved.Name);Assert.Equal(WMCanvasSizingMode.Fixed,saved.CanvasSizing.Mode);Assert.Equal((4500,6000),(saved.CanvasSizing.ReferenceWidth,saved.CanvasSizing.ReferenceHeight));Assert.False(saved.HasPrimaryImage);Assert.Empty(WMPosterAssetSlots.OrderedPhotoSlots(saved));
        var designer=window.GetVisualDescendants().OfType<DesktopTemplateDesigner>().Single();await designer.RequestCloseAsync();await Until(()=>!designer.IsVisible);await Until(()=>sidebar.IsEffectivelyVisible);window.UpdateLayout();Click(Button(sidebar,"新建模板"));await Until(()=>Field<DesktopNewTemplateDialog?>(window,"newTemplateDialog")is{IsOpen:true});var second=Field<DesktopNewTemplateDialog>(window,"newTemplateDialog");window.Close();await Until(()=>!window.IsVisible);Assert.Null(await second.Result);await second.Form.PendingDisposal;
        void Click(Control control){var point=Center(control,window);window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);}
    }
}
