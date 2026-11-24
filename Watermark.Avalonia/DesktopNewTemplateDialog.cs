using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>In-workspace desktop MDialog presentation over the canonical new-template form.</summary>
public sealed class DesktopNewTemplateDialog:Grid,IAsyncDisposable
{
    private readonly Window owner;
    private readonly Control backgroundContent;
    private readonly Control? previousFocus;
    private readonly bool previousHitTest;
    private readonly KeyboardNavigationMode previousTabNavigation;
    private readonly TaskCompletionSource<string?> result=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Border frame;
    private bool outsidePressed,subscribed;
    public NewTemplateForm Form{get;}
    public Task<string?> Result=>result.Task;
    public bool IsOpen{get;private set;}=true;
    public DesktopNewTemplateDialog(Window owner,Control backgroundContent,WMNativeTemplateLibraryHost library,IWMPhotoPicker? picker=null)
        :this(owner,backgroundContent,new NewTemplateForm(library,picker??NativePhotoPicker.ForWindow(owner))) { }
    public DesktopNewTemplateDialog(Window owner,Control backgroundContent,NewTemplateForm form)
    {
        this.owner=owner;this.backgroundContent=backgroundContent;Form=form;previousHitTest=backgroundContent.IsHitTestVisible;previousTabNavigation=KeyboardNavigation.GetTabNavigation(backgroundContent);previousFocus=owner.FocusManager?.GetFocusedElement()as Control;
        // Masa 1.11.9 MOverlay: black inline scrim and CSS opacity var(--m-overlay-opacity,.32).
        UseLayoutRounding=false;Background=new SolidColorBrush(Colors.Black,.32);
        frame=new Border{Child=form,Focusable=true,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};Children.Add(frame);KeyboardNavigation.SetTabNavigation(frame,KeyboardNavigationMode.Cycle);
        AutomationProperties.SetAutomationId(this,"desktop-new-template-overlay");AutomationProperties.SetAutomationId(frame,"desktop-new-template-frame");AutomationProperties.SetName(frame,"新建模板");
        Form.Created+=id=>Finish(id);Form.Canceled+=()=>Finish(null);
        AddHandler(PointerPressedEvent,OnPointerPressed,RoutingStrategies.Tunnel);AddHandler(PointerReleasedEvent,OnPointerReleased,RoutingStrategies.Tunnel);
        KeyDown+=(_,e)=>{if(e.Key==Key.Escape&&!e.Handled){if(!Form.TryHandleBack())RequestClose();e.Handled=true;}};
    }
    public void RequestClose(){if(IsOpen)Form.RequestCancel();}
    private bool InFrame(object? source)=>source is Visual visual&&(ReferenceEquals(visual,frame)||visual.GetVisualAncestors().Contains(frame));
    private void OnPointerPressed(object? sender,PointerPressedEventArgs e)
    {
        if(!IsOpen)return;outsidePressed=!frame.Bounds.Contains(e.GetPosition(this))&&e.GetCurrentPoint(this).Properties.IsLeftButtonPressed;
        if(outsidePressed)e.Handled=true;
    }
    private void OnPointerReleased(object? sender,PointerReleasedEventArgs e)
    {
        // Mouse capture can leave Source pointing at the scrim after dragging into the card.
        var dismiss=outsidePressed&&!frame.Bounds.Contains(e.GetPosition(this))&&e.InitialPressMouseButton==MouseButton.Left;outsidePressed=false;
        if(IsOpen&&dismiss){e.Handled=true;RequestClose();}
    }
    private void OwnerGotFocus(object? sender,GotFocusEventArgs e)
    {
        if(!IsOpen||InFrame(e.Source))return;
        Dispatcher.UIThread.Post(()=>{if(IsOpen&&this.GetVisualRoot()is not null)frame.Focus();},DispatcherPriority.Input);
    }
    private void OwnerClosed(object? sender,EventArgs e)=>Finish(null);
    private void OwnerKeyDown(object? sender,KeyEventArgs e){if(!IsOpen||InFrame(e.Source))return;e.Handled=true;if(e.Key==Key.Escape){if(!Form.TryHandleBack())RequestClose();}else frame.Focus();}
    private void OwnerTextInput(object? sender,TextInputEventArgs e){if(IsOpen&&!InFrame(e.Source))e.Handled=true;}
    private void Finish(string? id)
    {
        if(!IsOpen)return;IsOpen=false;outsidePressed=false;IsVisible=false;Form.Dispose();Unsubscribe();backgroundContent.IsHitTestVisible=previousHitTest;KeyboardNavigation.SetTabNavigation(backgroundContent,previousTabNavigation);
        if(previousFocus is{IsEffectivelyEnabled:true,IsEffectivelyVisible:true}&&previousFocus.GetVisualRoot()is not null)previousFocus.Focus();
        result.TrySetResult(id);
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);if(!IsOpen)return;backgroundContent.IsHitTestVisible=false;KeyboardNavigation.SetTabNavigation(backgroundContent,KeyboardNavigationMode.None);
        foreach(var choice in backgroundContent.GetVisualDescendants().OfType<NativeSelect>())choice.IsDropDownOpen=false;
        foreach(var control in backgroundContent.GetVisualDescendants().OfType<Control>())control.ContextMenu?.Close();
        if(!subscribed){owner.AddHandler(GotFocusEvent,OwnerGotFocus,RoutingStrategies.Bubble,true);owner.AddHandler(KeyDownEvent,OwnerKeyDown,RoutingStrategies.Tunnel);owner.AddHandler(TextInputEvent,OwnerTextInput,RoutingStrategies.Tunnel);owner.Closed+=OwnerClosed;subscribed=true;}
        ResizeFrame();Dispatcher.UIThread.Post(()=>{if(IsOpen&&this.GetVisualRoot()is not null)frame.Focus();},DispatcherPriority.Loaded);
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e){Finish(null);base.OnDetachedFromVisualTree(e);}
    protected override void OnSizeChanged(SizeChangedEventArgs e){base.OnSizeChanged(e);ResizeFrame();}
    private void ResizeFrame(){if(frame is null)return;frame.Width=Math.Min(400,Math.Max(0,Bounds.Width-48));frame.MaxHeight=Math.Max(0,Bounds.Height*.9);}
    private void Unsubscribe(){if(!subscribed)return;owner.RemoveHandler(GotFocusEvent,OwnerGotFocus);owner.RemoveHandler(KeyDownEvent,OwnerKeyDown);owner.RemoveHandler(TextInputEvent,OwnerTextInput);owner.Closed-=OwnerClosed;subscribed=false;}
    public async ValueTask DisposeAsync(){Finish(null);await Form.PendingDisposal;}
}
