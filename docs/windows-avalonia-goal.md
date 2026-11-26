# 当前目标：优先完成 Windows 桌面版

本阶段集中完成 Windows 桌面 Avalonia + .NET 10 版本。移动端开发暂缓，验收仅运行 .NET 10。

以最新上游代码为基线，使用 Avalonia + .NET 10 完整重构 Windows 桌面版本。现有功能全部实现，包括模板设计、拖拽与配置、图片/EXIF、预览和批量导出、素材分配、模板管理及其余桌面入口。保持模板编辑兼容与原模板测试断言，界面严格对照当前版本，尤其核对 Phosphor Regular/Light 图标、按钮和文本框的水平/垂直居中。

- 全力优先完成 Windows 桌面功能、视觉和运行验收，再考虑移动端。
- 暂停移动端专用开发、Android/iOS 构建、设备与模拟器验收；已完成的改动保留，不继续扩展移动端需求。
- 只验证 .NET 10，不再运行 .NET 8 测试或跨 .NET 8/10 的对等门禁。保留已有 .NET 8 项目/测试定义，不删除或降低原断言。
- Windows 验收包括原生桌面/共享控件、原 Razor 模板与共享业务的 .NET 10 测试；不运行原生移动页面专用测试。不得用筛除 Windows 功能测试或跳过失败用例来取得通过。
- 不验证 Mac，沿用用户此前豁免。
- 复用现有渲染入口、资源所有权和缓存；交互不重复解码、渲染或编码。
- 在 master 提交本任务改动，不推送。

Windows 测试入口：

```powershell
./scripts/test-avalonia-windows.ps1 -Configuration Release -NoRestore
```

该入口只使用 `net10.0`，核对三个测试程序集、零失败、零跳过和原生 Skia 后端。原多框架脚本保留作历史/其他任务用途，不作为当前目标的验收要求。

最新 Windows .NET 10 Release 门禁通过 2266 项（原生 1506、Razor 564、共享 196），零失败、零跳过。Windows x64 自包含发布成功。实窗与门禁的 Windows 宿主、原生控件、工作台、编辑器、共享和 Skia 程序集哈希一致，六份程序集的托管方法与资源也和 x64 发布包一致。结果见 `artifacts/test-results/windows-designer-text-corner-live/release-gate/068cf61e0be14f68b0d66d2b9d69ab28/summary.json`。

全量门禁发现 Windows 回归的界面准备时序。会话恢复用例在卡片完成布局后再点击确认，EXIF 用例在导入预览实际显示后再采集解码计数，旧目录模板用例在编辑器画布发布首帧后再操作属性栏。新建模板用例在动画实际启动和恢复后再检查时钟，延迟保存调色风格用例在新草稿名称显示后再让保存完成。保留原有界面、文件、预览及处理计数断言。

模板库保存用例等待设计器首帧和背景色字段布局就绪，并在保存按钮恢复后复测同一配置。原有文件字节、缓存释放、渲染和编码次数断言保留。

属性面板回归先把指针移动到目标图层，再点击并逐次核对选中 ID。重新选中图层后显示基础属性的断言，以及配置、历史和渲染计数断言均保留。

关闭 Windows 工作台时，取消预览发布后还会等待已启动的预览任务释放缓存写入句柄。回归覆盖先后被替换的两份预览，任一任务仍在收尾时关闭流程会继续等待。新的预览请求仍采用最新版本优先。

完成标准仍是 Windows 桌面全部现有功能和界面通过实际验收；文件存在、组件测试或成功发布不能单独证明目标完成。

当前桌面设计器的已验证范围与待修差异见 [属性面板核对记录](windows-designer-inspector.md)；局部组件通过不改变上述整版完成标准。

模板色相、透明度及工作台调色滑轨恢复了按下即定位和继续拖动的原版操作。Windows 200% 缩放实窗验证 RGBA 保留、Esc 取消、保存 V2 配置、模板单次撤销及工作台曝光应用和撤销。详见 [任意颜色浮层](windows-designer-inspector.md#任意颜色浮层)。

V2 数值滑轨、数字框、单位与标题按 Windows WebView2 实测对齐。Windows 200% 实窗验证拖动及 0.01 步长键盘调整各新增一条历史，比例锁定同步另一轴，撤销和 Esc 可恢复原模板。四组测量和测试范围见 [数值滑轨与撤销](windows-designer-inspector.md#数值滑轨输入框和撤销)。

属性面板的分段按钮恢复了原版 16.5 DIP 文字行和 2 DIP 键盘焦点外描边。Windows 200% 实窗核对按钮、Phosphor 图标和文字框坐标，以及直属节点的定位规则、子容器切换和撤销后的焦点。详见 [定位方式和分段按钮](windows-designer-inspector.md#定位方式和分段按钮)。

属性面板标题、名称框、图层路径、Phosphor 图标和文字编辑摘要按原版 Windows WebView2 实测对齐。实窗核对包含 11 DIP 固定滚动槽、画布拖拽、锁定、重命名以及撤销恢复原配置。实窗汇总位于 `artifacts/test-results/windows-inspector-header/validation.json`。

固定画布的宽高并排显示，比例为下方整行。300 和 265 DIP 面板的标签、输入框及尺寸分组与原版测量坐标一致。实际键入、方向键步进、比例提交和撤销均已验证。尺寸编辑复用共享预览和撤销事务，失焦复用已经生成的预览。记录位于 `artifacts/test-results/windows-canvas-fields/validation.json`。

容器和 Logo 的「资源库」支持设计器内选图、实时预览、裁剪拖拽与适配、取消与一次撤销。Windows 实窗核对 20 处控件几何，最大差值为 0.008 DIP。实测窄窗从 Windows 系统选择器读取合成照片，回填预览后按 Esc 可恢复原配置。确认替换复用最新预览和缩略图。记录位于 `artifacts/test-results/windows-designer-assets/validation.json`。

Windows 实窗验证了从实际目录打开模板、浏览模板素材、裁剪后保存、移出外部源图、重新打开和导出预览。新资源写入模板相对路径，旧 Logo 和裁剪参数保持一致，保存时和重新打开后的 1080×810 预览像素完全相同。记录位于 `artifacts/test-results/windows-designer-persistence/validation.json`。

Windows 实窗通过系统文件选择器导入一份含默认主图和相对路径素材的旧版 `config.json`。模板库预览正常，打开编辑器时磁盘中的配置仍为 V1。拖动旧版图层并按 Ctrl+S 后，模板库副本保存为 V2，源配置、包内素材和默认主图的哈希一致。记录位于 `artifacts/test-results/windows-template-config-import/validation.json`。

模板目录名和配置 ID 不一致时，编辑、保存、删除、撤销删除和导入覆盖沿用模板库索引中的目录。Windows 200% 缩放实窗确认，从侧栏拖动 Logo 并按 Ctrl+S 后，新进程可通过「我的模板」重开同一文件，保留位移和素材，模板库复用保存后的缩略图。系统文件选择器和覆盖确认完成后，导入结果写入同一目录，仅重放和编码被替换的模板预览各一次，其余模板和导入源的文件哈希一致。回归覆盖取消、目标发生变化时拒绝覆盖、重试，以及删除撤销后文件和素材字节一致。记录位于 `artifacts/test-results/windows-renamed-template-folder/validation.json`。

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

文字角点用同一份字形缓存按两轴比例显示拖动预览，容器内的文字在父级统一合成时保留原画面。Windows 200% 实窗核对右下角放大与左上角缩小，拖动中选框和位图中心相差小于 0.00021 DIP，撤销、重做和保存重开恢复相应配置，松手后复用排版结果。含背景模糊的组合和其他独立图层的实时呈现仍需核对。详见 [文字角点缩放](windows-designer-shell.md#文字角点缩放)。

边界处的画布帧复用覆盖容器、锁比例 Logo、横竖分割线和文字宽度手柄。Windows 200% 实窗对照了嵌套分割线的长度、垂直位置、粗细、撤销和保存重开。两版测得的位置和长度误差小于 0.014 DIP。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

桌面分割线选框在低缩放下使用原版 1 DIP 下限。Windows 200% 实窗在 31.9%、22% 和 12% 画布缩放下对照横竖嵌套分割线，初始手柄中心最大误差小于 0.00002 DIP。22% 实窗拖动横线至父容器边界后长度为 71 DIP，12% 实窗拖动竖线至边界后长度为 23 DIP。两组保存的分割线 V2 字段和原版逐项一致，Avalonia 重开后各自的配置 SHA-256 保持一致。详见 [拖拽参考线](windows-designer-shell.md#拖拽参考线)。

桌面画布的指针跟随分割线、八个尺寸手柄、旋转及平移。Windows 200% 实窗验证分割线移动、水平与斜向手柄、旋转手形、空白处按空格及松手后的指针恢复。旋转拖动生成一条历史，撤销恢复原配置。回归另覆盖八个方向、捕获丢失和完整的空格平移。记录位于 `artifacts/test-results/windows-designer-cursor/validation.json`。

设计器按原版显示尺寸及旋转手柄悬停外晕、未选中图层描边和空格平移时的选框状态。实窗和回归确认原地单击分割线手柄保留长度、预览及历史，拖拽仍可一次撤销。详见 [画布指针](windows-designer-shell.md#画布指针)。

选框、手柄和参考线的整组投影随指针按下和释放切换。Windows 200% 实窗验证分割线手柄原地单击和竖线中心参考线拖拽。原地单击复用当前预览，拖拽新增一条历史，撤销恢复原配置。红色参考线边缘的抗锯齿仍与原版存在差异。详见 [画布指针](windows-designer-shell.md#画布指针)。

桌面旋转手柄的 40 DIP 旋转杆垂直于屏幕选框上沿，按屏幕坐标计算转角。Windows 实窗对照旧版的两次拖拽，最终角度相差不到 0.0003°。V2 保存重开后的角度、父级和配置哈希一致。回归覆盖 Shift 的 15° 吸附及同一档内复用预览。详见 [画布指针](windows-designer-shell.md#画布指针)。

尺寸和旋转手柄遵循原版的鼠标命中边界。实窗对照容器角点旁的移动、角点内的缩放及旋转手柄外圈的点击。移动保留宽高，缩放可一次撤销，外圈点击仅取消选中。直属绝对定位容器的尺寸手柄也采用原版的 1 DIP 步进。Windows 200% 实窗的七次拖拽在两档画布缩放下与原版相差至多 0.0072 DIP，保存后的容器 V2 位置和尺寸字段一致。详见 [画布指针](windows-designer-shell.md#画布指针)。

嵌套绝对定位容器沿用同样的 1 DIP 步进。Windows 实窗核对两档缩放、带旋转和非等比缩放的父子容器、边界限制、撤销和保存重开。原版随中间指针事件变化，选定的旋转越界样本高度仍相差 0.69 DIP。Avalonia 的对角位置保持稳定。记录见 [画布指针](windows-designer-shell.md#画布指针)。

绝对定位 Logo 的边手柄、解锁角点及 8 DIP 下限与原版 WebView2 的测量一致。Windows 200% 实窗验证完整属性中的比例开关、素材填满图框、撤销及移走外部源图后重新打开。Avalonia 的锁比例角点保持当前宽高比，原版桌面实测角点可自由改变比例。记录见 [画布指针](windows-designer-shell.md#画布指针)。

横向和纵向连续布局的子容器采用同样的尺寸步进。Windows 实窗核对内边距、间距、同级重排、撤销和保存重开。六次拖拽与原版的最终布局坐标差小于 0.0001 DIP。完整设计器在父容器合成子树的样本中，拖动期间选框与原版相差小于 0.00005 DIP，同级像素在松手后更新，布局和合成复用已准备好的结果。独立图层的拖动呈现仍需对齐。记录见 [画布指针](windows-designer-shell.md#画布指针)。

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

图片工作台预览工具栏在 Windows 实窗核对 274、369、370 DIP 的预览区。原图对比按钮文字分别为三行、两行和一行，键盘聚焦时完整显示黑色圆角边框。EXIF 按钮使用原版的悬停和聚焦底色，20 DIP Phosphor 图标保持居中。用合成 JPEG 验证原图对比、打开 EXIF 和 Esc 关闭后的焦点恢复。对比、缩放窗口及查看 EXIF 期间共用原有预览，解码和编码计数保持不变。记录位于 `artifacts/test-results/windows-preview-toolbar-validation.json`。

普通预览和套用模板共用 7 DIP 素材分隔栏、1 DIP 分隔线及 44 DIP 居中手柄，指针进入整条分隔栏时手柄变蓝。进入裁切时三者隐藏，退出后恢复。Windows 200% 缩放实窗拖动分隔栏 54 DIP 并还原，测得手柄、裁切后照片、原图和「原图」标记与旧版 WebView2 坐标一致。首次显示原图只解码一次缓存位图，关闭对比后复用原来的裁切预览。工作台没有新增重放、编码或历史。记录位于 `artifacts/test-results/windows-preview-photo-parity/validation.json`。

模板模式启动时，右侧显示原版「未选择模板」卡片及操作提示。按钮和应用范围仍随可用模板更新。Windows 200% 缩放实窗在 900、1120、1280 DIP 对照卡片边距、分隔线、标题和提示折行。布局坐标最大相差 0.013 DIP，提示每行的字宽一致。打开并关闭导出面板后，卡片恢复原位，预览及历史保持一致，期间没有新增解码、重放或编码。坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopTemplateOverviewBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-template-idle-inspector/validation.json`。

照片裁切按旧版 WebView2 的视口宽高和选区取景，恢复原版四角形状、居中手柄与 44 DIP 边缘命中区。Windows 200% 缩放实窗对照 900、1040、1280 DIP 三档窗宽，选区坐标最大差异小于 0.008 DIP。在可见手柄之外拖动上边缘 24 DIP，两版裁切参数一致。原生实窗验证双击恢复整张照片、回车应用和撤销。拖动和复位期间不新增解码、重放或编码，提交执行一次裁切并生成 436 × 327 的预览，撤销复用缓存。原照片哈希一致。基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopWorkspaceCropCanvasBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-workbench-crop-canvas/validation.json`。

套用模板时的操作区按旧版 WebView2 对齐画布外框、素材栏、分隔线、属性栏和两行页脚。Windows 200% 缩放实窗覆盖 900、1040、1280 DIP 三种宽度，以及当前图片、两张选中和选中范围为空三种状态。已比较的控件和文字框坐标最大差异为 0.014 DIP。原版 28 DIP 等待指示器和 2 DIP 进度线由浏览器坐标回归覆盖。实窗拖动 V2 图层写入一条草稿历史，解码、重放和编码各增加一次。切换作用范围、把素材栏从 126 拖到 180 DIP、提交到两张照片均复用同一预览，提交新增一条工作台历史。完整编辑返回后仍可取消预览。位置与交互记录位于 `artifacts/test-results/windows-applied-template-panel/validation.json`。

套用画布复用完整设计器的居中、阴影和适合窗口计算，横纵轴各预留 64 DIP。Windows 200% 缩放实窗对照 900、1040、1280 DIP 三档宽度，画纸矩形各项的最大差异为 0.010 DIP。普通滚轮保持画布位置，Ctrl 或 Meta 加滚轮缩放。调整窗宽保留倍率，Ctrl+0 按当前尺寸重新适配。回归覆盖 Enter 聚焦选中图层名称、Backspace 删除和 Ctrl+S 提交。实窗放大、复位均复用原预览。放大后拖动图层 50 × 25 DIP 新增一条草稿历史，解码、重放、编码分别新增一次。Ctrl+S 将同一份 V2 位移配置套用到两张照片，复用当前预览并写入一条工作台历史。浏览器坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopAppliedViewportBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-applied-template-viewport/validation.json`。

套用工作台的连续布局子容器在拖动中更新选框，松手再写入草稿并重排同级。Windows 200% 实窗在 72.9% 画布缩放下，分别横向和纵向拖动 16 DIP，与原版 WebView2 的选框相差小于 0.016 DIP，最终子容器和后方图层坐标相差小于 0.00003 DIP。实窗截图核对同级像素在松手后更新。拖动期间复用原预览，松手后只解码、重放和编码一次，应用时复用同一预览并写入一条工作台历史。回归覆盖取消恢复。记录位于 `artifacts/test-results/windows-applied-flow-release/validation.json`。

完整编辑应用时核对当前照片、模板草稿和已生成的预览。Windows 实窗验证同一照片获得更新草稿后，旧设计器不能覆盖新草稿。返回恢复预览和焦点，重新打开并改名后，仅对当前照片写入一条历史。记录见 [完整编辑返回工作台](windows-designer-shell.md#完整编辑返回工作台)。

「查看 EXIF」的信息窗按 Windows 原版 WebView2 显示两列密集表格，宽度上限 450 DIP，高度为客户区的 90%。五组实测涵盖常规、长值、窄窗、多字段和空元数据，所测坐标最大差值约 0.011 DIP。长值可换行或横向滚动，选择复制时保留 EXIF 原始空白。Windows 200% 实窗导入合成 JPEG，核对相机型号、横纵滚动、Esc、遮罩关闭和键盘重开。全程复用同一预览地址及元数据，解码、重放和编码计数保持不变。参照坐标位于 `Watermark.Avalonia.Tests/Fixtures/DesktopPhotoExifBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-photo-exif/validation.json`。

会话恢复卡片按原版位于预览区左上角，最大宽度 520 DIP，使用 24 DIP Phosphor 图标和居中的操作文字。五组 WebView2 回归覆盖宽窄布局、忙碌状态、多个问题和不支持的会话版本。旧按钮和等待中的恢复请求都核对会话，取消放弃后焦点回到原按钮。Windows 200% 缩放实窗将合成会话中的两张素材恢复为一张，并从最近工作台重开同一会话。两张原图的文件哈希保持一致，恢复及重开期间的解码、重放和编码计数保持一致。记录位于 `artifacts/test-results/windows-workspace-recovery/validation.json`。

移除缺失素材或模板效果时，恢复流程重新读取清单和资源，只清理仍缺失的内容，并按保留下来的已应用记录重算历史游标。待重做中缺失的模板资源也会列出，有效模板及裁切记录继续保留。Windows 200% 缩放实窗分别验证缺失照片、已应用模板和待重做模板的恢复。两组会话都能重做保留的裁切再撤销，前后预览哈希与修复前对应画面相同，解码、重放和编码计数保持一致。源照片及图标文件哈希保持一致。记录位于 `artifacts/test-results/windows-recovery-history/validation.json`。

全量门禁捕获了会话恢复收尾时关闭窗口的竞态。确认后若新的工作台仍在打开，窗口记录关闭请求，等恢复结束再执行。回归在新会话发布时触发关闭，验证原会话按确认删除、新会话成功保存及原始照片保留。

「最近工作台」沿用桌面客户区弹层、Phosphor 图标和居中的页脚按钮。旧 Windows 工作台没有对应的独立弹窗。Windows 200% 缩放实窗显示 18 个会话，长列表使用 11 DIP 滚动条。滚动后按 Esc 保持当前会话并将焦点还给「更多」。方向键和回车能打开正常会话，点击和双击分别验证了版本不兼容和素材缺失的恢复提示。浏览及打开这些样本期间，解码、重放和编码计数保持一致，源图和高版本清单的哈希保持一致。回归覆盖连续触发命令只打开一个弹层、空列表、取消及恢复。实窗记录位于 `artifacts/test-results/windows-recent-sessions/validation.json`。

Windows 应用启动沿用旧桌面的会话选择规则，从最近五个可打开的会话中恢复第一个照片工作台。模板设计草稿仍从设计器入口打开。200% 缩放实窗关闭首个进程后自动恢复两张照片、当前选中项和两条编辑历史。恢复、撤销和重做的预览像素哈希分别与保存时的对应状态一致，三次操作的解码、重放和编码计数均为零。只有高版本会话时首次启动创建一个空工作台，第二次启动复用该会话。源照片与高版本清单的哈希保持一致。实窗记录位于 `artifacts/test-results/windows-startup-resume/validation.json`。

照片勾选状态以会话清单的 `selectedMediaIds` 为准，明确保存的空列表在重新打开后保持为空。缺少该字段时读取兼容素材记录中的勾选状态。Windows 200% 缩放实窗验证了取消两张照片的勾选、关闭进程、重新启动、重做和撤销裁切。当前照片和历史均保留，重新运行的工作台在用户实际导出前没有新增解码、重放或编码。随后只勾选蓝色样本，真实保存服务仅生成一张 600 × 340 JPEG，中心像素与蓝色源图一致。记录位于 `artifacts/test-results/windows-empty-photo-selection/validation.json`。

Windows 启动窗口恢复旧版的「轻影 Litograph」标题、应用图标及工作区居中位置。原版 1280 × 850 DIP 初始尺寸和 900 × 600 DIP 最小尺寸按窗口外框计算，客户区尺寸由当前 DPI 下的系统边框换算得出。200% 缩放下，原版 WPF 与 Avalonia 的外框、客户区坐标逐像素一致。关闭并重新启动后，仍打开同一个含两张照片和裁切历史的会话，加载已缓存的预览时未新增解码、重放或编码。实窗记录位于 `artifacts/test-results/windows-startup-shell/validation.json`。[Windows DPI 窗口尺寸接口](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-adjustwindowrectexfordpi)

Windows 工作台预览区的拖入提示与实际接收共用状态检查。200% 缩放实窗用同窗口的测试拖拽源和 Windows 原生拖放验证两张照片与一个文件夹。照片按拖入顺序进入素材列表，源文件和工作台副本的哈希一致，每张照片各解码和编码一次，整批新增一条历史。裁切时拖入不改变素材和历史，相关处理计数为零。回归同时覆盖文件夹句柄释放和待打开文件流在会话替换时取消。实窗记录位于 `artifacts/test-results/windows-workbench-photo-drop/native-drop.json`。

Windows 系统照片选择器恢复「照片与 RAW」「普通照片」「RAW 照片」三个筛选，普通照片继续支持 WebP。200% 缩放实窗核对了 PNG、JPG 和 CR3 在对应列表中的显示。文件选择器和拖入共用原有导入管道。批次提交前遇到损坏照片、元数据读取失败或会话替换时，清理本批暂存副本、预览代理和 RAW 高精度文件，保留原照片及已有素材。实窗用损坏 JPG 验证底部错误提示和零残留，重试两张合成照片只新增一条历史，每张各解码和编码一次。撤销、重做和重开会话复用同一批文件。记录位于 `artifacts/test-results/windows-photo-import/validation.json`。

素材栏溢出时按原版 Windows WebView2 预留 10 DIP 滚动槽，滚动箭头每次移动 40 DIP。12 张缩略图在 371 DIP 宽时保持两列，372 DIP 起显示三列。内容完全可见时不占用槽位。Windows 200% 缩放实窗验证滚动箭头、拖动滑块、选择第 12 张照片、单独勾选导出，以及把素材栏从 126 拉高至 220 DIP。两档高度下最后一张缩略图的坐标和滚动距离与原版一致，当前预览切换复用了缓存，解码、重放、编码和历史计数保持一致。回归基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopMediaStripOverflowBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-media-strip-overflow/validation.json`。

模板侧栏沿用原版 2 DIP 蓝色键盘焦点环和 2 DIP 外偏移。Windows 200% 实窗对照焦点环矩形，最大差异为 0.006 DIP。取消预览、切换照片、撤销和重做时，外圈高亮随当前照片的模板更新，卡片、缩略图和模板库渲染计数保持一致。工作台位图缓存同时核对预览版本和发布地址，避免把上一张照片的位图挂到下一张照片的缓存键。实窗验证两张不同颜色的照片，切换后显示当前照片的实际像素。第二张首次显示只增加一次界面位图解码，返回、撤销和重做复用已有位图，共享渲染的解码、重放和编码计数一致。记录位于 `artifacts/test-results/windows-template-selection/validation.json`。

模板市场在整窗宽度 1040 DIP 及以下使用两行工具栏，1041 DIP 起切为单行。卡片按原版网格分列，保留 4:3 缩略图和可滚动内容。搜索、清除、刷新、推荐和下载状态变化复用同一模板的卡片及已缓存缩略图。收藏入口位于分类和卡片的右键菜单，也可从主窗口的「更多 → 工作台 → 模板收藏」进入。Windows 实窗通过离线市场服务验证了搜索、清除、推荐、收藏、下载和真实本地索引更新，下载的 V2 样本可在模板设计器打开。短列表保留滚动条栏位，长列表恢复上次滚动位置，主动刷新回到顶部。记录位于 `artifacts/test-results/windows-template-market-validation.json`。

离开模板市场时取消浏览查询及未完成的缩略图读取，迟到的失败或收藏登录响应不影响当前页面。通过「模板市场」重新进入时恢复原分类、搜索词和滚动位置，已完成的列表与缩略图复用缓存，未完成的查询重新发起。Windows 200% 缩放实窗使用隔离市场服务验证最新分类和收藏两条取消路径。切到设置及图标与字体后返回，仍显示原 24 张卡片，滚动位置保持 225 DIP。900 DIP 窗宽下，工具栏、搜索框、按钮、图标及卡片与旧版 WebView2 的 136 个已测坐标值一致。记录位于 `artifacts/test-results/windows-market-navigation/validation.json`。

模板市场和收藏随本地模板索引更新「下载」及「已添加」，删除后可再次下载，撤销会更新当前卡片并保留缩略图。已添加模板忽略迟到的下载命令。Windows 200% 缩放实窗通过实际下载和收藏入口验证状态，测试样本的移除与恢复由本地模板服务驱动，回归另从实际删除按钮和 Toast 完成同一流程。两种悬停按钮的四项坐标与旧版 WebView2 一致，13 DIP 图标和文字共用垂直中心。两次下载和一次恢复的 V2 配置 SHA-256 一致，实窗可从「我的模板」打开重新下载的配置。首次安装后的流程复用同一市场缩略图，没有新增本地模板重放或编码。记录位于 `artifacts/test-results/windows-market-local-state/validation.json`。

市场下载在模板库同卷暂存 ZIP，复用模板文档和资源校验后再替换本地目录。Windows 200% 缩放实窗使用隔离服务验证了取消覆盖、网络中断后重试、市场卡片下载状态、本地列表刷新和设计器打开。取消及失败时，原配置 SHA-256 一致。重试成功后可见新模板及包内 Logo，临时目录已清理。回归同时覆盖旧版模板配置逐字节保留、配置缺失或损坏、模板 ID 不一致和下载期间发生的本地修改。实窗记录位于 `artifacts/test-results/windows-market-download/validation.json`。生产下载授权和记录写入仍待集成验收。

市场下载和上传覆盖使用原版 Win WebView2 的 420 DIP 客户区确认框。四组基准覆盖窄窗、信息和警告样式。Windows 200% 缩放实窗对照弹框、Phosphor 图标、正文、按钮及居中文字的 7 组矩形，下载和上传的坐标一致。Esc 和遮罩点击保留确认框，Tab 在两个按钮间循环。取消下载回到同一张市场卡片，取消上传回到原表单，预览生成和发布请求均为零。再次确认后，隔离服务收到一份新版本，更新前后本地模板哈希一致。坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopConfirmationBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-market-confirm/validation.json`。

「我的模板」删除使用原版 420 × 132 DIP 警告框，保留原生模态窗口的归属和测试断言。Windows 200% 实窗核对弹框、警告图标、正文、按钮和居中文字，七组坐标与原版一致。取消后焦点返回模板删除按钮。分别通过底部 Toast 和工作台侧栏撤销两次删除，原配置 SHA-256 一致，每次仅重新挂载一次缩略图资源，未新增重放或编码。会话放弃复用同一警告样式，实窗验证取消保留待恢复状态，确认只删除选定会话的暂存数据并打开空工作台，两张源照片的哈希保持一致。记录位于 `artifacts/test-results/windows-library-confirm/validation.json`。

市场卡片悬停和下载淡入淡出使用原版 140ms 曲线。推荐和下载按钮按原版的 8 DIP 模糊采样，采样边界镜像延拓。Windows 200% 缩放实窗验证鼠标进入、退出和键盘焦点，始终使用同一缩略图位图。原版五个时间点、两档缩放的像素回归及实窗采样计数见 `artifacts/test-results/windows-template-market-motion-validation.json`。[CSS 背景滤镜边界](https://drafts.fxtf.org/filter-effects-2/#BackdropFilterProperty)

照片分配弹窗按原版 Windows WebView2 的四组视口实测校正列表留白、长列表 11 DIP 滚动条、Phosphor 手柄和页脚按钮。窄窗空间不足时可以滚动至「生成海报」。Windows 实窗用合成照片验证整行和手柄拖拽、替换、取消与确认。取消时源图读取、渲染和新增历史均为零。确认只渲染和编码一次海报，读取两张最终选定的照片各一次。生成图像左、中、右三区依次为蓝、绿和空槽背景白。坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopPosterAssignmentBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-poster-assignment-window/session.json`。此次 Windows .NET 10 门禁 1828 项通过，零失败、零跳过，win-x64 自包含发布成功。

照片分配后的海报生成支持取消、失败后重试和关闭时等待任务退出。任务取消写入会话，迟到的成片不会进入素材列表或编辑历史。空产物与缺失文件保存为失败。已提交的成片完成落盘后可重开、撤销和重做。Windows 200% 缩放实窗通过真实渲染器验证点击「取消任务」和关闭窗口两条路径，临时照片清理后新进程重开同一会话，无需恢复操作。重试从两张合成照片生成绿、蓝、白三个区域和一条历史，撤销与重做复用成片，解码、重放和编码计数保持一致。记录位于 `artifacts/test-results/windows-poster-job-settlement/validation.json`。

海报和拼图成片由会话保留，预览预算只清理可重建的渲染缓存。Windows 200% 缩放实窗生成一张 120 × 80 海报和一张 340 × 140 拼图，撤销拼图后关闭工作台。隔离会话的预览缓存预算降至 1 字节，临时预览被清理，两份成片的 SHA-256 保持一致。新进程打开同一会话，重做选回原拼图，再次套用模板复用原海报。重开、重做和再次套用没有新增解码、重放或编码。记录位于 `artifacts/test-results/windows-durable-products/validation.json`。

海报成片缓存按生效布局、素材内容和照片 EXIF 判断版本。重复选择内容和 EXIF 一致的照片时复用成片，原路径的固定装饰或默认主图换图时生成新版本。显式清除默认主图的固定画布保留背景，旧版默认照片继续支持从模板目录读取。Windows 200% 缩放实窗从侧栏应用同一模板，在文件路径和时间戳保持一致的条件下生成红、蓝两个 240 × 80 成片。重复应用、撤销，以及新进程重开和重做复用相应像素。记录位于 `artifacts/test-results/windows-poster-resource-identity/validation.json`。

模板库按配置及包内文件内容刷新缩略图。Windows 200% 缩放实窗用同路径、同大小、同修改时间的蓝色素材替换红色素材。再次点击侧栏卡片后，海报和该卡片一起变蓝，相邻卡片继续使用同一份缩略图。受影响的缩略图只重放、编码和发布各一次，重复点击复用成片和缩略图。恢复红色文件后，「我的模板」手动刷新从缓存加载红色缩略图，重开会话也复用已有缩略图和已生成的蓝色成片。记录位于 `artifacts/test-results/windows-template-resource-refresh/validation.json`。

固定共享图标和按 EXIF 品牌自动选择的图标，统一以渲染器实际读取的文件内容计算缩略图、成片、预览和导出的缓存键。Windows 200% 缩放实窗验证同路径、同大小、同修改时间替换品牌图标后，缩略图和成片一起更新。移走品牌文件后，两处都显示模板自带的回退图，相邻卡片继续复用已有缩略图。每种成片只重放和编码各一次。重复应用、撤销、重做和重开会话均复用已有成片。旧缓存随版本刷新，历史成片文件保留原始字节。记录位于 `artifacts/test-results/windows-shared-logo-refresh/validation.json`。

设置页按原版 WebView2 五组视口对齐页头、卡片、复选框、滑条、16 DIP 图标和按钮。980 DIP 使用单栏，981 DIP 起使用双栏。Windows 实窗核对了短窗滚动、点击解释文字切换增强 EXIF、点击滑条并用方向键调节线程、保存落盘和重新进入读回。线程数保留直接键入。键盘聚焦使用 1 DIP 深色外描边，保存按钮的图标和文字位置保持一致。诊断与日志通过「更多 → 工作台 → 诊断与日志」打开。布局坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopSettingsBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-settings-workbench/save-reload-session.json`。

「重置图标库」在同卷暂存、解包并检查内置图片，成功后才替换图标目录。下载失败、损坏包和下载取消保留个人图标，重置期间排队的导入在目录替换结束后保存。Windows 200% 缩放实窗验证取消确认后焦点回到原按钮，下载失败显示底部错误提示，关闭工作台会取消下载并清理暂存目录。使用正式发布包验证 34 个图标的原文件名和字节保持一致，其中 13 个旧 `.png` 文件按实际 JPEG 内容读取。安装后资源列表自动更新，引用自动品牌图标的模板缩略图只重放和编码各一次。实窗和文件校验位于 `artifacts/test-results/windows-logo-reset/validation.json`。

Windows 启动更新沿用旧版按本地年内日序检查的规则，仅在日序能被 3 整除时检查一次。检查和设置页复用 Windows 更新渠道及同一结果。200% 缩放实窗以旧版 WPF 的 300 × 390 DIP 窗口为参照，外框、说明滚动区和三个按钮的测量坐标一致，按钮内容居中。隔离更新服务验证标题栏拖动、最小化后恢复滚动位置、「下次再说」留在工作台和「好的」进入设置。设置页中的「获取版本」发送一次打开链接请求。全段说明文字的内容高度相差 0.68 DIP。实窗记录位于 `artifacts/test-results/windows-startup-update/validation.json`。

登录、注册、找回密码、改密和注销账号使用原版 390 DIP 客户区弹窗。原版 WebView2 五种表单和短窗注册页的尺寸、字段对齐、按钮及 Phosphor 图标位置纳入回归。独立账号窗口和工作台弹窗复用同一表单，继续通过共享服务处理凭据、验证码与注销确认。Windows 实窗在 200% 缩放下验证入口、模式切换、短窗滚动、密码遮蔽、回车提交、底部 Toast 和 Esc 返回。账号请求使用隔离替身。坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopAccountBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-account-workbench/session.json`。

开通和续费会员使用原版 720 DIP 客户区弹窗。原版 Windows WebView2 的初始、选中、创建中、待支付、窄窗和短窗六组实测覆盖套餐、按钮、图标、文字居中和订单信息。窄窗的滚动区域按原版卡片宽度显示，覆盖原版外框右侧 20 DIP 的内容。短窗可滚动至会员协议，协议链接的点击范围覆盖整行行高。Windows 实窗在 200% 缩放下从账户菜单进入，使用离线服务验证季度套餐只创建一笔合成订单、创建期间关闭保护、支付协议、重新打开支付页、轮询成功、底部 Toast 和轻影账号续费入口更新。浏览器打开失败时保留已创建的订单和支付链接，账号切换后丢弃旧请求结果。验证使用隔离服务，实际支付服务的集成验收仍待进行。坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopMembershipBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-membership-workbench/session.json`。

运营看板使用原版的固定页头和单一主滚动区，980 DIP 及以下展示两列数据卡片，981 DIP 起展示四列。原版 Windows WebView2 的十二组回归覆盖日期输入、Phosphor 图标、图表、首屏加载、错误和刷新中布局。Windows 200% 缩放实窗使用离线数据验证近七天、自定义日期、页头刷新、返回时取消查询及热门模板表横向滚动。概览、流量、内容和商业四个模块复用同一份查询结果。两个授权账号之间切换会立即清除旧数据并取消在途请求。停用隐藏的设置、多帧和看板进度动画后，滚动停稳的 2 秒内没有新增页头模糊绘制。坐标基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopAdminDashboardBrowserBaseline.json`，实窗和计时记录位于 `artifacts/test-results/windows-admin-workbench/`。

看板日期弹窗根据原版 Windows WebView2 的实窗测量实现 218 × 281 DIP 面板、周一开头的 28 DIP 日期格、年份和月份选择、清除及今天按钮。未编辑时显示 `yyyy/MM/dd`，键入时沿用 `yyyy-MM-dd`。键盘浏览只预览日期，Esc 取消预览，提交有效日期后查询一次。清空日期时保留上一份有效统计并显示字段校验。Windows 200% 缩放实窗使用离线数据验证起始日期的月份切换和选择、结束日期的清除和今天按钮。原版截图、验收截图和查询序列位于 `artifacts/test-results/windows-admin-calendar/`。

「我的模板」上传入口使用按原版 Windows WebView2 实测对齐的 420 DIP 客户区弹窗。四个 40 DIP 输入框、Phosphor 关闭图标、授权复选框、36 DIP 页脚按钮和提交进度保留原版布局。短窗可滚动到授权和操作按钮。模板发布继续复用共享市场服务，包含已有发布信息回填、标签规范化和覆盖确认。上传期间保留关闭保护，失败使用底部 Toast 并保留可重试表单。Windows 200% 缩放实窗使用离线服务验证授权、上传中 Esc、失败后重试、成功后焦点恢复以及短窗取消无请求。截图与请求序列位于 `artifacts/test-results/windows-template-upload/`。实际市场发布仍需集成验收。

正式上传流程先确认归属和云端版本，再从所选本地配置构建独立 V2 包。市场名称和版本写入发布副本，原模板文件、字体和图片保留。打包复用模板存储，只包含模板引用的资源。市场 JPEG 使用现有渲染入口，相同版本重试复用缓存；上传终态均释放临时包。Windows 200% 实窗走共享发布流程，使用替身接收预览和 ZIP，验证失败后保留表单、重试后的成功反馈和焦点恢复。两次上传请求共生成一次预览，预览哈希一致，本地配置哈希保持一致。

同一 Windows 工作台已连接生产市场验证推荐列表、关键词搜索和缩略图。隔离回归检查生产 HTTP 请求格式、归属错误、预览上传失败、元数据接口错误和 V2 字体、图标回读。记录位于 `artifacts/test-results/windows-market-publication/validation.json`。生产市场写入仍需使用获准发布测试模板的账号验收。

工作台「更多」菜单按原版对齐 192.633 DIP 内容宽度、40 DIP 行、左侧标签、右侧 24 DIP Phosphor 图标、分隔线及三层阴影。菜单溢出时单独预留 11 DIP 滚动条，底部保留已有工作台命令。安卓版二维码使用 300 DIP 工作台客户区弹窗，短窗保留原版 90% 高度上限和滚动条。Windows 200% 实窗加载正式 400 × 400 像素二维码。常规窗口和短窗中，两组二维码截图区域的 RGB 像素均与原版相同。短窗滚动 75 DIP 前后使用同一位图，Esc 和点击遮罩均将焦点还给「更多」。关闭时取消加载并释放位图，关闭工作台前等待迟到的加载结果。参照截图、DOM 坐标、像素对照和实窗记录位于 `artifacts/test-results/windows-common-image/`。

工作台「历史」菜单按原版 Windows WebView2 对齐 220 DIP 内容宽度、50 DIP 行高、24 DIP Phosphor 图标、两行文字和阴影。菜单从各自工具栏「历史」按钮左沿展开。工具栏校正后，982 DIP 客户区中的菜单左沿均位于 678 DIP。两边菜单均从客户区纵坐标 36 DIP 展开，长列表增加 11 DIP 滚动条。原生滚动区限定在实际可见客户区，360 DIP 高的窗口滚到底可完整看到最早记录及其时间。Windows 200% 实窗用合成照片验证了方向键和回车恢复裁剪、Esc 还原焦点、拖动滚动条、点击最早记录及重开保留滚动位置。打开、浏览和滚动期间预览 URL 与处理计数一致，切换已缓存的记录不新增解码、重放或编码。原版 DOM、实窗记录和逐行坐标对照位于 `artifacts/test-results/windows-desktop-history/`。

主工作台工具栏使用原版 44 DIP 外壳、28 DIP 按钮、16 DIP 单图标及 18 DIP 图文按钮图标。导出回到原版紫色、圆角和三层阴影。Windows WebView2 和原生实窗在 200% 缩放下对照了 900、982、1280 DIP 客户区宽度及空工作台、匿名、登录、调色和多帧五组状态。按钮和图标的坐标一致。模式标题行的坐标误差至多 0.235 DIP，「登录」文字框的横坐标误差为 0.531 DIP。固定对比及移除选中图片位于「更多 → 工作台」，取消任务在可取消时出现，右侧按钮坐标保持一致。实际鼠标点击子菜单可切换裁剪预览与原图，解码、重放和编码计数一致。回归通过共享控制器验证移除后的撤销和取消导出后的再次导出。坐标和实窗序列位于 `artifacts/test-results/windows-workspace-toolbar/`。

主工具栏文字复测校正了游客「登录」字样的横向位置，以及两行模式文字在 1.1 倍行高内的字形位置。多帧副标题使用实际字形的小数宽度。Windows WebView2 和原生实窗在 200% 缩放下重新核对五组状态，「登录」文字框、按钮和图标矩形一致，标题和副标题矩形最大差值为 0.005625 DIP。两行文字的首个深色像素行一致，字形边缘仍有像素差异。实际 Tab、回车、Esc 验证账号菜单和焦点恢复，随后切到多帧仍复用原预览，解码、重放和编码计数保持一致。记录位于 `artifacts/test-results/windows-toolbar-captions/validation.json`。

Windows 常规字重映射使用按字重隔离的系统字形缓存。预先测量粗体后，「统一海报模板」的深色像素从 894 恢复为原版的 716，深色像素位置一致，边缘 RGB 通道最大差从 93 降到 6。新版在分别预载 400、500 和 700 字重后得到相同的副标题像素。五组 Windows 200% 实窗覆盖标准、空工作台、已登录、调色和多帧，标题和登录文字的部分字形边缘仍有差异。实窗打开账号菜单、Esc 恢复焦点并切换调色与多帧，预览地址和解码、重放、编码计数一致。独立进程回归比较副标题位图和布局宽度。记录位于 `artifacts/test-results/windows-toolbar-glyphs/validation.json`。

Windows 200% 缩放实窗逐项对照了主工具栏七个按钮的 Tab 焦点。圆角为 7 DIP，使用 12% 的前景色底纹，鼠标悬停使用 4%。导出聚焦时在紫色上叠加白色，按钮、图标和文字坐标保持稳定。回归覆盖空工作台跳过禁用的撤销、重做和历史按钮。实窗以回车打开账号菜单，按 Esc 关闭并将键盘焦点及底纹还给「登录」。整个序列复用原预览，解码、重放和编码计数保持一致。坐标和实窗序列位于 `artifacts/test-results/windows-workspace-toolbar-focus/validation.json`。

工作台左侧四个模式按钮使用原版 8 DIP 圆角、12% 键盘焦点底纹、4% 悬停底纹和鼠标、键盘波纹。900 × 640 DIP 客户区的 Windows 200% 缩放实窗对照了按钮、底纹、Phosphor 图标和居中文字，16 组矩形坐标一致。实测鼠标进入多帧、空格进入调色、回车恢复预设，再用空格进入裁切并按 Esc 取消。整个序列复用当前照片和原预览地址，历史、解码、重放和编码计数一致。坐标和实窗序列位于 `artifacts/test-results/windows-workspace-mode-rail/validation.json`。

调色侧栏的操作按钮和风格按钮使用原版 12% 键盘焦点底纹、4% 悬停底纹与鼠标、键盘波纹。参考图卡片保留 1 DIP 深色外描边，多帧素材行使用向外偏移 1 DIP 的 2 DIP 外描边。Windows 200% 缩放实窗验证了描边两侧的实际像素、鼠标导入一次参考图、空格选中调色风格，以及取消一个合成帧后重新进入多帧仍能恢复已保存角色。多帧聚焦和勾选复用当前预览，历史和处理计数保持一致。四处实测焦点按钮的最大坐标差为 0.009375 DIP。基准和实窗记录位于 `Watermark.Avalonia.Tests/Fixtures/DesktopSidebarInteractionBrowserBaseline.json` 和 `artifacts/test-results/windows-workspace-sidebar-interaction/validation.json`。

导出面板的 12 组原版浏览器坐标回归覆盖常规、窄窗、滚动、自定义尺寸、目录、待应用、进度和结果。Windows 200% 缩放实窗用真实保存服务批量写出 JPEG、PNG 16 和 TIFF 16。测试文件保持原图尺寸，两个高精度格式的位深从文件头验证。系统文件夹选择器取消时未创建任务或文件，重新选择后写入指定目录。相同设置下重复导出 JPEG 和 PNG 使用重名后缀，文件哈希一致，解码、重放和编码计数保持一致。回归覆盖排队时连击只启动一次、渲染前取消并保存已取消的任务记录，以及切换会话后忽略迟到的目录错误。实窗记录位于 `artifacts/test-results/windows-workspace-export/validation.json`。

导出取消后，工作台先恢复导出按钮，再显示取消 Toast。原回归继续验证渲染开始前取消时记录落盘、无文件写入和无新增渲染，以及从同一面板立即再次导出。

批量导出进度将控制器的百分数转换为进度条比例。取消时，结果列表保留本次已保存的照片，任务记录保存实际写入的素材 ID。取消重试时，已处理的结果替换对应旧结果，保留仍失败的照片。移除失败照片会停用对应重试，撤销移除后可继续重试。Windows 200% 缩放实窗验证三张合成照片，模拟两个保存错误后更改当前勾选，再重试失败项。处理第二张时进度显示 50%。取消后保留两个已经写入的 JPEG，最后一次重试仅写入剩余照片。三个源文件和先前输出的哈希保持一致，重试期间解码、重放和编码计数保持一致。记录位于 `artifacts/test-results/windows-export-cancel-retry/validation.json`。

重试期间保留原结果行，完成后在原位置更新已重试的行。底部 Toast 只计本次导出，「打开目录」指向本次写入的位置。Windows 200% 缩放实窗使用真实保存服务验证同名文件夹和文件都保持原样，成片顺延命名，结果行显示实际文件名。重试一次只写入失败照片，解码、重放和编码计数没有增加。另一次在第二张照片保存时关闭工作台。重新启动后恢复同一会话和已取消的任务记录，首张成片的哈希一致，第二张未生成文件。回归还覆盖关闭时仍未返回的目录选择器以及并发保存的同名冲突。实窗记录位于 `artifacts/test-results/windows-export-settlement/validation.json`。

新建工作台或确认打开最近工作台时，已开始的导出、多帧、拼图和海报任务先在旧会话中结算。取消「最近工作台」列表会继续当前任务。尚未返回的系统文件夹选择器不会阻塞切换，迟到的目录结果不会写入新会话。Windows 200% 缩放实窗在第二张 JPEG 保存期间新建工作台，旧清单记录为已取消并保留首张照片的结果 ID，首张 JPEG 哈希一致。新工作台可立即编辑，素材、历史和导出结果均为空。最近工作台的确认及取消通过桌面控件回归验证。记录位于 `artifacts/test-results/windows-workspace-switch-jobs/validation.json`。

底部 Toast 沿用原版 Windows WebView2 的水平居中、5 秒显示时间、深色或错误背景，以及撤销按钮的字距与垂直居中。200% 缩放实窗对照检查更新、导出错误、撤销删除和窄窗三行消息四组样本，已测矩形的最大差值为 0.005 DIP。实际工作台通过「设置 → 检查更新」和隔离服务验证成功提示、错误提示替换与自动隐藏。实窗 Tab 和回车执行撤销回调一次。坐标、计时和渲染计数位于 `artifacts/test-results/windows-toast/validation.json`。

多帧面板的 12 组原版坐标回归覆盖宽窄布局、素材、进度及高级参数。Windows 200% 缩放实窗验证三个 Light 帧、一个 Dark 帧和指定参考帧。画布显示实际 1600 × 1060 合成代理图，重复预览复用原地址和位图，解码和编码计数保持一致。应用生成 3200 × 2120 的 16 位母版，新增一条历史，撤销及重做分别恢复源图和同一母版。另用四张 6200 × 4100 合成照片在处理时点「取消任务」，会话保留取消记录与原素材，未新增历史或母版。从「最近工作台」重开后正常进入编辑。回归覆盖排队时重复应用、取消后的迟到进度、原生显示像素及切换会话等待预览退出。实窗记录位于 `artifacts/test-results/windows-workspace-multiframe/validation.json`。

多帧结果发布后，母版、历史和完成状态继续写入会话。已完成的任务忽略迟到的取消命令。Windows 200% 缩放实窗应用 540 × 360 星轨合成，送达迟到的工具栏取消命令后，仍显示完成的合成预览。新进程重开、撤销及重做后，16 位母版的路径与哈希一致。工作台的解码、操作重放和编码计数没有增加。记录位于 `artifacts/test-results/windows-workspace-switch-jobs/validation.json`。

空工作台首次进入多帧时，Windows 桌面沿用原版的「银河堆栈」默认配置，并在同一次会话写入中保存模式和参数。星点配准、自动合成算法、曝光归一化、坏点修复和有效区域自动裁切使用原版默认值。Windows 200% 缩放实窗验证取消编辑恢复该配置，手动保存「星轨」和 Sigma Low 3.7 后，新进程重开同一工作台并再次进入多帧，仍显示保存的选项和数值。过程中没有创建图像历史、执行解码、重放或编码。记录位于 `artifacts/test-results/windows-multiframe-defaults/validation.json`。

调色风格的名称框垂直居中，普通刷新保留正在输入的名称。预设选中状态随配方 ID 更新。新建空白调色会解除高亮，取消未应用调整会恢复已应用风格。Windows 200% 实窗在调节曝光后保存命名预设，新进程重开验证名称、曝光值、预设文件哈希和选中状态。删除使用桌面 420 DIP 警告弹层，取消保留文件和选中状态，确认仅移除预设文件。保存和删除前后的预览地址、解码、重放、编码及历史计数一致。回归覆盖延迟保存、连续操作和删除其他预设时保留当前选中。记录位于 `artifacts/test-results/windows-color-presets/validation.json`。

「更多 → 工作台 → 拼接图片」沿用桌面工作台按钮主题，统一方向选择、素材操作及页脚的 Phosphor 图标与内容居中。Windows 200% 缩放实窗验证添加素材、上移、保存纵向配置及取消临时改动。两张素材各解码一次，拼图编码一次。撤销恢复源图，重做重新选中同一份 400 × 482 拼图并复用画布位图。单张 JPEG 导出保持尺寸及蓝、白、红三个采样区域。处理三张大图时取消，持久化记录为已取消，源素材、历史和原预览均保留。重开会话后无需恢复操作。回归另外覆盖取消后返回的迟到产物，以及结果发布后收到取消仍能重开已完成的拼图。实窗记录位于 `artifacts/test-results/windows-workspace-collage/validation.json`。
