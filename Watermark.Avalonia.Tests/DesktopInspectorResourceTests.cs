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
    [AvaloniaTheory]
    [InlineData("standard")]
    [InlineData("narrow")]
    [InlineData("wide")]
    [InlineData("locked")]
    public async Task FontRow_MatchesOriginalWebView2GeometryAndKeyboardFocus(string name)
    {
        using var baseline = JsonDocument.Parse(typeof(DesktopInspectorResourceTests).Assembly
            .GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopInspectorFontBrowserBaseline.json")!);
        var reference = baseline.RootElement.GetProperty("cases").EnumerateArray()
            .Single(item => item.GetProperty("name").GetString() == name);
        var canvas = new WMCanvas
        {
            Name = "海报模板",
            LayoutSchemaVersion = 2,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 600, ReferenceHeight = 400 },
            Children =
            [
                new WMContainer
                {
                    ID = "PARENT", Name = "信息条", Style = new() { Position = WMPosition.Absolute },
                    Controls =
                    [
                        new WMText
                        {
                            ID = "TEXT", Name = "底部信息", PNode = new(0, "PARENT"), FontFamily = Global.DefaultFont,
                            Exifs = [new() { Prefix = "信息" }], IsLocked = name == "locked"
                        }
                    ]
                }
            ]
        };
        var editor = WMTemplateEditorState.Create(canvas);
        editor.Select("TEXT");
        using var inspector = new TemplateInspector { FontNames = () => [] };
        inspector.Display(editor);
        var window = new Window { Width = reference.GetProperty("inputWidth").GetDouble(), Height = 800, Content = inspector };
        window.Show();
        Pump();
        try
        {
            var button = Assert.Single(inspector.GetVisualDescendants().OfType<Button>(), item => AutomationProperties.GetName(item) == "导入字体");
            var row = Assert.IsType<Grid>(button.GetVisualParent());
            var select = Assert.Single(row.GetVisualDescendants().OfType<NativeSelect>());
            var trigger = Assert.Single(select.GetVisualDescendants().OfType<Button>(), item => AutomationProperties.GetAutomationId(item) == "native-select-trigger");
            var display = Assert.Single(trigger.GetVisualDescendants().OfType<TextBlock>());
            var caption = Assert.IsAssignableFrom<TextBlock>(button.Content);
            var tint = Assert.Single(button.GetVisualDescendants().OfType<Border>(), item => item.Name == "PART_InteractionTint");
            CheckGeometry();
            Near(reference.GetProperty("opacity").GetDouble(), button.Opacity, .001);
            Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment);
            Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment);
            Assert.Equal(name != "locked", button.IsEffectivelyEnabled);
            Assert.Equal(name != "locked", select.IsEffectivelyEnabled);
            if (name == "standard")
            {
                Assert.True(button.Focus(NavigationMethod.Tab));
                await Task.Delay(270);
                Pump();
                var focus = baseline.RootElement.GetProperty("keyboardFocus");
                Near(focus.GetProperty("opacity").GetDouble(), tint.Opacity, .001);
                Assert.Equal(global::Avalonia.Media.Color.Parse(focus.GetProperty("color").GetString()!),
                    Assert.IsAssignableFrom<ISolidColorBrush>(tint.Background).Color);
                CheckGeometry();
            }
            Assert.Equal(1, editor.HistoryCount);

            void CheckGeometry()
            {
                Check("row", row);
                Check("label", Assert.Single(row.GetVisualDescendants().OfType<TextBlock>(), item => item.Text == "字体"));
                Check("fontSelect", trigger);
                Check("display", display);
                Check("importButton", button);
                Check("importCaption", caption);
            }

            void Check(string role, Control element)
            {
                var position = element.TranslatePoint(default, inspector)!.Value;
                var expected = reference.GetProperty(role);
                var actual = new[] { position.X, position.Y, element.Bounds.Width, element.Bounds.Height };
                for (var index = 0; index < actual.Length; index++)
                {
                    var target = expected[index].GetDouble();
                    Assert.True(Math.Abs(target - actual[index]) <= .6, $"{name}/{role}[{index}]: expected {target}, actual {actual[index]}");
                }
            }
        }
        finally { window.Close(); }
    }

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
    [InlineData("canvas-empty")] [InlineData("canvas-filled")]
    [InlineData("container-empty")] [InlineData("container-filled")] [InlineData("container-locked")]
    [InlineData("logo-empty")] [InlineData("logo-filled")]
    public void ResourceRow_MatchesUnmodifiedOriginalBrowserGeometryAndText(string name)
    {
        using var baseline = JsonDocument.Parse(typeof(DesktopInspectorResourceTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopInspectorResourceBrowserBaseline.json")!);
        var source = baseline.RootElement.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("name").GetString()==name);
        var canvas = name.StartsWith("canvas"); var filled = !name.EndsWith("empty");
        var field = new InspectorResourceField(canvas?"默认主图":"图片", filled?"C:/isolated-reference/一张很长名称的风景照片-example-2026.png":"", canvas?"选择":"资源库", "图片") { IsEnabled = !name.EndsWith("locked") };
        var window = new Window { Width = source.GetProperty("row").GetProperty("width").GetDouble(), Height = 100, Content = new StackPanel { Children = { field } }, UseLayoutRounding = false };
        window.Show(); Pump();
        try
        {
            Near(source.GetProperty("row").GetProperty("height").GetDouble(),field.Bounds.Height);
            Check(field.Caption,source.GetProperty("caption")); Check(field.Detail,source.GetProperty("detail"));
            foreach (var (button,i) in new[]{field.Choose,field.Clear}.Select((b,i)=>(b,i)))
            {
                var original=source.GetProperty("buttons")[i]; CheckBounds(button,original);
                Assert.Equal(28,button.Bounds.Height); Assert.Equal(HorizontalAlignment.Center,button.HorizontalContentAlignment); Assert.Equal(VerticalAlignment.Center,button.VerticalContentAlignment);
                Assert.Equal(original.GetProperty("opacity").GetString()=="1",button.IsEffectivelyEnabled);
                Near(double.Parse(original.GetProperty("opacity").GetString()!,System.Globalization.CultureInfo.InvariantCulture),button.Opacity,.001);
                Near(4,button.CornerRadius.TopLeft); Near(112d/9,button.Padding.Left,.001); Near(112d/9,button.Padding.Right,.001);
                Assert.Equal(0,button.BorderThickness.Top); Assert.Equal(0,Assert.IsAssignableFrom<ISolidColorBrush>(button.Background).Color.A);
                Check(Assert.IsAssignableFrom<TextBlock>(button.Content),source.GetProperty("content")[i]);
            }
            void Check(TextBlock text,JsonElement element)
            {
                Assert.Equal(element.GetProperty("text").GetString(),text.Text); CheckBounds(text,element);
                Near(double.Parse(element.GetProperty("fontSize").GetString()!.Replace("px",""),System.Globalization.CultureInfo.InvariantCulture),text.FontSize);
                Assert.Equal(int.Parse(element.GetProperty("fontWeight").GetString()!), (int)text.FontWeight);
                var rgb=System.Text.RegularExpressions.Regex.Matches(element.GetProperty("color").GetString()!,@"\d+").Select(m=>byte.Parse(m.Value)).ToArray();
                Assert.Equal(global::Avalonia.Media.Color.FromRgb(rgb[0],rgb[1],rgb[2]),Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color);
            }
            void CheckBounds(Control control,JsonElement element)
            {
                var original=element.GetProperty("rect"); var point=control.TranslatePoint(default,field)!.Value;
                Near(original.GetProperty("x").GetDouble(),point.X); Near(original.GetProperty("y").GetDouble(),point.Y);
                Near(original.GetProperty("width").GetDouble(),control.Bounds.Width); Near(original.GetProperty("height").GetDouble(),control.Bounds.Height);
            }
        }
        finally { window.Close(); }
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
