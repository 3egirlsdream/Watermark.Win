using System.Text.Json;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color= Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopInspectorColorTests
{
    [AvaloniaTheory]
    [InlineData("2563EB80")][InlineData(" #2563EB80 ")]
    public void ExplicitQuickChoice_NormalizesImportedRepresentationAndUndoRestoresItExactly(string value)
    {
        using var f=new Fixture(value);var original=Global.CanvasSerialize(f.Editor.Draft);Assert.True(f.Inspector.CommitPendingInputs());Assert.Equal(original,Global.CanvasSerialize(f.Editor.Draft));Tap(f.Field.Swatch);Pump();Tap(Named<Button>(f.Field,"使用颜色 #2563EB"));Assert.Equal("#2563EB80",f.Container.BackgroundColor);Assert.Equal(2,f.Editor.HistoryCount);Assert.True(f.Editor.Undo());Pump();Assert.Equal(original,Global.CanvasSerialize(f.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData("#abcdef80")][InlineData("abcdef")][InlineData(null)][InlineData("")][InlineData("invalid")]
    public void UntouchedDisplayNormalization_DoesNotRewriteTheOriginalTemplateOnSaveOrClose(string? value)
    {
        using var f=new Fixture(value);var original=Global.CanvasSerialize(f.Editor.Draft);Assert.True(f.Inspector.CommitPendingInputs());Assert.Equal(original,Global.CanvasSerialize(f.Editor.Draft));Assert.Equal(1,f.Editor.HistoryCount);Assert.False(f.Editor.IsDirty);
    }

    [AvaloniaTheory]
    [InlineData(265)][InlineData(320)]
    public void InlinePalette_ReflowsFollowingContentAndDoesNotStartAnEdit(int width)
    {
        using var field=new InspectorColorField("颜色","#20406080",_=>throw new Exception("Opening must not publish a color"),()=>throw new Exception("Opening must not begin an edit"),()=>{},()=>{},_=>{},desktopStyle:true);
        var following=new Button{Content="后续属性"};var window=new Window{Width=width,Height=600,Content=new StackPanel{Children={field,following}},UseLayoutRounding=false};window.Show();Pump();
        try
        {
            var initial=following.Bounds.Y;Tap(field.Swatch);Pump();Assert.True(field.IsPaletteOpen);Assert.True(following.Bounds.Y>initial+150);Assert.IsType<PhosphorIcon>(Named<Button>(field,"收起色盘").Content);
            var colors=field.GetVisualDescendants().OfType<Button>().Where(b=>AutomationProperties.GetName(b)?.StartsWith("使用颜色 ")==true).ToArray();Assert.Equal(16,colors.Length);Assert.All(colors,b=>{Near(28,b.Bounds.Height);Assert.True(b.Bounds.Width>=24);Assert.True(b.TranslatePoint(default,field)!.Value.X+b.Bounds.Width<=width+.1);});
            Tap(Named<Button>(field,"收起色盘"));Pump();Assert.False(field.IsPaletteOpen);Near(initial,following.Bounds.Y);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void ContainerColorQuickChoice_PreservesAlphaAndOneUndoInvalidatesTheOldButtons()
    {
        using var f=new Fixture();var before=Global.CanvasSerialize(f.Editor.Draft);var field=f.Field;Tap(field.Swatch);Pump();var quick=Named<Button>(field,"使用颜色 #2563EB");Tap(quick);Pump();
        Assert.Equal("#2563EB80",f.Container.BackgroundColor);Assert.Equal("#2563EB80",field.Hex.Text);Assert.Equal(2,f.Editor.HistoryCount);Assert.False(f.Editor.IsTransactionActive);Assert.True(field.IsPaletteOpen);
        Assert.True(f.Editor.Undo());Pump();Assert.Equal(before,Global.CanvasSerialize(f.Editor.Draft));Tap(quick);Tap(field.Swatch);Assert.Equal(before,Global.CanvasSerialize(f.Editor.Draft));Assert.False(field.IsPaletteOpen);
    }

    [AvaloniaTheory]
    [InlineData(false)][InlineData(true)]
    public void AlphaGesture_CommitsOnceOrCancelsTheExactOriginalTemplate(bool cancel)
    {
        using var f=new Fixture();var original=Global.CanvasSerialize(f.Editor.Draft);var field=f.Field;Tap(field.Swatch);Pump();var slider=Named<Slider>(field,"透明度");
        slider.Value=25;slider.Value=50;slider.Value=75;Assert.Equal("#204060BF",f.Container.BackgroundColor);Assert.Equal(1,f.Editor.HistoryCount);Assert.True(f.Editor.IsTransactionActive);
        if(cancel)slider.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});else slider.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyUpEvent,Key=Key.Right});Pump();
        Assert.False(f.Editor.IsTransactionActive);Assert.Equal(cancel?1:2,f.Editor.HistoryCount);
        if(!cancel){Assert.True(f.Editor.Undo());Pump();}Assert.Equal(original,Global.CanvasSerialize(f.Editor.Draft));
    }

    [AvaloniaFact]
    public void AlphaTrack_ClickAndDragCommitOneTemplateEdit()
    {
        using var fixture = new Fixture();
        var before = Global.CanvasSerialize(fixture.Editor.Draft);
        Tap(fixture.Field.Swatch);
        Pump();
        var slider = Named<Slider>(fixture.Field, "透明度");
        fixture.Window.UpdateLayout();
        Point At(double fraction) => slider.TranslatePoint(new Point(slider.Bounds.Width * fraction, slider.Bounds.Height / 2), fixture.Window)!.Value;

        fixture.Window.MouseDown(At(.25), MouseButton.Left);
        Assert.InRange(slider.Value, 22, 25);
        Assert.True(fixture.Editor.IsTransactionActive);
        fixture.Window.MouseMove(At(.75), RawInputModifiers.LeftMouseButton);
        fixture.Window.MouseUp(At(.75), MouseButton.Left);

        Assert.InRange(slider.Value, 75, 78);
        Assert.Equal($"#204060{(byte)Math.Round(slider.Value / 100 * 255):X2}", fixture.Container.BackgroundColor);
        Assert.False(fixture.Editor.IsTransactionActive);
        Assert.Equal(2, fixture.Editor.HistoryCount);
        Assert.True(fixture.Editor.Undo());
        Assert.Equal(before, Global.CanvasSerialize(fixture.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData("abcdef","#abcdef")][InlineData(" #AABBCC80 ","#AABBCC80")][InlineData("01020304","#01020304")]
    public void TextColor_UsesTheOriginalSixOrEightDigitContractAndRestoresThroughUndo(string input,string expected)
    {
        using var f=new Fixture();var original=Global.CanvasSerialize(f.Editor.Draft);f.Field.Hex.Text=input;Enter(f.Field.Hex);Assert.Equal(expected,f.Container.BackgroundColor);Assert.Equal(expected.ToUpperInvariant(),f.Field.Hex.Text);Assert.Equal(2,f.Editor.HistoryCount);Assert.True(f.Editor.Undo());Pump();Assert.Equal(original,Global.CanvasSerialize(f.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData("")][InlineData("#123")][InlineData("#1234567")][InlineData("not-a-color")]
    public void InvalidText_RestoresTheCommittedValueWithoutDirtyingOrBlockingSave(string input)
    {
        using var f=new Fixture();f.Field.Hex.Text=input;Enter(f.Field.Hex);Assert.True(f.Inspector.CommitPendingInputs());Assert.Equal("#20406080",f.Field.Hex.Text);Assert.Equal("#20406080",f.Container.BackgroundColor);Assert.Equal(1,f.Editor.HistoryCount);Assert.Empty(f.Errors);
    }

    [AvaloniaFact]
    public void ArbitraryRgbPicker_RetainsExistingAlphaAndUsesOneContinuousTransaction()
    {
        using var f=new Fixture();var field=f.Field;Tap(field.Swatch);Pump();Tap(Named<Button>(field,"选择背景颜色"));Pump();Assert.True(f.Editor.IsTransactionActive);
        field.Palette.Color=Color.FromRgb(10,20,30);field.Palette.Color=Color.FromRgb(30,40,50);Assert.Equal("#1E283280",f.Container.BackgroundColor);Assert.Equal(128,field.Palette.Color.A);Assert.Equal(1,f.Editor.HistoryCount);
        field.ClosePalette();Pump();Assert.False(f.Editor.IsTransactionActive);Assert.Equal(2,f.Editor.HistoryCount);Assert.True(f.Editor.Undo());Pump();Assert.Equal("#20406080",f.Container.BackgroundColor);
    }

    [AvaloniaTheory]
    [InlineData(0, "R", "17", "#11406080")]
    [InlineData(1, "H", "120", "#20602080")]
    [InlineData(2, "HEX", "#123456", "#12345680")]
    public void DesktopPicker_ProvidesCenteredChannelsAndCommitsOneColorEdit(int formatChanges, string channel, string input, string expected)
    {
        using var fixture = new Fixture();
        var original = Global.CanvasSerialize(fixture.Editor.Draft);
        var field = fixture.Field;
        Tap(field.Swatch);
        Tap(Named<Button>(field, "选择背景颜色"));
        Pump();
        fixture.Window.UpdateLayout();
        var palette = field.Palette;
        var format = Assert.IsType<Button>(Id(palette, "desktop-rgb-format"));
        var plane = Id(palette, "desktop-rgb-plane");
        var hue = Assert.IsType<Slider>(Id(palette, "desktop-rgb-hue"));
        Assert.Equal(new Size(234, 252), palette.Bounds.Size);
        Assert.Equal(new Size(232, 137), plane.Bounds.Size);
        Near(130, hue.Bounds.Width);
        Assert.Equal(210, hue.Value, 4);
        var thumb = Assert.Single(hue.GetVisualDescendants().OfType<Thumb>());
        var center = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), hue)!.Value;
        Near(hue.Bounds.Width * (1 - hue.Value / 360), center.X);
        Near(hue.Bounds.Height / 2, center.Y);
        var swatch = Id(palette, "desktop-rgb-sample");
        Assert.Equal(new Size(32, 32), swatch.Bounds.Size);
        Assert.Equal(1, fixture.Editor.HistoryCount);

        for (var index = 0; index < formatChanges; index++) Tap(format);
        Pump();
        fixture.Window.UpdateLayout();
        var value = Named<TextBox>(palette, channel);
        Assert.Equal(32, value.Bounds.Height);
        Assert.Equal(global::Avalonia.Media.TextAlignment.Center, value.TextAlignment);
        Assert.Equal(global::Avalonia.Layout.VerticalAlignment.Center, value.VerticalContentAlignment);
        value.Text = "invalid";
        Assert.Equal("#20406080", fixture.Container.BackgroundColor);
        value.Text = input;
        Assert.Equal(expected, fixture.Container.BackgroundColor);
        Assert.Equal(1, fixture.Editor.HistoryCount);
        Assert.True(fixture.Editor.IsTransactionActive);
        field.ClosePalette();
        Pump();
        Assert.Equal(2, fixture.Editor.HistoryCount);
        Assert.True(fixture.Editor.Undo());
        Assert.Equal(original, Global.CanvasSerialize(fixture.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData(.25, 270, "#40206080")]
    [InlineData(.75, 90, "#40602080")]
    public void DesktopPicker_HueTrackJumpsAndDragsWithinOneColorEdit(double fraction, double initialHue, string initialColor)
    {
        using var fixture = new Fixture();
        var original = Global.CanvasSerialize(fixture.Editor.Draft);
        var field = fixture.Field;
        Tap(field.Swatch);
        Tap(Named<Button>(field, "选择背景颜色"));
        Pump();
        var hue = Assert.IsType<Slider>(Id(field.Palette, "desktop-rgb-hue"));
        var popup = Assert.IsAssignableFrom<TopLevel>(TopLevel.GetTopLevel(hue));
        popup.UpdateLayout();
        Point At(double fraction) => hue.TranslatePoint(new Point(hue.Bounds.Width * fraction, hue.Bounds.Height / 2), popup)!.Value;

        popup.MouseDown(At(fraction), MouseButton.Left);
        Near(initialHue, hue.Value);
        Assert.Equal(initialColor, fixture.Container.BackgroundColor);
        popup.MouseMove(At(.5), RawInputModifiers.LeftMouseButton);
        popup.MouseUp(At(.5), MouseButton.Left);
        Near(180, hue.Value);
        Assert.Equal("#20606080", fixture.Container.BackgroundColor);
        Assert.Equal(1, fixture.Editor.HistoryCount);

        popup.MouseMove(At(.75));
        Near(180, hue.Value);
        field.ClosePalette();
        Pump();
        Assert.Equal(2, fixture.Editor.HistoryCount);
        Assert.True(fixture.Editor.Undo());
        Assert.Equal(original, Global.CanvasSerialize(fixture.Editor.Draft));
    }

    [AvaloniaFact]
    public void DesktopPicker_EscapeRevertsDraftAndLeavesTheInlinePaletteOpen()
    {
        using var fixture = new Fixture();
        var original = Global.CanvasSerialize(fixture.Editor.Draft);
        Tap(fixture.Field.Swatch);
        Tap(Named<Button>(fixture.Field, "选择背景颜色"));
        Pump();
        var retired = fixture.Field;
        Named<TextBox>(retired.Palette, "B").Text = "191";
        Assert.Equal("#2040BF80", fixture.Container.BackgroundColor);
        retired.Palette.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        Pump();
        Assert.Equal(original, Global.CanvasSerialize(fixture.Editor.Draft));
        Assert.Equal(1, fixture.Editor.HistoryCount);
        Assert.False(fixture.Editor.IsTransactionActive);
        Assert.NotSame(retired, fixture.Field);
        Assert.True(fixture.Field.IsPaletteOpen);
        Assert.NotNull(Named<Button>(fixture.Field, "收起色盘"));
    }

    [AvaloniaFact]
    public void LockedAndHiddenPaletteControls_DoNotPublishAndForcedSaveFlushesThePendingText()
    {
        using var f=new Fixture();var field=f.Field;Tap(Named<Button>(field,"使用颜色 #2563EB"));Assert.Equal(1,f.Editor.HistoryCount);
        field.Hex.Text="ABCDEF00";f.Inspector.IsEnabled=false;Pump();Assert.Equal(.58,field.Opacity,3);Tap(field.Swatch);Assert.False(field.IsPaletteOpen);Assert.True(f.Inspector.CommitPendingInputs());Assert.Equal("#ABCDEF00",f.Container.BackgroundColor);Assert.Equal(2,f.Editor.HistoryCount);
        f.Inspector.IsEnabled=true;Pump();f.Editor.Mutate("锁定",()=>f.Container.IsLocked=true,WMTemplateChangeKind.Selection);Pump();var history=f.Editor.HistoryCount;var locked=f.Field;Assert.False(locked.IsEffectivelyEnabled);Tap(locked.Swatch);Assert.False(locked.IsPaletteOpen);locked.Hex.Text="#01020304";Enter(locked.Hex);Assert.Equal(history,f.Editor.HistoryCount);Assert.Equal("#ABCDEF00",f.Container.BackgroundColor);
    }

    [AvaloniaFact]
    public void LayerLockRetainsTheOpenPaletteAndPreventsColorChanges()
    {
        using var fixture = new Fixture();
        var original = Global.CanvasSerialize(fixture.Editor.Draft);
        Tap(fixture.Field.Swatch);
        Pump();
        Assert.True(fixture.Field.IsPaletteOpen);

        Tap(Named<Button>(fixture.Inspector, "锁定或解锁"));
        Pump();
        Assert.True(fixture.Container.IsLocked);
        Assert.True(fixture.Field.IsPaletteOpen);
        Assert.False(fixture.Field.IsEffectivelyEnabled);
        Tap(Named<Button>(fixture.Field, "使用颜色 #2563EB"));
        Assert.Equal("#20406080", fixture.Container.BackgroundColor);
        Assert.Equal(2, fixture.Editor.HistoryCount);

        Tap(Named<Button>(fixture.Inspector, "锁定或解锁"));
        Pump();
        Assert.True(fixture.Field.IsPaletteOpen);
        Assert.True(fixture.Field.IsEffectivelyEnabled);
        Assert.Equal(3, fixture.Editor.HistoryCount);
        Assert.Equal(original, Global.CanvasSerialize(fixture.Editor.Draft));
    }

    [AvaloniaFact]
    public void NullContainerColor_OnlyDisplaysWhiteUntilTheUserMakesAnExplicitChoice()
    {
        using var f=new Fixture(null);Assert.Null(f.Container.BackgroundColor);Assert.Equal("#FFFFFFFF",f.Field.Hex.Text);Assert.Equal(1,f.Editor.HistoryCount);Tap(f.Field.Swatch);Pump();Tap(Named<Button>(f.Field,"使用颜色 #FFFFFF"));Assert.Equal("#FFFFFFFF",f.Container.BackgroundColor);Assert.Equal(2,f.Editor.HistoryCount);
    }

    private sealed class Fixture:IDisposable
    {
        public WMTemplateEditorState Editor{get;}
        public WMContainer Container=>Assert.IsType<WMContainer>(Editor.Draft.Children[0]);
        public TemplateInspector Inspector{get;}=new();public Window Window{get;}
        public List<string> Errors{get;}=[];
        public InspectorColorField Field=>Assert.Single(Inspector.GetVisualDescendants().OfType<InspectorColorField>(),f=>AutomationProperties.GetName(f.Hex)=="背景颜色");
        public Fixture(string? value="#20406080")
        {
            var canvas=new WMCanvas{LayoutSchemaVersion=WMLayoutMigration.CurrentSchemaVersion,CanvasSizing=new(){Mode=WMCanvasSizingMode.Fixed,ReferenceWidth=800,ReferenceHeight=600}};canvas.Children.Add(new WMContainer{ID="NODE",BackgroundColor=value,Style=new(){Position=WMPosition.Absolute}});
            Editor=WMTemplateEditorState.Create(canvas);Editor.Select("NODE");Inspector.ReportError=Errors.Add;Inspector.Display(Editor);Window=new Window{Width=300,Height=900,Content=Inspector};Window.Show();Pump();
        }
        public void Dispose(){Inspector.Dispose();Window.Close();Pump();}
    }
    private static T Named<T>(Control root,string name)where T:Control=>Assert.Single(root.GetVisualDescendants().OfType<T>(),c=>AutomationProperties.GetName(c)==name);
    private static Control Id(Control root,string id)=>Assert.Single(root.GetVisualDescendants().OfType<Control>(),c=>AutomationProperties.GetAutomationId(c)==id);
    private static void Tap(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Enter(TextBox input)=>input.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Enter});
    private static void Pump()=>Dispatcher.UIThread.RunJobs();
    private static void Near(double expected,double actual)=>Assert.True(Math.Abs(expected-actual)<.6,$"Expected {expected}, actual {actual}");
}
