using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public static class NativeDiagnosticsFormatting
{
    public static string FormatBytes(long value) => value <= 0 ? "未知" : value >= 1024L * 1024 * 1024 ? $"{value / 1024d / 1024d / 1024d:0.0} GB" : $"{value / 1024d / 1024d:0} MB";
    public static string FeatureName(WMImagingFeature feature) => feature switch { WMImagingFeature.Raw => "RAW 单图", WMImagingFeature.StarTrail => "星轨合成", WMImagingFeature.MultiFrame => "多帧降噪 / 静态星空", WMImagingFeature.Png16 => "16 位 PNG", WMImagingFeature.Tiff16 => "16 位 TIFF", _ => feature.ToString() };
    public static string FeatureIcon(WMImagingFeature feature) => feature switch { WMImagingFeature.Raw => "aperture", WMImagingFeature.StarTrail => "moon-stars", WMImagingFeature.MultiFrame => "stack", WMImagingFeature.Png16 => "image", WMImagingFeature.Tiff16 => "file-image", _ => "flask" };
    public static string FeatureDescription(WMImagingCapabilityStatus status) => status.IsAvailable ? "当前安装包和设备检查均已通过" : status.UnavailableReason ?? "当前版本尚未开放";
    public static string Metric(WMWorkspaceTraceEvent trace, WMWorkspaceMetricStage stage) => $"{trace.Calls.GetValueOrDefault(stage)} 次 / {trace.DurationMilliseconds.GetValueOrDefault(stage):0} ms";
}
