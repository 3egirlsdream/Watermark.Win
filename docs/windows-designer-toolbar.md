# Windows 设计器工具栏核对

范围遵循 [Windows / .NET 10 目标](windows-avalonia-goal.md)，整版功能与界面验收继续进行。

参照直接加载原 `MacDesignerToolbar`、`WmIcon`、Windows 宿主样式及 Masa.Blazor 1.11.9，在真实 Edge 中采集七组：1280px 普通状态、1100px 未保存、1000px 最小缩放、900px 最大缩放、长标题、保存中及实例完成。测量脚本不读取原生控件。第一次参照缺少标题和缩放查询默认值，修正后重新采集；禁用状态同时读取 Masa 类和 ARIA，避免把未设置原生 disabled 属性的按钮误判为可用。

原版实际按钮呈现与隔离 CSS 的声明不同：MButton 的边界没有被 `.icon-command` / `.save-command` 隔离选择器覆盖。稳态实测采用 28px 图标按钮、24px Phosphor 图标，保存为 28px 高、4px 圆角的 Masa 小按钮，主色 `#4318FF`、500 字重、`15/14`px 字距及 `112/9`px 横向留白。保存图标为 16px，保存中替换为 13px 圆环；原生端依据实际渲染结果迁移，没有改写原组件或 CSS。

工具栏保持 48px 高、左右 10px 留白、左右弹性列及中间至少 160px 的标题列。标题行高 19.5px、最大宽度 280px，未保存圆点计入居中宽度。原生文字只在该标题发生省略时保留完整受限行框，其他共享文字默认行为保留。缩放读数使用完整 48px 单元格和文本居中，避免将文字自身宽度当作单元格边界。

桌面原版没有额外的“更多”图标按钮。原生原有新建、打开、图片工作台和导出预览命令仍可从工具栏右键菜单访问，也支持在工具栏按钮上按 Shift+F10 或菜单键；鼠标与键盘回归验证实际打开并派发命令。保存圆环只在保存且已挂载时运转，移除控件即停止，再挂载且仍保存时恢复；保存结束停止并恢复原图标。

基准为 `Watermark.Avalonia.Tests/Fixtures/DesktopDesignerToolbarBrowserBaseline.json`，记录原源文件及原始浏览器采集的 SHA-256。新增十一项回归比较稳态按钮、图标、标题、缩放和保存文字边界、禁用状态、透明度、主色、字号、字重、字距、两种键盘菜单手势和动画生命周期；原缩放不改历史、不增加渲染的测试继续保留。初始相关布局、保存及生命周期 32 项通过，随后补充松键时序与菜单键回归。完整验收使用 `scripts/test-avalonia-windows.ps1`，证据汇总路径为 `artifacts/test-results/windows-designer-toolbar-validation.json`。

完整门禁期间原 `BusyCircle_PausesWithAncestorAndStopsOnDisposeWithoutPhotoReads` 发现新建模板圆环恢复显示后未重启。祖先在子级有效可见性缓存更新前发出通知，现按当前可见性标志判断是否恢复时钟；原测试的等待及断言均保留，原生命周期测试组通过。该改动只修正共享控件已有行为，未开展移动端专用开发。

以上稳态几何和保存动画证据不能证明整版逐像素一致。鼠标悬停/焦点/涟漪的完整视觉状态、字形像素、文字对话框和展开色盘仍需继续核对。

实窗发现键盘菜单在按下后立即打开，会在原生弹出层获得焦点后接收松键并关闭；[Avalonia 11.3.23 的 ContextMenu 松键处理](https://github.com/AvaloniaUI/Avalonia/blob/11.3.23/src/Avalonia.Controls/ContextMenu.cs#L367)明确执行该行为。现只在松键时打开并锚定当前按钮；补充按下期间尚未打开、松开后保持、Esc 关闭的断言，保留原有鼠标、键盘命令派发检查。
