using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>Host policy exposed to presentation without depending on platform infrastructure.</summary>
public interface IWMHostCapabilities
{
    bool IsMacAppStore { get; }
    bool AllowsExternalMembershipPurchase => !IsMacAppStore;
}

public sealed class WMHostCapabilities(IClientInstance client) : IWMHostCapabilities
{
    public bool IsMacAppStore => client.IsMacAppStore;
}
