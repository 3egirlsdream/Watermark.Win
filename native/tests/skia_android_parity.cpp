// Compare the original and rebuilt Android engines in the same device process.
// The same font and API calls must produce identical pixels and encoded bytes.
#include "include/c/sk_canvas.h"
#include "include/c/sk_colorspace.h"
#include "include/c/sk_data.h"
#include "include/c/sk_font.h"
#include "include/c/sk_general.h"
#include "include/c/sk_image.h"
#include "include/c/sk_paint.h"
#include "include/c/sk_surface.h"
#include "include/c/sk_typeface.h"
#include "native_library_identity.h"
#include <dlfcn.h>
#include <cstdio>
#include <cstdint>
#include <cstring>
#include <stdexcept>
#include <string>
#include <vector>

template<typename T> T load(void* library, const char* name) {
    auto value = reinterpret_cast<T>(dlsym(library, name));
    if (!value) throw std::runtime_error(std::string("Missing native API: ") + name);
    return value;
}
struct Result { std::string name; std::vector<uint8_t> bytes; };
uint64_t hash(const std::vector<uint8_t>& bytes) {
    uint64_t value = 14695981039346656037ULL;
    for (auto byte : bytes) { value ^= byte; value *= 1099511628211ULL; }
    return value;
}
std::vector<Result> render(const char* path, const char* fontPath) {
    auto* library = dlopen(path, RTLD_NOW | RTLD_LOCAL);
    if (!library) throw std::runtime_error(dlerror());
#define API(name) const auto name = load<decltype(&::name)>(library, #name)
    API(sk_version_get_milestone); API(sk_version_get_increment);
    API(sk_colorspace_new_srgb); API(sk_colorspace_unref);
    API(sk_surface_new_raster); API(sk_surface_get_canvas); API(sk_surface_read_pixels);
    API(sk_surface_new_image_snapshot); API(sk_surface_unref);
    API(sk_canvas_clear); API(sk_canvas_draw_round_rect); API(sk_canvas_draw_circle);
    API(sk_canvas_draw_simple_text); API(sk_canvas_save); API(sk_canvas_restore);
    API(sk_canvas_translate); API(sk_canvas_rotate_degrees); API(sk_canvas_scale);
    API(sk_canvas_clip_rect_with_operation); API(sk_canvas_draw_rect);
    API(sk_paint_new); API(sk_paint_delete); API(sk_paint_set_antialias);
    API(sk_paint_set_color); API(sk_paint_set_style); API(sk_paint_set_stroke_width);
    API(sk_typeface_create_from_file); API(sk_typeface_unref);
    API(sk_font_new_with_values); API(sk_font_delete); API(sk_font_set_subpixel); API(sk_font_measure_text);
    API(sk_image_encode_specific); API(sk_image_new_from_encoded); API(sk_image_read_pixels); API(sk_image_unref);
    API(sk_data_get_size); API(sk_data_get_data); API(sk_data_unref);
#undef API
    if (sk_version_get_milestone() != 88 || sk_version_get_increment() != 1)
        throw std::runtime_error("The original 88.1 managed/native ABI is required.");
    verify_library_identity(path, sk_version_get_milestone);
    auto* colorspace = sk_colorspace_new_srgb();
    sk_imageinfo_t info{colorspace, 192, 128, RGBA_8888_SK_COLORTYPE, PREMUL_SK_ALPHATYPE};
    auto* surface = sk_surface_new_raster(&info, 0, nullptr);
    if (!surface) throw std::runtime_error("Cannot create raster surface.");
    auto* canvas = sk_surface_get_canvas(surface);
    auto* paint = sk_paint_new();
    sk_paint_set_antialias(paint, true);
    std::vector<Result> results;
    auto snapshot = [&](const char* name) {
        Result result{name, std::vector<uint8_t>(info.width * info.height * 4)};
        if (!sk_surface_read_pixels(surface, &info, result.bytes.data(), info.width * 4, 0, 0))
            throw std::runtime_error("Cannot read raster pixels.");
        results.push_back(std::move(result));
    };
    sk_canvas_clear(canvas, 0xfff6f5f8);
    sk_rect_t panel{7.25f, 9.5f, 184.75f, 118.5f};
    sk_paint_set_color(paint, 0xcc597ded);
    sk_canvas_draw_round_rect(canvas, &panel, 11.5f, 11.5f, paint);
    sk_paint_set_color(paint, 0x77ff9d29);
    sk_canvas_draw_circle(canvas, 81.25f, 59.75f, 37.5f, paint);
    sk_paint_set_style(paint, STROKE_SK_PAINT_STYLE);
    sk_paint_set_stroke_width(paint, 1.25f);
    sk_paint_set_color(paint, 0xff25252b);
    sk_canvas_draw_round_rect(canvas, &panel, 11.5f, 11.5f, paint);
    snapshot("rounded-panels-alpha-stroke");
    sk_paint_set_style(paint, FILL_SK_PAINT_STYLE);
    auto* typeface = sk_typeface_create_from_file(fontPath, 0);
    if (!typeface) throw std::runtime_error("The committed test font must be loaded from file.");
    auto* font = sk_font_new_with_values(typeface, 21.5f, 1, 0);
    sk_font_set_subpixel(font, true);
    const char* text = u8"Watermark 轻影";
    const auto advance = sk_font_measure_text(font, text, std::strlen(text), UTF8_SK_TEXT_ENCODING, nullptr, paint);
    if (!(advance > 0)) throw std::runtime_error("Invalid font metrics.");
    sk_canvas_draw_simple_text(canvas, text, std::strlen(text), UTF8_SK_TEXT_ENCODING, (info.width - advance) / 2, 78.25f, font, paint);
    snapshot("centered-latin-cjk-font");
    sk_canvas_save(canvas);
    sk_rect_t clip{22.5f, 14.5f, 163.5f, 114.5f};
    sk_canvas_clip_rect_with_operation(canvas, &clip, INTERSECT_SK_CLIPOP, true);
    sk_canvas_translate(canvas, 91.5f, 53.25f);
    sk_canvas_rotate_degrees(canvas, 23.5f);
    sk_canvas_scale(canvas, 1.25f, .75f);
    sk_rect_t rectangle{-73.25f, -18.5f, 39.25f, 22.5f};
    sk_paint_set_color(paint, 0x997f37ed);
    sk_canvas_draw_rect(canvas, &rectangle, paint);
    sk_canvas_restore(canvas);
    snapshot("fractional-clip-transform");
    auto* image = sk_surface_new_image_snapshot(surface);
    for (auto format : {PNG_SK_ENCODED_FORMAT, JPEG_SK_ENCODED_FORMAT}) {
        auto* data = sk_image_encode_specific(image, format, 95);
        if (!data || sk_data_get_size(data) == 0) throw std::runtime_error("Image encoder returned no data.");
        const auto* first = static_cast<const uint8_t*>(sk_data_get_data(data));
        results.push_back({format == PNG_SK_ENCODED_FORMAT ? "png-bytes" : "jpeg-bytes", {first, first + sk_data_get_size(data)}});
        auto* decoded = sk_image_new_from_encoded(data);
        Result pixels{format == PNG_SK_ENCODED_FORMAT ? "png-decoded-pixels" : "jpeg-decoded-pixels", std::vector<uint8_t>(192 * 128 * 4)};
        if (!decoded || !sk_image_read_pixels(decoded, &info, pixels.bytes.data(), info.width * 4, 0, 0, DISALLOW_SK_IMAGE_CACHING_HINT))
            throw std::runtime_error("Image decoder failed.");
        results.push_back(std::move(pixels));
        sk_image_unref(decoded); sk_data_unref(data);
    }
    sk_image_unref(image); sk_font_delete(font); sk_typeface_unref(typeface);
    sk_paint_delete(paint); sk_surface_unref(surface); sk_colorspace_unref(colorspace);
    dlclose(library);
    return results;
}
int main(int argc, char** argv) {
    try {
        if (argc != 4) throw std::runtime_error("Usage: skia_android_parity OLD.so NEW.so FONT.ttf (use --smoke instead of OLD.so for a runtime smoke)");
        const bool smoke = std::strcmp(argv[1], "--smoke") == 0;
        const auto current = render(argv[2], argv[3]);
        const auto previous = smoke ? std::vector<Result>{} : render(argv[1], argv[3]);
        if (!smoke && previous.size() != current.size()) throw std::runtime_error("Case count differs.");
        for (size_t index = 0; index < current.size(); ++index) {
            const auto& result = current[index];
            if (!smoke && (result.name != previous[index].name || result.bytes != previous[index].bytes))
                throw std::runtime_error("Engine output differs: " + result.name);
            std::printf("PASS %s bytes=%zu hash=%016llx mode=%s\n", result.name.c_str(), result.bytes.size(),
                static_cast<unsigned long long>(hash(result.bytes)), smoke ? "16kb-runtime" : "original-byte-parity");
        }
        return 0;
    } catch (const std::exception& error) { std::fprintf(stderr, "%s\n", error.what()); return 1; }
}
