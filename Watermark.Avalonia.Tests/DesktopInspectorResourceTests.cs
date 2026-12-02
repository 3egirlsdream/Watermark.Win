using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopInspectorResourceTests
{
    [AvaloniaFact]
    public void ResourceCommand_HoverPaintsWithoutMovingTheCenteredTextOrEnablingClear()
    {
        var field=new InspectorResourceField("图片","","资源库","背景图片");
        var window=new Window{Width=265,Height=100,Content=new StackPanel{Children={field}}};window.Show();Pump();
        try
        {
            var before=field.Choose.Bounds;var text=Assert.IsAssignableFrom<TextBlock>(field.Choose.Content);var textBefore=text.Bounds;
            window.MouseMove(field.Choose.TranslatePoint(new Point(before.Width/2,before.Height/2),window)!.Value);Pump();
            Assert.Equal("14263241",field.Choose.Background!.ToString()![1..].ToUpperInvariant());
            Assert.Equal(before,field.Choose.Bounds);Assert.Equal(textBefore,text.Bounds);
            window.MouseMove(field.Clear.TranslatePoint(new Point(field.Clear.Bounds.Width/2,field.Clear.Bounds.Height/2),window)!.Value);Pump();
            Assert.False(field.Clear.IsEffectivelyEnabled);Near(.38,field.Clear.Opacity,.001);
            Assert.Equal(Brushes.Transparent.ToString(),field.Choose.Background!.ToString());
        }
        finally{window.Close();}
    }

    [AvaloniaTheory]
    [InlineData("canvas")] [InlineData("container")] [InlineData("logo")]
    public void ChooseAndClear_UpdateTheExistingSlotAndUndoExactlyOnce(string kind)
    {
        var editor=Editor(kind); using var inspector=new TemplateInspector(); inspector.Display(editor);
        var window=new Window{Width=300,Height=850,Content=inspector};window.Show();Pump();
        try
        {
            var field=Field(inspector); Assert.False(field.Clear.IsEnabled); var calls=0;
            Near(265,field.Bounds.Width); Near(12,field.TranslatePoint(default,inspector)!.Value.X);
            inspector.PickResourceAsync=resource=>{calls++;Assert.Equal(kind=="canvas"?InspectorResourceKind.Photo:InspectorResourceKind.Image,resource);return Task.FromResult<string?>("chosen.png");};
            Tap(field.Choose);Pump(); Assert.Equal(1,calls);Assert.Equal("chosen.png",Path(editor));Assert.Equal(2,editor.HistoryCount);
            var slot=kind=="canvas"?WMPosterAssetSlots.FindPrimary(editor.Draft):WMPosterAssetSlots.Find(editor.Draft,WMControlTree.Find(editor.Draft,"NODE")!);
            if(kind!="canvas")Assert.Equal("template:NODE",slot!.DefaultAssetId);
            field=Field(inspector);Assert.True(field.Clear.IsEnabled);Tap(field.Clear);Pump();Assert.Equal("",Path(editor));Assert.Equal(3,editor.HistoryCount);if(kind!="canvas")Assert.Null(slot!.DefaultAssetId);
            Assert.True(editor.Undo());Pump();Assert.Equal("chosen.png",Path(editor));Assert.True(Field(inspector).Clear.IsEnabled);
            Assert.True(editor.Undo());Pump();Assert.Equal("",Path(editor));Assert.False(Field(inspector).Clear.IsEnabled);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public async Task PendingPicker_IsSingleAndCannotMutateAReplacementSelection()
    {
        var editor=Editor("container"); using var inspector=new TemplateInspector();inspector.Display(editor);var errors=new List<string>();inspector.ReportError=errors.Add;
        var window=new Window{Width=300,Height=850,Content=inspector};window.Show();Pump();
        try
        {
            var pending=new TaskCompletionSource<string?>();var calls=0;inspector.PickResourceAsync=_=>{calls++;return pending.Task;};
            var old=Field(inspector);Tap(old.Choose);Tap(old.Choose);Assert.Equal(1,calls);Assert.False(old.Choose.IsEnabled);
            editor.Select(null);Pump();pending.SetResult("late.png");await Task.Yield();Pump();
            Assert.Equal("",((WMContainer)editor.Draft.Children[0]).Path);Assert.Equal("",editor.Draft.Path);Assert.Equal(1,editor.HistoryCount);
            Tap(old.Clear);Tap(old.Choose);Assert.Equal(1,calls);Assert.Empty(errors);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public async Task FailedPicker_CanRetryAndLockedOrDisposedFieldsCannotRun()
    {
        var editor=Editor("logo");using var inspector=new TemplateInspector();inspector.Display(editor);var errors=new List<string>();inspector.ReportError=errors.Add;
        var window=new Window{Width=300,Height=850,Content=inspector};window.Show();Pump();
        try
        {
            var calls=0;inspector.PickResourceAsync=_=>{calls++;return Task.FromException<string?>(new IOException("选择失败"));};
            Tap(Field(inspector).Choose);await Task.Yield();Pump();Assert.Equal(new[]{"选择失败"},errors);Assert.True(Field(inspector).Choose.IsEnabled);
            inspector.PickResourceAsync=_=>{calls++;return Task.FromResult<string?>(null);};Tap(Field(inspector).Choose);Assert.Equal(2,calls);Assert.Equal(1,editor.HistoryCount);
            editor.Mutate("锁定",()=>WMControlTree.Find(editor.Draft,"NODE")!.IsLocked=true,WMTemplateChangeKind.Selection);Pump();var locked=Field(inspector);Assert.False(locked.Choose.IsEffectivelyEnabled);Tap(locked.Choose);Assert.Equal(2,calls);
            editor.Mutate("解锁",()=>WMControlTree.Find(editor.Draft,"NODE")!.IsLocked=false,WMTemplateChangeKind.Selection);Pump();var retired=Field(inspector);inspector.Dispose();Tap(retired.Choose);Assert.Equal(2,calls);
        }
        finally{window.Close();}
    }

    private static InspectorResourceField Field(Control root)=>Assert.Single(root.GetVisualDescendants().OfType<InspectorResourceField>());
    private static void Tap(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static string Path(WMTemplateEditorState editor)=>editor.SelectedControlId is null?editor.Draft.Path:WMControlTree.Find(editor.Draft,editor.SelectedControlId) switch{WMContainer c=>c.Path,WMLogo l=>l.Path,_=>""};
    private static WMTemplateEditorState Editor(string kind)
    {
        var canvas=new WMCanvas{ID="REFERENCE",Name="参照画布",Path="",LayoutSchemaVersion=2,CanvasSizing=new(){Mode=WMCanvasSizingMode.Fixed,ReferenceWidth=800,ReferenceHeight=600}};
        WMPosterAssetSlots.SetPrimaryEnabled(canvas,true);
        if(kind!="canvas"){IWMControl node=kind=="logo"?new WMLogo{Path=""}:new WMContainer{Path=""};node.ID="NODE";node.Style.Position=WMPosition.Absolute;canvas.Children.Add(node);WMPosterAssetSlots.Ensure(canvas,node);}
        var editor=WMTemplateEditorState.Create(canvas);if(kind!="canvas")editor.Select("NODE");return editor;
    }
    private static void Near(double expected,double actual,double tolerance=.6)=>Assert.True(Math.Abs(expected-actual)<=tolerance,$"Expected {expected}, actual {actual}");
    private static void Pump()=>Dispatcher.UIThread.RunJobs();
}
