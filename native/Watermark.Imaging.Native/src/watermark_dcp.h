#ifndef WATERMARK_DCP_H
#define WATERMARK_DCP_H

#include "watermark_imaging.h"

#include <array>
#include <cstdint>
#include <string>
#include <vector>

namespace wmi_dcp {

struct hsv_table {
    int32_t hue_divs = 0;
    int32_t sat_divs = 0;
    int32_t val_divs = 0;
    int32_t encoding = 0; // 0 = linear, 1 = sRGB
    std::vector<float> data; // 3 floats per entry: hue_shift_deg, sat_scale, val_scale

    bool valid() const {
        if (hue_divs <= 0 || sat_divs <= 0 || val_divs <= 0) return false;
        const size_t expected = static_cast<size_t>(hue_divs) * sat_divs * val_divs * 3;
        return data.size() == expected;
    }
};

struct dcp_profile {
    std::string unique_camera_model;
    std::string profile_name;
    std::string copyright;

    int32_t illuminant1 = 0;
    int32_t illuminant2 = 0;
    bool has_color_matrix1 = false;
    bool has_color_matrix2 = false;
    bool has_camera_calibration1 = false;
    bool has_camera_calibration2 = false;
    bool has_forward_matrix1 = false;
    bool has_forward_matrix2 = false;

    std::array<double, 9> color_matrix1{1, 0, 0, 0, 1, 0, 0, 0, 1};
    std::array<double, 9> color_matrix2{1, 0, 0, 0, 1, 0, 0, 0, 1};
    std::array<double, 9> camera_calibration1{1, 0, 0, 0, 1, 0, 0, 0, 1};
    std::array<double, 9> camera_calibration2{1, 0, 0, 0, 1, 0, 0, 0, 1};
    std::array<double, 9> forward_matrix1{1, 0, 0, 0, 1, 0, 0, 0, 1};
    std::array<double, 9> forward_matrix2{1, 0, 0, 0, 1, 0, 0, 0, 1};

    hsv_table hue_sat_map1;
    hsv_table hue_sat_map2;
    hsv_table look_table;

    std::vector<float> tone_curve; // interleaved (x, y) pairs
    double baseline_exposure_offset = 0.0;

    bool has_dual_illuminant() const {
        return (has_color_matrix1 && has_color_matrix2 && illuminant1 > 0 && illuminant2 > 0)
            || (has_forward_matrix1 && has_forward_matrix2 && illuminant1 > 0 && illuminant2 > 0);
    }
};

struct raw_color_context {
    std::array<double, 3> as_shot_neutral{1.0, 1.0, 1.0};
    std::array<double, 9> cam_xyz{0, 0, 0, 0, 0, 0, 0, 0, 0};
    bool has_cam_xyz = false;
    int32_t dng_illuminant[2] = {0, 0};
    std::array<double, 9> dng_color_matrix[2]{};
    std::array<double, 9> dng_forward_matrix[2]{};
    bool has_dng_color_matrix[2] = {false, false};
    bool has_dng_forward_matrix[2] = {false, false};
    double baseline_exposure = 0.0;
    double highlight_headroom = 1.0;
};

bool load_dcp_file(const char* utf8_path, dcp_profile& out_profile, std::string& error);
raw_color_context make_raw_context(const wmi_raw_color_metadata* meta);

// Standard 3x3 color matrices (row-major).
std::array<double, 9> matrix_srgb_to_rec2020();
std::array<double, 9> matrix_rec2020_to_srgb();
std::array<double, 9> matrix_xyz_d50_to_rec2020_d65();
std::array<double, 9> matrix_rec2020_d65_to_prophoto_d50();
std::array<double, 9> matrix_prophoto_d50_to_rec2020_d65();
std::array<float, 9> white_balance_matrix_rec2020(float temperature, float tint);

// Computes Camera WB-ed RGB -> Linear Rec.2020 (D65) matrix incorporating
// dual-illuminant DCP (or built-in LibRaw/DNG matrix) and user temperature/tint delta.
std::array<float, 9> compute_camera_to_rec2020_matrix(
    const dcp_profile* dcp,
    const raw_color_context& raw_ctx,
    float temperature_delta,
    float tint_delta,
    double* out_illuminant_weight = nullptr);

// Bakes DCP HueSatMap (interpolated by weight) + LookTable into a 3D LUT in
// shaper-encoded Rec.2020 space (linear [0, kHdrRange] -> sRGB OETF -> [0, 1]).
constexpr float kDcpLutHdrRange = 4.0f;
bool has_hsv_tables(const dcp_profile& dcp);
std::vector<float> bake_dcp_hsv_lut3d(const dcp_profile& dcp, double illuminant_weight, int size);

// Evaluates a DCP ProfileToneCurve (monotone cubic / piecewise linear) at x in [0, 1].
std::vector<float> sample_tone_curve_1d(const std::vector<float>& points_xy, int samples);

} // namespace wmi_dcp

#endif
