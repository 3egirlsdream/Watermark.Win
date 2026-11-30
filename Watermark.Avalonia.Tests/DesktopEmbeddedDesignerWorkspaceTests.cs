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
    public async Task RealWorkbench_LibraryDesignerFillsClientReopensAndPreservesPhotoPipelineAndFocus()
    {
        await using var fixture = await Fixture.Open(); var window = fixture.Window; var host = fixture.Host;
        var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
        var document = new WMCanvas { ID = "EMBEDDED-LIBRARY", Name = "工作台内完整编辑", LayoutSchemaVersion = 2,
            BackgroundColor = "#FFFFFFFF", ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 } };
        await library.Store.SaveAsync(document, library.TemplatesRoot); await library.Library.RefreshChangedAsync();
        var sidebar = Field<TemplateLibraryControls>(window, "templateSidebar");
        await Until(() => sidebar.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "编辑模板 工作台内完整编辑"));
        await library.Library.EnsurePreviewAsync(document.ID); window.UpdateLayout();
        var trigger = Button(sidebar, "编辑模板 工作台内完整编辑"); trigger.Focus();
        var before = host.Metrics.Snapshot(); var preview = host.Controller.State.PreviewUrl;
        var pixels = Read(host); var history = host.Controller.State.History.ToArray();
        var bitmapCache = Field<NativePreviewBitmapCache>(window, "previewPixels"); var decodes = bitmapCache.DecodeCount;
        var background = Field<Control>(window, "applicationContent");
        for (var iteration = 0; iteration < 2; iteration++)
        {
            trigger.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            // A duplicate event while loading must not create a second editor/session.
            trigger.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            await Until(() => Field<DesktopTemplateDesignerDialog?>(window, "designerDialog") is { IsOpen: true });
            var dialog = Field<DesktopTemplateDesignerDialog>(window, "designerDialog"); window.UpdateLayout();
            Assert.Same(dialog.Designer, window.GetVisualDescendants().OfType<DesktopTemplateDesigner>().Single());
            Assert.Empty(window.OwnedWindows); Assert.Equal(background.Bounds.Size, dialog.Designer.Bounds.Size);
            Assert.Equal(background.TranslatePoint(default, window), dialog.Designer.TranslatePoint(default, window));
            Assert.False(background.IsHitTestVisible); Assert.True(background.IsEnabled);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.True(dialog.IsOpen);
            // The workspace-level shortcut must not reach its photo history while the dialog is open.
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
            Assert.Equal(history, host.Controller.State.History);
            var back = Button(dialog.Designer, "返回上一页"); back.Focus();
            var point = Center(back, window); window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
            await Until(() => Field<DesktopTemplateDesignerDialog?>(window, "designerDialog") is null); window.UpdateLayout();
            await dialog.Designer.PendingDisposal; Assert.True(dialog.Designer.IsClosed);
            Assert.True(trigger.IsFocused); Assert.True(background.IsHitTestVisible); Assert.Empty(window.OwnedWindows);
            Assert.Equal(preview, host.Controller.State.PreviewUrl); Assert.Equal(pixels, Read(host));
            Assert.Equal(history, host.Controller.State.History); Assert.Equal(decodes, bitmapCache.DecodeCount);
            Assert.Equal(before.Calls.OrderBy(p => p.Key), host.Metrics.Snapshot().Calls.OrderBy(p => p.Key));
        }
    }
}
