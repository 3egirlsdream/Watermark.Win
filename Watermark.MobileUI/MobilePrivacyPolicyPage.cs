using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>Native reader for the exact local policy asset used by the original iframe.</summary>
public sealed class MobilePrivacyPolicyPage : UserControl, IMobileSafeAreaAware, IMobileAsyncPage
{

    private readonly IWMExternalActionService external;
    private readonly Func<Task> returnAsync;
    private readonly Action<string, bool> notice;
    private readonly HashSet<Task> pending = [];
    private readonly Grid page = new() { RowDefinitions = new("Auto,*") };
    private readonly Border header;
    private readonly Border document;
    private Thickness safe;
    private bool disposed;
    public Task PendingAction { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public const string DocumentResource = "avares://Watermark.MobileUI/Assets/Legal/privacy-policy.html";
    private static readonly IBrush Ink = MobileVisuals.Brush("#172033"), Blue = MobileVisuals.Brush("#0D57C5");

    public MobilePrivacyPolicyPage(IWMExternalActionService external, Func<Task> returnAsync, Action<string, bool> notice)
    {
        this.external = external; this.returnAsync = returnAsync; this.notice = notice;
        Focusable = true; Background = MobileVisuals.Brush("#F7F9FC"); Foreground = Ink;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        var heading = new Grid { ColumnDefinitions = new("40,*"), ColumnSpacing = 12 };
        var back = MobileApplicationForms.Action("返回", "", foreground: MobileVisuals.Brush("#142038"));
        back.Width = back.Height = back.MinHeight = 40; back.Padding = new(0); back.CornerRadius = new(10); back.Content = MobileVisuals.Icon("arrow-left", 22, MobileVisuals.Brush("#142038"));
        back.Click += (_, _) => PendingAction = RunAsync(returnAsync); heading.Children.Add(back);
        var titles = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var kicker = Copy("PRIVACY POLICY", 10.08, MobileVisuals.Brush("#69758A"), FontWeight.Bold); kicker.LetterSpacing = 10.08 * .12; titles.Children.Add(kicker);
        titles.Children.Add(Copy("隐私政策", 17.6, MobileVisuals.Brush("#142038"), FontWeight.Bold)); Grid.SetColumn(titles, 1); heading.Children.Add(titles);
        header = new Border { Child = heading, MinHeight = 64, Padding = new(16, 10), Background = MobileVisuals.Brush("#F5FFFFFF"), BorderBrush = MobileVisuals.Brush("#17142038"), BorderThickness = new(0, 0, 0, 1) }; page.Children.Add(header);
        var body = new StackPanel();
        using (var stream = AssetLoader.Open(new Uri(DocumentResource)))
        using (var reader = new StreamReader(stream))
        {
            var html = reader.ReadToEnd(); var match = Regex.Match(html, @"<body\b[^>]*>([\s\S]*)</body>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success) throw new InvalidDataException("本地隐私政策缺少正文。");
            // This bundled document is XHTML apart from HTML's void br tag. Do not fetch or execute HTML.
            var markup = Regex.Replace(match.Groups[1].Value, @"<br\s*/?>", "<br />", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var root = XElement.Parse("<body>" + markup + "</body>", LoadOptions.PreserveWhitespace);
            double previousBottom = 0;
            foreach (var element in root.Elements())
            {
                var block = Block(element); var margin = block.Margin;
                block.Margin = new(margin.Left, Math.Max(0, margin.Top - previousBottom), margin.Right, margin.Bottom);
                previousBottom = margin.Bottom; body.Children.Add(block);
            }
        }
        document = new Border { Child = body, MaxWidth = 860, Padding = new(22, 28, 22, 52), HorizontalAlignment = HorizontalAlignment.Stretch };
        TextElement.SetFontFamily(document, new FontFamily("SF Pro Text,PingFang SC,Microsoft YaHei,sans-serif"));
        var scroll = MobileScrollPhysics.Attach(new ScrollViewer { Content = document, Background = Brushes.White, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
        AutomationProperties.SetName(scroll, "水印相框软件隐私政策"); Grid.SetRow(scroll, 1); page.Children.Add(scroll); Content = page;
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; PendingAction = RunAsync(returnAsync); } };
    }
    private Control Block(XElement element)
    {
        var name = element.Name.LocalName;
        if (name == "table") return Table(element);
        if (name == "div" && (string?)element.Attribute("class") == "notice")
            return new Border { Child = Paragraph(element, 15.36), Background = MobileVisuals.Brush("#F1F7FF"), BorderBrush = MobileVisuals.Brush("#D9E8FF"), BorderThickness = new(1), CornerRadius = new(12), Padding = new(16, 14), Margin = new(0, 20) };
        var block = name switch
        {
            "h1" => Paragraph(element, 24.8, FontWeight.Bold), "h2" => Paragraph(element, 17.6, FontWeight.Bold),
            "h3" => Paragraph(element, 16, FontWeight.Bold), "p" => Paragraph(element, 15.36),
            _ => throw new InvalidDataException("不支持的本地政策段落：" + name)
        };
        block.LineHeight = name == "h1" ? 33.48 : block.FontSize * 1.78;
        block.Margin = name switch { "h1" => new(0), "h2" => new(0, 30, 0, 10), "h3" => new(0, 20, 0, 7), _ => new(0, 15.36) };
        if ((string?)element.Attribute("class") == "meta") { block.Foreground = MobileVisuals.Brush("#657186"); block.Margin = new(0, 8, 0, 24); }
        return block;
    }
    private TextBlock Paragraph(XElement element, double size, FontWeight? weight = null)
    {
        var block = new SelectableTextBlock { FontSize = size, Foreground = Ink, FontWeight = weight ?? FontWeight.Normal, TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.78 };
        AddInlines(block.Inlines!, element.Nodes(), block); AutomationProperties.SetName(block, Plain(element.Nodes())); return block;
    }
    private static string Plain(IEnumerable<XNode> nodes) => string.Concat(nodes.Select(node => node is XText text ? Regex.Replace(text.Value, @"\s+", " ") : node is XElement element ? element.Name.LocalName == "br" ? "\n" : Plain(element.Nodes()) : ""));
    private void AddInlines(InlineCollection inlines, IEnumerable<XNode> nodes, TextBlock paragraph)
    {
        foreach (var node in nodes)
        {
            if (node is XText text) { inlines.Add(new Run(Regex.Replace(text.Value, @"\s+", " "))); continue; }
            if (node is not XElement element) continue;
            switch (element.Name.LocalName)
            {
                case "br": inlines.Add(new LineBreak()); break;
                case "strong":
                    var strong = new Span { FontWeight = FontWeight.Bold, Foreground = Blue }; AddInlines(strong.Inlines, element.Nodes(), paragraph); inlines.Add(strong); break;
                case "a":
                    var target = (string?)element.Attribute("href") ?? "";
                    if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http" or "mailto")) throw new InvalidDataException("本地政策包含不支持的链接。");
                    var link = MobileApplicationForms.Action(element.Value, "", foreground: Blue); var label = Copy(element.Value, 15.36, Blue); link.Content = label; link.MinHeight = 0; link.Padding = new(0); link.CornerRadius = new(0); link.VerticalAlignment = VerticalAlignment.Center;
                    label.TextDecorations = TextDecorations.Underline; AutomationProperties.SetHelpText(link, target);
                    label.SizeChanged += (_, _) => AlignBaseline(); link.SizeChanged += (_, _) => AlignBaseline();
                    void AlignBaseline()
                    {
                        if (disposed || label.TextLayout.TextLines.Count == 0 || label.TranslatePoint(new Point(0, label.TextLayout.TextLines[0].Baseline), link) is not { } baseline) return;
                        // An embedded control defaults to its bottom edge; use the label's actual text baseline.
                        var offset = baseline.Y;
                        if (Math.Abs(TextBlock.GetBaselineOffset(link) - offset) < .01) return;
                        TextBlock.SetBaselineOffset(link, offset); paragraph.InvalidateMeasure();
                    }
                    link.Click += (_, _) => PendingAction = RunAsync(() => external.OpenUrlAsync(target)); inlines.Add(new InlineUIContainer(link)); break;
                default: throw new InvalidDataException("不支持的本地政策行内元素：" + element.Name.LocalName);
            }
        }
    }
    private Control Table(XElement element)
    {
        var rows = element.Elements().SelectMany(section => section.Elements("tr")).ToArray();
        var count = rows.First().Elements().Count(); var table = new Grid { ColumnDefinitions = new(string.Join(',', Enumerable.Repeat("*", count))), Margin = new(0, 12) };
        for (var row = 0; row < rows.Length; row++)
        {
            table.RowDefinitions.Add(new(GridLength.Auto)); var column = 0;
            foreach (var cell in rows[row].Elements())
            {
                var isHeading = cell.Name.LocalName == "th";
                var border = new Border { Child = Paragraph(cell, 14.4, isHeading ? FontWeight.Bold : FontWeight.Normal), Padding = new(9), Background = isHeading ? MobileVisuals.Brush("#F6F8FB") : Brushes.Transparent, BorderBrush = MobileVisuals.Brush("#DCE2EB"), BorderThickness = new(column == 0 ? 1 : 0, row == 0 ? 1 : 0, 1, 1) };
                Grid.SetColumn(border, column++); Grid.SetRow(border, row); table.Children.Add(border);
            }
        }
        return table;
    }
    private Task RunAsync(Func<Task> action)
    {
        if (disposed) return Task.CompletedTask;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); pending.Add(completion.Task); _ = Execute(); return completion.Task;
        async Task Execute()
        {
            try { await action(); }
            catch (Exception ex) { if (!disposed) notice(ex.Message, true); }
            finally { pending.Remove(completion.Task); completion.TrySetResult(); }
        }
    }
    private static TextBlock Copy(string text, double size, IBrush? brush = null, FontWeight? weight = null) => new() { Text = text, FontSize = size, Foreground = brush ?? Ink, FontWeight = weight ?? FontWeight.Normal, TextWrapping = TextWrapping.Wrap };
    public void ApplySafeArea(Thickness padding) { safe = padding; Padding = new(safe.Left, safe.Top, safe.Right, 0); document.Padding = new(22, 28, 22, 52 + safe.Bottom); }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        PendingDisposal = Task.WhenAll(pending.ToArray());
    }
}
