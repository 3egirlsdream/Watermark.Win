using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Direction = Watermark.Shared.Enums.Orientation;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateInspector
{
    private void BuildContainer(WMContainer container)
    {
        if (WMCollageTemplate.IsFrame(editor.Draft, container))
        {
            Section("照片框");
            if (!MobileStyle && PickCollagePhotoRequested is not null)
                BuildCollageFramePhotoCard(container);
            else if (!CanvasImageActions)
                Resource("照片", container.Path, value => WMCollageTemplate.Assign(editor.Draft, container, value),
                    () => WMCollageTemplate.Assign(editor.Draft, container, null));
            var slot = WMPosterAssetSlots.Find(editor.Draft, container)!;
            Options("图片适配", slot.Fit, new[] { (WMPosterAssetFit.Cover, "裁切填满"), (WMPosterAssetFit.Contain, "全部显示") },
                value => slot.Fit = value, WMTemplateChangeKind.Paint | WMTemplateChangeKind.Resource);
            if (!MobileStyle && CollagePhotoPreview)
            {
                if (!string.IsNullOrEmpty(container.Path) && (slot.Crop.Settings is not null || slot.ContainedPhotoView is not null))
                {
                    Button("重置取景位置", "arrow-counter-clockwise", () =>
                    {
                        Write("重置取景", () =>
                        {
                            slot.Crop.Settings = null;
                            slot.ContainedPhotoView = null;
                        }, WMTemplateChangeKind.Paint, refresh: true);
                        return Task.CompletedTask;
                    });
                }
                return;
            }
            if (!MobileStyle)
            {
                Section("外观样式");
                ColorField("底色", container.BackgroundColor, value => container.BackgroundColor = value);
                var props = container.ContainerProperties;
                var cards = Switches("照片框样式");
                Toggle("圆角", props.EnableRadius, value => props.EnableRadius = value, cards: cards);
                Toggle("阴影", props.EnableShadow, value => props.EnableShadow = value, cards: cards);
                if (props.EnableRadius)
                    Number("圆角半径", props.CornerRadius, 0, 200, 1, value => props.CornerRadius = (int)value, unit: "像素");
                if (props.EnableShadow)
                {
                    Number("阴影范围", props.ShadowRange, 0, 100, 1, value => props.ShadowRange = (int)value, unit: "像素");
                    ColorField("阴影颜色", props.ShadowColor, value => props.ShadowColor = value);
                }
            }
            if (Show(WMTemplateMobileInspectorSection.Container, WMTemplateMobileInspectorSection.ContainerBorder))
                BuildContainerBorderSection(container);
            if (Show(WMTemplateMobileInspectorSection.Container, WMTemplateMobileInspectorSection.LayerBlend))
                BuildLayerBlendAndGroup(container);
            BuildToneOverride(slot);
            return;
        }
        if (Show(WMTemplateMobileInspectorSection.Container))
        {
            Section("容器");
            if (editor.Draft.PosterManifest.Kind == WMTemplateKind.Collage && editor.Draft.Children.Contains(container))
            {
                Options("拼图角色", container.LayerRole,
                    new[] { (WMLayerRole.Normal, "前景装饰"), (WMLayerRole.CollageBackground, "底层底图") },
                    value => container.LayerRole = value, LayoutPaint | WMTemplateChangeKind.Order);
            }
            if (!MobileStyle)
            {
                if (!CanvasImageActions) Resource("背景图片", container.Path, value => { container.Path = value; container.ContainerProperties.Show = true; }, () => container.Path = "");
                BuildAssetSlot(container);
                ColorField("背景颜色", container.BackgroundColor, value => container.BackgroundColor = value);
            }
            else
            {
                Text("背景颜色（留空为透明）", container.BackgroundColor, value =>
                {
                    if (!string.IsNullOrEmpty(value) && !WMTemplateColor.TryParse(value, out _))
                        throw new ArgumentException("请输入有效的十六进制颜色。");
                    container.BackgroundColor = string.IsNullOrWhiteSpace(value) ? null : value;
                });
                if (!MobileStyle || sectionFilter is null) Resource("背景图片", container.Path, value => { container.Path = value; container.ContainerProperties.Show = true; }, () => container.Path = "");
                BuildAssetSlot(container);
            }
        }
        if (Show(WMTemplateMobileInspectorSection.Container, WMTemplateMobileInspectorSection.ContainerImage, WMTemplateMobileInspectorSection.ContainerCorner, WMTemplateMobileInspectorSection.ContainerShadow, WMTemplateMobileInspectorSection.ContainerBlur))
            BuildContainerEffects(container);
        if (Show(WMTemplateMobileInspectorSection.Container, WMTemplateMobileInspectorSection.ContainerBorder))
            BuildContainerBorderSection(container);
        if (Show(WMTemplateMobileInspectorSection.Container, WMTemplateMobileInspectorSection.ContainerGradient))
            BuildContainerGradientSection(container);
        if (Show(WMTemplateMobileInspectorSection.Container, WMTemplateMobileInspectorSection.GeneratedGraphic))
            BuildGeneratedGraphicEditor(container, container.GeneratedGraphic, value => container.GeneratedGraphic = value);
        if (Show(WMTemplateMobileInspectorSection.Container, WMTemplateMobileInspectorSection.LayerBlend))
            BuildLayerBlendAndGroup(container);
    }

    private void BuildCollageFramePhotoCard(WMContainer container)
    {
        var filled = !string.IsNullOrEmpty(container.Path);
        var current = CurrentContext();
        var statusIcon = new PhosphorIcon(filled ? "image-square" : "frame-corners")
        {
            Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center
        };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(statusIcon, filled ? StudioTheme.Accent : StudioTheme.InkSubtle);
        var title = new TextBlock
        {
            Text = filled ? System.IO.Path.GetFileName(container.Path) : "未选择照片",
            FontSize = 12,
            FontWeight = filled ? FontWeight.Medium : FontWeight.Normal,
            Foreground = filled ? StudioTheme.InkPrimary : StudioTheme.InkSecondary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var subtitle = new TextBlock
        {
            Text = filled ? "拖动照片调整取景 · 滚轮缩放" : "双击画布框位或点击右侧选图",
            FontSize = 10,
            Foreground = StudioTheme.InkSubtle,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { title, subtitle } };
        var pickBtn = new Button
        {
            Content = new TextBlock
            {
                Text = filled ? "更换" : "选图",
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = StudioTheme.Accent,
                VerticalAlignment = VerticalAlignment.Center
            },
            Height = 26,
            MinHeight = 0,
            MinWidth = 44,
            Padding = new Thickness(9, 0),
            Background = StudioTheme.AccentSoft,
            BorderBrush = StudioTheme.AccentBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "color-action" }
        };
        AutomationProperties.SetName(pickBtn, filled ? "更换槽位照片" : "选择槽位照片");
        pickBtn.Click += async (_, _) =>
        {
            if (!current() || PickCollagePhotoRequested is not { } pick) return;
            try { await pick(container.ID); }
            catch (Exception ex) { if (current()) ReportError(ex.Message); }
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
        row.Children.Add(statusIcon);
        Grid.SetColumn(info, 1); row.Children.Add(info);
        Grid.SetColumn(pickBtn, 2); row.Children.Add(pickBtn);
        var card = new Border
        {
            Background = StudioTheme.SubtleSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8),
            Child = row
        };
        group.Children.Add(card);
    }

    private void BuildContainerEffects(WMContainer container)
    {
        Section("容器效果");
        InspectorSwitchGrid? cards = null;
        if ((!CanvasImageActions || !string.IsNullOrEmpty(container.Path)) && Show(WMTemplateMobileInspectorSection.ContainerImage))
        {
            cards = Switches("容器图片操作");
            Toggle("显示图片", container.ContainerProperties.Show, value => container.ContainerProperties.Show = value, cards: cards);
            Toggle("裁切图片", container.EnableCrop, value => container.EnableCrop = value, cards: cards);
        }
        BuildImageEffects(container.ContainerProperties, cards: cards, containerSections: true, blurOwner: container);
    }

    private void BuildImageEffects(WMImage image, WMTemplateChangeKind kind = LayoutPaint, InspectorSwitchGrid? cards = null, string blurLabel = "背景模糊", bool containerSections = false, WMContainer? blurOwner = null)
    {
        if (!containerSections || Show(WMTemplateMobileInspectorSection.ContainerImage))
        {
            Toggle("圆角", image.EnableRadius, value => image.EnableRadius = value, kind, cards: cards);
            Toggle("阴影", image.EnableShadow, value => image.EnableShadow = value, kind, cards: cards);
            Toggle(blurLabel, image.EnableGaussianBlur, value => image.EnableGaussianBlur = value, kind | WMTemplateChangeKind.Backdrop, cards: cards);
        }
        if (!containerSections || Show(WMTemplateMobileInspectorSection.ContainerImage, WMTemplateMobileInspectorSection.ContainerCorner))
        {
            if (image.EnableRadius) Number("圆角半径", image.CornerRadius, 0, 200, 1, value => image.CornerRadius = (int)value, kind, unit: "像素");
            else OperationHint("在“图片”中开启圆角后可调整半径。");
        }
        if (!containerSections || Show(WMTemplateMobileInspectorSection.ContainerImage, WMTemplateMobileInspectorSection.ContainerShadow))
        {
            if (image.EnableShadow)
            {
                Number("阴影范围", image.ShadowRange, 0, 100, 1, value => image.ShadowRange = (int)value, kind, unit: "像素");
                ColorField("阴影颜色", image.ShadowColor, value => image.ShadowColor = value);
            }
            else OperationHint("在“图片”中开启阴影后可调整样式。");
        }
        if (!containerSections || Show(WMTemplateMobileInspectorSection.ContainerImage, WMTemplateMobileInspectorSection.ContainerBlur))
        {
            if (image.EnableGaussianBlur)
            {
                Number("模糊强度", image.GaussianDeep, 0, 60, 1, value => image.GaussianDeep = (int)value, kind | WMTemplateChangeKind.Backdrop, unit: "像素");
                if (blurOwner is not null)
                {
                    Toggle("模糊遮罩渐变", blurOwner.BlurMask is not null, value =>
                    {
                        blurOwner.BlurMask = value ? (blurOwner.BlurMask ?? new WMBlurMask()) : null;
                        RefreshLater();
                    }, kind | WMTemplateChangeKind.Backdrop);
                    if (blurOwner.BlurMask is { } bm)
                    {
                        VisualCards("遮罩类型", bm.Type, new[] { (WMGradientType.Linear, "线性"), (WMGradientType.Radial, "径向") }, type => InspectorVisualPreviews.Gradient(type, isMask: true), value => { bm.Type = value; RefreshLater(); }, kind | WMTemplateChangeKind.Backdrop);
                        if (bm.Type == WMGradientType.Linear)
                            Number("遮罩角度", bm.Angle, -180, 180, 5, value => bm.Angle = value, kind | WMTemplateChangeKind.Backdrop, unit: "°");
                        Number("渐入起点", bm.StartOffset, 0, 1, 0.05, value => bm.StartOffset = value, kind | WMTemplateChangeKind.Backdrop);
                        Number("完全模糊点", bm.EndOffset, 0, 1, 0.05, value => bm.EndOffset = value, kind | WMTemplateChangeKind.Backdrop);
                        Toggle("反转遮罩", bm.Invert, value => bm.Invert = value, kind | WMTemplateChangeKind.Backdrop);
                    }
                }
            }
            else OperationHint($"在“图片”中开启{blurLabel}后可调整强度。");
        }
    }

    private void OperationHint(string message) => group.Children.Add(new InspectorOperationHint(message));

    private void BuildLogo(WMLogo logo)
    {
        Section(MobileStyle ? "图片" : "图标");
        if (!MobileStyle || sectionFilter is null) Resource("图片素材", logo.Path, value => { logo.Path = value; logo.AutoSetLogo = false; }, () => logo.Path = "");
        var cards = Switches("图片操作");
        if (MobileStyle) BuildAssetSlot(logo, cards);
        else if (editor.Draft.PosterManifest.Kind is null && (!WatermarkToolsOnly || WMPosterAssetSlots.Find(editor.Draft, logo) is not null)) Toggle("可替换图片槽", WMPosterAssetSlots.Find(editor.Draft, logo) is not null,
            value => WMPosterAssetSlots.SetReplaceable(editor.Draft, logo, value), WMTemplateChangeKind.Resource | LayoutPaint,
            cards: cards, caption: "允许作为可替换图片槽");
        Toggle("白色转透明", logo.White2Transparent, value => logo.White2Transparent = value, WMTemplateChangeKind.Resource | LayoutPaint, cards: cards);
        Toggle("自动识别品牌 Logo", logo.AutoSetLogo, value => logo.AutoSetLogo = value, WMTemplateChangeKind.Resource | LayoutPaint, cards: cards);
        if (!MobileStyle && editor.Draft.PosterManifest.Kind is null && WMPosterAssetSlots.Find(editor.Draft, logo) is { } logoSlot) BuildDesktopAssetSlot(logo, logoSlot);
        // Interaction preferences are not template mutations and do not add undo entries.
        if (Show(WMTemplateMobileInspectorSection.Logo, WMTemplateMobileInspectorSection.LogoSizing))
        {
            Toggle("角点调整保持图片比例", editor.IsLogoAspectRatioLocked(logo.ID),
                value => editor.SetLogoAspectRatioLocked(logo.ID, value), WMTemplateChangeKind.Selection);
            Number("尺寸", logo.Percent, .1, 100, .1, value => logo.Percent = value, unit: "% 短边");
        }
        if (Show(WMTemplateMobileInspectorSection.Logo, WMTemplateMobileInspectorSection.GeneratedGraphic))
            BuildGeneratedGraphicEditor(logo, logo.GeneratedGraphic, value => logo.GeneratedGraphic = value);
        if (Show(WMTemplateMobileInspectorSection.Logo, WMTemplateMobileInspectorSection.LayerBlend))
            BuildLayerBlendAndGroup(logo);
    }

    private void BuildLine(WMLine line)
    {
        if (Show(WMTemplateMobileInspectorSection.Line))
        {
            Section("分割线");
            Options("方向", line.Orientation, new[] { (Direction.Horizontal, "横向"), (Direction.Vertical, "纵向") }, value =>
            {
                var length = line.LengthPercent;
                line.Orientation = value;
                line.LengthPercent = length;
            });
            if (MobileStyle) Number("长度", line.LengthPercent, 1, 100, 1, value => line.LengthPercent = value, unit: "%");
            Number("粗细", line.Thickness, 1, 20, 1, value => line.Thickness = (int)value, unit: "像素");
            if (!MobileStyle) Number("长度", line.LengthPercent, 1, 100, 1, value => line.LengthPercent = value, unit: "%");
            ColorField("颜色", line.Color, value => line.Color = value);
            VisualCards("线型", line.DashStyle, new[]
            {
                (WMLineDashStyle.Solid, "实线"),
                (WMLineDashStyle.Dashed, "虚线"),
                (WMLineDashStyle.Dotted, "点线"),
                (WMLineDashStyle.DashDot, "点划线"),
                (WMLineDashStyle.Wavy, "波浪线"),
                (WMLineDashStyle.Double, "双线")
            }, InspectorVisualPreviews.LineDash, value => { line.DashStyle = value; RefreshLater(); }, WMTemplateChangeKind.Paint);
            if (line.DashStyle is WMLineDashStyle.Dashed or WMLineDashStyle.Dotted or WMLineDashStyle.DashDot)
            {
                Number("划线倍率", line.DashLength, 0.25, 20, 0.25, value => line.DashLength = value, WMTemplateChangeKind.Paint, unit: "×");
                Number("间隔倍率", line.GapLength, 0.25, 20, 0.25, value => line.GapLength = value, WMTemplateChangeKind.Paint, unit: "×");
            }
            if (line.DashStyle == WMLineDashStyle.Wavy)
            {
                Number("波浪振幅", line.WaveAmplitude, 0.05, 5, 0.05, value => line.WaveAmplitude = value, WMTemplateChangeKind.Paint, unit: "% 短边");
                Number("波浪频率", line.WaveFrequency, 0.2, 8, 0.1, value => line.WaveFrequency = value, WMTemplateChangeKind.Paint, unit: "周/10%");
            }
            if (line.DashStyle == WMLineDashStyle.Double)
                Number("双线间距", line.DoubleLineGap, 0.1, 4, 0.05, value => line.DoubleLineGap = value, WMTemplateChangeKind.Paint, unit: "% 短边");
            Number("弯曲弧度", line.ArcCurvature, -1, 1, 0.05, value => line.ArcCurvature = value, WMTemplateChangeKind.Paint);
            VisualCards("起点标记", line.StartArrow, new[]
            {
                (WMLineArrowStyle.None, "无"),
                (WMLineArrowStyle.OpenArrow, "空心箭头"),
                (WMLineArrowStyle.FilledArrow, "实心箭头"),
                (WMLineArrowStyle.Dot, "圆点"),
                (WMLineArrowStyle.Diamond, "菱形")
            }, style => InspectorVisualPreviews.LineArrow(style, isStart: true), value => line.StartArrow = value, WMTemplateChangeKind.Paint);
            VisualCards("终点标记", line.EndArrow, new[]
            {
                (WMLineArrowStyle.None, "无"),
                (WMLineArrowStyle.OpenArrow, "空心箭头"),
                (WMLineArrowStyle.FilledArrow, "实心箭头"),
                (WMLineArrowStyle.Dot, "圆点"),
                (WMLineArrowStyle.Diamond, "菱形")
            }, style => InspectorVisualPreviews.LineArrow(style, isStart: false), value => line.EndArrow = value, WMTemplateChangeKind.Paint);
            Toggle("两端渐隐", line.FadeEnds, value => line.FadeEnds = value, WMTemplateChangeKind.Paint);
            VisualCards("端点", line.LineCap, new[] { (WMLineCap.Flat, "平头"), (WMLineCap.Round, "圆头"), (WMLineCap.Square, "方头") }, InspectorVisualPreviews.LineCap, value => line.LineCap = value, WMTemplateChangeKind.Paint);
        }
        if (Show(WMTemplateMobileInspectorSection.Line, WMTemplateMobileInspectorSection.LayerBlend))
            BuildLayerBlendAndGroup(line);
    }

    private void BuildText(WMText text)
    {
        Section("文字");
        if (!MobileStyle)
            AddDesktopTextContent(text);
        else if (MobileStyle && sectionFilter is null)
        {
            group.Children.Add(new TextBlock { Text = "文字内容", FontSize = 11 });
            group.Children.Add(new TextBlock { Text = WMTextContentPreview.Resolve(text.Exifs), FontSize = 11, TextTrimming = global::Avalonia.Media.TextTrimming.CharacterEllipsis });
            Button("编辑文字内容", "pencil", async () => { if (EditTextContentRequested is not null) await EditTextContentRequested(text.ID); });
        }
        FontPicker(text);
        Number("字号", text.FontSize, .1, 25, .1, value => text.FontSize = value, unit: "% 短边");
        Number("字距", text.LetterSpacing, -1, 3, .05, value => text.LetterSpacing = value, unit: "% 短边");
        ColorField("文字颜色", text.FontColor, value => text.FontColor = value);
        Section("排版");
        TextStyleButtons(text);
        Toggle("自动换行", text.TextWrap, value => text.TextWrap = value);
        Toggle("纯装饰文字（跳过 EXIF 提示）", text.IsDecorative, value => text.IsDecorative = value, WMTemplateChangeKind.Selection);
        Options("水平对齐", text.TextAlign, new[] { (WMTextAlign.Start, "左对齐"), (WMTextAlign.Center, "居中"), (WMTextAlign.End, "右对齐") }, value => text.TextAlign = value, LayoutPaint);
        Options("垂直对齐", text.VerticalAlign, new[] { (WMVerticalAlign.Top, "顶部"), (WMVerticalAlign.Center, "居中"), (WMVerticalAlign.Bottom, "底部") }, value => text.VerticalAlign = value, LayoutPaint);
        Options("排版方向", text.WritingMode, new[] { (WMTextWritingMode.Horizontal, "横排"), (WMTextWritingMode.Vertical, "竖排") }, value => text.WritingMode = value, LayoutPaint);
        Number("行高倍率", text.LineHeight, 0.5, 4, 0.05, value => text.LineHeight = value, LayoutPaint, unit: "×");
        var containers = new List<(string Value, string Label)> { ("", "不关联") };
        containers.AddRange(TemplatePhotoSources.Build(editor.Draft).OrderBy(pair=>pair.Value,StringComparer.CurrentCulture).Select(pair=>(pair.Key,pair.Value)));
        Options(MobileStyle ? "关联容器" : "关联数据源", text.BindedContainerId ?? "", containers, value => text.BindedContainerId = value, WMTemplateChangeKind.Resource | LayoutPaint);
        Section("文字阴影");
        Toggle("启用文字阴影", text.TextShadow is not null, value =>
        {
            text.TextShadow = value ? (text.TextShadow ?? new WMTextShadow()) : null;
            RefreshLater();
        }, WMTemplateChangeKind.Paint);
        if (text.TextShadow is { } sh)
        {
            Number("阴影 X 偏移", sh.OffsetX, -10, 10, 0.05, value => sh.OffsetX = value, WMTemplateChangeKind.Paint, unit: "% 短边");
            Number("阴影 Y 偏移", sh.OffsetY, -10, 10, 0.05, value => sh.OffsetY = value, WMTemplateChangeKind.Paint, unit: "% 短边");
            Number("阴影模糊", sh.Blur, 0, 10, 0.05, value => sh.Blur = value, WMTemplateChangeKind.Paint, unit: "% 短边");
            ColorField("阴影颜色", sh.Color, value => sh.Color = value);
        }
        Section("文字边框");
        Toggle("启用边框", text.EnableBorder, value => text.EnableBorder = value);
        if (text.EnableBorder)
        {
            Number("边框宽度", text.BorderWidth, 0, 20, 1, value => text.BorderWidth = (int)value, unit: "像素");
            Number("内边距", text.BorderPadding, 0, 60, 1, value => text.BorderPadding = (int)value, unit: "像素");
            Number("圆角", text.BorderRadius, 0, 60, 1, value => text.BorderRadius = (int)value, unit: "像素");
            ColorField("边框颜色", text.BorderColor, value => text.BorderColor = value);
            VisualCards("边框样式", text.BorderStyle,
                new[] { (WMBorderStyle.Solid, "实线"), (WMBorderStyle.Dashed, "虚线"), (WMBorderStyle.Dotted, "点线"), (WMBorderStyle.DashDot, "点划线") },
                InspectorVisualPreviews.BorderStyle, value => { text.BorderStyle = value; RefreshLater(); }, WMTemplateChangeKind.Paint);
            if (text.BorderStyle != WMBorderStyle.Solid)
            {
                Number("划线倍率", text.BorderDashLength, 0.25, 20, 0.25, value => text.BorderDashLength = value, WMTemplateChangeKind.Paint, unit: "×");
                Number("间隔倍率", text.BorderGapLength, 0.25, 20, 0.25, value => text.BorderGapLength = value, WMTemplateChangeKind.Paint, unit: "×");
                VisualCards("边框端点", text.BorderLineCap,
                    new[] { (WMLineCap.Flat, "平头"), (WMLineCap.Round, "圆头"), (WMLineCap.Square, "方头") },
                    InspectorVisualPreviews.LineCap, value => text.BorderLineCap = value, WMTemplateChangeKind.Paint);
            }
            Toggle("双线边框", text.BorderDoubleLine, value => text.BorderDoubleLine = value, WMTemplateChangeKind.Paint);
        }
        if (Show(WMTemplateMobileInspectorSection.TextFormat, WMTemplateMobileInspectorSection.LayerBlend))
            BuildLayerBlendAndGroup(text);
    }

    private void AddDesktopTextContent(WMText text)
    {
        var summary = WMTextContentPreview.Resolve(text.Exifs);
        if (string.IsNullOrWhiteSpace(summary)) summary = WMTextContentPreview.Summarize(text.Exifs);
        var caption = DesktopColorTypography.Text("文字内容与 EXIF 绑定", 10, 15, "#64748B", 700);
        var previewText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(summary) ? "（点击下方按钮添加文字或相机 EXIF 参数）" : summary,
            FontSize = 12, Foreground = StudioTheme.InkPrimary, TextWrapping = TextWrapping.Wrap, MaxLines = 3,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var editBtn = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new PhosphorIcon("pencil") { Width = 14, Height = 14 },
                    new TextBlock { Text = "编辑文字 / 插入 EXIF 参数", FontSize = 11, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }
                }
            },
            HorizontalAlignment = HorizontalAlignment.Stretch, Height = 30, MinHeight = 0,
            Background = StudioTheme.AccentSoft, Foreground = StudioTheme.Accent,
            BorderBrush = StudioTheme.AccentBorder, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Cursor = new Cursor(StandardCursorType.Hand),
            Classes = { "color-action" }
        };
        AutomationProperties.SetName(editBtn, "编辑文字内容");
        var current = CurrentContext();
        editBtn.Click += async (_, _) =>
        {
            if (!current() || !editBtn.IsEffectivelyEnabled || EditTextContentRequested is not { } open) return;
            try { await open(text.ID); }
            catch (Exception error) { if (current()) ReportError(error.Message); }
        };
        var card = new Border
        {
            Background = StudioTheme.CardSurface, BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8),
            Child = new StackPanel { Spacing = 7, Children = { caption, previewText, editBtn } }
        };
        AddField(card, "编辑文字内容");
    }

    private void Resource(string label, string? path, Action<string> set, Action clear)
    {
        if (!MobileStyle)
        {
            var current = CurrentContext(); var pending = false;
            var field = new InspectorResourceField(Selected is null ? label : "图片", path, Selected is null ? "选择" : "资源库", label);
            field.Choose.Click += async (_, _) =>
            {
                if (!current() || pending || !field.Choose.IsEffectivelyEnabled) return;
                if (Selected is { IsLocked: false } target && EditAssetRequested is { } editAsset)
                {
                    editAsset(target);
                    return;
                }
                pending = true; field.Choose.IsEnabled = false;
                try
                {
                    await PickForCurrentAsync(Selected is null ? InspectorResourceKind.Photo : InspectorResourceKind.Image, "替换图片", next =>
                    {
                        set(next);
                        if (Selected is { } node)
                        {
                            if (WMPosterAssetSlots.Find(editor.Draft, node) is { } slot)
                                slot.DefaultAssetId = $"template:{node.ID}";
                        }
                        else if (WMPosterAssetSlots.FindPrimary(editor.Draft) is { } primarySlot)
                        {
                            primarySlot.DefaultAssetId = "template:primary";
                        }
                    });
                }
                catch (Exception ex) { if (current()) ReportError(ex.Message); }
                finally { pending = false; if (current()) field.Choose.IsEnabled = true; }
            };
            field.Clear.Click += (_, _) =>
            {
                if (!current() || !field.Clear.IsEffectivelyEnabled) return;
                Write("清除图片", () =>
                {
                    clear();
                    if (Selected is { } node && WMPosterAssetSlots.Find(editor.Draft, node) is { } slot) slot.DefaultAssetId = null;
                }, WMTemplateChangeKind.Resource | LayoutPaint | (Selected is null ? WMTemplateChangeKind.Canvas : 0), true);
            };
            AddField(field, label); return;
        }
        group.Children.Add(new TextBlock { Text = $"{label}：{(string.IsNullOrWhiteSpace(path) ? "未选择" : System.IO.Path.GetFileName(path))}",
            FontSize = 11, TextTrimming = global::Avalonia.Media.TextTrimming.CharacterEllipsis });
        Button("选择" + label, "image", async () =>
        {
            await PickForCurrentAsync(Selected is WMLogo ? InspectorResourceKind.Image : InspectorResourceKind.Photo, "替换图片", next =>
            {
                set(next);
                if (Selected is { } node && WMPosterAssetSlots.Find(editor.Draft, node) is { } slot) slot.DefaultAssetId = $"template:{node.ID}";
            });
        });
        Button("清除" + label, "x", () =>
        {
            Write("清除图片", () =>
            {
                clear();
                if (Selected is { } node && WMPosterAssetSlots.Find(editor.Draft, node) is { } slot) slot.DefaultAssetId = null;
            }, WMTemplateChangeKind.Resource | LayoutPaint | (Selected is null ? WMTemplateChangeKind.Canvas : 0), true);
            return Task.CompletedTask;
        });
    }

    private void BuildAssetSlot(IWMControl node, InspectorSwitchGrid? cards = null)
    {
        if (!MobileStyle && (editor.Draft.PosterManifest.Kind is not null || WatermarkToolsOnly && WMPosterAssetSlots.Find(editor.Draft, node) is null)) return;
        var slot = WMPosterAssetSlots.Find(editor.Draft, node);
        Toggle("可替换图片槽", slot is not null, value => WMPosterAssetSlots.SetReplaceable(editor.Draft, node, value), WMTemplateChangeKind.Resource | LayoutPaint, cards: cards, caption: "允许作为可替换图片槽");
        if (slot is null) return;
        if (!MobileStyle) { BuildDesktopAssetSlot(node, slot); return; }
        Text("素材槽名称", slot.Name, value => slot.Name = value, WMTemplateChangeKind.Selection);
        Options("素材用途", slot.Purpose, new[] { (WMPosterAssetPurpose.Photo, "照片"), (WMPosterAssetPurpose.Graphic, "图形") }, value => slot.Purpose = value, WMTemplateChangeKind.Selection);
        Toggle("必须有素材", slot.IsRequired, value => slot.IsRequired = value, WMTemplateChangeKind.Selection);
        BuildAssetFit(slot);
        Button("自动填充顺序上移", "arrow-up", () => MoveSlot(slot, -1));
        Button("自动填充顺序下移", "arrow-down", () => MoveSlot(slot, 1));
    }

    private void BuildDesktopAssetSlot(IWMControl node, WMPosterAssetSlot slot)
    {
        Options("素材用途", slot.Purpose, new[] { (WMPosterAssetPurpose.Photo, "照片"), (WMPosterAssetPurpose.Graphic, "图形") }, value => slot.Purpose = value, WMTemplateChangeKind.Selection);
        var slots = editor.Draft.PosterManifest.AssetSlots;
        var index = slots.IndexOf(slot);
        var field = new InspectorAssetOrderField(node is WMLogo,
            index > (editor.Draft.HasPrimaryImage ? 1 : 0), index < slots.Count - 1);
        var current = CurrentContext();
        void Move(int delta, Button button)
        {
            if (!current() || !button.IsEffectivelyEnabled || !field.IsEffectivelyVisible) return;
            Write("调整素材槽顺序", () => WMPosterAssetSlots.Move(editor.Draft, slot.Id,
                editor.Draft.PosterManifest.AssetSlots.IndexOf(slot) + delta), WMTemplateChangeKind.Order, true);
        }
        field.Up.Click += (_, _) => Move(-1, field.Up);
        field.Down.Click += (_, _) => Move(1, field.Down);
        AddField(field, "自动填充顺序");
    }

    private Task MoveSlot(WMPosterAssetSlot slot, int delta)
    {
        Write("调整素材槽顺序", () => WMPosterAssetSlots.Move(editor.Draft, slot.Id, editor.Draft.PosterManifest.AssetSlots.IndexOf(slot) + delta), WMTemplateChangeKind.Order, true);
        return Task.CompletedTask;
    }

    private void BuildAssetFit(WMPosterAssetSlot slot, bool primary = false)
    {
        Options(primary && !MobileStyle ? "主图填充" : "图片填充", slot.Fit, new[] { (WMPosterAssetFit.Cover, "覆盖"), (WMPosterAssetFit.Contain, "包含"), (WMPosterAssetFit.Fill, "拉伸") }, value => slot.Fit = value);
        var size = CropSourceSize();
        Number("裁切比例", WMPosterCropEditor.ReadAspect(slot.Crop, size.Width, size.Height), 0, 10, .01,
            value => WMPosterCropEditor.SetAspect(slot.Crop, size.Width, size.Height, value));
        Number("微调旋转", slot.Crop.Settings?.StraightenDegrees ?? slot.Crop.RotationDegrees, -30, 30, .1,
            value => WMPosterCropEditor.SetRotation(slot.Crop, size.Width, size.Height, value));
        BuildToneOverride(slot);
    }

    private void BuildToneOverride(WMPosterAssetSlot slot)
    {
        Section("影调覆盖");
        Toggle("启用影调调整", slot.ToneOverride is not null, value =>
        {
            slot.ToneOverride = value ? (slot.ToneOverride ?? new WMToneOverride()) : null;
            RefreshLater();
        }, WMTemplateChangeKind.Paint);
        if (slot.ToneOverride is not { } tone) return;
        Toggle("黑白胶片", tone.Grayscale, value => tone.Grayscale = value, WMTemplateChangeKind.Paint);
        Number("暗角", tone.Vignette, 0, 1, 0.05, value => tone.Vignette = value, WMTemplateChangeKind.Paint);
        Number("暖色偏移", tone.Warmth, -1, 1, 0.05, value => tone.Warmth = value, WMTemplateChangeKind.Paint);
        Number("对比度", tone.Contrast, -1, 1, 0.05, value => tone.Contrast = value, WMTemplateChangeKind.Paint);
    }

    private void BuildLayerBlendAndGroup(IWMControl node)
    {
        Section("混合与联动分组");
        Number("不透明度", (node.Style.Opacity ?? 1d) * 100d, 0, 100, 1,
            value => node.Style.Opacity = value >= 99.9 ? null : Math.Clamp(value / 100d, 0, 1),
            WMTemplateChangeKind.Paint, unit: "%");
        VisualCards("混合模式", node.Style.BlendMode,
            new[]
            {
                (WMBlendMode.Normal, "正常"), (WMBlendMode.Multiply, "正片叠底"),
                (WMBlendMode.Screen, "滤色"), (WMBlendMode.Overlay, "叠加"),
                (WMBlendMode.Darken, "变暗"), (WMBlendMode.Lighten, "变亮")
            },
            InspectorVisualPreviews.BlendMode, value => node.Style.BlendMode = value, WMTemplateChangeKind.Paint);
        Text("联动分组 ID（同组同步拖移旋转）", node.FrameGroupId ?? "",
            value => node.FrameGroupId = string.IsNullOrWhiteSpace(value) ? null : value.Trim(),
            WMTemplateChangeKind.Selection);
    }

    private void BuildContainerBorderSection(WMContainer container)
    {
        Section("容器描边");
        Toggle("启用描边", container.Border is not null, value =>
        {
            container.Border = value ? (container.Border ?? new WMContainerBorder { Width = 0.25 }) : null;
            RefreshLater();
        }, WMTemplateChangeKind.Paint);
        if (container.Border is not { } border) return;
        Number("描边宽度", border.Width, 0, 25, 0.05, value => border.Width = value, WMTemplateChangeKind.Paint, unit: "% 短边");
        ColorField("描边颜色", border.Color, value => border.Color = value);
        VisualCards("描边样式", border.Style,
            new[] { (WMBorderStyle.Solid, "实线"), (WMBorderStyle.Dashed, "虚线"), (WMBorderStyle.Dotted, "点线"), (WMBorderStyle.DashDot, "点划线") },
            InspectorVisualPreviews.BorderStyle, value => { border.Style = value; RefreshLater(); }, WMTemplateChangeKind.Paint);
        if (border.Style != WMBorderStyle.Solid)
        {
            Number("划线倍率", border.DashLength, 0.25, 20, 0.25, value => border.DashLength = value, WMTemplateChangeKind.Paint, unit: "×");
            Number("间隔倍率", border.GapLength, 0.25, 20, 0.25, value => border.GapLength = value, WMTemplateChangeKind.Paint, unit: "×");
            VisualCards("端点", border.LineCap,
                new[] { (WMLineCap.Flat, "平头"), (WMLineCap.Round, "圆头"), (WMLineCap.Square, "方头") },
                InspectorVisualPreviews.LineCap, value => border.LineCap = value, WMTemplateChangeKind.Paint);
        }
        Toggle("双线边框", border.DoubleLine, value => border.DoubleLine = value, WMTemplateChangeKind.Paint);
    }

    private void BuildContainerGradientSection(WMContainer container)
    {
        Section("渐变背景");
        Toggle("启用渐变背景", container.BackgroundGradient is not null, value =>
        {
            container.BackgroundGradient = value
                ? (container.BackgroundGradient ?? new WMGradientFill
                {
                    Type = WMGradientType.Linear,
                    Angle = 90,
                    Stops = [new WMGradientStop { Offset = 0, Color = "#00000000" }, new WMGradientStop { Offset = 1, Color = "#000000CC" }]
                })
                : null;
            RefreshLater();
        }, WMTemplateChangeKind.Paint);
        if (container.BackgroundGradient is not { } grad) return;
        VisualCards("渐变类型", grad.Type, new[] { (WMGradientType.Linear, "线性"), (WMGradientType.Radial, "径向") },
            type => InspectorVisualPreviews.Gradient(type), value => grad.Type = value, WMTemplateChangeKind.Paint);
        if (grad.Type == WMGradientType.Linear)
            Number("渐变角度", grad.Angle, 0, 360, 1, value => grad.Angle = value, WMTemplateChangeKind.Paint, unit: "°");
        if (grad.Stops.Count < 2)
        {
            grad.Stops.Add(new WMGradientStop { Offset = 0, Color = "#00000000" });
            grad.Stops.Add(new WMGradientStop { Offset = 1, Color = "#000000CC" });
        }
        ColorField("起始色", grad.Stops[0].Color, value => grad.Stops[0].Color = value);
        Number("起始位置", grad.Stops[0].Offset, 0, 1, 0.01, value => grad.Stops[0].Offset = value, WMTemplateChangeKind.Paint);
        var lastIdx = grad.Stops.Count - 1;
        ColorField("结束色", grad.Stops[lastIdx].Color, value => grad.Stops[lastIdx].Color = value);
        Number("结束位置", grad.Stops[lastIdx].Offset, 0, 1, 0.01, value => grad.Stops[lastIdx].Offset = value, WMTemplateChangeKind.Paint);
    }

    private void BuildGeneratedGraphicEditor(IWMControl node, WMGeneratedGraphic? graphic, Action<WMGeneratedGraphic?> set)
    {
        Section("动态矢量图形");
        var currentKind = graphic?.Kind ?? WMGeneratedGraphicKind.None;
        VisualCards("图形类型", currentKind,
            new[]
            {
                (WMGeneratedGraphicKind.None, "无"),
                (WMGeneratedGraphicKind.Barcode, "条形码"),
                (WMGeneratedGraphicKind.QrCode, "二维码"),
                (WMGeneratedGraphicKind.StampFrame, "齿孔/票券"),
                (WMGeneratedGraphicKind.PostmarkStamp, "弧字邮戳"),
                (WMGeneratedGraphicKind.CalendarGrid, "动态日历"),
                (WMGeneratedGraphicKind.ColorSwatchBar, "色彩色卡"),
                (WMGeneratedGraphicKind.SpiralRings, "装订线圈"),
                (WMGeneratedGraphicKind.WashiTape, "和纸胶带"),
                (WMGeneratedGraphicKind.Ornament, "手绘装饰")
            },
            InspectorVisualPreviews.GeneratedGraphic,
            kind =>
            {
                if (kind == WMGeneratedGraphicKind.None) set(null);
                else
                {
                    var next = graphic ?? new WMGeneratedGraphic();
                    next.Kind = kind;
                    set(next);
                }
                RefreshLater();
            }, LayoutPaint);
        if (graphic is null || graphic.Kind == WMGeneratedGraphicKind.None) return;

        ColorField("主色", graphic.Color, value => graphic.Color = value);
        if (graphic.Kind is WMGeneratedGraphicKind.StampFrame or WMGeneratedGraphicKind.CalendarGrid or WMGeneratedGraphicKind.ColorSwatchBar or WMGeneratedGraphicKind.SpiralRings or WMGeneratedGraphicKind.WashiTape)
            ColorField("辅色", graphic.SecondaryColor, value => graphic.SecondaryColor = value);
        if (graphic.Kind is WMGeneratedGraphicKind.StampFrame or WMGeneratedGraphicKind.Barcode or WMGeneratedGraphicKind.QrCode or WMGeneratedGraphicKind.CalendarGrid)
            Text("图形背景色（留空透明）", graphic.BackgroundColor ?? "", value =>
            {
                if (!string.IsNullOrWhiteSpace(value) && !WMTemplateColor.TryParse(value, out _))
                    throw new ArgumentException("请输入有效的十六进制颜色。");
                graphic.BackgroundColor = string.IsNullOrWhiteSpace(value) ? null : value;
            });

        switch (graphic.Kind)
        {
            case WMGeneratedGraphicKind.Barcode:
            case WMGeneratedGraphicKind.QrCode:
                Text("编码内容", graphic.Data ?? "", value => graphic.Data = string.IsNullOrWhiteSpace(value) ? null : value, WMTemplateChangeKind.Paint);
                Text("EXIF 键名（优先动态读取）", graphic.ExifKey ?? "", value => graphic.ExifKey = string.IsNullOrWhiteSpace(value) ? null : value, WMTemplateChangeKind.Paint);
                if (graphic.Kind == WMGeneratedGraphicKind.Barcode)
                {
                    Toggle("纵向条码", graphic.Vertical, value => graphic.Vertical = value, WMTemplateChangeKind.Paint);
                    Toggle("显示文字码", graphic.ShowCodeText, value => graphic.ShowCodeText = value, WMTemplateChangeKind.Paint);
                }
                break;
            case WMGeneratedGraphicKind.StampFrame:
                Number("齿孔半径", graphic.ToothRadius, 0, 15, 0.1, value => graphic.ToothRadius = value, WMTemplateChangeKind.Paint, unit: "% 短边");
                Number("齿孔间距", graphic.ToothPitch, 0.5, 30, 0.1, value => graphic.ToothPitch = value, WMTemplateChangeKind.Paint, unit: "% 短边");
                Toggle("内框线", graphic.InnerBorder, value => graphic.InnerBorder = value, WMTemplateChangeKind.Paint);
                Toggle("角花", graphic.CornerRosettes, value => graphic.CornerRosettes = value, WMTemplateChangeKind.Paint);
                Number("侧边缺口位置", graphic.NotchYPercent, 0, 100, 1, value => graphic.NotchYPercent = value, WMTemplateChangeKind.Paint, unit: "%");
                Number("上下缺口位置", graphic.NotchXPercent, 0, 100, 1, value => graphic.NotchXPercent = value, WMTemplateChangeKind.Paint, unit: "%");
                Number("横向撕线位置", graphic.PerforationYPercent, 0, 100, 1, value => graphic.PerforationYPercent = value, WMTemplateChangeKind.Paint, unit: "%");
                Number("纵向撕线位置", graphic.PerforationXPercent, 0, 100, 1, value => graphic.PerforationXPercent = value, WMTemplateChangeKind.Paint, unit: "%");
                Toggle("手账方格与打孔", graphic.DrawGrid, value => graphic.DrawGrid = value, WMTemplateChangeKind.Paint);
                break;
            case WMGeneratedGraphicKind.PostmarkStamp:
                Text("上弧文字", graphic.ArcTopText ?? "", value => graphic.ArcTopText = string.IsNullOrWhiteSpace(value) ? null : value, WMTemplateChangeKind.Paint);
                Text("下弧文字", graphic.ArcBottomText ?? "", value => graphic.ArcBottomText = string.IsNullOrWhiteSpace(value) ? null : value, WMTemplateChangeKind.Paint);
                Text("中心日期/文案", graphic.CenterText ?? "", value => graphic.CenterText = string.IsNullOrWhiteSpace(value) ? null : value, WMTemplateChangeKind.Paint);
                Text("EXIF 日期键名", graphic.ExifKey ?? "", value => graphic.ExifKey = string.IsNullOrWhiteSpace(value) ? null : value, WMTemplateChangeKind.Paint);
                Text("日期格式", graphic.DateFormat, value => graphic.DateFormat = value, WMTemplateChangeKind.Paint);
                Toggle("双圆环", graphic.DoubleRing, value => graphic.DoubleRing = value, WMTemplateChangeKind.Paint);
                Toggle("波浪销戳线", graphic.ShowWaves, value => graphic.ShowWaves = value, WMTemplateChangeKind.Paint);
                break;
            case WMGeneratedGraphicKind.CalendarGrid:
                Number("年份", graphic.Year, 1970, 2100, 1, value => graphic.Year = (int)value, WMTemplateChangeKind.Paint);
                Number("月份", graphic.Month, 1, 12, 1, value => graphic.Month = (int)value, WMTemplateChangeKind.Paint);
                Text("EXIF 日期键名", graphic.ExifKey ?? "", value => graphic.ExifKey = string.IsNullOrWhiteSpace(value) ? null : value, WMTemplateChangeKind.Paint);
                Toggle("显示年月标题", graphic.ShowCalendarHeader, value => graphic.ShowCalendarHeader = value, WMTemplateChangeKind.Paint);
                Toggle("显示节气", graphic.ShowSolarTerms, value => graphic.ShowSolarTerms = value, WMTemplateChangeKind.Paint);
                Toggle("圆角底格与角标日期", graphic.ShowCardTiles, value => graphic.ShowCardTiles = value, WMTemplateChangeKind.Paint);
                Text("高亮日期", graphic.HighlightDayText ?? "", value => graphic.HighlightDayText = string.IsNullOrWhiteSpace(value) ? null : value, WMTemplateChangeKind.Paint);
                break;
            case WMGeneratedGraphicKind.ColorSwatchBar:
                Text("动态取色源（primary 或容器 ID）", graphic.PaletteSourceNodeId ?? "", value => graphic.PaletteSourceNodeId = string.IsNullOrWhiteSpace(value) ? null : value.Trim(), WMTemplateChangeKind.Paint);
                Number("色块数量", graphic.SwatchCount, 1, 8, 1, value => graphic.SwatchCount = (int)value, WMTemplateChangeKind.Paint);
                Toggle("纵向排列", graphic.Vertical, value => graphic.Vertical = value, WMTemplateChangeKind.Paint);
                Toggle("显示中文色名", graphic.ShowSwatchLabels, value => graphic.ShowSwatchLabels = value, WMTemplateChangeKind.Paint);
                Toggle("显示色值 Hex", graphic.ShowSwatchHex, value => graphic.ShowSwatchHex = value, WMTemplateChangeKind.Paint);
                Number("色块间距", graphic.SwatchGapPercent, 0, 15, 0.1, value => graphic.SwatchGapPercent = value, WMTemplateChangeKind.Paint, unit: "% 短边");
                Number("色块圆角", graphic.SwatchCornerRadiusPercent, 0, 25, 0.1, value => graphic.SwatchCornerRadiusPercent = value, WMTemplateChangeKind.Paint, unit: "% 短边");
                break;
            case WMGeneratedGraphicKind.SpiralRings:
                Number("线圈数量", graphic.RingCount, 2, 32, 1, value => graphic.RingCount = (int)value, WMTemplateChangeKind.Paint);
                Toggle("纵向线圈", graphic.Vertical, value => graphic.Vertical = value, WMTemplateChangeKind.Paint);
                break;
            case WMGeneratedGraphicKind.WashiTape:
                Number("倾斜角度", graphic.TapeTiltDegrees, -45, 45, 0.5, value => graphic.TapeTiltDegrees = value, WMTemplateChangeKind.Paint, unit: "°");
                Toggle("半透明材质", graphic.Translucent, value => graphic.Translucent = value, WMTemplateChangeKind.Paint);
                Toggle("平整磨砂胶带", graphic.FlatTape, value => graphic.FlatTape = value, WMTemplateChangeKind.Paint);
                break;
            case WMGeneratedGraphicKind.Ornament:
                VisualCards("装饰样式", graphic.OrnamentStyle, new[]
                {
                    (WMOrnamentStyle.Sparkle, "星芒"),
                    (WMOrnamentStyle.LeafSprig, "枝叶"),
                    (WMOrnamentStyle.HeartOutline, "空心心形"),
                    (WMOrnamentStyle.BokehDot, "光斑"),
                    (WMOrnamentStyle.SealDivider, "印章中线")
                }, InspectorVisualPreviews.Ornament, value => graphic.OrnamentStyle = value, WMTemplateChangeKind.Paint);
                break;
        }
    }
}
