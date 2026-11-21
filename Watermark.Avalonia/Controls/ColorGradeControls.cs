using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>Desktop color controls edit isolated recipes; the workspace owns preview, apply and persistence.</summary>
public sealed class ColorGradeControls : UserControl
{
    private sealed record Option<T>(T Value, string Label) { public override string ToString() => Label; }
    private readonly Dictionary<string, (InspectorNumericField Field, Func<WMColorGradeSettings, float> Read)> basic = new();
    private readonly Dictionary<string, InspectorNumericField> hsl = new();
    private readonly Dictionary<string, (Button Button, Border Panel)> sections = new();
    private readonly Dictionary<string, Button> channels = new();
    private readonly Dictionary<WMHslBand, Button> bands = new();
    private readonly ComboBox scope = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox presets = new() { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "选择已保存风格" };
    private readonly CheckBox referenceEnabled = new() { Content = "启用参考图风格" };
    private readonly CheckBox preserveLuminance = new() { Content = "保留原图亮度" };
    private readonly Image referenceImage = new() { Height = 90, Stretch = Stretch.Uniform };
    private readonly TextBlock referenceName = new() { Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock automatic = new() { Foreground = Brush("#2878E5"), FontSize = 10, TextWrapping = TextWrapping.Wrap };
    private readonly InspectorNumericField strength;
    private readonly Button chooseReference;
    private readonly Button clearReference;
    private readonly Button apply;
    private readonly Button cancel;
    private readonly Button save;
    private readonly Button delete;
    private readonly TextBox presetName = new() { Watermark = "风格名称" };
    private readonly ColorCurveEditor curve = new();
    private WMColorRecipe recipe = new() { Name = "桌面调整" };
    private WMColorRecipe? fieldStart;
    private string activeSection = "Basic", channel = "RGB";
    private WMHslBand band = WMHslBand.Red;
    private bool updating;
    private string? presetSignature;
    public event Action<WMColorRecipe>? RecipeChanged;
    public event Action<WMApplyScope>? ScopeChanged;
    public event Action? ApplyRequested;
    public event Action? CancelRequested;
    public event Action? ChooseReferenceRequested;
    public event Action? ClearReferenceRequested;
    public event Action<string>? SavePresetRequested;
    public event Action<string>? PresetSelected;
    public event Action<string>? DeletePresetRequested;
    public event Action? ExportRequested;

    public ColorGradeControls()
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Background = Brush("#F7F8FA") };
        var content = new StackPanel { Spacing = 10, Margin = new Thickness(12, 14) };
        var header = new StackPanel { Spacing = 3 };
        header.Children.Add(new TextBlock { Text = "Color studio", FontSize = 9, Foreground = Brushes.SlateGray });
        header.Children.Add(new TextBlock { Text = "调色设置", FontSize = 15, FontWeight = FontWeight.SemiBold }); content.Children.Add(header);
        scope.ItemsSource = new[] { new Option<WMApplyScope>(WMApplyScope.Current, "当前照片"), new Option<WMApplyScope>(WMApplyScope.Selected, "选中照片") };
        AutomationProperties.SetName(scope, "调色应用范围");
        scope.SelectionChanged += (_, _) => { if (!updating && scope.SelectedItem is Option<WMApplyScope> option) ScopeChanged?.Invoke(option.Value); };
        content.Children.Add(scope);
        var reference = new StackPanel { Spacing = 6 };
        reference.Children.Add(new TextBlock { Text = "参考风格", FontWeight = FontWeight.SemiBold });
        chooseReference = Command("file-magnifying-glass", "选择参考图", () => ChooseReferenceRequested?.Invoke()); reference.Children.Add(chooseReference);
        reference.Children.Add(referenceImage); reference.Children.Add(referenceName); reference.Children.Add(referenceEnabled);
        strength = Number("风格强度", 55, 0, 100, 1, value => Change(next =>
        { next.ReferenceMapping.Strength = (float)value; next.ReferenceMapping.IsConfigured = true; }));
        reference.Children.Add(strength); reference.Children.Add(preserveLuminance);
        clearReference = Command("x", "清除参考风格", () => ClearReferenceRequested?.Invoke()); reference.Children.Add(clearReference);
        referenceEnabled.IsCheckedChanged += (_, _) => { if (!updating) Change(next =>
        { next.ReferenceMapping.Enabled = referenceEnabled.IsChecked == true; next.ReferenceMapping.IsConfigured = true; }); };
        preserveLuminance.IsCheckedChanged += (_, _) => { if (!updating) Change(next =>
        { next.ReferenceMapping.PreserveLuminance = preserveLuminance.IsChecked == true; next.ReferenceMapping.IsConfigured = true; }); };
        content.Children.Add(Card(reference));
        var basicPanel = new StackPanel { Spacing = 1 }; basicPanel.Children.Add(automatic);
        AddBasic("曝光", "Exposure", grade => grade.Exposure, (grade, value) => grade.Exposure = value, -5, 5, .05);
        AddBasic("对比度", "Contrast", grade => grade.Contrast, (grade, value) => grade.Contrast = value);
        AddBasic("高光", "Highlights", grade => grade.Highlights, (grade, value) => grade.Highlights = value);
        AddBasic("阴影", "Shadows", grade => grade.Shadows, (grade, value) => grade.Shadows = value);
        AddBasic("白色", "Whites", grade => grade.Whites, (grade, value) => grade.Whites = value);
        AddBasic("黑色", "Blacks", grade => grade.Blacks, (grade, value) => grade.Blacks = value);
        AddBasic("色温", "Temperature", grade => grade.Temperature, (grade, value) => grade.Temperature = value);
        AddBasic("色调", "Tint", grade => grade.Tint, (grade, value) => grade.Tint = value);
        AddBasic("自然饱和度", "Vibrance", grade => grade.Vibrance, (grade, value) => grade.Vibrance = value);
        AddBasic("饱和度", "Saturation", grade => grade.Saturation, (grade, value) => grade.Saturation = value);
        void AddBasic(string label, string key, Func<WMColorGradeSettings, float> read, Action<WMColorGradeSettings, float> write,
            double min = -100, double max = 100, double step = 1)
        {
            var field = Number(label, 0, min, max, step, value => Change(next => write(next.Grade, (float)value)));
            if (key == "Exposure") field.Number.FormatString = "0.00";
            basic[key] = (field, read); basicPanel.Children.Add(field);
        }
        AddSection("Basic", "基础调色", "10 项", basicPanel);
        var curvePanel = new StackPanel { Spacing = 6 };
        var tabs = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*") };
        var channelNames = new[] { "RGB", "R", "G", "B" };
        for (var i = 0; i < channelNames.Length; i++)
        {
            var name = channelNames[i]; var button = SmallButton(name, () => { channel = name; RefreshFields(); });
            AutomationProperties.SetName(button, name + " 曲线"); channels[name] = button; Grid.SetColumn(button, i); tabs.Children.Add(button);
        }
        curvePanel.Children.Add(tabs); curvePanel.Children.Add(curve);
        curvePanel.Children.Add(Command("arrow-counter-clockwise", "重置当前曲线", () => Change(next => WriteCurve(next.Grade, WMCurvePoint.Identity()))));
        curve.PointsChanged += points => Change(next => WriteCurve(next.Grade, points));
        AddSection("Curves", "色调曲线", "RGB · R · G · B", curvePanel);
        var hslPanel = new StackPanel { Spacing = 6 };
        var swatches = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), RowSpacing = 4, ColumnSpacing = 4 };
        var labels = new[] { "红", "橙", "黄", "绿", "青", "蓝", "紫", "洋红" };
        var colors = new[] { "#E75151", "#E9983F", "#D7BE35", "#49A86C", "#3CACB4", "#4B7AE1", "#9367CD", "#CB66A7" };
        for (var i = 0; i < labels.Length; i++)
        {
            var value = (WMHslBand)i; var label = labels[i]; var button = SmallButton(label, () => { band = value; RefreshFields(); });
            button.Foreground = Brush(colors[i]); AutomationProperties.SetName(button, label + "色 HSL");
            bands[value] = button; Grid.SetColumn(button, i % 4); Grid.SetRow(button, i / 4); swatches.Children.Add(button);
        }
        hslPanel.Children.Add(swatches);
        AddHsl("色相", "Hue", (adjustment, value) => adjustment.Hue = value);
        AddHsl("饱和度", "Saturation", (adjustment, value) => adjustment.Saturation = value);
        AddHsl("明度", "Luminance", (adjustment, value) => adjustment.Luminance = value);
        void AddHsl(string label, string key, Action<WMHslAdjustment, float> write)
        {
            var field = Number(label, 0, -100, 100, 1, value => Change(next => write(next.Grade.Hsl[band], (float)value)));
            AutomationProperties.SetName(field.Number, "HSL " + label); AutomationProperties.SetName(field.Track, "HSL " + label);
            hsl[key] = field; hslPanel.Children.Add(field);
        }
        AddSection("HSL", "分色调整", "8 色", hslPanel);
        content.Children.Add(new TextBlock { Text = "调色风格", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 4, 0, 0) });
        AutomationProperties.SetName(presets, "调色风格"); content.Children.Add(presets);
        presets.SelectionChanged += (_, _) => { if (!updating && presets.SelectedItem is Option<string> option) PresetSelected?.Invoke(option.Value); };
        AutomationProperties.SetName(presetName, "调色风格名称"); content.Children.Add(presetName);
        delete = Command("trash", "删除所选风格", () => { if (presets.SelectedItem is Option<string> option) DeletePresetRequested?.Invoke(option.Value); });
        content.Children.Add(delete);
        root.Children.Add(new ScrollViewer { Content = content });
        var footer = new StackPanel { Spacing = 7, Margin = new Thickness(12) };
        apply = SmallButton("应用到当前照片", () => ApplyRequested?.Invoke()); apply.Background = Brush("#2878E5"); apply.Foreground = Brushes.White; footer.Children.Add(apply);
        cancel = SmallButton("取消未应用调整", () => CancelRequested?.Invoke()); footer.Children.Add(cancel);
        save = Command("floppy-disk", "保存调色风格", () => SavePresetRequested?.Invoke(presetName.Text ?? recipe.Name)); footer.Children.Add(save);
        footer.Children.Add(Command("export", "导出成片", () => ExportRequested?.Invoke()));
        footer.Children.Add(Command("arrow-counter-clockwise", "重置人工调整", () => Replace(new WMColorRecipe { Name = "桌面调整" })));
        Grid.SetRow(footer, 1); root.Children.Add(footer); Content = root; RefreshFields();

        void AddSection(string key, string label, string summary, Control panel)
        {
            var section = new StackPanel();
            var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
            var title = new StackPanel { Spacing = 2 };
            title.Children.Add(new TextBlock { Text = key, FontSize = 9, Foreground = Brushes.SlateGray });
            title.Children.Add(new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.SemiBold }); heading.Children.Add(title);
            var count = new TextBlock { Text = summary, FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.SlateGray };
            Grid.SetColumn(count, 1); heading.Children.Add(count);
            var arrow = new PhosphorIcon("caret-down") { VerticalAlignment = VerticalAlignment.Center, Width = 16, Height = 16 };
            Grid.SetColumn(arrow, 2); heading.Children.Add(arrow);
            var button = SmallButton(label, () => { activeSection = activeSection == key ? "" : key; RefreshFields(); });
            button.Content = heading; button.Padding = new Thickness(10, 7); button.MinHeight = 48;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var body = Card(panel); body.IsVisible = activeSection == key;
            sections[key] = (button, body); section.Children.Add(button); section.Children.Add(body); content.Children.Add(section);
        }
    }

    private InspectorNumericField Number(string label, double value, double min, double max, double step, Action<double> changed) =>
        new(label, value, min, max, step, changed, () => fieldStart = WMColorRecipeSnapshot.Copy(recipe), () => fieldStart = null,
            () => { if (fieldStart is { } before) Replace(before); fieldStart = null; });
    private static Border Card(Control child) => new() { Child = child, Background = Brushes.White, BorderBrush = Brush("#E1E5EC"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10) };
    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
    private static Button SmallButton(string label, Action command)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.White, Classes = { "color-action" } };
        AutomationProperties.SetName(button, label); button.Click += (_, _) => command(); return button;
    }
    private static Button Command(string icon, string label, Action command)
    {
        var button = SmallButton(label, command);
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new PhosphorIcon(icon)); content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }); button.Content = content; return button;
    }

    public void Present(WMWorkspaceState state, bool engineAvailable, Bitmap? reference)
    {
        recipe = WMColorRecipeSnapshot.Copy(state.ColorGradeTool.Draft)!;
        recipe.Normalize(); updating = true;
        try
        {
            scope.SelectedIndex = state.ApplyScope == WMApplyScope.Current ? 0 : 1;
            var signature = string.Join('|', state.ColorGradeTool.Presets.Select(item => item.Id + ":" + item.Name));
            if (presetSignature != signature)
            { presetSignature = signature; presets.ItemsSource = state.ColorGradeTool.Presets.Select(item => new Option<string>(item.Id, item.Name)).ToArray(); }
            presets.SelectedItem = presets.Items.OfType<Option<string>>().FirstOrDefault(item => item.Value == state.ColorGradeTool.SelectedPresetId);
            if (!presetName.IsKeyboardFocusWithin) presetName.Text = recipe.Name;
            var hasReference = recipe.ReferenceProfile is not null;
            referenceEnabled.IsVisible = strength.IsVisible = hasReference;
            referenceEnabled.IsEnabled = preserveLuminance.IsEnabled = strength.IsEnabled = hasReference && engineAvailable;
            referenceEnabled.IsChecked = recipe.ReferenceMapping.Enabled; preserveLuminance.IsChecked = recipe.ReferenceMapping.PreserveLuminance;
            referenceImage.Source = reference; referenceImage.IsVisible = reference is not null;
            referenceName.Text = state.ColorGradeTool.Reference.DisplayName ?? (hasReference ? recipe.ReferenceProfile!.SourceName : "从照片提取色彩风格");
            chooseReference.IsEnabled = engineAvailable && !state.ColorGradeTool.IsBusy;
            clearReference.IsVisible = hasReference; clearReference.IsEnabled = !state.ColorGradeTool.IsBusy;
            apply.IsEnabled = engineAvailable && state.CurrentMediaId is not null && !state.ColorGradeTool.IsBusy;
            apply.Content = state.ApplyScope == WMApplyScope.Current ? "应用到当前照片" : "应用到选中照片";
            cancel.IsEnabled = state.HasTransientEdits && state.TransientEditMode == WMWorkspaceMode.ColorGrade;
            save.IsEnabled = engineAvailable && !state.ColorGradeTool.IsBusy; delete.IsEnabled = state.ColorGradeTool.SelectedPresetId is not null;
            foreach (var item in basic.Values) item.Field.IsEnabled = engineAvailable;
            foreach (var item in hsl.Values) item.IsEnabled = engineAvailable;
            curve.IsEnabled = engineAvailable;
        }
        finally { updating = false; }
        RefreshFields();
    }

    private void RefreshFields()
    {
        foreach (var item in basic.Values) item.Field.SetValue(item.Read(recipe.Grade));
        strength.SetValue(recipe.ReferenceMapping.Strength);
        var current = recipe.Grade.Hsl[band]; hsl["Hue"].SetValue(current.Hue); hsl["Saturation"].SetValue(current.Saturation); hsl["Luminance"].SetValue(current.Luminance);
        foreach (var (key, section) in sections) section.Panel.IsVisible = key == activeSection;
        foreach (var (key, button) in channels) button.Background = key == channel ? Brush("#EAF2FF") : Brushes.White;
        foreach (var (key, button) in bands) button.Background = key == band ? Brush("#EAF2FF") : Brushes.White;
        curve.SetPoints(ReadCurve(recipe.Grade), channel);
        automatic.Text = recipe.GeneratedBaseGrade is { } grade ? $"自动：曝光 {grade.Exposure:0.00} EV · 对比度 {grade.Contrast:0}" : "滑杆表示人工微调";
        automatic.Foreground = recipe.GeneratedBaseGrade is null ? Brushes.SlateGray : Brush("#2878E5");
    }

    private IReadOnlyList<WMCurvePoint> ReadCurve(WMColorGradeSettings grade) => channel switch
    { "R" => grade.RedCurve, "G" => grade.GreenCurve, "B" => grade.BlueCurve, _ => grade.MasterCurve };
    private void WriteCurve(WMColorGradeSettings grade, IReadOnlyList<WMCurvePoint> points)
    {
        var copy = WMCurvePoint.Normalize(points);
        switch (channel) { case "R": grade.RedCurve = copy; break; case "G": grade.GreenCurve = copy; break; case "B": grade.BlueCurve = copy; break; default: grade.MasterCurve = copy; break; }
    }
    private void Change(Action<WMColorRecipe> mutation)
    { if (updating) return; var next = WMColorRecipeSnapshot.Copy(recipe)!; mutation(next); next.UserAdjustments = next.Grade; Replace(next); }
    private void Replace(WMColorRecipe value)
    { recipe = WMColorRecipeSnapshot.Copy(value)!; recipe.Normalize(); RefreshFields(); RecipeChanged?.Invoke(WMColorRecipeSnapshot.Copy(recipe)!); }
}
