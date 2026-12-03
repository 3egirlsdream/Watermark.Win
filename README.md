# 轻影 / Litograph

> **不止水印相框，摄影师的一站式原生桌面影像工作台** —— 选片、看参数、加水印、批量出片，在一个软件里做完。

轻影（Litograph）2.0 基于 **Avalonia + .NET 10** 全面重构为原生桌面架构（支持 macOS Apple Silicon / Intel 与 Windows x64 / ARM64，100% 本地离线运行）。从拍完插卡直选、多图库标签页筛选、双图拉幕对比与直方图 / 中文 EXIF 检索，到主画布悬浮改版水印、V2 弹性模板与原生 RAW 原画质批量出图，摄影后期全链路一站完成。旧版宿主与拆分基线见 `34ac743`，Windows 桌面验收记录见 [Windows 当前目标](docs/windows-avalonia-goal.md)。

![轻影 2.0 桌面影像工作台](docs/app-store/2.0.3/01-overview.jpg)

## 核心能力

- **读卡选片，先挑再拷**：自动识别 SD / CFexpress 读卡器与外置硬盘，支持 RAW 与 JPEG 分开筛选；只读原卡绝不改数据，拔卡自动保留已选清单并按卷续接，挑完一键原子写入本地、智能去重并同步建库。
- **多图库标签页与多维快筛**：像浏览器标签页一样管理多个摄影项目，收藏与常用标签常驻顶部；支持紧凑网格、等高瀑布流与列表三种视图及连续缩放，按星级、已选状态、40+ 相机品牌、画幅与格式组合秒筛；支持图库一键生成压缩副本（含无损优化与约 1/3 原图体积选项）。
- **双图拉幕对比与参数常驻**：选中两张照片支持左右分屏与重叠拉幕，拖动中线快速看焦与比色；右侧常驻 RGB 三通道直方图与完整中文 EXIF 分类检索；移出图库不删原片，误删统一进入回收站。
- **主画布悬浮改版与 V2 模板设计**：无需跳转独立窗口，在主画布左上角展开悬浮「组件 / 图层 / 布局」面板即可实时调整图层、文字、Logo、分割线与边距；支持按住对照原图与明暗画布一键切换；V2 Flex 弹性布局防遮挡，自动读取 EXIF 匹配相机、镜头与曝光参数，并支持导入标准 V2 模板配置（含 AI 模板技能生成的 `config.json`）批量套用。
- **原生 RAW 解码与原画质批量出图**：内置 LibRaw 与 OpenColorIO，直读 CR3、NEF、ARW、RAF、DNG 等主流 RAW 原片；支持 JPEG、PNG 16、TIFF 16 原尺寸或 1920 / 4K 等比批量导出，完整保留 EXIF 与 ICC 色彩配置；预览与导出共享缓存，同一原片只解码一次。
- **跨平台共享与双渠道分发**：共享 Avalonia 控件、模板编辑和影像工作台组件，支持 Mac App Store 与官网侧载（含应用内更新与签名校验）分发。

## 界面预览

### 多图库标签页与 RGB 直方图

![多图库标签页与多维筛选](docs/app-store/2.0.3/02-gallery.jpg)

### 双图拉幕对比与中文 EXIF

![双图拉幕对比与中文 EXIF](docs/app-store/2.0.3/03-compare-exif.jpg)

### 主画布悬浮水印改版

![主画布悬浮改版](docs/app-store/2.0.3/04-inline-editor.jpg)

### 读卡选片与外置存储导入

![读卡选片与外置存储导入](docs/app-store/2.0.3/05-card-culling.jpg)

### 原生 RAW 解码、批量导出与图库压缩

![原生 RAW 解码、批量导出与图库压缩](docs/app-store/2.0.3/06-export-compress.jpg)

## 项目结构

| 项目 | 用途 |
| --- | --- |
| Watermark.Avalonia | Windows 和 macOS 桌面宿主 |
| Watermark.Avalonia.Android、Watermark.Avalonia.iOS | Android 和 iOS 移动端宿主。当前阶段暂停发布验收 |
| Watermark.NativeUI、Watermark.MobileUI | 原生共享控件与移动界面 |
| Watermark.Editor、Watermark.Workspace | 模板编辑、工作台与影像处理 |
| Watermark.Shared | 私有 Git 子模块，提供共享模型与影像管线 |
| native | 原生影像 ABI、构建脚本与预编译产物 |

### `Watermark.Shared` 私有子模块

`Watermark.Shared` 的源码不存放在本仓库中。父仓库只记录一个 Git 子模块提交指针；实际代码位于独立私有仓库 `3egirlsdream/Watermark.Shared`。

克隆者必须拥有该私有仓库的访问权限：

```bash
git clone --recurse-submodules https://github.com/3egirlsdream/Watermark.Win.git
cd Watermark.Win
```

已经克隆父仓库时，可以补充初始化：

```bash
git submodule update --init --recursive
```

## 构建

Windows、Android 和 iOS 宿主直接使用仓库中按架构保存的原生库。macOS CI 按目标架构和工具链缓存已编译的 LibRaw、LibTIFF、OpenColorIO 及其依赖，每次重新链接当前提交的图像库。

### Windows

在装有 .NET 10 SDK 的 Windows 开发环境构建并验收 Avalonia 桌面版。

```powershell
dotnet restore Watermark.Avalonia.slnx -p:TargetFramework=net10.0
dotnet build Watermark.Avalonia/Watermark.Avalonia.csproj -c Release -f net10.0 --no-restore
./scripts/test-avalonia-windows.ps1 -Configuration Release -NoRestore
```

发布时选择目标设备架构。解压或复制整份发布目录后，双击 `Watermark.Win.exe` 启动「轻影 Litograph」。自包含包内置 .NET 10。

```powershell
$runtime = 'win-x64' # ARM64 设备用 win-arm64
$package = "artifacts/windows-publish/$runtime"
dotnet publish Watermark.Avalonia/Watermark.Avalonia.csproj -c Release -f net10.0 -r $runtime --self-contained true -o $package
./scripts/Test-AvaloniaWindowsPackage.ps1 -PackageDirectory $package -Runtime $runtime
```

Windows `WatermarkV3` 更新通道使用 `Litograph-Windows-<版本>.zip`。从 x64 自包含发布目录生成更新包。`Watermark.Win.exe` 位于 ZIP 根目录，旧更新器可覆盖原安装目录并沿用现有快捷方式。
已发布的 1.2.27 在软件内打开浏览器下载 ZIP，同目录的旧安装器也能读取这个渠道。新版从应用内启动安装器时会传入当前安装目录。

```powershell
./scripts/New-AvaloniaWindowsUpdateArchive.ps1 -PackageDirectory artifacts/windows-publish/win-x64
```

Windows Native AOT 使用 .NET 10 SDK、Visual Studio 的「使用 C++ 的桌面开发」和 Windows SDK。
构建 ARM64 包时需要安装 ARM64 MSVC 工具。使用对应架构的 Windows 运行发布包检查。

```powershell
./scripts/Publish-AvaloniaWindowsAot.ps1 -Runtime win-x64 -Smoke -Launch
./scripts/Publish-AvaloniaWindowsAot.ps1 -Runtime win-arm64 -Smoke
```

检查覆盖原生包架构、图片处理库校验、V2 模板保存与读取、旧模板读取、工作台恢复和批量 JPEG 导出。
模板和服务 JSON 使用 System.Text.Json 源生成。发布脚本保留 SkiaSharp 的已知裁剪警告，并拒绝其他 AOT 或裁剪警告。

在同架构 Windows 桌面上可为校验命令追加 `-Launch`，用独立临时配置验证工作台启动、创建会话和正常关闭。可用 `-ReportPath` 保存检查结果。升级旧版时，可用模板设计器的打开或导入入口读取原安装目录 `Templates` 下的配置。

### 桌面侧载发布

提高 [DesktopVersion.props](Watermark.Avalonia/DesktopVersion.props) 的三段版本号，在 [CHANGELOG.md](CHANGELOG.md) 增加对应的 `## [版本号]` 和更新说明，再推送到 `master`，即可通过[桌面发布工作流](.github/workflows/desktop-release.yml)发布两端应用。Windows 安装器改动时，单独提高 [WindowsInstallerVersion.props](scripts/release/WindowsInstallerVersion.props) 的版本号即可构建并发布安装器，打包仅编译安装器。

在 Actions 手动运行该工作流可构建 Windows 包并验证 macOS 签名和公证。正式发布由 `master` 推送触发。需要发布已经写入清单的版本时，在修改发布流程或变更日志的提交说明末尾添加 Git trailer `Desktop-Release: app`、`Desktop-Release: installer` 或 `Desktop-Release: full`。Windows 2.0.0 和 2.0.1 会寻找与目标应用版本一致的安装器。从 2.0.2 起，应用内更新使用官网下载地址。发布应用前需确保同版本安装器已经上线，或者在同一次发布中把安装器版本设为与应用一致。

| 平台 | 用户下载 | 应用内升级 |
| --- | --- | --- |
| Windows x64 | 官网沿用 `Watermark.Win.Update.exe`。原生 Win32 安装器无需安装 .NET 或 VC++ 运行库，打开后自动安装到 EXE 所在目录。 | 更新器固定使用应用已确认的版本和安装目录，下载、校验并暂存 ZIP 后才请求应用退出。覆盖失败会恢复已替换的原文件。安装成功后三秒自动打开轻影。 |
| macOS Intel / Apple Silicon | 官网沿用 `Litograph.pkg`，两种架构共用 Developer ID 签名、公证的安装包。 | `WatermarkMac` 返回对应版本的应用 ZIP。客户端校验签名团队、Bundle ID、版本和架构，等待旧应用退出后替换，再通过 macOS 启动。无目录写权限时打开同版本 PKG。 |

Windows 安装器用 Visual Studio C++ 工具构建，在用户机器上用 Windows 自带工具解压。官网入口读取 `WatermarkV3` 渠道，应用内更新传入已确认的应用版本。安装器从该版本的 ZIP 下载地址读取对应的 SHA-256 文件。两个入口共用固定安装器、更新包格式和覆盖安装流程。

Mac 包沿用 `Litograph.app`、主程序 `Litograph`、Bundle ID `com.top.thankful.watermark.andorid` 和原 PKG 收据。自 2.0.4 起，系统菜单和应用包统一显示为 Litograph。旧包声明最低 macOS 11，新宿主随包的 .NET 10 运行库要求至少 macOS 12。

应用发布要求两端打包成功，并通过同一提交的 Windows 回归和 macOS Intel、Apple Silicon 回归。主分支由桌面发布工作流调用 Windows CI，普通包、AOT 和回归并行。正式更新直接使用当次运行编出的 x64 AOT ZIP 和 SHA-256 文件。Mac 两种架构各编一次影像库和桌面宿主，签名任务用这两份宿主组装通用包，与回归并行。安装器单独发布要求编译成功并通过同一提交的 Windows CI。发布 job 用 GitHub OIDC 身份向原有后台 `POST /api/Deploy/UploadToken` 申请每个文件的临时凭证，按返回的 `uploadUrl` 直传七牛并校验 CDN 内容哈希。凭证限定对象键和文件大小。带版本的文件只允许新增，官网的两个固定下载地址允许更新。后台 `CloudSync/SaveVersion` 按平台记录客户端标识、版本、后台返回的 `downloadUrl` 和完整更新说明，写入后用 `GetVersion` 回读。若发布中断，从该次运行选择 **Re-run failed jobs**，复用原始签名产物。

macOS 的两种架构都验证四种相机 RAW 原片的解码、方向、EXIF 和高精度预览。带旋转标记的 Olympus ORF 还验证编辑、三种格式导出与会话重开。移动账号请求、校验与倒计时用例由 Apple Silicon 执行，键盘焦点、布局和原生图像用例继续覆盖两种架构。

每个桌面架构编译一次测试程序集。桌面交互、编辑器与其他 UI、字体压力测试在独立 runner 上并行执行，字体组也负责 Shared 与 Workspace 回归。Windows 专属用例只在 Windows 执行。汇总任务逐个比对测试发现清单和 TRX 报告，重复、缺失或跳过均会阻止发布。展示截图可在本地设置 `WM_CAPTURE_SHOWCASE=1` 后运行 `BuildAndVerifyThreeComplexTemplates_UsingVisualTemplateEditor` 生成。报告读取脚本、测试项目或相关工作流有变更时，Windows CI 还会构造缺失、重复及跳过等异常报告，检查校验器能否识别。手动运行 Windows 工作流也会执行这组自测。

**GitHub Actions 凭据**

- `SUBMODULE_SSH_KEY`、`SUBMODULE_KNOWN_HOSTS` 用于检出私有共享库。七牛 AK/SK 保存在后台，发布 job 只需要 `id-token: write`。
- Apple 沿用 FKFinder 的五个 Secret 名称。`WEBSITE_DEVELOPER_ID_P12_BASE64` 和 `WEBSITE_DEVELOPER_ID_P12_PASSWORD` 用于导入签名身份。轻影同时分发应用和 PKG，因此轻影仓库的 PKCS#12 要包含团队 `AXBYDPHN88` 的 Developer ID Application 和 Developer ID Installer 证书及对应私钥。
- `WEBSITE_NOTARY_KEY_BASE64`、`WEBSITE_NOTARY_KEY_ID`、`WEBSITE_NOTARY_ISSUER_ID` 用于 Apple 公证。使用本机钥匙串打包时可设置 `WEBSITE_NOTARY_PROFILE` 和 `WEBSITE_SIGNING_IDENTITY`。打包脚本要求应用及安装器公证均为 Accepted，并校验装订票据。

App Store 走独立渠道，商店宿主以 `MacDistributionChannel=AppStore` 编译，检查更新时打开轻影的商店页面。

### 其他平台

- [Android 宿主与 APK 检查](docs/avalonia-android.md)
- [iOS 宿主与验收](docs/avalonia-ios.md)
- macOS 桌面使用 `Watermark.Avalonia`，原生 dylib 按目标架构构建。仓库包含 [macOS CI 工作流](.github/workflows/avalonia-macos.yml)。

## 原生影像依赖

普通应用构建直接使用 `native/artifacts` 中已经验证的二进制，不会下载或编译 LibRaw 源码，也不会在应用运行时下载任何原生依赖。

仓库内已包含以下发布产物：

- iOS：arm64 真机及 arm64 / x86_64 模拟器 XCFramework
- Android：arm64-v8a / x86_64 `.so`
- Windows：x64 / ARM64 DLL

当前固定使用 [LibRaw 0.22.1 官方源码](https://www.libraw.org/data/LibRaw-0.22.1.tar.gz)，SHA-256 为 `a789dc4e2409e2901d93793a4e0b80c7b49d0d97cf6ad71c850eb7616acfd786`。本仓库不提交 LibRaw 实现源码，只保留许可与版权文件；维护者重新生成原生二进制时，需要自行取得对应官方源码并放到约定目录，构建脚本不会自动下载它。

详细的二进制清单、校验值和维护流程见：

- [原生影像后端说明](native/Watermark.Imaging.Native/README.md)
- [预编译二进制提交说明](native/NATIVE-BINARY-COMMIT.md)
- [第三方软件声明](THIRD-PARTY-NOTICES)

## 测试

Windows 门禁运行 Avalonia、工作台与共享层的 .NET 10 测试。对照测试从 Git 历史读取拆分基线的源文件哈希，因此测试使用包含该提交的检出。原生 ABI 和链接检查见 `native/tests`。
