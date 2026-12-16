using System.Text;
using Android.Runtime;
using Avalonia.Threading;
using Watermark.Razor.Workspace;
using Watermark.MobileUI.Platform;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Mobile;

internal static class AndroidHostIdentity
{
    public static Version Version
    {
        get
        {
            var context = global::Android.App.Application.Context;
#pragma warning disable CA1422
            var name = context.PackageManager?.GetPackageInfo(context.PackageName!, 0)?.VersionName;
#pragma warning restore CA1422
            return System.Version.TryParse(name, out var version) ? version : typeof(AndroidHostIdentity).Assembly.GetName().Version ?? new Version();
        }
    }
    public static string Key()
    {
        var id = global::Android.Provider.Settings.Secure.GetString(global::Android.App.Application.Context.ContentResolver, global::Android.Provider.Settings.Secure.AndroidId);
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidOperationException("无法读取 Android 设备标识。");
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(id.Replace("-", "", StringComparison.Ordinal) + "CATLNMSL")).Replace("-", "", StringComparison.Ordinal);
    }
}
internal sealed class AndroidHapticFeedback : IWMHapticFeedback
{
    public void Perform() { var activity = MainActivity.Instance; activity?.RunOnUiThread(() => activity.Window?.DecorView?.PerformHapticFeedback(global::Android.Views.FeedbackConstants.ContextClick)); }
}
internal sealed class AndroidAlipayLauncher : IWMAlipayAppLauncher
{
    private const string BridgeClassName = "com.top.thankful.watermark.nativeui.AlipayBridge";
    private const string PayMethodName = "payV2";
    private const string PayMethodSignature = "(Landroid/app/Activity;Ljava/lang/String;)Ljava/lang/String;";
    private const char ResultSeparator = '\u001f';

    public Task<WMAlipayAppLaunchResult> LaunchAsync(string orderInfo, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(orderInfo)) return Task.FromResult(new WMAlipayAppLaunchResult("INVALID_ORDER", "支付宝订单信息为空"));
        var activity = MainActivity.Require();
        return Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            using var bridgeClass = Java.Lang.Class.ForName(BridgeClassName, true, activity.ClassLoader)
                ?? throw new InvalidOperationException("无法加载支付宝支付桥接类。");
            var methodId = JNIEnv.GetStaticMethodID(bridgeClass.Handle, PayMethodName, PayMethodSignature);
            var orderRef = JNIEnv.NewString(orderInfo);
            try
            {
                var resultRef = JNIEnv.CallStaticObjectMethod(
                    bridgeClass.Handle,
                    methodId,
                    new JValue(activity.Handle),
                    new JValue(orderRef));
                var payload = JNIEnv.GetString(resultRef, JniHandleOwnership.TransferLocalRef);
                return ParseResult(payload);
            }
            finally
            {
                JNIEnv.DeleteLocalRef(orderRef);
            }
        }, token);
    }

    internal static WMAlipayAppLaunchResult ParseResult(string? payload)
    {
        if (payload is null) return new WMAlipayAppLaunchResult("UNKNOWN", "支付宝未返回支付状态");
        var separator = payload.IndexOf(ResultSeparator);
        if (separator < 0)
            return new WMAlipayAppLaunchResult(string.IsNullOrWhiteSpace(payload) ? "UNKNOWN" : payload, "");
        var status = payload[..separator];
        var memo = payload[(separator + 1)..];
        return new WMAlipayAppLaunchResult(string.IsNullOrWhiteSpace(status) ? "UNKNOWN" : status, memo);
    }
}
internal sealed class AndroidUpdateHost : IWMAppUpdateHost
{
    private const string UpdateChannel = "WatermarkAndroidArm64";
    private readonly Watermark.Avalonia.Mobile.UpgradeService installer = new();
    public bool IsMacAppStore => false;
    public Version GetVersion() => AndroidHostIdentity.Version;
    public string UpdateVersion { get; private set; } = "";
    public string UpdateMessage { get; private set; } = "";
    public string LinkPath { get; private set; } = "";
    public async Task<bool> CheckUpdate()
    {
        var result = await Connections.HttpGetAsync<WMClientVersion>(APIHelper.HOST + "/api/CloudSync/GetVersion?Client=" + UpdateChannel, Encoding.UTF8);
        LinkPath = "";
        UpdateVersion = "";
        UpdateMessage = "";
        if (result?.success != true) throw new InvalidOperationException(result?.message?.content ?? "更新服务暂时不可用。");
        if (result.data is null) return false;
        if (!Version.TryParse(result.data.VERSION, out var version)) throw new InvalidOperationException("更新服务返回了无效的版本信息。");
        UpdateVersion = result.data.VERSION; UpdateMessage = result.data.MEMO ?? "";
        if (version <= GetVersion()) return false;
        if (!Uri.TryCreate(result.data.PATH, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) throw new InvalidOperationException("更新服务返回了无效的下载地址。");
        LinkPath = uri.AbsoluteUri; return true;
    }
    public Task Update(Action<long, long> progress) => Update(progress, CancellationToken.None);

    public async Task Update(Action<long, long> progress, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(LinkPath)) throw new InvalidOperationException("请先检查并确认有可用的新版本。");
        token.ThrowIfCancellationRequested();
        Global.APK = DateTime.Now.ToString("yyyyMMddHHmmss") + ".apk";
        await installer.DownloadFileAsync(LinkPath, progress, token);
        token.ThrowIfCancellationRequested();
        await Dispatcher.UIThread.InvokeAsync(installer.InstallNewVersion);
    }
}

internal sealed class AndroidSystemAppearance : IWMSystemAppearance
{
    private bool darkSystemBar;

    public void SetWorkspaceActive(bool active) => SetGalleryAppearance(active, false);

    public void SetGalleryAppearance(bool immersive, bool darkTheme)
    {
        darkSystemBar = immersive || darkTheme;
        Apply();
    }

    public void Apply()
    {
        if (MainActivity.Instance is not { } activity) return;
        activity.SetLightStatusBar(!darkSystemBar);
    }
}

internal sealed class AndroidMemoryPressureService : IMobileMemoryPressureService
{
    public event Action<MobileMemoryPressureLevel>? PressureChanged;

    public void Report(global::Android.Content.TrimMemory level)
    {
        // UI-hidden (20) describes visibility. Running-critical (15) and
        // the background moderate/complete levels (60/80) require stronger trimming.
        var value = (int)level;
        if (value is < 5 or 20) return;
        PressureChanged?.Invoke(value is 15 or >= 60
            ? MobileMemoryPressureLevel.Critical : MobileMemoryPressureLevel.Moderate);
    }
}
