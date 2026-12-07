#include "Updater.h"
#include "ReleaseConfig.h"
#include <bcrypt.h>
#include <tlhelp32.h>
#include <winhttp.h>
#include <winrt/Windows.Data.Json.h>
#include <array>
#include <cstdio>
#include <fstream>
#include <vector>

namespace updater {
namespace {
constexpr wchar_t appFile[] = L"Watermark.Win.exe";
constexpr size_t maxMetadata = 64 * 1024;
constexpr uint64_t maxArchive = 1024ull * 1024 * 1024;

struct Handle {
    HANDLE value;
    ~Handle() { if (value && value != INVALID_HANDLE_VALUE) CloseHandle(value); }
};

struct HttpHandle {
    HINTERNET value;
    ~HttpHandle() { if (value) WinHttpCloseHandle(value); }
};

struct Scratch {
    fs::path path;
    bool preserve = false;
    ~Scratch() {
        if (!preserve) { std::error_code ignored; fs::remove_all(path, ignored); }
    }
};

void Require(bool condition, const wchar_t* message) {
    if (!condition) throw Failure{message};
}

struct Cancellation {
    const std::atomic_bool& requested;
    HANDLE app = nullptr;
};

bool IsCancelled(const Cancellation& cancellation) {
    return cancellation.requested || (cancellation.app &&
        WaitForSingleObject(cancellation.app, 0) == WAIT_OBJECT_0);
}

void CheckCancel(const Cancellation& cancellation) {
    if (IsCancelled(cancellation)) throw Cancelled{};
}

fs::path NewDirectory(const fs::path& parent) {
    GUID id{};
    Require(SUCCEEDED(CoCreateGuid(&id)), L"无法创建临时目录。");
    wchar_t name[40]{};
    StringFromGUID2(id, name, ARRAYSIZE(name));
    auto path = parent / (std::wstring(L".litograph-") + name);
    Require(fs::create_directory(path), L"无法创建临时目录。");
    return path;
}

class Download {
    HttpHandle session_{WinHttpOpen(L"Litograph Windows Updater/1.0",
        WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0)};
    HttpHandle connection_{nullptr};
    HttpHandle request_{nullptr};
    const Cancellation& cancellation_;

public:
    Download(const std::wstring& url, const Cancellation& cancellation) : cancellation_(cancellation) {
        CheckCancel(cancellation_);
        Require(session_.value != nullptr, L"无法初始化网络连接。");
        WinHttpSetTimeouts(session_.value, 15000, 15000, 15000, 15000);
        URL_COMPONENTS parts{sizeof(parts)};
        parts.dwHostNameLength = parts.dwUrlPathLength = parts.dwExtraInfoLength = DWORD(-1);
        Require(WinHttpCrackUrl(url.c_str(), 0, 0, &parts), L"更新地址无效。");
        std::wstring host(parts.lpszHostName, parts.dwHostNameLength);
        Require(parts.nScheme == INTERNET_SCHEME_HTTPS ||
            (allowLoopback && parts.nScheme == INTERNET_SCHEME_HTTP && host == L"127.0.0.1"),
            L"更新地址必须使用 HTTPS。");
        std::wstring target(parts.lpszUrlPath, parts.dwUrlPathLength);
        if (parts.dwExtraInfoLength) target.append(parts.lpszExtraInfo, parts.dwExtraInfoLength);
        connection_.value = WinHttpConnect(session_.value, host.c_str(), parts.nPort, 0);
        Require(connection_.value != nullptr, L"无法连接更新服务器。");
        request_.value = WinHttpOpenRequest(connection_.value, L"GET", target.c_str(), nullptr,
            WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES,
            parts.nScheme == INTERNET_SCHEME_HTTPS ? WINHTTP_FLAG_SECURE : 0);
        Require(request_.value != nullptr, L"无法建立更新请求。");
        DWORD policy = WINHTTP_OPTION_REDIRECT_POLICY_NEVER;
        Require(WinHttpSetOption(request_.value, WINHTTP_OPTION_REDIRECT_POLICY, &policy, sizeof(policy)),
            L"无法配置更新请求。");
        const auto sent = WinHttpSendRequest(request_.value, WINHTTP_NO_ADDITIONAL_HEADERS, 0, nullptr, 0, 0, 0);
        CheckCancel(cancellation_);
        const auto received = sent && WinHttpReceiveResponse(request_.value, nullptr);
        CheckCancel(cancellation_);
        Require(received, L"无法连接更新服务器，请检查网络后重试。");
        DWORD status = 0;
        DWORD size = sizeof(status);
        Require(WinHttpQueryHeaders(request_.value, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
            WINHTTP_HEADER_NAME_BY_INDEX, &status, &size, WINHTTP_NO_HEADER_INDEX) && status == 200,
            L"服务器暂时无法提供更新文件，请稍后重试。");
    }

    uint64_t Length() const {
        DWORD length = 0;
        DWORD size = sizeof(length);
        if (WinHttpQueryHeaders(request_.value, WINHTTP_QUERY_CONTENT_LENGTH | WINHTTP_QUERY_FLAG_NUMBER,
            WINHTTP_HEADER_NAME_BY_INDEX, &length, &size, WINHTTP_NO_HEADER_INDEX)) return length;
        return 0;
    }

    DWORD Read(char* bytes, DWORD capacity) const {
        CheckCancel(cancellation_);
        DWORD read = 0;
        const auto received = WinHttpReadData(request_.value, bytes, capacity, &read);
        CheckCancel(cancellation_);
        Require(received, L"下载连接已中断，请重试。");
        return read;
    }
};

std::string FetchText(const std::wstring& url, const Cancellation& cancelled) {
    Download download(url, cancelled);
    std::string text;
    std::array<char, 4096> buffer{};
    while (auto read = download.Read(buffer.data(), DWORD(buffer.size()))) {
        Require(text.size() + read <= maxMetadata, L"更新渠道响应过大。");
        text.append(buffer.data(), read);
    }
    return text;
}

uint64_t ParseVersion(const std::wstring& text) {
    uint64_t result = 0;
    size_t start = 0;
    for (int part = 0; part < 3; ++part) {
        const size_t end = text.find(L'.', start);
        const size_t stop = end == text.npos ? text.size() : end;
        Require(stop > start && stop - start <= 5 && (part != 2) == (end != text.npos), L"更新版本无效。");
        unsigned number = 0;
        for (size_t i = start; i < stop; ++i) {
            Require(text[i] >= L'0' && text[i] <= L'9', L"更新版本无效。");
            number = number * 10 + text[i] - L'0';
        }
        Require(number <= 65535, L"更新版本无效。");
        result = (result << 16) + number;
        start = stop + 1;
    }
    return result << 16;
}

uint64_t FileVersion(const fs::path& path) {
    DWORD ignored = 0;
    const DWORD size = GetFileVersionInfoSizeW(path.c_str(), &ignored);
    if (!size) return 0;
    std::vector<char> bytes(size);
    VS_FIXEDFILEINFO* info = nullptr;
    UINT length = 0;
    if (!GetFileVersionInfoW(path.c_str(), 0, size, bytes.data()) ||
        !VerQueryValueW(bytes.data(), L"\\", reinterpret_cast<void**>(&info), &length) ||
        length < sizeof(*info)) return 0;
    return (uint64_t(info->dwFileVersionMS) << 32) | info->dwFileVersionLS;
}

std::wstring ArchiveUrl(const std::wstring& version) {
    return std::wstring(cdn) + L"/releases/windows/Litograph-Windows-" + version + L".zip";
}

std::wstring AvailableVersion(const Cancellation& cancelled) {
    auto text = FetchText(feed, cancelled);
    if (text.starts_with("\xef\xbb\xbf")) text.erase(0, 3);
    winrt::Windows::Data::Json::JsonObject response{nullptr};
    Require(winrt::Windows::Data::Json::JsonObject::TryParse(winrt::to_hstring(text), response) &&
        response.GetNamedBoolean(L"success", false), L"读取 Litograph 更新渠道失败。");
    auto data = response.GetNamedObject(L"data");
    std::wstring version(data.GetNamedString(L"VERSION"));
    ParseVersion(version);
    Require(data.GetNamedString(L"CLIENT") == L"WatermarkV3" &&
        std::wstring(data.GetNamedString(L"PATH")) == ArchiveUrl(version), L"Litograph 更新渠道返回了无效的下载地址。");
    return version;
}

std::string ExpectedHash(const std::wstring& url, const Cancellation& cancelled) {
    const auto text = FetchText(url + L".sha256", cancelled);
    const auto first = text.find_first_not_of(" \r\n\t");
    const auto last = text.find_last_not_of(" \r\n\t");
    Require(first != text.npos && last - first + 1 == 64, L"更新包校验值无效。");
    auto hash = text.substr(first, 64);
    for (auto& ch : hash) {
        if (ch >= 'A' && ch <= 'F') ch += 'a' - 'A';
        Require((ch >= 'a' && ch <= 'f') || (ch >= '0' && ch <= '9'), L"更新包校验值无效。");
    }
    return hash;
}

std::wstring FormatBytes(uint64_t bytes) {
    wchar_t buffer[32]{};
    if (bytes >= 1024ull * 1024ull) {
        swprintf_s(buffer, L"%.1f MB", double(bytes) / (1024.0 * 1024.0));
    } else if (bytes >= 1024ull) {
        swprintf_s(buffer, L"%.0f KB", double(bytes) / 1024.0);
    } else {
        swprintf_s(buffer, L"%llu B", static_cast<unsigned long long>(bytes));
    }
    return buffer;
}

void FetchArchive(const std::wstring& url, const fs::path& file, const std::string& expected,
                  const std::wstring& version, const Report& report, const Cancellation& cancelled) {
    Download download(url, cancelled);
    const auto total = download.Length();
    Require(total <= maxArchive, L"更新包超过允许的大小。");
    std::ofstream output(file, std::ios::binary);
    Require(bool(output), L"无法在临时目录创建更新包。");

    struct Hash {
        BCRYPT_HASH_HANDLE value = nullptr;
        ~Hash() { if (value) BCryptDestroyHash(value); }
    } hash;
    Require(BCryptCreateHash(BCRYPT_SHA256_ALG_HANDLE, &hash.value, nullptr, 0, nullptr, 0, 0) >= 0,
        L"无法初始化 SHA-256 校验。");
    std::array<char, 65536> bytes{};
    uint64_t received = 0;
    uint64_t lastReportedBytes = 0;
    int last = -2;
    for (;;) {
        const auto count = download.Read(bytes.data(), DWORD(bytes.size()));
        if (!count) break;
        received += count;
        Require(received <= maxArchive, L"更新包超过允许的大小。");
        output.write(bytes.data(), count);
        Require(bool(output), L"无法保存下载的更新包，请检查磁盘空间。");
        Require(BCryptHashData(hash.value, reinterpret_cast<PUCHAR>(bytes.data()), count, 0) >= 0,
            L"无法校验更新包。");
        const int percent = total ? int((std::min)(100ull, received * 100 / total)) : -1;
        const bool shouldReport = total
            ? (percent != last || received - lastReportedBytes >= 262144)
            : (received - lastReportedBytes >= 262144 || last == -2);
        if (shouldReport) {
            const auto message = total
                ? L"正在下载更新包 · " + FormatBytes(received) + L" / " + FormatBytes(total)
                : L"正在下载更新包 · " + FormatBytes(received);
            report({message, percent < 0 ? -1 : (10 + percent * 72 / 100), false, Stage::Downloading, version});
            last = percent;
            lastReportedBytes = received;
        }
    }
    output.close();
    Require(bool(output) && received > 0 && (!total || received == total), L"更新包下载不完整。");
    report({L"正在校验更新包完整性...", 85, false, Stage::Verifying, version});
    std::array<UCHAR, 32> digest{};
    Require(BCryptFinishHash(hash.value, digest.data(), DWORD(digest.size()), 0) >= 0, L"无法校验更新包。");
    std::string actual;
    for (auto byte : digest) {
        actual += "0123456789abcdef"[byte >> 4];
        actual += "0123456789abcdef"[byte & 15];
    }
    Require(actual == expected, L"更新包 SHA-256 校验失败，原安装未更改。");
}

void Extract(const fs::path& archive, const fs::path& stage, const Cancellation& cancelled) {
    CheckCancel(cancelled);
    wchar_t system[MAX_PATH]{};
    Require(GetSystemDirectoryW(system, ARRAYSIZE(system)) > 0, L"无法定位 Windows 系统目录。");
    const auto tar = fs::path(system) / L"tar.exe";
    std::wstring command = L"\"" + tar.wstring() + L"\" -xf \"" + archive.wstring() + L"\" -C \"" + stage.wstring() + L"\"";
    STARTUPINFOW info{sizeof(info)};
    PROCESS_INFORMATION child{};
    Require(CreateProcessW(tar.c_str(), command.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW,
        nullptr, nullptr, &info, &child), L"无法启动 Windows 自带的 ZIP 解压工具。");
    Handle process{child.hProcess};
    Handle thread{child.hThread};
    while (WaitForSingleObject(process.value, 100) == WAIT_TIMEOUT) {
        if (IsCancelled(cancelled)) {
            TerminateProcess(process.value, ERROR_CANCELLED);
            WaitForSingleObject(process.value, INFINITE);
            throw Cancelled{};
        }
    }
    DWORD code = 1;
    Require(GetExitCodeProcess(process.value, &code) && code == 0, L"解压失败，请检查磁盘空间后重试。");
}

bool IsReparsePoint(const fs::path& path) {
    const DWORD attributes = GetFileAttributesW(path.c_str());
    return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_REPARSE_POINT);
}

void EnsureDirectory(const fs::path& path) {
    if (!path.has_relative_path()) return;
    EnsureDirectory(path.parent_path());
    Require(!IsReparsePoint(path), L"安装目录包含重解析点，请选择实际目录。");
    if (!fs::is_directory(path)) fs::create_directory(path);
}

struct Replacement {
    fs::path relative;
    bool saved = false;
    bool copying = false;
};

void Apply(const fs::path& stage, const fs::path& destination, const Report& report) {
    EnsureDirectory(destination);
    Scratch backup{NewDirectory(destination)};
    std::vector<Replacement> files;
    for (const auto& entry : fs::recursive_directory_iterator(stage)) {
        Require(!IsReparsePoint(entry.path()), L"更新包包含不支持的链接。");
        if (entry.is_directory()) continue;
        Require(entry.is_regular_file(), L"更新包包含不支持的文件。");
        files.push_back({entry.path().lexically_relative(stage)});
    }
    try {
        const size_t totalFiles = files.size();
        size_t copied = 0;
        int lastPercent = 93;
        for (auto& file : files) {
            const auto target = destination / file.relative;
            EnsureDirectory(target.parent_path());
            Require(!IsReparsePoint(target), L"安装文件包含不支持的链接。");
            if (fs::exists(target)) {
                Require(fs::is_regular_file(target), L"安装目录中已有同名文件夹。");
                const auto original = backup.path / file.relative;
                fs::create_directories(original.parent_path());
                fs::rename(target, original);
                file.saved = true;
            }
            file.copying = true;
            fs::copy_file(stage / file.relative, target);
            ++copied;
            if (totalFiles > 0) {
                const int percent = 93 + int(copied * 6 / totalFiles);
                if (percent != lastPercent) {
                    report({L"正在写入程序文件...", percent, true, Stage::Installing, {}});
                    lastPercent = percent;
                }
            }
        }
    } catch (...) {
        report({L"安装未完成，正在恢复原文件...", 93, true, Stage::Installing, {}});
        std::error_code error;
        for (auto it = files.rbegin(); it != files.rend(); ++it) {
            const auto target = destination / it->relative;
            if (it->copying) {
                fs::remove(target, error);
                if (error) backup.preserve = true;
            }
            if (it->saved) {
                fs::rename(backup.path / it->relative, target, error);
                if (error) backup.preserve = true;
            }
        }
        if (backup.preserve) throw Failure{L"部分文件无法自动恢复。原文件备份保留在：\n" + backup.path.wstring()};
        throw;
    }
}

BOOL CALLBACK RequestClose(HWND window, LPARAM process) {
    DWORD owner = 0;
    GetWindowThreadProcessId(window, &owner);
    if (owner == DWORD(process) && IsWindowVisible(window) && !GetWindow(window, GW_OWNER))
        PostMessageW(window, WM_CLOSE, 0, 0);
    return TRUE;
}

bool MatchesInstalledApp(HANDLE app, const fs::path& executable) {
    std::wstring image(32768, L'\0');
    DWORD length = DWORD(image.size());
    if (!QueryFullProcessImageNameW(app, 0, image.data(), &length)) return false;
    image.resize(length);
    std::error_code error;
    return fs::equivalent(image, executable, error);
}

void WaitForApp(DWORD pid, const fs::path& executable, const Report& report,
                const Cancellation& cancelled, bool required) {
    Handle app{OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid)};
    if (!app.value && (!required || GetLastError() == ERROR_INVALID_PARAMETER)) return;
    Require(app.value != nullptr, L"无法等待 Litograph 退出，请关闭 Litograph 后重试。");
    if (WaitForSingleObject(app.value, 0) == WAIT_OBJECT_0) return;
    const bool matches = MatchesInstalledApp(app.value, executable);
    if (!matches && !required) return;
    Require(matches, L"正在运行的 Litograph 与目标目录不匹配。");
    CheckCancel(cancelled);
    report({L"等待 Litograph 关闭，请先保存当前工作...", 91, false, Stage::Installing, {}});
    EnumWindows(RequestClose, pid);
    for (int attempt = 0; attempt < 1200; ++attempt) {
        CheckCancel(cancelled);
        if (WaitForSingleObject(app.value, 100) == WAIT_OBJECT_0) return;
    }
    throw Failure{L"Litograph 仍在运行，请关闭后重试。"};
}

void WaitForInstalledApps(const Options& options, const fs::path& executable, const Report& report,
                          const Cancellation& cancelled) {
    if (options.appProcess) WaitForApp(options.appProcess, executable, report, cancelled, true);
    Handle snapshot{CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0)};
    Require(snapshot.value != INVALID_HANDLE_VALUE, L"无法检查 Litograph 是否正在运行。");
    PROCESSENTRY32W entry{sizeof(entry)};
    if (!Process32FirstW(snapshot.value, &entry)) return;
    do {
        if (entry.th32ProcessID != options.appProcess && _wcsicmp(entry.szExeFile, appFile) == 0)
            WaitForApp(entry.th32ProcessID, executable, report, cancelled, false);
    } while (Process32NextW(snapshot.value, &entry));
}
}

fs::path DefaultDirectory() {
    std::wstring module(32768, L'\0');
    module.resize(GetModuleFileNameW(nullptr, module.data(), DWORD(module.size())));
    Require(!module.empty(), L"无法定位安装器目录。");
    return fs::path(module).parent_path();
}

void Log(const std::wstring& message) {
    OutputDebugStringW((message + L"\n").c_str());
}

void Install(const Options& options, const Report& report, const std::atomic_bool& cancelled) {
    winrt::init_apartment();
    const auto destination = fs::absolute(options.directory).lexically_normal();
    Require(destination.has_relative_path(), L"请选择一个安装文件夹。");
    const auto executable = destination / appFile;
    Handle app{options.appProcess ? OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, options.appProcess) : nullptr};
    if (options.appProcess && !app.value) {
        if (GetLastError() == ERROR_INVALID_PARAMETER) throw Cancelled{};
        throw Failure{L"无法监视发起更新的 Litograph 进程。"};
    }
    const Cancellation preparing{cancelled, app.value};
    CheckCancel(preparing);
    Require(!app.value || MatchesInstalledApp(app.value, executable), L"正在运行的 Litograph 与目标目录不匹配。");
    report({L"正在获取版本信息...", -1, false, Stage::Preparing, options.version});
    const auto version = options.version.empty() ? AvailableVersion(preparing) : options.version;
    const auto expected = ParseVersion(version);
    Require(FileVersion(destination / appFile) <= expected, L"此目录已安装更高版本的 Litograph。");
    report({L"正在连接下载服务器...", 8, false, Stage::Downloading, version});
    const auto url = ArchiveUrl(version);
    const auto expectedHash = ExpectedHash(url, preparing);
    Scratch scratch{NewDirectory(fs::temp_directory_path())};
    const auto archive = scratch.path / L"payload.zip";
    const auto stage = scratch.path / L"files";
    fs::create_directory(stage);
    CheckCancel(preparing);
    FetchArchive(url, archive, expectedHash, version, report, preparing);
    report({L"正在解压更新包...", 88, false, Stage::Installing, version});
    Extract(archive, stage, preparing);
    CheckCancel(preparing);
    Require(FileVersion(stage / appFile) == expected, L"更新包中的程序版本与发布版本不符。");
    // From here the updater closes the app itself, so its exit is expected.
    const Cancellation installing{cancelled};
    WaitForInstalledApps(options, executable, report, installing);
    CheckCancel(installing);
    Require(FileVersion(destination / appFile) <= expected, L"此目录已安装更高版本的 Litograph。");
    report({L"正在写入程序文件...", 93, true, Stage::Installing, version});
    Apply(stage, destination, report);
}
}
