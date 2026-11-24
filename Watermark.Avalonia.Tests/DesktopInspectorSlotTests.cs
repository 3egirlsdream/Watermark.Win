using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopInspectorSlotTests
{
    [AvaloniaTheory]
    [InlineData("container-first")][InlineData("container-middle")][InlineData("container-last")]
    [InlineData("primary-first")][InlineData("primary-middle")][InlineData("primary-last")]
    [InlineData("logo-first")][InlineData("logo-last")][InlineData("locked")]
    public void OrderRow_MatchesOriginalBrowserIconsBoundsAndDisabledStates(string name)
    {
        using var baseline=JsonDocument.Parse(typeof(DesktopInspectorSlotTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopInspectorSlotBrowserBaseline.json")!);
        var source=baseline.RootElement.GetProperty("cases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==name);
        var primary=name.StartsWith("primary")||name.StartsWith("logo")||name=="locked";var index=name.EndsWith("first")?0:name.EndsWith("last")?2:1;
        var editor=Editor(primary,index,name.StartsWith("logo"),name=="locked");var original=Global.CanvasSerialize(editor.Draft);using var inspector=new TemplateInspector();var window=Show(inspector,editor);
        try
        {
            var row=Row(inspector);Near(source.GetProperty("row").GetProperty("width").GetDouble(),row.Bounds.Width);Near(32,row.Bounds.Height);
            Check(row.Caption,source.GetProperty("caption"));Check(row.Detail,source.GetProperty("detail"));
            foreach(var(button,i)in new[]{row.Up,row.Down}.Select((b,i)=>(b,i)))
            {
                var expected=source.GetProperty("buttons")[i];Bounds(button,expected);Assert.Equal(!expected.GetProperty("disabled").GetBoolean(),button.IsEffectivelyEnabled);Near(double.Parse(expected.GetProperty("opacity").GetString()!,System.Globalization.CultureInfo.InvariantCulture),button.Opacity,.001);
                var icon=Assert.IsType<PhosphorIcon>(button.Content);Bounds(icon,source.GetProperty("icons")[i]);Assert.Equal(global::Avalonia.Layout.HorizontalAlignment.Center,button.HorizontalContentAlignment);Assert.Equal(global::Avalonia.Layout.VerticalAlignment.Center,button.VerticalContentAlignment);
            }
            Assert.Empty(inspector.GetVisualDescendants().OfType<InspectorOptionGroup<WMPosterAssetFit>>());Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<TextBox>(),t=>AutomationProperties.GetName(t)=="素材槽名称");Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<ToggleSwitch>(),t=>AutomationProperties.GetName(t)=="必须有素材");Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<InspectorNumericField>(),f=>AutomationProperties.GetName(f.Number) is "裁切比例" or "微调旋转");
            Assert.Equal(original,Global.CanvasSerialize(editor.Draft));Assert.Equal(1,editor.HistoryCount);
            if(!name.StartsWith("logo")) { var headings=inspector.GetVisualDescendants().OfType<TextBlock>().Where(t=>t.IsEffectivelyVisible).Select(t=>t.Text).ToList();Assert.True(headings.IndexOf("连续布局")<headings.IndexOf("容器效果"));Assert.True(headings.IndexOf("容器效果")<headings.IndexOf("变换")); }
            void Bounds(Control c,JsonElement e){var r=e.GetProperty("rect");var point=c.TranslatePoint(default,row)!.Value;Near(r.GetProperty("x").GetDouble(),point.X);Near(r.GetProperty("y").GetDouble(),point.Y);Near(r.GetProperty("width").GetDouble(),c.Bounds.Width);Near(r.GetProperty("height").GetDouble(),c.Bounds.Height);}
            void Check(TextBlock t,JsonElement e){Assert.Equal(e.GetProperty("text").GetString(),t.Text);Bounds(t,e);Assert.Equal(int.Parse(e.GetProperty("fontWeight").GetString()!),(int)t.FontWeight);}
        }
        finally{window.Close();}
    }

    [AvaloniaTheory]
    [InlineData(false,0)][InlineData(false,1)][InlineData(false,2)]
    [InlineData(true,0)][InlineData(true,1)][InlineData(true,2)]
    public void OrderCommands_KeepPrimaryFirstAndUseTheSamePhotoAssignmentAndUndo(bool primary,int index)
    {
        var editor=Editor(primary,index);var original=Global.CanvasSerialize(editor.Draft);var selected=WMControlTree.Find(editor.Draft,"NODE"+index)!;var id=WMPosterAssetSlots.Find(editor.Draft,selected)!.Id;
        using var inspector=new TemplateInspector();var window=Show(inspector,editor);
        try
        {
            var row=Row(inspector);var history=editor.HistoryCount;var delta=index==0?1:-1;var button=delta==1?row.Down:row.Up;Click(button,window);Assert.Equal(history+1,editor.HistoryCount);
            var slots=editor.Draft.PosterManifest.AssetSlots;Assert.Equal(id,slots[index+(primary?1:0)+delta].Id);if(primary)Assert.Equal(editor.Draft.PosterManifest.PrimaryAssetSlotId,slots[0].Id);
            var expected=slots.Where(s=>s.Purpose==WMPosterAssetPurpose.Photo).Select(s=>s.Id).ToArray();var photos=expected.Select((_,i)=>"photo-"+i).ToArray();var plan=WMPosterApplicationPlanner.FromTemplateFirst(editor.Draft,photos);var output=Assert.Single(plan.Outputs);Assert.Equal(expected,output.Bindings.Select(b=>b.SlotId));Assert.Equal(photos,output.Bindings.Select(b=>b.ArtifactId));
            Tap(row.Up);Tap(row.Down);Pump(window);Assert.Equal(history+1,editor.HistoryCount);
            Assert.True(editor.Undo());Pump(window);Assert.Equal(original,Global.CanvasSerialize(editor.Draft));Assert.True(editor.Redo());Pump(window);Assert.Equal(id,editor.Draft.PosterManifest.AssetSlots[index+(primary?1:0)+delta].Id);
        }
        finally{window.Close();}
    }

    [AvaloniaTheory]
    [InlineData("locked")][InlineData("hidden")][InlineData("disposed")][InlineData("selection")]
    public void RetiredOrUnavailableCommands_CannotChangeTheSlotManifest(string state)
    {
        var editor=Editor(true,1);using var inspector=new TemplateInspector();var window=Show(inspector,editor);var row=Row(inspector);
        try
        {
            if(state=="locked"){editor.Mutate("锁定",()=>WMControlTree.Find(editor.Draft,"NODE1")!.IsLocked=true,WMTemplateChangeKind.Selection);Pump(window);row=Row(inspector);}
            if(state=="hidden")inspector.IsVisible=false;if(state=="disposed")inspector.Dispose();if(state=="selection"){editor.Select("NODE2");Pump(window);}
            var original=Global.CanvasSerialize(editor.Draft);var history=editor.HistoryCount;Tap(row.Up);Tap(row.Down);Pump(window);Assert.Equal(original,Global.CanvasSerialize(editor.Draft));Assert.Equal(history,editor.HistoryCount);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void BoundaryButtons_DoNotCreateHistoryAndKeyboardMovesOnlyTheManifest()
    {
        var editor=Editor(true,0);using var inspector=new TemplateInspector();var window=Show(inspector,editor);
        try
        {
            var original=Global.CanvasSerialize(editor.Draft);var row=Row(inspector);Assert.False(row.Up.IsEnabled);Tap(row.Up);Assert.Equal(original,Global.CanvasSerialize(editor.Draft));Assert.Equal(1,editor.HistoryCount);
            row.Down.BringIntoView();Pump(window);row.Down.Focus();window.KeyPressQwerty(PhysicalKey.Space,RawInputModifiers.None);window.KeyReleaseQwerty(PhysicalKey.Space,RawInputModifiers.None);Pump(window);Assert.Equal(2,editor.HistoryCount);
            editor.Select("NODE2");Pump(window);row=Row(inspector);Assert.False(row.Down.IsEnabled);var before=Global.CanvasSerialize(editor.Draft);Tap(row.Down);Assert.Equal(before,Global.CanvasSerialize(editor.Draft));Assert.Equal(2,editor.HistoryCount);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void Hover_PaintsWithoutMovingIconsOrEnablingTheBoundaryCommand()
    {
        var row=new InspectorAssetOrderField(false,false,true);var window=new Window{Width=265,Height=100,Content=new StackPanel{Children={row}},UseLayoutRounding=false};window.Show();Pump(window);
        try{var buttonBounds=row.Down.Bounds;var icon=Assert.IsType<PhosphorIcon>(row.Down.Content);var iconBounds=icon.Bounds;window.MouseMove(row.Down.TranslatePoint(new Point(25,14),window)!.Value);Pump(window);Assert.Equal("#14263241",row.Down.Background!.ToString());Assert.Equal(buttonBounds,row.Down.Bounds);Assert.Equal(iconBounds,icon.Bounds);window.MouseMove(row.Up.TranslatePoint(new Point(25,14),window)!.Value);Pump(window);Assert.False(row.Up.IsEffectivelyEnabled);Near(.38,row.Up.Opacity,.001);Assert.Equal(global::Avalonia.Media.Brushes.Transparent.ToString(),row.Down.Background!.ToString());}
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void PurposeAndReplaceability_UseTheOriginalPlannerAndUndoRetainsHiddenImportedFields()
    {
        var editor=Editor(true,1);var original=Global.CanvasSerialize(editor.Draft);using var inspector=new TemplateInspector();var window=Show(inspector,editor);
        try
        {
            var group=Assert.Single(inspector.GetVisualDescendants().OfType<InspectorOptionGroup<WMPosterAssetPurpose>>());var graphic=group.GetVisualDescendants().OfType<RadioButton>().Single(b=>AutomationProperties.GetName(b)=="图形");Click(graphic,window);Assert.Equal(2,editor.HistoryCount);
            var node=WMControlTree.Find(editor.Draft,"NODE1")!;var slot=WMPosterAssetSlots.Find(editor.Draft,node)!;Assert.Equal("保留的名称",slot.Name);Assert.True(slot.IsRequired);Assert.Equal(WMPosterAssetFit.Contain,slot.Fit);Assert.Equal(1.25,slot.Crop.AspectRatio);Assert.Equal(3,slot.Crop.RotationDegrees);
            var plan=WMPosterApplicationPlanner.FromTemplateFirst(editor.Draft,["photo-0","photo-1","photo-2"]);Assert.DoesNotContain(Assert.Single(plan.Outputs).Bindings,b=>b.SlotId==slot.Id);Assert.True(editor.Undo());Pump(window);Assert.Equal(original,Global.CanvasSerialize(editor.Draft));
            var replaceable=inspector.GetVisualDescendants().OfType<ToggleSwitch>().Single(t=>AutomationProperties.GetName(t)=="可替换图片槽");replaceable.IsChecked=false;Pump(window);Assert.Empty(inspector.GetVisualDescendants().OfType<InspectorAssetOrderField>());Assert.True(editor.Undo());Pump(window);Assert.Equal(original,Global.CanvasSerialize(editor.Draft));Assert.NotNull(Row(inspector));
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public async Task RealDesigner_OrderUsesOneSharedLayoutAndCompositeWithExactCanonicalPixels()
    {
        var window=new MainWindow(Editor(false,1).Draft);window.Show();
        async Task Settled(){var deadline=DateTime.UtcNow.AddSeconds(10);while((window.GetVisualDescendants().OfType<TemplateCanvas>().Single().CurrentFrame is null||!((Task)typeof(MainWindow).GetField("renderTask",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!).IsCompleted)&&DateTime.UtcNow<deadline)await Task.Delay(10);Assert.NotNull(window.GetVisualDescendants().OfType<TemplateCanvas>().Single().CurrentFrame);Assert.True(((Task)typeof(MainWindow).GetField("renderTask",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!).IsCompleted);Pump(window);}
        try
        {
            await Settled();var surface=window.GetVisualDescendants().OfType<TemplateCanvas>().Single();var editor=surface.Editor!;editor.Select("NODE1");Pump(window);await Settled();var inspector=window.GetVisualDescendants().OfType<TemplateInspector>().Single();var renderer=(WMNativeDesignerSession)typeof(MainWindow).GetField("renderer",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;var before=renderer.Metrics!;var original=Global.CanvasSerialize(editor.Draft);var history=editor.HistoryCount;
            Click(Row(inspector).Up,window);await Settled();var after=renderer.Metrics!;Assert.Equal(history+1,editor.HistoryCount);Assert.Equal(before.DecodeCount,after.DecodeCount);Assert.Equal(before.LayoutCount+1,after.LayoutCount);Assert.Equal(before.CompositeCount+1,after.CompositeCount);Assert.Equal(before.EncodeCount,after.EncodeCount);
            var exported=await renderer.FlushAsync();var canonical=await new WatermarkHelper().GenerationDesignPreviewAsync(editor.Draft,null);using var actual=SkiaSharp.SKBitmap.Decode(exported!.ImageBytes);using var expected=SkiaSharp.SKBitmap.Decode(canonical.ImageBytes);Assert.Equal(expected.Pixels,actual.Pixels);var flushed=renderer.Metrics;await renderer.FlushAsync();Assert.Equal(flushed,renderer.Metrics);Assert.True(editor.Undo());await Settled();Assert.Equal(original,Global.CanvasSerialize(editor.Draft));
        }
        finally{window.GetVisualDescendants().OfType<TemplateCanvas>().Single().Editor!.MarkSaved();window.Close();}
    }

    private static WMTemplateEditorState Editor(bool primary,int index,bool logo=false,bool locked=false)
    {
        var doc=new WMCanvas{Name="素材槽验收",LayoutSchemaVersion=2,CanvasSizing=new(){Mode=WMCanvasSizingMode.Fixed,ReferenceWidth=400,ReferenceHeight=300},BackgroundColor="#FFFFFFFF",ImageProperties=new(){Show=false}};WMPosterAssetSlots.SetPrimaryEnabled(doc,primary);
        for(var i=0;i<3;i++){IWMControl node=logo?new WMLogo():new WMContainer{BackgroundColor=i==0?"#FF0000FF":"#0000FFFF"};node.ID="NODE"+i;node.Name="素材"+i;node.IsLocked=locked;node.Style=new(){Position=WMPosition.Absolute,Width=WMStyleLength.Percent(40),Height=WMStyleLength.Percent(30)};node.PNode=new(i,"0");doc.Children.Add(node);var slot=WMPosterAssetSlots.Ensure(doc,node);slot.Name="保留的名称";slot.IsRequired=true;slot.Fit=WMPosterAssetFit.Contain;slot.Crop.AspectRatio=1.25;slot.Crop.RotationDegrees=3;}
        var editor=WMTemplateEditorState.Create(doc);editor.Select("NODE"+index);return editor;
    }
    private static Window Show(TemplateInspector inspector,WMTemplateEditorState editor){inspector.Display(editor);var window=new Window{Width=300,Height=1000,Content=inspector,UseLayoutRounding=false};window.Show();Pump(window);return window;}
    private static InspectorAssetOrderField Row(Control root)=>Assert.Single(root.GetVisualDescendants().OfType<InspectorAssetOrderField>());
    private static void Tap(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Click(Control c,Window w){c.BringIntoView();Pump(w);var p=c.TranslatePoint(new Point(c.Bounds.Width/2,c.Bounds.Height/2),w)!.Value;w.MouseDown(p,MouseButton.Left);w.MouseUp(p,MouseButton.Left);Pump(w);}
    private static void Pump(Window w){Dispatcher.UIThread.RunJobs();w.UpdateLayout();}
    private static void Near(double e,double a,double tolerance=.6)=>Assert.True(Math.Abs(e-a)<=tolerance,$"Expected {e}, actual {a}");
}
