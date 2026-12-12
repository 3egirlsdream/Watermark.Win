using System.Text;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

/// <summary>Existing desktop release channels and URL validation, consumed by the shared update service.</summary>
public sealed class NativeDesktopUpdateHost(
    IWMExternalActionService external,
    string? channel = null,
    Version? version = null,
    Func<string, Task<API<WMClientVersion>>>? query = null,
    Func<string, Task>? windowsInstaller = null) : IWMAppUpdateHost
{
    private string Client => channel ?? (OperatingSystem.IsWindows() ? "WatermarkV3" : OperatingSystem.IsMacOS() ? "WatermarkMac" : "WatermarkLinux");
#if WM_MAC_APP_STORE
    internal static bool IsStoreBuild => true;
#else
    internal static bool IsStoreBuild => false;
#endif
    public bool IsMacAppStore => IsStoreBuild && OperatingSystem.IsMacOS();
    public Version GetVersion() => version ?? typeof(App).Assembly.GetName().Version ?? new Version(1, 0);
    public string UpdateVersion { get; private set; } = "";
    public string? UpdateCompletionMessage { get; private set; }
    public string UpdateMessage { get; private set; } = "";
    public string LinkPath { get; private set; } = "";
    public async Task<bool> CheckUpdate()
    {
        if (IsMacAppStore) return false;
        var url = APIHelper.HOST + "/api/CloudSync/GetVersion?Client=" + Uri.EscapeDataString(Client);
        var response = query is not null ? await query(url) : await Connections.HttpGetAsync<WMClientVersion>(url, Encoding.UTF8);
        if (response?.success != true) throw new InvalidOperationException(response?.message?.content ?? "更新服务暂时不可用。");
        if (!Version.TryParse(response.data?.VERSION, out var available)) throw new InvalidOperationException("更新服务返回了无效的版本信息。");
        if (available <= GetVersion())
        {
            UpdateVersion = response.data!.VERSION;
            UpdateMessage = response.data.MEMO ?? "";
            LinkPath = "";
            return false;
        }
        if (!Uri.TryCreate(response.data.PATH, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new InvalidOperationException("更新服务返回了无效的下载地址。");
        UpdateVersion = response.data!.VERSION;
        UpdateMessage = response.data.MEMO ?? "";
        LinkPath = uri.AbsoluteUri;
        return true;
    }
    public Task Update(Action<long, long> progress) => Update(progress, CancellationToken.None);

    public async Task Update(Action<long, long> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (IsMacAppStore)
        {
            await external.OpenUrlAsync("https://apps.apple.com/app/id6504527992");
            return;
        }
        if (string.IsNullOrWhiteSpace(LinkPath)) throw new InvalidOperationException("请先检查并确认有可用的新版本。");
#if !WM_MAC_APP_STORE
        if (Client == "WatermarkMac" && OperatingSystem.IsMacOS())
        {
            UpdateCompletionMessage = await Platforms.MacOS.MacSideloadUpdate.InstallAsync(LinkPath, UpdateVersion, progress, token)
                .ConfigureAwait(false);
            return;
        }
#endif
        if (Client == "WatermarkV3")
        {
            if (windowsInstaller is null)
                await Platforms.Windows.WindowsSideloadUpdate.StartAsync(UpdateVersion, progress, token).ConfigureAwait(false);
            else
                await windowsInstaller(UpdateVersion).ConfigureAwait(false);
            UpdateCompletionMessage = "已打开 Litograph 安装器，将更新到当前安装目录。";
        }
        else await external.OpenUrlAsync(LinkPath);
        progress(1, 1);
    }
}
