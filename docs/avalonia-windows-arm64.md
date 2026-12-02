# Windows ARM64 迁移验证

2026-11-23 的 ARM64 原生库已从当前源代码重新构建，包含 Windows UTF-8/UTF-16、Unicode 和长路径处理修复，继续使用 ABI 4 及锁定的 LibRaw 0.22.1、LibTIFF 4.7.2、OpenColorIO 2.5.2。没有复制渲染算法或引入第二条影像管道。

## 当前证据

| 检查 | 结果 |
| --- | --- |
| 原生 DLL 机器类型 | ARM64 / AA64 |
| 原生公开 ABI | 27 项，与当前 x64 DLL 完全一致 |
| 原生 DLL 导入 | 仅 `KERNEL32.dll`、`WS2_32.dll` |
| ARM64 C++ 测试 | 五个程序均编译、链接成功；未执行 |
| x64 默认构建回归 | 五项 CTest 通过，DLL SHA-256 不变 |
| ARM64 Avalonia 发布 | apphost、ANGLE、Skia、HarfBuzz、影像 DLL 五个原生文件均为 ARM64 |
| 完整托管门禁 | 2095 项通过、零跳过，原模板断言及 .NET 8/10 用例一致性保留 |
| 桌面打包策略 | 47 项检查通过 |

ARM64 影像 DLL 的 SHA-256 为 `47eb6a84300dfc2d75c9542976b77a7babd4a8ee8bd5ad704dca29ad2568dff2`，已更新 `native/artifacts/manifest.json`。发布中的 DLL 与该产物逐字节一致。其他架构的二进制没有替换。

完整门禁：`artifacts/test-results/avalonia-ci/c02d125737874ee1955c7b9102264758/summary.json`。本轮汇总：`artifacts/test-results/windows-arm64-validation.json`。原生构建、导出与依赖、发布内 PE 检查分别保存在 `windows-arm64-build-linked.log`、`windows-arm64-native-inspection.json`、`windows-arm64-published-native-files.json`；x64 回归和打包记录为 `windows-arm64-x64-regression-build.log`、`windows-arm64-packaging-checks.log`。

## 重建

常规环境需安装微软 C++ ARM64 工具，再进入对应开发者环境。工具的安装组件与环境要求见 [Microsoft C++ 命令行工具说明](https://learn.microsoft.com/en-us/cpp/build/building-on-the-command-line?view=msvc-170)。在 x64 主机上可以交叉构建，并明确保留运行验证：

```powershell
& '<Visual Studio>/Common7/Tools/Launch-VsDevShell.ps1' -Arch arm64 -HostArch amd64 -SkipAutomaticLocation
./native/scripts/build-native-windows.ps1 -Arch arm64 -SkipTestExecution
dotnet publish Watermark.Avalonia/Watermark.Avalonia.csproj -c Release -r win-arm64 --self-contained false
```

本机安装未包含 ARM64 编译器，验证时使用安装目录清单中的微软官方 VSIX 下载地址和 SHA-256，将匹配的编译器、英文资源与 ARM64 CRT 包解压到忽略的 `artifacts/toolchains`，没有改动 Visual Studio 安装。实际编译器为 MSVC 19.51.36256，使用现有 SDK 10.0.26100.0 的 ARM64 库和当前头文件。包清单与哈希校验记录在 `artifacts/toolchains/msvc-arm64-14.51/packages.json`，不将编译器或微软运行库实现提交到仓库。

隔离环境通过显式 CMake toolchain 文件声明 Windows/ARM64、目标 `cl.exe`、`link.exe` 和 `lib.exe`，并配置正确的 `INCLUDE`、`LIB`、SDK 工具及 Ninja。调用：

```powershell
./native/scripts/build-native-windows.ps1 -Arch arm64 -CMakeToolchainFile '<configured-toolchain.cmake>' -SkipTestExecution
```

该方式使用独立的 `windows-arm64-cross` 构建/暂存目录，继续复用原依赖构建入口。编译和链接探测必须正常执行；不要将 `CMAKE_TRY_COMPILE_TARGET_TYPE` 设为 `STATIC_LIBRARY` 来绕过链接检查，否则 `check_library_exists` 可能将不存在的库误判为可用。切换此配置后需对独立目录执行 `-Clean`。

`-SkipTestExecution` 只阻止运行，仍编译测试；`-SkipTests` 继续表示不构建测试。兼容的双架构入口现在对 x64→ARM64 使用前者。两个生成器路径均在覆盖产物前检查 PE 机器类型，清理只允许位于仓库 `native/build` 或 `native/stage` 的目标目录。应用普通构建及运行不下载编译器，也不重建原生依赖。

## 验证边界

当前主机为 x64，未运行 ARM64 应用、C++ 测试或 RAW/GPU 实机检查，交叉编译不能替代这些结果。ARM64 上的真实像素、驱动、文件提供方与长期内存行为仍未验证。移到 ARM64 Windows 后应执行五个原生测试、完整托管门禁、GPU 检查与四相机 RAW 验收，再判断设备运行是否通过。按用户本次要求不安排 Mac 验证。
