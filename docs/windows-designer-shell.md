# Windows 桌面设计器容器

当前范围继续遵循 [Windows / .NET 10 目标](windows-avalonia-goal.md)。移动端专用开发、移动宿主及 Mac 验证暂停，.NET 8 不验证。

原版 `Watermark.Razor/BlazorPages/MainViewOSX.razor` 使用 `MDialog Persistent Fullscreen` 承载 `WMTemplateDesigner`。`WMTemplateDesigner.razor.css` 规定设计器占满客户区，顶部 48px，主体三列为 248px、至少 360px 的剩余空间、300px；画布左右各 1px 边框，没有额外状态栏。

桌面模板库编辑、新建后编辑、当前图片“完整编辑”和空白模板入口现统一使用工作台内的全客户区容器，不再另外打开模板编辑器窗口。原 `MainWindow` 的编辑内容移到 `DesktopTemplateDesigner`，独立宿主仍复用同一控件、编辑状态、事务、渲染会话和模板保存入口，没有复制渲染管道。删除额外 30px 状态栏并补回画布边框，画布相对客户区原点为 `(249, 48)`。

容器保留原有持续显示行为：Esc 不关闭设计器，仍交给当前控件或画布取消操作。背景保留原有颜色，停止命中、Tab 导航和快捷键；初始焦点进入设计器，正反向 Tab 都留在其中。返回时恢复原焦点及命中状态；工作台的撤销/删除不会同时执行。文字、素材和未保存确认继续以实际工作台窗口为所有者。

关闭先等待必要的保存和渲染完成，再释放视图和拥有的资源。重复关闭与释放共用同一完成任务。普通保存失败时可继续编辑，实例应用保持原忙碌保护。强制移除容器也等待正在进行的保存。等待中的新建或打开命令在释放后不得重新载入文档，延迟导出不得访问已释放预览。

原回归只将私有状态定位改为共享设计器，将工作台的独立窗口定位改为视觉树内控件。模型、像素、保存次数、缓存及关闭保护断言保留；画布横坐标断言由 248 改为包含原版边框的 249。新增覆盖全客户区、三种尺寸及调整大小、焦点/快捷键隔离、持久 Esc、确认所有者、拖拽单次历史及规范像素、保存期间移除、重复打开、关闭期间新建等待的确定性回归。

实窗使用实际 `PhotoWorkspaceWindow` 和隔离合成模板，在 1100×850 客户区、系统 2× 缩放下打开设计器。拖动增加一条历史、一次组合，无新增解码、布局或编码；撤销恢复相同模板 JSON。返回恢复背景命中，再打开同一模板仍在工作台内铺满，随后带设计器关闭工作台并确认进程窗口退出。首次探针种子缺少 V2 父级/排序元数据，被原模板校验拒绝；改用现有编辑迁移入口规范化种子后完成验收，未修改产品校验或用户数据。

这只完成设计器外层及相应生命周期验收。顶部按钮组的全部尺寸、文字对话框、展开色盘、其他字段及所有页面的完整字形像素仍需继续对照；整版目标保持未完成。

完整门禁曾暴露原多帧配置保存用例失败：轮询清单的读句柄与原子替换发生竞争。新增六个读者、十五次修订发布的回归在修复前复现 `SaveCoreAsync` 的 `UnauthorizedAccessException`；仅增加 delete sharing 仍失败，与 [.NET 运行时问题记录](https://github.com/dotnet/runtime/issues/114230) 的行为一致。最终复用现有按清单路径的写锁保护读取和备份恢复，读取完成后释放锁，再执行原迁移流程，避免重入；原子发布、版本保护及原 UI 用例均保留。修复后的全部会话存储回归通过，未扩大等待时长或降低断言。

新增九项原生回归和一项存储回归；Windows/.NET 10 完整门禁 1716 项通过（原生 1012、Razor 517、共享 187），零失败、零跳过，九项结果校验通过。提交前门禁为 `artifacts/test-results/avalonia-windows-ci/b7c31997bcfe4e34afdb758e534e1459/summary.json`。最终实窗、程序集哈希及发布证据汇总到 `artifacts/test-results/windows-embedded-designer-validation.json`，发布目录为 `D:/CodexWatermarkValidation/font-style-20261124/publish-embedded-designer-win-x64/`。验证探针必须正常重新生成项目依赖；`BuildProjectReferences=false` 配合自定义输出目录会保留旧依赖，不能将该结果作为最终宿主验收证据。

## 完整编辑返回工作台

完整编辑以当前照片、模板草稿和作用范围为依据。工作台换模板、替换同一模板草稿或取消预览时，已打开的设计器失效，排队应用也会取消。应用阶段核对当前草稿与最后预览，并在发布工作台状态前再次核对归属。被拒绝发布的资源快照由模板快照服务清理。

Windows 200% 缩放实窗使用两张隔离照片。打开设计器沿用工作台预览。验收探针经原控制器替换同一模板草稿，点击旧设计器「完成」后显示会话已切换，返回保留新预览、选中照片和历史，焦点回到「完整编辑」。重新打开后用名称框改名，完成只写入当前照片的一条历史。名称写入工作台清单，预览哈希和原照片哈希一致。回归覆盖原预览复用及尝试提交尚未预览的草稿。实窗记录位于 `artifacts/test-results/windows-instance-handoff/validation.json`。

「完整编辑」使用本地模板库索引中的配置路径查找「模板素材」。Windows x64 在 200% 缩放实窗中从改名的模板包选取图标，取消后焦点回到新生成的「资源库」按钮，空格可直接重开。再次选取、裁剪并应用到工作台后，只更新当前照片，写入一条历史并复用已生成的预览。模板包配置、包内素材以及两张原照片的哈希保持一致。切换照片后再返回，仍显示已应用的图标。实窗记录位于 `artifacts/test-results/windows-instance-template-assets/windows-workbench.json`。

本地存在两个同 ID 模板包时，侧栏分别显示两张卡片，仅高亮所选卡片。工作台历史保存所选包的本地目录名。Windows x64 在 200% 缩放实窗中实际选取后一张卡片，从该包裁剪图标后只应用到当前照片。新进程重开会话，照片、历史与预览哈希一致，「模板素材」继续显示原包内容。移出该包后，素材列表为空，已应用预览仍从工作台快照加载。实窗记录位于 `artifacts/test-results/windows-library-package-provenance/commit.json` 和 `artifacts/test-results/windows-library-package-provenance/reopen.json`。

## Windows 图层拖拽落点

原版图层树通过可见 WebView2 的 `/layer-tree` 参照页测量。248px 面板内，目标容器首个子图层前的插入区从 `x=5` 起，宽 238px、高 5px。蓝色提示线从 `x=31` 起，宽 206px、高 2px，并在插入区内垂直居中。行首和行尾使用 2px 内侧蓝线，移到容器中间显示浅蓝底和 1px 内描边。

Avalonia 的桌面插入区和提示线各自使用原版尺寸。行提示通过内阴影绘制，拖动时图标位置保持一致。停留展开容器或自动滚动后，布局完成即按当前指针重新计算落点。列表底部空白处放下会取消此次移动。

以系统 2× 缩放在原版和 Avalonia 实窗拖到面板 `x=8` 处。修复前原版把图层插入目标容器首位，Avalonia 保留根层顺序。修复后两边落点一致。随后在列表空白处放下、点保存、撤销和重做，分别核对历史、序列化和保存的 V2 父级与顺序。一次有效拖拽写入一条历史并完成一次组合，解码和编码次数保持一致。

新增四项拖拽回归并补强停留展开回归。Windows .NET 10 门禁共 1794 项通过，零失败、零跳过。实窗轨迹、保存配置和 Windows x64 发布验证见 `artifacts/test-results/windows-layer-tree-drop-validation.json`。

## 从子图层拖动已选容器

选中容器后，从覆盖它的子图层按下，移动不足 6 DIP 时保持父容器选中，松手后选择子图层。移动达到 6 DIP 后，从按下位置开始移动父容器，子图层保留相对位置。此时即使按住 Shift，拖动也直接跟随指针。若拖回距起点不足 6 DIP 后松手，则取消容器位移并选择子图层。Esc 可取消当前拖动。指针捕获丢失时按下方的桌面手势规则结算。

Windows 200% 缩放下使用同一份隔离 V2 模板对照 WebView2 和 Avalonia。两版从覆盖子图层的中心拖动 35 × 20 DIP 后，选中父容器，父容器中心移动 35 × 20 DIP，子图层偏移保持为零。完整设计器新增一条历史、一次合成，无新增解码或编码。撤销后配置 JSON 逐字节恢复，5 DIP 的轻微移动松手后选择子图层，沿用撤销后的预览。

套用模板工作台也以实际鼠标验证拖动、点选子图层和应用。拖动分别新增一次解码、重放和编码。选中子图层与应用均复用该预览地址，应用仅写入一条工作台历史。关闭后读回的工作台清单保留相同的 V2 父级和位移，工作台素材副本与原图的哈希一致。新进程恢复同一会话及缓存预览，解码、重放和编码计数均为零。五项回归覆盖点击、拖动、拖回、Esc 和捕获丢失。实窗记录位于 `artifacts/test-results/windows-nested-layer-drag/validation.json`。

## 重叠图层的点击和拖拽

画布悬停和点击先按同级容器顺序查找，再检查容器的子图层。子图层的层级只影响同一父级内的顺序。Windows 200% 实窗在 31.9% 画布缩放下，与原版 WebView2 在相同位置选中前方容器、负层级子图层，以及伸出父容器的编辑框。三个点击点的预览像素颜色一致，其中第三处显示白色背景。三次点选复用同一帧、模板和历史。回归还覆盖同层级容器的顺序，以及套用模板工作台借用预览时的点击。

根级负层级分支在画布底图下绘制，子图层随其所属分支叠放。Windows 200% 实窗在不透明及半透明底图上对照原版，三个阶段的七处取样 RGB 均一致。点选覆在底图下的图层不触发重新渲染，拖动松手复用已准备的画布帧。共享 JPEG 导出保留负层级纹理，并复用当前渲染产物，只增加一次编码。记录位于 `artifacts/test-results/windows-designer-negative-root/validation.json`。

从重叠区域拖动 15 × 9 DIP 时，只提交前方容器的位移，其子图层随父级移动。两版五个图层的框位置与尺寸最大相差 0.010 DIP。拖拽新增一条撤销历史和一次合成，松手和保存复用预览。撤销、重做和保存重开验证了 V2 层级、位置和配置哈希。记录位于 `artifacts/test-results/windows-designer-layer-stacking/validation.json`。

小图层的悬停、选择和尺寸手柄沿用原版的 1 DIP 最小编辑框。Windows 200% 缩放下，用 2 × 2 布局像素的容器对照 31.9%、22% 和 12% 画布缩放。原版点击样本覆盖框内和框外，Avalonia 实窗验证了框外点击，选中态由同一个原生控件预置后测量。两版命中框的原点最大差为 0.0074 DIP，三个选框相对画纸的位置相同，画布像素继续使用原始布局尺寸。回归覆盖四档缩放和带旋转、非等比缩放的父容器，悬停和选择复用同一帧、配置和处理计数。记录位于 `artifacts/test-results/windows-designer-tiny-layer/validation.json`。

## Windows 图层列表与操作菜单

Windows WebView2 在 200% 缩放下使用原版 248 DIP 图层列表测量常规、空列表、长列表、新增菜单、容器右键菜单和重命名。图层页头高 48 DIP，行高 32 DIP，四个行操作按钮为 24 × 24 DIP，Phosphor 图标为 14 DIP。空列表按原版居中，长列表溢出时占用 11 DIP 滚动槽。重命名框高 24 DIP，水平内边距为 5 DIP。

「添加」使用 28 DIP 按钮与 18 DIP 图标。新增弹层为 127 × 176 DIP，四行各 40 DIP，左侧图标为 24 DIP，右侧文字共用同一起点。容器右键菜单为 126 DIP 宽的纯文字菜单，命令行高 30 DIP，删除命令用原版红色。两个菜单仍由原生键盘导航和共享图层命令处理。

Windows 实窗的图层行、按钮图标、重命名框和两种菜单矩形与原版测量一致，计数数字的布局宽度相差约 0.023 DIP。实际点击新增分割线、从右键菜单重命名，再拖拽换父。打开菜单及重命名期间渲染计数保持一致；换父增加一次布局、一次图层光栅化和一次合成，解码和编码次数保持一致。撤销后模板 JSON 与交互前逐字节一致。回归基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopLayerTreeBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-layer-tree-geometry/validation.json`。全页文字光栅仍待核对。

键盘焦点按原版显示。图层行使用 2 DIP 的蓝色内描边，折叠和行操作按钮使用深色圆角描边，「添加」使用 12% 的焦点底纹。在 200% 缩放实窗中新增了对 Tab、Shift+Tab 和方向键的对照。图层行、按钮和图标的测量坐标一致。折叠或展开时，焦点留在发起操作的图层行或按钮，按钮名称和提示随状态切换。键盘浏览和展开折叠期间，模板 JSON、历史和渲染计数均一致。

实窗在键盘浏览后拖拽换父，新增一条历史与一次合成，解码和编码计数一致。撤销恢复原 JSON，重做并保存后在新进程从系统文件选择器读回，V2 配置哈希与保存结果一致，画布与列表显示同一父级和顺序。回归还使用长列表，从滚动区边缘拖到原先不可见的容器，核对撤销、重做和保存顺序。记录位于 `artifacts/test-results/windows-layer-tree-focus/validation.json`。

Windows 图层拖柄按原版使用 16 × 10 DIP 命中区，在 32 DIP 行内垂直居中。200% 缩放实窗中，悬停、按下、拖动、松手和锁定五种光标的像素和热点与 WebView2 一致，画布空格平移也复用相同的张手和握手光标。窄行重命名框与原版同为 55 × 24 DIP，使用 MiSans 常规字重，获得焦点时光标位于名称末尾。对照图中的字形实色范围一致，边缘仍有抗锯齿差异。

从行拖柄将图层移入容器后，完成重命名、锁定和保存。独立进程读回 V2 配置，保留父容器、子图层顺序、名称和锁定状态。换父只增加一次布局、一次图层光栅化和一次合成，解码和编码计数保持一致。重命名、锁定和保存复用换父后的预览。实窗记录及配置读回位于 `artifacts/test-results/windows-layer-drag-grip/`。

Windows 200% 缩放实窗对照原版核对焦点。按下另一行的拖柄、经过目标行的锁定按钮、在空白处松手，键盘焦点始终留在原图层。成功换父后，移动的图层被选中，原图层保有键盘焦点。正在重命名时，空白处松手保留文本、焦点和选区。两版另外核对了六个光标状态，保存的 V2 配置与上一轮逐字节一致。实窗对照位于 `artifacts/test-results/windows-layer-drag-focus/comparison.json`。

Windows 拖柄在默认的指针焦点处理前接管手势。回归覆盖焦点仍在工具栏时按 Esc、不转移重命名焦点、悬停展开容器后恢复输入内容和选区，以及换父后用 F2 重命名原焦点行。有效放下仍依次记录待提交的重命名和图层移动，分别可撤销，预览只增加一次合成。 [Avalonia 指针焦点处理](https://github.com/AvaloniaUI/Avalonia/blob/11.3.23/src/Avalonia.Base/Input/FocusManager.cs#L198-L220)

图层标题与重命名框使用原版常规字重。标题合并可折叠空白并在单行末尾显示省略号，悬停提示保留完整原名。Windows 200% 缩放实窗对比四组中英文、长名称、不换行空格和换行样本，两版的标题及输入框矩形一致。四组标题每像素最大色道差的平均值从 22.46–34.69 降至 1.04–2.41。字缘仍有抗锯齿差异，长名称滚动到光标末尾时最大偏差为 2.29 DIP。

旧名称在输入框中按一行显示，Home 到达名称起点，未修改确认时保留原值中的内部换行和空格。多行文本通过输入或粘贴进入时，行间换成空格，保留各行内容。Windows 实窗通过 F2、Home、Esc 和 Enter 核对交互，保存并读回实际 V2 配置。既有名称、层级和预览保持一致，改名只添加一条历史。记录位于 `artifacts/test-results/windows-layer-name/comparison.json` 和 `artifacts/test-results/windows-layer-name/readback.json`。 [CSS 空白处理](https://www.w3.org/TR/css-text-3/#white-space-processing) [HTML 单行输入](https://html.spec.whatwg.org/multipage/input.html#text-(type=text)-state-and-search-state-(type=search))

Windows 重命名框按文字完整宽度计算滚动范围，并用内容坐标处理重复的光标可见性请求。200% 缩放下，六组中英文、数字和组合字符的 155 个方向键状态与原版光标索引一致。所有采样光标均在文字区域内，滚动偏差从最多 15.86 DIP 降到 0.5 DIP。

名称中的制表符按原版输入框每四个空格宽的制表位排版，光标和选区继续使用原字符串索引。Windows 200% 实窗核对八组数字和中文名称的 144 个方向键状态，最大滚动偏差从 20.5 DIP 降到 0.5 DIP，文本总宽度最大相差 0.01069 DIP。F2 打开含制表符的旧名称时，末尾滚动位置与原版相差 0.076 DIP。两版输入框均为 69 × 24 DIP，采样字形的起止像素行一致。实窗验证 Esc 取消、改名保存，以及旧名称与层级读回，保存的 V2 配置与修复前逐字节一致。记录位于 `artifacts/test-results/windows-layer-caret-tab-audit/validation.json` 和 `artifacts/test-results/windows-layer-caret-tab-audit/readback.json`。 [Chromium 制表位计算](https://github.com/chromium/chromium/blob/main/third_party/blink/renderer/platform/fonts/font.cc#L346-L365)

在重命名框内右键打开图层菜单，保留草稿及选区。实窗核对了与原版相同的菜单位置和 126 × 106 DIP 尺寸。菜单打开期间接收键盘输入，关闭后焦点回到重命名框。只打开并关闭菜单时，配置、历史和预览计数一致。选择复制会依次提交改名和复制，两条记录可分别撤销。实窗重新保存的 V2 配置与上一轮逐字节一致。记录位于 `artifacts/test-results/windows-layer-caret/comparison.json` 和 `artifacts/test-results/windows-layer-caret/readback.json`。

长图层列表在重命名输入框部分或完全滚出视口后，使用方向键、Home、End 或继续输入会把光标带回可见区。Windows 200% 缩放使用 38 行列表，与原版对照顶部及底部共十种状态，滚动位移、光标索引和文字一致。当前正在拖拽图层时，重命名光标保留草稿和焦点，由拖拽手势继续控制列表滚动。

实窗使用鼠标滚轮滚出名称框，继续输入后拖入容器并点击保存。读回 V2 配置核对了名称、父容器和子图层顺序。最终新增重命名和移动两条历史，换父增加一次布局、图层光栅化和合成，解码与编码计数保持一致。严格校验通过的归一化配置与保存原件生成的预览逐字节一致。证据位于 `artifacts/test-results/windows-layer-viewport/comparison.json`、`artifacts/test-results/windows-layer-viewport/workflow.json` 和 `artifacts/test-results/windows-layer-viewport/readback.json`。

桌面图层快速落入折叠容器时保存父子关系和同级顺序，容器保持折叠。悬停满 600 毫秒才展开容器。拖回原位时显示插入线，松手后选中被拖图层，配置、历史和预览保持一致。松手优先使用当前位置的落点。若松手的位置没有落点，则沿用上次显示的落点。已移动到空白区域时清除落点提示，随后在空白松手会取消。

Windows 200% 缩放实窗对照 WebView2 的六组操作，核对提示、行可见性、选中、父级和顺序共 24 个状态。换父或重新排序各新增一条历史和一次合成，解码与编码计数保持一致。折叠状态下点击保存，读回的 V2 配置保留父容器和子图层顺序，展开时复用现有画布。已验证撤销和重做。严格校验通过的归一化配置与原始文件生成的预览逐字节一致。证据位于 `artifacts/test-results/windows-layer-drop-settlement/comparison.json` 和 `artifacts/test-results/windows-layer-drop-settlement/readback.json`。

## 未保存退出确认

独立设计器和工作台内设计器共用 420 DIP 客户区弹层，提供「保存并退出」「放弃更改」「继续编辑」。保存失败或取消选择目录时保留草稿和同一弹层。等待写入期间禁用三个按钮，避免重复提交或中途关闭。Tab 和 Shift+Tab 在弹层内循环，继续编辑后恢复原控件的焦点。原回归通过客户区弹层定位按钮，仍检查输入提交、草稿保留、保存次数和关闭结果。

Windows WebView2 与 Avalonia 实窗使用相同的 1103×848 DIP 客户区和 200% 系统缩放。标题、说明、按钮及文字内容共 40 个测量值，最大差值为 0.007 DIP。使用隔离模板验证了取消目录选择、键盘继续编辑、放弃草稿和保存退出。独立设计器保存只写入一次，预览解码、合成和编码次数保持一致。从模板库打开内嵌设计器后关闭工作台，也能保存模板并关闭工作台。记录见 `artifacts/test-results/windows-designer-exit/validation.json`。

图层列表的行内名称框在保存与退出前使用同一个重命名提交入口。名称仍在输入框中时，Ctrl+S 和工具栏保存会写入当前名称。只改名称也会触发未保存确认，选择「继续编辑」后焦点回到对应图层。200% 缩放的 Windows 实窗验证了 Ctrl+S、名称撤销和重做、关闭确认、继续编辑、拖入容器、保存退出，以及新进程通过模板库重开。名称提交和保存沿用当前画布帧，换父单独新增一条历史和一次合成。V2 配置保留两个名称、正确的父级和同级顺序。记录见 `artifacts/test-results/windows-layer-rename/validation.json`。

保存时发现缺失素材会按原版选择首个出错图层，并在底部显示校验错误。Windows x64 实窗在 200% 缩放下拖动另一图层，再分别用 Ctrl+S 和「保存并退出」验证错误定位。两次失败均保留原配置字节、草稿、历史和预览，「保存并退出」保留同一弹层。继续编辑后从对应属性栏清除失效背景图片，保存没有新增解码、合成或编码。关闭并重开后，V2 位移和预览哈希一致。该次严格校验使用了单独的归一化样本。实窗及读回记录位于 `artifacts/test-results/windows-designer-save-validation/windows-designer.json` 和 `artifacts/test-results/windows-designer-save-validation/readback.json`。

模板保存直接写入 V2 布局字段，位置、外边距和变换由 `Style` 保存。六位画布、容器、文字和分割线颜色以原有效果写入不透明 Alpha。Windows x64 实窗在 200% 缩放下分别打开 V1、V2 模板，拖拽图层并保存，重开后的位移和预览哈希与保存时一致。两份保存原件均通过 V2 严格校验，保存期间解码、合成和编码计数保持一致。回归还逐项核对了容器、文字、图标和分割线混排的层级、素材字节及再次保存的稳定性。记录位于 `artifacts/test-results/windows-v2-template-file/windows-designer-v1.json` 和 `artifacts/test-results/windows-v2-template-file/windows-designer-v2.json`。

## 删除带子图层的容器

从图层列表、设计器属性栏和工作台的已应用模板属性栏删除带子图层的容器时，使用原版 280 DIP 的客户区确认框。图层列表和属性栏沿用各自的文案、标题样式和圆角，长标题自然换行。Tab 和 Shift+Tab 在两个按钮之间切换，取消后焦点回到发起控件。画布快捷键沿用系统确认，普通图层和空容器继续直接删除。

原版 Windows WebView2 的四组测量覆盖图层列表和属性栏的普通及长名称。200% 缩放的 Windows 实窗核对两组共 56 个坐标，最大差值为 0.009 DIP。取消保留容器和子图层，解码、合成及编码计数一致。确认增加一次合成和一条历史记录，撤销后两层数据一并恢复。工作台的过期确认仍由原回归覆盖，包括期间撤销、选中其他图层、编辑事务和更换草稿。基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopLayerDeleteBrowserBaseline.json`，实窗数据位于 `artifacts/test-results/windows-designer-layer-delete/validation.json`。

工作台实窗另用合成照片验证了应用模板、点选容器、取消、确认删除及撤销。取消保持原预览地址并恢复删除按钮的焦点。确认后解码、重放和编码各增加一次。撤销发布恢复后的预览，三个计数保持一致。

25 项图层回归通过。首次全量运行时 C 盘低于高精度导出和多帧能力检查的 2 GiB 门槛，三项测试失败。通过本次测试进程的 `TEMP` 与 `TMP` 将临时会话放到 D 盘后，原断言和能力检查全部通过。最终 Windows .NET 10 Release 共 1890 项通过，零失败、零跳过。Windows x64 自包含发布位于 `D:/CodexWatermarkValidation/font-style-20261124/publish-layer-tree-geometry-win-x64/`，发布、测试、实窗的原生控件程序集哈希相同。

## Windows 画布适合窗口和滚轮

早期 WebView2 参照使用固定列宽组合设计器组件。200% 缩放下，当时测得 1100 × 850 DIP 横向模板为 45%，982 × 625 DIP 纵向模板为 48%，1014 × 640 DIP 小画布为 37%。完整原版的响应式结果见下节。首次展示和明确执行「适合窗口」时，视口按原版扣除每轴共 64 DIP，使用预览像素计算比例并恢复画布居中。调整窗口时保留当前比例。画布背后的白底、细边和柔和投影由视口绘制。

实窗分别滚动纵轴和横轴，每次移动 100 DIP，比例保持 45%。点放大后显示 55% 并保留平移，再点「适合窗口」恢复 45% 和居中。三种初始视口的尺寸和坐标最大差约 0.0063 DIP，横向模板各交互状态的纸面坐标一致。回归另覆盖 Ctrl 加滚轮和缩放期间调整窗口。两个原用例的模板、历史及计数断言均保留，测试输入改用对应的视口、滚轮修饰键和实时坐标。

平移、缩放及适配复用当前画布帧，解码、布局、合成和编码计数保持一致。实窗随后拖动分割线，仅新增一条历史和一次合成，撤销后配置 JSON 逐字节恢复。参照入口为 `/designer-canvas`，实窗记录位于 `artifacts/test-results/windows-designer-canvas/validation.json`。固定画布尺寸字段的后续测量见 [属性面板对照](windows-designer-inspector.md#固定画布宽高输入)。

Windows .NET 10 Release 共 1894 项通过，零失败、零跳过。Windows x64 自包含发布位于 `D:/CodexWatermarkValidation/font-style-20261124/publish-designer-canvas-win-x64/`，实窗、测试和发布的原生控件程序集哈希一致。

## 完整设计器宽窄布局

Windows WebView2 的 `/responsive-designer` 在原版全屏弹层中加载 `WMTemplateDesigner`，实际测量 887 至 1280 DIP 的九档宽度。客户区到 1040 DIP 时，图层栏与属性栏从 248 和 300 DIP 收窄到 220 和 270 DIP，画布可用宽度增加 58 DIP。1014 × 640 DIP 的小画布首次打开显示 42%。Avalonia 在测量阶段确定两侧宽度，素材抽屉关闭时恢复当前窗宽对应的列宽。

200% 缩放的 Windows 工作台实窗从模板侧栏进入 900 DIP 的内嵌设计器，工具栏、两侧面板、视口和画纸的坐标最大相差 0.008 DIP。最大化至 1920 DIP 再还原，保留预览帧、32% 缩放读数和渲染计数。远离参考线拖动分割线 46 × 13 DIP，两版位移一致，原生新增一次合成和一条历史，解码与编码次数保持一致。撤销恢复位移。

九档坐标基准和实窗操作记录位于 `Watermark.Avalonia.Tests/Fixtures/DesktopDesignerResponsiveBrowserBaseline.json` 和 `artifacts/test-results/windows-designer-responsive-layout/validation.json`。

## 拖拽参考线

在同一档窗宽、同一份 V2 分割线模板上，Windows 原版 WebView2 与 Avalonia 实窗均将 34 × 23 DIP 和 35 × 26 DIP 的指针位移写入模板。第一组没有参考线，第二组在画纸中心显示一条水平参考线，两版坐标相差约 0.005 DIP，松手后参考线消失。原生每次拖动生成一次合成和一条撤销记录，并复用已解码的图层及其栅格，不执行编码。撤销恢复初始位移。

Windows 200% 缩放下，原版 WebView2 与原生画布的隔离探针各向选中的分割线发送按下和松手两个事件。两版均提交 34 × 23 DIP 的位移。原生只增加一条历史和一次合成，沿用已解码的资源及布局。原位点击不产生历史或合成，已有移动事件后的 64 DIP 跳变限制仍由回归验证。实际工具栏撤销、重做及保存后，新进程读回相同的位移、V2 父级、锚点、长度和粗细。保存复用当前预览帧，配置哈希与重开时一致。记录位于 `artifacts/test-results/windows-designer-release-position/validation.json`。

画布拖拽漏收松手事件时，首次没有按键的指针移动会更新图层并结束手势。Windows 200% 缩放实窗通过隔离探针向 WebView2 和 Avalonia 发送相同的指针事件，确认两次分割线移动分别停在 34 × 23 DIP 和 95 × 23 DIP，长度手柄从 168 DIP 调至 172 DIP 后提交。线条位置和长度的最大偏差小于 0.006 DIP。按住 Shift 的旋转样本从 60° 更新至 75° 后提交，借用的预览在提交时生成一份新画布帧。四组各新增一条历史，后续悬停、迟到的松手和保存复用各自的当前帧。原生验证撤销、重做及 V2 保存重开，保存和重开时的配置哈希分别一致。记录位于 `artifacts/test-results/windows-designer-missed-release/validation.json`。

拖动直属分割线时，同一坐标的事件保留上一次实际移动所用的 Shift 状态。下一次指针位移才应用新的取整规则。从覆盖父容器的子图层起拖时，容器一直跟随实际指针，子分割线保留原相对位置。Windows 200% 缩放实窗各对照了按下、松开和继续移动三组，分割线的边界位置及宽度最大相差 0.006 DIP，父容器外接框最大相差 0.008 DIP。六组均只提交一条历史，撤销、重做和保存重开后核对了 V2 配置与预览图 SHA-256。同坐标事件复用草稿及预览，保存期间处理计数保持一致。记录位于 `artifacts/test-results/windows-designer-stationary-modifier/validation.json` 和 `artifacts/test-results/windows-designer-stationary-modifier/parent-validation.json`。

鼠标拖动时失去指针捕获，画布用现有手势事务提交最后有效的移动、缩放或旋转。Windows 捕获丢失通知缺少坐标，画布读取鼠标坐标并沿用 64 DIP 跳变上限。点击、禁用和 Esc 的取消由原生回归覆盖。两项 Avalonia 迁移用例原先预期回退已发生的编辑，现按 WebView2 实窗行为验证单次提交。Windows 200% 缩放下用实际鼠标触发四组捕获丢失，松手前完成提交。原版选框与 V2 保存重开的外接框最大相差 0.009 DIP，最大角度差小于 0.00035°。移动、远处跳变、缩放和旋转均验证撤销、重做、保存及新进程重开，子分割线的样式与父级关系保留。迟到的松手和保存均复用当前预览，解码及编码计数一致。记录位于 `artifacts/test-results/windows-v2-capture-loss/validation.json`。[Win32 捕获丢失消息](https://learn.microsoft.com/en-us/windows/win32/inputdev/wm-capturechanged)

尺寸手柄沿用原版的 8 DIP 布局下限，并随视口缩放换算写入 V2 长度或尺寸。原版 WebView2 在 31.9% 和 22% 两档缩放分别测量左右手柄，分割线长度全部停在 8 DIP，固定端最大漂移为 0.0078125 DIP。Windows 200% 实窗拖动右端至下限，撤销后切到 22% 再拖左端，固定端与垂直位置均保持。保存、关闭、重开及回到同一缩放后长度、粗细和配置 SHA-256 一致，缩放与保存复用既有预览。回归覆盖横竖分割线、自由容器和锁定比例的 Logo，松手提交复用拖动中的相同渲染结果。记录位于 `artifacts/test-results/windows-designer-resize-minimum/validation.json`。

8 DIP 分割线的两端按可见手柄大小响应桌面鼠标，线身热区只沿粗细方向扩展。Windows 200% 缩放实窗从中点拖动 30 × 18 DIP，位移与原版 WebView2 一致，长度保持 8 DIP。移动新增一条撤销历史和一次合成，未重复解码、布局、栅格化或编码。撤销、重做后拖右手柄，长度由 8 DIP 增至 20 DIP，左端与粗细保持。点击保存后关闭并重开，位置、长度与 V2 配置哈希一致。回归另覆盖竖线、旋转后的线和端点外的命中。记录位于 `artifacts/test-results/windows-designer-short-line/validation.json`。

容器、Logo、横竖分割线和文字侧边的尺寸受父容器限制时，相同的布局复用同一草稿与画布帧。五组回归逐次等待渲染稳定，核对连续越过边界时的渲染计数，以及比例锁定、粗细、锚点和撤销。Windows 200% 实窗以 48 × 3 DIP 和 72 × 6 DIP 两次拖动同一水平分割线的右端，得到相同的长度和选框。与原版 WebView2 比较，位置与长度的最大误差小于 0.014 DIP。原版覆盖框高为 1 DIP，原生布局高为 0.957 DIP，两份 V2 配置的粗细均为 3 像素。原生保存重开后配置哈希、端点和图层归属一致。记录位于 `artifacts/test-results/windows-designer-node-boundaries/validation.json`。

桌面分割线选框、端点和拖动命中区使用原版的 1 DIP 最小覆盖尺寸。Windows 200% 实窗在 12% 画布缩放下测得选框高 1 DIP，预览中的实际线宽对应 0.36 DIP。两版右端接收 14 × 3 DIP 的拖动后，选框坐标误差小于 0.008 DIP。使用绘制和命中检测共用的坐标复测后，确认拖动前、松手和保存重开的可见端点中心与原版相差小于 0.000013 DIP。V2 记录 3 像素粗细、Auto 高度和原父容器。实窗验证缩放复用预览、撤销、重做及保存重开，回归覆盖横线、竖线的选框像素与手柄边缘命中。记录位于 `artifacts/test-results/windows-designer-line-overlay/validation.json` 和 `artifacts/test-results/windows-designer-line-handle-recheck/validation.json`。

选框取整对照覆盖 Windows 200% 实窗下的 31.9%、22% 和 12% 画布缩放。水平、垂直嵌套分割线的选框沿用原版逐层取整的偏移，初始手柄中心最大误差小于 0.00002 DIP。回归验证手柄可见边缘内外的命中及原地点击，包含半 DIP 取整样本。初始手柄及边界拖动的测量位于 `artifacts/test-results/windows-designer-thin-grips/validation.json`。

横竖分割线拖动时，选框按 1 DIP 步进，原位图只沿长度方向变换。Windows 200% 实窗对照右端和下端的拖动，选框分别为 165 和 126 DIP，图层位图在松手前保持原尺寸。单次有效调整新增一次布局、栅格化和合成，松手与保存复用结果。撤销、重做和重开恢复相应长度、2 像素粗细和原锚点。旧实窗探针显式关闭 `SnappingEnabled` 后，两个样本与原版的提交长度分别相差 0.192 和 0.356 DIP。该设置下，12% 缩放样本保留原有回归要求的 63.84 DIP，原版测得 64 DIP。记录位于 `artifacts/test-results/windows-designer-line-live-raster/validation.json`。

嵌套分割线拖到父容器边界时按原版重新测量受限长度，保留固定端和粗细。Windows 200% 实窗在 22% 画布缩放拖动横线右端，长度为 71 DIP。在 12% 缩放拖动竖线下端，长度为 23 DIP，修复了原先 0.4 DIP 的差异。两组 V2 分割线配置字段逐项与原版相同，Avalonia 保存、关闭和重开后各自保留同一 SHA-256。每次拖动新增一条历史、一次布局、一次光栅化和一次合成，松手及保存复用已有预览。实际撤销、重做覆盖竖线，回归另覆盖三档缩放和拖过边界时复用草稿与预览。记录位于 `artifacts/test-results/windows-designer-line-limit-steps/validation.json`。

原生回归还覆盖 Alt 临时隐藏参考线、末次移动与释放坐标不一致时的 64 DIP 限制，以及完整设计器和套用工作台的画布交互。基准位于 `Watermark.Avalonia.Tests/Fixtures/DesktopDesignerGuideDragBrowserBaseline.json`，实窗记录位于 `artifacts/test-results/windows-designer-guide-drag/validation.json`。

200% 缩放实窗对照了横线和竖线靠近纸面中心时的绘制层次与几何。原版 1 DIP 红色参考线沿纸面延伸，相邻的选框边显示 2 DIP 红色标记，四周带 0.5 DIP 半透明白边。Avalonia 将红色标记绘制在蓝色选框和旋转杆之上、白色手柄之下。原生拖拽期间的画布像素采样确认红色主体为 `#FF4D67`，覆盖处手柄中心仍为白色。两个方向都在松手后清除参考线并可撤销。回归还覆盖图层之间的等距提示，实际位移随指针提交。对照数据和渲染帧见 `artifacts/test-results/windows-designer-guide-style/validation.json`。

横竖分割线移动时，参考线保留亚像素抗锯齿，并覆盖旋转杆和圆形旋转手柄，白色尺寸手柄绘制在参考线上方。Windows 200% 实窗复测中，参考线与旋转手柄交叉处 9 个像素的 RGB 平均绝对误差从 48.59 降至 1.15（通道范围为 0–255）。新增的抗锯齿取样使用原版 WebView2 截图，覆盖画纸上的细线边缘、选框旁的加粗标记和旋转手柄交叉处。横竖两组实窗均完成撤销、重做及 V2 保存重开，松手和保存沿用已有画布帧。记录位于 `artifacts/test-results/windows-designer-guide-paint/verified/validation.json`。

拖动尺寸手柄时，画纸参考线为 1 DIP，图层参考线和吸附标记为 2 DIP。红线盖过蓝色选框，白色尺寸手柄保持在上方。标记从手柄关联的角点和整数祖先布局坐标计算，叠加顺序与 WebView2 一致。Windows 200% 实窗验证了横线右端、竖线下端、容器角点吸附画纸中线及容器角点双向吸附父级边界。前三组完成撤销、重做和 V2 保存重开，双向吸附组撤销后恢复原配置。每次拖动只新增一次布局、图层栅格化和合成，松手和保存复用已有画布结果。四个分割线边缘取样的最大 RGB 通道差为 2，容器加粗标记下侧的一处混色仍相差 29。记录位于 `artifacts/test-results/windows-designer-guide-paint/resize-final-proof/rounded/validation.json`。

画纸直属分割线吸附时，先按浏览器的整数布局起点和参考线计算尺寸，再将结果按 1 DIP 取整，最后用原始布局坐标固定对侧锚点。Windows 200% 实窗在 31.9% 画布缩放下验证横线右、左端及竖线下、上端，保存长度分别为 103、207、26 和 206 DIP。四组与原版配置的最大字段误差小于 `1e-11` 个百分点。22% 缩放的四个原版样本也纳入回归。每次拖动只新增一次布局、栅格化和合成，吸附范围内继续移动、松手与保存复用当前结果。四组实窗均完成撤销、重做和 V2 保存重开。记录位于 `artifacts/test-results/windows-designer-root-line-snap/validation.json`。

画纸直属分割线在自由拖拽和按 Alt 临时关闭吸附时也按 1 DIP 取整。Windows 200% 实窗在 31.9% 画布缩放下，对照了横线右、左端及竖线下、上端的自由拖拽。保存长度分别为 165、127、126 和 92 DIP，四组的 V2 长度与锚点均与原版一致。每次拖拽只新增一次布局、栅格化和合成，松手及保存复用已有结果。Alt 的原生指针与键盘回归核对了 107 DIP 的序列化长度，与原版保存值一致。回归还覆盖拖前的垂直轴抖动、松手和撤销重做。记录位于 `artifacts/test-results/windows-designer-root-line-free/validation.json`。

嵌套的绝对定位分割线端点吸附图层边缘和显式画纸参考线，自由拖拽使用 1 DIP 尺寸步长。Windows 200% 实窗在 31.9% 画布缩放下对照横线右、左端和竖线下、上端，保存长度分别为 68、71、31 和 38 DIP。四组均保留对侧锚点、3 像素粗细及父容器，完成撤销、重做和 V2 保存重开。每组拖拽只新增一次布局、栅格化和合成，松手和保存复用渲染结果。横线右端和竖线下端各拖动 70 DIP 越过父容器边界，最终长度分别为 103.6750319 和 62 DIP。六组样本的 V2 字段与原版最大相差不到 `1e-11` 个百分点。记录位于 `artifacts/test-results/windows-designer-nested-line-resize/validation.json`。

贴近父容器边缘时，用选框的整数布局原点和实际位置之间的偏移校正图层参考线。吸附计算和参考线绘制共用该偏移。Windows 200% 实窗对照横线右、左端和竖线下、上端的 V2 保存值，最终长度分别为 103.6750319、96.6570319、62 和 59.6530319 DIP，长度和位置字段最大相差不到 `1e-11` 个百分点。横竖参考线的三个像素取样最大通道差为 2。四组均完成撤销、重做和保存重开，每次拖拽只新增一次布局、栅格化和合成。水平右端移动 11 DIP 的原版样本在首次移动后显示吸附，第二次同坐标的移动后写入该 V2 值。Avalonia 在一次拖拽中提交结果。记录位于 `artifacts/test-results/windows-designer-nested-line-guide-space/validation.json`。

## 画布指针

分割线线身显示移动指针，八个缩放手柄按水平、垂直或对应的斜向显示。旋转手柄和空白处按空格时显示张开的手形，旋转及平移期间显示握住的手形。Windows 200% 实窗确认了移动、水平与斜向指针、旋转时手形变化、空白处按空格及释放后的默认指针。实际旋转可一次撤销，配置恢复原有字节。回归覆盖全部八个手柄、捕获丢失和禁用，以及空格平移期间复用当前帧、模板与历史保持一致。记录位于 `artifacts/test-results/windows-designer-cursor/validation.json`。

桌面旋转杆长 40 DIP，垂直于屏幕上的选框上沿。旋转使用当前视口的指针角度，父容器旋转和横纵缩放不等时也沿用该规则。原版 WebView2 的六组回归覆盖普通和非等比缩放父容器、两档画布缩放及 Shift 的 15° 吸附。同一位置附近继续拖动时，只要吸附角度未变化就复用当前预览。

Windows 200% 实窗在 31.9% 和 22% 画布缩放下，对照非等比父容器内的两次拖拽。最终角度的最大差为 0.00023°，预览外接矩形的最大差小于 0.013 DIP，手柄中心相差小于 0.3 DIP。两次拖拽各新增一次图层栅格化和合成，解码、布局和编码计数保持一致。撤销、重做及保存重开验证了 V2 角度、图层归属和配置哈希。记录位于 `artifacts/test-results/windows-designer-rotation-geometry/validation.json`。

尺寸和旋转手柄悬停时绘制原版的 4 DIP 蓝色外晕。未选中图层显示 1 DIP 描边，描边距图层 1 DIP，悬停嵌套图层时父容器也会反馈。按住空格时暂时隐藏选框，松开后恢复。Windows 200% 实窗的五处悬停像素与 WebView2 对照，RGB 各通道最大差为 3。

桌面选框按原版顺序绘制四条 1 DIP 蓝边及每条边外的 0.5 DIP 半透明白边，相邻边靠近时保留白边的叠加效果。Windows 200% 缩放实窗在 31.9% 和 22% 画布缩放下对照横竖分割线的静止、拖动、松手共十二组，选框中段横截面平均 RGB 通道差从 19.64 降到 5.44。指针开始拖动后，手柄切换为常规阴影，松手后按当前位置恢复悬停外晕。四组真实鼠标操作的手柄取样与 WebView2 最大相差 5 个通道单位。选框、分割线和同级布局保持原坐标，松手和保存复用画布帧。对照图和取样记录位于 `artifacts/test-results/windows-line-selection-edges/`。

实窗鼠标按下、原地移动和松手使用同一坐标时，分割线长度、模板、历史和处理计数一致。随后实际向右拖动手柄 14 DIP，原生长度增加 11.803 DIP，与原版差约 0.002 DIP，新增一条撤销历史。撤销恢复原配置和选框。像素与输入记录位于 `artifacts/test-results/windows-designer-pointer-feedback/validation.json`。

选框、手柄及参考线作为一组绘制，静止时显示 1 DIP 白色柔影，按住拖动时切换为 2 DIP 深蓝投影。Windows 200% 实窗中，按住右手柄时左手柄下方一处的 RGB 变化与 WebView2 一致，松手恢复。原地点击复用同一模板帧和历史。竖线拖拽时，参考线主体保持 `#FF4D67`，取样处白边及外侧投影的 RGB 通道最大差为 1。投影记录位于 `artifacts/test-results/windows-designer-selection-shadow/validation.json`，抗锯齿边缘见 [拖拽参考线](#拖拽参考线)。

鼠标悬停和按下共用尺寸手柄的可见圆角及旋转手柄的 11 DIP 圆形边界，触摸继续使用较大的命中区。Windows 200% 实窗与 WebView2 对照，从容器右上角旁拖动 20 × 9 DIP 时只平移，容器宽高保持。直接从角点向右上拖动时调整宽高。两次操作各可一次撤销，撤销后 V2 配置哈希与起点一致。点击旋转手柄外圈取消选中，复用同一预览帧，模板与历史保持一致。记录位于 `artifacts/test-results/windows-designer-grip-hit/validation.json`。

画布直属绝对定位容器的桌面尺寸手柄采用原版的 1 DIP 步长，并按原版计算固定点。边手柄只写入操作轴的尺寸，角手柄写入两轴。Windows 200% 实窗在 31.9% 和 22% 画布缩放下对照 WebView2 的七次拖拽，纸面相对位置与尺寸的最大差异为 0.0072 DIP。22% 缩放样本保存后，两版容器的 V2 位置和尺寸字段一致，分割线的父级、粗细与宽度也一致。Avalonia 重开后保留配置哈希和 95 × 59 DIP 尺寸。每次拖拽只新增一次布局、栅格化与合成，松手、切换缩放和保存复用已有渲染结果。记录位于 `artifacts/test-results/windows-designer-container-resize/validation.json`。

嵌套绝对定位容器也采用 1 DIP 步长。父容器旋转和非等比缩放时，先将指针行程转换为子容器的布局坐标，再计算新宽高。Windows 200% 实窗验证普通子容器 67 × 17 DIP、旋转子容器 66 × 26 DIP，以及 22% 下边手柄将宽度调整到 48 DIP。普通容器保存后的 V2 位置和尺寸字段与 WebView2 相差不足 0.00006 个百分点。Avalonia 使用起点和目标坐标计算，每次实窗拖拽只新增一次布局、栅格化与合成，松手和保存复用已有结果。普通容器与边手柄的历史采样位于 `artifacts/test-results/windows-designer-nested-container-resize/validation.json`。

初始位于父容器内的子容器拖过边界再折返时，侧边手柄连续应用前一步的尺寸和位置修正。Windows 200% 实窗对照了右侧、上侧、默认吸附及 Alt，共四组和 20 次移动。选框坐标和尺寸最大相差 0.00323 DIP，保存结果最大相差 0.00170 DIP。每次有效移动只生成一份预览，重复坐标、松手和保存复用已有结果。四组回归均验证了一次撤销，实窗另核对重做和关闭重开后的 V2 配置。记录位于 `artifacts/test-results/windows-designer-container-side-replay/validation.json`。

绝对定位容器在拖动时保留手势开始的场景。独立位图围绕栅格裁剪范围变换，透明分组沿自身坐标轴变换子图层，父容器统一合成时只更新选框。两个独立绘制样本的文字在拖动中拉伸，松手后回到正常字宽。父容器统一合成的样本中，两版文字都在松手后才重排。拖动样本各新增一次布局、栅格化与合成，松手和保存复用结果。实窗核对撤销、重做和三个 V2 配置的重开哈希。回归还覆盖根级容器及取消。记录位于 `artifacts/test-results/windows-designer-absolute-live-layers/current/validation.json`。

旋转或非等比缩放的父容器会将拖动选框的原点位移投影到父容器坐标系。达到父容器边界时，选框继续使用边界计算出的锚点。Windows 200% 实窗对照 31.9% 与 22% 缩放下的右侧、顶部和右下角手柄，四组拖动中选框的局部坐标误差小于 0.001 DIP，画布包围盒误差小于 0.013 DIP。另在 67 × 17 DIP 的透明分组样本中核对了拖动时的子文字边界，两版测量一致。拖动预览记录位于 `artifacts/test-results/windows-designer-rotated-resize-origin/validation.json`。

边手柄松手时提交已投影的原点，维持垂直于操作轴的原有尺寸。Windows 实窗对照顶部和两组右侧手柄，最终局部坐标与原版相差小于 0.00051 DIP。实窗也验证了左侧和底部手柄，松手复用已准备的画布帧，撤销恢复原模板，顶部手柄保存重开后配置哈希及几何一致。记录位于 `artifacts/test-results/windows-designer-rotated-resize-commit/validation.json`。

角点松手时也保存经父坐标系投影的原点。普通父容器仍按其直接坐标计算固定点。原版旋转父容器的左下角样本，对角点沿纵轴移动了 5.566 DIP。按住 Alt 关闭原版吸附后，Windows 200% 实窗的四个角点、两档缩放及两个边界样本共七组，松手局部坐标和尺寸与原版相差最多 0.00049 DIP。撤销恢复原配置，越界样本保存重开后配置哈希和布局一致。前后对照位于 `artifacts/test-results/windows-designer-container-corner-audit/validation.json` 和 `artifacts/test-results/windows-designer-container-corner-boundary/final-probe/validation.json`。

两个边界样本的原版重算复用了同一个鼠标事件。两轴同时变化且首轮约束尺寸与请求相差超过 3 DIP 时，Moveable 用尺寸差修正该轴的未取整请求，再进行一次取整和约束。Avalonia 在渲染前完成两次几何计算，边界样本的最终局部坐标和尺寸与原版相差小于 0.00005 DIP。单轴拖动继续保持另一轴尺寸，回归测试核对超过边界后草稿和画布帧保持一致。原版重算记录位于 `artifacts/test-results/windows-designer-container-corner-audit/parent-boundary-feedback-validation.json`。

默认吸附使用原版 Moveable 的整数布局偏移和图层边缘参考线。角点先分别检查当前手柄和相邻两个角点，再以第一次修正后的尺寸复核当前手柄。父容器导致尺寸重算时，以修正后的指针请求重新计算吸附，最后只提交一份画布帧。Windows 200% 实窗对照十四组：普通父容器与原版最大差小于 0.00004 DIP，旋转父容器小于 0.00076 DIP。低缩放样本中，右下角移动 13 × 8 DIP，松手后尺寸为 50 × 20 DIP。重新打开 V2 配置后，画布缩放恢复为适合窗口，保存的局部坐标和配置哈希一致。记录位于 `artifacts/test-results/windows-designer-container-corner-snap/final-probe/validation.json`。

旋转的透明分组使用画布已绘制的内容计算子容器背景模糊。首次修复的 Windows 200% 实窗中，纹理在松手后保持模糊。相同取样区的亮度标准差为 17.0，原版为 15.5，重开后导出的 1080 × 810 JPEG 为 16.6。实窗核对撤销、重做和保存重开的 V2 配置哈希。导出只新增一次编码。记录位于 `artifacts/test-results/windows-designer-nested-backdrop/validation.json`。

设计器在静止、拖动和松手时复用视口分层绘制。高斯滤镜先镜像延伸取样边缘，再做模糊，因此不透明背景的边界保持不透明。Windows 200% 实窗核对了两档缩放的直边样本。滤镜外侧红色和内侧白色的取样点与 WebView2 相同，内部模糊纹理代表点的色道差至多为 1。旋转分组实例的松手位置和尺寸相差小于 0.00005 DIP，内部取样的平均色道差为 2.67。手势新增一次布局、栅格化和合成，缩放、松手及保存复用已有场景。重新打开后导出的 JPEG 与修改前哈希相同。记录位于 `artifacts/test-results/windows-designer-backdrop-fidelity/verified/validation.json`。

已越界的绝对定位子容器和 Logo 使用侧边手柄时，实时选框按原版临时收缩两轴，保存时写入选框原点和操作轴的尺寸。非操作轴保留模板原值，所以保存后的外接框仍可能超出父容器。连续拖动时，前一步的尺寸与位移修正会影响后续指针事件，包括越过边界再折返的情况。

Windows 200% 实窗在 31.9% 画布缩放下核对了右侧、上侧、默认吸附及 Alt，共 16 组和 48 次移动。实时选框各轴最大相差 0.00202 DIP，保存后的最大差值为 0.00101 DIP。每次有效移动只新增一次布局、栅格化和合成。重复坐标、相同限位结果、松手和保存复用已有结果。撤销、重做和关闭重开后核对 V2 配置，Logo 移走外部源图后仍从模板相对路径加载同一资源。记录位于 `artifacts/test-results/windows-designer-oversized-legacy-side/validation.json`。

绝对定位 Logo 的边手柄和解锁角点沿用 1 DIP 步进，边手柄只改变操作轴。Windows 200% 实窗中，右侧手柄、自由角点和 8 × 8 DIP 下限与原版的布局坐标一致。两版 132 × 49 DIP 的宽幅结果在四角内侧都显示素材颜色。Avalonia 完整属性中的比例锁定沿用当前 Logo 框比例，20 DIP 水平角点拖动保持 5∶3。原版在 900 DIP 桌面参照窗口隐藏「缩放」工具，该样本使用默认自由缩放。比例开关保留当前帧、模板字节和历史。两档缩放下验证撤销和保存。移走合成源图后，重开仍可从模板内的相对资源路径加载同一图像，并恢复 88 × 46.2 DIP 尺寸。拖拽、松手和保存期间复用已解码的素材。记录位于 `artifacts/test-results/windows-designer-logo-resize/validation.json` 和 `artifacts/test-results/windows-designer-logo-lock-audit/validation.json`。

独立 Logo 在角点和侧边拖动期间复用原位图。Windows 200% 实窗对照原版右下角和右侧手柄，按下至松手前均显示同一份 355 × 215 像素的图层位图。两组拖动及最终选框坐标与原版一致，双色图案的分界差小于 0.51 DIP，色带内采样的 RGB 一致。右侧手柄的实时框高度取整为 67 DIP，松手后恢复原高 66.99 DIP。每次拖动只新增一次布局、栅格化和合成，松手和保存复用结果。另在实窗打开完整属性并开启比例锁定，拖动中两轴倍率均约为 1.17913，选框保持 5∶3。回归覆盖上侧、锁比例角点、合成容器与取消。在保存重开前移走源图，模板使用内部资源恢复 129 × 66.99 DIP 图框，配置和资源哈希一致。记录位于 `artifacts/test-results/windows-designer-logo-live-raster/validation.json`。

嵌套 Logo 的侧边手柄使用旋转父容器的坐标系计算选框原点，保存时保留未操作轴的原始尺寸。Windows 200% 缩放实窗通过隔离探针对照原版 WebView2 的四个边手柄和一个触及父容器上边界的样本，拖动中与保存后的位置和尺寸最大相差 0.0011 DIP。边界样本的原版选框高度从首次请求的 32 DIP 调整为 26 DIP，Avalonia 在同一次指针更新中算出最终尺寸与原点。每组新增一次布局、栅格化和合成及一条撤销历史。松手和保存复用预览。移走外部源图后，新进程从模板相对路径恢复 Logo，配置和素材哈希一致。记录位于 `artifacts/test-results/windows-designer-nested-logo-origin/validation.json`。

同一次拖动内连续越过上边界后再折返，后续指针位置继续使用前一步测得的尺寸和选框原点。Windows 200% 缩放实窗用隔离探针对照四步越界折返轨迹，选框和保存后的位置、尺寸最大相差 0.0032 DIP，两版均保存约 8 DIP 高度。右侧手柄在父容器内往返四步，最大差异为 0.0013 DIP。每次有效移动只生成一份预览，重复坐标、松手和保存复用已有结果。每次拖动新增一条历史，新手势和取消后重试均从初始布局开始。撤销、重做、V2 重开及移走外部源图后的模板资源读取均已核对。越界和边界内的实窗记录位于 `artifacts/test-results/windows-designer-logo-continued-resize/validation.json` 和 `artifacts/test-results/windows-designer-logo-continued-resize/interior-resize-validation.json`。

嵌套 Logo 缩放沿用原版的 Alt 时序。每次指针移动先使用上一轮吸附状态，随后按当前 Alt 状态进行边界重算。吸附检测沿活动边的两个端点与中点，参考线采用原版的布局取整。Windows 200% 实窗覆盖 22% 缩放下拖前已按住 Alt、拖动中松开再按下，以及 31.9% 缩放的右侧手柄。隔离探针使用同一组输入，两版 16 个选框的位置和尺寸最大相差 0.0014 DIP，保存重开最大相差 0.0004 DIP。持有 Alt 的取样中无参考线显示。重复坐标、相同布局、松手和保存复用预览，每次拖动新增一条历史。撤销、重做和从相对路径恢复 Logo 均已验证。记录见 `artifacts/test-results/windows-designer-logo-alt-snap/validation.json`。

连续布局中的容器也按 1 DIP 步长换算尺寸，父容器的内边距、间距和同级顺序继续参与布局。Windows 200% 实窗在 31.9% 和 22% 画布缩放下对照横向及纵向的六次拖拽。选中容器和前后同级的最终布局坐标差小于 0.0001 DIP。前方图层保持位置，后方图层沿排列方向移动。拖拽新增一次布局和合成，同一步内的后续指针移动、松手及保存复用当前结果。两个 V2 样本重开后保留连续定位方式、图层顺序、尺寸和配置哈希。最终布局记录位于 `artifacts/test-results/windows-designer-flow-resize/validation.json`。

连续布局的横线和竖线在拖拽时以 1 DIP 步进，按住 Alt 隐藏参考线时仍使用相同步长。松手沿用父容器内边距换算长度和重排同级图层。Windows 200% 实窗在 31.9% 和 22% 画布缩放下对照四次拖拽，两版实时选框长度一致，松手后的分割线和前后同级坐标最大相差 0.00006 DIP。两个 V2 样本保存后在新进程重开，保留原层级、同级顺序及 3 像素粗细，配置哈希和重排结果一致。每次拖拽只新增一次布局、栅格化和合成，松手和保存复用结果。实窗记录位于 `artifacts/test-results/windows-flow-line-resize/validation.json`。

八组原版 Windows WebView2 记录包含松手前后的选框、同级图层坐标和截图。31.9% 横向样本的活动选框宽 61 DIP，松手后布局宽 59.2212 DIP，后方图层的横坐标从 78.3097 移至 88.9083 DIP。纵向样本的活动选框高 41 DIP，松手后布局高 39.1319 DIP，后方图层的纵坐标从 52.4462 移至 62.1546 DIP。距离均相对父容器内容区。带背景的横向样本在三个阶段都只发布父容器的独立场景图像，子容器通过覆盖框显示活动尺寸。原版记录位于 `artifacts/test-results/windows-designer-flow-during-resize/measurements.json` 和 `artifacts/test-results/windows-designer-flow-isolation/webview-row.json`。

完整设计器在父容器合成子树的连续布局中，按下手柄后保留原画布像素，选框随指针更新，松手显示已准备好的重排结果。Windows 200% 实窗在 31.9% 缩放下验证横向和纵向样本，拖动中的选框与原版相差小于 0.00005 DIP，松手前后的画布像素和同级坐标也分别核对。显示期间复用原画布位图，松手复用拖动期间准备的布局和合成，各样本只新增一次布局、栅格化和合成。回归覆盖取消恢复，实窗验证撤销、重做和两个 V2 配置重开后的 SHA-256。证据见 `artifacts/test-results/windows-designer-flow-release/validation.json`。

独立绘制的连续布局子容器和透明分组在拖动中只缩放选中的分支。Windows 200% 实窗对照右侧拖动 12 DIP，选框和变换与原版一致，后方色块右边缘拖动期间保持不动，松手后前进 10.5 DIP，两版各阶段相差小于 0.003 DIP。透明分组中子文字的可见边界相差小于 0.51 DIP。每次手势只准备一次布局和合成，松手及保存复用结果。实窗验证撤销、重做和重开，回归覆盖纵向、取消和同一尺寸步内的渲染复用。记录位于 `artifacts/test-results/windows-designer-flow-live-layers/current/validation.json`。

## 文字角点缩放

桌面文字角点按从按下位置算起的指针行程等比缩放文字内容，字号限制为画布短边的 0.1% 至 25%。描边和内边距固定，文本框高度由文字排版计算。参考线可以显示，字号按指针行程计算。

Windows 200% 缩放实窗与原版 WebView2 使用同一 900 × 640 DIP 客户区。向下拖右下角 34 DIP 时，字号由 4% 变为 4.83567%。向下拖左上角 27 DIP 时，字号变为 3.33638%。两组保存字号、宽度和锚点与原版一致，最终选框各项坐标差均小于 0.008 DIP。两份 V2 模板分别保存、关闭和重开，配置哈希和选框一致。放大样本实测撤销、重做及保存复用，回归覆盖旋转和非等比缩放后的字号上下限，在达到上限或下限后继续拖动不会再次渲染。记录位于 `artifacts/test-results/windows-designer-text-corner/validation.json`。

两个角点在拖动中按选框的横纵比例变换同一份字形缓存。带描边的右下角样本横向放大约 1.20489 倍，纵向放大约 1.16907 倍，松手后才显示最终排版。Windows 200% 实窗实测两个方向，拖动中选框和图像中心相对原版的差异均小于 0.00021 DIP，取样的字形边界差小于 0.5 DIP。每次手势新增一次布局、栅格化和合成，松手与保存复用已有结果。两组均验证撤销、重做和保存重开。若文字是合成容器里的子节点，拖动期间保留原合成图像，仅更新选框。四项回归覆盖独立字形、容器合成、提交和取消。记录位于 `artifacts/test-results/windows-designer-text-corner-live/validation.json`。

文字位于圆角背景模糊层下方时，拖动中的模糊取样随已绘制的字形更新。Windows 200% 实窗以八条纹理和半透明模糊层对照原版。右下角拖动 34 DIP 时，选框误差小于 0.00021 DIP，避开选择线的 2660 个内部采样点平均色道差为 3.41/255。松手及保存复用准备好的布局和渲染，实窗核对了撤销、重做和重开后的 V2 配置哈希。渲染记录位于 `artifacts/test-results/windows-designer-text-backdrop/validation.json`。

选框、悬停描边和参考线沿用原版的画布叠放顺序。根级图层的层级为 2 时，选框绘制在该图层上方。高于 2 的根级图层覆盖选框重叠段，嵌套节点随根级分组一起绘制。Windows 200% 实窗在静止、拖动及松手后对照同级和高一级的模糊层。高一级样本中，模糊区内蓝色选框的取样点两版均为 0，区外像素计数一致。同级样本的区内像素计数相差 2，区外计数一致。两份模板都验证了撤销、重做和保存重开。选框与场景复用共享缓存，无额外解码、布局、栅格化或编码。回归还覆盖嵌套分组和不透明前景。记录位于 `artifacts/test-results/windows-designer-text-backdrop/stacking/validation.json`。

嵌套文字碰到父容器边界时，原生按容器实际允许的内容宽度回算字号。Windows 200% 缩放实窗和原版 WebView2 均向右拖右下角 48 DIP。初始越界样本的字号由 4% 调整为 2.79570%，选框收回父容器内。另一份初始位于容器内的样本放大后贴住容器右边界，字号为 4.53238%。两个样本的最终选框最大误差小于 0.011 DIP，保存重开后 V2 配置哈希和画布几何一致。越界样本验证了撤销和重做。实窗每次拖动各执行一次布局、栅格化与合成，保存复用预览。记录位于 `artifacts/test-results/windows-designer-nested-text/validation.json`。

选框贴边后，后续指针移动复用同一草稿和画布帧。回归在两种嵌套文字场景中分别推进四次指针，每次等待渲染稳定，核对布局、栅格化、合成、解码及编码计数。Windows 200% 实窗撤销后从同一角点分别拖动 34 和 72 DIP，两次得到相同的字号、宽度和选框。保存重开后读回同一 V2 配置，最终选框与原版 WebView2 的测量差仍小于 0.011 DIP。记录位于 `artifacts/test-results/windows-designer-text-boundary/validation.json`。

## 文字框宽度调整

文字框的左右手柄按原版 1 DIP 步长改变布局宽度，最小宽度为 8 DIP。拖动时固定对边的水平坐标，字号、描边和内边距保持原值。自动宽度保存为百分比，自动高度随文字排版更新。同一宽度步内的后续指针移动复用草稿和预览，松手只提交一次撤销记录。

Windows 200% 实窗在 31.9% 和 22% 画布缩放下使用与原版 WebView2 相同的 MiSans 文件。四次换行拖拽的最终宽度分别为 92、45、8 和 65 DIP，最终选框的最大坐标差小于 0.001 DIP。22% 样本的 V2 宽度与纵向锚点相差小于 0.00001 个百分点，重开后配置哈希与布局尺寸一致。每次实窗拖拽新增一次布局、栅格化和合成，松手和保存复用已有渲染结果。

独立文字层在左右手柄拖动中复用共享场景缓存的字形，按原版的横向比例和平移显示，松手后切换到排版结果。扩大到 92 DIP 时，两版均横向拉伸约 1.53868 倍。四组样本的拖动中选框最大差小于 0.00006 DIP，原生截图的最末一行字形在松手前保持原行数，松手后才产生换行变化。抓取缓存无需额外解码、布局或编码，并能在场景更新及释放后继续使用原像素。回归覆盖取消和缓存生命周期，实窗核对保存重开后的配置 SHA-256。记录位于 `artifacts/test-results/windows-designer-text-live-raster/validation.json`。背景模糊取样与文字角点共用，其他独立图层的实时呈现仍需核对。

同字体的自动宽度起点与原版相差不到 0.00001 DIP。Windows 备用字体另实测三个拖拽样本，在各自初始宽度上按相同步长调整，最终宽度随字体的字宽变化。保存重开后保留百分比宽度和自动高度。记录位于 `artifacts/test-results/windows-designer-text-width/validation.json`。
