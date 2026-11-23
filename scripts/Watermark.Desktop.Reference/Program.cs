using OriginalReference;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.FileProviders;
using Microsoft.JSInterop;
using Watermark.Razor.Components.Compatibility;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Watermark.Shared.Enums;

var root = FindRepository();
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 1024 * 1024);
builder.Services.AddWatermarkMasaBlazor();
builder.Services.AddSingleton<IJSRuntime, NoJs>();
builder.Services.AddSingleton<IWMHapticFeedback, NoHaptics>();
builder.Services.AddSingleton<NavigationManager, LocalNavigation>();
Global.DeviceType = DeviceType.Win;
var app = builder.Build();
var reports = Path.Combine(root, "artifacts/test-results");
Directory.CreateDirectory(reports);
app.MapGet("/measure.js", () => Results.File(Path.Combine(root, "scripts/Watermark.Desktop.Reference/measure.js"), "text/javascript"));
app.MapGet("/compare", () => Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版宽度对照</title></head><body>" +
    string.Concat(new[] { 900, 1000, 1119, 1120, 1121, 1280, 1360, 1920 }.Select(width =>
        $"<h2>{width}px 原版工作区 CSS</h2><iframe title='{width}px 原版工作区' src='/?id=workspace-{width}' width='{width}' height='600' style='border:0'></iframe>")) +
    "<h2>310px 导出面板</h2><iframe title='310px 原版导出面板' src='/?inspector&w=310&h=740&id=export-310' width='1280' height='740' style='border:0'></iframe>" +
    "<h2>340px 导出面板</h2><iframe title='340px 原版导出面板' src='/?inspector&w=340&h=820&id=export-340' width='1280' height='820' style='border:0'></iframe>" +
    "</body></html>", "text/html"));
app.MapPost("/measure", async (HttpContext context) =>
{
    using var json = await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body);
    var id = Regex.Replace(context.Request.Query["id"].ToString(), "[^a-zA-Z0-9-]", "");
    if (id.Length == 0) id = "default";
    if (id.Length > 64) return Results.BadRequest();
    await File.WriteAllTextAsync(Path.Combine(reports, "original-browser-" + id + ".json"), json.RootElement.GetRawText());
    return Results.Ok();
});
void Static(string path, string directory) => app.UseStaticFiles(new StaticFileOptions { RequestPath = path, FileProvider = new PhysicalFileProvider(directory) });
Static("/host", Path.Combine(root, "Watermark.Win/wwwroot"));
Static("/_content/Watermark.Razor", Path.Combine(root, "Watermark.Razor/wwwroot"));
Static("/_content/Masa.Blazor", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget/packages/masa.blazor/1.11.9/staticwebassets"));
var cssPath = Path.Combine(root, "Watermark.Razor/obj/Release/net10.0/scopedcss/projectbundle/Watermark.Razor.bundle.scp.css");
app.MapGet("/original-scoped.css", () => Results.File(cssPath, "text/css"));
var originalCss = File.ReadAllText(cssPath);
var scope = Regex.Match(originalCss, @"\.main-workspace\[(b-[\w]+)\]").Groups[1].Value;
if (scope.Length == 0) throw new InvalidOperationException("Original scope not found.");
app.MapGet("/", async (HttpContext context) =>
{
    await using var renderer = new HtmlRenderer(context.RequestServices, context.RequestServices.GetRequiredService<ILoggerFactory>());
    var markup = await renderer.Dispatcher.InvokeAsync(async () =>
    {
        var rendered = await renderer.RenderComponentAsync<Reference>(ParameterView.FromDictionary(new Dictionary<string, object> { [nameof(Reference.Scope)] = new Dictionary<string, object> { [scope] = "" } }));
        return rendered.ToHtmlString();
    });
    var inspectorOnly = context.Request.Query.ContainsKey("inspector");
    return Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版桌面视觉参照</title>" +
        "<link rel='stylesheet' href='/host/css/app.css'><link rel='stylesheet' href='/_content/Masa.Blazor/css/masa-blazor.min.css'>" +
        "<link rel='stylesheet' href='/original-scoped.css'><link rel='stylesheet' href='/host/css/google.css'>" +
        "<link rel='stylesheet' href='/_content/Watermark.Razor/css/wm-toast.css'><link rel='stylesheet' href='/host/css/windows.css'>" +
        "<style>.m-application,.m-application--wrap{height:100%;min-height:0!important}.reference-rail{background:#fff}.reference-library{background:#f7f8fa}.reference-preview{background:#edf0f4}" +
        (inspectorOnly ? ".main-workspace{display:block!important}.reference-rail,.reference-library,.reference-preview{display:none}" : "") +
        "</style></head><body>" + markup + "<script src='/measure.js'></script></body></html>", "text/html");
});
await app.RunAsync("http://127.0.0.1:5127");
static string FindRepository()
{
    foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Watermark.sln")) && Directory.Exists(Path.Combine(directory.FullName, "Watermark.Win/wwwroot"))) return directory.FullName;
    throw new DirectoryNotFoundException("Run the reference fixture from the Watermark repository.");
}
sealed class NoHaptics : IWMHapticFeedback { public void Perform() { } }
sealed class NoJs : IJSRuntime
{
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(default(TValue)!);
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken token, object?[]? args) => ValueTask.FromResult(default(TValue)!);
}
sealed class LocalNavigation : NavigationManager
{
    public LocalNavigation() { Initialize("http://127.0.0.1:5127/", "http://127.0.0.1:5127/"); }
    protected override void NavigateToCore(string uri, bool forceLoad) { }
}
