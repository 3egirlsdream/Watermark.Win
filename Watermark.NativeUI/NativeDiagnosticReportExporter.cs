using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed class NativeDiagnosticReportExporter(Func<TopLevel> currentOwner) : IWMDiagnosticReportExporter
{
    public NativeDiagnosticReportExporter(TopLevel owner) : this(() => owner) { }
    public async Task<WMDiagnosticExportResult> ExportAsync(string reportPath, string suggestedFileName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var file = await Dispatcher.UIThread.InvokeAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return currentOwner().StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出诊断日志", SuggestedFileName = suggestedFileName, DefaultExtension = "json",
                FileTypeChoices = [new FilePickerFileType("诊断日志 JSON") { Patterns = ["*.json"] }], ShowOverwritePrompt = true
            });
        });
        if (file is null) throw new OperationCanceledException("已取消导出。", cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (file.TryGetLocalPath() is { } destination)
            await CopyLocalReportAsync(reportPath, destination, cancellationToken);
        else
        {
            await using var input = File.OpenRead(reportPath);
            await using var output = await file.OpenWriteAsync();
            output.SetLength(0); await input.CopyToAsync(output, cancellationToken); await output.FlushAsync(cancellationToken);
        }
        return new(true, file.Path.ToString());
    }

    /// <summary>Publish the selected local report only after its complete copy is ready.</summary>
    public static async Task CopyLocalReportAsync(string source, string destination, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var target = Path.GetFullPath(destination);
        if (string.Equals(Path.GetFullPath(source), target, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return;
        var temporary = target + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous))
            { await input.CopyToAsync(output, token); await output.FlushAsync(token); }
            token.ThrowIfCancellationRequested(); File.Move(temporary, target, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
