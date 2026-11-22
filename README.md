# 轻影 / Litograph

轻影是一款面向摄影后期的跨平台水印模板设计与影像处理工具。它可以读取照片的 EXIF 信息，将图片、文字、边框和元数据组织成可复用模板，并批量生成最终成片。

当前重点是 macOS（Mac Catalyst）桌面工作区，同时维护 Windows、Android 和 iOS 宿主的共享能力。

![轻影预设工作区](docs/screenshots/preset-workspace.jpg)

## Avalonia / .NET 10 迁移（进行中）

原生入口：`dotnet run --project Watermark.Avalonia/Watermark.Avalonia.csproj`。
独立解决方案：`Watermark.Avalonia.slnx`，不需要加载旧 MAUI 工作负载。

- 共享业务、编辑器、工作区、Razor 及对应测试在 SDK 10 下同时构建 `net8.0` / `net10.0`，保留原测试断言；SDK 8/9 只选择 `net8.0`，避免原 WPF/MAUI 构建在还原时因 .NET 10 目标报 NETSDK1045。独立 SDK 8.0.428 已验证共享层 133 项、Razor 458 项及 WPF 编译。
- `Watermark.Editor` 复用原编辑状态、事务、撤销重做、图层树、Resize/Transform、校验和原子保存代码；原宿主也引用此库。
- `Watermark.Workspace` 复用原图片会话、导入、预览、操作重放、全分辨率导出与缓存控制器；Razor 和原生宿主共用实现，原生内存表面替代浏览器 Blob 传输。
- `Watermark.NativeUI` 提取现有 Avalonia 画布、裁切、调色、图标及主题，源码位置和命名空间保持不变；桌面宿主引用同一实现，共享控件库不引用 `Avalonia.Desktop` 或 Windows 设备适配。移动端入口将复用这些控件和工作区服务，继续采用原版独立移动布局；当前仍在迁移中。当前全量 1364 项测试、跨 TFM 用例一致性及桌面实际主题显示已验证。
- 桌面启动入口改为图片工作台，模板编辑器由工作台打开；按原版重建 60px 功能栏、模板侧栏、中央预览、可拖动分隔条的底部素材区和右侧参数面板。完整模板库使用原版左右分栏工具栏与 5/4/3 列卡片，导出参数面板可在各工作模式中切换。
- 原生本地模板库支持搜索、刷新、固定/跟随主图创建、主图与比例配置、JSON 导入及同 ID 替换确认、应用、编辑保存同步、移入回收区与撤销删除。与 Razor 复用同一本地创建/删除服务、模板原子保存和指纹预览索引，跳过保存中的临时目录；替换预览释放旧内存表面，重开读取磁盘缓存。关闭时等待正在执行的共享渲染，防止遗留后台任务；主窗口先处理编辑器未保存确认。
- 原生模板市场复用现有市场服务、分类分页和会话缓存，支持推荐/热门/最新/拼图、搜索与刷新、继续加载、收藏、下载和管理员推荐。切换分类取消并丢弃旧响应，已浏览分类复用缓存；远程缩略图按 URL 共享请求和解码，限制并发、单张体积及非当前列表缓存数量，切换列表取消无用请求，窗口关闭后释放。下载继续使用原权限检查、覆盖确认和失败恢复，关闭时等待未完成操作回滚。本地模板卡片可填写名称/描述/点数/标签及资源发布确认，经原服务上传；没有在验收中向线上发布测试模板。
- 原生账户窗口包含登录、注册、找回密码、修改密码、注销账号和退出登录，调用同一 `IWMAccountService`。保留确认密码、协议与注销勾选、验证码倒计时、注销二次确认；表单校验留在字段区域，操作结果使用底部紧凑 Toast。处理中的账户/上传窗口阻止关闭，主窗口保留活动模态窗口；登录状态同步工具栏及市场。Windows 设备绑定沿用原 UUID/安装标识规则，macOS 沿用序列号编码规则，其他桌面系统保存稳定标识。账户提交、验证码、上传和管理操作由隔离服务测试验证，线上真实账户与发布仍需集成验收。
- 原生会员窗口复用现有套餐、订单创建、系统浏览器支付宝收银台和支付状态查询服务，支持套餐切换、订单信息、重新打开支付页、失败重试及付款成功后刷新账号。防止重复创建订单，关闭后取消轮询并丢弃迟到结果，保留会员服务协议入口。真实付款及平台商店发行仍需集成验收；没有在验收中创建线上订单或付款。
- 原生设置页复用四组桌面卡片，接入账号/会员、增强 EXIF、线程范围与数值编辑、设置持久化、缓存容量与清理、更新检查/获取版本、协议及帮助；启动时读取现有配置。资源页复用图标/字体服务，支持导入、字体预览/云端下载、删除确认、刷新、分类切换取消及预览复用。资源下载沿用共享实现并支持明确目标目录；缓存统计与实际清理目录保持一致，保留待恢复备份；清理后同步失效原生预览，资源变化刷新模板库。更新服务保留原宿主构造方式，通过原 Windows/Mac 发布渠道检查版本并打开下载页，原生程序集版本与 Windows 宿主一致。
- “设置 / 更多 → 诊断与日志”复用原版诊断卡片、功能状态、工作台计时及本地报告服务，显示实际原生 ABI、版本、能力位和宿主内存/磁盘策略判定。原生控制器接入同一日志存储，直接导出入口也记录完成/取消和逐项失败；诊断读取不会触发影像渲染，日志目录不可写不影响导入、预览或导出；关闭等待后台写入及关闭消息完成，避免遗留文件句柄。支持刷新、脱敏 JSON 保存和清除本地日志；切页丢弃迟到刷新，关闭取消并等待未完成报告，保存完成前不替换已有文件。报告中的原生后端/功能错误与应用日志共同脱敏，避免路径、账号和密钥随异常文本写入。Windows 实机确认 ABI 4、五项功能状态及本地报告保存。
- 最近工作台保留缺失素材、损坏清单和更高版本条目，打开后在预览区显示原版恢复卡片。恢复上次有效备份、移除缺失素材、移除缺失模板效果继续使用共享恢复服务，字体快照缺失也进入恢复；失败会话禁用影像操作并保留新建/最近/设置入口。从模板库等页面打开最近会话时会返回工作台显示恢复结果。放弃会话需确认，仅删除该会话暂存内容，保留源照片和模板库；更高版本清单保持原样，不提供破坏性操作。诊断目录与会话 ID 分离，最近列表和过期清理不将其视为会话。
- 原生图片工作台已支持多选导入、文件拖入、缩略图选择、移除图片、新建/最近工作台、原图对比、模板批量应用、撤销重做、取消任务，以及 JPEG8 / PNG16 / 可用原生后端的 TIFF16 文件夹导出。原图、EXIF/ICC 和模板资源快照沿用共享管道；重复导出复用已完成产物。最近工作台恢复图片、模板、选择及撤销历史，缩略图按地址复用解码结果。
- Windows x64 已用固定 SHA-256 的 Ricoh DNG、Nikon NEF、Canon CR3 和 Olympus 竖拍 ORF 实拍样本验证：一次打开/解码、16 位母版、代理方向及 RGB/传递函数、裁切/模板/调色三次事务、撤销重做、三种原尺寸导出和会话恢复。RAW 导出通过共享 EXIF 写入器保留相机、镜头、曝光、日期及 GPS，统一成片方向和尺寸；JPEG 源继续保留原有 EXIF，RAW 不复制厂商私有 MakerNote。PNG/TIFF 保持 16 位和 sRGB ICC，TIFF 写入前复用共享线性转 sRGB 算法，元数据追加不重编码像素。中文及超过 MAX_PATH 的暂存路径已验证，取消真实解码不遗留母版或临时文件。
- 同一图指纹、版本和目标尺寸的高精度导出复用现有磁盘产物缓存：JPEG8、PNG16、TIFF16 合计只重放一次操作图，每种格式只做最终编码；重复导出及重开会话复用已完成文件。编码及发布期间持有同一缓存租约，缓存清理不删除活动产物或权威 RAW 母版。调用次数、缓存清理和 TIFF 16 位采样由新增测试约束。
- 已有图片选择模板后进入原版应用编辑流程：中央拖拽/Resize、共享属性面板、当前/选中范围、应用/取消和完整实例编辑。实例编辑使用模态窗口，完成后写回工作台历史，不覆盖模板库。工作台画布借用已解码预览及共享布局 Bounds，不创建第二套渲染；100ms latest-wins 草稿保留本地撤销，提交复用同一像素及图片 URL。本地图片/字体按内容计算图指纹，资源迁移到不可变快照时不重复解码、重放和编码；资源内容变化会失效缓存。关闭工作台先移除图片消费者，再释放位图，避免异步关闭期间绘制已释放资源。
- 从模板开始时按原版照片槽顺序选图，多槽支持拖拽排序、上下移动、替换及取消；空槽保留默认素材或透明布局。已有图片应用带主图模板直接预览，不重新导入源文件；纯海报沿用共享应用计划。导入选择器补齐共享 LibRaw 后端的 RAW 扩展名。
- “更多 → 拼接图片”复用共享拼图草稿与派生素材处理器，支持横向/纵向、加入/移除/排序、配置保存/取消、生成/取消任务和后续导出。沿用零间距、白色填充及全分辨率 8 位 PNG 派生语义；RAW/堆栈输入直接读取已有 WM16 母版并用共享线性转 sRGB 算法转换，保留方向，不再次解码原始 RAW。相同配置重复生成复用稳定文件，保存配置不新增图像历史；底部素材条与拼图列表共用缩略图位图。
- 原生裁切支持框内移动、八方向 Resize、画布拖动、滚轮缩放、六种比例与横竖切换、旋转/翻转/拉直、重置及应用/取消。手势仅更新草稿，应用后产生一次历史；显示变换与 JPEG/PNG16/TIFF16 共用 `WMCropPlanner`，导出保留原图分辨率。使用原版深色画布、白色网格/角标、三列几何工具与比例按钮。
- 原生调色已接入 OCIO、10 项基础参数、RGB/R/G/B 曲线节点拖拽与键盘调整、8 组 HSL、参考图匹配/强度/保留亮度、当前/选中范围，以及风格保存/应用/删除。实时预览使用共享控制器、基础图指纹和 `WMColorPipelineCompiler`，原生 OpenGL 显示适配直接消费 OCIO 生成的 Shader、LUT、矩阵及动态参数。初始化时使用原版色差阈值校验综合与手动调色，并实际绘制预热常用程序；通过后才启用 GPU。基础图复用已解码位图，参数变化只更新 Uniform 和动态纹理，同一画面的 UI 刷新不重绘；不创建第二套调色公式或操作历史。GPU 请求取消旧任务并拒绝迟到错误，参考图分析取消不会污染新请求的缓存；软件图形后端、校验失败或上下文丢失回退原 100ms latest-wins CPU 预览，恢复后重编译最新草稿；新建或重开同一会话按代次恢复已校验能力，不依赖可能合并的加载通知。原图对比保留 GPU 基础图，点击应用才写入一次历史；稳定预览、JPEG8、PNG16、TIFF16 继续使用共享 CPU/高精度管道及缓存。
- GPU 参考图匹配分析裁切及模板后的共享产物，和 CPU 使用同一个调色输入指纹；版式、素材或裁切变化会失效分析缓存，单纯调色变化保留基础图。预览与导出缓存版本同步更新，避免复用旧分析结果。原生测试使用真实 Skia 绘制，覆盖解码位图的方向、RGBA 顺序及非预乘 Alpha；Windows 实机检查覆盖 9 组像素、连续 60 次调参零新增基础图上传/Shader 编译/纹理分配、40 次同画面刷新零重绘、上下文重建，以及软件图形后端的单次 CPU 解码/重放/编码。另用错误的原代理图分析证明回归样本能拒绝旧路径；所有正常场景通过原色差门限，Alpha 完全一致。
- 原生多帧已接入星轨 Maximum、银河星点配准、Light/Dark/排除与参考帧、对齐/合成算法、Sigma 参数、曝光归一化/坏点修复/裁边、配置保存与取消。代理预览沿用共享分层缓存，应用生成全分辨率 16 位 WM16 母版及阶段计时清单；导出直接复用母版，支持撤销/重做及会话恢复。取消任务同时取消代理预览并拒绝过期进度。暗场校准保留 Alpha，避免预览和母版变透明；旧错误代理缓存通过校准版本失效。
- 原生应用的模板、字体、预设等用户资源统一写入系统 LocalApplicationData 下的 `Litograph`，不写安装目录；参考图通过当前会话存储定位暂存目录。
- Avalonia 桌面影像库支持按进程架构从 `runtimes/<rid>/native` 加载 Windows DLL 或 macOS dylib，保留 Catalyst/iOS 静态入口及 Android 加载方式。新增 macOS 11+ arm64/x64 离线构建入口，复用锁定的 LibRaw、LibTIFF 与 OCIO，检查 Mach-O 架构、系统依赖和公开 ABI；本架构运行原生 CTest，交叉架构明确保留实机验证。发布时只带所选 RID，缺少影像库立即失败。清单的 macOS 两个架构各自更新 ABI 与哈希，不冒充已生成产物；47 项隔离打包检查覆盖两种清单脚本往返、部分重建、哈希、RID 选择和缺库阻断。详情见 [原生影像后端说明](native/Watermark.Imaging.Native/README.md)。
- 原生桌面已接入模板 JSON 打开/保存、四种图层、画布/主图/外框、Flex 与四边锚点、素材槽、EXIF 片段及字体样式、图片/字体选择、图层排序拖放、画布移动/Resize、缩放平移、快捷键和预览导出。
- 原生预览直接取得共享场景合成表面；不经过 JPEG 编码/解码。导出 Flush 复用同一版本。测试覆盖像素对应、编码缓存、单次解码、跨图层失效合并和 latest-wins。模板保存会打包文字及 EXIF 前缀/内容/后缀的独立字体资源。
- 图标复用仓库 Phosphor Regular 路径，按钮与输入框统一垂直居中，数值框高 30px 并居中；色盘显式转换模板 RGBA，支持透明度；连续参数和颜色面板通过事务只产生一次撤销。
- 模板编辑器按原版使用 48px 工具栏、248px 图层侧栏与 300px 属性面板，包含返回、撤销/重做、居中名称与未保存圆点、适合窗口、10%–400% 缩放及居中读数、保存/实例完成。新建、打开、工作台及预览导出保留在操作菜单。按钮与滚轮使用同一缩放状态，视图变化不增加历史或渲染调用；保存/实例应用期间防止重复提交、修改草稿和提前关闭。新增两项测试约束实际布局、缩放/菜单/渲染计数和异步保存保护，Windows 实机核对 110% 读数、图标与数值居中。
- 原生图层树还原原版 48px 标题区、32px 行高、两级容器缩进与添加菜单；支持显隐、锁定、复制、双击/F2 改名、键盘折叠、非空容器删除确认，以及根级/同级/跨容器拖拽、投放提示、悬停展开、边缘滚动和 Esc 取消。属性面板的复制/删除复用同一入口。锁定即时阻止画布 Resize，选择和折叠不增加渲染；跨容器移动仍遵循原版百分比尺寸。15 项新增原生测试覆盖真实指针、菜单与键盘交互、撤销、异步确认及逐像素输出，另有 3 项共享渲染测试覆盖新旧父链失效、无关缓存保留，以及根/嵌套隔离缓存合成后的子图层 Bounds 和解码/绘制计数。实际窗口验收发现并修复了空白父容器缓存导致细线移入后消失，以及缓存合成丢失子图层选框和命中区域的问题。
- 原生文字内容编辑采用原版 980×760 窗口、56px 居中标题栏、左右组合区与字段库、独立滚动和窄屏切换。支持固定文字、换行、原 EXIF 全字段分类/搜索/重复插入计数、片段排序与移除、前后缀/分隔/缺失替代/日期/坐标/大小写/清理字符，以及三段独立字体、颜色、字号与字形覆盖。字段目录与深拷贝从原组件提取到共享层，Razor 继续复用；文字预览仍由 WMTextContentPreview 解析，不进入影像渲染。编辑使用独立草稿，取消不改模板，完成一次提交/一次必要合成且不重新解码，关闭期间保护父编辑器。6 项原生检查覆盖真实键盘输入、字段操作、样式、来源、420/980 宽度和提交/取消/像素与调用计数，另有 2 项共享检查；Windows 实际窗口验证新增文字、插入型号字段、提交与撤销。字体名称只枚举本地文件，不生成字体预览位图。
- 原生属性面板的字体下拉与导入同排，复用字体资源服务；同名相同内容复用，内容变化用独立文件保留旧模板。图标打开同一个资源库选择窗口，可点缩略图或选择按钮，也保留从文件选择；主图继续使用原生图片选择器。异步选择拒绝过期文档、选择、撤销、事务及已关闭面板；补齐已引用缺失字体时通知资源失效，不制造模板历史。12 项原生及 2 项双 TFM 编辑状态检查覆盖选择、取消、布局、内容去重、历史和单次合成/零解码零编码；Windows 实机核对下拉开关、Esc、图片选择、显示和撤销。
- 原生管理面板已接入“更多”、模板库导航和账户菜单，复用 `IWMAdminDashboardService`、原权限策略和统计接口。保留概览/流量/内容/商业四模块、8 项指标、折线/柱状/环形图、热门模板与会员套餐，以及近 7/30/90 天、本年、自定义日期和强制刷新。图表坐标、柱宽与环形比例和 Razor 共用计算；沿用纸色背景、衬线标题、单色数字、紧凑按钮和 Phosphor Regular 图标。日期输入框及图标居中，400–1360 宽度下自动换行；切换日期取消旧请求，离开页面拒绝迟到结果，权限撤销清空统计并隐藏入口，关闭等待请求结束。刷新失败保留已有数据并显示紧凑 Toast；首次失败与日期校验留在内容区。14 项新增测试覆盖这些行为、生产服务无权限零请求、原有统计接口及四模块布局；Windows 独立离线窗口逐页检查图表、日期浮层和窄窗口，没有使用线上管理员身份。

迁移尚未完成：Windows 实机仍发现自定义字体在画布上显示中文方框，正在追踪共享字体匹配；工作台快捷属性面板的文字内容、复制和删除入口尚需补齐。移动端入口、线上账户/支付/发布/管理数据集成验收及跨平台实机与截图对齐仍需完成。实拍 RAW 当前验证 Windows x64 的上述四种样本，其他相机与平台仍需验证。Windows x64 原生库已重建并通过五项 CTest、PE/导出/系统依赖检查及真实 GPU 校验；本机缺少 MSVC ARM64 目标工具，ARM64 现有二进制尚未包含此次 Unicode/长路径修复。模板编辑器的“导出预览”仅导出场景预览；全分辨率成片由“图片工作台”导出。新文字复用现有默认字体下载入口，首次添加需要可访问字体 CDN；模板内字体可直接导入。Avalonia macOS 桌面动态库的构建、打包与加载入口已接入，尚需在 macOS 生成并执行验证；仓库目前没有可发布的 macOS 桌面 dylib，不能使用 Mac Catalyst 静态库代替。

真实 GPU 验证命令：`dotnet run --project Watermark.Avalonia.GpuChecks -- --output artifacts/test-results/native-gpu-checks.json`。Windows 软件回退验证：追加 `--software --output artifacts/test-results/native-gpu-software-checks.json`。此程序使用独立窗口和合成图片，不读取账户或用户照片，完成后退出；任一检查失败返回非零退出码。可追加 `--keep-open` 查看结果。普通 `dotnet test` 只构建它，不将无桌面/GPU 的 CI 当作驱动验证。

实拍 RAW 验证：先显式运行 `pwsh -File native/tests/fetch-raw-fixtures.ps1` 下载 [raw.pixls.us](https://raw.pixls.us/) 的四个 CC0 样本并验证锁定哈希，再运行 `dotnet run --project Watermark.Avalonia.RawChecks -c Release -- --output artifacts/test-results/native-raw-checks.json`。可用 `--samples` 指定已有样本目录；哈希不一致立即失败且不覆盖已有文件。此程序使用独立临时会话，保留输出和 JSON 调用计数供复核，不访问线上账户。普通构建和单测不下载照片，也不将未运行的实拍检查视为通过。

完整 Release 验证入口：`pwsh -File scripts/test-avalonia.ps1`，已还原依赖时可追加 `-NoRestore`。它不传测试过滤器，必须取得原生 .NET 10、Razor 与共享层 .NET 8/10 共五组 TRX，要求全部执行且通过、零跳过；逐项比较两个 TFM 的原测试用例名称、数量及重复项，避免仅比较通过数量。结果写入独立目录并生成 `summary.json`，失败、缺组、重复或用例不一致均阻止通过；另有 9 项结果校验检查。Windows CI 先使用 SDK 8 编译旧 WPF 宿主，再固定 SDK 10 执行同一全量 Release 验证、47 项原生打包检查和 Avalonia 发布，并保存 TRX/摘要。此入口已在本机通过，尚未向 GitHub 推送或运行远程工作流；Linux 的既有无原生后端子集不替代此全量门禁。

macOS 独立验收流程位于 `.github/workflows/avalonia-macos.yml`：使用匹配架构的 `macos-15` / `macos-15-intel`，显式下载并验证锁定源包，构建桌面 dylib 并执行 CTest，再运行同一无过滤全量测试、四相机 RAW 验收与对应 RID 发布，保存 TRX、计数报告、dylib 和发布产物。原跨端工作流也已移除退役的 `macos-14`。此流程尚未推送或远程执行，不代表 macOS 已通过；需要既有私有子模块 SSH 密钥和 known-hosts 配置。

验证命令：`dotnet test Watermark.Avalonia.slnx -m:1`。迁移前发现的 7 项失败已修复：Windows 原子发布的临时文件句柄、裁切归一化幂等性、平台能力访问边界及滑条 CSS 换行契约。Razor 460 项与共享层 138 项在两个 TFM 均通过，原生 168 项通过，共 1364 项，零跳过，保留原有断言。覆盖真实导入与全分辨率导出、16 位文件、重复导出的调用次数、裁切拖拽/缩放/边界/撤销和导出像素取样、调色 latest-wins/预览应用复用/曲线约束/焦点滚动/参考图与风格、多帧代理缓存/原生星点配准/暗场透明度/母版复用/配置恢复/取消、字体快照、模板导入与缓存/原子保存临时目录/删除恢复冲突/关闭中渲染/侧栏搜索/底部拖拽/未保存关闭保护、五种账户流程/验证码/确认/模态关闭保护、市场分页/切换取消/重试/预览复用/收藏/推荐/下载关闭等待、上传元数据及资源确认、原宿主服务注册、跨窗口 Toast 替换、会员订单/轮询取消/关闭后过期结果、设置保存与重置确认/页面切换、资源导入/下载/删除/解码复用、缓存清理范围及原生更新渠道。新增工作台模板拖拽/应用范围/取消/防草稿回退/预览提交复用/资源内容失效/实例应用不覆盖模板库、照片槽拖拽替换与所有权释放、拼图方向/配置/历史/恢复/稳定文件缓存及完整 WM16 母版方向与调用次数测试；新增缺失素材/模板图片/字体/备份恢复/更高版本保护/放弃确认/恢复入口导航、原生诊断 ABI 与策略一致性/导出计时/日志失败不阻断影像处理/报告保存与取消/切页拒绝迟到结果/错误脱敏测试。Windows 实机验证照片导入、拼图生成、原生诊断页面及 JSON 报告保存。Windows WPF 与 Web 宿主构建通过。尚未在 macOS / Android / iOS 真机运行。

## 核心能力

- 可视化水印模板设计：图层、图片、文字、边框、画布与输出画幅
- EXIF 驱动内容：相机、镜头、焦距、光圈、快门、ISO 等信息可进入模板
- 高精度调色：16-bit 中间管线、基础调色、曲线、HSL 和参考图风格匹配
- RAW 与元数据：LibRaw 解码，并保留 JPEG EXIF、ICC 等必要信息
- 多帧合成：星轨 Maximum、银河堆栈、星点配准和 Sigma 剔除
- 批量处理：模板应用、预览缓存、latest-wins 调度和全分辨率导出
- 跨平台共享：MAUI Blazor Hybrid、WPF Blazor WebView 与共享 Razor 组件

## 界面预览

### 调色工作台

![轻影调色工作台](docs/screenshots/color-studio.jpg)

### 多帧合成

![轻影多帧合成工作区](docs/screenshots/multi-frame-workspace.jpg)

## 支持平台

| 平台 | 宿主技术 | 当前状态 |
| --- | --- | --- |
| macOS | .NET 8 MAUI · Mac Catalyst · Blazor Hybrid | 当前重点，支持 arm64 / x64 |
| Windows | .NET 8 · WPF · Blazor WebView | 支持 x64 / ARM64 原生影像后端 |
| Android | .NET 8 MAUI · Blazor Hybrid | 支持 arm64-v8a / x86_64 |
| iOS | .NET 8 MAUI · Blazor Hybrid | 支持真机 arm64 和模拟器 |
| Web | ASP.NET Core · Blazor | 保持共享代码可编译，非当前发布重点 |

## 仓库结构

```text
Watermark.Andorid/   当前 MAUI 多平台宿主（目录名沿用历史拼写）
Watermark.Razor/     跨端 Razor UI、模板编辑器和桌面工作区
Watermark.Shared/    独立私有 Git 子模块，包含共享模型和影像管线
Watermark.Win/       Windows WPF 桌面宿主
Watermark.Web/       Web 宿主
Watermark/           旧版 MAUI 宿主，仅维持兼容
native/              原生影像 ABI、构建脚本和各平台预编译产物
```

### `Watermark.Shared` 私有子模块

`Watermark.Shared` 的源码不存放在本仓库中。父仓库只记录一个 Git 子模块提交指针；实际代码位于独立私有仓库 `3egirlsdream/Watermark.Shared`。

克隆者必须拥有该私有仓库的访问权限：

```bash
git clone --recurse-submodules https://github.com/3egirlsdream/Watermark.Win.git
cd Watermark.Win
```

已经克隆父仓库时，可以补充初始化：

```bash
git submodule update --init --recursive
```

## 开发环境

- .NET 8 SDK
- macOS：Xcode 与 Command Line Tools
- Windows：Visual Studio 2022 或更新版本，安装 .NET 桌面开发和 MAUI 工作负载
- Android：Android SDK；原生依赖要求的最低 API 为 24
- 推荐 IDE：Visual Studio、Visual Studio Code 或 JetBrains Rider

## 快速构建

### macOS（Mac Catalyst）

```bash
dotnet build Watermark.Andorid/Watermark.Andorid.csproj \
  -f net8.0-maccatalyst \
  -c Debug \
  -r maccatalyst-arm64

open Watermark.Andorid/bin/Debug/net8.0-maccatalyst/maccatalyst-arm64/Litograph.app
```

签名、公证、DMG 和 App Store 发布流程见 [Watermark.Andorid/README.md](Watermark.Andorid/README.md)。

### Android

```bash
dotnet build Watermark.Andorid/Watermark.Andorid.csproj \
  -f net8.0-android \
  -c Debug
```

### Android Release APK（一键打包）

在 macOS 或 Linux 安装 .NET 8 SDK、Android SDK 和 MAUI Android 工作负载后，直接从仓库根目录执行：

```bash
./scripts/build-android-release.sh
```

脚本会还原依赖、以单进程执行完整重建，并生成当前项目版本号对应的 APK。完整重建会刷新 Android 清单和打包中间文件，避免版本号变更后误复用旧 APK。

产物位于：

```text
Watermark.Andorid/bin/Release/net8.0-android/com.top.thankful.watermark.andorid-Signed.apk
```

Release APK 使用项目本机的正式签名。首次打包前，请从
[`Watermark.Andorid/Signing/AndroidSigning.props.example`](Watermark.Andorid/Signing/AndroidSigning.props.example)
创建 `AndroidSigning.props`，填入密钥库口令、密钥别名和密钥口令；该配置和密钥库均已被 Git 忽略。详细说明见
[Android 签名目录说明](Watermark.Andorid/Signing/README.md)。

### Windows

在 Windows 开发环境运行：

```powershell
dotnet build Watermark.Win/Watermark.Win.csproj -c Debug
```

## 原生影像依赖

普通应用构建直接使用 `native/artifacts` 中已经验证的二进制，不会下载或编译 LibRaw 源码，也不会在应用运行时下载任何原生依赖。

仓库内已包含以下发布产物：

- Mac Catalyst：arm64 / x86_64 XCFramework
- iOS：arm64 真机及 arm64 / x86_64 模拟器 XCFramework
- Android：arm64-v8a / x86_64 `.so`
- Windows：x64 / ARM64 DLL

当前固定使用 [LibRaw 0.22.1 官方源码](https://www.libraw.org/data/LibRaw-0.22.1.tar.gz)，SHA-256 为 `a789dc4e2409e2901d93793a4e0b80c7b49d0d97cf6ad71c850eb7616acfd786`。本仓库不提交 LibRaw 实现源码，只保留许可与版权文件；维护者重新生成原生二进制时，需要自行取得对应官方源码并放到约定目录，构建脚本不会自动下载它。

详细的二进制清单、校验值和维护流程见：

- [原生影像后端说明](native/Watermark.Imaging.Native/README.md)
- [预编译二进制提交说明](native/NATIVE-BINARY-COMMIT.md)
- [第三方软件声明](THIRD-PARTY-NOTICES)

## 测试

```bash
dotnet test Watermark.Shared/Tests/Watermark.Shared.Tests.csproj -c Debug
dotnet test Watermark.Razor.Tests/Watermark.Razor.Tests.csproj -c Debug
```

原生 ABI 和链接验证项目位于 `native/tests`。
