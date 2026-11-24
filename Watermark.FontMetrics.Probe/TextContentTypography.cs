using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;

internal static class TextContentTypography
{
    internal static object Measure(int firstWeight)
    {
        using var form = new TextContentEditor(new WMText
        {
            Exifs = [new() { Prefix = "文字参照", SeparatorAfter = " " }, new() { Key = "Model", Value = "CAMERA", SeparatorAfter = "" }]
        }, fontNames: []);
        var window = new Window { Width = 980, Height = 760, Content = form };
        window.Show();
        try
        {
            window.UpdateLayout();
            var labels = form.GetVisualDescendants().OfType<TextBlock>().ToLookup(label => label.Text);
            var samples = new[] { "取消", "完成", "编辑文字内容", "2 个内容片段", "实际效果", form.PreviewText, "LIVE PREVIEW", "照片信息", "常用", "制造商", "FUJIFILM" };
            var inputs = form.GetVisualDescendants().OfType<TextBox>().ToLookup(AutomationProperties.GetName);
            return new
            {
                firstWeight,
                typography = samples.ToDictionary(text => text, text => MeasureLabel(labels[text].First())),
                inputs = new[] { "自定义文字", "文字", "搜索照片信息" }.ToDictionary(name => name, name => MeasureInput(inputs[name].Single()))
            };
        }
        finally { window.Close(); }
    }

    private static object MeasureInput(TextBox input)
    {
        var visuals = input.GetVisualDescendants().ToArray();
        var placeholder = visuals.OfType<TextBlock>().SingleOrDefault(label => label.IsEffectivelyVisible && label.Text == input.Watermark);
        if (placeholder is not null) return MeasureLabel(placeholder);
        var presenter = visuals.OfType<TextPresenter>().Single();
        return MeasureLayout(presenter.TextLayout, presenter.FontSize, presenter.LineHeight, presenter.LetterSpacing, presenter.FontWeight);
    }

    private static object MeasureLabel(TextBlock label) =>
        MeasureLayout(label.TextLayout, label.FontSize, label.LineHeight, label.LetterSpacing, label.FontWeight);

    private static object MeasureLayout(TextLayout layout, double fontSize, double lineHeight, double letterSpacing, FontWeight weight) =>
        new
        {
            fontSize,
            lineHeight,
            letterSpacing,
            declaredWeight = (int)weight,
            advance = layout.WidthIncludingTrailingWhitespace,
            height = layout.Height,
            runs = layout.TextLines.SelectMany(line => line.TextRuns).OfType<ShapedTextRun>().Select(run => new
            {
                family = run.GlyphRun.GlyphTypeface.FamilyName,
                weight = (int)run.GlyphRun.GlyphTypeface.Weight,
                advance = run.Size.Width
            }).ToArray()
        };
}
