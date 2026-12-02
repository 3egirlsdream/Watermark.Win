#include "Updater.h"
#include <commctrl.h>
#include <shellapi.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <winrt/base.h>
#include <mutex>
#include <thread>
#include <vector>

using namespace updater;

namespace {
constexpr int pathId = 100, browseId = 101, shortcutId = 102;
constexpr UINT progressMessage = WM_APP + 1, finishedMessage = WM_APP + 2;
constexpr wchar_t title[] = L"轻影安装与更新";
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
    const wchar_t* tail = PathGetArgsW(GetCommandLineW());
    SHELLEXECUTEINFOW info{sizeof(info)};
    info.fMask = SEE_MASK_NOASYNC;
    info.lpVerb = L"runas";
    info.lpFile = path.c_str();
    info.lpParameters = tail;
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
        return L"无法写入或替换文件，请关闭轻影并检查目录权限和磁盘空间。\n" + path.wstring();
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
        FAILED(link->SetWorkingDirectory(directory.c_str()))) return false;
    return SUCCEEDED(link.as<IPersistFile>()->Save(shortcut.c_str(), TRUE));
}

std::wstring ReadText(HWND control) {
    const int length = GetWindowTextLengthW(control);
    std::wstring text(size_t(length) + 1, L'\0');
    text.resize(GetWindowTextW(control, text.data(), length + 1));
    return text;
}

class Window {
    Options options_;
    bool fromApp_;
    HWND window_ = nullptr, heading_ = nullptr, description_ = nullptr, directoryLabel_ = nullptr;
    HWND directory_ = nullptr, browse_ = nullptr, shortcut_ = nullptr, status_ = nullptr;
    HWND progress_ = nullptr, primary_ = nullptr, cancel_ = nullptr;
    HFONT font_ = nullptr, largeFont_ = nullptr;
    HBRUSH background_ = CreateSolidBrush(RGB(248, 250, 253));
    HICON icon_ = nullptr;
    UINT dpi_ = 96;
    bool busy_ = false, applying_ = false, done_ = false, marquee_ = false, addShortcut_ = false;
    std::atomic_bool cancelled_ = false;
    std::thread worker_;
    std::mutex progressMutex_;
    Progress latest_;
    std::wstring result_;

    int Pixels(int value) const { return MulDiv(value, int(dpi_), 96); }

    HWND Control(const wchar_t* type, const wchar_t* text, DWORD style, int id, DWORD ex = 0) {
        return CreateWindowExW(ex, type, text, WS_CHILD | WS_VISIBLE | style, 0, 0, 0, 0, window_,
            reinterpret_cast<HMENU>(INT_PTR(id)), GetModuleHandleW(nullptr), nullptr);
    }

    void Layout() {
        const auto place = [this](HWND control, int x, int y, int w, int h) {
            MoveWindow(control, Pixels(x), Pixels(y), Pixels(w), Pixels(h), TRUE);
        };
        const int footerOffset = fromApp_ ? 34 : 0;
        place(heading_, 76, 25, 376, 38);
        place(description_, 77, 63, 375, 24);
        place(directoryLabel_, 28, 108, 424, 22);
        place(directory_, 28, 135, fromApp_ ? 424 : 344, 28);
        place(browse_, 382, 134, 70, 30);
        place(shortcut_, 28, 174, 424, 24);
        place(status_, 28, 198 - footerOffset, 424, 63);
        place(progress_, 28, 265 - footerOffset, 424, 8);
        place(primary_, 252, 295 - footerOffset, 105, 34);
        place(cancel_, 367, 295 - footerOffset, 85, 34);
        HFONT font = CreateFontW(-Pixels(14), 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE,
            DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, L"Microsoft YaHei UI");
        HFONT large = CreateFontW(-Pixels(28), 0, 0, 0, FW_SEMIBOLD, FALSE, FALSE, FALSE,
            DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, L"Microsoft YaHei UI");
        for (auto item : {description_, directoryLabel_, directory_, browse_, shortcut_, status_, primary_, cancel_})
            SendMessageW(item, WM_SETFONT, WPARAM(font), TRUE);
        SendMessageW(heading_, WM_SETFONT, WPARAM(large), TRUE);
        if (font_) DeleteObject(font_);
        if (largeFont_) DeleteObject(largeFont_);
        font_ = font;
        largeFont_ = large;
    }

    void PickDirectory() {
        winrt::com_ptr<IFileDialog> dialog;
        if (FAILED(CoCreateInstance(CLSID_FileOpenDialog, nullptr, CLSCTX_INPROC_SERVER,
                __uuidof(IFileDialog), dialog.put_void()))) return;
        dialog->SetOptions(FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
        dialog->SetTitle(L"选择轻影安装目录");
        if (FAILED(dialog->Show(window_))) return;
        winrt::com_ptr<IShellItem> item;
        PWSTR path = nullptr;
        if (SUCCEEDED(dialog->GetResult(item.put())) && SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH, &path))) {
            SetWindowTextW(directory_, path);
            CoTaskMemFree(path);
        }
    }

    void Display(const Progress& state) {
        const auto text = busy_ && state.percent >= 0
            ? state.message + L"  " + std::to_wstring(state.percent) + L"%" : state.message;
        SetWindowTextW(status_, text.c_str());
        applying_ = state.installing;
        EnableWindow(cancel_, !applying_ && !cancelled_);
        const bool animate = state.percent < 0;
        if (animate != marquee_) {
            auto style = GetWindowLongPtrW(progress_, GWL_STYLE);
            SetWindowLongPtrW(progress_, GWL_STYLE, animate ? style | PBS_MARQUEE : style & ~PBS_MARQUEE);
            SendMessageW(progress_, PBM_SETMARQUEE, animate, 24);
            marquee_ = animate;
        }
        if (!animate) SendMessageW(progress_, PBM_SETPOS, state.percent, 0);
    }

    void Start() {
        if (busy_) return;
        if (done_) {
            if (IsAdmin()) { DestroyWindow(window_); return; }
            const auto exe = options_.directory / executable;
            if (INT_PTR(ShellExecuteW(window_, L"open", exe.c_str(), nullptr, options_.directory.c_str(),
                    SW_SHOWNORMAL)) > 32) DestroyWindow(window_);
            else SetWindowTextW(status_, L"已完成安装，无法自动打开轻影。");
            return;
        }
        const auto path = ReadText(directory_);
        if (path.empty() || !fs::path(path).is_absolute()) {
            SetWindowTextW(status_, L"请选择有效的安装目录。");
            SetFocus(directory_);
            return;
        }
        options_.directory = fs::path(path).lexically_normal();
        addShortcut_ = !fromApp_ && SendMessageW(shortcut_, BM_GETCHECK, 0, 0) == BST_CHECKED;
        busy_ = true;
        cancelled_ = false;
        for (auto control : {primary_, directory_, browse_, shortcut_}) EnableWindow(control, FALSE);
        ShowWindow(progress_, SW_SHOW);
        Display({L"正在准备更新…"});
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

    void Finish() {
        worker_.join();
        busy_ = false;
        done_ = result_.empty();
        const bool elevated = done_ && IsAdmin();
        if (elevated) result_ = L"安装完成。请从快捷方式或安装目录打开轻影。";
        if (done_ && !elevated && addShortcut_ && !CreateShortcut(options_.directory))
            result_ = L"安装完成。未能创建桌面快捷方式。";
        Display({result_.empty() ? L"轻影已就绪。" : result_, done_ ? 100 : 0});
        if (!done_) ShowWindow(progress_, SW_HIDE);
        for (auto control : {primary_, cancel_}) EnableWindow(control, TRUE);
        for (auto control : {directory_, browse_, shortcut_}) EnableWindow(control, !done_);
        SetWindowTextW(primary_, done_ ? (elevated ? L"完成" : L"打开轻影") : L"重试");
        if (elevated) ShowWindow(cancel_, SW_HIDE);
        else SetWindowTextW(cancel_, done_ ? L"关闭" : L"取消");
        SetFocus(primary_);
    }

    void Close() {
        if (!busy_) { DestroyWindow(window_); return; }
        if (applying_) return;
        cancelled_ = true;
        SetWindowTextW(status_, L"正在取消…");
        EnableWindow(cancel_, FALSE);
    }

    LRESULT Handle(UINT message, WPARAM wParam, LPARAM lParam) {
        switch (message) {
        case WM_CREATE:
            dpi_ = GetDpiForWindow(window_);
            icon_ = LoadIconW(GetModuleHandleW(nullptr), MAKEINTRESOURCEW(1));
            SendMessageW(window_, WM_SETICON, ICON_SMALL, LPARAM(icon_));
            SendMessageW(window_, WM_SETICON, ICON_BIG, LPARAM(icon_));
            heading_ = Control(WC_STATICW, fromApp_ ? L"更新轻影" : L"安装轻影", SS_NOPREFIX, 0);
            description_ = Control(WC_STATICW, fromApp_ ? L"下载新版并覆盖当前安装" : L"下载安装轻影桌面版", SS_NOPREFIX, 0);
            directoryLabel_ = Control(WC_STATICW, L"安装目录", SS_NOPREFIX, 0);
            directory_ = Control(WC_EDITW, options_.directory.c_str(),
                ES_AUTOHSCROLL | (fromApp_ ? ES_READONLY : WS_TABSTOP), pathId, WS_EX_CLIENTEDGE);
            browse_ = Control(WC_BUTTONW, L"浏览…", WS_TABSTOP, browseId);
            shortcut_ = Control(WC_BUTTONW, L"创建桌面快捷方式", BS_AUTOCHECKBOX | WS_TABSTOP, shortcutId);
            SendMessageW(shortcut_, BM_SETCHECK, BST_CHECKED, 0);
            status_ = Control(WC_STATICW, fromApp_ ? L"准备更新" : L"", SS_NOPREFIX, 0);
            progress_ = Control(PROGRESS_CLASSW, L"", PBS_SMOOTH, 0);
            primary_ = Control(WC_BUTTONW, fromApp_ ? L"更新" : L"安装", BS_DEFPUSHBUTTON | WS_TABSTOP, IDOK);
            cancel_ = Control(WC_BUTTONW, L"取消", WS_TABSTOP, IDCANCEL);
            ShowWindow(progress_, SW_HIDE);
            if (fromApp_) {
                ShowWindow(browse_, SW_HIDE);
                ShowWindow(shortcut_, SW_HIDE);
            }
            Layout();
            return 0;
        case WM_DPICHANGED: {
            dpi_ = HIWORD(wParam);
            const auto& bounds = *reinterpret_cast<RECT*>(lParam);
            SetWindowPos(window_, nullptr, bounds.left, bounds.top, bounds.right - bounds.left,
                bounds.bottom - bounds.top, SWP_NOZORDER | SWP_NOACTIVATE);
            Layout();
            return 0;
        }
        case WM_PAINT: {
            PAINTSTRUCT paint{};
            HDC dc = BeginPaint(window_, &paint);
            DrawIconEx(dc, Pixels(27), Pixels(25), icon_, Pixels(35), Pixels(35), 0, nullptr, DI_NORMAL);
            const int divider = fromApp_ ? 249 : 283;
            RECT line{Pixels(28), Pixels(divider), Pixels(452), Pixels(divider + 1)};
            FillRect(dc, &line, GetSysColorBrush(COLOR_3DLIGHT));
            EndPaint(window_, &paint);
            return 0;
        }
        case WM_CTLCOLORSTATIC: {
            HDC dc = reinterpret_cast<HDC>(wParam);
            const auto control = reinterpret_cast<HWND>(lParam);
            SetTextColor(dc, control == heading_ ? RGB(19, 41, 74) : RGB(58, 71, 91));
            SetBkMode(dc, TRANSPARENT);
            return LRESULT(background_);
        }
        case WM_COMMAND:
            switch (LOWORD(wParam)) {
            case IDOK: Start(); return 0;
            case IDCANCEL: Close(); return 0;
            case browseId: PickDirectory(); return 0;
            }
            break;
        case progressMessage: {
            if (!busy_ || cancelled_) return 0;
            std::lock_guard lock(progressMutex_);
            Display(latest_);
            return 0;
        }
        case finishedMessage: Finish(); return 0;
        case WM_CLOSE: Close(); return 0;
        case WM_DESTROY: PostQuitMessage(0); return 0;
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
    explicit Window(Options options) : options_(std::move(options)), fromApp_(!options_.directory.empty()) {
        if (!fromApp_) options_.directory = DefaultDirectory();
    }

    ~Window() {
        if (worker_.joinable()) { cancelled_ = true; worker_.join(); }
        if (font_) DeleteObject(font_);
        if (largeFont_) DeleteObject(largeFont_);
        DeleteObject(background_);
    }

    int Show(HINSTANCE instance) {
        INITCOMMONCONTROLSEX controls{sizeof(controls), ICC_PROGRESS_CLASS};
        InitCommonControlsEx(&controls);
        WNDCLASSW cls{};
        cls.lpfnWndProc = Dispatch;
        cls.hInstance = instance;
        cls.hCursor = LoadCursorW(nullptr, IDC_ARROW);
        cls.hbrBackground = background_;
        cls.lpszClassName = L"LitographUpdater";
        RegisterClassW(&cls);

        constexpr DWORD style = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX;
        dpi_ = GetDpiForSystem();
        RECT bounds{0, 0, Pixels(480), Pixels(fromApp_ ? 318 : 352)};
        AdjustWindowRectExForDpi(&bounds, style, FALSE, WS_EX_CONTROLPARENT, dpi_);
        RECT workspace{};
        SystemParametersInfoW(SPI_GETWORKAREA, 0, &workspace, 0);
        const auto width = bounds.right - bounds.left, height = bounds.bottom - bounds.top;
        auto window = CreateWindowExW(WS_EX_CONTROLPARENT, cls.lpszClassName, title, style,
            (workspace.left + workspace.right - width) / 2, (workspace.top + workspace.bottom - height) / 2,
            width, height, nullptr, nullptr, instance, this);
        if (!window) return 1;
        ShowWindow(window, SW_SHOW);
        SetFocus(primary_);
        if (fromApp_) PostMessageW(window, WM_COMMAND, IDOK, 0);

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
