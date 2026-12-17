# Avalonia Android 迁移与 16KB 验证

Android 保留原包名 `com.top.thankful.watermark.andorid`，系统显示名为「水印相框软件」。发布包按小米应用商店要求声明 Android 10 至 17（API 29–37）的兼容范围，目标 SDK 仍为 Android 16（API 36）。

## 移动图库与工坊

首次启动沿用隐私确认页和原本地同意记录。同意后进入图库并启动账号恢复及默认资源下载，不自动申请系统相册权限。照片和文件通过系统选择器访问，导出到相册使用 MediaStore。系统相册权限仅在用户主动进入系统相册并点击“授权访问”时申请，拒绝后重新启动不会再次弹窗。安装权限用于用户手动确认的站内更新。

Release APK 使用 Mono Full AOT 和裁剪，发布流水线产出一个 ARM64 APK。调试版仍可构建 x64 供模拟器使用。

## 原生库和打包所有权

- 自有影像库保留 ABI 4、LibRaw 0.22.1、LibTIFF 4.7.2 和 OpenColorIO 2.5.2，依赖仍由原锁文件验证。两种 Android ABI 以 NDK 26.1.10909125 重建。链接显式设置 `max-page-size=16384` 和 `common-page-size=16384`，同时处理 LOAD 与 RELRO 边界；C++ 运行时静态链接。
- Skia 保留 SkiaSharp 2.88.9 / 原生 ABI 88.1。源码来自该版本上游固定的 `mono/skia` 提交 `4bed689c9c9eb77a120c6a9d54af6a572c85d1c2`，17 个依赖与 GN 工具均记录地址、提交和 SHA-256。只调整上游 GN 的 NDK 工具路径、统一 sysroot 与链接对齐，渲染源码、字体引擎、编解码器版本和功能开关保持原版。
- Android 宿主显式使用仓库内 arm64-v8a/x86_64 库，排除 NuGet 自带的 Android Skia 原生资源，以及通用依赖经 RID 回退引入的 Linux Skia/HarfBuzz 资源，避免同名 Linux 库抢占 Android 库。其他宿主的包解析保持各自配置。原许可证和第三方声明随 APK 打包。
- `XA0141`（页面不兼容）和 `XA4301`（同名库被忽略）作为构建错误处理。最终 APK 另校验实际 ELF 架构、LOAD 对齐与虚拟地址/文件偏移关系、RELRO 对相邻可写数据的影响、未压缩 ZIP 数据偏移，以及四个自有原生文件的固定哈希。构建成功本身不能代替 APK 检查。

规则依据 [Android 16KB 页面支持指南](https://developer.android.com/guide/practices/page-sizes)。RELRO 校验同时接受指南列出的独立 LOAD 布局，兼容 .NET 的 assembly-store ELF。Skia 功能开关取自 [2.88.9 的 Android 构建配置](https://github.com/mono/SkiaSharp/blob/v2.88.9/native/android/build.cake)。

## 构建和静态检查

已提交的库可直接用于原生宿主构建；从源码重建需安装固定 NDK、CMake/Ninja 和 Python 3.12+：

```powershell
./native/scripts/build-native-android.ps1
python native/scripts/build-skia-android.py
./scripts/test-avalonia.ps1
```

Windows 构建器新增 LibRaw CMake 包装，读取上游完整 reentrant 库源码列表，不维护另一份解码器清单。旧 Unix 构建脚本也使用同样的 16KB 链接参数。Skia 来源锁为 `native/skia-android.lock.json`，产物哈希为 `native/artifacts/android/skia-manifest.json`；影像库继续更新原 `native/artifacts/manifest.json`。

在装有 Android 工作负载及 SDK 平台 36、Build-Tools 36.0.0 的 Mac 上运行 `python3 scripts/release/build-android.py`。脚本读取本机旧版 `Watermark.Andorid/Signing/AndroidSigning.props` 和正式密钥库，核对官方旧 APK 的签名证书、版本号、包名、显示名、权限及 16KB 对齐。

Android 构建由[统一发布工作流](../.github/workflows/desktop-release.yml)调用，版本和构建号与 [ReleaseVersion.props](../ReleaseVersion.props) 一致。签名使用 `android-release` 环境中的 `WATERMARK_ANDROID_KEYSTORE_BASE64`、`WATERMARK_ANDROID_KEY_ALIAS`、`WATERMARK_ANDROID_STORE_PASS`、`WATERMARK_ANDROID_KEY_PASS`。构建产物包含一个 ARM64 APK 和 16KB 校验报告，APK 与其他平台安装包在同一 GitHub Release 发布。

## 设备运行检查

使用明确指定的 x86_64、16KB Android 设备。测试脚本先检查真实页大小和架构，在唯一临时目录运行现有 C++ 测试及 Skia/RAW 探针，结束后清理自己创建的设备目录。`-RawSamples` 可选，提供时验证四个原 CC0 RAW 样本的固定哈希：

```powershell
./native/scripts/build-native-android.ps1 -Abi x86_64 -BuildTests
./native/tests/test-android-16kb.ps1 -Serial emulator-5582 `
  -Adb '<Android SDK>/platform-tools/adb.exe' `
  -AdbServerPort 5038 `
  -RawSamples artifacts/test-results/raw-samples
```

上例对应本机独立 ADB 服务端口，普通默认服务可省略 `-AdbServerPort`。探针程序保留两库对比模式，并以 `dladdr`/`realpath` 核对符号实际所属文件，避免同名 SONAME 导致自比。可在 4KB 环境使用原版库作为基准，比较原版与重建版的实际输出：

```text
skia_android_parity ORIGINAL.so REBUILT.so FONT.ttf
android_raw_parity ORIGINAL.so REBUILT.so INPUT.DNG INPUT.NEF INPUT.CR3 INPUT.ORF
```

## 旧版独立宿主的历史验收

- 完整五组 Release 门禁 **2048 项、零跳过**（原生 732、Razor 499×2、共享 159×2），.NET 8/10 用例逐项一致，原模板和渲染断言未修改。结果：`artifacts/test-results/avalonia-ci/d13c657732514ea39c195e4dff2da5f3/summary.json`。
- 页面与 APK 校验器 **9 项**反例/有效布局检查通过；Windows 原生打包回归 **47 项**通过。最终 APK 的两种 ABI 共 **26 个原生库**通过检查，四个固定库的实际 APK 哈希与仓库产物一致。
- 独立 API 35 x86_64 模拟器实际页大小为 **16384**。五项原 C++ 测试通过：后端能力、星点对齐、预览、OCIO、TIFF16。
- 同一固定字体下，圆角/透明/描边、居中拉丁/CJK 文字、分数裁切与变形、PNG/JPEG 编码字节和解码像素共 **7 项**与原版 Android Skia 逐字节一致；重建版在 16KB 环境运行也通过。
- 四种实拍 RAW 的 **MaxEdge=512 预览**样本、掩码、分块、尺寸和原生探测信息与原版影像库一致，比较实际数组；两版分别检查取消。重建版在 16KB 环境执行相同四种 RAW 预览和取消，输出摘要与 4KB 对比环境一致。
- 原生宿主 APK 已在独立 16KB 模拟器安装并冷启动，实际显示首次使用页面，进程存活。首屏截图：`artifacts/test-results/android-16kb-first-screen.png`。设备脚本复跑结果：`artifacts/test-results/android-runtime/865be51ac52e4e89914979815bacdf53/summary.json`。综合记录：`artifacts/test-results/android-16kb-validation.json`。

## 旧版独立宿主的状态栏和安全区回归

API 35 强制边到边布局时，Avalonia 11.3.23 的 Insets 管理器跳过了窗口 decor 配置；原首屏因此出现时钟和状态图标下沿被遮挡。宿主现在使用已有 AndroidX Activity 的 `EdgeToEdge.Enable` 补齐窗口配置，不另外注册 Insets 监听器。依据为 [固定版本实现](https://github.com/AvaloniaUI/Avalonia/blob/11.3.23/src/Android/Avalonia.Android/Platform/AndroidInsetsManager.cs)。

共享移动 UI 原先把顶部/底部 Insets 截断至 59/34dp，Android 三按钮导航实际为 48dp，首屏“暂不同意”按钮因此进入系统导航区 37 个物理像素。现在各边仅清理负数及非有限值，完整保留系统报告值，供首屏、导航、工作台、裁切和弹层共同使用。底栏仍为原来的 74px、4px 顶部内距和 70px 按钮，1px 分隔线改在栏内绘制，避免额外占用布局高度；像素检查验证线条可见。

15 项新增回归检查覆盖无效值、72px 顶部/48或66px 底部、手机/宽屏导航、弹层、裁切、首屏及分隔线；修改前 7 项布局检查失败。完整门禁保留原有断言。真实 API 35 / 16KB 模拟器通过三按钮与手势导航的横竖屏四种组合，旋转期间同一应用进程持续存活，未选择隐私同意。只读分析器读取实际系统栏和可访问性边界：按钮不进入系统导航区，标题/图标居中误差最多 1 个物理像素。截图及逐项记录在 `artifacts/test-results/mobile-insets-matrix/summary.json`；最终 APK 检查为 `artifacts/test-results/mobile-insets-apk.json`。

可用保存的设备快照重复分析（文件分别来自 `uiautomator dump` 和 `dumpsys window displays`）：

```powershell
python native/tests/verify-mobile-insets.py `
  --ui artifacts/test-results/mobile-insets-matrix/threebutton-portrait.xml `
  --display artifacts/test-results/mobile-insets-matrix/threebutton-portrait-display.txt `
  --report artifacts/test-results/mobile-insets-recheck.json
```

## 仍需验收

ARM64 真机上的 SD 卡或 USB 拔插、SAF 提供方授权与撤回、系统分享、进程被系统回收后的恢复，以及账户与支付仍需实测。

## 应用内更新

Android 10–17 的 ARM64 发布包使用独立的 `WatermarkAndroidArm64` 更新渠道。
正式流水线先发布 GitHub Release 并验证 APK 摘要，再写入并回读该渠道的版本和下载地址。
旧 `WatermarkAndroid` 渠道不变。已经安装且仍使用旧渠道的客户端需从官网下载并覆盖安装一次包含新渠道的版本，之后才能收到新渠道的更新。不要先卸载旧版。
