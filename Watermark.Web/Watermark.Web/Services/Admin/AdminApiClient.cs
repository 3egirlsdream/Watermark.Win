#nullable enable
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Authorization;
using Watermark.Web.Models.Admin;

namespace Watermark.Web.Services.Admin;

public sealed class AdminSessionExpiredException() : Exception("管理员登录已失效，请重新登录");
public sealed class AdminApiException(string message, HttpStatusCode statusCode) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}

public sealed class AdminApiClient(
    IHttpClientFactory httpClientFactory,
    AuthenticationStateProvider authStateProvider,
    AdminOptions options)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private async Task<string> GetTokenAsync()
    {
        var state = await authStateProvider.GetAuthenticationStateAsync();
        var token = state.User.FindFirstValue(AdminAuthConstants.SessionClaim);
        if (state.User.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(token))
        {
            throw new AdminSessionExpiredException();
        }
        return token;
    }

    public async Task<AdminIdentityDto?> GetCurrentAdminAsync()
    {
        var state = await authStateProvider.GetAuthenticationStateAsync();
        if (state.User.Identity?.IsAuthenticated != true) return null;
        var token = state.User.FindFirstValue(AdminAuthConstants.SessionClaim);
        if (string.IsNullOrWhiteSpace(token)) return null;
        return new AdminIdentityDto
        {
            UserId = state.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty,
            Username = state.User.FindFirstValue(AdminAuthConstants.UsernameClaim) ?? string.Empty,
            DisplayName = state.User.Identity.Name ?? "管理员",
        };
    }

    public async Task<T> GetAsync<T>(string pathAndQuery, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Get, pathAndQuery, null, ct);
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct))!;
    }

    public async Task<T> PostAsync<T>(string path, object? body = null, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Post, path, body, ct);
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct))!;
    }

    public async Task PostNoContentAsync(string path, object? body = null, CancellationToken ct = default)
    {
        using var _ = await SendAsync(HttpMethod.Post, path, body, ct);
    }

    public async Task<T> PutAsync<T>(string path, object body, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Put, path, body, ct);
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct))!;
    }

    public async Task DeleteAsync(string path, CancellationToken ct = default)
    {
        using var _ = await SendAsync(HttpMethod.Delete, path, null, ct);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken ct)
    {
        var token = await GetTokenAsync();
        var client = httpClientFactory.CreateClient(AdminAuthConstants.HttpClientName);
        var url = options.BackendBaseUrl.TrimEnd('/') + pathAndQuery;
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Add(AdminAuthConstants.SessionHeader, token);
        if (body != null)
        {
            request.Content = JsonContent.Create(body);
        }

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new AdminApiException("后端服务暂时不可达，请检查网络或服务状态", HttpStatusCode.ServiceUnavailable);
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            throw new AdminSessionExpiredException();
        }

        if (!response.IsSuccessStatusCode)
        {
            var message = await ReadErrorAsync(response, ct);
            var status = response.StatusCode;
            response.Dispose();
            throw new AdminApiException(message, status);
        }

        return response;
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("message", out var msg) && !string.IsNullOrWhiteSpace(msg.GetString()))
            {
                return msg.GetString()!;
            }
        }
        catch
        {
        }
        return $"请求失败 ({(int)response.StatusCode})";
    }

    public static string BuildQuery(string path, params (string Key, string? Value)[] pairs)
    {
        var parts = pairs
            .Where(p => !string.IsNullOrWhiteSpace(p.Value))
            .Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value!.Trim())}")
            .ToList();
        return parts.Count == 0 ? path : $"{path}?{string.Join("&", parts)}";
    }
}
