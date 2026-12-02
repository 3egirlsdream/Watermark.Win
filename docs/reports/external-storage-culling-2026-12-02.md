# 外置存储选片验收记录

2026-12-02，在 `codex/avalonia-next` 工作区以 .NET SDK 10.0.201 编译。桌面交互通过 Avalonia Headless 窗口执行，文件系统使用真实目录。另以实际 USB 硬盘替换模拟卷，执行同一条窗口选片、重启、保存和解除流程。

## 数据与交互

- 普通图库沿用原有文件和文件夹配置。外置图库在 `galleries.json` 中保存可选的 `External` 字段，包含卷 ID、卷名、最近挂载根目录、盘内图库目录，以及记录相对文件名、长度和时间的清单。
- `browser.json` 按图库 ID 保存相对勾选路径。外置照片的 `Notes` 使用卷 ID 和盘内相对路径组成的键，同一张照片在重叠图库中共享标记。浏览、收藏、标签和详情面板把当前挂载路径映射到该键。首次扫描会接续已有绝对路径标记，解除最后一个外置图库时仍被本地图库引用的标记会回到本地路径。
- 每三秒在后台读取挂载状态。卷上线后自动重连，离线时复用已保存的清单构造网格行。卡片、详情和元数据补全都拦截离线原图访问。手动定位验证卷 ID，也支持在同一卷上重新指定迁移后的图库目录。
- 在线扫描从指定目录递归读取。网格沿用 `DesktopMediaStrip`、`galleryThumbnails` 和 `photoMetadata`，对比和水印编辑沿用工作台原有入口。每个文件独立选片，RAW 与同名 JPEG 各占一行。
- 保存按选定范围和目录组织方式生成目标路径，检查目标卷和路径中的链接。每个原件以只读方式打开，在目标目录独占创建临时文件，写入并持久化后再移动到最终名称。智能去重命中的既有文件也计入新图库，普通跳过只计入摘要。
- 同步建库使用本次保存操作返回的确切本地路径，并复制完整照片标记。保存后保留外置图库，主动解除时走现有资源释放入口。

## 新增文件

| 路径 | 职责 |
|---|---|
| `Watermark.Avalonia/Galleries/ExternalStorage.cs` | 可注入的卷服务、外置图库模型、相对路径和卷身份映射 |
| `Watermark.Avalonia/Galleries/WindowsExternalStorage.cs` | Win32 卷 GUID、卷标、序列号及 USB、SD、MMC 总线检测 |
| `Watermark.Avalonia/Galleries/MacExternalStorage.cs` | 挂载卷属性和 IOKit 物理设备检测 |
| `Watermark.Avalonia/Galleries/ExternalPhotoSave.cs` | 范围、目录组织、冲突处理、原子复制和进度结果 |
| `Watermark.Avalonia/Galleries/ExternalSaveDialog.cs` | 保存设置、数量和大小预估、目标校验、进度和取消 |
| `Watermark.Avalonia/PhotoWorkspaceWindow.ExternalStorage.cs` | 设备提示、重连、离线清单、快捷键和勾选状态 |
| `Watermark.Avalonia/PhotoWorkspaceWindow.ExternalSave.cs` | 保存命令、建立本地图库、复制标记和完成摘要 |
| `Watermark.Avalonia.Tests/ExternalPhotoSaveTests.cs` | 范围、冲突矩阵、原子复制、目标保护及总线描述符 |
| `Watermark.Avalonia.Tests/ExternalGalleryWindowTests.cs` | 窗口交互、重启、设备变化、共享标记、原盘测试和清理 |
| `docs/reports/external-storage-culling-2026-12-02.md` | 本次验收记录 |

## 修改文件

以下路径以 `Watermark.Avalonia/` 为起点，图标文件另列。表中只列此次实现涉及的文件。

| 功能 | 文件 |
|---|---|
| 图库配置、状态、扫描 | `Galleries/PhotoGalleryCatalog.cs`、`Galleries/PhotoBrowserState.cs`、`Galleries/GalleryFileLoader.cs` |
| 总览、创建、页签、管理和解除 | `Galleries/GalleryNameDialog.cs`、`Galleries/GalleryTabStrip.axaml.cs`、`PhotoWorkspaceWindow.Galleries.cs`、`PhotoWorkspaceWindow.GalleryLayout.cs`、`PhotoWorkspaceWindow.GalleryManager.cs` |
| 网格、角标、离线图标、操作可用性 | `Controls/DesktopAssetFileList.cs`、`Controls/DesktopMediaStrip.cs` |
| 文件菜单、顶部菜单、详情、组织和对比 | `PhotoWorkspaceWindow.FileMenus.cs`、`PhotoWorkspaceWindow.Menus.cs`、`PhotoWorkspaceWindow.PhotoBrowser.cs`、`PhotoWorkspaceWindow.Organization.cs`、`PhotoWorkspaceWindow.Preview.cs` |
| 窗口生命周期、依赖注入与快捷键 | `PhotoWorkspaceWindow.cs`、`PhotoWorkspaceWindow.Startup.cs` |
| 可关闭提示与保存取消 | `Controls/NativeToast.cs`、`DesktopModalDialog.cs` |
| Phosphor Regular / Light 硬盘图标 | 仓库根目录下的 `scripts/phosphor-icons.txt`、`Watermark.NativeUI/Icons/WmPhosphorIconPaths.g.cs` |

## 编译与自动化

| 测试集 | 通过 | 失败 | 跳过 |
|---|---:|---:|---:|
| ExternalPhotoSaveTests | 22 | 0 | 0 |
| ExternalGalleryWindowTests，模拟卷 | 4 | 0 | 0 |
| DesktopPhotoGalleryTests | 15 | 0 | 0 |
| DesktopPhotoOrganizationTests | 3 | 0 | 0 |
| DesktopPhotoBrowserTests | 5 | 0 | 0 |
| DesktopMediaStripOverflowTests | 4 | 0 | 0 |
| DesktopPhotoGridZoomTests | 9 | 0 | 0 |
| NativeSelect，选择、重开、Esc、失效选项与指针键盘交互 | 4 | 0 | 0 |
| **合计** | **66** | **0** | **0** |
| 同一窗口流程另行使用真实 USB 卷 | 1 | 0 | 0 |

保存服务覆盖 3 种目录组织与 4 种冲突策略的全部 12 种组合，每种均验证初次保存、重复保存和同名不同大小的文件。取消与断盘测试在目标临时文件已有部分内容时触发，检查原目标、源文件及临时文件清理。换挂载点测试用另一卷占据旧路径，再将原卷接到新路径，并检查断盘重启时的缩略图解码计数。

在仓库根目录可使用以下命令复测。常规命令在本机沙箱中遇到 `SocketException (13): Permission denied`，发生在 VSTest 绑定回环监听端口时，测试宿主尚未启动。上表计数来自进程内 xUnit 2.9.3 测试发现与执行，使用同一构建的测试程序集和原有 Avalonia 测试入口。

```sh
dotnet build Watermark.Avalonia.Tests --no-restore -m:1 -p:UsedAvaloniaProducts= -p:UseSharedCompilation=false
wm_filter='FullyQualifiedName~ExternalPhotoSaveTests|FullyQualifiedName~ExternalGalleryWindowTests|FullyQualifiedName~DesktopPhotoGalleryTests|FullyQualifiedName~DesktopPhotoOrganizationTests|FullyQualifiedName~DesktopPhotoBrowserTests|FullyQualifiedName~DesktopMediaStripOverflowTests|FullyQualifiedName~DesktopPhotoGridZoomTests|FullyQualifiedName~NativeSelectTests.RealPointerAndKeyboard|FullyQualifiedName~NativeSelectTests.Selection_Closes|FullyQualifiedName~NativeSelectTests.ReplacedItems_'
dotnet test Watermark.Avalonia.Tests --no-build --no-restore --filter "$wm_filter"
WM_TEST_FKF_EXFAT=1 dotnet test Watermark.Avalonia.Tests --no-build --no-restore --filter 'FullyQualifiedName~SelectSaveReopenAndReleaseThroughDesktopWindow'
```

本次进程内运行的命令如下。`$wm_run` 是该轮单独创建的临时目录，内含 xUnit 运行器。运行器与临时编译产物在验收后清理。

```sh
out="$PWD/Watermark.Avalonia.Tests/bin/Debug/net10.0"
wm_xunit() {
  dotnet exec --runtimeconfig "$out/Watermark.Avalonia.Tests.runtimeconfig.json" \
    --depsfile "$out/Watermark.Avalonia.Tests.deps.json" \
    "$wm_run/bin/Debug/net10.0/Runner.dll" "$out/Watermark.Avalonia.Tests.dll" "$@"
}
wm_xunit ExternalPhotoSaveTests ExternalGalleryWindowTests DesktopPhotoGalleryTests \
  DesktopPhotoOrganizationTests DesktopPhotoBrowserTests DesktopMediaStripOverflowTests \
  DesktopPhotoGridZoomTests NativeSelectTests.RealPointerAndKeyboard \
  NativeSelectTests.Selection_Closes NativeSelectTests.ReplacedItems_
WM_TEST_FKF_EXFAT=1 wm_xunit SelectSaveReopenAndReleaseThroughDesktopWindow
```

桌面测试项目编译通过。Windows x64 交叉编译通过，输出已识别为 x86-64 PE32+ GUI 可执行文件。本机未完成 Windows 上的真实 USB 和 SD 设备调用。

```sh
dotnet build Watermark.Avalonia -r win-x64 --artifacts-path "$wm_run/win" -m:1 -p:UsedAvaloniaProducts= -p:UseSharedCompilation=false -p:NuGetAudit=false --source /Users/jiangxinji/.nuget/packages
```

扩展运行包含全部 20 项 `NativeSelectTests`，共 82 项，66 通过、16 失败、0 跳过。将本次外置图库代码移出对照范围，在独立的原工作区源码快照中单跑这 20 项，得到完全相同的 16 个失败用例。包括 13 个旧浏览器几何基准、1 个水平滚动条宽度断言和 2 个深色背景断言。两次运行的选择、重开和 Esc 交互均通过。

## 真实 USB 测试

检测器返回了以下两个卷。读取卷信息无需枚举个人分区的文件。

| 挂载点 | 卷 UUID | 访问范围 |
|---|---|---|
| `/Volumes/FKF_EXFAT` | `1DB99297-C4C4-37FA-8B31-556931556CBD` | 卷检测及专用临时子目录 |
| `/Volumes/External` | `9C73DD57-D262-459D-98B5-8A04D4219590` | 只读卷检测 |

系统根盘、Recovery 和已挂载的 Octopus DMG 均未进入卷列表。窗口通过总览的盘内目录入口读取以下文件，首次选片后关闭窗口，再用同一工作目录重新创建窗口，核对勾选、已选、收藏、五星、标签、标题和描述。

| 测试原件 | 保存结果 | 测试前后 SHA-256 |
|---|---|---|
| `DCIM/100TEST/camera.jpg` | 平铺、EXIF 日期目录 `2026-11-29`、原结构 | `672798FE5646FDC763CA438EBC0DEBDF8B29190464588EAB2B36D8A88327C15A` |
| `DCIM/101TEST/scene.png` | 平铺、修改日期目录 `2024-07-09`、原结构 | `C55B972C9B3981ED385992357F991866E552FEBE2E1E54429EF49D30CF244F5F` |
| `DCIM/101TEST/leave.png` | 未勾选，保留在原盘 | `C55B972C9B3981ED385992357F991866E552FEBE2E1E54429EF49D30CF244F5F` |

第四次保存对平铺目录执行智能去重。窗口摘要为成功 0、跳过 2、失败 0，自动切入的新图库恰好包含两个已存在的本地目标文件。预先放在目标目录中的无关文件未入库。解除外置图库后，本地图库及其标记仍可用。

最后一轮的盘内目录为 `/Volumes/FKF_EXFAT/_wm_external_cull_test_d24b82a36d794737a49de390fb7d3a7a`，本地测试目录名为 `wm-external-window-euvClj`。测试在清理后检查两处目录均已不存在。外置分区根目录与测试前清单一致，仅有原先的 `.Spotlight-V100` 和 `.fseventsd`。
