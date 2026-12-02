using System.Text.Json;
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
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopNewTemplateDialogTests
{
    [AvaloniaTheory]
    [InlineData("desktop-initial")][InlineData("desktop-short-initial")]
    public async Task OriginalDialogBoundsAndScrim_MatchAndShortBodyKeepsActionsVisible(string name)
    {
        using var baseline=JsonDocument.Parse(typeof(DesktopNewTemplateDialogTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopNewTemplateDialogBaseline.json")!);
        var sample=baseline.RootElement.GetProperty("cases").EnumerateArray().Single(s=>s.GetProperty("name").GetString()==name);
        await using var scene=new Scene(sample.GetProperty("viewport").GetProperty("width").GetDouble(),sample.GetProperty("viewport").GetProperty("height").GetDouble());
        var frame=scene.Frame;var rect=new Rect(frame.TranslatePoint(default,scene.Window)!.Value,frame.Bounds.Size);var expected=sample.GetProperty("dialog");
        foreach(var (axis,value)in new[]{("x",rect.X),("y",rect.Y),("width",rect.Width),("height",rect.Height)})Assert.InRange(Math.Abs(value-expected.GetProperty(axis).GetDouble()),0,.02);
        var brush=Assert.IsType<SolidColorBrush>(scene.Dialog.Background);Assert.Equal(Colors.Black,brush.Color);Assert.Equal(.32,brush.Opacity);
        Assert.True(frame.IsFocused);Assert.True(scene.Background.IsEnabled);Assert.False(scene.Background.IsHitTestVisible);
        var footer=scene.Id("new-template-footer");var footerRect=new Rect(footer.TranslatePoint(default,scene.Window)!.Value,footer.Bounds.Size);Assert.True(rect.Contains(footerRect));
        var scroll=Assert.IsType<ScrollViewer>(scene.Id("new-template-scroll"));
        if(name.Contains("short")){Assert.True(scroll.Extent.Height>scroll.Viewport.Height);scroll.ScrollToEnd();Pump(scene.Window);Assert.True(scroll.Offset.Y>0);Assert.True(rect.Contains(new Rect(footer.TranslatePoint(default,scene.Window)!.Value,footer.Bounds.Size)));}
        else Assert.Equal(0,scroll.Offset.Y);
        // Original short MDialog has a 270px outer bound with an overflowing 445px card.
        // Native keeps those outer coordinates and bounds the body to preserve access to actions.
    }

    [AvaloniaFact]
    public async Task Tab_VisitsTheCanvasOptionsAndCanCreateAFixedTemplateWithOnlyTheKeyboard()
    {
        WMNewPosterTemplateOptions? options = null;
        await using var scene = new Scene(width: 982, height: 480, create: (value, _) =>
        {
            options = value;
            return Task.FromResult(new WMLocalTemplateResult(WMTemplateMarketplaceStatus.Succeeded, "keyboard-template"));
        });
        var form = scene.Dialog.Form;
        var policy = Select("画布策略");
        var ratio = Select("画布比例");
        var primary = scene.Id("new-template-switch");

        Press(PhysicalKey.Tab);
        Assert.True(scene.Id("new-template-close").IsFocused);
        Press(PhysicalKey.Tab);
        Assert.True(scene.Id("new-template-name-input").IsFocused);
        Press(PhysicalKey.Tab);
        Assert.True(policy.IsKeyboardFocusWithin);
        var policyOutline = Assert.Single(policy.GetVisualDescendants().OfType<Border>(), outline => outline.Name == "SelectFocusOutline");
        Assert.True(policyOutline.IsEffectivelyVisible);
        Press(PhysicalKey.Space);
        Assert.True(policy.IsDropDownOpen);
        Press(PhysicalKey.Tab);
        Assert.Equal("跟随主图", FocusedName());
        Press(PhysicalKey.Tab);
        Assert.Equal("固定比例", FocusedName());
        Press(PhysicalKey.Enter);
        Assert.False(policy.IsDropDownOpen);
        Assert.Equal(1, policy.SelectedIndex);
        Assert.True(policy.IsKeyboardFocusWithin);

        Press(PhysicalKey.Tab);
        Assert.True(ratio.IsKeyboardFocusWithin);
        Press(PhysicalKey.ArrowDown);
        Press(PhysicalKey.End);
        Assert.Equal("9:16", FocusedName());
        Press(PhysicalKey.Enter);
        Assert.True(ratio.IsKeyboardFocusWithin);
        Assert.Equal("9:16", ratio.SelectedItem);
        Press(PhysicalKey.Space);
        Assert.True(ratio.IsDropDownOpen);
        Press(PhysicalKey.Escape);
        Assert.False(ratio.IsDropDownOpen);
        Assert.True(scene.Dialog.IsOpen);
        Assert.True(ratio.IsKeyboardFocusWithin);

        Press(PhysicalKey.Tab);
        Assert.True(primary.IsFocused);
        Press(PhysicalKey.Space);
        Assert.False(Assert.IsType<ToggleSwitch>(primary).IsChecked);
        Press(PhysicalKey.Tab);
        Assert.True(scene.Id("new-template-photo").IsFocused);
        var photoOutline = Assert.Single(scene.Id("new-template-photo").GetVisualDescendants().OfType<DesktopAccountFocusOutline>());
        Assert.True(photoOutline.IsEffectivelyVisible);
        Assert.Equal(1, photoOutline.Inset);
        Press(PhysicalKey.Tab);
        Assert.True(scene.Id("new-template-cancel").IsFocused);
        Press(PhysicalKey.Tab);
        Assert.True(scene.Id("new-template-create").IsFocused);
        Press(PhysicalKey.Tab);
        Assert.True(scene.Id("new-template-close").IsFocused);
        Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.True(scene.Id("new-template-create").IsFocused);
        Press(PhysicalKey.Enter);
        Assert.Equal("keyboard-template", await scene.Dialog.Result.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.NotNull(options);
        Assert.Equal(Watermark.Shared.Models.WMCanvasSizingMode.Fixed, options.CanvasSizing.Mode);
        Assert.Equal(3375, options.CanvasSizing.ReferenceWidth);
        Assert.Equal(6000, options.CanvasSizing.ReferenceHeight);
        Assert.False(options.HasPrimaryAsset);
        Assert.True(scene.Prior.IsFocused);

        NativeSelect Select(string label) => form.GetVisualDescendants().OfType<NativeSelect>()
            .Single(control => AutomationProperties.GetName(control) == label);
        string? FocusedName() => AutomationProperties.GetName(Assert.IsAssignableFrom<Control>(scene.Window.FocusManager?.GetFocusedElement()));
        void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            scene.Window.KeyPressQwerty(key, modifiers);
            scene.Window.KeyReleaseQwerty(key, modifiers);
            Pump(scene.Window);
        }
    }

    [AvaloniaFact]
    public async Task Modal_TrapsTabAndProgrammaticFocusRestoresPriorFocusAndKeepsBackgroundColors()
    {
        await using var scene=new Scene();var color=scene.Background.Background;
        Assert.True(scene.Frame.IsFocused);Assert.True(scene.Background.IsEnabled);Assert.Same(color,scene.Background.Background);
        scene.Prior.Focus();Pump(scene.Window);Assert.True(scene.Frame.IsFocused);
        for(var i=0;i<22;i++)
        {
            scene.Window.KeyPressQwerty(PhysicalKey.Tab,RawInputModifiers.None);scene.Window.KeyReleaseQwerty(PhysicalKey.Tab,RawInputModifiers.None);Pump(scene.Window);
            var focused=Assert.IsAssignableFrom<Control>(scene.Window.FocusManager!.GetFocusedElement());Assert.True(ReferenceEquals(focused,scene.Frame)||focused.GetVisualAncestors().Contains(scene.Frame));
        }
        for(var i=0;i<15;i++){scene.Window.KeyPressQwerty(PhysicalKey.Tab,RawInputModifiers.Shift);scene.Window.KeyReleaseQwerty(PhysicalKey.Tab,RawInputModifiers.Shift);Pump(scene.Window);Assert.NotSame(scene.Prior,scene.Window.FocusManager!.GetFocusedElement());}
        scene.Dialog.RequestClose();Assert.Null(await scene.Dialog.Result);Pump(scene.Window);Assert.True(scene.Background.IsHitTestVisible);Assert.Equal(KeyboardNavigationMode.Continue,KeyboardNavigation.GetTabNavigation(scene.Background));Assert.True(scene.Prior.IsFocused);Assert.Equal(0,scene.BackgroundClicks);
    }

    [AvaloniaFact]
    public async Task OutsideDismissal_RequiresLeftPressAndReleaseOutsideAndNeverInvokesBackground()
    {
        await using var scene=new Scene();var outside=new Point(10,10);var inside=scene.Frame.TranslatePoint(new Point(15,15),scene.Window)!.Value;
        scene.Window.MouseDown(outside,MouseButton.Right);scene.Window.MouseUp(outside,MouseButton.Right);Assert.True(scene.Dialog.IsOpen);
        scene.Window.MouseDown(inside,MouseButton.Left);scene.Window.MouseMove(outside);scene.Window.MouseUp(outside,MouseButton.Left);Assert.True(scene.Dialog.IsOpen);
        scene.Window.MouseDown(outside,MouseButton.Left);scene.Window.MouseMove(inside);scene.Window.MouseUp(inside,MouseButton.Left);Assert.True(scene.Dialog.IsOpen);
        scene.Window.MouseDown(outside, MouseButton.Left);
        scene.Window.MouseUp(outside, MouseButton.Left);
        Assert.Null(await scene.Dialog.Result.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, scene.BackgroundClicks);
    }

    [AvaloniaFact]
    public async Task Escape_ClosesNativePopupBeforeDialogAndRestoresExistingHitTestingState()
    {
        await using var scene=new Scene(hitTest:false);var mode=scene.Dialog.Form.GetVisualDescendants().OfType<NativeSelect>().Single(s=>AutomationProperties.GetName(s)=="画布策略");
        mode.IsDropDownOpen=true;Pump(scene.Window);Escape();Assert.False(mode.IsDropDownOpen);Assert.True(scene.Dialog.IsOpen);Escape();Assert.Null(await scene.Dialog.Result);Assert.False(scene.Background.IsHitTestVisible);
        void Escape(){scene.Window.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});Pump(scene.Window);}
    }

    [AvaloniaFact]
    public async Task OwnerClose_CancelsPendingPickerWaitsForSourceReleaseAndDoesNotReadOrCreate()
    {
        var picker=new PendingPicker();await using var scene=new Scene(picker:picker);var operation=scene.Dialog.Form.ChooseAsync();Assert.True(scene.Dialog.Form.IsBusy);
        scene.Window.Close();Assert.Null(await scene.Dialog.Result);var disposal=scene.Dialog.DisposeAsync().AsTask();Assert.False(disposal.IsCompleted);Assert.True(picker.Token.IsCancellationRequested);
        var source=new Source();picker.Response.SetResult([source]);await operation;await disposal;Assert.Equal(1,source.Disposals);Assert.Equal(0,source.Opens);Assert.Equal(0,scene.Creates);
    }

    [AvaloniaFact]
    public async Task DismissDuringCreate_RejectsLateSuccessAndPublishesNoCreatedResult()
    {
        var response=new TaskCompletionSource<WMLocalTemplateResult>(TaskCreationOptions.RunContinuationsAsynchronously);CancellationToken received=default;var calls=0;
        await using var scene=new Scene(create:(_,token)=>{calls++;received=token;return response.Task;});
        scene.Dialog.Form.GetVisualDescendants().OfType<NativeSelect>().Single(s=>AutomationProperties.GetName(s)=="画布策略").SelectedIndex=1;
        var operation=scene.Dialog.Form.CreateAsync();scene.Dialog.RequestClose();Assert.Null(await scene.Dialog.Result);Assert.True(received.IsCancellationRequested);Assert.False(scene.Dialog.Form.PendingDisposal.IsCompleted);
        response.SetResult(new(WMTemplateMarketplaceStatus.Succeeded,"late"));await operation;await scene.Dialog.Form.PendingDisposal;Assert.Equal(1,calls);Assert.Null(await scene.Dialog.Result);
    }

    private static void Pump(Window window){Dispatcher.UIThread.RunJobs();window.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
    private sealed class Scene:IAsyncDisposable
    {
        public Window Window{get;}public Grid Background{get;}public Button Prior{get;}public DesktopNewTemplateDialog Dialog{get;}public int BackgroundClicks,Creates;
        public Control Frame=>Dialog.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)=="desktop-new-template-frame");
        public Control Id(string id)=>Dialog.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)==id);
        public Scene(double width=925,double height=923,bool hitTest=true,IWMPhotoPicker? picker=null,Func<WMNewPosterTemplateOptions,CancellationToken,Task<WMLocalTemplateResult>>? create=null)
        {
            Prior=new Button{Content="background",HorizontalAlignment=global::Avalonia.Layout.HorizontalAlignment.Left,VerticalAlignment=global::Avalonia.Layout.VerticalAlignment.Top};Prior.Click+=(_,_)=>BackgroundClicks++;
            Background=new Grid{Background=Brushes.Coral,IsHitTestVisible=hitTest,Children={Prior}};var root=new Grid{Children={Background}};Window=new Window{Width=width,Height=height,Content=root};Window.Show();Pump(Window);Prior.Focus();
            Dialog=new DesktopNewTemplateDialog(Window,Background,new NewTemplateForm(create??((_,_)=>{Creates++;throw new InvalidOperationException("Unexpected creation");}),picker??new NoPicker()));root.Children.Add(Dialog);Pump(Window);
        }
        public async ValueTask DisposeAsync(){Dialog.RequestClose();await Dialog.DisposeAsync();Window.Close();}
    }
    private sealed class NoPicker:IWMPhotoPicker{public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker)=>throw new InvalidOperationException("Unexpected picker");}
    private sealed class PendingPicker:IWMPhotoPicker
    {
        public readonly TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>> Response=new(TaskCreationOptions.RunContinuationsAsynchronously);public CancellationToken Token;
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker){Token=token;return Response.Task;}
    }
    private sealed class Source:IWMPhotoImportSource
    {
        public string DisplayName=>"late.png";public string? MimeType=>"image/png";public int Disposals,Opens;
        public ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken=default){Opens++;throw new InvalidOperationException("Late source must not be opened");}
        public ValueTask DisposeAsync(){Disposals++;return ValueTask.CompletedTask;}
    }
}
