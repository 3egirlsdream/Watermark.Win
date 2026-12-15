#nullable enable
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Hosting;
using Watermark.Shared.Models;
using Watermark.Web.Models.Admin;

namespace Watermark.Web.Services.Admin;

public static class AdminAuthConstants
{
    public const string CookieScheme = "AdminCookie";
    public const string SessionClaim = "admin-session";
    public const string UsernameClaim = "admin-username";
    public const string SessionHeader = "X-Admin-Session";
    public const string HttpClientName = "AdminBackend";
}

public sealed class AdminOptions
{
    public string BackendBaseUrl { get; set; } = "https://thankful.top";
    public string Host { get; set; } = "m.thankful.top";
}

public static class AdminAuthEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public sealed record AdminBrowserCredentials(string? User, string? Password);

    public static void MapAdminAuth(this WebApplication app, AdminOptions options)
    {
        app.MapPost("/admin/auth/login", async (
            AdminBrowserCredentials request,
            APIHelper api,
            IHttpClientFactory httpClientFactory,
            IWebHostEnvironment env,
            HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!IsAllowedOrigin(context, options, env))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var user = (request.User ?? string.Empty).Trim();
            var password = request.Password ?? string.Empty;
            if (string.IsNullOrWhiteSpace(user) || user.Length > 254 ||
                string.IsNullOrEmpty(password) || password.Length > 128)
            {
                return Results.Json(new { message = "请输入有效的账号和密码" }, statusCode: StatusCodes.Status400BadRequest);
            }

            var client = httpClientFactory.CreateClient(AdminAuthConstants.HttpClientName);
            using var backendRequest = new HttpRequestMessage(HttpMethod.Post, BuildBackendUri(options, "/api/admin/auth/login"))
            {
                Content = System.Net.Http.Json.JsonContent.Create(new { user, pwd = api.GetMD5(password) })
            };
            ForwardClientIp(context, backendRequest);

            HttpResponseMessage backendResponse;
            try
            {
                backendResponse = await client.SendAsync(backendRequest, context.RequestAborted);
            }
            catch
            {
                return Results.Json(new { message = "无法连接后端服务，请稍后重试" }, statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            using (backendResponse)
            {
                if (!backendResponse.IsSuccessStatusCode)
                {
                    var errMsg = await ReadErrorMessageAsync(backendResponse, context.RequestAborted);
                    var status = (int)backendResponse.StatusCode is 400 or 401 or 403 or 429
                        ? (int)backendResponse.StatusCode
                        : StatusCodes.Status503ServiceUnavailable;
                    return Results.Json(new { message = errMsg }, statusCode: status);
                }

                var login = await backendResponse.Content.ReadFromJsonAsync<AdminLoginResponse>(JsonOptions, context.RequestAborted);
                if (login?.Admin == null || string.IsNullOrWhiteSpace(login.Admin.UserId) || string.IsNullOrWhiteSpace(login.Token))
                {
                    return Results.Json(new { message = "后端返回了无效的登录响应" }, statusCode: StatusCodes.Status502BadGateway);
                }

                var claims = new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, login.Admin.UserId),
                    new Claim(ClaimTypes.Name, string.IsNullOrWhiteSpace(login.Admin.DisplayName) ? login.Admin.Username : login.Admin.DisplayName),
                    new Claim(AdminAuthConstants.UsernameClaim, login.Admin.Username),
                    new Claim(AdminAuthConstants.SessionClaim, login.Token),
                    new Claim(ClaimTypes.Role, "Admin")
                };

                var expires = login.ExpiresAtUtc > DateTime.UtcNow
                    ? new DateTimeOffset(DateTime.SpecifyKind(login.ExpiresAtUtc, DateTimeKind.Utc))
                    : DateTimeOffset.UtcNow.AddHours(8);

                await context.SignInAsync(
                    AdminAuthConstants.CookieScheme,
                    new ClaimsPrincipal(new ClaimsIdentity(claims, AdminAuthConstants.CookieScheme)),
                    new AuthenticationProperties
                    {
                        IsPersistent = true,
                        ExpiresUtc = expires,
                        AllowRefresh = true,
                    });

                return Results.Json(new { ok = true, redirect = "/admin" });
            }
        }).RequireRateLimiting("admin-auth");

        app.MapPost("/admin/auth/logout", async (
            IHttpClientFactory httpClientFactory,
            IWebHostEnvironment env,
            HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!IsAllowedOrigin(context, options, env))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var auth = await context.AuthenticateAsync(AdminAuthConstants.CookieScheme);
            var token = auth.Principal?.FindFirstValue(AdminAuthConstants.SessionClaim);
            if (!string.IsNullOrEmpty(token))
            {
                try
                {
                    var client = httpClientFactory.CreateClient(AdminAuthConstants.HttpClientName);
                    using var req = new HttpRequestMessage(HttpMethod.Post, BuildBackendUri(options, "/api/admin/auth/logout"));
                    req.Headers.Add(AdminAuthConstants.SessionHeader, token);
                    ForwardClientIp(context, req);
                    using var _ = await client.SendAsync(req, context.RequestAborted);
                }
                catch
                {
                    // Always clear local cookie even if backend is unreachable.
                }
            }

            await context.SignOutAsync(AdminAuthConstants.CookieScheme);
            return Results.Redirect("/admin/login");
        }).RequireRateLimiting("admin-auth");

        app.MapGet("/admin/export/{type}", async (
            string type,
            string? startDate,
            string? endDate,
            IHttpClientFactory httpClientFactory,
            HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var auth = await context.AuthenticateAsync(AdminAuthConstants.CookieScheme);
            var token = auth.Principal?.FindFirstValue(AdminAuthConstants.SessionClaim);
            if (!auth.Succeeded || string.IsNullOrEmpty(token))
            {
                return Results.Redirect("/admin/login");
            }

            var qs = new List<string> { $"type={Uri.EscapeDataString(type)}" };
            if (!string.IsNullOrWhiteSpace(startDate)) qs.Add($"startDate={Uri.EscapeDataString(startDate)}");
            if (!string.IsNullOrWhiteSpace(endDate)) qs.Add($"endDate={Uri.EscapeDataString(endDate)}");
            var uri = BuildBackendUri(options, "/api/admin/analytics/export?" + string.Join("&", qs));

            var client = httpClientFactory.CreateClient(AdminAuthConstants.HttpClientName);
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            req.Headers.Add(AdminAuthConstants.SessionHeader, token);
            using var resp = await client.SendAsync(req, context.RequestAborted);
            if (resp.StatusCode == HttpStatusCode.Unauthorized)
            {
                await context.SignOutAsync(AdminAuthConstants.CookieScheme);
                return Results.Redirect("/admin/login");
            }
            if (!resp.IsSuccessStatusCode)
            {
                return Results.StatusCode((int)resp.StatusCode);
            }

            var bytes = await resp.Content.ReadAsByteArrayAsync(context.RequestAborted);
            var fileName = resp.Content.Headers.ContentDisposition?.FileNameStar
                ?? resp.Content.Headers.ContentDisposition?.FileName?.Trim('"')
                ?? $"{type}-export.csv";
            return Results.File(bytes, "text/csv; charset=utf-8", fileName);
        }).RequireRateLimiting("admin-auth");
    }

    public static bool IsAllowedOrigin(HttpContext context, AdminOptions options, IWebHostEnvironment env)
    {
        var origin = context.Request.Headers.Origin.ToString();
        if (string.IsNullOrWhiteSpace(origin) || string.Equals(origin, "null", StringComparison.OrdinalIgnoreCase))
        {
            var referer = context.Request.Headers.Referer.ToString();
            if (Uri.TryCreate(referer, UriKind.Absolute, out var refUri))
            {
                origin = $"{refUri.Scheme}://{refUri.Authority}";
            }
            else
            {
                // When Referrer-Policy strips Origin/Referer on a same-origin form POST,
                // modern browsers still send the forbidden header Sec-Fetch-Site: same-origin.
                var fetchSite = context.Request.Headers["Sec-Fetch-Site"].ToString();
                if (string.Equals(fetchSite, "same-origin", StringComparison.OrdinalIgnoreCase))
                {
                    var host = context.Request.Host.Host;
                    return (env.IsDevelopment() && host is "localhost" or "127.0.0.1") ||
                        string.Equals(host, options.Host, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(host, "thankful.top", StringComparison.OrdinalIgnoreCase);
                }
                return false;
            }
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var originUri)) return false;

        if (env.IsDevelopment() && originUri.Host is "localhost" or "127.0.0.1")
        {
            return true;
        }

        return originUri.Scheme == Uri.UriSchemeHttps &&
            (string.Equals(originUri.Host, options.Host, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(originUri.Host, "thankful.top", StringComparison.OrdinalIgnoreCase));
    }

    private static string BuildBackendUri(AdminOptions options, string relativePath) =>
        options.BackendBaseUrl.TrimEnd('/') + relativePath;

    private static void ForwardClientIp(HttpContext context, HttpRequestMessage request)
    {
        var ip = context.Connection.RemoteIpAddress?.ToString();
        if (!string.IsNullOrWhiteSpace(ip))
        {
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", ip);
        }
    }

    private static async Task<string> ReadErrorMessageAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.TryGetProperty("message", out var msg) && !string.IsNullOrWhiteSpace(msg.GetString()))
            {
                return msg.GetString()!;
            }
        }
        catch
        {
        }

        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "账号或密码不正确",
            HttpStatusCode.Forbidden => "该账号无后台管理权限",
            HttpStatusCode.TooManyRequests => "登录尝试过于频繁，请稍后再试",
            _ => "后台登录失败，请稍后重试"
        };
    }
}
