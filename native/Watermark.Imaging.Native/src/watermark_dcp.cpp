#include "watermark_dcp.h"
#include "watermark_imaging_internal.h"

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <fstream>
#include <limits>
#include <string>
#include <vector>

#if defined(_WIN32)
#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#endif

namespace wmi_dcp {
namespace {

constexpr double kD50Xyz[3] = {0.96422, 1.0, 0.82521};
constexpr double kD65Xyz[3] = {0.95047, 1.0, 1.08883};

constexpr std::array<double, 9> kIdentity = {1, 0, 0, 0, 1, 0, 0, 0, 1};

constexpr std::array<double, 9> kBradford = {
     0.8951,  0.2664, -0.1614,
    -0.7502,  1.7135,  0.0367,
     0.0389, -0.0685,  1.0296
};

constexpr std::array<double, 9> kBradfordInv = {
     0.9869929, -0.1470543,  0.1599627,
     0.4323053,  0.5183603,  0.0492912,
    -0.0085287,  0.0400428,  0.9684867
};

// CIE XYZ (D65) -> Linear Rec.2020 (D65)
constexpr std::array<double, 9> kXyzD65ToRec2020 = {
     1.7166511880, -0.3556707838, -0.2533662814,
    -0.6666843518,  1.6164812366,  0.0157685458,
     0.0176398574, -0.0427706133,  0.9421031212
};

// Linear Rec.2020 (D65) -> CIE XYZ (D65)
constexpr std::array<double, 9> kRec2020ToXyzD65 = {
     0.6369580483,  0.1446169036,  0.1688809752,
     0.2627002120,  0.6779980715,  0.0593017165,
     0.0000000000,  0.0280726930,  1.0609850577
};

// Linear sRGB (D65) -> CIE XYZ (D65)
constexpr std::array<double, 9> kSrgbToXyzD65 = {
     0.4124564,  0.3575761,  0.1804375,
     0.2126729,  0.7151522,  0.0721750,
     0.0193339,  0.1191920,  0.9503041
};

// CIE XYZ (D65) -> Linear sRGB (D65)
constexpr std::array<double, 9> kXyzD65ToSrgb = {
     3.2404542, -1.5371385, -0.4985314,
    -0.9692660,  1.8760108,  0.0415560,
     0.0556434, -0.2040259,  1.0572252
};

// CIE XYZ (D50) -> Linear ProPhoto RGB (D50)
constexpr std::array<double, 9> kXyzD50ToProPhoto = {
     1.3459433, -0.2556075, -0.0511118,
    -0.5445989,  1.5081673,  0.0205351,
     0.0000000,  0.0000000,  1.2118128
};

// Linear ProPhoto RGB (D50) -> CIE XYZ (D50)
constexpr std::array<double, 9> kProPhotoToXyzD50 = {
     0.7976749,  0.1351917,  0.0313534,
     0.2880402,  0.7118741,  0.0000857,
     0.0000000,  0.0000000,  0.8252100
};

std::array<double, 9> mul3x3(const std::array<double, 9>& a, const std::array<double, 9>& b) {
    std::array<double, 9> r{};
    for (int row = 0; row < 3; ++row) {
        for (int col = 0; col < 3; ++col) {
            r[row * 3 + col] = a[row * 3 + 0] * b[0 * 3 + col]
                             + a[row * 3 + 1] * b[1 * 3 + col]
                             + a[row * 3 + 2] * b[2 * 3 + col];
        }
    }
    return r;
}

std::array<double, 3> mul3x1(const std::array<double, 9>& m, const std::array<double, 3>& v) {
    return {
        m[0] * v[0] + m[1] * v[1] + m[2] * v[2],
        m[3] * v[0] + m[4] * v[1] + m[5] * v[2],
        m[6] * v[0] + m[7] * v[1] + m[8] * v[2]
    };
}

bool invert3x3(const std::array<double, 9>& m, std::array<double, 9>& inv) {
    const double c00 =  (m[4] * m[8] - m[5] * m[7]);
    const double c01 = -(m[3] * m[8] - m[5] * m[6]);
    const double c02 =  (m[3] * m[7] - m[4] * m[6]);
    const double det = m[0] * c00 + m[1] * c01 + m[2] * c02;
    if (!std::isfinite(det) || std::abs(det) < 1e-12) return false;
    const double inv_det = 1.0 / det;
    inv[0] = c00 * inv_det;
    inv[1] = -(m[1] * m[8] - m[2] * m[7]) * inv_det;
    inv[2] =  (m[1] * m[5] - m[2] * m[4]) * inv_det;
    inv[3] = c01 * inv_det;
    inv[4] =  (m[0] * m[8] - m[2] * m[6]) * inv_det;
    inv[5] = -(m[0] * m[5] - m[2] * m[3]) * inv_det;
    inv[6] = c02 * inv_det;
    inv[7] = -(m[0] * m[7] - m[1] * m[6]) * inv_det;
    inv[8] =  (m[0] * m[4] - m[1] * m[3]) * inv_det;
    return true;
}

std::array<double, 9> diag3(double a, double b, double c) {
    return {a, 0, 0, 0, b, 0, 0, 0, c};
}

std::array<double, 9> bradford_adapt(const std::array<double, 3>& src_xyz,
                                     const std::array<double, 3>& dst_xyz) {
    const auto src_lms = mul3x1(kBradford, src_xyz);
    const auto dst_lms = mul3x1(kBradford, dst_xyz);
    const auto safe_div = [](double num, double den) {
        if (!std::isfinite(den) || std::abs(den) < 1e-9) return 1.0;
        return std::clamp(num / den, 0.05, 20.0);
    };
    const auto scale = diag3(
        safe_div(dst_lms[0], src_lms[0]),
        safe_div(dst_lms[1], src_lms[1]),
        safe_div(dst_lms[2], src_lms[2]));
    return mul3x3(kBradfordInv, mul3x3(scale, kBradford));
}

std::array<double, 9> lerp_matrix(const std::array<double, 9>& a,
                                  const std::array<double, 9>& b, double w) {
    std::array<double, 9> out{};
    for (int i = 0; i < 9; ++i) out[i] = a[i] * w + b[i] * (1.0 - w);
    return out;
}

std::array<double, 3> cct_xy(double kelvin) {
    const double t = std::clamp(kelvin, 2000.0, 25000.0);
    double x;
    if (t <= 4000.0) {
        x = -0.2661239e9 / (t * t * t) - 0.2343580e6 / (t * t) + 0.8776956e3 / t + 0.179910;
    } else {
        x = -3.0258469e9 / (t * t * t) + 2.1070379e6 / (t * t) + 0.2226347e3 / t + 0.240390;
    }
    double y;
    if (t <= 2222.0) {
        y = -1.1063814 * x * x * x - 1.34811020 * x * x + 2.18555832 * x - 0.20219683;
    } else if (t <= 4000.0) {
        y = -0.9549476 * x * x * x - 1.37418593 * x * x + 2.09137015 * x - 0.16748867;
    } else {
        y =  3.0817580 * x * x * x - 5.87338670 * x * x + 3.75112997 * x - 0.37001483;
    }
    return {x, y, 1.0};
}

std::array<double, 2> xy_to_uv(double x, double y) {
    const double d = -2.0 * x + 12.0 * y + 3.0;
    if (std::abs(d) < 1e-12) return {0.2, 0.45};
    return {4.0 * x / d, 6.0 * y / d};
}

std::array<double, 2> uv_to_xy(double u, double v) {
    const double d = 2.0 * u - 8.0 * v + 4.0;
    if (std::abs(d) < 1e-12) return {0.3127, 0.3290};
    return {3.0 * u / d, 2.0 * v / d};
}

// McCamy + refinement from CIE xy to (kelvin, duv).
void xy_to_cct_duv(double x, double y, double& out_kelvin, double& out_duv) {
    // Initial McCamy estimate
    const double n = (x - 0.3320) / std::max(1e-6, 0.1858 - y);
    double k = 449.0 * n * n * n + 3525.0 * n * n + 6823.3 * n + 5520.33;
    if (!std::isfinite(k) || k < 2000.0 || k > 25000.0) k = 5500.0;

    // 1D search / Newton refinement in uv space
    const auto target_uv = xy_to_uv(x, y);
    double best_k = k;
    double best_dist = 1e9;
    // Coarse bracket around estimate and full range
    for (int step = 0; step < 32; ++step) {
        const double mired = 40.0 + step * (500.0 - 40.0) / 31.0;
        const double cand = 1000000.0 / mired;
        const auto cxy = cct_xy(cand);
        const auto cuv = xy_to_uv(cxy[0], cxy[1]);
        const double du = cuv[0] - target_uv[0];
        const double dv = cuv[1] - target_uv[1];
        const double dist = du * du + dv * dv;
        if (dist < best_dist) {
            best_dist = dist;
            best_k = cand;
        }
    }
    // Fine local refinement in mired
    double mired = 1000000.0 / best_k;
    double span = 20.0;
    for (int iter = 0; iter < 10; ++iter) {
        double local_best = mired;
        double local_dist = 1e9;
        for (int s = -2; s <= 2; ++s) {
            const double m = std::clamp(mired + s * span * 0.5, 40.0, 500.0);
            const auto cxy = cct_xy(1000000.0 / m);
            const auto cuv = xy_to_uv(cxy[0], cxy[1]);
            const double du = cuv[0] - target_uv[0];
            const double dv = cuv[1] - target_uv[1];
            const double dist = du * du + dv * dv;
            if (dist < local_dist) {
                local_dist = dist;
                local_best = m;
            }
        }
        mired = local_best;
        span *= 0.45;
    }
    out_kelvin = std::clamp(1000000.0 / mired, 2000.0, 25000.0);

    // Compute signed duv perpendicular to Planckian locus
    const auto base_xy = cct_xy(out_kelvin);
    const auto base_uv = xy_to_uv(base_xy[0], base_xy[1]);
    const auto lo_xy = cct_xy(std::max(2000.0, out_kelvin - 10.0));
    const auto hi_xy = cct_xy(std::min(25000.0, out_kelvin + 10.0));
    const auto lo_uv = xy_to_uv(lo_xy[0], lo_xy[1]);
    const auto hi_uv = xy_to_uv(hi_xy[0], hi_xy[1]);
    double tx = hi_uv[0] - lo_uv[0];
    double ty = hi_uv[1] - lo_uv[1];
    const double len = std::max(1e-12, std::sqrt(tx * tx + ty * ty));
    tx /= len;
    ty /= len;
    // Normal vector matches watermark_color_ocio.cpp: (-ty, tx)
    out_duv = (target_uv[0] - base_uv[0]) * (-ty) + (target_uv[1] - base_uv[1]) * tx;
}

std::array<double, 2> cct_duv_to_xy(double kelvin, double duv) {
    const double k = std::clamp(kelvin, 2000.0, 25000.0);
    const auto xy = cct_xy(k);
    auto uv = xy_to_uv(xy[0], xy[1]);
    const auto lo_xy = cct_xy(std::max(2000.0, k - 10.0));
    const auto hi_xy = cct_xy(std::min(25000.0, k + 10.0));
    const auto lo_uv = xy_to_uv(lo_xy[0], lo_xy[1]);
    const auto hi_uv = xy_to_uv(hi_xy[0], hi_xy[1]);
    double tx = hi_uv[0] - lo_uv[0];
    double ty = hi_uv[1] - lo_uv[1];
    const double len = std::max(1e-12, std::sqrt(tx * tx + ty * ty));
    tx /= len;
    ty /= len;
    uv[0] += -ty * duv;
    uv[1] +=  tx * duv;
    return uv_to_xy(uv[0], uv[1]);
}

double illuminant_to_kelvin(int32_t code) {
    switch (code) {
    case 1:  return 5500.0; // Daylight
    case 2:  return 4200.0; // Fluorescent
    case 3:  return 2856.0; // Tungsten
    case 4:  return 5500.0; // Flash
    case 9:  return 5500.0; // Fine weather
    case 10: return 6500.0; // Cloudy
    case 11: return 7500.0; // Shade
    case 12: return 6400.0; // Daylight fluorescent
    case 13: return 5000.0; // Day white fluorescent
    case 14: return 4150.0; // Cool white fluorescent
    case 15: return 3450.0; // White fluorescent
    case 17: return 2856.0; // Standard light A
    case 18: return 4874.0; // Standard light B
    case 19: return 6774.0; // Standard light C
    case 20: return 5503.0; // D55
    case 21: return 6504.0; // D65
    case 22: return 7504.0; // D75
    case 23: return 5003.0; // D50
    case 24: return 3200.0; // ISO Studio Tungsten
    default: return 6504.0;
    }
}

double compute_illuminant_weight(double kelvin, int32_t illum1, int32_t illum2) {
    const double t1 = illuminant_to_kelvin(illum1);
    const double t2 = illuminant_to_kelvin(illum2);
    if (std::abs(t1 - t2) < 1.0) return 1.0;
    const double inv_t = 1.0 / std::clamp(kelvin, 2000.0, 25000.0);
    const double inv_1 = 1.0 / t1;
    const double inv_2 = 1.0 / t2;
    return std::clamp((inv_t - inv_2) / (inv_1 - inv_2), 0.0, 1.0);
}

bool read_file_bytes(const char* utf8_path, std::vector<uint8_t>& out, std::string& error) {
    if (utf8_path == nullptr || utf8_path[0] == '\0') {
        error = "DCP file path is empty.";
        return false;
    }
#if defined(_WIN32)
    const int count = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, utf8_path, -1, nullptr, 0);
    if (count <= 1) {
        error = "Invalid UTF-8 DCP file path.";
        return false;
    }
    std::wstring wide(static_cast<size_t>(count), L'\0');
    if (MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, utf8_path, -1, wide.data(), count) == 0) {
        error = "Failed to convert DCP path to UTF-16.";
        return false;
    }
    wide.resize(static_cast<size_t>(count - 1));
    std::replace(wide.begin(), wide.end(), L'/', L'\\');
    if (wide.rfind(L"\\\\?\\", 0) != 0) {
        const DWORD size = GetFullPathNameW(wide.c_str(), 0, nullptr, nullptr);
        if (size > 0) {
            std::wstring abs(size, L'\0');
            const DWORD written = GetFullPathNameW(wide.c_str(), size, abs.data(), nullptr);
            if (written > 0 && written < size) {
                abs.resize(written);
                wide = abs.rfind(L"\\\\", 0) == 0 ? L"\\\\?\\UNC\\" + abs.substr(2) : L"\\\\?\\" + abs;
            }
        }
    }
    FILE* file = _wfopen(wide.c_str(), L"rb");
#else
    FILE* file = std::fopen(utf8_path, "rb");
#endif
    if (file == nullptr) {
        error = "Failed to open DCP file.";
        return false;
    }
    if (std::fseek(file, 0, SEEK_END) != 0) {
        std::fclose(file);
        error = "Failed to seek DCP file.";
        return false;
    }
    const long size = std::ftell(file);
    if (size < 8 || size > 64 * 1024 * 1024) {
        std::fclose(file);
        error = "DCP file size is invalid or exceeds 64 MB.";
        return false;
    }
    std::rewind(file);
    out.resize(static_cast<size_t>(size));
    const size_t read = std::fread(out.data(), 1, out.size(), file);
    std::fclose(file);
    if (read != out.size()) {
        error = "Failed to read complete DCP file.";
        return false;
    }
    return true;
}

class byte_reader {
public:
    byte_reader(const std::vector<uint8_t>& buf, bool little_endian)
        : data_(buf.data()), size_(buf.size()), le_(little_endian) {}

    bool in_bounds(size_t offset, size_t bytes) const {
        return offset <= size_ && bytes <= size_ - offset;
    }

    bool read_u16(size_t offset, uint16_t& v) const {
        if (!in_bounds(offset, 2)) return false;
        if (le_) v = static_cast<uint16_t>(data_[offset] | (data_[offset + 1] << 8));
        else     v = static_cast<uint16_t>((data_[offset] << 8) | data_[offset + 1]);
        return true;
    }

    bool read_u32(size_t offset, uint32_t& v) const {
        if (!in_bounds(offset, 4)) return false;
        if (le_) {
            v = static_cast<uint32_t>(data_[offset])
              | (static_cast<uint32_t>(data_[offset + 1]) << 8)
              | (static_cast<uint32_t>(data_[offset + 2]) << 16)
              | (static_cast<uint32_t>(data_[offset + 3]) << 24);
        } else {
            v = (static_cast<uint32_t>(data_[offset]) << 24)
              | (static_cast<uint32_t>(data_[offset + 1]) << 16)
              | (static_cast<uint32_t>(data_[offset + 2]) << 8)
              | static_cast<uint32_t>(data_[offset + 3]);
        }
        return true;
    }

    bool read_i32(size_t offset, int32_t& v) const {
        uint32_t u = 0;
        if (!read_u32(offset, u)) return false;
        std::memcpy(&v, &u, sizeof(v));
        return true;
    }

    bool read_f32(size_t offset, float& v) const {
        uint32_t u = 0;
        if (!read_u32(offset, u)) return false;
        std::memcpy(&v, &u, sizeof(v));
        return std::isfinite(v);
    }

    bool read_f64(size_t offset, double& v) const {
        if (!in_bounds(offset, 8)) return false;
        uint64_t u = 0;
        if (le_) {
            for (int i = 0; i < 8; ++i) u |= static_cast<uint64_t>(data_[offset + i]) << (i * 8);
        } else {
            for (int i = 0; i < 8; ++i) u = (u << 8) | static_cast<uint64_t>(data_[offset + i]);
        }
        std::memcpy(&v, &u, sizeof(v));
        return std::isfinite(v);
    }

    const uint8_t* ptr(size_t offset) const { return data_ + offset; }

private:
    const uint8_t* data_;
    size_t size_;
    bool le_;
};

size_t tiff_type_size(uint16_t type) {
    switch (type) {
    case 1: case 2: case 6: case 7: return 1; // BYTE, ASCII, SBYTE, UNDEFINED
    case 3: case 8: return 2;                 // SHORT, SSHORT
    case 4: case 9: case 11: return 4;        // LONG, SLONG, FLOAT
    case 5: case 10: case 12: return 8;       // RATIONAL, SRATIONAL, DOUBLE
    default: return 0;
    }
}

bool read_number_array(const byte_reader& r, uint16_t type, uint32_t count,
                       size_t data_offset, std::vector<double>& out) {
    const size_t elem = tiff_type_size(type);
    if (elem == 0 || count == 0 || count > 16 * 1024 * 1024) return false;
    if (!r.in_bounds(data_offset, static_cast<size_t>(count) * elem)) return false;
    out.resize(count);
    for (uint32_t i = 0; i < count; ++i) {
        const size_t pos = data_offset + static_cast<size_t>(i) * elem;
        switch (type) {
        case 3: { uint16_t v = 0; if (!r.read_u16(pos, v)) return false; out[i] = v; break; }
        case 4: { uint32_t v = 0; if (!r.read_u32(pos, v)) return false; out[i] = v; break; }
        case 5: {
            uint32_t n = 0, d = 0;
            if (!r.read_u32(pos, n) || !r.read_u32(pos + 4, d) || d == 0) return false;
            out[i] = static_cast<double>(n) / static_cast<double>(d);
            break;
        }
        case 8: {
            uint16_t u = 0; if (!r.read_u16(pos, u)) return false;
            int16_t v = 0; std::memcpy(&v, &u, sizeof(v));
            out[i] = v;
            break;
        }
        case 9: { int32_t v = 0; if (!r.read_i32(pos, v)) return false; out[i] = v; break; }
        case 10: {
            int32_t n = 0, d = 0;
            if (!r.read_i32(pos, n) || !r.read_i32(pos + 4, d) || d == 0) return false;
            out[i] = static_cast<double>(n) / static_cast<double>(d);
            break;
        }
        case 11: { float v = 0; if (!r.read_f32(pos, v)) return false; out[i] = v; break; }
        case 12: { double v = 0; if (!r.read_f64(pos, v)) return false; out[i] = v; break; }
        default: return false;
        }
    }
    return true;
}

bool read_float_array(const byte_reader& r, uint16_t type, uint32_t count,
                      size_t data_offset, std::vector<float>& out) {
    if (type == 11) {
        if (count == 0 || count > 16 * 1024 * 1024) return false;
        if (!r.in_bounds(data_offset, static_cast<size_t>(count) * 4)) return false;
        out.resize(count);
        for (uint32_t i = 0; i < count; ++i) {
            if (!r.read_f32(data_offset + static_cast<size_t>(i) * 4, out[i])) return false;
        }
        return true;
    }
    std::vector<double> tmp;
    if (!read_number_array(r, type, count, data_offset, tmp)) return false;
    out.resize(tmp.size());
    for (size_t i = 0; i < tmp.size(); ++i) out[i] = static_cast<float>(tmp[i]);
    return true;
}

bool read_ascii(const byte_reader& r, uint32_t count, size_t data_offset, std::string& out) {
    if (count == 0 || count > 65536 || !r.in_bounds(data_offset, count)) return false;
    const char* p = reinterpret_cast<const char*>(r.ptr(data_offset));
    size_t len = count;
    while (len > 0 && p[len - 1] == '\0') --len;
    out.assign(p, len);
    return true;
}

bool copy_matrix9(const std::vector<double>& src, std::array<double, 9>& dst) {
    if (src.size() != 9) return false;
    for (int i = 0; i < 9; ++i) dst[i] = src[i];
    return true;
}

inline float srgb_oetf(float v) {
    v = std::clamp(v, 0.0f, 1.0f);
    return v <= 0.0031308f ? v * 12.92f : 1.055f * std::pow(v, 1.0f / 2.4f) - 0.055f;
}

inline float srgb_eotf(float v) {
    v = std::clamp(v, 0.0f, 1.0f);
    return v <= 0.04045f ? v / 12.92f : std::pow((v + 0.055f) / 1.055f, 2.4f);
}

void rgb_to_hsv(float r, float g, float b, float& h, float& s, float& v) {
    const float max_c = std::max({r, g, b});
    const float min_c = std::min({r, g, b});
    const float delta = max_c - min_c;
    v = max_c;
    if (max_c <= 1e-7f || delta <= 1e-7f) {
        h = 0.0f;
        s = 0.0f;
        return;
    }
    s = delta / max_c;
    if (r >= g && r >= b) {
        h = (g - b) / delta;
        if (h < 0.0f) h += 6.0f;
    } else if (g >= r && g >= b) {
        h = 2.0f + (b - r) / delta;
    } else {
        h = 4.0f + (r - g) / delta;
    }
    h *= 60.0f; // [0, 360)
}

void hsv_to_rgb(float h, float s, float v, float& r, float& g, float& b) {
    if (s <= 1e-7f) {
        r = g = b = v;
        return;
    }
    h = std::fmod(h, 360.0f);
    if (h < 0.0f) h += 360.0f;
    const float sector = h / 60.0f;
    const int i = static_cast<int>(std::floor(sector)) % 6;
    const float f = sector - std::floor(sector);
    const float p = v * (1.0f - s);
    const float q = v * (1.0f - s * f);
    const float t = v * (1.0f - s * (1.0f - f));
    switch (i) {
    case 0: r = v; g = t; b = p; break;
    case 1: r = q; g = v; b = p; break;
    case 2: r = p; g = v; b = t; break;
    case 3: r = p; g = q; b = v; break;
    case 4: r = t; g = p; b = v; break;
    default: r = v; g = p; b = q; break;
    }
}

void sample_hsv_table(const hsv_table& table, float h_deg, float s, float v,
                      float& out_dh, float& out_ss, float& out_vs) {
    out_dh = 0.0f;
    out_ss = 1.0f;
    out_vs = 1.0f;
    if (!table.valid()) return;

    const int h_divs = table.hue_divs;
    const int s_divs = table.sat_divs;
    const int v_divs = table.val_divs;

    float h_norm = std::fmod(h_deg, 360.0f);
    if (h_norm < 0.0f) h_norm += 360.0f;
    const float h_pos = (h_norm / 360.0f) * h_divs;
    const int h0 = static_cast<int>(std::floor(h_pos)) % h_divs;
    const int h1 = (h0 + 1) % h_divs;
    const float hf = h_pos - std::floor(h_pos);

    const float s_clamped = std::clamp(s, 0.0f, 1.0f);
    const float s_pos = s_divs > 1 ? s_clamped * (s_divs - 1) : 0.0f;
    const int s0 = std::min(s_divs - 1, static_cast<int>(std::floor(s_pos)));
    const int s1 = std::min(s_divs - 1, s0 + 1);
    const float sf = s_pos - static_cast<float>(s0);

    const float v_clamped = std::clamp(v, 0.0f, 1.0f);
    const float v_pos = v_divs > 1 ? v_clamped * (v_divs - 1) : 0.0f;
    const int v0 = std::min(v_divs - 1, static_cast<int>(std::floor(v_pos)));
    const int v1 = std::min(v_divs - 1, v0 + 1);
    const float vf = v_pos - static_cast<float>(v0);

    auto fetch = [&](int vi, int hi, int si, int comp) -> float {
        // DNG Spec order: value (outermost), hue (middle), saturation (innermost)
        const size_t idx = (static_cast<size_t>(vi) * h_divs * s_divs
                          + static_cast<size_t>(hi) * s_divs
                          + static_cast<size_t>(si)) * 3 + comp;
        return table.data[idx];
    };

    float res[3] = {0.0f, 1.0f, 1.0f};
    for (int c = 0; c < 3; ++c) {
        const float c000 = fetch(v0, h0, s0, c);
        const float c001 = fetch(v0, h0, s1, c);
        const float c010 = fetch(v0, h1, s0, c);
        const float c011 = fetch(v0, h1, s1, c);
        const float c100 = fetch(v1, h0, s0, c);
        const float c101 = fetch(v1, h0, s1, c);
        const float c110 = fetch(v1, h1, s0, c);
        const float c111 = fetch(v1, h1, s1, c);

        const float c00 = c000 + (c001 - c000) * sf;
        const float c01 = c010 + (c011 - c010) * sf;
        const float c10 = c100 + (c101 - c100) * sf;
        const float c11 = c110 + (c111 - c110) * sf;

        const float c0 = c00 + (c01 - c00) * hf;
        const float c1 = c10 + (c11 - c10) * hf;
        res[c] = c0 + (c1 - c0) * vf;
    }
    out_dh = res[0];
    out_ss = res[1];
    out_vs = res[2];
}

void apply_hsv_table(const hsv_table& table, float& r, float& g, float& b) {
    if (!table.valid()) return;
    const bool srgb_enc = table.encoding == 1;
    // Preserve headroom above 1.0 by separating linear gain when V > 1.
    const float max_orig = std::max({r, g, b});
    const float headroom = max_orig > 1.0f ? max_orig : 1.0f;
    float nr = std::max(0.0f, r / headroom);
    float ng = std::max(0.0f, g / headroom);
    float nb = std::max(0.0f, b / headroom);

    if (srgb_enc) {
        nr = srgb_oetf(nr);
        ng = srgb_oetf(ng);
        nb = srgb_oetf(nb);
    }

    float h = 0.0f, s = 0.0f, v = 0.0f;
    rgb_to_hsv(nr, ng, nb, h, s, v);
    float dh = 0.0f, ss = 1.0f, vs = 1.0f;
    sample_hsv_table(table, h, s, v, dh, ss, vs);
    h += dh;
    s = std::clamp(s * ss, 0.0f, 1.0f);
    v = std::max(0.0f, v * vs);
    hsv_to_rgb(h, s, v, nr, ng, nb);

    if (srgb_enc) {
        nr = srgb_eotf(std::min(1.0f, nr)) * (nr > 1.0f ? nr : 1.0f);
        ng = srgb_eotf(std::min(1.0f, ng)) * (ng > 1.0f ? ng : 1.0f);
        nb = srgb_eotf(std::min(1.0f, nb)) * (nb > 1.0f ? nb : 1.0f);
    }
    r = nr * headroom;
    g = ng * headroom;
    b = nb * headroom;
}

hsv_table interpolate_hue_sat_map(const dcp_profile& dcp, double weight) {
    const bool has1 = dcp.hue_sat_map1.valid();
    const bool has2 = dcp.hue_sat_map2.valid();
    if (!has1 && !has2) return {};
    if (has1 && !has2) return dcp.hue_sat_map1;
    if (!has1 && has2) return dcp.hue_sat_map2;
    if (dcp.hue_sat_map1.hue_divs != dcp.hue_sat_map2.hue_divs
        || dcp.hue_sat_map1.sat_divs != dcp.hue_sat_map2.sat_divs
        || dcp.hue_sat_map1.val_divs != dcp.hue_sat_map2.val_divs) {
        return weight >= 0.5 ? dcp.hue_sat_map1 : dcp.hue_sat_map2;
    }
    hsv_table blended = dcp.hue_sat_map1;
    const float w1 = static_cast<float>(std::clamp(weight, 0.0, 1.0));
    const float w2 = 1.0f - w1;
    for (size_t i = 0; i < blended.data.size(); ++i) {
        blended.data[i] = dcp.hue_sat_map1.data[i] * w1 + dcp.hue_sat_map2.data[i] * w2;
    }
    return blended;
}

} // namespace

bool load_dcp_file(const char* utf8_path, dcp_profile& out_profile, std::string& error) {
    out_profile = dcp_profile{};
    std::vector<uint8_t> bytes;
    if (!read_file_bytes(utf8_path, bytes, error)) return false;

    const bool le = bytes[0] == 'I' && bytes[1] == 'I';
    const bool be = bytes[0] == 'M' && bytes[1] == 'M';
    if (!le && !be) {
        error = "Not a valid DCP/TIFF byte order header.";
        return false;
    }
    byte_reader reader(bytes, le);
    uint16_t magic = 0;
    uint32_t ifd_offset = 0;
    if (!reader.read_u16(2, magic) || !reader.read_u32(4, ifd_offset)) {
        error = "Truncated DCP header.";
        return false;
    }
    // Adobe DCP uses 0x4352 ("CR"); allow 42 for standard TIFF-based DNG profiles too.
    if (magic != 0x4352 && magic != 42) {
        error = "Unsupported DCP magic number (expected 0x4352 'CR').";
        return false;
    }
    uint16_t entry_count = 0;
    if (!reader.read_u16(ifd_offset, entry_count) || entry_count == 0) {
        error = "DCP IFD0 has no entries.";
        return false;
    }
    const size_t entries_start = static_cast<size_t>(ifd_offset) + 2;
    if (!reader.in_bounds(entries_start, static_cast<size_t>(entry_count) * 12)) {
        error = "DCP IFD0 is truncated.";
        return false;
    }

    int32_t hsm_dims[3] = {0, 0, 0};
    int32_t look_dims[3] = {0, 0, 0};
    int32_t hsm_encoding = 0;
    int32_t look_encoding = 0;
    std::vector<float> hsm_data1, hsm_data2, look_data;

    for (uint16_t idx = 0; idx < entry_count; ++idx) {
        const size_t entry_pos = entries_start + static_cast<size_t>(idx) * 12;
        uint16_t tag = 0, type = 0;
        uint32_t count = 0, value_or_offset = 0;
        if (!reader.read_u16(entry_pos, tag)
            || !reader.read_u16(entry_pos + 2, type)
            || !reader.read_u32(entry_pos + 4, count)
            || !reader.read_u32(entry_pos + 8, value_or_offset)) {
            error = "Malformed DCP IFD entry.";
            return false;
        }
        const size_t elem_size = tiff_type_size(type);
        if (elem_size == 0 || count == 0) continue;
        const size_t total_bytes = static_cast<size_t>(count) * elem_size;
        const size_t data_offset = total_bytes <= 4 ? (entry_pos + 8) : static_cast<size_t>(value_or_offset);
        if (!reader.in_bounds(data_offset, total_bytes)) continue;

        std::vector<double> nums;
        switch (tag) {
        case 50708: read_ascii(reader, count, data_offset, out_profile.unique_camera_model); break;
        case 50936: read_ascii(reader, count, data_offset, out_profile.profile_name); break;
        case 50942: read_ascii(reader, count, data_offset, out_profile.copyright); break;
        case 50778:
            if (read_number_array(reader, type, count, data_offset, nums) && !nums.empty())
                out_profile.illuminant1 = static_cast<int32_t>(std::lround(nums[0]));
            break;
        case 50779:
            if (read_number_array(reader, type, count, data_offset, nums) && !nums.empty())
                out_profile.illuminant2 = static_cast<int32_t>(std::lround(nums[0]));
            break;
        case 50721:
            if (read_number_array(reader, type, count, data_offset, nums)
                && copy_matrix9(nums, out_profile.color_matrix1))
                out_profile.has_color_matrix1 = true;
            break;
        case 50722:
            if (read_number_array(reader, type, count, data_offset, nums)
                && copy_matrix9(nums, out_profile.color_matrix2))
                out_profile.has_color_matrix2 = true;
            break;
        case 50723:
            if (read_number_array(reader, type, count, data_offset, nums)
                && copy_matrix9(nums, out_profile.camera_calibration1))
                out_profile.has_camera_calibration1 = true;
            break;
        case 50724:
            if (read_number_array(reader, type, count, data_offset, nums)
                && copy_matrix9(nums, out_profile.camera_calibration2))
                out_profile.has_camera_calibration2 = true;
            break;
        case 50964:
            if (read_number_array(reader, type, count, data_offset, nums)
                && copy_matrix9(nums, out_profile.forward_matrix1))
                out_profile.has_forward_matrix1 = true;
            break;
        case 50965:
            if (read_number_array(reader, type, count, data_offset, nums)
                && copy_matrix9(nums, out_profile.forward_matrix2))
                out_profile.has_forward_matrix2 = true;
            break;
        case 50937:
            if (read_number_array(reader, type, count, data_offset, nums) && nums.size() >= 3) {
                hsm_dims[0] = static_cast<int32_t>(std::lround(nums[0]));
                hsm_dims[1] = static_cast<int32_t>(std::lround(nums[1]));
                hsm_dims[2] = static_cast<int32_t>(std::lround(nums[2]));
            }
            break;
        case 50938: read_float_array(reader, type, count, data_offset, hsm_data1); break;
        case 50939: read_float_array(reader, type, count, data_offset, hsm_data2); break;
        case 51107:
            if (read_number_array(reader, type, count, data_offset, nums) && !nums.empty())
                hsm_encoding = static_cast<int32_t>(std::lround(nums[0]));
            break;
        case 50981:
            if (read_number_array(reader, type, count, data_offset, nums) && nums.size() >= 3) {
                look_dims[0] = static_cast<int32_t>(std::lround(nums[0]));
                look_dims[1] = static_cast<int32_t>(std::lround(nums[1]));
                look_dims[2] = static_cast<int32_t>(std::lround(nums[2]));
            }
            break;
        case 50982: read_float_array(reader, type, count, data_offset, look_data); break;
        case 51108:
            if (read_number_array(reader, type, count, data_offset, nums) && !nums.empty())
                look_encoding = static_cast<int32_t>(std::lround(nums[0]));
            break;
        case 50940:
            read_float_array(reader, type, count, data_offset, out_profile.tone_curve);
            break;
        case 51109:
            if (read_number_array(reader, type, count, data_offset, nums) && !nums.empty())
                out_profile.baseline_exposure_offset = std::clamp(nums[0], -5.0, 5.0);
            break;
        default:
            break;
        }
    }

    if (hsm_dims[0] > 0 && hsm_dims[1] > 0 && hsm_dims[2] > 0) {
        const size_t expected = static_cast<size_t>(hsm_dims[0]) * hsm_dims[1] * hsm_dims[2] * 3;
        if (hsm_data1.size() == expected) {
            out_profile.hue_sat_map1 = {hsm_dims[0], hsm_dims[1], hsm_dims[2], hsm_encoding, std::move(hsm_data1)};
        }
        if (hsm_data2.size() == expected) {
            out_profile.hue_sat_map2 = {hsm_dims[0], hsm_dims[1], hsm_dims[2], hsm_encoding, std::move(hsm_data2)};
        }
    }
    if (look_dims[0] > 0 && look_dims[1] > 0 && look_dims[2] > 0) {
        const size_t expected = static_cast<size_t>(look_dims[0]) * look_dims[1] * look_dims[2] * 3;
        if (look_data.size() == expected) {
            out_profile.look_table = {look_dims[0], look_dims[1], look_dims[2], look_encoding, std::move(look_data)};
        }
    }

    if (!out_profile.has_color_matrix1 && !out_profile.has_forward_matrix1
        && !out_profile.hue_sat_map1.valid() && !out_profile.look_table.valid()
        && out_profile.tone_curve.size() < 4) {
        error = "DCP profile contains no usable color matrices, HSV tables, or tone curve.";
        return false;
    }
    if (out_profile.illuminant1 == 0) out_profile.illuminant1 = 21; // D65 default
    return true;
}

raw_color_context make_raw_context(const wmi_raw_color_metadata* meta) {
    raw_color_context ctx;
    if (meta == nullptr) return ctx;
    if (meta->as_shot_neutral[0] > 1e-6f && meta->as_shot_neutral[1] > 1e-6f && meta->as_shot_neutral[2] > 1e-6f) {
        ctx.as_shot_neutral = {meta->as_shot_neutral[0], meta->as_shot_neutral[1], meta->as_shot_neutral[2]};
    }
    double norm_sum = 0.0;
    for (int i = 0; i < 9; ++i) {
        ctx.cam_xyz[i] = meta->cam_xyz[i];
        norm_sum += std::abs(meta->cam_xyz[i]);
    }
    ctx.has_cam_xyz = norm_sum > 1e-4;
    for (int s = 0; s < 2; ++s) {
        ctx.dng_illuminant[s] = meta->dng_illuminant[s];
        ctx.has_dng_color_matrix[s] = meta->has_dng_color_matrix[s] != 0;
        ctx.has_dng_forward_matrix[s] = meta->has_dng_forward_matrix[s] != 0;
        for (int i = 0; i < 9; ++i) {
            ctx.dng_color_matrix[s][i] = meta->dng_color_matrix[s][i];
            ctx.dng_forward_matrix[s][i] = meta->dng_forward_matrix[s][i];
        }
    }
    ctx.baseline_exposure = std::isfinite(meta->baseline_exposure) ? meta->baseline_exposure : 0.0;
    ctx.highlight_headroom = (std::isfinite(meta->highlight_headroom) && meta->highlight_headroom > 0.0f)
        ? meta->highlight_headroom : 1.0;
    return ctx;
}

std::array<double, 9> matrix_srgb_to_rec2020() {
    return mul3x3(kXyzD65ToRec2020, kSrgbToXyzD65);
}

std::array<double, 9> matrix_rec2020_to_srgb() {
    return mul3x3(kXyzD65ToSrgb, kRec2020ToXyzD65);
}

std::array<double, 9> matrix_xyz_d50_to_rec2020_d65() {
    const auto d50_to_d65 = bradford_adapt({kD50Xyz[0], kD50Xyz[1], kD50Xyz[2]},
                                           {kD65Xyz[0], kD65Xyz[1], kD65Xyz[2]});
    return mul3x3(kXyzD65ToRec2020, d50_to_d65);
}

std::array<double, 9> matrix_rec2020_d65_to_prophoto_d50() {
    const auto d65_to_d50 = bradford_adapt({kD65Xyz[0], kD65Xyz[1], kD65Xyz[2]},
                                           {kD50Xyz[0], kD50Xyz[1], kD50Xyz[2]});
    return mul3x3(kXyzD50ToProPhoto, mul3x3(d65_to_d50, kRec2020ToXyzD65));
}

std::array<double, 9> matrix_prophoto_d50_to_rec2020_d65() {
    return mul3x3(matrix_xyz_d50_to_rec2020_d65(), kProPhotoToXyzD50);
}

std::array<float, 9> white_balance_matrix_rec2020(float temperature, float tint) {
    if (std::abs(temperature) < 1e-6f && std::abs(tint) < 1e-6f) {
        return {1, 0, 0, 0, 1, 0, 0, 0, 1};
    }
    const double mired = std::clamp(1000000.0 / 6504.0 + static_cast<double>(temperature), 50.0, 400.0);
    const double kelvin = 1000000.0 / mired;
    const double duv = static_cast<double>(tint) * 0.0002;
    const auto target_xy = cct_duv_to_xy(kelvin, duv);
    const std::array<double, 3> target_xyz = {
        target_xy[0] / std::max(1e-6, target_xy[1]),
        1.0,
        (1.0 - target_xy[0] - target_xy[1]) / std::max(1e-6, target_xy[1])
    };
    const auto adapt = bradford_adapt({kD65Xyz[0], kD65Xyz[1], kD65Xyz[2]}, target_xyz);
    const auto rec2020_wb = mul3x3(kXyzD65ToRec2020, mul3x3(adapt, kRec2020ToXyzD65));
    std::array<float, 9> out{};
    for (int i = 0; i < 9; ++i) out[i] = static_cast<float>(rec2020_wb[i]);
    return out;
}

std::array<float, 9> compute_camera_to_rec2020_matrix(
    const dcp_profile* dcp,
    const raw_color_context& raw_ctx,
    float temperature_delta,
    float tint_delta,
    double* out_illuminant_weight) {

    // Build an effective matrix source: prefer DCP -> embedded DNG -> LibRaw cam_xyz -> sRGB fallback.
    bool has_cm1 = false, has_cm2 = false;
    bool has_fm1 = false, has_fm2 = false;
    bool has_cc1 = false, has_cc2 = false;
    int32_t illum1 = 21, illum2 = 0;
    std::array<double, 9> cm1 = kIdentity, cm2 = kIdentity;
    std::array<double, 9> fm1 = kIdentity, fm2 = kIdentity;
    std::array<double, 9> cc1 = kIdentity, cc2 = kIdentity;
    double exposure_gain = 1.0;

    if (dcp != nullptr && (dcp->has_color_matrix1 || dcp->has_forward_matrix1)) {
        has_cm1 = dcp->has_color_matrix1;
        has_cm2 = dcp->has_color_matrix2;
        has_fm1 = dcp->has_forward_matrix1;
        has_fm2 = dcp->has_forward_matrix2;
        has_cc1 = dcp->has_camera_calibration1;
        has_cc2 = dcp->has_camera_calibration2;
        illum1 = dcp->illuminant1 > 0 ? dcp->illuminant1 : 21;
        illum2 = dcp->illuminant2;
        cm1 = dcp->color_matrix1;
        cm2 = dcp->color_matrix2;
        fm1 = dcp->forward_matrix1;
        fm2 = dcp->forward_matrix2;
        cc1 = dcp->camera_calibration1;
        cc2 = dcp->camera_calibration2;
        exposure_gain = std::pow(2.0, dcp->baseline_exposure_offset);
    } else if (raw_ctx.has_dng_color_matrix[0] || raw_ctx.has_dng_forward_matrix[0]) {
        has_cm1 = raw_ctx.has_dng_color_matrix[0];
        has_cm2 = raw_ctx.has_dng_color_matrix[1];
        has_fm1 = raw_ctx.has_dng_forward_matrix[0];
        has_fm2 = raw_ctx.has_dng_forward_matrix[1];
        illum1 = raw_ctx.dng_illuminant[0] > 0 ? raw_ctx.dng_illuminant[0] : 21;
        illum2 = raw_ctx.dng_illuminant[1];
        cm1 = raw_ctx.dng_color_matrix[0];
        cm2 = raw_ctx.dng_color_matrix[1];
        fm1 = raw_ctx.dng_forward_matrix[0];
        fm2 = raw_ctx.dng_forward_matrix[1];
    } else if (raw_ctx.has_cam_xyz) {
        // LibRaw cam_xyz is XYZ_D65 -> Camera RGB (single illuminant D65).
        has_cm1 = true;
        illum1 = 21;
        cm1 = raw_ctx.cam_xyz;
    } else {
        // Fallback: treat input as linear sRGB -> Linear Rec.2020.
        if (out_illuminant_weight != nullptr) *out_illuminant_weight = 1.0;
        const auto wb = white_balance_matrix_rec2020(temperature_delta, tint_delta);
        const auto s2r = matrix_srgb_to_rec2020();
        std::array<double, 9> wb_d{};
        for (int i = 0; i < 9; ++i) wb_d[i] = wb[i];
        const auto m = mul3x3(wb_d, s2r);
        std::array<float, 9> out{};
        for (int i = 0; i < 9; ++i) out[i] = static_cast<float>(m[i]);
        return out;
    }

    // 1. Solve as-shot (kelvin, duv) from as_shot_neutral using ColorMatrix (DNG spec iterative solver).
    double as_shot_kelvin = 5500.0;
    double as_shot_duv = 0.0;
    const bool dual_cm = has_cm1 && has_cm2 && illum1 > 0 && illum2 > 0;
    const bool dual_fm = has_fm1 && has_fm2 && illum1 > 0 && illum2 > 0;

    if (has_cm1) {
        double k = 5500.0;
        for (int iter = 0; iter < 6; ++iter) {
            const double w = dual_cm ? compute_illuminant_weight(k, illum1, illum2) : 1.0;
            const auto cm = dual_cm ? lerp_matrix(cm1, cm2, w) : cm1;
            const auto cc = (has_cc1 && has_cc2 && dual_cm)
                ? lerp_matrix(cc1, cc2, w) : (has_cc1 ? cc1 : kIdentity);
            const auto xyz_to_cam = mul3x3(cc, cm);
            std::array<double, 9> cam_to_xyz{};
            if (!invert3x3(xyz_to_cam, cam_to_xyz)) break;
            const auto xyz = mul3x1(cam_to_xyz, raw_ctx.as_shot_neutral);
            const double sum = xyz[0] + xyz[1] + xyz[2];
            if (sum <= 1e-9) break;
            const double x = xyz[0] / sum;
            const double y = xyz[1] / sum;
            double next_k = k, next_duv = 0.0;
            xy_to_cct_duv(x, y, next_k, next_duv);
            as_shot_kelvin = next_k;
            as_shot_duv = next_duv;
            if (std::abs(next_k - k) < 1.0) break;
            k = next_k;
        }
    }

    // 2. Apply user temperature/tint delta around as-shot white point.
    const double base_mired = 1000000.0 / std::clamp(as_shot_kelvin, 2000.0, 25000.0);
    // Warm (+temperature) increases mired (warmer look => camera interprets scene as warmer / shifts output warmer).
    const double target_mired = std::clamp(base_mired - static_cast<double>(temperature_delta), 40.0, 500.0);
    const double target_kelvin = 1000000.0 / target_mired;
    const double target_duv = as_shot_duv - static_cast<double>(tint_delta) * 0.0002;
    const double weight = (dual_cm || dual_fm)
        ? compute_illuminant_weight(target_kelvin, illum1, illum2) : 1.0;
    if (out_illuminant_weight != nullptr) *out_illuminant_weight = weight;

    const auto cc = (has_cc1 && has_cc2 && (dual_cm || dual_fm))
        ? lerp_matrix(cc1, cc2, weight) : (has_cc1 ? cc1 : kIdentity);
    std::array<double, 9> cc_inv = kIdentity;
    invert3x3(cc, cc_inv);

    // Compute target white XYZ and target camera neutral for (target_kelvin, target_duv).
    const auto target_xy = cct_duv_to_xy(target_kelvin, target_duv);
    const std::array<double, 3> target_xyz = {
        target_xy[0] / std::max(1e-6, target_xy[1]),
        1.0,
        (1.0 - target_xy[0] - target_xy[1]) / std::max(1e-6, target_xy[1])
    };

    const bool has_user_wb = std::abs(temperature_delta) > 1e-6f || std::abs(tint_delta) > 1e-6f;
    std::array<double, 3> target_neutral = raw_ctx.as_shot_neutral;
    if (has_user_wb && has_cm1) {
        const auto cm = dual_cm ? lerp_matrix(cm1, cm2, weight) : cm1;
        const auto cand = mul3x1(mul3x3(cc, cm), target_xyz);
        if (cand[0] > 1e-6 && cand[1] > 1e-6 && cand[2] > 1e-6) {
            const double scale = raw_ctx.as_shot_neutral[1] / cand[1];
            target_neutral = {cand[0] * scale, cand[1] * scale, cand[2] * scale};
        }
    }

    // Remember: input pixels from LibRaw (output_color=0, use_camera_wb=1) are ALREADY
    // white-balanced by 1 / as_shot_neutral, so raw_cam = diag(as_shot_neutral) * cam_wb.
    const auto undo_as_shot = diag3(raw_ctx.as_shot_neutral[0],
                                    raw_ctx.as_shot_neutral[1],
                                    raw_ctx.as_shot_neutral[2]);

    std::array<double, 9> cam_wb_to_xyz_d50 = kIdentity;

    if (has_fm1) {
        // DNG Spec ForwardMatrix path: XYZ_D50 = FM * D * inv(CC) * raw_cam
        const auto fm = dual_fm ? lerp_matrix(fm1, fm2, weight) : fm1;
        const auto ref_neutral = mul3x1(cc_inv, target_neutral);
        const auto d_mat = diag3(
            ref_neutral[0] > 1e-9 ? 1.0 / ref_neutral[0] : 1.0,
            ref_neutral[1] > 1e-9 ? 1.0 / ref_neutral[1] : 1.0,
            ref_neutral[2] > 1e-9 ? 1.0 / ref_neutral[2] : 1.0);
        cam_wb_to_xyz_d50 = mul3x3(fm, mul3x3(d_mat, mul3x3(cc_inv, undo_as_shot)));
    } else if (has_cm1) {
        // ColorMatrix path: XYZ_illum = inv(CC * CM) * raw_cam, then Bradford(white_xyz -> D50)
        const auto cm = dual_cm ? lerp_matrix(cm1, cm2, weight) : cm1;
        std::array<double, 9> cam_to_xyz = kIdentity;
        if (invert3x3(mul3x3(cc, cm), cam_to_xyz)) {
            const auto white_raw = mul3x1(cam_to_xyz, target_neutral);
            const double wy = std::max(1e-6, white_raw[1]);
            const std::array<double, 3> white_norm = {white_raw[0] / wy, 1.0, white_raw[2] / wy};
            const auto adapt = bradford_adapt(white_norm, {kD50Xyz[0], kD50Xyz[1], kD50Xyz[2]});
            // Scale by 1/wy so neutral gray [1, 1, 1] maps cleanly to D50_XYZ (Y=1.0).
            const auto norm_scale = diag3(1.0 / wy, 1.0 / wy, 1.0 / wy);
            cam_wb_to_xyz_d50 = mul3x3(adapt, mul3x3(norm_scale, mul3x3(cam_to_xyz, undo_as_shot)));
        }
    }

    auto cam_wb_to_rec2020 = mul3x3(matrix_xyz_d50_to_rec2020_d65(), cam_wb_to_xyz_d50);

    // If ForwardMatrix was used without ColorMatrix (rare), apply Bradford WB delta directly in Rec.2020.
    if (has_user_wb && !has_cm1) {
        const auto wb = white_balance_matrix_rec2020(temperature_delta, tint_delta);
        std::array<double, 9> wb_d{};
        for (int i = 0; i < 9; ++i) wb_d[i] = wb[i];
        cam_wb_to_rec2020 = mul3x3(wb_d, cam_wb_to_rec2020);
    }

    // Apply baseline exposure offset (from DCP) while keeping neutral luminance anchored.
    std::array<float, 9> result{};
    for (int i = 0; i < 9; ++i) {
        result[i] = static_cast<float>(cam_wb_to_rec2020[i] * exposure_gain);
    }
    return result;
}

bool has_hsv_tables(const dcp_profile& dcp) {
    return dcp.hue_sat_map1.valid() || dcp.hue_sat_map2.valid() || dcp.look_table.valid();
}

std::vector<float> bake_dcp_hsv_lut3d(const dcp_profile& dcp, double illuminant_weight, int size) {
    size = std::clamp(size, 17, 65);
    const hsv_table hsm = interpolate_hue_sat_map(dcp, illuminant_weight);
    const bool has_hsm = hsm.valid();
    const bool has_look = dcp.look_table.valid();

    const auto to_prophoto = matrix_rec2020_d65_to_prophoto_d50();
    const auto to_rec2020 = matrix_prophoto_d50_to_rec2020_d65();

    std::vector<float> lut(static_cast<size_t>(size) * size * size * 3);
    const float inv_max = 1.0f / static_cast<float>(size - 1);

    for (int b = 0; b < size; ++b) {
        const float lb = srgb_eotf(b * inv_max) * kDcpLutHdrRange;
        for (int g = 0; g < size; ++g) {
            const float lg = srgb_eotf(g * inv_max) * kDcpLutHdrRange;
            for (int r = 0; r < size; ++r) {
                const float lr = srgb_eotf(r * inv_max) * kDcpLutHdrRange;
                const auto pp = mul3x1(to_prophoto, {lr, lg, lb});
                float pr = static_cast<float>(pp[0]);
                float pg = static_cast<float>(pp[1]);
                float pb = static_cast<float>(pp[2]);

                if (has_hsm) apply_hsv_table(hsm, pr, pg, pb);
                if (has_look) apply_hsv_table(dcp.look_table, pr, pg, pb);

                const auto rec = mul3x1(to_rec2020, {pr, pg, pb});
                const float or_ = srgb_oetf(static_cast<float>(rec[0]) / kDcpLutHdrRange);
                const float og_ = srgb_oetf(static_cast<float>(rec[1]) / kDcpLutHdrRange);
                const float ob_ = srgb_oetf(static_cast<float>(rec[2]) / kDcpLutHdrRange);

                const size_t offset = (static_cast<size_t>(b) * size * size
                                     + static_cast<size_t>(g) * size
                                     + static_cast<size_t>(r)) * 3;
                lut[offset] = or_;
                lut[offset + 1] = og_;
                lut[offset + 2] = ob_;
            }
        }
    }
    return lut;
}

std::vector<float> sample_tone_curve_1d(const std::vector<float>& points_xy, int samples) {
    samples = std::clamp(samples, 65, 4096);
    std::vector<float> out(static_cast<size_t>(samples));
    std::vector<std::pair<double, double>> pts;
    pts.reserve(points_xy.size() / 2 + 2);
    for (size_t i = 0; i + 1 < points_xy.size(); i += 2) {
        const double x = std::clamp(static_cast<double>(points_xy[i]), 0.0, 1.0);
        const double y = std::clamp(static_cast<double>(points_xy[i + 1]), 0.0, 1.0);
        if (pts.empty() || x > pts.back().first + 1e-7) pts.emplace_back(x, y);
        else pts.back().second = y;
    }
    if (pts.size() < 2) {
        for (int i = 0; i < samples; ++i) out[i] = static_cast<float>(i) / (samples - 1);
        return out;
    }
    if (pts.front().first > 0.0) pts.insert(pts.begin(), {0.0, pts.front().second});
    if (pts.back().first < 1.0) pts.emplace_back(1.0, pts.back().second);

    // Fritsch-Carlson monotone cubic Hermite interpolation (matches Adobe DNG tone curve).
    const size_t n = pts.size();
    std::vector<double> dx(n - 1), slope(n - 1), tangent(n, 0.0);
    for (size_t i = 0; i + 1 < n; ++i) {
        dx[i] = std::max(1e-9, pts[i + 1].first - pts[i].first);
        slope[i] = (pts[i + 1].second - pts[i].second) / dx[i];
    }
    tangent[0] = slope[0];
    tangent[n - 1] = slope[n - 2];
    for (size_t i = 1; i + 1 < n; ++i) {
        if (slope[i - 1] * slope[i] <= 0.0) {
            tangent[i] = 0.0;
        } else {
            const double w1 = 2.0 * dx[i] + dx[i - 1];
            const double w2 = dx[i] + 2.0 * dx[i - 1];
            tangent[i] = (w1 + w2) / (w1 / slope[i - 1] + w2 / slope[i]);
        }
    }

    size_t seg = 0;
    for (int i = 0; i < samples; ++i) {
        const double x = static_cast<double>(i) / (samples - 1);
        while (seg + 2 < n && x > pts[seg + 1].first) ++seg;
        const double h = dx[seg];
        const double t = std::clamp((x - pts[seg].first) / h, 0.0, 1.0);
        const double t2 = t * t;
        const double t3 = t2 * t;
        const double h00 = 2.0 * t3 - 3.0 * t2 + 1.0;
        const double h10 = t3 - 2.0 * t2 + t;
        const double h01 = -2.0 * t3 + 3.0 * t2;
        const double h11 = t3 - t2;
        const double y = h00 * pts[seg].second + h10 * h * tangent[seg]
                       + h01 * pts[seg + 1].second + h11 * h * tangent[seg + 1];
        out[i] = static_cast<float>(std::clamp(y, 0.0, 1.0));
    }
    return out;
}

} // namespace wmi_dcp

wmi_status wmi_probe_dcp(const char* utf8_path, wmi_dcp_info* info) {
    if (utf8_path == nullptr || info == nullptr) return WMI_INVALID_ARGUMENT;
    if (info->struct_size != 0 && info->struct_size < sizeof(wmi_dcp_info))
        return WMI_INVALID_ARGUMENT;
    std::memset(info, 0, sizeof(*info));
    info->struct_size = sizeof(wmi_dcp_info);
    try {
        wmi_dcp::dcp_profile profile;
        std::string error;
        if (!wmi_dcp::load_dcp_file(utf8_path, profile, error)) {
            wmi_set_last_error_internal(error.c_str());
            return WMI_CORRUPTED_INPUT;
        }
        auto copy_str = [](auto& dst, const std::string& src) {
            std::memset(dst, 0, sizeof(dst));
            std::strncpy(dst, src.c_str(), sizeof(dst) - 1);
        };
        copy_str(info->unique_camera_model, profile.unique_camera_model);
        copy_str(info->profile_name, profile.profile_name);
        copy_str(info->copyright, profile.copyright);
        info->has_dual_illuminant = profile.has_dual_illuminant() ? 1 : 0;
        info->has_hue_sat_map = (profile.hue_sat_map1.valid() || profile.hue_sat_map2.valid()) ? 1 : 0;
        info->has_look_table = profile.look_table.valid() ? 1 : 0;
        info->has_tone_curve = profile.tone_curve.size() >= 4 ? 1 : 0;
        return WMI_OK;
    } catch (const std::bad_alloc&) {
        return WMI_OUT_OF_MEMORY;
    } catch (const std::exception& ex) {
        wmi_set_last_error_internal(ex.what());
        return WMI_INTERNAL_ERROR;
    }
}
