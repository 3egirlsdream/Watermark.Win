using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TextContentEditor
{
    private Grid? desktopSettingsValues;
    private Border? desktopSettingsCard;
    private DesktopFontStyleGrid? desktopStyles;

    private void RenderSettings()
    {
        settingsVersion++;
        desktopSettingsValues = null;
        desktopSettingsCard = null;
        desktopStyles = null;
        segmentTitle = null;
        segmentExample = null;
        foreach(var choice in settingChoices) choice.IsDropDownOpen=false; settingChoices.Clear();
        foreach (var field in settingEditors) field.Dispose(); settingEditors.Clear(); settingErrors.Clear();
        settings.Children.Clear(); if (selected is not { } entry) return;
        var panel = new StackPanel { Spacing = 12 };
        if (!mobileStyle) panel.Children.Add(DesktopSegmentHeading(entry, settingsVersion));
        else
        {
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        heading.Children.Add(Heading(IsBreak(entry) ? "换行" : IsLiteral(entry) ? "自定义文字" : WMTextContentFields.Name(entry.Key), IsLiteral(entry) ? "自定义文字" : "照片信息"));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var up = Command("上移片段", "arrow-up", () => Move(-1)); up.IsEnabled = entries.IndexOf(entry) > 0;
        var down = Command("下移片段", "arrow-down", () => Move(1)); down.IsEnabled = entries.IndexOf(entry) < entries.Count - 1;
        var remove = Command("删除片段", "trash", Remove); remove.Foreground = Brush("#B34434");
        foreach (var button in new[] { up, down, remove }) { button.Width = 28; ((StackPanel)button.Content!).Children.RemoveAt(1); actions.Children.Add(button); }
        Grid.SetColumn(actions, 1); heading.Children.Add(actions); panel.Children.Add(heading);
        }
        if (IsBreak(entry)) panel.Children.Add(mobileStyle ? Caption("后面的内容会从新的一行开始。", 11, "#7B8798") : DesktopBreakNote());
        else
        {
            var literal = IsLiteral(entry);
            var columns = mobileStyle || literal ? 2 : 3;
            var values = new Grid
            {
                ColumnDefinitions = new(mobileStyle ? "*,*" : literal ? "2*,*" : "*,*,*"),
                ColumnSpacing = mobileStyle ? 10 : 9,
                RowSpacing = mobileStyle ? 12 : 9
            };
            if (!mobileStyle && literal) values.ColumnDefinitions[1].MinWidth = 150;
            AutomationProperties.SetAutomationId(values, "text-segment-fields");
            var items = new List<Control>();
            if (literal) items.Add(TextField("文字", entry.Prefix, value => entry.Prefix = value, placeholder: "输入自定义文字"));
            else
            {
                var sample = WMTextContentFields.CloneEntry(entry); sample.Prefix = sample.Suffix = "";
                items.Add(TextField("示例值", mobileStyle ? WMTextContentPreview.ResolveEntry(sample) : SegmentValue(entry), _ => { }, true));
                items.Add(TextField("前缀", entry.Prefix, value => entry.Prefix = value, placeholder: "例如 f/"));
                items.Add(TextField("后缀", entry.Suffix, value => entry.Suffix = value, placeholder: "例如 mm"));
            }
            var separatorMode=entry.SeparatorAfter=="\n"?"line":entry.SeparatorAfter==""?"none":"space";
            items.Add(Choice("片段后", separatorMode, new[] { ("space", "自动空格"), ("none", "紧密连接"), ("line", "换行") }, value => { entry.SeparatorAfter=value switch{"line"=>"\n","none"=>"",_=>" "}; RebuildComposer(); }));
            if (!IsLiteral(entry))
            {
                items.Add(Choice("无数据时", string.IsNullOrWhiteSpace(entry.EmptyValueFallback) ? "hide" : "fallback",
                    new[] { ("hide", "隐藏整个片段"), ("fallback", "显示替代文字") }, value => { entry.EmptyValueFallback = value == "hide" ? "" : "—"; RenderSettings(); }));
                if (!string.IsNullOrWhiteSpace(entry.EmptyValueFallback)) items.Add(TextField("替代文字", entry.EmptyValueFallback, value => entry.EmptyValueFallback = value, placeholder: "例如 —"));
                var raw = ExifHelper.DefaultMeta.GetValueOrDefault(entry.Key) ?? entry.Value ?? "";
                if (DateTime.TryParse(raw, out _) || mobileStyle && entry.Key.Contains("Date", StringComparison.OrdinalIgnoreCase))
                {
                    items.Add(Choice("日期格式", entry.DateTimeFormat, new[] { ("yyyy.MM.dd", "2026.07.25"), ("yyyy-MM-dd", "2026-07-25"), ("yyyy年MM月dd日", "2026年07月25日"),
                        ("yyyy.MM.dd HH:mm", "2026.07.25 20:30"), ("yyyy-MM-dd HH:mm:ss", "保留完整时间") }, value => entry.DateTimeFormat = value));
                    if (mobileStyle) items.Add(Switch("干支日期", entry.GanZhi, value => entry.GanZhi = value));
                }
                var location = raw.Split(',');
                if (location.Length == 2 && decimal.TryParse(location[0], out _) && decimal.TryParse(location[1], out _))
                    items.Add(Choice("位置显示", entry.LocationType, new[] { (-1, "原始经纬度"), (0, "完整地址"), (1, "国家、省、市、区"), (2, "国家"), (3, "省份"), (4, "城市"), (5, "区县"), (6, "省份 · 城市") }, value => entry.LocationType = value));
                items.Add(Choice("大小写", entry.ToUpper ? "upper" : entry.ToLower ? "lower" : "original", new[] { ("original", "保持原样"), ("upper", "全部大写"), ("lower", "全部小写") },
                    value => { entry.ToUpper = value == "upper"; entry.ToLower = value == "lower"; }));
                items.Add(TextField("清理字符", entry.RemoveString, value => entry.RemoveString = value, placeholder: "多个字符用分号分隔"));
            }
            for (var index = 0; index < items.Count; index++)
            {
                if (index % columns == 0) values.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                Grid.SetRow(items[index], index / columns); Grid.SetColumn(items[index], index % columns); values.Children.Add(items[index]);
            }
            panel.Children.Add(values);
            if (!mobileStyle) desktopSettingsValues = values;
            if (!IsLiteral(entry))
            {
                if (!mobileStyle) { BuildDesktopStyles(panel, entry); }
                else
                {
                panel.Children.Add(Command("片段样式覆盖", "text-aa", () => { showStyles = !showStyles; RenderSettings(); }));
                if (showStyles)
                {
                    BuildStyle(panel, "字段值", entry.ValueStyle); BuildStyle(panel, "前缀", entry.PrefixStyle); BuildStyle(panel, "后缀", entry.SuffixStyle);
                }
                }
            }
        }
        var card = Card(panel, mobileStyle ? 16 : 13);
        if (!mobileStyle)
        {
            card.CornerRadius = new(10);
            desktopSettingsCard = card;
            if (compactDesktop) ArrangeDesktopSettings();
        }
        AutomationProperties.SetAutomationId(card, "text-segment-card");
        settings.Children.Add(card);
    }

    private void BuildDesktopStyles(StackPanel parent, WMExifConfigInfo entry)
    {
        var version = settingsVersion;
        var section = new StackPanel { Spacing = 0 };
        var caption = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        caption.Children.Add(new PhosphorIcon("text-aa") { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center });
        caption.Children.Add(new NativeCssTextBlock { Text = "片段样式覆盖", FontFamily = DesktopColorTypography.Family, FontSize = 10, FontWeight = FontWeight.Bold, LineHeight = 15, VerticalAlignment = VerticalAlignment.Center });
        var content = new Grid { ColumnDefinitions = new("*,14") }; content.Children.Add(caption);
        var chevron = new PhosphorIcon(showStyles ? "caret-up" : "caret-down") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(chevron, 1); content.Children.Add(chevron);
        var toggle = new Button { Content = content, Padding = new(8, 0), CornerRadius = new(6), BorderThickness = new(0), MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, Classes = { "color-action" } };
        toggle.Styles.Add(new global::Avalonia.Styling.Style(s => s.OfType<Button>()) { Setters = { new Setter(Button.BackgroundProperty, Brushes.Transparent), new Setter(Button.ForegroundProperty, Brush("#667488")) } });
        toggle.Styles.Add(new global::Avalonia.Styling.Style(s => s.OfType<Button>().Class(":pointerover")) { Setters = { new Setter(Button.BackgroundProperty, Brush("#F1F5F9")), new Setter(Button.ForegroundProperty, Brush("#3F5065")) } });
        toggle.Styles.Add(new global::Avalonia.Styling.Style(s => s.OfType<Button>().Class(":pressed")) { Setters = { new Setter(Button.BackgroundProperty, Brush("#E6ECF2")), new Setter(Button.ForegroundProperty, Brush("#334155")) } });
        AutomationProperties.SetName(toggle, "片段样式覆盖");
        toggle.Click += (_, _) => { if (!disposed && version == settingsVersion && ReferenceEquals(entry, selected) && toggle.IsEffectivelyEnabled && toggle.IsAttachedToVisualTree()) { showStyles = !showStyles; RenderSettings(); } };
        section.Children.Add(toggle);
        if (showStyles)
        {
            var compact = compactDesktop;
            var grid = new DesktopFontStyleGrid { CompactLayout = compact, Margin = new(0, 8, 0, 0) };
            desktopStyles = grid;
            foreach (var (name, style) in new[] { ("字段值", entry.ValueStyle), ("前缀", entry.PrefixStyle), ("后缀", entry.SuffixStyle) })
            {
                var card = new DesktopFontStyleEditor(name, style, fonts, () => !disposed && version == settingsVersion && ReferenceEquals(entry, selected), Changed, compact, desktopChoices!.Track);
                settingEditors.Add(card); grid.Children.Add(card);
            }
            section.Children.Add(grid);
        }
        parent.Children.Add(new Border { Child = section, Padding = new(0, 8, 0, 0), BorderBrush = Brush("#E7EBF0"), BorderThickness = new(0, 1, 0, 0) });
    }

    private void ArrangeDesktopSettings()
    {
        var compact = compactDesktop;
        if (desktopSettingsCard is not null) desktopSettingsCard.Padding = new(compact ? 12 : 13);
        if (segmentTitle is not null) segmentTitle.MaxWidth = compact ? 190 : 360;
        if (desktopStyles is not null) desktopStyles.CompactLayout = compact;
        foreach (var card in settingEditors.OfType<DesktopFontStyleEditor>()) card.CompactLayout = compact;
        if (desktopSettingsValues is not { } values || selected is not { } entry) return;
        var literal = IsLiteral(entry);
        var columns = compact ? 1 : literal ? 2 : 3;
        values.ColumnDefinitions = new(compact ? "*" : literal ? "2*,*" : "*,*,*");
        if (!compact && literal) values.ColumnDefinitions[1].MinWidth = 150;
        values.RowDefinitions.Clear();
        for (var index = 0; index < values.Children.Count; index++)
        {
            var item = values.Children[index];
            if (index % columns == 0) values.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(item, index / columns);
            Grid.SetColumn(item, index % columns);
            if (item is StackPanel { Children: [_, Grid { Children: [TextBox input, _] }] })
            {
                input.Height = input.MinHeight = compact ? 42 : 32;
                input.FontSize = compact ? 12 : 10;
                input.LineHeight = compact ? 18 : 15;
            }
        }
        foreach (var choice in settingChoices) choice.TouchStyle = compact;
    }

    private void Changed()
    {
        if (disposed) return;
        try
        {
            RefreshTokens(); UpdatePreview();
            if (!mobileStyle && selected is { } entry)
            {
                if (segmentTitle is not null) segmentTitle.Text = SegmentTitle(entry);
                if (segmentExample is not null) segmentExample.Text = SegmentValue(entry);
            }
        }
        catch (Exception ex) { toast.Show(ex.Message, true); }
    }
    private TextBox? segmentExample;
    private Control TextField(string label, string? value, Action<string> set, bool readOnly = false, string? placeholder = null)
    {
        var row = SettingsField(label);
        var input = new TextBox { Text = value ?? "", MinHeight = mobileStyle ? 40 : 32, FontSize = 12, Padding = new Thickness(8, 0), VerticalContentAlignment = VerticalAlignment.Center, IsReadOnly = readOnly };
        AutomationProperties.SetName(input, label);
        if (!mobileStyle)
        {
            input.Classes.Add("text-segment-setting");
            input.Height = 32;
            input.MinWidth = 0;
            input.FontSize = 10;
            input.LineHeight = 15;
            ApplyDesktopInputFont(input);
            input.Background = Brush("#FBFCFD");
            input.BorderBrush = Brush("#D3DBE4");
            input.BorderThickness = new(1);
            input.CornerRadius = new(6);
            input.Foreground = Brush(readOnly ? "#758195" : "#38475A");
            input.Watermark = placeholder;
            if (readOnly) segmentExample = input;
        }
        var version = settingsVersion;
        if (!readOnly) input.PropertyChanged += (_, change) =>
        {
            if (!disposed && settingsVersion == version && change.Property == TextBox.TextProperty)
            { set(input.Text ?? ""); Changed(); }
        };
        row.Children.Add(mobileStyle ? input : DesktopOutlinedControl(input)); return row;
    }
    private StackPanel SettingsField(string label) => new()
    {
        Spacing = 5,
        Children = { mobileStyle ? Caption(label, 10, "#748197") : DesktopCopy(label, 9, 13.5, "#768297", 700) }
    };
    private sealed record Item<T>(T Value, string Label) { public override string ToString() => Label; }
    private Control Choice<T>(string label, T value, IEnumerable<(T Value, string Label)> options, Action<T> set, bool persistent = false)
    {
        var row = SettingsField(label);
        row.Children.Add(CreateChoice(label, value, options, set, persistent));
        return row;
    }

    private NativeSelect CreateChoice<T>(string label, T value, IEnumerable<(T Value, string Label)> options, Action<T> set, bool persistent, bool preserveTriggerWidth = false)
    {
        var items = options.Select(pair => new Item<T>(pair.Value, pair.Label)).ToList();
        var input = new NativeSelect { UseDesktopOptionOutline = !mobileStyle, ItemsSource = items, SelectedItem = items.FirstOrDefault(item => EqualityComparer<T>.Default.Equals(item.Value, value)),
            TouchStyle = mobileStyle, PlaceholderText = value?.ToString(), VerticalContentAlignment = VerticalAlignment.Center,
            PreserveTriggerWidthWhenTrimmed = preserveTriggerWidth };
        if (!mobileStyle)
        {
            input.ClipToBounds = false;
            input.Trigger.Classes.AddRange(["desktop-dialog-button", "desktop-select-outline"]);
            input.Trigger.ClearValue(ThemeProperty);
            input.Trigger.FocusAdorner = null;
            desktopChoices!.Track(input);
        }
        if(persistent) persistentChoices.Add(input); else settingChoices.Add(input);
        var version=settingsVersion;var entry=selected;
        AutomationProperties.SetName(input, label);
        void Commit(bool reselected)
        {
            if (!disposed && input.IsAttachedToVisualTree() && input.IsEffectivelyVisible && input.IsEffectivelyEnabled && (persistent || version==settingsVersion&&ReferenceEquals(entry,selected)) && input.SelectedItem is Item<T> item && (reselected||!EqualityComparer<T>.Default.Equals(value,item.Value)))
            { value=item.Value;set(value);Changed(); }
        }
        input.SelectionChanged+=(_,_)=>Commit(false);input.SelectionReselected+=(_,_)=>Commit(true);
        return input;
    }
    private Control Switch(string label, bool value, Action<bool> set)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 30 };
        row.Children.Add(Caption(label, 11, "#627085")); var input = new ToggleSwitch { IsChecked = value, OnContent = "", OffContent = "", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(input, label); input.IsCheckedChanged += (_, _) => { set(input.IsChecked == true); Changed(); };
        Grid.SetColumn(input, 1); row.Children.Add(input); return row;
    }
    private void BuildStyle(StackPanel parent, string name, WMFontStyle style)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Switch(name + "样式覆盖", style.Enabled, value => { style.Enabled = value; RenderSettings(); }));
        if (style.Enabled)
        {
            panel.Children.Add(Switch(name + "粗体", style.IsBold, value => style.IsBold = value));
            panel.Children.Add(Switch(name + "斜体", style.IsItalic, value => style.IsItalic = value));
            var available=fonts.Contains(style.FontFamily??"",StringComparer.Ordinal)?fonts:fonts.Prepend(style.FontFamily??"").Where(font=>!string.IsNullOrWhiteSpace(font));
            panel.Children.Add(Choice(name + "字体", style.FontFamily ?? "", new[] { ("", "跟随主字体") }.Concat(available.Select(font => (font, Path.GetFileNameWithoutExtension(font)))), value => style.FontFamily = value));
            var old = style.FontColor;
            var validation = new TextBlock { IsVisible = false, FontSize = 10, Foreground = Brush("#BA3346"), TextWrapping = TextWrapping.Wrap };
            settingErrors.Add(validation);
            var color = new InspectorColorField(name + "颜色", style.FontColor, value => style.FontColor = value,
                () => old = style.FontColor, () => { }, () => style.FontColor = old, error => { if (mobileStyle) { validation.Text = error; validation.IsVisible = true; } else toast.Show(error, true); }, useOverlay: mobileStyle);
            color.TextValidated += () => validation.IsVisible = false;
            if (mobileStyle) { color.Hex.MinHeight = color.Hex.Height = 40; color.Hex.VerticalContentAlignment = VerticalAlignment.Center; color.Hex.HorizontalContentAlignment = HorizontalAlignment.Center; color.Hex.TextAlignment = TextAlignment.Center; }
            settingEditors.Add(color); panel.Children.Add(color); panel.Children.Add(validation);
            panel.Children.Add(Switch(name + "独立字号", style.OverrideFontSize, value => { style.OverrideFontSize = value; RenderSettings(); }));
            if (style.OverrideFontSize)
            {
                var previousSize = style.FontSize;
                INativeNumericPresentation? size = null;
                var request = new NativeNumericRequest(name + "字号", style.FontSize, 0.1, 25, .1, value => style.FontSize = value,
                    () => previousSize = style.FontSize, () => { }, () => { style.FontSize = previousSize; size!.SetValue(previousSize); });
                size = numericFactory?.Invoke(request) ?? new InspectorNumericField(request.Label, request.Value, request.Minimum, request.Maximum, request.Step,
                    request.Changed, request.Begin, request.End, request.Cancel);
                settingEditors.Add(size); panel.Children.Add(size.View);
            }
        }
        parent.Children.Add(Card(panel, 12));
    }
}
