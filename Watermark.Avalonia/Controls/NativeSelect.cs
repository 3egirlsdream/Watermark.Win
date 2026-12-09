using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

/// <summary>WmSelect presentation with the existing typed ComboBox selection contract.</summary>
public sealed class NativeSelect : ComboBox
{
    public static readonly StyledProperty<bool> DarkProperty = AvaloniaProperty.Register<NativeSelect, bool>(nameof(Dark));
    public static readonly StyledProperty<bool> ReadOnlyProperty = AvaloniaProperty.Register<NativeSelect, bool>(nameof(ReadOnly));
    public static readonly StyledProperty<bool> TouchStyleProperty = AvaloniaProperty.Register<NativeSelect, bool>(nameof(TouchStyle));
    public bool Dark { get => GetValue(DarkProperty); set => SetValue(DarkProperty,value); }
    public bool ReadOnly { get => GetValue(ReadOnlyProperty); set => SetValue(ReadOnlyProperty,value); }
    public bool TouchStyle { get => GetValue(TouchStyleProperty); set => SetValue(TouchStyleProperty,value); }
    internal bool UseDesktopOptionOutline { get; init; }
    internal bool FitPopupToOptions { get; init; }
    /// <summary>The original inspector inherits CSS content-box, including its overflowing option rows.</summary>
    public bool ContentBoxLayout { get; init; }
    public bool PreserveTriggerWidthWhenTrimmed
    {
        init => caption.KeepCollapsedLineWidth = value;
    }
    private static readonly FontFamily Families = StudioTheme.UiFont;
    private readonly Button trigger = Button("native-select-trigger");
    private readonly NativeCssTextBlock caption = Label();
    private readonly Grid triggerContent = new() { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
    private readonly StackPanel options = new() { Spacing = 2 };
    private readonly Border surface = new() { Padding = new(6), BorderThickness = new(1), CornerRadius = StudioTheme.RadiusLg };
    private readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, AllowAutoHide = true };
    private readonly Popup popup = new() { Name = "PART_Popup", Placement = PlacementMode.BottomEdgeAlignedLeft, VerticalOffset = 4, IsLightDismissEnabled = true, ShouldUseOverlayLayer = true, WindowManagerAddShadowHint = false };
    private readonly List<(Button Button, NativeCssTextBlock Label, Grid Layout)> rows = [];
    private int revision;
    private bool attached,detaching;
    /// <summary>WmSelect also commits when the user clicks the already selected option.</summary>
    public event EventHandler? SelectionReselected;
    internal Button Trigger => trigger;
    internal Popup OptionsPopup => popup;
    internal IEnumerable<Control> GetKeyboardOrder()
    {
        yield return trigger;
        if (IsDropDownOpen)
            foreach (var row in rows)
                yield return row.Button;
    }

    internal bool TryMoveThroughOpenOptions(Control current, NavigationDirection direction)
    {
        if (!IsDropDownOpen || !Available || rows.Count == 0) return false;

        var index = rows.FindIndex(row => ReferenceEquals(row.Button, current));
        var previous = direction == NavigationDirection.Previous;
        Control? next = null;
        var focusManager = TopLevel.GetTopLevel(this)?.FocusManager;
        if (index >= 0)
        {
            var candidate = index + (previous ? -1 : 1);
            if (candidate < 0) next = trigger;
            else if (candidate < rows.Count) next = rows[candidate].Button;
            else next = FindAdjacentFocusable(focusManager, trigger, direction) as Control;
        }
        else if (!previous && ReferenceEquals(current, trigger))
            next = rows[0].Button;
        else if (previous && ReferenceEquals(FindAdjacentFocusable(focusManager, current, direction), trigger))
            next = rows[^1].Button;

        if (next?.Focus(NavigationMethod.Tab) != true) return false;
        if (next is Button button && rows.Any(row => ReferenceEquals(row.Button, button)))
            RevealOption(button);
        else next.BringIntoView();
        return true;
    }

    private static IInputElement? FindAdjacentFocusable(IFocusManager? focusManager, Control current, NavigationDirection direction)
    {
        if (focusManager is null) return null;
        var candidate = focusManager.FindNextElement(direction, new FindNextElementOptions { FocusedElement = current });
        if (ReferenceEquals(candidate, current))
        {
            foreach (var ancestor in current.GetVisualAncestors().OfType<InputElement>())
            {
                if (KeyboardNavigation.GetTabNavigation(ancestor) == KeyboardNavigationMode.Continue && !ancestor.Focusable)
                    continue;
                var next = focusManager.FindNextElement(direction, new FindNextElementOptions { FocusedElement = ancestor });
                if (next is not null && !ReferenceEquals(next, current) && !ReferenceEquals(next, ancestor))
                {
                    candidate = next;
                    break;
                }
            }
        }
        while (candidate is Visual visual && (ReferenceEquals(visual, current) || current.GetVisualAncestors().Contains(visual)))
        {
            var nextCandidate = focusManager.FindNextElement(direction, new FindNextElementOptions { FocusedElement = candidate });
            if (ReferenceEquals(nextCandidate, candidate)) break;
            candidate = nextCandidate;
        }
        return candidate;
    }

    public bool TryHandleBack()
    {
        if(!IsDropDownOpen)return false;
        IsDropDownOpen=false;trigger.Focus(NavigationMethod.Tab);return true;
    }

    public NativeSelect()
    {
        UseLayoutRounding = false; MinWidth = MinHeight = 0; Height = 32; FontSize = 12; FontFamily = Families;
        HorizontalAlignment = HorizontalAlignment.Stretch; IsTabStop = false;
        trigger.CornerRadius = StudioTheme.RadiusInteraction; trigger.BorderThickness = new(1); trigger.Padding = new(10,0);
        trigger.FocusAdorner = new FuncTemplate<Control>(()=>new Border { BorderThickness=new(2), BorderBrush=StudioTheme.Accent, CornerRadius=StudioTheme.RadiusInteraction, Margin=new(-2), IsHitTestVisible=false });
        triggerContent.Children.Add(caption); trigger.Content = triggerContent;
        scroll.Content = options; surface.Child = scroll;
        var popupContainer = new Border { Padding = new Thickness(12, 6, 12, 14), Background = Brushes.Transparent, Child = surface };
        popup.Child = popupContainer;
        popup.HorizontalOffset = -12;
        popup.VerticalOffset = -2;
        scroll.Styles.Add(new Style(x=>x.OfType<ScrollBar>().Class(":vertical")) { Setters = { new Setter(WidthProperty,10d), new Setter(MinWidthProperty,0d), new Setter(MaxWidthProperty,10d) } });
        scroll.Styles.Add(new Style(x=>x.OfType<ScrollBar>().Class(":horizontal")) { Setters = { new Setter(WidthProperty,double.NaN), new Setter(MinWidthProperty,0d), new Setter(MaxWidthProperty,double.PositiveInfinity), new Setter(HeightProperty,10d), new Setter(MinHeightProperty,0d), new Setter(MaxHeightProperty,10d) } });
        Template = new FuncControlTemplate<NativeSelect>((_, scope) =>
        {
            scope.Register("PART_Popup",popup);
            var root = new Panel(); root.Children.Add(trigger); root.Children.Add(popup); return root;
        });
        popup.PlacementTarget = this;
        popup[!Popup.IsOpenProperty] = this[(!IsDropDownOpenProperty).WithMode(BindingMode.TwoWay)];
        popup.Opened += (_,_) =>
        {
            if (!Available) { IsDropDownOpen = false; return; }
            if (PreserveOptionHorizontalOffset) scroll.Offset = default;
            Refresh();
        };
        popup.Closed += (_,_) => Refresh();
        trigger.Click += (_,e) => { e.Handled=true; if (Available) IsDropDownOpen=!IsDropDownOpen; };
        trigger.PointerEntered += (_,_) => Refresh(); trigger.PointerExited += (_,_) => Refresh();
        Items.CollectionChanged += (_,_) => { revision++; IsDropDownOpen=false; Rebuild(); };
        SelectionChanged += (_,_) => Refresh();
        SizeChanged += (_,_) => SizePopup();
        Rebuild();
    }

    private bool Available => this.IsAttachedToVisualTree() && IsEffectivelyEnabled && IsEffectivelyVisible && !ReadOnly;
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (trigger is null) return;
        if (change.Property == IsEffectivelyEnabledProperty || change.Property == IsVisibleProperty || change.Property == ReadOnlyProperty)
        { if (!Available) IsDropDownOpen=false; Refresh(); }
        if (change.Property == DarkProperty || change.Property == IsDropDownOpenProperty || change.Property == PlaceholderTextProperty || change.Property == AutomationProperties.NameProperty) Refresh();
        if (change.Property == TouchStyleProperty) { Height=TouchStyle?42:32; Rebuild(); }
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    { detaching=true;try{IsDropDownOpen=false;base.OnDetachedFromVisualTree(e);}finally{attached=false;detaching=false;} }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    { attached=true;base.OnAttachedToVisualTree(e);Refresh(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (TryHandleBack()) e.Handled = true;
            return;
        }
        if (Available && e.Key == Key.Down && !IsDropDownOpen) { IsDropDownOpen=true; e.Handled=true; return; }
        if (Available && IsDropDownOpen && rows.Count>0 && e.Key is Key.Down or Key.Up or Key.Home or Key.End)
        {
            var current=rows.FindIndex(r=>r.Button.IsFocused);
            var next=e.Key switch { Key.Home=>0,Key.End=>rows.Count-1,Key.Up=>current<0?rows.Count-1:Math.Max(0,current-1),_=>Math.Min(rows.Count-1,current+1) };
            rows[next].Button.Focus(NavigationMethod.Directional);RevealOption(rows[next].Button);e.Handled=true;return;
        }
        if (IsDropDownOpen && e.Key == Key.Tab) return; // Desktop forms include open rows after the trigger.
        base.OnKeyDown(e);
    }

    private void RevealOption(Button option)
    {
        if (!PreserveOptionHorizontalOffset)
        {
            option.BringIntoView();
            return;
        }

        // Content-box rows overflow horizontally. Reveal only the part already in the horizontal viewport.
        if (option.TranslatePoint(default, scroll) is not { } origin) return;
        var left = Math.Max(0, -origin.X);
        var right = Math.Min(option.Bounds.Width, scroll.Viewport.Width - origin.X);
        if (right > left) option.BringIntoView(new Rect(left, 0, right - left, option.Bounds.Height));
    }

    private bool PreserveOptionHorizontalOffset => ContentBoxLayout && UseDesktopOptionOutline;

    private void Rebuild()
    {
        if (options is null) return;
        options.Children.Clear(); rows.Clear(); var generation=revision;
        for (var i=0;i<Items.Count;i++)
        {
            var index=i; var item=Items[i]; var button=Button("native-select-option"); var label=Label(); label.Text=item?.ToString()??"";
            if (UseDesktopOptionOutline)
            {
                button.Classes.AddRange(["desktop-dialog-button", "desktop-select-option"]);
                button.ClearValue(ThemeProperty);
            }
            var layout=new Grid { ColumnDefinitions=new("*,Auto"),ColumnSpacing=10 };layout.Children.Add(label);
            button.Content=layout; button.Padding=new(8,0);button.Height=TouchStyle?Math.Max(42,MinHeight):30;button.CornerRadius=new(5);
            AutomationProperties.SetName(button,label.Text);button.Click+=(_,e)=>
            {
                e.Handled=true;
                if (!Available || !IsDropDownOpen || generation!=revision || index>=Items.Count || !Equals(Items[index],item)) return;
                var navigation = button.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Pointer;
                var reselected=SelectedIndex==index; IsDropDownOpen=false; SelectedIndex=index;
                if(reselected)SelectionReselected?.Invoke(this,EventArgs.Empty);
                trigger.Focus(navigation);
            };
            button.PointerEntered+=(_,_)=>Refresh();button.PointerExited+=(_,_)=>Refresh();
            rows.Add((button,label,layout));options.Children.Add(button);
        }
        Refresh();
    }
    private void Refresh()
    {
        if (caption is null || surface is null || rows is null) return;
        // A parent can disable its subtree from its detach callback, before
        // descendant attachment flags are cleared. Do not rebuild icons in
        // that interval; Avalonia has already disconnected the ancestor root.
        if (detaching || attached && !this.GetVisualAncestors().OfType<TopLevel>().Any()) return;
        var open=IsDropDownOpen;var hover=open||trigger.IsPointerOver;
        trigger.IsEnabled=!ReadOnly;trigger.Opacity=IsEffectivelyEnabled&&!ReadOnly?1:.55;
        AutomationProperties.SetName(trigger,AutomationProperties.GetName(this));
        trigger.Background=Brush(Dark?hover?"#2B3038":"#24272D":hover?"#ECEEF2":"#F3F4F6");
        trigger.BorderBrush=Brush(Dark?open?"#8AB4FF":"#343942":open?"#2463D4":"#E1E4E9");
        trigger.Foreground=Brush(Dark?"#ECEEF2":"#1D1D1F");caption.Foreground=trigger.Foreground;caption.FontSize=TouchStyle?13:12;caption.LineHeight=caption.FontSize*1.5;caption.Text=SelectedItem?.ToString()??(string.IsNullOrWhiteSpace(PlaceholderText)?"请选择":PlaceholderText);
        SetIcon(triggerContent,open?"caret-up":"caret-down",Brush(Dark?"#B8BEC8":"#4A505A"));
        surface.Background=Brush(Dark?"#F2292D34":"#F6FFFFFF");surface.BorderBrush=Brush(Dark?"#343942":"#E1E4E9");
        surface.BoxShadow=StudioTheme.FloatingShadow;
        for(var i=0;i<rows.Count;i++)
        {
            var (button,label,layout)=rows[i];var selected=i==SelectedIndex;
            button.CornerRadius=StudioTheme.RadiusInteraction;
            button.Background=Brush(selected?Dark?"#283E61":"#E5EEFC":button.IsPointerOver?Dark?"#2B3038":"#ECEEF2":"#00000000");
            button.Foreground=Brush(selected?Dark?"#8AB4FF":"#2463D4":Dark?"#ECEEF2":"#1D1D1F");
            label.Foreground=button.Foreground;label.FontSize=TouchStyle?13:12;label.LineHeight=label.FontSize*1.5;label.FontWeight=selected?FontWeight.SemiBold:FontWeight.Normal;label.FontFamily=Families;
            SetIcon(layout,selected?"check":null,button.Foreground);
        }
        SizePopup();
    }
    private void SizePopup()
    {
        if (!IsDropDownOpen) return;
        if (FitPopupToOptions)
        {
            surface.MinWidth = Bounds.Width;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            return;
        }

        surface.Width=Math.Max(0,Bounds.Width-(ContentBoxLayout?8:0));surface.MaxHeight=ContentBoxLayout?200:190;
        if (UseDesktopOptionOutline)
        {
            // Include the padding in the viewport so the first and last focus rings are visible.
            surface.Padding = default;
            options.Margin = ContentBoxLayout ? new Thickness(4, 4, 0, 4) : new Thickness(4);
        }
        if (PreserveOptionHorizontalOffset)
        {
            scroll.BringIntoViewOnFocusChange = false;
            scroll.Classes.Add("desktop-thin-scroll");
        }
        scroll.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
        options.Width=ContentBoxLayout?Math.Max(0,surface.Width+6):double.NaN;
        double minimum=0;
        for(var i=0;i<rows.Count;i++)
        {
            // CSS grid keeps the option track's min-content width, including the selected check.
            // A narrow font picker consequently scrolls horizontally rather than shrinking that track.
            rows[i].Label.Measure(Size.Infinity);
            minimum=Math.Max(minimum,rows[i].Label.DesiredSize.Width+16+(i==SelectedIndex?23:0));
        }
        options.MinWidth=minimum;
    }
    private static void SetIcon(Grid grid,string? name,IBrush foreground)
    {
        if (name is null) { if (grid.Children.Count > 1) grid.Children.RemoveAt(1); return; }
        if (grid.Children.Count > 1 && grid.Children[1] is PhosphorIcon existing && Equals(existing.Tag, name))
        {
            TextElement.SetForeground(existing, foreground);
            return;
        }
        if (grid.Children.Count > 1) grid.Children.RemoveAt(1);
        var icon = new PhosphorIcon(name) { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center, Tag = name };
        TextElement.SetForeground(icon, foreground); Grid.SetColumn(icon, 1); grid.Children.Add(icon);
    }
    private static NativeCssTextBlock Label()=>new(){FontFamily=Families,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis};
    private static Button Button(string id)
    {
        var b=new Button { MinWidth=0,MinHeight=0,BorderThickness=new(0),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center,Classes={"color-action"} };
        // Keep native focus/disabled state machinery without Fluent's template colors or extra padding.
        b.Theme=new ControlTheme(typeof(Button)) { Setters = { new Setter(TemplateProperty,new FuncControlTemplate<Button>((parent,scope)=>
        {
            var presenter=new global::Avalonia.Controls.Presenters.ContentPresenter { Name="PART_ContentPresenter",HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center };
            scope.Register("PART_ContentPresenter",presenter);
            presenter.Bind(global::Avalonia.Controls.Presenters.ContentPresenter.ContentProperty,parent.GetObservable(ContentControl.ContentProperty));
            presenter.Bind(global::Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty,parent.GetObservable(BackgroundProperty));
            presenter.Bind(global::Avalonia.Controls.Presenters.ContentPresenter.BorderBrushProperty,parent.GetObservable(BorderBrushProperty));
            presenter.Bind(global::Avalonia.Controls.Presenters.ContentPresenter.BorderThicknessProperty,parent.GetObservable(BorderThicknessProperty));
            presenter.Bind(global::Avalonia.Controls.Presenters.ContentPresenter.CornerRadiusProperty,parent.GetObservable(CornerRadiusProperty));
            presenter.Bind(global::Avalonia.Controls.Presenters.ContentPresenter.PaddingProperty,parent.GetObservable(PaddingProperty));
            return presenter;
        })) } };
        AutomationProperties.SetAutomationId(b,id);return b;
    }
    private static IBrush Brush(string value)=>new SolidColorBrush(Color.Parse(value));
}
