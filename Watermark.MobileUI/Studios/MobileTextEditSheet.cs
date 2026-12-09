using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Studios;

public sealed class MobileTextEditSheet : UserControl
{
    private static readonly Regex TokenPattern = new(@"〔([^〕]+)·([0-9]+)〕", RegexOptions.CultureInvariant);
    private readonly List<WMExifConfigInfo> original;
    private readonly List<WMExifConfigInfo> fields = [];
    private readonly IReadOnlyDictionary<string, string>? exif;
    private readonly string initialText;
    private readonly TextBlock preview;

    public MobileTextEditSheet(WMText text, IReadOnlyDictionary<string, string>? exif = null)
    {
        this.exif = exif;
        original = (text.Exifs ?? []).Select(WMTextContentFields.CloneEntry).ToList();
        var builder = new StringBuilder();
        for (var i = 0; i < original.Count; i++)
        {
            var entry = original[i];
            builder.Append(string.IsNullOrEmpty(entry.Key) ? entry.Prefix + entry.Suffix : AddToken(entry));
            if (i + 1 < original.Count) builder.Append(entry.SeparatorAfter ?? " ");
        }
        initialText = builder.ToString();
        Input = new TextBox { Text = initialText, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 100,
            MaxHeight = 180, Watermark = "输入文字" };
        AutomationProperties.SetName(Input, "水印文字");
        preview = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = MobileVisuals.Muted, MaxHeight = 68 };
        Input.TextChanged += (_, _) => RefreshPreview();

        var quick = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var (key, label) in QuickFields)
            quick.Children.Add(Button(label, () => InsertField(key)));
        var bar = new ScrollViewer { Content = quick, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var buttons = new Grid { ColumnDefinitions = new("*,1.35*"), ColumnSpacing = 10, Margin = new Thickness(0, 6, 0, 0) };
        var cancel = Button("取消", () => Cancelled?.Invoke());
        var confirm = Button("确认", () => Completed?.Invoke(ReadEntries()), primary: true);
        cancel.HorizontalAlignment = confirm.HorizontalAlignment = HorizontalAlignment.Stretch;
        cancel.MinHeight = confirm.MinHeight = 48;
        cancel.CornerRadius = confirm.CornerRadius = new(14);
        buttons.Children.Add(cancel);
        Grid.SetColumn(confirm, 1);
        buttons.Children.Add(confirm);
        var heading = new TextBlock { Text = "编辑文字", FontSize = 18, FontWeight = FontWeight.SemiBold };
        heading.Bind(TextBlock.ForegroundProperty, new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("TextPrimaryBrush"));
        preview.Bind(TextBlock.ForegroundProperty, new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("TextMutedBrush"));
        var previewCard = new Border { Child = preview, CornerRadius = new(12), Padding = new(12, 10) };
        previewCard.Bind(Border.BackgroundProperty, new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("SurfaceBrush"));
        var closeBtn = Gallery.MobileGalleryUi.CloseCircleButton("关闭文字编辑", () => Cancelled?.Invoke());
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        var header = Gallery.MobileGalleryUi.Bar(new Border { Width = 44 }, heading, closeBtn, 44);
        Content = new StackPanel
        {
            Margin = new Thickness(16, 2, 16, 18), Spacing = 12,
            Children = { header, Input, bar, previewCard, buttons }
        };
        RefreshPreview();
    }

    private static readonly (string Key, string Label)[] QuickFields =
    [
        ("Make", "相机品牌"), ("Model", "相机型号"), ("LensModel", "镜头"),
        ("FocalLengthIn35mmFilm", "焦距"), ("FNumber", "光圈"), ("ExposureTime", "快门"),
        ("ISOSpeedRatings", "ISO"), ("DateTimeOriginal", "拍摄日期")
    ];

    public TextBox Input { get; }
    public event Action<IReadOnlyList<WMExifConfigInfo>>? Completed;
    public event Action? Cancelled;

    public void InsertField(string key)
    {
        if (!QuickFields.Any(field => field.Key == key)) throw new ArgumentException("未知的 EXIF 字段。", nameof(key));
        var token = AddToken(new WMExifConfigInfo { Key = key, SeparatorAfter = "" });
        var text = Input.Text ?? "";
        var start = Math.Clamp(Math.Min(Input.SelectionStart, Input.SelectionEnd), 0, text.Length);
        var end = Math.Clamp(Math.Max(Input.SelectionStart, Input.SelectionEnd), start, text.Length);
        token = (start > 0 && !char.IsWhiteSpace(text[start - 1]) ? " " : "") + token
            + (end < text.Length && !char.IsWhiteSpace(text[end]) ? " " : "");
        Input.Text = text[..start] + token + text[end..];
        Input.CaretIndex = start + token.Length;
        Input.SelectionStart = Input.SelectionEnd = Input.CaretIndex;
    }

    public IReadOnlyList<WMExifConfigInfo> ReadEntries()
    {
        var text = Input.Text ?? "";
        if (text == initialText) return original.Select(WMTextContentFields.CloneEntry).ToArray();

        var result = new List<WMExifConfigInfo>();
        var start = 0;
        foreach (Match match in TokenPattern.Matches(text))
        {
            if (!int.TryParse(match.Groups[2].Value, out var index) || index < 1 || index > fields.Count
                || match.Value != FormatToken(fields[index - 1], index)) continue;
            AddLiteral(text[start..match.Index]);
            var field = WMTextContentFields.CloneEntry(fields[index - 1]);
            field.SeparatorAfter = "";
            result.Add(field);
            start = match.Index + match.Length;
        }
        AddLiteral(text[start..]);
        return result;

        void AddLiteral(string value)
        {
            if (value.Length == 0) return;
            var legacy = original.FirstOrDefault(entry => string.IsNullOrEmpty(entry.Key) && entry.Prefix + entry.Suffix == value);
            var entry = legacy is null ? new WMExifConfigInfo { Prefix = value } : WMTextContentFields.CloneEntry(legacy);
            entry.SeparatorAfter = "";
            result.Add(entry);
        }
    }

    private string AddToken(WMExifConfigInfo entry)
    {
        fields.Add(WMTextContentFields.CloneEntry(entry));
        return FormatToken(entry, fields.Count);
    }

    private static string FormatToken(WMExifConfigInfo entry, int index) => $"〔{WMTextContentFields.Name(entry.Key)}·{index}〕";
    private void RefreshPreview() => preview.Text = WMTextContentPreview.Resolve(ReadEntries(), exif);

    private static Button Button(string label, Action action, bool primary = false)
    {
        var text = new TextBlock
        {
            Text = label, FontSize = 13.5, FontWeight = FontWeight.SemiBold,
            Foreground = primary ? Brushes.White : MobileVisuals.Primary,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var button = MobileMotion.SurfaceButton(MobileVisuals.Button(label, text));
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Padding = new(14, 0);
        button.CornerRadius = new(12);
        button.Background = primary ? MobileVisuals.Primary : MobileVisuals.PrimarySoft;
        button.Click += (_, _) => action();
        return button;
    }
}
