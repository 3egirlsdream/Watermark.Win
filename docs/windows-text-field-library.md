# Windows 文字编辑字段库

范围遵循 [Windows / .NET 10 目标](windows-avalonia-goal.md)。没有修改原 Razor、模板模型或原测试的模型/像素断言。

原版参照现可通过可见的 WPF WebView2 验收宿主运行。它只加载本地交互参照服务中的未修改 `ExifConfig` / MDialog、原宿主 CSS 与 Masa.Blazor 1.11.9；浏览器配置隔离，不读取用户照片、模板或浏览器配置。初次验证用忽略目录内的最小宿主，随后加入 `scripts/Watermark.Interactive.Reference.Windows` 以便复现，两个窗口均完成五组测量。没有读取原生布局回填参照。

五组实际视口为 1280×850、900×600、1100×300、720×500、640×500。原生弹层的五组边界与实测一致。三个桌面展开字段库的视口另比较标题、搜索框及输入框、分类按钮、滚动区域、全部八个常用字段行、名称、示例、插入按钮与 Phosphor Regular 图标的位置/字号/字重。原滚动容器保留 10px 固定留白，原生字段库和左侧编辑区均已补齐；分类按钮在该布局中实际拉伸至 29px，不能只按 28px 最小高度推断。

字段库使用原 62px 标题、36px 搜索框、39px 横向可滚动分类栏、60px 字段行及 29px 插入按钮。示例与名称分为两行，不再额外显示英文 Key，英文仍可用于搜索。恢复清除搜索、搜索图标、“已使用”横向标记、行与插入按钮悬停、空结果图标和说明。字段选择复用 `WMTextContentFields.Filter`，插入复用原脱离模板的草稿流程；已移除的旧行、隐藏控件及释放后的按钮不能继续插入。

新增五项检查覆盖原源文件哈希、三组浏览器几何，以及搜索/清除/插入/使用次数和旧控件失效；原五组外框检查也加入实际浏览器基准，保留原数值断言。基准为 `Watermark.Avalonia.Tests/Fixtures/DesktopTextContentBrowserBaseline.json`，包含原源文件与原始测量的 SHA-256。

实窗发现输入搜索词后，动态替换列定义使清除按钮沿用此前被夹到输入列的布局位置。新增“不与输入框重叠、间隔至少 7px”的断言复现失败后，改为固定三列，隐藏的 Auto 列不占空间，以子项留白表达原 flex gap。修复前后日志为 `desktop-text-field-clear-before.log` / `desktop-text-field-clear-after.log`，修复后相关 68 项通过，浏览器空搜索几何断言也继续通过。

复现步骤（均为 .NET 10）：先从仓库启动 `scripts/Watermark.Interactive.Reference`，再运行 `scripts/Watermark.Interactive.Reference.Windows`。默认打开本地 `/text-content-compare`，页面完成后运行 `python scripts/capture-text-content-baseline.py`。参照窗口地址栏只接受 `http://127.0.0.1:5128`，可打开 `/text-content?case=manual` 查看并操作原编辑器。需要指定隔离数据位置时，运行前设置 `WM_REFERENCE_PROFILE`。

这轮宽窗口的实窗与门禁证据汇总为 `artifacts/test-results/windows-text-field-library-validation.json`。窄窗口的后续核对见下文。

## 内容工具栏和片段设置

在 WebView2 参照宿主打开 `/text-segment-compare` 可采集自定义文字、EXIF、换行和空内容四种场景。运行 `python scripts/capture-text-segment-baseline.py` 更新相应测试基准。回归比较片段、控件、图标、设置卡片及输入框边界，覆盖禁用按钮状态，并检查离开片段后旧控件无法继续编辑。

桌面原生版恢复了 112px 内容区、30px 片段、32px 工具栏操作、28px 排序和删除按钮，以及自定义文字的宽窄双列和 EXIF 的三列设置。片段设置标题和示例随草稿更新。已导入的干支日期值继续随配置保存，当前桌面表单与原版一致，只显示日期格式选项。

## 照片来源

多照片模板显示带 Phosphor 图标、说明和下拉选择器的横排。选择器最窄 150px，长名称最多占行内可用宽度的 48%，超出部分省略。旧配置的失效来源 ID 仍会显示，只有一个来源时隐藏整行。可在 WebView2 参照打开 `/text-segment-compare?group=sources`，用 `python scripts/capture-text-segment-baseline.py --sources` 更新四组几何基准。

Windows 客户区弹层现允许其下拉浮层获得鼠标和键盘焦点。回归检查键盘聚焦选项、Esc 收起、鼠标改选、取消、完成和撤销。完成前只更新文字草稿，完成后只新增一次合成并读取新照片的 EXIF，原生输出与共享渲染逐像素一致。

## Windows 窄窗口

WebView2 参照的 `/text-content-compare?group=responsive` 测量了 761×600、760×600、640×500，以及同一 640×500 视口打开字段库的布局。运行 `python scripts/capture-text-content-baseline.py --responsive` 可更新四组基准。宽窄断点按 Windows 客户区的 760px 计算。

窄版恢复 58px 头部、72px 固定底栏和 46px 完成按钮。编排区使用两行居中按钮，片段设置为单列，末尾提供逐片段排序。字段库从头部下方覆盖滚动区与底栏，保留原版的搜索、插入后继续浏览、返回与关闭行为。Esc 返回内容编辑，切换窗口宽窄时保留字段库状态和草稿。字段已使用次数保持 18px 高，搜索框只有外框，插入图标保持居中。

640×700 Windows 隔离实窗已核对插入字段、Esc、滚动、调整片段顺序和底栏完成。完整字体像素、部分禁用与交互样式继续纳入 Windows 整版验收。

## Windows 字形与搜索图标

原版参照 `/text-content?case=typography` 用当前 DOM 的计算样式测量了 14 处文字，包括头部按钮、片段计数、中英混排预览和三个输入框。测量来自 2× Windows WebView2，保存在 `DesktopTextTypographyBrowserBaseline.json`。原版加载的是原 `ExifConfig` 和宿主 CSS，基准记录字形前进宽度、字号和行高。

在装有 MiSans 的 Windows 上，字体缓存先请求 500 或 700 时，编辑器原先会把这两种字重用于常规的片段计数、自定义文字、片段设置和字段搜索。先请求 500 时，计数宽度为 53.505px，原版为 52.704px。计数现复用 `NativeCssTextBlock`。输入框及其占位文字使用原 CSS 常规字重对应的实际系统字面，三个冷启动顺序都得到 MiSans Regular。在同字体下，14 处字宽与原版测量的误差不超过 0.015px。16px Phosphor Regular 搜索图标恢复原版的 `#8995A5`，并在搜索框内垂直居中。

Windows 2× 实窗验证了输入、搜索、清除、取消、完成和撤销。草稿输入和取消期间，画布的解码、布局和合成次数保持为 1。完成新增一次合成及一条撤销记录，撤销恢复原模板 JSON。证据汇总为 `artifacts/test-results/windows-text-typography-validation.json`。其他页面的完整字体像素和交互状态仍待验收。

## Windows 片段选中与键盘焦点

原版参照 `/text-content?case=segment-states` 记录鼠标悬停、Tab、Enter 和空格操作后的计算样式。`DesktopTextSegmentStatesBrowserBaseline.json` 保存 13 组边框、背景、选中光晕与焦点轮廓。编排区聚焦时恢复原版 3px 光晕，选中片段恢复 2px 光晕，键盘焦点和输入焦点显示间隔 2px 的独立轮廓。换行片段选中时保留灰色背景。字段搜索继续使用原版无轮廓的内输入框。

实际设计器原先在文字弹层开启时把 Tab 标记为已处理，导致焦点停在原控件。现在弹层负责隔离工作区，设计器快捷键放行弹层的按键。文字框的键盘焦点与片段选择独立，鼠标点击才切换文字片段选择。按钮轮廓随片段滚动，避免默认装饰裁掉超出控件边界的部分。 [Avalonia 11.3.23 的装饰层裁切实现](https://github.com/AvaloniaUI/Avalonia/blob/11.3.23/src/Avalonia.Controls/Primitives/AdornerLayer.cs#L196-L248)

1100×850、2× Windows 实窗核对 Tab 和 Shift+Tab、Enter 选中 EXIF、空格选中换行及继续输入。切换焦点、片段和编辑草稿期间模板配置、撤销记录、解码和合成次数保持一致。点击完成新增一次合成和一条记录，撤销后模板 JSON 与起点完全一致。证据为 `artifacts/test-results/windows-text-segment-states-validation.json`。当时末尾换行造成的预览卡片高度差异已在下节校准。

## Windows 预览换行

原版参照 `/text-content-compare?group=preview-wrap` 测量了 12 组原版文字预览，覆盖开头、段间和末尾换行、连续空行、CRLF 和单独 CR、换行后的空格、长词、中英混排及 640px 窄窗口。运行 `python scripts/capture-text-content-baseline.py --preview-wrap` 可更新浏览器基准。

Windows 预览按原版 WebView2 呈现末尾换行和空行。一个末尾换行的卡片从 119.1 DIP 恢复为 112 DIP。两个末尾换行保留一行空白，卡片高 119.1 DIP，原版测量为 119.09375 DIP。保留预览小数行高，避免布局减去留白后因舍入裁掉最后一行。回归同时核对预览文本块的行数、高度及位置。 [Avalonia 11.3.23 的文本布局实现](https://github.com/AvaloniaUI/Avalonia/blob/11.3.23/src/Avalonia.Base/Media/TextFormatting/TextLayout.cs#L527-L547)

Windows 实窗在隔离目录保存了含两个末尾换行片段的 `config.json`，并通过原生文件选择器导出 1080×720 JPEG。重新读取配置后仍能解析出两个换行片段。用共享渲染器从保存的配置独立重绘，得到的 JPEG 与实窗导出逐字节相同。草稿编辑保持原合成计数，确认时合成一次，导出复用结果并只编码一次。证据为 `artifacts/test-results/windows-text-preview-wrap-validation.json`。
