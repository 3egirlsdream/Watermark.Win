using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Components.Mac.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Direction = Watermark.Shared.Enums.Orientation;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateLayoutPanel
{
    private bool keepTransformRatio = true;
    private bool advancedExpanded;
    private readonly HashSet<string> individualPadding = new(StringComparer.Ordinal);

    private void BuildNode(WMCanvas canvas, IWMControl node)
    {
        var style = node.Style;
        var enabled = !node.IsLocked;
        if (node is WMContainer && !WMCollageTemplate.IsFrame(canvas, node))
        {
            Section("连续布局", enabled);
            Options("排列方向", style.FlexDirection,
                [new(Direction.Horizontal, "横向", "rows"), new(Direction.Vertical, "纵向", "columns")],
                direction => style.FlexDirection = direction);
            Toggle("反向排列", style.FlexReverse, value => style.FlexReverse = value);
            Options("主轴对齐", style.JustifyContent,
                [new(WMJustifyContent.Start, "开始"), new(WMJustifyContent.Center, "居中"), new(WMJustifyContent.End, "末尾")],
                value => style.JustifyContent = value);
            Options("交叉轴对齐", style.AlignItems,
                [new(WMAlignItems.Start, "开始"), new(WMAlignItems.Center, "居中"),
                    new(WMAlignItems.End, "末尾"), new(WMAlignItems.Baseline, "文字基线")],
                value => style.AlignItems = value);
            Number("统一间距", style.Gap, 0, 25, .1, value => style.Gap = value);
        }

        Section("尺寸与定位", enabled);
        var isRoot = canvas.Children.Contains(node);
        var collage = canvas.PosterManifest.Kind == WMTemplateKind.Collage;
        if (!collage || !isRoot)
            Options("定位方式", style.Position,
                [new(WMPosition.Static, "流式布局"), new(WMPosition.Absolute, "自由定位")],
                value =>
                {
                    style.Position = value;
                    if (value != WMPosition.Static) return;
                    style.Top = style.Right = style.Bottom = style.Left = null;
                    style.Transform = new WMTransform();
                }, fixedSelection: isRoot);
        if (style.Position == WMPosition.Static)
        {
            Options("伸缩方式", style.Flex,
                [new(WMFlex.None, "固定尺寸"), new(WMFlex.Initial, "允许收缩"), new(WMFlex.Fill, "填充剩余")],
                value => style.Flex = value);
        }
        if (node is not WMLine)
        {
            if (collage) PercentSize("宽度", style.Width, value => style.Width = value, horizontal: true);
            else BuildLength("宽度", style.Width, value => style.Width = value, node, horizontal: true);
            if (WMCollageTemplate.IsFrame(canvas, node)) PercentSize("高度", style.Height, value => style.Height = value, horizontal: false);
            else BuildLength("高度", style.Height, value => style.Height = value, node, horizontal: false);
        }

        if (style.Position == WMPosition.Absolute)
        {
            Section("快捷对齐与锚定", enabled);
            BuildAlignmentRow(node);
            if (node is WMContainer && !WMCollageTemplate.IsFrame(canvas, node)) BuildPresets(style);
        }

        if (WMCollageTemplate.IsFrame(canvas, node)) return;
        var owner = group;
        var body = new StackPanel { Spacing = 8, IsEnabled = enabled };
        group = body;
        BuildAdvanced(canvas, node);
        if (style.Position == WMPosition.Absolute) BuildTransform(node);
        group = owner;
        var advanced = new Expander
        {
            Header = "高级布局",
            Content = body,
            IsExpanded = advancedExpanded,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        var current = CurrentContext();
        advanced.PropertyChanged += (_, change) =>
        {
            if (change.Property == Expander.IsExpandedProperty && current())
                advancedExpanded = advanced.IsExpanded;
        };
        AutomationProperties.SetName(advanced, "高级布局");
        AddCard(advanced);

        void PercentSize(string label, WMStyleLength size, Action<WMStyleLength> set, bool horizontal)
        {
            var percent = size.IsAuto ? MeasurePercent(node, horizontal) : size.Value;
            Number(label + "百分比", Math.Round(percent), 1, 100, 1,
                value => set(WMStyleLength.Percent(Math.Round(value))));
        }
    }

    private double MeasurePercent(IWMControl node, bool horizontal)
        => MeasurePercent(GetFrame()?.Layers.FirstOrDefault(layer => layer.NodeId == node.ID)?.Bounds, horizontal);

    internal static double MeasurePercent(WMDesignBounds? bounds, bool horizontal)
    {
        if (bounds is null) return 20;
        var parent = horizontal ? bounds.ParentWidth : bounds.ParentHeight;
        return parent > 0 ? (horizontal ? bounds.Width : bounds.Height) * 100 / parent : 20;
    }

    private void BuildLength(string label, WMStyleLength length, Action<WMStyleLength> set,
        IWMControl node, bool horizontal)
    {
        Options(label, length.Unit, [new(WMStyleUnit.Auto, "自动"), new(WMStyleUnit.Percent, "百分比")],
            unit => set(unit == WMStyleUnit.Auto
                ? WMStyleLength.Auto()
                : WMStyleLength.Percent(Math.Clamp(MeasurePercent(node, horizontal), 0, 100))));
        if (!length.IsAuto)
            Number(label + "百分比", length.Value, 0, 100, .1, value => length.Value = value);
    }

    private void BuildAdvanced(WMCanvas canvas, IWMControl node)
    {
        var style = node.Style;
        var parent = WMControlTree.FindParent(canvas, node.ID);
        var parents = WMControlTree.Flatten(canvas).OfType<WMContainer>()
            .Where(candidate => ReferenceEquals(candidate, parent) || WMControlTree.CanMove(canvas, node.ID, candidate.ID, out _))
            .Select(candidate => (candidate.ID, string.IsNullOrWhiteSpace(candidate.Name) ? "容器" : candidate.Name))
            .Prepend(("", "画布根级"));
        Select("所属容器", parent?.ID ?? "", parents, id =>
        {
            var targetParent = WMControlTree.Find(canvas, id) as WMContainer;
            if (ReferenceEquals(parent, targetParent)) return;

            var index = targetParent?.Controls.Count ?? canvas.Children.Count;
            var frame = GetFrame();
            var moved = frame is null
                ? WMControlTree.Move(canvas, node.ID, targetParent?.ID, index)
                : WMControlTree.MovePreservingVisualBounds(canvas, node.ID, targetParent?.ID, index,
                    frame.Layers.Select(layer => layer.Bounds).ToArray(),
                    frame.ContentViewport.Width, frame.ContentViewport.Height);
            if (!moved) throw new InvalidOperationException("无法移动到所选容器。");
        }, LayoutPaint | WMTemplateChangeKind.Order);

        if (style.Position == WMPosition.Absolute)
        {
            AddHeading("定位边距（相对父内容区）");
            BuildInset("上", style.Top, value => style.Top = value);
            BuildInset("右", style.Right, value => style.Right = value);
            BuildInset("下", style.Bottom, value => style.Bottom = value);
            BuildInset("左", style.Left, value => style.Left = value);
            if (!WMCollageTemplate.IsFrame(canvas, node))
                Number("层叠顺序", style.ZIndex, -20, 20, 1, value => style.ZIndex = (int)value,
                LayoutPaint | WMTemplateChangeKind.Order, unit: "");
        }

        if (WMCollageTemplate.IsFrame(canvas, node)) return;
        AddHeading("间距（相对画布短边）");
        var margin = style.Margin;
        Number("上外边距", margin.Top, -25, 25, .1, value => margin.Top = value);
        Number("右外边距", margin.Right, -25, 25, .1, value => margin.Right = value);
        Number("下外边距", margin.Bottom, -25, 25, .1, value => margin.Bottom = value);
        Number("左外边距", margin.Left, -25, 25, .1, value => margin.Left = value);

        if (node is WMContainer)
        {
            var pad = style.Padding;
            var split = pad.Left != pad.Top || pad.Right != pad.Top || pad.Bottom != pad.Top;
            var showSplit = split || individualPadding.Contains(node.ID);
            Toggle("分别设置四边内边距", showSplit, value =>
            {
                if (value) individualPadding.Add(node.ID);
                else
                {
                    individualPadding.Remove(node.ID);
                    style.Padding = new WMThickness(pad.Top);
                }
            });
            if (showSplit)
            {
                Number("上内边距", pad.Top, 0, 25, .1, value => pad.Top = value);
                Number("右内边距", pad.Right, 0, 25, .1, value => pad.Right = value);
                Number("下内边距", pad.Bottom, 0, 25, .1, value => pad.Bottom = value);
                Number("左内边距", pad.Left, 0, 25, .1, value => pad.Left = value);
            }
            else
                Number("统一内边距", pad.Top, 0, 25, .1, value => style.Padding = new WMThickness(value));
        }

        Options("溢出内容", style.Overflow, [new(WMOverflow.Hidden, "裁切"), new(WMOverflow.Visible, "显示")],
            value => style.Overflow = value);
        AddHeading("混合与分组");
        Number("不透明度", (style.Opacity ?? 1d) * 100d, 0, 100, 1,
            value => style.Opacity = value >= 99.9 ? null : Math.Clamp(value / 100d, 0, 1),
            WMTemplateChangeKind.Paint, unit: "%");
        VisualCards("混合模式", style.BlendMode,
            [(WMBlendMode.Normal, "正常"), (WMBlendMode.Multiply, "正片叠底"),
                (WMBlendMode.Screen, "滤色"), (WMBlendMode.Overlay, "叠加"),
                (WMBlendMode.Darken, "变暗"), (WMBlendMode.Lighten, "变亮")],
            InspectorVisualPreviews.BlendMode, value => style.BlendMode = value, WMTemplateChangeKind.Paint);
        if (node is WMContainer roleContainer && canvas.PosterManifest.Kind == WMTemplateKind.Collage && canvas.Children.Contains(node))
        {
            Options("拼图角色", roleContainer.LayerRole,
                [new(WMLayerRole.Normal, "前景装饰"), new(WMLayerRole.CollageBackground, "底层底图")],
                value => roleContainer.LayerRole = value, LayoutPaint | WMTemplateChangeKind.Order);
        }
    }

    private void BuildInset(string label, WMStyleLength? inset, Action<WMStyleLength?> set)
    {
        Toggle(label + "锚定", inset is not null, enabled => set(enabled ? WMStyleLength.Percent(0) : null));
        if (inset is not null)
            Number(label + "侧定位距离", inset.Value, -25, 125, .1, value => set(WMStyleLength.Percent(value)));
    }

    private void BuildPresets(WMStyle style)
    {
        var presets = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        foreach (var (label, top) in new[] { ("底部通栏", false), ("顶部通栏", true) })
            presets.Children.Add(Command(label, null, () => Write(label, () =>
            {
                style.Left = WMStyleLength.Percent(0);
                style.Right = null;
                style.Top = top ? WMStyleLength.Percent(0) : null;
                style.Bottom = top ? null : WMStyleLength.Percent(0);
                style.Width = WMStyleLength.Percent(100);
                if (style.Height.IsAuto) style.Height = WMStyleLength.Percent(top ? 12 : 14);
                style.Transform.OffsetXPercent = style.Transform.OffsetYPercent = 0;
            }, LayoutPaint, refresh: true)));
        presets.Children.Add(Command("铺满父级", null, () => Write("铺满父级", () =>
        {
            style.Left = WMStyleLength.Percent(0);
            style.Right = WMStyleLength.Percent(0);
            style.Top = WMStyleLength.Percent(0);
            style.Bottom = WMStyleLength.Percent(0);
            style.Width = WMStyleLength.Auto();
            style.Height = WMStyleLength.Auto();
            style.Transform.OffsetXPercent = style.Transform.OffsetYPercent = 0;
        }, LayoutPaint, refresh: true)));
        AddField(presets, "版式预设");
    }

    private void BuildTransform(IWMControl node)
    {
        const WMTemplateChangeKind geometryPaint = WMTemplateChangeKind.Geometry | WMTemplateChangeKind.Paint;
        var transform = node.Style.Transform;
        AddHeading("变换");

        void Constrain()
        {
            if (GetNodeBounds(node) is not { } bounds) return;
            MacCanvasTransform.Apply(node, MacCanvasBoundary.ConstrainTransform(bounds,
                new MacCanvasInteraction(node.ID, "布局", transform.OffsetXPercent, transform.OffsetYPercent,
                    transform.ScaleX, transform.ScaleY, transform.Rotation)));
        }

        Number("水平坐标", transform.OffsetXPercent, -100, 100, .1,
            value => { transform.OffsetXPercent = value; Constrain(); }, WMTemplateChangeKind.Geometry);
        Number("垂直坐标", transform.OffsetYPercent, -100, 100, .1,
            value => { transform.OffsetYPercent = value; Constrain(); }, WMTemplateChangeKind.Geometry);
        Number("旋转", transform.Rotation, -180, 179.9, .1,
            value => { transform.Rotation = value; Constrain(); }, geometryPaint, "°");
        Toggle("保持宽高比例", keepTransformRatio, value => keepTransformRatio = value, WMTemplateChangeKind.Selection);
        InspectorNumericField? scaleY = null;
        var scaleX = Number("水平缩放", transform.ScaleX, .1, 4, .01, value =>
        {
            transform.ScaleX = value;
            if (keepTransformRatio) transform.ScaleY = value;
            Constrain();
            scaleY?.SetValue(transform.ScaleY);
        }, geometryPaint, "×");
        scaleY = Number("垂直缩放", transform.ScaleY, .1, 4, .01, value =>
        {
            transform.ScaleY = value;
            if (keepTransformRatio) transform.ScaleX = value;
            Constrain();
            scaleX.SetValue(transform.ScaleX);
        }, geometryPaint, "×");

        var commands = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        commands.Children.Add(Command("重置变换", "arrow-counter-clockwise", () =>
            Write("重置变换", () => node.Style.Transform = new WMTransform(), geometryPaint, refresh: true)));
        commands.Children.Add(Command("固化位移", null, () =>
            Write("将位移固化到定位边距", () => MacCanvasTransform.FoldOffsetIntoAnchor(node, GetNodeBounds(node)),
                LayoutPaint, refresh: true)));
        AddField(commands, "变换操作");
    }

    private void AddHeading(string title) =>
        AddField(new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeight.SemiBold }, title);

    private WMDesignBounds? GetNodeBounds(IWMControl node) =>
        GetFrame()?.Layers.FirstOrDefault(layer => layer.NodeId == node.ID)?.Bounds;

    private void BuildAlignmentRow(IWMControl node)
    {
        var row = new Grid { ColumnDefinitions = new("*,*,*,*,*,*"), ColumnSpacing = 4 };
        var actions = new (string Label, string Icon, HorizontalAlignment? H, VerticalAlignment? V)[]
        {
            ("左对齐", "align-left", HorizontalAlignment.Left, null),
            ("水平居中", "align-center-horizontal", HorizontalAlignment.Center, null),
            ("右对齐", "align-right", HorizontalAlignment.Right, null),
            ("顶对齐", "align-top", null, VerticalAlignment.Top),
            ("垂直居中", "align-center-vertical", null, VerticalAlignment.Center),
            ("底对齐", "align-bottom", null, VerticalAlignment.Bottom)
        };
        foreach (var (label, icon, h, v) in actions)
        {
            var button = Command(label, icon, () => Write(label, () => AlignToParent(node, h, v, GetNodeBounds(node)), LayoutPaint, refresh: true), showLabel: false);
            Grid.SetColumn(button, row.Children.Count);
            row.Children.Add(button);
        }
        AddField(row, "快捷对齐");
    }

    public static void AlignToParent(IWMControl node, HorizontalAlignment? horizontal = null,
        VerticalAlignment? vertical = null, WMDesignBounds? bounds = null)
    {
        var style = node.Style;
        if (style.Position != WMPosition.Absolute) return;
        if (horizontal is HorizontalAlignment.Left or HorizontalAlignment.Center or HorizontalAlignment.Right)
        {
            var width = style.Width.IsAuto && bounds is { ParentWidth: > 0 }
                ? bounds.Width / bounds.ParentWidth * 100 : style.Width.Value;
            style.Left = horizontal == HorizontalAlignment.Right
                ? null : WMStyleLength.Percent(horizontal == HorizontalAlignment.Center ? CenterInset(width) : 0);
            style.Right = horizontal == HorizontalAlignment.Right ? WMStyleLength.Percent(0) : null;
            style.Transform.OffsetXPercent = 0;
        }

        if (vertical is VerticalAlignment.Top or VerticalAlignment.Center or VerticalAlignment.Bottom)
        {
            var height = style.Height.IsAuto && bounds is { ParentHeight: > 0 }
                ? bounds.Height / bounds.ParentHeight * 100 : style.Height.Value;
            style.Top = vertical == VerticalAlignment.Bottom
                ? null : WMStyleLength.Percent(vertical == VerticalAlignment.Center ? CenterInset(height) : 0);
            style.Bottom = vertical == VerticalAlignment.Bottom ? WMStyleLength.Percent(0) : null;
            style.Transform.OffsetYPercent = 0;
        }

        static double CenterInset(double percent) => Math.Clamp((100 - percent) / 2d, -25, 125);
    }

    internal static string DescribeLayout(WMCanvas canvas, IWMControl node)
    {
        if (WMCollageTemplate.IsFrame(canvas, node)) return "照片框";
        if (node is WMContainer)
        {
            var style = node.Style;
            var direction = style.FlexDirection == Direction.Horizontal ? "横向排列" : "纵向排列";
            return style.Gap == 0 ? direction : $"{direction} · 间距 {style.Gap:0.##}%";
        }

        var parent = WMControlTree.FindParent(canvas, node.ID);
        var reference = parent is null ? "画布" : string.IsNullOrWhiteSpace(parent.Name) ? "父容器" : parent.Name;
        return reference + (node.Style.Position == WMPosition.Static ? " · 流式布局" : " · 自由定位");
    }
}
