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
            var lightBackground = Assert.IsAssignableFrom<ISolidColorBrush>(Trigger(select).Background).Color;
            select.IsDropDownOpen=open;Pump(window);
            root.Children.Remove(parent);Assert.False(select.IsDropDownOpen);
            select.SelectedIndex=2;select.Dark=true;parent.IsEnabled=true;root.Children.Add(parent);Pump(window);
            var trigger=Trigger(select);Assert.Equal("Winsorized Mean",trigger.GetVisualDescendants().OfType<TextBlock>().Single().Text);Assert.Equal(1,trigger.Opacity);
            Click(trigger);Pump(window);Assert.True(select.IsDropDownOpen);Assert.NotEqual(lightBackground, Assert.IsAssignableFrom<ISolidColorBrush>(trigger.Background).Color);
        }
        finally{window.Close();}
    }
    private sealed class DisableOnDetach:Border
    {
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e){IsEnabled=false;base.OnDetachedFromVisualTree(e);}
    }

    private static void Pump(Window window){global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();window.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
    private sealed record Option(int Value,string Label) { public override string ToString()=>Label; }
    private static NativeSelect Select()=>new() { ItemsSource=new[]{new Option(0,"最大值 Maximum"),new Option(1,"变亮 Lighten"),new Option(2,"Winsorized Mean"),new Option(3,"Sigma-Clipped Mean")},SelectedIndex=0,Width=240 };
    private static Button Trigger(NativeSelect select)=>select.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="native-select-trigger");
    private static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void GalleryGroupingPopup_FitsEveryOptionWithoutScrollBars(bool overflow)
    {
        var strip = new DesktopMediaStrip();
        var window = new Window { Width = overflow ? 900 : 1280, Height = 600, Content = strip };
        window.Show();
        Pump(window);
        try
        {
            Visual host = strip;
            if (overflow)
            {
                Tap(strip.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetAutomationId(button) == "desktop-media-more"));
                host = strip.GetVisualDescendants().OfType<Popup>().Single(popup => popup.IsOpen).Child!;
            }

            var select = host.GetVisualDescendants().OfType<NativeSelect>()
                .Single(control => AutomationProperties.GetName(control) == "分组依据");
            Tap(Trigger(select));
            Assert.True(select.IsDropDownOpen);

            var popup = Assert.IsAssignableFrom<Control>(select.GetVisualDescendants().OfType<Popup>().Single().Child);
            var scroll = popup.GetVisualDescendants().OfType<ScrollViewer>().Single();
            Assert.DoesNotContain(scroll.GetVisualDescendants().OfType<ScrollBar>(), bar => bar.IsEffectivelyVisible);
            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 0.01);
            Assert.True(scroll.Extent.Height <= scroll.Viewport.Height + 0.01);

            var rows = scroll.GetVisualDescendants().OfType<Button>().ToArray();
            Assert.Equal(select.Items.Cast<string>(), rows.Select(row => AutomationProperties.GetName(row)));
            Assert.All(rows, row =>
            {
                var label = row.GetVisualDescendants().OfType<NativeCssTextBlock>().Single();
                Assert.DoesNotContain(label.TextLayout.TextLines, line => line.HasCollapsed);
            });

            Tap(rows[^1]);
            Assert.Equal(PhotoGroup.Lens, strip.Options.Group);
            Assert.False(select.IsDropDownOpen);
        }
        finally { window.Close(); }

        void Tap(Control control)
        {
            var center = new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
            var point = control.TranslatePoint(center, window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Pump(window);
        }
    }

    [AvaloniaFact]
    public void InspectorScrollStyle_CannotCollapsePopupHorizontalTrack()
    {
        var view=new MultiFrameControls();view.Present(DesktopMultiInspectorTests.State("advanced-340-820"));var window=new Window{Width=340,Height=820,Content=view};window.Show();Pump(window);
        try
        {
            Click(view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="高级设置"));Pump(window);
            var select=view.GetVisualDescendants().OfType<NativeSelect>().Single(s=>AutomationProperties.GetName(s)=="多帧合成算法");Click(Trigger(select));Pump(window);
            var popup=select.GetVisualDescendants().OfType<Popup>().Single();var popupContent = Assert.IsAssignableFrom<Control>(popup.Child);
            var bar=popupContent.GetVisualDescendants().OfType<ScrollBar>().Single(b=>b.Orientation==Orientation.Horizontal);
            Assert.True(bar.IsEffectivelyVisible);Assert.Equal(10,bar.Bounds.Height);Assert.True(bar.Bounds.Width > bar.Bounds.Height);
            var scroll=popupContent.GetVisualDescendants().OfType<ScrollViewer>().Single();Assert.True(scroll.Extent.Width>scroll.Viewport.Width);scroll.Offset=new Vector(scroll.Extent.Width-scroll.Viewport.Width,0);Pump(window);Assert.True(scroll.Offset.X>0);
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
