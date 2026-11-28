using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMLocalExportSinkTests
{
    [Fact]
    public async Task NameConflictsWithFilesAndDirectoriesKeepTheirContentsAcrossConcurrentSaves()
    {
        var root = Path.Combine(Path.GetTempPath(), $"watermark-export-conflicts-{Guid.NewGuid():N}");
        var renderedPath = Path.Combine(root, "rendered.jpg");
        var selected = Path.Combine(root, "selected");
        var sameName = Path.Combine(selected, "export.jpg");
        var firstSuffix = Path.Combine(selected, "export (1).jpg");
        var existingFile = Path.Combine(selected, "export (2).jpg");
        try
        {
            Directory.CreateDirectory(sameName);
            Directory.CreateDirectory(firstSuffix);
            await File.WriteAllBytesAsync(renderedPath, [1, 2, 3]);
            await File.WriteAllBytesAsync(existingFile, [4, 5, 6]);
            await File.WriteAllTextAsync(Path.Combine(sameName, "keep.txt"), "keep");
            var sink = new WMLocalExportSink();

            var paths = await Task.WhenAll(
                sink.SaveAsync(renderedPath, "export.jpg", WMExportFormat.Jpeg8, WMExportDestinationKind.SystemPicker, selected),
                sink.SaveAsync(renderedPath, "export.jpg", WMExportFormat.Jpeg8, WMExportDestinationKind.SystemPicker, selected));

            Assert.Equal(new[] { "export (3).jpg", "export (4).jpg" }, paths.Select(Path.GetFileName).Order());
            Assert.Equal(new byte[] { 4, 5, 6 }, await File.ReadAllBytesAsync(existingFile));
            Assert.Equal("keep", await File.ReadAllTextAsync(Path.Combine(sameName, "keep.txt")));
            Assert.True(Directory.Exists(firstSuffix));
            Assert.Empty(Directory.GetFiles(selected, ".wm-export-*.tmp"));
            foreach (var path in paths) Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(path));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task SystemPickerDestination_SavesIntoExplicitlySelectedDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), $"watermark-export-location-{Guid.NewGuid():N}");
        var renderedPath = Path.Combine(root, "rendered", "preview.jpg");
        var selectedDirectory = Path.Combine(root, "selected");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(renderedPath)!);
            await File.WriteAllBytesAsync(renderedPath, [1, 2, 3]);

            var sink = new WMLocalExportSink();
            var savedPath = await sink.SaveAsync(
                renderedPath,
                "export.jpg",
                WMExportFormat.Jpeg8,
                WMExportDestinationKind.SystemPicker,
                selectedDirectory);

            Assert.Equal(Path.GetFullPath(selectedDirectory), Path.GetDirectoryName(savedPath));
            Assert.True(File.Exists(savedPath));
            Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(savedPath));
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public async Task SystemPickerDestination_RejectsMissingDirectoryInsteadOfUsingDefault()
    {
        var renderedPath = Path.Combine(Path.GetTempPath(), $"watermark-export-render-{Guid.NewGuid():N}.jpg");
        try
        {
            await File.WriteAllBytesAsync(renderedPath, [1]);
            var sink = new WMLocalExportSink();

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => sink.SaveAsync(
                renderedPath,
                "export.jpg",
                WMExportFormat.Jpeg8,
                WMExportDestinationKind.SystemPicker,
                destinationDirectory: null));

            Assert.Contains("选择导出目录", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            try { if (File.Exists(renderedPath)) File.Delete(renderedPath); } catch { }
        }
    }
}
