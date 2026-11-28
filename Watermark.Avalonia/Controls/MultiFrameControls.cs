using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>Original desktop stack presentation. Shared controllers own all image work.</summary>
public sealed class MultiFrameControls : UserControl
{
    private sealed record Option<T>(T Value,string Label){public override string ToString()=>Label;}
    private sealed record Frame(Border Root, Border RoleFrame, RectangleGeometry RoleClip, TextBlock Name,
        Button Light, Button Dark, Button Reference, MenuItem Exclude);
    private static readonly FontFamily Families=new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    private readonly StackPanel content=new(){Spacing=10,Margin=new Thickness(14,14,12,32),VerticalAlignment=VerticalAlignment.Top},workspace=new(),frames=new(),advanced=new(){Spacing=10};
    private readonly Dictionary<string,Frame> rows=new(StringComparer.Ordinal);
    private readonly TextBlock count=Text("0 张",12,18,"#155FCF",760),capability=Text("",16,24,"#31577F"),progressText=Text("",12,18,"#1F2937");
    private readonly SummaryPanel summary=new();
    private readonly Border surface, frameList;
    private readonly Border capabilityCard;
    private readonly Border advancedCard;
    private readonly Border progressLayout;
    private readonly MultiFrameProgressBar progress = new() { Height = 6, CornerRadius = new(4) };
    private readonly Button starTrail,staticSky,preview,apply;
    private readonly NativeSelect alignment=Choice("多帧对齐方式"),reduction=Choice("多帧合成算法");
    private readonly NativeNumberInput sigmaLow,sigmaHigh,iterations;
    private readonly CheckBox normalize=Check("曝光归一化"),repair=Check("坏点修复"),crop=Check("有效区域自动裁切");
    private readonly MenuItem save,discard,export,cancel,automatic;
    private WMMultiFrameDraft draft=new(WMStackMode.StarTrail,new Dictionary<string,WMFrameRole?>(),false,true,false);
    private bool updating,busy;
    private double frameBorderWidth = 1;
    private (string? Id, long Generation, WMWorkspaceMode Mode)? numberContext;
    private bool hadTransientEdits;
    private WMMultiFrameAdvancedDraft Advanced=>draft.Advanced??WMMultiFrameAdvancedDraft.CreateDefault(draft.Mode);
    public event Action<WMMultiFrameDraft>? DraftChanged;
    public event Action? PreviewRequested,ApplyRequested,SaveRequested,DiscardRequested,CancelRequested,ExportRequested;

    public MultiFrameControls()
    {
        UseLayoutRounding=false;ClipToBounds=true;FontFamily=Families;
        var heading=new Grid{ColumnDefinitions=new("*,Auto")};var title=new StackPanel{Spacing=3,HorizontalAlignment=HorizontalAlignment.Left};
        var kicker=Text("MULTI-FRAME",11,16.5,"#7B8492",760);var caption=Text("多帧影像",15,18.75,"#182131",760);title.Children.Add(kicker);title.Children.Add(caption);heading.Children.Add(title);
        var pill=new Border{Child=count,Padding=new Thickness(8,4),Background=Brush("#1F2F81FF"),BorderBrush=Brush("#472F81FF"),BorderThickness=new(1),CornerRadius=new(999),VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(pill,1);heading.Children.Add(pill);content.Children.Add(heading);
        var hint = Text("可直接应用，或先用 1600px 代理预览；“应用合成”始终重新生成全分辨率 16-bit 母版。", 12, 17.4, "#64748B");
        hint.TextWrapping = TextWrapping.Wrap;
        hint.UseCjkQuoteWrapping = true;
        hint.PreserveLastLineAtNaturalHeight = true;
        hint.Margin = new Thickness(0, 2, 0, 12);
        var hintCard = Card(hint, 12);
        content.Children.Add(hintCard);
        var capabilityBody=new Grid{ColumnDefinitions=new("Auto,*"),ColumnSpacing=12};var capabilityTitle=Text("配准能力受限",16,24,"#31577F",700);capabilityTitle.TextWrapping=TextWrapping.Wrap;capability.TextWrapping=TextWrapping.Wrap;capability.HorizontalAlignment=HorizontalAlignment.Left;capabilityBody.Children.Add(capabilityTitle);Grid.SetColumn(capability,1);capabilityBody.Children.Add(capability);
        capabilityCard=Card(capabilityBody,0);capabilityCard.Padding=new Thickness(12,10);capabilityCard.Background=Brush("#EEF5FF");capabilityCard.BorderBrush=Brush("#C9DFFB");capabilityCard.Margin=new Thickness(0,14,0,0);capabilityCard.IsVisible=false;workspace.Children.Add(capabilityCard);
        var modes=new StackPanel{Spacing=10};starTrail=Mode("星轨","Maximum · 不对齐",WMStackMode.StarTrail);staticSky=Mode("银河堆栈","星点配准 · Sigma",WMStackMode.StaticSky);modes.Children.Add(starTrail);modes.Children.Add(staticSky);var modeLayout=new Border{Child=modes,Padding=new Thickness(0,12)};workspace.Children.Add(modeLayout);
        var summaryLayout=new Border{Child=summary,Padding=new Thickness(0,0,0,12)};workspace.Children.Add(summaryLayout);
        var frameScroll = new DevicePixelScrollViewer(11, MidpointRounding.ToNegativeInfinity)
        {
            Content = frames,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            AllowAutoHide = false,
            Classes = { "desktop-webview-scroll", "frame-list-scroll" }
        };
        frameList=Card(frameScroll,0);frameList.MinHeight=96;frameList.MaxHeight=310;workspace.Children.Add(frameList);
        alignment.ItemsSource=new[]{new Option<WMAlignmentMode>(WMAlignmentMode.None,"不对齐"),new Option<WMAlignmentMode>(WMAlignmentMode.Stars,"星点配准")};
        reduction.ItemsSource=new[]{new Option<WMReductionMode>(WMReductionMode.Maximum,"最大值 Maximum"),new Option<WMReductionMode>(WMReductionMode.Lighten,"变亮 Lighten"),new Option<WMReductionMode>(WMReductionMode.WinsorizedMean,"Winsorized Mean"),new Option<WMReductionMode>(WMReductionMode.SigmaClippedMean,"Sigma-Clipped Mean")};
        advanced.Children.Add(ChoiceLabel("对齐",alignment));advanced.Children.Add(ChoiceLabel("合成算法",reduction));
        sigmaLow=Number("Sigma Low",1,8,.1m,v=>Advanced with{SigmaLow=(double)v});sigmaHigh=Number("Sigma High",1,8,.1m,v=>Advanced with{SigmaHigh=(double)v});iterations=Number("迭代",1,5,1,v=>Advanced with{SigmaIterations=(int)v},wholeNumbers:true);
        advanced.Children.Add(NumberLabel("Sigma Low",sigmaLow));advanced.Children.Add(NumberLabel("Sigma High",sigmaHigh));advanced.Children.Add(NumberLabel("迭代",iterations));advanced.Children.Add(normalize);advanced.Children.Add(repair);advanced.Children.Add(crop);
        alignment.SelectionChanged += CommitAlignment;
        alignment.SelectionReselected += CommitAlignment;
        reduction.SelectionChanged += CommitReduction;
        reduction.SelectionReselected += CommitReduction;
        normalize.IsCheckedChanged+=(_,_)=>{if(!updating)Change(draft with{NormalizeExposure=normalize.IsChecked==true});};repair.IsCheckedChanged+=(_,_)=>{if(!updating)Change(draft with{RepairHotPixels=repair.IsChecked==true});};crop.IsCheckedChanged+=(_,_)=>{if(!updating)Change(draft with{AutoCrop=crop.IsChecked==true});};
        var scroll = new DevicePixelScrollViewer(10, MidpointRounding.AwayFromZero)
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top,
            AllowAutoHide = false,
            Classes = { "desktop-thin-scroll" }
        };
        var choicePopups = new DesktopChoicePopupHost(this, scroll);
        choicePopups.Track(alignment);
        choicePopups.Track(reduction);
        var closedMarker = Geometry.Parse("M 0,0 L 7.5,4.25 0,8.5 Z");
        var openMarker = Geometry.Parse("M 0,0 L 8.5,0 4.25,7.5 Z");
        var closedPosition = new TranslateTransform(0, .5);
        var openPosition = new TranslateTransform(0, 1.125);
        var marker = new global::Avalonia.Controls.Shapes.Path
        {
            Name = "DisclosureMarker", Data = closedMarker, Fill = Brush("#344054"), IsHitTestVisible = false,
            Width = 8.5, Height = 8.5, VerticalAlignment = VerticalAlignment.Center, RenderTransform = closedPosition
        };
        var toggleBody = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2.671875,
            Children = { marker, Text("高级设置", 13, 19.5, "#344054", 700) }
        };
        var advancedLayout = new Border { Child = advanced, Padding = new Thickness(0, 12, 0, 0), IsVisible = false };
        void SetAdvancedOpen(bool open)
        {
            if (advancedLayout.IsVisible == open) return;
            if (open)
            {
                // Preserve the current position even if an earlier scroll requested the old end.
                scroll.SetCurrentValue(ScrollViewer.OffsetProperty, scroll.Offset);
            }
            else choicePopups.CloseAll();
            advancedLayout.IsVisible = open;
            marker.Data = open ? openMarker : closedMarker;
            marker.RenderTransform = open ? openPosition : closedPosition;
        }
        var toggle = Button("高级设置", () => SetAdvancedOpen(!advancedLayout.IsVisible));
        toggle.Classes.Add("multi-frame-disclosure");
        toggle.Content = toggleBody;
        toggle.Height = 19.5;
        toggle.CornerRadius = new CornerRadius(3);
        toggle.Cursor = new Cursor(StandardCursorType.Hand);
        var advancedBody = new StackPanel { Children = { toggle, advancedLayout } };
        advancedCard = Card(advancedBody, 0);
        advancedCard.Padding = new Thickness(13, 11);
        advancedCard.Margin = new Thickness(0, 14, 0, 0);
        workspace.Children.Add(advancedCard);
        var progressHeading=new Grid{ColumnDefinitions=new("80,*,Auto"),ColumnSpacing=8};progressHeading.Children.Add(Text("处理中",12,18,"#1F2937",700));Grid.SetColumn(progressText,1);progressHeading.Children.Add(progressText);
        progressLayout = new Border
        {
            Child = new StackPanel { Spacing = 6, Children = { progressHeading, progress } },
            Padding = new Thickness(0, 14, 0, 0),
            IsVisible = false
        };
        PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty) return;
            progress.IsIndeterminate = IsVisible && progressLayout.IsVisible;
            if (IsVisible) return;
            SetAdvancedOpen(false);
            scroll.SetCurrentValue(ScrollViewer.OffsetProperty, default(Vector));
        };
        workspace.Children.Add(progressLayout);
        preview=ActionButton("预览合成",()=>PreviewRequested?.Invoke(),false);apply=ActionButton("应用合成",()=>ApplyRequested?.Invoke(),true);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { preview, apply }
        };
        var footer=new Border{Child=actions,Padding=new Thickness(0,14),BorderBrush=Brush("#2464748B"),BorderThickness=new Thickness(0,1,0,0),Margin=new Thickness(0,16,0,0)};workspace.Children.Add(footer);content.Children.Add(workspace);
        surface=new Border{Child=scroll,Background=Brush("#F7F8FA"),BorderBrush=Brush("#1A1F2937"),BorderThickness=new Thickness(1,0,0,0)};
        Content=surface;
        // Native configuration commands remain available without extra layout rows.
        // The original toolbar also retains export and active-job cancellation.
        save=Menu("保存素材角色与参数",()=>SaveRequested?.Invoke());discard=Menu("取消未保存配置",()=>DiscardRequested?.Invoke());export=Menu("导出成片",()=>ExportRequested?.Invoke());cancel=Menu("取消合成",()=>CancelRequested?.Invoke());
        automatic=Menu("自动选择合成算法",()=>Change(draft with{Advanced=Advanced with{AutomaticReduction=!Advanced.AutomaticReduction}}));
        ContextMenu=new ContextMenu{ItemsSource=new object[]{save,discard,export,new Separator(),automatic,cancel}};
        Id(this,"multi-inspector");Id(scroll,"multi-scroll");Id(content,"multi-block");Id(heading,"multi-heading");Id(kicker,"multi-kicker");Id(caption,"multi-title");Id(pill,"multi-count");Id(hintCard,"multi-hint-card");Id(hint,"multi-hint");Id(workspace,"multi-workspace");Id(capabilityCard,"multi-capability");Id(capabilityTitle,"multi-capability-title");Id(capability,"multi-capability-message");Id(modeLayout,"multi-modes");Id(summaryLayout,"multi-summary");Id(frameList,"multi-frames");Id(advancedCard,"multi-advanced");Id(toggle,"multi-advanced-toggle");Id(advancedLayout,"multi-advanced-grid");Id(progressLayout,"multi-progress");Id(progressHeading,"multi-progress-heading");Id(progress,"multi-progress-bar");Id(footer,"multi-footer");Id(preview,"multi-preview");Id(apply,"multi-apply");
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var scale = LayoutHelper.GetLayoutScale(this);
        // The original one-DIP CSS borders keep at least one physical pixel and round down.
        var borderWidth = Math.Max(1, Math.Floor(scale)) / scale;
        if (frameBorderWidth != borderWidth)
        {
            frameBorderWidth = borderWidth;
            surface.BorderThickness = new Thickness(borderWidth, 0, 0, 0);
            frameList.BorderThickness = new Thickness(borderWidth);
            var lastRow = frames.Children.LastOrDefault();
            foreach (var row in rows.Values)
            {
                row.Root.BorderThickness = new Thickness(0, 0, 0, row.Root == lastRow ? 0 : borderWidth);
                row.RoleFrame.BorderThickness = new Thickness(borderWidth);
                row.RoleClip.RadiusX = row.RoleClip.RadiusY = row.RoleFrame.CornerRadius.TopLeft - borderWidth;
            }
        }
        return base.MeasureOverride(availableSize);
    }

    private void CommitAlignment(object? sender, EventArgs args)
    {
        if (!updating && alignment.SelectedItem is Option<WMAlignmentMode> option)
            Change(draft with { Advanced = Advanced with { Alignment = option.Value } });
    }

    private void CommitReduction(object? sender, EventArgs args)
    {
        if (!updating && reduction.SelectedItem is Option<WMReductionMode> option)
            Change(draft with { Advanced = Advanced with { Reduction = option.Value, AutomaticReduction = false } });
    }

    public void Present(WMWorkspaceState state)
    {
        updating=true;
        try
        {
            draft=Copy(state.MultiFrameTool.Draft);busy=state.MultiFrameTool.IsBusy||state.CanCancel;
            var lights=draft.Roles.Count(p=>p.Value==WMFrameRole.Light);var darks=draft.Roles.Count(p=>p.Value==WMFrameRole.Dark);var minimum=draft.Mode==WMStackMode.StarTrail?2:3;
            count.Text=$"{lights} 张";summary.Present([($"{lights}"," Light"),($"{darks}"," Dark"),($"{minimum}"," 最少 Light"),(FormatBytes(state.Media.Sum(m=>m.Artifact.SourceFingerprint?.Length??0)*4)," 预计缓存")]);
            PresentModeSelection(starTrail, draft.Mode == WMStackMode.StarTrail);
            PresentModeSelection(staticSky, draft.Mode == WMStackMode.StaticSky);
            capabilityCard.IsVisible=state.MultiFrameTool.Capability is{IsAvailable:false};capability.Text=state.MultiFrameTool.Capability?.UnavailableReason;
            preview.IsEnabled=apply.IsEnabled=!busy&&lights>=minimum&&state.MultiFrameTool.Capability?.IsAvailable!=false;
            foreach(var child in workspace.Children)if(child!=progressLayout&&child!=workspace.Children[^1]&&child!=advancedCard)child.IsEnabled=!busy;
            advanced.IsEnabled = !busy;
            save.IsEnabled=discard.IsEnabled=!busy&&state.TransientEditMode==WMWorkspaceMode.MultiFrame;export.IsEnabled=!busy;cancel.IsEnabled=busy;automatic.IsEnabled=!busy;
            alignment.SelectedIndex=(int)Advanced.Alignment;reduction.SelectedIndex=(int)Advanced.Reduction;
            var context = (state.SessionId, state.SessionGeneration, state.Mode);
            var resetNumbers = numberContext != context || busy || hadTransientEdits && !state.HasTransientEdits;
            numberContext = context;
            hadTransientEdits = state.HasTransientEdits;
            sigmaLow.Present((decimal)Advanced.SigmaLow, resetNumbers);
            sigmaHigh.Present((decimal)Advanced.SigmaHigh, resetNumbers);
            iterations.Present(Advanced.SigmaIterations, resetNumbers);
            normalize.IsChecked=draft.NormalizeExposure;repair.IsChecked=draft.RepairHotPixels;crop.IsChecked=draft.AutoCrop;
            progressLayout.IsVisible = state.MultiFrameTool.IsBusy;
            progress.IsIndeterminate = IsVisible && progressLayout.IsVisible;
            progressText.Text=state.Message;RefreshFrames(state.Media);
        }
        finally{updating=false;}
    }
    private void RefreshFrames(IReadOnlyList<WMWorkspaceMedia> media)
    {
        var ids=media.Select(m=>m.Id).ToHashSet(StringComparer.Ordinal);
        foreach(var id in rows.Keys.Where(id=>!ids.Contains(id)).ToArray()){frames.Children.Remove(rows[id].Root);rows.Remove(id);}
        for(var i=0;i<media.Count;i++)
        {
            var item=media[i];if(!rows.TryGetValue(item.Id,out var row)){row=CreateFrame(item.Id);rows.Add(item.Id,row);}
            row.Name.Text=item.DisplayName;ToolTip.SetTip(row.Name,item.DisplayName);
            var index=frames.Children.IndexOf(row.Root);if(index!=i){if(index>=0)frames.Children.RemoveAt(index);frames.Children.Insert(i,row.Root);}
            row.Root.BorderThickness=new Thickness(0,0,0,i==media.Count-1?0:frameBorderWidth);
            Selected(row.Light,draft.Roles.GetValueOrDefault(item.Id)==WMFrameRole.Light);Selected(row.Dark,draft.Roles.GetValueOrDefault(item.Id)==WMFrameRole.Dark);Selected(row.Reference,Advanced.ReferenceMediaId==item.Id);
            foreach(var(button,label)in new[]{(row.Light,"Light"),(row.Dark,"Dark"),(row.Reference,"参考")})AutomationProperties.SetName(button,item.DisplayName+" "+label);
            row.Exclude.Header=item.DisplayName+" 排除";AutomationProperties.SetName(row.Exclude,item.DisplayName+" 排除");
        }
    }
    private Frame CreateFrame(string id)
    {
        Frame? row=null;
        bool Current()=>!busy&&IsEffectivelyVisible&&IsEffectivelyEnabled&&rows.TryGetValue(id,out var current)&&ReferenceEquals(current,row);
        void Role(WMFrameRole? role){if(Current())Change(draft with{Roles=new Dictionary<string,WMFrameRole?>(draft.Roles,StringComparer.Ordinal){[id]=role}});}
        var name=Text("",16,24,"#263244",700,TextRenderingMode.SubpixelAntialias);name.TextTrimming=TextTrimming.CharacterEllipsis;name.VerticalAlignment=VerticalAlignment.Center;
        var light=RoleButton("Light",()=>Role(WMFrameRole.Light));var dark=RoleButton("Dark",()=>Role(WMFrameRole.Dark));var reference=RoleButton("参考",()=>{if(Current())Change(draft with{Advanced=Advanced with{ReferenceMediaId=Advanced.ReferenceMediaId==id?null:id}});});reference.MinWidth=39;reference.CornerRadius=new(7);
        var roles = new StackPanel { Orientation = Orientation.Horizontal, Children = { light, dark } };
        // Keep the segmented fill and focus rings inside the border at the current DPI.
        const double roleCornerRadius = 7;
        var innerRadius = roleCornerRadius - frameBorderWidth;
        var roleClip = new RectangleGeometry(default, innerRadius, innerRadius);
        roles.Clip = roleClip;
        roles.SizeChanged += (_, e) => roleClip.Rect = new Rect(e.NewSize);
        var roleFrame = Card(roles, 0);
        roleFrame.CornerRadius = new CornerRadius(roleCornerRadius);
        roleFrame.BorderThickness = new Thickness(frameBorderWidth);
        roleFrame.BorderBrush = Brush("#2E64748B");
        var grid=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=5,Margin=new Thickness(7,6)};grid.Children.Add(name);Grid.SetColumn(roleFrame,1);grid.Children.Add(roleFrame);Grid.SetColumn(reference,2);grid.Children.Add(reference);reference.VerticalAlignment=VerticalAlignment.Center;
        var root=new Border{Child=grid,BorderBrush=Brush("#1A64748B")};var exclude=Menu("排除",()=>Role(null));root.ContextMenu=new ContextMenu{ItemsSource=new[]{exclude}};row=new(root,roleFrame,roleClip,name,light,dark,reference,exclude);
        Id(root,"multi-frame-row");Id(name,"multi-frame-name");Id(roleFrame,"multi-role-toggle");Id(light,"multi-role-button");Id(dark,"multi-role-button");Id(reference,"multi-reference-button");return row;
    }
    private Button Mode(string label,string detail,WMStackMode mode)
    {
        var title = Text(label, 16, 24, "#263244", 700);
        var note = Text(detail, 12, 18, "#7B8492");
        note.ClearValue(TextBlock.ForegroundProperty);
        note.Classes.Add("multi-mode-detail");
        var button = new Button
        {
            Content = new StackPanel { Spacing = 3, Children = { title, note } },
            Classes = { "multi-mode" }, MinWidth = 0, MinHeight = 0, Padding = new Thickness(13),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center
        };
        title.Bind(TextBlock.ForegroundProperty, button.GetObservable(ForegroundProperty));
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) =>
        {
            if (!button.IsEffectivelyVisible || !button.IsEffectivelyEnabled) return;
            var defaults = WMMultiFrameStackSettings.CreateDefault(mode);
            Change(draft with
            {
                Mode = mode,
                NormalizeExposure = defaults.NormalizeExposure,
                RepairHotPixels = defaults.RepairHotPixels,
                AutoCrop = defaults.AutoCrop,
                Advanced = WMMultiFrameAdvancedDraft.CreateDefault(mode)
            });
        };
        Id(button, "multi-mode-card");
        Id(title, "multi-mode-title");
        Id(note, "multi-mode-detail");
        return button;
    }
    private static Button RoleButton(string label, Action action)
    {
        var button = Button(label, action);
        button.Classes.Add("multi-frame-role");
        var text = Text(label, 11, 14.5, "#64748B", rendering: TextRenderingMode.SubpixelAntialias);
        text.RenderTransform = new TranslateTransform(0, -.25);
        button.Content = text;
        button.CornerRadius = default;
        button.Padding = new Thickness(7, 5);
        button.Height = 25;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        return button;
    }
    private static Button ActionButton(string label, Action action, bool primary)
    {
        var ink = primary ? "#FFFFFF" : "#1F2937";
        var text = Text(label, 14, 21, ink, 500);
        text.Padding = new Thickness(1.25, 0, 0, 0);
        text.KeepFractionalLeftPadding = true;
        var button = new DesktopRippleButton
        {
            Classes = { "workspace-toolbar-button", "desktop-action" }, ReleasePointerFocusOnClick = true,
            MinWidth = 0, MinHeight = 0, BorderThickness = new Thickness(0), Padding = new Thickness(16, 0),
            Height = 36, CornerRadius = new CornerRadius(4), ClipToBounds = false, Foreground = Brush(ink),
            Background = primary ? Brush("#4318FF") : Brushes.Transparent, Content = text,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetRequiresFullOpacityHandling(button, true);
        button.Classes.Set("desktop-elevated-action", primary);
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => { if (button.IsEffectivelyVisible && button.IsEffectivelyEnabled) action(); };
        return button;
    }
    private static Button Button(string name,Action action){var b=new Button{MinWidth=0,MinHeight=0,Padding=new(0),BorderThickness=new(0),Background=Brushes.Transparent,HorizontalContentAlignment=HorizontalAlignment.Left,VerticalContentAlignment=VerticalAlignment.Center,Classes={"multi-button"}};AutomationProperties.SetName(b,name);b.Click+=(_,_)=>{if(b.IsEffectivelyVisible&&b.IsEffectivelyEnabled)action();};return b;}
    private MenuItem Menu(string label,Action action){var m=new MenuItem{Header=label};AutomationProperties.SetName(m,label);m.Click+=(_,_)=>{if(m.IsEnabled&&IsEffectivelyVisible&&IsEffectivelyEnabled)action();};return m;}
    private NativeNumberInput Number(string label, decimal minimum, decimal maximum, decimal step,
        Func<decimal, WMMultiFrameAdvancedDraft> update, bool wholeNumbers = false)
    {
        var input = new NativeNumberInput(wholeNumbers)
        {
            EditorClass = "crop-angle-text",
            Minimum = minimum, Maximum = maximum, Increment = step, Height = 36, MinHeight = 0, MinWidth = 0,
            Padding = new Thickness(10, 0), BorderThickness = new Thickness(1), BorderBrush = Brush("#3364748B"),
            CornerRadius = new CornerRadius(7), FontSize = 12, Foreground = Brush("#1F2937"),
            HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center
        };
        SetWindowsTextRendering(input);
        AutomationProperties.SetName(input, label);
        input.ValueChanged += (_, _) =>
        {
            if (!updating && !busy && input.Value is { } value) Change(draft with { Advanced = update(value) });
        };
        Id(input, "multi-number");
        return input;
    }
    private static NativeSelect Choice(string name)
    {
        var choice = new NativeSelect { ContentBoxLayout = true, UseDesktopOptionOutline = true, Height = 34,
            VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, -18, 0), ClipToBounds = false };
        SetWindowsTextRendering(choice);
        choice.Trigger.Classes.AddRange(["desktop-dialog-button", "desktop-select-outline"]);
        choice.Trigger.ClearValue(ThemeProperty);
        choice.Trigger.FocusAdorner = null;
        AutomationProperties.SetName(choice, name);
        Id(choice, "multi-choice");
        return choice;
    }
    private static StackPanel ChoiceLabel(string name,Control input){var p=new StackPanel{Spacing=5};var t=Text(name,9,13.5,"#768297",700);p.Children.Add(t);p.Children.Add(input);Id(p,"multi-choice-field");Id(t,"multi-choice-label");return p;}
    private static StackPanel NumberLabel(string name, NativeNumberInput input)
    {
        var outline = new DesktopAccountFocusOutline
        {
            Margin = new Thickness(-2), TargetCornerRadius = input.CornerRadius, Inset = 1, IsHitTestVisible = false
        };
        outline.Bind(IsVisibleProperty, input.GetObservable(IsKeyboardFocusWithinProperty));
        var field = new Grid { Children = { input, outline } };
        var row = new StackPanel { Spacing = 5, Children = { Text(name, 12, 18, "#526074"), field } };
        Id(row, "multi-number-label");
        return row;
    }
    private static CheckBox Check(string name)
    {
        var check = new DesktopMultiFrameCheckBox
        {
            Content = Text(name, 12, 18, "#526074"),
            Height = 18,
            MinHeight = 0,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Classes = { "multi-check" }
        };
        AutomationProperties.SetName(check, name);
        Id(check, "multi-check");
        return check;
    }
    private void Change(WMMultiFrameDraft next){if(updating||busy||!IsEffectivelyVisible||!IsEffectivelyEnabled)return;draft=Copy(next);DraftChanged?.Invoke(Copy(draft));}
    private static void PresentModeSelection(Button button, bool selected)
    {
        button.Tag = selected;
        button.Classes.Set("active", selected);
    }
    private static void Selected(Button button, bool selected)
    {
        button.Tag = selected;
        button.Background = Brush(selected ? "#2F81FF" : "#F2F5F9");
        button.Foreground = Brush(selected ? "#FFFFFF" : "#263244");
        button.BorderBrush = Brush(selected ? "#2F81FF" : "#2E64748B");
        if (button.Content is TextBlock text) text.Foreground = selected ? Brushes.White : Brush("#64748B");
    }
    private static NativeCssTextBlock Text(string value, double size, double line, string color, int weight = 400,
        TextRenderingMode rendering = TextRenderingMode.Antialias)
    {
        var text = new NativeCssTextBlock
        {
            Text = value,
            FontFamily = weight == 700 ? NativeCssSystemFonts.Resolve(Families, FontWeight.Bold) : Families,
            FontSize = size,
            LineHeight = line,
            Foreground = Brush(color),
            FontWeight = (FontWeight)weight
        };
        SetWindowsTextRendering(text, rendering);
        return text;
    }

    // WebView2 uses grayscale in the inspector and subpixel text in its frame list.
    // Keep the rendering mode off common ancestors so it does not override the frame text.
    private static void SetWindowsTextRendering(Visual element, TextRenderingMode mode = TextRenderingMode.Antialias)
    {
        if (OperatingSystem.IsWindows())
            RenderOptions.SetTextRenderingMode(element, mode);
    }
    private static Border Card(Control child,double padding)=>new(){Child=child,Padding=new(padding),Background=Brushes.White,BorderBrush=Brush("#2964748B"),BorderThickness=new(1),CornerRadius=new(8)};
    private static WMMultiFrameDraft Copy(WMMultiFrameDraft d)=>d with{Roles=new Dictionary<string,WMFrameRole?>(d.Roles,StringComparer.Ordinal)};
    private static IBrush Brush(string c)=>new SolidColorBrush(Color.Parse(c));
    private static string FormatBytes(long n)=>n>=1024L*1024*1024?$"{n/1024d/1024d/1024d:0.0} GB":$"{n/1024d/1024d:0} MB";
    private static void Id(Control c,string id)=>AutomationProperties.SetAutomationId(c,id);
    private sealed class DevicePixelScrollViewer(double scrollbarWidth, MidpointRounding rounding) : ScrollViewer
    {
        private ScrollBar? verticalScrollbar;
        protected override Type StyleKeyOverride => typeof(ScrollViewer);

        protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
        {
            base.OnApplyTemplate(e);
            verticalScrollbar = e.NameScope.Find<ScrollBar>("PART_VerticalScrollBar");
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            if (verticalScrollbar is { } bar)
            {
                // The original outer and frame-list scrollbars reserve whole device pixels.
                var scale = LayoutHelper.GetLayoutScale(this);
                var width = Math.Round(scrollbarWidth * scale, rounding) / scale;
                bar.SetCurrentValue(WidthProperty, width);
            }
            return base.MeasureOverride(availableSize);
        }
    }

    private sealed class SummaryPanel:Panel
    {
        private readonly double[] widths=new double[4];
        private string signature="";
        public void Present((string Value,string Label)[] values)
        {
            var next=string.Join('|',values.Select(v=>v.Value+v.Label));if(signature==next)return;signature=next;
            Children.Clear();foreach(var(v,label)in values){var t=Text(v+label,16,24,"#64748B");t.TextWrapping=TextWrapping.Wrap;var normal=NativeCssFontWeight.SystemTypeface(Families,FontWeight.Normal);t.Inlines=new InlineCollection{new Run(v){FontWeight=FontWeight.Bold,FontFamily=NativeCssSystemFonts.Resolve(Families,FontWeight.Bold),Foreground=Brush("#1F2937")},new Run(label){FontFamily=normal.FontFamily,FontWeight=normal.Weight}};Id(t,"multi-summary-item");Children.Add(t);}
        }
        protected override Size MeasureOverride(Size available)
        {
            if(Children.Count==0)return default;
            double total=0;for(var i=0;i<Children.Count;i++){Children[i].Measure(Size.Infinity);widths[i]=Children[i].DesiredSize.Width;total+=widths[i];}
            var remaining=Math.Max(0,available.Width-18*(Children.Count-1));var frozen=new bool[Children.Count];var minima=new double[Children.Count];
            for(var i=0;i<Children.Count;i++)
            {
                var text=(TextBlock)Children[i];foreach(System.Text.RegularExpressions.Match word in System.Text.RegularExpressions.Regex.Matches(text.Text??"",@"[\p{IsCJKUnifiedIdeographs}]|[^\s\p{IsCJKUnifiedIdeographs}]+"))
                {var probe=Text(word.Value,16,24,"#64748B");probe.Measure(Size.Infinity);minima[i]=Math.Max(minima[i],probe.DesiredSize.Width);}
            }
            while(true)
            {
                var basis=Enumerable.Range(0,Children.Count).Where(i=>!frozen[i]).Sum(i=>widths[i]);var factor=basis>0?Math.Min(1,remaining/basis):1;var changed=false;
                for(var i=0;i<Children.Count;i++)if(!frozen[i]&&widths[i]*factor<minima[i]){frozen[i]=true;remaining-=minima[i];widths[i]=minima[i];changed=true;}
                if(changed)continue;for(var i=0;i<Children.Count;i++)if(!frozen[i])widths[i]*=factor;break;
            }
            double height=0;
            for(var i=0;i<Children.Count;i++){Children[i].Measure(new Size(widths[i],double.PositiveInfinity));height=Math.Max(height,Children[i].DesiredSize.Height);}return new Size(Math.Min(available.Width,total+18*(Children.Count-1)),height);
        }
        protected override Size ArrangeOverride(Size final){double x=0;for(var i=0;i<Children.Count;i++){Children[i].Arrange(new Rect(x,0,widths[i],final.Height));x+=widths[i]+18;}return final;}
    }
}
