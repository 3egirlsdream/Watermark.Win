#pragma once

#include <windows.h>
#include <atomic>
#include <filesystem>
#include <functional>
#include <string>

namespace updater {
namespace fs = std::filesystem;

struct Options {
    fs::path directory;
    std::wstring version;
    DWORD appProcess = 0;
    bool elevate = false;
    bool quiet = false;
};

struct Progress {
    std::wstring message;
    int percent = -1;
    bool installing = false;
};

struct Failure { std::wstring message; };
struct Cancelled {};

using Report = std::function<void(Progress)>;
fs::path DefaultDirectory();
void Install(const Options& options, const Report& report, const std::atomic_bool& cancelled);
void Log(const std::wstring& message);
}
