# 当前目标：Windows 桌面 Avalonia + .NET 10 重构

本阶段集中完成 Windows 桌面版的功能、界面和运行验收，Windows 验收仅运行 .NET 10。移动端开发与验收暂停，Mac 验收暂停。

以最新上游代码为基线，使用 Avalonia + .NET 10 完整重构 Windows 桌面版本。现有功能全部实现，包括模板设计、拖拽与配置、图片/EXIF、预览和批量导出、素材分配、模板管理及其余桌面入口。保持模板编辑兼容与原模板测试断言，界面严格对照当前版本，尤其核对 Phosphor Regular/Light 图标、按钮和文本框的水平/垂直居中。

- 暂停移动端专用开发、Android/iOS 构建、设备与模拟器验收；已完成的改动保留，不继续扩展移动端需求。
- 本分支只验证 .NET 10。旧宿主与原测试定义保留在 `master` 的拆分基线 `34ac743`。
- Windows 验收包括原生桌面和共享控件、工作台模板回归与共享业务的 .NET 10 测试。原生移动页面专用测试另行执行。
- 不验证 Mac，沿用用户此前豁免。
- 复用现有渲染入口、资源所有权和缓存；交互不重复解码、渲染或编码。
- 新版本的拆分提交位于 `codex/avalonia-next`。

Windows 本地和 CI 使用同一组 .NET 10 验收命令。

```powershell
dotnet restore Watermark.Avalonia.slnx -p:TargetFramework=net10.0
./scripts/test-avalonia-windows.ps1 -Configuration Release -NoRestore
```

该入口使用 `net10.0`，核对三个测试程序集、零失败、零跳过和原生 Skia 后端。Windows CI 上传 TRX、摘要及 x64、ARM64 自包含包。

拆分后的 Windows Release 门禁通过 2432 项，零失败、零跳过。逐项比对 TRX，1805 项原生桌面测试和 197 项共享测试完整保留，另有 430 项原工作台测试迁入 `Watermark.Workspace.Tests`。x64 和 ARM64 自包含包通过校验，x64 实测启动、创建会话和退出。完整结果位于 `artifacts/test-results/avalonia-next-final/408cf0139ffd4a34ae9ccf7cb717f143/summary.json`，发布校验记录位于 `artifacts/test-results/avalonia-next-packages/`。

以下记录来自拆分前的 Windows 验收。其中使用旧版界面的对照工具可从基线 `34ac743` 查阅。

Windows CI 在上传前逐包调用 `scripts/Test-AvaloniaWindowsPackage.ps1`，检查 Avalonia 入口、内置 .NET 10、PE 架构及原生影像 DLL 哈希。Windows 本机从含空格和中文的目录发布，两种架构均通过产物校验。x64 通过发布包中的可执行文件创建隔离工作台会话，显示并关闭实际的启动更新提示后正常退出。六种错误产物均被拒绝。记录位于 `artifacts/test-results/windows-release-entry/`，发布及启动命令见 [Windows 构建](../README.md#windows)。

拆分前的 Windows .NET 10 Release 门禁通过 2579 项（原生 1805、Razor 577、共享 197），零失败、零跳过。逐项对照 TRX，上一轮 2577 项全部保留，新增两项混合模板拖放回归。两种 Windows 自包含发布包通过校验，x64 启动和关闭已实测。门禁、两种发布包与 x64 实窗使用的 Windows 宿主、原生控件、工作台、编辑器、共享和 Skia 程序集托管方法与资源一致。ARM64 设备运行仍待验收。门禁结果位于 `artifacts/test-results/windows-template-drop-results/final-release-gate/7cea15acda604563bae36865474c4f49/summary.json`，用例及发布核对位于 `artifacts/test-results/windows-template-drop-results/case-names.json` 和 `artifacts/test-results/windows-template-drop-results/publish-validation.json`。

通过 GitHub 确认远端 `master` 仍指向 `5dfc0a2740d69c27084c96c677686d348b4c6cf1`，该提交已包含于当前重构历史。Git 直连获取仍在 TLS 握手时失败。

画布拖拽漏收松手事件时，首次没有按键的移动沿用原版位置并结束手势。Windows 200% 缩放实窗核对了分割线移动、拉伸和按住 Shift 的旋转，迟到的松手复用已提交的预览。四组都验证了一次撤销、重做和 V2 保存重开。普通松手事件仍保留原版的 64 DIP 跳变限制。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

原版拖动分割线时只在指针移动到新坐标时应用新的 Shift 状态。从子图层起拖已选父容器时，位置始终跟随实际指针。Windows 200% 缩放实窗对照六组手势，核对历史、子图层位置、V2 保存重开和预览图哈希。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

Windows 鼠标拖动时失去指针捕获，画布按原版在松手前提交一次。Windows 200% 缩放实窗对照容器移动、远处跳变、缩放和旋转共四组，保存重开后的外接框最大相差 0.009 DIP。每组验证撤销、重做、保存重开、子分割线层级与迟到松手的预览复用。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

嵌套 Logo 的侧边手柄按原版换算旋转父容器内的选框位置，保留未操作轴的保存尺寸。连续越界、折返及边界内来回拖动都沿用同一次手势的尺寸和位置修正。Windows 200% 缩放实窗验证高度从此前的 25 DIP 校正到原版的 8 DIP，重复的鼠标坐标复用草稿和预览。撤销、重做和 V2 保存重开保留模板内相对路径素材。记录见 [桌面设计器核对记录](windows-designer-shell.md)。

嵌套 Logo 的边手柄吸附使用活动边端点、中点和原版参考线取整。按住 Alt 开始拖动，以及拖动中松开再按下时，边界重算使用原版的状态切换时机。Windows 200% 缩放实窗核对两档画布缩放、四组输入和保存重开，保存坐标最大相差 0.0004 DIP。记录位于 `artifacts/test-results/windows-designer-logo-alt-snap/validation.json`。

已越界的子容器和 Logo 侧边缩放现在按 WebView2 实测区分拖动选框和保存尺寸。实时两轴可临时收缩，V2 仅保存操作轴及选框原点。Windows 实窗验证单步、连续越界和折返，覆盖默认吸附、Alt、撤销、重做及关闭重开。四个迁移专用用例原先要求保存后的外接框始终贴合父级，已按原版数据更新，并扩展为八组回归。详见 [桌面设计器核对记录](windows-designer-shell.md)。

初始位于父容器内的子容器也会在连续侧边拖动时保留前一步的边界修正。Windows 实窗四组覆盖默认吸附和 Alt，核对右侧及上侧手柄越过边界再折返、撤销重做和 V2 重开。实时选框与保存结果最大相差 0.00323 DIP 和 0.00170 DIP。详见 [桌面设计器核对记录](windows-designer-shell.md)。

图层名称有制表符时，编辑框按照原版制表位显示。Windows 实窗对照方向键移动、初始光标位置和 V2 配置读回，保存的旧名称保留制表符、换行与层级。详见 [桌面设计器核对记录](windows-designer-shell.md)。

全量门禁发现 Windows 回归的界面准备时序。会话恢复用例在卡片完成布局后再点击确认，EXIF 用例在导入预览实际显示后再采集解码计数，旧目录模板用例在编辑器画布发布首帧后再操作属性栏。新建模板用例在动画实际启动和恢复后再检查时钟，延迟保存调色风格用例在新草稿名称显示后再让保存完成。保留原有界面、文件、预览及处理计数断言。

模板库保存用例等待设计器首帧和背景色字段布局就绪，并在保存按钮恢复后复测同一配置。原有文件字节、缓存释放、渲染和编码次数断言保留。

属性面板回归先把指针移动到目标图层，再点击并逐次核对选中 ID。重新选中图层后显示基础属性的断言，以及配置、历史和渲染计数断言均保留。

图层自动滚动回归等待列表滚到底并完成布局，再使用底部容器的坐标松手。保留拖拽前目标不可见，以及换父、顺序、撤销重做和保存配置的原断言。

更改导出目录后，重试回归等待「仅重试失败的 1 张」按钮显示并可用，再验证现有导出结果与新目录。保留结果顺序、原文件内容及解码、重放和编码计数断言。

移除并恢复导出失败照片的回归也会等待初次结果的重试按钮显示并可用，随后继续核对移除时禁用重试、撤销时恢复重试及仅保存失败照片的原断言。

工作台模板卡片回归等待可见的选中状态随预览更新，再核对取消和切换照片后的预览、历史及缩略图缓存。

旋转容器选框这轮的首测遇到 C 盘可用空间低于现有的 2 GB 要求，影响 TIFF 16、高精度导出和多帧用例。复测仅将测试进程的临时目录设在 D 盘，保留原有磁盘能力检查和测试断言。

关闭 Windows 工作台时，取消预览发布后还会等待已启动的预览任务释放缓存写入句柄。回归覆盖先后被替换的两份预览，任一任务仍在收尾时关闭流程会继续等待。新的预览请求仍采用最新版本优先。

完成标准仍是 Windows 桌面全部现有功能和界面通过实际验收；文件存在、组件测试或成功发布不能单独证明目标完成。

当前桌面设计器的已验证范围与待修差异见 [属性面板核对记录](windows-designer-inspector.md)；局部组件通过不改变上述整版完成标准。

模板色相、透明度及工作台调色滑轨恢复了按下即定位和继续拖动的原版操作。Windows 200% 缩放实窗验证 RGBA 保留、Esc 取消、保存 V2 配置、模板单次撤销及工作台曝光应用和撤销。详见 [任意颜色浮层](windows-designer-inspector.md#任意颜色浮层)。

模板颜色属性的色块、展开按钮和常用色恢复原版键盘焦点描边及按压配色，颜色代码采用 WebView2 实测的 NSimSun。Windows 200% 缩放实窗在两档宽度对照 22 个状态，已测控件和图标坐标一致。实测直接输入 RGBA、选色、撤销和保存读回。详见 [色盘与键盘焦点](windows-designer-inspector.md#展开与锁定色盘)。

V2 数值滑轨、数字框、单位与标题按 Windows WebView2 实测对齐。Windows 200% 实窗验证拖动及 0.01 步长键盘调整各新增一条历史，比例锁定同步另一轴，撤销和 Esc 可恢复原模板。四组测量和测试范围见 [数值滑轨与撤销](windows-designer-inspector.md#数值滑轨输入框和撤销)。

属性面板的分段按钮恢复了原版 16.5 DIP 文字行和 2 DIP 键盘焦点外描边。Windows 200% 实窗核对按钮、Phosphor 图标和文字框坐标，以及直属节点的定位规则、子容器切换和撤销后的焦点。详见 [定位方式和分段按钮](windows-designer-inspector.md#定位方式和分段按钮)。

属性面板标题、名称框、图层路径、Phosphor 图标和文字编辑摘要按原版 Windows WebView2 实测对齐。实窗核对包含 11 DIP 固定滚动槽、画布拖拽、锁定、重命名以及撤销恢复原配置。实窗汇总位于 `artifacts/test-results/windows-inspector-header/validation.json`。

固定画布的宽高并排显示，比例为下方整行。300 和 265 DIP 面板的标签、输入框及尺寸分组与原版测量坐标一致。实际键入、方向键步进、比例提交和撤销均已验证。尺寸编辑复用共享预览和撤销事务，失焦复用已经生成的预览。记录位于 `artifacts/test-results/windows-canvas-fields/validation.json`。

容器和 Logo 的「资源库」支持设计器内选图、实时预览、裁剪拖拽与适配、取消与一次撤销。Windows 实窗核对 20 处控件几何，最大差值为 0.008 DIP。实测窄窗从 Windows 系统选择器读取合成照片，回填预览后按 Esc 可恢复原配置。确认替换复用最新预览和缩略图。记录位于 `artifacts/test-results/windows-designer-assets/validation.json`。

Windows 实窗验证了从实际目录打开模板、浏览模板素材、裁剪后保存、移出外部源图、重新打开和导出预览。新资源写入模板相对路径，旧 Logo 和裁剪参数保持一致，保存时和重新打开后的 1080×810 预览像素完全相同。记录位于 `artifacts/test-results/windows-designer-persistence/validation.json`。

Windows 实窗通过系统文件选择器导入一份含默认主图和相对路径素材的旧版 `config.json`。模板库预览正常，打开编辑器时磁盘中的配置仍为 V1。拖动旧版图层并按 Ctrl+S 后，模板库副本保存为 V2，源配置、包内素材和默认主图的哈希一致。记录位于 `artifacts/test-results/windows-template-config-import/validation.json`。

Windows「我的模板」可拖入 JSON 配置和含 `config.json` 的目录。拖放和文件选择器共用模板库导入和同 ID 替换确认，同一份配置随目录和文件一起拖入时只导入一次。Windows 200% 缩放实窗以独立进程提供原生文件拖放，验证配置、目录、普通文件、取消替换和确认替换。两颗确认按钮的文字中心均为 (32, 18) DIP。导入后读回 V2 配置、关联素材及预览，预览和源模板逐字节一致。模板导入期间的工作台图像处理计数保持一致。照片预览区另用跨进程拖放按顺序导入两张照片，每张各解码、编码一次。真实系统文件选择器与拖放导入相同测试模板时，配置、素材和预览哈希一致。资源管理器窗口直拖因桌面工具的目标窗口限制仍待实测。记录位于 `artifacts/test-results/windows-template-drop/validation.json` 和 `artifacts/test-results/windows-template-drop/picker.json`。

批量拖入完成后，底部居中 Toast 汇总导入、跳过和失败数量。混合批次显示首个失败文件及其原因，之后成功导入的文件仍正常入库。Windows 200% 实窗使用普通文件拖放及 Windows Shell 文件选择各验证了确认替换和取消替换。取消前后的原配置哈希一致，成功导入的 V2 配置、Logo 和重开预览通过读回及哈希检查，工作台图像处理计数保持一致。部分失败使用原版错误背景和 34 DIP 单行高度，两种结果均保留居中位置。记录位于 `artifacts/test-results/windows-template-drop-results/validation.json`。[Windows Shell 文件对象接口](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ishellfolder-getuiobjectof)

设计器导出预览时核对选择器、预览和输出是否仍属于发起导出的文档。Windows 200% 缩放实窗用延迟的选择器结果复现旧版路径：从 V1 模板发起导出，换到另一份模板后，迟到的结果曾把新模板的 JPEG 写进已有文件。修正后原文件逐字节保持，新模板可以重新发起导出。另在实窗经原生输入路由拖动 V1 容器 33 × 20 DIP，保存为 V2 后重开，位移、相对素材路径和素材哈希一致。导出 1080 × 810 JPEG 仅新增一次编码，解码、布局、栅格化和合成次数保持一致。记录位于 `artifacts/test-results/windows-template-preview-owner/validation.json`。

设计器在选中文件并成功读取配置后，再确认当前未保存的草稿。新建模板或再次请求打开时，早先返回的选择会释放文件句柄。Windows 200% 缩放实窗通过延迟模拟选择器验证两种请求替换，以及在选择器等待期间拖动图层后继续编辑和放弃更改。继续编辑保留序列化配置和撤销记录，放弃后才载入所选模板。旧预览仍在等待时，关闭设计器会阻止文档切换，原回归断言保留。记录位于 `artifacts/test-results/windows-template-open-owner/validation.json`。

模板目录名和配置 ID 不一致时，编辑、保存、删除和撤销删除沿用所选模板包的目录。Windows 200% 缩放实窗确认，从侧栏拖动 Logo 并按 Ctrl+S 后，新进程可通过「我的模板」重开同一文件，保留位移和素材，模板库复用保存后的缩略图。系统文件选择器和覆盖确认完成后，导入结果写入同一目录，仅重放和编码被替换的模板预览各一次，其余模板和导入源的文件哈希一致。回归覆盖取消、目标发生变化时拒绝覆盖、重试，以及删除撤销后文件和素材字节一致。记录位于 `artifacts/test-results/windows-renamed-template-folder/validation.json`。

撤销删除时读取磁盘上模板包的实际 ID。资源管理器刚复制进来的同 ID 模板会阻止恢复，移走副本或将其换成其他模板后可从侧栏重试。恢复时同时检查原目录是否可用，默认目录里的不同 ID 模板可与归档目录中的恢复结果共存。Windows 200% 缩放实窗通过「我的模板」确认删除、Toast 撤销和侧栏重试，恢复的 V2 配置和 Logo 哈希一致，可再次打开设计器。两次删除确认的按钮文字中心均为 (32, 18) DIP。记录位于 `artifacts/test-results/windows-template-undo-folder/workspace-validation.json`。

.NET 10 编辑器引用 Newtonsoft.Json 13.0.3，Windows x64 和 ARM64 独立发布包均随附该版本及 MIT 许可证。Windows .NET 10 宿主的 NuGet 依赖审计未报告已知漏洞。x64 实窗加载实际打包的程序集，升级前后的三个模板配置、一个 Logo 和四个 JPEG 缩略图逐字节一致。直接构建固定提交的共享子模块仍会收到其旧传递依赖的 NuGet 告警。核对记录位于 `artifacts/test-results/windows-template-json-runtime/template-byte-parity.json` 和 `artifacts/test-results/windows-template-json-runtime/nuget-app-audit.json`。[Newtonsoft.Json 公告](https://github.com/advisories/GHSA-5crp-9r3c-p9vr)

本地导入与市场下载共用磁盘定位。即使模板库索引尚未刷新，导入也会按配置 ID 找到已归档的模板并显示替换确认。确认期间出现另一份同 ID 模板时，中止覆盖并保留两份原配置。Windows 发布版实窗验证取消、重复目录冲突、确认后重试和打开 V2 模板内嵌的 Logo，三次弹窗的按钮文字中心一致。另从工作台菜单通过 Windows 文件选择器打开测试配置并到达替换确认。记录位于 `artifacts/test-results/windows-template-import-folder/workspace-validation.json` 和 `artifacts/test-results/windows-template-import-folder/picker-entry-observation.json`。

只替换默认主图也会显示未保存状态，并触发关闭确认。实窗验证了保存后移出源图、撤销并保存和重做并保存。主图与引用原图的 Logo 分别读取正确的文件，三次保存复用各自的当前帧。运行时照片路径继续参与历史，原测试对其未保存状态的断言也保持通过。记录位于 `artifacts/test-results/windows-designer-primary-history/validation.json`。

文字属性的字体栏按原版 Windows WebView2 校正标签、选择框、「导入」按钮底边和键盘焦点。Windows 实窗验证导入、撤销、重做、首次保存目录取消和重选，以及新进程重开后恢复同一字体。两次保存复用当前预览。核对见 [字体与首次保存](windows-designer-inspector.md#字体选择和首次保存)。

设计器全客户区容器、焦点隔离及关闭生命周期见 [桌面设计器容器核对记录](windows-designer-shell.md)。

未保存确认已对齐原版的窗口内弹层和三个按钮。Windows 实窗验证保存退出、取消目录选择、继续编辑、放弃更改和焦点恢复，错误重试由桌面回归覆盖。核对记录见 [未保存退出确认](windows-designer-shell.md#未保存退出确认)。

图层名称框仍有焦点时，保存与退出先提交名称。Windows 实窗验证 Ctrl+S 落盘、只有名称变化时的未保存确认、继续编辑恢复焦点，以及拖拽换父后保存退出和重开。名称提交与保存复用当前画布帧。核对记录见 [未保存退出确认](windows-designer-shell.md#未保存退出确认)。

图层列表和属性栏按原版显示删除容器确认。Windows 实窗核对 280 DIP 弹层、长标题换行、按钮居中、取消焦点及撤销恢复。核对记录见 [删除带子图层的容器](windows-designer-shell.md#删除带子图层的容器)。

图层列表、重命名框、新增菜单和右键菜单按原版 Windows WebView2 实测对齐。实窗核对通过菜单新增图层、回车重命名、拖拽换父及撤销恢复原配置。长列表溢出时使用原版 11 DIP 滚动槽。实窗汇总位于 `artifacts/test-results/windows-layer-tree-geometry/validation.json`。

图层列表的键盘焦点沿用原版行内蓝框、行按钮深色外框及「添加」按钮底纹。折叠和展开后，焦点保留在操作的行或按钮。Windows 实窗验证键盘切换后可继续拖拽、撤销、重做和保存。新进程从系统文件选择器打开保存的 V2 配置，父级、同级顺序及画布一致。回归还覆盖从滚动区边缘拖入原先不可见的容器。详见 [图层列表与操作菜单](windows-designer-shell.md#windows-图层列表与操作菜单)。

画布中子图层覆盖已选容器时，轻微移动后松手选中子图层，拖动达到 6 DIP 则移动父容器。完整设计器和套用模板工作台均已通过 Windows 200% 实窗验证，并核对一次撤销和提交复用预览。记录见 [从子图层拖动已选容器](windows-designer-shell.md#从子图层拖动已选容器)。

重叠容器按父级顺序响应画布悬停、点击和拖拽。Windows 实窗与旧版在三个位置命中同一图层，15 × 9 DIP 拖拽产生相同的 V2 位移。点选与保存复用预览，拖拽只新增一次合成。详见 [重叠图层的点击和拖拽](windows-designer-shell.md#重叠图层的点击和拖拽)。

小图层的选择、悬停和尺寸手柄使用原版的 1 DIP 最小编辑框。Windows 200% 缩放下在三档画布缩放核对命中框和选框，回归覆盖旋转父级、框内外点击及预览和配置复用。详见 [重叠图层的点击和拖拽](windows-designer-shell.md#重叠图层的点击和拖拽)。

完整设计器的画布按原版预览像素比例缩放，适合窗口恢复居中，双轴滚轮平移与 Ctrl 滚轮缩放复用当前渲染帧。实窗对照三种尺寸和横向模板的缩放、平移与适配位置，拖拽和撤销继续调用现有模板编辑入口。记录位于 `artifacts/test-results/windows-designer-canvas/validation.json`。

完整原版 Windows 设计器在 1040 DIP 及以下收窄两侧面板，给画布腾出 58 DIP。九档原版窗口的回归覆盖画布首次适配，Windows 200% 缩放实窗验证最大化和恢复时复用预览帧与缩放比，以及窄窗内拖拽和撤销。分割线贴近画布中心时，两版均沿指针移动，水平参考线的坐标差为 0.0051 DIP 以内。详见 [完整设计器宽窄布局和拖拽参考线](windows-designer-shell.md#完整设计器宽窄布局)。

桌面画布只收到按下和松手时，也会提交松手位置。原版 WebView2 与原生实窗对照均移动 34 × 23 DIP；点击同一点维持原模板。实窗实际执行撤销、重做和保存，重开的 V2 配置保留位移与原锚点。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

桌面尺寸手柄恢复原版 8 DIP 布局下限。Windows 实窗在 31.9% 和 22% 缩放拖动分割线两端，固定端、粗细和垂直位置保持。保存重开后 V2 配置哈希一致，缩放及保存沿用当前预览。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

已越界的旋转子容器和 Logo 按单轴保存后的真实尺寸约束边界。Windows 实窗验证右侧和上侧手柄对应的两个样本收回父容器，固定轴尺寸及父子关系保持，保存重开后 V2 配置哈希一致。回归另检查超限期间的预览复用。详见 [画布指针](windows-designer-shell.md#画布指针)。

Windows 200% 实窗从 8 DIP 分割线中点拖动 30 × 18 DIP，位移与原版 WebView2 一致。撤销、重做后拖动端点，长度由 8 增至 20 DIP，另一端与粗细保持。保存、关闭和重开后 V2 配置、位置及尺寸一致。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

桌面文字角点按原版的指针行程计算字号。Windows 200% 实窗对照右下角放大与左上角缩小，字号和 V2 锚点一致，最终选框坐标误差小于 0.008 DIP。两份配置均通过保存和重开核对。详见 [文字角点缩放](windows-designer-shell.md#文字角点缩放)。

嵌套文字抵达父容器边界时，字号按容器实际允许的内容宽度回算。Windows 200% 实窗对照了越界文字收回容器和容器内文字放大至边界，两个样本的最终选框误差小于 0.011 DIP。保存重开验证了字号、锚点和父子层级。详见 [文字角点缩放](windows-designer-shell.md#文字角点缩放)。

嵌套文字的实际选框停在边界后，后续拖动复用同一草稿和画布帧，渲染计数保持稳定。Windows 实窗对比了同一角点的 34 和 72 DIP 手势及保存重开结果。详见 [文字角点缩放](windows-designer-shell.md#文字角点缩放)。

文字左右手柄恢复原版 1 DIP 步长、8 DIP 下限和对边锚定。Windows 实窗在 31.9% 和 22% 画布缩放下使用相同字体对照四组独立文字样本。拖动中拉伸缓存字形，选框与原版相差小于 0.00006 DIP，松手后换行，最终选框差小于 0.001 DIP。保存重开验证 V2 宽度、自动高度和配置哈希。详见 [文字框宽度调整](windows-designer-shell.md#文字框宽度调整)。

文字角点用同一份字形缓存按两轴比例显示拖动预览，容器内的文字在父级统一合成时保留原画面。Windows 200% 实窗核对右下角放大与左上角缩小，拖动中选框和位图中心相差小于 0.00021 DIP，撤销、重做和保存重开恢复相应配置，松手后复用排版结果。文字位于背景模糊层下方时，模糊随拖动中的字形更新。选框按原版绘制在层级 2，同级图层位于选框下方，更高的根级图层覆盖重叠部分。纹理叠层实窗对照覆盖静止、拖动及松手，回归还覆盖嵌套分组与不透明图层。详见 [文字角点缩放](windows-designer-shell.md#文字角点缩放)。

边界处的画布帧复用覆盖容器、锁比例 Logo、横竖分割线和文字宽度手柄。Windows 200% 实窗对照了嵌套分割线的长度、垂直位置、粗细、撤销和保存重开。两版测得的位置和长度误差小于 0.014 DIP。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

桌面分割线选框在低缩放下使用原版 1 DIP 下限。Windows 200% 实窗在 31.9%、22% 和 12% 画布缩放下对照横竖嵌套分割线，初始手柄中心最大误差小于 0.00002 DIP。22% 实窗拖动横线至父容器边界后长度为 71 DIP，12% 实窗拖动竖线至边界后长度为 23 DIP。两组保存的分割线 V2 字段和原版逐项一致，Avalonia 重开后各自的配置 SHA-256 保持一致。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

桌面画布的指针跟随分割线、八个尺寸手柄、旋转及平移。Windows 200% 实窗验证分割线移动、水平与斜向手柄、旋转手形、空白处按空格及松手后的指针恢复。旋转拖动生成一条历史，撤销恢复原配置。回归另覆盖八个方向、捕获丢失和完整的空格平移。记录位于 `artifacts/test-results/windows-designer-cursor/validation.json`。

设计器按原版显示尺寸及旋转手柄悬停外晕、未选中图层描边和空格平移时的选框状态。实窗和回归确认原地单击分割线手柄保留长度、预览及历史，拖拽仍可一次撤销。详见 [画布指针](windows-designer-shell.md#画布指针)。

选框、手柄和参考线的整组投影随指针按下和释放切换。Windows 200% 实窗验证原地单击复用当前预览。横竖分割线移动的红色参考线采用亚像素混色，并按原版覆盖旋转手柄，白色尺寸手柄仍在参考线上方。两组实窗均验证拖拽、撤销、重做和 V2 保存重开，每次拖拽只新增一次合成。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

尺寸手柄吸附时显示画纸或图层参考线，并按原版在邻近的选框边叠加标记。Windows 200% 实窗对照横竖分割线及两组嵌套容器角点，确认松手清除参考线，撤销恢复原配置。三组单轴样本完成重做及 V2 保存重开，保存前后的渲染计数一致。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

直属分割线吸附后按原版的 1 DIP 尺寸步长写入 V2。Windows 200% 实窗对照四个端点的实际保存文件，长度、位置与对侧锚点一致。回归覆盖 31.9% 和 22% 缩放，并确认吸附范围内继续移动和松手均复用当前画布结果。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

直属分割线自由拖拽也采用 1 DIP 尺寸步长。Windows 实窗验证四个端点的 V2 保存重开、撤销和重做。Alt 临时关闭吸附时的长度由原版保存文件和原生键盘回归共同验证。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

嵌套的绝对定位分割线沿用 1 DIP 尺寸步长，端点匹配图层边缘和显式画纸参考线。Windows 200% 实窗对照了自由拖拽和贴边吸附的四个端点，以及横竖各一组拖过父容器边界后的 V2 配置。贴边的四组均完成撤销、重做和保存重开，横竖参考线的实测像素最大通道差为 2。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

桌面旋转手柄的 40 DIP 旋转杆垂直于屏幕选框上沿，按屏幕坐标计算转角。Windows 实窗对照旧版的两次拖拽，最终角度相差不到 0.0003°。V2 保存重开后的角度、父级和配置哈希一致。回归覆盖 Shift 的 15° 吸附及同一档内复用预览。详见 [画布指针](windows-designer-shell.md#画布指针)。

独立设计器移动和旋转时，图层像素及选框立即跟随指针。移动仍可提前准备一次合成，后续位置使用同一份缓存，松手只补齐最新位置。旋转在松手时才执行一次合成。Windows 200% 实窗在渲染器等待期间核对了 24 和 48 DIP 的移动，选框位移与 WebView2 一致，拖动中色块中心的最大偏差小于 1.04 DIP。旋转样本最大角度差小于 0.38°。原版移动样本的松手截图仍显示临时平移，持久选框与 Avalonia 均为 48 DIP。Avalonia 保存并读回 V2 配置，验证了撤销、重做以及保存复用渲染结果。工作台的「完整编辑」回归还验证 Logo 移动和尺寸调整在松手前保持同一照片预览及指针捕获，应用时复用最终预览。实窗记录位于 `artifacts/test-results/windows-designer-live-transforms/validation.json`。

独立设计器把图层拖回起点并松手时，已发布的中间帧会恢复，排队中的中间帧会取消。Windows 200% 实窗覆盖两种时序，配置和撤销历史均保持原样。中间帧已显示时只合成一次以恢复起点，中间帧在等待时复用原帧。两种情况均未增加解码、排版、图层栅格化或编码。随后可继续拖动 24 DIP，保存并读回相同的 V2 配置，再撤销和重做。记录位于 `artifacts/test-results/windows-designer-transform-return/native-published.json` 和 `artifacts/test-results/windows-designer-transform-return/native-pending.json`。

设计器在手势结束时核对已发布帧的编辑器版本。最终帧在松手事件中提前到达时，画布立即接收下一次按下。Windows 200% 实窗在这一时序下分别验证了拖回起点和松手提交，均可立即再拖 12 DIP。两条路径分别保留 0 和 48 DIP 的首次位移，读回的 V2 配置分别保存了累计 12 和 60 DIP 的位移。两次手势均未增加解码或编码，保存复用最终预览，之后可撤销和重做。记录位于 `artifacts/test-results/windows-designer-final-frame-order/native-return.json` 和 `artifacts/test-results/windows-designer-final-frame-order/native-commit.json`。

设计器在松手过程中收到预览失败时，解除对最终帧的等待，使用最近一次成功显示的画布继续编辑。Windows 200% 实窗分别在拖回起点和松手提交时注入失败，随后可立即从已显示的位置再拖 12 DIP，保存并读回 V2 配置。独立设计器导出前核对最近成功发布的预览版本。实窗注入一次渲染失败后，现有目标文件内容和编码次数保持一致，仍可保存 V2 草稿。再次编辑恢复后写出一份 1080 × 810 JPEG，核对了新预览的像素且只增加一次编码。记录位于 `artifacts/test-results/windows-designer-preview-recovery/`。

尺寸和旋转手柄遵循原版的鼠标命中边界。实窗对照容器角点旁的移动、角点内的缩放及旋转手柄外圈的点击。移动保留宽高，缩放可一次撤销，外圈点击仅取消选中。直属绝对定位容器的尺寸手柄也采用原版的 1 DIP 步进。Windows 200% 实窗的七次拖拽在两档画布缩放下与原版相差至多 0.0072 DIP，保存后的容器 V2 位置和尺寸字段一致。详见 [画布指针](windows-designer-shell.md#画布指针)。

嵌套绝对定位容器沿用同样的 1 DIP 步进。角点拖拽同时改变两轴且触及父容器限制时，按原版用首轮尺寸差修正未取整请求。单轴拖动保留另一轴的尺寸，贴边后继续向外拖动会复用画布帧。Windows 200% 实窗在 31.9% 和 22% 缩放下关闭吸附，对照四个角点共七组，松手位置和尺寸最大相差 0.00049 DIP，其中两个边界样本均小于 0.00005 DIP。每次实测拖拽只新增一次布局、栅格化和合成，松手与保存复用画布帧。越界样本验证了撤销、重做及 V2 配置保存重开。记录位于 `artifacts/test-results/windows-designer-container-corner-boundary/final-probe/validation.json`。

开启默认吸附时，嵌套容器的三个可移动角点分别匹配参考线，随后复核手柄所在角点。父容器限制触发尺寸修正时，在同一次指针更新中重新匹配参考线。Windows 200% 实窗在 31.9% 和 22% 缩放下对照普通父容器与旋转父容器共十四组，松手位置和尺寸的最大差异分别小于 0.00004 DIP 和 0.00076 DIP。验证了撤销、重做和 V2 保存重开。每次实测拖拽只新增一份画布帧，松手和保存复用该帧。重开后导出 1080 × 810 JPEG，仅新增一次编码。记录位于 `artifacts/test-results/windows-designer-container-corner-snap/final-probe/validation.json`。

绝对定位容器缩放时，独立位图和透明分组复用并变换手势开始时的像素，父容器统一合成时保留原画面。嵌套容器拖动时按原版将未触及边界的选框位移投影到父容器坐标系，松手时保存该原点。Windows 200% 实窗对照 31.9% 和 22% 两档画布缩放，拖动中的局部选框坐标差小于 0.001 DIP，画布中的可见包围盒坐标差小于 0.013 DIP。边手柄保留垂直于拖动轴的原有尺寸。顶部和两组右侧样本的最终坐标与原版相差小于 0.00051 DIP，左侧和底部也验证了松手原点及未操作轴尺寸。实窗验证了撤销、重做、松手复用画布帧及 V2 配置保存重开。详见 [画布指针](windows-designer-shell.md#画布指针)。

透明分组内的背景模糊层在静止、拖动和导出时都能采样已绘制的根级纹理。首次修复把 Windows 200% 实窗松手后的亮度标准差从 84.1 降为 17.0，原版为 15.5，重开后导出的 JPEG 为 16.6。回归验证下层变色只重绘变化的图层，模糊层的独立缓存继续复用。以合成主图核对 sRGB 和线性半精度导出，两个路径只在模糊区域内柔化边缘。记录位于 `artifacts/test-results/windows-designer-nested-backdrop/validation.json`。

Windows 设计器在静止、拖动及松手后统一从当前视口的层叠画面采样背景模糊。镜像取样保留原有不透明度，与视口平行的裁切直边跳过混有裁切外颜色的分数像素。200% 实窗在 31.9% 和 22% 缩放下对照原版，裁切外的红色及裁切内的白色完全一致，模糊纹理代表点的色道差至多为 1。旋转容器松手后的内部取样平均色道差从 4.05 降至 2.67。从「我的模板 → 编辑」进入内嵌设计器时，实窗核对了相同取样点和返回工作台。缩放复用现有场景，松手与保存复用已准备的画布帧。V2 保存重开后的 1080 × 810 JPEG 与修改前逐字节一致，导出只新增一次编码。记录位于 `artifacts/test-results/windows-designer-backdrop-fidelity/verified/validation.json`。

设计器按原版将根级负层级图层绘制在画布底图下。Windows 200% 实窗核对不透明和半透明底图，拖动前、拖动中和松手后的七处采样 RGB 均与原版 WebView2 一致。被底图覆盖的图层仍可选中，JPEG 导出仍保留纹理，松手复用拖动期间已准备的画布帧。原版与 Windows 版共享导出渲染器的 1600 × 1200 PNG 对照中，纹理区域的 2538 个 RGBA 像素一致。实窗记录位于 `artifacts/test-results/windows-designer-negative-root/validation.json`，PNG 对照位于 `artifacts/test-results/windows-designer-rotated-resize-origin/negative-z-export-comparison.json`。

绝对定位 Logo 的边手柄、解锁角点及 8 DIP 下限与原版 WebView2 的测量一致。Windows 200% 实窗验证完整属性中的比例开关、素材填满图框、撤销及移走外部源图后重新打开。Avalonia 的锁比例角点保持当前宽高比。原版桌面参照在 900 DIP 窗口隐藏「缩放」工具，采样为默认自由缩放。记录见 [画布指针](windows-designer-shell.md#画布指针)。

Logo 在拖动中保留原位图，按选框的两轴倍率变换，松手后显示已准备好的新尺寸。Windows 200% 实窗对照右下角和右侧手柄，两组拖动及提交的选框坐标均与原版一致，图案色带分界差小于 0.51 DIP。侧边的实时框按原版取整，最终配置保留垂直轴尺寸。撤销、重做和移走源图后重开验证了同一嵌入资源和 V2 配置。记录见 [画布指针](windows-designer-shell.md#画布指针)。

直属横线和竖线在拖动中保留原位图，选框长度按原版 1 DIP 步进。早期实窗探针显式关闭画布的 `SnappingEnabled` 属性，用于保留原有精确长度回归。该设置下两个拖动样本的提交长度分别与原版相差 0.192 和 0.356 DIP，12% 缩放样本保留断言要求的 63.84 DIP。常规桌面路径与 Alt 临时隐藏参考线的路径均有原版尺寸步进回归。详见 [画布指针](windows-designer-shell.md#画布指针)。

横向和纵向连续布局的子容器采用同样的尺寸步进。Windows 实窗核对内边距、间距、同级重排、撤销和保存重开。六次拖拽与原版的最终布局坐标差小于 0.0001 DIP。父容器统一合成时，拖动期间保留原画布；独立位图和透明分组只缩放所选分支。Windows 实窗核对独立图层的实时变换，两组后方色块均在松手后移动 10.5 DIP，双方各阶段的色块右边缘相差小于 0.003 DIP。松手与保存复用已准备的布局和合成。详见 [画布指针](windows-designer-shell.md#画布指针)。

完整设计器在 900 DIP 客户区从画布或图层列表选中分割线时，默认显示原版的方向、粗细、长度和颜色。原生使用现有「分割线」类型标记切换完整属性，位置、间距和变换仍可编辑。套用模板继续直接展示完整属性面板。Windows 200% 实窗对照了类型标记、属性分组、方向按钮及颜色输入框，验证展开、收回、键入坐标和撤销。实窗记录位于 `artifacts/test-results/windows-designer-line-selection/validation.json`。

完整设计器新增或选中容器、文字和图标时，分别打开原版「容器」「字体」「图标」基础分组。点击或用键盘激活类型标签，即可展开背景与图标素材、文字内容、尺寸和变换。900 DIP、200% 缩放的 Windows 实窗核对各分组、颜色输入框、字体选择和开关卡片。切换分组复用当前预览，图标「白色转透明」的修改、撤销和重做各执行一次合成并恢复对应的 V2 配置。详见 [图层默认属性](windows-designer-inspector.md#图层默认属性)。

Windows 画布焦点使用原版 2 DIP 半透明蓝色内描边。初次从窗口焦点点中图层、Shift+Tab 返回画布或在画布上使用方向键会显示描边，Tab 前往名称输入框时清除。画布已有焦点时，点击空白或拖动图层会保留当前描边状态。200% 缩放实窗核对了描边、拖拽和撤销，单纯切换焦点复用现有预览帧。套用画布的回归也覆盖 Enter 前往名称框，保留当前预览和历史。记录位于 `artifacts/test-results/windows-designer-canvas-focus-states/validation.json`。

工具栏稳态尺寸、图标和保存反馈见 [工具栏核对记录](windows-designer-toolbar.md)。

设计器七个工具栏按钮的焦点、悬停和按压反馈与原版 Windows WebView2 对照。200% 缩放实窗中，按钮、Phosphor 图标和保存文字的最大位置差异为 0.010 DIP。鼠标和键盘缩放复用已有预览，空格保存只写入一次 V2 模板。记录见 [按钮焦点、悬停与按压反馈](windows-designer-toolbar.md#按钮焦点悬停与按压反馈)。

文字编辑弹层的客户区尺寸、嵌套焦点与关闭释放见 [文字弹层核对记录](windows-text-content-dialog.md)。

可见 WebView2 原版参照及文字字段库的实际浏览器测量见 [字段库核对记录](windows-text-field-library.md)。

原版「我的模板」的缩略图只展示预览，应用模板由工作台侧栏触发。Avalonia 在索引资料或缩略图更新时保留同一张卡片及其编辑按钮，编辑从最新配置打开。Windows 实窗替换一份模板后，索引各增加一次重放和编码，其余缩略图继续使用现有缓存。Windows .NET 10 门禁 1796 项通过，零失败、零跳过。模板库交互记录位于 `artifacts/test-results/windows-template-library-interaction-validation.json`。

模板管理区使用 Windows WebView2 在 1087px 和 900px 两种视口下的测量数据校正页头、搜索框和单张模板卡片。窄窗搜索框横向扩展，宽窗保持 230px。Tab 聚焦使用 1px 深色外描边，搜索框只显示原有外框，按钮标签和 Phosphor 图标在聚焦前后坐标一致。两种 Windows 实窗尺寸下，搜索框、按钮、图标及标签的坐标与原版相差最多 0.013 DIP。记录位于 `artifacts/test-results/windows-template-library-style-validation.json`。

功能中心使用独立的 44px 标题栏和 184px 左栏，窗口宽度达到 960px 或以下时左栏为 154px。「我的模板」仍按整窗宽度判断响应式断点。模板库、市场、图标与字体、设置和运营看板复用原有服务，运营入口随权限更新。实窗已核对宽窄布局、资源与设置导航、当前照片和焦点恢复，以及功能中心内的工作台快捷键隔离。切换页面和返回工作台期间，预览 URL、解码和编码计数保持一致。验证记录位于 `artifacts/test-results/windows-auxiliary-shell-validation.json`，各子页内容及整版视觉仍需完整验收。

「图标与字体」按整窗宽度使用原版的 4、5、6 列图标网格和 2、3 列字体网格。实窗使用原生文件选择器导入合成 PNG，核对副本内容、删除取消及删除确认。字体切换和下载后的计数及按钮通过离线样本验收。原版 WebView2 测量、实际窗口和测试门禁记录位于 `artifacts/test-results/windows-resource-library-validation.json`。

资源库的两个标签、刷新、删除和下载按钮使用 WebView2 的 2 DIP 深色键盘焦点描边与 1 DIP 白色外缘。描边单独对齐物理像素，按钮和 16 DIP Phosphor 图标的布局不受影响。Windows 200% 缩放实窗对照 900、1087、1280 DIP 三档宽度，焦点直边的深色像素宽度一致，位置最多相差一个物理像素。「下载」文字的左右着墨位置一致，上下边缘最多相差一个物理像素。三档窗口都用空格切换字体、下载一次并取消删除，列表数量更新。导入按钮继续显示 Avalonia 的键盘焦点，WebView2 的文件输入焦点藏在透明输入区。圆角和字形边缘仍有抗锯齿差异。记录与截图位于 `artifacts/test-results/windows-resource-command-centering/`。

资源库独立处理正在加载的列表和导入选择。取消导入后首次列表继续完成，成功写入时用一次刷新替换仍在等待的旧查询。重复激活已选图标或字体标签时，卡片、位图和键盘焦点保持一致。Windows 200% 缩放实窗从实际系统选择器取消导入，再用键盘切换标签和显式刷新。合成 PNG 通过共享存储导入后，回读哈希与源图片一致，原图标哈希保持一致，旧查询的结果没有覆盖两张图标的新列表。记录位于 `artifacts/test-results/windows-resource-load-continuity/native-validation.json`。

图片工作台预览工具栏在 Windows 实窗核对 274、369、370 DIP 的预览区。原图对比按钮文字分别为三行、两行和一行，键盘聚焦时完整显示黑色圆角边框。EXIF 按钮使用原版的悬停和聚焦底色，20 DIP Phosphor 图标保持居中。用合成 JPEG 验证原图对比、打开 EXIF 和 Esc 关闭后的焦点恢复。对比、缩放窗口及查看 EXIF 期间共用原有预览，解码和编码计数保持不变。记录位于 `artifacts/test-results/windows-preview-toolbar-validation.json`。

普通预览和套用模板共用 7 DIP 素材分隔栏、1 DIP 分隔线及 44 DIP 居中手柄，指针进入整条分隔栏时手柄变蓝。进入裁切时三者隐藏，退出后恢复。Windows 200% 缩放实窗拖动分隔栏 54 DIP 并还原，测得手柄、裁切后照片、原图和「原图」标记与旧版 WebView2 坐标一致。首次显示原图只解码一次缓存位图，关闭对比后复用原来的裁切预览。工作台没有新增重放、编码或历史。记录位于 `artifacts/test-results/windows-preview-photo-parity/validation.json`。

模板模式启动时，右侧显示原版「未选择模板」卡片及操作提示。按钮和应用范围仍随可用模板更新。Windows 200% 缩放实窗在 900、1120、1280 DIP 对照卡片边距、分隔线、标题和提示折行。布局坐标最大相差 0.013 DIP，提示每行的字宽一致。打开并关闭导出面板后，卡片恢复原位，预览及历史保持一致，期间没有新增解码、重放或编码。坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopTemplateOverviewBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-template-idle-inspector/validation.json`。

照片裁切按旧版 WebView2 的视口宽高和选区取景，恢复原版四角形状、居中手柄与 44 DIP 边缘命中区。Windows 200% 缩放实窗对照 900、1040、1280 DIP 三档窗宽，选区坐标最大差异小于 0.008 DIP。在可见手柄之外拖动上边缘 24 DIP，两版裁切参数一致。原生实窗验证双击恢复整张照片、回车应用和撤销。拖动和复位期间不新增解码、重放或编码，提交执行一次裁切并生成 436 × 327 的预览，撤销复用缓存。原照片哈希一致。基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopWorkspaceCropCanvasBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-workbench-crop-canvas/validation.json`。

套用模板时的操作区按旧版 WebView2 对齐画布外框、素材栏、分隔线、属性栏和两行页脚。Windows 200% 缩放实窗覆盖 900、1040、1280 DIP 三种宽度，以及当前图片、两张选中和选中范围为空三种状态。已比较的控件和文字框坐标最大差异为 0.014 DIP。原版 28 DIP 等待指示器和 2 DIP 进度线由浏览器坐标回归覆盖。实窗拖动 V2 图层写入一条草稿历史，解码、重放和编码各增加一次。切换作用范围、把素材栏从 126 拖到 180 DIP、提交到两张照片均复用同一预览，提交新增一条工作台历史。完整编辑返回后仍可取消预览。位置与交互记录位于 `artifacts/test-results/windows-applied-template-panel/validation.json`。

「同时应用到已选」的键盘焦点框围绕 16 DIP 勾选框，保留整行可点击和空格切换。Windows 200% 缩放实窗在 900、1121、1280 DIP 对照原版。三档窗口的 24 × 24 DIP 焦点区域像素一致，包括圆角、2 DIP 深色描边和 1 DIP 白边。每档核对工具栏、图标、预览、素材栏和页脚等 24 处布局，坐标最大相差 0.0165 DIP，聚焦前后各控件位置保持一致。实窗拖动 V2 分割线生成一条草稿历史。切换照片后原照片保持未应用状态，新照片以原始配置打开模板。确认应用只为新照片新增一条工作台历史，并复用其预览。对照图及记录位于 `artifacts/test-results/windows-workbench-applied-focus/`。

「取消预览」「完整编辑」和「应用模板」共用桌面波纹及待提交样式。按住主按钮时阴影加深，三条命令在提交期间以 38% 不透明度显示，主按钮移除阴影。Windows 200% 缩放实窗在 900 和 1280 DIP 对照 22 个状态。按钮与文字框位置最大相差 0.0045 DIP，按钮内侧取样的 RGB 一致。主按钮阴影校正了 DPI 偏移与模糊后，静止和按下时的取样色道最多相差 1，提交结束重新启用时最多相差 5。实窗验证拖出按钮再松手不会触发操作，空格应用一次后新增一条历史并复用原预览，解码、重放和编码计数保持一致。对照图及记录位于 `artifacts/test-results/windows-applied-footer-states/`。

多帧页脚使用同一 DPI 阴影校正。Windows 200% 缩放实窗复核正常和禁用状态，按钮、文字、焦点和触发次数与上一版 Avalonia 一致。「应用合成」阴影静止时和按下时的取样色道与原版 WebView2 分别最多相差 1 和 3。记录位于 `artifacts/test-results/windows-applied-footer-states/multiframe/validation.json`。

临时模板预览期间切换、移除或追加照片后，工作台按当前照片的已保存模板、裁切和调色刷新右栏，并等待对应预览。Windows 200% 缩放实窗用两张采用不同模板、裁切及曝光的合成照片验证切换、移除当前、移除其他和追加四条路径。切换和移除均复用缓存像素及位图。追加只解码和编码新增照片各一次，当前照片复用缓存。切换不增加历史，移除和追加各增加一条历史，原图哈希一致。截图与记录位于 `artifacts/test-results/windows-current-photo-settings/`。

套用画布复用完整设计器的居中、阴影和适合窗口计算，横纵轴各预留 64 DIP。Windows 200% 缩放实窗对照 900、1040、1280 DIP 三档宽度，画纸矩形各项的最大差异为 0.010 DIP。普通滚轮保持画布位置，Ctrl 或 Meta 加滚轮缩放。调整窗宽保留倍率，Ctrl+0 按当前尺寸重新适配。回归覆盖 Enter 聚焦选中图层名称、Backspace 删除和 Ctrl+S 提交。实窗放大、复位均复用原预览。放大后拖动图层 50 × 25 DIP 新增一条草稿历史，解码、重放、编码分别新增一次。Ctrl+S 将同一份 V2 位移配置套用到两张照片，复用当前预览并写入一条工作台历史。浏览器坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopAppliedViewportBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-applied-template-viewport/validation.json`。

工作台「应用模板」和「取消预览」绑定发起时的工作台、当前照片和模板预览。即使照片与模板 ID 相同，只要预览已被替换，旧命令也无法发布历史或清除新预览。取消与应用等待期间，三个 36 DIP 操作按钮按原版禁用，作用范围仍可勾选。Windows 200% 缩放实窗验证普通取消、同 ID 替换时的旧取消，以及按 Ctrl+S 后换到新 ID 时拒绝旧应用。重新点击应用后，两张选中照片共写入一条工作台历史，读回会话确认两张照片均保存了新 V2 模板。拒绝旧命令、应用、撤销和重做均复用已生成的预览，源照片哈希一致。证据位于 `artifacts/test-results/windows-applied-command-owner/comparison.json`。

套用工作台的连续布局子容器在拖动中更新选框，松手再写入草稿并重排同级。Windows 200% 实窗在 72.9% 画布缩放下，分别横向和纵向拖动 16 DIP，与原版 WebView2 的选框相差小于 0.016 DIP，最终子容器和后方图层坐标相差小于 0.00003 DIP。实窗截图核对同级像素在松手后更新。拖动期间复用原预览，松手后只解码、重放和编码一次，应用时复用同一预览并写入一条工作台历史。回归覆盖取消恢复。记录位于 `artifacts/test-results/windows-applied-flow-release/validation.json`。

套用工作台的 Logo、文字和分割线使用尺寸手柄时，选框随指针更新，画布继续显示拖动前的预览。Windows 200% 实窗在 72.9% 画布缩放下向右拖两步，三类图层的实时选框宽度与原版 WebView2 同为 95 和 103 DIP。松手各执行一次解码、重放和编码，应用模板复用该结果并保存 V2 配置。Logo 和文字提交后的宽度与原版一致。取消 Logo 拖动恢复原配置及预览，三个样本的源图和 Logo 资源哈希保持一致。记录位于 `artifacts/test-results/windows-applied-leaf-resize/validation.json`。

分割线此前的 0.48 DIP 差值源于旧探针关闭了整套吸附，原版参照按 Alt 临时跳过参考线。Windows 200% 实窗对照原版和 x64 发布包程序集，覆盖四个手柄及有无 Alt 共八组。默认向右拖动时两版都吸附到 105 DIP，按 Alt 向右、两种向左方式均提交 103 DIP，两个竖向端点均提交 74 DIP。八组的分割线 V2 字段完全一致，固定端位置与粗细保持不变，选框坐标与原版最大相差 0.0075 DIP。重新启动恢复同一会话、照片、历史、配置和逐字节一致的预览，缓存命中时解码、重放和编码均为零。按 Alt 向左拖动后取消也恢复原配置与预览。对照数据位于 `artifacts/test-results/windows-applied-line-commit/validation.json`。

套用工作台移动和旋转图层时，选框实时更新，照片预览保留到松手。Windows 200% 实窗与原版 WebView2 对照，绝对定位和连续布局的两份 Logo 分别移动 8 和 16 DIP，位移一致。连续布局保留父级、同级顺序和同级位置。旋转样本的最大角度差为 0.22°。松手各执行一次解码、重放和编码，应用复用该预览并保存 V2 图层变换。取消旋转或移动后回到起点均恢复原配置、历史和预览，可立即开始下一次拖动。记录位于 `artifacts/test-results/windows-applied-transform-gestures/validation.json`。

打开完整编辑时核对当前照片和已发布的预览，按同一个版本匹配模板配置与默认主图路径。Windows 200% 缩放实窗在打开请求等待期间替换同一照片的预览，验证旧请求被取消。再次按回车打开新草稿，在完整编辑中改名并放弃后，焦点回到「完整编辑」按钮。预览像素、源照片、撤销记录和解码、重放、编码计数保持一致。记录位于 `artifacts/test-results/windows-applied-editor-handoff/native.json`。

完整编辑应用时核对当前照片、模板草稿和已生成的预览。Windows 实窗验证同一照片获得更新草稿后，旧设计器不能覆盖新草稿。返回恢复预览和焦点，重新打开并改名后，仅对当前照片写入一条历史。记录见 [完整编辑返回工作台](windows-designer-shell.md#完整编辑返回工作台)。

「查看 EXIF」的信息窗按 Windows 原版 WebView2 显示两列密集表格，宽度上限 450 DIP，高度为客户区的 90%。五组实测涵盖常规、长值、窄窗、多字段和空元数据，所测坐标最大差值约 0.011 DIP。长值可换行或横向滚动，选择复制时保留 EXIF 原始空白。Windows 200% 实窗导入合成 JPEG，核对相机型号、横纵滚动、Esc、遮罩关闭和键盘重开。全程复用同一预览地址及元数据，解码、重放和编码计数保持不变。参照坐标位于 `Watermark.Avalonia.Tests/Fixtures/DesktopPhotoExifBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-photo-exif/validation.json`。

会话恢复卡片按原版位于预览区左上角，最大宽度 520 DIP，使用 24 DIP Phosphor 图标和居中的操作文字。五组 WebView2 回归覆盖宽窄布局、忙碌状态、多个问题和不支持的会话版本。旧按钮和等待中的恢复请求都核对会话，取消放弃后焦点回到原按钮。Windows 200% 缩放实窗将合成会话中的两张素材恢复为一张，并从最近工作台重开同一会话。两张原图的文件哈希保持一致，恢复及重开期间的解码、重放和编码计数保持一致。记录位于 `artifacts/test-results/windows-workspace-recovery/validation.json`。

移除缺失素材或模板效果时，恢复流程重新读取清单和资源，只清理仍缺失的内容，并按保留下来的已应用记录重算历史游标。待重做中缺失的模板资源也会列出，有效模板及裁切记录继续保留。Windows 200% 缩放实窗分别验证缺失照片、已应用模板和待重做模板的恢复。两组会话都能重做保留的裁切再撤销，前后预览哈希与修复前对应画面相同，解码、重放和编码计数保持一致。源照片及图标文件哈希保持一致。记录位于 `artifacts/test-results/windows-recovery-history/validation.json`。

全量门禁捕获了会话恢复收尾时关闭窗口的竞态。确认后若新的工作台仍在打开，窗口记录关闭请求，等恢复结束再执行。回归在新会话发布时触发关闭，验证原会话按确认删除、新会话成功保存及原始照片保留。

「最近工作台」沿用桌面客户区弹层、Phosphor 图标和居中的页脚按钮。旧 Windows 工作台没有对应的独立弹窗。Windows 200% 缩放实窗显示 18 个会话，长列表使用 11 DIP 滚动条。滚动后按 Esc 保持当前会话并将焦点还给「更多」。方向键和回车能打开正常会话，点击和双击分别验证了版本不兼容和素材缺失的恢复提示。浏览及打开这些样本期间，解码、重放和编码计数保持一致，源图和高版本清单的哈希保持一致。回归覆盖连续触发命令只打开一个弹层、空列表、取消及恢复。实窗记录位于 `artifacts/test-results/windows-recent-sessions/validation.json`。

弹窗关闭后若立即再次打开「最近工作台」，请求会等待前一个弹窗清理完毕。重复命令只打开一个弹窗，工作台已切换或关闭时会丢弃过期请求。全量首轮在第二次打开时超时，回归通过在弹窗变为不可见的同一时刻触发两次命令复现。x64 发布实窗连续五轮验证 Esc、快速重开和焦点回到「更多」，会话和处理计数一致。失败回归和实窗记录位于 `artifacts/test-results/windows-multiframe-material-dpi/recent-before-fix.trx` 和 `recent-reopen.json`。

从「最近工作台」选中当前正常会话时，直接返回工作台并将焦点还给「更多」。Windows x64 实窗在 200% 缩放下用回车验证，调色草稿和当前预览保持原样，两张 JPEG 继续导出，首张文件字节不变。返回期间解码、重放、编码和 GPU 上传计数保持一致。回归还覆盖当前会话素材缺失时显示恢复卡片、补回素材之后重新打开同一会话。实窗结果位于 `artifacts/test-results/windows-recent-current-workbench/windows-color.json` 和 `artifacts/test-results/windows-recent-current-workbench/windows-export.json`。

Windows 应用启动沿用旧桌面的会话选择规则，从最近五个可打开的会话中恢复第一个照片工作台。模板设计草稿仍从设计器入口打开。200% 缩放实窗关闭首个进程后自动恢复两张照片、当前选中项和两条编辑历史。恢复、撤销和重做的预览像素哈希分别与保存时的对应状态一致，三次操作的解码、重放和编码计数均为零。只有高版本会话时首次启动创建一个空工作台，第二次启动复用该会话。源照片与高版本清单的哈希保持一致。实窗记录位于 `artifacts/test-results/windows-startup-resume/validation.json`。

启动读取本地设置失败时通过底部 Toast 提示，并继续新建或恢复工作台。Windows x64 自包含发布包在独立数据目录中直接启动，验证了首次创建设置、损坏设置后启动空工作台，以及损坏设置后恢复原工作台。三次均正常关闭且只保留一份工作台清单，损坏设置字节未发生变化。使用发布程序集的 Windows 200% 实窗另验证三组状态下均可导入照片和打开旧版模板。已有会话的原照片和两条历史保留，V1 模板在编辑器内升级为 V2，磁盘源配置哈希一致。记录位于 `artifacts/test-results/windows-workbench-settings-startup/`。

照片勾选状态以会话清单的 `selectedMediaIds` 为准，明确保存的空列表在重新打开后保持为空。缺少该字段时读取兼容素材记录中的勾选状态。Windows 200% 缩放实窗验证了取消两张照片的勾选、关闭进程、重新启动、重做和撤销裁切。当前照片和历史均保留，重新运行的工作台在用户实际导出前没有新增解码、重放或编码。随后只勾选蓝色样本，真实保存服务仅生成一张 600 × 340 JPEG，中心像素与蓝色源图一致。记录位于 `artifacts/test-results/windows-empty-photo-selection/validation.json`。

Windows 启动窗口恢复旧版的「轻影 Litograph」标题、应用图标及工作区居中位置。原版 1280 × 850 DIP 初始尺寸和 900 × 600 DIP 最小尺寸按窗口外框计算，客户区尺寸由当前 DPI 下的系统边框换算得出。200% 缩放下，原版 WPF 与 Avalonia 的外框、客户区坐标逐像素一致。关闭并重新启动后，仍打开同一个含两张照片和裁切历史的会话，加载已缓存的预览时未新增解码、重放或编码。实窗记录位于 `artifacts/test-results/windows-startup-shell/validation.json`。[Windows DPI 窗口尺寸接口](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-adjustwindowrectexfordpi)

Windows 工作台预览区的拖入提示与实际接收共用状态检查。200% 缩放实窗用同窗口的测试拖拽源和 Windows 原生拖放验证两张照片与一个文件夹。照片按拖入顺序进入素材列表，源文件和工作台副本的哈希一致，每张照片各解码和编码一次，整批新增一条历史。裁切时拖入不改变素材和历史，相关处理计数为零。回归同时覆盖文件夹句柄释放和待打开文件流在会话替换时取消。实窗记录位于 `artifacts/test-results/windows-workbench-photo-drop/native-drop.json`。

Windows 系统照片选择器恢复「照片与 RAW」「普通照片」「RAW 照片」三个筛选，普通照片继续支持 WebP。200% 缩放实窗核对了 PNG、JPG 和 CR3 在对应列表中的显示。文件选择器和拖入共用原有导入管道。批次提交前遇到损坏照片、元数据读取失败或会话替换时，清理本批暂存副本、预览代理和 RAW 高精度文件，保留原照片及已有素材。实窗用损坏 JPG 验证底部错误提示和零残留，重试两张合成照片只新增一条历史，每张各解码和编码一次。撤销、重做和重开会话复用同一批文件。记录位于 `artifacts/test-results/windows-photo-import/validation.json`。

素材栏溢出时按原版 Windows WebView2 预留 10 DIP 滚动槽，滚动箭头每次移动 40 DIP。12 张缩略图在 371 DIP 宽时保持两列，372 DIP 起显示三列。内容完全可见时不占用槽位。Windows 200% 缩放实窗验证滚动箭头、拖动滑块、选择第 12 张照片、单独勾选导出，以及把素材栏从 126 拉高至 220 DIP。两档高度下最后一张缩略图的坐标和滚动距离与原版一致，当前预览切换复用了缓存，解码、重放、编码和历史计数保持一致。回归基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopMediaStripOverflowBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-media-strip-overflow/validation.json`。

有照片和模板的工作台在 900、1121 和 1280 DIP 下与完整原版 WebView2 页面逐项对照。每档检查 35 处，包括模板缩略图、有效预览范围、照片卡片和勾选框，最大坐标差为 0.015125 DIP。导出勾选框的键盘焦点采用原版 2 DIP 深色圆角描边及 1 DIP 白边，四条直边采样像素一致，圆角抗锯齿仍有差异。Windows 200% 缩放实窗中，空格和鼠标勾选都保留当前照片、预览和历史。随后切换照片并单独应用模板，只新增一条历史，提交复用已生成的预览。截图与逐项记录位于 `artifacts/test-results/windows-workbench-photo-selection/check-focus-comparison.png` 和 `artifacts/test-results/windows-workbench-photo-selection/validation.json`。

模板侧栏沿用原版 2 DIP 蓝色键盘焦点环和 2 DIP 外偏移。Windows 200% 实窗对照焦点环矩形，最大差异为 0.006 DIP。取消预览、切换照片、撤销和重做时，外圈高亮随当前照片的模板更新，卡片、缩略图和模板库渲染计数保持一致。工作台位图缓存同时核对预览版本和发布地址，避免把上一张照片的位图挂到下一张照片的缓存键。实窗验证两张不同颜色的照片，切换后显示当前照片的实际像素。第二张首次显示只增加一次界面位图解码，返回、撤销和重做复用已有位图，共享渲染的解码、重放和编码计数一致。记录位于 `artifacts/test-results/windows-template-selection/validation.json`。

模板市场在整窗宽度 1040 DIP 及以下使用两行工具栏，1041 DIP 起切为单行。卡片按原版网格分列，保留 4:3 缩略图和可滚动内容。搜索、清除、刷新、推荐和下载状态变化复用同一模板的卡片及已缓存缩略图。收藏入口位于分类和卡片的右键菜单，也可从主窗口的「更多 → 工作台 → 模板收藏」进入。Windows 实窗通过离线市场服务验证了搜索、清除、推荐、收藏、下载和真实本地索引更新，下载的 V2 样本可在模板设计器打开。短列表保留滚动条栏位，长列表恢复上次滚动位置，主动刷新回到顶部。记录位于 `artifacts/test-results/windows-template-market-validation.json`。

离开模板市场时取消浏览查询及未完成的缩略图读取，迟到的失败或收藏登录响应不影响当前页面。通过「模板市场」重新进入时恢复原分类、搜索词和滚动位置，已完成的列表与缩略图复用缓存，未完成的查询重新发起。Windows 200% 缩放实窗使用隔离市场服务验证最新分类和收藏两条取消路径。切到设置及图标与字体后返回，仍显示原 24 张卡片，滚动位置保持 225 DIP。900 DIP 窗宽下，工具栏、搜索框、按钮、图标及卡片与旧版 WebView2 的 136 个已测坐标值一致。记录位于 `artifacts/test-results/windows-market-navigation/validation.json`。

模板市场和收藏随本地模板索引更新「下载」及「已添加」，删除后可再次下载，撤销会更新当前卡片并保留缩略图。已添加模板忽略迟到的下载命令。Windows 200% 缩放实窗通过实际下载和收藏入口验证状态，测试样本的移除与恢复由本地模板服务驱动，回归另从实际删除按钮和 Toast 完成同一流程。两种悬停按钮的四项坐标与旧版 WebView2 一致，13 DIP 图标和文字共用垂直中心。两次下载和一次恢复的 V2 配置 SHA-256 一致，实窗可从「我的模板」打开重新下载的配置。首次安装后的流程复用同一市场缩略图，没有新增本地模板重放或编码。记录位于 `artifacts/test-results/windows-market-local-state/validation.json`。

市场下载在模板库同卷暂存 ZIP，复用模板文档和资源校验后再替换本地目录。Windows 200% 缩放实窗使用隔离服务验证了取消覆盖、网络中断后重试、市场卡片下载状态、本地列表刷新和设计器打开。取消及失败时，原配置 SHA-256 一致。重试成功后可见新模板及包内 Logo，临时目录已清理。回归同时覆盖旧版模板配置逐字节保留、配置缺失或损坏、模板 ID 不一致和下载期间发生的本地修改。实窗记录位于 `artifacts/test-results/windows-market-download/validation.json`。生产下载授权和记录写入仍待集成验收。

下载登记前重新核对本地模板，已发生的编辑冲突会终止登记。登记返回后，落盘前再次确认本地状态，以保留等待期间的编辑。Windows 200% 工作台实窗通过实际 API 客户端和隔离的 HTTP 响应验证取消覆盖、授权拒绝、本地编辑冲突、登记失败和重试成功。覆盖确认按钮内的文字中心为 32 × 18 DIP，提示位于窗口底部居中。成功后，从工作台库进入设计器读回 V2 配置及内嵌 Logo。关闭工作台会取消正在等待的下载请求，保留原配置并清理暂存目录。实窗记录位于 `artifacts/test-results/windows-market-registration/workspace-validation.json` 和 `artifacts/test-results/windows-market-registration/workspace-close-validation.json`。

市场覆盖下载按磁盘配置中的模板 ID 定位目标，登记和落盘前均复核目录与内容。Windows 200% 工作台实窗分别验证了同 ID 模板在下载中和登记等待期间进入归档目录，两组重试都先确认覆盖，再更新原归档目录，并从设计器读回 V2 模板和包内 Logo。默认目录属于其他模板或库中存在多个同 ID 模板时，保留原配置和目录。实窗记录位于 `artifacts/test-results/windows-market-folder-identity/workspace-validation-archive.json` 和 `artifacts/test-results/windows-market-folder-identity/workspace-validation-late.json`。

市场下载和上传覆盖使用原版 Win WebView2 的 420 DIP 客户区确认框。四组基准覆盖窄窗、信息和警告样式。Windows 200% 缩放实窗对照弹框、Phosphor 图标、正文、按钮及居中文字的 7 组矩形，下载和上传的坐标一致。Esc 和遮罩点击保留确认框，Tab 在两个按钮间循环。取消下载回到同一张市场卡片，取消上传回到原表单，预览生成和发布请求均为零。再次确认后，隔离服务收到一份新版本，更新前后本地模板哈希一致。坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopConfirmationBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-market-confirm/validation.json`。

「我的模板」删除使用原版 420 × 132 DIP 警告框，保留原生模态窗口的归属和测试断言。Windows 200% 实窗核对弹框、警告图标、正文、按钮和居中文字，七组坐标与原版一致。取消后焦点返回模板删除按钮。分别通过底部 Toast 和工作台侧栏撤销两次删除，原配置 SHA-256 一致，每次仅重新挂载一次缩略图资源，未新增重放或编码。会话放弃复用同一警告样式，实窗验证取消保留待恢复状态，确认只删除选定会话的暂存数据并打开空工作台，两张源照片的哈希保持一致。记录位于 `artifacts/test-results/windows-library-confirm/validation.json`。

市场卡片悬停和下载淡入淡出使用原版 140ms 曲线。推荐和下载按钮按原版的 8 DIP 模糊采样，采样边界镜像延拓。Windows 200% 缩放实窗验证鼠标进入、退出和键盘焦点，始终使用同一缩略图位图。原版五个时间点、两档缩放的像素回归及实窗采样计数见 `artifacts/test-results/windows-template-market-motion-validation.json`。[CSS 背景滤镜边界](https://drafts.fxtf.org/filter-effects-2/#BackdropFilterProperty)

照片分配弹窗按原版 Windows WebView2 的四组视口实测校正列表留白、长列表 11 DIP 滚动条、Phosphor 手柄和页脚按钮。窄窗空间不足时可以滚动至「生成海报」。Windows 实窗用合成照片验证整行和手柄拖拽、替换、取消与确认。取消时源图读取、渲染和新增历史均为零。确认只渲染和编码一次海报，读取两张最终选定的照片各一次。生成图像左、中、右三区依次为蓝、绿和空槽背景白。坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopPosterAssignmentBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-poster-assignment-window/session.json`。此次 Windows .NET 10 门禁 1828 项通过，零失败、零跳过，win-x64 自包含发布成功。

照片分配拖拽按实际可见的行判断落点。Windows 200% 实窗对照原版 WebView2，滚动列表后拖到页头或页脚松手，两版都保留原顺序。落在可见行时，两版都移动照片。Avalonia 工作台用 12 张合成照片验证，拖动期间源图读取、预览处理和历史变更均为零。确认后合成、编码和历史各新增一次，12 个槽位的中心颜色与列表顺序一致。原版和工作台记录位于 `artifacts/test-results/windows-poster-drop-clip/windows-webview2.json` 和 `artifacts/test-results/windows-poster-drop-clip/windows-workbench.json`。

模板卡片读取期间切换工作模式或照片会结束原请求，切回原照片或原模式后也需重新选择模板。卡片预览读取当前应用范围。同一工作台在海报选图确认期间导入照片后，旧确认只释放两份选图句柄，预览、历史和处理计数保持一致。Windows 200% 缩放实窗使用侧栏卡片、工作模式按钮、照片缩略图和「生成海报」验证。重新发起生成后，两张合成照片各读一次，重放和编码各新增一次，新增一条历史，成片与修改前的正常流程哈希一致。记录位于 `artifacts/test-results/windows-template-launch-owner/comparison.json`。

照片分配后的海报生成支持取消、失败后重试和关闭时等待任务退出。任务取消写入会话，迟到的成片不会进入素材列表或编辑历史。空产物与缺失文件保存为失败。已提交的成片完成落盘后可重开、撤销和重做。Windows 200% 缩放实窗通过真实渲染器验证点击「取消任务」和关闭窗口两条路径，临时照片清理后新进程重开同一会话，无需恢复操作。重试从两张合成照片生成绿、蓝、白三个区域和一条历史，撤销与重做复用成片，解码、重放和编码计数保持一致。记录位于 `artifacts/test-results/windows-poster-job-settlement/validation.json`。

海报和拼图成片由会话保留，预览预算只清理可重建的渲染缓存。Windows 200% 缩放实窗生成一张 120 × 80 海报和一张 340 × 140 拼图，撤销拼图后关闭工作台。隔离会话的预览缓存预算降至 1 字节，临时预览被清理，两份成片的 SHA-256 保持一致。新进程打开同一会话，重做选回原拼图，再次套用模板复用原海报。重开、重做和再次套用没有新增解码、重放或编码。记录位于 `artifacts/test-results/windows-durable-products/validation.json`。

海报成片缓存按生效布局、素材内容和照片 EXIF 判断版本。重复选择内容和 EXIF 一致的照片时复用成片，原路径的固定装饰或默认主图换图时生成新版本。显式清除默认主图的固定画布保留背景，旧版默认照片继续支持从模板目录读取。Windows 200% 缩放实窗从侧栏应用同一模板，在文件路径和时间戳保持一致的条件下生成红、蓝两个 240 × 80 成片。重复应用、撤销，以及新进程重开和重做复用相应像素。记录位于 `artifacts/test-results/windows-poster-resource-identity/validation.json`。

模板库按配置及包内文件内容刷新缩略图。Windows 200% 缩放实窗用同路径、同大小、同修改时间的蓝色素材替换红色素材。再次点击侧栏卡片后，海报和该卡片一起变蓝，相邻卡片继续使用同一份缩略图。受影响的缩略图只重放、编码和发布各一次，重复点击复用成片和缩略图。恢复红色文件后，「我的模板」手动刷新从缓存加载红色缩略图，重开会话也复用已有缩略图和已生成的蓝色成片。记录位于 `artifacts/test-results/windows-template-resource-refresh/validation.json`。

固定共享图标和按 EXIF 品牌自动选择的图标，统一以渲染器实际读取的文件内容计算缩略图、成片、预览和导出的缓存键。Windows 200% 缩放实窗验证同路径、同大小、同修改时间替换品牌图标后，缩略图和成片一起更新。移走品牌文件后，两处都显示模板自带的回退图，相邻卡片继续复用已有缩略图。每种成片只重放和编码各一次。重复应用、撤销、重做和重开会话均复用已有成片。旧缓存随版本刷新，历史成片文件保留原始字节。记录位于 `artifacts/test-results/windows-shared-logo-refresh/validation.json`。

设置页按原版 WebView2 五组视口对齐页头、卡片、复选框、滑条、16 DIP 图标和按钮。980 DIP 使用单栏，981 DIP 起使用双栏。Windows 实窗核对了短窗滚动、点击解释文字切换增强 EXIF、点击滑条并用方向键调节线程、保存落盘和重新进入读回。线程数保留直接键入。键盘聚焦使用 1 DIP 深色外描边，保存按钮的图标和文字位置保持一致。诊断与日志通过「更多 → 工作台 → 诊断与日志」打开。布局坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopSettingsBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-settings-workbench/save-reload-session.json`。

切离「诊断与日志」时取消旧的报告导出。保存窗口仍在关闭期间重新进入时，收尾完成后自动读取新的后端能力与日志。回归验证关闭旧请求期间禁止重复导出、页面最后显示新快照，也验证旧请求迟到的结果不会弹出提示。

Windows x64 实窗在 200% 缩放下使用系统保存对话框验证了取消和保存。导出 JSON 包含原生 ABI 和预览性能记录，测试邮箱、令牌、照片路径和会话 ID 已脱敏。清除本地日志后已导出的报告字节保持一致。导出按钮与 Phosphor 图标的垂直中心均为 29 DIP。返回工作台时仍显示同一份照片和历史，解码、编码及预览地址创建次数保持一致。实窗记录位于 `artifacts/test-results/windows-diagnostics-return/windows-system-picker.json`。

「重置图标库」在同卷暂存、解包并检查内置图片，成功后才替换图标目录。下载失败、损坏包和下载取消保留个人图标，重置期间排队的导入在目录替换结束后保存。Windows 200% 缩放实窗验证取消确认后焦点回到原按钮，下载失败显示底部错误提示，关闭工作台会取消下载并清理暂存目录。使用正式发布包验证 34 个图标的原文件名和字节保持一致，其中 13 个旧 `.png` 文件按实际 JPEG 内容读取。安装后资源列表自动更新，引用自动品牌图标的模板缩略图只重放和编码各一次。实窗和文件校验位于 `artifacts/test-results/windows-logo-reset/validation.json`。

Windows 启动更新沿用旧版按本地年内日序检查的规则，仅在日序能被 3 整除时检查一次。检查和设置页复用 Windows 更新渠道及同一结果。200% 缩放实窗以旧版 WPF 的 300 × 390 DIP 窗口为参照，外框、说明滚动区和三个按钮的测量坐标一致，按钮内容居中。隔离更新服务验证标题栏拖动、最小化后恢复滚动位置、「下次再说」留在工作台和「好的」进入设置。设置页中的「获取版本」发送一次打开链接请求。全段说明文字的内容高度相差 0.68 DIP。实窗记录位于 `artifacts/test-results/windows-startup-update/validation.json`。

登录、注册、找回密码、改密和注销账号使用原版 390 DIP 客户区弹窗。原版 WebView2 五种表单和短窗注册页的尺寸、字段对齐、按钮及 Phosphor 图标位置纳入回归。独立账号窗口和工作台弹窗复用同一表单，继续通过共享服务处理凭据、验证码与注销确认。Windows 实窗在 200% 缩放下验证入口、模式切换、短窗滚动、密码遮蔽、回车提交、底部 Toast 和 Esc 返回。账号请求使用隔离替身。坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopAccountBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-account-workbench/session.json`。

账号提交期间，按钮整体按原版 55% 不透明度合成，文字笔画保留白色。验证码发送中和倒计时期间保持原版的浅蓝底与蓝色文字，按钮禁用。两类按钮使用原版行高和文字居中方式。Windows 200% 缩放实窗对照登录与找回密码的初始、聚焦和等待状态，按钮、关闭图标及邮箱框的 108 个坐标值最大相差 0.0047 DIP。分别预载 400、500、700 字重后，邮箱输入均使用原版的 MiSans Regular，实测样本文字宽度稳定在 114.3 DIP。实窗另验证倒计时及失败后恢复操作。字形边缘仍有像素差异，操作结果沿用底部 Toast。参照入口为 `/desktop-account?interaction=true`，验证使用模拟响应。记录位于 `artifacts/test-results/windows-account-interaction/validation.json`。

账号弹窗的 Tab 从关闭按钮开始，按原版顺序经过字段、协议和操作按钮，Shift+Tab 可反向循环。按钮和复选框使用 2 DIP 深色描边与 1 DIP 白色外缘，描边独立于按钮内容布局。Windows 200% 缩放实窗对照五种表单的 41 个焦点位置，控件和图标相对于关闭按钮的最大坐标差为 0.003125 DIP。描边的水平边缘仍有亚像素差异。桌面回归另验证 Esc 把焦点还给弹窗入口。记录位于 `artifacts/test-results/windows-account-focus/validation.json`。

注册卡片沿用原版最高 90% 的居中布局。完整卡片能放进客户区时，允许卡片继续向下延展，滚轮和 Tab 保持卡片位置。Windows 200% 缩放实窗对照 11 种高度，7 组完整卡片的页脚按钮坐标最大相差 0.0046875 DIP。其余 4 组保留原生滚轮和 Tab 自动滚动，末项焦点描边完整可见。11 组均实际点击页脚返回登录。记录位于 `artifacts/test-results/windows-account-viewport/validation.json`。

尺寸缩小时，账号弹窗在布局后滚动到当前聚焦控件，并为按钮描边和输入框外晕留出空间。Windows 200% 缩放工作台实窗用合成照片验证了 625、600、610、600、625 DIP 的连续调整。两次缩窗都能完整显示当前页脚和焦点描边，放大后恢复原位。再次缩窗后可点击返回登录，再按 Esc 关闭。会话预览地址及解码、编码和 URL 创建次数保持一致。桌面回归另覆盖 480 DIP 下的页脚，以及已有足够空间的邮箱输入框。记录位于 `artifacts/test-results/windows-account-resize-focus/validation.json`。

开通和续费会员使用原版 720 DIP 客户区弹窗。原版 Windows WebView2 的初始、选中、创建中、待支付、窄窗和短窗六组实测覆盖套餐、按钮、图标、文字居中和订单信息。窄窗的滚动区域按原版卡片宽度显示，覆盖原版外框右侧 20 DIP 的内容。短窗可滚动至会员协议，协议链接的点击范围覆盖整行行高。Windows 实窗在 200% 缩放下从账户菜单进入，使用离线服务验证季度套餐只创建一笔合成订单、创建期间关闭保护、支付协议、重新打开支付页、轮询成功、底部 Toast 和轻影账号续费入口更新。浏览器打开失败时保留已创建的订单和支付链接，账号切换后丢弃旧请求结果。验证使用隔离服务，实际支付服务的集成验收仍待进行。坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopMembershipBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-membership-workbench/session.json`。

支付页打开失败时，桌面弹窗显示已创建的订单。重新打开同一订单后自动恢复状态查询，已结束的订单仍保留终态。Windows 200% 实窗通过共享支付服务和本机 HTTP 响应验证了创建、查询及会员状态刷新。其中两次打开失败均复用同一订单，成功打开后自动查询两次并刷新账号一次，弹窗关闭，账号菜单显示「续费会员」。请求参数及记录位于 `artifacts/test-results/windows-membership-recover-checkout/validation.json`。

关闭 Windows 会员弹窗会取消应用对订单状态查询的等待。Windows 200% 实窗在旧查询延迟近 46 秒时关闭弹窗，从账号菜单重新打开并创建、查询新模拟订单。旧订单成功回执到达后，新弹窗继续显示等待支付，账号刷新次数为 0。连接上的旧只读请求可自行结束。回归使用共享支付网关和本机 HTTP 服务，核对重新打开前后的订单及账号状态。记录位于 `artifacts/test-results/windows-membership-cancel-slow-read/validation.json`。

Windows 刷新账号时记录发起请求的账号和本地凭据版本。退出登录、重新登录和注册后的状态更新与保存凭据使用同一同步入口。响应返回时，只有仍归属于当前账号的刷新可更新内存和界面。Windows 200% 实窗发起延迟 22 秒的本机 HTTP 刷新，随后从账号菜单退出登录。旧账号的成功响应送达后，内存仍为退出状态，凭据保持清空，工作台可打开登录表单。五项回归覆盖退出、切换、取消及正常刷新和启动恢复。记录位于 `artifacts/test-results/windows-account-refresh-race/validation.json`。

运营看板使用原版的固定页头和单一主滚动区，980 DIP 及以下展示两列数据卡片，981 DIP 起展示四列。原版 Windows WebView2 的十二组回归覆盖日期输入、Phosphor 图标、图表、首屏加载、错误和刷新中布局。Windows 200% 缩放实窗使用离线数据验证近七天、自定义日期、页头刷新、返回时取消查询及热门模板表横向滚动。概览、流量、内容和商业四个模块复用同一份查询结果。两个授权账号之间切换会立即清除旧数据并取消在途请求。停用隐藏的设置、多帧和看板进度动画后，滚动停稳的 2 秒内没有新增页头模糊绘制。坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopAdminDashboardBrowserBaseline.json`，实窗和计时记录位于 `artifacts/test-results/windows-admin-workbench/`。

看板日期弹窗根据原版 Windows WebView2 的实窗测量实现 218 × 281 DIP 面板、周一开头的 28 DIP 日期格、年份和月份选择、清除及今天按钮。未编辑时显示 `yyyy/MM/dd`，键入时沿用 `yyyy-MM-dd`。键盘浏览只预览日期，Esc 取消预览，提交有效日期后查询一次。清空日期时保留上一份有效统计并显示字段校验。Windows 200% 缩放实窗使用离线数据验证起始日期的月份切换和选择、结束日期的清除和今天按钮。原版截图、验收截图和查询序列位于 `artifacts/test-results/windows-admin-calendar/`。

「我的模板」上传入口使用按原版 Windows WebView2 实测对齐的 420 DIP 客户区弹窗。四个 40 DIP 输入框、Phosphor 关闭图标、授权复选框、36 DIP 页脚按钮和提交进度保留原版布局。短窗可滚动到授权和操作按钮。模板发布继续复用共享市场服务，包含已有发布信息回填、标签规范化和覆盖确认。上传期间保留关闭保护，失败使用底部 Toast 并保留可重试表单。Windows 200% 缩放实窗使用离线服务验证授权、上传中 Esc、失败后重试、成功后焦点恢复以及短窗取消无请求。截图与请求序列位于 `artifacts/test-results/windows-template-upload/`。实际市场发布仍需集成验收。

正式上传流程先确认归属和云端版本，再从所选本地配置构建独立 V2 包。市场名称和版本写入发布副本，原模板文件、字体和图片保留。打包复用模板存储，只包含模板引用的资源。市场 JPEG 使用现有渲染入口，相同版本重试复用缓存；上传终态均释放临时包。Windows 200% 实窗走共享发布流程，使用替身接收预览和 ZIP，验证失败后保留表单、重试后的成功反馈和焦点恢复。两次上传请求共生成一次预览，预览哈希一致，本地配置哈希保持一致。

同一 Windows 工作台已连接生产市场验证推荐列表、关键词搜索和缩略图。隔离回归检查生产 HTTP 请求格式、归属错误、预览上传失败、元数据接口错误和 V2 字体、图标回读。记录位于 `artifacts/test-results/windows-market-publication/validation.json`。生产市场写入仍需使用获准发布测试模板的账号验收。

会员与上传弹窗的 Tab 和 Shift+Tab 现按原版的可用操作顺序循环。短窗随焦点滚动，会员套餐使用 2 DIP 深色内描边，协议链接保留蓝色外描边，上传授权复选框使用 40 DIP 焦点底纹。Windows 200% 缩放实窗对照 625 和 480 DIP 两种高度，所测会员控件相对卡片的最大坐标差为 0.00521 DIP，上传控件的所测矩形坐标一致。滚轮移动已聚焦的会员套餐时，描边随滚动视区裁切。实测回车打开模拟会员协议，键盘输入 7 点并勾选授权后只发出一次模拟上传。原版 Masa 的禁用按钮可取得焦点，原生跳过禁用按钮，操作可用后重新纳入顺序。记录位于 `artifacts/test-results/windows-membership-upload-keyboard/validation.json`。

新建模板和照片顺序弹窗已恢复 Tab 导航。画布策略和比例沿用共享下拉组件，键盘可访问选项、选择后回到触发按钮，并用 Esc 关闭已打开的下拉框。照片换序和取消替换后保留原槽位的焦点，短窗跟随滚动。Windows 200% 缩放实窗在 625 和 480 DIP 下核对了字段、按钮、图标和焦点配色，照片顺序弹窗各控件的最大坐标差为 0.006563 DIP。两组用键盘保存并读回 3375 × 6000 的无主图 V2 模板，严格校验通过，共享渲染器输出 608 × 1080 预览。两组照片用空格换序并用鼠标拖回，替换只调用一次模拟选择器，导航和换序期间均未读取照片。记录位于 `artifacts/test-results/windows-creation-keyboard/validation.json`。

文字内容编辑弹窗从「取消」「完成」进入原有 Tab 顺序，Shift+Tab 在弹窗内循环。短窗将被遮挡的控件滚入可见区域，480 DIP 高时首次聚焦「下移片段」的滚动距离与原版同为 133 DIP。按钮焦点环独立于内容布局，保持原标题按钮宽度、文字选区配色和 Phosphor 图标居中。Windows 200% 缩放实窗对照了两个宽窗的 32 个焦点位置，最大控件坐标差小于 0.01 DIP，字形边缘仍有差异。720 × 480 DIP 实窗另验证打开紧凑字段库、Tab 进入分类、Esc 返回。两次取消不产生合成和历史，确认增加一次合成及一条历史，均不新增解码和编码。保存后读回 V2 固定文字及 Model 片段，用两组机型与缺失 EXIF 渲染 1080 × 720 预览。严格校验副本移除三个旧版节点字段并包含字体资源，在各组元数据下均与应用保存配置的输出字节一致。记录位于 `artifacts/test-results/windows-text-content-keyboard/validation.json`。

「片段后」展开时，Tab 依次进入「自动空格」「紧密连接」「换行」和搜索，Shift+Tab 可返回选项。Esc 关闭下拉框并恢复按钮焦点，回车提交草稿选项。Windows 200% 缩放实窗在 625 和 480 DIP 高度核对选项、文字和 Phosphor 勾选图标，相对坐标差小于 0.003 DIP，深色描边保留了滚动区顶部留白。用键盘选中「紧密连接」后取消时不写入历史或重绘，选中「换行」后确认时增加一条历史及一次合成，均不新增解码或编码。保存后读回 V2 换行和 Model 片段，两组机型与缺失 EXIF 均产生预期的 1080 × 720 预览。独立严格校验副本在三组元数据下与应用保存配置的渲染字节一致。记录位于 `artifacts/test-results/windows-text-separator-keyboard/validation.json`。

文字编辑器的下拉框始终在触发按钮下方 5 DIP 展开，并随编辑区滚动和裁切。部分可见的焦点字段滚到最近边缘，完全不可见时滚向视区中央。Windows 200% 缩放实窗对照 982 × 625、982 × 480、720 × 480 DIP，三个窗口各检查五个焦点位置，弹层、控件、文字和勾选图标的最大绝对坐标差小于 0.002 DIP。实测展开期间在 982 与 720 DIP 之间调整宽度，滚轮让编辑区从 2.5 滚到 73.5 DIP，再点击「紧密连接」。取消不产生历史或合成，键盘选中「换行」并确认时增加一次合成及一条历史。保存读回和三组 EXIF 预览通过，独立严格校验副本与同组原始配置的输出字节一致。记录位于 `artifacts/test-results/windows-text-choice-placement/validation.json`。

多帧高级设置的「对齐」和「合成算法」复用文字编辑器的弹层定位与焦点滚动。Tab 和 Shift+Tab 按原版顺序遍历选项与下一个字段。列表在按钮下方 5 DIP 展开，随侧栏滚动并裁切。键盘焦点保留手动设置的横向滚动位置，重开列表时恢复到左端。Windows 200% 缩放实窗在 340 × 820、340 × 480、310 × 400 DIP 下对照触发按钮、弹层、选项、文字与勾选图标，最大坐标差为 0.046875 DIP。三档均验证展开期间缩窗、滚轮后点击选项。原生 Esc 关闭列表并恢复触发按钮焦点，键盘浏览和取消不会修改配置。

再次选择当前算法会跟随原版关闭自动算法。Windows 工作台实窗用键盘选中「变亮」，保存后从会话清单读回手动配置，图像历史和处理计数均未变。实窗记录与对照图位于 `artifacts/test-results/windows-multiframe-choices/`。

多帧下拉与侧栏沿用原版 10 DIP 滚动条、6 DIP 圆角滑块和实心箭头。素材列表沿用 11 DIP 无箭头滚动条和 7 DIP 浅灰滑块。绘制按设备像素对齐，保留原生拖动命中范围。340 × 480 DIP、200% 缩放实窗中，三处滚动条采样区域分别有 98.8%、99.3%、98.8% 的 RGB 像素一致，箭头和圆角边缘仍有渲染差异。下拉箭头与拖动经过相同的 0 → 12 → 0 DIP 滚动位置，侧栏向下箭头按下时滚动 40 DIP。滚轮可单独滚动素材列表。三档窗口的下拉键盘遍历、选项坐标与保存读回均已复测。记录位于 `artifacts/test-results/windows-multiframe-scrollbars/scrollbar-validation.json`。

多帧素材角色的 Light 和 Dark 共用圆角外框，内侧接缝保持直角，焦点描边在组内裁切。「参考」独立使用原版 7 DIP 圆角和焦点描边。三种窗口尺寸的 Windows 200% 实窗对照检测了九个键盘和鼠标状态，行、按钮和文字框的最大坐标差为 0.0083125 DIP，选中文字的首尾像素行一致。圆角和描边边缘仍有渲染差异。工作台用三张测试照片验证 Tab、空格改选 Dark 和设置参考照片，保存后从会话清单读回相同角色，再取消一次未保存的 Light 改动。全过程复用当前预览，解码、编码、位图读取和图像历史计数一致。记录位于 `artifacts/test-results/windows-multiframe-roles/role-validation.json`。

多帧高级数值框沿用原版的 36 DIP 高度、文字居中和 2 DIP 深色焦点描边。方向键立即提交，输入与聚焦滚轮在失焦时提交，回车保留待提交内容。Sigma High 输入 9.2 后失焦时限制为 8，迭代输入非整数 2.5 时保留字段内容和原配置。Windows 200% 缩放实窗对照的 18 个步骤中，字段值、焦点与变更次数一致，三组字段矩形最大坐标差为 0.003125 DIP，文字和描边仍有抗锯齿差异。工作台保存并读回 2.4、8 和 4，取消未保存改动后恢复原值。过程复用已有预览，解码、编码、位图读取和图像历史计数一致。对照图和记录位于 `artifacts/test-results/windows-multiframe-numbers/number-comparison.png` 和 `artifacts/test-results/windows-multiframe-numbers/number-validation.json`。

多帧高级设置的曝光归一化、坏点修复和有效区域自动裁切复选框支持点击整行。按住文字或行尾时清除焦点，松手时切换选中并聚焦，从行尾拖离后松手可取消。直接按下勾选框会立即聚焦。回车显示键盘焦点环，空格切换选中，Tab 前往下一项。Windows 200% 缩放实窗使用 WebView2 原版和 x64 发布包对照 24 个状态，焦点、选中值、变更次数和滚动位置一致，行、勾选框及标签的 864 个坐标值最大差异为 0.003125 DIP。勾选线采用 2.08 DIP 笔画，白色实色像素由 82 降到 73，原版为 72。颜色采样一致，文字与边缘有抗锯齿差异。工作台实窗验证保存、会话读回和取消，预览、图像处理及历史计数一致。对照记录和截图位于 `artifacts/test-results/windows-multiframe-check-focus/validation.json` 和 `artifacts/test-results/windows-multiframe-check-focus/check-comparison.png`。[Chromium 勾选框绘制源码](https://chromium.googlesource.com/chromium/src/+/refs/heads/main/ui/native_theme/native_theme_base.cc#645)

Windows 多帧面板的正文、数值框和页脚采用原版 WebView2 实屏测得的灰度抗锯齿，素材名称和角色按钮沿用实测的子像素绘制。15 处实屏样本中，三个复选框标签的字宽与原版一致，字缘的平均最大 RGB 色道差由 7.21–8.38 降至 2.84–3.66，素材名称和两个角色按钮的采样像素与修改前一致。「应用合成」按钮去除了彩色字缘，笔画像素的平均最大 RGB 色道差从 12.41 增至 13.77。x64 发布实窗复测 24 个交互状态，并验证保存、读回和取消复用预览且图像处理计数一致。对照记录位于 `artifacts/test-results/windows-multiframe-text/validation.json` 和 `artifacts/test-results/windows-multiframe-text/text-comparison.png`。

多帧说明沿用原版的中文引号断行位置。原生按现有字形宽度排版，将引号类别用于计算换行，显示、无障碍和业务文案均保留原字。Windows 200% 缩放下，260–600 DIP 侧栏的 24 次宽度变化中，x64 发布实窗与 WebView2 每行文字完全一致，修复 9 次提前换行或末行缺失。说明的矩形最大差异为 0.004688 DIP，仍使用 12 DIP 字号和 17.4 DIP 行高。540 DIP 下两次 Avalonia 的说明区像素逐字节一致。工作台实窗复测配置保存、读回和取消，复用预览且图像处理计数一致。证据位于 `artifacts/test-results/windows-multiframe-quote-wrap/validation.json` 和 `artifacts/test-results/windows-multiframe-quote-wrap/wrap-comparison.png`。旧版引号断行探针记录位于 `artifacts/test-results/windows-multiframe-text/linebreak-positions.json`。[Unicode 断行规则](https://www.unicode.org/reports/tr14/#LB19)

多帧页脚两颗按钮绘制时保留原版 1.25 DIP 文字左内边距。Avalonia 的默认绘制会在 125% 缩放时将该内边距取为 1.6 DIP，在 200% 时取为 1 DIP。当前沿用原版按钮尺寸、文字居中和 MiSans Medium 字形，每字间距 14 DIP。Windows x64 发布实窗在 200% 缩放、310 与 340 DIP 侧栏对照常态、键盘聚焦、悬停、按下和禁用共 48 个按钮状态。修正后全部缩小了字形像素差异，启用状态下两颗按钮的平均最大 RGB 色道差由 12.54、11.70 降至 5.22、4.67。独立窗口验证 100% 到 200% 五档缩放的绘制内边距，与 WebView2 控制器实际渲染缩放及 DevTools 模拟分别对照。分数 DPI 下仍有滚动区域坐标和字形边缘差异。工作台实窗复测键盘预览、鼠标重复预览、应用和禁用，保留代理重用、16 位母版及原图哈希。对照图和记录位于 `artifacts/test-results/windows-multiframe-fractional-padding/`。[Avalonia TextBlock 绘制入口](https://github.com/AvaloniaUI/Avalonia/blob/11.3.23/src/Avalonia.Controls/TextBlock.cs#L540)

Windows 多帧侧栏按原版预留细滚动条的整物理像素宽度。125% 时为 13 像素，175% 时为 18 像素。x64 发布实窗在两档侧栏宽度完成 14 次 DPI 状态核对，滚动条宽度与 WebView2 最大相差 0.000009 DIP，两颗页脚按钮的横坐标最大相差 0.010002 DIP，纵坐标最大相差 0.479 DIP。切换 DPI 时外层侧栏和素材列表各自保留滚动位置。窗口增高后外层滚动条隐藏并释放空间，缩短后恢复。125%、175% 下实窗点按箭头及拖动滑块时，只有外层侧栏滚动，草稿不变。工作台复测代理预览复用及 16 位母版。原版四档窗口和五档 DPI 的测量位于 `artifacts/test-results/windows-multiframe-fractional-padding/scrollbar-reference.json`，发布版的对照图和记录位于 `artifacts/test-results/windows-multiframe-scrollbar-dpi/`。

多帧素材列表使用原版的物理像素宽度。11 DIP 滚动条和 1 DIP 边框向下取整，滑块命中宽度随滚动条调整。角色组内按钮和「参考」垂直居中，末行无分隔线。x64 发布实窗在两档侧栏、五档缩放下对照 140 个素材行，行高、行宽及角色组相对行右缘分别最大相差 0.000004、0.011 和 0.017 DIP。125% 和 175% 下，拖动素材滑块仅改变素材列表滚动位置。在工作台用键盘选 Dark 和参考照后保存并读回，再用鼠标改回 Light 并取消，恢复已保存的角色和参考照，预览、历史及处理计数一致。正式 x64 程序在隔离数据目录两次正常启动、关闭，第二次恢复同一会话。测试报告、截图及启动记录位于 `artifacts/test-results/windows-multiframe-material-dpi/`。

导出侧栏和结果列表的滚动条占用与原版相同的物理像素宽度，滑块和外层箭头的命中宽度随缩放调整。侧栏、面板和结果行边框按原版取整，固定操作区的裁剪随面板边框更新。x64 发布实窗用完整桌面视口、310 与 340 DIP 侧栏在 100%、125%、150%、175%、200% 下对照了 80 个结果行。125% 下两条滚动条均为 13 个物理像素。行高最大差异小于 0.000004 DIP，图标相对行中心最大差异小于 0.00005 DIP。按实际视口宽度核对，行宽最大差异小于 0.00001 DIP。

125% 和 175% 下，实窗拖动两条滑块时各自只改变对应的滚动位置。工作台实际导出八张照片并仅重试两张失败照片，重试前后列表停在 40 DIP，解码、编码和预览地址创建的计数一致。校验包含实际保存名、尺寸、源文件哈希和先前导出的文件哈希。对照截图、两档工作台结果和验证报告位于 `artifacts/test-results/windows-export-fractional-dpi/`。

导出设置区的卡片、选项及输入框边框也按原版对齐物理像素，摘要渐变随边框更新。Windows x64 实窗对照 310、340 DIP 侧栏、五档 DPI 及常规结果、自定义尺寸与目录、进行中、待应用四种状态，共 40 组和 1310 个控件位置及尺寸样本。设置卡片、按钮图标和输入框的垂直几何最大差异小于 0.00011 DIP。外层连续布局的滚动范围最大差异小于 0.00011 DIP，原版的 `scrollHeight` 按整数报告，最大读数差为 0.45 DIP。对照及测量位于 `artifacts/test-results/windows-export-section-dpi/`。

JPEG 质量使用连续渐变滑轨，滑块沿用原版 15 DIP 直径、垂直位置及悬停、按下和键盘焦点阴影。Windows x64 实窗以 340 DIP 侧栏对照 WebView2，100% 到 200% 五档缩放中，滑轨和滑块中心的最大差异从 2 个物理像素减至 0.5 个，边缘渲染仍有差异。原有数值回归增加了五档缩放的居中断言，并核对输入框、方向键和拖动对数值、草稿及滑轨填充的同步。前后测量分别位于 `artifacts/test-results/windows-export-quality-rail-dpi-diagnostic/quality-rail-diagnostic.json` 和 `artifacts/test-results/windows-export-quality-rail-dpi-fix/quality-rail-diagnostic.json`。125% 和 175% 发布版工作台复测确认键鼠编辑未增加预览处理，三种格式共六次实际导出的成片哈希与此前一致。记录位于 `artifacts/test-results/windows-export-quality-rail-dpi-fix/export-validation.json`。

JPEG 质量滑轨的 Page Up 和 Page Down 每次调节 4 点，方向键每次调节 1 点，Home 和 End 到达两端。点击轨道直接跳到对应质量并保留键盘焦点。Windows 100% 到 200% 五档缩放下，70 个状态的质量值和焦点与 WebView2 一致。Avalonia 的输入框、草稿和填充随质量同步，继续向已到达的边界调节不会重复提交，侧栏滚动位置保持不变。逐项记录位于 `artifacts/test-results/windows-export-quality-keyboard/validation.json`。

125% 和 175% 下的发布版工作台验证了两个数字输入框的垂直居中、焦点、方向键和滚轮编辑。调整设置不增加图像处理调用。两档 DPI 各实际写出 1234 × 740 PNG 16、1920 × 1152 JPEG 和原尺寸 2500 × 1500 TIFF 16。复核了位深、保存目录、源图哈希及两档 DPI 的成片哈希。记录位于 `artifacts/test-results/windows-export-section-dpi/export-validation.json`。

多帧「高级设置」的整行可点击，空格和回车切换展开状态，键盘焦点保留在标题。即使侧栏已滚到底部，展开时也保持当前滚动位置。展开后 Tab 进入「对齐」，收起后 Tab 跳到「预览合成」。收起时关闭下拉列表，合成期间仍可查看设置。Windows 200% 实窗对照三档窗口的 33 个状态，标题、控件和设置区域的最大坐标差为 0.046875 DIP。展开和收起三角形的实色像素范围一致，字形和边缘仍有抗锯齿差异。工作台从多帧切到预设并返回后，设置恢复收起，侧栏回到顶部，已保存的 2.4、7.1 和 4 保持不变，预览、历史和处理计数一致。对照图和记录位于 `artifacts/test-results/windows-multiframe-disclosure/disclosure-comparison.png` 和 `artifacts/test-results/windows-multiframe-disclosure/disclosure-validation.json`。

「星轨」和「银河堆栈」卡片沿用原版的 8 DIP 圆角、深色键盘焦点描边、1 DIP 蓝色选中外沿和 120 毫秒颜色过渡。卡片选中时仍能显示悬停配色，按下保持原亮度。Windows 200% 实窗在三档窗口中对照 27 个状态，标题、说明和卡片坐标的最大差值为 0.003125 DIP，432 个直边采样像素一致，圆角与文字仍有抗锯齿差异。工作台实窗验证键盘和整行点击切换到相应默认参数，保留照片角色。保存星轨后读回配置，再取消银河堆栈草稿时恢复星轨。期间预览、图像处理与历史计数一致。对照图和记录位于 `artifacts/test-results/windows-multiframe-modes/mode-comparison.png` 和 `artifacts/test-results/windows-multiframe-modes/mode-validation.json`。

多帧页脚的「预览合成」和「应用合成」复用桌面波纹反馈，采用原版的 12% 键盘焦点底纹、4% 悬停底纹和应用按钮按下阴影。鼠标点击后清除按钮焦点，键盘触发保留焦点。合成处理中或素材不足时，整颗按钮按 38% 不透明度合成，应用按钮隐藏阴影，并跳过原生键盘激活。Windows 200% 实窗对照两档侧栏的 22 个可用状态和两个禁用常态，按钮矩形与文字中心的最大差值为 0.046875 DIP，稳定内侧采样的 RGB 值一致。阴影浓度、字形和圆角边缘仍有渲染差异。工作台实窗通过空格预览、鼠标重复预览和回车应用验证 1600 × 1000 代理图及 1920 × 1200 的 16 位母版。重复预览复用同一代理和位图，应用增加一条历史，原素材哈希一致，素材不足时未启动命令。对照图和记录位于 `artifacts/test-results/windows-multiframe-footer/footer-comparison.png` 和 `artifacts/test-results/windows-multiframe-footer/footer-validation.json`。

多帧「处理中」进度条沿用原版 6 DIP 高度、4 DIP 圆角和 2200 毫秒循环。短段先扫过，长段从 60% 位置开始，沿用原版缓动。Windows 200% 缩放下在 310 和 340 DIP 两档侧栏对照 30 组同一时刻的画面。轨道与前景实色一致，轨道最大位置差为 0.046875 DIP，扫过边缘最大相差 1 个物理像素，圆角和移动边缘的抗锯齿仍有差异。工作台实窗确认预览和应用开始时进度条启动，完成及取消时消失。命中缓存的重复预览复用同一代理图和位图，未启动动画。取消保留已发布的 16 位母版、预览和历史，两次应用前后源照片哈希一致。隐藏多帧侧栏会停止动画，处理中更换阶段文字保持当前动画位置。对照图和记录位于 `artifacts/test-results/windows-multiframe-progress/`。

工作台「更多」菜单按原版对齐 192.633 DIP 内容宽度、40 DIP 行、左侧标签、右侧 24 DIP Phosphor 图标、分隔线及三层阴影。菜单溢出时单独预留 11 DIP 滚动条，底部保留已有工作台命令。安卓版二维码使用 300 DIP 工作台客户区弹窗，短窗保留原版 90% 高度上限和滚动条。Windows 200% 实窗加载正式 400 × 400 像素二维码。常规窗口和短窗中，两组二维码截图区域的 RGB 像素均与原版相同。短窗滚动 75 DIP 前后使用同一位图，Esc 和点击遮罩均将焦点还给「更多」。关闭时取消加载并释放位图，关闭工作台前等待迟到的加载结果。参照截图、DOM 坐标、像素对照和实窗记录位于 `artifacts/test-results/windows-common-image/`。

工作台「历史」菜单按原版 Windows WebView2 对齐 220 DIP 内容宽度、50 DIP 行高、24 DIP Phosphor 图标、两行文字和阴影。菜单从各自工具栏「历史」按钮左沿展开。工具栏校正后，982 DIP 客户区中的菜单左沿均位于 678 DIP。两边菜单均从客户区纵坐标 36 DIP 展开，长列表增加 11 DIP 滚动条。原生滚动区限定在实际可见客户区，360 DIP 高的窗口滚到底可完整看到最早记录及其时间。Windows 200% 实窗用合成照片验证了方向键和回车恢复裁剪、Esc 还原焦点、拖动滚动条、点击最早记录及重开保留滚动位置。打开、浏览和滚动期间预览 URL 与处理计数一致，切换已缓存的记录不新增解码、重放或编码。原版 DOM、实窗记录和逐行坐标对照位于 `artifacts/test-results/windows-desktop-history/`。

「历史」菜单恢复记录时核对发起时的工作台、照片、模式、历史记录和模板预览。Windows 200% 缩放实窗按回车选择历史记录，并分别在等待模板预览和工作台命令期间替换同一照片的模板。两条旧请求均保留新预览及草稿，历史游标保持原位。再次选择历史后，工作台先标记预览处理中，再恢复已缓存的裁切像素，源图哈希和解码、重放、编码次数保持一致。历史行保留 220 × 50 DIP。记录位于 `artifacts/test-results/windows-template-history-owner/comparison.json`。

移除最后一张照片或撤销首次导入时，工作台随素材变更清空预览，并释放当次照片的预览、原图和缩略图地址。延迟返回的原图对比请求在撤销后仍会失效。Windows 200% 缩放实窗使用键盘验证首次导入的撤销重做、原图对比期间移除，以及恢复后再次移除。三次空状态的导入按钮坐标均与初始空工作台一致，照片预览地址均为零。恢复裁切和重做导入复用缓存像素，解码、重放、编码和位图读取次数保持一致，已保存的会话历史及原图哈希一致。截图和记录位于 `artifacts/test-results/windows-empty-workspace-preview/`。

主工作台工具栏使用原版 44 DIP 外壳、28 DIP 按钮、16 DIP 单图标及 18 DIP 图文按钮图标。导出回到原版紫色、圆角和三层阴影。Windows WebView2 和原生实窗在 200% 缩放下对照了 900、982、1280 DIP 客户区宽度及空工作台、匿名、登录、调色和多帧五组状态。按钮和图标的坐标一致。模式标题行的坐标误差至多 0.235 DIP，「登录」文字框的横坐标误差为 0.531 DIP。固定对比及移除选中图片位于「更多 → 工作台」，取消任务在可取消时出现，右侧按钮坐标保持一致。实际鼠标点击子菜单可切换裁剪预览与原图，解码、重放和编码计数一致。回归通过共享控制器验证移除后的撤销和取消导出后的再次导出。坐标和实窗序列位于 `artifacts/test-results/windows-workspace-toolbar/`。

空工作台在 Windows 200% 缩放下，与原版 `MainViewOSX` 完整页面对照了 900、1120、1121 和 1280 DIP 客户区。每档测量 25 处区域和控件，覆盖 1120 DIP 分栏断点、工具栏按钮及图标、侧栏搜索框、空预览、素材区和属性卡片，坐标最大相差 0.0125 DIP。「搜索模板」的 319 个实色像素与原版一致，聚焦时位置和颜色保持一致，字缘仍有抗锯齿差异。素材区分隔条沿用原版仅鼠标拖动的操作，Tab 经过该区域时不会停在分隔条。实窗拖到 180 DIP 时，手柄和素材区一起移动，没有新增解码、重放或编码。截图和逐项记录位于 `artifacts/test-results/windows-workbench-composition/overview-comparison.png` 和 `artifacts/test-results/windows-workbench-composition/validation.json`。

主工具栏文字复测校正了游客「登录」字样的横向位置，以及两行模式文字在 1.1 倍行高内的字形位置。多帧副标题使用实际字形的小数宽度。Windows WebView2 和原生实窗在 200% 缩放下重新核对五组状态，「登录」文字框、按钮和图标矩形一致，标题和副标题矩形最大差值为 0.005625 DIP。两行文字的首个深色像素行一致，字形边缘仍有像素差异。实际 Tab、回车、Esc 验证账号菜单和焦点恢复，随后切到多帧仍复用原预览，解码、重放和编码计数保持一致。记录位于 `artifacts/test-results/windows-toolbar-captions/validation.json`。

Windows 常规字重映射使用按字重隔离的系统字形缓存。预先测量粗体后，「统一海报模板」的深色像素从 894 恢复为原版的 716，深色像素位置一致，边缘 RGB 通道最大差从 93 降到 6。新版在分别预载 400、500 和 700 字重后得到相同的副标题像素。五组 Windows 200% 实窗覆盖标准、空工作台、已登录、调色和多帧，标题和登录文字的部分字形边缘仍有差异。实窗打开账号菜单、Esc 恢复焦点并切换调色与多帧，预览地址和解码、重放、编码计数一致。独立进程回归比较副标题位图和布局宽度。记录位于 `artifacts/test-results/windows-toolbar-glyphs/validation.json`。

Windows 200% 缩放实窗逐项对照了主工具栏七个按钮的 Tab 焦点。圆角为 7 DIP，使用 12% 的前景色底纹，鼠标悬停使用 4%。导出聚焦时在紫色上叠加白色，按钮、图标和文字坐标保持稳定。回归覆盖空工作台跳过禁用的撤销、重做和历史按钮。实窗以回车打开账号菜单，按 Esc 关闭并将键盘焦点及底纹还给「登录」。整个序列复用原预览，解码、重放和编码计数保持一致。坐标和实窗序列位于 `artifacts/test-results/windows-workspace-toolbar-focus/validation.json`。

工作台左侧四个模式按钮使用原版 8 DIP 圆角、12% 键盘焦点底纹、4% 悬停底纹和鼠标、键盘波纹。900 × 640 DIP 客户区的 Windows 200% 缩放实窗对照了按钮、底纹、Phosphor 图标和居中文字，16 组矩形坐标一致。实测鼠标进入多帧、空格进入调色、回车恢复预设，再用空格进入裁切并按 Esc 取消。整个序列复用当前照片和原预览地址，历史、解码、重放和编码计数一致。坐标和实窗序列位于 `artifacts/test-results/windows-workspace-mode-rail/validation.json`。

调色侧栏的操作按钮和风格按钮使用原版 12% 键盘焦点底纹、4% 悬停底纹与鼠标、键盘波纹。参考图卡片保留 1 DIP 深色外描边，多帧素材行使用向外偏移 1 DIP 的 2 DIP 外描边。Windows 200% 缩放实窗验证了描边两侧的实际像素、鼠标导入一次参考图、空格选中调色风格，以及取消一个合成帧后重新进入多帧仍能恢复已保存角色。多帧聚焦和勾选复用当前预览，历史和处理计数保持一致。四处实测焦点按钮的最大坐标差为 0.009375 DIP。基准和实窗记录位于 `Watermark.Avalonia.Tests/Fixtures/DesktopSidebarInteractionBrowserBaseline.json` 和 `artifacts/test-results/windows-workspace-sidebar-interaction/validation.json`。

导出面板的 12 组原版浏览器坐标回归覆盖常规、窄窗、滚动、自定义尺寸、目录、待应用、进度和结果。Windows 200% 缩放实窗用真实保存服务批量写出 JPEG、PNG 16 和 TIFF 16。测试文件保持原图尺寸，两个高精度格式的位深从文件头验证。系统文件夹选择器取消时未创建任务或文件，重新选择后写入指定目录。相同设置下重复导出 JPEG 和 PNG 使用重名后缀，文件哈希一致，解码、重放和编码计数保持一致。回归覆盖排队时连击只启动一次、渲染前取消并保存已取消的任务记录，以及切换会话后忽略迟到的目录错误。实窗记录位于 `artifacts/test-results/windows-workspace-export/validation.json`。

确认导出目录后沿用原版读取最新勾选和质量。排队的导出在发布任务前再次检查仍存在的目标和未应用调整。Windows 200% 缩放实窗用延迟的目录选择结果验证只导出新勾选的照片，质量为 84。排队时进入裁切、创建模板预览或移除全部导出目标后，保留上一份任务、结果和文件。已发布任务后移除工作台照片时，导出仍使用接受时的照片和设置，生成的 JPEG 与相同设置的已有文件字节一致。排队拒绝和缓存复用期间的解码、重放、编码计数保持一致。记录位于 `artifacts/test-results/windows-export-claim/comparison.json`。

批量导出「正在生成照片」保留 6 DIP 布局高度，居中绘制原版的 3 DIP 可见轨道和半透明描边。百分比使用原版 8 DIP 字号及 12 DIP 行高，沿面板右边对齐。Windows 200% 缩放下对照 310 和 340 DIP 两档侧栏，从 0% 到 100% 共 20 组。各组的填充像素范围及稳定采样色一致，进度卡、轨道、取消图标和按钮的坐标最大差值为 0.25 DIP，字形和圆角边缘仍有抗锯齿差异。实窗使用三张合成照片和真实 JPEG 保存验证：首次模拟两个保存错误，重试到 50% 时取消，保留已保存照片，随后只重试仍失败的照片。解码、重放和编码计数未增加。对照图和实窗记录位于 `artifacts/test-results/windows-export-progress/`。

导出重试按钮使用原版 2 DIP 深色键盘焦点描边和外侧白边，24 DIP Phosphor 图标与文字一起居中。Windows 200% 缩放对照两档短窗的 26 个状态，按钮、图标和文字矩形最大差值为 0.25 DIP，横向最大差值为 0.00394 DIP。悬停和按住时保留尺寸和配色，鼠标点按已由键盘聚焦的按钮保留描边，禁用时整颗按钮按 50% 不透明度合成。按钮内侧采样实色及直边描边位置一致，禁用图标采样颜色最大相差一个通道单位，字形和圆角仍有抗锯齿差异。工作台实窗验证鼠标只启动一次重试、禁用时点击无效，并在取消后以空格只重试仍失败的照片。已保存的 JPEG、历史和处理计数保持一致。对照图和实窗记录位于 `artifacts/test-results/windows-export-retry/`。

导出结果列表最多显示 144 DIP。高度溢出时，11 DIP 滚动条按当前缩放向下取整到物理像素，短列表占满行宽。成功和失败都使用原版深色 Phosphor 图标，文件名按原版粗体绘制，长名称和错误说明保留单行省略。Windows 200% 缩放对照两档宽度的 24 个状态，列表和行内容最大坐标差为 0.25 DIP，滚动条圆角和字形仍有抗锯齿差异。溢出时 Tab 进入列表，方向键滚动 40 DIP、翻页键滚动 126 DIP，Home 和 End 到列表两端，短列表在 Tab 时跳过。8 张照片的实窗验证鼠标滚轮只滚动结果列表，重试只保存 2 张失败照片，原行顺序和 40 DIP 滚动位置保持不变。同名文件显示实际保存的文件名，源文件和此前的成片哈希一致，解码、重放和编码计数未增加。对照图和实窗记录位于 `artifacts/test-results/windows-export-results/`。

导出页脚主按钮沿用原版的焦点、按下和禁用样式。「取消导出」仅键盘聚焦时保持深色且无阴影，鼠标悬停时变蓝。键盘焦点与悬停上移 1 DIP，按住时回到原位，两个状态均移除额外描边。Windows 启用动画时，背景、阴影和位置采用 140 毫秒过渡。Windows 200% 缩放实窗对照 310 和 340 DIP 两档侧栏的 36 个状态，按钮、24 DIP Phosphor 图标和文字中心最大相差 0.25 DIP，文字中心横向最大相差 0.00391 DIP。按钮内侧采样一致，底部阴影采样的 RGB 通道最大相差 2，字形和圆角仍有抗锯齿差异。工作台实窗验证按住空格期间等待，松开时各触发一次导出和取消。取消保留已保存的 JPEG，后续仅重试剩余失败项，原图、历史和重试前后的处理计数一致。对照图及实窗记录位于 `artifacts/test-results/windows-export-primary/`。

文件格式、输出尺寸和保存位置卡片使用原版的键盘焦点边框、按下亮度和文字字重。文件格式卡片含 140 毫秒边框、底色、阴影与位移过渡，选中勾标采用 130 毫秒渐显与缩放。选中 JPEG 悬停时使用 34% 蓝色边框。不可用的格式整体按 45% 不透明度合成，并显示原因。Windows 200% 缩放下，两档侧栏与原版对照 76 个状态，卡片横坐标和尺寸最大相差 0.006 DIP，内部颜色采样一致。

校正格式卡片的文字绘制位置后，Windows 200% 缩放实窗在 310 和 340 DIP 侧栏对照原版 WebView2。JPEG、PNG 16 和 TIFF 16 的标题与说明在常态、键盘聚焦、悬停和按下共 24 组样本中从相同的物理像素行开始绘制。全部 76 组卡片的坐标、尺寸和交互状态保持一致，字形边缘仍有抗锯齿差异。通过键盘和鼠标实际选择并导出三种格式后，核对了文件位深、尺寸、保存位置和源图哈希。对照截图和验证记录位于 `artifacts/test-results/windows-export-caption-alignment/`。

保存位置卡片的 24 DIP Phosphor 主图标和 17 DIP 选中圆标与原版网格左缘对齐，两者垂直居中，11 DIP 勾标位于圆标中心。Windows 200% 缩放实窗在 310 和 340 DIP 侧栏对照 48 组尺寸与位置选项状态。卡片横坐标、宽高及保存位置图标的卡片内坐标一致，文字框最大偏差 0.0072 DIP。修正前后 32 组尺寸选项的像素一致。实窗用键盘在默认目录和自选目录间切换，核对选中标记及三种导出文件的尺寸、位深、路径和哈希。记录位于 `artifacts/test-results/windows-export-choice-centering/`。

工作台实窗使用键盘、鼠标和自定义像素字段完成三次导出。PNG 16 为 1234 × 740，写入所选目录。JPEG 为 1920 × 1152，写入默认目录。TIFF 16 保留 2500 × 1500 原尺寸，沿用导出前选择目录的规则。逐个核对输出文件的位深、目录和 SHA-256。重复点按选择位置只打开一次待处理的选择器，切换配置期间的预览处理计数一致。另在真实 Windows 系统目录对话框中验证取消后保留默认设置，以及确认后 JPEG 写入所选目录。对照图和实窗记录位于 `artifacts/test-results/windows-export-options/`。

点击「最长边像素」标签、单位或输入框容器可聚焦输入框。短窗通过键盘聚焦时，面板把输入框滚到页脚上方。自定义像素保留原版 38 DIP 外框和 16.5 DIP 文本行高。JPEG 质量保留 30 DIP 外框，输入区扣除按当前 DPI 取整的上下边框。蓝色焦点边框和 2 DIP 光晕在启用窗口动画时使用 100 毫秒过渡。Windows 200% 缩放实窗对照两档侧栏的 10 个状态及两个短窗键盘定位状态，外框和 28 DIP 文本区的水平位置、尺寸最大相差 0.004 DIP。文本区垂直居中一致，内部颜色采样一致，字形边缘仍有抗锯齿差异。

自定义像素沿用原版失焦提交。按回车保留当前输入，方向键立即提交，聚焦滚轮的数值在失焦时提交。输入 319 后失焦限制为 320，小数输入保留待纠正内容和原配置。JPEG 质量在输入时更新，限制在 60 到 100，并同步滑块。Windows 工作台实窗通过键盘提交 1234 像素及质量 85，检查 PNG 16 的 1234 × 740 尺寸、JPEG 的 1920 × 1152 尺寸及量化表，以及 TIFF 16 的原尺寸。更改设置期间的预览处理计数一致，原图哈希一致。对照图及文件核对位于 `artifacts/test-results/windows-export-numbers/`。

标题「关闭」按钮保留原版 50 × 28 DIP 外框、4 DIP 圆角、12% 键盘焦点底纹及 4% 悬停底纹，使用 200 毫秒过渡。键盘和鼠标按下时显示波纹，保留文字亮度。Windows 200% 缩放实窗对照两档侧栏的 14 个状态，按钮和文字中心一致，字形边缘最大相差 1 个物理像素。静止区域采样的 RGB 通道最大相差 1，按下波纹内侧采样最大相差 2。

通过标题关闭后，焦点从隐藏的面板移除。通过工具栏关闭时，键盘焦点保留在「导出」。重新打开面板从顶部显示，恢复已选格式、尺寸和质量。工作台实窗在两张照片已保存一张时关闭并重开，进度始终为 50%。再次关闭后，第二张在侧栏隐藏期间完成保存。两份 JPEG、原图哈希、已保存结果和切换期间的处理计数均已核对。对照及实窗记录位于 `artifacts/test-results/windows-export-close/`。

导出摘要的渐变延伸至半透明边框下方，圆角内侧使用完整底色，阴影延伸到卡片外侧。Windows 200% 缩放实窗对照 310 与 340 DIP 侧栏的四组状态。摘要图标位置一致，格式标记和文字行框的最大坐标差为 0.007 DIP。窄栏提示正文换成两行，宽栏保持单行。圆角边界和文字着墨位置最多相差一个物理像素，边缘仍有抗锯齿差异。

裁切未应用时，工具栏「导出」可以打开侧栏。侧栏显示「当前画面尚未应用」并禁用保存。关闭侧栏后可继续裁切，取消或应用后重开的导出按钮恢复可用。Windows 实际工作台通过键盘验证两条路径，取消保留预览，应用旋转后导出 240 × 360 与 420 × 280 两张 JPEG，原图哈希一致。打开侧栏和取消草稿期间的图像处理计数一致。对照截图与实窗记录位于 `artifacts/test-results/windows-export-overview/`。

套用模板时，属性和三个预览操作继续占用原右栏。工具栏保留导出面板的开关状态，应用或取消预览后按该状态恢复导出侧栏。Windows 200% 缩放实窗对照原版 `MainViewOSX` 在 WebView2 中的五条路径，包含已有导出侧栏、一次或两次切换、应用和取消。两版在各自切换前后均保留右栏、页脚及「完整编辑」按钮坐标。原生预览仍使用同一地址和像素，解码、重放、编码及位图读取次数均保持一致。原生使用回车切换后保留工具栏焦点，恢复后的导出面板写出 240 × 160 JPEG，原图哈希一致。截图和记录位于 `artifacts/test-results/windows-applied-export-panel/`。

导出外层复用原版细滚动条样式，槽宽 10 DIP，滚动块宽 6 DIP。滚轮遵循 Windows 滚动行数设置，默认每格 100 DIP。箭头每步 40 DIP，点击槽和 Page Up、Page Down 每步滚动视口高度的 87.5%。点击槽时保留原有按钮焦点，空白处可接收滚动键盘操作。Windows 开启动画时，箭头使用 200 毫秒平滑过渡。快速连点累计目标距离，过渡中关闭侧栏会清除未完成的滚动。点击槽后，滚动块移到静止指针下时立即采用悬停色。

Windows 工作台实窗导出 8 张照片后复测，结果列表独立处理滚轮和键盘，外层滚动期间页脚保持固定位置。关闭后重开，两层均回到顶部并保留全部结果。滚动期间原图和成片哈希及图像处理计数一致。对照与实窗记录位于 `artifacts/test-results/windows-export-scroll/`。

内层结果列表与外层使用同一 Windows 滚轮设置。列表尚有滚动空间时，一格滚轮在列表边缘停止。下一格才由外层接收，上下两个方向均验证。Windows 200% 缩放下对照两档侧栏的 38 个状态，稳定后的滚动位置最大相差 0.293 DIP，箭头和滚动块的边缘最大相差一个物理像素。箭头动画的取样时刻随帧率变化。对照、滚轮边界和 8 张照片的实窗记录位于 `artifacts/test-results/windows-export-scroll-details/`。

导出外层箭头单击仍滚动 40 DIP。按住满 250 毫秒后以每秒 800 DIP 连续滚动。鼠标离开箭头时暂停，移回即续滚，松开或到达边界时停止。Windows 200% 缩放对照两档侧栏的上下方向、延迟前后移出并返回、边界以及松开后的停止状态。原生工作台另验证移出后松开、滚轮中断和侧栏关闭重开。实际导出 8 张照片后，输入和成片哈希及图像处理计数保持一致。记录位于 `artifacts/test-results/windows-export-scroll-press/`。

按住 Shift 点击导出外层滚动槽时，滚动块居中到指针位置。松开 Shift 后可继续同一次拖动，横向移出滚动范围时回到按下前的位置，移回后继续拖动。Windows 200% 缩放实窗对照 310 和 340 DIP 两档侧栏，已测 Shift 手势的滚动偏移最大相差 0.97 DIP。普通点击在按下时开始翻页，固定位置的单击和长按均停在 420 DIP，与原版一致。使用 x64 发布包中的程序集运行工作台实窗，导出 8 张 JPEG 后执行两类手势，预览地址、图像处理计数和文件哈希一致。对照与工作台记录位于 `artifacts/test-results/windows-export-track-jump/`。

外层滚动槽的连续翻页按显示帧推进，移出暂停、移回续滚，松手即停止。Windows 200% 缩放下对照两档侧栏的 24 组向上续滚与移回续滚操作。首帧位移最大差由 59.25 DIP 降至 0.44 DIP，停点最大差由 25.33 DIP 降至 18.45 DIP，仍随实际帧时序变化。两档短窗另验证续滚中松手，两版各 8 次均在到达列表边界前停止。工作台用真实鼠标验证首次翻页停在 381.5 DIP，移回续滚后松手停在 602.75 DIP，8 张 JPEG 的原图和成片哈希、预览地址与图像处理计数一致。逐帧对照和工作台记录位于 `artifacts/test-results/windows-export-track-timing/`。

直接拖动导出外层滚动块时保留在块内的抓取位置，横向移出时回到拖动前的偏移。Windows 200% 缩放实窗对照 310 和 340 DIP 两档侧栏，以 25 DIP 开始拖动并横向移出 125 DIP 时，两版均回到 25 DIP。两档共 12 个采样点的滚动偏移最大相差 0.0625 DIP。工作台实窗验证移回继续拖动及在外侧松手，8 张已保存的 JPEG、预览地址和图像处理计数一致。记录位于 `artifacts/test-results/windows-export-thumb-drag/`。

内层导出结果列表在按下滚动槽时翻 126 DIP，长按按页续滚。Windows 200% 缩放实窗对照 310 和 340 DIP 两档侧栏，固定位置长按分别停在一页、两页或列表末尾，与原版一致。移出滚动槽会暂停后续翻页，松手后当前页完成。移回续滚时，原版一次停在 286 DIP，后续 12 次均停在 252 DIP。Avalonia 在两档侧栏均停在 252 DIP。Shift 点击可定位并继续拖动，直接拖动保留抓取位置。两类拖动都支持横向回弹，实测偏移差小于 2 DIP。实窗验证外层偏移保持不变，8 张 JPEG 的文件哈希、预览地址和图像处理计数一致。交互对照与工作台记录位于 `artifacts/test-results/windows-export-result-track/`。

导出取消后，工作台先恢复导出按钮，再显示取消 Toast。原回归继续验证渲染开始前取消时记录落盘、无文件写入和无新增渲染，以及从同一面板立即再次导出。

批量导出进度将控制器的百分数转换为进度条比例。取消时，结果列表保留本次已保存的照片，任务记录保存实际写入的素材 ID。取消重试时，已处理的结果替换对应旧结果，保留仍失败的照片。移除失败照片会停用对应重试，撤销移除后可继续重试。Windows 200% 缩放实窗验证三张合成照片，模拟两个保存错误后更改当前勾选，再重试失败项。处理第二张时进度显示 50%。取消后保留两个已经写入的 JPEG，最后一次重试仅写入剩余照片。三个源文件和先前输出的哈希保持一致，重试期间解码、重放和编码计数保持一致。记录位于 `artifacts/test-results/windows-export-cancel-retry/validation.json`。

导出任务从会话登记时即可取消。等待会话结算时，结果列表显示已经保存的照片，取消和重试按钮暂时禁用。Windows 200% 缩放实窗用三张合成照片和真实 JPEG 写入核对了取消结算、后续只重试一张及渲染开始前的取消。已写入文件和源图的哈希保持一致，取消发生在渲染前时没有新文件，解码、重放和编码计数保持一致。实窗记录位于 `artifacts/test-results/windows-export-cancellation-settlement/validation.json`。

重试期间保留原结果行，完成后在原位置更新已重试的行。底部 Toast 只计本次导出，「打开目录」指向本次写入的位置。Windows 200% 缩放实窗使用真实保存服务验证同名文件夹和文件都保持原样，成片顺延命名，结果行显示实际文件名。重试一次只写入失败照片，解码、重放和编码计数没有增加。另一次在第二张照片保存时关闭工作台。重新启动后恢复同一会话和已取消的任务记录，首张成片的哈希一致，第二张未生成文件。回归还覆盖关闭时仍未返回的目录选择器以及并发保存的同名冲突。实窗记录位于 `artifacts/test-results/windows-export-settlement/validation.json`。

新建工作台或确认打开最近工作台时，已开始的导出、多帧、拼图和海报任务先在旧会话中结算。取消「最近工作台」列表会继续当前任务。尚未返回的系统文件夹选择器不会阻塞切换，迟到的目录结果不会写入新会话。Windows 200% 缩放实窗在第二张 JPEG 保存期间新建工作台，旧清单记录为已取消并保留首张照片的结果 ID，首张 JPEG 哈希一致。新工作台可立即编辑，素材、历史和导出结果均为空。最近工作台的确认及取消通过桌面控件回归验证。记录位于 `artifacts/test-results/windows-workspace-switch-jobs/validation.json`。

底部 Toast 沿用原版 Windows WebView2 的水平居中、5 秒显示时间、深色或错误背景，以及撤销按钮的字距与垂直居中。200% 缩放实窗对照检查更新、导出错误、撤销删除和窄窗三行消息四组样本，已测矩形的最大差值为 0.005 DIP。实际工作台通过「设置 → 检查更新」和隔离服务验证成功提示、错误提示替换与自动隐藏。实窗 Tab 和回车执行撤销回调一次。坐标、计时和渲染计数位于 `artifacts/test-results/windows-toast/validation.json`。

多帧面板的 12 组原版坐标回归覆盖宽窄布局、素材、进度及高级参数。Windows 200% 缩放实窗验证三个 Light 帧、一个 Dark 帧和指定参考帧。画布显示实际 1600 × 1060 合成代理图，重复预览复用原地址和位图，解码和编码计数保持一致。应用生成 3200 × 2120 的 16 位母版，新增一条历史，撤销及重做分别恢复源图和同一母版。另用四张 6200 × 4100 合成照片在处理时点「取消任务」，会话保留取消记录与原素材，未新增历史或母版。从「最近工作台」重开后正常进入编辑。回归覆盖排队时重复应用、取消后的迟到进度、原生显示像素及切换会话等待预览退出。实窗记录位于 `artifacts/test-results/windows-workspace-multiframe/validation.json`。

多帧结果发布后，母版、历史和完成状态继续写入会话。已完成的任务忽略迟到的取消命令。Windows 200% 缩放实窗应用 540 × 360 星轨合成，送达迟到的工具栏取消命令后，仍显示完成的合成预览。新进程重开、撤销及重做后，16 位母版的路径与哈希一致。工作台的解码、操作重放和编码计数没有增加。记录位于 `artifacts/test-results/windows-workspace-switch-jobs/validation.json`。

空工作台首次进入多帧时，Windows 桌面沿用原版的「银河堆栈」默认配置，并在同一次会话写入中保存模式和参数。星点配准、自动合成算法、曝光归一化、坏点修复和有效区域自动裁切使用原版默认值。Windows 200% 缩放实窗验证取消编辑恢复该配置，手动保存「星轨」和 Sigma Low 3.7 后，新进程重开同一工作台并再次进入多帧，仍显示保存的选项和数值。过程中没有创建图像历史、执行解码、重放或编码。记录位于 `artifacts/test-results/windows-multiframe-defaults/validation.json`。

调色风格的名称框垂直居中，普通刷新保留正在输入的名称。预设选中状态随配方 ID 更新。新建空白调色会解除高亮，取消未应用调整会恢复已应用风格。Windows 200% 实窗在调节曝光后保存命名预设，新进程重开验证名称、曝光值、预设文件哈希和选中状态。删除使用桌面 420 DIP 警告弹层，取消保留文件和选中状态，确认仅移除预设文件。保存和删除前后的预览地址、解码、重放、编码及历史计数一致。回归覆盖延迟保存、连续操作和删除其他预设时保留当前选中。记录位于 `artifacts/test-results/windows-color-presets/validation.json`。

「更多 → 工作台 → 拼接图片」沿用桌面工作台按钮主题，统一方向选择、素材操作及页脚的 Phosphor 图标与内容居中。Windows 200% 缩放实窗验证添加素材、上移、保存纵向配置及取消临时改动。两张素材各解码一次，拼图编码一次。撤销恢复源图，重做重新选中同一份 400 × 482 拼图并复用画布位图。单张 JPEG 导出保持尺寸及蓝、白、红三个采样区域。处理三张大图时取消，持久化记录为已取消，源素材、历史和原预览均保留。重开会话后无需恢复操作。回归另外覆盖取消后返回的迟到产物，以及结果发布后收到取消仍能重开已完成的拼图。实窗记录位于 `artifacts/test-results/windows-workspace-collage/validation.json`。
