using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TextContentEditor
{
    private readonly Border composerSurface;
    private TextBlock? segmentTitle;

    private Control DesktopPhotoSource(IEnumerable<(string Value, string Label)> options)
    {
        var source = CreateChoice("照片来源", BoundContainerId, options, id => BoundContainerId = id,
            persistent: true, preserveTriggerWidth: true);
        source.MinWidth = 150;
        source.HorizontalAlignment = HorizontalAlignment.Right;
        source.VerticalAlignment = VerticalAlignment.Center;
        var icon = new PhosphorIcon("image") { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(icon, Brush("#68768A"));
        var caption = DesktopCopy("照片来源", 10, 15, "#526074", 700);
        var detail = DesktopCopy("选择读取元数据的图片容器", 8, 12, "#929DAB");
        var label = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { icon, new StackPanel { Spacing = 1, Children = { caption, detail } } }
        };
        var row = new Grid { ColumnDefinitions = new("52*,48*"), Children = { label } };
        row.ColumnDefinitions[1].MinWidth = source.MinWidth;
        Grid.SetColumn(source, 1);
        row.Children.Add(source);
        desktopSourceRow = new Border
        {
            Child = row, MinHeight = 42, Padding = new(9, 6), Margin = new(0, 2, 0, 0),
            Background = Brush("#F0F3F6"), CornerRadius = new(8)
        };
        AutomationProperties.SetAutomationId(desktopSourceRow, "text-composer-source-row");
        AutomationProperties.SetAutomationId(label, "text-composer-source-label");
        return desktopSourceRow;
    }

    private static string SegmentValue(WMExifConfigInfo entry)
    {
        var value = WMTextContentPreview.ResolveEntry(entry);
        if (entry.Prefix is { Length: > 0 } prefix && value.StartsWith(prefix, StringComparison.Ordinal))
            value = value[prefix.Length..];
        if (entry.Suffix is { Length: > 0 } suffix && value.EndsWith(suffix, StringComparison.Ordinal))
            value = value[..^suffix.Length];
        return string.IsNullOrWhiteSpace(value) ? "无示例数据" : value;
    }

    private static string SegmentTitle(WMExifConfigInfo entry)
    {
        if (IsBreak(entry)) return "换行";
        if (!IsLiteral(entry)) return $"{WMTextContentFields.Name(entry.Key)} · {SegmentValue(entry)}";
        return string.IsNullOrWhiteSpace(entry.Prefix) ? "空文字" : entry.Prefix;
    }

    private Button ComposerCommand(string name, string icon, Action action, bool accent = false)
    {
        if (mobileStyle) return Command(name, icon, action);

        var color = accent ? "#105FAE" : "#4D5B6E";
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(new PhosphorIcon(icon) { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center });
        var caption = DesktopCopy(name, 10, 15, color, 700);
        caption.FontFamily = NativeCssSystemFonts.Resolve(caption.FontFamily, caption.FontWeight);
        content.Children.Add(caption);
        var button = FieldCommand(name, content, action);
        button.MinHeight = 32;
        button.Padding = new(10, 0);
        button.BorderThickness = new(1);
        button.Foreground = Brush(color);
        var background = Brush(accent ? "#F7FBFF" : "#FFFFFF");
        var border = Brush(accent ? "#B9D5F1" : "#D1D9E2");
        button.Background = background;
        button.BorderBrush = border;
        button.PointerEntered += (_, _) => { button.Background = Brush("#F7F9FB"); button.BorderBrush = Brush("#B8C3D0"); };
        button.PointerExited += (_, _) => { button.Background = background; button.BorderBrush = border; };
        return button;
    }

    private Control DesktopEmptyComposer()
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        content.Children.Add(new PhosphorIcon("text-t") { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new StackPanel
        {
            Spacing = 2,
            Children = { DesktopCopy("输入自定义文字", 11, 16.5, "#4F5E70", 700), DesktopCopy("或从右侧插入照片信息", 9, 13.5, "#98A2B0") }
        });
        var button = FieldCommand("输入自定义文字", content, AddLiteral);
        button.MinHeight = 94;
        button.Background = Brush("#FBFCFD");
        button.Foreground = Brush("#718094");
        button.BorderBrush = Brushes.Transparent;
        button.BorderThickness = new(1);
        button.CornerRadius = new(8);
        AutomationProperties.SetAutomationId(button, "text-composer-empty");
        var outline = new Rectangle
        {
            Stroke = Brush("#D4DCE5"), StrokeThickness = 1, StrokeDashArray = [3, 2],
            RadiusX = 8, RadiusY = 8, IsHitTestVisible = false
        };
        return new Grid { Children = { button, outline } };
    }

    private void ConfigureDesktopLiteral(TextBox input)
    {
        input.Classes.Add("text-composer-literal");
        input.MinHeight = input.Height = 30;
        input.MinWidth = 44;
        input.MaxWidth = double.PositiveInfinity;
        input.Padding = new(5, 0);
        input.BorderThickness = new(1);
        input.CornerRadius = new(6);
        ApplyDesktopInputFont(input);
        input.LineHeight = 18;
        input.Foreground = Brush("#2F3B4C");
        UpdateDesktopLiteralWidth(input);
        ResizeComposerToken(input);
    }

    private static void UpdateDesktopLiteralWidth(TextBox input) =>
        input.Width = Math.Max(44, Math.Clamp(input.Text?.Length ?? 0, 2, 32) * 12 + 18);

    private Button DesktopToken(WMExifConfigInfo entry)
    {
        Button? button = null;
        var isBreak = IsBreak(entry);
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        content.Children.Add(new PhosphorIcon(isBreak ? "arrow-right" : "database")
        {
            Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center
        });
        var label = DesktopCopy(isBreak ? "换行" : WMTextContentFields.Name(entry.Key), 10, 15,
            isBreak ? "#718094" : "#28628F", 660);
        label.FontFamily = NativeCssSystemFonts.Resolve(label.FontFamily, label.FontWeight);
        content.Children.Add(label);
        if (!isBreak)
        {
            var value = DesktopCopy(SegmentValue(entry), 10, 15, "#21619C", 790);
            value.FontFamily = NativeCssSystemFonts.Resolve(value.FontFamily, value.FontWeight);
            value.MaxWidth = 180;
            value.TextTrimming = TextTrimming.CharacterEllipsis;
            content.Children.Add(value);
        }
        button = FieldCommand(TokenText(entry), content, () =>
        {
            if (tokens.TryGetValue(entry, out var token) && ReferenceEquals(button, token)) Select(entry);
        });
        button.MinHeight = 30;
        button.Classes.Remove("text-editor-command");
        button.Classes.Add("text-composer-token");
        if (isBreak) button.Classes.Add("line-break");
        button.ClearValue(Button.BackgroundProperty);
        button.Padding = new(7, 0, 8, 0);
        button.BorderThickness = new(1);
        button.Foreground = Brush(isBreak ? "#718094" : "#28628F");
        AutomationProperties.SetAutomationId(button, "text-composer-token");
        ResizeComposerToken(button);
        return button;
    }

    private void RefreshDesktopToken(WMExifConfigInfo entry, Control token, bool active)
    {
        token.Classes.Set("selected", active);
        if (token is TextBox input)
        {
            if (input.Text != entry.Prefix) input.Text = entry.Prefix ?? "";
            UpdateDesktopLiteralWidth(input);
        }
        else if (token is Button { Content: StackPanel content })
        {
            if (!IsBreak(entry) && content.Children.Last() is TextBlock value) value.Text = SegmentValue(entry);
        }
    }

    private Control DesktopSegmentHeading(WMExifConfigInfo entry, long version)
    {
        var heading = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        var title = new Grid { ColumnDefinitions = new("30,*"), ColumnSpacing = 8 };
        var literal = IsLiteral(entry);
        var icon = new PhosphorIcon(literal ? "text-t" : "database") { Width = 15, Height = 15 };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(icon, Brush(literal ? "#677487" : "#2B70AE"));
        var tile = new Border
        {
            Child = icon, Width = 30, Height = 30, CornerRadius = new(7), BorderThickness = new(1),
            Background = Brush(literal ? "#F1F3F6" : "#EDF5FF"), BorderBrush = Brush(literal ? "#DCE2E9" : "#BDD7EF"),
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(tile, "text-segment-icon");
        title.Children.Add(tile);
        segmentTitle = DesktopCopy(SegmentTitle(entry), 11, 16.5, "#354356", 760);
        segmentTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        segmentTitle.MaxWidth = 360;
        AutomationProperties.SetAutomationId(segmentTitle, "text-segment-title");
        var labels = new StackPanel
        {
            Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
            Children = { segmentTitle, DesktopCopy(IsBreak(entry) ? "布局控制" : literal ? "自定义文字" : "照片信息", 8, 12, "#939DAB") }
        };
        Grid.SetColumn(labels, 1);
        title.Children.Add(labels);
        heading.Children.Add(title);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var index = entries.IndexOf(entry);
        actions.Children.Add(ActionButton("上移片段", "arrow-up", index > 0, () => Move(-1)));
        actions.Children.Add(ActionButton("下移片段", "arrow-down", index < entries.Count - 1, () => Move(1)));
        actions.Children.Add(ActionButton("删除片段", "trash", true, Remove));
        Grid.SetColumn(actions, 1);
        heading.Children.Add(actions);
        AutomationProperties.SetAutomationId(heading, "text-segment-heading");
        return heading;

        Button ActionButton(string name, string glyph, bool enabled, Action action)
        {
            var button = FieldCommand(name, new PhosphorIcon(glyph) { Width = 14, Height = 14 }, () =>
            {
                if (settingsVersion == version && ReferenceEquals(selected, entry)) action();
            });
            button.Width = button.Height = 28;
            button.IsEnabled = enabled;
            button.Opacity = enabled ? 1 : .35;
            StyleSegmentAction(button, danger: glyph == "trash");
            return button;
        }
    }

    private static void StyleSegmentAction(Button button, bool danger = false)
    {
        button.Background = Brush("#F4F6F8");
        button.Foreground = Brush("#718095");
        button.CornerRadius = new(6);
        button.Classes.Add("text-segment-action");
        button.PointerEntered += (_, _) =>
        {
            button.Background = Brush(danger ? "#FFF0ED" : "#E9EDF2");
            button.Foreground = Brush(danger ? "#B34837" : "#415166");
        };
        button.PointerExited += (_, _) =>
        {
            button.Background = Brush("#F4F6F8");
            button.Foreground = Brush("#718095");
        };
    }

    private static Control DesktopBreakNote()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
        var icon = new PhosphorIcon("arrow-right") { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(icon, Brush("#68768A"));
        row.Children.Add(icon);
        row.Children.Add(new StackPanel
        {
            Spacing = 2,
            Children = { DesktopCopy("强制换行", 10, 15, "#49576A", 700), DesktopCopy("后面的内容会从新的一行开始。", 9, 13.5, "#68768A") }
        });
        var note = new Border { Child = row, CornerRadius = new(8), Background = Brush("#F5F7F9"), Padding = new(10) };
        AutomationProperties.SetAutomationId(note, "text-segment-break-note");
        return note;
    }
}
