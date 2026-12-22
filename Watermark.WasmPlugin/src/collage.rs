use crate::*;
use std::collections::{BTreeMap, HashSet};

pub(crate) const COLLAGE_DIR: &str = "/data/collage_templates";
pub(crate) const DEFAULT_EXPORT_LONG_EDGE: f64 = 2560.0;

#[derive(Debug, Clone, Serialize, Deserialize)]
pub(crate) struct CollagePhoto {
    pub id: String,
    pub path: String,
    pub name: String,
}

#[derive(Debug, Clone)]
pub(crate) struct CollageTemplateMeta {
    pub id: String,
    pub name: String,
    pub frame_count: usize,
    pub is_builtin: bool,
    pub is_v2: bool,
    pub cover_path: Option<String>,
}

#[derive(Debug, Clone)]
pub(crate) struct CollageState {
    pub initialized: bool,
    pub active_template_id: String,
    pub photos: Vec<CollagePhoto>,
    pub next_photo_id: u64,
    pub format: String,
    pub right_tab: String, // "photos" | "market"
    pub market_keyword: String,
    pub market_cursor: i32,
    pub market_has_more: bool,
    pub market_loading_more: bool,
    pub market_loaded: bool,
    pub market_items: Vec<MarketCardItem>,
    pub status: String,
}

impl Default for CollageState {
    fn default() -> Self {
        Self {
            initialized: false,
            active_template_id: "split-h".to_string(),
            photos: Vec::new(),
            next_photo_id: 1,
            format: "jpg".to_string(),
            right_tab: "photos".to_string(),
            market_keyword: String::new(),
            market_cursor: 0,
            market_has_more: false,
            market_loading_more: false,
            market_loaded: false,
            market_items: Vec::new(),
            status: "选择左侧或市场中的拼图模板应用，不够的图片可继续添加或拖入。".to_string(),
        }
    }
}

struct BuiltinCollagePreset {
    id: &'static str,
    name: &'static str,
    ref_w: i32,
    ref_h: i32,
    /// `[left%, top%, width%, height%]`
    slots: &'static [[f64; 4]],
}

// Mirrors Watermark.Editor/WMCollageTemplate.Presets in exact LayoutSchemaVersion=2 + PosterManifest.Kind=1 format.
const BUILTIN_COLLAGE_PRESETS: &[BuiltinCollagePreset] = &[
    BuiltinCollagePreset {
        id: "split-h",
        name: "左右双图",
        ref_w: 1600,
        ref_h: 1200,
        slots: &[[4.0, 6.0, 44.0, 88.0], [52.0, 6.0, 44.0, 88.0]],
    },
    BuiltinCollagePreset {
        id: "split-v",
        name: "上下双图",
        ref_w: 1200,
        ref_h: 1600,
        slots: &[[6.0, 4.0, 88.0, 44.0], [6.0, 52.0, 88.0, 44.0]],
    },
    BuiltinCollagePreset {
        id: "left-focus",
        name: "左一右二",
        ref_w: 1600,
        ref_h: 1200,
        slots: &[
            [4.0, 5.0, 44.0, 90.0],
            [52.0, 5.0, 44.0, 43.0],
            [52.0, 52.0, 44.0, 43.0],
        ],
    },
    BuiltinCollagePreset {
        id: "top-focus",
        name: "上一下二",
        ref_w: 1200,
        ref_h: 1600,
        slots: &[
            [4.0, 4.0, 92.0, 44.0],
            [4.0, 52.0, 44.0, 44.0],
            [52.0, 52.0, 44.0, 44.0],
        ],
    },
    BuiltinCollagePreset {
        id: "trio-row",
        name: "三图并排",
        ref_w: 1600,
        ref_h: 1080,
        slots: &[
            [4.0, 8.0, 28.0, 84.0],
            [36.0, 8.0, 28.0, 84.0],
            [68.0, 8.0, 28.0, 84.0],
        ],
    },
    BuiltinCollagePreset {
        id: "grid-2x2",
        name: "四宫格",
        ref_w: 1600,
        ref_h: 1600,
        slots: &[
            [4.0, 4.0, 44.0, 44.0],
            [52.0, 4.0, 44.0, 44.0],
            [4.0, 52.0, 44.0, 44.0],
            [52.0, 52.0, 44.0, 44.0],
        ],
    },
];

fn is_builtin_collage(id: &str) -> bool {
    BUILTIN_COLLAGE_PRESETS.iter().any(|p| p.id == id)
}

fn builtin_collage_json(p: &BuiltinCollagePreset) -> Value {
    let mut asset_slots = Vec::new();
    let mut containers = Vec::new();
    for (i, [l, t, w, h]) in p.slots.iter().enumerate() {
        let slot_id = format!("slot-{}-{}", p.id, i + 1);
        asset_slots.push(json!({
            "Id": slot_id,
            "IsCollageFrame": true,
            "Name": format!("照片框 {}", i + 1),
            "AcceptedMediaTypes": ["image/*"],
            "Fit": 0,
            "Purpose": 0,
            "IsRequired": false,
            "DefaultAssetId": null
        }));
        containers.push(json!({
            "Enabled": true,
            "PNode": { "SEQ": i, "PID": "0" },
            "Name": format!("照片框 {}", i + 1),
            "ID": format!("frame-{}-{}", p.id, i + 1),
            "PosterMetadata": { "AssetSlotId": slot_id },
            "Style": {
                "Position": 1,
                "Left": { "Unit": 1, "Value": l },
                "Top": { "Unit": 1, "Value": t },
                "Width": { "Unit": 1, "Value": w },
                "Height": { "Unit": 1, "Value": h },
                "ZIndex": -2147483648_i64
            },
            "ContainerProperties": {
                "Show": true,
                "EnableRadius": true,
                "CornerRadius": 12
            },
            "BackgroundColor": "#E8EDF5FF",
            "Path": ""
        }));
    }
    json!({
        "ID": p.id,
        "Name": p.name,
        "LayoutSchemaVersion": 2,
        "BackgroundColor": "#FFFFFFFF",
        "ImageProperties": { "Show": false },
        "BorderThickness": { "Top": 0.0, "Bottom": 0.0, "Left": 0.0, "Right": 0.0 },
        "CanvasSizing": {
            "Mode": 1,
            "ReferenceWidth": p.ref_w,
            "ReferenceHeight": p.ref_h
        },
        "PosterManifest": {
            "Kind": 1,
            "PrimaryAssetSlotId": null,
            "AssetSlots": asset_slots
        },
        "Containers": containers,
        "Texts": [],
        "Logos": [],
        "Lines": []
    })
}

pub(crate) fn ensure_builtin_collage_presets() {
    for p in BUILTIN_COLLAGE_PRESETS {
        let dir = format!("{COLLAGE_DIR}/{}", p.id);
        let cfg_path = format!("{dir}/config.json");
        let needs_write = match fs::read_to_string(&cfg_path) {
            Ok(s) => !s.contains("\"LayoutSchemaVersion\": 2") && !s.contains("\"LayoutSchemaVersion\":2"),
            Err(_) => true,
        };
        if needs_write {
            let _ = fs::create_dir_all(&dir);
            if let Ok(raw) = serde_json::to_string_pretty(&builtin_collage_json(p)) {
                let _ = fs::write(&cfg_path, raw);
            }
        }
        let cover_path = format!("{dir}/cover.jpg");
        if !Path::new(&cover_path).is_file() {
            let cw = 240.0_f64;
            let ch = 180.0_f64;
            let aspect = (p.ref_w as f64) / (p.ref_h as f64).max(1.0);
            let (pw, ph) = if (cw - 24.0) / (ch - 20.0) > aspect {
                ((ch - 20.0) * aspect, ch - 20.0)
            } else {
                (cw - 24.0, (cw - 24.0) / aspect)
            };
            let px = (cw - pw) / 2.0;
            let py = (ch - ph) / 2.0;
            let mut layers = vec![json!({
                "type": "rect",
                "x": px, "y": py, "width": pw, "height": ph,
                "color": "#FFFFFFFF", "cornerRadius": 6.0,
                "shadow": { "dx": 0.0, "dy": 2.0, "blur": 8.0, "color": "#26000000" }
            })];
            let shades = ["#FFCBD5E1", "#FF94A3B8", "#FFB4C0CF", "#FF9FB0C4"];
            for (i, [l, t, w, h]) in p.slots.iter().enumerate() {
                layers.push(json!({
                    "type": "rect",
                    "x": px + pw * l / 100.0,
                    "y": py + ph * t / 100.0,
                    "width": pw * w / 100.0,
                    "height": ph * h / 100.0,
                    "color": shades[i % shades.len()],
                    "cornerRadius": 4.0
                }));
            }
            let _ = host::canvas_render_typed(&json!({
                "width": cw as i32,
                "height": ch as i32,
                "backgroundColor": "#FFF1F5F9",
                "format": "jpg",
                "quality": 90,
                "output": cover_path,
                "layers": layers
            }));
        }
    }
}

pub(crate) fn find_collage_cover(template_id: &str) -> Option<String> {
    if is_builtin_collage(template_id) {
        let p = format!("{COLLAGE_DIR}/{template_id}/cover.jpg");
        return Path::new(&p).is_file().then_some(p);
    }
    // 优先使用市场/CDN 渲染好的真实拼图预览图，避免 zip 内自带的 default.jpg 盖掉预览效果。
    let cached = format!("/data/covers/{template_id}.jpg");
    if Path::new(&cached).is_file() {
        return Some(cached);
    }
    for candidate in [
        "collage-preview.jpg",
        "cover.jpg",
        "default.jpg",
        "default.jpeg",
        "default.png",
    ] {
        let p = format!("{COLLAGE_DIR}/{template_id}/{candidate}");
        if Path::new(&p).is_file() {
            return Some(p);
        }
    }
    None
}

pub(crate) fn list_local_collage_templates() -> Vec<CollageTemplateMeta> {
    ensure_builtin_collage_presets();
    let root = Path::new(COLLAGE_DIR);
    let mut builtins = Vec::new();
    let mut downloaded = Vec::new();
    if let Ok(entries) = fs::read_dir(root) {
        for entry in entries.flatten() {
            let path = entry.path();
            if !path.is_dir() {
                continue;
            }
            let id = entry.file_name().to_string_lossy().to_string();
            if id.starts_with('.') {
                continue;
            }
            let cfg_path = path.join("config.json");
            if !cfg_path.is_file() {
                continue;
            }
            let Ok(raw) = fs::read_to_string(&cfg_path) else {
                continue;
            };
            let Ok(cfg) = serde_json::from_str::<Value>(&raw) else {
                continue;
            };
            let name = json_str(&cfg, &["Name", "name"])
                .filter(|s| !s.trim().is_empty())
                .unwrap_or_else(|| id.clone());
            let parsed = parse_collage_geometry(&cfg);
            let is_builtin = is_builtin_collage(&id);
            let cover = find_collage_cover(&id).or_else(|| {
                if !is_builtin {
                    ensure_cover_cached(&id)
                } else {
                    None
                }
            });
            let meta = CollageTemplateMeta {
                id,
                name,
                frame_count: parsed.frames.len().max(1),
                is_builtin,
                is_v2: parsed.is_v2,
                cover_path: cover,
            };
            if is_builtin {
                builtins.push(meta);
            } else {
                downloaded.push(meta);
            }
        }
    }
    downloaded.sort_by(|a, b| a.name.cmp(&b.name));
    builtins.sort_by_key(|m| {
        BUILTIN_COLLAGE_PRESETS
            .iter()
            .position(|p| p.id == m.id)
            .unwrap_or(99)
    });
    // Downloaded real templates appear first, followed by official V2 built-in presets.
    downloaded.extend(builtins);
    downloaded
}

fn load_collage_config(template_id: &str) -> Result<(String, Value), String> {
    ensure_builtin_collage_presets();
    let dir = format!("{COLLAGE_DIR}/{template_id}");
    let cfg_path = format!("{dir}/config.json");
    let raw = fs::read_to_string(&cfg_path)
        .map_err(|_| format!("找不到拼图模板：{template_id}"))?;
    let cleaned = raw.trim_start_matches('\u{feff}');
    let cfg: Value =
        serde_json::from_str(cleaned).map_err(|e| format!("拼图模板配置无效：{e}"))?;
    Ok((dir, cfg))
}

// ============================================================================
// Collage Market (category=collage) & Download
// ============================================================================

pub(crate) fn build_collage_market_url(keyword: &str, cursor: i32) -> String {
    format!(
        "{API_HOST}/api/v2/watermarks?category=collage&keyword={}&cursor={}&pageSize={PAGE_SIZE}&featureLevel={TEMPLATE_FEATURE_LEVEL}",
        url_encode(keyword.trim()),
        cursor.max(0)
    )
}

pub(crate) fn parse_collage_market_page(
    body: &str,
) -> Result<(Vec<MarketCardItem>, i32, bool, usize), String> {
    let parsed: Value =
        serde_json::from_str(body).map_err(|_| "拼图模板市场返回了无效数据。".to_string())?;
    if !parsed.get("success").and_then(|v| v.as_bool()).unwrap_or(false) {
        let msg = parsed
            .pointer("/message/content")
            .and_then(|v| v.as_str())
            .unwrap_or("获取拼图模板市场失败。");
        return Err(msg.to_string());
    }
    let data = parsed
        .get("data")
        .ok_or_else(|| "拼图模板市场缺少 data 字段。".to_string())?;
    let next_cursor = data
        .get("nextCursor")
        .or_else(|| data.get("NextCursor"))
        .and_then(|v| v.as_i64())
        .unwrap_or(0) as i32;
    let has_more = data
        .get("hasMore")
        .or_else(|| data.get("HasMore"))
        .and_then(|v| v.as_bool())
        .unwrap_or(false);

    let mut out = Vec::new();
    let mut raw_count = 0usize;
    if let Some(arr) = data
        .get("items")
        .or_else(|| data.get("Items"))
        .and_then(|v| v.as_array())
    {
        raw_count = arr.len();
        for item in arr {
            if !is_supported_feature_level(item) {
                continue;
            }
            let id = json_str(item, &["watermarkId", "WatermarkId"]).unwrap_or_default();
            if id.is_empty() {
                continue;
            }
            let name = json_str(item, &["name", "Name"]).unwrap_or_else(|| id.clone());
            let user_id = json_str(item, &["userId", "UserId"]).unwrap_or_default();
            let desc = json_str(item, &["desc", "Desc"]).unwrap_or_default();
            let dl = item
                .get("downloadTimes")
                .or_else(|| item.get("DownloadTimes"))
                .and_then(|v| v.as_i64())
                .unwrap_or(0);
            let rec = item
                .get("recommend")
                .or_else(|| item.get("Recommend"))
                .and_then(|v| v.as_bool())
                .unwrap_or(false);
            let cover = ensure_cover_cached(&id);
            out.push(MarketCardItem {
                id,
                name,
                user_id,
                download_times: dl,
                recommend: rec,
                desc,
                cover_path: cover,
            });
        }
    }
    Ok((out, next_cursor, has_more, raw_count))
}

pub(crate) fn fetch_collage_market_page(
    keyword: &str,
    cursor: i32,
) -> Result<(Vec<MarketCardItem>, i32, bool, usize), String> {
    let url = build_collage_market_url(keyword, cursor);
    let resp = host::http_request(&json!({ "url": url, "method": "GET", "timeoutSeconds": 15 }))?;
    let body = resp.get("body").and_then(|v| v.as_str()).unwrap_or("");
    let (items, next_cursor, has_more, raw_count) = parse_collage_market_page(body)?;
    let safe_more = has_more && raw_count > 0 && next_cursor > cursor.max(0);
    Ok((items, next_cursor, safe_more, raw_count))
}

pub(crate) fn apply_collage_market_append(
    st: &mut CollageState,
    items: Vec<MarketCardItem>,
    next_cursor: i32,
    has_more: bool,
    raw_count: usize,
) -> usize {
    let mut existing: HashSet<String> = st.market_items.iter().map(|m| m.id.clone()).collect();
    let mut added = 0usize;
    for item in items {
        if existing.insert(item.id.clone()) {
            st.market_items.push(item);
            added += 1;
        }
    }
    if raw_count == 0 || !has_more || next_cursor <= st.market_cursor {
        st.market_has_more = false;
    } else {
        st.market_cursor = next_cursor;
        st.market_has_more = true;
    }
    st.market_loading_more = false;
    added
}

pub(crate) fn download_collage_template(template_id: &str) -> Result<String, String> {
    let acct = load_cached_account()
        .ok_or_else(|| "请先点击右上角「账号 / 会员」登录后再下载拼图模板。".to_string())?;
    if !acct.is_vip && !acct.user_id.is_empty() {
        let auth_url = build_download_auth_url(&acct.user_id, template_id);
        let auth_resp =
            host::http_request(&json!({ "url": auth_url, "method": "GET", "timeoutSeconds": 15 }))?;
        let auth_body = auth_resp.get("body").and_then(|v| v.as_str()).unwrap_or("");
        if let Ok(parsed) = serde_json::from_str::<Value>(auth_body) {
            if !parsed
                .get("success")
                .and_then(|v| v.as_bool())
                .unwrap_or(false)
            {
                let reason = parsed
                    .pointer("/message/content")
                    .and_then(|v| v.as_str())
                    .unwrap_or("当前账号无法下载此拼图模板，开通会员后可下载全部模板。");
                return Err(reason.to_string());
            }
        }
    }

    let zip_path = format!("/data/downloads/collage-{template_id}.zip");
    let dest_dir = format!("{COLLAGE_DIR}/{template_id}");
    let url = format!("{CDN_HOST}/{template_id}.zip");
    host::http_download_with_timeout(&url, &zip_path, None, Some(60))?;
    host::zip_extract(&zip_path, &dest_dir)?;
    let _ = fs::remove_file(&zip_path);

    if !Path::new(&format!("{dest_dir}/config.json")).is_file() {
        let nested_cfg = format!("{dest_dir}/{template_id}/config.json");
        if Path::new(&nested_cfg).is_file() {
            if let Ok(entries) = fs::read_dir(format!("{dest_dir}/{template_id}")) {
                for entry in entries.flatten() {
                    let dst = Path::new(&dest_dir).join(entry.file_name());
                    let _ = fs::rename(entry.path(), dst);
                }
            }
        }
    }
    if !Path::new(&format!("{dest_dir}/config.json")).is_file() {
        return Err("拼图模板下载完成但缺少 config.json。".to_string());
    }
    let _ = ensure_cover_cached(template_id);
    Ok(format!("拼图模板已下载并应用。"))
}

// ============================================================================
// Unified V1 + V2 Collage Template Geometry Parser & Skia Layer Builder
// ============================================================================

#[derive(Debug, Clone)]
pub(crate) struct CollageFrameRect {
    pub x: f64, // normalized 0..=1 relative to ref_w
    pub y: f64, // normalized 0..=1 relative to ref_h
    pub w: f64,
    pub h: f64,
    pub fit: &'static str, // "cover" | "contain"
    pub corner_radius: f64,
    pub enable_shadow: bool,
    pub shadow_range: f64,
    pub shadow_color: String,
    pub bg_color: Option<String>,
}

#[derive(Debug, Clone)]
pub(crate) struct CollageGeometry {
    pub is_v2: bool,
    pub ref_w: f64,
    pub ref_h: f64,
    pub bg_color: String,
    pub frames: Vec<CollageFrameRect>,
    pub frame_node_ids: HashSet<String>,
    pub bg_container_ids: HashSet<String>,
}

fn is_collage_v2(cfg: &Value) -> bool {
    let ver = cfg
        .get("LayoutSchemaVersion")
        .and_then(|v| v.as_i64())
        .unwrap_or(1);
    let kind = cfg
        .pointer("/PosterManifest/Kind")
        .and_then(|v| v.as_i64());
    ver >= 2 || kind == Some(1)
}

fn style_len_to_norm(len: Option<&Value>, ref_size: f64) -> Option<f64> {
    let obj = len?;
    if obj.is_null() {
        return None;
    }
    let unit = obj.get("Unit").and_then(|v| v.as_i64()).unwrap_or(1);
    let val = obj.get("Value").and_then(|v| v.as_f64())?;
    match unit {
        1 => Some(val / 100.0),         // Percent
        2 => Some(val / ref_size.max(1.0)), // Px on reference grid
        _ => None,
    }
}

fn parse_v2_rect(style: Option<&Value>, ref_w: f64, ref_h: f64) -> (f64, f64, f64, f64) {
    let Some(st) = style else {
        return (0.04, 0.04, 0.44, 0.44);
    };
    let left = style_len_to_norm(st.get("Left"), ref_w);
    let right = style_len_to_norm(st.get("Right"), ref_w);
    let top = style_len_to_norm(st.get("Top"), ref_h);
    let bottom = style_len_to_norm(st.get("Bottom"), ref_h);
    let width = style_len_to_norm(st.get("Width"), ref_w);
    let height = style_len_to_norm(st.get("Height"), ref_h);

    let (x, w) = match (left, width, right) {
        (Some(l), Some(w), _) => (l, w),
        (Some(l), None, Some(r)) => (l, (1.0 - l - r).max(0.01)),
        (None, Some(w), Some(r)) => (1.0 - r - w, w),
        (Some(l), None, None) => (l, (1.0 - l).max(0.01)),
        (None, Some(w), None) => (0.0, w),
        _ => (0.04, 0.44),
    };
    let (y, h) = match (top, height, bottom) {
        (Some(t), Some(h), _) => (t, h),
        (Some(t), None, Some(b)) => (t, (1.0 - t - b).max(0.01)),
        (None, Some(h), Some(b)) => (1.0 - b - h, h),
        (Some(t), None, None) => (t, (1.0 - t).max(0.01)),
        (None, Some(h), None) => (0.0, h),
        _ => (0.04, 0.44),
    };
    (x, y, w.max(0.01), h.max(0.01))
}

fn parse_ref_canvas_size(cfg: &Value, is_v2: bool) -> (f64, f64) {
    if is_v2 {
        let rw = num_field(cfg.get("CanvasSizing"), "ReferenceWidth", 0.0);
        let rh = num_field(cfg.get("CanvasSizing"), "ReferenceHeight", 0.0);
        if rw > 0.0 && rh > 0.0 {
            return (rw, rh);
        }
    }
    let cw = num_field(Some(cfg), "CustomWidth", 0.0);
    let ch = num_field(Some(cfg), "CustomHeight", 0.0);
    if cw > 0.0 && ch > 0.0 {
        return (cw, ch);
    }
    if let Some((aw, ah)) = parse_aspect_ratio(cfg, None) {
        if aw >= ah {
            return (1600.0, (1600.0 * ah / aw).round().max(100.0));
        }
        return ((1600.0 * aw / ah).round().max(100.0), 1600.0);
    }
    (1600.0, 1600.0)
}

pub(crate) fn parse_collage_geometry(cfg: &Value) -> CollageGeometry {
    let is_v2 = is_collage_v2(cfg);
    let (ref_w, ref_h) = parse_ref_canvas_size(cfg, is_v2);
    let bg_color = parse_wm_color(
        json_str(cfg, &["BackgroundColor", "backgroundColor"])
            .as_deref()
            .unwrap_or("#FFFFFFFF"),
    );

    let mut frames = Vec::new();
    let mut frame_node_ids = HashSet::new();
    let mut bg_container_ids = HashSet::new();

    // Collect children per PID so we know which V1 root containers are pure photo frames vs footer metadata containers.
    let mut has_children: HashSet<String> = HashSet::new();
    for arr_key in ["Containers", "Texts", "Logos", "Lines"] {
        if let Some(arr) = cfg.get(arr_key).and_then(|v| v.as_array()) {
            for node in arr {
                if !bool_field(Some(node), "Enabled", true) {
                    continue;
                }
                if let Some(pid) = node
                    .pointer("/PNode/PID")
                    .and_then(|v| v.as_str())
                    .filter(|s| !s.is_empty() && *s != "0")
                {
                    has_children.insert(pid.to_string());
                }
            }
        }
    }

    if is_v2 {
        // Map IsCollageFrame asset slot IDs -> Fit mode ("cover" | "contain").
        let mut slot_order: Vec<(String, &'static str)> = Vec::new();
        if let Some(slots) = cfg
            .pointer("/PosterManifest/AssetSlots")
            .and_then(|v| v.as_array())
        {
            for s in slots {
                if !bool_field(Some(s), "IsCollageFrame", false) {
                    continue;
                }
                let sid = json_str(s, &["Id", "id"]).unwrap_or_default();
                let fit_val = s.get("Fit").and_then(|v| v.as_i64()).unwrap_or(0);
                let fit = if fit_val == 1 { "contain" } else { "cover" };
                if !sid.is_empty() {
                    slot_order.push((sid, fit));
                }
            }
        }
        let containers = cfg
            .get("Containers")
            .and_then(|v| v.as_array())
            .cloned()
            .unwrap_or_default();
        for c in &containers {
            if !bool_field(Some(c), "Enabled", true) {
                continue;
            }
            let pid = c
                .pointer("/PNode/PID")
                .and_then(|v| v.as_str())
                .unwrap_or("0");
            if pid != "0" && !pid.is_empty() {
                continue;
            }
            if c.get("LayerRole").and_then(|v| v.as_i64()).unwrap_or(0) == 1 {
                if let Some(cid) = json_str(c, &["ID", "id"]) {
                    bg_container_ids.insert(cid);
                }
            }
        }
        for (slot_id, fit) in slot_order {
            if let Some(c) = containers.iter().find(|c| {
                bool_field(Some(c), "Enabled", true)
                    && c.pointer("/PosterMetadata/AssetSlotId")
                        .and_then(|v| v.as_str())
                        == Some(slot_id.as_str())
            }) {
                let (x, y, w, h) = parse_v2_rect(c.get("Style"), ref_w, ref_h);
                let cprops = c.get("ContainerProperties");
                let radius = if bool_field(cprops, "EnableRadius", false) {
                    num_field(cprops, "CornerRadius", 0.0)
                } else {
                    0.0
                };
                let nid = json_str(c, &["ID", "id"]).unwrap_or_default();
                frame_node_ids.insert(nid.clone());
                frames.push(CollageFrameRect {
                    x,
                    y,
                    w,
                    h,
                    fit,
                    corner_radius: radius,
                    enable_shadow: bool_field(cprops, "EnableShadow", false),
                    shadow_range: num_field(cprops, "ShadowRange", 20.0),
                    shadow_color: parse_wm_color(
                        cprops
                            .and_then(|p| json_str(p, &["ShadowColor"]))
                            .as_deref()
                            .unwrap_or("#33000000"),
                    ),
                    bg_color: json_str(c, &["BackgroundColor"]).map(|s| parse_wm_color(&s)),
                });
            }
        }
    } else if let Some(containers) = cfg.get("Containers").and_then(|v| v.as_array()) {
        let mut roots: Vec<(i64, &Value)> = containers
            .iter()
            .filter(|c| {
                bool_field(Some(c), "Enabled", true)
                    && matches!(
                        c.pointer("/PNode/PID").and_then(|v| v.as_str()),
                        None | Some("") | Some("0")
                    )
            })
            .map(|c| {
                let seq = c.pointer("/PNode/SEQ").and_then(|v| v.as_i64()).unwrap_or(0);
                (seq, c)
            })
            .collect();
        roots.sort_by_key(|(seq, _)| *seq);

        for (_seq, c) in roots {
            let nid = json_str(c, &["ID", "id"]).unwrap_or_default();
            if has_children.contains(&nid) {
                continue;
            }
            let path_val = json_str(c, &["Path"]).unwrap_or_default();
            let name_val = json_str(c, &["Name"]).unwrap_or_default().to_lowercase();
            let looks_like_photo = !path_val.trim().is_empty()
                || name_val.contains('图')
                || name_val.contains("photo")
                || name_val.contains("frame")
                || name_val.contains("pic")
                || json_str(c, &["BackgroundColor"]).is_none();
            if !looks_like_photo {
                continue;
            }
            let wp = num_field(Some(c), "WidthPercent", 0.0) / 100.0;
            let hp = num_field(Some(c), "HeightPercent", 0.0) / 100.0;
            if wp <= 0.0 || hp <= 0.0 {
                continue;
            }
            let m = read_margin(c);
            let align = c
                .get("ContainerAlignment")
                .and_then(|v| v.as_i64())
                .unwrap_or(3);
            let (x, y) = match align {
                1 => (m.left / 100.0, m.top / 100.0),
                0 => (m.left / 100.0, m.top / 100.0),
                2 => (1.0 - m.right / 100.0 - wp, m.top / 100.0),
                _ => (m.left / 100.0, 1.0 - hp - m.bottom / 100.0),
            };
            let cprops = c.get("ContainerProperties");
            let radius = if bool_field(cprops, "EnableRadius", false) {
                num_field(cprops, "CornerRadius", 0.0)
            } else {
                0.0
            };
            frame_node_ids.insert(nid.clone());
            frames.push(CollageFrameRect {
                x,
                y,
                w: wp,
                h: hp,
                fit: "cover",
                corner_radius: radius,
                enable_shadow: bool_field(cprops, "EnableShadow", false),
                shadow_range: num_field(cprops, "ShadowRange", 20.0),
                shadow_color: parse_wm_color(
                    cprops
                        .and_then(|p| json_str(p, &["ShadowColor"]))
                        .as_deref()
                        .unwrap_or("#33000000"),
                ),
                bg_color: json_str(c, &["BackgroundColor"]).map(|s| parse_wm_color(&s)),
            });
        }
    }

    // Fallback: if a mis-tagged template in category=collage has 0 photo frame containers,
    // treat the primary image area (minus BorderThickness) as a single full-canvas photo frame.
    if frames.is_empty() {
        let bt = cfg.get("BorderThickness");
        let bl = num_field(bt, "Left", 0.0) / 100.0;
        let br = num_field(bt, "Right", 0.0) / 100.0;
        let bt_top = num_field(bt, "Top", 0.0) / 100.0;
        let bb = num_field(bt, "Bottom", 0.0) / 100.0;
        let w = (1.0 - bl - br).max(0.1);
        let h = (1.0 - bt_top - bb).max(0.1);
        frames.push(CollageFrameRect {
            x: bl,
            y: bt_top,
            w,
            h,
            fit: "cover",
            corner_radius: num_field(cfg.get("ImageProperties"), "CornerRadius", 0.0),
            enable_shadow: bool_field(cfg.get("ImageProperties"), "EnableShadow", false),
            shadow_range: num_field(cfg.get("ImageProperties"), "ShadowRange", 16.0),
            shadow_color: "#33000000".to_string(),
            bg_color: None,
        });
    }

    CollageGeometry {
        is_v2,
        ref_w,
        ref_h,
        bg_color,
        frames,
        frame_node_ids,
        bg_container_ids,
    }
}

fn export_size_from_ref(ref_w: f64, ref_h: f64) -> (i32, i32) {
    let max_edge = ref_w.max(ref_h).max(1.0);
    let scale = DEFAULT_EXPORT_LONG_EDGE / max_edge;
    let w = (ref_w * scale).round().max(100.0) as i32;
    let h = (ref_h * scale).round().max(100.0) as i32;
    (w, h)
}

pub(crate) fn render_collage_layers(
    cfg: &Value,
    tpl_dir: &str,
    photos: &[CollagePhoto],
    preview_w: f64,
    preview_h: f64,
    for_export: bool,
) -> (i32, i32, usize, Vec<Value>) {
    if v2_engine::is_v2_config(cfg) {
        return v2_engine::build_v2_collage_layers(cfg, tpl_dir, photos, preview_w, preview_h, for_export);
    }
    let geom = parse_collage_geometry(cfg);
    let (exp_w, exp_h) = export_size_from_ref(geom.ref_w, geom.ref_h);
    let aspect = geom.ref_w / geom.ref_h.max(1.0);

    let (paper_x, paper_y, paper_w, paper_h) = if for_export {
        (0.0, 0.0, exp_w as f64, exp_h as f64)
    } else {
        let margin = 24.0;
        let max_w = (preview_w - margin * 2.0).max(120.0);
        let max_h = (preview_h - margin * 2.0).max(120.0);
        let (pw, ph) = if max_w / max_h > aspect {
            (max_h * aspect, max_h)
        } else {
            (max_w, max_w / aspect)
        };
        ((preview_w - pw) / 2.0, (preview_h - ph) / 2.0, pw, ph)
    };

    let radius_scale = if geom.is_v2 {
        paper_w / geom.ref_w.max(1.0)
    } else {
        paper_w / 1080.0
    };
    let xs = paper_w / 1080.0;

    let mut layers = Vec::new();
    // 1. Paper surface
    if !for_export {
        layers.push(json!({
            "type": "rect",
            "x": paper_x,
            "y": paper_y,
            "width": paper_w,
            "height": paper_h,
            "color": geom.bg_color,
            "cornerRadius": 6.0,
            "shadow": { "dx": 0.0, "dy": 4.0, "blur": 18.0, "color": "#2A000000" }
        }));
    }

    // 2. V2 CollageBackground root containers (rendered behind photo frames).
    if geom.is_v2 && !geom.bg_container_ids.is_empty() {
        if let Some(containers) = cfg.get("Containers").and_then(|v| v.as_array()) {
            for c in containers {
                let cid = json_str(c, &["ID", "id"]).unwrap_or_default();
                if !geom.bg_container_ids.contains(&cid) {
                    continue;
                }
                let (nx, ny, nw, nh) = parse_v2_rect(c.get("Style"), geom.ref_w, geom.ref_h);
                let x = paper_x + nx * paper_w;
                let y = paper_y + ny * paper_h;
                let w = nw * paper_w;
                let h = nh * paper_h;
                if let Some(raw_path) = json_str(c, &["Path"]).filter(|s| !s.trim().is_empty()) {
                    let fname = raw_path.rsplit(['/', '\\']).next().unwrap_or(&raw_path);
                    let candidate = format!("{tpl_dir}/{fname}");
                    if Path::new(&candidate).is_file() {
                        layers.push(json!({
                            "type": "image", "path": candidate,
                            "x": x, "y": y, "width": w, "height": h, "fit": "cover"
                        }));
                        continue;
                    }
                }
                if let Some(bg) = json_str(c, &["BackgroundColor"]) {
                    layers.push(json!({
                        "type": "rect", "x": x, "y": y, "width": w, "height": h,
                        "color": parse_wm_color(&bg)
                    }));
                }
            }
        }
    }

    // 3. Collage photo frames (filled with user photos in order, or clean empty-slot placeholders).
    for (idx, f) in geom.frames.iter().enumerate() {
        let left = paper_x + f.x * paper_w;
        let top = paper_y + f.y * paper_h;
        let w = (f.w * paper_w).max(4.0);
        let h = (f.h * paper_h).max(4.0);
        let rad = (f.corner_radius * radius_scale).max(0.0);

        if f.enable_shadow {
            let blur = (f.shadow_range * xs).max(1.0);
            layers.push(json!({
                "type": "rect",
                "x": left, "y": top, "width": w, "height": h,
                "color": "#FFFFFFFF",
                "cornerRadius": rad,
                "shadow": { "dx": 0.0, "dy": 0.0, "blur": blur, "color": f.shadow_color, "only": true }
            }));
        }

        if let Some(photo) = photos.get(idx) {
            if f.fit == "contain" {
                let bg = f.bg_color.as_deref().unwrap_or("#FFF2F4F7");
                layers.push(json!({
                    "type": "rect", "x": left, "y": top, "width": w, "height": h,
                    "color": bg, "cornerRadius": rad
                }));
            }
            layers.push(json!({
                "type": "image",
                "path": photo.path,
                "x": left, "y": top, "width": w, "height": h,
                "fit": f.fit,
                "cornerRadius": rad
            }));
        } else if for_export {
            layers.push(json!({
                "type": "rect",
                "x": left, "y": top, "width": w, "height": h,
                "color": f.bg_color.as_deref().unwrap_or("#FFF1F5F9"),
                "cornerRadius": rad
            }));
        } else {
            layers.push(json!({
                "type": "rect",
                "x": left, "y": top, "width": w, "height": h,
                "color": "#1864748B",
                "strokeColor": "#8094A3B8",
                "strokeWidth": 2.0,
                "cornerRadius": rad
            }));
            let font_size = (w.min(h) * 0.13).clamp(14.0, 28.0);
            layers.push(json!({
                "type": "text",
                "text": format!("+ 空位 {}", idx + 1),
                "x": left + w / 2.0,
                "y": top + h / 2.0 - font_size * 0.55,
                "fontSize": font_size,
                "fontWeight": "semibold",
                "color": "#FF64748B",
                "align": "center"
            }));
        }
    }

    // 4. Foreground template decorations (logos, texts, lines, metadata footer containers).
    let exif_map = photos
        .first()
        .and_then(|p| host::exif_read(&p.path).ok())
        .map(|raw| build_exif_map(&raw))
        .unwrap_or_default();
    let make = exif_map.get("Make").cloned().unwrap_or_default();

    if geom.is_v2 {
        // Render simple V2 root decorative texts/logos/lines placed via Style.
        if let Some(texts) = cfg.get("Texts").and_then(|v| v.as_array()) {
            for t in texts {
                if !bool_field(Some(t), "Enabled", true) {
                    continue;
                }
                let pid = t.pointer("/PNode/PID").and_then(|v| v.as_str()).unwrap_or("0");
                if pid != "0" && !pid.is_empty() {
                    continue;
                }
                let txt = resolve_simple_exif_text(t, &exif_map);
                if txt.is_empty() {
                    continue;
                }
                let st = t.get("Style");
                let fs_pct = num_field(Some(t), "FontSize", 2.0);
                let font_px = if fs_pct < 12.0 {
                    (fs_pct / 100.0 * paper_h).max(10.0)
                } else {
                    (fs_pct * xs).max(10.0)
                };
                let (nx, ny, nw, nh) = parse_v2_rect(st, geom.ref_w, geom.ref_h);
                let align = if st.and_then(|s| s.get("Right")).map_or(false, |v| !v.is_null())
                    && st.and_then(|s| s.get("Left")).map_or(true, |v| v.is_null())
                {
                    "right"
                } else {
                    "left"
                };
                let tx = if align == "right" {
                    paper_x + (nx + nw) * paper_w
                } else {
                    paper_x + nx * paper_w
                };
                let ty = paper_y + ny * paper_h + (nh * paper_h - font_px).max(0.0) / 2.0;
                layers.push(json!({
                    "type": "text",
                    "text": txt,
                    "x": tx,
                    "y": ty,
                    "fontSize": font_px,
                    "fontWeight": if bool_field(Some(t), "IsBold", false) { "bold" } else { "regular" },
                    "color": parse_wm_color(json_str(t, &["FontColor"]).as_deref().unwrap_or("#FF18181B")),
                    "align": align
                }));
            }
        }
    } else {
        // V1 metadata / footer containers (texts, logos, lines) via existing layout_container().
        let mut children_by_pid: BTreeMap<String, Vec<ControlRef<'_>>> = BTreeMap::new();
        let mut collect = |key: &str, kind: ControlKind| {
            if let Some(arr) = cfg.get(key).and_then(|v| v.as_array()) {
                for node in arr {
                    if !bool_field(Some(node), "Enabled", true) {
                        continue;
                    }
                    let pid = node
                        .pointer("/PNode/PID")
                        .and_then(|v| v.as_str())
                        .filter(|s| !s.is_empty())
                        .unwrap_or("0")
                        .to_string();
                    let seq = node.pointer("/PNode/SEQ").and_then(|v| v.as_i64()).unwrap_or(0);
                    children_by_pid
                        .entry(pid)
                        .or_default()
                        .push(ControlRef { kind, seq, node });
                }
            }
        };
        collect("Containers", ControlKind::Container);
        collect("Texts", ControlKind::Text);
        collect("Logos", ControlKind::Logo);
        collect("Lines", ControlKind::Line);
        for list in children_by_pid.values_mut() {
            list.sort_by_key(|item| item.seq);
        }
        if let Some(roots) = children_by_pid.get("0") {
            let sw = paper_w / 100.0;
            let sh = paper_h / 100.0;
            for root in roots {
                if !matches!(root.kind, ControlKind::Container) {
                    continue;
                }
                let nid = json_str(root.node, &["ID", "id"]).unwrap_or_default();
                if geom.frame_node_ids.contains(&nid) {
                    continue;
                }
                let (cw, ch, rel_layers) = layout_container(
                    root.node,
                    &children_by_pid,
                    &exif_map,
                    &make,
                    tpl_dir,
                    xs,
                    paper_w,
                    paper_h,
                    1,
                );
                let m = read_margin(root.node);
                let align = root
                    .node
                    .get("ContainerAlignment")
                    .and_then(|v| v.as_i64())
                    .unwrap_or(3);
                let (ox, oy) = match align {
                    1 => (paper_x + m.left * sw, paper_y + m.top * sh),
                    0 => (paper_x + m.left * sw, paper_y + m.top * sh),
                    2 => {
                        let wp_w = num_field(Some(root.node), "WidthPercent", 0.0) * sw;
                        (paper_x + paper_w - m.right * sw - wp_w, paper_y + m.top * sh)
                    }
                    _ => {
                        let hp_h = num_field(Some(root.node), "HeightPercent", 0.0) * sh;
                        (paper_x + m.left * sw, paper_y + paper_h - hp_h - m.bottom * sh)
                    }
                };
                let root_clip = (ox, oy, cw, ch);
                for mut layer in rel_layers {
                    translate_layer(&mut layer, ox, oy, Some(root_clip));
                    layers.push(layer);
                }
            }
        }
    }

    (exp_w, exp_h, geom.frames.len(), layers)
}

fn resolve_simple_exif_text(node: &Value, exif_map: &BTreeMap<String, String>) -> String {
    let mut out = String::new();
    if let Some(exifs) = node.get("Exifs").and_then(|v| v.as_array()) {
        for item in exifs {
            let key = json_str(item, &["Key"]).unwrap_or_default();
            let prefix = json_str(item, &["Prefix"]).unwrap_or_default();
            let suffix = json_str(item, &["Suffix"]).unwrap_or_default();
            let val = if key.is_empty() {
                json_str(item, &["Value"]).unwrap_or_default()
            } else {
                exif_map
                    .get(&key)
                    .cloned()
                    .or_else(|| json_str(item, &["Value"]).filter(|s| !s.is_empty()))
                    .or_else(|| json_str(item, &["EmptyValueFallback"]).filter(|s| !s.is_empty()))
                    .unwrap_or_default()
            };
            if !prefix.is_empty() {
                out.push_str(&prefix);
            }
            if !val.is_empty() {
                out.push_str(&format_exif_value(item, &val));
            }
            if !suffix.is_empty() {
                out.push_str(&suffix);
            }
        }
    }
    out
}

pub(crate) fn recommend_builtin_collage(photo_count: usize) -> &'static str {
    match photo_count {
        0..=2 => "split-h",
        3 => "left-focus",
        _ => "grid-2x2",
    }
}

pub(crate) fn init_collage_state(st: &mut CollageState, inv: &PluginInvocation) {
    ensure_builtin_collage_presets();
    st.initialized = true;
    st.photos.clear();
    st.next_photo_id = 1;
    for f in inv.files.iter().filter(|f| !f.is_directory) {
        if st.photos.len() >= MAX_SELECTION {
            break;
        }
        let id = format!("p{}", st.next_photo_id);
        st.next_photo_id += 1;
        st.photos.push(CollagePhoto {
            id,
            path: f.path.clone(),
            name: display_file_name(f),
        });
    }
    st.active_template_id = recommend_builtin_collage(st.photos.len()).to_string();
    st.right_tab = "photos".to_string();
    if !st.market_loaded {
        st.market_loaded = true;
        st.market_cursor = 0;
        st.market_loading_more = false;
        if let Ok((items, next, more, raw_count)) = fetch_collage_market_page("", 0) {
            st.market_items.clear();
            let _ = apply_collage_market_append(st, items, next, more, raw_count);
        }
    }
    st.status = format!(
        "已自动带入 {} 张照片，点击左侧模板应用，或切到「拼图市场」下载模板。",
        st.photos.len()
    );
}

pub(crate) fn append_collage_paths(st: &mut CollageState, paths: Vec<String>) -> usize {
    let mut added = 0usize;
    for p in paths {
        let trimmed = p.trim();
        if trimmed.is_empty() || !is_supported_image_path(trimmed) {
            continue;
        }
        if st.photos.len() >= MAX_SELECTION {
            break;
        }
        let id = format!("p{}", st.next_photo_id);
        st.next_photo_id += 1;
        let name = display_path_name(trimmed);
        st.photos.push(CollagePhoto {
            id,
            path: trimmed.to_string(),
            name,
        });
        added += 1;
    }
    added
}

pub(crate) fn export_collage_image(st: &CollageState) -> Result<PluginResult, String> {
    if st.photos.is_empty() {
        return Err("请至少添加 1 张图片后再导出拼图。".to_string());
    }
    let (dir, cfg) = load_collage_config(&st.active_template_id)?;
    prepare_template_fonts(&cfg, &dir);
    let tpl_name =
        json_str(&cfg, &["Name", "name"]).unwrap_or_else(|| st.active_template_id.clone());
    let fmt = if st.format.eq_ignore_ascii_case("png") {
        "png"
    } else {
        "jpg"
    };
    let quality = host::storage_get("settings:exportQuality")
        .ok()
        .flatten()
        .and_then(|s| s.parse::<i32>().ok())
        .unwrap_or(95)
        .clamp(60, 100);
    let geom = parse_collage_geometry(&cfg);
    let (exp_w, exp_h, _slots, layers) = render_collage_layers(&cfg, &dir, &st.photos, 0.0, 0.0, true);
    let out_virtual = format!("/work/collage-output.{fmt}");
    v2_engine::render_with_optional_sheet(
        &cfg,
        exp_w,
        exp_h,
        &geom.bg_color,
        layers,
        &out_virtual,
        "/work/sheet-collage-inner.png",
        fmt,
        quality,
    )?;
    let suggested = format!("拼图_{}_{}张.{fmt}", sanitize_name(&tpl_name), st.photos.len());
    let first_src = st.photos.first().map(|p| p.path.clone());
    Ok(PluginResult {
        outputs: vec![PluginOutput {
            path: out_virtual,
            suggested_name: suggested,
            source_path: first_src,
            subdirectory: None,
        }],
        warnings: Vec::new(),
        ..Default::default()
    })
}

pub(crate) fn build_collage_data_model() -> BTreeMap<String, Value> {
    let locals = list_local_collage_templates();
    let local_ids: HashSet<String> = locals.iter().map(|t| t.id.clone()).collect();
    let local_count = locals.len();

    with_state(|st| {
        let c = &st.collage;
        let active_id = if local_ids.contains(&c.active_template_id) {
            c.active_template_id.clone()
        } else {
            "split-h".to_string()
        };

        let (tpl_name, exp_w, exp_h, slot_count, layers) =
            match load_collage_config(&active_id) {
                Ok((dir, cfg)) => {
                    let name =
                        json_str(&cfg, &["Name", "name"]).unwrap_or_else(|| active_id.clone());
                    let (ew, eh, sc, ly) =
                        render_collage_layers(&cfg, &dir, &c.photos, 960.0, 960.0, false);
                    (name, ew, eh, sc, ly)
                }
                Err(_) => ("左右双图".to_string(), 2560, 1920, 2, Vec::new()),
            };

        let photo_count = c.photos.len();
        let missing_count = slot_count.saturating_sub(photo_count);

        let local_json: Vec<Value> = locals
            .iter()
            .map(|t| {
                let is_active = t.id == active_id;
                let badge = if is_active {
                    "使用中"
                } else if t.is_builtin {
                    "内置"
                } else if t.is_v2 {
                    "V2"
                } else {
                    ""
                };
                json!({
                    "id": t.id,
                    "name": t.name,
                    "subtitle": format!("{} 个照片框", t.frame_count),
                    "badge": badge,
                    "hasBadge": !badge.is_empty(),
                    "active": is_active,
                    "cover": t.cover_path.clone().unwrap_or_default(),
                })
            })
            .collect();

        let market_count = c.market_items.len();
        let market_footer = if c.market_loading_more {
            "正在加载更多拼图模板…"
        } else if c.market_has_more {
            "继续下滑自动加载更多"
        } else if market_count > 0 {
            "已加载全部拼图模板"
        } else {
            ""
        };
        let market_json: Vec<Value> = c
            .market_items
            .iter()
            .map(|m| {
                let downloaded = local_ids.contains(&m.id);
                let subtitle = if m.desc.is_empty() {
                    format!("下载 {} 次", m.download_times)
                } else {
                    format!("{} · 下载 {} 次", m.desc, m.download_times)
                };
                json!({
                    "id": m.id,
                    "name": m.name,
                    "subtitle": subtitle,
                    "cover": m.cover_path.clone().unwrap_or_default(),
                    "downloaded": downloaded,
                })
            })
            .collect();

        let photos_json: Vec<Value> = c
            .photos
            .iter()
            .enumerate()
            .map(|(i, p)| {
                json!({
                    "id": p.id,
                    "indexLabel": format!("#{}", i + 1),
                    "name": p.name,
                    "canUp": i > 0,
                    "canDown": i + 1 < photo_count,
                })
            })
            .collect();

        let mut dm = BTreeMap::new();
        dm.insert("collageActiveId".into(), json!(active_id));
        dm.insert("collageActiveName".into(), json!(tpl_name));
        dm.insert("collageFormat".into(), json!(c.format));
        dm.insert("collageRightTab".into(), json!(c.right_tab));
        dm.insert("isPhotosTab".into(), json!(c.right_tab == "photos"));
        dm.insert("isMarketTab".into(), json!(c.right_tab == "market"));
        dm.insert("collageMarketKeyword".into(), json!(c.market_keyword));
        dm.insert("collagePickerText".into(), json!(""));
        dm.insert("localCollageTemplates".into(), Value::Array(local_json));
        dm.insert("localCollageCount".into(), json!(local_count));
        dm.insert("collageMarketTemplates".into(), Value::Array(market_json));
        dm.insert("collageMarketFooter".into(), json!(market_footer));
        dm.insert("showCollageMarketFooter".into(), json!(!market_footer.is_empty()));
        dm.insert("collageImages".into(), Value::Array(photos_json));
        dm.insert("collageLayers".into(), Value::Array(layers));
        dm.insert("collagePhotoCount".into(), json!(photo_count));
        dm.insert("collageSlotCount".into(), json!(slot_count));
        dm.insert("collageMissingCount".into(), json!(missing_count));
        dm.insert("hasMissing".into(), json!(missing_count > 0));
        dm.insert("isReady".into(), json!(missing_count == 0 && photo_count > 0));
        dm.insert(
            "collageSlotBadge".into(),
            json!(format!("{photo_count}/{slot_count} 张")),
        );
        dm.insert(
            "collageMissingBadge".into(),
            json!(format!("还差 {missing_count} 张图片")),
        );
        dm.insert(
            "collageMissingHint".into(),
            json!(format!(
                "当前模板共 {slot_count} 个照片框，还差 {missing_count} 张图片，请在下方添加或拖入。"
            )),
        );
        dm.insert(
            "collageSizeLabel".into(),
            json!(format!("{exp_w} × {exp_h}")),
        );
        dm.insert("isBusy".into(), json!(false));
        dm.insert("statusText".into(), json!(c.status));
        dm
    })
}

pub(crate) fn patch_collage_state() -> SurfaceV2Patch {
    SurfaceV2Patch::new()
        .merge_map(build_collage_data_model())
        .header_actions(build_account_header_actions())
        .set("isBusy", json!(false))
}

pub(crate) fn build_collage_surface_v2(inv: &PluginInvocation) -> PluginSurfaceV2Schema {
    let format_options = vec![
        json!({ "value": "jpg", "label": "JPG" }),
        json!({ "value": "png", "label": "PNG" }),
    ];
    let right_tab_options = vec![
        json!({ "value": "photos", "label": "已选照片" }),
        json!({ "value": "market", "label": "拼图市场" }),
    ];

    let local_card = ui_v2::card(
        "8",
        vec![ui_v2::flex_col(
            6.0,
            vec![
                ui_v2::image("contain")
                    .height(116.0)
                    .radius(6.0)
                    .bind("path", PluginUiV2Binding::path("$item.cover")),
                ui_v2::flex_row(
                    6.0,
                    vec![
                        ui_v2::text("")
                            .font_weight("semibold")
                            .grow(1.0)
                            .max_lines(1)
                            .bind("text", PluginUiV2Binding::path("$item.name")),
                        ui_v2::badge("", "accent")
                            .shrink(0.0)
                            .visible(PluginUiV2Binding::path("$item.hasBadge"))
                            .bind("text", PluginUiV2Binding::path("$item.badge")),
                    ],
                ),
                ui_v2::text_variant("", "caption")
                    .max_lines(1)
                    .bind("text", PluginUiV2Binding::path("$item.subtitle")),
                ui_v2::button("应用模板", "secondary", "collage_select_template")
                    .align_h("stretch")
                    .bind(
                        "label",
                        PluginUiV2Binding::expr("$item.active ? '当前使用中' : '应用模板'"),
                    )
                    .enabled(PluginUiV2Binding::expr("!isBusy && !$item.active")),
            ],
        )],
    )
    .radius(8.0)
    .bg("SurfaceMutedBrush");

    let left_pane = ui_v2::pane(vec![ui_v2::flex_col(
        0.0,
        vec![
            ui_v2::pane_header(vec![ui_v2::flex_row(
                8.0,
                vec![
                    ui_v2::text_variant("拼图模板", "section").grow(1.0),
                    ui_v2::badge("", "neutral")
                        .shrink(0.0)
                        .bind("text", PluginUiV2Binding::expr("string(localCollageCount)")),
                ],
            )])
            .padding("12,8"),
            ui_v2::scroll(vec![ui_v2::repeat(
                "localCollageTemplates",
                "column",
                local_card,
            )
            .key_field("id")
            .gap(8.0)
            .empty_text("暂无本地拼图模板，可切换到右侧「拼图市场」下载。")])
            .padding("10")
            .grow(1.0),
        ],
    )]);

    let center_pane = ui_v2::pane(vec![ui_v2::flex_col(
        0.0,
        vec![
            ui_v2::pane_header(vec![ui_v2::flex_row(
                8.0,
                vec![
                    ui_v2::text_variant("", "section")
                        .grow(1.0)
                        .max_lines(1)
                        .bind("text", PluginUiV2Binding::path("collageActiveName")),
                    ui_v2::badge("", "warning")
                        .shrink(0.0)
                        .visible(PluginUiV2Binding::path("hasMissing"))
                        .bind("text", PluginUiV2Binding::path("collageMissingBadge")),
                    ui_v2::badge("已就绪", "success")
                        .shrink(0.0)
                        .visible(PluginUiV2Binding::path("isReady")),
                    ui_v2::badge("", "neutral")
                        .shrink(0.0)
                        .bind("text", PluginUiV2Binding::path("collageSizeLabel")),
                ],
            )])
            .padding("12,8"),
            ui_v2::box_node(vec![ui_v2::canvas(960, 960, "#00000000", vec![])
                .bind("layers", PluginUiV2Binding::path("collageLayers"))
                .align_h("stretch")
                .align_v("stretch")])
            .padding("12")
            .grow(1.0),
            ui_v2::pane_footer(vec![ui_v2::flex_row(
                10.0,
                vec![
                    ui_v2::segmented(format_options, "collageFormat")
                        .shrink(0.0)
                        .on("change", "collage_update_config"),
                    ui_v2::button("导出拼图", "primary", "collage_export")
                        .grow(1.0)
                        .enabled(PluginUiV2Binding::expr("!isBusy && collagePhotoCount > 0"))
                        .local_on(
                            "click",
                            vec![
                                PluginLocalAction::set("isBusy", json!(true)),
                                PluginLocalAction::set("statusText", json!("正在合成并导出拼图…")),
                            ],
                        ),
                ],
            )])
            .padding("12,8"),
        ],
    )]);

    let photo_row = ui_v2::card(
        "6,4",
        vec![ui_v2::flex_row(
            4.0,
            vec![
                ui_v2::badge("", "neutral")
                    .shrink(0.0)
                    .bind("text", PluginUiV2Binding::path("$item.indexLabel")),
                ui_v2::text("")
                    .grow(1.0)
                    .max_lines(1)
                    .bind("text", PluginUiV2Binding::path("$item.name")),
                ui_v2::icon_button("up", "上移", "collage_move_up")
                    .shrink(0.0)
                    .enabled(PluginUiV2Binding::path("$item.canUp")),
                ui_v2::icon_button("down", "下移", "collage_move_down")
                    .shrink(0.0)
                    .enabled(PluginUiV2Binding::path("$item.canDown")),
                ui_v2::icon_button("close", "移除", "collage_remove_photo").shrink(0.0),
            ],
        )],
    )
    .radius(6.0)
    .bg("SurfaceMutedBrush");

    let market_card = ui_v2::card(
        "8",
        vec![ui_v2::flex_col(
            6.0,
            vec![
                ui_v2::image("contain")
                    .height(128.0)
                    .radius(6.0)
                    .bind("path", PluginUiV2Binding::path("$item.cover")),
                ui_v2::text("")
                    .font_weight("semibold")
                    .max_lines(1)
                    .bind("text", PluginUiV2Binding::path("$item.name")),
                ui_v2::text_variant("", "caption")
                    .max_lines(2)
                    .bind("text", PluginUiV2Binding::path("$item.subtitle")),
                ui_v2::button("下载并应用", "secondary", "collage_market_action")
                    .align_h("stretch")
                    .enabled(PluginUiV2Binding::path("isBusy").not())
                    .bind(
                        "label",
                        PluginUiV2Binding::expr("$item.downloaded ? '立即应用' : '下载并应用'"),
                    )
                    .local_on(
                        "click",
                        vec![
                            PluginLocalAction::set("isBusy", json!(true)),
                            PluginLocalAction::set("statusText", json!("正在处理拼图模板请求…")),
                        ],
                    ),
            ],
        )],
    )
    .radius(8.0)
    .bg("SurfaceMutedBrush");

    let photos_panel = ui_v2::scroll(vec![ui_v2::flex_col(
        8.0,
        vec![
            ui_v2::banner("warning", "照片数量不足", "")
                .visible(PluginUiV2Binding::path("hasMissing"))
                .bind("message", PluginUiV2Binding::path("collageMissingHint")),
            ui_v2::file_picker("file", "添加", "collagePickerText")
                .placeholder("选择更多图片补充…")
                .prop("allowMultiple", json!(true))
                .prop("extensions", json!([".jpg", ".jpeg", ".png", ".webp"]))
                .prop("title", json!("添加拼图照片"))
                .on("change", "collage_add_files"),
            ui_v2::drop_zone(
                "或拖入更多照片补充空位",
                &[".jpg", ".jpeg", ".png", ".webp"],
                "collage_drop_files",
            )
            .padding("8,10"),
            ui_v2::repeat("collageImages", "column", photo_row)
                .key_field("id")
                .gap(4.0)
                .empty_text("还没有添加照片，请点击上方按钮或拖入图片。"),
        ],
    )])
    .padding("10")
    .visible(PluginUiV2Binding::path("isPhotosTab"))
    .grow(1.0);

    let market_panel = ui_v2::flex_col(
        6.0,
        vec![
            ui_v2::search_input("搜索在线拼图模板…", "collageMarketKeyword")
                .id("collage_market_search")
                .debounce_ms(260)
                .margin("10,10,10,0")
                .on("change", "search_collage_market")
                .on("submit", "search_collage_market"),
            ui_v2::scroll(vec![ui_v2::repeat(
                "collageMarketTemplates",
                "column",
                market_card,
            )
            .key_field("id")
            .gap(8.0)
            .empty_text("暂无匹配的在线拼图模板。")])
            .id("collage_market_scroll")
            .prop("loadMoreThreshold", json!(140))
            .on("load_more", "load_more_collage_market")
            .padding("10,4,10,8")
            .grow(1.0),
            ui_v2::pane_footer(vec![ui_v2::text_variant("", "caption")
                .align_h("center")
                .bind("text", PluginUiV2Binding::path("collageMarketFooter"))])
            .padding("10,6")
            .visible(PluginUiV2Binding::path("showCollageMarketFooter")),
        ],
    )
    .visible(PluginUiV2Binding::path("isMarketTab"))
    .grow(1.0);

    let right_pane = ui_v2::pane(vec![ui_v2::flex_col(
        0.0,
        vec![
            ui_v2::pane_header(vec![ui_v2::flex_col(
                6.0,
                vec![
                    ui_v2::flex_row(
                        8.0,
                        vec![
                            ui_v2::text_variant("照片与市场", "section").grow(1.0),
                            ui_v2::badge("", "accent")
                                .shrink(0.0)
                                .bind("text", PluginUiV2Binding::path("collageSlotBadge")),
                        ],
                    ),
                    ui_v2::segmented_stretch(right_tab_options, "collageRightTab")
                        .on("change", "collage_switch_right_tab"),
                ],
            )])
            .padding("12,8"),
            photos_panel,
            market_panel,
        ],
    )]);

    let photo_count = inv.files.iter().filter(|f| !f.is_directory).count();
    PluginSurfaceV2Schema::new("litograph-collage", "轻影拼图")
        .subtitle(format!("初始带入 {photo_count} 张照片"))
        .icon("grid")
        .presentation("dialog")
        .size(1120, 700)
        .min_size(840, 520)
        .resizable(true)
        .header_actions(build_account_header_actions())
        .footer_keys(Some("statusText"), None, None)
        .data_map(build_collage_data_model())
        .send_data_keys(&["collageFormat", "collageRightTab", "collageMarketKeyword", "isBusy"])
        .root(ui_v2::workspace_split(
            &["256", "*", "324"],
            &[210.0, 340.0, 260.0],
            vec![left_pane, center_pane, right_pane],
        ))
}
