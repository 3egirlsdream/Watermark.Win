using SkiaSharp;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeInstanceDesignerTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(),"watermark-instance-designer-"+Guid.NewGuid().ToString("N"));
    [Fact]
    public async Task IsolatedPreview_BindsTheCurrentPhotoAndCrop_AndCommitReusesTheExactArtifactWithoutPublishingDrafts()
    {
        await using var host = await HostAsync();
        await host.Controller.BeginCropEditAsync(); await host.Controller.UpdateCropDraftAsync(new() { VisibleWidth=.5,VisibleHeight=1,AspectPreset=WMCropAspectPreset.Free,QuarterTurns=1 }); await host.Controller.CommitCropDraftAsync();
        var document=Template(); document.Path=Photo("fallback.png",SKColors.Blue);
        WMLayoutMigration.UpgradeToV3InMemory(document);
        await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(document),WMApplyScope.Current);
        var original = host.Controller.State; var before=host.Metrics.Snapshot(); var oldUrl=original.PreviewUrl;
        await using var instance=host.Controller.BeginTemplateInstanceDesign(); var editor=WMTemplateEditorState.Create(document);
        var initial=await instance.RenderAsync(editor.Draft,WMTemplateChangeSet.Initial()); Assert.NotNull(initial); Assert.True(initial.Artifact.CacheHit); Assert.Same(original,host.Controller.State);
        Assert.Equal(Read(host),File.ReadAllBytes(initial.Artifact.FilePath)); AssertStages(before,host.Metrics.Snapshot(),0);
        using(var bitmap=SKBitmap.Decode(initial.Artifact.FilePath)) { Assert.Equal(SKColors.Red,bitmap.GetPixel(bitmap.Width/2,bitmap.Height/2)); Assert.Equal(initial.Artifact.TemplateLayout!.CanvasWidth,bitmap.Width); Assert.NotEqual(1,bitmap.Width/(double)bitmap.Height); }
        var tasks=new List<Task<WMTemplateInstanceDesignerPreview?>>(); editor.DetailedChanged+=change=> { if(!change.IsSelectionOnly && change.Phase!=WMTemplateChangePhase.Begin)tasks.Add(instance.RenderAsync(editor.Draft,change)); };
        editor.BeginTransaction("连续边距"); for(var index=1;index<=40;index++)editor.Mutate("边距",()=>editor.Draft.BorderThickness.Bottom=index); editor.CommitTransaction();
        await Task.WhenAll(tasks); var latest=instance.Current!; Assert.Equal(instance.LatestVersion,latest.Version); AssertStages(before,host.Metrics.Snapshot(),1); Assert.Same(original,host.Controller.State); Assert.Equal(oldUrl,host.Controller.State.PreviewUrl);
        var pixels=File.ReadAllBytes(latest.Artifact.FilePath); var settled=host.Metrics.Snapshot(); await instance.CommitAsync(editor.Draft);
        Assert.False(host.Controller.State.HasTransientEdits); Assert.Equal(original.History.Count+1,host.Controller.State.History.Count); Assert.Equal(pixels,Read(host)); AssertStages(settled,host.Metrics.Snapshot(),0);
    }
    [Theory]
    [InlineData("reopen")]
    [InlineData("media")]
    [InlineData("revision")]
    [InlineData("scope")]
    [InlineData("different-template")]
    [InlineData("replacement-draft")]
    [InlineData("discard")]
    public async Task OwnerChange_RejectsOldRenderingAndCommitWithoutWritingTheReplacement(string change)
    {
        await using var host=await HostAsync(); var doc=Template(); await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(doc),WMApplyScope.Current);
        await using var instance=host.Controller.BeginTemplateInstanceDesign(); Assert.NotNull(await instance.RenderAsync(doc,WMTemplateChangeSet.Initial()));
        if(change=="reopen")await host.OpenAsync(host.Controller.State.SessionId!);
        else if(change=="media")await host.Controller.SelectMediaAsync(host.Controller.State.Media.First(media=>media.Id!=host.Controller.State.CurrentMediaId).Id);
        else if(change=="revision")await host.Controller.CommitTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(doc),WMApplyScope.Current);
        else if (change == "different-template")
            await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(Template()), WMApplyScope.Current);
        else if (change == "replacement-draft")
        {
            var replacement = Global.ReadConfig(Global.CanvasSerialize(doc));
            replacement.BorderThickness.Bottom = 19;
            await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(replacement), WMApplyScope.Current);
        }
        else if (change == "discard") await host.Controller.DiscardTransientEditsAsync();
        else host.Controller.SetApplyScope(host.Controller.State.ApplyScope == WMApplyScope.Selected ? WMApplyScope.Current : WMApplyScope.Selected);
        var state=host.Controller.State; var metrics=host.Metrics.Snapshot(); Assert.False(instance.IsCurrent); Assert.Null(await instance.RenderAsync(doc,WMTemplateChangeSet.Initial()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>instance.CommitAsync(doc)); Assert.Same(state,host.Controller.State); AssertStages(metrics,host.Metrics.Snapshot(),0);
    }
    [Fact]
    public async Task CancelingDesigner_DoesNotChangeTheWorkspaceOrPublishedUrls()
    {
        await using var host=await HostAsync(); var doc=Template(); await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(doc),WMApplyScope.Current);
        var state=host.Controller.State; var urls=host.Surfaces.Count; var metrics=host.Metrics.Snapshot(); var instance=host.Controller.BeginTemplateInstanceDesign();
        Assert.NotNull(await instance.RenderAsync(doc,WMTemplateChangeSet.Initial())); doc.BorderThickness.Bottom=12; var pending=instance.RenderAsync(doc,new(1,WMTemplateChangePhase.Update,WMTemplateChangeKind.Canvas,[],"边距")); await instance.DisposeAsync();
        Assert.Null(await pending); Assert.Same(state,host.Controller.State); Assert.Equal(urls,host.Surfaces.Count); AssertStages(metrics,host.Metrics.Snapshot(),0);
    }
    [Fact]
    public async Task InstancePreview_RetainsCommittedColorAndRealPhotoExifInsteadOfTemplateSamples()
    {
        await using var host=await HostAsync(); var id=host.Controller.State.SessionId!;
        await host.Controller.CloseAsync(); var loaded=(await host.Sessions.OpenAsync(id)).Session!;
        WMImageArtifact WithExif(WMImageArtifact artifact)=>artifact with { Exif=new Dictionary<string,string>(artifact.Exif) { ["Make"]="ACTUAL-CAMERA" } };
        await host.Sessions.SaveAsync(loaded with { Revision=loaded.Revision+1,
            Media=loaded.Media.Select(media=>media with { Artifact=WithExif(media.Artifact) }).ToArray(),
            MediaCatalog=loaded.MediaCatalog.Select(media=>media with { Artifact=WithExif(media.Artifact) }).ToArray(),
            Artifacts=loaded.Artifacts.Select(WithExif).ToArray()
        }); Assert.True(await host.OpenAsync(id));
        Assert.Equal("ACTUAL-CAMERA",host.Controller.State.CurrentMedia!.Artifact.Exif["Make"]);
        Assert.True(host.ColorEngine.Capability.IsAvailable,host.ColorEngine.Capability.ToString());
        await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade);
        var recipe=new WMColorRecipe { Name="保留实例调色" }; recipe.Grade.Exposure=-1; recipe.UserAdjustments=WMColorRecipeSnapshot.Copy(recipe.Grade);
        await host.Controller.UpdateColorDraftAsync(recipe); await host.Controller.CommitColorDraftAsync(WMApplyScope.Current); await host.Controller.SetModeAsync(WMWorkspaceMode.Template);
        var document=Template(); document.Path=Photo("wrong-blue.png",SKColors.Blue); document.Exif=new() { [document.ID]=new() { ["Make"]="WRONG-SAMPLE" } };
        document.Children.Add(new WMText { ID="EXIF",FontFamily="Arial",FontSize=6,Exifs=[new(){ Key="Make" }],Style=new(){Position=WMPosition.Absolute,Left=WMStyleLength.Percent(3),Bottom=WMStyleLength.Percent(3)} });
        await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(document),WMApplyScope.Current); var expected=Read(host); var before=host.Metrics.Snapshot(); var state=host.Controller.State;
        await using var session=host.Controller.BeginTemplateInstanceDesign(); var initial=await session.RenderAsync(document,WMTemplateChangeSet.Initial()); Assert.NotNull(initial);
        Assert.Equal(expected,File.ReadAllBytes(initial.Artifact.FilePath)); AssertStages(before,host.Metrics.Snapshot(),0); Assert.Same(state,host.Controller.State);
        using var bitmap=SKBitmap.Decode(initial.Artifact.FilePath); var pixel=bitmap.GetPixel(bitmap.Width/2,bitmap.Height/2); Assert.InRange(pixel.Red,1,254); Assert.Equal(0,pixel.Blue);
        document.Children.OfType<WMText>().Single().FontColor="#00FF00FF";
        var changed=await session.RenderAsync(document,WMTemplateChangeSet.Initial()); Assert.NotNull(changed); Assert.NotEqual(expected,File.ReadAllBytes(changed.Artifact.FilePath));
        AssertStages(before,host.Metrics.Snapshot(),1); var rendered=host.Metrics.Snapshot(); await session.CommitAsync(document); AssertStages(rendered,host.Metrics.Snapshot(),0);
        Assert.Equal(File.ReadAllBytes(changed.Artifact.FilePath),Read(host));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueuedCommit_IsCanceledBeforeTheDurableQueueBecomesAvailable(bool replaceDraft)
    {
        await using var host=await HostAsync(); var document=Template(); await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(document),WMApplyScope.Current);
        await using var instance=host.Controller.BeginTemplateInstanceDesign(); Assert.NotNull(await instance.RenderAsync(document,WMTemplateChangeSet.Initial()));
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var source=new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var path=Photo("queued.png",SKColors.Blue);
        var importing=host.Controller.ImportMediaAsync([new WMPhotoImportSource("queued.png",_=>{entered.TrySetResult();return source.Task;})]); await entered.Task;
        var history=host.Controller.State.History.Count; var committing=instance.CommitAsync(document);
        try
        {
            await Task.Delay(30); Assert.False(committing.IsCompleted);
            if (replaceDraft)
            {
                var newer = Global.ReadConfig(Global.CanvasSerialize(document));
                newer.BorderThickness.Bottom = 31;
                await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(newer), host.Controller.State.ApplyScope);
            }
            else host.Controller.SetApplyScope(host.Controller.State.ApplyScope==WMApplyScope.Current?WMApplyScope.Selected:WMApplyScope.Current);
            var state = host.Controller.State;
            var metrics = host.Metrics.Snapshot();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>committing.WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.Same(state, host.Controller.State);
            AssertStages(metrics, host.Metrics.Snapshot(), 0);
            Assert.Equal(history,host.Controller.State.History.Count);
        }
        finally {source.TrySetResult(File.OpenRead(path));await importing;}
    }

    [Fact]
    public async Task CanceledLatestPreviewCannotCommitThePreviouslyDisplayedVersion()
    {
        await using var host=await HostAsync();var document=Template();await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(document),WMApplyScope.Current);
        await using var instance=host.Controller.BeginTemplateInstanceDesign();Assert.NotNull(await instance.RenderAsync(document,WMTemplateChangeSet.Initial()));
        var state=host.Controller.State;document.BorderThickness.Bottom=14;using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        Assert.Null(await instance.RenderAsync(document,WMTemplateChangeSet.Initial(),cancellation.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>instance.CommitAsync(document));Assert.Same(state,host.Controller.State);
    }

    [Fact]
    public async Task ChangedDraftMustRenderBeforeApplyingTheSameVersion()
    {
        await using var host = await HostAsync();
        var document = Template();
        await host.Controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(document), WMApplyScope.Current);
        await using var instance = host.Controller.BeginTemplateInstanceDesign();
        Assert.NotNull(await instance.RenderAsync(document, WMTemplateChangeSet.Initial()));
        var original = host.Controller.State;
        var counters = host.Metrics.Snapshot();
        document.BorderThickness.Bottom = 27;

        await Assert.ThrowsAsync<InvalidOperationException>(() => instance.CommitAsync(document));
        Assert.Same(original, host.Controller.State);
        AssertStages(counters, host.Metrics.Snapshot(), 0);

        var latest = await instance.RenderAsync(document, WMTemplateChangeSet.Initial());
        Assert.NotNull(latest);
        var rendered = host.Metrics.Snapshot();
        await instance.CommitAsync(document);
        Assert.Equal(original.History.Count + 1, host.Controller.State.History.Count);
        Assert.Equal(File.ReadAllBytes(latest.Artifact.FilePath), Read(host));
        AssertStages(rendered, host.Metrics.Snapshot(), 0);
    }

    private async Task<WMNativeWorkspaceHost> HostAsync()
    {
        var host=new WMNativeWorkspaceHost(Path.Combine(root,"sessions")); await host.CreateAsync(); var first=Photo("red.png",SKColors.Red);var second=Photo("green.png",SKColors.Green);
        var sources = new[] { first, second }.Select(path => (IWMPhotoImportSource)new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path)))).ToArray();
        await host.Controller.ImportMediaAsync(sources); await host.Controller.SelectMediaAsync(host.Controller.State.Media[0].Id); return host;
    }
    private string Photo(string name,SKColor color){Directory.CreateDirectory(root);var path=Path.Combine(root,name);using var bitmap=new SKBitmap(480,320);bitmap.Erase(color);using var data=bitmap.Encode(SKEncodedImageFormat.Png,100);File.WriteAllBytes(path,data.ToArray());return path;}
    private static WMCanvas Template(){var canvas=new WMCanvas{Name="实际照片实例",LayoutSchemaVersion=2,CanvasSizing=new(){Mode=WMCanvasSizingMode.FollowPrimary},ImageProperties=new(){Show=true},BackgroundColor="#FFFFFFFF"};WMPosterAssetSlots.EnsurePrimary(canvas);return canvas;}
    private static byte[] Read(WMNativeWorkspaceHost host){using var stream=host.Surfaces.OpenRead(host.Controller.State.PreviewUrl!);using var memory=new MemoryStream();stream!.CopyTo(memory);return memory.ToArray();}
    private static void AssertStages(WMWorkspaceMetricSnapshot before,WMWorkspaceMetricSnapshot after,int delta){foreach(var stage in new[]{WMWorkspaceMetricStage.Decode,WMWorkspaceMetricStage.Replay,WMWorkspaceMetricStage.Encode})Assert.Equal(delta,after.Calls.GetValueOrDefault(stage)-before.Calls.GetValueOrDefault(stage));}
    public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
}
