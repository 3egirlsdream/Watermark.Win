using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.RateLimiting;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Watermark.Web.Components;
using Watermark.Web.Services;

namespace Watermark.Web;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Kestrel 只监听明文 4396，对外统一走 Caddy 终结 TLS 的公共入口。
        APIHelper.HOST = "https://thankful.top";

        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();
        builder.Services.AddMemoryCache();
        builder.Services.AddHttpClient<WMAndroidDownload>(client => client.Timeout = TimeSpan.FromSeconds(3))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        builder.Services.AddSingleton<APIHelper>();
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddPolicy("account", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<WMWebsiteLoginTickets>();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "__Host-Litograph.Account";
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
                options.SlidingExpiration = false;
            });
        builder.Services.AddScoped<IWMAccountService, WMWebAccountService>();
        builder.Services.AddScoped<IWMExternalActionService, WMWebExternalActionService>();

        var app = builder.Build();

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
            if (context.Request.Path.StartsWithSegments("/account"))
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
        app.UseAntiforgery();
        app.MapWebsiteLogin();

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
