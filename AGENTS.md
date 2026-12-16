# Commit 风格

- 标题简短概括修改；正文按 `1. `、`2. `、`3. ` 连续编号，用中文更新日志风格描述实际变化。
- 编号正文紧接标题后的空行，条目之间不空行，结束后再空一行；验证等补充说明放在其后，无补充时可直接结束提交。

```text
feat: 优化文件夹恢复

1. 新增页签恢复设置。
2. 修复恢复后选中位置错误。

验证：相关测试通过。
```
## 当前工作范围

- 保持旧模板的编辑兼容。图标统一使用 Phosphor Icons 的 Regular/Light 线宽。

## 项目说明

- `Watermark.Avalonia.slnx` 是桌面解决方案。`Watermark.Avalonia` 提供桌面宿主，Android 和 iOS 共用 `Watermark.Avalonia.Mobile` 多目标宿主和移动解决方案。
- `Watermark.NativeUI` 和 `Watermark.MobileUI` 分别提供原生共享控件与移动界面。
- `Watermark.Editor`、`Watermark.Workspace` 和 `Watermark.Shared` 提供模板编辑、工作台、共享模型和影像能力。
- `README.md` 汇总项目结构、构建与验收入口。

## Android 打包与设备安装

- Android 宿主使用 `Watermark.Avalonia.Mobile/Watermark.Avalonia.Mobile.csproj`，目标框架为 `net10.0-android`；Release 默认生成 ARM64 APK。打包依赖 .NET 10 SDK 的 `android` workload、Android SDK 平台 36、Build-Tools 36.0.0，以及仓库中已提交的 Android 原生影像库。
- 本机 .NET 10 SDK 位于 `~/.dotnet`，Android workload 的 manifest、packs 和安装记录分别位于 `~/.dotnet/sdk-manifests/10.0.100/microsoft.net.sdk.android`、`~/.dotnet/packs` 和 `~/.dotnet/metadata/workloads`。本机另有 `/usr/local/share/dotnet` 系统 SDK；它与用户级 SDK 的 workload 安装相互独立，仓库构建应显式使用 `DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"`，并通过 `dotnet workload list` 检查当前所用 SDK。安装 workload 使用 `dotnet workload install android`。
- 本机 Android SDK 默认位置为 `~/Library/Android/sdk`（含 `platform-tools/adb`、`platforms/android-36`、`build-tools/36.0.0`、`ndk/26.1.10909125`）。环境变量 `ANDROID_HOME` 或 `ANDROID_SDK_ROOT` 可指定其他 SDK 根目录。
- 在已授权的 USB 设备上安装调试版：`DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH" dotnet build Watermark.Avalonia.Mobile/Watermark.Avalonia.Mobile.csproj -f net10.0-android -p:WatermarkMobilePlatform=android -c Debug -p:AndroidSdkDirectory="$HOME/Library/Android/sdk" -t:Install`。安装前可用 `"$HOME/Library/Android/sdk/platform-tools/adb" devices -l` 确认设备连接。
- 生成 Release ARM64 APK：`DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH" dotnet publish Watermark.Avalonia.Mobile/Watermark.Avalonia.Mobile.csproj -f net10.0-android -p:WatermarkMobilePlatform=android -c Release -r android-arm64 -p:AndroidSdkDirectory="$HOME/Library/Android/sdk" -o artifacts/android-local`。本地调试发布使用开发签名；正式签名和 16KB APK 校验使用 `python3 scripts/release/build-android.py`，需要有效的正式签名凭据。完整要求见 `docs/avalonia-android.md`。

## 交互规范

- 下拉选择复用 `NativeSelect`。选择后关闭，可再次打开，并支持 Esc。
- 一次性信息提示复用底部居中的 `NativeToast` 样式。确认、字段校验、空状态、持续进度和业务状态留在对应交互中。
- 数值控件复用现有原生控件，并沿用桌面与触摸端的交互。连续预览合并为一次可撤销的提交。

## 渲染管道性能约束

- 修改预览、应用或导出前，必须先追踪并复用现有渲染入口，禁止在页面组件中新增平行渲染管道。
- 同一图片、同一操作版本、同一目标尺寸只允许一次解码、一次必要缩放、一次操作重放和一次最终编码；UI 刷新、提交和导出必须通过共享产物、指纹或缓存衔接。

## 移动端 120Hz 流畅度与防抖动规范

排查与新建移动端页面、弹窗（`MobileOverlayHost`）、抽屉及自定义滚动控件时，必须规避以下已验证的掉帧与抖动根因：

- **禁止裸用纵向 `ScrollViewer`**：Avalonia 默认触摸惯性在 Android `Looper.QueueIdle` 下易掉帧粘滞且不会通知磨砂玻璃暂停采样；所有移动端纵向 `ScrollViewer` 必须接入 `MobileScrollPhysics.Attach(...)`（或 `MobileGalleryUi.Scroll(...)` / `MobileStudioPage.Vertical(...)`）。`MobileScrollPhysics` 必须屏蔽来自嵌套子 `ScrollViewer` 的冒泡滚动事件，并在移动端关闭 `BringIntoViewOnFocusChange`，避免焦点切换或弹窗自动聚焦把列表跳回顶部；松手速度方向以最后 45ms 为主，避免折返滑动反向弹跳。
- **底部弹层 / 抽屉下拉关闭手势与内部滚动仲裁**：`MobileOverlayHost.WireSheetDrag`、`MobileGalleryShell.WireDrawerGesture` 和 `MobileGallerySwitcherDrawer.WireDragGesture` 在 `PointerPressed` 时若子 `ScrollViewer` 已滚动（`Offset.Y > 0.5`）或按在 `TextBox`/`Slider`/`Thumb` 上，不得接管手势；`PointerMoved` 一旦检测到向上滚动（主轴反向超过 6dp）必须立即放弃接管，防止滑到底再回滑时中途抢占导致整个弹层上下来回跳动；触发拖动时扣除触发阈值从 0 平滑偏移，未达关闭阈值回弹必须通过 `RequestAnimationFrame` 缓动复原而非瞬间复位；弹层打开时 `FocusContent` 跳过 `TextBox`。
- **禁止在 120Hz 滚动路径中每帧重建矢量路径或重算大阴影**：自定义 `Render` 控件（如 `MobileExifDetailsSheet.Histogram`、`MobileRgbHistogramView`、`MobileSystemAlbumView`）禁止在 `Render` 中每帧构造大量 `StreamGeometry`/`CubicBezierTo` 或调用无缓存 `FrostedGlassBackdrop.Draw(..., liveBlur: true)`；应按 `(数据引用, 物理像素尺寸, GRContext)` 离屏烘焙为 `SKImage` 并在滚动帧单次 `DrawImage` 贴图，同时在 `OnDetachedFromVisualTree` 释放。列表虚拟画布（`MobileTemplateFastList`）和带半透明遮罩的底部弹层外框禁止叠加多层大半径 `BoxShadow` 高斯模糊。
- **限制 `FrostedGlassBackdrop.LiveBlur` 的使用范围并防停滚卡顿**：仅在真正悬浮于滚动照片或图库内容之上的浮层（底栏、滚动后的标题胶囊）启用 `liveBlur: true`；位于纯色背景或弹窗顶栏上的关闭/返回按钮及大面积底部工具面板背景一律使用 `liveBlur: false` 静态磨砂缓存，避免无意义的 `surface.Snapshot()` GPU 同步回读。滚动结束时 `FrostedGlassBackdrop.EndScrollActivity()` 须延迟约 65ms 再以低优先级刷新脏模糊，防止减速最后一帧出现 16–33ms 掉帧。
- **页面推入与弹层展开动画期间禁止同步重建视觉树**：推入页实现 `IMobileTransitionAware`，异步数据或大图解码可在后台立即启动，但 UI 树重建、显隐切换或高度变化必须延后到 `OnPageTransitionSettled()`（或 `MobileMotion.SheetEnter` 结束后）提交（`MobileSettingsPage`、`MobileTemplatesPage`、`MobileExifDetailsSheet`、`MobilePhotoViewerPage`）；滚动分页加载（如模板市场 `LoadMoreAsync`）在首屏已就绪时不得在触发瞬间调用全量 `RefreshChrome()`/`BuildCards()`。
- **实机验证基线**：移动端性能与滑动手势改动须在物理 Android 设备上通过 `scripts/qa/android_mobile_qa.py`（包名 `com.top.thankful.watermark.andorid.physicalqa`）采集 SurfaceFlinger 120Hz 帧间隔与真机截图复验。
