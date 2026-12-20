#nullable enable

using Watermark.Editor;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public enum WMValidationSeverity
{
    Warning,
    Error
}

public sealed record WMTemplateValidationError(
    string? ControlId,
    string Field,
    string Message,
    WMValidationSeverity Severity = WMValidationSeverity.Error);

public sealed class WMTemplateValidationException : Exception
{
    public WMTemplateValidationException(IReadOnlyList<WMTemplateValidationError> errors)
        : base(errors.FirstOrDefault()?.Message ?? "模板配置无效")
    {
        Errors = errors;
    }

    public IReadOnlyList<WMTemplateValidationError> Errors { get; }
}

public static class WMTemplateValidator
{
    private const double MinimumOffsetPercent = -500;
    private const double MaximumOffsetPercent = 500;
    private const double MinimumScale = 0.05;
    private const double MaximumScale = 20;
    private static readonly string[] PhotoMetadataNameHints =
    [
        "机型", "镜头", "相机", "曝光", "拍摄", "时间", "日期", "坐标", "位置", "地点",
        "编号", "期号", "画幅", "胶卷", "参数", "光圈", "快门", "焦距", "感光", "ISO"
    ];

    public static IReadOnlyList<WMTemplateValidationError> Validate(WMCanvas canvas, string templateDirectory) =>
        Validate(canvas, templateDirectory, normalizePoster: false);

    internal static IReadOnlyList<WMTemplateValidationError> ValidateForSave(WMCanvas canvas, string templateDirectory) =>
        Validate(canvas, templateDirectory, normalizePoster: true);

    private static IReadOnlyList<WMTemplateValidationError> Validate(WMCanvas canvas, string templateDirectory, bool normalizePoster)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentException.ThrowIfNullOrWhiteSpace(templateDirectory);
        if (canvas.LayoutSchemaVersion is < 0 or > WMLayoutMigration.CurrentSchemaVersion)
            return [new(canvas.ID, "LayoutSchemaVersion", $"不支持的模板布局版本 {canvas.LayoutSchemaVersion}。")];

        var errors = new List<WMTemplateValidationError>();
        var controls = ValidateHierarchy(canvas, errors);
        if (errors.Count == 0)
        {
            WMPosterTemplateMigration.UpgradeCodeConstructedLegacy(
                canvas,
                File.Exists(Path.Combine(templateDirectory, WMTemplateDocument.DefaultPhotoFileName)));
            if (normalizePoster) WMPosterTemplateMigration.Normalize(canvas);
            // Collage migration can split a photo frame and its decorations into separate roots.
            controls = ValidateHierarchy(canvas, errors);
        }

        var v2 = canvas.LayoutSchemaVersion >= WMLayoutMigration.CurrentSchemaVersion;
        if (v2)
            ValidateSiblingMetadata(canvas.Children ?? [], "0", errors);
        foreach (var (control, isRoot) in controls)
            ValidateControl(control, v2, isRoot, templateDirectory, errors);
        ValidateCanvasSizing(canvas, templateDirectory, errors);
        ValidatePrimaryViewport(canvas, errors);
        ValidateSheetPresentation(canvas, errors);
        ValidatePosterAssetManifest(canvas, templateDirectory, controls, v2, errors);

        if (!string.IsNullOrWhiteSpace(canvas.Path))
            ValidateImagePath(canvas.ID, "Path", canvas.Path, templateDirectory, false, errors);

        return errors;
    }

    private static void ValidateCanvasSizing(
        WMCanvas canvas,
        string templateDirectory,
        List<WMTemplateValidationError> errors)
    {
        var sizing = canvas.CanvasSizing;
        if (sizing is null || !Enum.IsDefined(sizing.Mode))
        {
            errors.Add(new(canvas.ID, "CanvasSizing.Mode", "画布尺寸策略无效。"));
            return;
        }

        if (sizing.Mode == WMCanvasSizingMode.Fixed
            && (sizing.ReferenceWidth is < 1 or > 32768
                || sizing.ReferenceHeight is < 1 or > 32768))
        {
            errors.Add(new(
                canvas.ID,
                "CanvasSizing",
                "固定画布参考宽高必须介于 1 和 32768 像素之间。"));
        }

        if (sizing.Mode != WMCanvasSizingMode.FollowPrimary) return;
        if (WMPosterAssetSlots.FindPrimary(canvas) is null)
        {
            errors.Add(new(canvas.ID, "PosterManifest.PrimaryAssetSlotId", "跟随主图画布必须声明主图槽。"));
            return;
        }

        var hasRuntimeDefault = !string.IsNullOrWhiteSpace(canvas.Path)
                                && File.Exists(canvas.Path);
        var hasStoredDefault = File.Exists(Path.Combine(templateDirectory, "default.jpg"));
        if (!hasRuntimeDefault && !hasStoredDefault)
        {
            errors.Add(new(
                canvas.ID,
                "Path",
                "跟随主图画布必须提供默认主图，才能在未选择照片时确定画布比例。"));
        }
    }

    private static void ValidatePosterAssetManifest(
        WMCanvas canvas,
        string templateDirectory,
        IReadOnlyList<(IWMControl Control, bool IsRoot)> controls,
        bool v2,
        List<WMTemplateValidationError> errors)
    {
        var manifest = canvas.PosterManifest;
        if (manifest?.Kind is { } kind && !Enum.IsDefined(kind))
            errors.Add(new(canvas.ID, "PosterManifest.Kind", "模板类型无效。"));
        var collageKind = manifest?.Kind == WMTemplateKind.Collage;
        var slots = manifest?.AssetSlots ?? [];
        var slotsById = new Dictionary<string, WMPosterAssetSlot>(StringComparer.Ordinal);
        foreach (var slot in slots)
        {
            if (string.IsNullOrWhiteSpace(slot.Id))
            {
                errors.Add(new(canvas.ID, "PosterManifest.AssetSlots", "可替换图片槽标识不能为空。"));
                continue;
            }
            if (!slotsById.TryAdd(slot.Id, slot))
                errors.Add(new(canvas.ID, "PosterManifest.AssetSlots", "可替换图片槽标识必须唯一。"));
            if (slot.AcceptedMediaTypes.Count == 0
                || slot.AcceptedMediaTypes.Any(type =>
                    string.IsNullOrWhiteSpace(type)
                    || !type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(new(
                    canvas.ID,
                    "PosterManifest.AssetSlots",
                    $"图片槽“{slot.Name}”必须声明至少一种 image/* 媒体类型。"));
            }
            if (!Enum.IsDefined(slot.Fit))
                errors.Add(new(canvas.ID, "PosterManifest.AssetSlots", $"图片槽“{slot.Name}”的裁切策略无效。"));
            if (!Enum.IsDefined(slot.Purpose))
                errors.Add(new(canvas.ID, "PosterManifest.AssetSlots", $"图片槽“{slot.Name}”的用途无效。"));
            if (slot.IsCollageFrame)
            {
                if (!collageKind)
                    errors.Add(new(canvas.ID, "PosterManifest.AssetSlots.IsCollageFrame", $"图片槽“{slot.Name}”标记了拼图照片框，但模板类型不是拼图。"));
                if (slot.Purpose != WMPosterAssetPurpose.Photo)
                    errors.Add(new(canvas.ID, "PosterManifest.AssetSlots.Purpose", $"拼图照片框“{slot.Name}”必须使用照片用途。"));
                if (slot.Fit == WMPosterAssetFit.Fill)
                    errors.Add(new(canvas.ID, "PosterManifest.AssetSlots.Fit", $"拼图照片框“{slot.Name}”建议使用裁切填满或全部显示模式。", WMValidationSeverity.Warning));
            }
            if (slot.ContainedPhotoView is { } view)
            {
                if (!double.IsFinite(view.Zoom) || view.Zoom is < 0.1 or > 32)
                    errors.Add(new(canvas.ID, "PosterManifest.AssetSlots.ContainedPhotoView", $"图片槽“{slot.Name}”的缩放倍率必须介于 0.1 和 32 之间。"));
                if (!double.IsFinite(view.CenterX) || !double.IsFinite(view.CenterY))
                    errors.Add(new(canvas.ID, "PosterManifest.AssetSlots.ContainedPhotoView", $"图片槽“{slot.Name}”的取景中心坐标必须是有限数值。"));
                else if (view.CenterX is < 0 or > 1 || view.CenterY is < 0 or > 1)
                    errors.Add(new(canvas.ID, "PosterManifest.AssetSlots.ContainedPhotoView", $"图片槽“{slot.Name}”的取景中心超出 [0, 1]，渲染时会夹紧至框内边界。", WMValidationSeverity.Warning));
                if (!slot.IsCollageFrame || slot.Fit != WMPosterAssetFit.Contain)
                    errors.Add(new(canvas.ID, "PosterManifest.AssetSlots.ContainedPhotoView", $"图片槽“{slot.Name}”的框内取景仅在拼图照片框且全部显示模式下生效。", WMValidationSeverity.Warning));
            }
            if (slot.Crop?.Settings is null
                && slot.Crop is not null
                && (!double.IsFinite(slot.Crop.AspectRatio)
                    || slot.Crop.AspectRatio < 0
                    || slot.Crop.AspectRatio > 10))
            {
                errors.Add(new(
                    canvas.ID,
                    "PosterManifest.AssetSlots",
                    $"图片槽“{slot.Name}”的裁剪比例无效。"));
            }
            if (slot.Crop?.Settings is null
                && slot.Crop is not null
                && (!double.IsFinite(slot.Crop.RotationDegrees)
                    || slot.Crop.RotationDegrees is < -30 or > 30))
            {
                errors.Add(new(
                    canvas.ID,
                    "PosterManifest.AssetSlots",
                    $"图片槽“{slot.Name}”的素材旋转角度必须在 -30° 到 30° 之间。"));
            }
            if (slot.Crop?.Settings is { } cropSettings
                && (!double.IsFinite(cropSettings.CenterX)
                    || cropSettings.CenterX is < 0 or > 1
                    || !double.IsFinite(cropSettings.CenterY)
                    || cropSettings.CenterY is < 0 or > 1
                    || !double.IsFinite(cropSettings.VisibleWidth)
                    || cropSettings.VisibleWidth is <= 0 or > 1
                    || !double.IsFinite(cropSettings.VisibleHeight)
                    || cropSettings.VisibleHeight is <= 0 or > 1
                    || !double.IsFinite(cropSettings.StraightenDegrees)
                    || cropSettings.StraightenDegrees is < -45 or > 45
                    || !Enum.IsDefined(cropSettings.AspectPreset)))
            {
                errors.Add(new(
                    canvas.ID,
                    "PosterManifest.AssetSlots",
                    $"图片槽“{slot.Name}”的裁切参数无效。"));
            }
            if (slot.ToneOverride is { } tone)
            {
                ValidateFiniteRange(canvas.ID, "ToneOverride.Vignette", tone.Vignette, 0, 1, errors);
                ValidateFiniteRange(canvas.ID, "ToneOverride.Warmth", tone.Warmth, -1, 1, errors);
                ValidateFiniteRange(canvas.ID, "ToneOverride.Contrast", tone.Contrast, -1, 1, errors);
            }
        }

        if (collageKind)
        {
            if (canvas.CanvasSizing.Mode != WMCanvasSizingMode.Fixed)
                errors.Add(new(canvas.ID, "CanvasSizing.Mode", "拼图模板必须使用固定画布尺寸策略。"));
            if (!string.IsNullOrWhiteSpace(manifest?.PrimaryAssetSlotId))
                errors.Add(new(canvas.ID, "PosterManifest.PrimaryAssetSlotId", "拼图模板不能声明主图槽。"));
            if (!slots.Any(slot => slot.IsCollageFrame))
                errors.Add(new(canvas.ID, "PosterManifest.AssetSlots", "拼图模板尚未包含照片框。", WMValidationSeverity.Warning));
            var border = canvas.BorderThickness;
            if (border is not null && (border.Top != 0 || border.Right != 0 || border.Bottom != 0 || border.Left != 0))
                errors.Add(new(canvas.ID, "BorderThickness", "拼图编辑界面隐藏了边框厚度，建议将四边设为 0。", WMValidationSeverity.Warning));
            if (canvas.FrameProperties?.Enabled == true)
                errors.Add(new(canvas.ID, "FrameProperties.Enabled", "拼图编辑界面隐藏了外框设置，建议设为 false。", WMValidationSeverity.Warning));
        }

        var slotOwners = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(canvas.PosterManifest?.PrimaryAssetSlotId))
        {
            var primaryId = canvas.PosterManifest.PrimaryAssetSlotId;
            if (!slotsById.TryGetValue(primaryId, out var primary))
            {
                errors.Add(new(
                    canvas.ID,
                    "PosterManifest.PrimaryAssetSlotId",
                    "主图槽引用不存在。"));
            }
            else
            {
                slotOwners[primaryId] = canvas.ID;
                if (primary.IsCollageFrame)
                    errors.Add(new(canvas.ID, "PosterManifest.AssetSlots.IsCollageFrame", "主图槽不能同时标记为拼图照片框。"));
                if (primary.Purpose != WMPosterAssetPurpose.Photo)
                {
                    errors.Add(new(
                        canvas.ID,
                        "PosterManifest.PrimaryAssetSlotId",
                        "主图槽必须使用照片用途。"));
                }
                if (!ReferenceEquals(slots.FirstOrDefault(), primary))
                {
                    errors.Add(new(
                        canvas.ID,
                        "PosterManifest.AssetSlots",
                        "主图槽必须排在素材槽列表首位。"));
                }
            }
        }
        var collageFrameOwnerIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (control, isRoot) in controls)
        {
            var slotId = control.PosterMetadata?.AssetSlotId;
            if (string.IsNullOrWhiteSpace(slotId)) continue;
            if (!WMPosterAssetSlots.Supports(control))
            {
                errors.Add(new(control.ID, "PosterMetadata.AssetSlotId", "只有图片和容器背景可以引用可替换素材槽。"));
                continue;
            }
            if (!slotsById.TryGetValue(slotId, out var slot))
            {
                errors.Add(new(control.ID, "PosterMetadata.AssetSlotId", "图层引用的可替换图片槽不存在。"));
                continue;
            }
            if (!slotOwners.TryAdd(slotId, control.ID))
            {
                errors.Add(new(
                    control.ID,
                    "PosterMetadata.AssetSlotId",
                    "一个可替换图片槽不能同时绑定多个图层。"));
                continue;
            }
            if (!slot.IsCollageFrame) continue;
            collageFrameOwnerIds.Add(control.ID);
            if (control is not WMContainer frameContainer || !isRoot)
                errors.Add(new(control.ID, "PosterMetadata.AssetSlotId", "拼图照片框槽位只能绑定到根级容器。"));
            else if (frameContainer.Controls is { Count: > 0 })
                errors.Add(new(control.ID, "Hierarchy", "拼图照片框容器不能包含子节点；请将装饰放在独立根层。"));
            if (v2 && control.Style.ZIndex != int.MinValue)
                errors.Add(new(control.ID, "Style.ZIndex", $"拼图照片框的层叠顺序必须为 {int.MinValue}（int.MinValue）。"));
        }

        if (collageKind && v2)
        {
            foreach (var (control, isRoot) in controls)
            {
                if (isRoot && !collageFrameOwnerIds.Contains(control.ID) && control.Style.ZIndex == int.MinValue)
                    errors.Add(new(control.ID, "Style.ZIndex", $"拼图非照片框根节点的层叠顺序不能为 {int.MinValue}（int.MinValue）。"));
            }
        }

        foreach (var slot in slots.Where(slot => !string.IsNullOrWhiteSpace(slot.Id)
                                                && !slotOwners.ContainsKey(slot.Id)))
        {
            errors.Add(new(
                canvas.ID,
                "PosterManifest.AssetSlots",
                $"图片槽“{slot.Name}”没有绑定图层。",
                WMValidationSeverity.Warning));
        }

        foreach (var slot in slots.Where(slot => !string.IsNullOrWhiteSpace(slot.Id)
                                                && slotOwners.TryGetValue(slot.Id, out _)))
        {
            var ownerId = slotOwners[slot.Id];
            var isPrimaryOwner = string.Equals(ownerId, canvas.ID, StringComparison.Ordinal);
            var resourcePath = isPrimaryOwner
                ? canvas.Path
                : controls
                    .Select(entry => entry.Control)
                    .FirstOrDefault(control => string.Equals(control.ID, ownerId, StringComparison.Ordinal))
                    switch
                    {
                        WMContainer container => container.Path,
                        WMLogo logo => logo.Path,
                        _ => string.Empty
                    };
            var hasDefaultResource = !string.IsNullOrWhiteSpace(resourcePath)
                                     || (isPrimaryOwner
                                         && File.Exists(Path.Combine(templateDirectory, "default.jpg")));
            if (!string.IsNullOrWhiteSpace(slot.DefaultAssetId)
                && !hasDefaultResource)
            {
                errors.Add(new(
                    ownerId,
                    "PosterManifest.AssetSlots.DefaultAssetId",
                    $"图片槽“{slot.Name}”声明了默认素材，但绑定图层没有默认图片资源。"));
            }
            else if (string.IsNullOrWhiteSpace(slot.DefaultAssetId)
                     && hasDefaultResource)
            {
                errors.Add(new(
                    ownerId,
                    "PosterManifest.AssetSlots.DefaultAssetId",
                    $"图片槽“{slot.Name}”已有默认图片，但没有记录默认素材标识。",
                    WMValidationSeverity.Warning));
            }
        }
    }

    private static List<(IWMControl Control, bool IsRoot)> ValidateHierarchy(
        WMCanvas canvas,
        List<WMTemplateValidationError> errors)
    {
        var controls = new List<(IWMControl Control, bool IsRoot)>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<IWMControl>(ReferenceEqualityComparer.Instance);
        var active = new HashSet<IWMControl>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<(IWMControl Control, int Depth, bool Exiting)>();
        PushChildren(canvas.Children ?? [], 1);
        while (pending.TryPop(out var entry))
        {
            var (control, depth, exiting) = entry;
            if (exiting)
            {
                active.Remove(control);
                continue;
            }
            if (active.Contains(control))
            {
                errors.Add(new(control.ID, "Hierarchy", "控件层级存在循环。"));
                continue;
            }
            if (!visited.Add(control))
            {
                errors.Add(new(control.ID, "Hierarchy", "同一控件不能出现在多个位置。"));
                continue;
            }
            if (string.IsNullOrWhiteSpace(control.ID) || !ids.Add(control.ID))
                errors.Add(new(control.ID, "ID", "控件标识必须唯一。"));

            controls.Add((control, depth == 1));
            if (control is not WMContainer container) continue;
            if (depth > WMControlTree.MaxContainerDepth)
                errors.Add(new(control.ID, "Hierarchy", $"容器层级不能超过 {WMControlTree.MaxContainerDepth} 层。"));
            active.Add(control);
            pending.Push((control, depth, true));
            PushChildren(container.Controls ?? [], depth + 1);
        }
        return controls;

        void PushChildren(IReadOnlyList<IWMControl> children, int depth)
        {
            for (var index = children.Count - 1; index >= 0; index--)
                pending.Push((children[index], depth, false));
        }
    }

    private static void ValidateControl(
        IWMControl control,
        bool v2,
        bool isRoot,
        string templateDirectory,
        List<WMTemplateValidationError> errors)
    {
        ValidateTransform(control, errors);
        if (v2) ValidateStyle(control, isRoot, errors);
        switch (control)
        {
            case WMContainer container:
                ValidateContainerEffects(container, v2, errors);
                ValidateContainerLayerRole(container, isRoot, errors);
                ValidateContainerVisuals(container, errors);
                if (!string.IsNullOrWhiteSpace(container.Path))
                    ValidateImagePath(control.ID, "Path", container.Path, templateDirectory, false, errors);
                if (v2)
                    ValidateSiblingMetadata(container.Controls ?? [], container.ID, errors);
                break;
            case WMLogo logo:
                if (logo.GeneratedGraphic is { } logoGraphic)
                    ValidateGeneratedGraphic(logo.ID, logoGraphic, errors);
                if (!string.IsNullOrWhiteSpace(logo.Path))
                    ValidateImagePath(control.ID, "Path", logo.Path, templateDirectory, true, errors);
                break;
            case WMLine line:
                if (!Enum.IsDefined(line.DashStyle))
                    errors.Add(new(line.ID, "DashStyle", "线条虚线样式无效。"));
                ValidateFiniteRange(line.ID, "DashLength", line.DashLength, 0.25, 20, errors);
                ValidateFiniteRange(line.ID, "GapLength", line.GapLength, 0.25, 20, errors);
                if (!Enum.IsDefined(line.LineCap))
                    errors.Add(new(line.ID, "LineCap", "线条端点样式无效。"));
                break;
            case WMText text:
                ValidateFontPath(text, templateDirectory, errors);
                if (!Enum.IsDefined(text.TextAlign))
                    errors.Add(new(text.ID, "TextAlign", "文字水平对齐无效。"));
                if (!Enum.IsDefined(text.VerticalAlign))
                    errors.Add(new(text.ID, "VerticalAlign", "文字垂直对齐无效。"));
                if (!Enum.IsDefined(text.WritingMode))
                    errors.Add(new(text.ID, "WritingMode", "文字排版方向无效。"));
                if (!Enum.IsDefined(text.BorderStyle))
                    errors.Add(new(text.ID, "BorderStyle", "文字边框样式无效。"));
                if (!Enum.IsDefined(text.BorderLineCap))
                    errors.Add(new(text.ID, "BorderLineCap", "文字边框端点样式无效。"));
                ValidateFiniteRange(text.ID, "BorderDashLength", text.BorderDashLength, 0.25, 20, errors);
                ValidateFiniteRange(text.ID, "BorderGapLength", text.BorderGapLength, 0.25, 20, errors);
                ValidateFiniteRange(text.ID, "LineHeight", text.LineHeight, 0.5, 4, errors);
                if (text.TextShadow is { } shadow)
                {
                    ValidateFiniteRange(text.ID, "TextShadow.OffsetX", shadow.OffsetX, -10, 10, errors);
                    ValidateFiniteRange(text.ID, "TextShadow.OffsetY", shadow.OffsetY, -10, 10, errors);
                    ValidateFiniteRange(text.ID, "TextShadow.Blur", shadow.Blur, 0, 10, errors);
                }
                if (v2)
                {
                    ValidateFiniteRange(text.ID, "LetterSpacing", text.LetterSpacing, -1, 3, errors);
                    ValidatePhotoMetadataBinding(text, errors);
                }
                break;
        }
    }

    private static void ValidateSiblingMetadata(
        IReadOnlyList<IWMControl> siblings,
        string expectedParentId,
        List<WMTemplateValidationError> errors)
    {
        var sequences = new HashSet<int>();
        for (var index = 0; index < siblings.Count; index++)
        {
            var node = siblings[index];
            if (node.PNode is null)
            {
                errors.Add(new(node.ID, "Hierarchy", "V2 节点缺少父级和排序元数据。"));
                continue;
            }

            if (!string.Equals(node.PNode.PID, expectedParentId, StringComparison.Ordinal))
                errors.Add(new(node.ID, "Hierarchy", "节点父级元数据与实际控件树不一致。"));
            if (!sequences.Add(node.PNode.SEQ))
                errors.Add(new(node.ID, "Hierarchy", "同一父级内的节点排序序号不能重复。"));
            if (node.PNode.SEQ != index)
                errors.Add(new(node.ID, "Hierarchy", "同一父级内的节点排序序号必须从 0 连续排列。"));
        }
    }

    private static void ValidatePhotoMetadataBinding(WMText text, List<WMTemplateValidationError> errors)
    {
        if (text.IsDecorative)
            return;
        if (!PhotoMetadataNameHints.Any(hint => (text.Name ?? string.Empty).Contains(hint, StringComparison.Ordinal)))
            return;

        var entries = text.Exifs ?? [];
        if (entries.Count == 0 || entries.All(entry => string.IsNullOrWhiteSpace(entry.Key)))
        {
            errors.Add(new(
                text.ID,
                "Exifs",
                "照片信息文字必须绑定相机元数据字段，示例值不能写成固定文字。",
                WMValidationSeverity.Warning));
        }
    }

    private static void ValidateTransform(IWMControl control, List<WMTemplateValidationError> errors)
    {
        var transform = control.Transform;
        if (transform == null) return;

        ValidateFiniteRange(control.ID, "Transform.OffsetXPercent", transform.OffsetXPercent, MinimumOffsetPercent, MaximumOffsetPercent, errors);
        ValidateFiniteRange(control.ID, "Transform.OffsetYPercent", transform.OffsetYPercent, MinimumOffsetPercent, MaximumOffsetPercent, errors);
        ValidateFiniteRange(control.ID, "Transform.ScaleX", transform.ScaleX, MinimumScale, MaximumScale, errors);
        ValidateFiniteRange(control.ID, "Transform.ScaleY", transform.ScaleY, MinimumScale, MaximumScale, errors);
        ValidateFiniteRange(control.ID, "Transform.Rotation", transform.Rotation, -180, 180, errors, maximumInclusive: false);
    }

    private static void ValidateContainerEffects(WMContainer container, bool v2, List<WMTemplateValidationError> errors)
    {
        if (!v2 || !container.ContainerProperties.EnableGaussianBlur) return;

        ValidateFiniteRange(container.ID, "ContainerProperties.GaussianDeep", container.ContainerProperties.GaussianDeep, 1, 60, errors);
        var background = container.BackgroundColor;
        var opaque = !string.IsNullOrWhiteSpace(background)
            && (background.Length == 7 || background.EndsWith("FF", StringComparison.OrdinalIgnoreCase));
        if (opaque)
        {
            errors.Add(new(
                container.ID,
                "BackgroundColor",
                "背景模糊容器使用了不透明背景色，模糊结果会被填充遮住。",
                WMValidationSeverity.Warning));
        }
    }

    private static void ValidateStyle(IWMControl control, bool isRoot, List<WMTemplateValidationError> errors)
    {
        var style = control.Style;
        if (isRoot && style.Position != WMPosition.Absolute)
            errors.Add(new(control.ID, "position", "根节点必须使用自由定位。"));
        ValidateLength(control.ID, "width", style.Width, 0, 100, errors);
        ValidateLength(control.ID, "height", style.Height, 0, 100, errors);
        if (style.Position == WMPosition.Absolute)
            ValidateInsets(control.ID, style, errors);
        ValidateThickness(control.ID, "margin", style.Margin, -25, 25, errors);
        ValidateThickness(control.ID, "padding", style.Padding, 0, 25, errors);
        ValidateFiniteRange(control.ID, "gap", style.Gap, 0, 25, errors);
        if (style.Opacity is { } opacity)
            ValidateFiniteRange(control.ID, "opacity", opacity, 0, 1, errors);
        if (!Enum.IsDefined(style.BlendMode))
            errors.Add(new(control.ID, "blendMode", "图层混合模式无效。"));
        if (style.Position == WMPosition.Absolute)
        {
            ValidateFiniteRange(control.ID, "transform.scaleX", style.Transform.ScaleX, 0.1, 4, errors);
            ValidateFiniteRange(control.ID, "transform.scaleY", style.Transform.ScaleY, 0.1, 4, errors);
            ValidateFiniteRange(control.ID, "transform.rotation", style.Transform.Rotation, -180, 180, errors, maximumInclusive: false);
        }
        else if (style.Transform.OffsetXPercent != 0 || style.Transform.OffsetYPercent != 0
            || style.Transform.ScaleX != 1 || style.Transform.ScaleY != 1 || style.Transform.Rotation != 0)
        {
            errors.Add(new(control.ID, "transform", "流式布局节点不能使用变换；请改用外边距或自由定位边距。"));
        }
    }

    private static void ValidateInsets(string controlId, WMStyle style, List<WMTemplateValidationError> errors)
    {
        ValidateOptionalLength(controlId, "top", style.Top, -25, 125, errors);
        ValidateOptionalLength(controlId, "right", style.Right, -25, 125, errors);
        ValidateOptionalLength(controlId, "bottom", style.Bottom, -25, 125, errors);
        ValidateOptionalLength(controlId, "left", style.Left, -25, 125, errors);
    }

    private static void ValidateThickness(string controlId, string field, WMThickness thickness, double minimum, double maximum, List<WMTemplateValidationError> errors)
    {
        ValidateFiniteRange(controlId, $"{field}.top", thickness.Top, minimum, maximum, errors);
        ValidateFiniteRange(controlId, $"{field}.right", thickness.Right, minimum, maximum, errors);
        ValidateFiniteRange(controlId, $"{field}.bottom", thickness.Bottom, minimum, maximum, errors);
        ValidateFiniteRange(controlId, $"{field}.left", thickness.Left, minimum, maximum, errors);
    }

    private static void ValidateOptionalLength(string controlId, string field, WMStyleLength? value, double minimum, double maximum, List<WMTemplateValidationError> errors)
    {
        if (value is not null) ValidateLength(controlId, field, value, minimum, maximum, errors);
    }

    private static void ValidateLength(string controlId, string field, WMStyleLength value, double minimum, double maximum, List<WMTemplateValidationError> errors)
    {
        if (!value.IsAuto) ValidateFiniteRange(controlId, field, value.Value, minimum, maximum, errors);
    }

    private static void ValidateFiniteRange(string controlId, string field, double value, double minimum, double maximum, List<WMTemplateValidationError> errors, bool maximumInclusive = true)
    {
        if (!double.IsFinite(value) || value < minimum || value > maximum || (!maximumInclusive && value == maximum))
            errors.Add(new(controlId, field, $"{DisplayField(field)}必须介于 {minimum} 和 {maximum} 之间。"));
    }

    private static string DisplayField(string field) => field switch
    {
        "position" => "定位方式",
        "width" => "宽度",
        "height" => "高度",
        "top" => "上定位边距",
        "right" => "右定位边距",
        "bottom" => "下定位边距",
        "left" => "左定位边距",
        "margin.top" => "上外边距",
        "margin.right" => "右外边距",
        "margin.bottom" => "下外边距",
        "margin.left" => "左外边距",
        "padding.top" => "上内边距",
        "padding.right" => "右内边距",
        "padding.bottom" => "下内边距",
        "padding.left" => "左内边距",
        "gap" => "统一间距",
        "Exifs" => "拍摄信息配置",
        "LetterSpacing" => "字距",
        "ContainerProperties.GaussianDeep" => "背景模糊强度",
        "transform.scaleX" or "Transform.ScaleX" => "水平缩放",
        "transform.scaleY" or "Transform.ScaleY" => "垂直缩放",
        "transform.rotation" or "Transform.Rotation" => "旋转角度",
        "Transform.OffsetXPercent" => "水平坐标",
        "Transform.OffsetYPercent" => "垂直坐标",
        _ => "配置值"
    };

    private static void ValidateImagePath(string controlId, string field, string path, string templateDirectory, bool optional, List<WMTemplateValidationError> errors)
    {
        if (TryResolveTemplateResource(templateDirectory, path, out var resolved) && File.Exists(resolved)) return;
        var severity = optional ? WMValidationSeverity.Warning : WMValidationSeverity.Error;
        errors.Add(new(controlId, field, optional ? "可选图片资源不存在。" : "必需图片资源不存在或路径无效。", severity));
    }

    private static void ValidateFontPath(WMText text, string templateDirectory, List<WMTemplateValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(text.FontFamily) || text.FontFamily == Global.DefaultFont) return;
        if (Path.GetExtension(text.FontFamily).Length == 0 && !text.FontFamily.Contains(Path.DirectorySeparatorChar) && !text.FontFamily.Contains(Path.AltDirectorySeparatorChar)) return;
        if (TryResolveTemplateResource(templateDirectory, text.FontFamily, out var resolved) && File.Exists(resolved)) return;
        errors.Add(new(text.ID, "FontFamily", "字体资源不存在或路径无效。", WMValidationSeverity.Warning));
    }

    private static bool TryResolveTemplateResource(string templateDirectory, string resourcePath, out string resolved)
    {
        resolved = string.Empty;
        if (Path.IsPathRooted(resourcePath))
        {
            resolved = Path.GetFullPath(resourcePath);
            return true;
        }

        var root = Path.GetFullPath(templateDirectory);
        var candidate = Path.GetFullPath(Path.Combine(root, resourcePath));
        var relative = Path.GetRelativePath(root, candidate);
        if (relative == ".." || relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) || Path.IsPathRooted(relative))
            return false;

        resolved = candidate;
        return true;
    }

    private static void ValidatePrimaryViewport(WMCanvas canvas, List<WMTemplateValidationError> errors)
    {
        if (canvas.PrimaryViewport is not { } vp) return;
        if (canvas.CanvasSizing.Mode != WMCanvasSizingMode.Fixed)
            errors.Add(new(canvas.ID, "PrimaryViewport", "主图视口仅适用于固定尺寸画布。"));
        if (!canvas.HasPrimaryImage)
            errors.Add(new(canvas.ID, "PrimaryViewport", "使用主图视口时必须声明主图槽。"));
        ValidateFiniteRange(canvas.ID, "PrimaryViewport.Left", vp.Left, -50, 150, errors);
        ValidateFiniteRange(canvas.ID, "PrimaryViewport.Top", vp.Top, -50, 150, errors);
        ValidateFiniteRange(canvas.ID, "PrimaryViewport.Width", vp.Width, 0.1, 100, errors);
        ValidateFiniteRange(canvas.ID, "PrimaryViewport.Height", vp.Height, 0.1, 100, errors);
        ValidateFiniteRange(canvas.ID, "PrimaryViewport.CornerRadius", vp.CornerRadius, 0, 50, errors);
        ValidateFiniteRange(canvas.ID, "PrimaryViewport.Rotation", vp.Rotation, -180, 180, errors, maximumInclusive: false);
    }

    private static void ValidateContainerLayerRole(WMContainer container, bool isRoot, List<WMTemplateValidationError> errors)
    {
        if (!Enum.IsDefined(container.LayerRole))
        {
            errors.Add(new(container.ID, "LayerRole", "容器层级角色无效。"));
            return;
        }
        if (container.LayerRole == WMLayerRole.CollageBackground && !isRoot)
            errors.Add(new(container.ID, "LayerRole", "拼图底图层必须是根级容器。"));
    }

    private static void ValidateContainerVisuals(WMContainer container, List<WMTemplateValidationError> errors)
    {
        if (container.Border is { } border)
        {
            ValidateFiniteRange(container.ID, "Border.Width", border.Width, 0, 25, errors);
            if (!Enum.IsDefined(border.Style))
                errors.Add(new(container.ID, "Border.Style", "容器描边样式无效。"));
            ValidateFiniteRange(container.ID, "Border.DashLength", border.DashLength, 0.25, 20, errors);
            ValidateFiniteRange(container.ID, "Border.GapLength", border.GapLength, 0.25, 20, errors);
            if (!Enum.IsDefined(border.LineCap))
                errors.Add(new(container.ID, "Border.LineCap", "容器描边端点样式无效。"));
        }
        if (container.BackgroundGradient is { } grad)
        {
            if (!Enum.IsDefined(grad.Type))
                errors.Add(new(container.ID, "BackgroundGradient.Type", "渐变类型无效。"));
            if (!double.IsFinite(grad.Angle))
                errors.Add(new(container.ID, "BackgroundGradient.Angle", "渐变角度必须是有限数值。"));
            if (grad.Stops is not { Count: >= 2 })
                errors.Add(new(container.ID, "BackgroundGradient.Stops", "渐变填充至少需要两个色标。"));
            else
            {
                foreach (var stop in grad.Stops)
                    ValidateFiniteRange(container.ID, "BackgroundGradient.Stops.Offset", stop.Offset, 0, 1, errors);
            }
        }
        if (container.BlurMask is { } blurMask)
        {
            if (!Enum.IsDefined(blurMask.Type))
                errors.Add(new(container.ID, "BlurMask.Type", "模糊遮罩类型无效。"));
            if (!double.IsFinite(blurMask.Angle))
                errors.Add(new(container.ID, "BlurMask.Angle", "模糊遮罩角度必须是有限数值。"));
            ValidateFiniteRange(container.ID, "BlurMask.StartOffset", blurMask.StartOffset, 0, 1, errors);
            ValidateFiniteRange(container.ID, "BlurMask.EndOffset", blurMask.EndOffset, 0, 1, errors);
        }
        if (container.GeneratedGraphic is { } graphic)
            ValidateGeneratedGraphic(container.ID, graphic, errors);
    }

    private static void ValidateGeneratedGraphic(string controlId, WMGeneratedGraphic g, List<WMTemplateValidationError> errors)
    {
        if (!Enum.IsDefined(g.Kind))
        {
            errors.Add(new(controlId, "GeneratedGraphic.Kind", "动态图形类型无效。"));
            return;
        }
        if (g.Kind == WMGeneratedGraphicKind.None) return;
        ValidateFiniteRange(controlId, "GeneratedGraphic.ToothRadius", g.ToothRadius, 0, 15, errors);
        ValidateFiniteRange(controlId, "GeneratedGraphic.ToothPitch", g.ToothPitch, 0.5, 30, errors);
        ValidateFiniteRange(controlId, "GeneratedGraphic.NotchYPercent", g.NotchYPercent, 0, 100, errors);
        ValidateFiniteRange(controlId, "GeneratedGraphic.NotchXPercent", g.NotchXPercent, 0, 100, errors);
        ValidateFiniteRange(controlId, "GeneratedGraphic.PerforationYPercent", g.PerforationYPercent, 0, 100, errors);
        ValidateFiniteRange(controlId, "GeneratedGraphic.PerforationXPercent", g.PerforationXPercent, 0, 100, errors);
        if (g.Kind == WMGeneratedGraphicKind.CalendarGrid)
        {
            if (g.Year is < 1970 or > 2100)
                errors.Add(new(controlId, "GeneratedGraphic.Year", "日历年份必须介于 1970 和 2100 之间。"));
            if (g.Month is < 1 or > 12)
                errors.Add(new(controlId, "GeneratedGraphic.Month", "日历月份必须介于 1 和 12 之间。"));
        }
        if (g.Kind == WMGeneratedGraphicKind.ColorSwatchBar)
        {
            if (g.SwatchCount is < 1 or > 8)
                errors.Add(new(controlId, "GeneratedGraphic.SwatchCount", "色卡数量必须介于 1 和 8 之间。"));
            ValidateFiniteRange(controlId, "GeneratedGraphic.SwatchGapPercent", g.SwatchGapPercent, 0, 15, errors);
            ValidateFiniteRange(controlId, "GeneratedGraphic.SwatchCornerRadiusPercent", g.SwatchCornerRadiusPercent, 0, 25, errors);
        }
        if (g.Kind == WMGeneratedGraphicKind.SpiralRings && g.RingCount is < 2 or > 32)
            errors.Add(new(controlId, "GeneratedGraphic.RingCount", "线圈数量必须介于 2 和 32 之间。"));
        if (g.Kind == WMGeneratedGraphicKind.WashiTape)
            ValidateFiniteRange(controlId, "GeneratedGraphic.TapeTiltDegrees", g.TapeTiltDegrees, -45, 45, errors);
        if (g.Kind == WMGeneratedGraphicKind.Ornament && !Enum.IsDefined(g.OrnamentStyle))
            errors.Add(new(controlId, "GeneratedGraphic.OrnamentStyle", "手绘装饰样式无效。"));
    }

    private static void ValidateSheetPresentation(WMCanvas canvas, List<WMTemplateValidationError> errors)
    {
        if (canvas.SheetPresentation is not { } sp) return;
        ValidateFiniteRange(canvas.ID, "SheetPresentation.Rotation", sp.Rotation, -180, 180, errors, maximumInclusive: false);
        ValidateFiniteRange(canvas.ID, "SheetPresentation.Scale", sp.Scale, 0.5, 1.0, errors);
        ValidateFiniteRange(canvas.ID, "SheetPresentation.CornerRadius", sp.CornerRadius, 0, 15, errors);
        ValidateFiniteRange(canvas.ID, "SheetPresentation.ShadowRange", sp.ShadowRange, 0, 80, errors);
        ValidateFiniteRange(canvas.ID, "SheetPresentation.EdgeWidth", sp.EdgeWidth, 0, 5, errors);
        if (!Enum.IsDefined(sp.EdgeStyle))
            errors.Add(new(canvas.ID, "SheetPresentation.EdgeStyle", "画纸边缘样式无效。"));
        ValidateFiniteRange(canvas.ID, "SheetPresentation.TopTapeWidthPercent", sp.TopTapeWidthPercent, 4, 80, errors);
        ValidateFiniteRange(canvas.ID, "SheetPresentation.TopTapeHeightPercent", sp.TopTapeHeightPercent, 1, 15, errors);
        ValidateFiniteRange(canvas.ID, "SheetPresentation.TopTapeTiltDegrees", sp.TopTapeTiltDegrees, -45, 45, errors);
        ValidateFiniteRange(canvas.ID, "SheetPresentation.BottomTapeWidthPercent", sp.BottomTapeWidthPercent, 4, 80, errors);
        ValidateFiniteRange(canvas.ID, "SheetPresentation.BottomTapeHeightPercent", sp.BottomTapeHeightPercent, 1, 15, errors);
        ValidateFiniteRange(canvas.ID, "SheetPresentation.BottomTapeTiltDegrees", sp.BottomTapeTiltDegrees, -45, 45, errors);
    }
}
