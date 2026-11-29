using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using static Watermark.Avalonia.Controls.DesktopColorTypography;

namespace Watermark.Avalonia.Controls;

public sealed class DesktopTemplateOverview : Border
{
    private const string EmptyTitle = "未选择模板";
    private readonly TextBlock title = Text(EmptyTitle, 15, 19, "#0F172A", 700);
    private readonly TextBlock hint = Text("在左侧点选任意水印模板即可实时预览并微调画布边距、裁切与图层。", 12, 18, "#64748B");
    private readonly Panel actions;
    private readonly Border photoCard;
    private readonly TextBlock photoName = Text("", 13, 18, "#0F172A", 600);
    private readonly TextBlock photoDims = Text("", 11, 16, "#64748B");
    private readonly StackPanel exifChips = new() { Spacing = 6 };
    public event Action? ExifRequested;

    public DesktopTemplateOverview(Panel actions)
    {
        this.actions = actions;
        UseLayoutRounding = false;
        Background = StudioTheme.PanelSurface;
        BorderBrush = StudioTheme.Border;
        BorderThickness = new Thickness(1, 0, 0, 0);
        ClipToBounds = true;

        var eyebrow = Text("TEMPLATE", 10, 14, "#64748B", 700);
        eyebrow.LetterSpacing = 0.6;
        title.Margin = new Thickness(0, 3, 0, 0);
        hint.Margin = new Thickness(0, 8, 0, 0);
        hint.TextWrapping = TextWrapping.Wrap;
        actions.Margin = new Thickness(0, 12, 0, 0);
        var card = new Border
        {
            Background = StudioTheme.CardSurface, BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(1),
            Padding = new Thickness(14), CornerRadius = new CornerRadius(10),
            BoxShadow = StudioTheme.CardShadow,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new StackPanel { Children = { eyebrow, title, hint, actions } }
        };

        var photoKicker = Text("CURRENT PHOTO", 10, 14, "#64748B", 700);
        photoKicker.LetterSpacing = 0.6;
        photoName.TextTrimming = TextTrimming.CharacterEllipsis;
        var exifBtnContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var exifIcon = new PhosphorIcon("info") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(exifIcon, StudioTheme.Accent);
        exifBtnContent.Children.Add(exifIcon);
        exifBtnContent.Children.Add(Text("查看完整 EXIF 信息", 12, 16, "#2563EB", 600));
        var exifBtn = new DesktopRippleButton
        {
            Content = exifBtnContent, Height = 32, MinHeight = 0, CornerRadius = new CornerRadius(7),
            Background = StudioTheme.AccentSoft, BorderBrush = StudioTheme.AccentBorder, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0)
        };
        AutomationProperties.SetName(exifBtn, "查看当前照片完整 EXIF");
        exifBtn.Click += (_, _) => ExifRequested?.Invoke();

        photoCard = new Border
        {
            Background = StudioTheme.CardSurface, BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(1),
            Padding = new Thickness(14), CornerRadius = new CornerRadius(10),
            BoxShadow = StudioTheme.CardShadow,
            IsVisible = false,
            Child = new StackPanel { Spacing = 6, Children = { photoKicker, photoName, photoDims, exifChips, exifBtn } }
        };

        var stack = new StackPanel { Spacing = 12, Margin = new Thickness(12), Children = { card, photoCard } };
        Child = new ScrollViewer
        {
            Content = stack, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Id(this, "template-overview");
        Id(card, "template-overview-card");
        Id(eyebrow, "template-overview-label");
        Id(title, "template-overview-title");
        Id(hint, "template-overview-hint");
        Present(null, false, null);
    }

    public void Present(string? templateName, bool showActions, WMWorkspaceMedia? currentMedia = null)
    {
        title.Text = templateName ?? EmptyTitle;
        hint.IsVisible = !showActions;
        actions.IsVisible = showActions;

        if (currentMedia is null)
        {
            photoCard.IsVisible = false;
            return;
        }
        photoCard.IsVisible = true;
        photoName.Text = currentMedia.DisplayName;
        var w = currentMedia.Artifact.Width;
        var h = currentMedia.Artifact.Height;
        photoDims.Text = w > 0 && h > 0 ? $"{w} × {h} px" : "分辨率待解析";

        exifChips.Children.Clear();
        var exif = currentMedia.Artifact.Exif.Count > 0
            ? currentMedia.Artifact.Exif
            : currentMedia.Artifact.Metadata?.ToExifDictionary();
        if (exif is not null && exif.Count > 0)
        {
            AddRow("相机", Pick(exif, "Model", "CameraModelName", "Make"));
            AddRow("镜头", Pick(exif, "LensModel", "Lens", "LensID"));
            var shot = string.Join(" · ", new[]
            {
                Pick(exif, "FocalLength"),
                FormatAperture(Pick(exif, "FNumber", "ApertureValue")),
                FormatShutter(Pick(exif, "ExposureTime", "ShutterSpeedValue")),
                FormatIso(Pick(exif, "ISO", "ISOSpeedRatings", "PhotographicSensitivity"))
            }.Where(v => !string.IsNullOrWhiteSpace(v)));
            AddRow("参数", shot);
            AddRow("时间", Pick(exif, "DateTimeOriginal", "CreateDate", "DateTime"));
        }
        if (exifChips.Children.Count == 0)
            exifChips.Children.Add(Text("未检测到常见拍摄 EXIF 参数", 11, 16, "#94A3B8"));
    }

    private void AddRow(string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("36,*"), ColumnSpacing = 8 };
        row.Children.Add(Text(label, 11, 16, "#64748B", 500));
        var val = Text(value.Trim(), 11, 16, "#1E293B", 600);
        val.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(val, 1);
        row.Children.Add(val);
        exifChips.Children.Add(new Border
        {
            Child = row, Background = StudioTheme.SubtleSurface, CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 5)
        });
    }

    private static string? Pick(IReadOnlyDictionary<string, string> map, params string[] keys)
    {
        foreach (var key in keys)
        {
            foreach (var pair in map)
                if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(pair.Value))
                    return pair.Value.Trim();
        }
        return null;
    }

    private static string? FormatAperture(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.StartsWith("f/", StringComparison.OrdinalIgnoreCase) || v.StartsWith("F", StringComparison.OrdinalIgnoreCase) ? v : $"f/{v}";
    private static string? FormatShutter(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Contains('s') ? v : $"{v}s";
    private static string? FormatIso(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.StartsWith("ISO", StringComparison.OrdinalIgnoreCase) ? v : $"ISO {v}";
}
