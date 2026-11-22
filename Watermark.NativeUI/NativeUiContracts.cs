using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public enum NativeAccountMode { Login, Register, Recover, ChangePassword, Delete }

public sealed record NativeDiagnosticsServices(
    IWMImagingDiagnosticsService Capabilities,
    IWMWorkspaceTraceStore Traces,
    IWMDiagnosticReportExporter Reports);
