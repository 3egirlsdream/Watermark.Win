using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Watermark.Web.Components;
using Watermark.Web.Services;
using Watermark.Web.Services.Admin;

namespace Watermark.Web;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // 容器内网部署优先通过 API_BACKEND_URL / ADMIN_BACKEND_URL 直连后端（如 http://netcore:4396），
        // 避免绕行公网 TLS；本地开发默认回退到公共入口 https://thankful.top。
        var backendBaseUrl = Environment.GetEnvironmentVariable("ADMIN_BACKEND_URL")
            ?? builder.Configuration["Admin:BackendBaseUrl"]
            ?? "https://thankful.top";
        APIHelper.HOST = Environment.GetEnvironmentVariable("API_BACKEND_URL")
            ?? backendBaseUrl;

        var adminOptions = new AdminOptions
        {
            BackendBaseUrl = backendBaseUrl,
            Host = Environment.GetEnvironmentVariable("ADMIN_HOST")
                ?? builder.Configuration["Admin:Host"]
                ?? "m.thankful.top",
        };
        builder.Services.AddSingleton(adminOptions);

        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents(options =>
            {
                options.DisconnectedCircuitMaxRetained = 30;
                options.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(1);
            });
        builder.Services.AddMemoryCache(options =>
        {
            options.CompactionPercentage = 0.25;
            options.ExpirationScanFrequency = TimeSpan.FromMinutes(1);
        });
        builder.Services.AddHttpClient<WMAndroidDownload>(client => client.Timeout = TimeSpan.FromSeconds(3))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        builder.Services.AddHttpClient(AdminAuthConstants.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        builder.Services.AddSingleton<APIHelper>();
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddPolicy("account", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.AddPolicy("admin-auth", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<WMWebsiteLoginTickets>();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddAuthorizationCore();
        builder.Services.AddCascadingAuthenticationState();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "__Host-Litograph.Account";
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
                options.SlidingExpiration = false;
            })
            .AddCookie(AdminAuthConstants.CookieScheme, options =>
            {
                var isDev = builder.Environment.IsDevelopment();
                options.Cookie.Name = isDev ? "Litograph.Admin" : "__Host-Litograph.Admin";
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = isDev ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.Path = "/";
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.SlidingExpiration = true;
                options.LoginPath = "/admin/login";
            });
        builder.Services.AddScoped<IWMAccountService, WMWebAccountService>();
        builder.Services.AddScoped<IWMExternalActionService, WMWebExternalActionService>();
        builder.Services.AddScoped<AdminApiClient>();

        var app = builder.Build();

        var forwardedOptions = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        };
        forwardedOptions.KnownIPNetworks.Clear();
        forwardedOptions.KnownProxies.Clear();
        app.UseForwardedHeaders(forwardedOptions);

        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Error");
            app.UseHsts();
        }

        if (!app.Environment.IsDevelopment())
        {
            app.UseHttpsRedirection();
        }

        app.Use(async (context, next) =>
        {
            var host = context.Request.Host.Host;
            var isAdminHost = string.Equals(host, adminOptions.Host, StringComparison.OrdinalIgnoreCase);
            var isAdminPath = context.Request.Path.StartsWithSegments("/admin");

            if (isAdminHost && context.Request.Path == "/")
            {
                context.Response.Redirect("/admin", permanent: false);
                return;
            }

            if (!app.Environment.IsDevelopment() && !isAdminHost && isAdminPath)
            {
                var target = $"https://{adminOptions.Host}{context.Request.Path}{context.Request.QueryString}";
                context.Response.Redirect(target, permanent: false);
                return;
            }

            if (isAdminHost || isAdminPath)
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers["Referrer-Policy"] = "same-origin";
                context.Response.Headers["X-Frame-Options"] = "DENY";
                context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            }
            else if (context.Request.Path.StartsWithSegments("/account"))
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers["Referrer-Policy"] = "no-referrer";
                context.Response.Headers["Content-Security-Policy"] = "frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
                context.Response.Headers["X-Frame-Options"] = "DENY";
            }

            await next();
        });

        app.UseStaticFiles();
        app.UseRateLimiter();
        app.UseAuthentication();

        // Bridge AdminCookie principal into Blazor InteractiveServer circuits for /admin and /_blazor.
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/admin") || context.Request.Path.StartsWithSegments("/_blazor"))
            {
                var adminAuth = await context.AuthenticateAsync(AdminAuthConstants.CookieScheme);
                if (adminAuth.Succeeded && adminAuth.Principal != null)
                {
                    context.User = adminAuth.Principal;
                }
            }
            await next();
        });

        app.UseAntiforgery();
        app.MapWebsiteLogin();
        app.MapAdminAuth(adminOptions);

        app.MapMethods("/download/android", [HttpMethods.Get, HttpMethods.Head],
            (WMAndroidDownload download, HttpContext context) => download.RedirectAsync(context));

        app.MapGet("/private", (IWebHostEnvironment environment) =>
        {
            var policyFile = environment.WebRootFileProvider.GetFileInfo("legal/privacy-policy.html");
            return policyFile.Exists
                ? Results.Stream(policyFile.CreateReadStream(), "text/html; charset=utf-8")
                : Results.NotFound();
        });

        app.MapGet("/membership-agreement", (IWebHostEnvironment environment) =>
        {
            var agreementFile = environment.WebRootFileProvider.GetFileInfo("legal/membership-service-agreement.html");
            return agreementFile.Exists
                ? Results.Stream(agreementFile.CreateReadStream(), "text/html; charset=utf-8")
                : Results.NotFound();
        });

        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();

        app.Run();
    }
}
