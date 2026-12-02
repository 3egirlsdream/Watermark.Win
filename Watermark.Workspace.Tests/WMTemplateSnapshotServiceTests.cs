using System.Text.Json;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMTemplateSnapshotServiceTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-primary-snapshot-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Selection_CopiesPrimaryAndSharedLayerOnceAndRetainsPortableResourceReference()
    {
        var source = Source();
        var canvas = new WMCanvas { ID = Guid.NewGuid().ToString("N"), Path = source, LayoutSchemaVersion = 2 };
        WMPosterAssetSlots.EnsurePrimary(canvas);
        canvas.Children.Add(new WMLogo { Path = source, Style = new WMStyle { Position = WMPosition.Absolute } });
        var selection = await new WMTemplateSnapshotService().CreateSelectionAsync(Session(), canvas.ID, canvas);

        Assert.StartsWith("snapshots/templates/", selection.DefaultPrimaryResource);
        Assert.DoesNotContain('\\', selection.DefaultPrimaryResource!);
        Assert.False(Path.IsPathRooted(selection.DefaultPrimaryResource));
        var primary = Path.GetFullPath(Path.Combine(root, selection.DefaultPrimaryResource!));
        var cloned = Global.ReadConfig(selection.CanvasJson!);
        Assert.Equal(primary, Assert.Single(Global.EnumerateControls(cloned).OfType<WMLogo>()).Path);
        Assert.Single(Directory.EnumerateFiles(Path.GetDirectoryName(primary)!));
        Assert.Equal(source, canvas.Path);
        Assert.DoesNotContain(source, selection.CanvasJson!);
        Assert.DoesNotContain(source, JsonSerializer.Serialize(selection));
        File.Delete(source);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(primary));
    }

    [Fact]
    public async Task ExplicitClear_DoesNotReintroduceAnAvailableDefaultOrCreateResourceFiles()
    {
        var canvas = new WMCanvas { ID = Guid.NewGuid().ToString("N"), Path = Source() };
        WMPosterAssetSlots.EnsurePrimary(canvas);
        var selection = await new WMTemplateSnapshotService().CreateSelectionAsync(Session(), canvas.ID, canvas, defaultPrimaryPath: "");
        Assert.Equal("", selection.DefaultPrimaryResource);
        Assert.False(Directory.Exists(Path.Combine(root, "snapshots")));
        Assert.Equal(canvas.Path, Source());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrCancelledPrimaryCapture_LeavesNoPartialSnapshot(bool cancelled)
    {
        var canvas = new WMCanvas { ID = Guid.NewGuid().ToString("N"), Path = Path.Combine(root, "missing.png") };
        WMPosterAssetSlots.EnsurePrimary(canvas);
        using var cancellation = new CancellationTokenSource();
        if (cancelled) cancellation.Cancel();
        var command = () => new WMTemplateSnapshotService().CreateSelectionAsync(Session(), canvas.ID, canvas, cancellation.Token);
        if (cancelled) await Assert.ThrowsAnyAsync<OperationCanceledException>(command);
        else await Assert.ThrowsAsync<FileNotFoundException>(command);
        Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateDirectories(root, "resources", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task DerivedMediaPreview_ResolvesTheSessionRootInsteadOfAnArtifactSubdirectory()
    {
        var sessionId = Guid.NewGuid().ToString("N");
        var sessionDirectory = Path.Combine(root, sessionId);
        var session = Session() with { Id = sessionId, Media = [new WMWorkspaceMedia
        { Id = "poster", DisplayName = "poster", OriginalReference = "poster", Artifact = new WMImageArtifact
        { Id = "artifact", FilePath = Path.Combine(sessionDirectory, "artifacts", "poster", "derived.png") } }] };
        var canvas = new WMCanvas { ID = Guid.NewGuid().ToString("N"), Path = Source() };
        WMPosterAssetSlots.EnsurePrimary(canvas);
        var selection = await new WMTemplateSnapshotService().CreateSelectionAsync(session, canvas.ID, canvas);
        Assert.True(File.Exists(Path.Combine(sessionDirectory, selection.DefaultPrimaryResource!)));
        Assert.False(Directory.Exists(Path.Combine(sessionDirectory, "artifacts", "snapshots")));
    }

    private string Source()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "default.png");
        if (!File.Exists(path)) File.WriteAllBytes(path, [1, 2, 3, 4]);
        return path;
    }

    private WMWorkspaceSession Session()
    {
        Directory.CreateDirectory(Path.Combine(root, "sources"));
        return new WMWorkspaceSession { Id = "session", Media = [new WMWorkspaceMedia
        { Id = "photo", DisplayName = "photo", OriginalReference = "photo", Artifact = new WMImageArtifact
        { Id = "artifact", FilePath = Path.Combine(root, "sources", "photo.png") } }] };
    }

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
