using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeEditorSelectTests
{
    [AvaloniaTheory]
    [InlineData(false)][InlineData(true)]
    public void PhotoSources_OnlyOfferPhotoSlotsAndAnEnabledPrimary(bool primary)
    {
        var canvas=new WMCanvas{ID="CANVAS",Name="主图名称",LayoutSchemaVersion=2,CanvasSizing=new(){Mode=WMCanvasSizingMode.Fixed,ReferenceWidth=600,ReferenceHeight=400}};
        var photo=new WMContainer{ID="PHOTO",Name="照片背景",Style=new(){Position=WMPosition.Absolute}};var plain=new WMContainer{ID="PLAIN",Name="装饰容器",Style=new(){Position=WMPosition.Absolute}};
        var graphic=new WMLogo{ID="GRAPHIC",Name="图形",Style=new(){Position=WMPosition.Absolute}};var image=new WMLogo{ID="IMAGE",Name="照片贴图",Style=new(){Position=WMPosition.Absolute}};
        canvas.Children.Add(photo);canvas.Children.Add(plain);canvas.Children.Add(graphic);canvas.Children.Add(image);
        WMPosterAssetSlots.Ensure(canvas,photo).Purpose=WMPosterAssetPurpose.Photo;WMPosterAssetSlots.Ensure(canvas,graphic).Purpose=WMPosterAssetPurpose.Graphic;WMPosterAssetSlots.Ensure(canvas,image).Purpose=WMPosterAssetPurpose.Photo;
        if(primary)WMPosterAssetSlots.EnsurePrimary(canvas);
        var sources=TemplatePhotoSources.Build(canvas);Assert.Equal(primary?3:2,sources.Count);Assert.Equal("照片背景",sources["PHOTO"]);Assert.Equal("照片贴图",sources["IMAGE"]);Assert.Equal(primary,sources.ContainsKey("CANVAS"));Assert.DoesNotContain("PLAIN",sources.Keys);Assert.DoesNotContain("GRAPHIC",sources.Keys);
        var text=new WMText{ID="TEXT",BindedContainerId="PLAIN",Style=new(){Position=WMPosition.Absolute}};canvas.Children.Add(text);var editor=WMTemplateEditorState.Create(canvas);editor.Select("TEXT");
        using var inspector=new TemplateInspector();inspector.Display(editor);var window=new Window{Width=340,Height=900,Content=inspector};window.Show();Pump(window);
        try
        {
            var choice=Choice(inspector,"关联数据源");Assert.Null(choice.SelectedItem);Assert.Equal("PLAIN",choice.PlaceholderText);Assert.Equal(sources.Count+1,choice.Items.Count);Assert.Equal("不关联",choice.Items[0]!.ToString());Assert.DoesNotContain(choice.Items.Cast<object>(),item=>item.ToString()=="装饰容器"||item.ToString()=="图形");
            choice.SelectedItem=choice.Items.Cast<object>().Single(item=>item.ToString()=="照片贴图");Assert.Equal("IMAGE",((WMText)WMControlTree.Find(editor.Draft,"TEXT")!).BindedContainerId);
        }
        finally{editor.MarkSaved();window.Close();}
    }
    [AvaloniaTheory]
    [InlineData(false)][InlineData(true)]
    public void InspectorDropdown_ClosesBeforeContextChangesAndRetainsOneUndoTransaction(bool mobile)
    {
        var text=new WMText{ID="TEXT",FontFamily="missing.ttf",Style=new(){Position=WMPosition.Absolute}};var other=new WMText{ID="OTHER",Style=new(){Position=WMPosition.Absolute}};
        var canvas=new WMCanvas{ID="CANVAS",LayoutSchemaVersion=2,CanvasSizing=new(){Mode=WMCanvasSizingMode.Fixed,ReferenceWidth=600,ReferenceHeight=400}};canvas.Children.Add(text);canvas.Children.Add(other);
        var editor=WMTemplateEditorState.Create(canvas);editor.Select("TEXT");
        using var inspector=new TemplateInspector{MobileStyle=mobile,FontNames=()=>["first.ttf","second.ttf"]};inspector.Display(editor);
        var window=new Window{Width=mobile?390:340,Height=900,Content=inspector};window.Show();Pump(window);
        try
        {
            var select=Choice(inspector,"字体");Assert.Null(select.SelectedItem);Assert.Equal("missing.ttf",select.PlaceholderText);Assert.Equal(mobile?42:32,select.Bounds.Height);
            var history=editor.HistoryCount;Open(select,window);var stale=Option(select,"first.ttf");Tap(stale,window);Pump(window);
            Assert.Equal("first.ttf",((WMText)WMControlTree.Find(editor.Draft,"TEXT")!).FontFamily);Assert.Equal(history+1,editor.HistoryCount);Assert.False(select.IsDropDownOpen);
            Assert.True(editor.Undo());Pump(window);Assert.Equal("missing.ttf",((WMText)WMControlTree.Find(editor.Draft,"TEXT")!).FontFamily);
            select=Choice(inspector,"字体");Open(select,window);stale=Option(select,"second.ttf");inspector.CloseEditors();Assert.False(select.IsDropDownOpen);stale.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Equal("missing.ttf",((WMText)WMControlTree.Find(editor.Draft,"TEXT")!).FontFamily);
            Open(select,window);stale=Option(select,"second.ttf");editor.Select("OTHER");Pump(window);Assert.False(select.IsDropDownOpen);stale.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Equal(Global.DefaultFont,((WMText)WMControlTree.Find(editor.Draft,"OTHER")!).FontFamily);
            select=Choice(inspector,"字体");Open(select,window);inspector.Dispose();Assert.False(select.IsDropDownOpen);
        }
        finally{editor.MarkSaved();window.Close();}
    }

    [AvaloniaTheory]
    [InlineData(false)][InlineData(true)]
    public void TextSettings_RebuildRejectsOldRowsButRetainsPersistentPhotoSource(bool mobile)
    {
        using var view=new TextContentEditor(new WMText{BindedContainerId="A",Exifs=[new(){Key="Model",Prefix="camera"}]},new Dictionary<string,string>{{"A","照片 A"},{"B","照片 B"}},[],mobile);
        var window=new Window{Width=980,Height=760,Content=view};window.Show();Pump(window);
        try
        {
            var selected=Choice(view,"大小写");Open(selected,window);var stale=Option(selected,"全部大写");
            Choice(view,"无数据时").SelectedIndex=1;Pump(window);Assert.False(selected.IsDropDownOpen);stale.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));selected.SelectedIndex=1;Assert.False(view.Entries[0].ToUpper);
            var source=Choice(view,"照片来源");Assert.Equal(mobile?42:32,source.Bounds.Height);source.SelectedIndex=1;Assert.Equal("B",view.BoundContainerId);
            var current=Choice(view,"大小写");current.SelectedIndex=2;Assert.True(view.Entries[0].ToLower);Assert.False(view.Entries[0].ToUpper);
            Open(source,window);view.Dispose();Assert.False(source.IsDropDownOpen);source.SelectedIndex=0;current.SelectedIndex=1;Assert.Equal("B",view.BoundContainerId);Assert.True(view.Entries[0].ToLower);Assert.False(view.Entries[0].ToUpper);
        }
        finally{window.Close();}
    }

    [AvaloniaTheory]
    [InlineData("separator")][InlineData("date")][InlineData("source")][InlineData("font")]
    public void ExistingUnlistedValue_OpensAndRoundTripsUntilUserChooses(string field)
    {
        var entry=new WMExifConfigInfo {Key="DateTimeOriginal",DateTimeFormat=field=="date"?"yyyy/MM/dd":"yyyy.MM.dd",SeparatorAfter=field=="separator"?" / ":" ",ValueStyle=new(){Enabled=field=="font",FontFamily="missing-old-font.ttf"}};
        var source=new WMText{BindedContainerId=field=="source"?"removed":"A",Exifs=[entry]};
        using var view=new TextContentEditor(source,new Dictionary<string,string>{{"A","照片 A"},{"B","照片 B"}},[]);
        var window=new Window{Width=980,Height=760,Content=view};window.Show();Pump(window);
        try
        {
            if(field=="font")view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="片段样式覆盖").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);var name=field switch{"separator"=>"片段后","date"=>"日期格式","source"=>"照片来源",_=>"字段值字体"};
            var choice=Assert.IsType<NativeSelect>(view.GetVisualDescendants().OfType<ComboBox>().Single(c=>AutomationProperties.GetName(c)==name));
            if(field=="font")Assert.Equal("missing-old-font",choice.SelectedItem!.ToString());else if(field=="separator"){Assert.Equal("自动空格",choice.SelectedItem!.ToString());Assert.Equal(3,choice.Items.Count);}else Assert.Null(choice.SelectedItem);
            Open(choice,window);var caption=Trigger(choice).GetVisualDescendants().OfType<TextBlock>().Single().Text;
            Assert.Equal(field switch{"font"=>"missing-old-font","separator"=>"自动空格","date"=>"yyyy/MM/dd",_=>"removed"},caption);
            choice.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});Assert.False(choice.IsDropDownOpen);
            Assert.Equal(entry.SeparatorAfter,view.CopyEntries()[0].SeparatorAfter);Assert.Equal(entry.DateTimeFormat,view.CopyEntries()[0].DateTimeFormat);Assert.Equal("missing-old-font.ttf",view.CopyEntries()[0].ValueStyle.FontFamily);Assert.Equal(source.BindedContainerId,view.BoundContainerId);
        }
        finally{window.Close();}
    }
    [AvaloniaTheory]
    [InlineData(false)][InlineData(true)]
    public void ClickingCurrentSeparatorMode_CommitsSpaceExactlyAsOriginal(bool mobile)
    {
        var original=new WMText{Exifs=[new(){Prefix="CAMERA",SeparatorAfter=" / "}]};using var view=new TextContentEditor(original,fontNames:[],mobileStyle:mobile);
        var window=new Window{Width=980,Height=760,Content=view};window.Show();Pump(window);
        try
        {
            var choice=Choice(view,"片段后");Assert.Equal(" / ",view.Entries[0].SeparatorAfter);Open(choice,window);Tap(Option(choice,"自动空格"),window);
            Assert.False(choice.IsDropDownOpen);Assert.Equal(" ",view.Entries[0].SeparatorAfter);Assert.Equal(" / ",original.Exifs[0].SeparatorAfter);
        }
        finally{window.Close();}
    }
    private static NativeSelect Choice(Control view,string name)=>view.GetVisualDescendants().OfType<NativeSelect>().Single(c=>AutomationProperties.GetName(c)==name);
    private static Button Trigger(NativeSelect choice)=>choice.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="native-select-trigger");
    private static Button Option(NativeSelect choice,string name)=>choice.GetVisualDescendants().OfType<Popup>().Single().Child!.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)==name);
    private static void Open(NativeSelect choice,Window window){Trigger(choice).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(window);Assert.True(choice.IsDropDownOpen);}
    private static void Tap(Control c,Window window){var p=c.TranslatePoint(new(c.Bounds.Width/2,c.Bounds.Height/2),window)!.Value;window.MouseDown(p,MouseButton.Left);window.MouseUp(p,MouseButton.Left);Pump(window);}
    private static void Pump(Window window){global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();window.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
}
