using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Standalone MacExplorer/FKFinder DialogWindow host for creating a new template.</summary>
public sealed class NewTemplateWindow : DesktopDialogWindow, IAsyncDisposable
{
    public NewTemplateForm Form { get; }

    public NewTemplateWindow(WMNativeTemplateLibraryHost library, IWMPhotoPicker? picker = null)
    {
        Title = "新建模板";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ShowInTaskbar = false;
        Form = new NewTemplateForm(library, picker ?? NativePhotoPicker.ForWindow(this));
        Content = Form;
        Form.Created += id => Close(id);
        Form.Canceled += () => Close();
        Closing += (_, _) => Form.Dispose();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (!Form.TryHandleBack()) Form.RequestCancel();
                e.Handled = true;
            }
        };
    }

    public async ValueTask DisposeAsync()
    {
        Form.Dispose();
        await Form.PendingDisposal;
    }
}
