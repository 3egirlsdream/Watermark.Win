using Watermark.Razor.Workspace;
using Watermark.Razor.Components.Mac.Editor;
using Watermark.Shared.Models;
using Direction = Watermark.Shared.Enums.Orientation;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateInspector
{
    private void BuildCanvas()
    {
        var canvas = editor.Draft;
        Section("画布");
        Options("尺寸策略", canvas.CanvasSizing.Mode,
            new[] { (WMCanvasSizingMode.FollowPrimary, "跟随主图"), (WMCanvasSizingMode.Fixed, "固定画布") }, value =>
            {
                canvas.CanvasSizing.Mode = value;
                if (value == WMCanvasSizingMode.FollowPrimary) WMPosterAssetSlots.EnsurePrimary(canvas);
                WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
            }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Resource);
        ColorField("背景颜色", canvas.BackgroundColor, value => canvas.BackgroundColor = value);
        Toggle("启用主图", canvas.HasPrimaryImage, value =>
        {
            WMPosterAssetSlots.SetPrimaryEnabled(canvas, value || canvas.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary);
            WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
        }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Resource, canvas.CanvasSizing.Mode != WMCanvasSizingMode.FollowPrimary);
        if (canvas.HasPrimaryImage)
        {
            Resource("默认主图", canvas.Path, path => canvas.Path = path,
                () => { canvas.Path = ""; if (WMPosterAssetSlots.FindPrimary(canvas) is { } slot) slot.DefaultAssetId = null; });
            if (WMPosterAssetSlots.FindPrimary(canvas) is { } primary) BuildAssetFit(primary, primary: true);
        }
        Section("尺寸");
        if (canvas.CanvasSizing.Mode == WMCanvasSizingMode.Fixed && !MobileStyle)
            AddDesktopCanvasSizing(canvas);
        else if (canvas.CanvasSizing.Mode == WMCanvasSizingMode.Fixed)
        {
            Number("宽度（像素）", canvas.CanvasSizing.ReferenceWidth, 1, 30000, 1, value => canvas.CanvasSizing.ReferenceWidth = (int)value, WMTemplateChangeKind.Canvas);
            Number("高度（像素）", canvas.CanvasSizing.ReferenceHeight, 1, 30000, 1, value => canvas.CanvasSizing.ReferenceHeight = (int)value, WMTemplateChangeKind.Canvas);
            Text("画布比例", $"{canvas.CanvasSizing.ReferenceWidth}:{canvas.CanvasSizing.ReferenceHeight}", value =>
            {
                var ratio = WMAspectRatio.Parse(value) ?? throw new ArgumentException("画布比例请使用正数，例如 3:2。");
                canvas.CanvasSizing.SetRatio(ratio.Width, ratio.Height);
                WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
                RefreshLater();
            }, WMTemplateChangeKind.Canvas);
        }
        else group.Children.Add(new global::Avalonia.Controls.TextBlock { Text = "最终尺寸由每张主图决定，并保留现有图片边距扩展。", TextWrapping = global::Avalonia.Media.TextWrapping.Wrap, FontSize = 11 });
        if (canvas.HasPrimaryImage)
        {
            Section("画布边距（相对主图短边）");
            Thickness("", canvas.BorderThickness, 0, 50, WMTemplateChangeKind.Canvas);
            Section("边框等宽");
            var current = CurrentContext();
            group.Children.Add(new CanvasBorderWidthField(canvas.BorderSameWidth, (label, change) =>
            {
                if (current()) Write(label, () => change(canvas.BorderSameWidth), WMTemplateChangeKind.Canvas);
            }, MobileStyle));
            Section("主图效果");
            var imageCards = Switches("图片操作");
            Toggle("显示图片", canvas.ImageProperties.Show, value => canvas.ImageProperties.Show = value, WMTemplateChangeKind.Canvas, cards: imageCards);
            BuildImageEffects(canvas.ImageProperties, WMTemplateChangeKind.Canvas, imageCards, "高斯模糊");
        }
        Section("外框");
        var frame = canvas.FrameProperties;
        var frameCards = Switches("外框操作");
        Toggle("启用外框", frame.Enabled, value => frame.Enabled = value, WMTemplateChangeKind.Canvas, cards: frameCards);
        Toggle("背景透明", frame.BeforeBkTransparent, value => frame.BeforeBkTransparent = value, WMTemplateChangeKind.Canvas, cards: frameCards);
        Toggle("圆角", frame.EnableRadius, value => frame.EnableRadius = value, WMTemplateChangeKind.Canvas, cards: frameCards);
        Toggle("阴影", frame.EnableShadow, value => frame.EnableShadow = value, WMTemplateChangeKind.Canvas, cards: frameCards);
        Toggle("背景模糊", frame.EnableGaussianBlur, value => frame.EnableGaussianBlur = value, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Backdrop, cards: frameCards);
        if (frame.Enabled) Text("外层画幅比例", frame.AspectRatio?.ToString(), value =>
        {
            var ratio = WMAspectRatio.Parse(value);
            if (!string.IsNullOrWhiteSpace(value) && ratio is null) throw new ArgumentException("外框比例请使用正数，例如 3:2。");
            frame.AspectRatio = ratio;
            WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
        }, WMTemplateChangeKind.Canvas);
        Number("外框留白", frame.BorderPadding, 0, 50, 1, value => frame.BorderPadding = (int)value, WMTemplateChangeKind.Canvas, unit: "%");
        if (frame.EnableRadius) Number("圆角半径", frame.CornerRadius, 0, 200, 1, value => frame.CornerRadius = (int)value, WMTemplateChangeKind.Canvas, unit: "像素");
        else OperationHint("在“外框”中开启圆角后可调整半径。");
        if (frame.EnableShadow)
        {
            Number("阴影范围", frame.ShadowRange, 0, 100, 1, value => frame.ShadowRange = (int)value, WMTemplateChangeKind.Canvas, unit: "像素");
            ColorField("阴影颜色", frame.ShadowColor, value => frame.ShadowColor = value);
        }
        else OperationHint("在“外框”中开启阴影后可调整样式。");
        if (frame.EnableGaussianBlur) Number("模糊强度", frame.GaussianDeep, 0, 60, 1, value => frame.GaussianDeep = (int)value, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Backdrop, unit: "像素");
        else OperationHint("在“外框”中开启背景模糊后可调整强度。");
    }

    private void BuildStyle(IWMControl node)
    {
        var style = node.Style;
        if (!MobileStyle) Section("尺寸");
        if (node is not WMLine)
        {
            if (MobileStyle) Section("尺寸");
            var sizeGroup = group;
            if (!MobileStyle)
            {
                group = new global::Avalonia.Controls.StackPanel { Spacing = 7 };
                sizeGroup.Children.Add(group);
            }
            Length("宽度", style.Width, value => style.Width = value);
            Length("高度", style.Height, value => style.Height = value);
            group = sizeGroup;
        }
        LayoutHeading("位置");
        var root = editor.Draft.Children.Contains(node);
        Options("定位方式", style.Position,
            new[] { (WMPosition.Static, "流式布局"), (WMPosition.Absolute, "自由定位") },
            value => style.Position = value, enabled: !root || !MobileStyle, fixedSelection: root);
        if (style.Position == WMPosition.Absolute)
        {
            if (!MobileStyle) LayoutHeading("定位边距（相对父内容区）");
            Inset("上", style.Top, value => style.Top = value);
            Inset("右", style.Right, value => style.Right = value);
            Inset("下", style.Bottom, value => style.Bottom = value);
            Inset("左", style.Left, value => style.Left = value);
            Number("层叠顺序", style.ZIndex, -20, 20, 1, value => style.ZIndex = (int)value, LayoutPaint | WMTemplateChangeKind.Order);
        }
        else Options("伸缩方式", style.Flex, new[] { (WMFlex.None, "固定尺寸"), (WMFlex.Initial, "允许收缩"), (WMFlex.Fill, "填充剩余") }, value => style.Flex = value);
        LayoutHeading("间距（相对画布短边）");
        if (Show(WMTemplateMobileInspectorSection.MarginTop, WMTemplateMobileInspectorSection.Spacing)) Number("上外边距", style.Margin.Top, -25, 25, .1, value => style.Margin.Top = value, unit: "%");
        if (Show(WMTemplateMobileInspectorSection.MarginRight, WMTemplateMobileInspectorSection.Spacing)) Number("右外边距", style.Margin.Right, -25, 25, .1, value => style.Margin.Right = value, unit: "%");
        if (Show(WMTemplateMobileInspectorSection.MarginBottom, WMTemplateMobileInspectorSection.Spacing)) Number("下外边距", style.Margin.Bottom, -25, 25, .1, value => style.Margin.Bottom = value, unit: "%");
        if (Show(WMTemplateMobileInspectorSection.MarginLeft, WMTemplateMobileInspectorSection.Spacing)) Number("左外边距", style.Margin.Left, -25, 25, .1, value => style.Margin.Left = value, unit: "%");
        if (node is WMContainer && Show(WMTemplateMobileInspectorSection.Padding, WMTemplateMobileInspectorSection.Spacing))
        {
            if (!MobileStyle) LayoutHeading("内边距（相对画布短边）");
            Number("统一内边距", style.Padding.Top, 0, 25, .1, value => style.Padding = new WMThickness(value), unit: "%");
        }
        if (Show(WMTemplateMobileInspectorSection.Overflow, WMTemplateMobileInspectorSection.Spacing))
        {
            if (!MobileStyle) LayoutHeading("溢出内容");
            Options("溢出内容", style.Overflow, new[] { (WMOverflow.Hidden, "裁切"), (WMOverflow.Visible, "显示") }, value => style.Overflow = value);
        }
        if (node is WMContainer)
        {
            LayoutHeading("连续布局");
            Options("排列方向", style.FlexDirection, new[] { (Direction.Horizontal, "横向"), (Direction.Vertical, "纵向") }, value => style.FlexDirection = value);
            Toggle("反向排列", style.FlexReverse, value => style.FlexReverse = value);
            Options("主轴对齐", style.JustifyContent, new[] { (WMJustifyContent.Start, "开始"), (WMJustifyContent.Center, "居中"),
                (WMJustifyContent.End, "末尾") }, value => style.JustifyContent = value);
            Options("交叉轴对齐", style.AlignItems, new[] { (WMAlignItems.Start, "开始"), (WMAlignItems.Center, "居中"), (WMAlignItems.End, "末尾"), (WMAlignItems.Baseline, "文字基线") }, value => style.AlignItems = value);
            Number("统一间距", style.Gap, 0, 25, .1, value => style.Gap = value, unit: "%");
        }
        // Desktop reparenting uses the original layer-tree drag interaction.
        if (!MobileStyle) return;
        Section("图层层级");
        var currentParent = WMControlTree.FindParent(editor.Draft, node.ID);
        var parents = new List<(string Value, string Label)> { ("", "画布") };
        parents.AddRange(WMControlTree.Flatten(editor.Draft).OfType<WMContainer>()
            .Where(parent => WMControlTree.CanMove(editor.Draft, node.ID, parent.ID, out _))
            .Select(parent => (parent.ID, string.IsNullOrWhiteSpace(parent.Name) ? "容器" : parent.Name)));
        Options("父容器", currentParent?.ID ?? "", parents, value =>
        {
            var parent = string.IsNullOrEmpty(value) ? null : WMControlTree.Find(editor.Draft, value) as WMContainer;
            var count = parent?.Controls.Count ?? editor.Draft.Children.Count;
            var frame = GetFrame();
            var result = frame is null ? WMControlTree.Move(editor.Draft, node.ID, parent?.ID, count)
                : WMControlTree.MovePreservingVisualBounds(editor.Draft, node.ID, parent?.ID, count,
                    frame.Layers.Select(layer => layer.Bounds).ToArray(), frame.CanvasWidth, frame.CanvasHeight);
            if (!result) throw new InvalidOperationException("无法移动到该容器。");
        }, WMTemplateChangeKind.All);
    }

    private void Length(string name, WMStyleLength value, Action<WMStyleLength> set)
    {
        var current = CurrentContext();
        var choices = new InspectorOptionGroup<WMStyleUnit>(name, value.Unit, [new(WMStyleUnit.Auto, "自动"), new(WMStyleUnit.Percent, "百分比")],
            unit => { if (current()) Write(name, () => set(unit == WMStyleUnit.Auto ? WMStyleLength.Auto() : WMStyleLength.Percent(value.Value)), refresh: true); }, inlineLabel: MobileStyle, desktopTypography: !MobileStyle);
        if (MobileStyle)
        {
            choices.VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center;
            var row = new global::Avalonia.Controls.Grid { ColumnDefinitions = new global::Avalonia.Controls.ColumnDefinitions("*,Auto"), ColumnSpacing = 8, MinHeight = 40 };
            row.Children.Add(choices);
            if (!value.IsAuto)
            {
                var number = Number(name, value.Value, 0, 100, .1, next => value.Value = next, unit: "%", showLabel: false, addToGroup: false).View;
                number.Width = 80; global::Avalonia.Controls.Grid.SetColumn(number, 1); row.Children.Add(number);
            }
            group.Children.Add(row);
        }
        else
        {
            var row = new global::Avalonia.Controls.StackPanel { Spacing = 7 }; row.Children.Add(choices);
            if (!value.IsAuto) row.Children.Add(Number(name, value.Value, 0, 100, .1, next => value.Value = next, unit: "%", showLabel: false, addToGroup: false).View);
            group.Children.Add(row);
        }
    }

    private void Inset(string name, WMStyleLength? value, Action<WMStyleLength?> set)
    {
        Toggle(name + "锚定", value is not null, enabled => set(enabled ? WMStyleLength.Percent(0) : null), caption: MobileStyle ? null : name);
        if (value is not null) Number(name, value.Value, -25, 125, .1, next => set(WMStyleLength.Percent(next)), unit: "%");
    }

    private void BuildTransform(IWMControl node)
    {
        var t = node.Style.Transform;
        if (MobileStyle) Section("变换");
        else
        {
            var current = CurrentContext();
            var reset = InspectorResourceRow.Command(new NativeCssTextBlock { Text = "重置", FontSize = 11, LineHeight = 16.5,
                FontWeight = global::Avalonia.Media.FontWeight.Bold, FontFamily = NativeCssSystemFonts.Resolve(DesktopColorTypography.Family, global::Avalonia.Media.FontWeight.Bold) }, "重置变换");
            reset.Click += (_, _) =>
            {
                if (current() && reset.IsEffectivelyEnabled && reset.IsEffectivelyVisible)
                    Write("重置变换", () => node.Style.Transform = new WMTransform(), WMTemplateChangeKind.Geometry | WMTemplateChangeKind.Paint, true);
            };
            Section("变换", reset);
        }
        void Constrain()
        {
            var bounds = GetFrame()?.Layers.FirstOrDefault(layer => layer.NodeId == node.ID)?.Bounds;
            if (bounds is null) return;
            MacCanvasTransform.Apply(node, MacCanvasBoundary.ConstrainTransform(bounds,
                new MacCanvasInteraction(node.ID, "inspector", t.OffsetXPercent, t.OffsetYPercent, t.ScaleX, t.ScaleY, t.Rotation)));
        }
        Number("水平坐标", t.OffsetXPercent, -100, 100, .1, value => { t.OffsetXPercent = value; Constrain(); }, WMTemplateChangeKind.Geometry, unit: "%");
        Number("垂直坐标", t.OffsetYPercent, -100, 100, .1, value => { t.OffsetYPercent = value; Constrain(); }, WMTemplateChangeKind.Geometry, unit: "%");
        if (MobileStyle) Number("旋转", t.Rotation, -180, 179.9, .1, value => { t.Rotation = value; Constrain(); }, WMTemplateChangeKind.Geometry | WMTemplateChangeKind.Paint, unit: "°");
        else LayoutHeading("整体缩放（高级）");
        Toggle("保持宽高比例", keepTransformRatio, value => keepTransformRatio = value, WMTemplateChangeKind.Selection);
        INativeNumericPresentation? scaleY = null;
        var scaleX = Number("水平缩放", t.ScaleX, .1, 4, .01, value =>
        {
            t.ScaleX = value;
            if (keepTransformRatio) t.ScaleY = value;
            Constrain();
            scaleY?.SetValue(t.ScaleY);
        }, WMTemplateChangeKind.Geometry | WMTemplateChangeKind.Paint, unit: "×");
        scaleY = Number("垂直缩放", t.ScaleY, .1, 4, .01, value =>
        {
            t.ScaleY = value;
            if (keepTransformRatio) t.ScaleX = value;
            Constrain();
            scaleX.SetValue(t.ScaleX);
        }, WMTemplateChangeKind.Geometry | WMTemplateChangeKind.Paint, unit: "×");
        if (!MobileStyle) Number("旋转", t.Rotation, -180, 179.9, .1, value => { t.Rotation = value; Constrain(); }, WMTemplateChangeKind.Geometry | WMTemplateChangeKind.Paint, unit: "°");
        if (MobileStyle) Button("重置变换", "arrow-counter-clockwise", () =>
        {
            Write("重置变换", () => node.Style.Transform = new WMTransform(), WMTemplateChangeKind.Geometry | WMTemplateChangeKind.Paint, true);
            return Task.CompletedTask;
        });
    }
}
