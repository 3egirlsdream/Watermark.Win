using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using System.Text.Json;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeSelectTests
{
    [AvaloniaTheory]
    [InlineData(false)][InlineData(true)]
    public void ParentDisableDuringDetach_DoesNotRebuildDisconnectedVisualsAndReattachRefreshes(bool open)
    {
        var select=Select();var parent=new DisableOnDetach{Child=select};var root=new Grid{Children={parent}};var window=new Window{Width=600,Height=400,Content=root};window.Show();Pump(window);
        try
        {
            select.IsDropDownOpen=open;Pump(window);
            root.Children.Remove(parent);Assert.False(select.IsDropDownOpen);
            select.SelectedIndex=2;select.Dark=true;parent.IsEnabled=true;root.Children.Add(parent);Pump(window);
            var trigger=Trigger(select);Assert.Equal("Winsorized Mean",trigger.GetVisualDescendants().OfType<TextBlock>().Single().Text);Assert.Equal(1,trigger.Opacity);
            Click(trigger);Pump(window);Assert.True(select.IsDropDownOpen);Assert.Equal("rgb(21, 32, 44)",CssColor(trigger.Background!));
        }
        finally{window.Close();}
    }
    private sealed class DisableOnDetach:Border
    {
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e){IsEnabled=false;base.OnDetachedFromVisualTree(e);}
    }

    [AvaloniaTheory]
    [InlineData("closed-240")][InlineData("open-240")][InlineData("selected-240")][InlineData("narrow-140")][InlineData("wide-340")][InlineData("dark-240")]
    [InlineData("disabled-240")][InlineData("readonly-240")][InlineData("empty-240")][InlineData("many-240")][InlineData("touch-240")][InlineData("focus-240")][InlineData("content-240")]
    public void Presentation_MatchesOriginalBrowser(string name)
    {
        using var json=JsonDocument.Parse(typeof(NativeSelectTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopSelectBrowserBaseline.json")!);
        var original=json.RootElement.GetProperty("cases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==name).GetProperty("elements");
        var select=Select();select.Width=double.NaN;select.Dark=name.StartsWith("dark");select.IsEnabled=!name.StartsWith("disabled");select.ReadOnly=name.StartsWith("readonly");select.TouchStyle=name.StartsWith("touch");
        if(name.StartsWith("selected"))select.SelectedIndex=2;
        if(name.StartsWith("empty")){select.ItemsSource=Array.Empty<Option>();select.SelectedIndex=-1;}
        if(name.StartsWith("many")){select.ItemsSource=Enumerable.Range(0,12).Select(i=>new Option(i,i<4?new[]{"最大值 Maximum","变亮 Lighten","Winsorized Mean","Sigma-Clipped Mean"}[i]:$"选项 {i+1}")).ToArray();select.SelectedIndex=11;}
        if(name.StartsWith("content"))select=new NativeSelect {ItemsSource=select.ItemsSource,SelectedIndex=0,ContentBoxLayout=true,Height=34,Margin=new(0,0,-18,0)};
        Popup? popup=null;select.TemplateApplied+=(_,e)=>popup=e.NameScope.Find<Popup>("PART_Popup");
        var label=new TextBlock{Text="合成算法",Height=13.5,LineHeight=13.5,FontSize=9};
        var root=new StackPanel{Width=int.Parse(name.Split('-')[1]),Margin=new(24),Spacing=5,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,Children={label,select}};
        var window=new Window{Width=1280,Height=650,Content=root};window.Show();window.UpdateLayout();
        try
        {
            if(!name.StartsWith("closed")&&!name.StartsWith("disabled")&&!name.StartsWith("readonly")&&!name.StartsWith("focus"))Click(Trigger(select));
            if(name.StartsWith("focus"))Trigger(select).Focus(NavigationMethod.Tab);
            Pump(window);if(name.StartsWith("many")){popup!.Child!.GetVisualDescendants().OfType<ScrollViewer>().Single().ScrollToEnd();Pump(window);}
            var trigger=Trigger(select);var text=trigger.GetVisualDescendants().OfType<TextBlock>().Single();
            var items=popup!.IsOpen?popup.Child!.GetVisualDescendants().OfType<Button>().Where(b=>AutomationProperties.GetAutomationId(b)=="native-select-option").ToArray():[];
            var map=new Dictionary<string,Control[]> { [".wm-select"]=[root],[".wm-select__label"]=[label],[".wm-select__trigger"]=[trigger],[".wm-select__trigger > span"]=[text],[".wm-select__trigger .wm-icon"]=trigger.GetVisualDescendants().OfType<PhosphorIcon>().Cast<Control>().ToArray(),[".wm-select__options"]=popup.IsOpen?[popup.Child!]:[],[".wm-select__options button"]=items,[".wm-select__options button > span"]=items.SelectMany(b=>b.GetVisualDescendants().OfType<TextBlock>()).Cast<Control>().ToArray(),[".wm-select__options .is-selected"]=items.Where((_,i)=>i==select.SelectedIndex).Cast<Control>().ToArray(),[".wm-select__options .wm-icon"]=popup.IsOpen?popup.Child!.GetVisualDescendants().OfType<PhosphorIcon>().Cast<Control>().ToArray():[] };
            var failures=new List<string>();var measured=new Dictionary<string,object[]>();
            foreach(var (selector,controls) in map)
            {
                var expected=original.GetProperty(selector).EnumerateArray().ToArray();var actual=controls.Select(c=>new Rect(c.TranslatePoint(default,window)!.Value,c.Bounds.Size)).ToArray();measured[selector]=actual.Select(r=>(object)new{r.X,r.Y,r.Width,r.Height}).ToArray();
                if(expected.Length!=actual.Length){failures.Add($"{selector}: count {actual.Length}/{expected.Length}");continue;}
                for(var i=0;i<actual.Length;i++)foreach(var(axis,value)in new[]{("x",actual[i].X),("y",actual[i].Y),("width",actual[i].Width),("height",actual[i].Height)})if(Math.Abs(value-expected[i].GetProperty("rect").GetProperty(axis).GetDouble())>.6)failures.Add($"{selector}[{i}].{axis}: {value:F4} / {expected[i].GetProperty("rect").GetProperty(axis)}");
            }
            File.WriteAllText(Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../..")),$"artifacts/test-results/native-select-geometry-{name}.json"),JsonSerializer.Serialize(new{name,measured,failures}));Assert.True(failures.Count==0,string.Join(Environment.NewLine,failures));
            Assert.Equal(original.GetProperty(".wm-select__trigger > span")[0].GetProperty("text").GetString(),text.Text);
            Assert.Equal(VerticalAlignment.Center,trigger.VerticalContentAlignment);
            Assert.Equal(original.GetProperty(".wm-select__trigger")[0].GetProperty("background").GetString(),CssColor(trigger.Background!));
            Assert.Equal(original.GetProperty(".wm-select__trigger")[0].GetProperty("color").GetString(),CssColor(text.Foreground!));
            Assert.Equal(name.StartsWith("disabled")||name.StartsWith("readonly")?.55:1,trigger.Opacity);
            for(var i=0;i<items.Length;i++)
            {
                var expected=original.GetProperty(".wm-select__options button")[i];var t=items[i].GetVisualDescendants().OfType<TextBlock>().Single();
                Assert.Equal(expected.GetProperty("color").GetString(),CssColor(t.Foreground!));
                Assert.Equal(double.Parse(expected.GetProperty("fontSize").GetString()![..^2]),t.FontSize);
                Assert.Equal(int.Parse(expected.GetProperty("fontWeight").GetString()!),(int)t.FontWeight);
                Assert.Equal(expected.GetProperty("text").GetString(),t.Text);
            }
            if(name.StartsWith("focus"))
            {
                var outline=Assert.IsType<Border>(trigger.FocusAdorner!.Build());Assert.Equal(new Thickness(2),outline.BorderThickness);Assert.Equal(new Thickness(-4),outline.Margin);Assert.Equal("#4d176fd1",((ISolidColorBrush)outline.BorderBrush!).Color.ToString());
            }
        }
        finally{window.Close();}
    }
    private static string CssColor(IBrush brush){var c=((ISolidColorBrush)brush).Color;return $"rgb({c.R}, {c.G}, {c.B})";}
    private static void Pump(Window window){global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();window.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
    private sealed record Option(int Value,string Label) { public override string ToString()=>Label; }
    private static NativeSelect Select()=>new() { ItemsSource=new[]{new Option(0,"最大值 Maximum"),new Option(1,"变亮 Lighten"),new Option(2,"Winsorized Mean"),new Option(3,"Sigma-Clipped Mean")},SelectedIndex=0,Width=240 };
    private static Button Trigger(NativeSelect select)=>select.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="native-select-trigger");
    private static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public void InspectorScrollStyle_CannotCollapsePopupHorizontalTrack()
    {
        var view=new MultiFrameControls();view.Present(DesktopMultiInspectorTests.State("advanced-340-820"));var window=new Window{Width=340,Height=820,Content=view};window.Show();Pump(window);
        try
        {
            Click(view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="高级设置"));Pump(window);
            var select=view.GetVisualDescendants().OfType<NativeSelect>().Single(s=>AutomationProperties.GetName(s)=="多帧合成算法");Click(Trigger(select));Pump(window);
            var popup=select.GetVisualDescendants().OfType<Popup>().Single();var bar=popup.Child!.GetVisualDescendants().OfType<ScrollBar>().Single(b=>b.Orientation==Orientation.Horizontal);
            Assert.True(bar.IsEffectivelyVisible);Assert.Equal(10,bar.Bounds.Height);Assert.True(bar.Bounds.Width>=popup.Child.Bounds.Width-12,$"{bar.Bounds.Width}/{popup.Child.Bounds.Width}");
            var scroll=popup.Child.GetVisualDescendants().OfType<ScrollViewer>().Single();Assert.True(scroll.Extent.Width>scroll.Viewport.Width);scroll.Offset=new Vector(scroll.Extent.Width-scroll.Viewport.Width,0);Pump(window);Assert.True(scroll.Offset.X>0);
        }
        finally{window.Close();}
    }

    [AvaloniaTheory]
    [InlineData(false)][InlineData(true)]
    public void RealPointerAndKeyboard_CommitOnceAndDismissWithoutChangingOnFocus(bool touch)
    {
        var select=Select();select.TouchStyle=touch;Popup? popup=null;select.TemplateApplied+=(_,e)=>popup=e.NameScope.Find<Popup>("PART_Popup");
        select.HorizontalAlignment=HorizontalAlignment.Left;select.VerticalAlignment=VerticalAlignment.Top;select.Margin=new(24);
        var window=new Window{Width=500,Height=400,Content=select};window.Show();Pump(window);
        void Tap(Control c)
        {
            var p=c.TranslatePoint(new(c.Bounds.Width/2,c.Bounds.Height/2),window)!.Value;
            if(touch)
            {
                using var pointer=new Pointer(Pointer.GetNextFreeId(),PointerType.Touch,true);
                c.RaiseEvent(new PointerPressedEventArgs(c,pointer,window,p,0,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None));
                c.RaiseEvent(new PointerReleasedEventArgs(c,pointer,window,p,1,new PointerPointProperties(),KeyModifiers.None,MouseButton.Left));
            }
            else{window.MouseDown(p,MouseButton.Left);window.MouseUp(p,MouseButton.Left);}Pump(window);
        }
        void Key(PhysicalKey key){window.KeyPressQwerty(key,RawInputModifiers.None);window.KeyReleaseQwerty(key,RawInputModifiers.None);Pump(window);}
        try
        {
            var changes=0;select.SelectionChanged+=(_,_)=>changes++;
            Tap(Trigger(select));Assert.True(select.IsDropDownOpen);
            var row=popup!.Child!.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="变亮 Lighten");Tap(row);Assert.Equal(1,select.SelectedIndex);Assert.False(select.IsDropDownOpen);Assert.Equal(1,changes);
            Trigger(select).Focus(NavigationMethod.Tab);Key(PhysicalKey.Enter);Assert.True(select.IsDropDownOpen);
            Key(PhysicalKey.End);Assert.Equal(1,select.SelectedIndex);Assert.True(popup.Child!.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="Sigma-Clipped Mean").IsFocused);
            Key(PhysicalKey.Enter);Assert.Equal(3,select.SelectedIndex);Assert.False(select.IsDropDownOpen);Assert.Equal(2,changes);
            Tap(Trigger(select));Assert.True(select.IsDropDownOpen);window.MouseDown(new(450,350),MouseButton.Left);window.MouseUp(new(450,350),MouseButton.Left);Pump(window);Assert.False(select.IsDropDownOpen);Assert.Equal(2,changes);
            Tap(Trigger(select));Assert.True(select.IsDropDownOpen);Key(PhysicalKey.Escape);Assert.False(select.IsDropDownOpen);Assert.True(Trigger(select).IsFocused);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void Selection_ClosesReopensAndEscapePreservesTypedValue()
    {
        var select=Select();Popup? popup=null;select.TemplateApplied+=(_,e)=>popup=e.NameScope.Find<Popup>("PART_Popup");
        var window=new Window { Width=500,Height=400,Content=select };window.Show();window.UpdateLayout();
        try
        {
            var changes=0;select.SelectionChanged+=(_,_)=>changes++;
            Click(Trigger(select));window.UpdateLayout();Assert.True(select.IsDropDownOpen);Assert.True(popup!.IsOpen);
            var buttons=popup.Child!.GetVisualDescendants().OfType<Button>().ToArray();Assert.Equal(4,buttons.Length);
            Click(buttons[2]);Assert.Equal(new Option(2,"Winsorized Mean"),select.SelectedItem);Assert.False(select.IsDropDownOpen);Assert.Equal(1,changes);
            Click(Trigger(select));Assert.True(select.IsDropDownOpen);Click(buttons[2]);Assert.False(select.IsDropDownOpen);Assert.Equal(1,changes);
            Trigger(select).Focus();window.KeyPressQwerty(PhysicalKey.ArrowDown,RawInputModifiers.None);window.KeyReleaseQwerty(PhysicalKey.ArrowDown,RawInputModifiers.None);
            Assert.True(select.IsDropDownOpen);Assert.Equal(2,select.SelectedIndex);
            window.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);window.KeyReleaseQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            Assert.False(select.IsDropDownOpen);Assert.Equal(2,select.SelectedIndex);Assert.Equal(1,changes);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ReplacedItems_DisabledReadonlyHiddenAndDetachedRejectStaleSelection()
    {
        var select=Select();Popup? popup=null;select.TemplateApplied+=(_,e)=>popup=e.NameScope.Find<Popup>("PART_Popup");
        var owner=new Border { Child=select };var window=new Window { Width=500,Height=400,Content=owner };window.Show();window.UpdateLayout();
        try
        {
            Click(Trigger(select));window.UpdateLayout();var stale=popup!.Child!.GetVisualDescendants().OfType<Button>().Last();
            select.ItemsSource=new[]{new Option(7,"新选项")};select.SelectedIndex=0;Click(stale);Assert.False(select.IsDropDownOpen);Assert.Equal(7,((Option)select.SelectedItem!).Value);
            Click(Trigger(select));select.ReadOnly=true;Assert.False(select.IsDropDownOpen);Click(Trigger(select));Assert.False(select.IsDropDownOpen);select.ReadOnly=false;
            Click(Trigger(select));select.IsEnabled=false;Assert.False(select.IsDropDownOpen);Click(stale);Assert.Equal(7,((Option)select.SelectedItem!).Value);select.IsEnabled=true;
            Click(Trigger(select));owner.IsVisible=false;Assert.False(select.IsDropDownOpen);owner.IsVisible=true;
            Click(Trigger(select));owner.Child=null;Assert.False(select.IsDropDownOpen);Click(stale);Assert.Equal(7,((Option)select.SelectedItem!).Value);
        }
        finally { window.Close(); }
    }
}
