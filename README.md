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
已发布的 1.2.27 在软件内打开浏览器下载 ZIP，原目录覆盖由同目录运行的 `Watermark.Win.Update.exe` 完成。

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

在同架构 Windows 桌面上可为校验命令追加 `-Launch`，用独立临时配置验证工作台启动、创建会话和正常关闭。出现启动更新提示时，校验会关闭该提示再关闭工作台。可用 `-ReportPath` 保存检查结果。升级旧版时，可用模板设计器的打开或导入入口读取原安装目录 `Templates` 下的配置。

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
