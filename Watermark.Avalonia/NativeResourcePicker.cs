using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

/// <summary>Both designer hosts use the same existing resource service and native selector.</summary>
public static class NativeResourcePicker
{
    public static async Task<string?> PickAsync(Window owner, InspectorResourceKind kind, IWMResourceLibraryService resources)
    {
        if (kind == InspectorResourceKind.Photo) return await PickPhotoAsync(owner);
        if (kind == InspectorResourceKind.Font)
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "导入字体",
                FileTypeFilter = [new FilePickerFileType("TTF / OTF") { Patterns = ["*.ttf", "*.otf"] }] });
            using var file = files.FirstOrDefault();
            if (file is null) return null;
            await using var stream = await file.OpenReadAsync();
            return await ImportFontAsync(resources, file.Name, stream);
        }

        using var library = new ResourceLibraryControls(resources, (_, _) => Task.FromResult(false), selectionMode: true);
        using var toast = new NativeToast();
        var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var fileButton = new Button
        {
            Content = "从文件选择",
            Margin = new global::Avalonia.Thickness(16, 10),
            HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Right,
            Classes = { "secondary", "compact" }
        };
        global::Avalonia.Automation.AutomationProperties.SetName(fileButton, "从文件选择");
        panel.Children.Add(fileButton); Grid.SetRow(library, 1); panel.Children.Add(library); Grid.SetRowSpan(toast, 2); panel.Children.Add(toast);
        var dialog = new ResourcePickerWindow(panel);
        library.Notice += toast.Show;
        fileButton.Click += async (_, _) =>
        {
            fileButton.IsEnabled = false;
            try { if (await PickPhotoAsync(dialog) is { } path) dialog.Close(path); }
            catch (Exception ex) { toast.Show(ex.Message, true); }
            finally { fileButton.IsEnabled = true; }
        };
        library.Selected += item =>
        {
            if (item.Kind != WMResourceKind.Logo || !item.Installed || Path.GetFileName(item.Id) != item.Id) return;
            var path = Path.Combine(Global.AppPath.LogoesFolder, item.Id);
            if (!File.Exists(path)) { toast.Show("图片资源已被移除，请刷新资源库。", true); return; }
            dialog.Close(path);
        };
        Task loading = Task.CompletedTask;
        dialog.Opened += async (_, _) => { loading = library.ReloadAsync(); await loading; };
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) { dialog.Close(null); e.Handled = true; } };
        var selected = await dialog.ShowDialog<string?>(owner);
        library.Dispose(); await loading; await library.PendingDisposal;
        return selected;
    }

    private static async Task<string?> PickPhotoAsync(Window owner)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        { Title = "选择图片", FileTypeFilter = [FilePickerFileTypes.ImageAll] });
        using var file = files.FirstOrDefault();
        return file?.TryGetLocalPath();
    }

    public static Task<string> ImportFontAsync(IWMResourceLibraryService resources, string fileName, Stream content, string? fontDirectory = null)
        => NativeFontImport.ImportAsync(resources, fileName, content, fontDirectory);

    private sealed class ResourcePickerWindow : DesktopDialogWindow
    {
        public ResourcePickerWindow(Control content)
        {
            Title = "选择图片资源";
            Width = 760;
            Height = 620;
            MinWidth = 420;
            MinHeight = 420;
            CanResize = true;
            ShowInTaskbar = false;
            Content = content;
        }
    }
}
