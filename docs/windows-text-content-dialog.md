# Windows 文字内容弹层

范围遵循 [当前目标](windows-avalonia-goal.md)，仅进行 Windows / .NET 10 验证。

原 `MacSelectionInspector.razor` 与 `DesignConfigurationLayers.razor` 使用持久的 MDialog，桌面内容尺寸为 `width:min(980px,94vw);height:min(760px,92vh)`。Masa.Blazor 1.11.9 的默认 24px 外边距、90% 最大高度和 4px 圆角继续生效。原生固定 980×760 独立窗口现替换为客户区内的 `DesktopTextContentDialog`，复用现有遮罩、Tab 循环、背景命中隔离和焦点恢复；设计器及工作台已应用模板的两个文字入口统一使用它。

新增五组窗口尺寸检查覆盖 1280×850、900×600、1100×300、720×500、640×500，继续改变窗口尺寸，检查弹层居中及取消/完成按钮始终在边界内。它们目前依据原组件和安装包 CSS 推导，**尚不是浏览器实测基准**。对应参照页为 `/text-content-compare`；本次 Edge 状态读取连续超时，备用浏览器连接返回 `failed to write kernel assets: 系统找不到指定的路径。 (os error 3)`，没有生成或伪造五组浏览器测量结果。

原文字及片段样式用例仅更换弹层定位与键盘输入目标，并等待同一个编辑操作提交完毕；原有 EXIF、取消不改数据、一次提交、一条历史、渲染调用次数、规范像素和撤销断言完整保留。桌面持久弹层中的 Esc 关闭下拉/样式色盘或字段库后继续编辑，取消按钮仍明确放弃草稿。独立表单原有 Esc 行为与移动分支默认行为保留。

新增焦点检查发现延迟执行的初始焦点会覆盖已获得焦点的输入框；共享弹层现只在当前焦点确实位于弹层外时恢复。嵌套设计器回归覆盖在文字中输入、Tab 循环、根窗口快捷键不撤销底层模板，以及强制移除设计器时取消文字草稿和释放渲染缓存。

强制移除还复现了下拉组件的真实异常：祖先解除视觉父级后，在其移除回调内禁用子树，后代的连接缓存尚未清除，重建 Phosphor 子图标会抛出 `Visual is atached to visual tree but root could not be found`。`NativeSelect` 现跟踪挂载生命周期，在实际祖先链已无 TopLevel 的过渡区间停止重建，重新挂载后刷新。另增打开/关闭两种下拉状态的移除和重挂载回归。设计器禁用也移入异步释放的异常处理内，避免异常发生后释放完成任务永久悬挂。

整个文字编辑器的预览底色、字段库、头部排版、片段卡片及完整字体像素仍需继续对照原版；本轮弹层与生命周期修正不代表文字编辑界面或整版目标已经完成。最新证据保存在 `artifacts/test-results/windows-text-content-dialog-validation.json`。
