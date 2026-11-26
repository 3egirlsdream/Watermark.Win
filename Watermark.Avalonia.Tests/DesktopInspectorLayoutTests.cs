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

public sealed class DesktopInspectorLayoutTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [AvaloniaTheory]
    [InlineData("container-percent")][InlineData("container-auto")][InlineData("container-anchored")][InlineData("flow")]
    [InlineData("logo-wide")][InlineData("text")][InlineData("line")][InlineData("locked")]
    public void LiveOriginalBrowserMatrix_MatchesEveryLayoutChildAndTransformHeader(string name)
    {
        using var baseline=JsonDocument.Parse(typeof(DesktopInspectorLayoutTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopInspectorLayoutBrowserBaseline.json")!);var item=baseline.RootElement.GetProperty("liveCases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==name);
        var kind=name=="logo-wide"?"logo":name is "text" or "line"?name:"container";var mode=name=="flow"?"flow":name.EndsWith("auto")?"auto":name.EndsWith("anchored")?"anchored":"percent";var editor=Editor(kind,mode,name=="locked");var original=Global.CanvasSerialize(editor.Draft);using var inspector=new TemplateInspector();var window=Show(inspector,editor);window.Width=name=="logo-wide"?340:300;Pump(window);
        try
        {
            Check(Section(inspector,"尺寸"),item.GetProperty("style"));if(mode!="flow")Check(Section(inspector,"变换"),item.GetProperty("transform"));Assert.Equal(original,Global.CanvasSerialize(editor.Draft));
            void Check(Border section,JsonElement source)
            {
                Near(source.GetProperty("rect").GetProperty("width").GetDouble(),section.Bounds.Width);Near(source.GetProperty("rect").GetProperty("height").GetDouble(),section.Bounds.Height);var panel=(StackPanel)section.Child!;var children=source.GetProperty("children").EnumerateArray().ToArray();Assert.Equal(children.Length,panel.Children.Count);
                foreach(var(c,i)in panel.Children.Select((c,i)=>(c,i)))Bounds(c,children[i].GetProperty("rect"));
                var headings=section.GetVisualDescendants().OfType<TextBlock>().Where(t=>(int)t.FontWeight==780).ToArray();var expected=source.GetProperty("headings").EnumerateArray().ToArray();Assert.Equal(expected.Select(e=>e.GetProperty("text").GetString()),headings.Select(h=>h.Text));
                foreach(var(h,i)in headings.Select((h,i)=>(h,i))){Near(11,h.FontSize);Near(16.5,h.LineHeight);var position=h.TranslatePoint(default,section)!.Value;Near(expected[i].GetProperty("rect").GetProperty("x").GetDouble(),position.X);Near(expected[i].GetProperty("rect").GetProperty("y").GetDouble(),position.Y);}
                var numbers=section.GetVisualDescendants().OfType<InspectorNumericField>().ToArray();var sourceNumbers=source.GetProperty("numbers").EnumerateArray().ToArray();Assert.Equal(sourceNumbers.Length,numbers.Length);
                foreach (var (number, index) in numbers.Select((number, index) => (number, index)))
                {
                    var sourceNumber = sourceNumbers[index];
                    Bounds(number, sourceNumber.GetProperty("rect"));
                    var readout = number.Children.OfType<Grid>().Single(grid => grid.Classes.Contains("inspector-readout"));
                    Bounds(readout, sourceNumber.GetProperty("readout"));
                    Near(number.Number.TranslatePoint(new Point(0, number.Number.Bounds.Height / 2), number)!.Value.Y,
                        number.Track.TranslatePoint(new Point(0, number.Track.Bounds.Height / 2), number)!.Value.Y);
                    var range = sourceNumber.GetProperty("range");
                    var rail = number.Track.GetVisualDescendants().OfType<Border>().Single(control => control.Name == "PART_ContinuousRail");
                    var surface = number.Track.GetVisualDescendants().OfType<Border>().Single(control => control.Name == "PART_ThumbSurface");
                    var rangeCenter = range.GetProperty("y").GetDouble() + range.GetProperty("height").GetDouble() / 2;
                    var railOrigin = rail.TranslatePoint(default, section)!.Value;
                    Near(range.GetProperty("x").GetDouble(), railOrigin.X);
                    Near(range.GetProperty("width").GetDouble(), rail.Bounds.Width);
                    Near(rangeCenter, railOrigin.Y + rail.Bounds.Height / 2);
                    Near(rangeCenter, surface.TranslatePoint(new Point(0, surface.Bounds.Height / 2), section)!.Value.Y);
                }
                if(source.GetProperty("reset").ValueKind!=JsonValueKind.Null)Bounds(Reset(section),source.GetProperty("reset").GetProperty("rect"));
                void Bounds(Control control,JsonElement rect){var p=control.TranslatePoint(default,section)!.Value;Near(rect.GetProperty("x").GetDouble(),p.X);Near(rect.GetProperty("y").GetDouble(),p.Y);Near(rect.GetProperty("width").GetDouble(),control.Bounds.Width);Near(rect.GetProperty("height").GetDouble(),control.Bounds.Height);}
            }
        }
        finally{window.Close();}
    }

    [AvaloniaTheory]
    [InlineData("container-empty")][InlineData("container-filled")][InlineData("container-locked")][InlineData("logo-empty")][InlineData("logo-filled")]
    public void UnifiedSections_MatchPreviouslyCapturedOriginalBrowserBounds(string name)
    {
        using var baseline=JsonDocument.Parse(typeof(DesktopInspectorLayoutTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopInspectorLayoutBrowserBaseline.json")!);
        var item=baseline.RootElement.GetProperty("cases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==name);var editor=Editor(name.StartsWith("logo")?"logo":"container","auto",name.EndsWith("locked"));using var inspector=new TemplateInspector();var window=Show(inspector,editor);
        try{var style=Section(inspector,"尺寸");var transform=Section(inspector,"变换");output.WriteLine(string.Join("\n",((StackPanel)style.Child!).Children.Select(c=>$"{c.GetType().Name}: {c.Bounds}, {(c is TextBlock t?t.Text:"")}")));output.WriteLine(string.Join("\n",style.GetVisualDescendants().OfType<InspectorOptionGroup<WMStyleUnit>>().Select(c=>$"Option {c.Bounds}; caption {c.Children[0].Bounds}; frame {c.Children[1].Bounds}")));Near(item.GetProperty("style").GetProperty("width").GetDouble(),style.Bounds.Width);Near(item.GetProperty("style").GetProperty("height").GetDouble(),style.Bounds.Height);Near(item.GetProperty("transform").GetProperty("height").GetDouble(),transform.Bounds.Height);Assert.Equal(new Thickness(12,13,12,14),((StackPanel)style.Child!).Margin);}
        finally{window.Close();}
    }

    [AvaloniaTheory]
    [InlineData("container","auto")][InlineData("container","percent")][InlineData("container","anchored")][InlineData("container","flow")]
    [InlineData("logo","percent")][InlineData("text","percent")][InlineData("line","percent")]
    public void OriginalGroupHeadingsSizesAndTransformOrder_KeepTheModelUntouched(string kind,string mode)
    {
        var editor=Editor(kind,mode);var original=Global.CanvasSerialize(editor.Draft);using var inspector=new TemplateInspector();var window=Show(inspector,editor);
        try
        {
            var style=Section(inspector,"尺寸");var headings=style.GetVisualDescendants().OfType<TextBlock>().Where(t=>(int)t.FontWeight==780).Select(t=>t.Text).ToArray();
            var expected=new List<string?>{"尺寸","位置"};if(mode!="flow")expected.Add("定位边距（相对父内容区）");expected.Add("间距（相对画布短边）");if(kind=="container")expected.Add("内边距（相对画布短边）");expected.Add("溢出内容");if(kind=="container")expected.Add("连续布局");Assert.Equal(expected,headings);
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text=="图层层级");Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<ComboBox>(),t=>AutomationProperties.GetName(t)=="父容器");
            if(kind!="line")
            {
                var widths=style.GetVisualDescendants().OfType<InspectorOptionGroup<WMStyleUnit>>().ToArray();Assert.Equal(2,widths.Length);var first=(StackPanel)widths[0].Parent!;var second=(StackPanel)widths[1].Parent!;Assert.Same(first.Parent,second.Parent);Assert.Equal(7,((StackPanel)first.Parent!).Spacing);Assert.Equal(7,first.Spacing);Assert.Equal(mode=="auto"?0:2,style.GetVisualDescendants().OfType<InspectorNumericField>().Count(n=>AutomationProperties.GetName(n.Number)is"宽度"or"高度"));
            }
            if(mode=="flow")Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<Button>(),b=>AutomationProperties.GetName(b)=="重置变换");
            else
            {
                var transform=Section(inspector,"变换");var panel=(StackPanel)transform.Child!;var header=Assert.IsType<Grid>(panel.Children[0]);var reset=Assert.Single(header.GetVisualDescendants().OfType<Button>());Assert.Equal("重置变换",AutomationProperties.GetName(reset));Assert.Equal("重置",Assert.IsAssignableFrom<TextBlock>(reset.Content).Text);Near(50,reset.Bounds.Width);Near(28,reset.Bounds.Height);
                Assert.Equal(new[]{"水平坐标","垂直坐标","水平缩放","垂直缩放","旋转"},transform.GetVisualDescendants().OfType<InspectorNumericField>().Select(n=>AutomationProperties.GetName(n.Number)));
                Assert.Contains(transform.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text=="整体缩放（高级）");
            }
            if(kind=="logo")Assert.NotNull(Section(inspector,"图标"));if(kind=="line")Assert.Equal(new[]{"粗细","长度"},Section(inspector,"分割线").GetVisualDescendants().OfType<InspectorNumericField>().Select(n=>AutomationProperties.GetName(n.Number)));
            Assert.Equal(original,Global.CanvasSerialize(editor.Draft));Assert.Equal(1,editor.HistoryCount);
        }
        finally{window.Close();}
    }

    [AvaloniaTheory]
    [InlineData("locked")][InlineData("hidden")][InlineData("disposed")][InlineData("selection")]
    public void ResetButton_RejectsUnavailableAndRetiredControls(string state)
    {
        var editor=Editor("container","percent",state=="locked");using var inspector=new TemplateInspector();var window=Show(inspector,editor);var button=Reset(inspector);
        try{if(state=="hidden")inspector.IsVisible=false;if(state=="disposed")inspector.Dispose();if(state=="selection"){editor.Select(null);Pump(window);}var original=Global.CanvasSerialize(editor.Draft);var history=editor.HistoryCount;Tap(button);Pump(window);Assert.Equal(original,Global.CanvasSerialize(editor.Draft));Assert.Equal(history,editor.HistoryCount);}
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void HeaderReset_CommitsOneUndoAndKeepsLayoutAndImportedInsets()
    {
        var editor=Editor("container","anchored");using var inspector=new TemplateInspector();var window=Show(inspector,editor);var original=Global.CanvasSerialize(editor.Draft);
        try{var retired=Reset(inspector);Tap(retired);Pump(window);var node=editor.Draft.Children[0];Assert.Equal(0,node.Style.Transform.OffsetXPercent);Assert.Equal(0,node.Style.Transform.OffsetYPercent);Assert.Equal(1,node.Style.Transform.ScaleX);Assert.Equal(1,node.Style.Transform.ScaleY);Assert.Equal(0,node.Style.Transform.Rotation);Assert.Equal(4,node.Style.Top!.Value);Assert.Equal(7,node.Style.Left!.Value);Assert.Equal(40,node.Style.Width.Value);Assert.Equal(2,editor.HistoryCount);Tap(retired);Pump(window);Assert.Equal(2,editor.HistoryCount);Assert.True(editor.Undo());Pump(window);Assert.Equal(original,Global.CanvasSerialize(editor.Draft));Assert.True(editor.Redo());Pump(window);Assert.Equal(0,editor.Draft.Children[0].Style.Transform.Rotation);}
        finally{window.Close();}
    }

    [AvaloniaFact]
    public async Task RealDesignerHeaderReset_UsesOneSharedCompositeAndCanonicalPixels()
    {
        var document=Editor("container","anchored").Draft;((WMContainer)document.Children[0]).BackgroundColor="#2468ACFF";var window=new MainWindow(document);window.Show();
        async Task Settled(){var deadline=DateTime.UtcNow.AddSeconds(10);while((window.GetVisualDescendants().OfType<TemplateCanvas>().Single().CurrentFrame is null||!((Task)NativeDesignerTestAccess.Field(window, "renderTask")).IsCompleted)&&DateTime.UtcNow<deadline)await Task.Delay(10);Assert.NotNull(window.GetVisualDescendants().OfType<TemplateCanvas>().Single().CurrentFrame);Assert.True(((Task)NativeDesignerTestAccess.Field(window, "renderTask")).IsCompleted);Pump(window);}
        try
        {
            await Settled();var canvas=window.GetVisualDescendants().OfType<TemplateCanvas>().Single();var editor=canvas.Editor!;editor.Select("NODE");NativeDesignerTestAccess.OpenFullProperties(window);Pump(window);await Settled();var inspector=window.GetVisualDescendants().OfType<TemplateInspector>().Single();var renderer=(WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");var before=renderer.Metrics!;var original=Global.CanvasSerialize(editor.Draft);var history=editor.HistoryCount;
            var button=Reset(inspector);button.BringIntoView();Pump(window);var point=button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);await Settled();var after=renderer.Metrics!;Assert.Equal(history+1,editor.HistoryCount);Assert.Equal(before.DecodeCount,after.DecodeCount);Assert.Equal(before.EncodeCount,after.EncodeCount);Assert.Equal(before.LayoutCount,after.LayoutCount);Assert.Equal(before.CompositeCount+1,after.CompositeCount);
            Tap(Reset(inspector));await Settled();Assert.Equal(after,renderer.Metrics);Assert.Equal(history+1,editor.HistoryCount);var exported=await renderer.FlushAsync();var canonical=await new WatermarkHelper().GenerationDesignPreviewAsync(editor.Draft,null);using var actual=SkiaSharp.SKBitmap.Decode(exported!.ImageBytes);using var expected=SkiaSharp.SKBitmap.Decode(canonical.ImageBytes);Assert.Equal(expected.Pixels,actual.Pixels);var flushed=renderer.Metrics;await renderer.FlushAsync();Assert.Equal(flushed,renderer.Metrics);Assert.True(editor.Undo());await Settled();Assert.Equal(original,Global.CanvasSerialize(editor.Draft));
        }
        finally{window.GetVisualDescendants().OfType<TemplateCanvas>().Single().Editor!.MarkSaved();window.Close();}
    }

    private static Button Reset(Control root)=>root.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="重置变换");
    private static Border Section(Control root,string title)=>root.GetVisualDescendants().OfType<Border>().Single(b=>b.BorderThickness==new Thickness(0,0,0,1)&&b.Child is StackPanel p&&p.Margin==new Thickness(12,13,12,14)&&p.Children.FirstOrDefault() is Control first&&(first is TextBlock t&&t.Text==title||first is Grid g&&g.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==title)));
    private static WMTemplateEditorState Editor(string kind,string mode,bool locked=false)
    {
        IWMControl node=kind switch{"logo"=>new WMLogo(),"text"=>new WMText{Exifs=[new(){Prefix="TEST"}]},"line"=>new WMLine(),_=>new WMContainer()};node.ID="NODE";node.Name="参照节点";node.IsLocked=locked;node.Style=new(){Position=mode=="flow"?WMPosition.Static:WMPosition.Absolute,Width=mode=="auto"?WMStyleLength.Auto():WMStyleLength.Percent(40),Height=mode=="auto"?WMStyleLength.Auto():WMStyleLength.Percent(30),Margin=new WMThickness(1,2,3,4),Padding=new WMThickness(2),Transform=new(){OffsetXPercent=2,OffsetYPercent=3,ScaleX=1.2,ScaleY=1.1,Rotation=15}};if(mode=="anchored"){node.Style.Top=WMStyleLength.Percent(4);node.Style.Left=WMStyleLength.Percent(7);}
        var doc=new WMCanvas{Name="布局验收",LayoutSchemaVersion=2,CanvasSizing=new(){Mode=WMCanvasSizingMode.Fixed,ReferenceWidth=600,ReferenceHeight=400},ImageProperties=new(){Show=false}};if(mode=="flow"){var parent=new WMContainer{ID="PARENT",Style=new(){Position=WMPosition.Absolute}};parent.Controls.Add(node);doc.Children.Add(parent);}else doc.Children.Add(node);var editor=WMTemplateEditorState.Create(doc);editor.Select("NODE");return editor;
    }
    private static Window Show(TemplateInspector inspector,WMTemplateEditorState editor){inspector.Display(editor);var window=new Window{Width=300,Height=900,Content=inspector,UseLayoutRounding=false};window.Show();Pump(window);return window;}
    private static void Pump(Window w){Dispatcher.UIThread.RunJobs();w.UpdateLayout();}
    private static void Tap(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Near(double e,double a)=>Assert.True(Math.Abs(e-a)<.6,$"Expected {e}, actual {a}");
}
