use macexplorer_plugin_sdk::*;
use serde::{Deserialize, Serialize};
use serde_json::{json, Value};
use std::collections::BTreeMap;
use std::fs;
use std::path::Path;
use std::sync::Mutex;

export_plugin!(handle);

const API_HOST: &str = "https://thankful.top";
const CDN_HOST: &str = "https://cdn.thankful.top";
const MAX_SELECTION: usize = 100;
const PAGE_SIZE: i32 = 10;

#[derive(Debug, Clone, Default, Serialize, Deserialize)]
struct MarketCardItem {
    id: String,
    name: String,
    user_id: String,
    download_times: i64,
    recommend: bool,
    desc: String,
    cover_path: Option<String>,
}

#[derive(Debug, Default)]
struct SessionState {
    keyword: String,
    cursor: i32,
    has_more: bool,
    market_items: Vec<MarketCardItem>,
    market_loaded: bool,
    status: String,
}

static STATE: Mutex<Option<SessionState>> = Mutex::new(None);

fn with_state<F, R>(f: F) -> R
where
    F: FnOnce(&mut SessionState) -> R,
{
    let mut guard = STATE.lock().unwrap();
    let st = guard.get_or_insert_with(SessionState::default);
    f(st)
}

fn handle(action: &str, req_bytes: &[u8]) -> Result<Vec<u8>, String> {
    match action {
        "check_access" => {
            let req: PluginAccessRequest =
                serde_json::from_slice(req_bytes).map_err(|e| format!("Invalid access request: {e}"))?;
            let res = check_access(&req);
            serde_json::to_vec(&res).map_err(|e| e.to_string())
        }
        "prepare" => {
            let inv: PluginInvocation =
                serde_json::from_slice(req_bytes).map_err(|e| format!("Invalid invocation: {e}"))?;
            let prep = prepare(&inv)?;
            serde_json::to_vec(&prep).map_err(|e| e.to_string())
        }
        "ui_action" => {
            let req: PluginPanelActionRequest =
                serde_json::from_slice(req_bytes).map_err(|e| format!("Invalid ui_action: {e}"))?;
            let panel = handle_ui_action(&req)?;
            serde_json::to_vec(&panel).map_err(|e| e.to_string())
        }
        "execute" => {
            let inv: PluginInvocation =
                serde_json::from_slice(req_bytes).map_err(|e| format!("Invalid invocation: {e}"))?;
            let res = execute(&inv)?;
            serde_json::to_vec(&res).map_err(|e| e.to_string())
        }
        _ => Err(format!("Unsupported action: {action}")),
    }
}

fn validate_invocation(inv: &PluginInvocation) -> Result<(), String> {
    if inv.command_id != "market" && inv.command_id != "generate" {
        return Err("不支持的命令。".to_string());
    }
    let files: Vec<&PluginFile> = inv.files.iter().filter(|f| !f.is_directory).collect();
    if files.is_empty() {
        return Err("请先选择要处理的照片。".to_string());
    }
    if files.len() > MAX_SELECTION {
        return Err(format!("一次最多处理 {MAX_SELECTION} 张照片。"));
    }
    for file in files {
        if file.source != "local" {
            return Err("仅支持本地照片。".to_string());
        }
        let name = display_file_name(file);
        let ext = ext_lower(&name);
        if !matches!(ext.as_str(), ".jpg" | ".jpeg" | ".png" | ".webp") {
            return Err(format!("暂不支持 {ext} 格式，请选择 JPG、PNG 或 WebP 照片。"));
        }
    }
    Ok(())
}

fn display_file_name(file: &PluginFile) -> String {
    if let Some(ref n) = file.file_name {
        if !n.is_empty() {
            return n.clone();
        }
    }
    file.path.rsplit('/').next().unwrap_or(&file.path).to_string()
}

fn ext_lower(name: &str) -> String {
    match name.rfind('.') {
        Some(i) if i > 0 => name[i..].to_ascii_lowercase(),
        _ => String::new(),
    }
}

fn stem(name: &str) -> String {
    match name.rfind('.') {
        Some(i) if i > 0 => name[..i].to_string(),
        _ => name.to_string(),
    }
}

// ============================================================================
// Account & Access
// ============================================================================

#[derive(Debug, Clone, Default, Serialize, Deserialize)]
struct CachedAccount {
    user_id: String,
    user_name: String,
    display_name: String,
    is_vip: bool,
    expire_date: String,
}

fn load_cached_account() -> Option<CachedAccount> {
    let raw = host::storage_get("account:profile").ok().flatten()?;
    serde_json::from_str(&raw).ok()
}

fn save_cached_account(acct: &CachedAccount) {
    if let Ok(raw) = serde_json::to_string(acct) {
        let _ = host::storage_set("account:profile", &raw);
    }
}

fn clear_cached_account() {
    let _ = host::storage_delete("account:profile");
    let _ = host::secret_delete("account:email");
    let _ = host::secret_delete("account:pwd_md5");
}

fn check_access(req: &PluginAccessRequest) -> PluginAccessResult {
    if let Some(acct) = load_cached_account() {
        if acct.is_vip {
            return PluginAccessResult {
                status: "Allowed".to_string(),
                message: format!("会员有效期至 {}。", acct.expire_date),
            };
        }
    }
    if req.trial.started_at.is_none() || req.trial.active {
        return PluginAccessResult {
            status: "TrialAvailable".to_string(),
            message: "已开启 7 天免费试用。".to_string(),
        };
    }
    PluginAccessResult {
        status: "TrialExpired".to_string(),
        message: "7 天免费试用已结束，请登录会员账号后继续使用。".to_string(),
    }
}

fn sign_in(email: &str, password: &str) -> Result<CachedAccount, String> {
    let email = email.trim();
    if email.is_empty() || password.is_empty() {
        return Err("请输入账号和密码。".to_string());
    }
    // 轻影后端 /api/Watermark/Login 使用 UTF-8 Base64 编码密码（与 APIHelper.GetMD5 一致）
    let pwd_encoded = base64_encode(password.as_bytes());
    sign_in_encoded(email, &pwd_encoded)
}

fn sign_in_encoded(email: &str, pwd_encoded: &str) -> Result<CachedAccount, String> {
    let resp = host::http_request(&json!({
        "url": format!("{API_HOST}/api/Watermark/Login"),
        "method": "POST",
        "body": { "user": email, "pwd": pwd_encoded },
        "timeoutSeconds": 20
    }))?;

    let status = resp.get("status").and_then(|v| v.as_i64()).unwrap_or(0);
    let body = resp.get("body").and_then(|v| v.as_str()).unwrap_or("");
    let parsed: Value = serde_json::from_str(body)
        .map_err(|_| format!("登录接口返回数据无效（HTTP {status}）。"))?;
    let success = parsed
        .get("success")
        .or_else(|| parsed.get("Success"))
        .and_then(|v| v.as_bool())
        .unwrap_or(false);
    if !success {
        let reason = parsed
            .pointer("/message/content")
            .or_else(|| parsed.pointer("/Message/Content"))
            .or_else(|| parsed.pointer("/data/Message"))
            .or_else(|| parsed.pointer("/data/message"))
            .and_then(|v| v.as_str())
            .filter(|s| !s.trim().is_empty())
            .unwrap_or("账号或密码错误。");
        return Err(format!("登录失败：{reason}"));
    }

    let user_obj = parsed
        .pointer("/data/data")
        .or_else(|| parsed.pointer("/data/Data"))
        .or_else(|| parsed.pointer("/Data/data"))
        .or_else(|| parsed.pointer("/Data/Data"))
        .ok_or_else(|| "登录成功但未返回用户信息。".to_string())?;
    let expire_raw = json_str(user_obj, &["EXPIRE_DATE", "expire_date", "expireDate"]).unwrap_or_default();
    let expire_date = expire_raw.split('T').next().unwrap_or(&expire_raw).to_string();
    let is_vip_flag = user_obj
        .get("IsVIP")
        .or_else(|| user_obj.get("isVIP"))
        .or_else(|| user_obj.get("isVip"))
        .and_then(|v| v.as_bool())
        .unwrap_or(false);
    let is_vip = is_vip_flag || is_future_date(&expire_date);
    let acct = CachedAccount {
        user_id: json_str(user_obj, &["ID", "id"]).unwrap_or_default(),
        user_name: json_str(user_obj, &["USER_NAME", "user_name", "userName"]).unwrap_or_else(|| email.to_string()),
        display_name: json_str(user_obj, &["DISPLAY_NAME", "display_name", "displayName"])
            .filter(|s| !s.trim().is_empty())
            .unwrap_or_else(|| email.to_string()),
        is_vip,
        expire_date,
    };
    save_cached_account(&acct);
    let _ = host::secret_set("account:email", email);
    let _ = host::secret_set("account:pwd_md5", pwd_encoded);
    Ok(acct)
}

fn base64_encode(bytes: &[u8]) -> String {
    const TABLE: &[u8; 64] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    let mut out = String::with_capacity(((bytes.len() + 2) / 3) * 4);
    for chunk in bytes.chunks(3) {
        let b0 = chunk[0] as u32;
        let b1 = if chunk.len() > 1 { chunk[1] as u32 } else { 0 };
        let b2 = if chunk.len() > 2 { chunk[2] as u32 } else { 0 };
        let triple = (b0 << 16) | (b1 << 8) | b2;
        out.push(TABLE[((triple >> 18) & 0x3F) as usize] as char);
        out.push(TABLE[((triple >> 12) & 0x3F) as usize] as char);
        if chunk.len() > 1 {
            out.push(TABLE[((triple >> 6) & 0x3F) as usize] as char);
        } else {
            out.push('=');
        }
        if chunk.len() > 2 {
            out.push(TABLE[(triple & 0x3F) as usize] as char);
        } else {
            out.push('=');
        }
    }
    out
}

fn is_future_date(iso_date: &str) -> bool {
    let mut parts = iso_date.split('-');
    let (Some(y), Some(m), Some(d)) = (
        parts.next().and_then(|s| s.parse::<i64>().ok()),
        parts.next().and_then(|s| s.parse::<i64>().ok()),
        parts.next().and_then(|s| s.parse::<i64>().ok()),
    ) else {
        return false;
    };
    // Approximate days since Unix epoch (sufficient for YYYY-MM-DD VIP expiry comparison)
    let exp_days = (y - 1970) * 365 + (y - 1969) / 4 + (m - 1) * 30 + d;
    let now_days = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|dur| (dur.as_secs() / 86400) as i64)
        .unwrap_or(0);
    exp_days > now_days
}

// ============================================================================
// Template Library & Market
// ============================================================================

#[derive(Debug, Clone)]
struct LocalTemplate {
    id: String,
    name: String,
    cover_path: Option<String>,
}

const BUILTIN_PRESET_ID: &str = "minimal-gallery";
const BUILTIN_PRESET_JSON: &str = r##"{
  "ID": "minimal-gallery",
  "Name": "极简画廊白边（内置）",
  "Version": 4,
  "BorderThickness": { "Top": 4.5, "Bottom": 13.5, "Left": 4.5, "Right": 4.5 },
  "BackgroundColor": "#FAF9F6FF",
  "BorderSameWidth": { "Top": true, "Bottom": false, "Left": true, "Right": true, "AnyTrue": true },
  "ImageProperties": {
    "EnableShadow": true,
    "ShadowRange": 14,
    "ShadowColor": "#00000033",
    "EnableRadius": true,
    "CornerRadius": 10,
    "Show": true
  },
  "Lines": [],
  "Logos": [],
  "Containers": [
    {
      "Enabled": true,
      "ID": "left-meta",
      "Orientation": 1,
      "HorizontalAlignment": 0,
      "VerticalAlignment": 1,
      "ContainerAlignment": 3,
      "HeightPercent": 13.5,
      "WidthPercent": 48,
      "PNode": { "SEQ": 0, "PID": "0" },
      "Margin": { "Top": 0.0, "Bottom": 0.0, "Left": 0.0, "Right": 0.0 }
    },
    {
      "Enabled": true,
      "ID": "right-meta",
      "Orientation": 1,
      "HorizontalAlignment": 2,
      "VerticalAlignment": 1,
      "ContainerAlignment": 3,
      "HeightPercent": 13.5,
      "WidthPercent": 52,
      "PNode": { "SEQ": 1, "PID": "0" },
      "Margin": { "Top": 0.0, "Bottom": 0.0, "Left": 48.0, "Right": 0.0 }
    }
  ],
  "Texts": [
    {
      "Enabled": true,
      "PNode": { "SEQ": 0, "PID": "left-meta" },
      "FontSize": 28,
      "IsBold": true,
      "FontColor": "#18181BFF",
      "Margin": { "Top": 0.0, "Bottom": 0.0, "Left": 0.0, "Right": 0.0 },
      "Exifs": [
        { "Key": "Make", "ToUpper": true },
        { "Key": "Model" }
      ]
    },
    {
      "Enabled": true,
      "PNode": { "SEQ": 1, "PID": "left-meta" },
      "FontSize": 22,
      "IsBold": false,
      "FontColor": "#71717AFF",
      "Margin": { "Top": 5.0, "Bottom": 0.0, "Left": 0.0, "Right": 0.0 },
      "Exifs": [{ "Key": "LensModel" }]
    },
    {
      "Enabled": true,
      "PNode": { "SEQ": 0, "PID": "right-meta" },
      "FontSize": 26,
      "IsBold": true,
      "FontColor": "#27272AFF",
      "Margin": { "Top": 0.0, "Bottom": 0.0, "Left": 0.0, "Right": 0.0 },
      "Exifs": [
        { "Key": "FocalLength", "Suffix": "mm" },
        { "Key": "FNumber", "Prefix": "f/" },
        { "Key": "ShutterSpeedValue", "Suffix": "s" },
        { "Key": "ISOSpeedRatings", "Prefix": "ISO " }
      ]
    },
    {
      "Enabled": true,
      "PNode": { "SEQ": 1, "PID": "right-meta" },
      "FontSize": 21,
      "IsBold": false,
      "FontColor": "#71717AFF",
      "Margin": { "Top": 5.0, "Bottom": 0.0, "Left": 0.0, "Right": 0.0 },
      "Exifs": [{ "Key": "DateTimeOriginal", "DateTimeFormat": "yyyy-MM-dd HH:mm:ss" }]
    }
  ]
}"##;

fn ensure_default_preset() {
    let dir = format!("/data/templates/{BUILTIN_PRESET_ID}");
    let cfg = format!("{dir}/config.json");
    let needs_write = match fs::read_to_string(&cfg) {
        Ok(existing) => !existing.contains("\"Version\": 4"),
        Err(_) => true,
    };
    if needs_write {
        let _ = fs::create_dir_all(&dir);
        let _ = fs::write(&cfg, BUILTIN_PRESET_JSON);
    }
    let cover = format!("{dir}/cover.jpg");
    if !Path::new(&cover).is_file() {
        let _ = host::canvas_render(&json!({
            "width": 256,
            "height": 192,
            "backgroundColor": "#FFFAF9F6",
            "format": "jpg",
            "quality": 90,
            "output": cover,
            "layers": [
                {
                    "type": "gradient",
                    "x": 14, "y": 12, "width": 228, "height": 136,
                    "startColor": "#FF334155", "endColor": "#FF94A3B8",
                    "cornerRadius": 6
                },
                {
                    "type": "rect",
                    "x": 14, "y": 158, "width": 84, "height": 8,
                    "color": "#FF27272A", "cornerRadius": 3
                },
                {
                    "type": "rect",
                    "x": 14, "y": 170, "width": 54, "height": 6,
                    "color": "#FFA1A1AA", "cornerRadius": 2
                },
                {
                    "type": "rect",
                    "x": 168, "y": 160, "width": 74, "height": 7,
                    "color": "#FF52525B", "cornerRadius": 3
                }
            ]
        }));
    }
}

fn list_local_templates() -> Vec<LocalTemplate> {
    ensure_default_preset();
    let root = Path::new("/data/templates");
    let mut items = Vec::new();
    let Ok(entries) = fs::read_dir(root) else {
        return items;
    };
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
        let name = fs::read_to_string(&cfg_path)
            .ok()
            .and_then(|s| serde_json::from_str::<Value>(&s).ok())
            .and_then(|v| json_str(&v, &["Name", "name"]))
            .filter(|s| !s.trim().is_empty())
            .unwrap_or_else(|| id.clone());
        let cover = find_local_cover(&id).or_else(|| {
            if id != BUILTIN_PRESET_ID {
                ensure_cover_cached(&id)
            } else {
                None
            }
        });
        items.push(LocalTemplate {
            id: id.clone(),
            name,
            cover_path: cover,
        });
    }
    items.sort_by(|a, b| a.name.cmp(&b.name));
    items
}

fn find_local_cover(template_id: &str) -> Option<String> {
    for candidate in ["default.jpg", "default.jpeg", "default.png", "cover.jpg"] {
        let p = format!("/data/templates/{template_id}/{candidate}");
        if Path::new(&p).is_file() {
            return Some(p);
        }
    }
    let cached = format!("/data/covers/{template_id}.jpg");
    if Path::new(&cached).is_file() {
        return Some(cached);
    }
    None
}

fn ensure_cover_cached(template_id: &str) -> Option<String> {
    if let Some(existing) = find_local_cover(template_id) {
        return Some(existing);
    }
    let target = format!("/data/covers/{template_id}.jpg");
    let url = format!("{CDN_HOST}/{template_id}.jpg");
    if call_host("http.download", &json!({ "url": url, "output": target, "timeoutSeconds": 5 })).is_ok()
        && Path::new(&target).is_file()
    {
        return Some(target);
    }
    None
}

fn fetch_market_page(keyword: &str, cursor: i32) -> Result<(Vec<MarketCardItem>, i32, bool), String> {
    let url = format!(
        "{API_HOST}/api/v2/watermarks?category=recommended&keyword={}&cursor={}&pageSize={PAGE_SIZE}",
        url_encode(keyword.trim()),
        cursor.max(0)
    );
    let resp = host::http_request(&json!({ "url": url, "method": "GET", "timeoutSeconds": 15 }))?;
    let body = resp.get("body").and_then(|v| v.as_str()).unwrap_or("");
    let parsed: Value = serde_json::from_str(body).map_err(|_| "模板市场返回了无效数据。".to_string())?;
    if !parsed.get("success").and_then(|v| v.as_bool()).unwrap_or(false) {
        let msg = parsed
            .pointer("/message/content")
            .and_then(|v| v.as_str())
            .unwrap_or("获取模板市场失败。");
        return Err(msg.to_string());
    }
    let data = parsed.get("data").ok_or_else(|| "模板市场缺少 data 字段。".to_string())?;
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
    if let Some(arr) = data
        .get("items")
        .or_else(|| data.get("Items"))
        .and_then(|v| v.as_array())
    {
        for item in arr {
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
    Ok((out, next_cursor, has_more))
}

fn download_market_template(template_id: &str) -> Result<String, String> {
    let acct = load_cached_account().ok_or_else(|| "请先点击右上角「账号 / 会员」登录后再下载模板。".to_string())?;
    if !acct.is_vip && !acct.user_id.is_empty() {
        let auth_url = format!(
            "{API_HOST}/api/Watermark/DownloadTemplate?userId={}&watermarkId={}",
            url_encode(&acct.user_id),
            url_encode(template_id)
        );
        let auth_resp = host::http_request(&json!({ "url": auth_url, "method": "GET", "timeoutSeconds": 15 }))?;
        let auth_body = auth_resp.get("body").and_then(|v| v.as_str()).unwrap_or("");
        if let Ok(parsed) = serde_json::from_str::<Value>(auth_body) {
            if !parsed.get("success").and_then(|v| v.as_bool()).unwrap_or(false) {
                let reason = parsed
                    .pointer("/message/content")
                    .and_then(|v| v.as_str())
                    .unwrap_or("当前账号无法下载此模板，开通会员后可下载全部模板。");
                return Err(reason.to_string());
            }
        }
    }

    let zip_path = format!("/data/downloads/{template_id}.zip");
    let dest_dir = format!("/data/templates/{template_id}");
    let url = format!("{CDN_HOST}/{template_id}.zip");
    host::http_download(&url, &zip_path, None)?;
    host::zip_extract(&zip_path, &dest_dir)?;
    let _ = fs::remove_file(&zip_path);

    if !Path::new(&format!("{dest_dir}/config.json")).is_file() {
        // Handle zip that wraps files inside a single subfolder named after template_id.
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
        return Err("模板下载完成但缺少 config.json。".to_string());
    }
    let _ = ensure_cover_cached(template_id);
    Ok(format!("模板「{template_id}」已加入左侧已下载列表。"))
}

// ============================================================================
// Interactive Declarative Panel (prepare & ui_action)
// ============================================================================

fn prepare(inv: &PluginInvocation) -> Result<PluginPreparation, String> {
    validate_invocation(inv)?;

    // Headless / direct batch execution if templateId is explicitly provided in parameters.
    if let Some(ref params) = inv.parameters {
        if params.get("templateId").and_then(|v| v.as_str()).is_some() {
            return Ok(PluginPreparation::default());
        }
    }

    with_state(|st| {
        if !st.market_loaded {
            st.market_loaded = true;
            st.status = if inv.command_id == "market" {
                "在右侧搜索并下载模板，下载后点击左侧模板生成新照片。".to_string()
            } else {
                String::new()
            };
            if let Ok((items, next, more)) = fetch_market_page("", 0) {
                st.market_items = items;
                st.cursor = next;
                st.has_more = more;
            }
        }
    });

    Ok(PluginPreparation {
        panel: Some(build_panel(inv, None, None, None)),
        ..Default::default()
    })
}

fn handle_ui_action(req: &PluginPanelActionRequest) -> Result<PluginPanelSchema, String> {
    validate_invocation(&req.invocation)?;
    match req.action_id.as_str() {
        "open_account" => {
            let acct = load_cached_account();
            let subtitle = match acct {
                Some(ref a) if a.is_vip => format!("当前账号：{}（会员有效期至 {}）", a.display_name, a.expire_date),
                Some(ref a) => format!("当前账号：{}（普通用户）", a.display_name),
                None => "登录轻影账号后可同步会员权益并下载在线水印模板。".to_string(),
            };
            let form = PluginFormSchema {
                title: "轻影账号".to_string(),
                subtitle: Some(subtitle),
                submit_label: Some("登录".to_string()),
                cancel_label: Some("取消".to_string()),
                fields: vec![
                    PluginFormField {
                        id: "email".to_string(),
                        field_type: "text".to_string(),
                        label: "邮箱 / 用户名".to_string(),
                        placeholder: Some("输入轻影账号邮箱".to_string()),
                        required: true,
                        ..Default::default()
                    },
                    PluginFormField {
                        id: "password".to_string(),
                        field_type: "password".to_string(),
                        label: "密码".to_string(),
                        placeholder: Some("输入账号密码".to_string()),
                        required: true,
                        secret: true,
                        ..Default::default()
                    },
                ],
                ..Default::default()
            };
            Ok(build_panel(&req.invocation, None, Some(form), Some("submit_login".to_string())))
        }
        "submit_login" => {
            let vals = req.form_values.as_ref();
            let email = vals
                .and_then(|m| m.get("email"))
                .and_then(|v| v.as_str())
                .unwrap_or("");
            let password = vals
                .and_then(|m| m.get("password"))
                .and_then(|v| v.as_str())
                .unwrap_or("");
            let status_msg = match sign_in(email, password) {
                Ok(acct) => {
                    if acct.is_vip {
                        format!("登录成功：{}（会员已生效）。", acct.display_name)
                    } else {
                        format!("登录成功：{}。", acct.display_name)
                    }
                }
                Err(err) => err,
            };
            with_state(|st| st.status = status_msg);
            Ok(build_panel(&req.invocation, None, None, None))
        }
        "sign_out" => {
            clear_cached_account();
            with_state(|st| st.status = "已退出轻影账号。".to_string());
            Ok(build_panel(&req.invocation, None, None, None))
        }
        "search_market" => {
            let kw = req.search_query.clone().unwrap_or_default();
            let res = fetch_market_page(&kw, 0);
            with_state(|st| {
                st.keyword = kw;
                match res {
                    Ok((items, next, more)) => {
                        st.market_items = items;
                        st.cursor = next;
                        st.has_more = more;
                        st.status = format!("已加载 {} 个市场模板。", st.market_items.len());
                    }
                    Err(e) => st.status = e,
                }
            });
            Ok(build_panel(&req.invocation, None, None, None))
        }
        "load_more_market" => {
            let (kw, cur) = with_state(|st| (st.keyword.clone(), st.cursor));
            let res = fetch_market_page(&kw, cur);
            with_state(|st| match res {
                Ok((items, next, more)) => {
                    st.market_items.extend(items);
                    st.cursor = next;
                    st.has_more = more;
                    st.status = format!("已加载 {} 个市场模板。", st.market_items.len());
                }
                Err(e) => st.status = e,
            });
            Ok(build_panel(&req.invocation, None, None, None))
        }
        "download_template" => {
            let id = req
                .payload
                .as_ref()
                .and_then(|p| p.get("templateId"))
                .and_then(|v| v.as_str())
                .ok_or_else(|| "缺少 templateId".to_string())?;
            let msg = match download_market_template(id) {
                Ok(ok) => ok,
                Err(err) => err,
            };
            with_state(|st| st.status = msg);
            Ok(build_panel(&req.invocation, None, None, None))
        }
        "render_template" => {
            let id = req
                .payload
                .as_ref()
                .and_then(|p| p.get("templateId"))
                .and_then(|v| v.as_str())
                .ok_or_else(|| "缺少 templateId".to_string())?;
            let result = render_batch(&req.invocation, id)?;
            Ok(build_panel(&req.invocation, Some(result), None, None))
        }
        other => Err(format!("未知的面板操作：{other}")),
    }
}

fn build_panel(
    inv: &PluginInvocation,
    completed_result: Option<PluginResult>,
    form_modal: Option<PluginFormSchema>,
    form_submit_action: Option<String>,
) -> PluginPanelSchema {
    let local_templates = list_local_templates();
    let local_ids: std::collections::HashSet<String> = local_templates.iter().map(|t| t.id.clone()).collect();

    let left_cards: Vec<PluginPanelCard> = local_templates
        .into_iter()
        .map(|t| {
            let mut payload = BTreeMap::new();
            payload.insert("templateId".to_string(), Value::String(t.id.clone()));
            PluginPanelCard {
                id: t.id.clone(),
                title: t.name,
                subtitle: Some(format!("ID: {}", t.id)),
                badge: if t.id == BUILTIN_PRESET_ID {
                    Some("内置".to_string())
                } else {
                    None
                },
                image_path: t.cover_path,
                primary_action: Some(PluginUiAction {
                    id: "render_template".to_string(),
                    label: "立即生成".to_string(),
                    style: "primary".to_string(),
                    enabled: true,
                    payload: Some(payload),
                }),
                secondary_action: None,
            }
        })
        .collect();

    let (kw, market_items, has_more, status) = with_state(|st| {
        (
            st.keyword.clone(),
            st.market_items.clone(),
            st.has_more,
            st.status.clone(),
        )
    });

    let right_cards: Vec<PluginPanelCard> = market_items
        .into_iter()
        .map(|m| {
            let downloaded = local_ids.contains(&m.id);
            let mut payload = BTreeMap::new();
            payload.insert("templateId".to_string(), Value::String(m.id.clone()));
            PluginPanelCard {
                id: m.id.clone(),
                title: m.name,
                subtitle: Some(if m.desc.is_empty() {
                    format!("下载 {} 次", m.download_times)
                } else {
                    format!("{} · 下载 {} 次", m.desc, m.download_times)
                }),
                badge: if m.recommend {
                    Some("推荐".to_string())
                } else {
                    None
                },
                image_path: m.cover_path,
                primary_action: Some(PluginUiAction {
                    id: if downloaded {
                        "render_template".to_string()
                    } else {
                        "download_template".to_string()
                    },
                    label: if downloaded {
                        "立即使用".to_string()
                    } else {
                        "下载模板".to_string()
                    },
                    style: if downloaded {
                        "primary".to_string()
                    } else {
                        "secondary".to_string()
                    },
                    enabled: true,
                    payload: Some(payload),
                }),
                secondary_action: None,
            }
        })
        .collect();

    let acct = load_cached_account();
    let mut header_actions = vec![PluginUiAction {
        id: "open_account".to_string(),
        label: match &acct {
            Some(a) if a.is_vip => format!("{} · VIP", a.display_name),
            Some(a) => a.display_name.clone(),
            None => "账号 / 会员".to_string(),
        },
        style: "secondary".to_string(),
        enabled: true,
        payload: None,
    }];
    if acct.is_some() {
        header_actions.push(PluginUiAction {
            id: "sign_out".to_string(),
            label: "退出".to_string(),
            style: "ghost".to_string(),
            enabled: true,
            payload: None,
        });
    }

    let photo_count = inv.files.iter().filter(|f| !f.is_directory).count();
    PluginPanelSchema {
        title: "轻影水印".to_string(),
        subtitle: Some(format!("已选择 {photo_count} 张照片")),
        width: 920,
        height: 620,
        header_actions,
        left_pane: Some(PluginPanelPane {
            title: "已下载模板".to_string(),
            empty_text: Some("还没有下载模板，可在右侧市场下载后使用。".to_string()),
            items: left_cards,
            ..Default::default()
        }),
        right_pane: Some(PluginPanelPane {
            title: "轻影模板市场".to_string(),
            search_placeholder: Some("搜索模板，留空查看推荐".to_string()),
            search_query: Some(kw),
            search_action_id: Some("search_market".to_string()),
            empty_text: Some("未能加载在线模板，可直接使用左侧已下载或内置模板。".to_string()),
            items: right_cards,
            footer_action: if has_more {
                Some(PluginUiAction {
                    id: "load_more_market".to_string(),
                    label: "加载更多".to_string(),
                    style: "secondary".to_string(),
                    enabled: true,
                    payload: None,
                })
            } else {
                None
            },
        }),
        status_text: if status.is_empty() { None } else { Some(status) },
        footer_hint: None,
        completed: completed_result.is_some(),
        result: completed_result,
        form_modal,
        form_modal_submit_action_id: form_submit_action,
    }
}

// ============================================================================
// Headless Execute & Watermark Template Renderer -> Host Skia `canvas.render`
// ============================================================================

fn execute(inv: &PluginInvocation) -> Result<PluginResult, String> {
    validate_invocation(inv)?;
    let template_id = inv
        .parameters
        .as_ref()
        .and_then(|p| p.get("templateId"))
        .and_then(|v| v.as_str())
        .map(|s| s.to_string())
        .or_else(|| {
            host::storage_get("settings:defaultTemplateId")
                .ok()
                .flatten()
                .filter(|s| !s.trim().is_empty())
        })
        .unwrap_or_else(|| BUILTIN_PRESET_ID.to_string());
    render_batch(inv, &template_id)
}

fn render_batch(inv: &PluginInvocation, template_id: &str) -> Result<PluginResult, String> {
    ensure_default_preset();
    let tpl_dir = format!("/data/templates/{template_id}");
    let cfg_path = format!("{tpl_dir}/config.json");
    let raw_cfg = fs::read_to_string(&cfg_path)
        .map_err(|_| format!("找不到水印模板配置：{template_id}"))?;
    let cfg: Value = serde_json::from_str(&raw_cfg)
        .map_err(|e| format!("模板配置 JSON 无效：{e}"))?;
    let tpl_name = json_str(&cfg, &["Name", "name"]).unwrap_or_else(|| template_id.to_string());
    prepare_template_fonts(&cfg, &tpl_dir);

    let quality = host::storage_get("settings:exportQuality")
        .ok()
        .flatten()
        .and_then(|s| s.parse::<i32>().ok())
        .unwrap_or(95)
        .clamp(60, 100);

    let sources: Vec<&PluginFile> = inv.files.iter().filter(|f| !f.is_directory).collect();
    let batch = sources.len() > 1;
    let mut outputs = Vec::new();
    let mut warnings = Vec::new();

    for (index, file) in sources.iter().enumerate() {
        let name = display_file_name(file);
        report_progress(&PluginProgress {
            message: if batch {
                format!("正在生成 {}/{}：{name}", index + 1, sources.len())
            } else {
                format!("正在生成 {name}")
            },
            percent: Some((index as f64) * 100.0 / (sources.len() as f64)),
            show_in_task_panel: batch,
            task_title: if batch {
                Some(format!("轻影水印 · 生成 {} 张照片", sources.len()))
            } else {
                None
            },
        });

        let out_virtual = format!("/work/{index}/litograph-{index:02}.jpg");
        match render_single(&cfg, &tpl_dir, &file.path, &out_virtual, index, quality) {
            Ok(()) => {
                outputs.push(PluginOutput {
                    path: out_virtual,
                    suggested_name: suggested_output_name(&name, &tpl_name),
                    source_path: Some(file.path.clone()),
                    subdirectory: None,
                });
            }
            Err(err) => {
                log_error(&format!("生成失败 {name}: {err}"));
                warnings.push(format!("{name}：{err}"));
            }
        }
    }

    report_progress(&PluginProgress {
        message: if !outputs.is_empty() {
            format!("已生成 {} 张照片", outputs.len())
        } else {
            "未能生成任何照片".to_string()
        },
        percent: Some(100.0),
        show_in_task_panel: batch,
        task_title: if batch {
            Some(format!("轻影水印 · 生成 {} 张照片", sources.len()))
        } else {
            None
        },
    });

    Ok(PluginResult {
        outputs,
        warnings,
        ..Default::default()
    })
}

#[derive(Clone, Copy)]
enum ControlKind {
    Container,
    Text,
    Logo,
    Line,
}

struct ControlRef<'a> {
    kind: ControlKind,
    seq: i64,
    node: &'a Value,
}

#[derive(Clone, Copy, Default)]
struct MarginPct {
    left: f64,
    right: f64,
    top: f64,
    bottom: f64,
}

struct MeasuredChild {
    width: f64,
    height: f64,
    margin: MarginPct,
    payload: ChildPayload,
}

enum ChildPayload {
    Text {
        font_px: f64,
        letter_spacing: f64,
        default_color: String,
        default_bold: bool,
        default_italic: bool,
        default_font_path: Option<String>,
        default_font_family: Option<String>,
        spans: Vec<Value>,
        wrap_width: f64,
        enable_border: bool,
        border_color: String,
        border_width: f64,
        border_radius: f64,
        border_padding: f64,
        text_wrap: bool,
        fontxs: f64,
    },
    Logo {
        path: String,
        is_svg: bool,
        white_to_transparent: bool,
    },
    Line {
        orientation: i64,
        color: String,
    },
    Container {
        relative_layers: Vec<Value>,
    },
}

fn prepare_template_fonts(cfg: &Value, tpl_dir: &str) {
    let mut font_names: Vec<String> = Vec::new();
    let mut push_font = |v: Option<String>| {
        if let Some(f) = v {
            let trimmed = f.trim();
            if trimmed.contains('.') && !trimmed.contains('/') && !trimmed.contains('\\')
                && !font_names.iter().any(|x| x == trimmed)
            {
                font_names.push(trimmed.to_string());
            }
        }
    };

    if let Some(texts) = cfg.get("Texts").and_then(|v| v.as_array()) {
        for t in texts {
            push_font(json_str(t, &["FontFamily"]));
            if let Some(exifs) = t.get("Exifs").and_then(|v| v.as_array()) {
                for e in exifs {
                    for style_key in ["PrefixStyle", "ValueStyle", "SuffixStyle"] {
                        if let Some(st) = e.get(style_key) {
                            if bool_field(Some(st), "Enabled", false) {
                                push_font(json_str(st, &["FontFamily"]));
                            }
                        }
                    }
                }
            }
        }
    }

    if font_names.is_empty() {
        return;
    }
    let _ = fs::create_dir_all("/data/fonts");
    for fname in font_names {
        let in_tpl = format!("{tpl_dir}/{fname}");
        let in_fonts = format!("/data/fonts/{fname}");
        if Path::new(&in_tpl).is_file() {
            continue;
        }
        if let Ok(meta) = fs::metadata(&in_fonts) {
            if meta.len() > 1024 {
                continue;
            }
        }
        let url = format!("{CDN_HOST}/{}", url_encode(&fname));
        if host::http_download(&url, &in_fonts, None).is_ok() {
            if let Ok(meta) = fs::metadata(&in_fonts) {
                if meta.len() <= 1024 {
                    let _ = fs::remove_file(&in_fonts);
                }
            }
        }
    }
}

fn render_single(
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

    // 1. Exact WatermarkHelper.cs canvas sizing (lines 627-649)
    let xs = img_w / 1080.0;
    let wh_xs = img_w.min(img_h) / img_w.max(img_h);
    let singe_border_w = img_w / 100.0;
    let singe_border_h = img_h / 100.0;
    let mut sw = singe_border_w;
    let mut sh = singe_border_h;

    let bsw = cfg.get("BorderSameWidth");
    let bsw_top = bool_field(bsw, "Top", false);
    let bsw_bottom = bool_field(bsw, "Bottom", false);
    let bsw_left = bool_field(bsw, "Left", false);
    let bsw_right = bool_field(bsw, "Right", false);
    let bsw_any = bsw_top || bsw_bottom || bsw_left || bsw_right;

    if bool_field(Some(cfg), "EnableMarginXS", false) && !bsw_any {
        if sh > sw {
            sh *= wh_xs;
        } else {
            sw *= wh_xs;
        }
    }

    let bt = cfg.get("BorderThickness");
    let border_l = sw * num_field(bt, "Left", 0.0);
    let border_r = sw * num_field(bt, "Right", 0.0);
    let border_t = sh * num_field(bt, "Top", 0.0);
    let border_b = sh * num_field(bt, "Bottom", 0.0);

    let total_w = (img_w + border_l + border_r).floor().max(1.0);
    let total_h = (img_h + border_t + border_b).floor().max(1.0);

    let frame_props = cfg.get("FrameProperties");
    let frame_enabled = bool_field(frame_props, "Enabled", false)
        && parse_aspect_ratio(cfg, frame_props).is_some();
    let before_bk_transparent = frame_enabled && bool_field(frame_props, "BeforeBkTransparent", false);

    let bg_color = if before_bk_transparent {
        "#00000000".to_string()
    } else {
        parse_wm_color(json_str(cfg, &["BackgroundColor", "backgroundColor"]).as_deref().unwrap_or("#FFFFFF"))
    };

    let mut layers: Vec<Value> = Vec::new();
    let img_props = cfg.get("ImageProperties");

    // 2. Optional blurred background (WatermarkHelper.cs:672-675, 3432-3442)
    if !before_bk_transparent && bool_field(img_props, "EnableGaussianBlur", false) {
        let sigma = num_field(img_props, "GaussianDeep", 50.0) * xs;
        let over = 100.0 * xs;
        layers.push(json!({
            "type": "image",
            "path": source_virtual,
            "x": -over,
            "y": -over,
            "width": total_w + 2.0 * over,
            "height": total_h + 2.0 * over,
            "fit": "fill",
            "blurRadius": sigma
        }));
    }

    // 3. Main photo shadow + rounded/plain photo (WatermarkHelper.cs:678-690)
    if bool_field(img_props, "EnableShadow", false) {
        let blur = (num_field(img_props, "ShadowRange", 10.0) * xs).floor().max(1.0);
        let scol = parse_wm_color(
            img_props
                .and_then(|p| json_str(p, &["ShadowColor"]))
                .as_deref()
                .unwrap_or("#808080"),
        );
        let shadow_radius = num_field(img_props, "CornerRadius", 0.0);
        layers.push(json!({
            "type": "rect",
            "x": border_l,
            "y": border_t,
            "width": img_w,
            "height": img_h,
            "color": "#FFFFFFFF",
            "cornerRadius": shadow_radius,
            "shadow": { "dx": 0.0, "dy": 0.0, "blur": blur, "color": scol, "only": true }
        }));
    }

    if bool_field(img_props, "Show", true) {
        let radius = if bool_field(img_props, "EnableRadius", false) {
            (num_field(img_props, "CornerRadius", 0.0) * xs).floor().max(0.0)
        } else {
            0.0
        };
        layers.push(json!({
            "type": "image",
            "path": source_virtual,
            "x": border_l,
            "y": border_t,
            "width": img_w,
            "height": img_h,
            "fit": "fill",
            "cornerRadius": radius
        }));
    }

    // 4. Build control tree by PNode.PID & PNode.SEQ (matching Global.ReadConfig)
    let mut children_by_pid: BTreeMap<String, Vec<ControlRef<'_>>> = BTreeMap::new();
    let mut collect_controls = |array_key: &str, kind: ControlKind| {
        if let Some(arr) = cfg.get(array_key).and_then(|v| v.as_array()) {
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
    collect_controls("Containers", ControlKind::Container);
    collect_controls("Texts", ControlKind::Text);
    collect_controls("Logos", ControlKind::Logo);
    collect_controls("Lines", ControlKind::Line);

    for list in children_by_pid.values_mut() {
        list.sort_by_key(|item| item.seq);
    }

    // 5. Render root containers (PID == "0") using exact ContainerAlignment + Margin (WatermarkHelper.cs:726-796)
    if let Some(roots) = children_by_pid.get("0") {
        for root in roots {
            if !matches!(root.kind, ControlKind::Container) {
                continue;
            }
            let c = root.node;
            let (cw, ch, rel_layers) = layout_container(
                c,
                &children_by_pid,
                &exif_map,
                &make,
                tpl_dir,
                xs,
                img_w,
                img_h,
                1,
            );
            let m = read_margin(c);
            let cl = m.left * singe_border_w;
            let cr = m.right * singe_border_w;
            let ct = m.top * singe_border_h;
            let cb = m.bottom * singe_border_h;

            // ContainerAlignment: Left=0, Top=1, Right=2, Bottom=3
            let align = c
                .get("ContainerAlignment")
                .and_then(|v| v.as_i64())
                .unwrap_or(3);
            let (ox, oy) = match align {
                1 => (cl + border_l, ct),
                0 => (cl, ct + border_t),
                2 => {
                    let wp_w = num_field(Some(c), "WidthPercent", 0.0) * singe_border_w;
                    (total_w - cr - wp_w, ct + border_t)
                }
                _ => {
                    let hp_h = num_field(Some(c), "HeightPercent", 0.0) * singe_border_h;
                    (cl + border_l, total_h - hp_h - cb)
                }
            };

            // Optional container shadow (WatermarkHelper.cs:788-791)
            let cprops = c.get("ContainerProperties");
            if bool_field(cprops, "EnableShadow", false) {
                let blur = (num_field(cprops, "ShadowRange", 30.0) * xs).floor().max(1.0);
                let scol = parse_wm_color(
                    cprops
                        .and_then(|p| json_str(p, &["ShadowColor"]))
                        .as_deref()
                        .unwrap_or("#707070ff"),
                );
                layers.push(json!({
                    "type": "rect",
                    "x": ox,
                    "y": oy,
                    "width": cw,
                    "height": ch,
                    "color": "#FFFFFFFF",
                    "cornerRadius": num_field(cprops, "CornerRadius", 0.0),
                    "shadow": { "dx": 0.0, "dy": 0.0, "blur": blur, "color": scol, "only": true }
                }));
            }

            let root_clip = (ox, oy, cw, ch);
            for mut layer in rel_layers {
                translate_layer(&mut layer, ox, oy, Some(root_clip));
                layers.push(layer);
            }
        }
    }

    // 6. BorderSameWidth crop (WatermarkHelper.cs:800-837)
    let mut crop_json: Option<Value> = None;
    let mut final_w = total_w;
    let mut final_h = total_h;
    if bsw_any {
        let mut min_border = f64::MAX;
        if bsw_top { min_border = min_border.min(border_t); }
        if bsw_bottom { min_border = min_border.min(border_b); }
        if bsw_left { min_border = min_border.min(border_l); }
        if bsw_right { min_border = min_border.min(border_r); }
        if min_border.is_finite() {
            let mut new_w = total_w;
            let mut new_h = total_h;
            let mut crop_x = 0.0;
            let mut crop_y = 0.0;
            if bsw_top {
                new_h -= border_t - min_border;
                crop_y = (border_t - min_border).max(0.0);
            }
            if bsw_bottom {
                new_h -= border_b - min_border;
            }
            if bsw_left {
                new_w -= border_l - min_border;
                crop_x = (border_l - min_border).max(0.0);
            }
            if bsw_right {
                new_w -= border_r - min_border;
            }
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

    // 7. Render pass 1 (and optional FrameProperties pass 2 matching SetFrameRadio)
    if frame_enabled {
        let (ratio_w, ratio_h) = parse_aspect_ratio(cfg, frame_props).unwrap();
        let inner_path = format!("/work/{index}/inner-{index:02}.png");
        let mut pass1 = json!({
            "width": total_w as i32,
            "height": total_h as i32,
            "backgroundColor": bg_color,
            "format": "png",
            "quality": 100,
            "output": inner_path,
            "layers": layers
        });
        if let Some(crop) = crop_json {
            pass1["crop"] = crop;
        }
        host::canvas_render(&pass1)?;

        let img_aspect = final_w / final_h;
        let target_aspect = ratio_w / ratio_h;
        let padding_pct = num_field(frame_props, "BorderPadding", 0.0);
        let padding_xs = 1.0 + padding_pct / 100.0;
        let (ar_w, ar_h, start_x, start_y) = if img_aspect > target_aspect {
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

        let outer_bg = parse_wm_color(
            json_str(cfg, &["BackgroundColor", "backgroundColor"])
                .as_deref()
                .unwrap_or("#FFFFFFFF"),
        );
        let mut outer_layers = Vec::new();
        if bool_field(frame_props, "EnableGaussianBlur", false) {
            let sigma = num_field(frame_props, "GaussianDeep", 50.0) * xs;
            let over = 100.0 * xs;
            outer_layers.push(json!({
                "type": "image",
                "path": source_virtual,
                "x": -over,
                "y": -over,
                "width": ar_w + 2.0 * over,
                "height": ar_h + 2.0 * over,
                "fit": "fill",
                "blurRadius": sigma
            }));
        }
        if bool_field(frame_props, "EnableShadow", false) {
            let blur = (num_field(frame_props, "ShadowRange", 30.0) * xs).floor().max(1.0);
            let scol = parse_wm_color(
                frame_props
                    .and_then(|p| json_str(p, &["ShadowColor"]))
                    .as_deref()
                    .unwrap_or("#707070ff"),
            );
            outer_layers.push(json!({
                "type": "rect",
                "x": start_x,
                "y": start_y,
                "width": final_w,
                "height": final_h,
                "color": "#FFFFFFFF",
                "cornerRadius": num_field(frame_props, "CornerRadius", 0.0),
                "shadow": { "dx": 0.0, "dy": 0.0, "blur": blur, "color": scol, "only": true }
            }));
        }
        let frame_radius = if bool_field(frame_props, "EnableRadius", false) {
            (num_field(frame_props, "CornerRadius", 0.0) * xs).floor().max(0.0)
        } else {
            0.0
        };
        outer_layers.push(json!({
            "type": "image",
            "path": inner_path,
            "x": start_x,
            "y": start_y,
            "width": final_w,
            "height": final_h,
            "fit": "fill",
            "cornerRadius": frame_radius
        }));

        host::canvas_render(&json!({
            "width": ar_w as i32,
            "height": ar_h as i32,
            "backgroundColor": outer_bg,
            "format": "jpg",
            "quality": quality,
            "output": output_virtual,
            "layers": outer_layers
        }))?;
        let _ = fs::remove_file(&inner_path);
    } else {
        let mut req = json!({
            "width": total_w as i32,
            "height": total_h as i32,
            "backgroundColor": bg_color,
            "format": "jpg",
            "quality": quality,
            "output": output_virtual,
            "layers": layers
        });
        if let Some(crop) = crop_json {
            req["crop"] = crop;
        }
        host::canvas_render(&req)?;
    }

    Ok(())
}

#[allow(clippy::too_many_arguments)]
fn layout_container(
    container: &Value,
    children_by_pid: &BTreeMap<String, Vec<ControlRef<'_>>>,
    exif_map: &BTreeMap<String, String>,
    make: &str,
    tpl_dir: &str,
    xs: f64,
    owner_w: f64,
    owner_h: f64,
    level: usize,
) -> (f64, f64, Vec<Value>) {
    let cid = json_str(container, &["ID", "id"]).unwrap_or_default();
    let height_pct = num_field(Some(container), "HeightPercent", 0.0);
    let width_pct = num_field(Some(container), "WidthPercent", 0.0);

    let hc = (height_pct / 100.0 * owner_h).max(1.0);
    let mut wc = width_pct / 100.0 * owner_w;
    let auto_width = level >= 2 && (wc as i64) == 0;

    let mut fontxs = if auto_width { hc / 156.0 } else { 0.0 };
    if auto_width && fontxs == 0.0 {
        fontxs = xs;
    }

    let empty_children: Vec<ControlRef<'_>> = Vec::new();
    let controls = children_by_pid.get(&cid).unwrap_or(&empty_children);

    // Measure direct WMText children first when autoWidth is active (WatermarkHelper.cs:2249-2259)
    if auto_width {
        let mut max_text_w = 1.0_f64;
        for ctrl in controls {
            if matches!(ctrl.kind, ControlKind::Text) {
                let (tw, _th, _) = measure_text_node(ctrl.node, exif_map, tpl_dir, fontxs, 0.0);
                if tw > max_text_w {
                    max_text_w = tw;
                }
            }
        }
        wc = max_text_w + 25.0;
    }

    let wc_int = wc.floor().max(1.0);
    let hc_int = hc.floor().max(1.0);

    let mut rel_layers: Vec<Value> = Vec::new();

    // Container background color or background image (WatermarkHelper.cs:2277-2354)
    let cprops = container.get("ContainerProperties");
    let c_radius = if bool_field(cprops, "EnableRadius", false) {
        (num_field(cprops, "CornerRadius", 0.0) * xs).floor().max(0.0)
    } else {
        0.0
    };
    let bg_img = json_str(container, &["Path"]).filter(|s| !s.trim().is_empty());
    if let Some(raw_bg_path) = bg_img {
        let file_only = raw_bg_path.rsplit(['/', '\\']).next().unwrap_or(&raw_bg_path);
        let candidate = format!("{tpl_dir}/{file_only}");
        if Path::new(&candidate).is_file() {
            rel_layers.push(json!({
                "type": "image",
                "path": candidate,
                "x": 0.0,
                "y": 0.0,
                "width": wc_int,
                "height": hc_int,
                "fit": "cover",
                "cornerRadius": c_radius
            }));
        }
    } else if let Some(bg) = json_str(container, &["BackgroundColor"]) {
        if !bg.trim().is_empty() {
            let argb = parse_wm_color(&bg);
            if !argb.starts_with("#00") {
                rel_layers.push(json!({
                    "type": "rect",
                    "x": 0.0,
                    "y": 0.0,
                    "width": wc_int,
                    "height": hc_int,
                    "color": argb,
                    "cornerRadius": c_radius
                }));
            }
        }
    }

    // Pass 1: Measure every child control in SEQ order (WatermarkHelper.cs:2515-2603)
    let mut measured: Vec<MeasuredChild> = Vec::new();
    for ctrl in controls {
        let margin = read_margin(ctrl.node);
        match ctrl.kind {
            ControlKind::Logo => {
                if let Some((path, is_svg, white_to_transparent, lw, lh)) =
                    measure_logo_node(ctrl.node, tpl_dir, make, hc, wc)
                {
                    measured.push(MeasuredChild {
                        width: lw,
                        height: lh,
                        margin,
                        payload: ChildPayload::Logo {
                            path,
                            is_svg,
                            white_to_transparent,
                        },
                    });
                }
            }
            ControlKind::Text => {
                if fontxs == 0.0 {
                    fontxs = hc.min(wc) / 156.0;
                    if fontxs == 0.0 {
                        fontxs = xs;
                    }
                }
                let text_wrap = bool_field(Some(ctrl.node), "TextWrap", false);
                let wrap_width = if text_wrap { wc_int } else { 0.0 };
                let (tw, th, payload) =
                    measure_text_node(ctrl.node, exif_map, tpl_dir, fontxs, wrap_width);
                measured.push(MeasuredChild {
                    width: tw,
                    height: th,
                    margin,
                    payload,
                });
            }
            ControlKind::Line => {
                let orientation = ctrl
                    .node
                    .get("Orientation")
                    .and_then(|v| v.as_i64())
                    .unwrap_or(0);
                let thickness = num_field(Some(ctrl.node), "Thickness", 1.0);
                let pct = num_field(Some(ctrl.node), "Percent", 70.0);
                let (lw, lh) = if orientation == 0 {
                    (pct / 100.0 * wc, thickness * xs)
                } else {
                    (thickness * xs, pct / 100.0 * hc)
                };
                let color = parse_wm_color(
                    json_str(ctrl.node, &["Color"])
                        .as_deref()
                        .unwrap_or("#000000ff"),
                );
                measured.push(MeasuredChild {
                    width: lw,
                    height: lh,
                    margin,
                    payload: ChildPayload::Line { orientation, color },
                });
            }
            ControlKind::Container => {
                let (cw, ch, child_layers) = layout_container(
                    ctrl.node,
                    children_by_pid,
                    exif_map,
                    make,
                    tpl_dir,
                    xs,
                    wc_int,
                    hc_int,
                    level + 1,
                );
                measured.push(MeasuredChild {
                    width: cw,
                    height: ch,
                    margin,
                    payload: ChildPayload::Container {
                        relative_layers: child_layers,
                    },
                });
            }
        }
    }

    // Pass 2: Arrange children using exact WatermarkHelper.cs coordinates (lines 2650-2743)
    let orientation = container
        .get("Orientation")
        .and_then(|v| v.as_i64())
        .unwrap_or(1);
    let h_align = container
        .get("HorizontalAlignment")
        .and_then(|v| v.as_i64())
        .unwrap_or(0);
    let v_align = container
        .get("VerticalAlignment")
        .and_then(|v| v.as_i64())
        .unwrap_or(1);

    let mut occupy_x = 0.0_f64;
    let mut occupy_y = 0.0_f64;
    let mut has_init_x = false;
    let mut has_init_y = false;

    let total_horiz_center_w: f64 = measured
        .iter()
        .map(|c| c.width + (c.margin.left + c.margin.right) / 100.0 * height_pct)
        .sum();
    let min_dim = hc.min(wc);
    let total_vert_center_h: f64 = measured
        .iter()
        .map(|c| c.height + (c.margin.top - c.margin.bottom) / 100.0 * min_dim)
        .sum();

    for child in measured {
        let (stdx, stdy) = if orientation == 0 {
            // Horizontal layout
            let mut sy = match v_align {
                0 => 0.0,
                1 => (hc - child.height) / 2.0,
                _ => hc - child.height,
            };
            sy += (child.margin.top - child.margin.bottom) / 100.0 * hc;

            let sx = match h_align {
                0 => {
                    let x = occupy_x + wc * (child.margin.left - child.margin.right) / 100.0;
                    occupy_x = x + child.width;
                    x
                }
                1 => {
                    if !has_init_x && occupy_x == 0.0 {
                        occupy_x = (wc - total_horiz_center_w) / 2.0;
                        has_init_x = true;
                    }
                    let x = occupy_x + wc * (child.margin.left - child.margin.right) / 100.0;
                    occupy_x = x + child.width;
                    x
                }
                _ => {
                    if !has_init_x && occupy_x == 0.0 {
                        occupy_x = wc;
                        has_init_x = true;
                    }
                    let x = occupy_x - child.width - wc * (child.margin.right - child.margin.left) / 100.0;
                    occupy_x = x;
                    x
                }
            };
            (sx, sy)
        } else {
            // Vertical layout
            let mut sx = match h_align {
                0 => 0.0,
                1 => (wc - child.width) / 2.0,
                _ => wc - child.width,
            };
            sx += (child.margin.left - child.margin.right) / 100.0 * wc;

            let sy = match v_align {
                0 => {
                    let y = hc * (child.margin.top - child.margin.bottom) / 100.0;
                    occupy_y = child.height + y;
                    y
                }
                1 => {
                    if !has_init_y && occupy_y == 0.0 {
                        occupy_y = (hc - total_vert_center_h) / 2.0;
                        has_init_y = true;
                    }
                    occupy_y += child.margin.top / 100.0 * min_dim;
                    let y = occupy_y;
                    occupy_y = y + child.height - min_dim * child.margin.bottom / 100.0;
                    y
                }
                _ => {
                    if !has_init_y && occupy_y == 0.0 {
                        occupy_y = hc;
                        has_init_y = true;
                    }
                    let y = occupy_y - child.height - hc * (child.margin.bottom - child.margin.top) / 100.0;
                    occupy_y = y;
                    y
                }
            };
            (sx, sy)
        };

        match child.payload {
            ChildPayload::Logo {
                path,
                is_svg,
                white_to_transparent,
            } => {
                rel_layers.push(json!({
                    "type": if is_svg { "svg" } else { "image" },
                    "path": path,
                    "x": stdx,
                    "y": stdy,
                    "width": child.width.max(1.0),
                    "height": child.height.max(1.0),
                    "fit": "fill",
                    "whiteToTransparent": white_to_transparent
                }));
            }
            ChildPayload::Line { orientation, color } => {
                let stroke = child.width.min(child.height).max(1.0);
                let length = child.width.max(child.height);
                let (x2, y2) = if orientation == 0 {
                    (stdx + length, stdy)
                } else {
                    (stdx, stdy + length)
                };
                rel_layers.push(json!({
                    "type": "line",
                    "x1": stdx,
                    "y1": stdy,
                    "x2": x2,
                    "y2": y2,
                    "strokeWidth": stroke,
                    "color": color
                }));
            }
            ChildPayload::Text {
                font_px,
                letter_spacing,
                default_color,
                default_bold,
                default_italic,
                default_font_path,
                default_font_family,
                spans,
                wrap_width,
                enable_border,
                border_color,
                border_width,
                border_radius,
                border_padding,
                text_wrap,
                fontxs: t_fontxs,
            } => {
                if !spans.is_empty() {
                    if enable_border && child.width > 0.0 && child.height > 0.0 {
                        let per = if text_wrap { 0.1 } else { 0.5 };
                        let pad = child.width.min(child.height) * per + border_padding;
                        rel_layers.push(json!({
                            "type": "rect",
                            "x": stdx - pad,
                            "y": stdy - pad,
                            "width": child.width + 2.0 * pad,
                            "height": child.height + 2.0 * pad,
                            "strokeColor": border_color,
                            "strokeWidth": (border_width * t_fontxs).max(1.0),
                            "cornerRadius": border_radius
                        }));
                    }
                    let mut layer = json!({
                        "type": "text",
                        "x": stdx,
                        "y": stdy,
                        "fontSize": font_px,
                        "fontWeight": if default_bold { "bold" } else { "regular" },
                        "italic": default_italic,
                        "color": default_color,
                        "letterSpacing": letter_spacing,
                        "align": "left",
                        "spans": spans
                    });
                    if wrap_width > 0.0 {
                        layer["wrapWidth"] = json!((wrap_width - 2.0 * stdx).max(1.0));
                    }
                    if let Some(fp) = default_font_path {
                        layer["fontPath"] = Value::String(fp);
                    } else if let Some(fam) = default_font_family {
                        layer["fontFamily"] = Value::String(fam);
                    }
                    rel_layers.push(layer);
                }
            }
            ChildPayload::Container { relative_layers } => {
                let child_clip = (stdx, stdy, child.width, child.height);
                for mut layer in relative_layers {
                    translate_layer(&mut layer, stdx, stdy, Some(child_clip));
                    rel_layers.push(layer);
                }
            }
        }
    }

    (wc_int, hc_int, rel_layers)
}

fn measure_logo_node(
    logo: &Value,
    tpl_dir: &str,
    make: &str,
    hc: f64,
    wc: f64,
) -> Option<(String, bool, bool, f64, f64)> {
    let path = resolve_logo_path(logo, tpl_dir, make)?;
    let is_svg = path.to_ascii_lowercase().ends_with(".svg");
    let (mut lw, mut lh) = (100.0_f64, 100.0_f64);
    if !is_svg {
        if let Ok(info) = host::image_info(&path) {
            let iw = info.get("width").and_then(|v| v.as_f64()).unwrap_or(0.0);
            let ih = info.get("height").and_then(|v| v.as_f64()).unwrap_or(0.0);
            if iw > 0.0 && ih > 0.0 {
                lw = iw;
                lh = ih;
            }
        } else if let Ok(info) = host::exif_read(&path) {
            let iw = info.get("width").and_then(|v| v.as_f64()).unwrap_or(0.0);
            let ih = info.get("height").and_then(|v| v.as_f64()).unwrap_or(0.0);
            if iw > 0.0 && ih > 0.0 {
                lw = iw;
                lh = ih;
            }
        }
    }
    let min_dim = hc.min(wc);
    let pct = num_field(Some(logo), "Percent", 60.0);
    let hcp = min_dim * (pct / 100.0);
    let logo_xs = hcp / lw.min(lh).max(1.0);
    let out_w = lw * logo_xs;
    let out_h = lh * logo_xs;
    let white_to_transparent = bool_field(Some(logo), "White2Transparent", false);
    Some((path, is_svg, white_to_transparent, out_w, out_h))
}

fn resolve_logo_path(logo: &Value, tpl_dir: &str, make: &str) -> Option<String> {
    if bool_field(Some(logo), "AutoSetLogo", false) && !make.trim().is_empty() {
        let brand = make.trim().to_ascii_lowercase();
        let brand_in_logos = format!("/data/logos/{brand}.png");
        if Path::new(&brand_in_logos).is_file() {
            return Some(brand_in_logos);
        }
        let brand_in_tpl = format!("{tpl_dir}/{brand}.png");
        if Path::new(&brand_in_tpl).is_file() {
            return Some(brand_in_tpl);
        }
    }
    let raw_path = json_str(logo, &["Path", "path"])?;
    if raw_path.trim().is_empty() {
        return None;
    }
    let file_only = raw_path.rsplit(['/', '\\']).next().unwrap_or(&raw_path);
    let in_tpl = format!("{tpl_dir}/{file_only}");
    if Path::new(&in_tpl).is_file() {
        return Some(in_tpl);
    }
    let in_logos = format!("/data/logos/{file_only}");
    if Path::new(&in_logos).is_file() {
        return Some(in_logos);
    }
    None
}

fn resolve_font_spec(raw_family: Option<&str>, tpl_dir: &str) -> (Option<String>, Option<String>) {
    let Some(raw) = raw_family.map(str::trim).filter(|s| !s.is_empty()) else {
        return (None, None);
    };
    let in_tpl = format!("{tpl_dir}/{raw}");
    if Path::new(&in_tpl).is_file() {
        return (Some(in_tpl), None);
    }
    let in_fonts = format!("/data/fonts/{raw}");
    if Path::new(&in_fonts).is_file() {
        return (Some(in_fonts), None);
    }
    let lower = raw.to_ascii_lowercase();
    if lower.ends_with(".ttf") || lower.ends_with(".otf") {
        let stem_name = raw.rsplit_once('.').map(|(a, _)| a).unwrap_or(raw);
        return (None, Some(stem_name.to_string()));
    }
    (None, Some(raw.to_string()))
}

fn measure_text_node(
    text_node: &Value,
    exif_map: &BTreeMap<String, String>,
    tpl_dir: &str,
    fontxs: f64,
    wrap_width: f64,
) -> (f64, f64, ChildPayload) {
    let default_size_pt = num_field(Some(text_node), "FontSize", 24.0);
    let font_px = (default_size_pt * fontxs).floor().max(1.0);
    let letter_spacing = num_field(Some(text_node), "LetterSpacing", 0.0) * fontxs;
    let default_color = parse_wm_color(json_str(text_node, &["FontColor"]).as_deref().unwrap_or("#000000"));
    let default_bold = bool_field(Some(text_node), "IsBold", false);
    let default_italic = bool_field(Some(text_node), "IsItalic", false);
    let default_family_raw = json_str(text_node, &["FontFamily"]);
    let (default_font_path, default_font_family) =
        resolve_font_spec(default_family_raw.as_deref(), tpl_dir);

    let mut resolved_entries: Vec<(&Value, String)> = Vec::new();
    if let Some(exifs) = text_node.get("Exifs").and_then(|v| v.as_array()) {
        for item in exifs {
            let key = json_str(item, &["Key", "key"]).unwrap_or_default();
            let val = if key.trim().is_empty() {
                json_str(item, &["Value", "value"]).unwrap_or_default()
            } else if let Some(found) = exif_map.get(key.trim()) {
                format_exif_value(item, found)
            } else if let Some(fb) = json_str(item, &["EmptyValueFallback"]).filter(|s| !s.is_empty()) {
                format_exif_value(item, &fb)
            } else {
                String::new()
            };

            if !key.trim().is_empty() && val.trim().is_empty() {
                continue;
            }
            resolved_entries.push((item, val));
        }
    }

    let mut spans: Vec<Value> = Vec::new();
    let make_span = |txt: &str, style_opt: Option<&Value>| -> Option<Value> {
        if txt.is_empty() {
            return None;
        }
        let mut s = json!({ "text": txt });
        if let Some(st) = style_opt {
            if bool_field(Some(st), "Enabled", false) {
                if let Some(c) = json_str(st, &["FontColor"]).filter(|x| !x.trim().is_empty()) {
                    s["color"] = Value::String(parse_wm_color(&c));
                }
                let b = bool_field(Some(st), "IsBold", default_bold);
                let it = bool_field(Some(st), "IsItalic", default_italic);
                s["fontWeight"] = Value::String(if b { "bold" } else { "regular" }.to_string());
                s["italic"] = Value::Bool(it);
                if let Some(fam_raw) = json_str(st, &["FontFamily"]).filter(|x| !x.trim().is_empty()) {
                    let (fp, fam) = resolve_font_spec(Some(&fam_raw), tpl_dir);
                    if let Some(p) = fp {
                        s["fontPath"] = Value::String(p);
                    } else if let Some(f) = fam {
                        s["fontFamily"] = Value::String(f);
                    }
                }
            }
        }
        Some(s)
    };

    for (idx, (item, val)) in resolved_entries.iter().enumerate() {
        let prefix = json_str(item, &["Prefix"]).unwrap_or_default();
        let suffix = json_str(item, &["Suffix"]).unwrap_or_default();
        if let Some(sp) = make_span(&prefix, item.get("PrefixStyle")) {
            spans.push(sp);
        }
        if let Some(sp) = make_span(val, item.get("ValueStyle")) {
            spans.push(sp);
        }
        if let Some(sp) = make_span(&suffix, item.get("SuffixStyle")) {
            spans.push(sp);
        }
        if idx + 1 < resolved_entries.len() {
            let sep = json_str(item, &["SeparatorAfter"]).unwrap_or_else(|| " ".to_string());
            if let Some(sp) = make_span(&sep, item.get("ValueStyle")) {
                spans.push(sp);
            }
        }
    }

    let (w, h) = if spans.is_empty() {
        (0.0, 0.0)
    } else {
        let mut measure_req = json!({
            "fontSize": font_px,
            "fontWeight": if default_bold { "bold" } else { "regular" },
            "italic": default_italic,
            "color": default_color,
            "letterSpacing": letter_spacing,
            "spans": spans
        });
        if wrap_width > 0.0 {
            measure_req["wrapWidth"] = json!(wrap_width);
        }
        if let Some(ref fp) = default_font_path {
            measure_req["fontPath"] = Value::String(fp.clone());
        } else if let Some(ref fam) = default_font_family {
            measure_req["fontFamily"] = Value::String(fam.clone());
        }
        match host::canvas_measure_text(&measure_req) {
            Ok(res) => (
                res.get("width").and_then(|v| v.as_f64()).unwrap_or(0.0),
                res.get("height").and_then(|v| v.as_f64()).unwrap_or(font_px),
            ),
            Err(_) => (0.0, font_px),
        }
    };

    let payload = ChildPayload::Text {
        font_px,
        letter_spacing,
        default_color,
        default_bold,
        default_italic,
        default_font_path,
        default_font_family,
        spans,
        wrap_width,
        enable_border: bool_field(Some(text_node), "EnableBorder", false),
        border_color: parse_wm_color(
            json_str(text_node, &["BorderColor"])
                .as_deref()
                .unwrap_or("#e3e3e3"),
        ),
        border_width: num_field(Some(text_node), "BorderWidth", 2.0),
        border_radius: num_field(Some(text_node), "BorderRadius", 5.0),
        border_padding: num_field(Some(text_node), "BorderPadding", 0.0),
        text_wrap: bool_field(Some(text_node), "TextWrap", false),
        fontxs,
    };

    (w, h, payload)
}

fn translate_layer(layer: &mut Value, dx: f64, dy: f64, parent_clip: Option<(f64, f64, f64, f64)>) {
    let Some(obj) = layer.as_object_mut() else {
        return;
    };
    let kind = obj.get("type").and_then(|v| v.as_str()).unwrap_or("");
    if kind == "line" {
        if let Some(x1) = obj.get("x1").and_then(|v| v.as_f64()) {
            obj.insert("x1".to_string(), json!(x1 + dx));
        }
        if let Some(y1) = obj.get("y1").and_then(|v| v.as_f64()) {
            obj.insert("y1".to_string(), json!(y1 + dy));
        }
        if let Some(x2) = obj.get("x2").and_then(|v| v.as_f64()) {
            obj.insert("x2".to_string(), json!(x2 + dx));
        }
        if let Some(y2) = obj.get("y2").and_then(|v| v.as_f64()) {
            obj.insert("y2".to_string(), json!(y2 + dy));
        }
    } else {
        if let Some(x) = obj.get("x").and_then(|v| v.as_f64()) {
            obj.insert("x".to_string(), json!(x + dx));
        }
        if let Some(y) = obj.get("y").and_then(|v| v.as_f64()) {
            obj.insert("y".to_string(), json!(y + dy));
        }
    }

    let existing_clip = obj.get("clipRect").and_then(|c| {
        Some((
            c.get("x")?.as_f64()? + dx,
            c.get("y")?.as_f64()? + dy,
            c.get("width")?.as_f64()?,
            c.get("height")?.as_f64()?,
        ))
    });
    let merged = match (existing_clip, parent_clip) {
        (Some(a), Some(b)) => {
            let x1 = a.0.max(b.0);
            let y1 = a.1.max(b.1);
            let x2 = (a.0 + a.2).min(b.0 + b.2);
            let y2 = (a.1 + a.3).min(b.1 + b.3);
            Some((x1, y1, (x2 - x1).max(0.0), (y2 - y1).max(0.0)))
        }
        (Some(a), None) => Some(a),
        (None, Some(b)) => Some(b),
        (None, None) => None,
    };
    if let Some((cx, cy, cw, ch)) = merged {
        obj.insert(
            "clipRect".to_string(),
            json!({ "x": cx, "y": cy, "width": cw, "height": ch }),
        );
    }
}

fn read_margin(node: &Value) -> MarginPct {
    let m = node.get("Margin");
    MarginPct {
        left: num_field(m, "Left", 0.0),
        right: num_field(m, "Right", 0.0),
        top: num_field(m, "Top", 0.0),
        bottom: num_field(m, "Bottom", 0.0),
    }
}

fn parse_aspect_ratio(cfg: &Value, frame_props: Option<&Value>) -> Option<(f64, f64)> {
    if let Some(ar) = frame_props.and_then(|fp| fp.get("AspectRatio")) {
        let w = num_field(Some(ar), "Width", 0.0);
        let h = num_field(Some(ar), "Height", 0.0);
        if w > 0.0 && h > 0.0 {
            return Some((w, h));
        }
    }
    let ratio_str = json_str(cfg, &["LengthWidthRatio"])?;
    let (a, b) = ratio_str.split_once(':')?;
    let w: f64 = a.trim().parse().ok()?;
    let h: f64 = b.trim().parse().ok()?;
    if w > 0.0 && h > 0.0 {
        Some((w, h))
    } else {
        None
    }
}

fn build_exif_map(raw: &Value) -> BTreeMap<String, String> {
    let mut map = BTreeMap::new();
    let put = |m: &mut BTreeMap<String, String>, k: &str, v: Option<String>| {
        if let Some(s) = v {
            let trimmed = s.trim();
            if !trimmed.is_empty() {
                m.insert(k.to_string(), trimmed.to_string());
            }
        }
    };

    put(&mut map, "Make", json_str(raw, &["make"]));
    put(&mut map, "Model", json_str(raw, &["model"]));
    put(&mut map, "LensMake", json_str(raw, &["lensMake"]));
    put(&mut map, "LensModel", json_str(raw, &["lensModel"]));
    put(&mut map, "Software", json_str(raw, &["software"]));
    put(&mut map, "Artist", json_str(raw, &["artist"]));
    put(&mut map, "Copyright", json_str(raw, &["copyright"]));
    put(&mut map, "ImageDescription", json_str(raw, &["imageDescription"]));
    put(&mut map, "ExposureBiasValue", json_str(raw, &["exposureBiasValue"]));

    if let Some(fl) = json_str(raw, &["focalLength"]) {
        let clean = fl.replace("mm", "").replace("MM", "").trim().to_string();
        put(&mut map, "FocalLength", Some(clean));
    }
    if let Some(fl35) = json_str(raw, &["focalLength35mm"]) {
        let clean = fl35.replace("mm", "").replace("MM", "").trim().to_string();
        put(&mut map, "FocalLengthIn35mmFilm", Some(clean.clone()));
        put(&mut map, "FocalLength35", Some(clean.clone()));
        if !map.contains_key("FocalLength") {
            put(&mut map, "FocalLength", Some(clean));
        }
    }
    if let Some(fn_val) = json_str(raw, &["fNumber"]) {
        let clean = fn_val
            .trim_start_matches("f/")
            .trim_start_matches("F/")
            .trim()
            .to_string();
        put(&mut map, "FNumber", Some(clean));
    }
    if let Some(et) = json_str(raw, &["exposureTime"]) {
        let clean = et.replace("sec", "").trim_end_matches('s').trim().to_string();
        put(&mut map, "ExposureTime", Some(clean));
    }
    if let Some(ss) = json_str(raw, &["shutterSpeedValue"]).or_else(|| json_str(raw, &["exposureTime"])) {
        let clean = ss.replace("sec", "").trim_end_matches('s').trim().to_string();
        put(&mut map, "ShutterSpeedValue", Some(clean));
    }
    if let Some(iso) = json_str(raw, &["iso"]) {
        put(&mut map, "ISOSpeedRatings", Some(iso.clone()));
        put(&mut map, "ISO", Some(iso));
    }
    if let Some(dt_orig) = json_str(raw, &["dateTimeOriginal"]).or_else(|| json_str(raw, &["dateTime"])) {
        let norm = normalize_exif_datetime(&dt_orig);
        put(&mut map, "DateTimeOriginal", Some(norm.clone()));
        put(&mut map, "DateTimeDigitized", Some(norm.clone()));
        if !map.contains_key("DateTime") {
            put(&mut map, "DateTime", Some(norm));
        }
    }
    if let Some(dt) = json_str(raw, &["dateTime"]) {
        put(&mut map, "DateTime", Some(normalize_exif_datetime(&dt)));
    }
    map
}

fn normalize_exif_datetime(raw: &str) -> String {
    let trimmed = raw.trim();
    if trimmed.len() >= 10 && &trimmed[4..5] == ":" && &trimmed[7..8] == ":" {
        let mut out = trimmed.to_string();
        out.replace_range(4..5, "-");
        out.replace_range(7..8, "-");
        return out;
    }
    trimmed.to_string()
}

fn format_exif_value(item: &Value, raw_val: &str) -> String {
    let mut val = raw_val.to_string();
    if let Some(fmt) = json_str(item, &["DateTimeFormat"]).filter(|s| !s.trim().is_empty()) {
        if let Some(formatted) = try_format_datetime(&val, &fmt) {
            val = formatted;
        }
    }
    if let Some(rm) = json_str(item, &["RemoveString"]) {
        if !rm.is_empty() {
            for part in rm.split([';', '；']) {
                if !part.is_empty() {
                    val = val.replace(part, "");
                }
            }
        }
    }
    if bool_field(Some(item), "ToLower", false) {
        val = val.to_lowercase();
    }
    if bool_field(Some(item), "ToUpper", false) {
        val = val.to_uppercase();
    }
    val
}

fn try_format_datetime(val: &str, fmt: &str) -> Option<String> {
    // Expect normalized "YYYY-MM-DD HH:MM:SS" (or "YYYY-MM-DD")
    let bytes = val.as_bytes();
    if bytes.len() < 10 || bytes[4] != b'-' || bytes[7] != b'-' {
        return None;
    }
    let yyyy = &val[0..4];
    let mm = &val[5..7];
    let dd = &val[8..10];
    if !yyyy.chars().all(|c| c.is_ascii_digit())
        || !mm.chars().all(|c| c.is_ascii_digit())
        || !dd.chars().all(|c| c.is_ascii_digit())
    {
        return None;
    }
    let (hh, mi, ss) = if bytes.len() >= 19 && bytes[13] == b':' && bytes[16] == b':' {
        (&val[11..13], &val[14..16], &val[17..19])
    } else {
        ("00", "00", "00")
    };
    let yy = &yyyy[2..4];
    let out = fmt
        .replace("yyyy", yyyy)
        .replace("yy", yy)
        .replace("MM", mm)
        .replace("dd", dd)
        .replace("HH", hh)
        .replace("mm", mi)
        .replace("ss", ss);
    Some(out)
}

fn suggested_output_name(source_name: &str, template_name: &str) -> String {
    let s = sanitize_name(&stem(source_name));
    let t = sanitize_name(template_name);
    format!("{s}_{t}.jpg")
}

fn sanitize_name(raw: &str) -> String {
    let cleaned: String = raw
        .chars()
        .map(|ch| {
            if ch.is_control() || matches!(ch, '/' | '\\' | ':' | '*' | '?' | '"' | '<' | '>' | '|') {
                '_'
            } else {
                ch
            }
        })
        .collect();
    let trimmed = cleaned.trim().trim_matches('.');
    if trimmed.is_empty() {
        "照片".to_string()
    } else {
        trimmed.to_string()
    }
}

fn parse_wm_color(hex: &str) -> String {
    let s = hex.trim().trim_start_matches('#');
    if s.len() == 3 {
        let mut iter = s.chars();
        let r = iter.next().unwrap();
        let g = iter.next().unwrap();
        let b = iter.next().unwrap();
        format!("#FF{r}{r}{g}{g}{b}{b}")
    } else if s.len() == 6 {
        format!("#FF{s}")
    } else if s.len() == 8 {
        // Watermark stores #RRGGBBAA; Skia canvas.render expects #AARRGGBB.
        format!("#{}{}", &s[6..8], &s[0..6])
    } else {
        "#FFFFFFFF".to_string()
    }
}

fn num_field(obj: Option<&Value>, key: &str, fallback: f64) -> f64 {
    obj.and_then(|o| o.get(key))
        .and_then(|v| v.as_f64())
        .unwrap_or(fallback)
}

fn bool_field(obj: Option<&Value>, key: &str, fallback: bool) -> bool {
    obj.and_then(|o| o.get(key))
        .and_then(|v| v.as_bool())
        .unwrap_or(fallback)
}

fn json_str(obj: &Value, keys: &[&str]) -> Option<String> {
    for k in keys {
        if let Some(s) = obj.get(*k).and_then(|v| v.as_str()) {
            return Some(s.to_string());
        }
    }
    None
}

fn url_encode(input: &str) -> String {
    let mut out = String::new();
    for b in input.bytes() {
        if b.is_ascii_alphanumeric() || matches!(b, b'-' | b'_' | b'.' | b'~') {
            out.push(b as char);
        } else {
            out.push_str(&format!("%{b:02X}"));
        }
    }
    out
}
