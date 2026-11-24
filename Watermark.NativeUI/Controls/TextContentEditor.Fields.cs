using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TextContentEditor
{
    private Button? clearSearch;
    private Button? desktopFieldBack,desktopFieldClose;
    private Grid? desktopFieldHeading;
    private StackPanel? desktopFieldTitle;
    private Border? desktopFieldHeader, desktopFieldSearch, desktopFieldCategories;
    private int fieldListVersion;

    private Button FieldCommand(string name,Control content,Action action)
    {
        var button=new Button{Content=content,Classes={"color-action"},MinWidth=0,MinHeight=0,Padding=new(0),Background=Brushes.Transparent,BorderThickness=new(0),CornerRadius=new(7),HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(button,name);
        button.FocusAdorner=new FuncTemplate<Control>(()=>new Border{BorderThickness=new(2),BorderBrush=Brush("#61176FD1"),CornerRadius=new(11),Margin=new(-4),IsHitTestVisible=false});
        button.Click+=(_,_)=>{if(!disposed&&button.IsEffectivelyEnabled&&button.IsEffectivelyVisible&&button.GetVisualRoot()is not null)action();};return button;
    }

    private Border DesktopFieldLibrary()
    {
        var pane=new Grid{RowDefinitions=new("Auto,Auto,Auto,*"),UseLayoutRounding=false};
        var heading=new Grid{ColumnDefinitions=new("Auto,*,Auto"),ColumnSpacing=0,Margin=new(14,10)};
        var title=new StackPanel{Spacing=2,VerticalAlignment=VerticalAlignment.Center};title.Children.Add(DesktopCopy("照片信息",13,19.5,"#202A38",780));title.Children.Add(DesktopCopy("插入到当前片段之后",8,12,"#969FAB"));Grid.SetColumn(title,1);heading.Children.Add(title);
        desktopFieldBack=FieldCommand("返回内容编辑",new PhosphorIcon("arrow-left"){Width=17,Height=17},CloseFieldLibrary);
        desktopFieldClose=FieldCommand("关闭照片信息",new PhosphorIcon("x"){Width=16,Height=16},CloseFieldLibrary);
        foreach(var b in new[]{desktopFieldBack,desktopFieldClose}){b.Width=b.Height=36;b.Foreground=Brush("#647287");b.IsVisible=false;}
        heading.Children.Add(desktopFieldBack);Grid.SetColumn(desktopFieldClose,2);heading.Children.Add(desktopFieldClose);
        // The header's padding participates in its 62px border-box minimum.
        var header=new Border{Child=heading,MinHeight=62,Background=Brushes.White,BorderBrush=Brush("#E2E7ED"),BorderThickness=new(0,0,0,1)};pane.Children.Add(header);AutomationProperties.SetAutomationId(header,"text-field-library-header");
        var searchGrid=new Grid{ColumnDefinitions=new("16,*,Auto")};
        var searchIcon = new PhosphorIcon("magnifying-glass") { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(searchIcon, Brush("#8995A5"));
        searchGrid.Children.Add(searchIcon);
        search.MinHeight=0;search.Height=15;search.MinWidth=0;search.Padding=new(0);search.BorderThickness=new(0);search.Background=Brushes.Transparent;search.Foreground=Brush("#37465A");search.FontSize=10;search.LineHeight=15;search.VerticalAlignment=VerticalAlignment.Center;search.VerticalContentAlignment=VerticalAlignment.Center;search.Watermark="搜索名称、字段或示例值";
        ApplyDesktopInputFont(search);
        search.FocusAdorner = null;
        search.Styles.Add(new Style(s => s.OfType<TextBox>().Class(":focus").Template().OfType<Border>().Name("PART_BorderElement"))
        {
            Setters = { new Setter(BackgroundProperty, Brushes.Transparent), new Setter(Border.BorderBrushProperty, Brushes.Transparent), new Setter(Border.BorderThicknessProperty, new Thickness(0)) }
        });
        AutomationProperties.SetName(search,"搜索照片信息");Grid.SetColumn(search,1);searchGrid.Children.Add(search);
        search.Margin=new(7,0,0,0);
        clearSearch=FieldCommand("清除搜索",new PhosphorIcon("x"){Width=14,Height=14},()=>search.Text="");clearSearch.Width=clearSearch.Height=26;clearSearch.Margin=new(7,0,0,0);clearSearch.Foreground=Brush("#8995A5");clearSearch.IsVisible=false;Grid.SetColumn(clearSearch,2);searchGrid.Children.Add(clearSearch);
        var searchFrame=new Border{Child=searchGrid,MinHeight=36,Margin=new(12,12,12,9),Padding=new(9,0),Background=Brushes.White,BorderBrush=Brush("#D4DCE5"),BorderThickness=new(1),CornerRadius=new(8)};
        AutomationProperties.SetAutomationId(searchFrame,"text-field-search");Grid.SetRow(searchFrame,1);pane.Children.Add(searchFrame);
        search.PropertyChanged+=(_,change)=>{if(!disposed&&change.Property==TextBox.TextProperty)RenderFields();};
        var categories=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4,Margin=new(12,0,12,9)};
        foreach(var(key,label)in new[]{(WMTextFieldCategory.Common,"常用"),(WMTextFieldCategory.Camera,"相机与镜头"),(WMTextFieldCategory.Exposure,"曝光"),(WMTextFieldCategory.Date,"日期"),(WMTextFieldCategory.Location,"位置"),(WMTextFieldCategory.All,"全部")})
        {
            var button=FieldCommand(label,DesktopCopy(label,9,13.5,"#6E7B8E",680),()=>{category=key;RenderFields();});button.MinHeight=28;button.Padding=new(9,0);categoryButtons[key]=button;categories.Children.Add(button);
        }
        var categoryScroll=new ScrollViewer{Content=categories,HorizontalScrollBarVisibility=global::Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
        var categoryFrame=new Border{Child=categoryScroll,MinHeight=39,BorderBrush=Brush("#EDF0F4"),BorderThickness=new(0,0,0,1)};AutomationProperties.SetAutomationId(categoryFrame,"text-field-categories");Grid.SetRow(categoryFrame,2);pane.Children.Add(categoryFrame);
        fieldList.Spacing=0;fieldList.Margin=new(9,4,19,15);
        var scroll=new ScrollViewer{Content=fieldList,HorizontalScrollBarVisibility=global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};AutomationProperties.SetName(scroll,"照片信息字段");Grid.SetRow(scroll,3);pane.Children.Add(scroll);
        desktopFieldHeading=heading;desktopFieldTitle=title;desktopFieldHeader=header;desktopFieldSearch=searchFrame;desktopFieldCategories=categoryFrame;
        return new Border{Child=pane,Background=Brush("#FBFCFD"),BorderBrush=Brush("#DDE3EA"),BorderThickness=new(1,0,0,0)};
    }

    private void ResizeDesktopFieldLibrary()
    {
        var compact = compactDesktop;
        library.BorderThickness = new(compact ? 0 : 1, 0, 0, 0);
        desktopFieldHeader!.MinHeight = compact ? 58 : 62;
        desktopFieldHeading!.Margin = compact ? new(9, 7) : new(14, 10);
        desktopFieldHeading.ColumnDefinitions = new(compact ? "40,*,40" : "Auto,*,Auto");
        desktopFieldBack!.IsVisible = desktopFieldClose!.IsVisible = compact;
        desktopFieldBack.HorizontalAlignment = HorizontalAlignment.Left;
        desktopFieldClose.HorizontalAlignment = HorizontalAlignment.Left;
        foreach (var text in desktopFieldTitle!.Children.OfType<TextBlock>())
            text.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        desktopFieldSearch!.MinHeight = compact ? 44 : 36;
        search.Height = search.LineHeight = compact ? 18 : 15;
        search.FontSize = compact ? 12 : 10;
        desktopFieldCategories!.MinHeight = compact ? 46 : 39;
        foreach (var button in categoryButtons.Values)
        {
            button.MinHeight = compact ? 36 : 28;
            var title = (TextBlock)button.Content!;
            title.FontSize = compact ? 10 : 9;
            title.LineHeight = compact ? 15 : 13.5;
        }
        RenderDesktopFields();
    }

    private void RenderDesktopFields()
    {
        var version=++fieldListVersion;fieldList.Children.Clear();
        if(clearSearch is not null)clearSearch.IsVisible=!string.IsNullOrWhiteSpace(search.Text);
        foreach(var(key,button)in categoryButtons)
        {
            button.Background=key==category?Brush("#E8F3FF"):Brushes.Transparent;
            if(button.Content is TextBlock text)text.Foreground=Brush(key==category?"#165FA9":"#6E7B8E");
        }
        foreach(var field in WMTextContentFields.Filter(fields,category,search.Text))
        {
            void Add(){if(version==fieldListVersion)Insert(new(){Key=field.Key,Value=field.Value,Prefix="",Suffix="",SeparatorAfter=" "});}
            var content=new StackPanel{Spacing=4,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};content.Children.Add(DesktopCopy(field.Name,compactDesktop?11:10,compactDesktop?16.5:15,"#344255",730));
            var sample=DesktopCopy(string.IsNullOrWhiteSpace(field.Value)?"当前示例无数据":field.Value,compactDesktop?10:9,compactDesktop?15:13.5,"#8A95A4");sample.TextTrimming=TextTrimming.CharacterEllipsis;content.Children.Add(sample);
            var main=FieldCommand("插入 "+field.Name,content,Add);main.MinHeight=59;main.Padding=new(0,8);main.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var row=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=10};row.Children.Add(main);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=7,VerticalAlignment=VerticalAlignment.Center};var used=entries.Count(e=>e.Key==field.Key);
            if (used > 0)
            {
                var badge = new Border { Child = DesktopCopy($"已使用 {used} 次", 8, 8, "#7E8B9C"), Padding = new(7, 5), CornerRadius = new(999), Background = Brush("#EEF2F6"), VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetAutomationId(badge, "text-field-used");
                actions.Children.Add(badge);
            }
            var plus=FieldCommand("插入 "+field.Name,new PhosphorIcon("plus"){Width=16,Height=16},Add);plus.Width=plus.Height=compactDesktop?38:29;plus.BorderThickness=new(1);plus.BorderBrush=Brush("#D2E2F2");plus.Background=Brush("#F7FBFF");plus.Foreground=Brush("#2670B5");
            plus.PointerEntered+=(_,_)=>{plus.Background=Brush("#E8F3FF");plus.BorderBrush=Brush("#9BC3E9");};plus.PointerExited+=(_,_)=>{plus.Background=Brush("#F7FBFF");plus.BorderBrush=Brush("#D2E2F2");};actions.Children.Add(plus);Grid.SetColumn(actions,1);row.Children.Add(actions);
            var frame=new Border{Child=row,MinHeight=compactDesktop?66:60,Padding=new(10,0,7,0),BorderThickness=new(0,0,0,1),BorderBrush=Brush("#E8ECF1"),CornerRadius=new(8)};
            AutomationProperties.SetAutomationId(frame,"text-field-row-"+field.Key);frame.PointerEntered+=(_,_)=>frame.Background=Brush("#F3F7FB");frame.PointerExited+=(_,_)=>frame.Background=Brushes.Transparent;fieldList.Children.Add(frame);
        }
        if(fieldList.Children.Count==0)
        {
            var empty=new StackPanel{Spacing=5,Margin=new(18,46),HorizontalAlignment=HorizontalAlignment.Stretch};
            var icon=new PhosphorIcon("file-magnifying-glass"){Width=26,Height=26,HorizontalAlignment=HorizontalAlignment.Center};global::Avalonia.Controls.Documents.TextElement.SetForeground(icon,Brush("#93A0B0"));empty.Children.Add(icon);
            foreach(var text in new[]{DesktopCopy("没有匹配的照片信息",10,15,"#647286",700),DesktopCopy("试试字段名称，例如“镜头”或“日期”。",9,13.5,"#93A0B0")}){text.HorizontalAlignment=HorizontalAlignment.Center;empty.Children.Add(text);}fieldList.Children.Add(empty);
        }
    }
}
