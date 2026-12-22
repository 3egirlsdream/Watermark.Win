use crate::*;
use serde_json::{json, Value};
use std::collections::BTreeMap;

/// Converts Watermark hex (`#RGB` / `#RRGGBB` / `#RRGGBBAA`) into `(css_rgb_hex, alpha_0_to_1)` for SVG.
pub(crate) fn svg_color_alpha(wm_color: &str) -> (String, f64) {
    let argb = parse_wm_color(wm_color);
    let s = argb.trim_start_matches('#');
    if s.len() == 8 {
        let a = u8::from_str_radix(&s[0..2], 16).unwrap_or(255) as f64 / 255.0;
        (format!("#{}", &s[2..8]), a)
    } else {
        ("#000000".to_string(), 1.0)
    }
}

fn xml_escape(raw: &str) -> String {
    raw.replace('&', "&amp;")
        .replace('<', "&lt;")
        .replace('>', "&gt;")
        .replace('"', "&quot;")
        .replace('\'', "&apos;")
}

fn wrap_svg(w: f64, h: f64, body: &str) -> String {
    let rw = w.max(1.0);
    let rh = h.max(1.0);
    format!(
        r#"<svg xmlns="http://www.w3.org/2000/svg" width="{rw:.2}" height="{rh:.2}" viewBox="0 0 {rw:.2} {rh:.2}"><rect x="0" y="0" width="{rw:.2}" height="{rh:.2}" fill="none"/>{body}</svg>"#
    )
}

fn line_cap_attr(cap: i64) -> &'static str {
    match cap {
        1 => "round",
        2 => "square",
        _ => "butt",
    }
}

fn dash_array_attr(style: i64, stroke_w: f64, dash_len: f64, gap_len: f64) -> Option<String> {
    let sw = stroke_w.max(0.5);
    let d = (dash_len.max(0.2) * sw).max(0.5);
    let g = (gap_len.max(0.2) * sw).max(0.5);
    match style {
        1 => Some(format!("{d:.2},{g:.2}")),
        2 => Some(format!("{sw:.2},{:.2}", (gap_len.max(0.8) * sw).max(1.0))),
        3 => Some(format!("{d:.2},{g:.2},{sw:.2},{g:.2}")),
        _ => None,
    }
}

pub(crate) fn svg_layer(x: f64, y: f64, w: f64, h: f64, svg_text: String, opacity: f64) -> Value {
    json!({
        "type": "svg",
        "svgText": svg_text,
        "x": x,
        "y": y,
        "width": w.max(1.0),
        "height": h.max(1.0),
        "opacity": opacity.clamp(0.0, 1.0)
    })
}

/// Renders a dashed / dotted / dash-dot / double rounded rectangle border using inline SVG.
#[allow(clippy::too_many_arguments)]
pub(crate) fn svg_border_rect(
    w: f64,
    h: f64,
    radius: f64,
    stroke_w: f64,
    color_wm: &str,
    style: i64,
    dash_len: f64,
    gap_len: f64,
    double_line: bool,
    line_cap: i64,
) -> String {
    let (hex, alpha) = svg_color_alpha(color_wm);
    let sw = stroke_w.max(0.5);
    let inset = sw / 2.0;
    let rw = (w - sw).max(0.5);
    let rh = (h - sw).max(0.5);
    let r = radius.max(0.0).min(rw / 2.0).min(rh / 2.0);
    let cap = line_cap_attr(line_cap);
    let dash = dash_array_attr(style, sw, dash_len, gap_len)
        .map(|d| format!(r#" stroke-dasharray="{d}""#))
        .unwrap_or_default();
    let mut body = format!(
        r#"<rect x="{inset:.2}" y="{inset:.2}" width="{rw:.2}" height="{rh:.2}" rx="{r:.2}" ry="{r:.2}" fill="none" stroke="{hex}" stroke-opacity="{alpha:.3}" stroke-width="{sw:.2}" stroke-linecap="{cap}"{dash}/>"#
    );
    if double_line {
        let gap = (sw * 1.4).max(1.5);
        let i2 = inset + gap + sw;
        let rw2 = (w - i2 * 2.0).max(0.5);
        let rh2 = (h - i2 * 2.0).max(0.5);
        if rw2 > 1.0 && rh2 > 1.0 {
            let r2 = (r - gap - sw).max(0.0);
            body.push_str(&format!(
                r#"<rect x="{i2:.2}" y="{i2:.2}" width="{rw2:.2}" height="{rh2:.2}" rx="{r2:.2}" ry="{r2:.2}" fill="none" stroke="{hex}" stroke-opacity="{alpha:.3}" stroke-width="{sw:.2}" stroke-linecap="{cap}"{dash}/>"#
            ));
        }
    }
    wrap_svg(w, h, &body)
}

/// Renders an arbitrary-angle linear or radial multi-stop `WMGradientFill` using inline SVG.
pub(crate) fn svg_gradient_rect(w: f64, h: f64, radius: f64, grad: &Value) -> Option<String> {
    let stops = grad.get("Stops").and_then(|v| v.as_array())?;
    if stops.is_empty() {
        return None;
    }
    let grad_type = enum_i64(grad.get("Type"), 0, |s| match s {
        "radial" => 1,
        _ => 0,
    });
    let mut stop_xml = String::new();
    for st in stops {
        let off = num_field(Some(st), "Offset", 0.0).clamp(0.0, 1.0) * 100.0;
        let col_raw = json_str(st, &["Color", "color"]).unwrap_or_else(|| "#000000FF".to_string());
        let (hex, alpha) = svg_color_alpha(&col_raw);
        stop_xml.push_str(&format!(
            r#"<stop offset="{off:.2}%" stop-color="{hex}" stop-opacity="{alpha:.3}"/>"#
        ));
    }
    let def = if grad_type == 1 {
        format!(r#"<radialGradient id="g" cx="50%" cy="50%" r="70%">{stop_xml}</radialGradient>"#)
    } else {
        // 0 = left-to-right, 90 = top-to-bottom (matching WMGradientFill doc).
        let angle_rad = num_field(Some(grad), "Angle", 90.0).to_radians();
        let dx = angle_rad.cos();
        let dy = angle_rad.sin();
        let x1 = 50.0 - dx * 50.0;
        let y1 = 50.0 - dy * 50.0;
        let x2 = 50.0 + dx * 50.0;
        let y2 = 50.0 + dy * 50.0;
        format!(
            r#"<linearGradient id="g" x1="{x1:.1}%" y1="{y1:.1}%" x2="{x2:.1}%" y2="{y2:.1}%">{stop_xml}</linearGradient>"#
        )
    };
    let r = radius.max(0.0).min(w / 2.0).min(h / 2.0);
    let body = format!(
        r#"<defs>{def}</defs><rect x="0" y="0" width="{w:.2}" height="{h:.2}" rx="{r:.2}" ry="{r:.2}" fill="url(#g)"/>"#
    );
    Some(wrap_svg(w, h, &body))
}

/// Renders V2 `WMLine` (Solid / Dashed / Dotted / DashDot / Wavy / Double / ArcCurvature / Arrows / FadeEnds).
pub(crate) fn svg_line(
    box_w: f64,
    box_h: f64,
    line: &Value,
    xs: f64,
    short_unit: f64,
) -> String {
    let orientation = enum_i64(line.get("Orientation"), 0, |s| match s {
        "vertical" => 1,
        _ => 0,
    });
    let thickness = (num_field(Some(line), "Thickness", 1.0) * xs).max(1.0);
    let color_raw = json_str(line, &["Color", "color"]).unwrap_or_else(|| "#000000FF".to_string());
    let (hex, alpha) = svg_color_alpha(&color_raw);
    let dash_style = enum_i64(line.get("DashStyle"), 0, |s| match s {
        "dashed" => 1,
        "dotted" => 2,
        "dashdot" => 3,
        "wavy" => 4,
        "double" => 5,
        _ => 0,
    });
    let dash_len = num_field(Some(line), "DashLength", 2.0);
    let gap_len = num_field(Some(line), "GapLength", 1.0);
    let cap = line_cap_attr(enum_i64(line.get("LineCap"), 0, |s| match s {
        "round" => 1,
        "square" => 2,
        _ => 0,
    }));
    let start_arrow = enum_i64(line.get("StartArrow"), 0, |s| match s {
        "openarrow" => 1,
        "filledarrow" => 2,
        "dot" => 3,
        "diamond" => 4,
        _ => 0,
    });
    let end_arrow = enum_i64(line.get("EndArrow"), 0, |s| match s {
        "openarrow" => 1,
        "filledarrow" => 2,
        "dot" => 3,
        "diamond" => 4,
        _ => 0,
    });
    let wave_amp = num_field(Some(line), "WaveAmplitude", 0.35) * short_unit;
    let wave_freq = num_field(Some(line), "WaveFrequency", 1.2).max(0.2);
    let double_gap = num_field(Some(line), "DoubleLineGap", 0.35) * short_unit;
    let arc_curv = num_field(Some(line), "ArcCurvature", 0.0).clamp(-1.0, 1.0);
    let fade_ends = bool_field(Some(line), "FadeEnds", false);

    let horizontal = orientation == 0;
    let (x1, y1, x2, y2) = if horizontal {
        (thickness, box_h / 2.0, (box_w - thickness).max(thickness), box_h / 2.0)
    } else {
        (box_w / 2.0, thickness, box_w / 2.0, (box_h - thickness).max(thickness))
    };
    let line_len = ((x2 - x1).powi(2) + (y2 - y1).powi(2)).sqrt().max(1.0);
    let (nx, ny) = if horizontal { (0.0, 1.0) } else { (1.0, 0.0) };

    let mut defs = String::new();
    let stroke_ref = if fade_ends {
        let (gx1, gy1, gx2, gy2) = if horizontal {
            ("0%", "50%", "100%", "50%")
        } else {
            ("50%", "0%", "50%", "100%")
        };
        defs.push_str(&format!(
            r#"<defs><linearGradient id="fade" x1="{gx1}" y1="{gy1}" x2="{gx2}" y2="{gy2}"><stop offset="0%" stop-color="{hex}" stop-opacity="0"/><stop offset="18%" stop-color="{hex}" stop-opacity="{alpha:.3}"/><stop offset="82%" stop-color="{hex}" stop-opacity="{alpha:.3}"/><stop offset="100%" stop-color="{hex}" stop-opacity="0"/></linearGradient></defs>"#
        ));
        "url(#fade)".to_string()
    } else {
        hex.clone()
    };
    let stroke_op = if fade_ends {
        String::new()
    } else {
        format!(r#" stroke-opacity="{alpha:.3}""#)
    };

    let make_path = |ox: f64, oy: f64| -> String {
        let sx = x1 + ox;
        let sy = y1 + oy;
        let ex = x2 + ox;
        let ey = y2 + oy;
        if dash_style == 4 {
            // Wavy sine path
            let period = (10.0 * short_unit / wave_freq).max(6.0);
            let steps = ((line_len / 3.0).ceil() as usize).clamp(16, 240);
            let mut d = format!("M {sx:.2} {sy:.2}");
            for i in 1..=steps {
                let t = i as f64 / steps as f64;
                let dist = t * line_len;
                let wave = (dist / period * std::f64::consts::TAU).sin() * wave_amp;
                let arc = 4.0 * t * (1.0 - t) * arc_curv * (line_len * 0.2);
                let px = sx + (ex - sx) * t + nx * (wave + arc);
                let py = sy + (ey - sy) * t + ny * (wave + arc);
                d.push_str(&format!(" L {px:.2} {py:.2}"));
            }
            d
        } else if arc_curv.abs() > 0.001 {
            let cx = (sx + ex) / 2.0 + nx * arc_curv * (line_len * 0.35);
            let cy = (sy + ey) / 2.0 + ny * arc_curv * (line_len * 0.35);
            format!("M {sx:.2} {sy:.2} Q {cx:.2} {cy:.2} {ex:.2} {ey:.2}")
        } else {
            format!("M {sx:.2} {sy:.2} L {ex:.2} {ey:.2}")
        }
    };

    let dash_attr = dash_array_attr(dash_style, thickness, dash_len, gap_len)
        .map(|d| format!(r#" stroke-dasharray="{d}""#))
        .unwrap_or_default();

    let mut body = defs;
    if dash_style == 5 {
        let half = (double_gap / 2.0).max(thickness * 0.8);
        for sign in [-1.0_f64, 1.0] {
            let d = make_path(nx * half * sign, ny * half * sign);
            body.push_str(&format!(
                r#"<path d="{d}" fill="none" stroke="{stroke_ref}"{stroke_op} stroke-width="{thickness:.2}" stroke-linecap="{cap}"{dash_attr}/>"#
            ));
        }
    } else {
        let d = make_path(0.0, 0.0);
        body.push_str(&format!(
            r#"<path d="{d}" fill="none" stroke="{stroke_ref}"{stroke_op} stroke-width="{thickness:.2}" stroke-linecap="{cap}"{dash_attr}/>"#
        ));
    }

    let arrow_sz = (thickness * 3.8).max(8.0);
    let draw_arrow = |px: f64, py: f64, dx: f64, dy: f64, kind: i64| -> String {
        let (rx, ry) = (-dy, dx);
        match kind {
            1 => format!(
                r#"<path d="M {:.2} {:.2} L {px:.2} {py:.2} L {:.2} {:.2}" fill="none" stroke="{hex}" stroke-opacity="{alpha:.3}" stroke-width="{thickness:.2}" stroke-linecap="round" stroke-linejoin="round"/>"#,
                px - dx * arrow_sz + rx * arrow_sz * 0.55,
                py - dy * arrow_sz + ry * arrow_sz * 0.55,
                px - dx * arrow_sz - rx * arrow_sz * 0.55,
                py - dy * arrow_sz - ry * arrow_sz * 0.55,
            ),
            2 => format!(
                r#"<polygon points="{px:.2},{py:.2} {:.2},{:.2} {:.2},{:.2}" fill="{hex}" fill-opacity="{alpha:.3}"/>"#,
                px - dx * arrow_sz + rx * arrow_sz * 0.5,
                py - dy * arrow_sz + ry * arrow_sz * 0.5,
                px - dx * arrow_sz - rx * arrow_sz * 0.5,
                py - dy * arrow_sz - ry * arrow_sz * 0.5,
            ),
            3 => format!(
                r#"<circle cx="{px:.2}" cy="{py:.2}" r="{:.2}" fill="{hex}" fill-opacity="{alpha:.3}"/>"#,
                arrow_sz * 0.42
            ),
            4 => format!(
                r#"<polygon points="{px:.2},{py:.2} {:.2},{:.2} {:.2},{:.2} {:.2},{:.2}" fill="{hex}" fill-opacity="{alpha:.3}"/>"#,
                px - dx * arrow_sz * 0.55 + rx * arrow_sz * 0.42,
                py - dy * arrow_sz * 0.55 + ry * arrow_sz * 0.42,
                px - dx * arrow_sz * 1.1,
                py - dy * arrow_sz * 1.1,
                px - dx * arrow_sz * 0.55 - rx * arrow_sz * 0.42,
                py - dy * arrow_sz * 0.55 - ry * arrow_sz * 0.42,
            ),
            _ => String::new(),
        }
    };
    let (dx, dy) = if horizontal { (1.0, 0.0) } else { (0.0, 1.0) };
    body.push_str(&draw_arrow(x1, y1, -dx, -dy, start_arrow));
    body.push_str(&draw_arrow(x2, y2, dx, dy, end_arrow));
    wrap_svg(box_w, box_h, &body)
}

/// Renders translucent smooth or jagged-edge tape bridging `SheetPresentation` top/bottom edges.
pub(crate) fn svg_tape(w: f64, h: f64, color_wm: &str, flat: bool) -> String {
    let (hex, alpha) = svg_color_alpha(color_wm);
    let body = if flat {
        format!(
            r##"<rect x="0" y="0" width="{w:.2}" height="{h:.2}" rx="2" fill="{hex}" fill-opacity="{alpha:.3}" stroke="#FFFFFF" stroke-opacity="0.32" stroke-width="1"/>"##
        )
    } else {
        let teeth = 7usize;
        let step = h / teeth as f64;
        let tooth_w = (w * 0.045).clamp(2.5, 9.0);
        let mut pts = format!("0,0 {w:.2},0");
        for i in 0..teeth {
            let y1 = (i as f64 + 0.5) * step;
            let y2 = (i as f64 + 1.0) * step;
            pts.push_str(&format!(" {:.2},{y1:.2} {w:.2},{y2:.2}", w - tooth_w));
        }
        pts.push_str(&format!(" 0,{h:.2}"));
        for i in (0..teeth).rev() {
            let y1 = (i as f64 + 0.5) * step;
            let y2 = i as f64 * step;
            pts.push_str(&format!(" {tooth_w:.2},{y1:.2} 0,{y2:.2}"));
        }
        format!(r#"<polygon points="{pts}" fill="{hex}" fill-opacity="{alpha:.3}"/>"#)
    };
    wrap_svg(w, h, &body)
}

/// Renders `WMGeneratedGraphic` procedural vector graphics as crisp inline SVG.
pub(crate) fn svg_generated_graphic(
    w: f64,
    h: f64,
    g: &Value,
    exif_map: &BTreeMap<String, String>,
    short_unit: f64,
    swatch_override: Option<&[String]>,
) -> Option<String> {
    let kind = enum_i64(g.get("Kind"), 0, |s| match s {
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
    });
    if kind == 0 || kind == 2 {
        // Kind=0 None; Kind=2 QrCode requires full RS ECC matrix so skip emitting a fake code.
        return None;
    }
    let col_raw = json_str(g, &["Color"]).unwrap_or_else(|| "#1C1917FF".to_string());
    let sec_raw = json_str(g, &["SecondaryColor"]).unwrap_or_else(|| "#C94A38FF".to_string());
    let (hex, alpha) = svg_color_alpha(&col_raw);
    let (sec_hex, sec_alpha) = svg_color_alpha(&sec_raw);
    let bg_opt = json_str(g, &["BackgroundColor"]).map(|s| svg_color_alpha(&s));

    let resolve_data = || -> String {
        if let Some(k) = json_str(g, &["ExifKey"]).filter(|s| !s.trim().is_empty()) {
            if let Some(v) = exif_map.get(&k).filter(|s| !s.trim().is_empty()) {
                return v.clone();
            }
        }
        json_str(g, &["Data"])
            .filter(|s| !s.trim().is_empty())
            .unwrap_or_else(|| "LITOGRAPH".to_string())
    };

    let body = match kind {
        1 => draw_code128_svg(w, h, &resolve_data(), &hex, alpha, bool_field(Some(g), "Vertical", false), bool_field(Some(g), "ShowCodeText", false), bg_opt),
        3 => draw_stamp_frame_svg(w, h, g, &hex, alpha, &sec_hex, sec_alpha, bg_opt, short_unit),
        4 => draw_postmark_svg(w, h, g, exif_map, &hex, alpha),
        5 => draw_calendar_svg(w, h, g, exif_map, &hex, alpha, &sec_hex, sec_alpha, bg_opt),
        6 => draw_color_swatch_svg(w, h, g, &hex, alpha, short_unit, swatch_override),
        7 => draw_spiral_rings_svg(w, h, g, &hex, alpha, &sec_hex, sec_alpha),
        8 => {
            let flat = bool_field(Some(g), "FlatTape", false);
            let op = if bool_field(Some(g), "Translucent", true) { alpha.min(0.72) } else { alpha };
            return Some(svg_tape(w, h, &format!("{}{:02X}", hex, (op * 255.0).round() as u8), flat));
        }
        9 => draw_ornament_svg(w, h, g, &hex, alpha, &sec_hex, sec_alpha),
        _ => return None,
    };
    Some(wrap_svg(w, h, &body))
}

// Standard ISO/IEC 15417 Code 128-B bar patterns (values 0..106)
const CODE128_PATTERNS: [&str; 107] = [
    "212222","222122","222221","121223","121322","131222","122213","122312","132212","221213",
    "221312","231212","112232","122132","122231","113222","123122","123221","223211","221132",
    "221231","213212","223112","312131","311222","321122","321221","312212","322112","322211",
    "212123","212321","232121","111323","131123","131321","112313","132113","132311","211313",
    "231113","231311","112133","112331","132131","113123","113321","133121","313121","211331",
    "231131","213113","213311","213131","311123","311321","331121","312113","312311","332111",
    "314111","221411","431111","111224","111422","121124","121421","141122","141221","112214",
    "112412","122114","122411","142112","142211","241211","221114","413111","241112","134111",
    "111242","121142","121241","114212","124112","124211","411212","421112","421211","212141",
    "214121","412121","111143","111341","131141","114113","114311","411113","411311","113141",
    "114131","311141","411131","211412","211214","211232","2331112",
];

fn draw_code128_svg(
    w: f64,
    h: f64,
    data: &str,
    hex: &str,
    alpha: f64,
    vertical: bool,
    show_text: bool,
    bg_opt: Option<(String, f64)>,
) -> String {
    let mut codes = vec![104usize]; // Start B
    let mut checksum = 104usize;
    let mut idx = 1usize;
    let clean: String = data
        .chars()
        .filter(|c| *c as u32 >= 32 && *c as u32 <= 126)
        .take(32)
        .collect();
    let payload = if clean.is_empty() { "LITOGRAPH" } else { &clean };
    for ch in payload.chars() {
        let v = (ch as usize) - 32;
        codes.push(v);
        checksum += v * idx;
        idx += 1;
    }
    codes.push(checksum % 103);
    codes.push(106); // Stop

    let mut modules = 0usize;
    for &c in &codes {
        modules += CODE128_PATTERNS[c].bytes().map(|b| (b - b'0') as usize).sum::<usize>();
    }
    let mut out = String::new();
    if let Some((bg_hex, bg_a)) = bg_opt {
        out.push_str(&format!(
            r#"<rect x="0" y="0" width="{w:.2}" height="{h:.2}" fill="{bg_hex}" fill-opacity="{bg_a:.3}"/>"#
        ));
    }
    let pad = 2.0;
    let text_h = if show_text && !vertical { (h * 0.22).clamp(10.0, 22.0) } else { 0.0 };
    let bar_len = if vertical { (h - pad * 2.0).max(8.0) } else { (w - pad * 2.0).max(8.0) };
    let bar_thick = if vertical { (w - pad * 2.0).max(4.0) } else { (h - pad * 2.0 - text_h).max(4.0) };
    let mod_sz = bar_len / modules.max(1) as f64;
    let mut pos = pad;
    for &c in &codes {
        for (i, b) in CODE128_PATTERNS[c].bytes().enumerate() {
            let run = (b - b'0') as f64 * mod_sz;
            if i % 2 == 0 {
                if vertical {
                    out.push_str(&format!(
                        r#"<rect x="{pad:.2}" y="{pos:.2}" width="{bar_thick:.2}" height="{run:.2}" fill="{hex}" fill-opacity="{alpha:.3}"/>"#
                    ));
                } else {
                    out.push_str(&format!(
                        r#"<rect x="{pos:.2}" y="{pad:.2}" width="{run:.2}" height="{bar_thick:.2}" fill="{hex}" fill-opacity="{alpha:.3}"/>"#
                    ));
                }
            }
            pos += run;
        }
    }
    if show_text && !vertical {
        let fs = (text_h * 0.78).max(8.0);
        out.push_str(&format!(
            r#"<text x="{:.2}" y="{:.2}" text-anchor="middle" font-family="monospace" font-size="{fs:.2}" fill="{hex}" fill-opacity="{alpha:.3}">{}</text>"#,
            w / 2.0,
            h - pad - (text_h - fs) * 0.2,
            xml_escape(payload)
        ));
    }
    out
}

#[allow(clippy::too_many_arguments)]
fn draw_stamp_frame_svg(
    w: f64,
    h: f64,
    g: &Value,
    hex: &str,
    alpha: f64,
    sec_hex: &str,
    sec_alpha: f64,
    bg_opt: Option<(String, f64)>,
    short_unit: f64,
) -> String {
    let tooth_r = (num_field(Some(g), "ToothRadius", 1.1) * short_unit).max(0.0);
    let tooth_p = (num_field(Some(g), "ToothPitch", 3.2) * short_unit).max(tooth_r * 2.4 + 2.0);
    let inner_border = bool_field(Some(g), "InnerBorder", true);
    let rosettes = bool_field(Some(g), "CornerRosettes", false);
    let notch_y = num_field(Some(g), "NotchYPercent", 0.0);
    let notch_x = num_field(Some(g), "NotchXPercent", 0.0);
    let perf_y = num_field(Some(g), "PerforationYPercent", 0.0);
    let perf_x = num_field(Some(g), "PerforationXPercent", 0.0);
    let draw_grid = bool_field(Some(g), "DrawGrid", false);

    let (fill_hex, fill_a) = bg_opt.unwrap_or_else(|| ("#FAF8F3".to_string(), 1.0));
    let mut mask_cuts = String::new();
    if tooth_r > 0.5 {
        let mut x = tooth_p / 2.0;
        while x < w {
            mask_cuts.push_str(&format!(r#"<circle cx="{x:.2}" cy="0" r="{tooth_r:.2}" fill="black"/>"#));
            mask_cuts.push_str(&format!(r#"<circle cx="{x:.2}" cy="{h:.2}" r="{tooth_r:.2}" fill="black"/>"#));
            x += tooth_p;
        }
        let mut y = tooth_p / 2.0;
        while y < h {
            mask_cuts.push_str(&format!(r#"<circle cx="0" cy="{y:.2}" r="{tooth_r:.2}" fill="black"/>"#));
            mask_cuts.push_str(&format!(r#"<circle cx="{w:.2}" cy="{y:.2}" r="{tooth_r:.2}" fill="black"/>"#));
            y += tooth_p;
        }
    }
    if notch_y > 0.1 && notch_y < 99.9 {
        let nr = (w.min(h) * 0.04).clamp(6.0, 28.0);
        let ny = h * notch_y / 100.0;
        mask_cuts.push_str(&format!(r#"<circle cx="0" cy="{ny:.2}" r="{nr:.2}" fill="black"/>"#));
        mask_cuts.push_str(&format!(r#"<circle cx="{w:.2}" cy="{ny:.2}" r="{nr:.2}" fill="black"/>"#));
    }
    if notch_x > 0.1 && notch_x < 99.9 {
        let nr = (w.min(h) * 0.04).clamp(6.0, 28.0);
        let nx = w * notch_x / 100.0;
        mask_cuts.push_str(&format!(r#"<circle cx="{nx:.2}" cy="0" r="{nr:.2}" fill="black"/>"#));
        mask_cuts.push_str(&format!(r#"<circle cx="{nx:.2}" cy="{h:.2}" r="{nr:.2}" fill="black"/>"#));
    }

    let mut out = format!(
        r#"<defs><mask id="sm"><rect x="0" y="0" width="{w:.2}" height="{h:.2}" fill="white"/>{mask_cuts}</mask></defs>"#
    );
    out.push_str(&format!(
        r#"<rect x="0" y="0" width="{w:.2}" height="{h:.2}" fill="{fill_hex}" fill-opacity="{fill_a:.3}" mask="url(#sm)"/>"#
    ));
    if draw_grid {
        let step = (w.min(h) * 0.06).clamp(12.0, 36.0);
        let mut gx = step;
        while gx < w {
            out.push_str(&format!(r#"<line x1="{gx:.2}" y1="0" x2="{gx:.2}" y2="{h:.2}" stroke="{hex}" stroke-opacity="0.10" stroke-width="1"/>"#));
            gx += step;
        }
        let mut gy = step;
        while gy < h {
            out.push_str(&format!(r#"<line x1="0" y1="{gy:.2}" x2="{w:.2}" y2="{gy:.2}" stroke="{hex}" stroke-opacity="0.10" stroke-width="1"/>"#));
            gy += step;
        }
    }
    if inner_border {
        let inset = (tooth_r * 1.9).max(8.0);
        let iw = (w - inset * 2.0).max(2.0);
        let ih = (h - inset * 2.0).max(2.0);
        out.push_str(&format!(
            r#"<rect x="{inset:.2}" y="{inset:.2}" width="{iw:.2}" height="{ih:.2}" fill="none" stroke="{hex}" stroke-opacity="{alpha:.3}" stroke-width="1.6"/>"#
        ));
        let inset2 = inset + 5.0;
        if w > inset2 * 2.0 + 4.0 && h > inset2 * 2.0 + 4.0 {
            out.push_str(&format!(
                r#"<rect x="{inset2:.2}" y="{inset2:.2}" width="{:.2}" height="{:.2}" fill="none" stroke="{sec_hex}" stroke-opacity="{:.3}" stroke-width="1.0"/>"#,
                w - inset2 * 2.0,
                h - inset2 * 2.0,
                sec_alpha * 0.55
            ));
        }
        if rosettes {
            let sz = (w.min(h) * 0.032).clamp(10.0, 26.0);
            let ri = inset + sz * 0.5;
            for (cx, cy) in [(ri, ri), (w - ri, ri), (ri, h - ri), (w - ri, h - ri)] {
                let d = sz * 0.42;
                out.push_str(&format!(
                    r#"<path d="M {:.2} {:.2} L {:.2} {:.2} M {:.2} {:.2} L {:.2} {:.2}" stroke="{sec_hex}" stroke-opacity="{sec_alpha:.3}" stroke-width="1.4" stroke-linecap="round"/><circle cx="{cx:.2}" cy="{cy:.2}" r="{:.2}" fill="none" stroke="{hex}" stroke-opacity="{:.3}" stroke-width="1.1"/>"#,
                    cx - d, cy - d, cx + d, cy + d,
                    cx + d, cy - d, cx - d, cy + d,
                    d * 0.62, alpha * 0.75
                ));
            }
        }
    }
    if perf_y > 0.1 && perf_y < 99.9 {
        let py = h * perf_y / 100.0;
        out.push_str(&format!(
            r#"<line x1="8" y1="{py:.2}" x2="{:.2}" y2="{py:.2}" stroke="{hex}" stroke-opacity="0.45" stroke-width="1.6" stroke-dasharray="5,5"/>"#,
            w - 8.0
        ));
    }
    if perf_x > 0.1 && perf_x < 99.9 {
        let px = w * perf_x / 100.0;
        out.push_str(&format!(
            r#"<line x1="{px:.2}" y1="8" x2="{px:.2}" y2="{:.2}" stroke="{hex}" stroke-opacity="0.45" stroke-width="1.6" stroke-dasharray="5,5"/>"#,
            h - 8.0
        ));
    }
    out
}

fn draw_postmark_svg(
    w: f64,
    h: f64,
    g: &Value,
    exif_map: &BTreeMap<String, String>,
    hex: &str,
    alpha: f64,
) -> String {
    let double_ring = bool_field(Some(g), "DoubleRing", true);
    let show_waves = bool_field(Some(g), "ShowWaves", true);
    let top_text = json_str(g, &["ArcTopText"]).unwrap_or_else(|| "AIR MAIL".to_string());
    let bot_text = json_str(g, &["ArcBottomText"]).unwrap_or_default();
    let center = json_str(g, &["CenterText"]).filter(|s| !s.is_empty()).unwrap_or_else(|| {
        exif_map
            .get("DateTimeOriginal")
            .and_then(|d| {
                let fmt = json_str(g, &["DateFormat"]).unwrap_or_else(|| "yyyy.MM.dd".to_string());
                try_format_datetime(d, &fmt)
            })
            .unwrap_or_else(|| "2026.01.01".to_string())
    });
    let r = (w.min(h) * 0.44).max(12.0);
    let cx = if show_waves && w > h * 1.15 { r + 8.0 } else { w / 2.0 };
    let cy = h / 2.0;
    let mut out = format!(
        r#"<circle cx="{cx:.2}" cy="{cy:.2}" r="{r:.2}" fill="none" stroke="{hex}" stroke-opacity="{alpha:.3}" stroke-width="{:.2}"/>"#,
        (r * 0.045).max(1.4)
    );
    if double_ring {
        out.push_str(&format!(
            r#"<circle cx="{cx:.2}" cy="{cy:.2}" r="{:.2}" fill="none" stroke="{hex}" stroke-opacity="{alpha:.3}" stroke-width="{:.2}"/>"#,
            r * 0.78,
            (r * 0.025).max(1.0)
        ));
    }
    let fs = (r * 0.2).max(8.0);
    out.push_str(&format!(
        r#"<text x="{cx:.2}" y="{:.2}" text-anchor="middle" font-size="{fs:.2}" font-weight="600" fill="{hex}" fill-opacity="{alpha:.3}">{}</text>"#,
        cy - r * 0.36,
        xml_escape(&top_text)
    ));
    out.push_str(&format!(
        r#"<text x="{cx:.2}" y="{:.2}" text-anchor="middle" font-size="{:.2}" font-weight="700" fill="{hex}" fill-opacity="{alpha:.3}">{}</text>"#,
        cy + fs * 0.35,
        fs * 0.95,
        xml_escape(&center)
    ));
    if !bot_text.is_empty() {
        out.push_str(&format!(
            r#"<text x="{cx:.2}" y="{:.2}" text-anchor="middle" font-size="{:.2}" fill="{hex}" fill-opacity="{alpha:.3}">{}</text>"#,
            cy + r * 0.56,
            fs * 0.85,
            xml_escape(&bot_text)
        ));
    }
    if show_waves && w > cx + r + 14.0 {
        let sx = cx + r + 6.0;
        let ex = w - 4.0;
        let amp = (r * 0.09).max(2.0);
        for row in -1..=1 {
            let by = cy + row as f64 * (r * 0.28);
            let mut d = format!("M {sx:.2} {by:.2}");
            let steps = 20usize;
            for i in 1..=steps {
                let t = i as f64 / steps as f64;
                let px = sx + (ex - sx) * t;
                let py = by + (t * std::f64::consts::TAU * 2.5).sin() * amp;
                d.push_str(&format!(" L {px:.2} {py:.2}"));
            }
            out.push_str(&format!(
                r#"<path d="{d}" fill="none" stroke="{hex}" stroke-opacity="{alpha:.3}" stroke-width="{:.2}" stroke-linecap="round"/>"#,
                (r * 0.028).max(1.0)
            ));
        }
    }
    out
}

#[allow(clippy::too_many_arguments)]
fn draw_calendar_svg(
    w: f64,
    h: f64,
    g: &Value,
    exif_map: &BTreeMap<String, String>,
    hex: &str,
    alpha: f64,
    sec_hex: &str,
    sec_alpha: f64,
    bg_opt: Option<(String, f64)>,
) -> String {
    let (mut year, mut month) = (
        g.get("Year").and_then(|v| v.as_i64()).unwrap_or(2026) as i32,
        g.get("Month").and_then(|v| v.as_i64()).unwrap_or(1).clamp(1, 12) as i32,
    );
    let mut highlight_day: Option<i32> = None;
    if let Some(dt) = exif_map.get("DateTimeOriginal") {
        if dt.len() >= 10 {
            if let (Ok(y), Ok(m), Ok(d)) = (
                dt[0..4].parse::<i32>(),
                dt[5..7].parse::<i32>(),
                dt[8..10].parse::<i32>(),
            ) {
                year = y;
                month = m.clamp(1, 12);
                highlight_day = Some(d);
            }
        }
    }
    let show_header = bool_field(Some(g), "ShowCalendarHeader", true);
    let card_tiles = bool_field(Some(g), "ShowCardTiles", false);
    let mut out = String::new();
    if let Some((bg_hex, bg_a)) = bg_opt {
        out.push_str(&format!(
            r#"<rect x="0" y="0" width="{w:.2}" height="{h:.2}" rx="6" fill="{bg_hex}" fill-opacity="{bg_a:.3}"/>"#
        ));
    }
    let top_y = if show_header {
        let hfs = (h * 0.115).clamp(14.0, 44.0);
        out.push_str(&format!(
            r#"<text x="{:.2}" y="{:.2}" font-size="{hfs:.2}" font-weight="600" fill="{hex}" fill-opacity="{alpha:.3}">{year} · {month:02}</text>"#,
            w * 0.05,
            hfs * 1.15
        ));
        let div_y = hfs * 1.48;
        out.push_str(&format!(
            r#"<line x1="{:.2}" y1="{div_y:.2}" x2="{:.2}" y2="{div_y:.2}" stroke="{hex}" stroke-opacity="0.18" stroke-width="1.2"/>"#,
            w * 0.05,
            w * 0.95
        ));
        div_y + h * 0.025
    } else {
        h * 0.06
    };
    let cols = 7.0;
    let cw = (w * 0.9) / cols;
    let ox = w * 0.05;
    let wfs = (cw.min(h * 0.085) * 0.44).clamp(9.0, 22.0);
    let week_labels = ["SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT"];
    for (i, lbl) in week_labels.iter().enumerate() {
        let col_hex = if i == 0 { sec_hex } else { hex };
        let col_a = if i == 0 { sec_alpha } else { alpha * 0.72 };
        out.push_str(&format!(
            r#"<text x="{:.2}" y="{:.2}" text-anchor="middle" font-size="{wfs:.2}" font-weight="600" fill="{col_hex}" fill-opacity="{col_a:.3}">{lbl}</text>"#,
            ox + (i as f64 + 0.5) * cw,
            top_y + wfs
        ));
    }
    let grid_y = top_y + wfs * 1.6;
    let rh = ((h - grid_y - h * 0.04) / 6.0).max(12.0);
    let first_dow = day_of_week_sakamoto(year, month, 1) as i32;
    let days = days_in_month(year, month);
    let dfs = (cw.min(rh) * 0.48).clamp(11.0, 28.0);
    for day in 1..=days {
        let slot = first_dow + day - 1;
        let r = slot / 7;
        let c = slot % 7;
        let cx = ox + (c as f64 + 0.5) * cw;
        let cy = grid_y + (r as f64 + 0.5) * rh;
        if card_tiles {
            out.push_str(&format!(
                r#"<rect x="{:.2}" y="{:.2}" width="{:.2}" height="{:.2}" rx="4" fill="{hex}" fill-opacity="0.06"/>"#,
                ox + c as f64 * cw + 2.0,
                grid_y + r as f64 * rh + 2.0,
                cw - 4.0,
                rh - 4.0
            ));
        }
        let is_hl = highlight_day == Some(day);
        if is_hl {
            out.push_str(&format!(
                r#"<circle cx="{cx:.2}" cy="{cy:.2}" r="{:.2}" fill="{sec_hex}" fill-opacity="{sec_alpha:.3}"/>"#,
                cw.min(rh) * 0.36
            ));
        }
        let (tc, ta) = if is_hl {
            ("#FFFFFF", 1.0)
        } else if c == 0 {
            (sec_hex, sec_alpha)
        } else {
            (hex, alpha)
        };
        out.push_str(&format!(
            r#"<text x="{cx:.2}" y="{:.2}" text-anchor="middle" font-size="{dfs:.2}" font-weight="{}" fill="{tc}" fill-opacity="{ta:.3}">{day}</text>"#,
            cy + dfs * 0.35,
            if is_hl { "700" } else { "500" }
        ));
    }
    out
}

fn day_of_week_sakamoto(mut y: i32, m: i32, d: i32) -> usize {
    const T: [i32; 12] = [0, 3, 2, 5, 0, 3, 5, 1, 4, 6, 2, 4];
    if m < 3 {
        y -= 1;
    }
    ((y + y / 4 - y / 100 + y / 400 + T[(m - 1) as usize] + d).rem_euclid(7)) as usize
}

fn days_in_month(y: i32, m: i32) -> i32 {
    match m {
        1 | 3 | 5 | 7 | 8 | 10 | 12 => 31,
        4 | 6 | 9 | 11 => 30,
        2 => {
            if (y % 4 == 0 && y % 100 != 0) || y % 400 == 0 {
                29
            } else {
                28
            }
        }
        _ => 30,
    }
}

fn draw_color_swatch_svg(
    w: f64,
    h: f64,
    g: &Value,
    hex: &str,
    alpha: f64,
    short_unit: f64,
    swatch_override: Option<&[String]>,
) -> String {
    let default_colors = ["#264653FF", "#2A9D8FFF", "#E9C46AFF", "#F4A261FF", "#E76F51FF"];
    let colors: Vec<String> = g
        .get("SwatchColors")
        .and_then(|v| v.as_array())
        .map(|arr| {
            arr.iter()
                .filter_map(|v| v.as_str().map(|s| s.to_string()))
                .collect()
        })
        .filter(|v: &Vec<String>| !v.is_empty())
        .or_else(|| {
            swatch_override
                .filter(|v| !v.is_empty())
                .map(|v| v.to_vec())
        })
        .unwrap_or_else(|| {
            let cnt = g.get("SwatchCount").and_then(|v| v.as_i64()).unwrap_or(5).clamp(1, 8) as usize;
            default_colors.iter().take(cnt).map(|s| s.to_string()).collect()
        });
    let names: Vec<String> = g
        .get("SwatchNames")
        .and_then(|v| v.as_array())
        .map(|arr| arr.iter().filter_map(|v| v.as_str().map(|s| s.to_string())).collect())
        .unwrap_or_default();
    let show_labels = bool_field(Some(g), "ShowSwatchLabels", false);
    let show_hex = bool_field(Some(g), "ShowSwatchHex", false);
    let gap = (num_field(Some(g), "SwatchGapPercent", 1.2) * short_unit).max(0.0);
    let rad = (num_field(Some(g), "SwatchCornerRadiusPercent", 0.0) * short_unit).max(0.0);
    let n = colors.len() as f64;
    let sw = ((w - gap * (n - 1.0).max(0.0)) / n.max(1.0)).max(2.0);
    let lbl_h = if show_labels || show_hex { (h * 0.28).clamp(12.0, 26.0) } else { 0.0 };
    let sh = (h - lbl_h).max(4.0);
    let mut out = String::new();
    for (i, c) in colors.iter().enumerate() {
        let (ch, ca) = svg_color_alpha(c);
        let x = i as f64 * (sw + gap);
        let hex_bare = ch.trim_start_matches('#');
        let lum = if hex_bare.len() == 6 {
            let r = u8::from_str_radix(&hex_bare[0..2], 16).unwrap_or(0) as f64;
            let g_c = u8::from_str_radix(&hex_bare[2..4], 16).unwrap_or(0) as f64;
            let b = u8::from_str_radix(&hex_bare[4..6], 16).unwrap_or(0) as f64;
            (0.299 * r + 0.587 * g_c + 0.114 * b) / 255.0
        } else {
            0.5
        };
        let stroke_attr = if lum > 0.84 {
            r##" stroke="#000000" stroke-opacity="0.14" stroke-width="1""##
        } else {
            ""
        };
        let (rx, ry, rw, rh) = if lum > 0.84 {
            (x + 0.5, 0.5, (sw - 1.0).max(1.0), (sh - 1.0).max(1.0))
        } else {
            (x, 0.0, sw, sh)
        };
        out.push_str(&format!(
            r#"<rect x="{rx:.2}" y="{ry:.2}" width="{rw:.2}" height="{rh:.2}" rx="{rad:.2}" ry="{rad:.2}" fill="{ch}" fill-opacity="{ca:.3}"{stroke_attr}/>"#
        ));
        let label = if show_labels {
            names.get(i).cloned().unwrap_or_default()
        } else if show_hex {
            ch.clone()
        } else {
            String::new()
        };
        if !label.is_empty() {
            let fs = (lbl_h * 0.56).clamp(8.0, 14.0);
            out.push_str(&format!(
                r#"<text x="{:.2}" y="{:.2}" text-anchor="middle" font-size="{fs:.2}" fill="{hex}" fill-opacity="{alpha:.3}">{}</text>"#,
                x + sw / 2.0,
                h - lbl_h * 0.22,
                xml_escape(&label)
            ));
        }
    }
    out
}

fn draw_spiral_rings_svg(
    w: f64,
    h: f64,
    g: &Value,
    hex: &str,
    alpha: f64,
    sec_hex: &str,
    sec_alpha: f64,
) -> String {
    let count = g.get("RingCount").and_then(|v| v.as_i64()).unwrap_or(9).clamp(2, 24) as usize;
    let vertical = bool_field(Some(g), "Vertical", false);
    let mut out = String::new();
    for i in 0..count {
        let t = (i as f64 + 0.5) / count as f64;
        if vertical {
            let cy = h * t;
            let hole_h = (h / count as f64 * 0.34).clamp(6.0, 20.0);
            let hole_w = (w * 0.18).clamp(6.0, 22.0);
            let wire_sw = (hole_h * 0.16).clamp(1.6, 4.0);
            let wire_gap = hole_h * 0.28;
            out.push_str(&format!(
                r#"<rect x="{:.2}" y="{:.2}" width="{hole_w:.2}" height="{hole_h:.2}" rx="{:.2}" fill="{sec_hex}" fill-opacity="{sec_alpha:.3}"/>"#,
                w * 0.68, cy - hole_h / 2.0, hole_w * 0.42
            ));
            for s in [-1.0_f64, 1.0] {
                let wy = cy + s * wire_gap;
                out.push_str(&format!(
                    r#"<path d="M {:.2} {wy:.2} L {:.2} {wy:.2}" fill="none" stroke="{hex}" stroke-opacity="{alpha:.3}" stroke-width="{wire_sw:.2}" stroke-linecap="round"/>"#,
                    w * 0.08, w * 0.78
                ));
            }
        } else {
            let cx = w * t;
            let hole_w = (w / count as f64 * 0.32).clamp(8.0, 26.0);
            let hole_h = (h * 0.24).clamp(6.0, 22.0);
            let wire_sw = (hole_w * 0.13).clamp(1.6, 3.8);
            let wire_gap = hole_w * 0.26;
            out.push_str(&format!(
                r#"<rect x="{:.2}" y="{:.2}" width="{hole_w:.2}" height="{hole_h:.2}" rx="{:.2}" fill="{sec_hex}" fill-opacity="{sec_alpha:.3}"/>"#,
                cx - hole_w / 2.0, h * 0.66, hole_w * 0.4
            ));
            for s in [-1.0_f64, 1.0] {
                let wx = cx + s * wire_gap;
                out.push_str(&format!(
                    r#"<path d="M {wx:.2} {:.2} L {wx:.2} {:.2}" fill="none" stroke="{hex}" stroke-opacity="{alpha:.3}" stroke-width="{wire_sw:.2}" stroke-linecap="round"/>"#,
                    h * 0.08, h * 0.78
                ));
            }
        }
    }
    out
}

fn draw_ornament_svg(
    w: f64,
    h: f64,
    g: &Value,
    hex: &str,
    alpha: f64,
    sec_hex: &str,
    sec_alpha: f64,
) -> String {
    let style = enum_i64(g.get("OrnamentStyle"), 0, |s| match s {
        "leafsprig" => 1,
        "heartoutline" => 2,
        "bokehdot" => 3,
        "sealdivider" => 4,
        _ => 0,
    });
    let cx = w / 2.0;
    let cy = h / 2.0;
    let r = w.min(h) * 0.42;
    match style {
        1 => format!(
            r#"<path d="M {cx:.2} {:.2} Q {:.2} {cy:.2} {cx:.2} {:.2} M {cx:.2} {cy:.2} Q {:.2} {:.2} {:.2} {:.2}" fill="none" stroke="{hex}" stroke-opacity="{alpha:.3}" stroke-width="2" stroke-linecap="round"/>"#,
            cy + r, cx - r * 0.15, cy - r, cx + r * 0.1, cy - r * 0.1, cx + r * 0.6, cy - r * 0.35
        ),
        2 => format!(
            r#"<path d="M {cx:.2} {:.2} C {:.2} {:.2}, {:.2} {:.2}, {cx:.2} {:.2} C {:.2} {:.2}, {:.2} {:.2}, {cx:.2} {:.2} Z" fill="none" stroke="{hex}" stroke-opacity="{alpha:.3}" stroke-width="2.2"/>"#,
            cy + r * 0.78, cx - r * 1.1, cy + r * 0.05, cx - r * 0.85, cy - r * 0.9, cy - r * 0.3,
            cx + r * 0.85, cy - r * 0.9, cx + r * 1.1, cy + r * 0.05, cy + r * 0.78
        ),
        3 => format!(
            r#"<circle cx="{cx:.2}" cy="{cy:.2}" r="{r:.2}" fill="{sec_hex}" fill-opacity="{:.3}"/>"#,
            sec_alpha * 0.42
        ),
        4 => format!(
            r#"<line x1="0" y1="{cy:.2}" x2="{:.2}" y2="{cy:.2}" stroke="{hex}" stroke-opacity="{alpha:.3}" stroke-width="1.6"/><circle cx="{cx:.2}" cy="{cy:.2}" r="{:.2}" fill="{sec_hex}" fill-opacity="{sec_alpha:.3}"/><line x1="{:.2}" y1="{cy:.2}" x2="{w:.2}" y2="{cy:.2}" stroke="{hex}" stroke-opacity="{alpha:.3}" stroke-width="1.6"/>"#,
            cx - r * 0.6, r * 0.25, cx + r * 0.6
        ),
        _ => format!(
            r#"<path d="M {cx:.2} {:.2} Q {cx:.2} {cy:.2} {:.2} {cy:.2} Q {cx:.2} {cy:.2} {cx:.2} {:.2} Q {cx:.2} {cy:.2} {:.2} {cy:.2} Q {cx:.2} {cy:.2} {cx:.2} {:.2} Z" fill="{hex}" fill-opacity="{alpha:.3}"/>"#,
            cy - r, cx + r, cy + r, cx - r, cy - r
        ),
    }
}

/// Reads an enum JSON value that may be serialized either as an integer or case-insensitive string.
pub(crate) fn enum_i64<F>(val: Option<&Value>, fallback: i64, by_name: F) -> i64
where
    F: Fn(&str) -> i64,
{
    match val {
        Some(Value::Number(n)) => n.as_i64().unwrap_or(fallback),
        Some(Value::String(s)) => {
            if let Ok(i) = s.trim().parse::<i64>() {
                i
            } else {
                by_name(&s.trim().to_ascii_lowercase())
            }
        }
        _ => fallback,
    }
}
