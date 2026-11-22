using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateInspector
{
    public Func<IEnumerable<string>> FontNames { get; set; } = () => Directory.Exists(Global.AppPath.FontFolder)
        ? Directory.EnumerateFiles(Global.AppPath.FontFolder).Select(Path.GetFileName).OfType<string>() : [];

    private void FontPicker(WMText text)
    {
        var choices = new List<Choice<string>> { new(Global.DefaultFont, "默认字体") };
        choices.AddRange(FontNames().Append(text.FontFamily).Where(name => !string.IsNullOrWhiteSpace(name) && name != Global.DefaultFont)
            .Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.CurrentCulture)
            .Select(name => new Choice<string>(name, Path.GetFileName(name))));
        var panel = new StackPanel { Spacing = 5 }; panel.Children.Add(new TextBlock { Text = "字体", FontSize = 11 });
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 7 };
        var input = new ComboBox { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(item => item.Value == text.FontFamily),
            HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 30, FontSize = 12, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(input, "字体");
        input.SelectionChanged += (_, _) => { if (input.SelectedItem is Choice<string> item && text.FontFamily != item.Value)
            Write("修改字体", () => text.FontFamily = item.Value, WMTemplateChangeKind.Resource | LayoutPaint, true); };
        row.Children.Add(input);
        var import = new Button { Content = "导入", MinHeight = 30, FontSize = 11, Padding = new Thickness(10, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { "tool" } };
        AutomationProperties.SetName(import, "导入字体");
        import.Click += async (_, _) => { try { await PickForCurrentAsync(InspectorResourceKind.Font, "替换字体", path => text.FontFamily = path); } catch (Exception ex) { if (!disposed) ReportError(ex.Message); } };
        Grid.SetColumn(import, 1); row.Children.Add(import); panel.Children.Add(row); group.Children.Add(panel);
    }

    private async Task PickForCurrentAsync(InspectorResourceKind kind, string label, Action<string> set)
    {
        var origin = editor; var draft = origin.Draft; var id = origin.SelectedControlId; var revision = origin.CurrentRevision;
        if (disposed || Selected?.IsLocked == true) return;
        var fontName = kind == InspectorResourceKind.Font && Selected is WMText text ? text.FontFamily : null;
        var fontWasMissing = fontName is not null && !File.Exists(Path.Combine(Global.AppPath.FontFolder, fontName));
        var result = await PickResourceAsync(kind);
        // A native picker can outlive undo, selection, a replacement document or the inspector itself.
        if (result is null || disposed || !ReferenceEquals(editor, origin) || !ReferenceEquals(origin.Draft, draft)
            || origin.SelectedControlId != id || origin.CurrentRevision != revision || origin.IsTransactionActive || Selected?.IsLocked == true) return;
        Write(label, () => set(result), WMTemplateChangeKind.Resource | LayoutPaint | (id is null ? WMTemplateChangeKind.Canvas : 0), true);
        if (fontWasMissing && result == fontName && id is not null && File.Exists(Path.Combine(Global.AppPath.FontFolder, result)))
            origin.NotifyResourceAvailable(id);
    }
}
