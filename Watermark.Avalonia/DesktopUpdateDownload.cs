namespace Watermark.Avalonia;

internal static class DesktopUpdateDownload
{
    internal static async Task DownloadAsync(HttpClient http, string url, string destination, Action<long, long> progress)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? 0;
        await using var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        await using var target = File.Create(destination);
        var buffer = new byte[81920];
        long received = 0;
        int count;
        while ((count = await source.ReadAsync(buffer).ConfigureAwait(false)) != 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, count)).ConfigureAwait(false);
            received += count;
            progress(received, total);
        }
    }
}
