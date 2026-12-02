using System.Text;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

/// <summary>Existing desktop release channels and URL validation, consumed by the shared update service.</summary>
public sealed class NativeDesktopUpdateHost(
    IWMExternalActionService external,
    string? channel = null,
    Version? version = null,
    Func<string, Task<API<WMClientVersion>>>? query = null) : IWMAppUpdateHost
{
    public bool IsMacAppStore => false;
    public Version GetVersion() => version ?? typeof(App).Assembly.GetName().Version ?? new Version(1, 0);
    public string UpdateVersion { get; private set; } = "";
    public string UpdateMessage { get; private set; } = "";
    public string LinkPath { get; private set; } = "";
    public async Task<bool> CheckUpdate()
    {
        var client = channel ?? (OperatingSystem.IsWindows() ? "WatermarkV3" : OperatingSystem.IsMacOS() ? "WatermarkMac" : "WatermarkLinux");
        var url = APIHelper.HOST + "/api/CloudSync/GetVersion?Client=" + Uri.EscapeDataString(client);
        var response = query is not null ? await query(url) : await Connections.HttpGetAsync<WMClientVersion>(url, Encoding.UTF8);
        LinkPath = "";
        if (response?.success != true) throw new InvalidOperationException(response?.message?.content ?? "更新服务暂时不可用。");
        if (!Version.TryParse(response.data?.VERSION, out var available)) throw new InvalidOperationException("更新服务返回了无效的版本信息。");
        UpdateVersion = response.data!.VERSION; UpdateMessage = response.data.MEMO ?? "";
        if (available <= GetVersion()) return false;
        if (!Uri.TryCreate(response.data.PATH, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new InvalidOperationException("更新服务返回了无效的下载地址。");
        LinkPath = uri.AbsoluteUri; return true;
    }
    public async Task Update(Action<long, long> progress)
    {
        if (string.IsNullOrWhiteSpace(LinkPath)) throw new InvalidOperationException("请先检查并确认有可用的新版本。");
        await external.OpenUrlAsync(LinkPath); progress(1, 1);
    }
}
