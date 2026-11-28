using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMResourceImportCancellationTests
{
    [Fact]
    public async Task CancellationAtEndOfSource_DoesNotPublishOverAnExistingFontAndRemovesTemporaryFile()
    {
        var directory=Path.Combine(Path.GetTempPath(),"wm-resource-cancel-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try
        {
            var target=Path.Combine(directory,"font.ttf");await File.WriteAllTextAsync(target,"existing font");using var cancellation=new CancellationTokenSource();await using var source=new CancelAtEnd(cancellation);var service=new WMResourceLibraryService(new APIHelper(),new WMAppPath{FontFolder=directory+Path.DirectorySeparatorChar});
            var result=await service.ImportAsync(WMResourceKind.Font,"font.ttf",source,cancellation.Token);Assert.False(result.Succeeded);Assert.True(cancellation.IsCancellationRequested);Assert.Equal("existing font",await File.ReadAllTextAsync(target));Assert.Equal(target,Assert.Single(Directory.GetFiles(directory)));
        }
        finally{Directory.Delete(directory,true);}
    }
    private sealed class CancelAtEnd(CancellationTokenSource cancellation):Stream
    {
        private readonly MemoryStream source=new([1,2,3]);
        public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>throw new NotSupportedException();public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default){var read=await source.ReadAsync(buffer,token);if(read==0)cancellation.Cancel();return read;}
        public override Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token)=>ReadAsync(buffer.AsMemory(offset,count),token).AsTask();
        public override int Read(byte[] buffer,int offset,int count){var read=source.Read(buffer,offset,count);if(read==0)cancellation.Cancel();return read;}
        public override void Flush()=>throw new NotSupportedException();public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        protected override void Dispose(bool disposing){if(disposing)source.Dispose();base.Dispose(disposing);}
    }
}
