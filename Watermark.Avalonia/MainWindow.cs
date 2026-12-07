using Avalonia.Controls;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

/// <summary>Standalone host for the same content used by the desktop workspace.</summary>
public sealed class MainWindow : DesktopChromeWindow
{
    private readonly TaskCompletionSource closedCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool closeApproved;
    public DesktopTemplateDesigner Designer { get; }
    public event Action<string>? TemplateSaved { add => Designer.TemplateSaved += value; remove => Designer.TemplateSaved -= value; }

    public MainWindow(WMCanvas? document = null, string? configPath = null, string? defaultTemplatesRoot = null,
        Func<WMCanvas, Task>? applyInstance = null, IWMResourceLibraryService? resources = null,
        NativeTemplateInstancePresenter? instancePreview = null, Func<WMCanvas, string, Task>? saveTemplate = null,
        IWMPosterAssetLibrary? posterAssets = null, Func<string, Stream?>? openAssetPreview = null,
        IWMTemplateRenderer? exportRenderer = null)
    {
        Title = OperatingSystem.IsWindows() ? "Litograph / 模板编辑器" : "轻影 / 模板编辑器";
        Width = 1360; Height = 860; MinWidth = 1000; MinHeight = 640;
        ClosingBehavior = WindowClosingBehavior.OwnerWindowOnly;
        Designer = new(document, configPath, defaultTemplatesRoot, applyInstance, resources, instancePreview, saveTemplate, posterAssets, openAssetPreview, exportRenderer: exportRenderer);
        Content = Designer;
        KeyDown += (_, args) => { if (ReferenceEquals(args.Source, this)) Designer.HandleHostShortcut(args); };
        Designer.Closed += () => { closeApproved = true; Dispatcher.UIThread.Post(Close); };
        Closing += async (_, args) => { if (closeApproved) return; args.Cancel = true; await Designer.RequestCloseAsync(); };
        Closed += (_, _) => closedCompletion.TrySetResult();
    }

    public async Task<bool> RequestCloseAsync(bool waitForSave = false)
    {
        if (!await Designer.RequestCloseAsync(waitForSave)) return false;
        await closedCompletion.Task; return true;
    }
}
