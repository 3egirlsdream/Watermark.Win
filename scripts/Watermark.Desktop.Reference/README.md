# 原版桌面视觉参照

新建模板使用 `http://127.0.0.1:5127/new-template-compare`，直接渲染原 `WMNewPosterTemplateDialog` 与 Masa 组件，覆盖桌面/触摸、310/390/400px、跟随主图、固定比例、关闭主图、已选图片、空名称、失败和创建中共 14 个状态。执行 `python scripts/capture-new-template-baseline.py` 保存原 DOM 几何、文字、计算样式及五个源码哈希。根卡片和按钮的部分 scoped CSS 实际未穿透组件边界，基准保留浏览器中生效的 4px 圆角、36px 按钮和紫色主题，不把预期 CSS 当作测量。静态 SSR 激活器只设置原组件私有状态；Masa 文本框依赖脚本的输入值/字形、legend 缺口、聚焦和动态校验不在此基准的证明范围，原生输入绑定另行检查。参照 JS 空模块仅供原组件静态释放使用，不修改产品组件或调用照片处理、市场服务。

编辑器选择器使用 `http://127.0.0.1:5127/editor-select-compare`，直接渲染原 `MacSelectionInspector`、`ExifConfig` 和 `CompactFontStyleEditor` 的 12 组桌面/触摸状态，包含字体缺失、自定义日期/分隔符、旧来源、字体回退与窄字体栏。执行 `python scripts/capture-editor-select-baseline.py` 保存实际选项、文字、颜色、字体和几何；原生测试在采用这些控件的宿主中匹配原版调用宽度，检查选择器内部留白/行高/溢出，不据此宣称外层编辑器布局一致。参照进程使用独立的空字体目录 `artifacts/reference-select-fonts`，避免读取用户字体或生成其预览；样式组件所需字体文件名为纯字符串样本。

下拉框使用 `http://127.0.0.1:5127/select-compare`，直接渲染原 `WmSelect<int?>`，采集 13 个浅色/深色、140/240/340px、选中、禁用/只读、空列表、12 项滚动、触摸尺寸和焦点状态。执行 `python scripts/capture-desktop-select-baseline.py` 保存原 DOM 的尺寸、计算样式及源码哈希；原生测量不参与基准生成。`content-240` 显式继承 `content-box`，复现实际多帧 inspector 的继承关系（按钮比声明宽度多 18px、高度多 2px，选项溢出形成横向滚动条）；普通页面继承 `border-box`。单状态如 `/?select-reference&case=content-240&w=240`。初始展开通过参照专用激活器设置原组件字段，焦点通过浏览器 focus 设置；该静态 SSR 工具不用于证明 Blazor 点击/键盘交互或全页面像素一致。

加载圆环使用 `http://127.0.0.1:5127/spinner-compare`，直接渲染原预览中的 `MProgressCircular`，把旋转和虚线伸缩动画暂停在十二个时间点（0–2800ms，含 1400ms 循环边界）。执行 `python scripts/capture-desktop-spinner-baseline.py`，采集实际 SVG viewBox、圆心、半径、线宽、颜色、CSS 矩阵、虚线长度/偏移和关键帧；浏览器再把原圆和计算后的变换序列化成独立 SVG，生成 1×/2× PNG 对照。这些 PNG 是矢量组件的浏览器光栅化产物，未截取完整页面，不包含原生测量值。单时间点如 `/?preview&busy&spinner-ms=700`。Masa CSS 固定为仓库引用的 1.11.9，并记录其 SHA-256；原版源组件和主题保持原样。

调色参数面板使用 `http://127.0.0.1:5127/color-inspector-compare`，直接渲染原 `WMDesktopModeInspector` 的 ColorGrade 分支、MacSlider 和紧凑曲线组件，共 18 个状态，覆盖 310/340/420px、基础参数、四通道曲线、HSL、参考图、自动值、禁用、无图及短窗口滚动。运行 `python scripts/capture-desktop-color-inspector-baseline.py`，基准仅来自原版 DOM，保留实际读数、计算颜色及七个原版源码哈希。单状态如 `/?color-inspector&case=reference-310-740&w=310&h=740`；静态渲染前通过参照专用激活器设置原组件展开分类和通道，组件标记与 CSS 保持原样。输入样本由两个对照项目共用，不含原生测量数据，也不调用照片处理管道。

多帧参数面板使用 `http://127.0.0.1:5127/multi-inspector-compare`，直接渲染原 `WMDesktopModeInspector` 的 MultiFrame 分支，采集 310/340/420px、空素材、银河、能力受限、运行中、14 帧滚动、高级设置展开及短窗口到底部共 12 个状态。运行 `python scripts/capture-desktop-multi-inspector-baseline.py`，基准仅来自原版 DOM。单状态如 `/?multi-inspector&w=340&h=820&sky&advanced`，可附加 `&empty`、`&many`、`&unavailable`、`&busy`、`&scroll=bottom`；脚本只为原生 `<details>` 设置 open 属性，关闭时排除其未显示后代的布局记录。所有状态含 Masa 动态主题，不调用合成引擎。

裁切参数面板使用 `http://127.0.0.1:5127/crop-inspector-compare`，测量原 `WMDesktopModeInspector` 的 Crop 分支：310/340/420px、短窗口、修改参数、展开拉直及无图片共 9 个状态。执行 `python scripts/capture-desktop-crop-inspector-baseline.py` 生成仅来自原版 DOM 的基准；单状态如 `/?crop-inspector&w=340&h=820&modified&expanded`，无图片使用 `&no-source`。静态 SSR 的展开状态由参照专用组件激活器在初次渲染前设置原组件字段，标记和 CSS 仍来自原组件；该工具不用于交互验收。

参照页现直接渲染原 Masa `MAppThemeStylesheet`，补齐宿主运行时生成的默认主题，裁切应用按钮实际为 `#4318FF`。此前静态参照未挂载该主题，已有几何测量仍有效，但不能作为所有主题颜色已一致的证据。裁切的 9 个基准已用完整主题重新采集，报告同时记录角度等宽数字的浏览器逐字符宽度。

模板侧栏使用 `http://127.0.0.1:5127/template-sidebar-compare`，独立测量原 `WMDesktopModeSidebar` 的 Template 分支：260/300px、空列表、选中、缺图及 12 张模板滚动共 8 个状态。完成后执行 `python scripts/capture-desktop-template-sidebar-baseline.py`；该脚本只读原版浏览器报告，不读取原生测量。单状态查看用 `/?sidebar&mode=Template&w=300&h=600&selected`，也可附加 `&empty`、`&missing` 或 `&many`。参照的搜索符号仍为原版字符，原生按图标规范改用 Phosphor Regular 并保持该字符的横向占位。

工作台侧栏使用 `http://127.0.0.1:5127/sidebar-compare` 测量原 `WMDesktopModeSidebar` 的 12 个裁切、调色和多帧状态，包括 260/300px、参考图、选中风格、长名称、滚动及缺图。完成后运行 `python scripts/capture-desktop-sidebar-baseline.py`，仅从原版 DOM 报告生成测试基准。单独查看如 `/?sidebar&w=300&h=400&mode=ColorGrade&reference&selected&many`，模式可改为 `Crop` 或 `MultiFrame`，`&empty`、`&missing` 分别切换空风格及缺图。字体、字重、字距和 text-indent 均保留实际计算样式，避免只按 CSS 声明推断 Masa 的最终排版。

模式及素材栏对照入口为 `http://127.0.0.1:5127/chrome-compare`，依次在四个真实浏览器宽度及七种素材状态中渲染原 `WMDesktopFeatureRail`、`WMDesktopMediaStrip`。测量完成后运行 `python scripts/capture-desktop-chrome-baseline.py`，基准只读取原版 DOM 报告。单独查看用 `/?chrome&rail&viewport=900` 或 `/?chrome&w=274&h=220&stars`；其他素材状态可加 `&empty`、`&missing`。模式栏测量以 iframe 的真实宽度触发 CSS 断点，`viewport` 仅设置对应容器宽度；在独立窗口查看时也应使用对应视口。

在 Windows 浏览器中渲染原版 `WMDesktopModeInspector`、`WMExportPanel`、Masa 按钮和公共数值组件，保留编译后的 CSS 隔离属性，按 WPF 宿主 `index.html` 的顺序加载原始样式。不会复制或修改组件 CSS。工作区外围使用最小四栏容器，挂载 `MainViewOSX` 的真实 CSS 隔离属性；它用于测量栏宽，不代表整个工作台的功能或视觉验收。

从仓库根目录运行：

```powershell
dotnet build scripts/Watermark.Desktop.Reference/Watermark.Desktop.Reference.csproj -c Release -m:1
dotnet run --project scripts/Watermark.Desktop.Reference/Watermark.Desktop.Reference.csproj -c Release --no-build
```

打开 `http://127.0.0.1:5127/compare`，浏览器会分别在八个独立 iframe 视口中测量原版工作区宽度（900、1000、1119、1120、1121、1280、1360、1920px），以及 310/340px 导出面板。也可打开 `/?inspector&w=340&h=820&id=export-340` 单独查看面板。探针等待字体和布局完成，将 DOM 尺寸、计算样式和视口信息写入 `artifacts/test-results/original-browser-*.json`。截图通过正常浏览器界面查看。

导出完整对照使用 `http://127.0.0.1:5127/export-compare`：依次测量 12 个状态，包含滚动条出现/消失、310/340/420px、JPEG/PNG、自定义尺寸、目录、进度、结果、待应用提示及滚动到底部。每次只挂载一个原版组件，写完报告后移除，页面最后显示“已完成 12 个原版导出状态测量”。此时执行 `python scripts/capture-desktop-export-baseline.py`，仅从原版浏览器数据生成原生测试使用的几何基准；脚本不会读取原生 UI 测量值。JSON 也保留原版组件与宿主样式的源码哈希。目录状态已修正原版 `DestinationPath` 缺少 `@` 导致字符串被当作固定文字的问题，并由两个 TFM 的真实渲染测试覆盖。

测试页使用静态服务端组件渲染、固定一张虚拟照片及模拟 JS/触觉服务。不会调用照片渲染、文件选择、账号或真实导出；交互行为仍由工作台测试验证。参照页没有加载 Blazor 交互运行时，所以不用于滑条等交互验收。字体解析、浏览器版本及缩放会影响文字像素，JSON 会记录声明字体和设备缩放；单凭该记录不能证明各平台字体像素相同。

预览区域对照入口为 `http://127.0.0.1:5127/preview-compare`，依次测量 17 个空状态、图片、加载、原图及调色状态，包括预览区宽度 274、300、320、334、348、369 和 370px 时的工具栏。组件直接使用原 `WMDesktopPreviewWorkspace`，图像为固定 240×160 SVG；颜色引擎替身会拒绝照片渲染调用。单独查看使用 `/?preview&w=660&h=650&id=preview-screen`，附加 `&empty`、`&busy`、`&original` 或 `&color` 切换状态。原生占位及 EXIF 图标使用 Phosphor Regular 并保留原图标尺寸。

使用 Windows WebView2 打开 `/?preview&w=369&h=600&toolbar-states`，先按 Tab 聚焦「按住看原图」，再按 Tab 聚焦 EXIF，最后将指针移到 EXIF。每个状态等待 300ms 采集稳定样式。批量报告和交互报告齐备后执行 `python scripts/capture-desktop-preview-baseline.py`。回归检查覆盖两组文案的换行、控件边界、EXIF 图标居中和焦点或悬停时的稳定样式。
