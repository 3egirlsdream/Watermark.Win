#nullable enable

using Watermark.Shared.Enums;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public sealed class WMExecutionProfileProvider(IWMImagingCapabilities capabilities) : IWMExecutionProfileProvider
{
    public WMOperationExecutionOptions GetInteractiveProfile()
    {
        var mobile = Global.DeviceType is DeviceType.Andorid or DeviceType.IOS;
        var memoryBudget = WMProcessingScheduler.GetDefaultMemoryBudget();
        return new WMOperationExecutionOptions
        {
            MaxConcurrentImages = mobile ? 1 : 2,
            MaxPixelWorkers = mobile ? Math.Max(1, Environment.ProcessorCount / 2) : Math.Max(1, Environment.ProcessorCount - 2),
            PreviewMaxEdge = 1600,
            PreviewRenderMaxEdge = 1600,
            PreviewAnalysisMaxEdge = 1024,
            PreviewDecodeConcurrency = mobile ? 1 : 2,
            PreviewCacheBudgetBytes = mobile
                ? 512L * 1024 * 1024
                : 4L * 1024 * 1024 * 1024,
            MemoryBudgetBytes = mobile ? Math.Max(64L * 1024 * 1024, (long)(memoryBudget * .7)) : memoryBudget
        }.Normalize();
    }

    public WMImagingCapabilities GetImagingCapabilities() => capabilities.Current;
}

