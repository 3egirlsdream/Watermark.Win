use crate::v2_graphics::*;
use crate::*;
use serde_json::{json, Value};
use std::collections::{BTreeMap, HashMap, HashSet};
use std::path::Path;

pub(crate) fn is_v2_config(cfg: &Value) -> bool {
    let ver = cfg
        .get("LayoutSchemaVersion")
        .and_then(|v| v.as_i64())
        .unwrap_or(1);
    let kind = cfg
        .pointer("/PosterManifest/Kind")
        .and_then(|v| v.as_i64());
    ver >= 2 || kind.is_some()
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum V2Kind {
    Container,
    Text,
    Logo,
    Line,
}

#[derive(Clone)]
struct V2Node<'a> {
    id: String,
    kind: V2Kind,
    seq: i64,
    pid: String,
    style: &'a Value,
    raw: &'a Value,
    layer_tier: i32,
}

#[derive(Clone, Copy)]
struct Rect {
    x: f64,
    y: f64,
    w: f64,
    h: f64,
}

impl Rect {
    fn right(self) -> f64 {
        self.x + self.w
    }
    fn bottom(self) -> f64 {
        self.y + self.h
    }
}

#[derive(Clone, Copy)]
struct Insets {
    left: f64,
    top: f64,
    right: f64,
    bottom: f64,
}

#[derive(Clone, Copy)]
struct Measured {
    w: f64,
    h: f64,
    baseline: f64,
}

#[derive(Clone)]
struct PlacedNode<'a> {
    node: V2Node<'a>,
    box_rect: Rect,
    clip_rect: Rect,
}

fn read_style_len(obj: Option<&Value>, key: &str, owner: f64) -> Option<f64> {
    let len = obj?.get(key)?;
    if len.is_null() {
        return None;
    }
    let unit = enum_i64(len.get("Unit"), 0, |s| match s {
        "percent" => 1,
        "px" => 2,
        _ => 0,
    });
    let val = len.get("Value").and_then(|v| v.as_f64())?;
    match unit {
        1 => Some(owner * val / 100.0),
        2 => Some(val),
        _ => None,
    }
}

fn is_style_auto(style: &Value, key: &str) -> bool {
    let Some(len) = style.get(key) else {
        return true;
    };
    if len.is_null() {
        return true;
    }
    enum_i64(len.get("Unit"), 0, |s| match s {
        "percent" => 1,
        "px" => 2,
        _ => 0,
    }) == 0
}

fn read_insets(style: &Value, key: &str, short_unit: f64) -> Insets {
    let t = style.get(key);
    Insets {
        left: num_field(t, "Left", 0.0) * short_unit,
        top: num_field(t, "Top", 0.0) * short_unit,
        right: num_field(t, "Right", 0.0) * short_unit,
        bottom: num_field(t, "Bottom", 0.0) * short_unit,
    }
}

fn style_z_index(style: &Value) -> i64 {
    style.get("ZIndex").and_then(|v| v.as_i64()).unwrap_or(0)
}

fn style_opacity(style: &Value) -> f64 {
    style
        .get("Opacity")
        .and_then(|v| v.as_f64())
        .unwrap_or(1.0)
        .clamp(0.0, 1.0)
}

fn style_blend_mode(style: &Value) -> Option<&'static str> {
    let m = enum_i64(style.get("BlendMode"), 0, |s| match s {
        "multiply" => 1,
        "screen" => 2,
        "overlay" => 3,
        "darken" => 4,
        "lighten" => 5,
        _ => 0,
    });
    match m {
        1 => Some("multiply"),
        2 => Some("screen"),
        3 => Some("overlay"),
        4 => Some("darken"),
        5 => Some("lighten"),
        _ => None,
    }
}

fn style_transform(style: &Value) -> (f64, f64, f64, f64, f64) {
    let tr = style.get("Transform");
    let ox = num_field(tr, "OffsetXPercent", 0.0);
    let oy = num_field(tr, "OffsetYPercent", 0.0);
    let sx = num_field(tr, "ScaleX", 1.0).clamp(0.1, 4.0);
    let sy = num_field(tr, "ScaleY", 1.0).clamp(0.1, 4.0);
    let rot = num_field(tr, "Rotation", 0.0);
    (ox, oy, sx, sy, rot)
}

fn slot_fit_str(slot: &Value) -> &'static str {
    let fit = enum_i64(slot.get("Fit"), 0, |s| match s {
        "contain" => 1,
        "fill" => 2,
        _ => 0,
    });
    match fit {
        1 => "contain",
        2 => "fill",
        _ => "cover",
    }
}

fn place_contained_photo(b: Rect, iw: f64, ih: f64, zoom: f64, cx: f64, cy: f64) -> Rect {
    let base_scale = (b.w / iw).min(b.h / ih);
    let fw = iw * base_scale;
    let fh = ih * base_scale;
    let z = zoom.clamp(0.1, 32.0);
    let w = fw * z;
    let h = fh * z;
    let start = |origin: f64, avail: f64, size: f64, center: f64| -> f64 {
        if size <= avail {
            origin + (avail - size) / 2.0
        } else {
            origin + (avail / 2.0 - center * size).clamp(avail - size, 0.0)
        }
    };
    Rect {
        x: start(b.x, b.w, w, cx),
        y: start(b.y, b.h, h, cy),
        w,
        h,
    }
}

fn apply_slot_image_props(
    slot: Option<&Value>,
    photo_path: &str,
    box_rect: Rect,
    layer: &mut Value,
) {
    let Some(s) = slot else {
        return;
    };
    let mut has_src_rect = false;
    if let Some(crop_settings) = s.pointer("/Crop/Settings").filter(|v| v.is_object()) {
        let vw = num_field(Some(crop_settings), "VisibleWidth", 1.0).clamp(0.01, 1.0);
        let vh = num_field(Some(crop_settings), "VisibleHeight", 1.0).clamp(0.01, 1.0);
        let cx = num_field(Some(crop_settings), "CenterX", 0.5).clamp(0.0, 1.0);
        let cy = num_field(Some(crop_settings), "CenterY", 0.5).clamp(0.0, 1.0);
        if vw < 0.9999 || vh < 0.9999 || (cx - 0.5).abs() > 0.0001 || (cy - 0.5).abs() > 0.0001 {
            let x = (cx - vw * 0.5).clamp(0.0, 1.0 - vw);
            let y = (cy - vh * 0.5).clamp(0.0, 1.0 - vh);
            layer["srcRect"] = json!({
                "x": x,
                "y": y,
                "width": vw,
                "height": vh,
                "normalized": true
            });
            has_src_rect = true;
        }
        if bool_field(Some(crop_settings), "FlipHorizontal", false) {
            layer["flipX"] = json!(true);
        }
        if bool_field(Some(crop_settings), "FlipVertical", false) {
            layer["flipY"] = json!(true);
        }
        let qt = crop_settings
            .get("QuarterTurns")
            .and_then(|v| v.as_i64())
            .unwrap_or(0)
            .rem_euclid(4);
        let straighten = num_field(Some(crop_settings), "StraightenDegrees", 0.0).clamp(-30.0, 30.0);
        let extra_rot = (qt as f64) * 90.0 + straighten;
        if extra_rot.abs() > 0.01 {
            let prev = layer.get("rotation").and_then(|v| v.as_f64()).unwrap_or(0.0);
            layer["rotation"] = json!(prev + extra_rot);
            layer["anchor"] = json!([0.5, 0.5]);
        }
    } else if let Some(rot_deg) = s.pointer("/Crop/RotationDegrees").and_then(|v| v.as_f64()) {
        if rot_deg.abs() > 0.01 {
            let prev = layer.get("rotation").and_then(|v| v.as_f64()).unwrap_or(0.0);
            layer["rotation"] = json!(prev + rot_deg.clamp(-30.0, 30.0));
            layer["anchor"] = json!([0.5, 0.5]);
        }
    }

    if !has_src_rect && slot_fit_str(s) == "contain" {
        if let Some(cpv) = s.get("ContainedPhotoView").filter(|v| v.is_object()) {
            let zoom = num_field(Some(cpv), "Zoom", 1.0).clamp(0.1, 32.0);
            if (zoom - 1.0).abs() > 0.001 {
                if let Ok(info) = host::exif_read(photo_path) {
                    let iw = info.get("width").and_then(|v| v.as_f64()).unwrap_or(0.0);
                    let ih = info.get("height").and_then(|v| v.as_f64()).unwrap_or(0.0);
                    if iw > 0.0 && ih > 0.0 {
                        let cx = num_field(Some(cpv), "CenterX", 0.5).clamp(0.0, 1.0);
                        let cy = num_field(Some(cpv), "CenterY", 0.5).clamp(0.0, 1.0);
                        let placed = place_contained_photo(box_rect, iw, ih, zoom, cx, cy);
                        layer["x"] = json!(placed.x);
                        layer["y"] = json!(placed.y);
                        layer["width"] = json!(placed.w);
                        layer["height"] = json!(placed.h);
                        layer["fit"] = json!("fill");
                        layer["clipRect"] = json!({
                            "x": box_rect.x,
                            "y": box_rect.y,
                            "width": box_rect.w,
                            "height": box_rect.h
                        });
                    }
                }
            }
        }
    }

    if let Some(tone) = s.get("ToneOverride").filter(|v| v.is_object()) {
        let grayscale = bool_field(Some(tone), "Grayscale", false);
        let warmth = num_field(Some(tone), "Warmth", 0.0).clamp(-1.0, 1.0);
        let contrast = num_field(Some(tone), "Contrast", 0.0).clamp(-1.0, 1.0);
        let vignette = num_field(Some(tone), "Vignette", 0.0).clamp(0.0, 1.0);
        if grayscale || warmth.abs() > 0.001 || contrast.abs() > 0.001 || vignette > 0.001 {
            layer["tone"] = json!({
                "grayscale": grayscale,
                "warmth": warmth,
                "contrast": contrast,
                "vignette": vignette
            });
        }
    }
}

fn extract_blur_mask_json(container: &Value) -> Option<Value> {
    let bm = container.get("BlurMask").filter(|v| v.is_object())?;
    let ty = enum_i64(bm.get("Type"), 0, |s| match s {
        "radial" => 1,
        _ => 0,
    });
    Some(json!({
        "type": if ty == 1 { "radial" } else { "linear" },
        "angle": num_field(Some(bm), "Angle", 90.0),
        "startOffset": num_field(Some(bm), "StartOffset", 0.0).clamp(0.0, 1.0),
        "endOffset": num_field(Some(bm), "EndOffset", 1.0).clamp(0.0, 1.0),
        "invert": bool_field(Some(bm), "Invert", false)
    }))
}

fn generated_graphic_kind(g: &Value) -> i64 {
    enum_i64(g.get("Kind"), 0, |s| match s {
        "barcode" => 1,
        "qrcode" => 2,
        "stampframe" => 3,
        "postmarkstamp" => 4,
        "calendargrid" => 5,
        "colorswatchbar" => 6,
        "spiralrings" => 7,
        "washitape" => 8,
        "ornament" => 9,
        _ => 0,
    })
}

fn build_qr_layer(b: Rect, g: &Value, exif_map: &BTreeMap<String, String>) -> Value {
    let data = json_str(g, &["ExifKey"])
        .filter(|k| !k.trim().is_empty())
        .and_then(|k| exif_map.get(&k).filter(|v| !v.trim().is_empty()).cloned())
        .or_else(|| json_str(g, &["Data"]).filter(|s| !s.trim().is_empty()))
        .unwrap_or_else(|| "https://watermark".to_string());
    let color = parse_wm_color(
        json_str(g, &["Color"])
            .as_deref()
            .unwrap_or("#000000FF"),
    );
    let mut layer = json!({
        "type": "qr",
        "data": data,
        "x": b.x,
        "y": b.y,
        "width": b.w,
        "height": b.h,
        "color": color,
        "quietZone": 2
    });
    if let Some(bg) = json_str(g, &["BackgroundColor"]).filter(|s| !s.trim().is_empty()) {
        layer["backgroundColor"] = json!(parse_wm_color(&bg));
    }
    layer
}

fn resolve_swatch_override(g: &Value, source_path: Option<&str>) -> Option<Vec<String>> {
    if generated_graphic_kind(g) != 6 {
        return None;
    }
    let has_static = g
        .get("SwatchColors")
        .and_then(|v| v.as_array())
        .is_some_and(|arr| !arr.is_empty());
    if has_static {
        return None;
    }
    let src = source_path?;
    let cnt = g
        .get("SwatchCount")
        .and_then(|v| v.as_i64())
        .unwrap_or(5)
        .clamp(1, 8) as i32;
    host::image_palette(src, Some(cnt))
        .ok()
        .filter(|v| !v.is_empty())
}

fn sheet_is_active(sheet: Option<&Value>) -> bool {
    let Some(s) = sheet else {
        return false;
    };
    num_field(Some(s), "Rotation", 0.0).abs() > 0.001
        || num_field(Some(s), "Scale", 1.0) < 0.999
        || num_field(Some(s), "CornerRadius", 0.0) > 0.001
        || json_str(s, &["TopTapeColor"]).is_some_and(|c| !c.trim().is_empty())
        || json_str(s, &["BottomTapeColor"]).is_some_and(|c| !c.trim().is_empty())
}

fn build_slot_map(cfg: &Value) -> (Option<String>, HashMap<String, Value>, Vec<String>) {
    let primary_id = cfg
        .pointer("/PosterManifest/PrimaryAssetSlotId")
        .and_then(|v| v.as_str())
        .filter(|s| !s.trim().is_empty())
        .map(|s| s.to_string());
    let mut map = HashMap::new();
    let mut collage_order = Vec::new();
    if let Some(arr) = cfg
        .pointer("/PosterManifest/AssetSlots")
        .and_then(|v| v.as_array())
    {
        for s in arr {
            if let Some(id) = json_str(s, &["Id", "id"]).filter(|x| !x.is_empty()) {
                if bool_field(Some(s), "IsCollageFrame", false) {
                    collage_order.push(id.clone());
                }
                map.insert(id, s.clone());
            }
        }
    }
    (primary_id, map, collage_order)
}

fn collect_v2_nodes<'a>(
    cfg: &'a Value,
    collage_slot_set: &HashSet<String>,
) -> (Vec<V2Node<'a>>, BTreeMap<String, Vec<V2Node<'a>>>) {
    let mut roots = Vec::new();
    let mut by_pid: BTreeMap<String, Vec<V2Node<'a>>> = BTreeMap::new();
    let empty_obj = Box::leak(Box::new(json!({})));

    let mut push_arr = |key: &str, kind: V2Kind| {
        if let Some(arr) = cfg.get(key).and_then(|v| v.as_array()) {
            for raw in arr {
                if !bool_field(Some(raw), "Enabled", true) {
                    continue;
                }
                let id = json_str(raw, &["ID", "id"]).unwrap_or_default();
                let pid = raw
                    .pointer("/PNode/PID")
                    .and_then(|v| v.as_str())
                    .filter(|s| !s.is_empty())
                    .unwrap_or("0")
                    .to_string();
                let seq = raw.pointer("/PNode/SEQ").and_then(|v| v.as_i64()).unwrap_or(0);
                let style = raw.get("Style").unwrap_or(empty_obj);
                let layer_tier = if kind == V2Kind::Container
                    && enum_i64(raw.get("LayerRole"), 0, |s| match s {
                        "collagebackground" => 1,
                        _ => 0,
                    }) == 1
                {
                    0
                } else if raw
                    .pointer("/PosterMetadata/AssetSlotId")
                    .and_then(|v| v.as_str())
                    .is_some_and(|sid| collage_slot_set.contains(sid))
                {
                    1
                } else {
                    2
                };
                let node = V2Node {
                    id,
                    kind,
                    seq,
                    pid: pid.clone(),
                    style,
                    raw,
                    layer_tier,
                };
                if pid == "0" {
                    roots.push(node);
                } else {
                    by_pid.entry(pid).or_default().push(node);
                }
            }
        }
    };

    push_arr("Containers", V2Kind::Container);
    push_arr("Texts", V2Kind::Text);
    push_arr("Logos", V2Kind::Logo);
    push_arr("Lines", V2Kind::Line);

    roots.sort_by_key(|n| (n.layer_tier, style_z_index(n.style), n.seq));
    for children in by_pid.values_mut() {
        children.sort_by_key(|n| n.seq);
    }
    (roots, by_pid)
}

struct V2TextPrepared {
    lines: Vec<(String, Vec<Value>)>, // plain text fallback + styled spans per line
    font_px: f64,
    letter_spacing: f64,
    line_height_px: f64,
    color: String,
    bold: bool,
    italic: bool,
    font_path: Option<String>,
    font_family: Option<String>,
    vertical: bool,
    chars: Vec<String>,
    measured_w: f64,
    measured_h: f64,
    baseline: f64,
}

pub(crate) fn resolve_v2_font(raw: &Value, tpl_dir: &str) -> (Option<String>, Option<String>) {
    let ff = json_str(raw, &["FontFamily"]).filter(|s| !s.trim().is_empty());
    let Some(name) = ff else {
        return (None, None);
    };
    let clean = name.rsplit(['/', '\\']).next().unwrap_or(&name).trim();
    if !clean.is_empty() && !clean.contains("..") {
        for candidate in [
            format!("{tpl_dir}/fonts/{clean}"),
            format!("{tpl_dir}/{clean}"),
            format!("/data/fonts/{clean}"),
        ] {
            if Path::new(&candidate).is_file() {
                return (Some(candidate), None);
            }
        }
    }
    let lower = clean.to_ascii_lowercase();
    if lower.ends_with(".ttf") || lower.ends_with(".otf") || lower.ends_with(".ttc") {
        let stem_name = clean.rsplit_once('.').map(|(a, _)| a).unwrap_or(clean);
        return (None, Some(stem_name.to_string()));
    }
    (None, Some(clean.to_string()))
}

fn prepare_v2_text(
    raw: &Value,
    exif_map: &BTreeMap<String, String>,
    tpl_dir: &str,
    short_unit: f64,
    xs: f64,
) -> V2TextPrepared {
    let raw_fs = num_field(Some(raw), "FontSize", 2.0);
    // V2 FontSize is short-edge percent (typically 0.1..25); guard against legacy px configs.
    let font_px = if raw_fs <= 30.0 {
        (raw_fs * short_unit).max(8.0)
    } else {
        (raw_fs * xs).max(8.0)
    };
    let letter_spacing = num_field(Some(raw), "LetterSpacing", 0.0) * short_unit;
    let line_height = num_field(Some(raw), "LineHeight", 1.25).clamp(0.5, 4.0);
    let line_height_px = (font_px * line_height).max(font_px);
    let bold = bool_field(Some(raw), "IsBold", false);
    let italic = bool_field(Some(raw), "IsItalic", false);
    let color = parse_wm_color(
        json_str(raw, &["FontColor"])
            .as_deref()
            .unwrap_or("#FF000000"),
    );
    let (font_path, font_family) = resolve_v2_font(raw, tpl_dir);
    let vertical = enum_i64(raw.get("WritingMode"), 0, |s| match s {
        "vertical" => 1,
        _ => 0,
    }) == 1;

    // Build line-split spans honoring SeparatorAfter (null => " ", "" => "", "\n" => break)
    // and EmptyValueFallback (empty => hide whole dynamic segment!).
    let mut lines: Vec<(String, Vec<Value>)> = vec![(String::new(), Vec::new())];
    if let Some(exifs) = raw.get("Exifs").and_then(|v| v.as_array()) {
        for (idx, item) in exifs.iter().enumerate() {
            let key = json_str(item, &["Key"]).unwrap_or_default();
            let prefix = json_str(item, &["Prefix"]).unwrap_or_default();
            let suffix = json_str(item, &["Suffix"]).unwrap_or_default();
            let fallback = json_str(item, &["EmptyValueFallback"]).unwrap_or_default();
            let raw_val = if key.is_empty() {
                json_str(item, &["Value"]).unwrap_or_default()
            } else if let Some(found) = exif_map.get(&key).filter(|s| !s.trim().is_empty()) {
                format_exif_value(item, found)
            } else if !fallback.is_empty() {
                fallback
            } else {
                // V2 rule: missing EXIF key + empty EmptyValueFallback hides prefix/value/suffix completely.
                continue;
            };
            let sep_after = match item.get("SeparatorAfter") {
                Some(Value::String(s)) => s.clone(),
                _ => " ".to_string(),
            };
            let parts = [
                (prefix, item.get("PrefixStyle")),
                (raw_val, item.get("ValueStyle")),
                (suffix, item.get("SuffixStyle")),
            ];
            for (seg_txt, seg_style) in parts {
                if seg_txt.is_empty() {
                    continue;
                }
                let (sc, sb, si, sfp, sff, s_override_fs) = if let Some(st) = seg_style {
                    if bool_field(Some(st), "Enabled", false) {
                        let c = json_str(st, &["FontColor"])
                            .map(|v| parse_wm_color(&v))
                            .unwrap_or_else(|| color.clone());
                        let (fp, ff) = resolve_v2_font(st, tpl_dir);
                        let ov = num_field(Some(st), "OverrideFontSize", 0.0);
                        let ov_px = if ov > 0.0 {
                            Some(if ov <= 30.0 { ov * short_unit } else { ov * xs })
                        } else {
                            None
                        };
                        (
                            c,
                            bool_field(Some(st), "IsBold", bold),
                            bool_field(Some(st), "IsItalic", italic),
                            fp.or_else(|| font_path.clone()),
                            ff.or_else(|| font_family.clone()),
                            ov_px,
                        )
                    } else {
                        (color.clone(), bold, italic, font_path.clone(), font_family.clone(), None)
                    }
                } else {
                    (color.clone(), bold, italic, font_path.clone(), font_family.clone(), None)
                };
                for (li, chunk) in seg_txt.split('\n').enumerate() {
                    if li > 0 {
                        lines.push((String::new(), Vec::new()));
                    }
                    if !chunk.is_empty() {
                        let cur = lines.last_mut().unwrap();
                        cur.0.push_str(chunk);
                        let mut span = json!({
                            "text": chunk,
                            "color": sc,
                            "fontWeight": if sb { "bold" } else { "regular" },
                            "italic": si
                        });
                        if let Some(fp) = sfp.as_deref() {
                            span["fontPath"] = json!(fp);
                        } else if let Some(ff) = sff.as_deref() {
                            span["fontFamily"] = json!(ff);
                        }
                        if let Some(px) = s_override_fs {
                            span["fontSize"] = json!(px);
                        }
                        cur.1.push(span);
                    }
                }
            }
            if idx + 1 < exifs.len() && !sep_after.is_empty() {
                if sep_after == "\n" {
                    lines.push((String::new(), Vec::new()));
                } else {
                    let cur = lines.last_mut().unwrap();
                    cur.0.push_str(&sep_after);
                    cur.1.push(json!({
                        "text": sep_after,
                        "color": color,
                        "fontWeight": if bold { "bold" } else { "regular" },
                        "italic": italic
                    }));
                }
            }
        }
    }
    // Trim trailing whitespace-only separator on the final line.
    if let Some((plain, spans)) = lines.last_mut() {
        if plain.ends_with(' ') && spans.last().and_then(|s| s.get("text")).and_then(|v| v.as_str()) == Some(" ") {
            plain.pop();
            spans.pop();
        }
    }
    let full_text: String = lines.iter().map(|(p, _)| p.as_str()).collect::<Vec<_>>().join("");
    let chars: Vec<String> = full_text.chars().map(|c| c.to_string()).collect();
    let enable_border = bool_field(Some(raw), "EnableBorder", false);
    let inset = if enable_border {
        (num_field(Some(raw), "BorderPadding", 0.0) + num_field(Some(raw), "BorderWidth", 1.0)) * xs * 2.0
    } else {
        0.0
    };

    let (measured_w, measured_h, baseline) = if vertical {
        let count = chars.len().max(1) as f64;
        let w = font_px * 1.15 + inset;
        let h = count * line_height_px + inset;
        (w, h, h)
    } else {
        let mut max_w = 0.0_f64;
        for (plain, _) in &lines {
            if plain.is_empty() {
                continue;
            }
            let w = measure_text_width(
                plain,
                font_px,
                letter_spacing,
                bold,
                italic,
                font_path.as_deref(),
                font_family.as_deref(),
            );
            max_w = max_w.max(w);
        }
        let h = lines.len().max(1) as f64 * line_height_px + inset;
        (max_w + inset, h, font_px + inset * 0.5)
    };

    V2TextPrepared {
        lines,
        font_px,
        letter_spacing,
        line_height_px,
        color,
        bold,
        italic,
        font_path,
        font_family,
        vertical,
        chars,
        measured_w,
        measured_h,
        baseline,
    }
}

fn measure_text_width(
    text: &str,
    font_px: f64,
    letter_spacing: f64,
    bold: bool,
    italic: bool,
    font_path: Option<&str>,
    font_family: Option<&str>,
) -> f64 {
    let mut req = json!({
        "text": text,
        "fontSize": font_px,
        "fontWeight": if bold { "bold" } else { "regular" },
        "italic": italic,
        "letterSpacing": letter_spacing
    });
    if let Some(fp) = font_path {
        req["fontPath"] = json!(fp);
    } else if let Some(ff) = font_family {
        req["fontFamily"] = json!(ff);
    }
    if let Ok(res) = host::canvas_measure_text_typed(&req) {
        if res.width > 0.0 {
            return res.width;
        }
    }
    let char_count = text.chars().count() as f64;
    (char_count * font_px * 0.58 + (char_count - 1.0).max(0.0) * letter_spacing).max(0.0)
}

fn measure_v2_node(
    node: &V2Node<'_>,
    by_pid: &BTreeMap<String, Vec<V2Node<'_>>>,
    exif_map: &BTreeMap<String, String>,
    tpl_dir: &str,
    short_unit: f64,
    xs: f64,
) -> Measured {
    match node.kind {
        V2Kind::Text => {
            let p = prepare_v2_text(node.raw, exif_map, tpl_dir, short_unit, xs);
            Measured {
                w: p.measured_w,
                h: p.measured_h,
                baseline: p.baseline,
            }
        }
        V2Kind::Logo => {
            let pct = num_field(Some(node.raw), "Percent", 4.0).max(0.5);
            let s = pct * short_unit;
            Measured { w: s, h: s, baseline: s }
        }
        V2Kind::Line => {
            let orient = enum_i64(node.raw.get("Orientation"), 0, |s| match s {
                "vertical" => 1,
                _ => 0,
            });
            let thick = (num_field(Some(node.raw), "Thickness", 1.0) * xs).max(2.0);
            let dash_style = enum_i64(node.raw.get("DashStyle"), 0, |s| match s {
                "wavy" => 4,
                _ => 0,
            });
            let wave_amp = if dash_style == 4 {
                num_field(Some(node.raw), "WaveAmplitude", 0.35) * short_unit
            } else {
                0.0
            };
            let arc_curv = num_field(Some(node.raw), "ArcCurvature", 0.0).abs().clamp(0.0, 1.0);
            let len = num_field(Some(node.raw), "Percent", 50.0) * short_unit;
            let arrow_pad = if enum_i64(node.raw.get("StartArrow"), 0, |_| 0) != 0
                || enum_i64(node.raw.get("EndArrow"), 0, |_| 0) != 0
            {
                (thick * 6.0).max(20.0)
            } else {
                thick * 2.0
            };
            let cross = (arrow_pad + wave_amp * 2.6 + len * arc_curv * 0.45).max(thick * 2.0);
            if orient == 0 {
                Measured { w: len, h: cross, baseline: cross / 2.0 }
            } else {
                Measured { w: cross, h: len, baseline: len }
            }
        }
        V2Kind::Container => {
            let Some(children) = by_pid.get(&node.id) else {
                return Measured { w: 0.0, h: 0.0, baseline: 0.0 };
            };
            let pad = read_insets(node.style, "Padding", short_unit);
            let horizontal = enum_i64(node.style.get("FlexDirection"), 0, |s| match s {
                "vertical" | "column" => 1,
                _ => 0,
            }) == 0;
            let gap = num_field(Some(node.style), "Gap", 0.0).max(0.0) * short_unit;
            let mut flow_count = 0usize;
            let mut main_sum = 0.0_f64;
            let mut cross_max = 0.0_f64;
            for ch in children {
                let is_abs = enum_i64(ch.style.get("Position"), 0, |s| match s {
                    "absolute" => 1,
                    _ => 0,
                }) == 1;
                if is_abs {
                    continue;
                }
                let m = measure_v2_node(ch, by_pid, exif_map, tpl_dir, short_unit, xs);
                let cm = read_insets(ch.style, "Margin", short_unit);
                if horizontal {
                    main_sum += cm.left + m.w + cm.right;
                    cross_max = cross_max.max(cm.top + m.h + cm.bottom);
                } else {
                    main_sum += cm.top + m.h + cm.bottom;
                    cross_max = cross_max.max(cm.left + m.w + cm.right);
                }
                flow_count += 1;
            }
            if flow_count > 1 {
                main_sum += gap * (flow_count - 1) as f64;
            }
            let (w, h) = if horizontal {
                (main_sum + pad.left + pad.right, cross_max + pad.top + pad.bottom)
            } else {
                (cross_max + pad.left + pad.right, main_sum + pad.top + pad.bottom)
            };
            Measured { w, h, baseline: h }
        }
    }
}

#[allow(clippy::too_many_arguments)]
fn arrange_absolute<'a>(
    node: &V2Node<'a>,
    containing: Rect,
    short_unit: f64,
    xs: f64,
    by_pid: &BTreeMap<String, Vec<V2Node<'a>>>,
    exif_map: &BTreeMap<String, String>,
    tpl_dir: &str,
    out: &mut Vec<PlacedNode<'a>>,
) {
    let intrinsic = measure_v2_node(node, by_pid, exif_map, tpl_dir, short_unit, xs);
    let st = node.style;
    let margin = read_insets(st, "Margin", short_unit);
    let width_auto = is_style_auto(st, "Width");
    let height_auto = is_style_auto(st, "Height");
    let mut w = read_style_len(Some(st), "Width", containing.w).unwrap_or(intrinsic.w).max(0.0);
    let mut h = read_style_len(Some(st), "Height", containing.h).unwrap_or(intrinsic.h).max(0.0);
    let left = read_style_len(Some(st), "Left", containing.w);
    let right = read_style_len(Some(st), "Right", containing.w);
    let top = read_style_len(Some(st), "Top", containing.h);
    let bottom = read_style_len(Some(st), "Bottom", containing.h);

    if width_auto {
        if let (Some(l), Some(r)) = (left, right) {
            w = (containing.w - l - r - margin.left - margin.right).max(0.0);
        }
    }
    if height_auto {
        if let (Some(t), Some(b)) = (top, bottom) {
            h = (containing.h - t - b - margin.top - margin.bottom).max(0.0);
        }
    }
    let x = if let Some(l) = left {
        containing.x + l + margin.left
    } else if let Some(r) = right {
        containing.right() - r - margin.right - w
    } else {
        containing.x + margin.left
    };
    let y = if let Some(t) = top {
        containing.y + t + margin.top
    } else if let Some(b) = bottom {
        containing.bottom() - b - margin.bottom - h
    } else {
        containing.y + margin.top
    };
    arrange_node(
        node,
        Rect { x, y, w, h },
        containing,
        short_unit,
        xs,
        by_pid,
        exif_map,
        tpl_dir,
        out,
    );
}

#[allow(clippy::too_many_arguments)]
fn arrange_node<'a>(
    node: &V2Node<'a>,
    box_rect: Rect,
    parent_clip: Rect,
    short_unit: f64,
    xs: f64,
    by_pid: &BTreeMap<String, Vec<V2Node<'a>>>,
    exif_map: &BTreeMap<String, String>,
    tpl_dir: &str,
    out: &mut Vec<PlacedNode<'a>>,
) {
    let pad = read_insets(node.style, "Padding", short_unit);
    let content = Rect {
        x: box_rect.x + pad.left,
        y: box_rect.y + pad.top,
        w: (box_rect.w - pad.left - pad.right).max(0.0),
        h: (box_rect.h - pad.top - pad.bottom).max(0.0),
    };
    let overflow_hidden = enum_i64(node.style.get("Overflow"), 1, |s| match s {
        "visible" => 0,
        _ => 1,
    }) == 1;
    let clip_rect = if overflow_hidden { content } else { parent_clip };

    out.push(PlacedNode {
        node: node.clone(),
        box_rect,
        clip_rect,
    });

    if node.kind != V2Kind::Container {
        return;
    }
    let Some(children) = by_pid.get(&node.id) else {
        return;
    };
    let mut flow = Vec::new();
    let mut abs = Vec::new();
    for ch in children {
        if enum_i64(ch.style.get("Position"), 0, |s| match s {
            "absolute" => 1,
            _ => 0,
        }) == 1
        {
            abs.push(ch);
        } else {
            flow.push(ch);
        }
    }
    abs.sort_by_key(|c| (style_z_index(c.style), c.seq));

    // Arrange Flow children (exact WMLayoutEngine.ArrangeFlow port).
    if !flow.is_empty() {
        let horizontal = enum_i64(node.style.get("FlexDirection"), 0, |s| match s {
            "vertical" | "column" => 1,
            _ => 0,
        }) == 0;
        let reverse = bool_field(Some(node.style), "FlexReverse", false);
        let main_ext = if horizontal { content.w } else { content.h };
        let cross_ext = if horizontal { content.h } else { content.w };
        let gap = num_field(Some(node.style), "Gap", 0.0).max(0.0) * short_unit;

        struct FlowItem<'b, 'c> {
            node: &'b V2Node<'c>,
            flex: i64,
            main_sz: f64,
            cross_sz: f64,
            main_before: f64,
            main_after: f64,
            cross_before: f64,
            cross_after: f64,
            baseline: f64,
        }

        let mut items: Vec<FlowItem<'_, 'a>> = flow
            .iter()
            .map(|ch| {
                let intr = measure_v2_node(ch, by_pid, exif_map, tpl_dir, short_unit, xs);
                let cm = read_insets(ch.style, "Margin", short_unit);
                let w = read_style_len(Some(ch.style), "Width", content.w).unwrap_or(intr.w).max(0.0);
                let h = read_style_len(Some(ch.style), "Height", content.h).unwrap_or(intr.h).max(0.0);
                let flex = enum_i64(ch.style.get("Flex"), 1, |s| match s {
                    "none" => 0,
                    "fill" => 2,
                    _ => 1,
                });
                let main_sz = if flex == 2 {
                    0.0
                } else if horizontal {
                    w
                } else {
                    h
                };
                FlowItem {
                    node: ch,
                    flex,
                    main_sz,
                    cross_sz: if horizontal { h } else { w },
                    main_before: if horizontal { cm.left } else { cm.top },
                    main_after: if horizontal { cm.right } else { cm.bottom },
                    cross_before: if horizontal { cm.top } else { cm.left },
                    cross_after: if horizontal { cm.bottom } else { cm.right },
                    baseline: if horizontal { intr.baseline } else { intr.w },
                }
            })
            .collect();

        let gaps_total = gap * (items.len().saturating_sub(1)) as f64;
        let fixed_outer: f64 = items
            .iter()
            .map(|it| it.main_before + it.main_sz + it.main_after)
            .sum::<f64>()
            + gaps_total;
        let remaining = main_ext - fixed_outer;

        let fill_count = items.iter().filter(|it| it.flex == 2).count();
        if remaining > 0.0 && fill_count > 0 {
            let share = remaining / fill_count as f64;
            for it in &mut items {
                if it.flex == 2 {
                    it.main_sz = share;
                }
            }
        } else if remaining < 0.0 {
            let shrink_total: f64 = items
                .iter()
                .filter(|it| it.flex == 1 && it.main_sz > 0.0)
                .map(|it| it.main_sz)
                .sum();
            if shrink_total > 0.0 {
                for it in &mut items {
                    if it.flex == 1 && it.main_sz > 0.0 {
                        it.main_sz = (it.main_sz + remaining * it.main_sz / shrink_total).max(0.0);
                    }
                }
            }
        }

        let used: f64 = items
            .iter()
            .map(|it| it.main_before + it.main_sz + it.main_after)
            .sum::<f64>()
            + gaps_total;
        let justify = enum_i64(node.style.get("JustifyContent"), 0, |s| match s {
            "center" => 1,
            "end" => 2,
            _ => 0,
        });
        let justify_off = match justify {
            1 => (main_ext - used) / 2.0,
            2 => main_ext - used,
            _ => 0.0,
        }
        .max(0.0);
        let align = enum_i64(node.style.get("AlignItems"), 1, |s| match s {
            "start" => 0,
            "end" => 2,
            "baseline" => 3,
            _ => 1,
        });
        let max_base = items.iter().map(|it| it.baseline).fold(0.0_f64, f64::max);

        let resolve_cross = |it: &FlowItem<'_, 'a>| match align {
            1 => ((cross_ext - it.cross_sz - it.cross_before - it.cross_after) / 2.0).max(0.0) + it.cross_before,
            2 => (cross_ext - it.cross_sz - it.cross_after).max(0.0),
            3 => it.cross_before.max(max_base - it.baseline),
            _ => it.cross_before,
        };

        if !reverse {
            let mut cursor = (if horizontal { content.x } else { content.y }) + justify_off;
            for it in &items {
                cursor += it.main_before;
                let cross = resolve_cross(it);
                let rect = if horizontal {
                    Rect { x: cursor, y: content.y + cross, w: it.main_sz, h: it.cross_sz }
                } else {
                    Rect { x: content.x + cross, y: cursor, w: it.cross_sz, h: it.main_sz }
                };
                arrange_node(it.node, rect, clip_rect, short_unit, xs, by_pid, exif_map, tpl_dir, out);
                cursor += it.main_sz + it.main_after + gap;
            }
        } else {
            let mut cursor = (if horizontal { content.right() } else { content.bottom() }) - justify_off;
            for it in &items {
                cursor -= it.main_after + it.main_sz;
                let cross = resolve_cross(it);
                let rect = if horizontal {
                    Rect { x: cursor, y: content.y + cross, w: it.main_sz, h: it.cross_sz }
                } else {
                    Rect { x: content.x + cross, y: cursor, w: it.cross_sz, h: it.main_sz }
                };
                arrange_node(it.node, rect, clip_rect, short_unit, xs, by_pid, exif_map, tpl_dir, out);
                cursor -= it.main_before + gap;
            }
        }
    }

    for ch in abs {
        arrange_absolute(ch, content, short_unit, xs, by_pid, exif_map, tpl_dir, out);
    }
}

fn attach_common_style(layer: &mut Value, style: &Value, clip: Option<Rect>) {
    let Some(obj) = layer.as_object_mut() else {
        return;
    };
    let op = style_opacity(style);
    if op < 0.999 {
        let prev = obj.get("opacity").and_then(|v| v.as_f64()).unwrap_or(1.0);
        obj.insert("opacity".into(), json!((prev * op).clamp(0.0, 1.0)));
    }
    if let Some(bm) = style_blend_mode(style) {
        obj.insert("blendMode".into(), json!(bm));
    }
    let (_ox, _oy, _sx, _sy, rot) = style_transform(style);
    if rot.abs() > 0.001 && !obj.contains_key("rotation") {
        obj.insert("rotation".into(), json!(rot));
        obj.insert("anchor".into(), json!([0.5, 0.5]));
    }
    if let Some(c) = clip {
        if !obj.contains_key("clipRect") {
            obj.insert(
                "clipRect".into(),
                json!({ "x": c.x, "y": c.y, "width": c.w, "height": c.h }),
            );
        }
    }
}

#[allow(clippy::too_many_arguments)]
fn emit_placed_node(
    placed: &PlacedNode<'_>,
    slot_map: &HashMap<String, Value>,
    collage_paths: &HashMap<String, (usize, Option<String>)>,
    primary_source: Option<&str>,
    exif_map: &BTreeMap<String, String>,
    make: &str,
    tpl_dir: &str,
    short_unit: f64,
    xs: f64,
    for_export: bool,
    out_layers: &mut Vec<Value>,
) {
    let n = &placed.node;
    let (ox_pct, oy_pct, sx, sy, rot) = style_transform(n.style);
    let mut b = placed.box_rect;
    b.x += ox_pct * short_unit;
    b.y += oy_pct * short_unit;
    if (sx - 1.0).abs() > 0.001 || (sy - 1.0).abs() > 0.001 {
        let nw = b.w * sx;
        let nh = b.h * sy;
        b.x += (b.w - nw) / 2.0;
        b.y += (b.h - nh) / 2.0;
        b.w = nw;
        b.h = nh;
    }
    let clip = if n.pid == "0" { None } else { Some(placed.clip_rect) };
    let mut push = |mut layer: Value| {
        if rot.abs() > 0.001 && layer.get("rotation").is_none() {
            layer["rotation"] = json!(rot);
            layer["anchor"] = json!([0.5, 0.5]);
        }
        attach_common_style(&mut layer, n.style, clip);
        out_layers.push(layer);
    };

    match n.kind {
        V2Kind::Container => {
            if b.w <= 0.5 || b.h <= 0.5 {
                return;
            }
            let cprops = n.raw.get("ContainerProperties");
            let radius = if bool_field(cprops, "EnableRadius", false) {
                (num_field(cprops, "CornerRadius", 0.0) * xs).max(0.0)
            } else {
                0.0
            };

            // Shadow underneath container
            if bool_field(cprops, "EnableShadow", false) {
                let blur = (num_field(cprops, "ShadowRange", 18.0) * xs).max(1.0);
                let scol = parse_wm_color(
                    cprops
                        .and_then(|p| json_str(p, &["ShadowColor"]))
                        .as_deref()
                        .unwrap_or("#33000000"),
                );
                push(json!({
                    "type": "rect", "x": b.x, "y": b.y, "width": b.w, "height": b.h,
                    "color": "#FFFFFFFF", "cornerRadius": radius,
                    "shadow": { "dx": 0.0, "dy": 0.0, "blur": blur, "color": scol, "only": true }
                }));
            }

            // Optional frosted blur backdrop approximation using primary source photo when available.
            if bool_field(cprops, "EnableGaussianBlur", false) {
                if let Some(src) = primary_source {
                    let blur = (num_field(cprops, "GaussianDeep", 12.0) * xs).max(2.0);
                    let mut blur_ly = json!({
                        "type": "image", "path": src,
                        "x": b.x, "y": b.y, "width": b.w, "height": b.h,
                        "fit": "cover", "cornerRadius": radius, "blurRadius": blur
                    });
                    if let Some(bm) = extract_blur_mask_json(n.raw) {
                        blur_ly["blurMask"] = bm;
                    }
                    push(blur_ly);
                }
            }

            // Container background fill or multi-stop gradient
            if let Some(grad) = n.raw.get("BackgroundGradient").filter(|v| v.is_object()) {
                if let Some(svg) = svg_gradient_rect(b.w, b.h, radius, grad) {
                    push(svg_layer(b.x, b.y, b.w, b.h, svg, 1.0));
                }
            } else if let Some(bg) = json_str(n.raw, &["BackgroundColor"]).filter(|s| !s.trim().is_empty()) {
                let argb = parse_wm_color(&bg);
                if !argb.starts_with("#00") {
                    push(json!({
                        "type": "rect", "x": b.x, "y": b.y, "width": b.w, "height": b.h,
                        "color": argb, "cornerRadius": radius
                    }));
                }
            }

            // Collage photo slot OR replaceable container image OR static container Path
            let slot_id = n
                .raw
                .pointer("/PosterMetadata/AssetSlotId")
                .and_then(|v| v.as_str())
                .unwrap_or("");
            let slot = if !slot_id.is_empty() { slot_map.get(slot_id) } else { None };
            if let Some((slot_idx, maybe_photo)) = collage_paths.get(slot_id) {
                let fit = slot.map(slot_fit_str).unwrap_or("cover");
                if let Some(photo_path) = maybe_photo {
                    let mut img_ly = json!({
                        "type": "image", "path": photo_path,
                        "x": b.x, "y": b.y, "width": b.w, "height": b.h,
                        "fit": fit, "cornerRadius": radius
                    });
                    apply_slot_image_props(slot, photo_path, b, &mut img_ly);
                    push(img_ly);
                } else if for_export {
                    push(json!({
                        "type": "rect", "x": b.x, "y": b.y, "width": b.w, "height": b.h,
                        "color": "#FFF1F5F9", "cornerRadius": radius
                    }));
                } else {
                    push(json!({
                        "type": "rect", "x": b.x, "y": b.y, "width": b.w, "height": b.h,
                        "color": "#1864748B", "strokeColor": "#8094A3B8", "strokeWidth": 2.0,
                        "cornerRadius": radius
                    }));
                    let fs = (b.w.min(b.h) * 0.13).clamp(14.0, 28.0);
                    push(json!({
                        "type": "text", "text": format!("+ 空位 {}", slot_idx + 1),
                        "x": b.x + b.w / 2.0, "y": b.y + b.h / 2.0 - fs * 0.55,
                        "fontSize": fs, "fontWeight": "semibold",
                        "color": "#FF64748B", "align": "center"
                    }));
                }
            } else if let Some(raw_bg_path) = json_str(n.raw, &["Path"]).filter(|s| !s.trim().is_empty()) {
                let fname = raw_bg_path.rsplit(['/', '\\']).next().unwrap_or(&raw_bg_path);
                let candidate = format!("{tpl_dir}/{fname}");
                if Path::new(&candidate).is_file() {
                    let fit = slot.map(slot_fit_str).unwrap_or("cover");
                    push(json!({
                        "type": "image", "path": candidate,
                        "x": b.x, "y": b.y, "width": b.w, "height": b.h,
                        "fit": fit, "cornerRadius": radius
                    }));
                }
            }

            // Procedural GeneratedGraphic attached to container
            if let Some(gg) = n.raw.get("GeneratedGraphic").filter(|v| v.is_object()) {
                if generated_graphic_kind(gg) == 2 {
                    push(build_qr_layer(b, gg, exif_map));
                } else {
                    let dynamic_swatches = resolve_swatch_override(gg, primary_source);
                    if let Some(svg) = svg_generated_graphic(
                        b.w,
                        b.h,
                        gg,
                        exif_map,
                        short_unit,
                        dynamic_swatches.as_deref(),
                    ) {
                        push(svg_layer(b.x, b.y, b.w, b.h, svg, 1.0));
                    }
                }
            }

            // Native V2 Container Border (solid / dashed / dotted / dashdot / double)
            if let Some(border) = n.raw.get("Border").filter(|v| v.is_object()) {
                let bw = num_field(Some(border), "Width", 0.0) * short_unit;
                if bw > 0.1 {
                    let col = json_str(border, &["Color"]).unwrap_or_else(|| "#000000FF".to_string());
                    let bstyle = enum_i64(border.get("Style"), 0, |s| match s {
                        "dashed" => 1,
                        "dotted" => 2,
                        "dashdot" => 3,
                        _ => 0,
                    });
                    let dlen = num_field(Some(border), "DashLength", 2.0);
                    let glen = num_field(Some(border), "GapLength", 1.0);
                    let dbl = bool_field(Some(border), "DoubleLine", false);
                    let cap = enum_i64(border.get("LineCap"), 0, |s| match s {
                        "round" => 1,
                        "square" => 2,
                        _ => 0,
                    });
                    if bstyle == 0 && !dbl {
                        push(json!({
                            "type": "rect", "x": b.x, "y": b.y, "width": b.w, "height": b.h,
                            "strokeColor": parse_wm_color(&col), "strokeWidth": bw, "cornerRadius": radius
                        }));
                    } else {
                        let svg = svg_border_rect(b.w, b.h, radius, bw, &col, bstyle, dlen, glen, dbl, cap);
                        push(svg_layer(b.x, b.y, b.w, b.h, svg, 1.0));
                    }
                }
            }
        }
        V2Kind::Logo => {
            if b.w <= 0.5 || b.h <= 0.5 {
                return;
            }
            if let Some(gg) = n.raw.get("GeneratedGraphic").filter(|v| v.is_object()) {
                if generated_graphic_kind(gg) == 2 {
                    push(build_qr_layer(b, gg, exif_map));
                    return;
                }
                let dynamic_swatches = resolve_swatch_override(gg, primary_source);
                if let Some(svg) = svg_generated_graphic(
                    b.w,
                    b.h,
                    gg,
                    exif_map,
                    short_unit,
                    dynamic_swatches.as_deref(),
                ) {
                    push(svg_layer(b.x, b.y, b.w, b.h, svg, 1.0));
                    return;
                }
            }
            let raw_path = json_str(n.raw, &["Path"]).unwrap_or_default();
            let auto_logo = bool_field(Some(n.raw), "AutoSetLogo", false);
            let mut chosen: Option<String> = None;
            if !raw_path.trim().is_empty() {
                let fname = raw_path.rsplit(['/', '\\']).next().unwrap_or(&raw_path);
                let p = format!("{tpl_dir}/{fname}");
                if Path::new(&p).is_file() {
                    chosen = Some(p);
                }
            }
            if chosen.is_none() && auto_logo && !make.trim().is_empty() {
                let slug = make.trim().to_ascii_lowercase().replace(' ', "");
                for ext in ["svg", "png"] {
                    let p = format!("{tpl_dir}/logos/{slug}.{ext}");
                    if Path::new(&p).is_file() {
                        chosen = Some(p);
                        break;
                    }
                }
            }
            if let Some(logo_path) = chosen {
                let is_svg = logo_path.to_ascii_lowercase().ends_with(".svg");
                if is_svg {
                    push(json!({
                        "type": "svg", "path": logo_path,
                        "x": b.x, "y": b.y, "width": b.w, "height": b.h
                    }));
                } else {
                    push(json!({
                        "type": "image", "path": logo_path,
                        "x": b.x, "y": b.y, "width": b.w, "height": b.h,
                        "fit": "fill",
                        "whiteToTransparent": bool_field(Some(n.raw), "White2Transparent", false)
                    }));
                }
            }
        }
        V2Kind::Line => {
            if b.w <= 0.5 || b.h <= 0.5 {
                return;
            }
            let svg = svg_line(b.w, b.h, n.raw, xs, short_unit);
            push(svg_layer(b.x, b.y, b.w, b.h, svg, 1.0));
        }
        V2Kind::Text => {
            let prep = prepare_v2_text(n.raw, exif_map, tpl_dir, short_unit, xs);
            let enable_border = bool_field(Some(n.raw), "EnableBorder", false);
            let b_pad = if enable_border { num_field(Some(n.raw), "BorderPadding", 0.0) * xs } else { 0.0 };
            let b_width = if enable_border { num_field(Some(n.raw), "BorderWidth", 1.0) * xs } else { 0.0 };
            if enable_border && b.w > 0.5 && b.h > 0.5 {
                let b_rad = num_field(Some(n.raw), "BorderRadius", 5.0) * xs;
                let b_col = json_str(n.raw, &["BorderColor"]).unwrap_or_else(|| "#E3E3E3FF".to_string());
                let b_style = enum_i64(n.raw.get("BorderStyle"), 0, |s| match s {
                    "dashed" => 1,
                    "dotted" => 2,
                    "dashdot" => 3,
                    _ => 0,
                });
                let dbl = bool_field(Some(n.raw), "BorderDoubleLine", false);
                if b_style == 0 && !dbl {
                    push(json!({
                        "type": "rect", "x": b.x, "y": b.y, "width": b.w, "height": b.h,
                        "strokeColor": parse_wm_color(&b_col), "strokeWidth": b_width, "cornerRadius": b_rad
                    }));
                } else {
                    let svg = svg_border_rect(
                        b.w,
                        b.h,
                        b_rad,
                        b_width,
                        &b_col,
                        b_style,
                        num_field(Some(n.raw), "BorderDashLength", 2.0),
                        num_field(Some(n.raw), "BorderGapLength", 1.0),
                        dbl,
                        enum_i64(n.raw.get("BorderLineCap"), 0, |_| 0),
                    );
                    push(svg_layer(b.x, b.y, b.w, b.h, svg, 1.0));
                }
            }
            let shadow = n.raw.get("TextShadow").filter(|v| v.is_object()).map(|ts| {
                json!({
                    "dx": num_field(Some(ts), "OffsetX", 0.0) * short_unit,
                    "dy": num_field(Some(ts), "OffsetY", 0.25) * short_unit,
                    "blur": (num_field(Some(ts), "Blur", 0.4) * short_unit).max(0.5),
                    "color": parse_wm_color(json_str(ts, &["Color"]).as_deref().unwrap_or("#00000055"))
                })
            });
            let t_align = enum_i64(n.raw.get("TextAlign"), 0, |s| match s {
                "center" => 1,
                "end" | "right" => 2,
                _ => 0,
            });
            let v_align = enum_i64(n.raw.get("VerticalAlign"), 0, |s| match s {
                "center" => 1,
                "bottom" | "end" => 2,
                _ => 0,
            });
            let inset = b_pad + b_width;
            let content_h = if prep.vertical {
                prep.chars.len() as f64 * prep.line_height_px
            } else {
                prep.lines.len() as f64 * prep.line_height_px
            };
            let start_y = match v_align {
                1 => b.y + inset + ((b.h - inset * 2.0) - content_h).max(0.0) / 2.0,
                2 => b.bottom() - inset - content_h,
                _ => b.y + inset,
            };
            if prep.vertical {
                let cx = b.x + b.w / 2.0;
                for (i, ch) in prep.chars.iter().enumerate() {
                    if ch.trim().is_empty() {
                        continue;
                    }
                    let mut ly = json!({
                        "type": "text",
                        "text": ch,
                        "x": cx,
                        "y": start_y + i as f64 * prep.line_height_px,
                        "fontSize": prep.font_px,
                        "fontWeight": if prep.bold { "bold" } else { "regular" },
                        "italic": prep.italic,
                        "color": prep.color,
                        "align": "center"
                    });
                    if let Some(fp) = prep.font_path.as_deref() {
                        ly["fontPath"] = json!(fp);
                    } else if let Some(ff) = prep.font_family.as_deref() {
                        ly["fontFamily"] = json!(ff);
                    }
                    if let Some(sh) = shadow.as_ref() {
                        ly["shadow"] = sh.clone();
                    }
                    push(ly);
                }
            } else {
                let tx = match t_align {
                    1 => b.x + b.w / 2.0,
                    2 => b.right() - inset,
                    _ => b.x + inset,
                };
                let align_str = match t_align {
                    1 => "center",
                    2 => "right",
                    _ => "left",
                };
                for (li, (plain, spans)) in prep.lines.iter().enumerate() {
                    if plain.is_empty() {
                        continue;
                    }
                    let mut ly = json!({
                        "type": "text",
                        "x": tx,
                        "y": start_y + li as f64 * prep.line_height_px,
                        "fontSize": prep.font_px,
                        "letterSpacing": prep.letter_spacing,
                        "fontWeight": if prep.bold { "bold" } else { "regular" },
                        "italic": prep.italic,
                        "color": prep.color,
                        "align": align_str,
                        "maxWidth": (b.w - inset * 2.0).max(0.0)
                    });
                    if spans.len() > 1 {
                        ly["spans"] = Value::Array(spans.clone());
                    } else {
                        ly["text"] = json!(plain);
                    }
                    if let Some(fp) = prep.font_path.as_deref() {
                        ly["fontPath"] = json!(fp);
                    } else if let Some(ff) = prep.font_family.as_deref() {
                        ly["fontFamily"] = json!(ff);
                    }
                    if let Some(sh) = shadow.as_ref() {
                        ly["shadow"] = sh.clone();
                    }
                    push(ly);
                }
            }
        }
    }
}

/// Shared V2 Watermark renderer (`FollowPrimary` & `Fixed`, `PrimaryViewport`, `SheetPresentation`).
pub(crate) fn render_v2_watermark(
    cfg: &Value,
    tpl_dir: &str,
    source_virtual: &str,
    output_virtual: &str,
    index: usize,
    quality: i32,
) -> Result<(), String> {
    let raw_exif = host::exif_read(source_virtual)?;
    let img_w = raw_exif.get("width").and_then(|v| v.as_f64()).unwrap_or(0.0);
    let img_h = raw_exif.get("height").and_then(|v| v.as_f64()).unwrap_or(0.0);
    if img_w <= 0.0 || img_h <= 0.0 {
        return Err("无法读取照片尺寸。".to_string());
    }
    let exif_map = build_exif_map(&raw_exif);
    let make = exif_map.get("Make").cloned().unwrap_or_default();

    let mode = enum_i64(cfg.pointer("/CanvasSizing/Mode"), 0, |s| match s {
        "fixed" => 1,
        _ => 0,
    });
    let bt = cfg.get("BorderThickness");
    let (canvas_w, canvas_h, photo_rect_opt) = if mode == 1 {
        let rw = num_field(cfg.get("CanvasSizing"), "ReferenceWidth", 6000.0).max(100.0);
        let rh = num_field(cfg.get("CanvasSizing"), "ReferenceHeight", 4000.0).max(100.0);
        let scale = (2560.0 / rw.max(rh)).min(1.0);
        let cw = (rw * scale).round().max(100.0);
        let ch = (rh * scale).round().max(100.0);
        let bl = num_field(bt, "Left", 0.0) * cw / 100.0;
        let br = num_field(bt, "Right", 0.0) * cw / 100.0;
        let btop = num_field(bt, "Top", 0.0) * ch / 100.0;
        let bbot = num_field(bt, "Bottom", 0.0) * ch / 100.0;
        (cw, ch, Some((bl, btop, (cw - bl - br).max(1.0), (ch - btop - bbot).max(1.0))))
    } else {
        let sw = img_w / 100.0;
        let sh = img_h / 100.0;
        let bl = num_field(bt, "Left", 0.0) * sw;
        let br = num_field(bt, "Right", 0.0) * sw;
        let btop = num_field(bt, "Top", 0.0) * sh;
        let bbot = num_field(bt, "Bottom", 0.0) * sh;
        let cw = (img_w + bl + br).floor().max(1.0);
        let ch = (img_h + btop + bbot).floor().max(1.0);
        (cw, ch, Some((bl, btop, img_w, img_h)))
    };

    let short_unit = canvas_w.min(canvas_h) / 100.0;
    let xs = canvas_w / 1080.0;
    let bg_color = parse_wm_color(
        json_str(cfg, &["BackgroundColor"])
            .as_deref()
            .unwrap_or("#FFFFFFFF"),
    );
    let (primary_slot_id, slot_map, collage_order) = build_slot_map(cfg);
    let collage_slot_set: HashSet<String> = collage_order.into_iter().collect();
    let (roots, by_pid) = collect_v2_nodes(cfg, &collage_slot_set);

    let mut layers = Vec::new();
    let img_props = cfg.get("ImageProperties");
    let show_photo = bool_field(img_props, "Show", true) && (primary_slot_id.is_some() || mode == 0);
    let primary_vp = cfg.get("PrimaryViewport").filter(|v| v.is_object());
    let primary_z = primary_vp.and_then(|vp| vp.get("ZIndex")).and_then(|v| v.as_i64()).unwrap_or(0);
    let primary_slot = primary_slot_id.as_deref().and_then(|id| slot_map.get(id));

    let push_primary_photo = |ls: &mut Vec<Value>| {
        if !show_photo {
            return;
        }
        let (px, py, pw, ph, rad, rot) = if let (1, Some(vp)) = (mode, primary_vp) {
            let l = num_field(Some(vp), "Left", 8.0) * canvas_w / 100.0;
            let t = num_field(Some(vp), "Top", 8.0) * canvas_h / 100.0;
            let w = num_field(Some(vp), "Width", 84.0) * canvas_w / 100.0;
            let h = num_field(Some(vp), "Height", 56.0) * canvas_h / 100.0;
            let r = num_field(Some(vp), "CornerRadius", 0.0) * short_unit;
            let rt = num_field(Some(vp), "Rotation", 0.0);
            (l, t, w, h, r, rt)
        } else {
            let (l, t, w, h) = photo_rect_opt.unwrap_or((0.0, 0.0, canvas_w, canvas_h));
            let r = if bool_field(img_props, "EnableRadius", false) {
                (num_field(img_props, "CornerRadius", 0.0) * xs).max(0.0)
            } else {
                0.0
            };
            (l, t, w, h, r, 0.0)
        };
        let fit = primary_slot.map(slot_fit_str).unwrap_or("cover");
        if bool_field(img_props, "EnableGaussianBlur", false) {
            let sigma = num_field(img_props, "GaussianDeep", 50.0) * xs;
            let over = 100.0 * xs;
            ls.push(json!({
                "type": "image", "path": source_virtual,
                "x": -over, "y": -over,
                "width": canvas_w + over * 2.0, "height": canvas_h + over * 2.0,
                "fit": "fill", "blurRadius": sigma
            }));
        }
        if bool_field(img_props, "EnableShadow", false) {
            let blur = (num_field(img_props, "ShadowRange", 12.0) * xs).max(1.0);
            let scol = parse_wm_color(
                img_props
                    .and_then(|p| json_str(p, &["ShadowColor"]))
                    .as_deref()
                    .unwrap_or("#33000000"),
            );
            ls.push(json!({
                "type": "rect", "x": px, "y": py, "width": pw, "height": ph,
                "color": "#FFFFFFFF", "cornerRadius": rad, "rotation": rot, "anchor": [0.5, 0.5],
                "shadow": { "dx": 0.0, "dy": 0.0, "blur": blur, "color": scol, "only": true }
            }));
        }
        let mut photo_ly = json!({
            "type": "image", "path": source_virtual,
            "x": px, "y": py, "width": pw, "height": ph,
            "fit": fit, "cornerRadius": rad
        });
        if rot.abs() > 0.001 {
            photo_ly["rotation"] = json!(rot);
            photo_ly["anchor"] = json!([0.5, 0.5]);
        }
        apply_slot_image_props(primary_slot, source_virtual, Rect { x: px, y: py, w: pw, h: ph }, &mut photo_ly);
        ls.push(photo_ly);
    };

    let canvas_box = Rect { x: 0.0, y: 0.0, w: canvas_w, h: canvas_h };
    let empty_collage: HashMap<String, (usize, Option<String>)> = HashMap::new();
    let mut photo_drawn = false;

    for root in &roots {
        if !photo_drawn && (primary_vp.is_none() || style_z_index(root.style) >= primary_z) {
            push_primary_photo(&mut layers);
            photo_drawn = true;
        }
        let mut placed = Vec::new();
        arrange_absolute(root, canvas_box, short_unit, xs, &by_pid, &exif_map, tpl_dir, &mut placed);
        for p in &placed {
            emit_placed_node(
                p,
                &slot_map,
                &empty_collage,
                Some(source_virtual),
                &exif_map,
                &make,
                tpl_dir,
                short_unit,
                xs,
                true,
                &mut layers,
            );
        }
    }
    if !photo_drawn {
        push_primary_photo(&mut layers);
    }

    // Apply BorderSameWidth crop (matching WatermarkHelper.cs)
    let bsw = cfg.get("BorderSameWidth");
    let bsw_top = bool_field(bsw, "Top", false);
    let bsw_bottom = bool_field(bsw, "Bottom", false);
    let bsw_left = bool_field(bsw, "Left", false);
    let bsw_right = bool_field(bsw, "Right", false);
    let bsw_any = bsw_top || bsw_bottom || bsw_left || bsw_right;
    let (border_l, border_r, border_t, border_b) = if mode == 1 {
        (
            num_field(bt, "Left", 0.0) * canvas_w / 100.0,
            num_field(bt, "Right", 0.0) * canvas_w / 100.0,
            num_field(bt, "Top", 0.0) * canvas_h / 100.0,
            num_field(bt, "Bottom", 0.0) * canvas_h / 100.0,
        )
    } else {
        (
            num_field(bt, "Left", 0.0) * (img_w / 100.0),
            num_field(bt, "Right", 0.0) * (img_w / 100.0),
            num_field(bt, "Top", 0.0) * (img_h / 100.0),
            num_field(bt, "Bottom", 0.0) * (img_h / 100.0),
        )
    };
    let mut crop_json: Option<Value> = None;
    let mut final_w = canvas_w;
    let mut final_h = canvas_h;
    if bsw_any {
        let mut min_border = f64::MAX;
        if bsw_top { min_border = min_border.min(border_t); }
        if bsw_bottom { min_border = min_border.min(border_b); }
        if bsw_left { min_border = min_border.min(border_l); }
        if bsw_right { min_border = min_border.min(border_r); }
        if min_border.is_finite() {
            let mut new_w = canvas_w;
            let mut new_h = canvas_h;
            let mut crop_x = 0.0;
            let mut crop_y = 0.0;
            if bsw_top {
                new_h -= border_t - min_border;
                crop_y = (border_t - min_border).max(0.0);
            }
            if bsw_bottom { new_h -= border_b - min_border; }
            if bsw_left {
                new_w -= border_l - min_border;
                crop_x = (border_l - min_border).max(0.0);
            }
            if bsw_right { new_w -= border_r - min_border; }
            final_w = new_w.floor().max(1.0);
            final_h = new_h.floor().max(1.0);
            crop_json = Some(json!({
                "x": crop_x.floor() as i32,
                "y": crop_y.floor() as i32,
                "width": final_w as i32,
                "height": final_h as i32
            }));
        }
    }

    // Apply FrameProperties 2-pass outer aspect-ratio frame (matches wm_v2_ins45 4:5 etc.)
    let frame_props = cfg.get("FrameProperties");
    let frame_enabled = bool_field(frame_props, "Enabled", false)
        && parse_aspect_ratio(cfg, frame_props).is_some();
    if frame_enabled {
        let (ratio_w, ratio_h) = parse_aspect_ratio(cfg, frame_props).unwrap();
        let inner_path = format!("/work/v2-inner-{index}.png");
        let before_transparent = bool_field(frame_props, "BeforeBkTransparent", false);
        let inner_bg = if before_transparent { "#00000000" } else { &bg_color };
        let mut pass1 = json!({
            "width": canvas_w as i32,
            "height": canvas_h as i32,
            "backgroundColor": inner_bg,
            "format": "png",
            "quality": 100,
            "output": inner_path,
            "layers": layers
        });
        if let Some(crop) = crop_json {
            pass1["crop"] = crop;
        }
        host::canvas_render_typed(&pass1)?;

        let img_aspect = final_w / final_h;
        let target_aspect = ratio_w / ratio_h;
        let padding_pct = num_field(frame_props, "BorderPadding", 0.0);
        let padding_xs = 1.0 + padding_pct / 100.0;
        let (raw_ar_w, raw_ar_h, raw_start_x, raw_start_y) = if img_aspect > target_aspect {
            let aw = final_w * padding_xs;
            let ah = aw * ratio_h / ratio_w;
            let sx = (final_w * padding_pct / 200.0).floor();
            let sy = ((ah - final_h) / 2.0).floor();
            (aw.floor().max(1.0), ah.floor().max(1.0), sx, sy)
        } else {
            let ah = final_h * padding_xs;
            let aw = ah * ratio_w / ratio_h;
            let sx = ((aw - final_w) / 2.0).floor();
            let sy = (final_h * padding_pct / 200.0).floor();
            (aw.floor().max(1.0), ah.floor().max(1.0), sx, sy)
        };
        let fit_scale = ((56_000_000.0 / (raw_ar_w * raw_ar_h)).sqrt())
            .min(12_000.0 / raw_ar_w.max(raw_ar_h))
            .min(1.0);
        let ar_w = (raw_ar_w * fit_scale).floor().max(1.0);
        let ar_h = (raw_ar_h * fit_scale).floor().max(1.0);
        let start_x = (raw_start_x * fit_scale).floor();
        let start_y = (raw_start_y * fit_scale).floor();
        let draw_inner_w = (final_w * fit_scale).floor().max(1.0);
        let draw_inner_h = (final_h * fit_scale).floor().max(1.0);
        let mut outer_layers = Vec::new();
        if bool_field(frame_props, "EnableGaussianBlur", false) {
            let sigma = num_field(frame_props, "GaussianDeep", 50.0) * xs * fit_scale;
            let over = 100.0 * xs * fit_scale;
            outer_layers.push(json!({
                "type": "image", "path": source_virtual,
                "x": -over, "y": -over,
                "width": ar_w + over * 2.0, "height": ar_h + over * 2.0,
                "fit": "fill", "blurRadius": sigma
            }));
        }
        let rad = if bool_field(frame_props, "EnableRadius", false) {
            (num_field(frame_props, "CornerRadius", 0.0) * xs * fit_scale).max(0.0)
        } else {
            0.0
        };
        if bool_field(frame_props, "EnableShadow", false) {
            let blur = (num_field(frame_props, "ShadowRange", 30.0) * xs * fit_scale).max(1.0);
            let scol = parse_wm_color(
                frame_props
                    .and_then(|p| json_str(p, &["ShadowColor"]))
                    .as_deref()
                    .unwrap_or("#707070FF"),
            );
            outer_layers.push(json!({
                "type": "rect", "x": start_x, "y": start_y, "width": draw_inner_w, "height": draw_inner_h,
                "color": "#FFFFFFFF", "cornerRadius": rad,
                "shadow": { "dx": 0.0, "dy": 0.0, "blur": blur, "color": scol, "only": true }
            }));
        }
        outer_layers.push(json!({
            "type": "image", "path": inner_path,
            "x": start_x, "y": start_y, "width": draw_inner_w, "height": draw_inner_h,
            "fit": "fill", "cornerRadius": rad
        }));
        return render_with_optional_sheet(
            cfg,
            ar_w as i32,
            ar_h as i32,
            &bg_color,
            outer_layers,
            output_virtual,
            &format!("/work/sheet-wm-{index}.png"),
            "jpg",
            quality,
        );
    }

    if let Some(crop) = crop_json {
        if !sheet_is_active(cfg.get("SheetPresentation")) {
            host::canvas_render_typed(&json!({
                "width": canvas_w as i32,
                "height": canvas_h as i32,
                "backgroundColor": bg_color,
                "format": "jpg",
                "quality": quality,
                "output": output_virtual,
                "layers": layers,
                "crop": crop
            }))?;
            return Ok(());
        }
    }

    render_with_optional_sheet(
        cfg,
        canvas_w as i32,
        canvas_h as i32,
        &bg_color,
        layers,
        output_virtual,
        &format!("/work/sheet-wm-{index}.png"),
        "jpg",
        quality,
    )
}

/// Shared V2 Collage builder (full Flex/Absolute decorations + CollageBackground -> IsCollageFrame -> Foreground).
pub(crate) fn build_v2_collage_layers(
    cfg: &Value,
    tpl_dir: &str,
    photos: &[CollagePhoto],
    preview_w: f64,
    preview_h: f64,
    for_export: bool,
) -> (i32, i32, usize, Vec<Value>) {
    let rw = num_field(cfg.get("CanvasSizing"), "ReferenceWidth", 1600.0).max(100.0);
    let rh = num_field(cfg.get("CanvasSizing"), "ReferenceHeight", 1600.0).max(100.0);
    let (exp_w, exp_h) = {
        let scale = DEFAULT_EXPORT_LONG_EDGE / rw.max(rh);
        ((rw * scale).round().max(100.0) as i32, (rh * scale).round().max(100.0) as i32)
    };
    let aspect = rw / rh;
    let sheet = cfg.get("SheetPresentation").filter(|v| sheet_is_active(Some(v)));
    let preview_scale = if !for_export {
        sheet.map(|s| num_field(Some(s), "Scale", 0.88).clamp(0.55, 1.0)).unwrap_or(1.0)
    } else {
        1.0
    };
    let (paper_x, paper_y, paper_w, paper_h) = if for_export {
        (0.0, 0.0, exp_w as f64, exp_h as f64)
    } else {
        let margin = 24.0;
        let max_w = ((preview_w - margin * 2.0) * preview_scale).max(120.0);
        let max_h = ((preview_h - margin * 2.0) * preview_scale).max(120.0);
        let (pw, ph) = if max_w / max_h > aspect {
            (max_h * aspect, max_h)
        } else {
            (max_w, max_w / aspect)
        };
        ((preview_w - pw) / 2.0, (preview_h - ph) / 2.0, pw, ph)
    };

    let short_unit = paper_w.min(paper_h) / 100.0;
    let xs = paper_w / rw;
    let bg_color = parse_wm_color(
        json_str(cfg, &["BackgroundColor"])
            .as_deref()
            .unwrap_or("#FFFFFFFF"),
    );

    let (_primary_id, slot_map, collage_order) = build_slot_map(cfg);
    let collage_slot_set: HashSet<String> = collage_order.iter().cloned().collect();
    let mut collage_paths: HashMap<String, (usize, Option<String>)> = HashMap::new();
    for (idx, sid) in collage_order.iter().enumerate() {
        collage_paths.insert(sid.clone(), (idx, photos.get(idx).map(|p| p.path.clone())));
    }
    let slot_count = collage_order.len().max(1);

    let exif_map = photos
        .first()
        .and_then(|p| host::exif_read(&p.path).ok())
        .map(|raw| build_exif_map(&raw))
        .unwrap_or_default();
    let make = exif_map.get("Make").cloned().unwrap_or_default();

    let (roots, by_pid) = collect_v2_nodes(cfg, &collage_slot_set);
    let mut layers = Vec::new();
    if !for_export {
        if let Some(s) = sheet {
            let bcol = parse_wm_color(json_str(s, &["BackdropColor"]).as_deref().unwrap_or("#FFEFEBE3"));
            layers.push(json!({
                "type": "rect", "x": 0.0, "y": 0.0, "width": preview_w, "height": preview_h,
                "color": bcol, "cornerRadius": 8.0
            }));
        }
        let sh_rad = sheet
            .map(|s| num_field(Some(s), "CornerRadius", 0.6) * short_unit)
            .unwrap_or(6.0);
        layers.push(json!({
            "type": "rect", "x": paper_x, "y": paper_y, "width": paper_w, "height": paper_h,
            "color": bg_color, "cornerRadius": sh_rad,
            "shadow": { "dx": 0.0, "dy": 4.0, "blur": 18.0, "color": "#2A000000" }
        }));
    }

    let canvas_box = Rect { x: paper_x, y: paper_y, w: paper_w, h: paper_h };
    let first_photo = photos.first().map(|p| p.path.as_str());
    for root in &roots {
        let mut placed = Vec::new();
        arrange_absolute(root, canvas_box, short_unit, xs, &by_pid, &exif_map, tpl_dir, &mut placed);
        for p in &placed {
            emit_placed_node(
                p,
                &slot_map,
                &collage_paths,
                first_photo,
                &exif_map,
                &make,
                tpl_dir,
                short_unit,
                xs,
                for_export,
                &mut layers,
            );
        }
    }

    // Preview hint tapes for active SheetPresentation
    if !for_export {
        if let Some(s) = sheet {
            append_sheet_tapes(&mut layers, s, paper_x, paper_y, paper_w, paper_h);
        }
    }
    (exp_w, exp_h, slot_count, layers)
}

#[allow(clippy::too_many_arguments)]
pub(crate) fn render_with_optional_sheet(
    cfg: &Value,
    width: i32,
    height: i32,
    bg_color: &str,
    layers: Vec<Value>,
    output_virtual: &str,
    temp_inner_virtual: &str,
    format: &str,
    quality: i32,
) -> Result<(), String> {
    let sheet = cfg.get("SheetPresentation").filter(|v| sheet_is_active(Some(v)));
    let Some(s) = sheet else {
        host::canvas_render_typed(&json!({
            "width": width,
            "height": height,
            "backgroundColor": bg_color,
            "format": format,
            "quality": quality,
            "output": output_virtual,
            "layers": layers
        }))?;
        return Ok(());
    };

    // Pass 1: render unrotated inner poster canvas.
    host::canvas_render_typed(&json!({
        "width": width,
        "height": height,
        "backgroundColor": bg_color,
        "format": "png",
        "quality": 100,
        "output": temp_inner_virtual,
        "layers": layers
    }))?;

    // Pass 2: composite scaled, rounded, shadowed, rotated sheet + edge border + tapes over backdrop.
    let w = width as f64;
    let h = height as f64;
    let short_unit = w.min(h) / 100.0;
    let scale = num_field(Some(s), "Scale", 0.88).clamp(0.4, 1.0);
    let rot = num_field(Some(s), "Rotation", 0.0);
    let rad = (num_field(Some(s), "CornerRadius", 0.6) * short_unit).max(0.0);
    let backdrop = parse_wm_color(
        json_str(s, &["BackdropColor"])
            .as_deref()
            .unwrap_or("#FFEFEBE3"),
    );
    let sh_blur = (num_field(Some(s), "ShadowRange", 22.0) * (w / 1080.0)).max(2.0);
    let sh_col = parse_wm_color(
        json_str(s, &["ShadowColor"])
            .as_deref()
            .unwrap_or("#2E000000"),
    );
    let sw = w * scale;
    let sh = h * scale;
    let sx = (w - sw) / 2.0;
    let sy = (h - sh) / 2.0;

    let mut out_layers = vec![json!({
        "type": "image",
        "path": temp_inner_virtual,
        "x": sx,
        "y": sy,
        "width": sw,
        "height": sh,
        "fit": "fill",
        "cornerRadius": rad,
        "rotation": rot,
        "anchor": [0.5, 0.5],
        "shadow": { "dx": 0.0, "dy": 8.0, "blur": sh_blur, "color": sh_col }
    })];

    if let Some(ec) = json_str(s, &["EdgeColor"]).filter(|c| !c.trim().is_empty()) {
        let ew = (num_field(Some(s), "EdgeWidth", 0.08) * short_unit).max(0.5);
        let es = enum_i64(s.get("EdgeStyle"), 0, |x| match x {
            "dashed" => 1,
            "dotted" => 2,
            "dashdot" => 3,
            _ => 0,
        });
        let svg = svg_border_rect(sw, sh, rad, ew, &ec, es, 2.0, 1.0, false, 0);
        let mut ly = svg_layer(sx, sy, sw, sh, svg, 1.0);
        ly["rotation"] = json!(rot);
        ly["anchor"] = json!([0.5, 0.5]);
        out_layers.push(ly);
    }
    append_sheet_tapes(&mut out_layers, s, sx, sy, sw, sh);

    host::canvas_render_typed(&json!({
        "width": width,
        "height": height,
        "backgroundColor": backdrop,
        "format": format,
        "quality": quality,
        "output": output_virtual,
        "layers": out_layers
    }))?;
    Ok(())
}

fn append_sheet_tapes(out_layers: &mut Vec<Value>, s: &Value, sx: f64, sy: f64, sw: f64, sh: f64) {
    if let Some(col) = json_str(s, &["TopTapeColor"]).filter(|c| !c.trim().is_empty()) {
        let tw = sw * num_field(Some(s), "TopTapeWidthPercent", 22.0) / 100.0;
        let th = sh * num_field(Some(s), "TopTapeHeightPercent", 3.2) / 100.0;
        let tilt = num_field(Some(s), "TopTapeTiltDegrees", 2.0);
        let mut ly = svg_layer(sx + (sw - tw) / 2.0, sy - th * 0.45, tw, th, svg_tape(tw, th, &col, true), 1.0);
        ly["rotation"] = json!(tilt);
        ly["anchor"] = json!([0.5, 0.5]);
        out_layers.push(ly);
    }
    if let Some(col) = json_str(s, &["BottomTapeColor"]).filter(|c| !c.trim().is_empty()) {
        let tw = sw * num_field(Some(s), "BottomTapeWidthPercent", 20.0) / 100.0;
        let th = sh * num_field(Some(s), "BottomTapeHeightPercent", 2.8) / 100.0;
        let tilt = num_field(Some(s), "BottomTapeTiltDegrees", -2.0);
        let mut ly = svg_layer(sx + (sw - tw) / 2.0, sy + sh - th * 0.55, tw, th, svg_tape(tw, th, &col, true), 1.0);
        ly["rotation"] = json!(tilt);
        ly["anchor"] = json!([0.5, 0.5]);
        out_layers.push(ly);
    }
}
