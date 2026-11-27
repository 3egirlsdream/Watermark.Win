using System.Reflection;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace InteractiveReference;

internal sealed class ReferenceSettings : IWMAccountService, IWMAppSettingsService, IWMCacheMaintenanceService,
    IWMAppUpdateService, IWMExternalActionService
{
    private WMAppSettingsState preferences = new(true, 2, 4, true);
    public WMAccountState Account { get; private set; } = new(false, null, "轻影用户", null, null, false, 0, null);
    public WMUpdateState Update { get; private set; } = new("1.2.26");
    public bool MeasureAccountInteraction { get; set; }
    WMAccountState IWMAccountService.State => Account;
    WMUpdateState IWMAppUpdateService.State => Update;
    event Action? IWMAccountService.Changed { add { } remove { } }
    event Action? IWMAppUpdateService.Changed { add { } remove { } }

    public static void Register(IServiceCollection services)
    {
        services.AddScoped<ReferenceSettings>();
        services.AddScoped<IWMAccountService>(provider => provider.GetRequiredService<ReferenceSettings>());
        services.AddScoped<IWMAppSettingsService>(provider => provider.GetRequiredService<ReferenceSettings>());
        services.AddScoped<IWMCacheMaintenanceService>(provider => provider.GetRequiredService<ReferenceSettings>());
        services.AddScoped<IWMAppUpdateService>(provider => provider.GetRequiredService<ReferenceSettings>());
        services.AddScoped<IWMExternalActionService>(provider => provider.GetRequiredService<ReferenceSettings>());
        services.AddSingleton(DispatchProxy.Create<IClientInstance, SettingsClient>());
    }

    public void Initialize(bool signedIn, bool updateAvailable)
    {
        if (signedIn) Account = new(true, "sample", "摄影师", "fixture@example.test", null, false, 0, null);
        if (updateAvailable) Update = Update with { HasChecked = true, UpdateAvailable = true, AvailableVersion = "1.2.27", Message = "发现新版本" };
    }

    public Task<WMAppSettingsState> LoadAsync(CancellationToken token = default) => Task.FromResult(preferences);
    public Task<WMAppSettingsState> UpdateAsync(bool enhancedExif, int maximumThreads, CancellationToken token = default) =>
        Task.FromResult(preferences = preferences with { EnhancedExif = enhancedExif, MaximumThreads = maximumThreads });
    public Task<WMCacheSummary> MeasureAsync(CancellationToken token = default) => Task.FromResult(new WMCacheSummary(1024, 2048, 3072));
    public Task<WMUpdateState> CheckAsync(CancellationToken token = default) => Task.FromResult(Update);
    public Task RefreshAsync(CancellationToken token = default) => Task.CompletedTask;

    public Task SignOutAsync() => throw Unsupported();
    public Task<WMAccountResult> LoginAsync(WMLoginRequest request, CancellationToken token) => AccountInteractionAsync(false, token);
    public Task<WMAccountResult> RegisterAsync(WMRegisterRequest request, CancellationToken token) => throw Unsupported();
    public Task<WMAccountResult> RecoverPasswordAsync(WMRecoverPasswordRequest request, CancellationToken token) => throw Unsupported();
    public Task<WMAccountResult> ChangePasswordAsync(WMChangePasswordRequest request, CancellationToken token) => throw Unsupported();
    public Task<WMAccountResult> DeleteAccountAsync(WMDeleteAccountRequest request, CancellationToken token) => throw Unsupported();
    public Task<WMAccountResult> SendVerificationCodeAsync(string email, CancellationToken token) => AccountInteractionAsync(true, token);
    public Task SetPrivacyConsentAsync(bool accepted, CancellationToken token = default) => throw Unsupported();
    public Task RevokePrivacyConsentAsync(CancellationToken token = default) => throw Unsupported();
    public Task<WMCacheResult> ClearAsync(WMCacheArea area, CancellationToken token = default) => throw Unsupported();
    public Task<WMResourceResult> StartUpdateAsync(CancellationToken token = default) => throw Unsupported();
    public Task OpenUrlAsync(string url) => throw Unsupported();
    public Task CopyTextAsync(string text) => throw Unsupported();

    private async Task<WMAccountResult> AccountInteractionAsync(bool verificationCode, CancellationToken token)
    {
        if (!MeasureAccountInteraction) throw Unsupported();
        await Task.Delay(TimeSpan.FromSeconds(4), token);
        return new WMAccountResult(verificationCode, verificationCode ? "模拟验证码已发送。" : "模拟登录验证失败。");
    }

    private static NotSupportedException Unsupported() => new("The desktop settings reference uses synthetic state only.");
}

public class SettingsClient : DispatchProxy
{
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
    {
        "get_IsMacAppStore" => false,
        "GetWMDesignFunc" => Task.FromResult(new WMDesignFunc()),
        _ => throw new NotSupportedException(method?.Name)
    };
}
