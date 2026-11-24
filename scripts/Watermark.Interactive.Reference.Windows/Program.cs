using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Wpf;

// Visible reference host only: loads unmodified original components from the
// local interactive reference server. It exposes no UI automation interface.
internal static class Program
{
    [STAThread] public static void Main()
    {
        var repository=FindRepository();var output=Path.Combine(repository,"artifacts/test-results");Directory.CreateDirectory(output);
        var app=new Application();
        app.DispatcherUnhandledException+=(_,e)=>Log("error",e.Exception.ToString());
        var profile=Environment.GetEnvironmentVariable("WM_REFERENCE_PROFILE")??Path.Combine(Path.GetTempPath(),"WatermarkOriginalWebView2");
        var browser=new WebView2{CreationProperties=new CoreWebView2CreationProperties{UserDataFolder=profile}};
        var address=new TextBox{Text="http://127.0.0.1:5128/text-content-compare",MinWidth=600,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(6),Padding=new Thickness(5),FontSize=12};
        var go=new Button{Content="打开本地参照",Margin=new Thickness(0,6,6,6),Padding=new Thickness(8,2,8,2)};
        var bar=new DockPanel();DockPanel.SetDock(go,Dock.Right);bar.Children.Add(go);bar.Children.Add(address);
        var root=new DockPanel();DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);root.Children.Add(browser);
        void Navigate()
        {
            if(Uri.TryCreate(address.Text,UriKind.Absolute,out var uri)&&uri.Scheme=="http"&&uri.Host=="127.0.0.1"&&uri.Port==5128)browser.Source=uri;
            else address.Text="http://127.0.0.1:5128/text-content-compare";
        }
        go.Click+=(_,_)=>Navigate();address.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter){Navigate();e.Handled=true;}};
        browser.CoreWebView2InitializationCompleted+=(_,e)=>Log("init",e.IsSuccess+" "+e.InitializationException);
        browser.NavigationCompleted+=(_,e)=>Log("navigation",e.IsSuccess+" "+e.WebErrorStatus);
        Navigate();
        var window=new Window{Title="轻影原版 WebView2 参照（隔离数据）",Width=1100,Height=850,Left=80,Top=80,Content=root};
        window.Closed+=(_,_)=>{browser.Dispose();Log("closed","");};app.Run(window);
        void Log(string stage,string value)=>File.AppendAllText(Path.Combine(output,"original-webview-reference.log"),DateTimeOffset.Now+" "+stage+" "+value+Environment.NewLine);
    }
    private static string FindRepository()
    {
        for(var d=new DirectoryInfo(Environment.CurrentDirectory);d is not null;d=d.Parent)if(File.Exists(Path.Combine(d.FullName,"Watermark.sln")))return d.FullName;
        for(var d=new DirectoryInfo(AppContext.BaseDirectory);d is not null;d=d.Parent)if(File.Exists(Path.Combine(d.FullName,"Watermark.sln")))return d.FullName;
        var builtAt=System.Reflection.Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute),false).Cast<System.Reflection.AssemblyMetadataAttribute>().SingleOrDefault(a=>a.Key=="WatermarkReferenceRepository")?.Value;
        if(builtAt is not null&&File.Exists(Path.Combine(builtAt,"Watermark.sln")))return Path.GetFullPath(builtAt);
        throw new DirectoryNotFoundException("请从 Watermark 仓库运行原版参照宿主。");
    }
}
