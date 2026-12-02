using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

/// <summary>Shared in-client MDialog geometry, focus isolation and owned form lifetime.</summary>
public class DesktopModalDialog<T>:Grid,IAsyncDisposable
{
    private readonly Window owner;
    private readonly Control backgroundContent;
    private readonly Control? previousFocus;
    private readonly bool previousHitTest,persistent,fullscreen;
    private readonly KeyboardNavigationMode previousTabNavigation;
    private readonly TaskCompletionSource<T?> result=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Border frame;
    private readonly double width;
    private readonly Action disposeForm;
    private readonly Action? requestClose;
    private readonly Func<Task> pendingDisposal;
    private readonly Func<bool>? handleBack;
    private bool outsidePressed,subscribed,nestedOpen;
    public Task<T?> Result=>result.Task;
    public bool IsOpen{get;private set;}=true;
    protected Border Frame => frame;
    protected FKDialogTitleBar? DialogTitleBar { get; }
    protected override Type StyleKeyOverride => typeof(Grid);
    protected virtual double HorizontalViewportInset => 24;
    protected virtual Size? FrameSizeForViewport(Size viewport) => null;
    protected void SetDialogTitle(string title)
    {
        if (DialogTitleBar is not null) DialogTitleBar.Title = title;
        AutomationProperties.SetName(frame, title);
    }
    protected void SetDialogCanClose(bool canClose)
    {
        if (DialogTitleBar is not null) DialogTitleBar.CanClose = canClose;
    }
    protected DesktopModalDialog(Window owner,Control backgroundContent,Control content,double width,string prefix,string name,bool persistent,Action disposeForm,Func<Task> pendingDisposal,Action? requestClose=null,Func<bool>? handleBack=null,bool fullscreen=false,bool showTitleBar=true)
    {
        this.owner=owner;this.backgroundContent=backgroundContent;this.width=width;this.persistent=persistent;this.fullscreen=fullscreen;this.disposeForm=disposeForm;this.pendingDisposal=pendingDisposal;this.requestClose=requestClose;this.handleBack=handleBack;
        previousHitTest=backgroundContent.IsHitTestVisible;previousTabNavigation=KeyboardNavigation.GetTabNavigation(backgroundContent);previousFocus=owner.FocusManager?.GetFocusedElement()as Control;
        UseLayoutRounding=false;
        if (!fullscreen)
        {
            if (Application.Current is null) Background = StudioTheme.OverlayScrim;
            Classes.Add("fk-modal-scrim");
        }
        else
        {
            Background = Brushes.Transparent;
        }
        Control frameChild = content;
        if (!fullscreen && showTitleBar)
        {
            var titleBar = DialogTitleBar = new FKDialogTitleBar(name);
            titleBar.CloseRequested += RequestClose;
            var shell = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            shell.Children.Add(titleBar);
            Grid.SetRow(content, 1);
            shell.Children.Add(content);
            frameChild = shell;
        }
        frame=new Border
        {
            Child=frameChild, Focusable=!fullscreen,
            HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center
        };
        if (fullscreen)
        {
            frame.Background = Brushes.Transparent;
        }
        else
        {
            frame.Classes.Add("fk-dialog-card");
        }
        Children.Add(frame);KeyboardNavigation.SetTabNavigation(frame,KeyboardNavigationMode.Cycle);
        AutomationProperties.SetAutomationId(this,prefix+"-overlay");AutomationProperties.SetAutomationId(frame,prefix+"-frame");AutomationProperties.SetName(frame,name);
        AddHandler(PointerPressedEvent,OnPointerPressed,RoutingStrategies.Tunnel);AddHandler(PointerReleasedEvent,OnPointerReleased,RoutingStrategies.Tunnel);
        KeyDown+=(_,e)=>{if(e.Key==Key.Escape&&!e.Handled){Escape();e.Handled=true;}};
    }
    protected void CycleButtonFocus(IReadOnlyList<Button> commands)
        => CycleFocus(() => commands[0].IsEffectivelyEnabled ? commands : []);

    protected void CycleFocus(Func<IReadOnlyList<Control>> focusOrder, double revealPadding = 0)
    {
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (nestedOpen || e.Key != Key.Tab || (e.KeyModifiers & ~KeyModifiers.Shift) != 0) return;
            e.Handled = true;
            var commands = focusOrder().Where(control => control.Focusable && control.IsEffectivelyEnabled
                && control.IsEffectivelyVisible && KeyboardNavigation.GetIsTabStop(control)).ToArray();
            if (commands.Length == 0) return;

            var reverse = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            var focused = reverse ? 0 : -1;
            for (var index = 0; index < commands.Length; index++)
            {
                if (!commands[index].IsFocused) continue;
                focused = index;
                break;
            }
            var next = commands[(focused + (reverse ? -1 : 1) + commands.Length) % commands.Length];
            if (next.Focus(NavigationMethod.Tab)) next.BringIntoView(new Rect(next.Bounds.Size).Inflate(revealPadding));
        }, RoutingStrategies.Tunnel);
    }
    internal async Task<TResult?> ShowNestedAsync<TResult>(Func<Control, DesktopModalDialog<TResult>> create)
    {
        if (!IsOpen || nestedOpen) return default;
        await using var child = create(frame);
        nestedOpen = true;
        outsidePressed = false;
        Children.Add(child);
        try { return await child.Result; }
        finally
        {
            Children.Remove(child);
            nestedOpen = false;
        }
    }
    public virtual void RequestClose()
    {
        if (!IsOpen) return;
        if (requestClose is null) Complete(default);
        else requestClose();
    }
    private void Escape(){if(!nestedOpen&&handleBack?.Invoke()!=true&&!persistent)RequestClose();}
    private bool InFrame(object? source) => ReferenceEquals(source, frame)
        || source is Visual visual && visual.GetVisualAncestors().Contains(frame)
        || source is ILogical logical && logical.GetLogicalAncestors().Contains(frame);
    private void OnPointerPressed(object? sender,PointerPressedEventArgs e)
    {
        if(!IsOpen||nestedOpen)return;outsidePressed=!InFrame(e.Source)&&!frame.Bounds.Contains(e.GetPosition(this));if(outsidePressed)e.Handled=true;
    }
    private void OnPointerReleased(object? sender,PointerReleasedEventArgs e)
    {
        var blocked=outsidePressed;outsidePressed=false;
        if(IsOpen&&!nestedOpen&&blocked)e.Handled=true;
    }
    private void OwnerGotFocus(object? sender,GotFocusEventArgs e)
    {
        if(!IsOpen||nestedOpen||InFrame(e.Source))return;Dispatcher.UIThread.Post(FocusFrame,DispatcherPriority.Input);
    }
    private void FocusFrame(){if(IsOpen&&!nestedOpen&&this.GetVisualRoot()is not null&&!InFrame(owner.FocusManager?.GetFocusedElement())){if(!fullscreen||frame.Child is not Control content||!content.Focus())frame.Focus();}}
    private void OwnerClosed(object? sender,EventArgs e)=>Complete(default);
    private void OwnerKeyDown(object? sender,KeyEventArgs e){if(!IsOpen||nestedOpen||InFrame(e.Source))return;e.Handled=true;if(e.Key==Key.Escape)Escape();else FocusFrame();}
    private void OwnerTextInput(object? sender,TextInputEventArgs e){if(IsOpen&&!nestedOpen&&!InFrame(e.Source))e.Handled=true;}
    protected void Complete(T? value)
    {
        if(!IsOpen)return;IsOpen=false;outsidePressed=false;IsVisible=false;disposeForm();Unsubscribe();backgroundContent.IsHitTestVisible=previousHitTest;KeyboardNavigation.SetTabNavigation(backgroundContent,previousTabNavigation);
        if(previousFocus is{IsEffectivelyEnabled:true,IsEffectivelyVisible:true}&&previousFocus.GetVisualRoot()is not null)previousFocus.Focus();result.TrySetResult(value);
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);if(!IsOpen)return;backgroundContent.IsHitTestVisible=false;KeyboardNavigation.SetTabNavigation(backgroundContent,KeyboardNavigationMode.None);
        foreach(var choice in backgroundContent.GetVisualDescendants().OfType<NativeSelect>())choice.IsDropDownOpen=false;
        foreach(var control in backgroundContent.GetVisualDescendants().OfType<Control>())control.ContextMenu?.Close();
        if (!subscribed)
        {
            if (owner is DesktopChromeWindow chrome && !fullscreen) chrome.SetCaptionBlocked(true);
            owner.AddHandler(GotFocusEvent, OwnerGotFocus, RoutingStrategies.Bubble, true);
            owner.AddHandler(KeyDownEvent, OwnerKeyDown, RoutingStrategies.Tunnel);
            owner.AddHandler(TextInputEvent, OwnerTextInput, RoutingStrategies.Tunnel);
            owner.Closed += OwnerClosed;
            subscribed = true;
        }
        ResizeFrame(Bounds.Size);Dispatcher.UIThread.Post(FocusFrame,DispatcherPriority.Loaded);
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e){Complete(default);base.OnDetachedFromVisualTree(e);}
    protected override void OnSizeChanged(SizeChangedEventArgs e){base.OnSizeChanged(e);ResizeFrame(Bounds.Size);}
    protected void ResizeFrame(Size viewport)
    {
        if(frame is null)return;
        if(FrameSizeForViewport(viewport) is { } size){frame.Width=Math.Max(0,size.Width);frame.Height=frame.MaxHeight=Math.Max(0,size.Height);}
        else if(fullscreen){frame.Width=Math.Max(0,viewport.Width);frame.Height=frame.MaxHeight=Math.Max(0,viewport.Height);}
        else
        {
            frame.Width = Math.Min(width, Math.Max(0, viewport.Width - 2 * HorizontalViewportInset));
            LimitFrameHeight(viewport.Height);
        }
    }
    protected virtual void LimitFrameHeight(double viewportHeight)
    {
        var maxHeight = Math.Max(0, Math.Min(viewportHeight * .9, viewportHeight - 64));
        frame.MaxHeight = maxHeight;
    }
    private void Unsubscribe()
    {
        if (!subscribed) return;
        owner.RemoveHandler(GotFocusEvent, OwnerGotFocus);
        owner.RemoveHandler(KeyDownEvent, OwnerKeyDown);
        owner.RemoveHandler(TextInputEvent, OwnerTextInput);
        owner.Closed -= OwnerClosed;
        if (owner is DesktopChromeWindow chrome && !fullscreen) chrome.SetCaptionBlocked(false);
        subscribed = false;
    }
    public async ValueTask DisposeAsync(){Complete(default);await pendingDisposal();}
}
