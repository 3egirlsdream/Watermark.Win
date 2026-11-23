# Avalonia iOS 宿主与验收

`Watermark.Avalonia.iOS` 使用 .NET 10、Avalonia.iOS 11.3.23 和同一套 `Watermark.MobileUI`，不引用 MAUI 运行时。最低 iOS 14.2，保留原包名、应用版本、iPhone/iPad 和横竖屏配置；既有文档目录、账户文件和设备标识回退键不变。桌面 Mac 仍使用独立 Avalonia 桌面入口。

## 平台能力

- 创作入口沿用原 iOS 的 Files 多选流程，支持本地、云端照片及 RAW；素材替换使用系统 Photos 多选，优先保留当前原始表示和 RAW 类型。
- 文件提供方访问经安全作用域与 `NSFileCoordinator` 协调。`NSItemProvider` 的临时文件在其回调返回前保存为私有租约；原文件不属于租约。提供方回调中的托管异常只完成请求，不穿出 Objective-C 边界。每张图仍只进入原工作区导入、解码与渲染入口。
- JPEG/PNG 默认通过添加照片权限写入相册，直接提交共享管道已经编码的文件；TIFF 和“选择位置”通过系统文件导出。诊断报告也直接导出已有文件，不先创建空白目标。相册事务开始后等待真实完成，避免文件已保存却误报取消。
- 系统窗口串行呈现；取消只关闭本次窗口，排队请求不提前启动。关闭应用等待实际提供方回调、模态关闭和临时文件清理。后台保存提交最后输入的模板名称、结束数值编辑并持久化最新稳定草稿，不强制重新渲染。Android `OnStop` 也复用相同入口。
- 更新进入原 App Store 地址，独立于 Mac App Store 平台身份，不能调用 Android 更新或安装入口。支付保持原 iOS 的“不支持支付宝启动”结果，没有沿用旧代码中的演示 Apple Pay 商户配置，也没有模拟支付成功。
- 原生影像 XCFramework 强制链接 ABI 4 的真机 arm64 与模拟器 arm64/x64 切片；许可证随包携带。应用图标从原 `appicon.svg` 通过既有 Resizetizer 9.0.12 的 SVG/Skia 渲染器生成 1024px RGB PNG，不带 Alpha 通道。主题使用编译后的 XAML；保留解释器以支持现有动态元数据路径。

## 原生影像回调

RAW 母版与预览、星点对齐、变形、叠栈、TIFF16 和 OCIO 共用 `WMNativeCallbackScope`。传给 C ABI 的只有 `UserData`、静态 `UnmanagedCallersOnly` Cdecl 函数指针和空的进度指针；每次操作以独立 `GCHandle` 保留取消令牌及托管输出目标，直到同步原生调用及全部回调返回才释放。取消返回原状态码，托管异常不穿过原生栈。已有解码、缩放、重放、编码和缓存入口不变。

选择静态入口依据 [Microsoft 回调限制](https://learn.microsoft.com/en-us/dotnet/api/objcruntime.monopinvokecallbackattribute?view=net-ios-26.5-10.0)、[UnmanagedCallersOnly 约束](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.unmanagedcallersonlyattribute?view=net-10.0) 和 [macios 注册器的解释器/JIT 设计](https://github.com/dotnet/macios/blob/main/docs/managed-static-registrar.md)。9 项新增检查覆盖 ABI 布局、独立取消、GC 后状态保留、16 位样本与掩码传递、异常隔离、释放后的调用保护，以及真实原生变形的取消和逐像素结果；.NET 8/10 分别执行，完整门禁现为 2033 项，零跳过。该 Windows 验证仍不能代替下述 iOS AOT/解释器实机验收。

Windows x64 实拍验收重跑 DNG、NEF、CR3、ORF，各只打开/解码原片一次，三种格式共享操作重放产物，重复导出不再解码、缩放、重放或编码；取消无残留且会话可恢复。12 个 JPEG/PNG16/TIFF16 文件与此前通过结果逐个比较 SHA-256，全部字节相同。报告分别为 `artifacts/test-results/native-callback-raw-checks.json` 和 `native-callback-raw-parity.json`；完整五组测试为 `artifacts/test-results/avalonia-ci/dee9982a7868422c9b8bdc614fda7cc9/summary.json`。这些实拍结论仅适用于当前 Windows x64 影像库。

## Windows 上的检查

```powershell
./scripts/test-avalonia.ps1
./scripts/test-avalonia-ios.ps1 -ManagedOnly
```

第二条命令使用真实 iOS 工作负载、UIKit/Photos 引用和生产源文件编译三个 RID，并验证原生库哈希、ABI 与依赖。Windows 未连接 Mac 时 SDK 会明确报告禁用链接：结果中的 `nativeLinked`、`runtimeExecuted` 为 `false`，不能视为可安装包或实机验证。

本次本机使用 SDK 10.0.400 / iOS 26.5.10301。共享安全区改造后的三组托管检查结果在 `artifacts/test-results/ios-host/c931a20ff0c946ff8c367a25a574d553/summary.json`；此前回调回归汇总为 `artifacts/test-results/native-callback-validation.json`。安全区保留系统实际有限非负值，不再截断至特定 iPhone 的 59/34px；这项改动已通过共享原生 UI 回归，尚未在 iOS 设备运行。共享和原生回归包含提供方生命周期、取消、文件所有权、后台输入与 App Store 更新检查，原模板和渲染断言未修改。

## Mac 链接与首屏检查

```powershell
./scripts/test-avalonia-ios.ps1 -LaunchSimulator
```

CI 文件为 `.github/workflows/avalonia-ios.yml`，固定 SDK/workload set 10.0.401、Xcode 26.6 与 macOS 26 runner。它复用已有私有子模块密钥配置。脚本完整构建三个 RID 的无发行签名 `.app`，检查架构、实际链接的 RAW/OCIO/TIFF 原生符号、包标识与六份许可证；另建一个隔离模拟器，安装并启动 arm64 包，检查进程存活并保存首屏截图，然后仅删除自己创建的模拟器。不选择隐私同意、不登录、不触发相册权限、支付或上传。

固定组合依据 [.NET iOS 发布说明](https://github.com/dotnet/macios/releases/tag/dotnet-10.0.1xx-xcode26.5-10318) 和 [官方 macOS 26 runner 镜像清单](https://github.com/actions/runner-images/blob/main/images/macos/macos-26-Readme.md)。框架代理与文件选择行为依据 [Avalonia 11.3.23 应用代理](https://github.com/AvaloniaUI/Avalonia/blob/11.3.23/src/iOS/Avalonia.iOS/AvaloniaAppDelegate.cs) 和 [同版本系统存储实现](https://github.com/AvaloniaUI/Avalonia/blob/11.3.23/src/iOS/Avalonia.iOS/Storage/IOSStorageProvider.cs)。

## 未完成验收

当前本机未连接 Mac；新增 CI 尚未推送或执行。完整链接、注册器、AOT/解释器、原生 RAW 回调与真实像素结果尚未在 iOS 运行。仍需执行上述 Mac 检查并查看首屏，随后在真机验证 Photos/Files/iCloud 的多选、原始 RAW、取消与后台恢复，16 位照片和文件导出的字节/ICC/EXIF，系统权限拒绝与重试，以及长期内存和安全区。CI 首屏存活检查不能替代这些交互与渲染验收。发布签名和商店发行配置也未在本阶段验证。
