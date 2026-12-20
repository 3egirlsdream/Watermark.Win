#!/usr/bin/env python3
"""Validate Watermark LayoutSchemaVersion 2 template config.json files."""

from __future__ import annotations

import argparse
import json
import math
import re
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Iterable


@dataclass(frozen=True)
class Finding:
    severity: str
    location: str
    message: str


NODE_ARRAYS = ("Containers", "Texts", "Logos", "Lines")
COLOR_PATTERN = re.compile(r"^#[0-9A-Fa-f]{8}$")
ID_PATTERN = re.compile(r"^[0-9A-F]{32}$")
NON_V2_CANVAS_FIELDS = {
    "CanvasType",
    "CustomWidth",
    "CustomHeight",
    "LengthWidthRatio",
}
NON_V2_IMAGE_FIELDS = {"FixImage", "CoverPhoto", "CoverPhotoAspectRatio"}
NON_V2_COMMON_NODE_FIELDS = {"Margin", "Transform"}
INT32_MIN = -2147483648
NON_V2_CONTAINER_FIELDS = {
    "Angle",
    "ContainerAlignment",
    "HeightPercent",
    "HorizontalAlignment",
    "Orientation",
    "VerticalAlignment",
    "WidthPercent",
    "XOffset",
    "YOffset",
}
PHOTO_METADATA_NAME_HINTS = (
    "机型", "镜头", "相机", "曝光", "拍摄", "时间", "日期", "坐标", "位置", "地点",
    "编号", "期号", "画幅", "胶卷", "参数", "光圈", "快门", "焦距", "感光", "ISO",
)


def enum_value(value: Any, names: dict[str, int]) -> int | None:
    if isinstance(value, bool):
        return None
    if isinstance(value, int):
        return value
    if isinstance(value, str):
        return names.get(value.lower())
    return None


def finite_number(value: Any) -> float | None:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        return None
    result = float(value)
    return result if math.isfinite(result) else None


def add_range(findings: list[Finding], location: str, value: Any, low: float, high: float, *, high_inclusive: bool = True) -> None:
    number = finite_number(value)
    invalid = number is None or number < low or number > high or (not high_inclusive and number == high)
    if invalid:
        end = "]" if high_inclusive else ")"
        findings.append(Finding("error", location, f"必须位于 [{low}, {high}{end}。"))


def add_enum(findings: list[Finding], location: str, value: Any, names: dict[str, int], allowed: set[int]) -> int | None:
    resolved = enum_value(value, names)
    if resolved not in allowed:
        findings.append(Finding("error", location, f"枚举值无效：{value!r}。"))
        return None
    return resolved


def validate_length(findings: list[Finding], location: str, value: Any, low: float, high: float, *, optional: bool = False) -> None:
    if value is None and optional:
        return
    if not isinstance(value, dict):
        findings.append(Finding("error", location, "必须是 WMStyleLength 对象。"))
        return
    unit = add_enum(findings, f"{location}.Unit", value.get("Unit"), {"auto": 0, "percent": 1}, {0, 1})
    if unit == 1:
        add_range(findings, f"{location}.Value", value.get("Value"), low, high)


def validate_thickness(findings: list[Finding], location: str, value: Any, low: float, high: float) -> None:
    if not isinstance(value, dict):
        findings.append(Finding("error", location, "必须是包含 Top/Right/Bottom/Left 的对象。"))
        return
    for edge in ("Top", "Right", "Bottom", "Left"):
        add_range(findings, f"{location}.{edge}", value.get(edge), low, high)


def validate_transform(findings: list[Finding], location: str, value: Any, *, static: bool) -> None:
    if not isinstance(value, dict):
        findings.append(Finding("error", location, "必须是 Transform 对象。"))
        return
    offset_x = finite_number(value.get("OffsetXPercent"))
    offset_y = finite_number(value.get("OffsetYPercent"))
    scale_x = finite_number(value.get("ScaleX"))
    scale_y = finite_number(value.get("ScaleY"))
    rotation = finite_number(value.get("Rotation"))
    if static:
        if (offset_x, offset_y, scale_x, scale_y, rotation) != (0.0, 0.0, 1.0, 1.0, 0.0):
            findings.append(Finding("error", location, "Static 节点 Transform 必须保持 offset=0、scale=1、rotation=0。"))
        return
    add_range(findings, f"{location}.ScaleX", value.get("ScaleX"), 0.1, 4)
    add_range(findings, f"{location}.ScaleY", value.get("ScaleY"), 0.1, 4)
    add_range(findings, f"{location}.Rotation", value.get("Rotation"), -180, 180, high_inclusive=False)
    add_range(findings, f"{location}.OffsetXPercent", value.get("OffsetXPercent"), -500, 500)
    add_range(findings, f"{location}.OffsetYPercent", value.get("OffsetYPercent"), -500, 500)


def validate_color(findings: list[Finding], location: str, value: Any, *, optional: bool = False) -> None:
    if optional and (value is None or value == ""):
        return
    if not isinstance(value, str) or not COLOR_PATTERN.fullmatch(value):
        findings.append(Finding("error", location, "颜色必须使用 #RRGGBBAA。"))


def validate_style(findings: list[Finding], node: dict[str, Any], node_id: str, *, root: bool) -> None:
    style = node.get("Style")
    location = f"node[{node_id}].Style"
    if not isinstance(style, dict):
        findings.append(Finding("error", location, "V2 节点必须包含 Style。"))
        return
    position = add_enum(findings, f"{location}.Position", style.get("Position"), {"static": 0, "absolute": 1}, {0, 1})
    if root and position != 1:
        findings.append(Finding("error", f"{location}.Position", "根节点必须为 Absolute。"))
    if not root and position is None:
        return
    validate_length(findings, f"{location}.Width", style.get("Width"), 0, 100)
    validate_length(findings, f"{location}.Height", style.get("Height"), 0, 100)
    for name in ("Top", "Right", "Bottom", "Left"):
        validate_length(findings, f"{location}.{name}", style.get(name), -25, 125, optional=True)
    if position == 0 and any(style.get(name) is not None for name in ("Top", "Right", "Bottom", "Left")):
        findings.append(Finding("warning", location, "Static 节点的 Top/Right/Bottom/Left 不参与布局，应改用 Margin。"))
    if position == 1 and all(style.get(name) is None for name in ("Top", "Right", "Bottom", "Left")):
        findings.append(Finding("warning", location, "Absolute 节点未设置 inset，将默认放在父内容区左上角。"))
    validate_thickness(findings, f"{location}.Margin", style.get("Margin"), -25, 25)
    validate_thickness(findings, f"{location}.Padding", style.get("Padding"), 0, 25)
    add_enum(findings, f"{location}.Overflow", style.get("Overflow"), {"visible": 0, "hidden": 1}, {0, 1})
    add_enum(findings, f"{location}.Flex", style.get("Flex"), {"none": 0, "initial": 1, "fill": 2}, {0, 1, 2})
    add_enum(findings, f"{location}.FlexDirection", style.get("FlexDirection"), {"horizontal": 0, "vertical": 1}, {0, 1})
    add_enum(findings, f"{location}.JustifyContent", style.get("JustifyContent"), {"start": 0, "center": 1, "end": 2}, {0, 1, 2})
    add_enum(findings, f"{location}.AlignItems", style.get("AlignItems"), {"start": 0, "center": 1, "end": 2, "baseline": 3}, {0, 1, 2, 3})
    if not isinstance(style.get("ZIndex"), int) or isinstance(style.get("ZIndex"), bool):
        findings.append(Finding("error", f"{location}.ZIndex", "必须是整数。"))
    if not isinstance(style.get("FlexReverse"), bool):
        findings.append(Finding("error", f"{location}.FlexReverse", "必须是布尔值。"))
    add_range(findings, f"{location}.Gap", style.get("Gap"), 0, 25)
    if style.get("Opacity") is not None:
        add_range(findings, f"{location}.Opacity", style.get("Opacity"), 0, 1)
    if "BlendMode" in style:
        add_enum(findings, f"{location}.BlendMode", style.get("BlendMode"),
                 {"normal": 0, "multiply": 1, "screen": 2, "overlay": 3, "darken": 4, "lighten": 5},
                 {0, 1, 2, 3, 4, 5})
    validate_transform(findings, f"{location}.Transform", style.get("Transform"), static=position == 0)


def safe_asset_path(template_dir: Path, raw: str) -> Path | None:
    if not raw:
        return None
    candidate = Path(raw)
    if candidate.is_absolute():
        return candidate.resolve()
    resolved = (template_dir / candidate).resolve()
    try:
        resolved.relative_to(template_dir.resolve())
    except ValueError:
        return None
    return resolved


def validate_assets(findings: list[Finding], nodes: Iterable[tuple[str, dict[str, Any]]], template_dir: Path, strict: bool) -> None:
    for kind, node in nodes:
        node_id = str(node.get("ID") or "?")
        if kind == "Texts":
            font = node.get("FontFamily")
            if isinstance(font, str) and font and font != "MiSans.ttf" and ("/" in font or "\\" in font or Path(font).suffix):
                font_path = safe_asset_path(template_dir, font)
                if font_path is None:
                    findings.append(Finding("error", f"node[{node_id}].FontFamily", "字体路径逃逸模板目录。"))
                elif not font_path.is_file():
                    findings.append(Finding("error" if strict else "warning", f"node[{node_id}].FontFamily", f"字体不存在：{font_path}"))
        path = node.get("Path")
        if not isinstance(path, str) or not path:
            if kind == "Logos":
                gg = node.get("GeneratedGraphic")
                gg_kind = enum_value(gg.get("Kind"), {"none": 0, "barcode": 1, "qrcode": 2, "stampframe": 3, "postmarkstamp": 4, "calendargrid": 5, "colorswatchbar": 6, "spiralrings": 7, "washitape": 8, "ornament": 9}) if isinstance(gg, dict) else 0
                if gg_kind and gg_kind > 0:
                    continue
                if node.get("AutoSetLogo", False):
                    if strict:
                        findings.append(Finding("error", f"node[{node_id}].Path", "严格资源模式要求自动品牌 Logo 同时提供可打包的固定/回退 Path；当前压缩模板分支不会按 Make 读取品牌资源。"))
                else:
                    findings.append(Finding("warning", f"node[{node_id}].Path", "Logo 没有固定 Path，也未启用 AutoSetLogo。"))
            continue
        resolved = safe_asset_path(template_dir, path)
        if resolved is None:
            findings.append(Finding("error", f"node[{node_id}].Path", "资源路径逃逸模板目录。"))
        elif not resolved.is_file():
            severity = "error" if strict or kind == "Containers" else "warning"
            findings.append(Finding(severity, f"node[{node_id}].Path", f"资源不存在：{resolved}"))


def validate_canvas_sizing(
    findings: list[Finding],
    data: dict[str, Any],
) -> int | None:
    sizing = data.get("CanvasSizing")
    if not isinstance(sizing, dict):
        findings.append(Finding("error", "$.CanvasSizing", "新海报必须声明画布尺寸策略。"))
        return None
    mode = add_enum(
        findings,
        "$.CanvasSizing.Mode",
        sizing.get("Mode"),
        {"followprimary": 0, "fixed": 1},
        {0, 1},
    )
    if mode == 1:
        add_range(findings, "$.CanvasSizing.ReferenceWidth", sizing.get("ReferenceWidth"), 1, 32768)
        add_range(findings, "$.CanvasSizing.ReferenceHeight", sizing.get("ReferenceHeight"), 1, 32768)
    return mode


def validate_frame_ratio(findings: list[Finding], data: dict[str, Any]) -> None:
    frame = data.get("FrameProperties")
    if frame is None:
        return
    if not isinstance(frame, dict):
        findings.append(Finding("error", "$.FrameProperties", "必须是外层画幅配置对象。"))
        return
    ratio = frame.get("AspectRatio")
    if ratio is None:
        return
    if not isinstance(ratio, dict):
        findings.append(Finding("error", "$.FrameProperties.AspectRatio", "必须是 Width/Height 比例对象。"))
        return
    add_range(findings, "$.FrameProperties.AspectRatio.Width", ratio.get("Width"), 0.001, 1000)
    add_range(findings, "$.FrameProperties.AspectRatio.Height", ratio.get("Height"), 0.001, 1000)


def validate_image_properties(findings: list[Finding], location: str, value: Any) -> None:
    if value is None:
        return
    if not isinstance(value, dict):
        findings.append(Finding("error", location, "必须是 WMImage 对象。"))
        return
    for field in sorted(NON_V2_IMAGE_FIELDS):
        if field in value:
            findings.append(Finding("error", f"{location}.{field}", "V2 配置不得包含此旧图片字段；请使用主图槽 Fit 与 Crop.Settings。"))


def validate_contained_photo_view(
    findings: list[Finding],
    location: str,
    value: Any,
    *,
    is_collage_frame: bool,
    fit: int | None,
) -> None:
    if value is None:
        return
    if not isinstance(value, dict):
        findings.append(Finding("error", location, "必须是 WMContainedPhotoView 对象或 null。"))
        return
    add_range(findings, f"{location}.Zoom", value.get("Zoom", 1.0), 0.1, 32.0)
    for key in ("CenterX", "CenterY"):
        coord = finite_number(value.get(key, 0.5))
        if coord is None:
            findings.append(Finding("error", f"{location}.{key}", "必须是有限数值。"))
        elif coord < 0 or coord > 1:
            findings.append(Finding("warning", f"{location}.{key}", "通常位于 [0, 1]；渲染时会夹紧至框内边界。"))
    if not is_collage_frame or fit != 1:
        findings.append(Finding("warning", location, "ContainedPhotoView 仅在 IsCollageFrame=true 且 Fit=Contain 时参与渲染。"))


def validate_poster_manifest(
    findings: list[Finding],
    data: dict[str, Any],
    by_id: dict[str, tuple[str, dict[str, Any]]],
    root_ids: set[str],
    children: dict[str, list[tuple[int, str]]],
    canvas_mode: int | None,
    template_dir: Path,
    package_mode: bool = False,
) -> None:
    manifest = data.get("PosterManifest")
    if not isinstance(manifest, dict):
        findings.append(Finding("error", "$.PosterManifest", "必须是海报素材清单对象。"))
        return
    raw_kind = manifest.get("Kind")
    manifest_kind: int | None = None
    if raw_kind is not None:
        manifest_kind = add_enum(findings, "$.PosterManifest.Kind", raw_kind, {"watermark": 0, "collage": 1}, {0, 1})
    slots = manifest.get("AssetSlots")
    if not isinstance(slots, list):
        findings.append(Finding("error", "$.PosterManifest.AssetSlots", "必须存在且为数组。"))
        return

    slots_by_id: dict[str, dict[str, Any]] = {}
    collage_frame_ids: set[str] = set()
    for index, slot in enumerate(slots):
        location = f"$.PosterManifest.AssetSlots[{index}]"
        if not isinstance(slot, dict):
            findings.append(Finding("error", location, "素材槽必须是对象。"))
            continue
        slot_id = slot.get("Id")
        if not isinstance(slot_id, str) or not slot_id.strip():
            findings.append(Finding("error", f"{location}.Id", "素材槽 ID 不能为空。"))
            continue
        if slot_id in slots_by_id:
            findings.append(Finding("error", f"{location}.Id", "素材槽 ID 必须唯一。"))
            continue
        slots_by_id[slot_id] = slot
        accepted = slot.get("AcceptedMediaTypes")
        if (
            not isinstance(accepted, list)
            or not accepted
            or any(not isinstance(value, str) or not value.lower().startswith("image/") for value in accepted)
        ):
            findings.append(Finding("error", f"{location}.AcceptedMediaTypes", "至少声明一种 image/* 媒体类型。"))
        fit = add_enum(findings, f"{location}.Fit", slot.get("Fit"), {"cover": 0, "contain": 1, "fill": 2}, {0, 1, 2})
        purpose = add_enum(findings, f"{location}.Purpose", slot.get("Purpose"), {"photo": 0, "graphic": 1}, {0, 1})
        raw_is_frame = slot.get("IsCollageFrame", False)
        if not isinstance(raw_is_frame, bool):
            findings.append(Finding("error", f"{location}.IsCollageFrame", "必须是布尔值。"))
            is_frame = False
        else:
            is_frame = raw_is_frame
        if is_frame:
            collage_frame_ids.add(slot_id)
            if manifest_kind != 1:
                findings.append(Finding("error", f"{location}.IsCollageFrame", "IsCollageFrame=true 仅用于 PosterManifest.Kind=Collage（1）的模板。"))
            if purpose != 0:
                findings.append(Finding("error", f"{location}.Purpose", "拼图照片框槽位必须使用 Photo（0）用途。"))
            if fit == 2:
                findings.append(Finding("warning", f"{location}.Fit", "桌面拼图界面仅开放 Cover（0）与 Contain（1），建议使用这两种模式。"))
        validate_contained_photo_view(
            findings,
            f"{location}.ContainedPhotoView",
            slot.get("ContainedPhotoView"),
            is_collage_frame=is_frame,
            fit=fit,
        )
        crop = slot.get("Crop")
        if crop is not None and not isinstance(crop, dict):
            findings.append(Finding("error", f"{location}.Crop", "必须是共享裁切配置对象。"))
        elif isinstance(crop, dict) and isinstance(crop.get("Settings"), dict):
            settings = crop["Settings"]
            for key in ("CenterX", "CenterY"):
                add_range(findings, f"{location}.Crop.Settings.{key}", settings.get(key), 0, 1)
            for key in ("VisibleWidth", "VisibleHeight"):
                add_range(findings, f"{location}.Crop.Settings.{key}", settings.get(key), 0.000001, 1)
            add_range(
                findings,
                f"{location}.Crop.Settings.StraightenDegrees",
                settings.get("StraightenDegrees", 0),
                -45,
                45,
            )

    primary_id = manifest.get("PrimaryAssetSlotId")
    if primary_id is not None and (not isinstance(primary_id, str) or not primary_id.strip()):
        findings.append(Finding("error", "$.PosterManifest.PrimaryAssetSlotId", "主图槽 ID 必须为非空字符串或 null。"))
        primary_id = None
    primary = slots_by_id.get(primary_id) if isinstance(primary_id, str) else None
    if isinstance(primary_id, str) and primary is None:
        findings.append(Finding("error", "$.PosterManifest.PrimaryAssetSlotId", "主图槽引用不存在。"))
    if primary is not None:
        if enum_value(primary.get("Purpose"), {"photo": 0, "graphic": 1}) != 0:
            findings.append(Finding("error", "$.PosterManifest.PrimaryAssetSlotId", "主图槽必须使用 Photo 用途。"))
        if not slots or not isinstance(slots[0], dict) or slots[0].get("Id") != primary_id:
            findings.append(Finding("error", "$.PosterManifest.AssetSlots", "主图槽必须排在素材槽列表首位。"))
    if canvas_mode == 0:
        if primary is None:
            findings.append(Finding("error", "$.PosterManifest.PrimaryAssetSlotId", "跟随主图画布必须声明主图槽。"))
        elif not (template_dir / "default.jpg").is_file():
            findings.append(Finding("error", "$.PosterManifest.PrimaryAssetSlotId", "跟随主图画布必须提供 default.jpg 默认主图。"))

    if manifest_kind == 1:
        if canvas_mode != 1:
            findings.append(Finding("error", "$.CanvasSizing.Mode", "拼图模板（Kind=Collage）必须使用 Fixed（1）固定画布。"))
        if primary_id is not None:
            findings.append(Finding("error", "$.PosterManifest.PrimaryAssetSlotId", "拼图模板不应声明主图槽（PrimaryAssetSlotId 应为 null）。"))
        if not collage_frame_ids:
            findings.append(Finding("warning", "$.PosterManifest.AssetSlots", "拼图模板建议至少包含一个 IsCollageFrame=true 的照片框。"))
        border = data.get("BorderThickness")
        if isinstance(border, dict) and any((finite_number(border.get(edge)) or 0.0) != 0.0 for edge in ("Top", "Right", "Bottom", "Left")):
            findings.append(Finding("warning", "$.BorderThickness", "拼图编辑界面隐藏了边框厚度，建议将四边设为 0。"))
        frame_props = data.get("FrameProperties")
        if isinstance(frame_props, dict) and frame_props.get("Enabled") is True:
            findings.append(Finding("warning", "$.FrameProperties.Enabled", "拼图编辑界面隐藏了外框设置，建议设为 false。"))

    owners: dict[str, str] = {}
    if primary is not None and isinstance(primary_id, str):
        owners[primary_id] = str(data.get("ID") or "canvas")
        if primary_id in collage_frame_ids:
            findings.append(Finding("error", f"slot[{primary_id}].IsCollageFrame", "主图槽不能同时标记为拼图照片框。"))
    for node_id, (kind, node) in by_id.items():
        metadata = node.get("PosterMetadata")
        slot_id = metadata.get("AssetSlotId") if isinstance(metadata, dict) else None
        if slot_id is None or slot_id == "":
            continue
        if kind not in {"Containers", "Logos"}:
            findings.append(Finding("error", f"node[{node_id}].PosterMetadata.AssetSlotId", "只有容器背景和 Logo 可以拥有普通素材槽。"))
            continue
        if not isinstance(slot_id, str) or slot_id not in slots_by_id:
            findings.append(Finding("error", f"node[{node_id}].PosterMetadata.AssetSlotId", "节点引用的素材槽不存在。"))
            continue
        if slot_id in owners:
            findings.append(Finding("error", f"node[{node_id}].PosterMetadata.AssetSlotId", "一个素材槽不能同时绑定多个所有者。"))
            continue
        owners[slot_id] = node_id
        slot = slots_by_id[slot_id]
        has_default_id = isinstance(slot.get("DefaultAssetId"), str) and bool(slot["DefaultAssetId"].strip())
        has_path = isinstance(node.get("Path"), str) and bool(node["Path"].strip())
        if slot_id in collage_frame_ids:
            if kind != "Containers" or node_id not in root_ids:
                findings.append(Finding("error", f"node[{node_id}].PosterMetadata.AssetSlotId", "拼图照片框槽位只能绑定到根级 WMContainer。"))
            if children.get(node_id):
                findings.append(Finding("error", f"node[{node_id}].PNode", "拼图照片框容器不能包含子节点；请将装饰放在独立根层。"))
            style = node.get("Style") if isinstance(node.get("Style"), dict) else {}
            if style.get("ZIndex") != INT32_MIN:
                findings.append(Finding("error", f"node[{node_id}].Style.ZIndex", f"拼图照片框的 ZIndex 必须为 {INT32_MIN}（int.MinValue）。"))
            if package_mode:
                if has_default_id:
                    findings.append(Finding("error", f"slot[{slot_id}].DefaultAssetId", "拼图模板包保存时必须清空照片框的 DefaultAssetId。"))
                if has_path:
                    findings.append(Finding("error", f"node[{node_id}].Path", "拼图模板包保存时必须清空照片框的 Path。"))
            else:
                if has_default_id or has_path:
                    findings.append(Finding("warning", f"node[{node_id}].Path", "拼图模板文件保存/发布时会自动清空照片框的 Path 与 DefaultAssetId。"))
                if has_default_id and not has_path:
                    findings.append(Finding("error", f"node[{node_id}].Path", "素材槽声明了默认资源，但所属节点没有 Path。"))
        else:
            if has_default_id and not has_path:
                findings.append(Finding("error", f"node[{node_id}].Path", "素材槽声明了默认资源，但所属节点没有 Path。"))
            elif has_path and not has_default_id:
                findings.append(Finding("warning", f"node[{node_id}].PosterMetadata.AssetSlotId", "节点有默认图片，但素材槽未记录 DefaultAssetId。"))

    if manifest_kind == 1:
        frame_owner_ids = {owners[slot_id] for slot_id in collage_frame_ids if slot_id in owners}
        for node_id in root_ids:
            if node_id in frame_owner_ids:
                continue
            _, node = by_id[node_id]
            style = node.get("Style") if isinstance(node.get("Style"), dict) else {}
            if style.get("ZIndex") == INT32_MIN:
                findings.append(Finding("error", f"node[{node_id}].Style.ZIndex", f"非照片框根节点的 ZIndex 不能为 {INT32_MIN}（int.MinValue），否则规范化时会被自动 +1。"))

    for slot_id, slot in slots_by_id.items():
        if slot_id not in owners:
            findings.append(Finding("warning", f"slot[{slot_id}]", f"素材槽“{slot.get('Name') or slot_id}”没有所有者。"))


def validate_config(
    data: Any,
    template_dir: Path,
    strict_assets: bool = False,
    package_mode: bool = False,
) -> list[Finding]:
    findings: list[Finding] = []
    if not isinstance(data, dict):
        return [Finding("error", "$", "配置根节点必须是 JSON 对象。")]
    if data.get("LayoutSchemaVersion") != 2:
        findings.append(Finding("error", "$.LayoutSchemaVersion", "必须固定为 2。"))
    for field in sorted(NON_V2_CANVAS_FIELDS):
        if field in data:
            findings.append(Finding("error", f"$.{field}", "V2 配置不得包含此画布字段。"))
    canvas_mode = validate_canvas_sizing(findings, data)
    validate_frame_ratio(findings, data)
    validate_image_properties(findings, "$.ImageProperties", data.get("ImageProperties"))
    validate_color(findings, "$.BackgroundColor", data.get("BackgroundColor"))
    validate_thickness(findings, "$.BorderThickness", data.get("BorderThickness"), 0, 50)
    canvas_id = data.get("ID")
    if not isinstance(canvas_id, str) or not canvas_id.strip():
        findings.append(Finding("error", "$.ID", "模板 ID 不能为空。"))
    elif not ID_PATTERN.fullmatch(canvas_id):
        findings.append(Finding("warning", "$.ID", "新模板 ID 建议使用 32 位大写十六进制字符串。"))
    if not isinstance(data.get("Name"), str) or not data.get("Name", "").strip():
        findings.append(Finding("warning", "$.Name", "模板名称为空。"))

    nodes: list[tuple[str, dict[str, Any]]] = []
    for name in NODE_ARRAYS:
        value = data.get(name)
        if not isinstance(value, list):
            findings.append(Finding("error", f"$.{name}", "必须存在且为数组。"))
            continue
        for index, node in enumerate(value):
            if not isinstance(node, dict):
                findings.append(Finding("error", f"$.{name}[{index}]", "节点必须是对象。"))
            else:
                nodes.append((name, node))

    by_id: dict[str, tuple[str, dict[str, Any]]] = {}
    children: dict[str, list[tuple[int, str]]] = {}
    root_ids: set[str] = set()
    container_ids: set[str] = set()
    parent_of: dict[str, str] = {}

    for kind, node in nodes:
        node_id = node.get("ID")
        location = f"$.{kind}"
        if not isinstance(node_id, str) or not node_id.strip():
            findings.append(Finding("error", location, "节点 ID 不能为空。"))
            continue
        if node_id in by_id:
            findings.append(Finding("error", f"node[{node_id}]", "节点 ID 重复。"))
            continue
        by_id[node_id] = (kind, node)
        if not ID_PATTERN.fullmatch(node_id):
            findings.append(Finding("warning", f"node[{node_id}].ID", "新节点 ID 建议使用 32 位大写十六进制字符串。"))
        if kind == "Containers":
            container_ids.add(node_id)
        pnode = node.get("PNode")
        if not isinstance(pnode, dict):
            findings.append(Finding("error", f"node[{node_id}].PNode", "必须包含 PID 和 SEQ。"))
            continue
        pid = pnode.get("PID")
        seq = pnode.get("SEQ")
        if not isinstance(pid, str) or not pid:
            findings.append(Finding("error", f"node[{node_id}].PNode.PID", "PID 必须是非空字符串。"))
            continue
        if not isinstance(seq, int) or isinstance(seq, bool) or seq < 0:
            findings.append(Finding("error", f"node[{node_id}].PNode.SEQ", "SEQ 必须是非负整数。"))
            continue
        parent_of[node_id] = pid
        children.setdefault(pid, []).append((seq, node_id))
        if pid == "0":
            root_ids.add(node_id)

    for node_id, (kind, node) in by_id.items():
        pid = parent_of.get(node_id)
        if pid is None:
            continue
        if pid != "0" and pid not in container_ids:
            findings.append(Finding("error", f"node[{node_id}].PNode.PID", f"父容器不存在：{pid}。"))
        if kind == "Containers" and pid != "0":
            parent_pid = parent_of.get(pid)
            if parent_pid != "0":
                findings.append(Finding("error", f"node[{node_id}].PNode.PID", "当前序列化只支持两层容器；不能在二级容器下继续放容器。"))
        prohibited_fields = set(NON_V2_COMMON_NODE_FIELDS)
        if kind == "Containers":
            prohibited_fields.update(NON_V2_CONTAINER_FIELDS)
        elif kind == "Texts":
            prohibited_fields.add("Percent")
        for field in sorted(prohibited_fields):
            if field in node:
                findings.append(Finding("error", f"node[{node_id}].{field}", "V2 布局不得包含此节点顶层字段；请使用 Style 或节点自身的 V2 属性。"))
        validate_style(findings, node, node_id, root=node_id in root_ids)

        if not isinstance(node.get("Enabled"), bool):
            findings.append(Finding("warning", f"node[{node_id}].Enabled", "建议显式写入布尔值。"))
        if "IsLocked" in node and not isinstance(node.get("IsLocked"), bool):
            findings.append(Finding("error", f"node[{node_id}].IsLocked", "必须是布尔值。"))

        style = node.get("Style") if isinstance(node.get("Style"), dict) else {}
        if kind == "Containers":
            validate_color(findings, f"node[{node_id}].BackgroundColor", node.get("BackgroundColor"), optional=True)
            if "LayerRole" in node:
                role = add_enum(findings, f"node[{node_id}].LayerRole", node.get("LayerRole"), {"normal": 0, "collagebackground": 1}, {0, 1})
                if role == 1 and node_id not in root_ids:
                    findings.append(Finding("error", f"node[{node_id}].LayerRole", "CollageBackground 必须是根级容器。"))
            if isinstance(node.get("Border"), dict):
                border = node["Border"]
                add_range(findings, f"node[{node_id}].Border.Width", border.get("Width", 0), 0, 25)
                if "Color" in border:
                    validate_color(findings, f"node[{node_id}].Border.Color", border.get("Color"), optional=True)
                add_enum(findings, f"node[{node_id}].Border.Style", border.get("Style", 0), {"solid": 0, "dashed": 1, "dotted": 2, "dashdot": 3}, {0, 1, 2, 3})
                add_range(findings, f"node[{node_id}].Border.DashLength", border.get("DashLength", 2), 0.25, 20)
                add_range(findings, f"node[{node_id}].Border.GapLength", border.get("GapLength", 1), 0.25, 20)
                if "LineCap" in border:
                    add_enum(findings, f"node[{node_id}].Border.LineCap", border.get("LineCap"), {"flat": 0, "round": 1, "square": 2}, {0, 1, 2})
            if isinstance(node.get("BackgroundGradient"), dict):
                grad = node["BackgroundGradient"]
                add_enum(findings, f"node[{node_id}].BackgroundGradient.Type", grad.get("Type", 0), {"linear": 0, "radial": 1}, {0, 1})
                stops = grad.get("Stops")
                if not isinstance(stops, list) or len(stops) < 2:
                    findings.append(Finding("error", f"node[{node_id}].BackgroundGradient.Stops", "渐变填充至少需要两个色标。"))
                else:
                    for s_idx, stop in enumerate(stops):
                        if not isinstance(stop, dict):
                            findings.append(Finding("error", f"node[{node_id}].BackgroundGradient.Stops[{s_idx}]", "色标必须是对象。"))
                            continue
                        add_range(findings, f"node[{node_id}].BackgroundGradient.Stops[{s_idx}].Offset", stop.get("Offset"), 0, 1)
                        validate_color(findings, f"node[{node_id}].BackgroundGradient.Stops[{s_idx}].Color", stop.get("Color"))
            if isinstance(node.get("BlurMask"), dict):
                bm = node["BlurMask"]
                add_enum(findings, f"node[{node_id}].BlurMask.Type", bm.get("Type", 0), {"linear": 0, "radial": 1}, {0, 1})
                add_range(findings, f"node[{node_id}].BlurMask.StartOffset", bm.get("StartOffset", 0), 0, 1)
                add_range(findings, f"node[{node_id}].BlurMask.EndOffset", bm.get("EndOffset", 1), 0, 1)
            validate_generated_graphic(findings, f"node[{node_id}].GeneratedGraphic", node.get("GeneratedGraphic"))
            properties = node.get("ContainerProperties")
            validate_image_properties(findings, f"node[{node_id}].ContainerProperties", properties)
            if isinstance(properties, dict):
                blur_enabled = properties.get("EnableGaussianBlur", False)
                if not isinstance(blur_enabled, bool):
                    findings.append(Finding("error", f"node[{node_id}].ContainerProperties.EnableGaussianBlur", "必须是布尔值。"))
                elif blur_enabled:
                    add_range(findings, f"node[{node_id}].ContainerProperties.GaussianDeep", properties.get("GaussianDeep"), 1, 60)
                    background = node.get("BackgroundColor")
                    if isinstance(background, str) and COLOR_PATTERN.fullmatch(background) and background[-2:].lower() == "ff":
                        findings.append(Finding("warning", f"node[{node_id}].BackgroundColor", "背景模糊容器使用了不透明背景色，模糊结果会被填充遮住。"))
        if kind == "Texts":
            add_range(findings, f"node[{node_id}].FontSize", node.get("FontSize"), 0.1, 25)
            add_range(findings, f"node[{node_id}].LetterSpacing", node.get("LetterSpacing", 0), -1, 3)
            if "LetterSpacing" not in node:
                findings.append(Finding("warning", f"node[{node_id}].LetterSpacing", "新 V2 文本建议显式写入字距；0 表示字体默认间距。"))
            validate_color(findings, f"node[{node_id}].FontColor", node.get("FontColor"))
            validate_color(findings, f"node[{node_id}].BorderColor", node.get("BorderColor"))
            if "BorderStyle" in node:
                add_enum(findings, f"node[{node_id}].BorderStyle", node.get("BorderStyle"), {"solid": 0, "dashed": 1, "dotted": 2, "dashdot": 3}, {0, 1, 2, 3})
            if "BorderDashLength" in node:
                add_range(findings, f"node[{node_id}].BorderDashLength", node.get("BorderDashLength"), 0.25, 20)
            if "BorderGapLength" in node:
                add_range(findings, f"node[{node_id}].BorderGapLength", node.get("BorderGapLength"), 0.25, 20)
            if "BorderLineCap" in node:
                add_enum(findings, f"node[{node_id}].BorderLineCap", node.get("BorderLineCap"), {"flat": 0, "round": 1, "square": 2}, {0, 1, 2})
            if "TextAlign" in node:
                add_enum(findings, f"node[{node_id}].TextAlign", node.get("TextAlign"), {"start": 0, "center": 1, "end": 2}, {0, 1, 2})
            if "VerticalAlign" in node:
                add_enum(findings, f"node[{node_id}].VerticalAlign", node.get("VerticalAlign"), {"top": 0, "center": 1, "bottom": 2}, {0, 1, 2})
            if "WritingMode" in node:
                add_enum(findings, f"node[{node_id}].WritingMode", node.get("WritingMode"), {"horizontal": 0, "vertical": 1}, {0, 1})
            if "LineHeight" in node:
                add_range(findings, f"node[{node_id}].LineHeight", node.get("LineHeight"), 0.5, 4)
            if isinstance(node.get("TextShadow"), dict):
                sh = node["TextShadow"]
                add_range(findings, f"node[{node_id}].TextShadow.OffsetX", sh.get("OffsetX", 0), -10, 10)
                add_range(findings, f"node[{node_id}].TextShadow.OffsetY", sh.get("OffsetY", 0), -10, 10)
                add_range(findings, f"node[{node_id}].TextShadow.Blur", sh.get("Blur", 0), 0, 10)
                validate_color(findings, f"node[{node_id}].TextShadow.Color", sh.get("Color"), optional=True)
            exifs = node.get("Exifs")
            if not isinstance(exifs, list) or not exifs:
                findings.append(Finding("warning", f"node[{node_id}].Exifs", "文本没有 EXIF/固定文字片段，将渲染为空。"))
            else:
                for entry_index, entry in enumerate(exifs):
                    if not isinstance(entry, dict):
                        findings.append(Finding("error", f"node[{node_id}].Exifs[{entry_index}]", "文本片段必须是对象。"))
                        continue
                    if "SeparatorAfter" in entry and entry["SeparatorAfter"] is not None and not isinstance(entry["SeparatorAfter"], str):
                        findings.append(Finding("error", f"node[{node_id}].Exifs[{entry_index}].SeparatorAfter", "必须是字符串或 null。"))
                    if "EmptyValueFallback" in entry and not isinstance(entry["EmptyValueFallback"], str):
                        findings.append(Finding("error", f"node[{node_id}].Exifs[{entry_index}].EmptyValueFallback", "必须是字符串。"))
                if not node.get("IsDecorative", False) and any(hint in str(node.get("Name", "")) for hint in PHOTO_METADATA_NAME_HINTS) and all(
                    not isinstance(entry, dict) or not str(entry.get("Key", "")).strip() for entry in exifs
                ):
                    findings.append(Finding(
                        "warning",
                        f"node[{node_id}].Exifs",
                        "照片信息文字必须绑定相机元数据 Key，示例值不能写成固定文字。",
                    ))
            if node.get("TextWrap") is True:
                width = style.get("Width") if isinstance(style.get("Width"), dict) else {}
                if enum_value(width.get("Unit"), {"auto": 0, "percent": 1}) != 1:
                    findings.append(Finding("warning", f"node[{node_id}].Style.Width", "换行文本建议设置明确百分比宽度。"))
        elif kind == "Logos":
            add_range(findings, f"node[{node_id}].Percent", node.get("Percent"), 0.01, 100)
            validate_generated_graphic(findings, f"node[{node_id}].GeneratedGraphic", node.get("GeneratedGraphic"))
        elif kind == "Lines":
            if "DashStyle" in node:
                add_enum(findings, f"node[{node_id}].DashStyle", node.get("DashStyle"), {"solid": 0, "dashed": 1, "dotted": 2, "dashdot": 3, "wavy": 4, "double": 5}, set(range(6)))
            if "DashLength" in node:
                add_range(findings, f"node[{node_id}].DashLength", node.get("DashLength"), 0.25, 20)
            if "GapLength" in node:
                add_range(findings, f"node[{node_id}].GapLength", node.get("GapLength"), 0.25, 20)
            if "StartArrow" in node:
                add_enum(findings, f"node[{node_id}].StartArrow", node.get("StartArrow"), {"none": 0, "openarrow": 1, "filledarrow": 2, "dot": 3, "diamond": 4}, set(range(5)))
            if "EndArrow" in node:
                add_enum(findings, f"node[{node_id}].EndArrow", node.get("EndArrow"), {"none": 0, "openarrow": 1, "filledarrow": 2, "dot": 3, "diamond": 4}, set(range(5)))
            if "WaveAmplitude" in node:
                add_range(findings, f"node[{node_id}].WaveAmplitude", node.get("WaveAmplitude"), 0.05, 5)
            if "WaveFrequency" in node:
                add_range(findings, f"node[{node_id}].WaveFrequency", node.get("WaveFrequency"), 0.2, 8)
            if "DoubleLineGap" in node:
                add_range(findings, f"node[{node_id}].DoubleLineGap", node.get("DoubleLineGap"), 0.1, 4)
            if "ArcCurvature" in node:
                add_range(findings, f"node[{node_id}].ArcCurvature", node.get("ArcCurvature"), -1, 1)
            if "LineCap" in node:
                add_enum(findings, f"node[{node_id}].LineCap", node.get("LineCap"), {"flat": 0, "round": 1, "square": 2}, {0, 1, 2})
            add_range(findings, f"node[{node_id}].Thickness", node.get("Thickness"), 1, 20)
            orientation = add_enum(findings, f"node[{node_id}].Orientation", node.get("Orientation"), {"horizontal": 0, "vertical": 1}, {0, 1})
            if orientation is not None:
                length_name, thickness_name = ("Width", "Height") if orientation == 0 else ("Height", "Width")
                length = style.get(length_name) if isinstance(style.get(length_name), dict) else {}
                thickness_axis = style.get(thickness_name) if isinstance(style.get(thickness_name), dict) else {}
                length_unit = enum_value(length.get("Unit"), {"auto": 0, "percent": 1})
                thickness_unit = enum_value(thickness_axis.get("Unit"), {"auto": 0, "percent": 1})
                if length_unit != 1:
                    findings.append(Finding(
                        "error",
                        f"node[{node_id}].Style.{length_name}",
                        "V2 分割线长度必须写入方向对应的 Percent 轴。",
                    ))
                if thickness_unit != 0:
                    findings.append(Finding(
                        "error",
                        f"node[{node_id}].Style.{thickness_name}",
                        "分割线粗细轴必须保持 Auto；粗细只由 Thickness 控制。",
                    ))
            validate_color(findings, f"node[{node_id}].Color", node.get("Color"))

    for pid, entries in children.items():
        seen_seq: set[int] = set()
        for seq, node_id in entries:
            if seq in seen_seq:
                findings.append(Finding("error", f"parent[{pid}].SEQ", f"同一父节点 SEQ={seq} 重复（包含 {node_id}）。"))
            seen_seq.add(seq)
        expected = list(range(len(entries)))
        actual = sorted(seq for seq, _ in entries)
        if actual != expected:
            findings.append(Finding("error", f"parent[{pid}].SEQ", f"必须连续编号 0..{max(0, len(entries)-1)}，当前为 {actual}。"))

    for node_id in by_id:
        seen: set[str] = set()
        current = node_id
        while current != "0":
            if current in seen:
                findings.append(Finding("error", f"node[{node_id}].PNode.PID", "层级存在循环引用。"))
                break
            seen.add(current)
            current = parent_of.get(current, "0")

    validate_primary_viewport(findings, data, canvas_mode)
    validate_sheet_presentation(findings, data)
    validate_poster_manifest(
        findings,
        data,
        by_id,
        root_ids,
        children,
        canvas_mode,
        template_dir,
        package_mode=package_mode,
    )
    validate_assets(findings, nodes, template_dir, strict_assets)
    return findings


def validate_primary_viewport(findings: list[Finding], data: dict[str, Any], canvas_mode: int | None) -> None:
    vp = data.get("PrimaryViewport")
    if vp is None:
        return
    if not isinstance(vp, dict):
        findings.append(Finding("error", "$.PrimaryViewport", "必须是对象。"))
        return
    if canvas_mode != 1:
        findings.append(Finding("error", "$.PrimaryViewport", "PrimaryViewport 仅适用于 Fixed 画布。"))
    manifest = data.get("PosterManifest") if isinstance(data.get("PosterManifest"), dict) else {}
    if not manifest.get("PrimaryAssetSlotId"):
        findings.append(Finding("error", "$.PrimaryViewport", "使用 PrimaryViewport 时必须声明 PrimaryAssetSlotId。"))
    add_range(findings, "$.PrimaryViewport.Left", vp.get("Left"), -50, 150)
    add_range(findings, "$.PrimaryViewport.Top", vp.get("Top"), -50, 150)
    add_range(findings, "$.PrimaryViewport.Width", vp.get("Width"), 0.1, 100)
    add_range(findings, "$.PrimaryViewport.Height", vp.get("Height"), 0.1, 100)
    add_range(findings, "$.PrimaryViewport.CornerRadius", vp.get("CornerRadius", 0), 0, 50)
    add_range(findings, "$.PrimaryViewport.Rotation", vp.get("Rotation", 0), -180, 180, high_inclusive=False)


def validate_sheet_presentation(findings: list[Finding], data: dict[str, Any]) -> None:
    sp = data.get("SheetPresentation")
    if sp is None:
        return
    if not isinstance(sp, dict):
        findings.append(Finding("error", "$.SheetPresentation", "必须是对象。"))
        return
    validate_color(findings, "$.SheetPresentation.BackdropColor", sp.get("BackdropColor"), optional=True)
    validate_color(findings, "$.SheetPresentation.ShadowColor", sp.get("ShadowColor"), optional=True)
    validate_color(findings, "$.SheetPresentation.EdgeColor", sp.get("EdgeColor"), optional=True)
    add_range(findings, "$.SheetPresentation.EdgeWidth", sp.get("EdgeWidth", 0.08), 0, 5)
    if "EdgeStyle" in sp:
        add_enum(findings, "$.SheetPresentation.EdgeStyle", sp.get("EdgeStyle"), {"solid": 0, "dashed": 1, "dotted": 2, "dashdot": 3}, {0, 1, 2, 3})
    validate_color(findings, "$.SheetPresentation.TopTapeColor", sp.get("TopTapeColor"), optional=True)
    validate_color(findings, "$.SheetPresentation.BottomTapeColor", sp.get("BottomTapeColor"), optional=True)
    add_range(findings, "$.SheetPresentation.Rotation", sp.get("Rotation", 0), -180, 180, high_inclusive=False)
    add_range(findings, "$.SheetPresentation.Scale", sp.get("Scale", 0.88), 0.5, 1.0)
    add_range(findings, "$.SheetPresentation.CornerRadius", sp.get("CornerRadius", 0), 0, 15)
    add_range(findings, "$.SheetPresentation.ShadowRange", sp.get("ShadowRange", 22), 0, 80)
    add_range(findings, "$.SheetPresentation.TopTapeWidthPercent", sp.get("TopTapeWidthPercent", 22), 4, 80)
    add_range(findings, "$.SheetPresentation.TopTapeHeightPercent", sp.get("TopTapeHeightPercent", 3.2), 1, 15)
    add_range(findings, "$.SheetPresentation.TopTapeTiltDegrees", sp.get("TopTapeTiltDegrees", 0), -45, 45)
    add_range(findings, "$.SheetPresentation.BottomTapeWidthPercent", sp.get("BottomTapeWidthPercent", 20), 4, 80)
    add_range(findings, "$.SheetPresentation.BottomTapeHeightPercent", sp.get("BottomTapeHeightPercent", 2.8), 1, 15)
    add_range(findings, "$.SheetPresentation.BottomTapeTiltDegrees", sp.get("BottomTapeTiltDegrees", 0), -45, 45)


def validate_generated_graphic(findings: list[Finding], location: str, value: Any) -> None:
    if value is None:
        return
    if not isinstance(value, dict):
        findings.append(Finding("error", location, "必须是 GeneratedGraphic 对象。"))
        return
    kind = add_enum(findings, f"{location}.Kind", value.get("Kind", 0),
                    {"none": 0, "barcode": 1, "qrcode": 2, "stampframe": 3, "postmarkstamp": 4,
                     "calendargrid": 5, "colorswatchbar": 6, "spiralrings": 7, "washitape": 8, "ornament": 9},
                    set(range(10)))
    if not kind:
        return
    add_range(findings, f"{location}.ToothRadius", value.get("ToothRadius", 1.1), 0, 15)
    add_range(findings, f"{location}.ToothPitch", value.get("ToothPitch", 3.2), 0.5, 30)
    add_range(findings, f"{location}.NotchYPercent", value.get("NotchYPercent", 0), 0, 100)
    add_range(findings, f"{location}.NotchXPercent", value.get("NotchXPercent", 0), 0, 100)
    add_range(findings, f"{location}.PerforationYPercent", value.get("PerforationYPercent", 0), 0, 100)
    add_range(findings, f"{location}.PerforationXPercent", value.get("PerforationXPercent", 0), 0, 100)
    if kind == 5:
        add_range(findings, f"{location}.Year", value.get("Year", 2026), 1970, 2100)
        add_range(findings, f"{location}.Month", value.get("Month", 1), 1, 12)
    if kind == 6:
        add_range(findings, f"{location}.SwatchCount", value.get("SwatchCount", 5), 1, 8)
        add_range(findings, f"{location}.SwatchGapPercent", value.get("SwatchGapPercent", 1.2), 0, 15)
        add_range(findings, f"{location}.SwatchCornerRadiusPercent", value.get("SwatchCornerRadiusPercent", 0), 0, 25)
    if kind == 7:
        add_range(findings, f"{location}.RingCount", value.get("RingCount", 9), 2, 32)
    if kind == 8:
        add_range(findings, f"{location}.TapeTiltDegrees", value.get("TapeTiltDegrees", 0), -45, 45)
    if kind == 9:
        add_enum(findings, f"{location}.OrnamentStyle", value.get("OrnamentStyle", 0),
                 {"sparkle": 0, "leafsprig": 1, "heartoutline": 2, "bokehdot": 3, "sealdivider": 4}, set(range(5)))


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("config", type=Path, help="config.json 路径")
    parser.add_argument("--template-dir", type=Path, help="模板资源根目录，默认使用 config.json 所在目录")
    parser.add_argument("--strict-assets", action="store_true", help="将缺失的可选 Logo/字体资源也视为错误")
    parser.add_argument("--package", action="store_true", help="按保存/发布包模式校验（拼图照片框 Path 与 DefaultAssetId 必须为空）")
    args = parser.parse_args()

    try:
        data = json.loads(args.config.read_text(encoding="utf-8"))
    except FileNotFoundError:
        print(f"ERROR $.config: 文件不存在：{args.config}", file=sys.stderr)
        return 2
    except (OSError, json.JSONDecodeError) as exc:
        print(f"ERROR $.config: 无法读取 JSON：{exc}", file=sys.stderr)
        return 2

    template_dir = (args.template_dir or args.config.parent).resolve()
    findings = validate_config(data, template_dir, args.strict_assets, package_mode=args.package)
    for finding in findings:
        print(f"{finding.severity.upper()} {finding.location}: {finding.message}")
    errors = sum(item.severity == "error" for item in findings)
    warnings = sum(item.severity == "warning" for item in findings)
    node_count = sum(len(data.get(name, [])) for name in NODE_ARRAYS if isinstance(data.get(name), list))
    print(f"SUMMARY nodes={node_count} errors={errors} warnings={warnings}")
    return 1 if errors else 0


if __name__ == "__main__":
    raise SystemExit(main())
