# 原版实时交互参照

在仓库根目录运行 `dotnet run --project scripts/Watermark.Interactive.Reference/Watermark.Interactive.Reference.csproj -c Release`，打开 `http://127.0.0.1:5128/`。参照加载实际原版 `WMNewPosterTemplateDialog`、Masa 1.11.9 JS 模块、宿主 CSS 和共享 scoped CSS，使用真实 Blazor server 事件处理。只在组件创建前把原版名称初始化为“测试模板”；不会修改产品组件。

脚本依次聚焦、清空、失焦、输入纯空格、恢复名称；每步等待 900ms，让原版 600ms 标签抖动和过渡结束。`/?case=blank` 从空名称开始重复该序列。执行 `python scripts/capture-live-new-template-field-baseline.py` 从十六份原版报告生成测试基准；原生数据不参与生成。

报告包含 DOM 尺寸、输入值、校验文字和计算样式，并把原文本框 DOM 克隆后内联计算样式，以 SVG foreignObject 在浏览器生成字段绘制参照。这是独立 DOM 光栅，不是整窗截图；不证明 WebView 键盘/IME、完整页面字体像素或动画逐帧相同。原生测试另检查边框的实色采样、缺口边界和厚度，不把字段外被裁切的浮动标签区域当作完整截图对比。

`/?case=desktop&outer=desktop` 使用桌面调用处的原版 MDialog 属性，实按 Esc 后保存关闭状态。`/outer-compare` 采集 390×844、768×600、310×400 的移动全屏弹窗及 1280×300 的桌面短窗口。移动全屏显示、桌面非 persistent、400px 宽度与各自 ContentStyle 均按原调用处配置；这些外层数据用于后续布局适配，不说明原生外层已经一致。768px 参照运行在鼠标浏览器中，不能替代真实 coarse pointer 平板。

宿主监听本机 5128 端口。选图服务提供合成文件名，模板市场查询返回合成记录，新建模板服务返回失败样本。`/measure/{name}` 保存参照报告到忽略的 `artifacts/test-results/`。

`/desktop-dialog-compare` 为后续浏览器验收提供四种桌面尺寸/策略的原版弹层。`/overlay-defaults` 单独输出未改动 Masa `MOverlay` 和 `MDialog` 的服务端标记；前者提供黑色 scrim，透明度来自包内 `.m-overlay__scrim{opacity:var(--m-overlay-opacity,.32)}`。SSR 不运行 portal/焦点脚本，因此该端点不能替代浏览器计算样式或点击行为验收。`capture-desktop-new-template-dialog-baseline.py` 只读取已有 925×923、1280×300 实时浏览器矩形以及这份包默认值，不混入原生测量；原版短窗口外框是 270px，内部 445px 卡片溢出，原生保留外框并让正文滚动。

`/poster-assignment-markup` 渲染真实 `WMPosterPhotoAssignmentDialog`，使用两份只含名称、拒绝读取的照片来源和三个槽位。原组件曾引用未打包的 `dots-six-vertical`，现复用同一 Phosphor Regular 六点图标旋转 90°；两套 TFM 的真实组件渲染检查覆盖此错误。该端点可核对卡片/页脚没有父 scoped-CSS 属性、内部原生标签有该属性，不能当作浏览器矩形或像素参照。素材分配的原生布局检查读取原 CSS 规则和 Masa 默认值，另保存六组原生光栅；它们没有被冒充为原版截图。

`/poster-assignment` 在原版桌面调用处的 560px persistent MDialog 中打开同一组件，`?long=true` 使用十五份照片和一个空槽。弹窗过渡结束后，Windows WebView2 宿主可从 `poster-assignment` 消息读取视口、元素边界与计算样式。原版 1280×850、900×520 长列表、600×480、601×480 四组视口以 200% 缩放采集，用于桌面布局回归。

`/desktop-settings` 在原版功能中心内加载 `WMDesktopSettingsPage`。使用离线合成的账号、缓存和版本状态。浏览器通过 `desktop-settings` 消息报告页头、卡片、控件和滚动区域的矩形。回归基准使用 1280×850 普通状态、1100×600 短窗、980×850 和 981×850 断点，以及 1280×850 的 `?signedIn=true&updateAvailable=true`，均以 200% 设备缩放采集。

`/desktop-account?mode=login` 在原版 390px MDialog 中加载账号表单。也可切换 `register`、`recover`、`change-password` 和 `delete`，账号来自离线替身。WebView2 宿主监听 `desktop-account` 消息，采集五种 1280×850 表单和 900×480 注册页的矩形，以及邮箱框聚焦后的边框和阴影。

`/desktop-membership?phase=idle` 在原版 720px MDialog 中加载会员表单，另有 `selected`、`creating` 和 `pending` 三个阶段。套餐和订单均由离线服务提供。WebView2 宿主监听 `desktop-membership` 消息，报告弹窗、套餐、订单、按钮和图标的矩形及计算样式。回归基准使用 1280×850 的四个阶段，以及 760×900 和 900×480 两个初始视口，设备缩放为 200%。

`/desktop-admin?state=overview` 在原版功能中心外壳中加载 `AdminDashboard`，经营数据来自离线服务。WebView2 宿主监听 `desktop-admin` 消息。概览按 900、980、981、1280 和 1680px 的整窗宽度采集，另外记录短窗滚动 340px，以及 1280×850 的首次加载、错误、刷新中、流量、内容和商业状态，设备缩放为 200%。

`/template-library` 加载原版 `WMDesktopTemplateLibraryPage`，在独立临时目录通过共享模板存储和索引创建两份合成模板。可在可见 WebView2 点按缩略图，或从「新建模板」按 Tab 前往「上传」和「编辑」。新建和编辑回调在页面底部显示请求，合成缩略图来自现有索引工作线程。

`/template-library?measure=wide` 记录页头、搜索框以及第一张模板内按钮和图标的浏览器坐标。在原版窗口点击搜索框并按 Tab，报告同时记录焦点描边的计算样式。`/template-library-compact` 使用 900px 的实际浏览器视口验证窄窗排列。坐标相对模板管理区，参照组件未包含桌面功能中心外壳。

`/desktop-template-upload` 在原版 420px MDialog 中打开真实上传表单。名称、描述、点数和标签由离线服务提供。勾选授权后可查看上传中和失败状态，整个流程使用合成模板。Windows WebView2 在 200% 缩放下采集了 982 × 625 和 982 × 365 两组视口，回归坐标以白色卡片为原点。

`/desktop-common-image` 使用原工作台工具栏和 300px MDialog。点「更多 → 安卓版」后，原组件显示当前二维码。200% 缩放下分别采集 982 × 625 和 982 × 250 的客户区，以及菜单未滚动、二维码初始和短窗滚动到底部的状态。

`/desktop-history` 使用原工作台工具栏和三个合成历史记录，`?long=true` 使用 24 条。点「历史」查看时间、已撤销状态和两种图标，选择记录后可从页面上的游标读数确认生效。Windows WebView2 下分别使用 982 × 625 和 982 × 360 的客户区，系统缩放为 200%。

同一入口可使用 `?empty=true` 查看无文件时的禁用按钮，`?signedIn=true` 查看合成账号头像，`?mode=ColorGrade` 和 `?mode=MultiFrame` 查看模式标题。在 900、982、1280 DIP 客户区宽度下采集工具栏、按钮、图标和文字的坐标。参照只提供合成数据。

`/inspector-header` 加载真实属性检查器。可用 `?kind=canvas`、`?kind=container`、`?kind=logo` 和 `?kind=line` 切换合成选区，默认选中文字。使用 `?width=265&locked=true&hidden=true&longName=true` 测量窄面板中锁定、隐藏的长名称文字。200% 缩放的 Windows WebView2 采集标题、图标、滚动槽和文字摘要坐标。

`/layer-tree` 在 248 DIP 面板内加载原版桌面图层树和四个合成图层。通过添加按钮、容器右键和重命名实测菜单、文字及 Phosphor 图标位置。可用 `?empty=true` 查看空态，`?extraLayers=30` 查看滚动槽与图层行宽度。拖拽过程继续由原参照脚本记录。

`/designer-canvas` 将原版工具栏、图层列表、画布和属性面板放入 1100 × 850 DIP 桌面网格。使用 `?shape=portrait&clientWidth=982&clientHeight=625` 查看纵向模板，`?shape=small&clientWidth=1014&clientHeight=640` 查看小画布。等首次自动适配完成后读取画布矩形、缩放读数和投影，再操作滚轮、放大及适合窗口。

`/responsive-designer` 在原版 Windows 全屏弹层中加载完整 `WMTemplateDesigner`，模板写入隔离的参照库。`?shape=portrait` 和 `?shape=small` 可切换纵向和小画布样本。以 WebView2 实际客户区宽度切换 1041 和 1040 DIP，查看图层栏、画布与属性栏的响应式列宽，等预览首次适配后读取画纸矩形。回归基准使用 200% 缩放下 887 至 1280 DIP 的九组实测。

`/auxiliary-shell?measure=wide` 使用原版功能中心外壳和「我的模板」组件。可点左栏切换标题和选中项、点返回核对退出回调。`/auxiliary-shell-compact` 在 900px 视口展示有管理员权限时的运营入口。其余页面仅切换外壳状态，各页内容由独立参照验收。

`/resource-library?measure=standard` 使用原版「图标与字体」页面和功能中心外壳，资源由离线服务提供合成图标和字体记录。点「字体库」保存切换后的卡片和按钮坐标。`/resource-library-compare` 提供 900px 和 1280px 的浏览器视口，`/resource-library?measure=empty&empty=true` 采集空图标列表。坐标以资源管理区为原点。

`/template-market-compare` 在功能中心内依次渲染原版市场的 900、1040、1041、1280px 以及 900px 空结果。1040px 参照包含搜索词和清除按钮，1280px 参照包含管理员按钮。打开 Windows WebView2 采集后执行 `python scripts/capture-desktop-template-market-baseline.py`，生成以市场内容区为原点的回归基准。市场列表样本来自本地替身，包含推荐、已添加、空缩略图、认证作者和下载计数。

`/template-market?measure=motion&admin=true` 在同一页显示条纹缩略图。将指针移入卡片再移出，脚本通过 Web Animations API 记录两组 0、35、70、105 和 140ms 的原版过渡帧。WebView2 宿主监听 `market-motion` 消息，在 `enter` 和 `leave` 各完成时用 `CapturePreviewAsync` 保存 `original-template-market-motion-enter.png` 和 `original-template-market-motion-leave.png`。执行 `python scripts/capture-desktop-template-market-motion.py`，从原版帧和像素生成基准。
