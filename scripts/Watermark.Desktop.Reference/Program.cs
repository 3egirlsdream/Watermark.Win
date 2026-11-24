using OriginalReference;
using Masa.Blazor;
using System.Reflection;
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
builder.Services.AddSingleton<IWMPhotoPicker, EmptyReferencePhotoPicker>();
builder.Services.AddSingleton(DispatchProxy.Create<IWMTemplateMarketplaceService, UnusedReferenceMarketplace>());
builder.Services.AddScoped<ReferenceCropState>();
builder.Services.AddScoped<IComponentActivator, ReferenceCropActivator>();
builder.Services.AddSingleton<NavigationManager, LocalNavigation>();
builder.Services.AddSingleton(new WMColorPreviewValidator(DispatchProxy.Create<IWMColorEngine, UnusedReferenceColorEngine>()));
Global.DeviceType = DeviceType.Win;
var referenceSelectFonts = Path.Combine(root,"artifacts/reference-select-fonts");
Directory.CreateDirectory(referenceSelectFonts);
Global.AppPath.FontFolder = referenceSelectFonts + Path.DirectorySeparatorChar;
var app = builder.Build();
var reports = Path.Combine(root, "artifacts/test-results");
Directory.CreateDirectory(reports);
app.MapGet("/measure.js", () => Results.File(Path.Combine(root, "scripts/Watermark.Desktop.Reference/measure.js"), "text/javascript"));
app.MapGet("/preview-measure.js", () => Results.File(Path.Combine(root, "scripts/Watermark.Desktop.Reference/preview-measure.js"), "text/javascript"));
app.MapGet("/spinner-measure.js", () => Results.File(Path.Combine(root, "scripts/Watermark.Desktop.Reference/spinner-measure.js"), "text/javascript"));
app.MapGet("/new-template-measure.js", () => Results.File(Path.Combine(root,"scripts/Watermark.Desktop.Reference/new-template-measure.js"),"text/javascript"));
app.MapGet("/new-template-compare", () => Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版新建模板测量</title></head><body><h2 id='status'>正在测量新建模板</h2><script>const cases=['follow-400','fixed-400','fixed-no-primary-400','fixed-portrait-400','picked-follow-400','picked-fixed-400','error-fixed-400','busy-fixed-400','blank-follow-400','touch-follow-390','touch-fixed-390','touch-picked-fixed-390','touch-error-fixed-310','touch-busy-fixed-390'];let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成 '+cases.length+' 个原版新建模板测量';return;}const name=cases[i++];frame=document.createElement('iframe');frame.width=name.startsWith('touch')?700:1280;frame.height=1000;frame.style.border=0;frame.src='/?new-template-reference&case='+name+'&w='+name.split('-').at(-1);document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-reference-measured')next();});next();</script></body></html>","text/html"));
app.MapGet("/editor-select-measure.js", () => Results.File(Path.Combine(root,"scripts/Watermark.Desktop.Reference/editor-select-measure.js"),"text/javascript"));
app.MapGet("/editor-select-compare", () => Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版编辑器选择器测量</title></head><body><h2 id='status'>正在测量编辑器选择器</h2><script>const cases=['mac-font-340','mac-missing-340','mac-bind-340','content-980','style-240','style-missing-240','touch-mac-font-390','touch-mac-missing-390','touch-mac-bind-390','touch-content-390','touch-style-240','touch-style-missing-240'];let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成 '+cases.length+' 个原版编辑器选择器测量';return;}const name=cases[i++];frame=document.createElement('iframe');frame.width=name.startsWith('touch')?700:1280;frame.height=950;frame.style.border=0;frame.src='/?editor-select-reference&case='+name+'&w='+name.split('-').at(-1);document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-reference-measured')next();});next();</script></body></html>","text/html"));
app.MapGet("/select-measure.js", () => Results.File(Path.Combine(root, "scripts/Watermark.Desktop.Reference/select-measure.js"), "text/javascript"));
app.MapGet("/select-compare", () => Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版选择器测量</title></head><body><h2 id='status'>正在测量原版选择器</h2><script>const cases=['closed-240','open-240','selected-240','narrow-140','wide-340','dark-240','disabled-240','readonly-240','empty-240','many-240','touch-240','focus-240','content-240'];let index=0,frame;function next(){if(frame)frame.remove();if(index===cases.length){document.getElementById('status').textContent='已完成 '+cases.length+' 个原版选择器测量';return;}const name=cases[index++];frame=document.createElement('iframe');frame.width=name.startsWith('touch')?700:1280;frame.height=650;frame.style.border=0;frame.src='/?select-reference&case='+name+'&w='+name.split('-')[1]+(name.startsWith('many')?'&scroll=bottom':'')+(name.startsWith('focus')?'&focus':'');document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-reference-measured')next();});next();</script></body></html>", "text/html"));
app.MapGet("/spinner-compare", () => Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版加载圆环测量</title></head><body><h2 id='status'>正在测量原版圆环</h2><script>const times=[0,175,350,525,700,875,1050,1225,1399,1400,1575,2800];let index=0,frame;function next(){if(frame)frame.remove();if(index===times.length){document.getElementById('status').textContent='已完成 '+times.length+' 个原版圆环时间点测量';return;}frame=document.createElement('iframe');frame.width=1280;frame.height=900;frame.style.border=0;frame.src='/?preview&busy&spinner-ms='+times[index++];document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-reference-measured')next();});next();</script></body></html>", "text/html"));
app.MapGet("/chrome-measure.js", () => Results.File(Path.Combine(root, "scripts/Watermark.Desktop.Reference/chrome-measure.js"), "text/javascript"));
app.MapGet("/sidebar-measure.js", () => Results.File(Path.Combine(root, "scripts/Watermark.Desktop.Reference/sidebar-measure.js"), "text/javascript"));
app.MapGet("/color-inspector-measure.js", () => Results.File(Path.Combine(root, "scripts/Watermark.Desktop.Reference/color-inspector-measure.js"), "text/javascript"));
app.MapGet("/color-inspector-compare", () => Results.Content(ColorInspectorBatch(), "text/html"));
app.MapGet("/multi-inspector-measure.js", () => Results.File(Path.Combine(root, "scripts/Watermark.Desktop.Reference/multi-inspector-measure.js"), "text/javascript"));
app.MapGet("/multi-inspector-compare", () => Results.Content(MultiInspectorBatch(), "text/html"));
app.MapGet("/crop-inspector-measure.js", () => Results.File(Path.Combine(root, "scripts/Watermark.Desktop.Reference/crop-inspector-measure.js"), "text/javascript"));
app.MapGet("/crop-inspector-compare", () => Results.Content(CropInspectorBatch(), "text/html"));
app.MapGet("/sidebar-compare", () => Results.Content(SidebarBatch(), "text/html"));
app.MapGet("/template-sidebar-compare", () => Results.Content(TemplateSidebarBatch(), "text/html"));
app.MapGet("/chrome-compare", () => Results.Content(ChromeBatch(), "text/html"));
app.MapGet("/preview-image.svg", () => Results.Content("<svg xmlns='http://www.w3.org/2000/svg' width='240' height='160'><rect width='240' height='160' fill='coral'/></svg>", "image/svg+xml"));
app.MapGet("/preview-compare", () => Results.Content(PreviewBatch(), "text/html"));
app.MapGet("/export-compare", () => Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版导出状态测量</title></head><body><h2 id='status'>正在测量原版导出状态</h2>" +
    "<script>const cases=[['default-340-1000',340,1000,''],['default-340-820',340,820,''],['default-310-740',310,740,''],['custom-340-820',340,820,'&custom'],['png-340-820',340,820,'&png'],['directory-340-820',340,820,'&directory'],['busy-340-820',340,820,'&busy'],['results-340-820',340,820,'&results'],['pending-340-820',340,820,'&pending'],['default-420-1000',420,1000,''],['scrolled-340-820',340,820,'&scroll=bottom'],['scrolled-310-600',310,600,'&scroll=bottom']];let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成 '+cases.length+' 个原版导出状态测量';return;}const [id,w,h,state]=cases[i++];frame=document.createElement('iframe');frame.width=1280;frame.height=h;frame.style.border=0;frame.src='/?inspector&w='+w+'&h='+h+'&id=export-'+id+state;document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-reference-measured')next();});next();</script></body></html>", "text/html"));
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
    context.RequestServices.GetRequiredService<ReferenceCropState>().NewTemplateCase=context.Request.Query.ContainsKey("new-template-reference")?context.Request.Query["case"].ToString():null;
    context.RequestServices.GetRequiredService<ReferenceCropState>().Expanded = context.Request.Query.ContainsKey("expanded");
    context.RequestServices.GetRequiredService<ReferenceCropState>().SelectCase = (context.Request.Query.ContainsKey("select-reference") || context.Request.Query.ContainsKey("editor-select-reference")) ? context.Request.Query["case"].ToString() : null;
    context.RequestServices.GetRequiredService<ReferenceCropState>().ColorCase = context.Request.Query.ContainsKey("color-inspector") ? context.Request.Query["case"].ToString() : null;
    await using var renderer = new HtmlRenderer(context.RequestServices, context.RequestServices.GetRequiredService<ILoggerFactory>());
    var markup = await renderer.Dispatcher.InvokeAsync(async () =>
    {
        var draft = WMExportDraft.Default with { Format = context.Request.Query.ContainsKey("png") ? WMExportFormat.Png16 : WMExportFormat.Jpeg8,
            MaximumLongEdge = context.Request.Query.ContainsKey("custom") ? -1 : null,
            Destination = context.Request.Query.ContainsKey("directory") ? WMExportDestinationKind.SystemPicker : WMExportDestinationKind.PlatformDefault,
            DestinationDirectory = context.Request.Query.ContainsKey("directory") ? "C:/Synthetic/Export" : null };
        var results = context.Request.Query.ContainsKey("results") ? new[] { new WMExportItemResult("one", WMExportItemStatus.Succeeded, null, "one.jpg", "saved", null), new WMExportItemResult("two", WMExportItemStatus.Failed, null, "two.jpg", null, "磁盘已满") } : [];
        if(context.Request.Query.ContainsKey("new-template-reference"))
            return (await renderer.RenderComponentAsync<NewTemplateReference>(ParameterView.FromDictionary(new Dictionary<string,object>{[nameof(NewTemplateReference.Width)]=int.TryParse(context.Request.Query["w"],out var nw)?Math.Clamp(nw,100,1000):400}))).ToHtmlString();
        if(context.Request.Query.ContainsKey("editor-select-reference"))
            return (await renderer.RenderComponentAsync<EditorSelectReference>(ParameterView.FromDictionary(new Dictionary<string,object>{[nameof(EditorSelectReference.Name)]=context.Request.Query["case"].ToString(),[nameof(EditorSelectReference.Width)]=int.TryParse(context.Request.Query["w"],out var ew)?Math.Clamp(ew,100,1000):340}))).ToHtmlString();
        if (context.Request.Query.ContainsKey("select-reference"))
            return (await renderer.RenderComponentAsync<SelectReference>(ParameterView.FromDictionary(new Dictionary<string,object>{[nameof(SelectReference.Name)]=context.Request.Query["case"].ToString(),[nameof(SelectReference.Width)]=int.TryParse(context.Request.Query["w"],out var sw)?Math.Clamp(sw,100,600):240}))).ToHtmlString();
        if(context.Request.Query.ContainsKey("color-inspector"))
        {
            var color=await renderer.RenderComponentAsync<ColorInspectorReference>(ParameterView.FromDictionary(new Dictionary<string,object>{
                [nameof(ColorInspectorReference.Width)]=int.TryParse(context.Request.Query["w"],out var cw)?Math.Clamp(cw,200,1000):340,
                [nameof(ColorInspectorReference.Height)]=int.TryParse(context.Request.Query["h"],out var ch)?Math.Clamp(ch,100,1500):820,
                [nameof(ColorInspectorReference.Name)]=context.Request.Query["case"].ToString()}));return color.ToHtmlString();
        }
        if (context.Request.Query.ContainsKey("multi-inspector"))
        {
            var multi = await renderer.RenderComponentAsync<MultiInspectorReference>(ParameterView.FromDictionary(new Dictionary<string, object> {
                [nameof(MultiInspectorReference.Width)] = int.TryParse(context.Request.Query["w"],out var mw) ? Math.Clamp(mw,200,1000) : 340,
                [nameof(MultiInspectorReference.Height)] = int.TryParse(context.Request.Query["h"],out var mh) ? Math.Clamp(mh,100,1500) : 820,
                [nameof(MultiInspectorReference.Empty)] = context.Request.Query.ContainsKey("empty"), [nameof(MultiInspectorReference.Many)] = context.Request.Query.ContainsKey("many"),
                [nameof(MultiInspectorReference.Sky)] = context.Request.Query.ContainsKey("sky"), [nameof(MultiInspectorReference.Unavailable)] = context.Request.Query.ContainsKey("unavailable"), [nameof(MultiInspectorReference.Busy)] = context.Request.Query.ContainsKey("busy") }));
            return multi.ToHtmlString();
        }
        if (context.Request.Query.ContainsKey("crop-inspector"))
        {
            var crop = await renderer.RenderComponentAsync<CropInspectorReference>(ParameterView.FromDictionary(new Dictionary<string, object> {
                [nameof(CropInspectorReference.Width)] = int.TryParse(context.Request.Query["w"],out var cropWidth) ? Math.Clamp(cropWidth,200,1000) : 340,
                [nameof(CropInspectorReference.Height)] = int.TryParse(context.Request.Query["h"],out var cropHeight) ? Math.Clamp(cropHeight,100,1500) : 820,
                [nameof(CropInspectorReference.Modified)] = context.Request.Query.ContainsKey("modified"), [nameof(CropInspectorReference.NoSource)] = context.Request.Query.ContainsKey("no-source") }));
            return crop.ToHtmlString();
        }
        if (context.Request.Query.ContainsKey("sidebar"))
        {
            var sidebar = await renderer.RenderComponentAsync<SidebarReference>(ParameterView.FromDictionary(new Dictionary<string, object> {
                [nameof(SidebarReference.Width)] = int.TryParse(context.Request.Query["w"], out var sidebarWidth) ? Math.Clamp(sidebarWidth,200,1000) : 300,
                [nameof(SidebarReference.Height)] = int.TryParse(context.Request.Query["h"], out var sidebarHeight) ? Math.Clamp(sidebarHeight,100,1500) : 600,
                [nameof(SidebarReference.Mode)] = Enum.TryParse<WMWorkspaceMode>(context.Request.Query["mode"], out var sidebarMode) ? sidebarMode : WMWorkspaceMode.ColorGrade,
                [nameof(SidebarReference.Reference)] = context.Request.Query.ContainsKey("reference"), [nameof(SidebarReference.Selected)] = context.Request.Query.ContainsKey("selected"),
                [nameof(SidebarReference.Empty)] = context.Request.Query.ContainsKey("empty"), [nameof(SidebarReference.Missing)] = context.Request.Query.ContainsKey("missing"), [nameof(SidebarReference.Many)] = context.Request.Query.ContainsKey("many") }));
            return sidebar.ToHtmlString();
        }
        if (context.Request.Query.ContainsKey("chrome"))
        {
            var chrome = await renderer.RenderComponentAsync<ChromeReference>(ParameterView.FromDictionary(new Dictionary<string, object> {
                [nameof(ChromeReference.Rail)] = context.Request.Query.ContainsKey("rail"),
                [nameof(ChromeReference.Viewport)] = int.TryParse(context.Request.Query["viewport"], out var viewport) ? viewport : 1360,
                [nameof(ChromeReference.Width)] = int.TryParse(context.Request.Query["w"], out var chromeWidth) ? Math.Clamp(chromeWidth,100,4096) : 660,
                [nameof(ChromeReference.Height)] = int.TryParse(context.Request.Query["h"], out var chromeHeight) ? Math.Clamp(chromeHeight,96,220) : 126,
                [nameof(ChromeReference.Empty)] = context.Request.Query.ContainsKey("empty"), [nameof(ChromeReference.Missing)] = context.Request.Query.ContainsKey("missing"), [nameof(ChromeReference.Stars)] = context.Request.Query.ContainsKey("stars") }));
            return chrome.ToHtmlString();
        }
        if (context.Request.Query.ContainsKey("preview"))
        {
            var preview = await renderer.RenderComponentAsync<PreviewReference>(ParameterView.FromDictionary(new Dictionary<string, object> {
                [nameof(PreviewReference.Width)] = int.TryParse(context.Request.Query["w"], out var width) ? Math.Clamp(width, 100, 4096) : 660,
                [nameof(PreviewReference.Height)] = int.TryParse(context.Request.Query["h"], out var height) ? Math.Clamp(height, 100, 4096) : 650,
                [nameof(PreviewReference.Empty)] = context.Request.Query.ContainsKey("empty"), [nameof(PreviewReference.Busy)] = context.Request.Query.ContainsKey("busy"),
                [nameof(PreviewReference.Original)] = context.Request.Query.ContainsKey("original"), [nameof(PreviewReference.Color)] = context.Request.Query.ContainsKey("color") }));
            return preview.ToHtmlString();
        }
        var rendered = await renderer.RenderComponentAsync<Reference>(ParameterView.FromDictionary(new Dictionary<string, object> {
            [nameof(Reference.Scope)] = new Dictionary<string, object> { [scope] = "" }, [nameof(Reference.Draft)] = draft,
            [nameof(Reference.Busy)] = context.Request.Query.ContainsKey("busy"), [nameof(Reference.Pending)] = context.Request.Query.ContainsKey("pending"), [nameof(Reference.Results)] = results }));
        return rendered.ToHtmlString();
    });
    var inspectorOnly = context.Request.Query.ContainsKey("inspector");
    var themeStyles = await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<MAppThemeStylesheet>()).ToHtmlString());
    return Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版桌面视觉参照</title>" +
        "<link rel='stylesheet' href='/host/css/app.css'><link rel='stylesheet' href='/_content/Masa.Blazor/css/masa-blazor.min.css'>" +
        "<link rel='stylesheet' href='/original-scoped.css'><link rel='stylesheet' href='/host/css/google.css'>" +
        "<link rel='stylesheet' href='/_content/Watermark.Razor/css/wm-toast.css'><link rel='stylesheet' href='/host/css/windows.css'>" +
        themeStyles + "<style>.m-application,.m-application--wrap{height:100%;min-height:0!important}.reference-rail{background:#fff}.reference-library{background:#f7f8fa}.reference-preview{background:#edf0f4}" +
        (inspectorOnly ? ".main-workspace{display:block!important}.reference-rail,.reference-library,.reference-preview{display:none}" : "") +
        "</style></head><body>" + markup + "<script src='" + (context.Request.Query.ContainsKey("new-template-reference") ? "/new-template-measure.js" : context.Request.Query.ContainsKey("editor-select-reference") ? "/editor-select-measure.js" : context.Request.Query.ContainsKey("select-reference") ? "/select-measure.js" : context.Request.Query.ContainsKey("spinner-ms") ? "/spinner-measure.js" : context.Request.Query.ContainsKey("color-inspector") ? "/color-inspector-measure.js" : context.Request.Query.ContainsKey("multi-inspector") ? "/multi-inspector-measure.js" : context.Request.Query.ContainsKey("crop-inspector") ? "/crop-inspector-measure.js" : context.Request.Query.ContainsKey("sidebar") ? "/sidebar-measure.js" : context.Request.Query.ContainsKey("chrome") ? "/chrome-measure.js" : context.Request.Query.ContainsKey("preview") ? "/preview-measure.js" : "/measure.js") + "'></script></body></html>", "text/html");
});
await app.RunAsync("http://127.0.0.1:5127");
static string ColorInspectorBatch()=>"<!doctype html><html><head><meta charset='utf-8'><title>轻影原版调色参数测量</title></head><body><h2 id='status'>正在测量原版调色参数</h2><script>const cases="+System.Text.Json.JsonSerializer.Serialize(Watermark.Avalonia.Tests.DesktopColorInspectorSamples.Names)+";let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成 '+cases.length+' 个原版调色参数测量';return;}const name=cases[i++],parts=name.split('-');frame=document.createElement('iframe');frame.width=1280;frame.height=parts.at(-1);frame.style.border=0;frame.src='/?color-inspector&w='+parts.at(-2)+'&h='+parts.at(-1)+'&id=color-inspector-'+name+'&case='+name+(name.startsWith('scrolled')?'&scroll=bottom':'');document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-reference-measured')next();});next();</script></body></html>";
static string MultiInspectorBatch() => "<!doctype html><html><head><meta charset='utf-8'><title>轻影原版多帧参数测量</title></head><body><h2 id='status'>正在测量原版多帧参数</h2><script>const cases=[[\"default-310-740\",310,740,\"\"],[\"default-340-820\",340,820,\"\"],[\"default-420-1000\",420,1000,\"\"],[\"empty-310-600\",310,600,\"&empty\"],[\"empty-340-820\",340,820,\"&empty\"],[\"sky-340-820\",340,820,\"&sky\"],[\"unavailable-340-820\",340,820,\"&unavailable\"],[\"busy-340-820\",340,820,\"&busy\"],[\"many-310-600\",310,600,\"&many\"],[\"advanced-340-820\",340,820,\"&advanced\"],[\"advanced-310-1000\",310,1000,\"&sky&advanced\"],[\"scrolled-310-400\",310,400,\"&many&advanced&scroll=bottom\"]];let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成 '+cases.length+' 个原版多帧参数测量';return;}const[id,w,h,state]=cases[i++];frame=document.createElement('iframe');frame.width=1280;frame.height=h;frame.style.border=0;frame.src='/?multi-inspector&w='+w+'&h='+h+'&id=multi-inspector-'+id+state;document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-reference-measured')next();});next();</script></body></html>";
static string CropInspectorBatch() => "<!doctype html><html><head><meta charset='utf-8'><title>轻影原版裁切参数测量</title></head><body><h2 id='status'>正在测量原版裁切参数</h2><script>const cases=[['default-310-740',310,740,''],['default-340-820',340,820,''],['default-420-1000',420,1000,''],['short-310-400',310,400,''],['modified-340-820',340,820,'&modified'],['open-340-820',340,820,'&modified&expanded'],['open-310-600',310,600,'&modified&expanded'],['open-420-600',420,600,'&expanded'],['no-source-340-820',340,820,'&no-source']];let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成 '+cases.length+' 个原版裁切参数测量';return;}const[id,w,h,state]=cases[i++];frame=document.createElement('iframe');frame.width=1280;frame.height=h;frame.style.border=0;frame.src='/?crop-inspector&w='+w+'&h='+h+'&id=crop-inspector-'+id+state;document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-reference-measured')next();});next();</script></body></html>";
static string TemplateSidebarBatch() => "<!doctype html><html><head><meta charset='utf-8'><title>轻影原版模板侧栏测量</title></head><body><h2 id='status'>正在测量原版模板侧栏</h2><script>const cases=[['cards-260-600',260,600,''],['cards-300-600',300,600,''],['selected-300-600',300,600,'&selected'],['empty-260-400',260,400,'&empty'],['empty-300-600',300,600,'&empty'],['missing-260-600',260,600,'&missing'],['many-300-300',300,300,'&many'],['many-260-600',260,600,'&many']];let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成 '+cases.length+' 个原版模板侧栏测量';return;}const[id,w,h,state]=cases[i++];frame=document.createElement('iframe');frame.width=w;frame.height=h;frame.style.border=0;frame.src='/?sidebar&mode=Template&w='+w+'&h='+h+'&id=template-sidebar-'+id+state;document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-reference-measured')next();});next();</script></body></html>";
static string FindRepository()
{
    foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Watermark.sln")) && Directory.Exists(Path.Combine(directory.FullName, "Watermark.Win/wwwroot"))) return directory.FullName;
    throw new DirectoryNotFoundException("Run the reference fixture from the Watermark repository.");
}
static string PreviewBatch()
{
    var cases = new object[][]
    {
        ["empty-274-390",274,390,"&empty"], ["empty-421-390",421,390,"&empty"], ["empty-580-673",580,673,"&empty"],
        ["empty-660-650",660,650,"&empty"], ["empty-1024-700",1024,700,"&empty"],
        ["image-274-390",274,390,""], ["image-300-390",300,390,""], ["image-320-390",320,390,""],
        ["image-334-390",334,390,""], ["image-348-390",348,390,""], ["image-369-390",369,390,""],
        ["image-370-390",370,390,""], ["image-580-673",580,673,""], ["image-660-650",660,650,""],
        ["busy-660-650",660,650,"&busy"], ["original-660-650",660,650,"&original"], ["color-660-650",660,650,"&color"]
    };
    return "<!doctype html><html><head><meta charset='utf-8'><title>轻影原版预览状态测量</title></head><body><h2 id='status'>正在测量原版预览状态</h2><script>const cases=" + System.Text.Json.JsonSerializer.Serialize(cases) + ";let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成 '+cases.length+' 个原版预览状态测量';return;}const [id,w,h,state]=cases[i++];frame=document.createElement('iframe');frame.width=1280;frame.height=900;frame.style.border=0;frame.src='/?preview&w='+w+'&h='+h+'&id=preview-'+id+state;document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-reference-measured')next();});next();</script></body></html>";
}
static string ChromeBatch()
{
    var cases = new object[][] { ["rail-900",900,430,"&rail&viewport=900"], ["rail-1120",1120,430,"&rail&viewport=1120"], ["rail-1121",1121,430,"&rail&viewport=1121"], ["rail-1360",1360,430,"&rail&viewport=1360"], ["media-empty-274-126",1360,430,"&w=274&h=126&empty"], ["media-empty-660-126",1360,430,"&w=660&h=126&empty"], ["media-image-274-126",1360,430,"&w=274&h=126"], ["media-image-421-220",1360,430,"&w=421&h=220"], ["media-image-660-126",1360,430,"&w=660&h=126"], ["media-stars-274-220",1360,430,"&w=274&h=220&stars"], ["media-missing-421-96",1360,430,"&w=421&h=96&missing"] };
    return "<!doctype html><html><head><meta charset='utf-8'><title>轻影原版模式及素材栏测量</title></head><body><h2 id='status'>正在测量原版模式及素材栏</h2><script>const cases=" + System.Text.Json.JsonSerializer.Serialize(cases) + ";let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成 '+cases.length+' 个原版模式及素材栏测量';return;}const [id,w,h,state]=cases[i++];frame=document.createElement('iframe');frame.width=w;frame.height=h;frame.style.border=0;frame.src='/?chrome&id=chrome-'+id+state;document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-reference-measured')next();});next();</script></body></html>";
}
static string SidebarBatch()
{
    var cases = new object[][] { ["crop-260-600",260,600,"Crop",""], ["crop-300-600",300,600,"Crop",""], ["crop-300-300",300,300,"Crop",""], ["color-empty-260-600",260,600,"ColorGrade","&empty"], ["color-empty-300-600",300,600,"ColorGrade","&empty"], ["color-presets-260-600",260,600,"ColorGrade",""], ["color-selected-300-600",300,600,"ColorGrade","&selected"], ["color-reference-260-600",260,600,"ColorGrade","&reference&selected"], ["color-reference-300-400",300,400,"ColorGrade","&reference&selected&many"], ["multi-260-600",260,600,"MultiFrame",""], ["multi-300-260",300,260,"MultiFrame",""], ["multi-missing-300-600",300,600,"MultiFrame","&missing"] };
    return "<!doctype html><html><head><meta charset='utf-8'><title>轻影原版工作台侧栏测量</title></head><body><h2 id='status'>正在测量原版工作台侧栏</h2><script>const cases=" + System.Text.Json.JsonSerializer.Serialize(cases) + ";let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成 '+cases.length+' 个原版工作台侧栏测量';return;}const [id,w,h,mode,state]=cases[i++];frame=document.createElement('iframe');frame.width=1360;frame.height=900;frame.style.border=0;frame.src='/?sidebar&w='+w+'&h='+h+'&mode='+mode+'&id=sidebar-'+id+state;document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-reference-measured')next();});next();</script></body></html>";
}
public class UnusedReferenceColorEngine : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new InvalidOperationException("Static preview reference must not invoke the imaging pipeline.");
}
sealed class NoHaptics : IWMHapticFeedback { public void Perform() { } }
sealed class NoJs : IJSRuntime
{
    internal static TValue Empty<TValue>()=>typeof(TValue)==typeof(IJSObjectReference)?(TValue)(object)new NoJsReference():default!;
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(Empty<TValue>());
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken token, object?[]? args) => ValueTask.FromResult(Empty<TValue>());
}
sealed class NoJsReference:IJSObjectReference
{
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier,object?[]? args)=>ValueTask.FromResult(NoJs.Empty<TValue>());
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier,CancellationToken token,object?[]? args)=>ValueTask.FromResult(NoJs.Empty<TValue>());
    public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
}
sealed class LocalNavigation : NavigationManager
{
    public LocalNavigation() { Initialize("http://127.0.0.1:5127/", "http://127.0.0.1:5127/"); }
    protected override void NavigateToCore(string uri, bool forceLoad) { }
}

sealed class EmptyReferencePhotoPicker:IWMPhotoPicker
{
    public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken cancellationToken=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker)=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([]);
}
public class UnusedReferenceMarketplace:DispatchProxy
{
    protected override object? Invoke(MethodInfo? method,object?[]? args)=>throw new InvalidOperationException("Static reference must not invoke the marketplace or create templates.");
}
