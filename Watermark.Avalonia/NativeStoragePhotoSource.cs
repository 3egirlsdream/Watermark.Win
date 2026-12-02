using Avalonia.Platform.Storage;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>A storage item stays owned until all pending opens and returned streams have drained.</summary>
internal sealed class NativeStoragePhotoSource:IWMPhotoImportSource
{
    private readonly IStorageFile file;
    private readonly object gate=new();
    private bool disposed,released;
    private int readers;
    private TaskCompletionSource? disposal;
    public string? LocalPath
    {
        get
        {
            try { return file.TryGetLocalPath(); }
            catch (Exception e) when (e is NotSupportedException or InvalidOperationException) { return null; }
        }
    }
    public string DisplayName{get;}
    public string? MimeType=>null;
    public NativeStoragePhotoSource(IStorageFile file)
    {
        this.file=file;DisplayName=file.Name;
        if(string.IsNullOrWhiteSpace(DisplayName))throw new ArgumentException("导入素材必须具有显示名称。",nameof(file));
    }
    public async ValueTask<Stream> OpenReadAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();lock(gate){ObjectDisposedException.ThrowIf(disposed,this);readers++;}
        try
        {
            var stream=await file.OpenReadAsync().ConfigureAwait(false);
            bool reject;lock(gate)reject=disposed||token.IsCancellationRequested;
            if(reject){await stream.DisposeAsync().ConfigureAwait(false);token.ThrowIfCancellationRequested();throw new ObjectDisposedException(nameof(NativeStoragePhotoSource));}
            return new OwnedStream(stream,EndRead);
        }
        catch{EndRead();throw;}
    }
    public ValueTask DisposeAsync()
    {
        Task pending;bool release;
        lock(gate){disposed=true;disposal??=new(TaskCreationOptions.RunContinuationsAsynchronously);pending=disposal.Task;release=BeginRelease();}
        if(release)Release();return new(pending);
    }
    private bool BeginRelease(){if(!disposed||readers>0||released)return false;released=true;return true;}
    private void EndRead(){bool release;lock(gate){readers--;release=BeginRelease();}if(release)Release();}
    private void Release(){try{file.Dispose();disposal!.TrySetResult();}catch(Exception error){disposal!.TrySetException(error);}}
    private sealed class OwnedStream(Stream inner,Action closed):Stream
    {
        private int disposed;
        public override bool CanRead=>inner.CanRead;public override bool CanSeek=>inner.CanSeek;public override bool CanWrite=>inner.CanWrite;
        public override long Length=>inner.Length;public override long Position{get=>inner.Position;set=>inner.Position=value;}
        public override void Flush()=>inner.Flush();public override Task FlushAsync(CancellationToken token)=>inner.FlushAsync(token);
        public override int Read(byte[] buffer,int offset,int count)=>inner.Read(buffer,offset,count);
        public override int Read(Span<byte> buffer)=>inner.Read(buffer);
        public override Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token)=>inner.ReadAsync(buffer,offset,count,token);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default)=>inner.ReadAsync(buffer,token);
        public override long Seek(long offset,SeekOrigin origin)=>inner.Seek(offset,origin);
        public override void SetLength(long value)=>inner.SetLength(value);
        public override void Write(byte[] buffer,int offset,int count)=>inner.Write(buffer,offset,count);
        public override void Write(ReadOnlySpan<byte> buffer)=>inner.Write(buffer);
        public override Task WriteAsync(byte[] buffer,int offset,int count,CancellationToken token)=>inner.WriteAsync(buffer,offset,count,token);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken token=default)=>inner.WriteAsync(buffer,token);
        protected override void Dispose(bool disposing)
        {
            try{if(disposing&&Interlocked.Exchange(ref disposed,1)==0)try{inner.Dispose();}finally{closed();}}finally{base.Dispose(disposing);}
        }
        public override async ValueTask DisposeAsync()
        {
            if(Interlocked.Exchange(ref disposed,1)!=0)return;
            try{await inner.DisposeAsync().ConfigureAwait(false);}finally{closed();GC.SuppressFinalize(this);}
        }
    }
}
