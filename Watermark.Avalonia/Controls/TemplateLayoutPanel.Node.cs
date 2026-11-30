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
    private Direction? displayedChainAxis;
    private static readonly (WMHorizontalAnchorMode, string)[] HorizontalModes =
    [
        (WMHorizontalAnchorMode.Left, "靠左"), (WMHorizontalAnchorMode.Center, "居中"),
        (WMHorizontalAnchorMode.Right, "靠右"), (WMHorizontalAnchorMode.LeftOf, "置于左侧"),
        (WMHorizontalAnchorMode.RightOf, "置于右侧"), (WMHorizontalAnchorMode.Stretch, "左右拉伸")
    ];
    private static readonly (WMVerticalAnchorMode, string)[] VerticalModes =
    [
        (WMVerticalAnchorMode.Top, "靠顶"), (WMVerticalAnchorMode.Center, "居中"),
        (WMVerticalAnchorMode.Bottom, "靠底"), (WMVerticalAnchorMode.Above, "置于上方"),
        (WMVerticalAnchorMode.Below, "置于下方"), (WMVerticalAnchorMode.Stretch, "上下拉伸"),
        (WMVerticalAnchorMode.Baseline, "基线对齐")
    ];
    private static readonly (WMConstraintOffsetUnit, string)[] OffsetUnits =
    [
        (WMConstraintOffsetUnit.CanvasPercent, "画布对应轴 %"), (WMConstraintOffsetUnit.ShortEdgePercent, "画布短边 %")
    ];

    private void BuildNode(WMCanvas canvas, IWMControl node)
    {
        var style = node.Style;
        var constraints = style.Constraints ?? new WMConstraints();
        var candidates = WMControlTree.GetValidAnchorTargets(canvas, node.ID);
        var chains = canvas.LayoutChains.Where(item => item.MemberIds.Contains(node.ID)).ToArray();
        var horizontalChain = chains.Any(item => item.Axis == Direction.Horizontal);
        var verticalChain = chains.Any(item => item.Axis == Direction.Vertical);
        var wrapped = constraints.Wrap is { Enabled: true, TargetIds.Count: > 0 };

        Section("尺寸与包裹", !node.IsLocked);
        Length("宽度", style.Width, value => style.Width = value, node, horizontal: true,
            enabled: !wrapped && (horizontalChain || constraints.Horizontal.Mode != WMHorizontalAnchorMode.Stretch));
        Length("高度", style.Height, value => style.Height = value, node, horizontal: false,
            enabled: !wrapped && (verticalChain || constraints.Vertical.Mode != WMVerticalAnchorMode.Stretch));
        if (node is WMContainer)
        {
            var wrap = constraints.Wrap ?? new WMSizeWrap();
            Toggle("自动包裹目标元素", wrap.Enabled, value =>
            {
                if (!value && wrapped) FreezeWrap(node);
                (style.Constraints ??= constraints).Wrap = wrap;
                wrap.Enabled = value;
            });
            if (wrap.Enabled)
            {
                Targets("包裹目标", wrap.TargetIds, candidates, values => wrap.TargetIds = values, allowCanvas: false);
                ThicknessFields("包裹内边距", wrap.Padding, 0, 100, LayoutPaint);
            }
        }

        var h = constraints.Horizontal;
        var v = constraints.Vertical;
        Section("水平定位", !node.IsLocked && !wrapped && !horizontalChain);
        Targets("水平参考对象", h.TargetIds, candidates, ids => Rebind(node, horizontalIds: ids));
        Select("水平贴靠方式", h.Mode, HorizontalModes, mode => Rebind(node, horizontalMode: mode));
        Select("水平距离单位", h.Unit, OffsetUnits, unit =>
        {
            var previous = h.Unit;
            h.Unit = unit;
            try { Rebind(node, horizontalIds: h.TargetIds); }
            catch { h.Unit = previous; throw; }
        });
        Number(h.Mode == WMHorizontalAnchorMode.Stretch ? "左边距离" : "水平距离", h.Offset, -500, 500, .1,
            value => (style.Constraints ??= constraints).Horizontal.Offset = value);
        if (h.Mode == WMHorizontalAnchorMode.Stretch)
            Number("右边距离", h.EndOffset, -500, 500, .1, value => h.EndOffset = value);

        Section("垂直定位", !node.IsLocked && !wrapped && !verticalChain);
        Targets("垂直参考对象", v.TargetIds, candidates, ids => Rebind(node, verticalIds: ids));
        Select("垂直贴靠方式", v.Mode, VerticalModes, mode => Rebind(node, verticalMode: mode));
        Select("垂直距离单位", v.Unit, OffsetUnits, unit =>
        {
            var previous = v.Unit;
            v.Unit = unit;
            try { Rebind(node, verticalIds: v.TargetIds); }
            catch { v.Unit = previous; throw; }
        });
        Number(v.Mode == WMVerticalAnchorMode.Stretch ? "顶部距离" : "垂直距离", v.Offset, -500, 500, .1,
            value => (style.Constraints ??= constraints).Vertical.Offset = value);
        if (v.Mode == WMVerticalAnchorMode.Stretch)
            Number("底部距离", v.EndOffset, -500, 500, .1, value => v.EndOffset = value);

        Section("联合居中与快捷对齐", !node.IsLocked && !wrapped);
        BuildQuickAlignment(node, horizontalChain, verticalChain);
        BuildChainCommands(canvas, node, horizontalChain, verticalChain);
        var chain = chains.FirstOrDefault(item => item.Axis == displayedChainAxis) ?? chains.FirstOrDefault();
        if (chain is not null)
        {
            if (horizontalChain && verticalChain)
                Options("编辑居中链", chain.Axis, [new(Direction.Horizontal, "横向"), new(Direction.Vertical, "纵向")],
                    axis => displayedChainAxis = axis, WMTemplateChangeKind.Selection);
            BuildChain(canvas, chain);
        }

        Section("层级与变换", !node.IsLocked);
        Number("层叠顺序", style.ZIndex, -10000, 10000, 1, value => style.ZIndex = (int)value,
            LayoutPaint | WMTemplateChangeKind.Order, "");
        var cards = candidates.OfType<WMContainer>().Select(item => ((string?)item.ID, LayerName(item)));
        Select("裁切参考卡片", constraints.ClipTargetId, cards.Prepend((null, "无")),
            value => (style.Constraints ??= constraints).ClipTargetId = value);
        var transform = style.Transform;
        Number("旋转角度", transform.Rotation, -180, 180, .1, value => transform.Rotation = value, LayoutPaint, "°");
        Toggle("保持宽高比例", keepTransformRatio, value => keepTransformRatio = value, WMTemplateChangeKind.Selection);
        InspectorNumericField? scaleY = null;
        var scaleX = Number("水平缩放", transform.ScaleX, .05, 20, .01, value =>
        {
            transform.ScaleX = value;
            if (!keepTransformRatio) return;
            transform.ScaleY = value;
            scaleY?.SetValue(value);
        }, LayoutPaint, "×");
        scaleY = Number("垂直缩放", transform.ScaleY, .05, 20, .01, value =>
        {
            transform.ScaleY = value;
            if (!keepTransformRatio) return;
            transform.ScaleX = value;
            scaleX.SetValue(value);
        }, LayoutPaint, "×");
        AddField(Command("重置变换", "arrow-counter-clockwise", () =>
            Write("重置变换", () => style.Transform = new WMTransform(), LayoutPaint, refresh: true)), "重置变换");
    }

    private void Length(string label, WMStyleLength length, Action<WMStyleLength> set, IWMControl node, bool horizontal, bool enabled)
    {
        Options(label, length.Unit, [new(WMStyleUnit.Auto, "自动"), new(WMStyleUnit.Percent, "百分比")],
            unit => set(unit == WMStyleUnit.Auto ? WMStyleLength.Auto() : WMStyleLength.Percent(MeasurePercent(node, horizontal))), enabled: enabled);
        if (!length.IsAuto)
            Number(label + "百分比", length.Value, 0, 500, .1, value => set(WMStyleLength.Percent(value)), enabled: enabled);
    }

    private double MeasurePercent(IWMControl node, bool horizontal)
    {
        var bounds = GetFrame()?.Layers.FirstOrDefault(layer => layer.NodeId == node.ID)?.Bounds;
        if (bounds is null) return 20;
        var parent = horizontal ? bounds.ParentWidth : bounds.ParentHeight;
        return parent > 0 ? (horizontal ? bounds.Width : bounds.Height) * 100 / parent : 20;
    }

    private void FreezeWrap(IWMControl node)
    {
        var (bounds, all) = Geometry(node);
        node.Style.Width = WMStyleLength.Percent(bounds.Width * 100 / Math.Max(1, bounds.ParentWidth));
        node.Style.Height = WMStyleLength.Percent(bounds.Height * 100 / Math.Max(1, bounds.ParentHeight));
        var wrap = node.Style.Constraints?.Wrap;
        if (wrap is not null) wrap.Enabled = false;
        MacCanvasTransform.BindV3Anchor(editor!.Draft, node, bounds, all, [], [],
            WMHorizontalAnchorMode.Left, WMVerticalAnchorMode.Top);
    }

    private void Targets(string label, List<string> selected, IReadOnlyList<IWMControl> candidates,
        Action<List<string>> set, bool allowCanvas = true)
    {
        var labels = candidates.ToDictionary(node => node.ID, LayerName);
        if (selected.Count > 0)
        {
            var picked = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
            foreach (var id in selected)
            {
                var name = labels.GetValueOrDefault(id) ?? (editor is { } owner
                    && WMControlTree.Find(owner.Draft, id) is { } node ? LayerName(node) : id);
                picked.Children.Add(Command("移除 " + name, "x", () =>
                    Write(label, () => set(selected.Where(value => value != id).ToList()), LayoutPaint, refresh: true)));
            }
            AddField(picked, label + "已选");
        }
        var choices = candidates.Where(item => !selected.Contains(item.ID))
            .Select(item => (item.ID, LayerName(item))).Prepend(("", selected.Count == 0 && allowCanvas ? "画布" : "添加参考对象"));
        if (allowCanvas && selected.Count > 0) choices = choices.Append(("0", "改为参考画布"));
        Select(label, "", choices, value =>
        {
            if (value == "0") set([]);
            else if (value.Length > 0) set([.. selected, value]);
        });
    }

    private (WMDesignBounds Bounds, WMDesignBounds[] All) Geometry(IWMControl node)
    {
        var all = GetFrame()?.Layers.Select(layer => layer.Bounds).ToArray() ?? [];
        var bounds = all.FirstOrDefault(item => item.ControlId == node.ID);
        return bounds is not null ? (bounds, all) : throw new InvalidOperationException("预览正在更新，请在画布显示组件后重试。");
    }

    private void Rebind(IWMControl node, List<string>? horizontalIds = null, List<string>? verticalIds = null,
        WMHorizontalAnchorMode? horizontalMode = null, WMVerticalAnchorMode? verticalMode = null)
    {
        var (bounds, all) = Geometry(node);
        if (!MacCanvasTransform.BindV3Anchor(editor!.Draft, node, bounds, all, horizontalIds, verticalIds, horizontalMode, verticalMode))
            throw new InvalidOperationException("无法使用所选参考对象定位。");
    }

    public static void AlignToCanvas(IWMControl node, WMHorizontalAnchorMode? horizontal = null, WMVerticalAnchorMode? vertical = null)
    {
        var anchors = node.Style.Constraints ??= new();
        if (horizontal is { } h)
        {
            anchors.Horizontal = new() { Mode = h };
            node.Style.Transform.OffsetXPercent = 0;
        }
        if (vertical is { } v)
        {
            anchors.Vertical = new() { Mode = v };
            node.Style.Transform.OffsetYPercent = 0;
        }
    }

    private void BuildQuickAlignment(IWMControl node, bool horizontalChain, bool verticalChain)
    {
        BuildAlignmentRow((h, v) => AlignToCanvas(node, h, v), horizontalChain, verticalChain);
        if (node is not WMContainer || horizontalChain || verticalChain) return;
        var presets = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        foreach (var (label, mode) in new[] { ("底部通栏", WMVerticalAnchorMode.Bottom),
                     ("顶部通栏", WMVerticalAnchorMode.Top), ("铺满画布", WMVerticalAnchorMode.Stretch) })
            presets.Children.Add(Command(label, null, () => Write(label, () =>
            {
                if (mode != WMVerticalAnchorMode.Stretch && node.Style.Height.IsAuto)
                    node.Style.Height = WMStyleLength.Percent(14);
                AlignToCanvas(node, WMHorizontalAnchorMode.Stretch, mode);
            }, LayoutPaint, refresh: true)));
        AddField(presets, "版式预设");
    }

    private void BuildAlignmentRow(Action<WMHorizontalAnchorMode?, WMVerticalAnchorMode?> align,
        bool horizontalChain = false, bool verticalChain = false)
    {
        var row = new Grid { ColumnDefinitions = new("*,*,*,*,*,*"), ColumnSpacing = 4 };
        var actions = new (string Label, string Icon, WMHorizontalAnchorMode? H, WMVerticalAnchorMode? V)[]
        {
            ("左对齐", "align-left", WMHorizontalAnchorMode.Left, null),
            ("水平居中", "align-center-horizontal", WMHorizontalAnchorMode.Center, null),
            ("右对齐", "align-right", WMHorizontalAnchorMode.Right, null),
            ("顶对齐", "align-top", null, WMVerticalAnchorMode.Top),
            ("垂直居中", "align-center-vertical", null, WMVerticalAnchorMode.Center),
            ("底对齐", "align-bottom", null, WMVerticalAnchorMode.Bottom)
        };
        foreach (var (label, icon, h, v) in actions)
        {
            var button = Command(label, icon, () => Write(label, () => align(h, v), LayoutPaint, refresh: true), showLabel: false);
            button.IsEnabled = h is not null ? !horizontalChain : !verticalChain;
            Grid.SetColumn(button, row.Children.Count);
            row.Children.Add(button);
        }
        AddField(row, "快捷对齐");
    }

    private void BuildChainCommands(WMCanvas canvas, IWMControl node, bool horizontalChain, bool verticalChain)
    {
        if (horizontalChain && verticalChain) return;
        bool CanJoin(Direction axis) => axis == Direction.Horizontal ? !horizontalChain : !verticalChain;
        var actions = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        foreach (var (axis, name) in new[] { (Direction.Horizontal, "新建横向居中链"), (Direction.Vertical, "新建纵向居中链") })
        {
            if (!CanJoin(axis)) continue;
            actions.Children.Add(Command(name, "link-simple", () => Write(name, () =>
            {
                var added = new WMConstraintChain { Axis = axis, Name = name[2..] };
                SetChainMembers(canvas, added, [node.ID], add: true);
                displayedChainAxis = axis;
            }, LayoutPaint, refresh: true)));
        }
        AddField(actions, "新建居中链");
        var existing = canvas.LayoutChains.Where(item => CanJoin(item.Axis) && !item.ReferenceTargetIds.Contains(node.ID));
        Select("加入居中链", "", existing.Select(item => (item.Id, item.Name)).Prepend(("", "选择居中链")), id =>
        {
            if (canvas.LayoutChains.FirstOrDefault(item => item.Id == id) is not { } joined) return;
            SetChainMembers(canvas, joined, [.. joined.MemberIds, node.ID]);
            displayedChainAxis = joined.Axis;
        });
    }

    private void BuildChain(WMCanvas canvas, WMConstraintChain chain)
    {
        AddField(new TextBlock { Text = chain.Name, FontWeight = FontWeight.SemiBold, FontSize = 11 }, "当前居中链");
        Options("整体对齐", chain.Alignment, [new(WMJustifyContent.Start, "开始"), new(WMJustifyContent.Center, "居中"),
            new(WMJustifyContent.End, "末尾")], value => chain.Alignment = value);
        Number("链内间距", chain.Gap, 0, 100, .1, value => chain.Gap = value);
        Number("整体偏移", chain.Offset, -500, 500, .1, value => chain.Offset = value);
        var validReferences = chain.MemberIds.Select(id => WMControlTree.GetValidAnchorTargets(canvas, id).ToHashSet()).ToArray();
        var chainReferences = canvas.Children.Where(item => !chain.MemberIds.Contains(item.ID)
            && validReferences.All(allowed => allowed.Contains(item))).ToArray();
        Targets("链参考对象", chain.ReferenceTargetIds, chainReferences, ids =>
        {
            var previous = chain.ReferenceTargetIds;
            chain.ReferenceTargetIds = ids;
            if (!WMLayoutConstraintSolver.HasDependencyCycle(canvas)) return;
            chain.ReferenceTargetIds = previous;
            throw new InvalidOperationException("该参考对象会形成循环依赖。");
        });
        for (var i = 0; i < chain.MemberIds.Count; i++)
        {
            var index = i;
            var id = chain.MemberIds[i];
            if (WMControlTree.Find(canvas, id) is not { } member) continue;
            var name = LayerName(member);
            var row = new Grid { ColumnDefinitions = new("*,Auto,Auto,Auto"), ColumnSpacing = 4 };
            row.Children.Add(new TextBlock { Text = name, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var earlier = Command("前移 " + name, "arrow-up", () => MoveChainMember(chain, index, -1), false);
            var later = Command("后移 " + name, "arrow-down", () => MoveChainMember(chain, index, 1), false);
            var leave = Command("移出 " + name, "x", () => Write("移出居中链", () =>
                SetChainMembers(canvas, chain, chain.MemberIds.Where(value => value != id).ToList()), LayoutPaint, refresh: true), false);
            earlier.IsEnabled = index > 0;
            later.IsEnabled = index + 1 < chain.MemberIds.Count;
            Grid.SetColumn(earlier, 1); Grid.SetColumn(later, 2); Grid.SetColumn(leave, 3);
            row.Children.Add(earlier); row.Children.Add(later); row.Children.Add(leave);
            AddField(row, name);
        }
        var candidates = canvas.Children.Where(item => !item.IsLocked && item.Style.Constraints?.Wrap?.Enabled != true
            && !canvas.LayoutChains.Any(other => other.Axis == chain.Axis && other.MemberIds.Contains(item.ID))
            && !chain.ReferenceTargetIds.Contains(item.ID));
        Select("添加链成员", "", candidates.Select(item => (item.ID, LayerName(item))).Prepend(("", "选择图层")), id =>
        {
            if (id.Length > 0) SetChainMembers(canvas, chain, [.. chain.MemberIds, id]);
        });
    }

    private void MoveChainMember(WMConstraintChain chain, int index, int delta)
    {
        Write("调整链内顺序", () =>
        {
            var members = chain.MemberIds.ToList();
            (members[index], members[index + delta]) = (members[index + delta], members[index]);
            chain.MemberIds = members;
        }, LayoutPaint, refresh: true);
    }

    private static void SetChainMembers(WMCanvas canvas, WMConstraintChain chain, List<string> members, bool add = false)
    {
        var previous = chain.MemberIds;
        chain.MemberIds = members;
        if (add) canvas.LayoutChains.Add(chain);
        // The chain is a single layout dependency. Validate after proposing membership.
        if (WMLayoutConstraintSolver.HasDependencyCycle(canvas))
        {
            chain.MemberIds = previous;
            if (add) canvas.LayoutChains.Remove(chain);
            throw new InvalidOperationException("该居中链会形成循环依赖。");
        }
        foreach (var item in canvas.Children)
        {
            if (members.Contains(item.ID)) (item.Style.Constraints ??= new()).ChainId = chain.Id;
            else if (item.Style.Constraints is { } anchors && anchors.ChainId == chain.Id)
                anchors.ChainId = canvas.LayoutChains.FirstOrDefault(other => other != chain && other.MemberIds.Contains(item.ID))?.Id;
        }
        if (members.Count == 0) canvas.LayoutChains.Remove(chain);
    }

    internal static string LayerName(IWMControl node) => string.IsNullOrWhiteSpace(node.Name) ? node switch
    {
        WMContainer => "卡片", WMText => "文字", WMLogo => "图标", WMLine => "分割线", _ => "图层"
    } : node.Name;

    internal static string DescribeAnchor(WMConstraints constraints) =>
        $"{HorizontalModes.FirstOrDefault(option => option.Item1 == constraints.Horizontal.Mode).Item2} {constraints.Horizontal.Offset:0.##}% · "
        + $"{VerticalModes.FirstOrDefault(option => option.Item1 == constraints.Vertical.Mode).Item2} {constraints.Vertical.Offset:0.##}%";
}
