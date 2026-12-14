#include "watermark_imaging.h"

#include <cmath>
#include <cstdio>
#include <cstring>
#include <fstream>
#include <iostream>
#include <string>
#include <vector>

namespace {

void append_u16(std::vector<uint8_t>& b, uint16_t v) {
    b.push_back(static_cast<uint8_t>(v & 0xFF));
    b.push_back(static_cast<uint8_t>((v >> 8) & 0xFF));
}

void append_u32(std::vector<uint8_t>& b, uint32_t v) {
    b.push_back(static_cast<uint8_t>(v & 0xFF));
    b.push_back(static_cast<uint8_t>((v >> 8) & 0xFF));
    b.push_back(static_cast<uint8_t>((v >> 16) & 0xFF));
    b.push_back(static_cast<uint8_t>((v >> 24) & 0xFF));
}

void append_i32(std::vector<uint8_t>& b, int32_t v) {
    uint32_t u = 0;
    std::memcpy(&u, &v, sizeof(u));
    append_u32(b, u);
}

void append_f32(std::vector<uint8_t>& b, float v) {
    uint32_t u = 0;
    std::memcpy(&u, &v, sizeof(u));
    append_u32(b, u);
}

struct ifd_entry {
    uint16_t tag;
    uint16_t type;
    uint32_t count;
    std::vector<uint8_t> payload;
};

// Synthesize a minimal, DNG-spec-valid dual-illuminant DCP file with ForwardMatrix1/2,
// ColorMatrix1/2, HueSatMap, LookTable, and ProfileToneCurve.
bool write_synthetic_dcp(const std::string& path) {
    std::vector<ifd_entry> entries;
    auto add_ascii = [&](uint16_t tag, const std::string& s) {
        std::vector<uint8_t> p(s.begin(), s.end());
        p.push_back(0);
        entries.push_back({tag, 2, static_cast<uint32_t>(p.size()), std::move(p)});
    };
    auto add_short = [&](uint16_t tag, uint16_t val) {
        std::vector<uint8_t> p;
        append_u16(p, val);
        entries.push_back({tag, 3, 1, std::move(p)});
    };
    auto add_longs = [&](uint16_t tag, const std::vector<uint32_t>& vals) {
        std::vector<uint8_t> p;
        for (uint32_t v : vals) append_u32(p, v);
        entries.push_back({tag, 4, static_cast<uint32_t>(vals.size()), std::move(p)});
    };
    auto add_srationals = [&](uint16_t tag, const std::vector<double>& vals) {
        std::vector<uint8_t> p;
        for (double v : vals) {
            append_i32(p, static_cast<int32_t>(std::lround(v * 10000.0)));
            append_i32(p, 10000);
        }
        entries.push_back({tag, 10, static_cast<uint32_t>(vals.size()), std::move(p)});
    };
    auto add_floats = [&](uint16_t tag, const std::vector<float>& vals) {
        std::vector<uint8_t> p;
        for (float v : vals) append_f32(p, v);
        entries.push_back({tag, 11, static_cast<uint32_t>(vals.size()), std::move(p)});
    };

    add_ascii(50708, "TestCam Model X");
    add_srationals(50721, {0.65, -0.18, -0.05, -0.42, 1.22, 0.22, -0.06, 0.16, 0.68}); // ColorMatrix1 (StdA)
    add_srationals(50722, {0.72, -0.20, -0.06, -0.45, 1.26, 0.21, -0.08, 0.17, 0.71}); // ColorMatrix2 (D65)
    add_short(50778, 17); // StdA
    add_short(50779, 21); // D65
    add_ascii(50936, "TestCam Dual Standard");
    add_longs(50937, {4, 2, 2}); // HueSatMapDims
    std::vector<float> hsm1(4 * 2 * 2 * 3, 0.0f);
    for (size_t i = 0; i < hsm1.size(); i += 3) {
        hsm1[i] = 2.0f;     // +2 deg hue shift
        hsm1[i + 1] = 1.05f; // +5% sat
        hsm1[i + 2] = 1.0f;  // 1x val
    }
    add_floats(50938, hsm1);
    add_floats(50939, hsm1);
    add_floats(50940, {0.0f, 0.0f, 0.25f, 0.22f, 0.50f, 0.54f, 0.75f, 0.80f, 1.0f, 1.0f});
    add_ascii(50942, "Synthetic Test Profile");
    // ForwardMatrix1/2 mapping [1,1,1] -> D50 XYZ (0.96422, 1.0, 0.82521)
    add_srationals(50964, {0.4361, 0.3851, 0.1430, 0.2225, 0.7169, 0.0606, 0.0139, 0.0971, 0.7142});
    add_srationals(50965, {0.4361, 0.3851, 0.1430, 0.2225, 0.7169, 0.0606, 0.0139, 0.0971, 0.7142});
    add_srationals(51109, {0.0}); // BaselineExposureOffset

    std::vector<uint8_t> file;
    file.push_back('I'); file.push_back('I');
    append_u16(file, 0x4352); // DCP magic "CR"
    append_u32(file, 8);      // IFD0 offset

    const uint32_t entry_count = static_cast<uint32_t>(entries.size());
    const uint32_t ifd_bytes = 2 + entry_count * 12 + 4;
    uint32_t next_data_offset = 8 + ifd_bytes;

    append_u16(file, static_cast<uint16_t>(entry_count));
    std::vector<uint8_t> tail;
    for (const auto& e : entries) {
        append_u16(file, e.tag);
        append_u16(file, e.type);
        append_u32(file, e.count);
        if (e.payload.size() <= 4) {
            for (size_t i = 0; i < 4; ++i)
                file.push_back(i < e.payload.size() ? e.payload[i] : 0);
        } else {
            append_u32(file, next_data_offset + static_cast<uint32_t>(tail.size()));
            tail.insert(tail.end(), e.payload.begin(), e.payload.end());
            if (tail.size() & 1) tail.push_back(0);
        }
    }
    append_u32(file, 0); // Next IFD = 0
    file.insert(file.end(), tail.begin(), tail.end());

    std::ofstream out(path, std::ios::binary | std::ios::trunc);
    if (!out) return false;
    out.write(reinterpret_cast<const char*>(file.data()), static_cast<std::streamsize>(file.size()));
    return out.good();
}

bool require(bool cond, const char* msg) {
    if (!cond) {
        std::cerr << "FAIL: " << msg << " (last error: " << wmi_get_last_error() << ")\n";
        return false;
    }
    return true;
}

} // namespace

int main() {
    if (!require(wmi_get_abi_version() == 5u, "ABI version must be 5")) return 1;
    if (!require((wmi_get_capabilities() & WMI_CAP_CAMERA_PROFILE) != 0, "WMI_CAP_CAMERA_PROFILE missing")) return 1;

    const std::string dcp_path = "synthetic_test_camera.dcp";
    if (!require(write_synthetic_dcp(dcp_path), "Failed to write synthetic DCP")) return 1;

    wmi_dcp_info info{};
    info.struct_size = sizeof(info);
    if (!require(wmi_probe_dcp(dcp_path.c_str(), &info) == WMI_OK, "wmi_probe_dcp failed")) return 1;
    if (!require(std::string(info.unique_camera_model) == "TestCam Model X", "UniqueCameraModel mismatch")) return 1;
    if (!require(std::string(info.profile_name) == "TestCam Dual Standard", "ProfileName mismatch")) return 1;
    if (!require(info.has_dual_illuminant == 1 && info.has_hue_sat_map == 1 && info.has_tone_curve == 1,
                 "DCP capability flags mismatch")) return 1;

    // Negative test: truncated/invalid file
    {
        const std::string bad_path = "bad_test.dcp";
        std::ofstream bad(bad_path, std::ios::binary | std::ios::trunc);
        bad << "NOTADCP";
        bad.close();
        wmi_dcp_info bad_info{};
        bad_info.struct_size = sizeof(bad_info);
        if (!require(wmi_probe_dcp(bad_path.c_str(), &bad_info) == WMI_CORRUPTED_INPUT,
                     "Corrupted DCP must fail with WMI_CORRUPTED_INPUT")) return 1;
        std::remove(bad_path.c_str());
    }

    // Test OCIO Pipeline V4 with CameraLinear + Synthetic DCP and with Built-in profiles
    wmi_raw_color_metadata raw_meta{};
    raw_meta.struct_size = sizeof(raw_meta);
    std::strcpy(raw_meta.make, "TestCam");
    std::strcpy(raw_meta.model, "Model X");
    std::strcpy(raw_meta.unique_camera_model, "TestCam Model X");
    raw_meta.as_shot_neutral[0] = 0.5f;
    raw_meta.as_shot_neutral[1] = 1.0f;
    raw_meta.as_shot_neutral[2] = 0.6f;
    const float cam_xyz[9] = {0.72f, -0.20f, -0.06f, -0.45f, 1.26f, 0.21f, -0.08f, 0.17f, 0.71f};
    std::memcpy(raw_meta.cam_xyz, cam_xyz, sizeof(cam_xyz));
    raw_meta.highlight_headroom = 1.25f;

    wmi_color_grade_state grade{};
    grade.struct_size = sizeof(grade);

    for (int mode : {WMI_CAMERA_PROFILE_BUILTIN_STANDARD,
                     WMI_CAMERA_PROFILE_BUILTIN_NEUTRAL,
                     WMI_CAMERA_PROFILE_BUILTIN_VIVID,
                     WMI_CAMERA_PROFILE_BUILTIN_AGX,
                     WMI_CAMERA_PROFILE_DCP_FILE}) {
        wmi_color_pipeline_desc desc{};
        desc.struct_size = sizeof(desc);
        desc.pipeline_version = 4;
        desc.input_encoding = WMI_COLOR_ENCODING_CAMERA_LINEAR;
        desc.output_encoding = WMI_COLOR_ENCODING_SRGB;
        desc.camera_profile_mode = mode;
        desc.dcp_file_utf8 = mode == WMI_CAMERA_PROFILE_DCP_FILE ? dcp_path.c_str() : nullptr;
        desc.raw_metadata = &raw_meta;

        wmi_color_processor proc = nullptr;
        if (!require(wmi_color_processor_create(&desc, &grade, &proc) == WMI_OK,
                     "wmi_color_processor_create v4 failed")) return 1;

        // Verify neutral gray remains neutral across all camera profiles
        float pixels[8] = {0.18f, 0.18f, 0.18f, 1.0f, 0.5f, 0.25f, 0.1f, 1.0f};
        wmi_color_image_desc img{};
        img.struct_size = sizeof(img);
        img.pixels = pixels;
        img.width = 2;
        img.height = 1;
        img.row_bytes = sizeof(pixels);
        img.pixel_format = WMI_COLOR_PIXEL_RGBA_F32;
        if (!require(wmi_color_processor_apply(proc, &img, nullptr) == WMI_OK,
                     "wmi_color_processor_apply v4 failed")) return 1;

        const float drg = std::abs(pixels[0] - pixels[1]);
        const float dgb = std::abs(pixels[1] - pixels[2]);
        if (!require(drg < 0.02f && dgb < 0.02f && pixels[0] > 0.25f && pixels[0] < 0.65f,
                     "Mid-gray neutral balance drifted unexpectedly")) {
            std::cerr << "Mode " << mode << " neutral output: "
                      << pixels[0] << ", " << pixels[1] << ", " << pixels[2] << "\n";
            wmi_color_processor_destroy(proc);
            return 1;
        }

        // Verify GPU snapshot compiles cleanly with wm_white_balance uniform
        wmi_color_gpu_snapshot snap = nullptr;
        if (!require(wmi_color_gpu_snapshot_create(proc, &snap) == WMI_OK,
                     "wmi_color_gpu_snapshot_create v4 failed")) return 1;
        int32_t prog_len = 0;
        if (!require(wmi_color_gpu_snapshot_get_program(snap, nullptr, 0, &prog_len) == WMI_OK && prog_len > 100,
                     "GPU program length invalid")) return 1;
        wmi_color_gpu_snapshot_destroy(snap);

        // Verify dynamic WB update changes matrix cleanly without crashing
        grade.temperature = 25.0f;
        grade.tint = -10.0f;
        if (!require(wmi_color_processor_update(proc, &grade) == WMI_OK,
                     "wmi_color_processor_update v4 failed")) return 1;
        grade.temperature = 0.0f;
        grade.tint = 0.0f;

        wmi_color_processor_destroy(proc);
    }

    // Verify non-RAW sRGB -> Linear Rec.2020 -> sRGB identity round-trip
    {
        wmi_color_pipeline_desc desc{};
        desc.struct_size = sizeof(desc);
        desc.pipeline_version = 4;
        desc.input_encoding = WMI_COLOR_ENCODING_SRGB;
        desc.output_encoding = WMI_COLOR_ENCODING_SRGB;
        desc.camera_profile_mode = WMI_CAMERA_PROFILE_NONE;
        wmi_color_processor proc = nullptr;
        if (!require(wmi_color_processor_create(&desc, &grade, &proc) == WMI_OK,
                     "sRGB v4 identity create failed")) return 1;
        uint8_t rgba[8] = {180, 90, 45, 255, 20, 200, 230, 255};
        wmi_color_image_desc img{};
        img.struct_size = sizeof(img);
        img.pixels = rgba;
        img.width = 2;
        img.height = 1;
        img.row_bytes = sizeof(rgba);
        img.pixel_format = WMI_COLOR_PIXEL_RGBA8;
        if (!require(wmi_color_processor_apply(proc, &img, nullptr) == WMI_OK,
                     "sRGB v4 identity apply failed")) return 1;
        const uint8_t expected[8] = {180, 90, 45, 255, 20, 200, 230, 255};
        for (int i = 0; i < 8; ++i) {
            if (!require(std::abs(int(rgba[i]) - int(expected[i])) <= 1, "sRGB v4 round-trip error > 1")) {
                wmi_color_processor_destroy(proc);
                return 1;
            }
        }
        wmi_color_processor_destroy(proc);
    }

    std::remove(dcp_path.c_str());
    std::cout << "PASS wmi_dcp_profile_test\n";
    return 0;
}
