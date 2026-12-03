# 轻影 / Litograph

轻影是一款面向摄影后期的跨平台水印模板设计与影像处理工具。它可以读取照片的 EXIF 信息，将图片、文字、边框和元数据组织成可复用模板，并批量生成最终成片。

本分支使用 Avalonia 和 .NET 10，优先验收 Windows 桌面。旧版宿主、旧界面测试与浏览器对照工具可在 `master` 的拆分基线 `34ac743` 找到。当前范围与验证记录见 [Windows 当前目标](docs/windows-avalonia-goal.md)。

![轻影预设工作区](docs/screenshots/preset-workspace.jpg)

## 核心能力

- 可视化水印模板设计：图层、图片、文字、边框、画布与输出画幅
- EXIF 驱动内容：相机、镜头、焦距、光圈、快门、ISO 等信息可进入模板
- 高精度调色：16-bit 中间管线、基础调色、曲线、HSL 和参考图风格匹配
- RAW 与元数据：LibRaw 解码，并保留 JPEG EXIF、ICC 等必要信息
- 多帧合成：星轨 Maximum、银河堆栈、星点配准和 Sigma 剔除
- 批量处理：模板应用、预览缓存、latest-wins 调度和全分辨率导出
- 跨平台共享使用 Avalonia 控件、模板编辑和影像工作台组件

## 界面预览

### 调色工作台

![轻影调色工作台](docs/screenshots/color-studio.jpg)

### 多帧合成

![轻影多帧合成工作区](docs/screenshots/multi-frame-workspace.jpg)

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

在 Actions 手动运行该工作流可构建 Windows 包并验证 macOS 签名和公证。正式发布由 `master` 推送触发。需要发布已经写入清单的版本时，在修改发布流程或变更日志的提交说明末尾添加 Git trailer `Desktop-Release: app`、`Desktop-Release: installer` 或 `Desktop-Release: full`。2.0.1 首次用 `full` 发布应用和新版安装器。直接从 2.0.0 升级时，应用会寻找与目标应用同版本的安装器。升级至 2.0.1 后，后续更新共用官网下载地址。

| 平台 | 用户下载 | 应用内升级 |
| --- | --- | --- |
| Windows x64 | 官网沿用 `Watermark.Win.Update.exe`。原生 Win32 安装器无需安装 .NET 或 VC++ 运行库，打开后自动安装到 EXE 所在目录。 | 更新器固定使用应用已确认的版本和安装目录，下载、校验并暂存 ZIP 后才请求应用退出。覆盖失败会恢复已替换的原文件。安装成功后三秒自动打开轻影。 |
| macOS Intel / Apple Silicon | 官网沿用 `Litograph.pkg`，两种架构共用 Developer ID 签名、公证的安装包。 | `WatermarkMac` 返回对应版本的应用 ZIP。客户端校验签名团队、Bundle ID、版本和架构，等待旧应用退出后替换，再通过 macOS 启动。无目录写权限时打开同版本 PKG。 |

Windows 安装器用 Visual Studio C++ 工具构建，在用户机器上用 Windows 自带工具解压。官网入口读取 `WatermarkV3` 渠道，应用内更新传入已确认的应用版本。安装器从该版本的 ZIP 下载地址读取对应的 SHA-256 文件。两个入口共用固定安装器、更新包格式和覆盖安装流程。

Mac 包沿用 `Litograph.app`、主程序 `Litograph`、显示名「轻影」、Bundle ID `com.top.thankful.watermark.andorid` 和原 PKG 收据。旧包声明最低 macOS 11，新宿主随包的 .NET 10 运行库要求至少 macOS 12。

应用发布要求两端打包成功，并通过同一提交的 Windows 回归和 macOS Intel、Apple Silicon 回归。Windows 打包与回归独立运行，安装器单独发布要求编译成功并通过同一提交的 Windows 回归。发布 job 用 GitHub OIDC 身份向原有后台 `POST /api/Deploy/UploadToken` 申请每个文件的临时凭证，按返回的 `uploadUrl` 直传七牛并校验 CDN 内容哈希。凭证限定对象键和文件大小。带版本的文件只允许新增，官网的两个固定下载地址允许更新。后台 `CloudSync/SaveVersion` 按平台记录客户端标识、版本、后台返回的 `downloadUrl` 和完整更新说明，写入后用 `GetVersion` 回读。若发布中断，从该次运行选择 **Re-run failed jobs**，复用原始签名产物。

macOS 的两种架构都验证四种相机 RAW 原片的解码、方向、EXIF 和高精度预览。带旋转标记的 Olympus ORF 还验证编辑、三种格式导出与会话重开。移动账号请求、校验与倒计时用例由 Apple Silicon 执行，键盘焦点、布局和原生图像用例继续覆盖两种架构。

每次桌面回归都会校验实际生成的 TRX 报告。报告读取脚本、测试项目或相关工作流有变更时，Windows CI 还会构造缺失、重复及跳过等异常报告，检查校验器能否识别。手动运行 Windows 工作流也会执行这组自测。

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
