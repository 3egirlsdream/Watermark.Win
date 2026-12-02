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

using namespace updater;

namespace {
constexpr UINT progressMessage = WM_APP + 1, finishedMessage = WM_APP + 2;
constexpr UINT_PTR launchTimer = 1;
constexpr wchar_t title[] = L"更新";
constexpr wchar_t executable[] = L"Watermark.Win.exe";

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
            if (end != pid.size() || !options.appProcess) throw Failure{L"轻影进程参数无效。"};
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

std::wstring RunInstall(const Options& options, const Report& report, const std::atomic_bool& cancelled) {
    try { Install(options, report, cancelled); }
    catch (const Cancelled&) { return L"已取消，原安装未更改。"; }
    catch (const Failure& failure) { return failure.message; }
    catch (const winrt::hresult_error& error) {
        return L"无法读取更新渠道。\n" + std::wstring(error.message());
    }
    catch (const fs::filesystem_error& error) {
        const auto path = error.path2().empty() ? error.path1() : error.path2();
        return L"无法写入或替换文件，请检查目录权限和磁盘空间。\n" + path.wstring();
    }
    catch (const std::exception&) { return L"安装失败，请重试。"; }
    return {};
}

bool CreateShortcut(const fs::path& directory) {
    PWSTR folder = nullptr;
    if (FAILED(SHGetKnownFolderPath(FOLDERID_Desktop, 0, nullptr, &folder))) return false;
    const auto shortcut = fs::path(folder) / L"DaVinci Frame Master.lnk";
    CoTaskMemFree(folder);
    winrt::com_ptr<IShellLinkW> link;
    if (FAILED(CoCreateInstance(CLSID_ShellLink, nullptr, CLSCTX_INPROC_SERVER,
            __uuidof(IShellLinkW), link.put_void()))) return false;
    if (FAILED(link->SetPath((directory / executable).c_str())) ||
        FAILED(link->SetWorkingDirectory(directory.c_str())) ||
        FAILED(link->SetDescription(L"©copyright 3egrilsdream@github"))) return false;
    const auto file = link.try_as<IPersistFile>();
    return file && SUCCEEDED(file->Save(shortcut.c_str(), TRUE));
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
    if (!CreateShortcut(directory)) Log(L"无法创建轻影桌面快捷方式。");
    return INT_PTR(ShellExecuteW(owner, L"open", (directory / executable).c_str(),
        nullptr, directory.c_str(), SW_SHOWNORMAL)) > 32;
}

void Fill(HDC dc, const RECT& rect, COLORREF color) {
    HBRUSH brush = CreateSolidBrush(color);
    FillRect(dc, &rect, brush);
    DeleteObject(brush);
}

class Window {
    Options options_;
    HWND window_ = nullptr, shadow_ = nullptr, path_ = nullptr, close_ = nullptr, status_ = nullptr;
    HFONT font_ = nullptr;
    winrt::com_ptr<IStream> iconStream_;
    std::unique_ptr<Gdiplus::Image> icon_;
    UINT dpi_ = 96;
    int percent_ = 0, remaining_ = 0, pathLeft_ = 0, pathRight_ = 0;
    bool busy_ = false, applying_ = false, closing_ = false;
    std::atomic_bool cancelled_ = false;
    std::thread worker_;
    std::mutex progressMutex_;
    Progress latest_;
    std::wstring result_;

    int Px(int value) const { return MulDiv(value, int(dpi_), 96); }

    RECT Rect(int x, int y, int w, int h) const { return {Px(x), Px(y), Px(x + w), Px(y + h)}; }

    HWND Control(const wchar_t* type, const wchar_t* text, DWORD style, int id = 0) {
        return CreateWindowExW(0, type, text, WS_CHILD | WS_VISIBLE | style, 0, 0, 0, 0, window_,
            reinterpret_cast<HMENU>(INT_PTR(id)), GetModuleHandleW(nullptr), nullptr);
    }

    void RebuildShadow() {
        if (!shadow_) return;
        const int width = Px(400), height = Px(230);
        BITMAPINFO info{};
        info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth = width;
        info.bmiHeader.biHeight = -height;
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        void* pixels = nullptr;
        const auto screen = GetDC(nullptr);
        const auto bitmap = CreateDIBSection(screen, &info, DIB_RGB_COLORS, &pixels, nullptr, 0);
        const auto memory = CreateCompatibleDC(screen);
        if (bitmap && pixels && memory) {
            const double scale = double(dpi_) / 96.0;
            for (int y = 0; y < height; ++y) {
                for (int x = 0; x < width; ++x) {
                    const auto dx = std::abs((x + 0.5) / scale - 200) - 185;
                    const auto dy = std::abs((y + 0.5) / scale - 116) - 100;
                    const auto distance = std::hypot((std::max)(dx, 0.0), (std::max)(dy, 0.0)) +
                        (std::min)((std::max)(dx, dy), 0.0) - 5;
                    const auto falloff = (std::max)(distance, 0.0) / 3.5;
                    const auto alpha = DWORD(26 * std::exp(-0.5 * falloff * falloff));
                    static_cast<DWORD*>(pixels)[size_t(y) * width + x] = alpha << 24;
                }
            }
            const auto previous = SelectObject(memory, bitmap);
            SIZE size{width, height};
            POINT origin{};
            BLENDFUNCTION blend{AC_SRC_OVER, 0, 255, AC_SRC_ALPHA};
            UpdateLayeredWindow(shadow_, screen, nullptr, &size, memory, &origin, 0, &blend, ULW_ALPHA);
            SelectObject(memory, previous);
        }
        if (memory) DeleteDC(memory);
        if (bitmap) DeleteObject(bitmap);
        ReleaseDC(nullptr, screen);
    }

    void MoveShadow() const {
        if (!shadow_) return;
        RECT bounds{};
        GetWindowRect(window_, &bounds);
        SetWindowPos(shadow_, window_, bounds.left, bounds.top, 0, 0,
            SWP_NOSIZE | SWP_NOACTIVATE | (IsWindowVisible(window_) ? SWP_SHOWWINDOW : SWP_HIDEWINDOW));
    }

    void Layout() {
        if (auto shape = CreateRoundRectRgn(Px(10), Px(10), Px(390), Px(220), Px(10), Px(10))) {
            if (!SetWindowRgn(window_, shape, TRUE)) DeleteObject(shape);
        }
        const auto nextFont = CreateFontW(-Px(12), 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE,
            DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, L"Segoe UI");
        for (auto control : {path_, status_, close_}) SendMessageW(control, WM_SETFONT, WPARAM(nextFont), FALSE);
        if (font_) DeleteObject(font_);
        font_ = nextFont;

        auto path = options_.directory.wstring();
        if (!path.ends_with(L'\\')) path += L'\\';
        const auto dc = GetDC(window_);
        const auto previous = SelectObject(dc, font_);
        SIZE label{}, text{};
        GetTextExtentPoint32W(dc, L"安装位置", 4, &label);
        GetTextExtentPoint32W(dc, path.c_str(), int(path.size()), &text);
        SelectObject(dc, previous);
        ReleaseDC(window_, dc);
        const int width = (std::min)(Px(300), int(text.cx) + Px(2));
        pathLeft_ = (Px(400) - (label.cx + Px(10) + width)) / 2 + label.cx + Px(10);
        pathRight_ = pathLeft_ + width;
        MoveWindow(path_, pathLeft_, Px(193), width, Px(14), TRUE);
        MoveWindow(status_, Px(28), Px(145), Px(344), Px(41), TRUE);
        MoveWindow(close_, Px(360), Px(10), Px(30), Px(30), TRUE);
        SetWindowTextW(path_, path.c_str());
        RebuildShadow();
        MoveShadow();
    }

    void Paint() const {
        PAINTSTRUCT paint{};
        const auto dc = BeginPaint(window_, &paint);
        Fill(dc, Rect(10, 10, 380, 210), RGB(255, 255, 255));
        Fill(dc, Rect(10, 10, 380, 30), RGB(232, 232, 232));
        if (icon_ && icon_->GetLastStatus() == Gdiplus::Ok) {
            Gdiplus::Graphics graphics(dc);
            graphics.SetInterpolationMode(dpi_ == 96 ? Gdiplus::InterpolationModeNearestNeighbor :
                Gdiplus::InterpolationModeHighQualityBicubic);
            graphics.SetPixelOffsetMode(Gdiplus::PixelOffsetModeHalf);
            const Gdiplus::Rect destination(Px(176), Px(46), Px(48), Px(48));
            graphics.DrawImage(icon_.get(), destination, 0, 0, int(icon_->GetWidth()),
                int(icon_->GetHeight()), Gdiplus::UnitPixel);
        }

        Fill(dc, Rect(60, 115, 280, 10), RGB(230, 230, 230));
        if (percent_) Fill(dc, Rect(60, 115, 280 * percent_ / 100, 10), RGB(6, 176, 37));

        const auto previous = SelectObject(dc, font_);
        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, RGB(0, 0, 0));
        TextOutW(dc, Px(20), Px(18), L"更新", 2);
        SIZE label{};
        GetTextExtentPoint32W(dc, L"安装位置", 4, &label);
        TextOutW(dc, pathLeft_ - Px(10) - label.cx, Px(193), L"安装位置", 4);
        const RECT rule{pathLeft_, Px(207), pathRight_, Px(208)};
        Fill(dc, rule, RGB(171, 173, 179));
        SelectObject(dc, previous);
        EndPaint(window_, &paint);
    }

    void DrawClose(const DRAWITEMSTRUCT& item) const {
        const auto& r = item.rcItem;
        Fill(item.hDC, r, item.itemState & ODS_SELECTED ? RGB(205, 205, 205) : RGB(232, 232, 232));
        const int x = (r.left + r.right) / 2;
        const int y = (r.top + r.bottom) / 2;
        const auto ink = CreatePen(PS_SOLID, Px(3), item.itemState & ODS_DISABLED ? RGB(128, 128, 128) : RGB(0, 0, 0));
        const auto previous = SelectObject(item.hDC, ink);
        MoveToEx(item.hDC, x - Px(5), y - Px(5), nullptr);
        LineTo(item.hDC, x + Px(6), y + Px(6));
        MoveToEx(item.hDC, x + Px(5), y - Px(5), nullptr);
        LineTo(item.hDC, x - Px(6), y + Px(6));
        SelectObject(item.hDC, previous);
        DeleteObject(ink);
        if (item.itemState & ODS_FOCUS) {
            RECT focus = r;
            InflateRect(&focus, -Px(4), -Px(4));
            DrawFocusRect(item.hDC, &focus);
        }
    }

    void Display(const Progress& state) {
        SetWindowTextW(status_, state.message.c_str());
        applying_ = state.installing;
        EnableWindow(close_, !applying_ && !closing_);
        percent_ = (std::clamp)(state.percent, 0, 100);
        const auto progress = Rect(60, 115, 280, 10);
        InvalidateRect(window_, &progress, FALSE);
    }

    void Start() {
        busy_ = true;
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

    void TickLaunch() {
        if (remaining_ > 0) {
            Display({L"安装完成，" + std::to_wstring(remaining_--) + L"S后自动关闭", 100});
            return;
        }
        KillTimer(window_, launchTimer);
        if (OpenInstalledApp(options_.directory, window_)) DestroyWindow(window_);
        else Display({L"安装完成，无法自动打开轻影。", 100});
    }

    void Finish() {
        worker_.join();
        busy_ = false;
        if (closing_) { DestroyWindow(window_); return; }
        if (!result_.empty()) {
            Display({result_, 0});
            return;
        }
        remaining_ = 3;
        TickLaunch();
        if (!SetTimer(window_, launchTimer, 1000, nullptr)) {
            remaining_ = 0;
            TickLaunch();
        }
    }

    void Close() {
        if (!busy_) { DestroyWindow(window_); return; }
        if (applying_) return;
        closing_ = true;
        cancelled_ = true;
        SetWindowTextW(status_, L"正在取消...");
        EnableWindow(close_, FALSE);
    }

    LRESULT Handle(UINT message, WPARAM wParam, LPARAM lParam) {
        switch (message) {
        case WM_CREATE: {
            dpi_ = GetDpiForWindow(window_);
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
            shadow_ = CreateWindowExW(WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE,
                WC_STATICW, nullptr, WS_POPUP, 0, 0, 0, 0, nullptr, nullptr, instance, nullptr);
            path_ = Control(WC_EDITW, L"", ES_AUTOHSCROLL | ES_READONLY | WS_TABSTOP);
            status_ = Control(WC_STATICW, L"下载中", SS_CENTER | SS_NOPREFIX);
            close_ = Control(WC_BUTTONW, L"关闭", BS_OWNERDRAW | WS_TABSTOP, IDCANCEL);
            Layout();
            return 0;
        }
        case WM_DPICHANGED: {
            dpi_ = HIWORD(wParam);
            const auto& bounds = *reinterpret_cast<RECT*>(lParam);
            SetWindowPos(window_, nullptr, bounds.left, bounds.top, Px(400), Px(230), SWP_NOZORDER | SWP_NOACTIVATE);
            Layout();
            return 0;
        }
        case WM_WINDOWPOSCHANGED: MoveShadow(); break;
        case WM_NCHITTEST: {
            POINT point{GET_X_LPARAM(lParam), GET_Y_LPARAM(lParam)};
            ScreenToClient(window_, &point);
            if (point.y >= Px(10) && point.y < Px(40) && point.x < Px(360)) return HTCAPTION;
            return HTCLIENT;
        }
        case WM_PAINT: Paint(); return 0;
        case WM_CTLCOLORSTATIC: {
            const auto dc = reinterpret_cast<HDC>(wParam);
            SetTextColor(dc, HWND(lParam) == status_ ? RGB(128, 128, 128) : RGB(0, 0, 0));
            SetBkColor(dc, RGB(255, 255, 255));
            return LRESULT(GetStockObject(WHITE_BRUSH));
        }
        case WM_DRAWITEM: DrawClose(*reinterpret_cast<DRAWITEMSTRUCT*>(lParam)); return TRUE;
        case WM_COMMAND:
            if (LOWORD(wParam) == IDCANCEL) { Close(); return 0; }
            break;
        case WM_TIMER:
            if (wParam == launchTimer) { TickLaunch(); return 0; }
            break;
        case progressMessage: {
            if (!busy_ || closing_) return 0;
            std::lock_guard lock(progressMutex_);
            Display(latest_);
            return 0;
        }
        case finishedMessage: Finish(); return 0;
        case WM_CLOSE: Close(); return 0;
        case WM_DESTROY:
            if (shadow_) DestroyWindow(shadow_);
            shadow_ = nullptr;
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
        if (worker_.joinable()) { cancelled_ = true; worker_.join(); }
        if (font_) DeleteObject(font_);
    }

    int Show(HINSTANCE instance) {
        WNDCLASSW cls{};
        cls.lpfnWndProc = Dispatch;
        cls.hInstance = instance;
        cls.hCursor = LoadCursorW(nullptr, IDC_ARROW);
        cls.lpszClassName = L"LitographUpdater";
        RegisterClassW(&cls);

        dpi_ = GetDpiForSystem();
        RECT workspace{};
        SystemParametersInfoW(SPI_GETWORKAREA, 0, &workspace, 0);
        const auto width = Px(400), height = Px(230);
        auto window = CreateWindowExW(WS_EX_APPWINDOW | WS_EX_CONTROLPARENT, cls.lpszClassName, title, WS_POPUP,
            (workspace.left + workspace.right - width) / 2, (workspace.top + workspace.bottom - height) / 2,
            width, height, nullptr, nullptr, instance, this);
        if (!window) return 1;
        ShowWindow(window, SW_SHOW);
        Start();

        MSG msg{};
        while (GetMessageW(&msg, nullptr, 0, 0) > 0) {
            if (!IsDialogMessageW(window, &msg)) {
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
            }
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
        if (!mutex) throw Failure{L"无法启动轻影安装器。"};
        winrt::handle lock{mutex};
        if (alreadyRunning) throw Failure{L"轻影安装器已经打开。"};
        if (quiet) {
            const auto result = RunInstall(options, [](Progress) {}, false);
            if (!result.empty()) { Log(result); return 1; }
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
        if (!quiet) MessageBoxW(nullptr, failure.message.c_str(), title, MB_ICONERROR);
    } catch (...) {
        Log(L"无法启动轻影安装器。");
        if (!quiet) MessageBoxW(nullptr, L"无法启动轻影安装器。", title, MB_ICONERROR);
    }
    return 1;
}
