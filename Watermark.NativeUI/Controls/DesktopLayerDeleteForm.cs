using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>MacExplorer/FKFinder-styled layer deletion confirmation body; title lives in FKDialogTitleBar.</summary>
public sealed class DesktopLayerDeleteForm : StackPanel
{
    public string Heading { get; }
    public IReadOnlyList<Button> Commands { get; }
    public event Action<bool>? Completed;

    public DesktopLayerDeleteForm(string name, int descendants, bool fromInspector)
    {
        Heading = $"删除“{name}”？";
        Spacing = 14;
        Margin = new Thickness(16);
        global::Avalonia.Controls.Documents.TextElement.SetFontFamily(this, StudioTheme.UiFont);

        var description = new TextBlock
        {
            Text = fromInspector
                ? $"将同时删除 {descendants} 个子图层，此操作可以撤销。"
                : $"此容器包含 {descendants} 个子图层，删除后仍可通过撤销恢复。",
            Classes = { "settings-description" },
            FontSize = 13,
            LineHeight = 20,
            Foreground = StudioTheme.InkSecondary,
            TextWrapping = TextWrapping.Wrap
        };

        var cancel = FKDialogChrome.CreateActionButton("取消", "secondary", () => Completed?.Invoke(false), isCancel: true);
        var delete = FKDialogChrome.CreateActionButton("删除", "danger", () => Completed?.Invoke(true), isDefault: true);
        Commands = [cancel, delete];

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancel, delete }
        };

        Children.Add(description);
        Children.Add(actions);
    }
}
