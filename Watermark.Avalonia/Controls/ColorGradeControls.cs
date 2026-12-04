using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;
using static Watermark.Avalonia.Controls.DesktopColorTypography;

namespace Watermark.Avalonia.Controls;

/// <summary>Original desktop color inspector; shared workspace owns rendering and persistence.</summary>
public sealed class ColorGradeControls:UserControl
{
    private sealed record Section(Button Toggle,Border Panel,Border Chevron,PhosphorIcon Icon,NativeCssTextBlock Summary);
    private readonly Dictionary<string,(DesktopColorSlider Field,Func<WMColorGradeSettings,float> Read)> basic=new();
    private readonly Dictionary<string,DesktopColorSlider> hsl=new();
    private readonly Dictionary<string,Section> sections=new();
    private readonly Dictionary<string,Button> channels=new();
    private readonly Dictionary<WMHslBand,(Button Button,Border Swatch,string Color)> bands=new();
    private readonly Dictionary<string,MenuItem> presetItems=new();
    private readonly Dictionary<Button,Border> underlines=new();
    private readonly ColorCurveEditor curve=new(){DesktopInspectorStyle=true,Height=double.NaN,MinHeight=214,MinWidth=0};
    private readonly CheckBox referenceEnabled=Check("启用参考图风格"),preserveLuminance=Check("保留原图亮度"),placeholderCheck=Check("保留原图亮度");
    private readonly Image referenceImage=new(){Stretch=Stretch.None,HorizontalAlignment=HorizontalAlignment.Left};
    private readonly NativeCssTextBlock referenceName=Text("",16,21,"#1F2937"),recipeName=Text("",13,19.5,"#1F2937",700),presetCount=Text("",13,19.5,"#1F2937",700),curveTitle=Text("RGB 曲线",14.72,22.08,"#252525",800);
    private readonly DesktopColorSlider strength;
    private readonly Border placeholder,referenceCard,referencePreview,referenceActions;
    private readonly Border batchSlot=new(){IsVisible=false};
    private readonly StackPanel referenceSection;
    private readonly Button apply,save,reset,rematch,clearReference;
    private readonly bool galleryTool;
    private readonly MenuItem cancel,export,chooseReference,clearReferenceCommand,delete,presetMenu,scopeMenu;
    private readonly TextBox presetName=new()
    {
        Watermark="风格名称",MinWidth=160,Height=34,FontSize=13,Padding=new Thickness(10,0),
        VerticalContentAlignment=VerticalAlignment.Center
    };
    private WMColorRecipe recipe=new(){Name="桌面调整"};
    private WMColorRecipe? fieldStart;
    private string activeSection="Basic",channel="RGB",presetSignature="";
    private WMHslBand band=WMHslBand.Red;
    private bool updating,available=true,busy,presetMutationBusy;
    private string? selectedPreset;
    private (long Session, string Recipe)? presetNameOwner;
    private string? suggestedPresetName;
    public event Action<WMColorRecipe>? RecipeChanged;
    public event Action<WMApplyScope>? ScopeChanged;
    public event Action? ApplyRequested,CancelRequested,ChooseReferenceRequested,ClearReferenceRequested,ExportRequested;
    public event Action<string>? SavePresetRequested,PresetSelected,DeletePresetRequested;

    public ColorGradeControls() : this(false) { }

    public ColorGradeControls(bool galleryTool)
    {
        this.galleryTool=galleryTool;
        UseLayoutRounding=false;ClipToBounds=true;FontFamily=Family;
        var root=new Grid{RowDefinitions=new("*,Auto")};var body=new StackPanel{Margin=galleryTool?new Thickness(12,12,12,16):new Thickness(14,14,12,18),VerticalAlignment=VerticalAlignment.Top};
        placeholderCheck.IsEnabled=false;placeholderCheck.Height=20;placeholder=Card(placeholderCheck,new Thickness(12,7));placeholder.MinHeight=36;placeholder.Margin=new Thickness(0,0,0,14);body.Children.Add(placeholder);
        referenceSection=new StackPanel{Spacing=10,Margin=new Thickness(0,0,0,14),IsVisible=false};var heading=new Grid();var headingCopy=new StackPanel{Spacing=3,HorizontalAlignment=HorizontalAlignment.Left};var kicker=Text("REFERENCE LOOK",11,16.5,"#7B8492",760);var title=Text("参考风格",15,18.75,"#182131",760);headingCopy.Children.Add(kicker);headingCopy.Children.Add(title);heading.Children.Add(headingCopy);referenceSection.Children.Add(heading);
        var referenceBody=new StackPanel();var metrics=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=8,Margin=new Thickness(0,0,0,10)};
        var recipeMetric=Metric(recipeName,"当前预设");var countMetric=Metric(presetCount,"预设");metrics.Children.Add(recipeMetric);Grid.SetColumn(countMetric,1);metrics.Children.Add(countMetric);referenceBody.Children.Add(metrics);
        referenceEnabled.Margin=new Thickness(0,0,0,12);referenceBody.Children.Add(referenceEnabled);
        strength=Number("风格强度",0,100,1,"0","%",value=>Change(next=>{next.ReferenceMapping.Strength=(float)value;next.ReferenceMapping.IsConfigured=true;}));referenceBody.Children.Add(strength);
        preserveLuminance.Margin=new Thickness(0,4,0,12);referenceBody.Children.Add(preserveLuminance);
        var imageBody=new StackPanel{Spacing=6};imageBody.Children.Add(referenceImage);var captionLine=new Border{Child=referenceName,Height=24};referenceName.VerticalAlignment=VerticalAlignment.Center;referenceName.HorizontalAlignment=HorizontalAlignment.Left;imageBody.Children.Add(captionLine);referencePreview=new Border{Child=imageBody};referenceBody.Children.Add(referencePreview);
        var referenceButtons=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=6};rematch=ActionButton("重新匹配当前图片",()=>ChooseReferenceRequested?.Invoke(),false,true);clearReference=ActionButton("清除参考风格",()=>ClearReferenceRequested?.Invoke(),false,true);referenceButtons.Children.Add(rematch);Grid.SetColumn(clearReference,1);referenceButtons.Children.Add(clearReference);
        referenceActions=new Border{Child=referenceButtons,Margin=new Thickness(0,10,0,0),Padding=new Thickness(0,8,0,0),BorderThickness=new Thickness(0,1,0,0),BorderBrush=Brush("#1F64748B")};referenceBody.Children.Add(referenceActions);
        referenceCard=Card(referenceBody,new(12));referenceSection.Children.Add(referenceCard);body.Children.Add(referenceSection);
        referenceEnabled.IsCheckedChanged+=(_,_)=>{if(!updating)Change(next=>{next.ReferenceMapping.Enabled=referenceEnabled.IsChecked==true;next.ReferenceMapping.IsConfigured=true;});};preserveLuminance.IsCheckedChanged+=(_,_)=>{if(!updating)Change(next=>{next.ReferenceMapping.PreserveLuminance=preserveLuminance.IsChecked==true;next.ReferenceMapping.IsConfigured=true;});};
        var basicPanel=new StackPanel();var hint=Text("滑杆表示人工微调；蓝色“自动”值来自当前参考风格。",12,17.4,"#64748B");hint.TextWrapping=TextWrapping.Wrap;hint.Margin=new Thickness(0,2,0,12);basicPanel.Children.Add(hint);
        AddBasic("曝光","Exposure",g=>g.Exposure,(g,v)=>g.Exposure=v,-5,5,.05,"0.00"," EV");AddBasic("对比度","Contrast",g=>g.Contrast,(g,v)=>g.Contrast=v);AddBasic("高光","Highlights",g=>g.Highlights,(g,v)=>g.Highlights=v);AddBasic("阴影","Shadows",g=>g.Shadows,(g,v)=>g.Shadows=v);AddBasic("白色","Whites",g=>g.Whites,(g,v)=>g.Whites=v);AddBasic("黑色","Blacks",g=>g.Blacks,(g,v)=>g.Blacks=v);AddBasic("色温","Temperature",g=>g.Temperature,(g,v)=>g.Temperature=v);AddBasic("色调","Tint",g=>g.Tint,(g,v)=>g.Tint=v);AddBasic("自然饱和度","Vibrance",g=>g.Vibrance,(g,v)=>g.Vibrance=v);AddBasic("饱和度","Saturation",g=>g.Saturation,(g,v)=>g.Saturation=v);
        void AddBasic(string label,string key,Func<WMColorGradeSettings,float> read,Action<WMColorGradeSettings,float> write,double min=-100,double max=100,double step=1,string format="0",string suffix=""){var field=Number(label,min,max,step,format,suffix,v=>Change(next=>write(next.Grade,(float)v)));basic[key]=(field,read);basicPanel.Children.Add(field);}
        AddSection("Basic","基础调色","10 项",basicPanel,false);
        var curvePanel=new StackPanel{Spacing=10};var tabGrid=new Grid{ColumnDefinitions=new("*,*,*,*")};
        var channelNames=new[]{"RGB","R","G","B"};for(var i=0;i<4;i++){var name=channelNames[i];var b=SmallButton(name+" 曲线",()=>{channel=name;RefreshFields();});b.Content=Text(name,11,16.5,"#687386",700);b.Height=27;b.Padding=new Thickness(5,0);b.BorderThickness=new Thickness(0,0,i==3?0:1,0);b.BorderBrush=Brush("#2164748B");b.HorizontalContentAlignment=HorizontalAlignment.Center;channels[name]=b;var shell=Underlined(b);Grid.SetColumn(shell,i);tabGrid.Children.Add(shell);Id(b,"color-channel");}
        var tabs=new Border{Child=tabGrid,Background=Brush("#F2F4F7"),BorderBrush=Brush("#2964748B"),BorderThickness=new(1),CornerRadius=new(6),ClipToBounds=true};curvePanel.Children.Add(tabs);
        var curveBody=new StackPanel{Spacing=10};var curveHeading=new Grid{ColumnDefinitions=new("*,40"),Height=40};var curveCopy=new StackPanel{Spacing=2,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};curveCopy.Children.Add(curveTitle);var curveDescription=Text("拖动节点调整亮度映射",9.92,14.88,"#858585");curveCopy.Children.Add(curveDescription);curveHeading.Children.Add(curveCopy);
        var curveReset=SmallButton("重置当前曲线",()=>Change(next=>WriteCurve(next.Grade,WMCurvePoint.Identity())));curveReset.Content=Icon("arrow-counter-clockwise",20,"#5D5D5D");curveReset.Width=curveReset.Height=40;curveReset.HorizontalContentAlignment=HorizontalAlignment.Center;Grid.SetColumn(curveReset,1);curveHeading.Children.Add(curveReset);curveBody.Children.Add(curveHeading);curveBody.Children.Add(curve);
        var curveFrame=new Border{Child=curveBody,Padding=new(8),MinHeight=270};curvePanel.Children.Add(curveFrame);curve.PointsChanged+=points=>{if(curve.IsEffectivelyVisible)Change(next=>WriteCurve(next.Grade,points));};AddSection("Curves","色调曲线","RGB · R · G · B",curvePanel,true);
        var hslPanel=new StackPanel();var bandField=new StackPanel{Spacing=7,Margin=new Thickness(0,0,0,12)};var bandLabel=Text("颜色范围",12,18,"#3B4658",680);bandField.Children.Add(bandLabel);
        var bandGrid=new Grid{ColumnDefinitions=new("*,*,*,*"),RowDefinitions=new("30,30"),RowSpacing=5,ColumnSpacing=5};var labels=new[]{"红","橙","黄","绿","青","蓝","紫","洋红"};var colors=new[]{"#EF4444","#F28C28","#E5B700","#2CA56C","#16A6B6","#3478F6","#8657D8","#D946A8"};
        for(var i=0;i<8;i++){var value=(WMHslBand)i;var b=SmallButton(labels[i]+"色 HSL",()=>{band=value;RefreshFields();});var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=5,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};var swatch=new Border{Width=9,Height=9,Background=Brush(colors[i]),BorderBrush=Brush("#170F172A"),BorderThickness=new(1),CornerRadius=new(999),VerticalAlignment=VerticalAlignment.Center};row.Children.Add(swatch);row.Children.Add(Text(labels[i],10,15,"#596579",680));b.Content=row;b.Height=30;b.MinWidth=0;b.Padding=new Thickness(4,0);b.BorderThickness=new(1);b.CornerRadius=new(6);b.HorizontalContentAlignment=HorizontalAlignment.Center;bands[value]=(b,swatch,colors[i]);var shell=Underlined(b);Grid.SetColumn(shell,i%4);Grid.SetRow(shell,i/4);bandGrid.Children.Add(shell);Id(b,"color-band");Id(swatch,"color-band-swatch");}
        bandField.Children.Add(bandGrid);hslPanel.Children.Add(bandField);AddHsl("色相","Hue",(a,v)=>a.Hue=v);AddHsl("饱和度","Saturation",(a,v)=>a.Saturation=v);AddHsl("明度","Luminance",(a,v)=>a.Luminance=v);
        void AddHsl(string label,string key,Action<WMHslAdjustment,float> write){var f=Number("HSL "+label,-100,100,1,"0","",v=>Change(next=>write(next.Grade.Hsl[band],(float)v)),label);hsl[key]=f;hslPanel.Children.Add(f);}
        AddSection("Hsl","分色调整","红",hslPanel,false);
        var scroll=new ScrollViewer{Content=body,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Top,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,AllowAutoHide=false};
        if(galleryTool)scroll.Classes.Add("desktop-webview-scroll");
        else scroll.Styles.Add(new Style(s=>s.OfType<ScrollBar>()){Setters={new Setter(WidthProperty,10d),new Setter(MinWidthProperty,0d),new Setter(MaxWidthProperty,10d)}});
        root.Children.Add(scroll);
        var actions=new Grid{ColumnDefinitions=new("*,*"),RowDefinitions=galleryTool?new("32,36"):new("34,38"),ColumnSpacing=8,RowSpacing=8};
        reset=ActionButton("重置人工调整",()=>Replace(new(){Name="桌面调整"}),false,subtle:false);
        save=ActionButton("保存调色风格",Save,false,subtle:true);
        apply=ActionButton("应用到当前照片",()=>ApplyRequested?.Invoke(),true,subtle:false);
        if(galleryTool)
        {
            reset.Height=save.Height=32;
            reset.BorderBrush=StudioTheme.Border;
            reset.CornerRadius=save.CornerRadius=new(7);
            apply.Height=36;
        }
        actions.Children.Add(reset);
        Grid.SetColumn(save,1);actions.Children.Add(save);
        Grid.SetRow(apply,1);Grid.SetColumnSpan(apply,2);actions.Children.Add(apply);
        Control footerBody=actions;
        if(galleryTool)
        {
            batchSlot.Margin=new Thickness(0,8,0,0);
            footerBody=new StackPanel{Children={actions,batchSlot}};
        }
        var footer=new Border{Child=footerBody,Padding=new Thickness(12),Background=Brush("#FAFFFFFF"),BorderBrush=StudioTheme.Border,BorderThickness=new Thickness(0,1,0,0),BoxShadow=BoxShadows.Parse("0 -8 24 0 #0F233142")};Grid.SetRow(footer,1);root.Children.Add(footer);Content=new Border{Child=root,Background=StudioTheme.PanelSurface,BorderBrush=StudioTheme.Border,BorderThickness=galleryTool?default:new Thickness(1,0,0,0)};
        cancel=Menu("取消未应用调整",()=>CancelRequested?.Invoke());export=Menu("导出成片",()=>ExportRequested?.Invoke());chooseReference=Menu("选择参考图",()=>ChooseReferenceRequested?.Invoke());clearReferenceCommand=Menu("清除参考风格",()=>ClearReferenceRequested?.Invoke());delete=Menu("删除所选风格",()=>{if(selectedPreset is{} id)DeletePresetRequested?.Invoke(id);});presetMenu=new MenuItem{Header="调色风格"};scopeMenu=new MenuItem{Header="调色应用范围",IsVisible=!galleryTool};
        foreach(var(value,label)in new[]{(WMApplyScope.Current,"当前照片"),(WMApplyScope.Selected,"选中照片")}){var item=Menu(label,()=>ScopeChanged?.Invoke(value));item.Tag=value;scopeMenu.Items.Add(item);}
        var nameBody=new StackPanel{Spacing=4};nameBody.Children.Add(Text("调色风格名称",11,16.5,"#64748B"));nameBody.Children.Add(presetName);AutomationProperties.SetName(presetName,"调色风格名称");ContextMenu=new ContextMenu{ItemsSource=new object[]{chooseReference,clearReferenceCommand,presetMenu,new MenuItem{Header=nameBody,StaysOpenOnClick=true},delete,scopeMenu,new Separator(),cancel,export}};
        delete.Icon=Icon("trash",16,"#A84437");
        presetName.AddHandler(InputElement.KeyDownEvent,(_,args)=>
        {
            if(args.Key!=Key.Enter||!save.IsEnabled)return;
            args.Handled=true;
            Save();
            ContextMenu.Close();
        },RoutingStrategies.Tunnel);
        Id(this,"color-inspector");Id(root,"color-layout");Id(scroll,"color-scroll");referenceSection.Classes.Add("color-block");placeholder.Classes.Add("color-block");Id(heading,"color-reference-heading");Id(kicker,"color-reference-kicker");Id(title,"color-reference-title");Id(placeholder,"color-placeholder");Id(referenceCard,"color-card");Id(metrics,"color-metrics");Id(referencePreview,"color-reference-preview");Id(referenceImage,"color-reference-image");Id(referenceName,"color-reference-name");Id(referenceActions,"color-reference-actions");Id(rematch,"color-reference-action");Id(clearReference,"color-reference-action");Id(hint,"color-hint");Id(tabs,"color-channel-tabs");Id(curveFrame,"color-curve-frame");Id(curveHeading,"color-curve-heading");Id(curveTitle,"color-curve-title");Id(curveDescription,"color-curve-description");Id(curveReset,"color-curve-reset");Id(curve,"color-curve-graph");Id(bandField,"color-band-field");Id(bandLabel,"color-band-label");Id(bandGrid,"color-bands");Id(footer,"color-footer");Id(actions,"color-actions");Id(apply,"color-apply");Id(save,"color-save");Id(reset,"color-reset");RefreshFields();

        void AddSection(string key,string label,string summary,Control panel,bool curveSection)
        {
            var section=new StackPanel{Margin=new Thickness(0,0,0,8)};var heading=new Grid{ColumnDefinitions=new("*,Auto,16"),ColumnSpacing=8};var title=new StackPanel{Spacing=2,VerticalAlignment=VerticalAlignment.Center};var small=Text(key.ToUpperInvariant(),9,9.9,"#8A94A3",760);small.LetterSpacing=.36;var strong=Text(label,13,16.25,"#182131",700);title.Children.Add(small);title.Children.Add(strong);heading.Children.Add(title);
            var summaryText=Text(summary,10,15,"#8A94A3");summaryText.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(summaryText,1);heading.Children.Add(summaryText);
            var icon=Icon("caret-down",16,"#758092");var chevron=new Border{Child=icon,Width=16,Height=19.2265625,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(chevron,2);heading.Children.Add(chevron);
            var toggle=SmallButton(label,()=>{activeSection=activeSection==key?"":key;RefreshFields();});toggle.Content=heading;toggle.Padding=new Thickness(12,7,10,7);toggle.BorderThickness=new(1);toggle.BorderBrush=Brush("#2964748B");toggle.CornerRadius=new(8);toggle.Height=48;toggle.Background=Brushes.White;toggle.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var card=Card(panel,new Thickness(12,12,12,curveSection?12:7));card.CornerRadius=new CornerRadius(0,0,8,8);card.IsVisible=key==activeSection;sections[key]=new(toggle,card,chevron,icon,summaryText);section.Children.Add(toggle);section.Children.Add(card);body.Children.Add(section);
            section.Classes.Add("color-block");Id(section,"color-section");Id(toggle,"color-section-toggle");Id(title,"color-section-caption");Id(small,"color-section-kicker");Id(strong,"color-section-title");Id(summaryText,"color-section-summary");Id(chevron,"color-section-chevron");Id(card,"color-section-panel");
        }
    }
    private DesktopColorSlider Number(string label,double min,double max,double step,string format,string unit,Action<double> changed,string? visibleLabel=null)
    {
        var f=new DesktopColorSlider(visibleLabel??label,min,max,step,format,unit,changed,()=>fieldStart=WMColorRecipeSnapshot.Copy(recipe),()=>fieldStart=null,()=>{if(fieldStart is{} before)Replace(before);fieldStart=null;});if(visibleLabel is not null){AutomationProperties.SetName(f.Number,label);AutomationProperties.SetName(f.Track,label);}return f;
    }
    public void Present(WMWorkspaceState state,bool engineAvailable,Bitmap? reference)
    {
        recipe=WMColorRecipeSnapshot.Copy(state.ColorGradeTool.Draft)!;recipe.Normalize();available=engineAvailable;busy=state.ColorGradeTool.IsBusy;updating=true;
        try
        {
            var has=recipe.ReferenceProfile is not null;referenceSection.IsVisible=has;placeholder.IsVisible=false;referenceEnabled.IsChecked=recipe.ReferenceMapping.Enabled;preserveLuminance.IsChecked=recipe.ReferenceMapping.PreserveLuminance;
            referenceEnabled.IsEnabled=preserveLuminance.IsEnabled=strength.IsEnabled=clearReferenceCommand.IsEnabled=has&&available&&!busy;referenceImage.Source=reference;referencePreview.IsVisible=referenceActions.IsVisible=has&&reference is not null;
            referenceName.Text=state.ColorGradeTool.Reference.DisplayName??recipe.ReferenceProfile?.SourceName??"";recipeName.Text=recipe.DisplayName;presetCount.Text=state.ColorGradeTool.Presets.Count.ToString();
            apply.IsEnabled=available&&!busy&&state.CurrentMediaId is not null;var applyLabel=state.ApplyScope==WMApplyScope.Current?"应用到当前照片":"应用到选中照片";((TextBlock)apply.Content!).Text=applyLabel;AutomationProperties.SetName(apply,applyLabel);reset.IsEnabled=rematch.IsEnabled=clearReference.IsEnabled=available&&!busy;
            cancel.IsEnabled=state.HasTransientEdits&&state.TransientEditMode==WMWorkspaceMode.ColorGrade;chooseReference.IsEnabled=available&&!busy;export.IsEnabled=!busy;selectedPreset=state.ColorGradeTool.SelectedPresetId;
            var nameOwner=(state.SessionGeneration,recipe.Id);
            var suggestion=state.ColorGradeTool.Presets.FirstOrDefault(preset=>preset.Id==selectedPreset)?.Name??recipe.DisplayName;
            if(presetNameOwner!=nameOwner||presetName.Text==suggestedPresetName)
                presetName.Text=suggestion;
            presetNameOwner=nameOwner;
            suggestedPresetName=suggestion;
            RefreshPresetCommands();
            var signature=string.Join('|',state.ColorGradeTool.Presets.Select(p=>p.Id+":"+p.Name));if(signature!=presetSignature){presetSignature=signature;presetMenu.Items.Clear();presetItems.Clear();foreach(var p in state.ColorGradeTool.Presets){MenuItem? item=null;var id=p.Id;item=Menu(p.Name,()=>{if(presetItems.TryGetValue(id,out var current)&&ReferenceEquals(current,item))PresetSelected?.Invoke(id);});presetItems[id]=item;presetMenu.Items.Add(item);}}
            foreach(var(id,item)in presetItems)
            {
                if(id==selectedPreset) item.Icon??=Icon("check",16,"#2878E5");
                else item.Icon=null;
            }
            foreach(var item in scopeMenu.Items.OfType<MenuItem>())item.Icon=item.Tag is WMApplyScope v&&v==state.ApplyScope?new PhosphorIcon("check"):null;
            foreach(var f in basic.Values)f.Field.IsEnabled=available&&!busy;foreach(var f in hsl.Values)f.IsEnabled=available&&!busy;curve.IsEnabled=available&&!busy;
        }
        finally{updating=false;}
        RefreshFields();
    }
    private void RefreshFields()
    {
        foreach(var f in basic.Values)f.Field.SetValue(f.Read(recipe.Grade),recipe.GeneratedBaseGrade is{} auto?f.Read(auto):null);strength.SetValue(recipe.ReferenceMapping.Strength);
        var current=recipe.Grade.Hsl[band];hsl["Hue"].SetValue(current.Hue);hsl["Saturation"].SetValue(current.Saturation);hsl["Luminance"].SetValue(current.Luminance);
        foreach(var(key,s)in sections){var open=key==activeSection;s.Panel.IsVisible=open;s.Toggle.CornerRadius=open?new CornerRadius(8,8,0,0):new(8);s.Chevron.Width=open?16:19.2265625;s.Chevron.Height=open?19.2265625:16;s.Icon.RenderTransform=new RotateTransform(open?0:-90);s.Panel.BorderBrush=Brush("#2964748B");}
        sections["Hsl"].Summary.Text=BandLabel(band);
        foreach(var(key,b)in channels){var selected=key==channel;var color=key switch{"R"=>"#EF5350","G"=>"#2CA56C","B"=>"#3478F6",_=>"#3D495B"};b.Background=selected?Brushes.White:Brushes.Transparent;underlines[b].Background=Brush(color);underlines[b].IsVisible=selected;if(b.Content is TextBlock t)t.Foreground=Brush(selected?key switch{"R"=>"#C93C39","G"=>"#238657","B"=>"#2865CF",_=>"#273345"}:"#687386");}
        foreach(var(key,entry)in bands){var selected=key==band;var color=Color.Parse(entry.Color);entry.Button.Background=selected?Mix(color,Color.Parse("#FFFFFF"),.09):Brush("#F7F8FA");entry.Button.BorderBrush=selected?Mix(color,Color.Parse("#CBD2DC"),.62):Brush("#2664748B");underlines[entry.Button].Background=new SolidColorBrush(color);underlines[entry.Button].IsVisible=selected;if(entry.Button.Content is StackPanel p&&p.Children[1] is TextBlock label)label.Foreground=Brush(selected?"#273244":"#596579");}
        curveTitle.Text=channel+" 曲线";curve.SetPoints(ReadCurve(recipe.Grade),channel);
    }
    private bool CanEdit()=>!updating&&available&&!busy&&IsEffectivelyVisible&&IsEffectivelyEnabled;
    private void Change(Action<WMColorRecipe> mutation){if(!CanEdit())return;var next=WMColorRecipeSnapshot.Copy(recipe)!;mutation(next);next.UserAdjustments=next.Grade;Replace(next);}
    private void Replace(WMColorRecipe value){if(!CanEdit())return;recipe=WMColorRecipeSnapshot.Copy(value)!;recipe.Normalize();RefreshFields();RecipeChanged?.Invoke(WMColorRecipeSnapshot.Copy(recipe)!);}
    public void SetBatchAction(Control? action)
    {
        batchSlot.Child=action;
        batchSlot.IsVisible=action is not null;
    }
    public void SetBatchActionVisible(bool visible) => batchSlot.IsVisible=visible && batchSlot.Child is not null;
    public void SetPresetMutationBusy(bool value)
    {
        presetMutationBusy=value;
        RefreshPresetCommands();
    }
    private void RefreshPresetCommands()
    {
        save.IsEnabled=presetName.IsEnabled=available&&!busy&&!presetMutationBusy;
        delete.IsEnabled = selectedPreset is not null && !WMFilmLooks.IsBuiltInPreset(selectedPreset) && !busy && !presetMutationBusy;
    }
    private void Save()
    {
        if(!CanEdit()||presetMutationBusy)return;
        var name=(presetName.Text??recipe.DisplayName).Trim();
        if(string.IsNullOrWhiteSpace(name)||name is "桌面调整" or "工作台调整" or "未命名调色")
            name=$"调色预设 {DateTime.Now:MMdd HHmm}";
        presetName.Text=name;
        SavePresetRequested?.Invoke(name);
    }
    private IReadOnlyList<WMCurvePoint> ReadCurve(WMColorGradeSettings g)=>channel switch{"R"=>g.RedCurve,"G"=>g.GreenCurve,"B"=>g.BlueCurve,_=>g.MasterCurve};
    private void WriteCurve(WMColorGradeSettings g,IReadOnlyList<WMCurvePoint> points){var copy=WMCurvePoint.Normalize(points);switch(channel){case"R":g.RedCurve=copy;break;case"G":g.GreenCurve=copy;break;case"B":g.BlueCurve=copy;break;default:g.MasterCurve=copy;break;}}
    private MenuItem Menu(string label,Action action){var m=new MenuItem{Header=label};AutomationProperties.SetName(m,label);m.Click+=(_,_)=>{if(m.IsEnabled&&IsEffectivelyVisible&&IsEffectivelyEnabled)action();};return m;}
    private Grid Underlined(Button b){var line=new Border{Height=2,VerticalAlignment=VerticalAlignment.Bottom,IsHitTestVisible=false};underlines[b]=line;var shell=new Grid{ClipToBounds=true};shell.Children.Add(b);shell.Children.Add(line);return shell;}
    private static PhosphorIcon Icon(string name,double size,string color){var icon=new PhosphorIcon(name){Width=size,Height=size,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};TextElement.SetForeground(icon,Brush(color));return icon;}
    private static Button SmallButton(string label,Action action){var b=new Button{MinWidth=0,MinHeight=0,Padding=new(0),BorderThickness=new(0),Background=Brushes.Transparent,Classes={"desktop-color"},VerticalContentAlignment=VerticalAlignment.Center};AutomationProperties.SetName(b,label);b.Click+=(_,_)=>{if(b.IsEffectivelyVisible&&b.IsEffectivelyEnabled)action();};return b;}
    private static Button ActionButton(string label,Action action,bool primary,bool small=false,bool subtle=false)
    {
        var b=SmallButton(label,action);
        var fg=primary?"#FFFFFF":subtle?"#1D4ED8":"#334155";
        var t=Text(label,small?11:13,small?16:18,fg,primary?600:500);
        b.Content=t;
        b.Height=small?28:primary?38:34;
        b.Padding=new Thickness(small?10:12,0);
        b.Background=primary?StudioTheme.Accent:subtle?StudioTheme.AccentSoft:StudioTheme.ChromeSurface;
        b.BorderThickness=primary?default:new Thickness(1);
        b.BorderBrush=primary?null:subtle?StudioTheme.AccentBorder:StudioTheme.BorderStrong;
        b.CornerRadius=new(small?6:8);
        b.HorizontalAlignment=HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment=HorizontalAlignment.Center;
        return b;
    }
    private static CheckBox Check(string label){var c=new CheckBox{Content=Text(label,12,18,"#3B4658",680),Height=18,MinHeight=0,Padding=new(0),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,Classes={"color-check"}};AutomationProperties.SetName(c,label);Id(c,"color-check");return c;}
    private static Border Card(Control child,Thickness padding)=>new(){Child=child,Padding=padding,Background=Brushes.White,BorderBrush=Brush("#2964748B"),BorderThickness=new(1),CornerRadius=new(8),Classes={"color-card"}};
    private static Border Metric(TextBlock value,string label){var body=new StackPanel{Spacing=3};body.Children.Add(value);var caption=Text(label,11,16.5,"#7B8492");body.Children.Add(caption);var card=new Border{Child=body,Padding=new(8),Background=Brush("#F2F5F9"),CornerRadius=new(7)};value.TextTrimming=TextTrimming.CharacterEllipsis;Id(card,"color-metric");Id(value,"color-metric-value");Id(caption,"color-metric-label");return card;}
    private static Border Shadow(Control b)=>new(){Child=b,CornerRadius=new(4),BoxShadow=new BoxShadows(new BoxShadow{OffsetY=3,Blur=1,Spread=-2,Color=Color.Parse("#33000000")},[new BoxShadow{OffsetY=2,Blur=2,Color=Color.Parse("#24000000")},new BoxShadow{OffsetY=1,Blur=5,Color=Color.Parse("#1F000000")}])};
    private static IBrush Mix(Color a,Color b,double ratio)=>new SolidColorBrush(Color.FromRgb((byte)Math.Round(a.R*ratio+b.R*(1-ratio)),(byte)Math.Round(a.G*ratio+b.G*(1-ratio)),(byte)Math.Round(a.B*ratio+b.B*(1-ratio))));
    private static string BandLabel(WMHslBand b)=>b switch{WMHslBand.Red=>"红",WMHslBand.Orange=>"橙",WMHslBand.Yellow=>"黄",WMHslBand.Green=>"绿",WMHslBand.Aqua=>"青",WMHslBand.Blue=>"蓝",WMHslBand.Purple=>"紫",_=>"洋红"};
}
