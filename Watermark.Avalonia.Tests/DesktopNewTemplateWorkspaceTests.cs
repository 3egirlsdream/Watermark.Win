using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
    public async Task RealWorkbench_NewTemplateUsesInClientModalBlocksUndoAndReturnsWithoutPhotoProcessing()
    {
        await using var fixture=await Fixture.Open();var window=fixture.Window;var host=fixture.Host;
        await host.Controller.BeginCropEditAsync();await host.Controller.UpdateCropDraftAsync(WMCropSettings.Identity with{VisibleWidth=.6});await host.Controller.CommitCropDraftAsync();
        await Until(()=>!host.Controller.State.HasTransientEdits&&host.Controller.State.Activity==WMWorkspaceActivity.PreviewReady);await host.Controller.SetModeAsync(WMWorkspaceMode.Template);
        var sidebar=Field<TemplateLibraryControls>(window,"templateSidebar");await Until(()=>sidebar.IsEffectivelyVisible);window.UpdateLayout();var trigger=Button(sidebar,"新建模板");trigger.Focus();var preview=host.Controller.State.PreviewUrl;var history=host.Controller.State.History.ToArray();var metrics=host.Metrics.Snapshot();var library=Field<WMNativeTemplateLibraryHost>(window,"templateLibrary");var libraryMetrics=library.Metrics.Snapshot();
        Click(trigger);await Until(()=>Field<DesktopNewTemplateDialog?>(window,"newTemplateDialog")is{IsOpen:true});var dialog=Field<DesktopNewTemplateDialog>(window,"newTemplateDialog");window.UpdateLayout();
        Assert.Empty(window.OwnedWindows);Assert.Equal(window.ClientSize,dialog.Bounds.Size);var background=Field<Control>(window,"applicationContent");Assert.True(background.IsEnabled);Assert.False(background.IsHitTestVisible);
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
        await using var fixture=await Fixture.Open();var window=fixture.Window;var sidebar=Field<TemplateLibraryControls>(window,"templateSidebar");await Until(()=>sidebar.IsEffectivelyVisible);window.UpdateLayout();
        Click(Button(sidebar,"新建模板"));await Until(()=>Field<DesktopNewTemplateDialog?>(window,"newTemplateDialog")is{IsOpen:true});var dialog=Field<DesktopNewTemplateDialog>(window,"newTemplateDialog");
        dialog.Form.GetVisualDescendants().OfType<TextBox>().Single().Text="桌面弹层创建";var selects=dialog.Form.GetVisualDescendants().OfType<NativeSelect>().ToArray();selects.Single(s=>AutomationProperties.GetName(s)=="画布策略").SelectedIndex=1;selects.Single(s=>AutomationProperties.GetName(s)=="画布比例").SelectedItem="3:4";dialog.Form.GetVisualDescendants().OfType<ToggleSwitch>().Single().IsChecked=false;window.UpdateLayout();
        Click(Button(dialog,"创建并编辑"));await Until(()=>Field<DesktopNewTemplateDialog?>(window,"newTemplateDialog")is null&&window.GetVisualDescendants().OfType<DesktopTemplateDesigner>().Any());var id=await dialog.Result;Assert.NotNull(id);
        var library=Field<WMNativeTemplateLibraryHost>(window,"templateLibrary");var saved=await WMTemplateDocument.LoadAsync(library.ConfigPath(id!));Assert.Equal(2,saved.LayoutSchemaVersion);Assert.Equal("桌面弹层创建",saved.Name);Assert.Equal(WMCanvasSizingMode.Fixed,saved.CanvasSizing.Mode);Assert.Equal((4500,6000),(saved.CanvasSizing.ReferenceWidth,saved.CanvasSizing.ReferenceHeight));Assert.False(saved.HasPrimaryImage);Assert.Empty(WMPosterAssetSlots.OrderedPhotoSlots(saved));
        var designer=window.GetVisualDescendants().OfType<DesktopTemplateDesigner>().Single();await designer.RequestCloseAsync();await Until(()=>!designer.IsVisible);await Until(()=>sidebar.IsEffectivelyVisible);window.UpdateLayout();Click(Button(sidebar,"新建模板"));await Until(()=>Field<DesktopNewTemplateDialog?>(window,"newTemplateDialog")is{IsOpen:true});var second=Field<DesktopNewTemplateDialog>(window,"newTemplateDialog");window.Close();await Until(()=>!window.IsVisible);Assert.Null(await second.Result);await second.Form.PendingDisposal;
        void Click(Control control){var point=Center(control,window);window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);}
    }
}
