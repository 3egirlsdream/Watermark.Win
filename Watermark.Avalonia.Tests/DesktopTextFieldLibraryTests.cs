using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTextFieldLibraryTests
{
    [AvaloniaFact]
    public void SearchClearInsertAndRetiredRows_KeepTheDraftDetachedAndUsedCountsCurrent()
    {
        var source=new WMText{Exifs=[new(){Prefix="BEFORE",SeparatorAfter=""}]};using var form=new TextContentEditor(source,fontNames:[]);var window=new Window{Width=980,Height=760,Content=form};window.Show();Pump(window);
        try
        {
            var old=form.GetVisualDescendants().OfType<Button>().First(b=>AutomationProperties.GetName(b)=="插入 "+WMTextContentFields.Name("Model"));
            var search=Named<TextBox>(form,"搜索照片信息");search.Text="unmatched-reference-field";Pump(window);Assert.True(Named<Button>(form,"清除搜索").IsVisible);Assert.Empty(FieldRows(form));
            var clear=Named<Button>(form,"清除搜索");var inputRect=new Rect(search.TranslatePoint(default,form)!.Value,search.Bounds.Size);var clearRect=new Rect(clear.TranslatePoint(default,form)!.Value,clear.Bounds.Size);Assert.True(clearRect.Left>=inputRect.Right+6.9,$"clear {clearRect} overlaps input {inputRect}");
            Click(old);Assert.Single(form.Entries);Click(Named<Button>(form,"清除搜索"));Pump(window);Assert.Equal(8,FieldRows(form).Length);
            Click(Named<Button>(form,"全部"));search.Text="LensModel";Pump(window);var row=Assert.Single(FieldRows(form));
            Assert.DoesNotContain(row.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text=="LensModel");
            Click(row.GetVisualDescendants().OfType<Button>().Last());Pump(window);Assert.Equal("LensModel",form.Entries[1].Key);Assert.Equal("BEFORE",source.Exifs[0].Prefix);Assert.Single(source.Exifs);
            Assert.Contains(form.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text=="已使用 1 次");var retired=FieldRows(form).Single().GetVisualDescendants().OfType<Button>().Last();form.Dispose();Click(retired);Assert.Equal(2,form.Entries.Count);
        }
        finally{window.Close();}
    }

    private static Border[] FieldRows(Control form)=>form.GetVisualDescendants().OfType<Border>().Where(c=>AutomationProperties.GetAutomationId(c)?.StartsWith("text-field-row-")==true).ToArray();
    private static T Named<T>(Control view,string name)where T:Control=>view.GetVisualDescendants().OfType<T>().Single(c=>AutomationProperties.GetName(c)==name);
    private static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Pump(Window w){Dispatcher.UIThread.RunJobs();w.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();Dispatcher.UIThread.RunJobs();w.UpdateLayout();}
}
