#nullable enable

using System.Text.Json.Serialization;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    NumberHandling = JsonNumberHandling.AllowReadingFromString,
    WriteIndented = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(WMWorkspaceSession))]
[JsonSerializable(typeof(WMWorkspaceTemplateSelection))]
[JsonSerializable(typeof(WMColorRecipe))]
internal partial class WMWorkspaceSessionJsonContext : JsonSerializerContext
{
}

[JsonSerializable(typeof(WMWorkspaceTemplateSelection))]
[JsonSerializable(typeof(WMDerivedMediaRequest))]
[JsonSerializable(typeof(WMPosterApplicationPlan))]
[JsonSerializable(typeof(WMPosterOutputPlan))]
[JsonSerializable(typeof(WMWorkspaceMultiFrameSelection))]
[JsonSerializable(typeof(WMExportRequest))]
[JsonSerializable(typeof(WMCollageSettings))]
[JsonSerializable(typeof(WMTemplateLayoutSnapshot))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(WMColorProgramFingerprint))]
[JsonSerializable(typeof(WMPosterExifEntry[]))]
internal partial class WMWorkspaceOperationJsonContext : JsonSerializerContext
{
}
