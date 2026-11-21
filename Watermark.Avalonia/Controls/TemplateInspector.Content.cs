using Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Direction = Watermark.Shared.Enums.Orientation;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateInspector
{
    private void BuildContainer(WMContainer container)
    {
        Section("容器");
        Text("背景颜色（留空为透明）", container.BackgroundColor, value =>
        {
            if (!string.IsNullOrEmpty(value) && !WMTemplateColor.TryParse(value, out _))
                throw new ArgumentException("请输入有效的十六进制颜色。");
            container.BackgroundColor = string.IsNullOrWhiteSpace(value) ? null : value;
        });
        Resource("背景图片", container.Path, value => { container.Path = value; container.ContainerProperties.Show = true; }, () => container.Path = "");
        BuildAssetSlot(container);
        Section("图片效果");
        Toggle("显示图片", container.ContainerProperties.Show, value => container.ContainerProperties.Show = value);
        Toggle("裁切图片", container.EnableCrop, value => container.EnableCrop = value);
        BuildImageEffects(container.ContainerProperties);
    }

    private void BuildImageEffects(WMImage image, WMTemplateChangeKind kind = LayoutPaint)
    {
        Toggle("圆角", image.EnableRadius, value => image.EnableRadius = value, kind);
        if (image.EnableRadius) Number("圆角半径", image.CornerRadius, 0, 200, 1, value => image.CornerRadius = (int)value, kind);
        Toggle("阴影", image.EnableShadow, value => image.EnableShadow = value, kind);
        if (image.EnableShadow)
        {
            Number("阴影范围", image.ShadowRange, 0, 100, 1, value => image.ShadowRange = (int)value, kind);
            ColorField("阴影颜色", image.ShadowColor, value => image.ShadowColor = value);
        }
        Toggle("背景模糊", image.EnableGaussianBlur, value => image.EnableGaussianBlur = value, kind | WMTemplateChangeKind.Backdrop);
        if (image.EnableGaussianBlur) Number("模糊强度", image.GaussianDeep, 0, 100, 1, value => image.GaussianDeep = (int)value, kind | WMTemplateChangeKind.Backdrop);
    }

    private void BuildLogo(WMLogo logo)
    {
        Section("图片");
        Resource("图片素材", logo.Path, value => { logo.Path = value; logo.AutoSetLogo = false; }, () => logo.Path = "");
        Toggle("白色转透明", logo.White2Transparent, value => logo.White2Transparent = value, WMTemplateChangeKind.Resource | LayoutPaint);
        Toggle("自动识别品牌 Logo", logo.AutoSetLogo, value => logo.AutoSetLogo = value, WMTemplateChangeKind.Resource | LayoutPaint);
        // Interaction preferences are not template mutations and do not add undo entries.
        Toggle("角点调整保持图片比例", editor.IsLogoAspectRatioLocked(logo.ID),
            value => editor.SetLogoAspectRatioLocked(logo.ID, value), WMTemplateChangeKind.Selection);
        Number("尺寸 % 短边", logo.Percent, .1, 100, .1, value => logo.Percent = value);
        BuildAssetSlot(logo);
    }

    private void BuildLine(WMLine line)
    {
        Section("分割线");
        Options("方向", line.Orientation, new[] { (Direction.Horizontal, "横线"), (Direction.Vertical, "竖线") }, value =>
        {
            var length = line.LengthPercent;
            line.Orientation = value;
            line.LengthPercent = length;
        });
        Number("长度 %", line.LengthPercent, .1, 100, .1, value => line.LengthPercent = value);
        Number("粗细", line.Thickness, 1, 100, 1, value => line.Thickness = (int)value);
        ColorField("颜色", line.Color, value => line.Color = value);
    }

    private void BuildText(WMText text)
    {
        Section("文字");
        Button("选择字体文件", "text-aa", async () =>
        {
            var path = await PickResourceAsync(InspectorResourceKind.Font);
            if (path is not null) Write("替换字体", () => text.FontFamily = path, WMTemplateChangeKind.Resource | LayoutPaint, true);
        });
        Text("字体", text.FontFamily, value => text.FontFamily = value, WMTemplateChangeKind.Resource | LayoutPaint);
        Number("字号", text.FontSize, .1, 25, .1, value => text.FontSize = value);
        Number("字距", text.LetterSpacing, -1, 3, .01, value => text.LetterSpacing = value);
        ColorField("文字颜色", text.FontColor, value => text.FontColor = value);
        Toggle("粗体", text.IsBold, value => text.IsBold = value);
        Toggle("斜体", text.IsItalic, value => text.IsItalic = value);
        Toggle("自动换行", text.TextWrap, value => text.TextWrap = value);
        var containers = new List<(string Value, string Label)> { ("", "无关联") };
        containers.AddRange(WMControlTree.Flatten(editor.Draft).OfType<WMContainer>().Select(node => (node.ID, node.Name ?? "容器")));
        Options("关联容器", text.BindedContainerId ?? "", containers, value => text.BindedContainerId = value, WMTemplateChangeKind.Resource | LayoutPaint);
        Section("文字边框");
        Toggle("启用边框", text.EnableBorder, value => text.EnableBorder = value);
        if (text.EnableBorder)
        {
            Number("边框宽度", text.BorderWidth, 0, 20, 1, value => text.BorderWidth = (int)value);
            Number("内边距", text.BorderPadding, 0, 60, 1, value => text.BorderPadding = (int)value);
            Number("圆角", text.BorderRadius, 0, 60, 1, value => text.BorderRadius = (int)value);
            ColorField("边框颜色", text.BorderColor, value => text.BorderColor = value);
        }
        BuildExif(text);
    }

    private void BuildExif(WMText text)
    {
        Section("拍摄信息 / 固定文字");
        Button("添加文字片段", "plus", () =>
        {
            Write("添加拍摄信息", () => text.Exifs.Add(new WMExifConfigInfo { Prefix = "文字", Key = "", SeparatorAfter = " " }), WMTemplateChangeKind.Resource | LayoutPaint, true);
            return Task.CompletedTask;
        });
        foreach (var fragment in text.Exifs)
        {
            var index = text.Exifs.IndexOf(fragment);
            group.Children.Add(new TextBlock { Text = $"片段 {index + 1}", FontSize = 11, FontWeight = global::Avalonia.Media.FontWeight.SemiBold });
            Text("EXIF Key（空为固定文字）", fragment.Key, value => fragment.Key = value, WMTemplateChangeKind.Resource | LayoutPaint);
            Text("前缀 / 固定文字", fragment.Prefix, value => fragment.Prefix = value, WMTemplateChangeKind.Resource | LayoutPaint);
            Text("后缀", fragment.Suffix, value => fragment.Suffix = value, WMTemplateChangeKind.Resource | LayoutPaint);
            Text("缺失时替代文字", fragment.EmptyValueFallback, value => fragment.EmptyValueFallback = value, WMTemplateChangeKind.Resource | LayoutPaint);
            Options("片段分隔", fragment.SeparatorAfter ?? " ", new[] { (" ", "空格"), ("", "无"), ("\n", "换行"), (" · ", "间隔点") }, value => fragment.SeparatorAfter = value, WMTemplateChangeKind.Resource | LayoutPaint);
            Text("日期格式", fragment.DateTimeFormat, value => fragment.DateTimeFormat = value, WMTemplateChangeKind.Resource | LayoutPaint);
            Text("移除文字", fragment.RemoveString, value => fragment.RemoveString = value, WMTemplateChangeKind.Resource | LayoutPaint);
            Toggle("转换大写", fragment.ToUpper, value => { fragment.ToUpper = value; if (value) fragment.ToLower = false; }, WMTemplateChangeKind.Resource | LayoutPaint);
            Toggle("转换小写", fragment.ToLower, value => { fragment.ToLower = value; if (value) fragment.ToUpper = false; }, WMTemplateChangeKind.Resource | LayoutPaint);
            Toggle("干支日期", fragment.GanZhi, value => fragment.GanZhi = value, WMTemplateChangeKind.Resource | LayoutPaint);
            Options("坐标显示", fragment.LocationType, new[] { (-1, "原始坐标"), (0, "地址"), (1, "名称"), (2, "国家"), (3, "省份"), (4, "城市"), (5, "区县"), (6, "省份及城市") }, value => fragment.LocationType = value, WMTemplateChangeKind.Resource | LayoutPaint);
            BuildFragmentStyle("前缀样式", fragment.PrefixStyle);
            BuildFragmentStyle("内容样式", fragment.ValueStyle);
            BuildFragmentStyle("后缀样式", fragment.SuffixStyle);
            if (index > 0) Button("片段上移", "arrow-up", () =>
            {
                Write("调整片段顺序", () => { text.Exifs.RemoveAt(index); text.Exifs.Insert(index - 1, fragment); }, WMTemplateChangeKind.Resource | LayoutPaint, true);
                return Task.CompletedTask;
            });
            if (index < text.Exifs.Count - 1) Button("片段下移", "arrow-down", () =>
            {
                Write("调整片段顺序", () => { text.Exifs.RemoveAt(index); text.Exifs.Insert(index + 1, fragment); }, WMTemplateChangeKind.Resource | LayoutPaint, true);
                return Task.CompletedTask;
            });
            Button("移除片段", "minus", () =>
            {
                Write("移除拍摄信息", () => text.Exifs.Remove(fragment), WMTemplateChangeKind.Resource | LayoutPaint, true);
                return Task.CompletedTask;
            });
        }
    }

    private void BuildFragmentStyle(string name, WMFontStyle style)
    {
        Toggle(name, style.Enabled, value => style.Enabled = value, WMTemplateChangeKind.Resource | LayoutPaint);
        if (!style.Enabled) return;
        Number(name + "字号", style.FontSize, 0, 25, .1, value => style.FontSize = value);
        Text(name + "字体", style.FontFamily, value => style.FontFamily = value, WMTemplateChangeKind.Resource | LayoutPaint);
        Text(name + "颜色", style.FontColor, value =>
        {
            if (value.Length > 0 && !WMTemplateColor.TryParse(value, out _)) throw new ArgumentException("颜色格式无效。");
            style.FontColor = value;
        });
        Toggle(name + "粗体", style.IsBold, value => style.IsBold = value);
        Toggle(name + "斜体", style.IsItalic, value => style.IsItalic = value);
    }

    private void Resource(string label, string? path, Action<string> set, Action clear)
    {
        group.Children.Add(new TextBlock { Text = $"{label}：{(string.IsNullOrWhiteSpace(path) ? "未选择" : System.IO.Path.GetFileName(path))}",
            FontSize = 11, TextTrimming = global::Avalonia.Media.TextTrimming.CharacterEllipsis });
        Button("选择" + label, "image", async () =>
        {
            var next = await PickResourceAsync(InspectorResourceKind.Image);
            if (next is not null) Write("替换图片", () =>
            {
                set(next);
                if (Selected is { } node && WMPosterAssetSlots.Find(editor.Draft, node) is { } slot) slot.DefaultAssetId = $"template:{node.ID}";
            }, WMTemplateChangeKind.Resource | LayoutPaint | (Selected is null ? WMTemplateChangeKind.Canvas : 0), true);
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

    private void BuildAssetSlot(IWMControl node)
    {
        var slot = WMPosterAssetSlots.Find(editor.Draft, node);
        Toggle("可替换图片槽", slot is not null, value => WMPosterAssetSlots.SetReplaceable(editor.Draft, node, value), WMTemplateChangeKind.Resource | LayoutPaint);
        if (slot is null) return;
        Text("素材槽名称", slot.Name, value => slot.Name = value, WMTemplateChangeKind.Selection);
        Options("素材用途", slot.Purpose, new[] { (WMPosterAssetPurpose.Photo, "照片"), (WMPosterAssetPurpose.Graphic, "图形") }, value => slot.Purpose = value, WMTemplateChangeKind.Selection);
        Toggle("必须有素材", slot.IsRequired, value => slot.IsRequired = value, WMTemplateChangeKind.Selection);
        BuildAssetFit(slot);
        Button("自动填充顺序上移", "arrow-up", () => MoveSlot(slot, -1));
        Button("自动填充顺序下移", "arrow-down", () => MoveSlot(slot, 1));
    }

    private Task MoveSlot(WMPosterAssetSlot slot, int delta)
    {
        Write("调整素材槽顺序", () => WMPosterAssetSlots.Move(editor.Draft, slot.Id, editor.Draft.PosterManifest.AssetSlots.IndexOf(slot) + delta), WMTemplateChangeKind.Order, true);
        return Task.CompletedTask;
    }

    private void BuildAssetFit(WMPosterAssetSlot slot)
    {
        Options("图片填充", slot.Fit, new[] { (WMPosterAssetFit.Cover, "覆盖"), (WMPosterAssetFit.Contain, "完整显示"), (WMPosterAssetFit.Fill, "拉伸") }, value => slot.Fit = value);
        Number("裁切比例", slot.Crop.AspectRatio, 0, 10, .01, value => { slot.Crop.Settings = null; slot.Crop.AspectRatio = value; });
        Number("微调旋转", slot.Crop.RotationDegrees, -30, 30, .1, value => { slot.Crop.Settings = null; slot.Crop.RotationDegrees = value; });
    }
}
