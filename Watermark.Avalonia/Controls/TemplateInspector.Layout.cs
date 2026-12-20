using Watermark.Editor;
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
        var collage = canvas.PosterManifest.Kind == WMTemplateKind.Collage;
        if (!MobileStyle && collage)
        {
            BuildDesktopCollageCanvas();
            return;
        }
        Section("画布");
        if (MobileStyle && collage)
        {
            Text("画布比例", WMCollageTemplate.AspectLabel(canvas.CanvasSizing), value =>
            {
                var ratio = WMAspectRatio.Parse(value) ?? throw new ArgumentException("画布比例请使用正数，例如 3:2。");
                WMCollageTemplate.SetAspect(canvas.CanvasSizing, ratio);
                WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
                RefreshLater();
            }, WMTemplateChangeKind.Canvas);
        }
        else if (MobileStyle)
        {
            Options("尺寸策略", canvas.CanvasSizing.Mode,
                new[] { (WMCanvasSizingMode.FollowPrimary, "跟随主图"), (WMCanvasSizingMode.Fixed, "固定画布") }, value =>
                {
                    canvas.CanvasSizing.Mode = value;
                    if (value == WMCanvasSizingMode.FollowPrimary) WMPosterAssetSlots.EnsurePrimary(canvas);
                    WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
                }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Resource);
        }
        ColorField("背景颜色", canvas.BackgroundColor, value => canvas.BackgroundColor = value);
        if (collage) return;
        Toggle("启用主图", canvas.HasPrimaryImage, value =>
        {
            WMPosterAssetSlots.SetPrimaryEnabled(canvas, value || canvas.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary);
            WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
        }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Resource, canvas.CanvasSizing.Mode != WMCanvasSizingMode.FollowPrimary);
        if (canvas.HasPrimaryImage)
        {
            if (EditDefaultPrimary)
                Resource("默认主图", canvas.Path, path => canvas.Path = path,
                    () => { canvas.Path = ""; if (WMPosterAssetSlots.FindPrimary(canvas) is { } slot) slot.DefaultAssetId = null; });
            if (WMPosterAssetSlots.FindPrimary(canvas) is { } primary) BuildAssetFit(primary, primary: true);
            if (canvas.CanvasSizing.Mode == WMCanvasSizingMode.Fixed)
            {
                Section("主图视口");
                Toggle("启用自定义主图视口", canvas.PrimaryViewport is not null, value =>
                {
                    canvas.PrimaryViewport = value ? (canvas.PrimaryViewport ?? new WMPrimaryViewport()) : null;
                    RefreshLater();
                }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint);
                if (canvas.PrimaryViewport is { } vp)
                {
                    Number("视口左边距", vp.Left, -50, 150, .5, v => vp.Left = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint, unit: "%");
                    Number("视口顶边距", vp.Top, -50, 150, .5, v => vp.Top = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint, unit: "%");
                    Number("视口宽度", vp.Width, 1, 100, .5, v => vp.Width = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint, unit: "%");
                    Number("视口高度", vp.Height, 1, 100, .5, v => vp.Height = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint, unit: "%");
                    Number("视口圆角", vp.CornerRadius, 0, 50, .5, v => vp.CornerRadius = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint, unit: "% 短边");
                    Number("视口旋转", vp.Rotation, -180, 179.9, .5, v => vp.Rotation = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint, unit: "°");
                    Number("视口层叠", vp.ZIndex, -20, 20, 1, v => vp.ZIndex = (int)v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Order, unit: "");
                }
            }
        }

        BuildSheetPresentationSection(canvas);

        if (MobileStyle)
        {
            Section("尺寸");
            if (canvas.CanvasSizing.Mode == WMCanvasSizingMode.Fixed)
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
        }
        if (canvas.HasPrimaryImage)
        {
            if (MobileStyle)
            {
                Section("画布边距（相对主图短边）");
                Thickness("", canvas.BorderThickness, 0, 50, WMTemplateChangeKind.Canvas);
                Section("边框等宽");
                var current = CurrentContext();
                group.Children.Add(new CanvasBorderWidthField(canvas.BorderSameWidth, (label, change) =>
                {
                    if (current()) Write(label, () => change(canvas.BorderSameWidth), WMTemplateChangeKind.Canvas);
                }, MobileStyle));
            }
            Section("主图效果");
            var imageCards = Switches("图片操作");
            Toggle("显示图片", canvas.ImageProperties.Show, value => canvas.ImageProperties.Show = value, WMTemplateChangeKind.Canvas, cards: imageCards);
            BuildImageEffects(canvas.ImageProperties, WMTemplateChangeKind.Canvas, imageCards, "高斯模糊");
        }
        Section(MobileStyle ? "外框" : "外框外观");
        var frame = canvas.FrameProperties;
        var frameCards = Switches("外框操作");
        if (MobileStyle) Toggle("启用外框", frame.Enabled, value => frame.Enabled = value, WMTemplateChangeKind.Canvas, cards: frameCards);
        Toggle("背景透明", frame.BeforeBkTransparent, value => frame.BeforeBkTransparent = value, WMTemplateChangeKind.Canvas, cards: frameCards);
        Toggle("圆角", frame.EnableRadius, value => frame.EnableRadius = value, WMTemplateChangeKind.Canvas, cards: frameCards);
        Toggle("阴影", frame.EnableShadow, value => frame.EnableShadow = value, WMTemplateChangeKind.Canvas, cards: frameCards);
        Toggle("背景模糊", frame.EnableGaussianBlur, value => frame.EnableGaussianBlur = value, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Backdrop, cards: frameCards);
        if (MobileStyle && frame.Enabled) Text("外层画幅比例", frame.AspectRatio?.ToString(), value =>
        {
            var ratio = WMAspectRatio.Parse(value);
            if (!string.IsNullOrWhiteSpace(value) && ratio is null) throw new ArgumentException("外框比例请使用正数，例如 3:2。");
            frame.AspectRatio = ratio;
            WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
        }, WMTemplateChangeKind.Canvas);
        if (MobileStyle) Number("外框留白", frame.BorderPadding, 0, 50, 1, value => frame.BorderPadding = (int)value, WMTemplateChangeKind.Canvas, unit: "%");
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

    private void BuildMobileLayout(IWMControl node)
    {
        var style = node.Style;
        var collage = editor.Draft.PosterManifest.Kind == WMTemplateKind.Collage;
        if (node is not WMLine)
        {
            Section("尺寸");
            if (collage) PercentSize("宽度百分比", style.Width, v => style.Width = v, true);
            else Length("宽度", style.Width, value => style.Width = value);
            if (WMCollageTemplate.IsFrame(editor.Draft, node))
            {
                PercentSize("高度百分比", style.Height, v => style.Height = v, false);
                return;
            }
            Length("高度", style.Height, value => style.Height = value);
        }
        Section("位置");
        var root = editor.Draft.Children.Contains(node);
        if (!collage || !root) Options("定位方式", style.Position,
            new[] { (WMPosition.Static, "流式布局"), (WMPosition.Absolute, "自由定位") },
            value =>
            {
                style.Position = value;
                if (value == WMPosition.Static)
                {
                    // Static (flow) nodes do not participate in inset positioning or free transforms.
                    // Clear any lingering absolute insets/transforms (e.g. from layer-tree reparenting)
                    // so hidden out-of-range fields cannot block template validation/saving.
                    style.Top = null;
                    style.Right = null;
                    style.Bottom = null;
                    style.Left = null;
                    style.Transform = new WMTransform();
                }
            }, enabled: !root, fixedSelection: root);
        if (style.Position == WMPosition.Absolute)
        {
            Inset("上", style.Top, value => style.Top = value);
            Inset("右", style.Right, value => style.Right = value);
            Inset("下", style.Bottom, value => style.Bottom = value);
            Inset("左", style.Left, value => style.Left = value);
            Number("层叠顺序", style.ZIndex, -20, 20, 1, value => style.ZIndex = (int)value, LayoutPaint | WMTemplateChangeKind.Order);
        }
        else Options("伸缩方式", style.Flex, new[] { (WMFlex.None, "固定尺寸"), (WMFlex.Initial, "允许收缩"), (WMFlex.Fill, "填充剩余") }, value => style.Flex = value);
        Section("间距（相对画布短边）");
        if (Show(WMTemplateMobileInspectorSection.MarginTop, WMTemplateMobileInspectorSection.Spacing)) Number("上外边距", style.Margin.Top, -25, 25, .1, value => style.Margin.Top = value, unit: "%");
        if (Show(WMTemplateMobileInspectorSection.MarginRight, WMTemplateMobileInspectorSection.Spacing)) Number("右外边距", style.Margin.Right, -25, 25, .1, value => style.Margin.Right = value, unit: "%");
        if (Show(WMTemplateMobileInspectorSection.MarginBottom, WMTemplateMobileInspectorSection.Spacing)) Number("下外边距", style.Margin.Bottom, -25, 25, .1, value => style.Margin.Bottom = value, unit: "%");
        if (Show(WMTemplateMobileInspectorSection.MarginLeft, WMTemplateMobileInspectorSection.Spacing)) Number("左外边距", style.Margin.Left, -25, 25, .1, value => style.Margin.Left = value, unit: "%");
        if (node is WMContainer && Show(WMTemplateMobileInspectorSection.Padding, WMTemplateMobileInspectorSection.Spacing))
        {
            var pad = style.Padding;
            var showIndividual = Math.Abs(pad.Top - pad.Right) > 0.0001 || Math.Abs(pad.Top - pad.Bottom) > 0.0001
                || Math.Abs(pad.Top - pad.Left) > 0.0001;
            if (showIndividual)
            {
                Number("上内边距", pad.Top, 0, 25, .1, value => style.Padding.Top = value, unit: "%");
                Number("右内边距", pad.Right, 0, 25, .1, value => style.Padding.Right = value, unit: "%");
                Number("下内边距", pad.Bottom, 0, 25, .1, value => style.Padding.Bottom = value, unit: "%");
                Number("左内边距", pad.Left, 0, 25, .1, value => style.Padding.Left = value, unit: "%");
            }
            else
            {
                Number("统一内边距", pad.Top, 0, 25, .1, value => style.Padding = new WMThickness(value), unit: "%");
            }
        }
        if (Show(WMTemplateMobileInspectorSection.Overflow, WMTemplateMobileInspectorSection.Spacing))
        {
            Options("溢出内容", style.Overflow, new[] { (WMOverflow.Hidden, "裁切"), (WMOverflow.Visible, "显示") }, value => style.Overflow = value);
        }
        if (node is WMContainer)
        {
            Section("连续布局");
            Options("排列方向", style.FlexDirection, new[] { (Direction.Horizontal, "横向"), (Direction.Vertical, "纵向") }, value => style.FlexDirection = value);
            Toggle("反向排列", style.FlexReverse, value => style.FlexReverse = value);
            Options("主轴对齐", style.JustifyContent, new[] { (WMJustifyContent.Start, "开始"), (WMJustifyContent.Center, "居中"),
                (WMJustifyContent.End, "末尾") }, value => style.JustifyContent = value);
            Options("交叉轴对齐", style.AlignItems, new[] { (WMAlignItems.Start, "开始"), (WMAlignItems.Center, "居中"), (WMAlignItems.End, "末尾"), (WMAlignItems.Baseline, "文字基线") }, value => style.AlignItems = value);
            Number("统一间距", style.Gap, 0, 25, .1, value => style.Gap = value, unit: "%");
        }
        Section("图层层级");
        var currentParent = WMControlTree.FindParent(editor.Draft, node.ID);
        var parents = new List<(string Value, string Label)> { ("", "画布根级") };
        parents.AddRange(WMControlTree.Flatten(editor.Draft).OfType<WMContainer>()
            .Where(parent => WMControlTree.CanMove(editor.Draft, node.ID, parent.ID, out _))
            .Select(parent => (parent.ID, string.IsNullOrWhiteSpace(parent.Name) ? "容器" : parent.Name)));
        Options("所属容器", currentParent?.ID ?? "", parents, value =>
        {
            var parent = string.IsNullOrEmpty(value) ? null : WMControlTree.Find(editor.Draft, value) as WMContainer;
            var count = parent?.Controls.Count ?? editor.Draft.Children.Count;
            var frame = GetFrame();
            var result = frame is null ? WMControlTree.Move(editor.Draft, node.ID, parent?.ID, count)
                : WMControlTree.MovePreservingVisualBounds(editor.Draft, node.ID, parent?.ID, count,
                    frame.Layers.Select(layer => layer.Bounds).ToArray(), frame.CanvasWidth, frame.CanvasHeight);
            if (!result) throw new InvalidOperationException("无法移动到该容器。");
        }, WMTemplateChangeKind.All);

        void PercentSize(string label, WMStyleLength size, Action<WMStyleLength> set, bool horizontal)
        {
            var percent = size.IsAuto
                ? TemplateLayoutPanel.MeasurePercent(GetFrame()?.Layers.FirstOrDefault(layer => layer.NodeId == node.ID)?.Bounds, horizontal)
                : size.Value;
            Number(label, Math.Round(percent), 1, 100, 1, value => set(WMStyleLength.Percent(Math.Round(value))), unit: "%");
        }
    }

    private void Length(string name, WMStyleLength value, Action<WMStyleLength> set)
    {
        var current = CurrentContext();
        var choices = new InspectorOptionGroup<WMStyleUnit>(name, value.Unit,
            [new(WMStyleUnit.Auto, "自动"), new(WMStyleUnit.Percent, "百分比")],
            unit => { if (current()) Write(name, () => set(unit == WMStyleUnit.Auto ? WMStyleLength.Auto() : WMStyleLength.Percent(value.Value)), refresh: true); },
            inlineLabel: true);
        choices.VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center;
        var row = new global::Avalonia.Controls.Grid { ColumnDefinitions = new global::Avalonia.Controls.ColumnDefinitions("*,Auto"), ColumnSpacing = 8, MinHeight = 40 };
        row.Children.Add(choices);
        if (!value.IsAuto)
        {
            var number = Number(name, value.Value, 0, 100, .1, next => value.Value = next, unit: "%", showLabel: false, addToGroup: false).View;
            number.Width = 80;
            global::Avalonia.Controls.Grid.SetColumn(number, 1);
            row.Children.Add(number);
        }
        group.Children.Add(row);
    }

    private void Inset(string name, WMStyleLength? value, Action<WMStyleLength?> set)
    {
        Toggle(name + "锚定", value is not null, enabled => set(enabled ? WMStyleLength.Percent(0) : null), caption: null);
        if (value is not null) Number(name, value.Value, -25, 125, .1, next => set(WMStyleLength.Percent(next)), unit: "%");
    }

    private void BuildMobileTransform(IWMControl node)
    {
        var t = node.Style.Transform;
        Section("变换");
        void Constrain()
        {
            var bounds = GetFrame()?.Layers.FirstOrDefault(layer => layer.NodeId == node.ID)?.Bounds;
            if (bounds is null) return;
            MacCanvasTransform.Apply(node, MacCanvasBoundary.ConstrainTransform(bounds,
                new MacCanvasInteraction(node.ID, "inspector", t.OffsetXPercent, t.OffsetYPercent, t.ScaleX, t.ScaleY, t.Rotation)));
        }
        Number("水平坐标", t.OffsetXPercent, -100, 100, .1, value => { t.OffsetXPercent = value; Constrain(); }, WMTemplateChangeKind.Geometry, unit: "%");
        Number("垂直坐标", t.OffsetYPercent, -100, 100, .1, value => { t.OffsetYPercent = value; Constrain(); }, WMTemplateChangeKind.Geometry, unit: "%");
        Number("旋转", t.Rotation, -180, 179.9, .1, value => { t.Rotation = value; Constrain(); }, WMTemplateChangeKind.Geometry | WMTemplateChangeKind.Paint, unit: "°");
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
        Button("重置变换", "arrow-counter-clockwise", () =>
        {
            Write("重置变换", () => node.Style.Transform = new WMTransform(), WMTemplateChangeKind.Geometry | WMTemplateChangeKind.Paint, true);
            return Task.CompletedTask;
        });
    }

    private static readonly string[] CollageAspectPresets = ["1:1", "4:3", "3:2", "16:9", "3:4", "2:3", "9:16"];

    private void BuildDesktopCollageCanvas()
    {
        var canvas = editor.Draft;
        if (CollagePhotoPreview)
        {
            var frames = WMCollageTemplate.Frames(canvas);
            var filled = frames.Count(f => !string.IsNullOrEmpty(f.Path));
            var aspect = WMCollageTemplate.AspectLabel(canvas.CanvasSizing);
            Section("拼图预览");
            group.Children.Add(new global::Avalonia.Controls.TextBlock
            {
                Text = $"当前版式 {aspect} · 已填入 {filled}/{frames.Count} 张照片",
                FontSize = 12,
                FontWeight = global::Avalonia.Media.FontWeight.Medium,
                Foreground = StudioTheme.InkPrimary,
                TextWrapping = global::Avalonia.Media.TextWrapping.Wrap
            });
            group.Children.Add(new global::Avalonia.Controls.TextBlock
            {
                Text = "点击任意照片框可更换图片，拖动照片可调整取景位置，滚轮可缩放照片，完成后点击右上角或底部按钮导出。",
                FontSize = 11,
                Foreground = StudioTheme.InkSecondary,
                TextWrapping = global::Avalonia.Media.TextWrapping.Wrap
            });
            return;
        }
        Section("画布比例");
        BuildDesktopCollageAspectControls(canvas);
        Section("画布背景");
        ColorField("背景颜色", canvas.BackgroundColor, value => canvas.BackgroundColor = value);
        BuildSheetPresentationSection(canvas);
    }

    private void BuildSheetPresentationSection(WMCanvas canvas)
    {
        Section("画纸展示");
        Toggle("启用画纸偏转与底衬", canvas.SheetPresentation is not null, value =>
        {
            canvas.SheetPresentation = value ? (canvas.SheetPresentation ?? new WMSheetPresentation()) : null;
            RefreshLater();
        }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint);
        if (canvas.SheetPresentation is { } sp)
        {
            ColorField("衬底颜色", sp.BackdropColor, v => sp.BackdropColor = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint);
            Number("偏转角度", sp.Rotation, -180, 179.9, .5, v => sp.Rotation = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint, unit: "°");
            Number("画纸缩放", sp.Scale, 0.5, 1.0, 0.01, v => sp.Scale = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint);
            Number("画纸圆角", sp.CornerRadius, 0, 15, 0.1, v => sp.CornerRadius = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint, unit: "% 短边");
            Number("画纸阴影", sp.ShadowRange, 0, 80, 1, v => sp.ShadowRange = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint);
            ColorField("阴影颜色", sp.ShadowColor, v => sp.ShadowColor = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint);
            Text("画纸边缘颜色（留空默认淡黑）", sp.EdgeColor ?? "", v =>
            {
                if (!string.IsNullOrWhiteSpace(v) && !WMTemplateColor.TryParse(v, out _))
                    throw new ArgumentException("请输入有效的十六进制颜色。");
                sp.EdgeColor = string.IsNullOrWhiteSpace(v) ? null : v;
            }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint);
            Number("边缘线宽", sp.EdgeWidth, 0, 5, 0.02, v => sp.EdgeWidth = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint, unit: "% 短边");
            VisualCards("边缘样式", sp.EdgeStyle, new[] { (WMBorderStyle.Solid, "实线"), (WMBorderStyle.Dashed, "虚线"), (WMBorderStyle.Dotted, "点线"), (WMBorderStyle.DashDot, "点划线") }, InspectorVisualPreviews.BorderStyle, v => sp.EdgeStyle = v, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint);
            Text("顶部胶带颜色（留空无）", sp.TopTapeColor ?? "", v =>
            {
                if (!string.IsNullOrWhiteSpace(v) && !WMTemplateColor.TryParse(v, out _))
                    throw new ArgumentException("请输入有效的十六进制颜色。");
                sp.TopTapeColor = string.IsNullOrWhiteSpace(v) ? null : v;
            }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint);
            Text("底部胶带颜色（留空无）", sp.BottomTapeColor ?? "", v =>
            {
                if (!string.IsNullOrWhiteSpace(v) && !WMTemplateColor.TryParse(v, out _))
                    throw new ArgumentException("请输入有效的十六进制颜色。");
                sp.BottomTapeColor = string.IsNullOrWhiteSpace(v) ? null : v;
            }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Paint);
        }
    }

    private void BuildDesktopCollageCanvasQuickSection()
    {
        var canvas = editor.Draft;
        Section("画布设置");
        BuildDesktopCollageAspectControls(canvas);
        ColorField("画布背景", canvas.BackgroundColor, value => canvas.BackgroundColor = value, WMTemplateChangeKind.Canvas);
    }

    private void BuildDesktopCollageAspectControls(WMCanvas canvas)
    {
        var sizing = canvas.CanvasSizing;
        var currentAspect = WMCollageTemplate.AspectLabel(sizing);
        var pills = new global::Avalonia.Controls.WrapPanel { ItemSpacing = 5, LineSpacing = 5 };
        var owner = editor;
        bool IsDraftCurrent() => !disposed && ReferenceEquals(editor, owner) && ReferenceEquals(owner?.Draft, canvas);
        foreach (var preset in CollageAspectPresets)
        {
            var active = string.Equals(currentAspect, preset, StringComparison.Ordinal);
            var chip = new global::Avalonia.Controls.Button
            {
                Content = new global::Avalonia.Controls.TextBlock
                {
                    Text = preset,
                    FontSize = 11,
                    FontWeight = active ? global::Avalonia.Media.FontWeight.SemiBold : global::Avalonia.Media.FontWeight.Medium,
                    Foreground = active ? StudioTheme.Accent : StudioTheme.InkPrimary,
                    VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center
                },
                Height = 26,
                MinHeight = 0,
                MinWidth = 42,
                Padding = new global::Avalonia.Thickness(9, 0),
                Background = active ? StudioTheme.AccentSoft : StudioTheme.SubtleSurface,
                BorderBrush = active ? StudioTheme.AccentBorder : StudioTheme.Border,
                BorderThickness = new global::Avalonia.Thickness(1),
                CornerRadius = new global::Avalonia.CornerRadius(6),
                HorizontalContentAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
                VerticalContentAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
                Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
                Classes = { "color-action" }
            };
            global::Avalonia.Automation.AutomationProperties.SetName(chip, "比例预设 " + preset);
            chip.Click += (_, _) =>
            {
                if (!IsDraftCurrent() || WMAspectRatio.Parse(preset) is not { } parsed) return;
                Write("修改画布比例", () =>
                {
                    WMCollageTemplate.SetAspect(sizing, parsed);
                    WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
                }, WMTemplateChangeKind.Canvas, refresh: true, allowLocked: true);
            };
            pills.Children.Add(chip);
        }
        group.Children.Add(pills);

        var caption = DesktopColorTypography.Text("自定义比例", 10, 15, "#657284", 700);
        caption.Height = 15;
        var input = new global::Avalonia.Controls.TextBox
        {
            Text = currentAspect,
            Watermark = "例如 4:3 或 2.35:1",
            FontFamily = DesktopColorTypography.Family,
            FontSize = 12,
            LineHeight = 18,
            Height = 28,
            MinHeight = 0,
            MinWidth = 0,
            Padding = new global::Avalonia.Thickness(8, 0),
            BorderThickness = default,
            VerticalContentAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
            Classes = { "desktop-canvas-size-input" }
        };
        global::Avalonia.Automation.AutomationProperties.SetName(input, "画布比例");
        var surface = new global::Avalonia.Controls.Border
        {
            Child = input,
            Height = 30,
            CornerRadius = new global::Avalonia.CornerRadius(6),
            BorderThickness = new global::Avalonia.Thickness(1),
            Classes = { "desktop-canvas-size-field" }
        };
        var errorText = new global::Avalonia.Controls.TextBlock
        {
            IsVisible = false,
            FontSize = 10,
            Foreground = Brush("#BA3346"),
            TextWrapping = global::Avalonia.Media.TextWrapping.Wrap
        };
        inputErrors.Add(errorText);
        var previous = currentAspect;
        void CommitRatio()
        {
            if (!IsDraftCurrent()) return;
            var raw = input.Text?.Trim() ?? "";
            if (raw == previous)
            {
                errorText.IsVisible = false;
                return;
            }
            var parsed = WMAspectRatio.Parse(raw);
            if (parsed is null)
            {
                errorText.Text = "画布比例请使用正数，例如 4:3。";
                errorText.IsVisible = true;
                return;
            }
            errorText.IsVisible = false;
            Write("修改画布比例", () =>
            {
                WMCollageTemplate.SetAspect(sizing, parsed);
                WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
            }, WMTemplateChangeKind.Canvas, refresh: true, allowLocked: true);
            previous = WMCollageTemplate.AspectLabel(sizing);
            input.Text = previous;
        }
        inputCommits.Add(CommitRatio);
        input.LostFocus += (_, _) => CommitRatio();
        input.AddHandler(global::Avalonia.Input.InputElement.KeyDownEvent, (_, args) =>
        {
            if (!IsDraftCurrent()) return;
            if (args.Key == global::Avalonia.Input.Key.Enter) { CommitRatio(); args.Handled = true; }
            else if (args.Key == global::Avalonia.Input.Key.Escape) { input.Text = previous; errorText.IsVisible = false; args.Handled = true; }
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        group.Children.Add(new global::Avalonia.Controls.StackPanel
        {
            UseLayoutRounding = false,
            Spacing = 5,
            Children = { caption, surface, errorText }
        });
    }

    private void BuildDesktopCollageNodeLayout(IWMControl node)
    {
        var style = node.Style;
        var isFrame = WMCollageTemplate.IsFrame(editor.Draft, node);
        Section("尺寸与对齐");
        if (node is not WMLine)
        {
            PercentDimension("宽度", style.Width, value => style.Width = value, horizontal: true);
            if (isFrame || node is WMContainer)
                PercentDimension("高度", style.Height, value => style.Height = value, horizontal: false);
        }
        if (style.Position == WMPosition.Absolute)
        {
            var alignCaption = DesktopColorTypography.Text("快捷对齐", 10, 15, "#657284", 700);
            alignCaption.Height = 15;
            var row = new global::Avalonia.Controls.Grid { ColumnDefinitions = new("*,*,*,*,*,*"), ColumnSpacing = 4 };
            var actions = new (string Label, string Icon, global::Avalonia.Layout.HorizontalAlignment? H, global::Avalonia.Layout.VerticalAlignment? V)[]
            {
                ("左对齐", "align-left", global::Avalonia.Layout.HorizontalAlignment.Left, null),
                ("水平居中", "align-center-horizontal", global::Avalonia.Layout.HorizontalAlignment.Center, null),
                ("右对齐", "align-right", global::Avalonia.Layout.HorizontalAlignment.Right, null),
                ("顶对齐", "align-top", null, global::Avalonia.Layout.VerticalAlignment.Top),
                ("垂直居中", "align-center-vertical", null, global::Avalonia.Layout.VerticalAlignment.Center),
                ("底对齐", "align-bottom", null, global::Avalonia.Layout.VerticalAlignment.Bottom)
            };
            var current = CurrentContext();
            foreach (var (label, iconName, h, v) in actions)
            {
                var btn = new global::Avalonia.Controls.Button
                {
                    Content = new PhosphorIcon(iconName) { Width = 14, Height = 14 },
                    Height = 28,
                    MinHeight = 0,
                    MinWidth = 0,
                    Padding = default,
                    HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalContentAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
                    Background = StudioTheme.SubtleSurface,
                    Foreground = StudioTheme.InkPrimary,
                    BorderBrush = StudioTheme.Border,
                    BorderThickness = new global::Avalonia.Thickness(1),
                    CornerRadius = new global::Avalonia.CornerRadius(6),
                    Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
                    Classes = { "color-action" }
                };
                global::Avalonia.Automation.AutomationProperties.SetName(btn, label);
                global::Avalonia.Controls.ToolTip.SetTip(btn, label);
                btn.Click += (_, _) =>
                {
                    if (!current()) return;
                    var bounds = GetFrame()?.Layers.FirstOrDefault(layer => layer.NodeId == node.ID)?.Bounds;
                    Write(label, () => TemplateLayoutPanel.AlignToParent(node, h, v, bounds), LayoutPaint, refresh: true);
                };
                global::Avalonia.Controls.Grid.SetColumn(btn, row.Children.Count);
                row.Children.Add(btn);
            }
            group.Children.Add(new global::Avalonia.Controls.StackPanel { Spacing = 5, Children = { alignCaption, row } });
            if (!isFrame)
                Number("层叠顺序", style.ZIndex, -20, 20, 1, value => style.ZIndex = (int)value, LayoutPaint | WMTemplateChangeKind.Order, unit: "");
        }

        void PercentDimension(string label, WMStyleLength size, Action<WMStyleLength> set, bool horizontal)
        {
            var bounds = GetFrame()?.Layers.FirstOrDefault(layer => layer.NodeId == node.ID)?.Bounds;
            var percent = size.IsAuto ? TemplateLayoutPanel.MeasurePercent(bounds, horizontal) : size.Value;
            Number(label + "百分比", Math.Round(percent), 1, 100, 1,
                value => set(WMStyleLength.Percent(Math.Round(value))), unit: "%");
        }
    }
}
