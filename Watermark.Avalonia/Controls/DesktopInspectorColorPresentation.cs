using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using static Watermark.Avalonia.Controls.DesktopColorTypography;

namespace Watermark.Avalonia.Controls;

/// <summary>Original desktop MacColorInput layout; color changes still use the inspector's shared edit transaction.</summary>
internal sealed class DesktopInspectorColorPresentation : IDisposable
{
    private static readonly string[] Colors = ["#FFFFFF", "#F5F7FA", "#DCE3EC", "#9AA6B5", "#111827", "#000000", "#2563EB", "#06B6D4", "#10B981", "#84CC16", "#F59E0B", "#EF4444", "#EC4899", "#8B5CF6", "#7C3AED", "#92400E"];
    private readonly InspectorColorField owner;
    private readonly Action<string> changed;
    private readonly Action begin, end, cancel, validated;
    private readonly Action<string> error;
    private readonly Border inline, hexSurface, fill, nativeFill, alphaSurface;
    private readonly Button expand;
    private readonly TextBlock rgb, alphaValue;
    private readonly Slider alpha;
    private readonly Flyout flyout;
    private readonly List<(string Color, Border Ring)> quick = [];
    private Color color;
    private string? committed;
    private string displayed = "";
    private bool syncing, disposed, active, normalizeOnChoice, gestureNormalizeOnChoice;
    private Color gestureColor;
    private string? gestureCommitted;
    public ColorView Palette { get; }
    public TextBox Hex { get; }
    public Button Swatch { get; }
    public bool IsOpen => inline.IsVisible || flyout.IsOpen;
    public bool IsInlineOpen => inline.IsVisible;

    public DesktopInspectorColorPresentation(InspectorColorField owner, string label, string? value, Action<string> changed, Action begin, Action end, Action cancel, Action<string> error, Action validated)
    {
        this.owner=owner;this.changed=changed;this.begin=begin;this.end=end;this.cancel=cancel;this.error=error;this.validated=validated;
        committed=Normalize(value);normalizeOnChoice=committed!=value;color=Parse(committed??"#FFFFFFFF"); owner.Spacing=6;owner.UseLayoutRounding=false;
        var title=Text(label,10,15,"#657284",700);owner.Children.Add(title);Id(title,"inspector-color-label");
        var row=new Grid{ColumnDefinitions=new("34,*,30"),ColumnSpacing=6,UseLayoutRounding=false};owner.Children.Add(row);Id(row,"inspector-color-row");
        fill=new Border{Width=32,Height=32,CornerRadius=new(6),BorderThickness=new(3),BorderBrush=Brushes.White};
        Swatch=Command("打开"+label+"色盘",fill);Swatch.Width=Swatch.Height=34;Swatch.CornerRadius=new(7);Swatch.BorderThickness=new(1);Swatch.BorderBrush=Brush("#C8D0DA");row.Children.Add(Swatch);
        Hex=new TextBox{Text=(committed??"#FFFFFFFF").ToUpperInvariant(),FontFamily=new("Consolas, Courier New, monospace"),FontSize=11,LineHeight=16.5,Height=34,MinHeight=0,MinWidth=0,Padding=new(8,0),BorderThickness=new(0),VerticalContentAlignment=VerticalAlignment.Center,Foreground=Brush("#2E3A4A"),Classes={"inspector-color-hex"}};
        AutomationProperties.SetName(Hex,label); hexSurface=new Border{Child=Hex,Background=Brushes.White,BorderBrush=Brush("#CFD6DF"),BorderThickness=new(1),CornerRadius=new(6),ClipToBounds=false};
        // The outer border owns all 34px. The editable native child occupies its content box.
        Hex.Height=32;Grid.SetColumn(hexSurface,1);row.Children.Add(hexSurface);Id(hexSurface,"inspector-color-input");
        expand=Command("展开色盘",new PhosphorIcon("caret-down"){Width=16,Height=16});expand.Width=expand.Height=30;expand.CornerRadius=new(6);expand.BorderThickness=new(1);expand.BorderBrush=Brush("#C8D0DA");expand.VerticalAlignment=VerticalAlignment.Center;
        expand.Styles.Add(new Style(s=>s.OfType<Button>()){Setters={new Setter(TemplatedControl.BackgroundProperty,Brushes.White),new Setter(TemplatedControl.ForegroundProperty,Brush("#617084"))}});
        expand.Styles.Add(new Style(s=>s.OfType<Button>().Class(":pointerover").Not(s=>s.Class(":disabled"))){Setters={new Setter(TemplatedControl.BackgroundProperty,Brush("#EDF3FB")),new Setter(TemplatedControl.ForegroundProperty,Brush("#165FBE"))}});
        Grid.SetColumn(expand,2);row.Children.Add(expand);
        var body=new StackPanel{Spacing=10};inline=new Border{Child=body,Background=Brushes.White,BorderBrush=Brush("#D2D9E2"),BorderThickness=new(1),CornerRadius=new(9),Padding=new(10),BoxShadow=BoxShadows.Parse("0 8 24 0 #1F1E293B"),IsVisible=false,UseLayoutRounding=false};owner.Children.Add(inline);Id(inline,"inspector-color-palette");AutomationProperties.SetName(inline,label+" 色盘");
        var main=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10};body.Children.Add(main);
        nativeFill=new Border{Width=56,Height=42,CornerRadius=new(7),BorderBrush=Brushes.White,BorderThickness=new(4)};
        var native=Command("选择"+label,nativeFill);native.Width=58;native.Height=44;native.CornerRadius=new(8);native.BorderThickness=new(1);native.BorderBrush=Brush("#CBD3DD");main.Children.Add(native);Id(native,"inspector-color-native");
        var copy=new StackPanel{Spacing=2,VerticalAlignment=VerticalAlignment.Center};rgb=Text("",12,18,"#202C3A",700);rgb.FontFamily=new("Consolas, Courier New, monospace");copy.Children.Add(rgb);copy.Children.Add(Text("点击色块打开系统色盘",10,15,"#7A8797"));main.Children.Add(copy);
        var grid=new Grid{ColumnDefinitions=new("*,*,*,*,*,*,*,*"),RowDefinitions=new("28,28"),ColumnSpacing=6,RowSpacing=6,UseLayoutRounding=false};body.Children.Add(grid);Id(grid,"inspector-quick-colors");
        foreach(var (hex,index) in Colors.Select((c,i)=>(c,i)))
        {
            var button=Command("使用颜色 "+hex,null);button.Background=Brush(hex);button.Height=28;button.CornerRadius=new(6);button.BorderThickness=new(2);button.BorderBrush=Brushes.White;ToolTip.SetTip(button,hex);
            var ring=new Border{Child=button,CornerRadius=new(6)};quick.Add((hex,ring));Grid.SetColumn(ring,index%8);Grid.SetRow(ring,index/8);grid.Children.Add(ring);
            button.Click+=(_,_)=>{if(CanEdit()&&inline.IsVisible)Apply(Color.FromArgb(color.A,Parse(hex).R,Parse(hex).G,Parse(hex).B));};
        }
        var alphaBody=new StackPanel{Spacing=1};var heading=new Grid{ColumnDefinitions=new("*,Auto"),Height=17.5,UseLayoutRounding=false};
        var alphaLabel=Text("透明度",10,13.5,"#657284",700);
        alphaLabel.Margin=new(0,2,0,0);alphaLabel.HorizontalAlignment=HorizontalAlignment.Left;alphaLabel.VerticalAlignment=VerticalAlignment.Top;heading.Children.Add(alphaLabel);
        alphaValue=Text("",10,13.5,"#8994A2");var output=new Border{Child=alphaValue,Padding=new(5,1,0,1),BorderThickness=new(1),BorderBrush=Brushes.Transparent,MinWidth=42};alphaValue.TextAlignment=TextAlignment.Right;Grid.SetColumn(output,1);heading.Children.Add(output);alphaBody.Children.Add(heading);
        alpha=new Slider{Minimum=0,Maximum=100,TickFrequency=1,IsSnapToTickEnabled=true,Height=20,MinHeight=0,MinWidth=0,Classes={"color-range"}};
        AutomationProperties.SetName(alpha,"透明度");alphaBody.Children.Add(alpha);
        alphaSurface=new Border{Child=alphaBody,Padding=new(0,1,0,3)};
        body.Children.Add(alphaSurface);Id(alphaSurface,"inspector-color-alpha");
        Palette=new ColorView{Color=color,IsAlphaEnabled=true,IsAlphaVisible=false,IsColorPaletteVisible=true,HexInputAlphaPosition=AlphaComponentPosition.Trailing,MaxWidth=320};
        Palette.TemplateApplied+=(_,_)=>Dispatcher.UIThread.Post(()=>{if(disposed)return;var names=new[]{"eyedropper","palette","sliders-horizontal"};foreach(var tabs in Palette.GetVisualDescendants().OfType<TabControl>())foreach(var(tab,i)in tabs.Items.OfType<TabItem>().Select((t,i)=>(t,i)))if(i<names.Length)tab.Header=new PhosphorIcon(names[i]);},DispatcherPriority.Loaded);
        flyout=new Flyout{Content=Palette};flyout.Opened+=(_,_)=>Begin();flyout.Closed+=(_,_)=>End();
        Swatch.Click+=(_,_)=>Toggle();expand.Click+=(_,_)=>Toggle();native.Click+=(_,_)=>{if(CanEdit()&&inline.IsVisible)flyout.ShowAt(native);};
        Hex.GotFocus+=(_,_)=>Focus(true);Hex.LostFocus+=(_,_)=>{Focus(false);CommitText();};
        Hex.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){CommitText();e.Handled=true;}else if(e.Key==Key.Escape){Hex.Text=(committed??"#FFFFFFFF").ToUpperInvariant();validated();Cancel();Close();e.Handled=true;}};
        Palette.ColorChanged+=(_,e)=>{if(!syncing&&CanEdit()&&flyout.IsOpen)Apply(Color.FromArgb(color.A,e.NewColor.R,e.NewColor.G,e.NewColor.B));};
        Palette.KeyDown+=(_,e)=>{if(e.Key==Key.Escape){Cancel();Close();e.Handled=true;}};
        alpha.ValueChanged+=(_,_)=>{if(!syncing&&CanEdit()&&inline.IsVisible){Begin();Apply(Color.FromArgb((byte)Math.Round(alpha.Value/100*255),color.R,color.G,color.B));}};
        alpha.AddHandler(InputElement.PointerPressedEvent,(_,_)=>Begin(),RoutingStrategies.Tunnel);alpha.AddHandler(InputElement.PointerReleasedEvent,(_,_)=>End(),RoutingStrategies.Bubble,true);alpha.PointerCaptureLost+=(_,_)=>End();
        alpha.AddHandler(InputElement.KeyDownEvent,(_,e)=>{if(e.Key==Key.Escape){Cancel();e.Handled=true;}else Begin();},RoutingStrategies.Tunnel);alpha.KeyUp+=(_,_)=>End();alpha.LostFocus+=(_,_)=>End();
        owner.PropertyChanged+=OwnerChanged;Render();
    }

    private void OwnerChanged(object? sender,AvaloniaPropertyChangedEventArgs e)
    {
        if(e.Property!=InputElement.IsEffectivelyEnabledProperty)return;
        var enabled=owner.IsEffectivelyEnabled;
        owner.Opacity=enabled?1:.58;
        alphaSurface.Opacity=enabled?1:.56;
        if(enabled)return;
        flyout.Hide();
        End();
    }
    private bool CanEdit()=>!disposed&&owner.IsEffectivelyEnabled&&owner.IsEffectivelyVisible&&TopLevel.GetTopLevel(owner)is not null;
    private void Toggle()
    {
        if (!CanEdit()) return;
        if (inline.IsVisible) Close();
        else OpenInline();
    }
    public void OpenInline()
    {
        if (disposed || inline.IsVisible) return;
        inline.IsVisible = true;
        ExpandState();
    }
    private void ExpandState(){expand.Content=new PhosphorIcon(inline.IsVisible?"caret-up":"caret-down"){Width=16,Height=16};AutomationProperties.SetName(expand,inline.IsVisible?"收起色盘":"展开色盘");}
    private void Focus(bool focused){hexSurface.BorderBrush=Brush(focused?"#2D6CDF":"#CFD6DF");hexSurface.BoxShadow=focused?BoxShadows.Parse("0 0 0 2 #242D6CDF"):default;}
    private void Begin(){if(active||!CanEdit()||!inline.IsVisible&&!flyout.IsOpen)return;gestureColor=color;gestureCommitted=committed;gestureNormalizeOnChoice=normalizeOnChoice;active=true;begin();}
    private void End(){if(!active)return;active=false;end();}
    private void Cancel(){if(!active)return;active=false;color=gestureColor;committed=gestureCommitted;normalizeOnChoice=gestureNormalizeOnChoice;Render();cancel();}
    private void Apply(Color next)
    {
        var text=Rgba(next);if(string.Equals(text,committed,StringComparison.Ordinal)&&!normalizeOnChoice)return;
        color=next;committed=text;normalizeOnChoice=false;Render();validated();changed(text);
    }
    private void Render()
    {
        syncing=true;
        try
        {
            Hex.Text=displayed=(committed??"#FFFFFFFF").ToUpperInvariant();Palette.Color=color;
            var opaque=Color.FromRgb(color.R,color.G,color.B);fill.Background=nativeFill.Background=new SolidColorBrush(opaque);rgb.Text=$"#{color.R:X2}{color.G:X2}{color.B:X2}";
            alpha.Value=Math.Round(color.A/255d*100);alphaValue.Text=$"{alpha.Value:0}%";
            foreach(var(hex,ring)in quick)ring.BoxShadow=BoxShadows.Parse(string.Equals(rgb.Text,hex,StringComparison.OrdinalIgnoreCase)?"0 0 0 2 #2D6CDF":"0 0 0 1 #C9D1DC");
        }
        finally{syncing=false;}
    }
    public void CommitText(bool force=false)
    {
        if(disposed||!force&&!CanEdit())return;
        // Displaying uppercase is CSS presentation, not an edit of legacy JSON.
        // Host save/close flushes every field, including untouched and null colors.
        if(Hex.Text==displayed){validated();return;}
        var next=Normalize(Hex.Text);if(next is null){if(force){error("请输入有效的十六进制颜色。");return;}Hex.Text=(committed??"#FFFFFFFF").ToUpperInvariant();validated();return;}
        validated();if(next==committed&&!normalizeOnChoice){Hex.Text=next.ToUpperInvariant();return;}
        committed=next;normalizeOnChoice=false;color=Parse(next);Render();changed(next);
    }
    public void Present(string? value,bool force=false)
    {if(disposed)return;var next=Normalize(value);normalizeOnChoice=next!=value;if(!force&&next==committed)return;committed=next;color=Parse(committed??"#FFFFFFFF");Render();}
    public void Close(){flyout.Hide();End();inline.IsVisible=false;ExpandState();}
    public void Dispose(){if(disposed)return;Close();disposed=true;owner.PropertyChanged-=OwnerChanged;}
    private static string? Normalize(string? value){if(string.IsNullOrWhiteSpace(value))return null;var hex=value.Trim();if(!hex.StartsWith('#'))hex="#"+hex;return hex.Length is 7 or 9&&hex[1..].All(Uri.IsHexDigit)?hex:null;}
    private static Color Parse(string value)=>Color.FromArgb(value.Length==9?Convert.ToByte(value[7..9],16):(byte)255,Convert.ToByte(value[1..3],16),Convert.ToByte(value[3..5],16),Convert.ToByte(value[5..7],16));
    private static string Rgba(Color value)=>$"#{value.R:X2}{value.G:X2}{value.B:X2}{value.A:X2}";
    private static Button Command(string name,object? content)
    {
        var button=new Button{Content=content,MinWidth=0,MinHeight=0,Padding=new(0),HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,UseLayoutRounding=false,Classes={"color-action"}};
        button.Styles.Add(new Style(s=>s.OfType<Button>().Class(":disabled")){Setters={new Setter(Visual.OpacityProperty,1d)}});AutomationProperties.SetName(button,name);return button;
    }
}
