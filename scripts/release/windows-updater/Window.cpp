#include "Updater.h"
#include <windowsx.h>
#include <gdiplus.h>
#include <exdisp.h>
#include <shldisp.h>
#include <shellapi.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <winrt/base.h>
#include <algorithm>
#include <cmath>
#include <memory>
#include <mutex>
#include <thread>
#include <vector>

using namespace updater;

namespace {
constexpr UINT progressMessage = WM_APP + 1;
constexpr UINT finishedMessage = WM_APP + 2;
constexpr UINT_PTR launchTimer = 1;
constexpr UINT_PTR animTimer = 2;
constexpr UINT_PTR copiedTimer = 3;
constexpr wchar_t productName[] = L"Litograph";
constexpr wchar_t windowTitle[] = L"Litograph 安装与更新";
constexpr wchar_t executable[] = L"Watermark.Win.exe";

constexpr int logicalWidth = 480;
constexpr int logicalHeight = 304;
constexpr int shadowMargin = 14;

struct DwmMargins {
    int left, right, top, bottom;
};

using DwmSetWindowAttributeFn = HRESULT(WINAPI*)(HWND, DWORD, LPCVOID, DWORD);
using DwmExtendFrameIntoClientAreaFn = HRESULT(WINAPI*)(HWND, const DwmMargins*);

struct LocalArgs {
    wchar_t** args;
    ~LocalArgs() { LocalFree(args); }
};

Options ReadOptions() {
    int count = 0;
    LocalArgs local{CommandLineToArgvW(GetCommandLineW(), &count)};
    if (!local.args) throw Failure{L"无法读取安装参数。"};
    Options options;
    for (int i = 1; i < count; ++i) {
        const std::wstring arg = local.args[i];
        if (_wcsnicmp(arg.c_str(), L"/DIR=", 5) == 0) options.directory = arg.substr(5);
        else if (_wcsicmp(arg.c_str(), L"/ALLUSERS") == 0) options.elevate = true;
        else if (arg == L"--quiet") options.quiet = true;
        else if (arg == L"--version" && i + 1 < count) options.version = local.args[++i];
        else if (arg == L"--pid" && i + 1 < count) {
            const std::wstring pid = local.args[++i];
            size_t end = 0;
            options.appProcess = std::stoul(pid, &end);
            if (end != pid.size() || !options.appProcess) throw Failure{L"Litograph 进程参数无效。"};
        } else throw Failure{L"不支持此安装参数。"};
    }
    if ((options.appProcess || options.quiet) && options.directory.empty())
        throw Failure{L"请提供安装目录。"};
    options.directory = options.directory.empty() ? DefaultDirectory() : fs::absolute(options.directory).lexically_normal();
    return options;
}

bool IsAdmin() {
    BYTE storage[SECURITY_MAX_SID_SIZE]{};
    DWORD length = sizeof(storage);
    BOOL enabled = FALSE;
    return CreateWellKnownSid(WinBuiltinAdministratorsSid, nullptr, storage, &length) &&
        CheckTokenMembership(nullptr, storage, &enabled) && enabled;
}

bool RelaunchElevated() {
    std::wstring path(32768, L'\0');
    path.resize(GetModuleFileNameW(nullptr, path.data(), DWORD(path.size())));
    SHELLEXECUTEINFOW info{sizeof(info)};
    info.fMask = SEE_MASK_NOASYNC;
    info.lpVerb = L"runas";
    info.lpFile = path.c_str();
    info.lpParameters = PathGetArgsW(GetCommandLineW());
    info.nShow = SW_SHOWNORMAL;
    return ShellExecuteExW(&info);
}

struct InstallResult {
    std::wstring error;
    bool cancelled = false;
};

InstallResult RunInstall(const Options& options, const Report& report, const std::atomic_bool& cancelled) {
    try { Install(options, report, cancelled); }
    catch (const Cancelled&) { return {L"已取消，原安装未更改。", true}; }
    catch (const Failure& failure) { return {failure.message}; }
    catch (const winrt::hresult_error& error) {
        return {L"无法读取更新渠道。\n" + std::wstring(error.message())};
    }
    catch (const fs::filesystem_error& error) {
        const auto path = error.path2().empty() ? error.path1() : error.path2();
        return {L"无法写入或替换文件，请检查目录权限和磁盘空间。\n" + path.wstring()};
    }
    catch (const std::exception&) { return {L"安装失败，请重试。"}; }
    return {};
}

void RemoveLegacyShortcut(const fs::path& shortcut, const fs::path& target, IShellLinkW& link, IPersistFile& file) {
    if (FAILED(file.Load(shortcut.c_str(), STGM_READ))) return;
    std::wstring oldTarget(32768, L'\0');
    if (link.GetPath(oldTarget.data(), int(oldTarget.size()), nullptr, 0) != S_OK || oldTarget.front() == L'\0') return;
    std::error_code error;
    if (!fs::equivalent(fs::path(oldTarget.c_str()), target, error)) return;
    if (!DeleteFileW(shortcut.c_str())) {
        Log(L"无法移除旧版桌面快捷方式。");
        return;
    }
    SHChangeNotify(SHCNE_DELETE, SHCNF_PATHW, shortcut.c_str(), nullptr);
}

bool CreateShortcut(const fs::path& directory, REFKNOWNFOLDERID desktopFolder) {
    PWSTR folder = nullptr;
    if (FAILED(SHGetKnownFolderPath(desktopFolder, 0, nullptr, &folder))) return false;
    const fs::path desktop(folder);
    CoTaskMemFree(folder);
    const auto target = directory / executable;
    const auto shortcut = desktop / L"Litograph.lnk";
    winrt::com_ptr<IShellLinkW> link;
    if (FAILED(CoCreateInstance(CLSID_ShellLink, nullptr, CLSCTX_INPROC_SERVER,
            __uuidof(IShellLinkW), link.put_void()))) return false;
    if (FAILED(link->SetPath(target.c_str())) ||
        FAILED(link->SetWorkingDirectory(directory.c_str())) ||
        FAILED(link->SetDescription(productName)) ||
        FAILED(link->SetIconLocation(target.c_str(), 0))) return false;
    const auto file = link.try_as<IPersistFile>();
    if (!file || FAILED(file->Save(shortcut.c_str(), TRUE))) return false;
    SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW, target.c_str(), nullptr);
    SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW, shortcut.c_str(), nullptr);
    RemoveLegacyShortcut(desktop / L"DaVinci Frame Master.lnk", target, *link.get(), *file.get());
    return true;
}

bool OpenThroughExplorer(const fs::path& directory) {
    winrt::com_ptr<IShellWindows> windows;
    if (FAILED(CoCreateInstance(__uuidof(ShellWindows), nullptr, CLSCTX_ALL,
            __uuidof(IShellWindows), windows.put_void()))) return false;

    VARIANT location{}, empty{};
    location.vt = VT_I4;
    location.lVal = CSIDL_DESKTOP;
    long hwnd = 0;
    winrt::com_ptr<IDispatch> desktop;
    if (windows->FindWindowSW(&location, &empty, SWC_DESKTOP, &hwnd, SWFO_NEEDDISPATCH, desktop.put()) != S_OK)
        return false;
    const auto services = desktop.try_as<IServiceProvider>();
    winrt::com_ptr<IShellBrowser> browser;
    if (!services || FAILED(services->QueryService(SID_STopLevelBrowser, __uuidof(IShellBrowser), browser.put_void())))
        return false;
    winrt::com_ptr<IShellView> view;
    winrt::com_ptr<IShellFolderViewDual> folder;
    winrt::com_ptr<IDispatch> application;
    if (FAILED(browser->QueryActiveShellView(view.put())) ||
        FAILED(view->GetItemObject(SVGIO_BACKGROUND, __uuidof(IShellFolderViewDual), folder.put_void())) ||
        FAILED(folder->get_Application(application.put()))) return false;
    const auto shell = application.try_as<IShellDispatch2>();
    if (!shell) return false;

    VARIANT working{}, show{};
    working.vt = VT_BSTR;
    working.bstrVal = SysAllocString(directory.c_str());
    show.vt = VT_I4;
    show.lVal = SW_SHOWNORMAL;
    BSTR file = SysAllocString((directory / executable).c_str());
    const bool opened = file && working.bstrVal && SUCCEEDED(shell->ShellExecute(file, empty, working, empty, show));
    SysFreeString(file);
    VariantClear(&working);
    return opened;
}

bool OpenInstalledApp(const fs::path& directory, HWND owner) {
    if (IsAdmin()) return OpenThroughExplorer(directory);
    return INT_PTR(ShellExecuteW(owner, L"open", (directory / executable).c_str(),
        nullptr, directory.c_str(), SW_SHOWNORMAL)) > 32;
}

bool CopyTextToClipboard(HWND owner, const std::wstring& text) {
    if (!OpenClipboard(owner)) return false;
    EmptyClipboard();
    const size_t bytes = (text.size() + 1) * sizeof(wchar_t);
    HGLOBAL memory = GlobalAlloc(GMEM_MOVEABLE, bytes);
    if (!memory) {
        CloseClipboard();
        return false;
    }
    if (auto* dest = static_cast<wchar_t*>(GlobalLock(memory))) {
        std::copy(text.begin(), text.end(), dest);
        dest[text.size()] = L'\0';
        GlobalUnlock(memory);
        SetClipboardData(CF_UNICODETEXT, memory);
    } else {
        GlobalFree(memory);
    }
    CloseClipboard();
    return true;
}

void AddRoundedRect(Gdiplus::GraphicsPath& path, const Gdiplus::RectF& rect, float radius) {
    const float r = (std::min)(radius, (std::min)(rect.Width, rect.Height) * 0.5f);
    if (r <= 0.01f) {
        path.AddRectangle(rect);
        return;
    }
    const float d = r * 2.0f;
    path.AddArc(rect.X, rect.Y, d, d, 180.0f, 90.0f);
    path.AddArc(rect.GetRight() - d, rect.Y, d, d, 270.0f, 90.0f);
    path.AddArc(rect.GetRight() - d, rect.GetBottom() - d, d, d, 0.0f, 90.0f);
    path.AddArc(rect.X, rect.GetBottom() - d, d, d, 90.0f, 90.0f);
    path.CloseFigure();
}

void FillRoundedRect(Gdiplus::Graphics& g, const Gdiplus::RectF& rect, float radius, const Gdiplus::Brush& brush) {
    Gdiplus::GraphicsPath path;
    AddRoundedRect(path, rect, radius);
    g.FillPath(&brush, &path);
}

void DrawRoundedRect(Gdiplus::Graphics& g, const Gdiplus::RectF& rect, float radius, const Gdiplus::Pen& pen) {
    Gdiplus::GraphicsPath path;
    AddRoundedRect(path, rect, radius);
    g.DrawPath(&pen, &path);
}

bool ContainsPoint(const Gdiplus::RectF& rect, float x, float y) {
    return x >= rect.X && x <= rect.GetRight() && y >= rect.Y && y <= rect.GetBottom();
}

std::wstring EllipsizeMiddlePath(Gdiplus::Graphics& g, const Gdiplus::Font& font,
                                 const std::wstring& rawPath, float maxWidth) {
    std::wstring path = rawPath;
    while (path.size() > 3 && (path.back() == L'\\' || path.back() == L'/')) path.pop_back();

    Gdiplus::RectF bounds{};
    Gdiplus::StringFormat fmt(Gdiplus::StringFormat::GenericTypographic());
    fmt.SetFormatFlags(Gdiplus::StringFormatFlagsNoWrap | Gdiplus::StringFormatFlagsMeasureTrailingSpaces);
    g.MeasureString(path.c_str(), int(path.size()), &font, Gdiplus::PointF(0.0f, 0.0f), &fmt, &bounds);
    if (bounds.Width <= maxWidth || path.size() < 12) return path;

    const size_t sep = path.find_last_of(L"\\/");
    const std::wstring tail = (sep != std::wstring::npos && sep + 1 < path.size())
        ? path.substr(sep)
        : path.substr(path.size() - 8);
    const std::wstring prefix = path.size() >= 3 ? path.substr(0, 3) : path;

    for (size_t headLen = (sep != std::wstring::npos && sep > prefix.size()) ? sep : path.size() - tail.size();
         headLen >= prefix.size(); --headLen) {
        const std::wstring candidate = path.substr(0, headLen) + L"..." + tail;
        g.MeasureString(candidate.c_str(), int(candidate.size()), &font, Gdiplus::PointF(0.0f, 0.0f), &fmt, &bounds);
        if (bounds.Width <= maxWidth) return candidate;
        if (headLen == prefix.size()) break;
    }
    const std::wstring compact = prefix + L"..." + tail;
    g.MeasureString(compact.c_str(), int(compact.size()), &font, Gdiplus::PointF(0.0f, 0.0f), &fmt, &bounds);
    if (bounds.Width <= maxWidth) return compact;

    for (size_t len = compact.size(); len > 4; --len) {
        const std::wstring candidate = compact.substr(0, len - 1) + L"...";
        g.MeasureString(candidate.c_str(), int(candidate.size()), &font, Gdiplus::PointF(0.0f, 0.0f), &fmt, &bounds);
        if (bounds.Width <= maxWidth) return candidate;
    }
    return L"...";
}

enum class HitId {
    None,
    Minimize,
    Close,
    PrimaryAction,
    SecondaryAction,
    PathArea
};

// StudioTheme / FKFinder palette aligned with Watermark.NativeUI
namespace Palette {
    const Gdiplus::Color Surface(255, 255, 255, 255);
    const Gdiplus::Color HeaderTop(255, 245, 248, 253);
    const Gdiplus::Color FooterBg(255, 250, 251, 253);
    const Gdiplus::Color Divider(255, 236, 239, 244);
    const Gdiplus::Color Border(255, 225, 228, 233);
    const Gdiplus::Color BorderHover(255, 198, 206, 218);

    const Gdiplus::Color InkPrimary(255, 29, 29, 31);
    const Gdiplus::Color InkSecondary(255, 74, 80, 90);
    const Gdiplus::Color InkMuted(255, 89, 96, 107);
    const Gdiplus::Color InkSubtle(255, 115, 122, 134);
    const Gdiplus::Color InkDisabled(255, 169, 177, 189);

    const Gdiplus::Color Accent(255, 36, 99, 212);        // #2463D4
    const Gdiplus::Color AccentMid(255, 55, 120, 245);    // #3778F5
    const Gdiplus::Color AccentEnd(255, 19, 175, 196);    // #13AFC4
    const Gdiplus::Color AccentHover(255, 31, 86, 186);   // #1F56BA
    const Gdiplus::Color AccentPressed(255, 27, 76, 163); // #1B4CA3
    const Gdiplus::Color AccentSoft(255, 229, 238, 252);  // #E5EEFC
    const Gdiplus::Color AccentBorder(255, 196, 215, 248);

    const Gdiplus::Color Success(255, 35, 120, 77);       // #23784D
    const Gdiplus::Color SuccessBright(255, 32, 168, 68); // #20A844
    const Gdiplus::Color SuccessSoft(255, 232, 246, 238);

    const Gdiplus::Color Danger(255, 191, 59, 67);        // #BF3B43
    const Gdiplus::Color DangerDark(255, 140, 35, 43);
    const Gdiplus::Color DangerSoft(255, 253, 243, 244);
    const Gdiplus::Color DangerHoverBg(255, 253, 236, 238);
    const Gdiplus::Color DangerPressedBg(255, 250, 218, 221);
    const Gdiplus::Color DangerBorder(255, 244, 200, 205);

    const Gdiplus::Color Track(255, 235, 240, 247);
    const Gdiplus::Color HoverNeutral(255, 236, 238, 242);
    const Gdiplus::Color PressedNeutral(255, 224, 228, 235);
    const Gdiplus::Color TooltipBg(242, 29, 32, 38);
}

class Window {
    Options options_;
    HWND window_ = nullptr;
    HWND shadow_ = nullptr;
    HMODULE dwmModule_ = nullptr;
    bool nativeRounded_ = false;
    UINT dpi_ = 96;

    HDC backDc_ = nullptr;
    HBITMAP backBitmap_ = nullptr;
    HGDIOBJ backOldBitmap_ = nullptr;
    DWORD* backPixels_ = nullptr;
    int backWidth_ = 0;
    int backHeight_ = 0;

    winrt::com_ptr<IStream> iconStream_;
    std::unique_ptr<Gdiplus::Image> icon_;
    std::unique_ptr<Gdiplus::FontFamily> uiFamily_;
    std::unique_ptr<Gdiplus::FontFamily> latinFamily_;

    Stage stage_ = Stage::Preparing;
    Stage lastActiveStage_ = Stage::Downloading;
    std::wstring version_;
    std::wstring statusText_ = L"正在准备安装环境...";
    std::wstring errorText_;
    int targetPercent_ = -1;
    float displayPercent_ = 0.0f;
    float animPhase_ = 0.0f;
    int remaining_ = 0;
    bool busy_ = false;
    bool applying_ = false;
    bool closing_ = false;
    bool copiedPath_ = false;
    bool trackingMouse_ = false;
    bool animRunning_ = false;
    bool keyboardFocusVisible_ = false;

    HitId hovered_ = HitId::None;
    HitId pressed_ = HitId::None;
    HitId focused_ = HitId::None;

    std::atomic_bool cancelled_ = false;
    std::thread worker_;
    std::mutex progressMutex_;
    Progress latest_;
    InstallResult result_;

    float S(float value) const { return value * (float(dpi_) / 96.0f); }
    int Px(int value) const { return MulDiv(value, int(dpi_), 96); }

    Gdiplus::RectF ScaledRect(float x, float y, float w, float h) const {
        return Gdiplus::RectF(S(x), S(y), S(w), S(h));
    }

    Gdiplus::RectF MinimizeRect() const { return ScaledRect(406.0f, 14.0f, 28.0f, 28.0f); }
    Gdiplus::RectF CloseRect() const { return ScaledRect(438.0f, 14.0f, 28.0f, 28.0f); }

    bool HasPrimaryAction() const {
        return stage_ == Stage::Completed || stage_ == Stage::Failed;
    }

    bool HasSecondaryAction() const {
        return true;
    }

    bool IsCancelDisabled() const {
        return busy_ && (applying_ || closing_);
    }

    Gdiplus::RectF PrimaryActionRect() const {
        if (stage_ == Stage::Completed) return ScaledRect(356.0f, 253.0f, 96.0f, 34.0f);
        if (stage_ == Stage::Failed) return ScaledRect(372.0f, 253.0f, 80.0f, 34.0f);
        return {};
    }

    Gdiplus::RectF SecondaryActionRect() const {
        if (stage_ == Stage::Completed) return ScaledRect(280.0f, 253.0f, 66.0f, 34.0f);
        if (stage_ == Stage::Failed) return ScaledRect(296.0f, 253.0f, 66.0f, 34.0f);
        return ScaledRect(376.0f, 253.0f, 76.0f, 34.0f);
    }

    Gdiplus::RectF PathAreaRect() const {
        const float rightEdge = HasPrimaryAction()
            ? (stage_ == Stage::Completed ? 266.0f : 282.0f)
            : 362.0f;
        return ScaledRect(24.0f, 246.0f, rightEdge - 24.0f, 48.0f);
    }

    void EnsureFonts() {
        if (!uiFamily_) {
            auto candidate = std::make_unique<Gdiplus::FontFamily>(L"Microsoft YaHei UI");
            if (candidate->IsAvailable()) uiFamily_ = std::move(candidate);
            else {
                candidate = std::make_unique<Gdiplus::FontFamily>(L"Segoe UI");
                if (candidate->IsAvailable()) uiFamily_ = std::move(candidate);
                else uiFamily_.reset(Gdiplus::FontFamily::GenericSansSerif()->Clone());
            }
        }
        if (!latinFamily_) {
            auto candidate = std::make_unique<Gdiplus::FontFamily>(L"Segoe UI Variable Text");
            if (!candidate->IsAvailable()) candidate = std::make_unique<Gdiplus::FontFamily>(L"Segoe UI");
            if (candidate->IsAvailable()) latinFamily_ = std::move(candidate);
            else latinFamily_.reset(uiFamily_->Clone());
        }
    }

    void ReleaseBackBuffer() {
        if (backDc_ && backOldBitmap_) SelectObject(backDc_, backOldBitmap_);
        if (backBitmap_) DeleteObject(backBitmap_);
        if (backDc_) DeleteDC(backDc_);
        backDc_ = nullptr;
        backBitmap_ = nullptr;
        backOldBitmap_ = nullptr;
        backPixels_ = nullptr;
        backWidth_ = 0;
        backHeight_ = 0;
    }

    bool EnsureBackBuffer(int width, int height) {
        if (width <= 0 || height <= 0) return false;
        if (backDc_ && backWidth_ == width && backHeight_ == height) return true;
        ReleaseBackBuffer();
        const auto screen = GetDC(nullptr);
        backDc_ = CreateCompatibleDC(screen);
        BITMAPINFO info{};
        info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth = width;
        info.bmiHeader.biHeight = -height;
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        info.bmiHeader.biCompression = BI_RGB;
        void* bits = nullptr;
        backBitmap_ = CreateDIBSection(screen, &info, DIB_RGB_COLORS, &bits, nullptr, 0);
        ReleaseDC(nullptr, screen);
        if (!backDc_ || !backBitmap_ || !bits) {
            ReleaseBackBuffer();
            return false;
        }
        backPixels_ = static_cast<DWORD*>(bits);
        backOldBitmap_ = SelectObject(backDc_, backBitmap_);
        backWidth_ = width;
        backHeight_ = height;
        return true;
    }

    void ApplyChrome() {
        nativeRounded_ = false;
        if (!dwmModule_) dwmModule_ = LoadLibraryW(L"dwmapi.dll");
        if (dwmModule_) {
            const auto setAttr = reinterpret_cast<DwmSetWindowAttributeFn>(
                GetProcAddress(dwmModule_, "DwmSetWindowAttribute"));
            const auto extendFrame = reinterpret_cast<DwmExtendFrameIntoClientAreaFn>(
                GetProcAddress(dwmModule_, "DwmExtendFrameIntoClientArea"));
            if (setAttr) {
                const DWORD preference = 2; // DWMWCP_ROUND
                if (SUCCEEDED(setAttr(window_, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, &preference, sizeof(preference)))) {
                    nativeRounded_ = true;
                    const COLORREF border = RGB(216, 222, 232);
                    setAttr(window_, 34 /*DWMWA_BORDER_COLOR*/, &border, sizeof(border));
                    if (extendFrame) {
                        const DwmMargins margins{0, 0, 0, 1};
                        extendFrame(window_, &margins);
                    }
                }
            }
        }
        if (nativeRounded_) {
            SetWindowRgn(window_, nullptr, TRUE);
            if (shadow_) {
                DestroyWindow(shadow_);
                shadow_ = nullptr;
            }
        } else {
            if (!shadow_) {
                shadow_ = CreateWindowExW(
                    WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE,
                    WC_STATICW, nullptr, WS_POPUP, 0, 0, 0, 0, nullptr, nullptr,
                    GetModuleHandleW(nullptr), nullptr);
            }
            UpdateFallbackShapeAndShadow();
        }
    }

    void UpdateFallbackShapeAndShadow() {
        if (nativeRounded_) return;
        const int w = Px(logicalWidth);
        const int h = Px(logicalHeight);
        if (auto region = CreateRoundRectRgn(0, 0, w + 1, h + 1, Px(20), Px(20))) {
            if (!SetWindowRgn(window_, region, TRUE)) DeleteObject(region);
        }
        if (!shadow_) return;
        const int margin = Px(shadowMargin);
        const int sw = w + margin * 2;
        const int sh = h + margin * 2;
        BITMAPINFO info{};
        info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth = sw;
        info.bmiHeader.biHeight = -sh;
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        void* pixels = nullptr;
        const auto screen = GetDC(nullptr);
        const auto bitmap = CreateDIBSection(screen, &info, DIB_RGB_COLORS, &pixels, nullptr, 0);
        const auto memory = CreateCompatibleDC(screen);
        if (bitmap && pixels && memory) {
            const double scale = double(dpi_) / 96.0;
            const double halfW = logicalWidth * 0.5;
            const double halfH = logicalHeight * 0.5;
            const double cx = halfW + shadowMargin;
            const double cy = halfH + shadowMargin + 2.0;
            const double rx = halfW - 10.0;
            const double ry = halfH - 10.0;
            for (int y = 0; y < sh; ++y) {
                for (int x = 0; x < sw; ++x) {
                    const double dx = std::abs((x + 0.5) / scale - cx) - rx;
                    const double dy = std::abs((y + 0.5) / scale - cy) - ry;
                    const double dist = std::hypot((std::max)(dx, 0.0), (std::max)(dy, 0.0)) +
                        (std::min)((std::max)(dx, dy), 0.0) - 10.0;
                    const double falloff = (std::max)(dist, 0.0) / 4.8;
                    const DWORD alpha = DWORD(34.0 * std::exp(-0.5 * falloff * falloff));
                    static_cast<DWORD*>(pixels)[size_t(y) * sw + x] = alpha << 24;
                }
            }
            const auto prev = SelectObject(memory, bitmap);
            SIZE size{sw, sh};
            POINT origin{};
            BLENDFUNCTION blend{AC_SRC_OVER, 0, 255, AC_SRC_ALPHA};
            UpdateLayeredWindow(shadow_, screen, nullptr, &size, memory, &origin, 0, &blend, ULW_ALPHA);
            SelectObject(memory, prev);
        }
        if (memory) DeleteDC(memory);
        if (bitmap) DeleteObject(bitmap);
        ReleaseDC(nullptr, screen);
        MoveShadow();
    }

    void MoveShadow() const {
        if (!shadow_ || nativeRounded_) return;
        RECT bounds{};
        GetWindowRect(window_, &bounds);
        const int margin = Px(shadowMargin);
        SetWindowPos(shadow_, window_, bounds.left - margin, bounds.top - margin, 0, 0,
            SWP_NOSIZE | SWP_NOACTIVATE | (IsWindowVisible(window_) ? SWP_SHOWWINDOW : SWP_HIDEWINDOW));
    }

    void EnsureAnimationTimer() {
        const bool needAnim = busy_ || (targetPercent_ >= 0 && std::abs(displayPercent_ - float(targetPercent_)) > 0.15f);
        if (needAnim && !animRunning_) {
            SetTimer(window_, animTimer, 16, nullptr);
            animRunning_ = true;
        } else if (!needAnim && animRunning_) {
            KillTimer(window_, animTimer);
            animRunning_ = false;
        }
    }

    void InvalidateCanvas() const {
        if (window_) InvalidateRect(window_, nullptr, FALSE);
    }

    HitId HitTest(float x, float y) const {
        if (ContainsPoint(CloseRect(), x, y)) return HitId::Close;
        if (ContainsPoint(MinimizeRect(), x, y)) return HitId::Minimize;
        if (HasPrimaryAction() && ContainsPoint(PrimaryActionRect(), x, y)) return HitId::PrimaryAction;
        if (HasSecondaryAction() && ContainsPoint(SecondaryActionRect(), x, y)) return HitId::SecondaryAction;
        if (ContainsPoint(PathAreaRect(), x, y)) return HitId::PathArea;
        return HitId::None;
    }

    bool IsHitEnabled(HitId id) const {
        if (id == HitId::Close && IsCancelDisabled()) return false;
        if (id == HitId::SecondaryAction && busy_ && IsCancelDisabled()) return false;
        return id != HitId::None;
    }

    std::vector<HitId> FocusableItems() const {
        std::vector<HitId> items;
        if (HasPrimaryAction()) items.push_back(HitId::PrimaryAction);
        if (HasSecondaryAction() && !(busy_ && IsCancelDisabled())) items.push_back(HitId::SecondaryAction);
        if (!IsCancelDisabled()) items.push_back(HitId::Close);
        return items;
    }

    void Activate(HitId id) {
        if (!IsHitEnabled(id)) return;
        switch (id) {
        case HitId::Minimize:
            ShowWindow(window_, SW_MINIMIZE);
            break;
        case HitId::Close:
            Close();
            break;
        case HitId::PrimaryAction:
            if (stage_ == Stage::Completed) LaunchNow();
            else if (stage_ == Stage::Failed) Retry();
            break;
        case HitId::SecondaryAction:
            Close();
            break;
        case HitId::PathArea: {
            auto text = options_.directory.wstring();
            if (!text.ends_with(L'\\')) text += L'\\';
            if (CopyTextToClipboard(window_, text)) {
                copiedPath_ = true;
                SetTimer(window_, copiedTimer, 1600, nullptr);
                InvalidateCanvas();
            }
            break;
        }
        case HitId::None:
            break;
        }
    }

    void DrawWindowControls(Gdiplus::Graphics& g) const {
        // Minimize button
        {
            const auto r = MinimizeRect();
            if (pressed_ == HitId::Minimize) {
                Gdiplus::SolidBrush bg(Palette::PressedNeutral);
                FillRoundedRect(g, r, S(7.0f), bg);
            } else if (hovered_ == HitId::Minimize) {
                Gdiplus::SolidBrush bg(Palette::HoverNeutral);
                FillRoundedRect(g, r, S(7.0f), bg);
            }
            const auto strokeColor = hovered_ == HitId::Minimize ? Palette::InkPrimary : Palette::InkMuted;
            Gdiplus::Pen pen(strokeColor, S(1.4f));
            pen.SetStartCap(Gdiplus::LineCapRound);
            pen.SetEndCap(Gdiplus::LineCapRound);
            const float cx = r.X + r.Width * 0.5f;
            const float cy = r.Y + r.Height * 0.5f + S(0.5f);
            g.DrawLine(&pen, cx - S(5.0f), cy, cx + S(5.0f), cy);
        }

        // Close button
        {
            const auto r = CloseRect();
            const bool disabled = IsCancelDisabled();
            if (!disabled) {
                if (pressed_ == HitId::Close) {
                    Gdiplus::SolidBrush bg(Palette::DangerPressedBg);
                    FillRoundedRect(g, r, S(7.0f), bg);
                } else if (hovered_ == HitId::Close) {
                    Gdiplus::SolidBrush bg(Palette::DangerHoverBg);
                    FillRoundedRect(g, r, S(7.0f), bg);
                }
            }
            const auto strokeColor = disabled
                ? Palette::InkDisabled
                : ((hovered_ == HitId::Close || pressed_ == HitId::Close) ? Palette::Danger : Palette::InkMuted);
            Gdiplus::Pen pen(strokeColor, S(1.45f));
            pen.SetStartCap(Gdiplus::LineCapRound);
            pen.SetEndCap(Gdiplus::LineCapRound);
            const float cx = r.X + r.Width * 0.5f;
            const float cy = r.Y + r.Height * 0.5f;
            const float d = S(4.3f);
            g.DrawLine(&pen, cx - d, cy - d, cx + d, cy + d);
            g.DrawLine(&pen, cx + d, cy - d, cx - d, cy + d);

            if (keyboardFocusVisible_ && focused_ == HitId::Close && !disabled) {
                Gdiplus::Pen focusPen(Palette::Accent, S(1.6f));
                DrawRoundedRect(g, r, S(7.0f), focusPen);
            }
        }
    }

    void DrawHeader(Gdiplus::Graphics& g) const {
        // Subtle ambient top wash
        const Gdiplus::RectF washRect(0.0f, 0.0f, float(backWidth_), S(112.0f));
        Gdiplus::LinearGradientBrush wash(
            Gdiplus::PointF(0.0f, 0.0f), Gdiplus::PointF(0.0f, S(112.0f)),
            Palette::HeaderTop, Palette::Surface);
        g.FillRectangle(&wash, washRect);

        // Soft ambient studio glow behind the app icon
        {
            Gdiplus::GraphicsPath glowPath;
            const float gx = S(57.0f);
            const float gy = S(55.0f);
            const float gr = S(86.0f);
            glowPath.AddEllipse(gx - gr, gy - gr, gr * 2.0f, gr * 2.0f);
            Gdiplus::PathGradientBrush glow(&glowPath);
            glow.SetCenterPoint(Gdiplus::PointF(gx, gy));
            glow.SetCenterColor(stage_ == Stage::Failed
                ? Gdiplus::Color(18, 191, 59, 67)
                : (stage_ == Stage::Completed ? Gdiplus::Color(18, 32, 168, 68) : Gdiplus::Color(18, 36, 99, 212)));
            Gdiplus::Color surround(0, 255, 255, 255);
            int count = 1;
            glow.SetSurroundColors(&surround, &count);
            g.FillPath(&glow, &glowPath);
        }

        // Elevated squircle icon tile
        const auto tileRect = ScaledRect(28.0f, 24.0f, 58.0f, 58.0f);
        {
            Gdiplus::SolidBrush shadow1(Gdiplus::Color(14, 15, 23, 42));
            FillRoundedRect(g, Gdiplus::RectF(tileRect.X, tileRect.Y + S(3.0f), tileRect.Width, tileRect.Height), S(15.0f), shadow1);
            Gdiplus::SolidBrush shadow2(Gdiplus::Color(10, 15, 23, 42));
            FillRoundedRect(g, Gdiplus::RectF(tileRect.X, tileRect.Y + S(1.0f), tileRect.Width, tileRect.Height), S(15.0f), shadow2);
            Gdiplus::SolidBrush tileBg(Palette::Surface);
            FillRoundedRect(g, tileRect, S(15.0f), tileBg);
            Gdiplus::Pen tileBorder(Gdiplus::Color(255, 228, 233, 242), S(1.0f));
            DrawRoundedRect(g, tileRect, S(15.0f), tileBorder);
        }

        if (icon_ && icon_->GetLastStatus() == Gdiplus::Ok) {
            const float pad = S(6.5f);
            const Gdiplus::RectF iconDest(tileRect.X + pad, tileRect.Y + pad,
                tileRect.Width - pad * 2.0f, tileRect.Height - pad * 2.0f);
            g.DrawImage(icon_.get(), iconDest, 0.0f, 0.0f,
                float(icon_->GetWidth()), float(icon_->GetHeight()), Gdiplus::UnitPixel);
        }

        Gdiplus::StringFormat leftFmt(Gdiplus::StringFormat::GenericTypographic());
        leftFmt.SetFormatFlags(Gdiplus::StringFormatFlagsNoWrap);
        Gdiplus::Font titleFont(uiFamily_.get(), S(19.0f), Gdiplus::FontStyleBold, Gdiplus::UnitPixel);
        Gdiplus::SolidBrush primaryBrush(Palette::InkPrimary);
        const std::wstring appName = productName;
        const Gdiplus::PointF titlePos(S(100.0f), S(29.0f));
        g.DrawString(appName.c_str(), int(appName.size()), &titleFont, titlePos, &leftFmt, &primaryBrush);

        Gdiplus::RectF titleBounds{};
        g.MeasureString(appName.c_str(), int(appName.size()), &titleFont, titlePos, &leftFmt, &titleBounds);

        // Version pill badge
        const bool hasVersion = !version_.empty();
        const std::wstring badgeText = hasVersion ? (L"v" + version_) : L"桌面端";
        Gdiplus::Font badgeFont(hasVersion ? latinFamily_.get() : uiFamily_.get(), S(11.0f),
            Gdiplus::FontStyleBold, Gdiplus::UnitPixel);
        Gdiplus::RectF badgeTextBounds{};
        g.MeasureString(badgeText.c_str(), int(badgeText.size()), &badgeFont, Gdiplus::PointF(0.0f, 0.0f), &leftFmt, &badgeTextBounds);

        const float pillX = titlePos.X + titleBounds.Width + S(10.0f);
        const float pillH = S(20.0f);
        const float pillY = titlePos.Y + (titleBounds.Height - pillH) * 0.5f + S(1.0f);
        const float pillW = badgeTextBounds.Width + S(16.0f);
        const Gdiplus::RectF pillRect(pillX, pillY, pillW, pillH);

        const auto pillBgColor = stage_ == Stage::Completed
            ? Palette::SuccessSoft
            : (hasVersion ? Palette::AccentSoft : Gdiplus::Color(255, 238, 241, 246));
        const auto pillBorderColor = stage_ == Stage::Completed
            ? Gdiplus::Color(255, 184, 228, 202)
            : (hasVersion ? Palette::AccentBorder : Palette::Border);
        const auto pillTextColor = stage_ == Stage::Completed
            ? Palette::Success
            : (hasVersion ? Palette::Accent : Palette::InkMuted);

        Gdiplus::SolidBrush pillFill(pillBgColor);
        FillRoundedRect(g, pillRect, pillH * 0.5f, pillFill);
        Gdiplus::Pen pillBorder(pillBorderColor, S(1.0f));
        DrawRoundedRect(g, pillRect, pillH * 0.5f, pillBorder);

        Gdiplus::StringFormat centerFmt(Gdiplus::StringFormat::GenericTypographic());
        centerFmt.SetAlignment(Gdiplus::StringAlignmentCenter);
        centerFmt.SetLineAlignment(Gdiplus::StringAlignmentCenter);
        centerFmt.SetFormatFlags(Gdiplus::StringFormatFlagsNoWrap);
        Gdiplus::SolidBrush pillTextBrush(pillTextColor);
        g.DrawString(badgeText.c_str(), int(badgeText.size()), &badgeFont,
            Gdiplus::RectF(pillRect.X, pillRect.Y - S(0.5f), pillRect.Width, pillRect.Height), &centerFmt, &pillTextBrush);

        // Contextual subtitle
        std::wstring subtitle;
        if (closing_) subtitle = L"正在取消安装并清理临时文件";
        else if (stage_ == Stage::Completed) subtitle = L"已安装最新版本，即将自动启动 Litograph";
        else if (stage_ == Stage::Failed) subtitle = L"安装未能完成，原有程序文件未受影响";
        else if (applying_) subtitle = L"正在写入程序文件，请勿关闭此窗口";
        else subtitle = L"正在为您获取并部署 Litograph 桌面端";

        Gdiplus::Font subFont(uiFamily_.get(), S(12.5f), Gdiplus::FontStyleRegular, Gdiplus::UnitPixel);
        Gdiplus::SolidBrush mutedBrush(Palette::InkMuted);
        g.DrawString(subtitle.c_str(), int(subtitle.size()), &subFont,
            Gdiplus::PointF(S(100.0f), S(59.0f)), &leftFmt, &mutedBrush);
    }

    int StageStepIndex(Stage s) const {
        switch (s) {
        case Stage::Preparing:
        case Stage::Downloading: return 0;
        case Stage::Verifying: return 1;
        case Stage::Installing: return 2;
        case Stage::Completed: return 3;
        case Stage::Failed: return StageStepIndex(lastActiveStage_);
        }
        return 0;
    }

    void DrawStepper(Gdiplus::Graphics& g) const {
        const wchar_t* labels[3] = {L"下载更新", L"校验文件", L"安装部署"};
        const int activeIdx = StageStepIndex(stage_);
        const bool isFailed = stage_ == Stage::Failed;
        const bool isDone = stage_ == Stage::Completed;

        const float yCenter = S(116.0f);
        const float circleSize = S(18.0f);
        const float leftX = S(28.0f);
        const float rightX = S(452.0f);

        Gdiplus::Font labelFont(uiFamily_.get(), S(12.0f), Gdiplus::FontStyleRegular, Gdiplus::UnitPixel);
        Gdiplus::Font activeLabelFont(uiFamily_.get(), S(12.0f), Gdiplus::FontStyleBold, Gdiplus::UnitPixel);
        Gdiplus::Font numFont(latinFamily_.get(), S(10.0f), Gdiplus::FontStyleBold, Gdiplus::UnitPixel);
        Gdiplus::StringFormat leftFmt(Gdiplus::StringFormat::GenericTypographic());
        leftFmt.SetFormatFlags(Gdiplus::StringFormatFlagsNoWrap);
        leftFmt.SetLineAlignment(Gdiplus::StringAlignmentCenter);
        Gdiplus::StringFormat centerFmt(Gdiplus::StringFormat::GenericTypographic());
        centerFmt.SetAlignment(Gdiplus::StringAlignmentCenter);
        centerFmt.SetLineAlignment(Gdiplus::StringAlignmentCenter);

        float itemWidths[3]{};
        for (int i = 0; i < 3; ++i) {
            const bool isBold = (!isDone && i == activeIdx);
            Gdiplus::RectF b{};
            g.MeasureString(labels[i], -1, isBold ? &activeLabelFont : &labelFont, Gdiplus::PointF(0.0f, 0.0f), &leftFmt, &b);
            itemWidths[i] = circleSize + S(7.0f) + b.Width;
        }

        const float xPos[3] = {
            leftX,
            (leftX + rightX - itemWidths[1]) * 0.5f,
            rightX - itemWidths[2]
        };

        // Connector lines between steps
        for (int i = 0; i < 2; ++i) {
            const float x1 = xPos[i] + itemWidths[i] + S(14.0f);
            const float x2 = xPos[i + 1] - S(14.0f);
            if (x2 > x1) {
                const bool passed = isDone || (i < activeIdx);
                const auto lineColor = isDone
                    ? Palette::Success
                    : (passed ? Palette::Accent : Gdiplus::Color(255, 226, 231, 239));
                Gdiplus::Pen linePen(lineColor, S(1.5f));
                linePen.SetStartCap(Gdiplus::LineCapRound);
                linePen.SetEndCap(Gdiplus::LineCapRound);
                g.DrawLine(&linePen, x1, yCenter, x2, yCenter);
            }
        }

        // Step circles & labels
        for (int i = 0; i < 3; ++i) {
            const Gdiplus::RectF cRect(xPos[i], yCenter - circleSize * 0.5f, circleSize, circleSize);
            const bool stepCompleted = isDone || (i < activeIdx);
            const bool stepFailed = isFailed && (i == activeIdx);
            const bool stepActive = !isDone && !isFailed && (i == activeIdx);

            if (stepCompleted) {
                Gdiplus::SolidBrush fill(isDone ? Palette::Success : Palette::Accent);
                g.FillEllipse(&fill, cRect);
                // Crisp checkmark
                Gdiplus::Pen checkPen(Palette::Surface, S(1.65f));
                checkPen.SetStartCap(Gdiplus::LineCapRound);
                checkPen.SetEndCap(Gdiplus::LineCapRound);
                checkPen.SetLineJoin(Gdiplus::LineJoinRound);
                const Gdiplus::PointF pts[3] = {
                    {cRect.X + S(4.8f), cRect.Y + S(9.2f)},
                    {cRect.X + S(7.8f), cRect.Y + S(12.2f)},
                    {cRect.X + S(13.2f), cRect.Y + S(6.3f)}
                };
                g.DrawLines(&checkPen, pts, 3);
            } else if (stepFailed) {
                Gdiplus::SolidBrush fill(Palette::DangerSoft);
                g.FillEllipse(&fill, cRect);
                Gdiplus::Pen ring(Palette::Danger, S(1.5f));
                g.DrawEllipse(&ring, cRect);
                Gdiplus::SolidBrush exBrush(Palette::Danger);
                g.DrawString(L"!", 1, &numFont, cRect, &centerFmt, &exBrush);
            } else if (stepActive) {
                Gdiplus::SolidBrush fill(Palette::AccentSoft);
                g.FillEllipse(&fill, cRect);
                Gdiplus::Pen ring(Palette::Accent, S(1.5f));
                g.DrawEllipse(&ring, cRect);
                const float pulse = 0.5f + 0.5f * std::sin(animPhase_ * 4.5f);
                const float dotSize = S(5.6f + pulse * 1.4f);
                const Gdiplus::RectF dotRect(
                    cRect.X + (circleSize - dotSize) * 0.5f,
                    cRect.Y + (circleSize - dotSize) * 0.5f,
                    dotSize, dotSize);
                Gdiplus::SolidBrush dotFill(Palette::Accent);
                g.FillEllipse(&dotFill, dotRect);
            } else {
                Gdiplus::SolidBrush fill(Gdiplus::Color(255, 245, 247, 250));
                g.FillEllipse(&fill, cRect);
                Gdiplus::Pen ring(Gdiplus::Color(255, 216, 222, 232), S(1.1f));
                g.DrawEllipse(&ring, cRect);
                const wchar_t num[2] = {wchar_t(L'1' + i), L'\0'};
                Gdiplus::SolidBrush numBrush(Palette::InkSubtle);
                g.DrawString(num, 1, &numFont, cRect, &centerFmt, &numBrush);
            }

            const auto textColor = stepFailed
                ? Palette::Danger
                : (stepActive ? Palette::InkPrimary : (stepCompleted ? Palette::InkSecondary : Palette::InkSubtle));
            Gdiplus::SolidBrush textBrush(textColor);
            const auto& usedFont = (stepActive || stepFailed) ? activeLabelFont : labelFont;
            const Gdiplus::RectF labelRect(xPos[i] + circleSize + S(7.0f), yCenter - S(10.0f), S(90.0f), S(20.0f));
            g.DrawString(labels[i], -1, &usedFont, labelRect, &leftFmt, &textBrush);
        }
    }

    void DrawProgressSection(Gdiplus::Graphics& g) const {
        if (stage_ == Stage::Failed) {
            // Clean error callout card with balanced vertical alignment
            const auto cardRect = ScaledRect(28.0f, 144.0f, 424.0f, 70.0f);
            Gdiplus::SolidBrush cardBg(Palette::DangerSoft);
            FillRoundedRect(g, cardRect, S(10.0f), cardBg);
            Gdiplus::Pen cardBorder(Palette::DangerBorder, S(1.0f));
            DrawRoundedRect(g, cardRect, S(10.0f), cardBorder);

            // Alert icon circle vertically centered on the left
            const float badgeSize = S(22.0f);
            const Gdiplus::RectF badge(cardRect.X + S(15.0f),
                cardRect.Y + (cardRect.Height - badgeSize) * 0.5f, badgeSize, badgeSize);
            Gdiplus::SolidBrush badgeFill(Gdiplus::Color(255, 249, 218, 223));
            g.FillEllipse(&badgeFill, badge);
            Gdiplus::Font bangFont(latinFamily_.get(), S(13.0f), Gdiplus::FontStyleBold, Gdiplus::UnitPixel);
            Gdiplus::StringFormat centerFmt(Gdiplus::StringFormat::GenericTypographic());
            centerFmt.SetAlignment(Gdiplus::StringAlignmentCenter);
            centerFmt.SetLineAlignment(Gdiplus::StringAlignmentCenter);
            Gdiplus::SolidBrush bangBrush(Palette::Danger);
            g.DrawString(L"!", 1, &bangFont, badge, &centerFmt, &bangBrush);

            // Vertically centered wrapped error message
            Gdiplus::Font errFont(uiFamily_.get(), S(12.5f), Gdiplus::FontStyleRegular, Gdiplus::UnitPixel);
            Gdiplus::SolidBrush errBrush(Palette::DangerDark);
            Gdiplus::StringFormat wrapFmt;
            wrapFmt.SetLineAlignment(Gdiplus::StringAlignmentCenter);
            wrapFmt.SetTrimming(Gdiplus::StringTrimmingEllipsisWord);
            const Gdiplus::RectF textRect(cardRect.X + S(48.0f), cardRect.Y + S(8.0f),
                cardRect.Width - S(62.0f), cardRect.Height - S(16.0f));
            const auto& shownError = errorText_.empty() ? statusText_ : errorText_;
            g.DrawString(shownError.c_str(), int(shownError.size()), &errFont, textRect, &wrapFmt, &errBrush);
            return;
        }

        // Status text (left) & percentage (right)
        Gdiplus::Font statusFont(uiFamily_.get(), S(13.0f), Gdiplus::FontStyleBold, Gdiplus::UnitPixel);
        Gdiplus::Font pctFont(latinFamily_.get(), S(13.0f), Gdiplus::FontStyleBold, Gdiplus::UnitPixel);

        Gdiplus::StringFormat leftFmt(Gdiplus::StringFormat::GenericTypographic());
        leftFmt.SetFormatFlags(Gdiplus::StringFormatFlagsNoWrap);
        leftFmt.SetTrimming(Gdiplus::StringTrimmingEllipsisCharacter);
        Gdiplus::StringFormat rightFmt(Gdiplus::StringFormat::GenericTypographic());
        rightFmt.SetAlignment(Gdiplus::StringAlignmentFar);
        rightFmt.SetFormatFlags(Gdiplus::StringFormatFlagsNoWrap);

        Gdiplus::SolidBrush statusBrush(Palette::InkPrimary);
        g.DrawString(statusText_.c_str(), int(statusText_.size()), &statusFont,
            ScaledRect(28.0f, 148.0f, 360.0f, 22.0f), &leftFmt, &statusBrush);

        std::wstring pctText;
        if (stage_ == Stage::Completed) pctText = L"100%";
        else if (targetPercent_ < 0) pctText = L"···";
        else pctText = std::to_wstring(int(std::lround(displayPercent_))) + L"%";

        Gdiplus::SolidBrush pctBrush(stage_ == Stage::Completed ? Palette::Success : Palette::Accent);
        g.DrawString(pctText.c_str(), int(pctText.size()), &pctFont,
            ScaledRect(388.0f, 148.0f, 64.0f, 22.0f), &rightFmt, &pctBrush);

        // Rounded pill progress track
        const auto trackRect = ScaledRect(28.0f, 178.0f, 424.0f, 8.0f);
        const float radius = trackRect.Height * 0.5f;
        Gdiplus::SolidBrush trackBrush(Palette::Track);
        FillRoundedRect(g, trackRect, radius, trackBrush);

        // Clipped fill area
        Gdiplus::GraphicsPath clipPath;
        AddRoundedRect(clipPath, trackRect, radius);
        const auto saved = g.Save();
        g.SetClip(&clipPath, Gdiplus::CombineModeIntersect);

        if (targetPercent_ < 0 && stage_ != Stage::Completed) {
            // Smooth indeterminate gliding capsule
            const float capsuleW = trackRect.Width * 0.34f;
            const float cycle = std::fmod(animPhase_ * 0.65f, 1.0f);
            const float eased = cycle < 0.5f
                ? 2.0f * cycle * cycle
                : 1.0f - std::pow(-2.0f * cycle + 2.0f, 2.0f) * 0.5f;
            const float x = trackRect.X - capsuleW + (trackRect.Width + capsuleW) * eased;
            const Gdiplus::RectF capRect(x, trackRect.Y, capsuleW, trackRect.Height);
            Gdiplus::LinearGradientBrush grad(
                Gdiplus::PointF(capRect.X, capRect.Y), Gdiplus::PointF(capRect.GetRight(), capRect.Y),
                Palette::Accent, Palette::AccentEnd);
            FillRoundedRect(g, capRect, radius, grad);
        } else {
            const float ratio = stage_ == Stage::Completed
                ? 1.0f
                : std::clamp(displayPercent_ / 100.0f, 0.0f, 1.0f);
            const float fillW = (std::max)(ratio > 0.0f ? trackRect.Height : 0.0f, trackRect.Width * ratio);
            if (fillW > 0.5f) {
                const Gdiplus::RectF fillRect(trackRect.X, trackRect.Y, fillW, trackRect.Height);
                if (stage_ == Stage::Completed) {
                    Gdiplus::LinearGradientBrush grad(
                        Gdiplus::PointF(trackRect.X, trackRect.Y), Gdiplus::PointF(trackRect.GetRight(), trackRect.Y),
                        Palette::SuccessBright, Palette::Success);
                    FillRoundedRect(g, fillRect, radius, grad);
                } else {
                    Gdiplus::LinearGradientBrush grad(
                        Gdiplus::PointF(trackRect.X, trackRect.Y), Gdiplus::PointF(trackRect.GetRight(), trackRect.Y),
                        Palette::Accent, Palette::AccentEnd);
                    Gdiplus::Color colors[3] = {Palette::Accent, Palette::AccentMid, Palette::AccentEnd};
                    Gdiplus::REAL positions[3] = {0.0f, 0.55f, 1.0f};
                    grad.SetInterpolationColors(colors, positions, 3);
                    FillRoundedRect(g, fillRect, radius, grad);

                    // Subtle moving sheen sweep clipped strictly to the filled bar
                    if (busy_ && fillW > S(24.0f)) {
                        Gdiplus::GraphicsPath fillClip;
                        AddRoundedRect(fillClip, fillRect, radius);
                        const auto sheenSaved = g.Save();
                        g.SetClip(&fillClip, Gdiplus::CombineModeIntersect);
                        const float sheenW = S(68.0f);
                        const float sweep = std::fmod(animPhase_ * 0.62f, 1.5f);
                        const float sx = trackRect.X - sheenW + (fillW + sheenW * 1.4f) * sweep;
                        const Gdiplus::RectF sheenRect(sx, trackRect.Y, sheenW, trackRect.Height);
                        Gdiplus::LinearGradientBrush sheen(
                            Gdiplus::PointF(sheenRect.X, sheenRect.Y),
                            Gdiplus::PointF(sheenRect.GetRight(), sheenRect.Y),
                            Gdiplus::Color(0, 255, 255, 255), Gdiplus::Color(0, 255, 255, 255));
                        Gdiplus::Color sc[3] = {
                            Gdiplus::Color(0, 255, 255, 255),
                            Gdiplus::Color(54, 255, 255, 255),
                            Gdiplus::Color(0, 255, 255, 255)
                        };
                        Gdiplus::REAL sp[3] = {0.0f, 0.5f, 1.0f};
                        sheen.SetInterpolationColors(sc, sp, 3);
                        g.FillRectangle(&sheen, sheenRect);
                        g.Restore(sheenSaved);
                    }
                }
            }
        }
        g.Restore(saved);

        // Subtle helper hint beneath the progress bar
        std::wstring hint;
        if (stage_ == Stage::Completed) hint = L"点击「立即启动」即可马上打开 Litograph，无需等待倒计时";
        else if (applying_) hint = L"正在安全备份并覆盖旧文件，异常时将自动回滚恢复";
        else if (stage_ == Stage::Verifying) hint = L"正在核对更新包 SHA-256 签名，确保文件完整可信";
        else hint = L"下载完成后将自动校验完整性并保留您现有的本地模板";

        Gdiplus::Font hintFont(uiFamily_.get(), S(11.5f), Gdiplus::FontStyleRegular, Gdiplus::UnitPixel);
        Gdiplus::SolidBrush hintBrush(Palette::InkSubtle);
        g.DrawString(hint.c_str(), int(hint.size()), &hintFont,
            ScaledRect(28.0f, 196.0f, 424.0f, 18.0f), &leftFmt, &hintBrush);
    }

    void DrawFolderIcon(Gdiplus::Graphics& g, float x, float y, const Gdiplus::Color& color) const {
        Gdiplus::Pen pen(color, S(1.2f));
        pen.SetLineJoin(Gdiplus::LineJoinRound);
        pen.SetStartCap(Gdiplus::LineCapRound);
        pen.SetEndCap(Gdiplus::LineCapRound);
        const Gdiplus::PointF pts[6] = {
            {x, y + S(1.5f)},
            {x + S(4.5f), y + S(1.5f)},
            {x + S(6.0f), y + S(3.2f)},
            {x + S(12.0f), y + S(3.2f)},
            {x + S(12.0f), y + S(10.0f)},
            {x, y + S(10.0f)}
        };
        g.DrawPolygon(&pen, pts, 6);
    }

    void DrawButton(Gdiplus::Graphics& g, const Gdiplus::RectF& rect, const std::wstring& label,
                    HitId id, bool primary, bool disabled) const {
        const bool isHover = !disabled && hovered_ == id;
        const bool isPressed = !disabled && pressed_ == id;
        const float r = S(8.0f);

        if (primary) {
            if (!disabled) {
                Gdiplus::SolidBrush btnShadow(Gdiplus::Color(36, 36, 99, 212));
                FillRoundedRect(g, Gdiplus::RectF(rect.X, rect.Y + S(2.0f), rect.Width, rect.Height), r, btnShadow);
            }
            const auto fill = disabled
                ? Gdiplus::Color(255, 174, 196, 236)
                : (isPressed ? Palette::AccentPressed : (isHover ? Palette::AccentHover : Palette::Accent));
            Gdiplus::SolidBrush brush(fill);
            FillRoundedRect(g, rect, r, brush);
        } else {
            const auto fill = disabled
                ? Gdiplus::Color(255, 245, 246, 249)
                : (isPressed ? Palette::PressedNeutral : (isHover ? Palette::HoverNeutral : Palette::Surface));
            const auto border = disabled
                ? Palette::Divider
                : (isHover || isPressed ? Palette::BorderHover : Palette::Border);
            Gdiplus::SolidBrush brush(fill);
            FillRoundedRect(g, rect, r, brush);
            Gdiplus::Pen pen(border, S(1.0f));
            DrawRoundedRect(g, rect, r, pen);
        }

        if (keyboardFocusVisible_ && focused_ == id && !disabled) {
            Gdiplus::Pen focusPen(primary ? Palette::AccentBorder : Palette::Accent, S(1.8f));
            Gdiplus::RectF focusRect(rect.X - S(2.0f), rect.Y - S(2.0f), rect.Width + S(4.0f), rect.Height + S(4.0f));
            DrawRoundedRect(g, focusRect, r + S(2.0f), focusPen);
        }

        Gdiplus::Font font(uiFamily_.get(), S(12.5f),
            primary ? Gdiplus::FontStyleBold : Gdiplus::FontStyleRegular, Gdiplus::UnitPixel);
        Gdiplus::StringFormat centerFmt(Gdiplus::StringFormat::GenericTypographic());
        centerFmt.SetAlignment(Gdiplus::StringAlignmentCenter);
        centerFmt.SetLineAlignment(Gdiplus::StringAlignmentCenter);
        centerFmt.SetFormatFlags(Gdiplus::StringFormatFlagsNoWrap);
        const auto textColor = primary
            ? Palette::Surface
            : (disabled ? Palette::InkDisabled : (isHover ? Palette::InkPrimary : Palette::InkSecondary));
        Gdiplus::SolidBrush textBrush(textColor);
        g.DrawString(label.c_str(), int(label.size()), &font,
            Gdiplus::RectF(rect.X, rect.Y - S(0.5f), rect.Width, rect.Height), &centerFmt, &textBrush);
    }

    void DrawFooter(Gdiplus::Graphics& g) const {
        const float footerY = S(236.0f);
        Gdiplus::SolidBrush footerBg(Palette::FooterBg);
        g.FillRectangle(&footerBg, 0.0f, footerY, float(backWidth_), float(backHeight_) - footerY);
        Gdiplus::Pen dividerPen(Palette::Divider, S(1.0f));
        g.DrawLine(&dividerPen, 0.0f, footerY, float(backWidth_), footerY);

        // Install path block
        const auto pathArea = PathAreaRect();
        const bool pathHovered = hovered_ == HitId::PathArea;
        if (pathHovered) {
            Gdiplus::SolidBrush hoverBg(Gdiplus::Color(255, 241, 244, 249));
            FillRoundedRect(g, pathArea, S(7.0f), hoverBg);
        }

        DrawFolderIcon(g, S(30.0f), S(252.0f), pathHovered ? Palette::Accent : Palette::InkSubtle);

        Gdiplus::StringFormat leftFmt(Gdiplus::StringFormat::GenericTypographic());
        leftFmt.SetFormatFlags(Gdiplus::StringFormatFlagsNoWrap);
        Gdiplus::Font labelFont(uiFamily_.get(), S(11.0f), Gdiplus::FontStyleRegular, Gdiplus::UnitPixel);
        const std::wstring dirLabel = copiedPath_ ? L"已复制安装路径" : L"安装位置";
        Gdiplus::SolidBrush labelBrush(copiedPath_ ? Palette::Success : (pathHovered ? Palette::Accent : Palette::InkSubtle));
        g.DrawString(dirLabel.c_str(), int(dirLabel.size()), &labelFont,
            Gdiplus::PointF(S(48.0f), S(251.0f)), &leftFmt, &labelBrush);

        auto fullPath = options_.directory.wstring();
        if (!fullPath.ends_with(L'\\')) fullPath += L'\\';
        Gdiplus::Font pathFont(latinFamily_.get(), S(12.0f), Gdiplus::FontStyleRegular, Gdiplus::UnitPixel);
        const float maxPathW = pathArea.Width - S(14.0f);
        const auto shownPath = EllipsizeMiddlePath(g, pathFont, fullPath, maxPathW);
        Gdiplus::SolidBrush pathBrush(pathHovered ? Palette::InkPrimary : Palette::InkSecondary);
        g.DrawString(shownPath.c_str(), int(shownPath.size()), &pathFont,
            Gdiplus::PointF(S(30.0f), S(270.0f)), &leftFmt, &pathBrush);

        // Action buttons
        if (stage_ == Stage::Completed) {
            DrawButton(g, SecondaryActionRect(), L"关闭", HitId::SecondaryAction, false, false);
            DrawButton(g, PrimaryActionRect(), L"立即启动", HitId::PrimaryAction, true, false);
        } else if (stage_ == Stage::Failed) {
            DrawButton(g, SecondaryActionRect(), L"关闭", HitId::SecondaryAction, false, false);
            DrawButton(g, PrimaryActionRect(), L"重试", HitId::PrimaryAction, true, false);
        } else {
            DrawButton(g, SecondaryActionRect(), closing_ ? L"取消中" : L"取消",
                HitId::SecondaryAction, false, IsCancelDisabled());
        }

        // Floating tooltip showing full install path when hovered
        if (pathHovered && !copiedPath_) {
            Gdiplus::Font tipFont(latinFamily_.get(), S(11.0f), Gdiplus::FontStyleRegular, Gdiplus::UnitPixel);
            const std::wstring tipText = fullPath + L"  (点击复制)";
            Gdiplus::RectF tipBounds{};
            g.MeasureString(tipText.c_str(), int(tipText.size()), &tipFont, Gdiplus::PointF(0.0f, 0.0f), &leftFmt, &tipBounds);
            const float padX = S(10.0f);
            const float tipW = (std::min)(S(432.0f), tipBounds.Width + padX * 2.0f);
            const float tipH = S(26.0f);
            const float tipX = S(24.0f);
            const float tipY = pathArea.Y - tipH - S(6.0f);
            const Gdiplus::RectF tipRect(tipX, tipY, tipW, tipH);

            Gdiplus::SolidBrush tipShadow(Gdiplus::Color(40, 15, 23, 42));
            FillRoundedRect(g, Gdiplus::RectF(tipX, tipY + S(2.0f), tipW, tipH), S(7.0f), tipShadow);
            Gdiplus::SolidBrush tipBg(Palette::TooltipBg);
            FillRoundedRect(g, tipRect, S(7.0f), tipBg);

            Gdiplus::StringFormat tipFmt(Gdiplus::StringFormat::GenericTypographic());
            tipFmt.SetFormatFlags(Gdiplus::StringFormatFlagsNoWrap);
            tipFmt.SetLineAlignment(Gdiplus::StringAlignmentCenter);
            tipFmt.SetTrimming(Gdiplus::StringTrimmingEllipsisPath);
            Gdiplus::SolidBrush tipTextBrush(Palette::Surface);
            g.DrawString(tipText.c_str(), int(tipText.size()), &tipFont,
                Gdiplus::RectF(tipX + padX, tipY, tipW - padX * 2.0f, tipH), &tipFmt, &tipTextBrush);
        }
    }

    void Paint() {
        PAINTSTRUCT ps{};
        const auto dc = BeginPaint(window_, &ps);
        RECT client{};
        GetClientRect(window_, &client);
        const int width = client.right - client.left;
        const int height = client.bottom - client.top;

        if (EnsureBackBuffer(width, height)) {
            EnsureFonts();
            {
                Gdiplus::Graphics g(backDc_);
                g.SetSmoothingMode(Gdiplus::SmoothingModeHighQuality);
                g.SetPixelOffsetMode(Gdiplus::PixelOffsetModeHighQuality);
                g.SetCompositingQuality(Gdiplus::CompositingQualityHighQuality);
                g.SetInterpolationMode(Gdiplus::InterpolationModeHighQualityBicubic);
                g.SetTextRenderingHint(Gdiplus::TextRenderingHintClearTypeGridFit);

                g.Clear(Palette::Surface);
                DrawHeader(g);
                DrawStepper(g);
                DrawProgressSection(g);
                DrawFooter(g);
                DrawWindowControls(g);

                // Subtle inner border for Win10 fallback (Win11 uses DWMWA_BORDER_COLOR)
                if (!nativeRounded_) {
                    Gdiplus::Pen framePen(Palette::Border, S(1.0f));
                    DrawRoundedRect(g, Gdiplus::RectF(S(0.5f), S(0.5f),
                        float(width) - S(1.0f), float(height) - S(1.0f)), S(10.0f), framePen);
                }
            }

            // Ensure full opacity across all pixels so DWM frame extension never bleeds through ClearType text
            const size_t totalPixels = size_t(width) * size_t(height);
            for (size_t i = 0; i < totalPixels; ++i) backPixels_[i] |= 0xFF000000u;

            BitBlt(dc, 0, 0, width, height, backDc_, 0, 0, SRCCOPY);
        }
        EndPaint(window_, &ps);
    }

    void Display(const Progress& state) {
        statusText_ = state.message;
        applying_ = state.installing;
        if (!state.version.empty()) version_ = state.version;
        stage_ = state.stage;
        if (stage_ != Stage::Failed && stage_ != Stage::Completed) lastActiveStage_ = stage_;
        targetPercent_ = state.percent < 0 ? -1 : std::clamp(state.percent, 0, 100);
        if (targetPercent_ == 100) displayPercent_ = 100.0f;
        if (IsCancelDisabled() && focused_ == HitId::Close) focused_ = HitId::None;
        EnsureAnimationTimer();
        InvalidateCanvas();
    }

    void Start() {
        busy_ = true;
        cancelled_ = false;
        closing_ = false;
        applying_ = false;
        result_ = {};
        errorText_.clear();
        stage_ = Stage::Preparing;
        lastActiveStage_ = Stage::Downloading;
        targetPercent_ = -1;
        displayPercent_ = 0.0f;
        statusText_ = L"正在获取版本信息...";
        EnsureAnimationTimer();
        InvalidateCanvas();

        worker_ = std::thread([this] {
            result_ = RunInstall(options_, [this](Progress state) {
                {
                    std::lock_guard lock(progressMutex_);
                    latest_ = std::move(state);
                }
                PostMessageW(window_, progressMessage, 0, 0);
            }, cancelled_);
            PostMessageW(window_, finishedMessage, 0, 0);
        });
    }

    void Retry() {
        if (busy_) return;
        if (worker_.joinable()) worker_.join();
        focused_ = HitId::None;
        Start();
    }

    void LaunchNow() {
        KillTimer(window_, launchTimer);
        if (OpenInstalledApp(options_.directory, window_)) {
            DestroyWindow(window_);
        } else {
            errorText_ = L"安装已完成，但无法自动打开 Litograph。您可以前往安装目录手动启动。";
            stage_ = Stage::Failed;
            statusText_ = errorText_;
            EnsureAnimationTimer();
            InvalidateCanvas();
        }
    }

    void TickLaunch() {
        if (remaining_ > 0) {
            Display({L"安装完成，" + std::to_wstring(remaining_--) + L" 秒后自动启动 Litograph", 100, false, Stage::Completed, {}});
            return;
        }
        LaunchNow();
    }

    void Finish() {
        if (worker_.joinable()) worker_.join();
        busy_ = false;
        applying_ = false;
        if (closing_ || result_.cancelled) {
            DestroyWindow(window_);
            return;
        }
        if (!result_.error.empty()) {
            errorText_ = result_.error;
            Display({result_.error, 0, false, Stage::Failed, {}});
            return;
        }
        if (options_.elevate || !IsAdmin()) {
            const auto& desktop = options_.elevate ? FOLDERID_PublicDesktop : FOLDERID_Desktop;
            if (!CreateShortcut(options_.directory, desktop)) Log(L"无法创建 Litograph 桌面快捷方式。");
        }
        remaining_ = 3;
        TickLaunch();
        if (!SetTimer(window_, launchTimer, 1000, nullptr)) {
            remaining_ = 0;
            TickLaunch();
        }
    }

    void Close() {
        if (!busy_) {
            KillTimer(window_, launchTimer);
            DestroyWindow(window_);
            return;
        }
        if (applying_) return;
        closing_ = true;
        cancelled_ = true;
        statusText_ = L"正在取消安装...";
        InvalidateCanvas();
    }

    void OnMouseMove(int x, int y) {
        if (!trackingMouse_) {
            TRACKMOUSEEVENT tme{sizeof(tme), TME_LEAVE, window_, 0};
            TrackMouseEvent(&tme);
            trackingMouse_ = true;
        }
        const auto next = HitTest(float(x), float(y));
        if (next != hovered_) {
            hovered_ = next;
            InvalidateCanvas();
        }
    }

    LRESULT Handle(UINT message, WPARAM wParam, LPARAM lParam) {
        switch (message) {
        case WM_CREATE: {
            dpi_ = GetDpiForWindow(window_);
            version_ = options_.version;
            const auto instance = GetModuleHandleW(nullptr);
            const auto resource = FindResourceW(instance, MAKEINTRESOURCEW(2), RT_RCDATA);
            if (resource) {
                const auto bytes = static_cast<const BYTE*>(LockResource(LoadResource(instance, resource)));
                iconStream_.attach(SHCreateMemStream(bytes, SizeofResource(instance, resource)));
                if (iconStream_) icon_.reset(Gdiplus::Image::FromStream(iconStream_.get()));
            }
            const auto appIcon = LoadIconW(instance, MAKEINTRESOURCEW(1));
            SendMessageW(window_, WM_SETICON, ICON_SMALL, LPARAM(appIcon));
            SendMessageW(window_, WM_SETICON, ICON_BIG, LPARAM(appIcon));
            ApplyChrome();
            return 0;
        }
        case WM_DPICHANGED: {
            dpi_ = HIWORD(wParam);
            const auto& bounds = *reinterpret_cast<RECT*>(lParam);
            SetWindowPos(window_, nullptr, bounds.left, bounds.top,
                Px(logicalWidth), Px(logicalHeight), SWP_NOZORDER | SWP_NOACTIVATE);
            ReleaseBackBuffer();
            UpdateFallbackShapeAndShadow();
            InvalidateCanvas();
            return 0;
        }
        case WM_WINDOWPOSCHANGED:
            MoveShadow();
            break;
        case WM_ERASEBKGND:
            return 1;
        case WM_NCHITTEST: {
            POINT pt{GET_X_LPARAM(lParam), GET_Y_LPARAM(lParam)};
            ScreenToClient(window_, &pt);
            const auto hit = HitTest(float(pt.x), float(pt.y));
            if (hit != HitId::None) return HTCLIENT;
            return HTCAPTION;
        }
        case WM_SETCURSOR: {
            if (LOWORD(lParam) == HTCLIENT) {
                POINT pt{};
                GetCursorPos(&pt);
                ScreenToClient(window_, &pt);
                const auto hit = HitTest(float(pt.x), float(pt.y));
                SetCursor(LoadCursorW(nullptr, IsHitEnabled(hit) ? IDC_HAND : IDC_ARROW));
                return TRUE;
            }
            break;
        }
        case WM_MOUSEMOVE:
            OnMouseMove(GET_X_LPARAM(lParam), GET_Y_LPARAM(lParam));
            return 0;
        case WM_MOUSELEAVE:
            trackingMouse_ = false;
            if (hovered_ != HitId::None) {
                hovered_ = HitId::None;
                InvalidateCanvas();
            }
            return 0;
        case WM_LBUTTONDOWN: {
            keyboardFocusVisible_ = false;
            const auto hit = HitTest(float(GET_X_LPARAM(lParam)), float(GET_Y_LPARAM(lParam)));
            if (IsHitEnabled(hit)) {
                pressed_ = hit;
                SetCapture(window_);
                InvalidateCanvas();
            }
            return 0;
        }
        case WM_LBUTTONUP: {
            if (pressed_ != HitId::None) {
                const auto captured = pressed_;
                pressed_ = HitId::None;
                if (GetCapture() == window_) ReleaseCapture();
                const auto hit = HitTest(float(GET_X_LPARAM(lParam)), float(GET_Y_LPARAM(lParam)));
                InvalidateCanvas();
                if (hit == captured) Activate(captured);
            }
            return 0;
        }
        case WM_CAPTURECHANGED:
            if (pressed_ != HitId::None) {
                pressed_ = HitId::None;
                InvalidateCanvas();
            }
            return 0;
        case WM_KEYDOWN: {
            if (wParam == VK_ESCAPE) {
                Close();
                return 0;
            }
            if (wParam == VK_TAB) {
                const auto items = FocusableItems();
                if (!items.empty()) {
                    keyboardFocusVisible_ = true;
                    const bool shift = (GetKeyState(VK_SHIFT) & 0x8000) != 0;
                    auto it = std::find(items.begin(), items.end(), focused_);
                    if (it == items.end()) {
                        focused_ = shift ? items.back() : items.front();
                    } else {
                        const size_t idx = size_t(it - items.begin());
                        focused_ = shift
                            ? items[(idx + items.size() - 1) % items.size()]
                            : items[(idx + 1) % items.size()];
                    }
                    InvalidateCanvas();
                }
                return 0;
            }
            if (wParam == VK_RETURN || wParam == VK_SPACE) {
                if (focused_ != HitId::None && IsHitEnabled(focused_)) {
                    Activate(focused_);
                } else if (HasPrimaryAction()) {
                    Activate(HitId::PrimaryAction);
                }
                return 0;
            }
            break;
        }
        case WM_PAINT:
            Paint();
            return 0;
        case WM_TIMER:
            if (wParam == launchTimer) {
                TickLaunch();
                return 0;
            }
            if (wParam == copiedTimer) {
                KillTimer(window_, copiedTimer);
                copiedPath_ = false;
                InvalidateCanvas();
                return 0;
            }
            if (wParam == animTimer) {
                animPhase_ += 0.022f;
                if (animPhase_ > 1000.0f) animPhase_ -= 1000.0f;
                if (targetPercent_ >= 0) {
                    const float diff = float(targetPercent_) - displayPercent_;
                    if (std::abs(diff) < 0.15f) displayPercent_ = float(targetPercent_);
                    else displayPercent_ += diff * 0.22f;
                }
                EnsureAnimationTimer();
                InvalidateCanvas();
                return 0;
            }
            break;
        case progressMessage: {
            if (!busy_ || closing_) return 0;
            Progress state;
            {
                std::lock_guard lock(progressMutex_);
                state = latest_;
            }
            Display(state);
            return 0;
        }
        case finishedMessage:
            Finish();
            return 0;
        case WM_CLOSE:
            Close();
            return 0;
        case WM_DESTROY:
            KillTimer(window_, launchTimer);
            KillTimer(window_, animTimer);
            KillTimer(window_, copiedTimer);
            if (shadow_) {
                DestroyWindow(shadow_);
                shadow_ = nullptr;
            }
            ReleaseBackBuffer();
            PostQuitMessage(0);
            return 0;
        }
        return DefWindowProcW(window_, message, wParam, lParam);
    }

    static LRESULT CALLBACK Dispatch(HWND window, UINT message, WPARAM wParam, LPARAM lParam) {
        auto* self = reinterpret_cast<Window*>(GetWindowLongPtrW(window, GWLP_USERDATA));
        if (message == WM_NCCREATE) {
            self = static_cast<Window*>(reinterpret_cast<CREATESTRUCTW*>(lParam)->lpCreateParams);
            self->window_ = window;
            SetWindowLongPtrW(window, GWLP_USERDATA, LONG_PTR(self));
        }
        return self ? self->Handle(message, wParam, lParam) : DefWindowProcW(window, message, wParam, lParam);
    }

public:
    explicit Window(Options options) : options_(std::move(options)) {}

    ~Window() {
        if (worker_.joinable()) {
            cancelled_ = true;
            worker_.join();
        }
        ReleaseBackBuffer();
        if (dwmModule_) FreeLibrary(dwmModule_);
    }

    int Show(HINSTANCE instance) {
        WNDCLASSEXW cls{sizeof(cls)};
        cls.lpfnWndProc = Dispatch;
        cls.hInstance = instance;
        cls.hCursor = LoadCursorW(nullptr, IDC_ARROW);
        cls.lpszClassName = L"LitographUpdater";
        cls.hIcon = static_cast<HICON>(LoadImageW(instance, MAKEINTRESOURCEW(1), IMAGE_ICON,
            GetSystemMetrics(SM_CXICON), GetSystemMetrics(SM_CYICON), LR_SHARED));
        cls.hIconSm = static_cast<HICON>(LoadImageW(instance, MAKEINTRESOURCEW(1), IMAGE_ICON,
            GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), LR_SHARED));
        RegisterClassExW(&cls);

        dpi_ = GetDpiForSystem();
        RECT workspace{};
        SystemParametersInfoW(SPI_GETWORKAREA, 0, &workspace, 0);
        const int width = Px(logicalWidth);
        const int height = Px(logicalHeight);
        auto window = CreateWindowExW(
            WS_EX_APPWINDOW,
            cls.lpszClassName, windowTitle,
            WS_POPUP | WS_MINIMIZEBOX | WS_SYSMENU,
            (workspace.left + workspace.right - width) / 2,
            (workspace.top + workspace.bottom - height) / 2,
            width, height, nullptr, nullptr, instance, this);
        if (!window) return 1;

        ShowWindow(window, SW_SHOW);
        UpdateWindow(window);
        Start();

        MSG msg{};
        while (GetMessageW(&msg, nullptr, 0, 0) > 0) {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        return int(msg.wParam);
    }
};
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, PWSTR, int) {
    bool quiet = false;
    try {
        auto options = ReadOptions();
        quiet = options.quiet;
        if (options.elevate && !IsAdmin()) return RelaunchElevated() ? 0 : ERROR_CANCELLED;
        HANDLE mutex = CreateMutexW(nullptr, FALSE, L"Local\\LitographWindowsUpdater");
        const bool alreadyRunning = GetLastError() == ERROR_ALREADY_EXISTS;
        if (!mutex) throw Failure{L"无法启动 Litograph 安装器。"};
        winrt::handle lock{mutex};
        if (alreadyRunning) throw Failure{L"Litograph 安装器已经打开。"};
        if (quiet) {
            const auto result = RunInstall(options, [](Progress) {}, false);
            if (!result.error.empty()) { Log(result.error); return 1; }
            return 0;
        }
        SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        winrt::init_apartment(winrt::apartment_type::single_threaded);
        struct DrawingSession {
            ULONG_PTR token = 0;
            ~DrawingSession() { if (token) Gdiplus::GdiplusShutdown(token); }
        } drawing;
        const Gdiplus::GdiplusStartupInput settings;
        Gdiplus::GdiplusStartup(&drawing.token, &settings, nullptr);
        return Window(std::move(options)).Show(instance);
    } catch (const Failure& failure) {
        Log(failure.message);
        if (!quiet) MessageBoxW(nullptr, failure.message.c_str(), windowTitle, MB_ICONERROR);
    } catch (...) {
        Log(L"无法启动 Litograph 安装器。");
        if (!quiet) MessageBoxW(nullptr, L"无法启动 Litograph 安装器。", windowTitle, MB_ICONERROR);
    }
    return 1;
}
