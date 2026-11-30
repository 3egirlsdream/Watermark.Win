# V3 扁平相对锚定

桌面模板设计器和图片工作台继续读取、编辑和保存已有的 `LayoutSchemaVersion: 3` 模板。新建模板以及进入编辑的 V1/V2 模板使用 V2。模板库和导出按模板版本选择渲染引擎。

## 模型

- 所有图层写入各自的 `Containers`、`Texts`、`Logos`、`Lines` 数组。每项的 `PNode.PID` 为 `"0"`，同级 `SEQ` 连续且唯一。卡片与其视觉内容均在根级。以 `Style.ZIndex` 控制跨图层叠放。
- 每个图层通过 `Style.Constraints.Horizontal` 和 `Vertical` 定位。空 `TargetIds` 参考画布。单个目标参考该节点。多个目标参考它们的联合包围盒。
- 水平模式包括 `Left`、`Right`、`Center`、`LeftOf`、`RightOf`、`Stretch`。垂直模式包括 `Top`、`Bottom`、`Center`、`Above`、`Below`、`Stretch`、`Baseline`。拉伸使用 `Offset` 和 `EndOffset`，按两端间距计算尺寸。
- `CanvasPercent` 以画布相应轴为基准，`ShortEdgePercent` 以画布短边为基准。V2 同时使用轴百分比和短边间距时，迁移可补充 `ShortEdgeOffset`、`ShortEdgeEndOffset`。旧文本组含固定像素间隔时，迁移可写入 `FixedPixelOffset`。从 V2 容器提升的文字和图标可保留原有量测及栅格化行为。
- `LayoutChains` 记录联合居中链的有序 `MemberIds`、轴、整体对齐方式、参考图层、间距和偏移。链控制成员主轴位置，交叉轴仍由成员自身锚点确定。
- 卡片的 `Wrap` 可以启用包裹、设置目标与四边内边距。单独的 `ClipTargetId` 指定裁切参考卡片。包裹内边距和链内间距使用短边百分比。
- 画布尺寸策略、主图与素材槽、EXIF、文字和图片样式、外框效果仍由已有字段定义。

## 编辑与校验

使用画布上的「布局」浮层调整全局尺寸和边距、图层锚点、包裹与居中链。右侧检查器编辑内容、素材与效果。拖动图层只更新现有锚点间距。吸附后选择「贴靠」才更改参考图层。切换参考对象时从当前画布几何反算距离。

保存前确认引用均存在且无自引用，锚定和包裹依赖无环，链 ID 唯一，同轴链成员不重复。V3 配置使用 `WMTemplateValidator` 校验。现有 `validate_template_v2.py` 仅校验 V2。对动态 EXIF 使用长短两组素材和两个画布方向，比较设计预览与导出。显式迁移到 V3 的复杂 V2 嵌套组合可能使用参考几何，验证时应覆盖不同长宽比。
