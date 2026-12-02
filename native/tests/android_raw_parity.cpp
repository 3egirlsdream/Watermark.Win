#include "watermark_imaging.h"
#include "native_library_identity.h"
#include <dlfcn.h>
#include <cstdio>
#include <cstdint>
#include <cstring>
#include <stdexcept>
#include <string>
#include <vector>

struct Context {
    uint64_t hash = 14695981039346656037ULL;
    uint64_t samples = 0;
    int tiles = 0;
    int cancellationChecks = 0;
    bool cancelled = false;
    std::vector<uint16_t> pixels;
    std::vector<uint8_t> masks;
};
int is_cancelled(void* pointer) {
    auto& context = *static_cast<Context*>(pointer);
    ++context.cancellationChecks;
    return context.cancelled ? 1 : 0;
}
wmi_status tile(void* pointer, int32_t row, int32_t rows, int32_t width, int32_t channels,
                const uint16_t* samples, const uint8_t* mask) {
    auto& context = *static_cast<Context*>(pointer);
    if (row < 0 || rows <= 0 || width <= 0 || channels != 4 || !samples) return WMI_INVALID_ARGUMENT;
    const auto count = static_cast<size_t>(rows) * width * channels;
    context.pixels.insert(context.pixels.end(), samples, samples + count);
    if (mask) context.masks.insert(context.masks.end(), mask, mask + static_cast<size_t>(rows) * width);
    for (size_t index = 0; index < count; ++index) {
        context.hash ^= samples[index] & 255; context.hash *= 1099511628211ULL;
        context.hash ^= samples[index] >> 8; context.hash *= 1099511628211ULL;
    }
    if (mask) for (size_t index = 0; index < static_cast<size_t>(rows) * width; ++index) {
        context.hash ^= mask[index]; context.hash *= 1099511628211ULL;
    }
    context.samples += count;
    ++context.tiles;
    return WMI_OK;
}
struct Result { wmi_raw_info info; Context context; };
Result decode(const char* libraryPath, const char* source) {
    auto* library = dlopen(libraryPath, RTLD_NOW | RTLD_LOCAL);
    if (!library) throw std::runtime_error(dlerror());
    const auto probe = reinterpret_cast<decltype(&wmi_probe_raw)>(dlsym(library, "wmi_probe_raw"));
    const auto decode = reinterpret_cast<decltype(&wmi_decode_raw_rgb16)>(dlsym(library, "wmi_decode_raw_rgb16"));
    const auto version = reinterpret_cast<decltype(&wmi_get_abi_version)>(dlsym(library, "wmi_get_abi_version"));
    if (!probe || !decode || !version || version() != 4) throw std::runtime_error("Expected native imaging ABI 4.");
    verify_library_identity(libraryPath, version);
    Result result{};
    if (probe(source, &result.info) != WMI_OK) throw std::runtime_error("RAW probe failed.");
    wmi_decode_options options{32, 1, 1, 3, 1.25f, 512};
    wmi_callbacks callbacks{&result.context, is_cancelled, nullptr};
    if (decode(source, &options, tile, &callbacks) != WMI_OK || result.context.tiles == 0
        || result.context.samples == 0 || result.context.cancellationChecks == 0)
        throw std::runtime_error("RAW decode or callback failed.");
    Context cancelled; cancelled.cancelled = true;
    wmi_callbacks cancellation{&cancelled, is_cancelled, nullptr};
    if (decode(source, &options, tile, &cancellation) != WMI_CANCELLED || cancelled.tiles != 0
        || cancelled.cancellationChecks == 0) throw std::runtime_error("RAW cancellation failed.");
    dlclose(library);
    return result;
}
int main(int argc, char** argv) {
    try {
        if (argc < 4) throw std::runtime_error("Usage: android_raw_parity OLD.so NEW.so RAW... (use --smoke instead of OLD.so for 16KB runtime)");
        const bool smoke = std::strcmp(argv[1], "--smoke") == 0;
        for (int index = 3; index < argc; ++index) {
            auto current = decode(argv[2], argv[index]);
            if (!smoke) {
                const auto previous = decode(argv[1], argv[index]);
                if (current.info.width != previous.info.width || current.info.height != previous.info.height
                    || current.info.orientation != previous.info.orientation || std::strcmp(current.info.model, previous.info.model)
                    || current.context.hash != previous.context.hash || current.context.samples != previous.context.samples
                    || current.context.pixels != previous.context.pixels || current.context.masks != previous.context.masks
                    || current.context.tiles != previous.context.tiles)
                    throw std::runtime_error(std::string("RAW pixels or metadata differ: ") + argv[index]);
            }
            std::printf("PASS %s size=%dx%d orientation=%d tiles=%d samples=%llu hash=%016llx cancellation=passed mode=%s\n",
                argv[index], current.info.width, current.info.height, current.info.orientation, current.context.tiles,
                static_cast<unsigned long long>(current.context.samples), static_cast<unsigned long long>(current.context.hash),
                smoke ? "16kb-runtime" : "original-byte-parity");
        }
        return 0;
    } catch (const std::exception& error) { std::fprintf(stderr, "%s\n", error.what()); return 1; }
}
