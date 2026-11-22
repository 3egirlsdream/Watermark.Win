using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using System.Security.Cryptography;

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
            if (files.FirstOrDefault() is not { } file) return null;
            await using var stream = await file.OpenReadAsync();
            return await ImportFontAsync(resources, file.Name, stream);
        }

        using var library = new ResourceLibraryControls(resources, (_, _) => Task.FromResult(false), selectionMode: true);
        using var toast = new NativeToast();
        var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var fileButton = new Button { Content = "从文件选择", Margin = new global::Avalonia.Thickness(24, 12),
            HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Right };
        global::Avalonia.Automation.AutomationProperties.SetName(fileButton, "从文件选择");
        panel.Children.Add(fileButton); Grid.SetRow(library, 1); panel.Children.Add(library); Grid.SetRowSpan(toast, 2); panel.Children.Add(toast);
        var dialog = new Window { Title = "选择图片资源", Width = 760, Height = 620, MinWidth = 420, MinHeight = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel, ShowInTaskbar = false };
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
        library.Dispose(); await loading;
        return selected;
    }

    private static async Task<string?> PickPhotoAsync(Window owner)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        { Title = "选择图片", FileTypeFilter = [FilePickerFileTypes.ImageAll] });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public static async Task<string> ImportFontAsync(IWMResourceLibraryService resources, string fileName, Stream content, string? fontDirectory = null)
    {
        var name = Path.GetFileName(fileName);
        if (Path.GetExtension(name).ToLowerInvariant() is not ".ttf" and not ".otf") throw new IOException("字体仅支持 TTF 和 OTF。");
        using var bytes = new MemoryStream();
        var buffer = new byte[81920]; int length;
        while ((length = await content.ReadAsync(buffer)) > 0)
        {
            if (bytes.Length + length > 32 * 1024 * 1024) throw new IOException("资源文件不能超过 32 MB。");
            await bytes.WriteAsync(buffer.AsMemory(0, length));
        }
        var directory = fontDirectory ?? Global.AppPath.FontFolder;
        var hash = SHA256.HashData(bytes.GetBuffer().AsSpan(0, (int)bytes.Length));
        async Task<bool> SameFile(string candidate)
        {
            var path = Path.Combine(directory, candidate); if (!File.Exists(path)) return false;
            await using var existing = File.OpenRead(path);
            var existingHash = await SHA256.HashDataAsync(existing); return hash.SequenceEqual(existingHash);
        }
        if (await SameFile(name)) return name;
        if (File.Exists(Path.Combine(directory, name)))
        {
            // Keep existing templates and cached typefaces attached to their original bytes.
            var stem = Path.GetFileNameWithoutExtension(name);
            name = stem[..Math.Min(80, stem.Length)] + "-" + Convert.ToHexString(hash).ToLowerInvariant() + Path.GetExtension(name);
            if (await SameFile(name)) return name;
        }
        bytes.Position = 0;
        var result = await resources.ImportAsync(WMResourceKind.Font, name, bytes);
        if (!result.Succeeded) throw new IOException(result.Message);
        return name;
    }
}
