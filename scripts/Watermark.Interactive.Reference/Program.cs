using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.FileProviders;
using Watermark.Razor.Components;
using Watermark.Razor.Components.Compatibility;
using Watermark.Razor.Workspace;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;
using InteractiveReference;

var repository=FindRepository();var builder=WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddWatermarkMasaBlazor();builder.Services.AddSingleton<IWMPhotoPicker,ReferencePicker>();
builder.Services.AddSingleton(DispatchProxy.Create<IWMTemplateMarketplaceService,ReferenceMarket>());
builder.Services.AddScoped<IComponentActivator,ReferenceActivator>();
builder.Services.AddSingleton<ReferenceTemplateLibrary>();
builder.Services.AddSingleton(services=>services.GetRequiredService<ReferenceTemplateLibrary>().Library);
builder.Services.AddScoped<IWMResourceLibraryService,ReferenceResources>();
builder.Services.AddSingleton<IWMPosterAssetLibrary,ReferencePosterAssets>();
builder.Services.AddScoped<WMTemplateMarketFeedStore>();
builder.Services.AddScoped<IWMAdminDashboardService>(services =>
{
    var navigation = services.GetRequiredService<NavigationManager>();
    return new Uri(navigation.Uri).AbsolutePath == "/desktop-admin" ? new ReferenceDashboard(navigation) : new ReferenceMarketAdmin(navigation);
});
ReferenceSettings.Register(builder.Services);
builder.Services.AddScoped<IWMMembershipService, ReferenceMembership>();
builder.Services.AddSingleton<IWMEditorInteractionProfileProvider, ReferenceCanvasProfile>();
builder.Services.AddSingleton<IWMHapticFeedback, ReferenceCanvasHaptics>();
builder.Services.AddScoped(_ => new WMNativeWorkspaceHost(Path.Combine(Path.GetTempPath(), "watermark-designer-reference", Guid.NewGuid().ToString("N"))));
builder.Services.AddScoped(services => services.GetRequiredService<WMNativeWorkspaceHost>().Controller);
builder.Services.AddSingleton(services => services.GetRequiredService<ReferenceTemplateLibrary>().PreviewTransport);
builder.Services.AddScoped<IWMWorkspacePerformanceCounters, WMWorkspacePerformanceCounters>();
builder.Services.AddScoped<IWMObjectUrlRegistry>(services => new WMObjectUrlRegistry(
    services.GetRequiredService<IWMObjectUrlBackend>(), services.GetRequiredService<IWMWorkspacePerformanceCounters>()));
builder.Services.AddScoped<WMTemplateStore>();
builder.Services.AddScoped(services => new WMTemplateDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()), services.GetRequiredService<IWMObjectUrlRegistry>()));
Global.DeviceType=DeviceType.Win;
var referenceFonts=Path.Combine(repository,"artifacts/interactive-reference-fonts");Directory.CreateDirectory(referenceFonts);Global.AppPath.FontFolder=referenceFonts+Path.DirectorySeparatorChar;
Global.AppPath.TemplatesFolder = Path.Combine(repository, "artifacts", "interactive-reference-templates");
var app=builder.Build();
void Static(string prefix,string path)=>app.UseStaticFiles(new StaticFileOptions{RequestPath=prefix,FileProvider=new PhysicalFileProvider(path)});
Static("/host",Path.Combine(repository,"Watermark.Win/wwwroot"));
Static("/_content/Watermark.Razor",Path.Combine(repository,"Watermark.Razor/wwwroot"));
Static("/_content/Masa.Blazor",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".nuget/packages/masa.blazor/1.11.9/staticwebassets"));
app.MapGet("/template-library-preview/{key:guid}",(Guid key,ReferenceTemplateLibrary fixture)=>
    fixture.OpenPreview(key) is { } preview ? Results.Stream(preview,"image/jpeg") : Results.NotFound());
app.MapGet("/designer-asset-preview", () => Results.Bytes(ReferencePosterAssets.Preview, "image/png"));
app.MapGet("/original-scoped.css",()=>Results.File(Path.Combine(repository,"Watermark.Razor/obj/Release/net10.0/scopedcss/projectbundle/Watermark.Razor.bundle.scp.css"),"text/css"));
app.MapGet("/live-measure.js",()=>Results.File(Path.Combine(repository,"scripts/Watermark.Interactive.Reference/live-measure.js"),"text/javascript"));
app.MapGet("/inspector-resource-measure.js",()=>Results.File(Path.Combine(repository,"scripts/Watermark.Interactive.Reference/inspector-resource-measure.js"),"text/javascript"));
app.MapGet("/inspector-slot-measure.js",()=>Results.File(Path.Combine(repository,"scripts/Watermark.Interactive.Reference/inspector-slot-measure.js"),"text/javascript"));
app.MapGet("/inspector-layout-measure.js",()=>Results.File(Path.Combine(repository,"scripts/Watermark.Interactive.Reference/inspector-layout-measure.js"),"text/javascript"));
app.MapGet("/text-content-measure.js",()=>Results.File(Path.Combine(repository,"scripts/Watermark.Interactive.Reference/text-content-measure.js"),"text/javascript"));
app.MapGet("/layer-tree-measure.js",()=>Results.File(Path.Combine(repository,"scripts/Watermark.Interactive.Reference/layer-tree-measure.js"),"text/javascript"));
app.MapGet("/template-library-measure.js",()=>Results.File(Path.Combine(repository,"scripts/Watermark.Interactive.Reference/template-library-measure.js"),"text/javascript"));
app.MapGet("/template-market-measure.js", () => Results.File(Path.Combine(repository, "scripts/Watermark.Interactive.Reference/template-market-measure.js"), "text/javascript"));
app.MapGet("/desktop-settings-measure.js", () => Results.File(Path.Combine(repository, "scripts/Watermark.Interactive.Reference/desktop-settings-measure.js"), "text/javascript"));
app.MapGet("/desktop-account-measure.js", () => Results.File(Path.Combine(repository, "scripts/Watermark.Interactive.Reference/desktop-account-measure.js"), "text/javascript"));
app.MapGet("/desktop-membership-measure.js", () => Results.File(Path.Combine(repository, "scripts/Watermark.Interactive.Reference/desktop-membership-measure.js"), "text/javascript"));
app.MapGet("/desktop-admin-measure.js", () => Results.File(Path.Combine(repository, "scripts/Watermark.Interactive.Reference/desktop-admin-measure.js"), "text/javascript"));
app.MapGet("/template-market-stripes.svg", () => Results.Content("""
    <svg xmlns="http://www.w3.org/2000/svg" width="240" height="180" viewBox="0 0 240 180">
      <pattern id="stripes" width="32" height="180" patternUnits="userSpaceOnUse">
        <rect width="32" height="180" fill="white"/><rect width="16" height="180" fill="black"/>
      </pattern><rect width="240" height="180" fill="url(#stripes)"/>
    </svg>
    """, "image/svg+xml"));
app.MapGet("/template-market-compare", () => Results.Content("""
    <!doctype html><meta charset="utf-8"><title>轻影原版模板市场测量</title>
    <p id="status">正在测量模板市场</p><script>
    const cases = [[900,'compact'],[1040,'boundary&search=true'],[1041,'above'],[1280,'wide&admin=true'],[900,'empty&empty=true']];
    let frame;
    function next() {
        frame?.remove();
        const current = cases.shift();
        if (!current) { document.getElementById('status').textContent = '已完成原版模板市场测量'; return; }
        frame = document.createElement('iframe');
        frame.width = current[0];
        frame.height = 720;
        frame.style.border = 0;
        frame.src = '/template-market?measure=' + current[1];
        document.body.appendChild(frame);
    }
    window.addEventListener('message', event => {
        if (event.origin === location.origin && event.source === frame?.contentWindow && event.data === 'market-measured') next();
    });
    next();
    </script>
    """, "text/html"));
app.MapPost("/template-market-measure/{variant}", async (string variant, HttpContext context) =>
{
    if (variant is not ("compact" or "boundary" or "above" or "wide" or "empty" or "motion")) return Results.BadRequest();
    using var json = await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body);
    await File.WriteAllTextAsync(Path.Combine(repository, $"artifacts/test-results/original-template-market-{variant}.json"), json.RootElement.GetRawText());
    return Results.Ok();
});
app.MapGet("/resource-library-measure.js",()=>Results.File(Path.Combine(repository,"scripts/Watermark.Interactive.Reference/resource-library-measure.js"),"text/javascript"));
app.MapGet("/resource-library-compare",()=>Results.Content("<!doctype html><meta charset='utf-8'><title>轻影资源库参照</title><iframe src='/resource-library?measure=compact' width='900' height='762' style='border:0'></iframe><iframe src='/resource-library?measure=wide' width='1280' height='804' style='border:0'></iframe>","text/html"));
app.MapPost("/resource-library-measure/{variant}",async(string variant,HttpContext context)=>
{
    if(variant is not ("standard" or "wide" or "compact" or "empty"))return Results.BadRequest();
    using var json=await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body);
    await File.WriteAllTextAsync(Path.Combine(repository,"artifacts/test-results/original-resource-library-"+variant+".json"),json.RootElement.GetRawText());
    return Results.Ok();
});
app.MapGet("/auxiliary-shell-measure.js",()=>Results.File(Path.Combine(repository,"scripts/Watermark.Interactive.Reference/auxiliary-shell-measure.js"),"text/javascript"));
app.MapGet("/auxiliary-shell-compact",()=>Results.Content("<!doctype html><title>轻影功能中心窄窗参照</title><iframe src='/auxiliary-shell?measure=compact&amp;admin=true' width='900' height='700' style='border:0'></iframe>","text/html"));
app.MapPost("/auxiliary-shell-measure/{variant}",async(string variant,HttpContext context)=>
{
    if(variant is not ("wide" or "compact"))return Results.BadRequest();
    using var json=await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body);
    await File.WriteAllTextAsync(Path.Combine(repository,"artifacts/test-results/original-auxiliary-shell-"+variant+".json"),json.RootElement.GetRawText());
    return Results.Ok();
});
app.MapGet("/template-library-compact",()=>Results.Content("<!doctype html><title>轻影模板库窄窗参照</title><iframe src='/template-library?measure=compact' width='900' height='742' style='border:0'></iframe>","text/html"));
app.MapPost("/template-library-measure/{variant}",async(string variant,HttpContext context)=>
{
    if(variant is not ("wide" or "compact"))return Results.BadRequest();
    using var json=await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body);
    await File.WriteAllTextAsync(Path.Combine(repository,"artifacts/test-results/original-template-library-"+variant+".json"),json.RootElement.GetRawText());
    return Results.Ok();
});
app.MapPost("/layer-tree-measure", async (HttpContext context) =>
{
    using var trace = await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body);
    await File.WriteAllTextAsync(Path.Combine(repository, "artifacts/test-results/original-layer-tree-drag.json"), trace.RootElement.GetRawText());
    return Results.Ok();
});
app.MapGet("/text-segment-compare",()=>Results.Content("""
<!doctype html><meta charset="utf-8"><title>原版文字片段</title>
<p id="status">正在测量原版文字片段</p>
<script>
const source = new URLSearchParams(location.search).get('group') === 'sources';
const cases = source ? ['default', 'long', 'missing', 'single'] : ['literal', 'model', 'break', 'empty'];
let frame;
function next() {
    frame?.remove();
    if (!cases.length) {
        document.getElementById('status').textContent = '已完成四组原版文字片段测量';
        return;
    }
    frame = document.createElement('iframe');
    frame.width = 1280;
    frame.height = 850;
    frame.src = '/text-content?case=' + (source ? 'source-' : 'segment-') + cases.shift();
    document.body.appendChild(frame);
}
window.addEventListener('message', e => {
    if (e.origin === location.origin && e.source === frame?.contentWindow && e.data.type === 'wm-text-content-measured') next();
});
next();
</script>
""","text/html"));
app.MapGet("/text-content-compare",()=>Results.Content("""
<!doctype html><html><head><meta charset="utf-8"><title>轻影原版文字弹层测量</title></head>
<body><p id="status">正在测量文字弹层</p><script>
const responsive = new URLSearchParams(location.search).get('group') === 'responsive';
const previewWrap = new URLSearchParams(location.search).get('group') === 'preview-wrap';
const cases = previewWrap
    ? [['preview-single-final',1100,760], ['preview-double-final',1100,760], ['preview-triple-final',1100,760],
       ['preview-leading',1100,760], ['preview-interior',1100,760], ['preview-crlf',1100,760], ['preview-cr',1100,760],
       ['preview-space-after-break',1100,760], ['preview-break-only',1100,760], ['preview-word-wrap',900,670],
       ['preview-long-token',1100,760], ['preview-combined-narrow',640,650]]
    : responsive
    ? [['responsive-wide', 761, 600], ['responsive-boundary', 760, 600], ['responsive-narrow', 640, 500], ['responsive-library', 640, 500]]
    : [['large',1280,850], ['medium',900,600], ['short',1100,300], ['boundary',720,500], ['narrow',640,500]];
let i = 0, frame;
function next() {
    frame?.remove();
    if (i === cases.length) {
        document.getElementById('status').textContent = previewWrap ? '已完成十二组原版文字预览测量' : responsive ? '已完成四组原版断点测量' : '已完成五组原版文字弹层测量';
        return;
    }
    const [name, width, height] = cases[i++];
    frame = document.createElement('iframe');
    frame.width = width; frame.height = height; frame.style.border = 0;
    frame.src = '/text-content?case=' + name;
    document.body.appendChild(frame);
}
window.addEventListener('message', e => {
    if (e.origin === location.origin && e.source === frame.contentWindow && e.data.type === 'wm-text-content-measured') next();
});
next();
</script></body></html>
""","text/html"));
app.MapPost("/text-content-measure/{name}",async(string name,HttpContext context)=>
{
    if(!Regex.IsMatch(name,"^[a-z0-9-]{1,64}$"))return Results.BadRequest();
    using var json=await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body);
    await File.WriteAllTextAsync(Path.Combine(repository,"artifacts/test-results/original-text-content-"+name+".json"),json.RootElement.GetRawText());return Results.Ok();
});
app.MapGet("/designer-toolbar-measure.js",()=>Results.File(Path.Combine(repository,"scripts/Watermark.Interactive.Reference/designer-toolbar-measure.js"),"text/javascript"));
app.MapGet("/designer-toolbar-compare",()=>Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版设计器工具栏测量</title></head><body><p id='status'>正在测量原版设计器工具栏</p><script>const cases=[['desktop-clean',1280,{}],['desktop-dirty',1100,{dirty:true,undo:true}],['desktop-short',1000,{redo:true,zoom:.1}],['desktop-maximum',900,{undo:true,zoom:4}],['desktop-long',1100,{dirty:true,name:'用于检查长标题省略和居中的原版模板名称非常非常非常长'}],['desktop-saving',1100,{saving:true,dirty:true}],['desktop-instance',1100,{instance:true,zoom:1.21}]];let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成七组原版设计器工具栏测量';return;}const[name,width,args]=cases[i++];frame=document.createElement('iframe');frame.width=width;frame.height=200;frame.style.border=0;frame.src='/designer-toolbar?'+new URLSearchParams({case:name,name:'工具栏参照',zoom:1,...args});document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-toolbar-measured')next();});next();</script></body></html>","text/html"));
app.MapPost("/toolbar-measure/{name}",async(string name,HttpContext context)=>
{
 if(!Regex.IsMatch(name,"^[a-z0-9-]{1,64}$"))return Results.BadRequest();using var json=await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body);await File.WriteAllTextAsync(Path.Combine(repository,"artifacts/test-results/original-designer-toolbar-"+name+".json"),json.RootElement.GetRawText());return Results.Ok();
});
app.MapGet("/inspector-layout-compare",()=>Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版布局分组测量</title></head><body><p id='status'>正在测量原版布局分组</p><script>const cases=[['container-percent','container','percent',300,false],['container-auto','container','auto',300,false],['container-anchored','container','anchored',300,false],['flow','container','flow',300,false],['logo-wide','logo','percent',340,false],['text','text','percent',300,false],['line','line','percent',300,false],['locked','container','percent',300,true]];let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成八组原版布局分组测量';return;}const[name,kind,mode,width,locked]=cases[i++];frame=document.createElement('iframe');frame.width=1280;frame.height=1000;frame.style.border=0;frame.src='/inspector-layout?case='+name+'&kind='+kind+'&mode='+mode+'&width='+width+'&locked='+locked;document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-layout-measured')next();});next();</script></body></html>","text/html"));
app.MapPost("/layout-measure/{name}",async(string name,HttpContext context)=>
{
 if(!Regex.IsMatch(name,"^[a-z0-9-]{1,64}$"))return Results.BadRequest();using var json=await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body);await File.WriteAllTextAsync(Path.Combine(repository,"artifacts/test-results/original-inspector-layout-"+name+".json"),json.RootElement.GetRawText());return Results.Ok();
});
app.MapGet("/inspector-slot-compare",()=>Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版素材槽测量</title></head><body><p id='status'>正在测量原版素材槽</p><script>const cases=[['container-first','container',false,0,false],['container-middle','container',false,1,false],['container-last','container',false,2,false],['primary-first','container',true,0,false],['primary-middle','container',true,1,false],['primary-last','container',true,2,false],['logo-first','logo',true,0,false],['logo-last','logo',true,2,false],['locked','container',true,1,true]];let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成九组原版素材槽测量';return;}const[name,kind,primary,index,locked]=cases[i++];frame=document.createElement('iframe');frame.width=1280;frame.height=2600;frame.style.border=0;frame.src='/inspector-slots?case='+name+'&kind='+kind+'&primary='+primary+'&index='+index+'&locked='+locked;document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-slot-measured')next();});next();</script></body></html>","text/html"));
app.MapPost("/slot-measure/{name}",async(string name,HttpContext context)=>
{
    if(!Regex.IsMatch(name,"^[a-z0-9-]{1,64}$"))return Results.BadRequest();
    using var json=await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body);
    await File.WriteAllTextAsync(Path.Combine(repository,"artifacts/test-results/original-inspector-slot-"+name+".json"),json.RootElement.GetRawText());return Results.Ok();
});
app.MapGet("/inspector-color-measure.js",()=>Results.File(Path.Combine(repository,"scripts/Watermark.Interactive.Reference/inspector-color-measure.js"),"text/javascript"));
app.MapGet("/inspector-color-compare",()=>Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版桌面颜色测量</title></head><body><p id='status'>正在测量原版颜色组件</p><script>const cases=[['closed-alpha',265,'20406080',false,false],['open-alpha',265,'20406080',true,false],['closed-rgb',265,'123456',false,false],['open-wide',320,'2563EBFF',true,false],['open-locked',265,'2563EBFF',true,true],['empty',265,'',false,false],['invalid',265,'invalid',false,false],['open-zero',265,'ABCDEF00',true,false]];let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成八组原版颜色测量';return;}const[name,w,value,open,locked]=cases[i++];frame=document.createElement('iframe');frame.width=1280;frame.height=900;frame.style.border=0;frame.src='/inspector-color?case='+name+'&width='+w+'&value='+encodeURIComponent(value)+'&open='+open+'&locked='+locked;document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-color-measured')next();});next();</script></body></html>","text/html"));
app.MapPost("/color-measure/{name}",async(string name,HttpContext context)=>
{
    if(!Regex.IsMatch(name,"^[a-z0-9-]{1,64}$"))return Results.BadRequest();
    using var json=await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body);
    await File.WriteAllTextAsync(Path.Combine(repository,"artifacts/test-results/original-inspector-color-"+name+".json"),json.RootElement.GetRawText());return Results.Ok();
});
app.MapGet("/inspector-compare",()=>Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版桌面属性测量</title></head><body><p id='status'>正在测量原版桌面属性</p><script>const cases=[['canvas-empty','canvas',false,false],['canvas-filled','canvas',true,false],['container-empty','container',false,false],['container-filled','container',true,false],['container-locked','container',true,true],['logo-empty','logo',false,false],['logo-filled','logo',true,false]];let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成七组原版桌面属性测量';return;}const[name,kind,filled,locked]=cases[i++];frame=document.createElement('iframe');frame.width=1280;frame.height=900;frame.style.border=0;frame.src='/inspector-resources?case='+name+'&kind='+kind+'&filled='+filled+'&locked='+locked;document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-inspector-measured')next();});next();</script></body></html>","text/html"));
app.MapPost("/inspector-measure/{name}",async(string name,HttpContext context)=>
{
    if(!Regex.IsMatch(name,"^[a-z0-9-]{1,64}$"))return Results.BadRequest();
    using var json=await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body);
    await File.WriteAllTextAsync(Path.Combine(repository,"artifacts/test-results/original-inspector-resource-"+name+".json"),json.RootElement.GetRawText());return Results.Ok();
});
app.MapGet("/overlay-defaults",async(HttpContext context)=>
{
    await using var renderer=new Microsoft.AspNetCore.Components.Web.HtmlRenderer(context.RequestServices,context.RequestServices.GetRequiredService<ILoggerFactory>());
    var markup=await renderer.Dispatcher.InvokeAsync(async()=>(await renderer.RenderComponentAsync<Masa.Blazor.MOverlay>(ParameterView.FromDictionary(new Dictionary<string,object>{{"Value",true}}))).ToHtmlString());
    var dialogMarkup=await renderer.Dispatcher.InvokeAsync(async()=>(await renderer.RenderComponentAsync<Masa.Blazor.MDialog>(ParameterView.FromDictionary(new Dictionary<string,object>{{"Value",true}}))).ToHtmlString());
    return Results.Json(new{provenance="Server-rendered unmodified Masa.Blazor 1.11.9 MOverlay and MDialog with Value=true; inline defaults, not browser computed styles.",markup,dialogMarkup});
});
app.MapGet("/poster-assignment-markup",async(HttpContext context)=>
{
    await using var renderer=new Microsoft.AspNetCore.Components.Web.HtmlRenderer(context.RequestServices,context.RequestServices.GetRequiredService<ILoggerFactory>());
    return Results.Content(await renderer.Dispatcher.InvokeAsync(async()=>(await renderer.RenderComponentAsync<WMPosterPhotoAssignmentDialog>(ParameterView.FromDictionary(new Dictionary<string,object>{{"Sources",new IWMPhotoImportSource[]{new WMPhotoImportSource("first.png",_=>throw new InvalidOperationException()),new WMPhotoImportSource("second-with-a-long-name.png",_=>throw new InvalidOperationException())}},{"SlotCount",3}}))).ToHtmlString()),"text/html");
});
app.MapGet("/poster-assignment-measure.js", () =>
    Results.File(Path.Combine(repository, "scripts/Watermark.Interactive.Reference/poster-assignment-measure.js"), "text/javascript"));
app.MapGet("/desktop-dialog-compare",()=>Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版桌面弹层测量</title></head><body><p id='status'>正在测量桌面弹层</p><script>const cases=[['desktop-dialog-1280',1280,850],['desktop-dialog-900',900,600],['desktop-dialog-fixed',1280,850],['desktop-dialog-short',1280,300]];let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成四组原版桌面弹层测量';return;}const[name,w,h]=cases[i++];frame=document.createElement('iframe');frame.width=w;frame.height=h;frame.style.border=0;frame.src='/?quick&outer=desktop&case='+name;document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-live-measured')next();});next();</script></body></html>","text/html"));
app.MapGet("/outer-compare",()=>Results.Content("<!doctype html><html><head><meta charset='utf-8'><title>轻影原版弹窗外层测量</title></head><body><p id='status'>正在测量弹窗外层</p><script>const cases=[['mobile390',390,844,'mobile'],['mobile768',768,600,'mobile'],['mobile310',310,400,'mobile'],['desktop-short',1280,300,'desktop']];let i=0,frame;function next(){if(frame)frame.remove();if(i===cases.length){document.getElementById('status').textContent='已完成四组原版弹窗外层测量';return;}const[name,w,h,outer]=cases[i++];frame=document.createElement('iframe');frame.width=w;frame.height=h;frame.style.border=0;frame.src='/?quick&outer='+outer+'&case='+name;document.body.appendChild(frame);}window.addEventListener('message',e=>{if(e.origin===location.origin&&e.source===frame.contentWindow&&e.data.type==='wm-live-measured')next();});next();</script></body></html>","text/html"));
app.MapPost("/measure/{name}",async(string name,HttpContext context)=>
{
    if(!Regex.IsMatch(name,"^[a-z0-9-]{1,64}$"))return Results.BadRequest();
    using var json=await System.Text.Json.JsonDocument.ParseAsync(context.Request.Body);
    await File.WriteAllTextAsync(Path.Combine(repository,"artifacts/test-results/original-live-new-template-"+name+".json"),json.RootElement.GetRawText());return Results.Ok();
});
app.MapStaticAssets(Path.Combine(AppContext.BaseDirectory,"Watermark.Interactive.Reference.staticwebassets.endpoints.json"));
app.UseAntiforgery();app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
await app.RunAsync("http://127.0.0.1:5128");
static string FindRepository(){for(var d=new DirectoryInfo(Environment.CurrentDirectory);d is not null;d=d.Parent)if(File.Exists(Path.Combine(d.FullName,"Watermark.sln")))return d.FullName;throw new DirectoryNotFoundException();}
sealed class ReferencePicker:IWMPhotoPicker
{
    public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker)=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([new WMPhotoImportSource("sample-photo.jpg",_=>throw new InvalidOperationException("Reference must not read photos."))]);
}
public class ReferenceMarket : DispatchProxy
{
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
    {
        nameof(IWMTemplateMarketplaceService.CreateLocalAsync) => Task.FromResult(new WMLocalTemplateResult(WMTemplateMarketplaceStatus.Failed, Message: "模板创建失败。")),
        nameof(IWMTemplateMarketplaceService.SearchAsync) => Task.FromResult(Search((WMTemplateMarketplaceQuery)args![0]!)),
        nameof(IWMTemplateMarketplaceService.GetUploadDefaultsAsync) => Task.FromResult<WMTemplateUploadDefaults?>(new("夏日海报", "拍摄日期和相机信息", 5, "托管;海报")),
        nameof(IWMTemplateMarketplaceService.UploadLocalAsync) => TemplateUploadAsync(),
        _ => throw new InvalidOperationException("Reference must not contact the marketplace.")
    };

    private static async Task<WMTemplateMarketplaceResult> TemplateUploadAsync()
    {
        await Task.Delay(1500);
        return new(WMTemplateMarketplaceStatus.Failed, Message: "模板上传失败，请稍后重试。");
    }

    private static WMTemplateMarketplacePageResult Search(WMTemplateMarketplaceQuery query)
    {
        if (query.Keyword == "市场动效样本")
            return new(WMTemplateMarketplaceStatus.Succeeded, [new WMZipedTemplate
            {
                WatermarkId = "motion-fixture", Name = "市场动效样本", UserDisplayName = "轻影创作者", Visible = true,
                Src = "/template-market-stripes.svg"
            }]);
        var count = query.Category == WMTemplateMarketCategory.Popular ? 0 : string.IsNullOrEmpty(query.Keyword) ? 7 : 3;
        return new(WMTemplateMarketplaceStatus.Succeeded, Enumerable.Range(0, count).Select(i => new WMZipedTemplate
        {
            WatermarkId = $"fixture-{i}", Name = $"照片模板 {i + 1}", Recommend = i == 0,
            UserDisplayName = i == 0 ? "DFM Official" : "轻影创作者", DownloadTimes = 20 + i * 200,
            Visible = true,
            Src = i == 0 ? "" : "data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='160' height='120'%3E%3Crect width='160' height='120' fill='%2399aabb'/%3E%3C/svg%3E"
        }).ToArray());
    }
}

public sealed class ReferenceMarketAdmin(NavigationManager navigation) : IWMAdminDashboardService
{
    public bool IsAuthorized => new Uri(navigation.Uri).Query.Contains("admin=true", StringComparison.Ordinal);
    public string? LastError => null;
    public Task<DashboardOverview?> LoadAsync(DateTime startDate, DateTime endDate, bool forceRefresh = false, CancellationToken token = default) =>
        throw new InvalidOperationException("Reference must not load dashboard data.");
}
sealed class ReferenceActivator(IServiceProvider services):IComponentActivator
{
    public IComponent CreateInstance([System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)]Type type)
    {
        var component=(IComponent)ActivatorUtilities.CreateInstance(services,type);
        if(component is Watermark.Razor.Components.Mac.MacColorInput && services.GetRequiredService<NavigationManager>().Uri.Contains("open=true"))type.GetField("open",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(component,true);
        if(component is WMNewPosterTemplateDialog){var uri=services.GetRequiredService<NavigationManager>().Uri;type.GetField("templateName",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(component,uri.Contains("blank")?"":"测试模板");if(uri.Contains("desktop-dialog-fixed"))type.GetField("sizingMode",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(component,WMCanvasSizingMode.Fixed);}
        return component;
    }
}
