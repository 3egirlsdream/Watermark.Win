using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;
using System.Text.Json;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTextContentDialogTests
{
    [AvaloniaTheory]
    [InlineData(1280,850,980,760)]
    [InlineData(900,600,846,540)]
    [InlineData(1100,300,980,270)]
    [InlineData(720,500,672,450)]
    [InlineData(640,500,592,450)]
    public async Task ClientSizedDialog_ResizesAndKeepsHeaderInsideShortViewport(double width,double height,double expectedWidth,double expectedHeight)
    {
        await using var scene = new Scene(width,height);
        AssertFrame(expectedWidth,expectedHeight);
        Assert.Empty(scene.Window.OwnedWindows);
        var before=scene.Dialog.Form.CopyEntries();
        scene.Window.Width=1000;scene.Window.Height=400;Pump(scene.Window);
        AssertFrame(940,360);
        Assert.Equal(before.Count,scene.Dialog.Form.Entries.Count);
        Assert.Equal(before[0].Prefix,scene.Dialog.Form.Entries[0].Prefix);
        void AssertFrame(double w,double h)
        {
            var frame=scene.Frame;
            Assert.Equal(w,frame.Bounds.Width,5);Assert.Equal(h,frame.Bounds.Height,5);
            Assert.Equal((scene.Window.ClientSize.Width-w)/2,frame.Bounds.X,5);Assert.Equal((scene.Window.ClientSize.Height-h)/2,frame.Bounds.Y,5);
            Assert.DoesNotContain(scene.Dialog.Form.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "取消");
            var doneButton = scene.Dialog.Form.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "完成");
            var closeButton = scene.Dialog.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "关闭");
            foreach (var button in new[] { doneButton, closeButton })
            {
                Assert.True(new Rect(default,frame.Bounds.Size).Contains(new Rect(button.TranslatePoint(default,frame)!.Value,button.Bounds.Size)));
            }
        }
    }

    [AvaloniaFact]
    public async Task PersistentScrimAndTab_KeepBackgroundInactiveRestoreFocusAndDoNotStealAnAlreadyFocusedInput()
    {
        await using var scene=new Scene(pump:false);
        var input=scene.Dialog.Form.GetVisualDescendants().OfType<TextBox>().Single(t=>AutomationProperties.GetName(t)=="自定义文字");
        input.Focus();Pump(scene.Window);Assert.True(input.IsFocused);
        Assert.False(scene.Background.IsHitTestVisible);Assert.True(scene.Background.IsEnabled);
        for(var i=0;i<30;i++)
        {
            scene.Window.KeyPressQwerty(PhysicalKey.Tab,i%2==0?RawInputModifiers.None:RawInputModifiers.Shift);
            scene.Window.KeyReleaseQwerty(PhysicalKey.Tab,i%2==0?RawInputModifiers.None:RawInputModifiers.Shift);Pump(scene.Window);
            var focused=Assert.IsAssignableFrom<Control>(scene.Window.FocusManager!.GetFocusedElement());
            Assert.True(ReferenceEquals(focused,scene.Frame)||focused.GetVisualAncestors().Contains(scene.Frame));
        }
        scene.Window.MouseDown(new Point(2,2),MouseButton.Left);scene.Window.MouseUp(new Point(2,2),MouseButton.Left);Pump(scene.Window);
        Assert.True(scene.Dialog.IsOpen);Assert.Equal(0,scene.Clicks);
        input.Focus();scene.Window.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);scene.Window.KeyReleaseQwerty(PhysicalKey.Escape,RawInputModifiers.None);Pump(scene.Window);
        Assert.True(scene.Dialog.IsOpen);Assert.True(input.IsFocused);
        scene.Prior.Focus();Pump(scene.Window);Assert.True(scene.Frame.IsFocused);
        await scene.Dialog.DisposeAsync();Pump(scene.Window);
        Assert.False(await scene.Dialog.Result);Assert.True(scene.Prior.IsFocused);Assert.True(scene.Background.IsHitTestVisible);
    }

    [AvaloniaTheory]
    [InlineData(982, 625)]
    [InlineData(982, 480)]
    [InlineData(720, 480)]
    public async Task TabFromFrame_EntersHeaderAndComposerAndWrapsWithoutLeavingDialog(double width, double height)
    {
        await using var scene = new Scene(width, height);
        Assert.True(scene.Frame.IsFocused);

        var close = TabTo(scene, "关闭");
        var last = Tab(RawInputModifiers.Shift);
        Assert.Contains(scene.Frame, last.GetVisualAncestors());
        Assert.Same(close, Tab());
        var done = TabTo(scene, "完成");
        var literal = Assert.IsType<TextBox>(TabTo(scene, "自定义文字"));
        literal.SelectAll();
        scene.Window.KeyTextInput("PHOTO");
        Pump(scene.Window);
        Assert.Equal("PHOTO", scene.Dialog.Form.PreviewText);
        Assert.Equal("PHOTO", scene.Dialog.Form.CopyEntries()[0].Prefix);
        Assert.Same(done, TabTo(scene, "完成", RawInputModifiers.Shift));
        scene.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        scene.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Pump(scene.Window);
        Assert.True(await scene.Dialog.Result.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.True(scene.Prior.IsFocused);

        Control Tab(RawInputModifiers modifiers = RawInputModifiers.None) => PressTab(scene, modifiers);
    }

    [AvaloniaTheory]
    [InlineData(625)]
    [InlineData(480)]
    public async Task OpenSeparatorChoice_UsesTabOrderBeforeContinuingToSearch(double height)
    {
        await using var scene = new Scene(982, height, includeModel: true);
        var choice = scene.Dialog.Form.GetVisualDescendants().OfType<NativeSelect>()
            .Single(control => AutomationProperties.GetName(control) == "片段后");
        var trigger = TabTo(scene, "片段后");

        Press(PhysicalKey.Space);
        Assert.True(choice.IsDropDownOpen);
        var first = PressTab(scene);
        Assert.Equal("自动空格", AutomationProperties.GetName(first));
        Assert.Same(trigger, PressTab(scene, RawInputModifiers.Shift));
        Assert.Same(first, PressTab(scene));
        Assert.Equal("紧密连接", AutomationProperties.GetName(PressTab(scene)));
        var last = PressTab(scene);
        Assert.Equal("换行", AutomationProperties.GetName(last));
        var search = PressTab(scene);
        Assert.Equal("搜索照片信息", AutomationProperties.GetName(search));
        Assert.True(choice.IsDropDownOpen);
        Assert.Equal(" ", scene.Dialog.Form.Entries[0].SeparatorAfter);
        Assert.Same(last, PressTab(scene, RawInputModifiers.Shift));
        Press(PhysicalKey.Escape);
        Assert.True(scene.Dialog.IsOpen);
        Assert.False(choice.IsDropDownOpen);
        Assert.True(trigger.IsFocused);
        Assert.Equal(" ", scene.Dialog.Form.Entries[0].SeparatorAfter);

        Press(PhysicalKey.Space);
        Assert.Equal("自动空格", AutomationProperties.GetName(PressTab(scene)));
        Assert.Equal("紧密连接", AutomationProperties.GetName(PressTab(scene)));
        Assert.Equal("换行", AutomationProperties.GetName(PressTab(scene)));
        Press(PhysicalKey.Enter);
        Assert.False(choice.IsDropDownOpen);
        Assert.True(trigger.IsFocused);
        Assert.Equal("\n", scene.Dialog.Form.CopyEntries()[0].SeparatorAfter);
        Assert.Equal("文字参照\nX-T5", scene.Dialog.Form.PreviewText);
        Assert.Same(search, PressTab(scene));

        void Press(PhysicalKey key)
        {
            scene.Window.KeyPressQwerty(key, RawInputModifiers.None);
            scene.Window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Pump(scene.Window);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenSeparatorPopup_MouseWheelAndClickUseTheVisibleRows(bool resize)
    {
        await using var scene = new Scene(982, 480, includeModel: true);
        var form = scene.Dialog.Form;
        var scroll = form.GetVisualDescendants().OfType<ScrollViewer>()
            .Single(control => AutomationProperties.GetAutomationId(control) == "text-content-compose");
        var choice = form.GetVisualDescendants().OfType<NativeSelect>()
            .Single(control => AutomationProperties.GetName(control) == "片段后");
        var trigger = Assert.Single(choice.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetAutomationId(button) == "native-select-trigger");
        trigger.BringIntoView();
        Pump(scene.Window);
        Click(trigger.TranslatePoint(new Rect(trigger.Bounds.Size).Center, scene.Window)!.Value);
        Assert.True(choice.IsDropDownOpen);
        var popup = choice.GetVisualDescendants().OfType<global::Avalonia.Controls.Primitives.Popup>().Single();
        var body = Assert.IsType<Border>(popup.Child);

        if (resize)
        {
            scene.Window.Width = 720;
            Pump(scene.Window);
            Pump(scene.Window);
        }
        var anchor = trigger.TranslatePoint(new Point(0, trigger.Bounds.Height + 5), scene.Window)!.Value;
        var popupPosition = body.TranslatePoint(default, scene.Window)!.Value;
        Assert.Equal(anchor.X, popupPosition.X, 3);
        Assert.Equal(anchor.Y, popupPosition.Y, 3);
        var offset = scroll.Offset.Y;
        scene.Window.MouseWheel(scroll.TranslatePoint(new Point(32, 40), scene.Window)!.Value, new Vector(0, -6));
        Pump(scene.Window);
        Assert.True(choice.IsDropDownOpen);
        Assert.True(scroll.Offset.Y > offset,
            $"Scroll started at {offset} and ended at {scroll.Offset.Y} of {scroll.Extent.Height - scroll.Viewport.Height}. Popup at {body.TranslatePoint(default, scene.Window)}.");
        Assert.Equal(trigger.TranslatePoint(new Point(0, trigger.Bounds.Height + 5), scene.Window),
            body.TranslatePoint(default, scene.Window));

        var clip = Assert.IsType<RectangleGeometry>(body.Clip).Rect;
        var choices = body.GetVisualDescendants().OfType<Button>().Select(button =>
        {
            var bounds = new Rect(button.TranslatePoint(default, body)!.Value, button.Bounds.Size);
            return (Name: AutomationProperties.GetName(button), Visible: clip.Intersect(bounds));
        }).Where(item => item.Visible.Width > 0 && item.Visible.Height > 0).ToArray();
        Assert.NotEmpty(choices);
        var selected = choices.Last();
        Click(body.TranslatePoint(selected.Visible.Center, scene.Window)!.Value);
        Assert.False(choice.IsDropDownOpen);
        Assert.Null(body.Clip);
        var expected = selected.Name switch { "换行" => "\n", "紧密连接" => "", "自动空格" => " ", _ => throw new InvalidOperationException(selected.Name) };
        Assert.Equal(expected, form.Entries[0].SeparatorAfter);
        Assert.True(scene.Dialog.IsOpen);

        void Click(Point point)
        {
            scene.Window.MouseDown(point, MouseButton.Left);
            scene.Window.MouseUp(point, MouseButton.Left);
            Pump(scene.Window);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)][InlineData(true)]
    public async Task OwnerCloseOrDetach_CancelsOnceAndRetiredCompletionCannotCommit(bool closeOwner)
    {
        await using var scene=new Scene();
        if(closeOwner)scene.Window.Close();else scene.Root.Children.Remove(scene.Dialog);Assert.False(await scene.Dialog.Result);
        var button=scene.Dialog.Form.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="完成");
        button.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(await scene.Dialog.Result);Assert.True(scene.Background.IsHitTestVisible);
    }

    private static Control TabTo(Scene scene, string label, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var visited = new HashSet<Control>();
        while (true)
        {
            var focused = PressTab(scene, modifiers);
            Assert.Contains(scene.Frame, focused.GetVisualAncestors());
            if (AutomationProperties.GetName(focused) == label) return focused;
            Assert.True(visited.Add(focused), $"Tab traversal never reached {label}.");
        }
    }

    private static Control PressTab(Scene scene, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        scene.Window.KeyPressQwerty(PhysicalKey.Tab, modifiers);
        scene.Window.KeyReleaseQwerty(PhysicalKey.Tab, modifiers);
        Pump(scene.Window);
        return Assert.IsAssignableFrom<Control>(scene.Window.FocusManager!.GetFocusedElement());
    }

    private static void Pump(Window window){Dispatcher.UIThread.RunJobs();window.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
    private sealed class Scene:IAsyncDisposable
    {
        public Window Window{get;}public Grid Root{get;}public Grid Background{get;}public Button Prior{get;}public DesktopTextContentDialog Dialog{get;}public int Clicks;
        public Control Frame=>Dialog.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)=="desktop-text-content-frame");
        public Scene(double width=1100,double height=850,bool pump=true,bool includeModel=false)
        {
            Prior=new Button{Content="背景"};Prior.Click+=(_,_)=>Clicks++;
            Background=new Grid{Children={Prior}};Root=new Grid{Children={Background},Focusable=true};Window=new Window{Width=width,Height=height,Content=Root,UseLayoutRounding=false};Window.Show();Prior.Focus();
            var text = new WMText { Exifs = [new() { Prefix = includeModel ? "文字参照" : "文字", SeparatorAfter = includeModel ? " " : "" }] };
            if (includeModel) text.Exifs.Add(new() { Key = "Model", Value = "CAMERA", SeparatorAfter = "" });
            Dialog=new(Window,Background,new TextContentEditor(text,fontNames:[]));Root.Children.Add(Dialog);Window.UpdateLayout();if(pump)Pump(Window);
        }
        public async ValueTask DisposeAsync(){await Dialog.DisposeAsync();Window.Close();}
    }
}
