using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopUpdateDownloadTests
{
    [Fact]
    public async Task CancellingAStalledBodyReadReleasesThePartialFile()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
        var location = (IPEndPoint)listener.LocalEndpoint;
        var directory = Directory.CreateTempSubdirectory("litograph-test-update-");
        var file = Path.Combine(directory.FullName, "update.part");
        var received = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var download = DesktopUpdateDownload.DownloadAsync(http, $"http://{location}/update.zip", file,
            (bytes, _) => received.TrySetResult(bytes), cancellation.Token);

        try
        {
            using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
            var stream = peer.GetStream();
            using var request = new StreamReader(stream, leaveOpen: true);
            while (await request.ReadLineAsync(timeout.Token) is { Length: > 0 }) { }
            var response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 16384\r\n\r\npartial");
            await stream.WriteAsync(response, timeout.Token);
            Assert.Equal(7L, await received.Task.WaitAsync(timeout.Token));

            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download.WaitAsync(TimeSpan.FromSeconds(3)));
            File.Delete(file);
            Assert.False(File.Exists(file));
        }
        finally
        {
            cancellation.Cancel();
            await download.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(
                ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            directory.Delete(true);
        }
    }
}
