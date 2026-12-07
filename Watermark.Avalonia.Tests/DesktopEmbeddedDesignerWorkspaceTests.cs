using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
    public async Task RealWorkbench_LibraryTemplateEditsInMainWorkspaceSavesToOriginalPathAndPreservesPhotoPipeline()
    {
        await using var fixture = await Fixture.Open(); var window = fixture.Window; var host = fixture.Host;
        var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
        var document = new WMCanvas { ID = "EMBEDDED-LIBRARY", Name = "工作台内完整编辑", LayoutSchemaVersion = 2,
            BackgroundColor = "#FFFFFFFF", ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 } };
        await library.Store.SaveAsync(document, library.TemplatesRoot); await library.Library.RefreshChangedAsync();
        var page = Field<TemplateLibraryControls>(window, "templatePage");
        await library.Library.EnsurePreviewAsync(document.ID); window.UpdateLayout();
        var before = host.Metrics.Snapshot(); var preview = host.Controller.State.PreviewUrl;
        var pixels = Read(host); var history = host.Controller.State.History.ToArray();
        var bitmapCache = Field<NativePreviewBitmapCache>(window, "previewPixels"); var decodes = bitmapCache.DecodeCount;
        var canvas = Field<TemplateCanvas>(window, "appliedCanvas");
        var inspector = Field<TemplateInspector>(window, "appliedInspector");

        for (var iteration = 0; iteration < 2; iteration++)
        {
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板");
            await Until(() => page.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "编辑模板 工作台内完整编辑"));
            var trigger = Button(page, "编辑模板 工作台内完整编辑");
            trigger.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            // A duplicate event while loading must not create a second editor/session.
            trigger.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            await Until(() => Field<WMTemplateEditorState?>(window, "directTemplateEditor") is not null
                && canvas is { IsEffectivelyVisible: true, CurrentFrame: not null, IsHitTestVisible: true });
            window.UpdateLayout();

            // Must edit directly in the main workspace with NO standalone DesktopTemplateDesigner.
            Assert.Empty(window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());
            Assert.Empty(window.OwnedWindows);
            Assert.True(inspector.EditDefaultPrimary);
            Assert.Equal(document.ID, canvas.Editor!.Draft.ID);

            if (iteration == 0)
            {
                // Modify and save directly back to the original template file path.
                canvas.Editor.Mutate("修改背景色", () => canvas.Editor.Draft.BackgroundColor = "#112233FF", WMTemplateChangeKind.Canvas);
                Assert.True(canvas.Editor.IsDirty);
                Button(window, "保存模板").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
                await Until(() => !canvas.Editor.IsDirty && !Field<bool>(window, "editingApplied"));
                var reloaded = await WMTemplateDocument.LoadAsync(library.ConfigPath(document.ID));
                Assert.Equal("#112233FF", reloaded.BackgroundColor);
            }

            // Ctrl+Z belongs to the template editor, never the workspace photo history.
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
            Assert.Equal(history, host.Controller.State.History);

            // Exit library template editing cleanly back to photo workspace.
            if (canvas.Editor.IsDirty) canvas.Editor.Redo();
            Button(window, "退出编辑").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            await Until(() => Field<WMTemplateEditorState?>(window, "directTemplateEditor") is null && !canvas.IsEffectivelyVisible);
            window.UpdateLayout();

            Assert.Empty(window.OwnedWindows);
            Assert.Equal(preview, host.Controller.State.PreviewUrl);
            Assert.Equal(pixels, Read(host));
            Assert.Equal(history, host.Controller.State.History);
            Assert.Equal(decodes, bitmapCache.DecodeCount);
            Assert.Equal(before.Calls.OrderBy(p => p.Key), host.Metrics.Snapshot().Calls.OrderBy(p => p.Key));
        }
    }
}
