using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateInspector
{
    private readonly List<NativeSelect> selects = [];
    public Func<IEnumerable<string>> FontNames { get; set; } = () => Directory.Exists(Global.AppPath.FontFolder)
        ? Directory.EnumerateFiles(Global.AppPath.FontFolder).Select(Path.GetFileName).OfType<string>() : [];

    private void FontPicker(WMText text)
    {
        if (!Show(Watermark.Razor.Workspace.WMTemplateMobileInspectorSection.TextTypography)) return;
        var choices = new List<Choice<string>> { new(Global.DefaultFont, "默认字体") };
        choices.AddRange(FontNames().Where(name => !string.IsNullOrWhiteSpace(name) && name != Global.DefaultFont)
            .Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.CurrentCulture)
            .Select(name => new Choice<string>(name, Path.GetFileName(name))));
        var input = new NativeSelect { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(item => item.Value == text.FontFamily),
            TouchStyle = MobileStyle, PlaceholderText = text.FontFamily, VerticalContentAlignment = VerticalAlignment.Center };
        selects.Add(input);
        AutomationProperties.SetName(input, "字体");
        var current = CurrentContext();
        input.SelectionChanged += (_, _) => { if (current() && input.SelectedItem is Choice<string> item && text.FontFamily != item.Value)
            Write("修改字体", () => text.FontFamily = item.Value, WMTemplateChangeKind.Resource | LayoutPaint, true); };
        var import = MobileStyle
            ? new Button { Content = "导入", MinHeight = 30, FontSize = 11, Padding = new Thickness(10, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { "tool" } }
            : InspectorResourceRow.Command("导入", "导入字体", useInteractionTint: true);
        AutomationProperties.SetName(import, "导入字体");
        import.Click += async (_, _) => { if (!current()) return; try { await PickForCurrentAsync(InspectorResourceKind.Font, "替换字体", path => text.FontFamily = path); } catch (Exception ex) { if (!disposed) ReportError(ex.Message); } };
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = MobileStyle ? 7 : 8 };
        Grid.SetColumn(import, 1);
        row.Children.Add(import);
        if (MobileStyle)
        {
            row.Children.Insert(0, input);
            group.Children.Add(new StackPanel
            {
                Spacing = 5,
                Children = { new TextBlock { Text = "字体", FontSize = 11 }, row }
            });
            return;
        }

        row.UseLayoutRounding = false;
        import.VerticalAlignment = VerticalAlignment.Bottom;
        row.Children.Insert(0, new StackPanel
        {
            Spacing = 5,
            UseLayoutRounding = false,
            Children = { InspectorResourceRow.FieldLabel("字体"), input }
        });
        group.Children.Add(row);
    }

    public Func<(int Width, int Height)?> PrimarySourceSize { get; set; } = () => null;
    private readonly NativeImageDimensions cropDimensions = new();
    private (int Width, int Height) CropSourceSize()
    {
        if (Selected is null && PrimarySourceSize() is { Width: > 0, Height: > 0 } primary) return primary;
        var path = Selected switch { WMLogo logo => logo.Path, WMContainer container => container.Path, _ => editor.Draft.Path };
        return cropDimensions.Read(path, editor.Draft.CanvasSizing.ReferenceWidth, editor.Draft.CanvasSizing.ReferenceHeight);
    }

    public bool CanvasImageActions { get; set; }

    public Task ChooseContainerBackgroundAsync()
    {
        if (Selected is not WMContainer { IsLocked: false } container || WMCollageTemplate.IsFrame(editor.Draft, container))
            return Task.CompletedTask;
        return PickForCurrentAsync(InspectorResourceKind.Image, "选择背景图片", path =>
        {
            container.Path = path;
            container.ContainerProperties.Show = true;
            if (WMPosterAssetSlots.Find(editor.Draft, container) is { } slot) slot.DefaultAssetId = $"template:{container.ID}";
        });
    }

    public void ClearContainerBackground()
    {
        if (Selected is not WMContainer { IsLocked: false } container || WMCollageTemplate.IsFrame(editor.Draft, container)) return;
        Write("清除背景图片", () =>
        {
            container.Path = "";
            if (WMPosterAssetSlots.Find(editor.Draft, container) is { } slot) slot.DefaultAssetId = null;
        }, WMTemplateChangeKind.Resource | LayoutPaint, true);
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
