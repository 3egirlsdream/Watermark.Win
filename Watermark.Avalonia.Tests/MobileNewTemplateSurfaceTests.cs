using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Shared.Models;
using Watermark.Razor.Workspace;
using Xunit;
namespace Watermark.Avalonia.Tests;
public sealed partial class MobileTemplatesPageTests
{
    [AvaloniaTheory]
    [InlineData("mobile390",390,844)][InlineData("mobile768",768,600)]
    public async Task FullscreenCreation_MatchesOriginalCardBoundsAndKeepsTheFooterInNaturalFlow(string name,int width,int height)
    {
        await using var f=await Fixture.CreateAsync(width,height);var creating=f.Page.CreateTemplateAsync();PumpSurface(f.Window);var form=CreationForm(f.Shell);var card=ControlId(form,"new-template-card");
        try
        {
            using var baseline=JsonDocument.Parse(typeof(MobileTemplatesPageTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.MobileNewTemplateOuterBaseline.json")!);var sample=baseline.RootElement.GetProperty("cases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==name+"-initial").GetProperty("elements").GetProperty(".new-template-dialog")[0].GetProperty("rect");var point=card.TranslatePoint(default,f.Window)!.Value;
            foreach(var(axis,actual)in new[]{("x",point.X),("y",point.Y),("width",card.Bounds.Width),("height",card.Bounds.Height)})Assert.InRange(Math.Abs(actual-sample.GetProperty(axis).GetDouble()),0,.02);
            var create=Button(form,"创建并编辑");Assert.Equal(423,create.TranslatePoint(default,f.Window)!.Value.Y,2);Assert.True(create.TranslatePoint(new(0,create.Bounds.Height),f.Window)!.Value.Y<height-30);Assert.False(create.IsEnabled);
            var inner=(ScrollViewer)ControlId(form,"new-template-scroll");Assert.Equal(ScrollBarVisibility.Disabled,inner.VerticalScrollBarVisibility);Assert.Equal(0,inner.Offset.Y);Assert.Equal(0,f.Picker.Calls);
        }
        finally{form.RequestCancel();await creating;}
    }
    [AvaloniaTheory]
    [InlineData(310,400)][InlineData(390,300)][InlineData(768,360)]
    public async Task ShortCreation_ScrollsTheWholeCardAndCanClickTheActualCreateButton(int width,int height)
    {
        await using var f=await Fixture.CreateAsync(width,height);var creating=f.Page.CreateTemplateAsync();PumpSurface(f.Window);var form=CreationForm(f.Shell);var surface=CreationSurface(f.Shell);
        try
        {
            form.GetVisualDescendants().OfType<NativeSelect>().Single(c=>AutomationProperties.GetName(c)=="画布策略").SelectedIndex=1;form.GetVisualDescendants().OfType<ToggleSwitch>().Single().IsChecked=false;PumpSurface(f.Window);
            Assert.True(surface.Extent.Height>surface.Viewport.Height,$"extent {surface.Extent}, viewport {surface.Viewport}, form {form.Bounds}");Assert.True(form.Bounds.Height>height,$"form {form.Bounds}");var header=ControlId(form,"new-template-header");var initial=header.TranslatePoint(default,f.Window)!.Value.Y;surface.ScrollToEnd();PumpSurface(f.Window);Assert.True(header.TranslatePoint(default,f.Window)!.Value.Y<initial-80,$"header {header.TranslatePoint(default,f.Window)}, original {initial}, offset {surface.Offset}, extent {surface.Extent}, viewport {surface.Viewport}");
            var inner=(ScrollViewer)ControlId(form,"new-template-scroll");Assert.Equal(0,inner.Offset.Y);var create=Button(form,"创建并编辑");var top=create.TranslatePoint(default,f.Window)!.Value.Y;Assert.InRange(top,0,height-36);Assert.InRange(top+create.Bounds.Height,0,height-11);
            var center=create.TranslatePoint(new Point(create.Bounds.Width/2,create.Bounds.Height/2),f.Window)!.Value;f.Window.MouseDown(center,MouseButton.Left);f.Window.MouseUp(center,MouseButton.Left);await Until(()=>creating.IsCompleted);await creating;
            var editor=Assert.IsType<MobileTemplateDesignerPage>(f.Shell.CurrentPage);Assert.False(editor.Editor.Draft.HasPrimaryImage);Assert.Equal(WMCanvasSizingMode.Fixed,editor.Editor.Draft.CanvasSizing.Mode);Assert.True(File.Exists(f.Library.ConfigPath(editor.Editor.Draft.ID)));Assert.Equal(0,f.Picker.Calls);Assert.True(await f.Shell.BackAsync());await editor.PendingDisposal;
        }
        finally{if(!creating.IsCompleted){form.RequestCancel();await creating;}}
    }
    [AvaloniaFact]
    public async Task CreationSafeArea_ReservesEachInsetOnceAndTracksBottomOnlyChangesAndRotation()
    {
        await using var f=await Fixture.CreateAsync(390,844);f.Shell.ApplySafeArea(new(18,64,22,48));var creating=f.Page.CreateTemplateAsync();PumpSurface(f.Window);var form=CreationForm(f.Shell);var surface=CreationSurface(f.Shell);
        try
        {
            Check(30,76,326,708);f.Shell.ApplySafeArea(new(18,64,22,72));PumpSurface(f.Window);Check(30,76,326,684);Assert.Equal(72,surface.Margin.Bottom);
            form.GetVisualDescendants().OfType<NativeSelect>().Single(c=>AutomationProperties.GetName(c)=="画布策略").SelectedIndex=1;f.Window.Width=932;f.Window.Height=430;f.Shell.ApplySafeArea(new(72,24,0,48));PumpSurface(f.Window);
            var point=form.TranslatePoint(default,f.Window)!.Value;Assert.Equal(84,point.X,2);Assert.Equal(36,point.Y,2);Assert.Equal(836,form.Bounds.Width,2);surface.ScrollToEnd();PumpSurface(f.Window);var create=Button(form,"创建并编辑");Assert.True(create.TranslatePoint(new(0,create.Bounds.Height),f.Window)!.Value.Y<=430-48-12+.02,$"bottom {create.TranslatePoint(new(0,create.Bounds.Height),f.Window)}, offset {surface.Offset}, extent {surface.Extent}, viewport {surface.Viewport}");
            form.RequestCancel();await creating;var margin=surface.Margin;f.Shell.ApplySafeArea(new(0,0,0,96));PumpSurface(f.Window);Assert.Equal(margin,surface.Margin);Assert.Null(surface.Content);Assert.Equal(0,f.Picker.Calls);
        }
        finally{if(!creating.IsCompleted){form.RequestCancel();await creating;}}
        void Check(double x,double y,double width,double height){var p=form.TranslatePoint(default,f.Window)!.Value;Assert.Equal(x,p.X,2);Assert.Equal(y,p.Y,2);Assert.Equal(width,form.Bounds.Width,2);Assert.Equal(height,form.Bounds.Height,2);}
    }
    [AvaloniaFact]
    public async Task CreationHardwareBack_ClosesSelectBeforeDialogAndBusyPickerStillDrainsLateSource()
    {
        await using var f=await Fixture.CreateAsync();var creating=f.Page.CreateTemplateAsync();PumpSurface(f.Window);var form=CreationForm(f.Shell);var mode=form.GetVisualDescendants().OfType<NativeSelect>().Single(c=>AutomationProperties.GetName(c)=="画布策略");
        mode.IsDropDownOpen=true;PumpSurface(f.Window);Assert.True(f.Shell.TryHandleBack());Assert.False(mode.IsDropDownOpen);Assert.Equal(1,f.Shell.Dialogs.Count);Assert.False(creating.IsCompleted);Assert.True(f.Shell.TryHandleBack());await creating;Assert.Equal(0,f.Shell.Dialogs.Count);
        var picked=new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously);f.Picker.Pick=()=>picked.Task;creating=f.Page.CreateTemplateAsync();PumpSurface(f.Window);form=CreationForm(f.Shell);var choosing=form.ChooseAsync();mode=form.GetVisualDescendants().OfType<NativeSelect>().Single(c=>AutomationProperties.GetName(c)=="画布策略");mode.IsDropDownOpen=true;PumpSurface(f.Window);Assert.True(f.Shell.TryHandleBack());Assert.False(mode.IsDropDownOpen);Assert.True(f.Shell.TryHandleBack());Assert.Equal(1,f.Shell.Dialogs.Count);
        form.RequestCancel();Assert.Equal(0,f.Shell.Dialogs.Count);Assert.False(creating.IsCompleted);var late=new Source("late.png");picked.SetResult([late]);await choosing;await creating;Assert.Equal(1,late.Disposals);Assert.Equal(0,late.Opens);Assert.Empty(f.Library.Library.Templates);
    }
    [AvaloniaFact]
    public async Task CreationWheelScroll_MovesTheOuterViewportWithoutMovingTheBodyOrRenderingPhotos()
    {
        await using var f=await Fixture.CreateAsync(390,300);var creating=f.Page.CreateTemplateAsync();PumpSurface(f.Window);var form=CreationForm(f.Shell);var surface=CreationSurface(f.Shell);
        try
        {
            var before=f.Host.Metrics.Snapshot();var library=f.Library.Metrics.Snapshot();var inner=(ScrollViewer)ControlId(form,"new-template-scroll");var point=inner.TranslatePoint(new Point(150,100),f.Window)!.Value;
            f.Window.MouseWheel(point,new Vector(0,-2));PumpSurface(f.Window);Assert.True(surface.Offset.Y>0);Assert.Equal(0,inner.Offset.Y);
            Assert.Equal(before.Calls.OrderBy(p=>p.Key),f.Host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));Assert.Equal(library.Calls.OrderBy(p=>p.Key),f.Library.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));Assert.Equal(0,f.Picker.Calls);
        }
        finally{form.RequestCancel();await creating;}
    }
    private static MobileNewTemplateForm CreationForm(Control root)=>root.GetVisualDescendants().OfType<MobileNewTemplateForm>().Single();
    private static ScrollViewer CreationSurface(Control root)=>(ScrollViewer)ControlId(root,"mobile-new-template-surface");
    private static Control ControlId(Control root,string id)=>root.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)==id);
    private static void PumpSurface(Window window){Dispatcher.UIThread.RunJobs();window.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
}
