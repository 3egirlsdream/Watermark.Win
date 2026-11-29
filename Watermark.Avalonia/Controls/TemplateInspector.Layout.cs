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
        if (WorkspaceQuickMode && !MobileStyle)
        {
            Section("快速适配");
            ColorField("背景颜色", canvas.BackgroundColor, value => canvas.BackgroundColor = value);
            if (canvas.HasPrimaryImage && WMPosterAssetSlots.FindPrimary(canvas) is { } primarySlot)
                BuildAssetFit(primarySlot, primary: true);
            if (canvas.HasPrimaryImage)
            {
                Section("画布边距（相对主图短边）");
                Thickness("", canvas.BorderThickness, 0, 50, WMTemplateChangeKind.Canvas);
            }
            var advToggleText = new global::Avalonia.Controls.TextBlock
            {
                Text = workspaceCanvasAdvancedOpen ? "收起 ▾" : "展开 ▸",
                FontSize = 11, FontWeight = global::Avalonia.Media.FontWeight.Medium,
                Foreground = StudioTheme.Accent
            };
            var advToggle = new global::Avalonia.Controls.Button
            {
                Content = advToggleText, Background = global::Avalonia.Media.Brushes.Transparent,
                BorderThickness = default, Padding = new global::Avalonia.Thickness(4, 1),
                MinWidth = 0, MinHeight = 0, Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand)
            };
            advToggle.Click += (_, _) => { workspaceCanvasAdvancedOpen = !workspaceCanvasAdvancedOpen; RefreshLater(); };
            Section("模板画布定义", advToggle);
            if (workspaceCanvasAdvancedOpen)
            {
                Options("尺寸策略", canvas.CanvasSizing.Mode,
                    new[] { (WMCanvasSizingMode.FollowPrimary, "跟随主图"), (WMCanvasSizingMode.Fixed, "固定画布") }, value =>
                    {
                        canvas.CanvasSizing.Mode = value;
                        if (value == WMCanvasSizingMode.FollowPrimary) WMPosterAssetSlots.EnsurePrimary(canvas);
                        WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
                    }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Resource);
                if (canvas.CanvasSizing.Mode == WMCanvasSizingMode.Fixed) AddDesktopCanvasSizing(canvas);
                else group.Children.Add(new global::Avalonia.Controls.TextBlock { Text = "最终尺寸由每张主图决定，并保留现有图片边距扩展。", TextWrapping = global::Avalonia.Media.TextWrapping.Wrap, FontSize = 11, Foreground = StudioTheme.InkMuted });
                Toggle("启用主图", canvas.HasPrimaryImage, value =>
                {
                    WMPosterAssetSlots.SetPrimaryEnabled(canvas, value || canvas.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary);
                    WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
                }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Resource, canvas.CanvasSizing.Mode != WMCanvasSizingMode.FollowPrimary);
                if (canvas.HasPrimaryImage)
                {
                    Resource("默认主图", canvas.Path, path => canvas.Path = path,
                        () => { canvas.Path = ""; if (WMPosterAssetSlots.FindPrimary(canvas) is { } slot) slot.DefaultAssetId = null; });
                }
            }
            else
            {
                var summaryText = canvas.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary
                    ? "跟随主图尺寸 · 点击展开可调整画布策略与默认主图"
                    : $"固定画布 {canvas.CanvasSizing.ReferenceWidth}×{canvas.CanvasSizing.ReferenceHeight} · 点击展开编辑";
                group.Children.Add(new global::Avalonia.Controls.TextBlock { Text = summaryText, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap, FontSize = 11, Foreground = StudioTheme.InkMuted });
            }
            if (canvas.HasPrimaryImage)
            {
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
        }
        else
        {
            Section("画布");
            Options("尺寸策略", canvas.CanvasSizing.Mode,
                new[] { (WMCanvasSizingMode.FollowPrimary, "跟随主图"), (WMCanvasSizingMode.Fixed, "固定画布") }, value =>
                {
                    canvas.CanvasSizing.Mode = value;
                    if (value == WMCanvasSizingMode.FollowPrimary) WMPosterAssetSlots.EnsurePrimary(canvas);
                    WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
                }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Resource);
            if (canvas.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary && !MobileStyle)
                group.Children.Add(new global::Avalonia.Controls.TextBlock { Text = "最终尺寸由每张主图决定，并保留现有图片边距扩展。", TextWrapping = global::Avalonia.Media.TextWrapping.Wrap, FontSize = 11, Foreground = StudioTheme.InkMuted });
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
            if (canvas.CanvasSizing.Mode == WMCanvasSizingMode.Fixed)
            {
                Section("尺寸");
                if (!MobileStyle)
                    AddDesktopCanvasSizing(canvas);
                else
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
            }
            else if (MobileStyle)
            {
                Section("尺寸");
                group.Children.Add(new global::Avalonia.Controls.TextBlock { Text = "最终尺寸由每张主图决定，并保留现有图片边距扩展。", TextWrapping = global::Avalonia.Media.TextWrapping.Wrap, FontSize = 11 });
            }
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
            }, enabled: !root || !MobileStyle, fixedSelection: root);
        if (style.Position == WMPosition.Absolute)
        {
            if (!MobileStyle) BuildQuickAlignment(node);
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
            var pad = style.Padding;
            var asymmetric = Math.Abs(pad.Top - pad.Right) > 0.0001 || Math.Abs(pad.Top - pad.Bottom) > 0.0001 || Math.Abs(pad.Top - pad.Left) > 0.0001;
            var showIndividual = asymmetric || individualPaddingIds.Contains(node.ID);
            if (!MobileStyle)
            {
                Toggle("分别设置四边内边距", showIndividual, enabled =>
                {
                    if (enabled) individualPaddingIds.Add(node.ID);
                    else
                    {
                        individualPaddingIds.Remove(node.ID);
                        var uniform = pad.Top;
                        style.Padding = new WMThickness(uniform);
                    }
                }, LayoutPaint, caption: "独立四边内边距");
            }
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
    }

    private readonly HashSet<string> individualPaddingIds = new(StringComparer.Ordinal);

    private void BuildQuickAlignment(IWMControl node)
    {
        var style = node.Style;
        var current = CurrentContext();
        LayoutHeading("快速对齐与锚定");

        var alignGrid = new global::Avalonia.Controls.Grid
        {
            ColumnDefinitions = new global::Avalonia.Controls.ColumnDefinitions("*,*,*,*,*,*"),
            ColumnSpacing = 4
        };
        var alignButtons = new (string Icon, string Tip, Action Apply)[]
        {
            ("align-left", "左对齐", () => { style.Left = WMStyleLength.Percent(0); style.Right = null; style.Transform.OffsetXPercent = 0; }),
            ("align-center-horizontal", "水平居中", () =>
            {
                var bounds = GetFrame()?.Layers.FirstOrDefault(l => l.NodeId == node.ID)?.Bounds;
                var widthPct = !style.Width.IsAuto ? style.Width.Value : bounds is { ParentWidth: > 0 } ? bounds.Width / bounds.ParentWidth * 100d : 0;
                style.Left = WMStyleLength.Percent(Math.Clamp((100d - widthPct) / 2d, -25, 125));
                style.Right = null;
                style.Transform.OffsetXPercent = 0;
            }),
            ("align-right", "右对齐", () => { style.Right = WMStyleLength.Percent(0); style.Left = null; style.Transform.OffsetXPercent = 0; }),
            ("align-top", "顶对齐", () => { style.Top = WMStyleLength.Percent(0); style.Bottom = null; style.Transform.OffsetYPercent = 0; }),
            ("align-center-vertical", "垂直居中", () =>
            {
                var bounds = GetFrame()?.Layers.FirstOrDefault(l => l.NodeId == node.ID)?.Bounds;
                var heightPct = !style.Height.IsAuto ? style.Height.Value : bounds is { ParentHeight: > 0 } ? bounds.Height / bounds.ParentHeight * 100d : 0;
                style.Top = WMStyleLength.Percent(Math.Clamp((100d - heightPct) / 2d, -25, 125));
                style.Bottom = null;
                style.Transform.OffsetYPercent = 0;
            }),
            ("align-bottom", "底对齐", () => { style.Bottom = WMStyleLength.Percent(0); style.Top = null; style.Transform.OffsetYPercent = 0; })
        };
        for (var i = 0; i < alignButtons.Length; i++)
        {
            var (icon, tip, apply) = alignButtons[i];
            var btn = new global::Avalonia.Controls.Button
            {
                Content = new PhosphorIcon(icon) { Width = 15, Height = 15 },
                Height = 28, MinHeight = 0, MinWidth = 0, Padding = default,
                HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Stretch,
                Background = StudioTheme.SubtleSurface, Foreground = StudioTheme.InkPrimary,
                BorderBrush = StudioTheme.Border, BorderThickness = new global::Avalonia.Thickness(1),
                CornerRadius = new global::Avalonia.CornerRadius(6),
                Classes = { "color-action" }
            };
            global::Avalonia.Controls.ToolTip.SetTip(btn, tip);
            global::Avalonia.Automation.AutomationProperties.SetName(btn, tip);
            btn.Click += (_, _) => { if (current()) Write(tip, apply, LayoutPaint, true); };
            global::Avalonia.Controls.Grid.SetColumn(btn, i);
            alignGrid.Children.Add(btn);
        }
        group.Children.Add(alignGrid);

        if (node is WMContainer)
        {
            var presets = new global::Avalonia.Controls.Grid
            {
                ColumnDefinitions = new global::Avalonia.Controls.ColumnDefinitions("*,*,*"),
                ColumnSpacing = 4
            };
            var presetDefs = new (string Label, Action Apply)[]
            {
                ("底部通栏", () => { style.Left = WMStyleLength.Percent(0); style.Right = null; style.Top = null; style.Bottom = WMStyleLength.Percent(0); style.Width = WMStyleLength.Percent(100); if (style.Height.IsAuto) style.Height = WMStyleLength.Percent(14); style.Transform.OffsetXPercent = 0; style.Transform.OffsetYPercent = 0; }),
                ("顶部通栏", () => { style.Left = WMStyleLength.Percent(0); style.Right = null; style.Bottom = null; style.Top = WMStyleLength.Percent(0); style.Width = WMStyleLength.Percent(100); if (style.Height.IsAuto) style.Height = WMStyleLength.Percent(12); style.Transform.OffsetXPercent = 0; style.Transform.OffsetYPercent = 0; }),
                ("铺满父级", () => { style.Left = WMStyleLength.Percent(0); style.Right = WMStyleLength.Percent(0); style.Top = WMStyleLength.Percent(0); style.Bottom = WMStyleLength.Percent(0); style.Width = WMStyleLength.Auto(); style.Height = WMStyleLength.Auto(); style.Transform.OffsetXPercent = 0; style.Transform.OffsetYPercent = 0; })
            };
            for (var i = 0; i < presetDefs.Length; i++)
            {
                var (label, apply) = presetDefs[i];
                var btn = new global::Avalonia.Controls.Button
                {
                    Content = new global::Avalonia.Controls.TextBlock { Text = label, FontSize = 11 },
                    Height = 26, MinHeight = 0, MinWidth = 0, Padding = new global::Avalonia.Thickness(4, 0),
                    HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Stretch,
                    Background = StudioTheme.CardSurface, Foreground = StudioTheme.InkSecondary,
                    BorderBrush = StudioTheme.Border, BorderThickness = new global::Avalonia.Thickness(1),
                    CornerRadius = new global::Avalonia.CornerRadius(5),
                    Classes = { "color-action" }
                };
                global::Avalonia.Automation.AutomationProperties.SetName(btn, label);
                btn.Click += (_, _) => { if (current()) Write(label, apply, LayoutPaint, true); };
                global::Avalonia.Controls.Grid.SetColumn(btn, i);
                presets.Children.Add(btn);
            }
            group.Children.Add(presets);
        }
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
            var actions = new global::Avalonia.Controls.StackPanel
            {
                Orientation = global::Avalonia.Layout.Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center
            };
            var hasOffset = Math.Abs(t.OffsetXPercent) >= 1e-6 || Math.Abs(t.OffsetYPercent) >= 1e-6;
            if (hasOffset)
            {
                var fold = InspectorResourceRow.Command(new NativeCssTextBlock { Text = "固化位移", FontSize = 11, LineHeight = 16.5,
                    FontWeight = global::Avalonia.Media.FontWeight.Bold, FontFamily = NativeCssSystemFonts.Resolve(DesktopColorTypography.Family, global::Avalonia.Media.FontWeight.Bold) }, "将位移固化到定位边距");
                fold.Click += (_, _) =>
                {
                    if (current() && fold.IsEffectivelyEnabled && fold.IsEffectivelyVisible)
                    {
                        var bounds = GetFrame()?.Layers.FirstOrDefault(layer => layer.NodeId == node.ID)?.Bounds;
                        Write("固化位移到定位边距", () => MacCanvasTransform.FoldOffsetIntoAnchor(node, bounds), LayoutPaint, true);
                    }
                };
                actions.Children.Add(fold);
            }
            var reset = InspectorResourceRow.Command(new NativeCssTextBlock { Text = "重置", FontSize = 11, LineHeight = 16.5,
                FontWeight = global::Avalonia.Media.FontWeight.Bold, FontFamily = NativeCssSystemFonts.Resolve(DesktopColorTypography.Family, global::Avalonia.Media.FontWeight.Bold) }, "重置变换");
            reset.Click += (_, _) =>
            {
                if (current() && reset.IsEffectivelyEnabled && reset.IsEffectivelyVisible)
                    Write("重置变换", () => node.Style.Transform = new WMTransform(), WMTemplateChangeKind.Geometry | WMTemplateChangeKind.Paint, true);
            };
            actions.Children.Add(reset);
            Section("变换", actions);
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
