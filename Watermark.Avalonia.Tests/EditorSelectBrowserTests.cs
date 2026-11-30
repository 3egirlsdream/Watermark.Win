using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class EditorSelectBrowserTests
{
    [AvaloniaTheory]
    [InlineData("mac-font-340")][InlineData("mac-missing-340")][InlineData("mac-bind-340")][InlineData("content-980")][InlineData("style-240")][InlineData("style-missing-240")]
    [InlineData("touch-mac-font-390")][InlineData("touch-mac-missing-390")][InlineData("touch-mac-bind-390")][InlineData("touch-content-390")][InlineData("touch-style-240")][InlineData("touch-style-missing-240")]
    public void AdoptedControls_MatchOriginalOptionsStylesAndInternalLayout(string name)
    {
        using var json=JsonDocument.Parse(typeof(EditorSelectBrowserTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.EditorSelectBrowserBaseline.json")!);
        var sample=json.RootElement.GetProperty("cases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==name);var mobile=name.StartsWith("touch");
        var text=new WMText{ID="TEXT",Style=new(){Position=WMPosition.Absolute},FontFamily=name.Contains("missing")?"missing-old-font.ttf":Global.DefaultFont,BindedContainerId=name.Contains("content")?"removed":"B",Exifs=[new(){Key="DateTimeOriginal",DateTimeFormat="yyyy/MM/dd",SeparatorAfter=" / ",ValueStyle=new(){Enabled=name.Contains("style"),FontFamily=name.Contains("missing")?"missing-old-font.ttf":"first.ttf"}}]};
        Control host;IDisposable lifetime;
        if(name.Contains("mac-"))
        {
            var canvas=new WMCanvas{ID="CANVAS",LayoutSchemaVersion=2,CanvasSizing=new(){Mode=WMCanvasSizingMode.Fixed,ReferenceWidth=600,ReferenceHeight=400}};
            canvas.Children.Add(new WMContainer{ID="A",Name="照片 A",Style=new(){Position=WMPosition.Absolute}});canvas.Children.Add(new WMContainer{ID="B",Name="照片 B",Style=new(){Position=WMPosition.Absolute}});canvas.Children.Add(text);
            var editor=WMTemplateEditorState.Create(canvas);editor.Select("TEXT");var inspector=new TemplateInspector{MobileStyle=mobile,FontNames=()=>[],SectionFilter=name.Contains("bind")?WMTemplateMobileInspectorSection.TextFormat:WMTemplateMobileInspectorSection.TextTypography};inspector.Display(editor);host=inspector;lifetime=inspector;
        }
        else
        {
            var view=new TextContentEditor(text,new Dictionary<string,string>{{"A","照片 A"},{"B","照片 B"}},["first.ttf","second.otf"],mobile);host=view;lifetime=view;
        }
        var window=new Window{Width=name.Contains("mac-")?(mobile?390:340):980,Height=2000,Content=host};window.Show();Pump(window);
        try
        {
            if(name.Contains("style")){host.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="片段样式覆盖").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(window);}
            var failures=new List<string>();var measured=new List<object>();
            foreach(var original in sample.GetProperty("controls").EnumerateArray())
            {
                var aria=original.GetProperty("trigger").GetProperty("aria").GetString();var select=host.GetVisualDescendants().OfType<NativeSelect>().Single(s=>s.IsEffectivelyVisible&&AutomationProperties.GetName(s)==(aria=="关联容器"&&!mobile?"关联数据源":aria));var trigger=select.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="native-select-trigger");
                var sourceRoot=Rect(original.GetProperty("trigger").GetProperty("rect"));
                // Compare control internals at the original caller width; this does not verify the outer editor layout.
                select.Width=sourceRoot.Width;select.HorizontalAlignment=global::Avalonia.Layout.HorizontalAlignment.Left;Pump(window);
                trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(window);var popup=select.GetVisualDescendants().OfType<Popup>().Single();
                var actualRoot=new Rect(trigger.TranslatePoint(default,window)!.Value,trigger.Bounds.Size);
                void Compare(string role,Control control,JsonElement expected)
                {
                    var actual=new Rect(control.TranslatePoint(default,window)!.Value,control.Bounds.Size);var source=Rect(expected.GetProperty("rect"));
                    var values=new[]{("leftInset",actual.Left-actualRoot.Left,source.Left-sourceRoot.Left),("rightInset",actualRoot.Right-actual.Right,sourceRoot.Right-source.Right),("topInset",actual.Top-actualRoot.Top,source.Top-sourceRoot.Top),("height",actual.Height,source.Height)};
                    foreach(var(axis,value,want)in values)if(Math.Abs(value-want)>.6)failures.Add($"{aria}.{role}.{axis}: {value:F3}/{want:F3}");
                    measured.Add(new{aria,role,rect=actual,values=values.Select(v=>new{axis=v.Item1,actual=v.Item2,expected=v.Item3})});
                }
                Compare("trigger",trigger,original.GetProperty("trigger"));Compare("popup",popup.Child!,original.GetProperty("popup"));
                var caption=trigger.GetVisualDescendants().OfType<TextBlock>().Single();Assert.Equal(original.GetProperty("triggerText").GetProperty("text").GetString(),caption.Text);Assert.Equal(original.GetProperty("triggerText").GetProperty("color").GetString(),Css(caption.Foreground!));
                var options=popup.Child!.GetVisualDescendants().OfType<Button>().Where(b=>AutomationProperties.GetAutomationId(b)=="native-select-option").ToArray();var expectedOptions=original.GetProperty("options").EnumerateArray().ToArray();Assert.Equal(expectedOptions.Length,options.Length);
                for(var i=0;i<options.Length;i++)
                {
                    Compare($"option-{i}",options[i],expectedOptions[i]);var label=options[i].GetVisualDescendants().OfType<TextBlock>().Single();Assert.Equal(expectedOptions[i].GetProperty("text").GetString(),label.Text);Assert.Equal(expectedOptions[i].GetProperty("color").GetString(),Css(label.Foreground!));Assert.Equal(expectedOptions[i].GetProperty("fontWeight").GetString(),((int)label.FontWeight).ToString());Assert.Equal(expectedOptions[i].GetProperty("fontSize").GetString(),$"{label.FontSize}px");
                }
                select.IsDropDownOpen=false;Pump(window);
            }
            File.WriteAllText(Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../..")),$"artifacts/test-results/editor-select-geometry-{name}.json"),JsonSerializer.Serialize(new{name,callerWidthMatchedForInternalComparison=true,outerEditorLayoutVerified=false,measured,failures}));Assert.True(failures.Count==0,string.Join(Environment.NewLine,failures));
        }
        finally{lifetime.Dispose();window.Close();}
    }
    private static Rect Rect(JsonElement r)=>new(r.GetProperty("x").GetDouble(),r.GetProperty("y").GetDouble(),r.GetProperty("width").GetDouble(),r.GetProperty("height").GetDouble());
    private static string Css(IBrush brush){var c=((ISolidColorBrush)brush).Color;return $"rgb({c.R}, {c.G}, {c.B})";}
    private static void Pump(Window window){global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();window.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
}
