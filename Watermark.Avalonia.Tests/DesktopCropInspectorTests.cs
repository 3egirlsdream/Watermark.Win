using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopCropInspectorTests
{
    [AvaloniaFact]
    public void CropInspector_FooterRemainsUsableAfterScrollAndPresentationDoesNotChangeSettings()
    {
        var view=new CropControls();var settings=WMCropSettings.Identity;view.Present(settings,600,400);var changed=0;var applied=0;var cancelled=0;view.SettingsChanged+=value=>{settings=value;changed++;};view.ApplyRequested+=()=>applied++;view.CancelRequested+=()=>cancelled++;
        var window=new Window{Width=310,Height=400,Content=view};window.Show();window.UpdateLayout();
        Button Named(string name)=>view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)==name);
        Control Id(string id)=>view.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)==id);
        void Click(Button button){var p=button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;window.MouseDown(p,MouseButton.Left);window.MouseUp(p,MouseButton.Left);}
        try
        {
            Click(Named("拉直"));window.UpdateLayout();Assert.True(Id("crop-straighten").IsVisible);Assert.Equal(0,changed);
            var angle=view.GetVisualDescendants().OfType<NumericUpDown>().Single();angle.Value=17.2m;Assert.Equal(17.2,settings.StraightenDegrees);var count=changed;
            for(var i=0;i<20;i++)view.Present(settings,600,400);Assert.Equal(count,changed);
            var scroll=(ScrollViewer)Id("crop-inspector-scroll");scroll.Offset=new Vector(0,120);window.UpdateLayout();
            var input=angle.GetVisualDescendants().OfType<TextBox>().Single();input.BringIntoView();Assert.True(input.Focus());window.UpdateLayout();
            Assert.All(input.GetVisualDescendants().OfType<Border>().Where(b=>b.Name=="PART_BorderElement"),border=>Assert.Equal(new Thickness(0),border.BorderThickness));
            Assert.Equal(Color.Parse("#2878E5"),Assert.IsAssignableFrom<ISolidColorBrush>(((Border)Id("crop-number-field")).BorderBrush).Color);
            var footer=Id("crop-footer");Assert.True(footer.Bounds.Height > 0);Assert.Equal(view.Bounds.Height,footer.TranslatePoint(default,view)!.Value.Y + footer.Bounds.Height,3);
            Click(Named("应用裁切"));Click(Named("取消"));Assert.Equal(1,applied);Assert.Equal(1,cancelled);
            view.ResetPresentation();window.UpdateLayout();Assert.False(Id("crop-straighten").IsVisible);Assert.Equal(0,scroll.Offset.Y);Assert.Equal(count,changed);Assert.Equal(17.2,settings.StraightenDegrees);
            var apply=Named("应用裁切");view.IsVisible=false;apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Equal(1,applied);
        }
        finally{window.Close();}
    }
}
