using Avalonia.Controls;
using Avalonia.Input;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

/// <summary>Standalone MacExplorer/FKFinder DialogWindow host for template upload.</summary>
public sealed class TemplateUploadWindow : DesktopDialogWindow
{
    public event Action<string, bool>? Notice;

    public TemplateUploadWindow(IWMTemplateMarketplaceService marketplace, WMTemplateList template)
    {
        var form = new DesktopTemplateUploadForm(marketplace, template);
        var toast = new NativeToast();
        Title = "上传模板";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        MinWidth = 340;
        MaxHeight = 640;
        ShowInTaskbar = false;
        Content = new Grid { Children = { DesktopTemplateUploadForm.Scrollable(form), toast } };
        form.Notice += (message, error) =>
        {
            if (Notice is { } notice) notice(message, error);
            else toast.Show(message, error);
        };
        form.Finished += result => Close(result);
        Closing += (_, args) => args.Cancel = form.IsBusy;
        Closed += (_, _) => { form.Dispose(); toast.Dispose(); };
        KeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape || args.Handled) return;
            args.Handled = true;
            form.RequestClose();
        };
    }
}
