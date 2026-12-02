using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;
namespace Watermark.Avalonia.Tests;
public sealed class NewTemplateLiveFieldTests
{
    [AvaloniaFact]
    public async Task ErrorShake_StopsOnRefillDetachAndDisposeAndRejectsOldFrames()
    {
        var picker=new Picker();using var form=new NewTemplateForm((_,_)=>throw new InvalidOperationException("No creation expected"),picker);var window=new Window{Width=400,Height=650,Content=form};window.Show();Pump(window);
        var input=form.GetVisualDescendants().OfType<TextBox>().Single();var label=(TextBlock)((Border)form.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)=="new-template-name-label")).Child!;
        try
        {
            input.Focus();input.Text="";Pump(window);await SawMovement();input.Text="恢复名称";Pump(window);Assert.Equal(default,label.Margin);Assert.Null(AutomationProperties.GetHelpText(input));await Tick(150);Assert.Equal(default,label.Margin);
            input.Text="";Pump(window);await SawMovement();window.Content=null;Assert.Equal(default,label.Margin);await Tick(150);Assert.Equal(default,label.Margin);window.Content=form;Pump(window);
            input.Text="恢复名称";Pump(window);input.Focus();input.Text="";Pump(window);await SawMovement();form.Dispose();Assert.Equal(default,label.Margin);await Tick(150);Assert.Equal(default,label.Margin);Assert.Equal(0,picker.Calls);
        }
        finally{form.Dispose();window.Close();await form.PendingDisposal;}
        async Task SawMovement(){var end=DateTime.UtcNow.AddSeconds(2);while(label.Margin==default&&DateTime.UtcNow<end)await Tick(20);Assert.NotEqual(default,label.Margin);}
        async Task Tick(int milliseconds){await Task.Delay(milliseconds);Pump(window);}
    }
    [AvaloniaFact]
    public async Task DesktopEscape_ClosesThePopupFirstThenCancelsTheOriginalNonPersistentDialog()
    {
        var root=Path.Combine(Path.GetTempPath(),"wm-new-escape-"+Guid.NewGuid().ToString("N"));await using var library=new WMNativeTemplateLibraryHost(root);await using var window=new NewTemplateWindow(library,new Picker());window.Show();Pump(window);
        try
        {
            var mode=window.Form.GetVisualDescendants().OfType<NativeSelect>().Single(c=>AutomationProperties.GetName(c)=="画布策略");mode.IsDropDownOpen=true;Pump(window);Escape();Assert.True(window.IsVisible);Assert.False(mode.IsDropDownOpen);Escape();Assert.False(window.IsVisible);await window.Form.PendingDisposal;Assert.Empty(Directory.Exists(library.TemplatesRoot)?Directory.EnumerateFiles(library.TemplatesRoot,"config.json",SearchOption.AllDirectories):[]);
        }
        finally{window.Close();await window.DisposeAsync();if(Directory.Exists(root))Directory.Delete(root,true);}
        void Escape(){window.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});Pump(window);}
    }
    private static void Pump(Window window){Dispatcher.UIThread.RunJobs();window.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
    private sealed class Picker:IWMPhotoPicker{public int Calls;public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker){Calls++;throw new InvalidOperationException("Field interaction must not open the picker.");}}
}
