using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>One desktop/touch presentation over the canonical ordered, owned photo sources.</summary>
public class PosterPhotoAssignmentForm:Grid,IDisposable
{
    private static readonly FontFamily Families=new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    private readonly WMNativePhotoSelection selection;
    private readonly int slots;
    private readonly IWMPhotoPicker picker;
    private readonly IWMHapticFeedback? haptic;
    private readonly Border card,header,footerFrame;
    private readonly StackPanel headingCopy;
    private readonly StackPanel rows=new(){Spacing=8};
    private readonly TextBlock count=Text("",11.52,17.28,"#687386");
    private readonly ScrollViewer scroll;
    private readonly List<Button> footerCommands=[],rowCommands=[];
    private readonly List<(StackPanel Copy,StackPanel? Actions)> rowLayouts=[];
    private readonly CancellationTokenSource lifetime=new();
    private readonly DispatcherTimer dragScroll=new(){Interval=TimeSpan.FromMilliseconds(16)};
    private TopLevel? dragRoot;private Point dragPoint;
    private IPointer? pointer;private Border? draggedRow;private int dragIndex;private Point start;private bool moved,busy,disposed,narrow,desktopDialog;
    private double viewportWidth=1280,viewportHeight=850;
    public bool IsBusy=>!disposed&&busy;
    public Task PendingReplacement{get;private set;}=Task.CompletedTask;
    public Task PendingDisposal{get;private set;}=Task.CompletedTask;
    public event Action<bool>? Finished;
    public event Action<string,bool>? Notice;
    public IReadOnlyList<Control> GetKeyboardOrder() => [footerCommands[0], .. rowCommands, .. footerCommands.Skip(1)];
    public PosterPhotoAssignmentForm(WMNativePhotoSelection selection,int slots,IWMPhotoPicker picker,IWMHapticFeedback? haptic=null)
    {
        if(slots<1||selection.Sources.Count>slots)throw new ArgumentOutOfRangeException(nameof(slots));
        this.selection=selection;this.slots=slots;this.picker=picker;this.haptic=haptic;UseLayoutRounding=false;TextElement.SetFontFamily(this,Families);TextElement.SetFontSize(this,16);TextElement.SetForeground(this,Brush("#DE000000"));
        // MCard does not receive the parent's scoped-CSS attribute.
        var layout=new Grid{RowDefinitions=new("Auto,*,Auto")};card=new Border{Child=layout,Background=Brushes.White,CornerRadius=new(4),ClipToBounds=true};Children.Add(card);Id(card,"poster-assignment-card");
        var heading=new Grid{ColumnDefinitions=new("*,50"),ColumnSpacing=16};headingCopy=new StackPanel();var copy=headingCopy;
        var kicker=Text("PHOTO SLOTS",10.88,16.32,"#155FCF",800);kicker.LetterSpacing=1.3056;
        copy.Children.Add(new Border{Height=24,Child=kicker});var title=Text("确认照片顺序",18.56,27.84,"#DE000000",700);title.Margin=new(0,4,0,0);copy.Children.Add(title);
        var description=Text("照片会按从上到下的顺序填入海报槽位。",12.48,18.72,"#687386");description.Margin=new(0,5,0,0);description.TextWrapping=TextWrapping.Wrap;copy.Children.Add(description);heading.Children.Add(copy);
        var close=Command("关闭照片确认",new PhosphorIcon("x"){Width=24,Height=24},()=>Finish(false));close.Width=50;close.Height=28;close.VerticalAlignment=VerticalAlignment.Top;footerCommands.Add(close);Grid.SetColumn(close,1);heading.Children.Add(close);
        header=new Border{Child=heading};layout.Children.Add(header);Id(header,"poster-assignment-header");Id(close,"poster-assignment-close");Id(kicker,"poster-assignment-kicker");
        scroll=new ScrollViewer{Content=rows,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalAlignment=VerticalAlignment.Top};Grid.SetRow(scroll,1);layout.Children.Add(scroll);Id(scroll,"poster-assignment-list");
        var footer=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=8};count.VerticalAlignment=VerticalAlignment.Center;footer.Children.Add(count);Id(count,"poster-assignment-count");
        var cancel=FooterButton("取消照片顺序","取消",()=>Finish(false));var done=FooterButton("生成海报","生成海报",()=>Finish(true));done.Background=Brush("#4318FF");done.Foreground=Brushes.White;
        Grid.SetColumn(cancel,1);Grid.SetColumn(done,2);footer.Children.Add(cancel);footer.Children.Add(done);footerCommands.Add(cancel);footerCommands.Add(done);
        footerFrame=new Border{Child=footer,Padding=new(8)};Grid.SetRow(footerFrame,2);layout.Children.Add(footerFrame);Id(footerFrame,"poster-assignment-footer");
        done.TemplateApplied+=(_,_)=>PaintButtons();dragScroll.Tick+=(_,_)=>ScrollDrag();ApplyViewport(1280,850);Refresh();
    }

    public void UseDesktopDialogLayout()
    {
        if (desktopDialog || disposed) return;
        desktopDialog = true;
        foreach (var button in footerCommands)
            button.Classes.AddRange(["desktop-dialog-button", "desktop-dialog-tint"]);
        footerCommands[^1].Classes.Add("desktop-dialog-primary");
        headingCopy.HorizontalAlignment = HorizontalAlignment.Left;
        footerFrame.Padding = new Thickness(16, 8);
        count.HorizontalAlignment = HorizontalAlignment.Left;
        scroll.AllowAutoHide = false;
        scroll.Styles.Add(new Style(selector => selector.OfType<ScrollBar>())
        {
            Setters =
            {
                new Setter(WidthProperty, 11d),
                new Setter(MinWidthProperty, 0d),
                new Setter(MaxWidthProperty, 11d)
            }
        });
        ApplyViewport(viewportWidth, viewportHeight);
        Refresh();
    }

    public void ApplyViewport(double width,double height)
    {
        if(disposed)return;viewportWidth=Math.Max(0,width);viewportHeight=Math.Max(0,height);var next=viewportWidth<=600;var changed=next!=narrow;narrow=next;
        header.Padding=narrow?new(16,18,16,12):new(22,22,22,14);
        var listPadding = narrow ? new Thickness(12, 4, 12, 16) : new Thickness(18, 4, 18, 16);
        // The CSS inset is part of the scroll extent and counts toward the height cap.
        rows.Margin = desktopDialog ? listPadding : default;
        scroll.Padding = desktopDialog ? default : listPadding;
        scroll.MaxHeight=narrow?double.PositiveInfinity:Math.Min(viewportHeight*.54,480);scroll.VerticalScrollBarVisibility=narrow?ScrollBarVisibility.Disabled:ScrollBarVisibility.Auto;
        if(changed)Refresh();
    }
    private void Refresh()
    {
        if(disposed)return;EndDrag();rows.Children.Clear();rowCommands.Clear();rowLayouts.Clear();count.Text=$"已选择 {selection.Sources.Count} / {slots}";
        for(var i=0;i<slots;i++)
        {
            var index=i;var filled=i<selection.Sources.Count;var row=new Grid{ColumnDefinitions=new(narrow?"16,28,*":"18,30,*,Auto"),ColumnSpacing=10,RowSpacing=10,MinHeight=44,Margin=new(10,8)};Id(row,$"photo-row-{i}");
            var icon=new PhosphorIcon("dots-six"){Width=24,Height=24,RenderTransform=new RotateTransform(90),RenderTransformOrigin=RelativePoint.Center};TextElement.SetForeground(icon,Brush("#687386"));
            Control gripContent = icon;
            if (desktopDialog)
            {
                // The inline SVG starts at the left of its track even though it is wider than the track.
                Canvas.SetTop(icon, .875);
                gripContent = new Canvas { Height = 24, Children = { icon } };
            }
            var grip=new Border{Child=gripContent,Background=Brushes.Transparent,Cursor=new(StandardCursorType.SizeAll),VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=filled&&!busy};AutomationProperties.SetName(grip,$"拖动照片槽 {i+1}");Id(grip,$"photo-grip-{i}");
            var frame=new Border{Child=row,MinHeight=62,Background=Brush("#F6F7F9"),BorderBrush=Brush("#1A1E293B"),BorderThickness=new(1),CornerRadius=new(11),Opacity=filled?1:.58};Id(frame,$"poster-assignment-item-{i}");
            grip.PointerPressed+=(_,e)=>BeginDrag(e,grip,frame,index,filled);row.Children.Add(grip);
            frame.PointerPressed+=(_,e)=>
            {
                // Browser articles drag from their copy/background too; touch keeps that area
                // available for native scrolling and uses the explicit grip to reorder.
                if(e.Pointer.Type==PointerType.Touch||e.Source is Control control&&(control is Button||control.GetVisualAncestors().OfType<Button>().Any()))return;
                BeginDrag(e,frame,frame,index,filled);
            };
            var number=Text((i+1).ToString(),12,18,"#DE000000",800);number.HorizontalAlignment=HorizontalAlignment.Center;number.VerticalAlignment=VerticalAlignment.Center;
            var badge=new Border{Child=number,Height=30,CornerRadius=new(8),Background=Brushes.White,BorderBrush=Brush("#1A1E293B"),BorderThickness=new(1),VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(badge,1);row.Children.Add(badge);Id(badge,$"poster-assignment-index-{i}");
            var copy=new StackPanel{VerticalAlignment=VerticalAlignment.Center};copy.Children.Add(Text($"照片槽 {i+1}",12.48,18.72,"#DE000000",700));var name=Text(filled?selection.Sources[i].DisplayName:"保留模板默认素材或透明留空",11.2,16.8,"#687386");name.TextTrimming=TextTrimming.CharacterEllipsis;copy.Children.Add(name);Grid.SetColumn(copy,2);row.Children.Add(copy);
            StackPanel? actions=null;
            if(filled)
            {
                actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};
                var up=RowButton($"上移照片 {i+1}",new PhosphorIcon("caret-up"){Width=24,Height=24},()=>Move(index,index-1));up.IsEnabled=!busy&&i>0;actions.Children.Add(up);
                var down=RowButton($"下移照片 {i+1}",new PhosphorIcon("caret-down"){Width=24,Height=24},()=>Move(index,index+1));down.IsEnabled=!busy&&i<selection.Sources.Count-1;actions.Children.Add(down);
                var replace=RowButton($"替换照片 {i+1}","替换",()=>_=ReplaceAsync(index));replace.Padding=new(9,0);replace.Foreground=Brush("#155FCF");actions.Children.Add(replace);
                Grid.SetColumn(actions,narrow?2:3);if(narrow){row.RowDefinitions=new("Auto,Auto");Grid.SetRow(actions,1);}row.Children.Add(actions);Id(actions,$"poster-assignment-actions-{i}");
            }
            rowLayouts.Add((copy,actions));
            rows.Children.Add(frame);
        }
        PaintButtons();
    }
    protected override Size MeasureOverride(Size availableSize)
    {
        if(double.IsFinite(availableSize.Width))foreach(var (copy,actions)in rowLayouts)
        {
            // CSS minmax(0,1fr) must not inherit the filename's min-content width.
            var reserved=narrow?110d:136d;
            if(!narrow&&actions is not null){actions.Measure(new(double.PositiveInfinity,double.PositiveInfinity));reserved+=actions.DesiredSize.Width;}
            copy.MaxWidth=Math.Max(0,availableSize.Width-reserved);
        }
        return base.MeasureOverride(availableSize);
    }
    private Button RowButton(string name,object content,Action action)
    {
        var button=Command(name,content,action);button.IsEnabled=!busy;button.Height=30;button.MinWidth=30;button.Padding=new(0);button.CornerRadius=new(7);button.BorderThickness=new(1);button.BorderBrush=Brush("#1A1E293B");button.Background=Brushes.White;button.FontSize=11.2;
        if (desktopDialog) button.Classes.AddRange(["desktop-dialog-button", "desktop-browser-outline"]);
        if(content is string)button.ContentTemplate=new FuncDataTemplate<string>((text,_)=>Text(text??"",11.2,16.8,button.Foreground is ISolidColorBrush brush?brush.Color.ToString():"#DE000000"));rowCommands.Add(button);return button;
    }
    private Button FooterButton(string name,string label,Action action)
    {
        var text=Text(label,14,21,"#DE000000",500);text.LetterSpacing=1.25;text.Padding=new(1.25,0,0,0);var button=Command(name,text,action);button.Height=36;button.MinWidth=64;button.Padding=new(8,0);return button;
    }
    private Button Command(string name,object content,Action action)
    {
        var button=new Button{Content=content,MinWidth=0,MinHeight=0,Padding=new(0),BorderThickness=new(0),CornerRadius=new(4),Background=Brushes.Transparent,Foreground=Brush("#DE000000"),HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,Classes={"color-action"},Opacity=1};
        AutomationProperties.SetName(button,name);if(content is Control control){control.HorizontalAlignment=HorizontalAlignment.Center;control.VerticalAlignment=VerticalAlignment.Center;}
        button.Click+=(_,_)=>{if(!disposed&&!busy&&(footerCommands.Contains(button)||rowCommands.Contains(button)))action();};return button;
    }
    private void PaintButtons()
    {
        foreach(var button in footerCommands)
        {
            button.IsEnabled=!busy;var primary=AutomationProperties.GetName(button)=="生成海报";button.Background=primary?Brush(busy?"#1F000000":"#4318FF"):Brushes.Transparent;button.Foreground=Brush(busy?"#42000000":primary?"#FFFFFF":"#DE000000");if(button.Content is TextBlock text)text.Foreground=button.Foreground;
            if(primary&&button.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault(p=>p.Name=="PART_ContentPresenter")is{} presenter)
                presenter.BoxShadow=!busy?new BoxShadows(new BoxShadow{OffsetY=3,Blur=1,Spread=-2,Color=Color.Parse("#33000000")},[new BoxShadow{OffsetY=2,Blur=2,Color=Color.Parse("#24000000")},new BoxShadow{OffsetY=1,Blur=5,Color=Color.Parse("#1F000000")}]) :default;
        }
        foreach(var button in rowCommands)button.Opacity=button.IsEnabled?1:.38;
    }
    private void Finish(bool result){if(!disposed&&!busy)Finished?.Invoke(result);}
    public void RequestCancel()=>Finish(false);
    public bool TryHandleBack(){if(pointer is null)return false;EndDrag();return true;}
    public bool Move(int from, int to)
    {
        if (disposed || busy || !IsEffectivelyEnabled || !selection.Move(from, to)) return false;
        var keyboardAction = FocusedRowAction();
        haptic?.Perform();
        Refresh();
        RestoreRowAction(keyboardAction);
        return true;
    }

    private int FocusedRowAction() => desktopDialog
        ? rowCommands.FindIndex(button => button.IsFocused && button.Classes.Contains(":focus-visible"))
        : -1;

    private void RestoreRowAction(int index)
    {
        if (index < 0 || index >= rowCommands.Count || IsKeyboardFocusWithin) return;
        var button = rowCommands[index];
        if (!button.IsEffectivelyEnabled || !button.Focus(NavigationMethod.Tab)) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (button.IsFocused) button.BringIntoView(new Rect(button.Bounds.Size).Inflate(4));
        }, DispatcherPriority.Loaded);
    }
    public Task ReplaceAsync(int index)
    {
        if(disposed)return Task.CompletedTask;if(busy)return PendingReplacement;if(index<0||index>=selection.Sources.Count)return Task.CompletedTask;
        var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);PendingReplacement=completion.Task;_=Run();return PendingReplacement;
        async Task Run(){try{await ReplaceCoreAsync(index);completion.TrySetResult();}catch(Exception error){completion.TrySetException(error);}}
    }
    private async Task ReplaceCoreAsync(int index)
    {
        var keyboardAction = FocusedRowAction();
        busy=true;EndDrag();Refresh();foreach(var button in rowCommands)button.IsEnabled=false;PaintButtons();IReadOnlyList<IWMPhotoImportSource> picked=[];
        try
        {
            picked=await picker.PickMultipleAsync(lifetime.Token);lifetime.Token.ThrowIfCancellationRequested();if(picked.Count==0)return;
            var replacement=picked[0];var extras=picked.Skip(1).ToArray();picked=[replacement];await WMNativePhotoSelection.DisposeSourcesAsync(extras);lifetime.Token.ThrowIfCancellationRequested();if(disposed)return;
            picked=[];await selection.ReplaceAsync(index,replacement);if(!disposed)haptic?.Perform();
        }
        catch(OperationCanceledException){}
        catch(Exception error){if(!disposed)Notice?.Invoke(error.Message,true);}
        finally
        {
            try{await WMNativePhotoSelection.DisposeSourcesAsync(picked);}catch(Exception error){if(!disposed)Notice?.Invoke(error.Message,true);}
            finally
            {
                busy = false;
                if (!disposed)
                {
                    Refresh();
                    RestoreRowAction(keyboardAction);
                }
            }
        }
    }
    private void BeginDrag(PointerPressedEventArgs e,Control grip,Border frame,int index,bool filled)
    {
        if(disposed||busy||!IsEffectivelyEnabled||!filled||pointer is not null||grip.GetVisualRoot()is null||!rows.Children.Contains(frame)||e.Pointer.Type!=PointerType.Touch&&!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)return;
        pointer=e.Pointer;dragIndex=index;start=e.GetPosition(this);moved=false;draggedRow=frame;dragRoot=TopLevel.GetTopLevel(this);dragPoint=e.GetPosition(dragRoot);pointer.Capture(this);e.PreventGestureRecognition();e.Handled=true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);if(!ReferenceEquals(pointer,e.Pointer))return;
        if(!moved&&((Vector)(e.GetPosition(this)-start)).Length>=8){moved=true;if(draggedRow is{} row){row.BorderBrush=Brush("#155FCF");row.Opacity=.56;row.RenderTransform=new ScaleTransform(.985,.985);row.RenderTransformOrigin=RelativePoint.Center;}}
        dragPoint=e.GetPosition(dragRoot);if(moved)ScrollDrag();
        e.Handled=true;
    }
    private void ScrollDrag()
    {
        if(disposed||!moved||pointer is null||dragRoot is null||!IsEffectivelyVisible){EndDrag();return;}
        var owner=rows.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault(s=>s.Extent.Height>s.Viewport.Height+.1);
        if(owner is null||dragRoot.TranslatePoint(dragPoint,owner)is not{} point||point.X<0||point.X>owner.Bounds.Width){dragScroll.Stop();return;}
        const double edge=32;var delta=point.Y<edge?-Math.Clamp((edge-point.Y)/3,1,16):point.Y>owner.Bounds.Height-edge?Math.Clamp((point.Y-owner.Bounds.Height+edge)/3,1,16):0;
        var next=Math.Clamp(owner.Offset.Y+delta,0,Math.Max(0,owner.Extent.Height-owner.Viewport.Height));if(delta==0||Math.Abs(next-owner.Offset.Y)<.01){dragScroll.Stop();return;}
        owner.Offset=new(owner.Offset.X,next);if(!dragScroll.IsEnabled)dragScroll.Start();
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (ReferenceEquals(pointer, e.Pointer))
        {
            var from = dragIndex;
            var target = moved ? DropIndex(e) : -1;
            EndDrag();
            if (target >= 0 && target < selection.Sources.Count) Move(from, target);
            e.Handled = true;
        }
        base.OnPointerReleased(e);
    }

    private int DropIndex(PointerReleasedEventArgs e)
    {
        Control? row;
        if (desktopDialog)
        {
            // A captured pointer can be released over a row clipped by either scroll viewer.
            if (dragRoot is not { } root || root.InputHitTest(e.GetPosition(root)) is not Visual hit) return -1;
            row = hit.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(control => ReferenceEquals(control.GetVisualParent(), rows));
        }
        else
        {
            var position = e.GetPosition(rows);
            row = rows.Children.FirstOrDefault(child => child.Bounds.Contains(position));
        }
        return row is null ? -1 : rows.Children.IndexOf(row);
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e){if(ReferenceEquals(pointer,e.Pointer))EndDrag();base.OnPointerCaptureLost(e);}
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e){EndDrag();base.OnDetachedFromVisualTree(e);}
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change){base.OnPropertyChanged(change);if(change.Property==IsEffectivelyEnabledProperty&&!IsEffectivelyEnabled||change.Property==IsVisibleProperty&&!IsVisible)EndDrag();}
    private void EndDrag(){dragScroll?.Stop();dragRoot=null;var previous=pointer;pointer=null;moved=false;if(draggedRow is{} row){row.BorderBrush=Brush("#1A1E293B");row.Opacity=1;row.RenderTransform=null;draggedRow=null;}if(ReferenceEquals(previous?.Captured,this))previous!.Capture(null);}
    public void Dispose(){if(disposed)return;disposed=true;EndDrag();lifetime.Cancel();PendingDisposal=FinishAsync();async Task FinishAsync(){try{await PendingReplacement;}finally{lifetime.Dispose();}}}
    private static NativeCssTextBlock Text(string value,double size,double line,string color,int weight=400)=>new(){Text=value,FontSize=size,LineHeight=line,FontFamily=weight==400?Families:NativeCssSystemFonts.Resolve(Families,(FontWeight)weight),FontWeight=(FontWeight)weight,Foreground=Brush(color)};
    private static IBrush Brush(string value)=>new SolidColorBrush(Color.Parse(value));
    private static void Id(Control control,string id)=>AutomationProperties.SetAutomationId(control,id);
}
