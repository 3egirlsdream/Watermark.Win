#pragma once
#include <dlfcn.h>
#include <limits.h>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <stdexcept>

// Identical SONAMEs must not make a parity test compare one loaded image to
// itself. Verify the real file that owns the dynamically resolved API symbol.
template<typename T> void verify_library_identity(const char* requested, T symbol) {
    Dl_info owner{};
    char expected[PATH_MAX], actual[PATH_MAX];
    if (!realpath(requested, expected) || !dladdr(reinterpret_cast<void*>(symbol), &owner)
        || !owner.dli_fname || !realpath(owner.dli_fname, actual) || std::strcmp(expected, actual))
        throw std::runtime_error("Resolved native API belongs to a different library file.");
    std::printf("LIBRARY %s\n", actual);
}
