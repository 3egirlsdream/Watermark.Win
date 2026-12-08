using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;

namespace Watermark.Web.Services;

internal sealed class WMAndroidDownload(HttpClient http, IMemoryCache cache, ILogger<WMAndroidDownload> logger)
{
    private const string Releases = "https://github.com/3egirlsdream/Watermark.Win/releases";
    private const string TagPrefix = Releases + "/tag/v";
    private const string CacheKey = "litograph-android-download";
    private static readonly Uri LatestRelease = new(Releases + "/latest");

    public async Task<IResult> RedirectAsync(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (cache.TryGetValue(CacheKey, out string? downloadUrl) && downloadUrl is not null)
            return Results.Redirect(downloadUrl);

        downloadUrl = await ResolveAsync(context.RequestAborted);
        if (downloadUrl is null)
            return Results.Redirect(LatestRelease.AbsoluteUri);

        cache.Set(CacheKey, downloadUrl, TimeSpan.FromMinutes(1));
        return Results.Redirect(downloadUrl);
    }

    private async Task<string?> ResolveAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, LatestRelease);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode != HttpStatusCode.Found
                || !Uri.TryCreate(LatestRelease, response.Headers.Location, out var tag)
                || !tag.AbsoluteUri.StartsWith(TagPrefix, StringComparison.Ordinal))
                return null;

            // The release workflow uploads the versioned APK before setting the latest tag.
            var version = tag.AbsoluteUri[TagPrefix.Length..];
            return Regex.IsMatch(version, @"\A[0-9]+\.[0-9]+\.[0-9]+\z")
                ? $"{Releases}/download/v{version}/Litograph-Android-{version}.apk"
                : null;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested
            && exception is HttpRequestException or OperationCanceledException)
        {
            logger.LogDebug(exception, "Could not resolve the latest Android release.");
            return null;
        }
    }
}
