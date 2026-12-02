using System.Reflection;
using Avalonia.Platform.Storage;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativePhotoPickerLifetimeTests
{
    [Fact]
    public async Task FileWrappers_AreLazyAndShareOneOwnerForTheSameStorageObject()
    {
        var a=File("a.png");var b=File("b.dng");var sources=NativePhotoPicker.FromFiles([a.File,a.File,b.File]);Assert.Same(sources[0],sources[1]);Assert.Equal(new[]{"a.png","a.png","b.dng"},sources.Select(s=>s.DisplayName));Assert.Equal(0,a.State.Opens+b.State.Opens);
        await using(var selection=new WMNativePhotoSelection(sources)){foreach(var source in selection.Sources)await source.DisposeAsync();}foreach(var source in sources)await source.DisposeAsync();Assert.Equal(1,a.State.Disposals);Assert.Equal(1,b.State.Disposals);
    }
    [Fact]
    public async Task CanceledRead_DoesNotOpenStorageOrReleaseItBeforeItsOwner()
    {
        var file=File("a.png");var source=Assert.Single(NativePhotoPicker.FromFiles([file.File]));using var cancellation=new CancellationTokenSource();cancellation.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>source.OpenReadAsync(cancellation.Token).AsTask());Assert.Equal(0,file.State.Opens);Assert.Equal(0,file.State.Disposals);await source.DisposeAsync();Assert.Equal(1,file.State.Disposals);
    }
    [Fact]
    public async Task PendingOpen_CloseWaitsForTheLateStreamAndNeverReadsIt()
    {
        var file=File("a.png");var response=new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);file.State.Open=()=>response.Task;var source=Assert.Single(NativePhotoPicker.FromFiles([file.File]));var opening=source.OpenReadAsync(default).AsTask();var closing=source.DisposeAsync().AsTask();
        try
        {
            Assert.Same(closing,source.DisposeAsync().AsTask());Assert.False(closing.IsCompleted);Assert.Equal(0,file.State.Disposals);var late=new CountedStream();response.SetResult(late);await Assert.ThrowsAsync<ObjectDisposedException>(()=>opening);await closing;Assert.Equal(1,late.Disposals);Assert.Equal(0,late.Reads);Assert.Equal(1,file.State.Disposals);await Assert.ThrowsAsync<ObjectDisposedException>(()=>source.OpenReadAsync(default).AsTask());Assert.Equal(1,file.State.Opens);
        }
        finally{response.TrySetResult(new CountedStream());try{await opening;}catch{}await source.DisposeAsync();}
    }
    [Fact]
    public async Task OpenCancellation_ReleasesTheLateStreamAndPreservesFileOwnershipUntilDisposal()
    {
        var file=File("a.png");var response=new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);file.State.Open=()=>response.Task;var source=Assert.Single(NativePhotoPicker.FromFiles([file.File]));using var token=new CancellationTokenSource();var opening=source.OpenReadAsync(token.Token).AsTask();token.Cancel();var late=new CountedStream();response.SetResult(late);await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>opening);Assert.Equal(1,late.Disposals);Assert.Equal(0,late.Reads);Assert.Equal(0,file.State.Disposals);await source.DisposeAsync();Assert.Equal(1,file.State.Disposals);
    }
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task ReturnedStream_KeepsFileAliveAndReleasesItEvenIfStreamDisposalFails(bool failure)
    {
        var file=File("a.png");var stream=new CountedStream{DisposeError=failure?new IOException("stream release"):null};file.State.Open=()=>Task.FromResult<Stream>(stream);var source=Assert.Single(NativePhotoPicker.FromFiles([file.File]));var borrowed=await source.OpenReadAsync(default);var closing=source.DisposeAsync().AsTask();Assert.False(closing.IsCompleted);Assert.Equal(0,file.State.Disposals);
        if(failure)await Assert.ThrowsAsync<IOException>(()=>borrowed.DisposeAsync().AsTask());else await borrowed.DisposeAsync();await closing;borrowed.Dispose();await borrowed.DisposeAsync();Assert.Equal(1,stream.Disposals);Assert.Equal(1,file.State.Disposals);Assert.Equal(0,stream.Reads);
    }
    [Fact]
    public async Task PreCanceledPicker_NeverOpensTheSystemDialog()
    {
        var provider=Provider();using var token=new CancellationTokenSource();token.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>NativePhotoPicker.PickAsync(provider.Provider,cancellationToken:token.Token));Assert.Equal(0,provider.State.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WindowsPicker_OffersTheOriginalNormalAndRawGroups(bool multiple)
    {
        var provider = Provider();
        await NativePhotoPicker.PickAsync(provider.Provider, "导入图片", multiple);

        var options = Assert.IsType<FilePickerOpenOptions>(provider.State.Options);
        Assert.Equal(multiple, options.AllowMultiple);
        var filters = Assert.IsAssignableFrom<IReadOnlyList<FilePickerFileType>>(options.FileTypeFilter);
        Assert.Equal(new[] { "照片与 RAW", "普通照片", "RAW 照片" }, filters.Select(filter => filter.Name));
        var normal = new[] { "*.jpg", "*.jpeg", "*.png", "*.heic", "*.heif", "*.tif", "*.tiff", "*.webp" };
        var raw = new[] { "*.dng", "*.cr2", "*.cr3", "*.nef", "*.nrw", "*.arw", "*.sr2", "*.raf", "*.orf", "*.rw2", "*.rwl", "*.pef", "*.3fr", "*.iiq", "*.srw" };
        Assert.Equal(normal, filters[1].Patterns);
        Assert.Equal(raw, filters[2].Patterns);
        Assert.Equal(normal.Concat(raw), filters[0].Patterns);
    }
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task LateCanceledPicker_ReleasesAllDistinctFilesWithoutMetadataOrPhotoReads(bool releaseFailure)
    {
        var response=new TaskCompletionSource<IReadOnlyList<IStorageFile>>(TaskCreationOptions.RunContinuationsAsynchronously);var provider=Provider();provider.State.Pick=_=>response.Task;using var token=new CancellationTokenSource();var picking=NativePhotoPicker.PickAsync(provider.Provider,"替换照片",false,token.Token);token.Cancel();var first=File("a.png");var last=File("b.raw");first.State.NameError=new InvalidDataException("must not read metadata");first.State.DisposeError=releaseFailure?new IOException("file release"):null;response.SetResult([first.File,first.File,last.File]);
        if(releaseFailure){var error=await Assert.ThrowsAsync<AggregateException>(()=>picking);Assert.Contains(error.InnerExceptions,e=>e is OperationCanceledException);Assert.Contains(error.InnerExceptions,e=>e is IOException);}else await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>picking);
        Assert.Equal(1,first.State.Disposals);Assert.Equal(1,last.State.Disposals);Assert.Equal(0,first.State.Opens+last.State.Opens);Assert.Equal(0,first.State.NameReads);Assert.Equal("替换照片",provider.State.Options!.Title);Assert.False(provider.State.Options.AllowMultiple);Assert.Contains("*.cr3",Assert.Single(provider.State.Options.FileTypeFilter!, filter => filter.Name == "照片与 RAW").Patterns!);
    }
    [Theory]
    [InlineData(false)][InlineData(true)]
    public void ConversionFailure_ReleasesEveryFileIncludingUnvisitedItemsAndPreservesTheCause(bool releaseFailure)
    {
        var a=File("a.png");var bad=File("bad.png");var tail=File("tail.png");bad.State.NameError=new InvalidDataException("name unavailable");a.State.DisposeError=releaseFailure?new IOException("release failed"):null;
        if(releaseFailure){var error=Assert.Throws<AggregateException>(()=>NativePhotoPicker.FromFiles([a.File,bad.File,tail.File,a.File]));Assert.IsType<InvalidDataException>(error.InnerExceptions[0]);Assert.Contains(error.InnerExceptions,e=>e is IOException);}else Assert.Throws<InvalidDataException>(()=>NativePhotoPicker.FromFiles([a.File,bad.File,tail.File,a.File]));
        Assert.Equal(new[]{1,1,1},new[]{a.State.Disposals,bad.State.Disposals,tail.State.Disposals});Assert.Equal(0,a.State.Opens+bad.State.Opens+tail.State.Opens);
    }
    internal static (IStorageFile File,StorageFileProxy State) File(string name)
    {var file=DispatchProxy.Create<IStorageFile,StorageFileProxy>();var state=(StorageFileProxy)file;state.Name=name;return(file,state);}
    private static (IStorageProvider Provider,StorageProviderProxy State) Provider()
    {var provider=DispatchProxy.Create<IStorageProvider,StorageProviderProxy>();return(provider,(StorageProviderProxy)provider);}
    public class StorageFileProxy:DispatchProxy
    {
        public string Name="";public int Opens,Disposals,NameReads;public Exception? NameError,DisposeError;public Func<Task<Stream>> Open=()=>Task.FromResult<Stream>(new CountedStream());
        protected override object? Invoke(MethodInfo? method,object?[]? args)
        {
            switch(method?.Name)
            {
                case "get_Name":NameReads++;if(NameError is{} nameFailure)throw nameFailure;return Name;
                case "OpenReadAsync":Opens++;return Open();
                case "Dispose":Disposals++;if(DisposeError is{} disposeFailure)throw disposeFailure;return null;
                default:throw new InvalidOperationException("Unexpected storage call: "+method?.Name);
            }
        }
    }
    public class StorageProviderProxy:DispatchProxy
    {
        public int Calls;public FilePickerOpenOptions? Options;public Func<FilePickerOpenOptions,Task<IReadOnlyList<IStorageFile>>> Pick=_=>Task.FromResult<IReadOnlyList<IStorageFile>>([]);
        protected override object? Invoke(MethodInfo? method,object?[]? args){if(method?.Name!="OpenFilePickerAsync")throw new InvalidOperationException("Unexpected provider call: "+method?.Name);Calls++;Options=(FilePickerOpenOptions)args![0]!;return Pick(Options);}
    }
    internal sealed class CountedStream:MemoryStream
    {
        public int Disposals,Reads;public Exception? DisposeError;
        public override int Read(byte[] buffer,int offset,int count){Reads++;return base.Read(buffer,offset,count);}
        public override int Read(Span<byte> buffer){Reads++;return base.Read(buffer);}
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default){Reads++;return base.ReadAsync(buffer,token);}
        protected override void Dispose(bool disposing){if(disposing){Disposals++;base.Dispose(disposing);if(DisposeError is{} error)throw error;}else base.Dispose(false);}
    }
}
