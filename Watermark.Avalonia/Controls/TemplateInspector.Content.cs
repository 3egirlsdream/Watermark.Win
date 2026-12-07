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
            return;
        }
        Section("容器");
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
        BuildContainerEffects(container);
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
        BuildImageEffects(container.ContainerProperties, cards: cards, containerSections: true);
    }

    private void BuildImageEffects(WMImage image, WMTemplateChangeKind kind = LayoutPaint, InspectorSwitchGrid? cards = null, string blurLabel = "背景模糊", bool containerSections = false)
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
            if (image.EnableGaussianBlur) Number("模糊强度", image.GaussianDeep, 0, 60, 1, value => image.GaussianDeep = (int)value, kind | WMTemplateChangeKind.Backdrop, unit: "像素");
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
        Toggle("角点调整保持图片比例", editor.IsLogoAspectRatioLocked(logo.ID),
            value => editor.SetLogoAspectRatioLocked(logo.ID, value), WMTemplateChangeKind.Selection);
        Number("尺寸", logo.Percent, .1, 100, .1, value => logo.Percent = value, unit: "% 短边");
    }

    private void BuildLine(WMLine line)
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
        var containers = new List<(string Value, string Label)> { ("", "不关联") };
        containers.AddRange(TemplatePhotoSources.Build(editor.Draft).OrderBy(pair=>pair.Value,StringComparer.CurrentCulture).Select(pair=>(pair.Key,pair.Value)));
        Options(MobileStyle ? "关联容器" : "关联数据源", text.BindedContainerId ?? "", containers, value => text.BindedContainerId = value, WMTemplateChangeKind.Resource | LayoutPaint);
        Section("文字边框");
        Toggle("启用边框", text.EnableBorder, value => text.EnableBorder = value);
        if (text.EnableBorder)
        {
            Number("边框宽度", text.BorderWidth, 0, 20, 1, value => text.BorderWidth = (int)value, unit: "像素");
            Number("内边距", text.BorderPadding, 0, 60, 1, value => text.BorderPadding = (int)value, unit: "像素");
            Number("圆角", text.BorderRadius, 0, 60, 1, value => text.BorderRadius = (int)value, unit: "像素");
            ColorField("边框颜色", text.BorderColor, value => text.BorderColor = value);
        }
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
    }
}
