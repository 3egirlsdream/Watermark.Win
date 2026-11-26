using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color= Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopFontStyleTests
{
    [AvaloniaTheory]
    [InlineData("颜色")][InlineData("#ABCDEF")]
    public void CaptionAndRgbCode_ActivateTheSamePickerAsTheOriginalWrappingLabel(string text)
    {
        var model=Style();using var card=Card(model);var window=Show(card);var original=JsonSerializer.Serialize(model);
        try{var target=card.GetVisualDescendants().OfType<TextBlock>().Single(t=>t.Text==text);Click(target,window);Assert.True(card.IsColorPickerOpen);card.TryHandleBack();Assert.Equal(original,JsonSerializer.Serialize(model));}
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void OriginalCompactCard_MouseAndKeyboardToggleOnlyOverrideFlagAndKeepImportedValues()
    {
        var model=Style(false);var before=model.FontColor;using var card=Card(model);var window=Show(card);
        try
        {
            Assert.Empty(card.GetVisualDescendants().OfType<NativeSelect>());Assert.Contains(card.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text=="跟随文字组件");
            Near(38,card.EnabledToggle.Bounds.Width);Near(22,card.EnabledToggle.Bounds.Height);Near(50,card.Bounds.Height);
            Click(card.EnabledToggle,window);Assert.True(model.Enabled);Assert.Equal(before,model.FontColor);Assert.Equal(2.7,model.FontSize);
            var thumb=card.GetVisualDescendants().OfType<Border>().Single(b=>b.Name=="SwitchThumb");Near(16,thumb.Bounds.Width);Near(19,thumb.TranslatePoint(default,card.EnabledToggle)!.Value.X);
            Assert.Empty(card.GetVisualDescendants().OfType<InspectorNumericField>());Assert.Empty(card.GetVisualDescendants().OfType<InspectorColorField>());
            card.EnabledToggle.Focus();window.KeyPressQwerty(PhysicalKey.Space,RawInputModifiers.None);window.KeyReleaseQwerty(PhysicalKey.Space,RawInputModifiers.None);Pump(window);Assert.False(model.Enabled);Assert.Equal(before,model.FontColor);Assert.Equal(2.7,model.FontSize);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void EmphasisButtons_UseOriginalIconsAndCenteredContentWithoutChangingOtherStyleValues()
    {
        var model=Style();using var card=Card(model);var window=Show(card);
        try
        {
            var bold=Named<ToggleButton>(card,"字段值粗体");var italic=Named<ToggleButton>(card,"字段值斜体");
            foreach(var button in new[]{bold,italic}){Near(28,button.Bounds.Height);Assert.Equal(global::Avalonia.Layout.HorizontalAlignment.Center,button.HorizontalContentAlignment);Assert.Equal(global::Avalonia.Layout.VerticalAlignment.Center,button.VerticalContentAlignment);Assert.All(button.GetVisualDescendants().OfType<PhosphorIcon>(),icon=>{Near(15,icon.Bounds.Width);Near(15,icon.Bounds.Height);});}
            Click(bold,window);Click(italic,window);Assert.True(model.IsBold);Assert.True(model.IsItalic);Assert.Equal("#AbCdEf80",model.FontColor);Assert.Equal(2.7,model.FontSize);
            Assert.Equal("#ff1769b8",bold.Foreground!.ToString());Click(bold,window);Assert.False(model.IsBold);Assert.Equal("#ff425166",bold.Foreground!.ToString());window.MouseMove(new Point(0,0));Pump(window);Assert.Equal("#ff758296",bold.Foreground!.ToString());
        }
        finally{window.Close();}
    }

    [AvaloniaTheory]
    [InlineData("#ABCDEF80","#12345680")][InlineData("#ABCDEFfF","#123456fF")][InlineData(null,"#123456ff")][InlineData("ABCDEF80","#123456ff")]
    public void RgbPicker_MatchesOriginalAlphaContractAndEscapeRestoresTheExactImportedValue(string? initial,string expected)
    {
        var model=Style();model.FontColor=initial!;using var card=Card(model);var window=Show(card);var original=JsonSerializer.Serialize(model);
        try
        {
            Click(Named<Button>(card,"字段值颜色"),window);Assert.True(card.IsColorPickerOpen);Assert.False(card.Palette.IsAlphaEnabled);Assert.False(card.Palette.IsAlphaVisible);
            card.Palette.Color=Color.FromRgb(0x12,0x34,0x56);Assert.Equal(expected,model.FontColor);Assert.Equal(2.7,model.FontSize);
            card.Palette.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});Pump(window);Assert.False(card.IsColorPickerOpen);Assert.Equal(original,JsonSerializer.Serialize(model));
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void RgbPicker_OpenCloseIsFreeAndCommitKeepsTheLastRgbWithPhosphorActions()
    {
        var model=Style();var changes=0;using var card=new DesktopFontStyleEditor("字段值",model,[],()=>true,()=>changes++);var window=Show(card);
        try
        {
            var original=JsonSerializer.Serialize(model);Click(Named<Button>(card,"字段值颜色"),window);Assert.True(card.TryHandleBack());Assert.Equal(0,changes);Assert.Equal(original,JsonSerializer.Serialize(model));
            Click(Named<Button>(card,"字段值颜色"),window);
            var actions = card.Palette.GetVisualDescendants().OfType<Button>().Where(button =>
                AutomationProperties.GetAutomationId(button) is "desktop-rgb-eyedropper" or "desktop-rgb-format").ToArray();
            Assert.Equal(2, actions.Length);
            Assert.All(actions, action => Assert.IsType<PhosphorIcon>(action.Content));
            card.Palette.Color=Color.FromRgb(1,2,3);card.Palette.Color=Color.FromRgb(10,20,30);card.CommitPendingInputs();Assert.False(card.IsColorPickerOpen);Assert.Equal("#0a141e80",model.FontColor);Assert.Equal(2,changes);Assert.False(card.TryHandleBack());
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void MissingFontAndDropdownBack_KeepImportedDataUntilTheUserMakesAChoice()
    {
        var model=Style();model.FontFamily="missing-old-font.ttf";using var card=Card(model);var window=Show(card);
        try
        {
            var select=Named<NativeSelect>(card,"字段值字体");Assert.Equal("missing-old-font",select.SelectedItem!.ToString());Assert.Equal(new[]{"跟随主字体","missing-old-font","first","second"},select.Items.Select(v=>v!.ToString()));
            Click(select.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="native-select-trigger"),window);Assert.True(select.IsDropDownOpen);Assert.True(card.TryHandleBack());Assert.False(select.IsDropDownOpen);Assert.Equal("missing-old-font.ttf",model.FontFamily);
            select.SelectedItem=select.Items.First(v=>v!.ToString()=="second");Assert.Equal("second.otf",model.FontFamily);Assert.Equal(2.7,model.FontSize);Assert.Equal("#AbCdEf80",model.FontColor);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void OldBodyAndReplacedSelection_RejectLateFontEmphasisAndColorChanges()
    {
        var model=Style();var current=true;using var card=new DesktopFontStyleEditor("字段值",model,["first.ttf","second.otf"],()=>current,()=>{});var window=Show(card);
        try
        {
            var oldFont=Named<NativeSelect>(card,"字段值字体");var oldBold=Named<ToggleButton>(card,"字段值粗体");card.EnabledToggle.IsChecked=false;card.EnabledToggle.IsChecked=true;Pump(window);
            oldFont.SelectedItem=oldFont.Items.Last();oldBold.IsChecked=true;Assert.Equal("first.ttf",model.FontFamily);Assert.False(model.IsBold);
            Click(Named<Button>(card,"字段值颜色"),window);var original=JsonSerializer.Serialize(model);current=false;card.Palette.Color=Color.FromRgb(1,2,3);card.EnabledToggle.IsChecked=false;Assert.Equal(original,JsonSerializer.Serialize(model));
            card.Dispose();card.Palette.Color=Color.FromRgb(4,5,6);Assert.Equal(original,JsonSerializer.Serialize(model));
        }
        finally{window.Close();}
    }

    [AvaloniaTheory]
    [InlineData(1360,3,false)][InlineData(980,2,false)][InlineData(760,1,true)][InlineData(420,1,true)]
    public void AdoptedEditor_UsesSourceAutoFitCardsAndCompactViewportRules(int width,int columns,bool compact)
    {
        using var view=Editor();var window=new Window{Width=width,Height=1500,Content=view};window.Show();Pump(window);
        try
        {
            Tap(Named<Button>(view,"片段样式覆盖"));Pump(window);var cards=view.GetVisualDescendants().OfType<DesktopFontStyleEditor>().ToArray();Assert.Equal(3,cards.Length);Assert.All(cards,c=>Assert.Equal(compact,c.CompactLayout));
            var positions=cards.Select(c=>c.Bounds.Position).ToArray();Assert.Equal(columns,positions.Select(p=>Math.Round(p.X,2)).Distinct().Count());
            Assert.Equal(columns==3,Math.Abs(positions[0].Y-positions[2].Y)<.1);Assert.All(cards,c=>Assert.True(c.Bounds.Width>=168));
            if(compact){var select=Named<NativeSelect>(cards[0],"字段值字体");Assert.True(select.TouchStyle);Near(42,select.Bounds.Height);var color=Named<Button>(cards[0],"字段值颜色");Near(24,color.Bounds.Height);Assert.True(select.TranslatePoint(default,cards[0])!.Value.X>color.TranslatePoint(default,cards[0])!.Value.X);}
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void AdoptedEditor_ClonesStylesClosesFontPopupOnBackAndRejectsTheRetiredCard()
    {
        var source=new WMText{Exifs=[new(){Key="Model",ValueStyle=Style()},new(){Key="LensModel",ValueStyle=Style()}]};var original=JsonSerializer.Serialize(source.Exifs);using var view=new TextContentEditor(source,fontNames:["first.ttf","second.otf"]);var window=new Window{Width=980,Height=1200,Content=view};window.Show();Pump(window);
        try
        {
            Tap(Named<Button>(view,"片段样式覆盖"));Pump(window);var card=view.GetVisualDescendants().OfType<DesktopFontStyleEditor>().First();var select=Named<NativeSelect>(card,"字段值字体");Click(select.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="native-select-trigger"),window);Assert.True(view.TryHandleBack());Assert.False(select.IsDropDownOpen);
            Click(Named<Button>(card,"字段值颜色"),window);card.Palette.Color=Color.FromRgb(0x12,0x34,0x56);card.CommitPendingInputs();Assert.Equal("#12345680",view.Entries[0].ValueStyle.FontColor);Assert.Equal(original,JsonSerializer.Serialize(source.Exifs));
            Tap(Named<Button>(view,"下移片段"));Pump(window);var after=JsonSerializer.Serialize(view.Entries);card.Palette.Color=Color.FromRgb(1,2,3);card.EnabledToggle.IsChecked=false;Assert.Equal(after,JsonSerializer.Serialize(view.Entries));
        }
        finally{window.Close();}
    }

    [AvaloniaTheory]
    [InlineData(false)][InlineData(true)]
    public async Task RealDesigner_StyleCancelIsFreeAndCompleteCommitsOneCanonicalRender(bool complete)
    {
        var canvas=new WMCanvas{Name="片段样式验收",LayoutSchemaVersion=2,CanvasSizing=new(){Mode=WMCanvasSizingMode.Fixed,ReferenceWidth=400,ReferenceHeight=300},BackgroundColor="#FFFFFFFF",ImageProperties=new(){Show=false}};
        canvas.Children.Add(new WMText{ID="TEXT",FontSize=4,Exifs=[new(){Key="Model",Value="CAMERA",ValueStyle=Style()}],Style=new(){Position=WMPosition.Absolute,Width=WMStyleLength.Percent(80)}});var window=new MainWindow(canvas);window.Show();
        try
        {
            var surface=window.GetVisualDescendants().OfType<TemplateCanvas>().Single();await Settled(window);var editor=surface.Editor!;editor.Select("TEXT");NativeDesignerTestAccess.OpenFullProperties(window);Pump(window);var renderer=(WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");await Settled(window);var before=renderer.Metrics!;var original=Global.CanvasSerialize(editor.Draft);var history=editor.HistoryCount;
            Tap(Named<Button>(window,"编辑文字内容"));await Until(()=>window.GetVisualDescendants().OfType<DesktopTextContentDialog>().Any());var dialog=window.GetVisualDescendants().OfType<DesktopTextContentDialog>().Single();Assert.Empty(window.OwnedWindows);Pump(window);var view=dialog.Form;Tap(Named<Button>(view,"片段样式覆盖"));Pump(window);var card=view.GetVisualDescendants().OfType<DesktopFontStyleEditor>().First();Tap(Named<Button>(card,"字段值颜色"));Pump(window);card.Palette.Color=Color.FromRgb(0x12,0x34,0x56);card.CommitPendingInputs();Assert.Equal(before,renderer.Metrics);Assert.Equal(history,editor.HistoryCount);Assert.Equal(original,Global.CanvasSerialize(editor.Draft));
            Tap(Named<Button>(view,complete?"完成":"取消"));await Until(()=>!dialog.IsVisible&&!(bool)NativeDesignerTestAccess.Field(window,"editingContent"));await Settled(window);Assert.Equal(history+(complete?1:0),editor.HistoryCount);Assert.Equal(before.DecodeCount,renderer.Metrics!.DecodeCount);Assert.Equal(before.CompositeCount+(complete?1:0),renderer.Metrics.CompositeCount);Assert.Equal(before.EncodeCount,renderer.Metrics.EncodeCount);
            if(complete){var text=Assert.IsType<WMText>(editor.Draft.Children[0]);Assert.Equal("#12345680",text.Exifs[0].ValueStyle.FontColor);Assert.Equal(2.7,text.Exifs[0].ValueStyle.FontSize);var actual=await renderer.FlushAsync();var expected=await new WatermarkHelper().GenerationDesignPreviewAsync(editor.Draft,null);using var a=SkiaSharp.SKBitmap.Decode(actual!.ImageBytes);using var b=SkiaSharp.SKBitmap.Decode(expected.ImageBytes);Assert.Equal(b.Pixels,a.Pixels);Assert.True(editor.Undo());Pump(window);}Assert.Equal(original,Global.CanvasSerialize(editor.Draft));
        }
        finally{foreach(var dialog in window.GetVisualDescendants().OfType<DesktopTextContentDialog>().ToArray())await dialog.DisposeAsync();await Until(()=>!(bool)NativeDesignerTestAccess.Field(window,"editingContent"));window.GetVisualDescendants().OfType<TemplateCanvas>().Single().Editor!.MarkSaved();window.Close();await Until(()=>!window.IsVisible);}
    }

    private static WMFontStyle Style(bool enabled=true)=>new(){Enabled=enabled,FontColor="#AbCdEf80",FontFamily="first.ttf",FontSize=2.7};
    private static DesktopFontStyleEditor Card(WMFontStyle style)=>new("字段值",style,["first.ttf","second.otf"],()=>true,()=>{});
    private static TextContentEditor Editor()=>new(new WMText{Exifs=[new(){Key="Model",ValueStyle=Style()}]},fontNames:["first.ttf","second.otf"]);
    private static Window Show(Control control){var window=new Window{Width=240,Height=600,Content=new StackPanel{Children={control}},UseLayoutRounding=false};window.Show();Pump(window);return window;}
    private static T Named<T>(Control root,string name)where T:Control=>Assert.Single(root.GetVisualDescendants().OfType<T>(),c=>AutomationProperties.GetName(c)==name);
    private static void Tap(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Click(Control control,Window window){control.BringIntoView();Pump(window);var point=control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),window)!.Value;window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);Pump(window);}
    private static void Pump(Window window){Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
    private static void Near(double expected,double actual)=>Assert.True(Math.Abs(expected-actual)<.6,$"Expected {expected}, actual {actual}");
    private static async Task Settled(MainWindow window)=>await Until(()=>window.GetVisualDescendants().OfType<TemplateCanvas>().Single().CurrentFrame is not null&&((Task)NativeDesignerTestAccess.Field(window, "renderTask")).IsCompleted);
    private static async Task Until(Func<bool> ready){var deadline=DateTime.UtcNow.AddSeconds(10);while(!ready()&&DateTime.UtcNow<deadline)await Task.Delay(10);Assert.True(ready());}
}
