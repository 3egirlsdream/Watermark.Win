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
    public async Task EmptyNameShowsAnInlineErrorAndRefillingItClearsValidation()
    {
        var picker = new Picker();
        using var form = new NewTemplateForm((_, _) => throw new InvalidOperationException("Unexpected creation"), picker);
        var window = new Window { Width = 400, Height = 650, Content = form };
        window.Show();
        try
        {
            Pump(window);
            var input = Assert.Single(form.GetVisualDescendants().OfType<TextBox>());
            var error = Assert.Single(form.GetVisualDescendants().OfType<Control>(), c => AutomationProperties.GetAutomationId(c) == "new-template-name-error");
            Assert.True(input.Focus());
            input.Text = "";
            Pump(window);
            Assert.True(error.IsEffectivelyVisible);
            Assert.Equal("模板名称不能为空", AutomationProperties.GetHelpText(input));
            input.Text = "恢复名称";
            Pump(window);
            Assert.False(error.IsEffectivelyVisible);
            Assert.Null(AutomationProperties.GetHelpText(input));
            Assert.Equal(0, picker.Calls);
        }
        finally { form.Dispose(); window.Close(); await form.PendingDisposal; }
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
