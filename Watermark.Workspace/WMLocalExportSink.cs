#nullable enable

using System.ComponentModel;
using System.Runtime.InteropServices;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>Desktop fallback used by Mac Catalyst and Windows hosts.</summary>
public sealed partial class WMLocalExportSink : IWMExportSink
{
    private const uint RenameExclusive = 0x00000004;
    private const int DestinationExists = 17;
    private const int RenameFlagUnsupported = 45;
    private static readonly object PublicationGate = new();

    public Task<string> SaveAsync(
        string renderedPath,
        string suggestedFileName,
        WMExportFormat format,
        WMExportDestinationKind destination,
        CancellationToken cancellationToken = default) =>
        SaveAsync(
            renderedPath,
            suggestedFileName,
            format,
            destination,
            destinationDirectory: null,
            cancellationToken: cancellationToken);

    public async Task<string> SaveAsync(
        string renderedPath,
        string suggestedFileName,
        WMExportFormat format,
        WMExportDestinationKind destination,
        string? destinationDirectory,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(renderedPath)) throw new FileNotFoundException("导出产物不存在。", renderedPath);
        var directory = ResolveDirectory(destination, destinationDirectory);
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".wm-export-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var source = new FileStream(renderedPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                1024 * 1024, FileOptions.Asynchronous))
            {
                await source.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            foreach (var target in CandidatePaths(directory, suggestedFileName))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsOccupied(target) && TryPublish(temporary, target)) return target;
            }
            throw new IOException("无法为导出文件生成唯一名称。");
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static bool TryPublish(string temporary, string target)
    {
        if (OperatingSystem.IsMacOS())
        {
            // An exclusive rename checks the destination and publishes the complete file in one operation.
            if (RenameMac(temporary, Path.GetFullPath(target), RenameExclusive) == 0) return true;
            var error = Marshal.GetLastPInvokeError();
            if (error == DestinationExists || IsOccupied(target)) return false;
            if (error != RenameFlagUnsupported)
                throw new IOException("无法写入导出文件。", new Win32Exception(error));
        }

        // Keep concurrent exports in this process safe on volumes without exclusive rename.
        lock (PublicationGate)
        {
            if (IsOccupied(target)) return false;
            try
            {
                File.Move(temporary, target, overwrite: false);
                return true;
            }
            catch (Exception error) when ((error is IOException or UnauthorizedAccessException) && IsOccupied(target))
            {
                return false;
            }
        }
    }

    [LibraryImport("libSystem.B.dylib", EntryPoint = "renamex_np", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int RenameMac(string source, string destination, uint flags);

    private static string ResolveDirectory(
        WMExportDestinationKind destination,
        string? destinationDirectory)
    {
        if (destination == WMExportDestinationKind.SystemPicker)
        {
            if (string.IsNullOrWhiteSpace(destinationDirectory))
                throw new InvalidOperationException("请先选择导出目录。");
            return Path.GetFullPath(destinationDirectory);
        }

        return string.IsNullOrWhiteSpace(Global.OutPutPath)
            ? Path.Combine(Global.AppPath.BasePath, "Output")
            : Global.OutPutPath;
    }

    public static string UniquePath(string directory, string suggestedFileName)
    {
        foreach (var target in CandidatePaths(directory, suggestedFileName))
            if (!IsOccupied(target)) return target;
        throw new IOException("无法为导出文件生成唯一名称。");
    }

    private static IEnumerable<string> CandidatePaths(string directory, string suggestedFileName)
    {
        var safeName = Path.GetFileName(suggestedFileName);
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "Litograph.jpg";
        yield return Path.Combine(directory, safeName);
        var stem = Path.GetFileNameWithoutExtension(safeName);
        var extension = Path.GetExtension(safeName);
        for (var suffix = 1; suffix < 10_000; suffix++)
            yield return Path.Combine(directory, $"{stem} ({suffix}){extension}");
    }

    private static bool IsOccupied(string path) => Path.Exists(path);
}
