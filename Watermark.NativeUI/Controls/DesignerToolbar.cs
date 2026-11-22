using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>The existing 48px editor toolbar; view changes never mutate the template.</summary>
public sealed class DesignerToolbar : Border
{
    private readonly TextBlock name = new() { FontSize = 13, FontWeight = FontWeight.Bold, MaxWidth = 280,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border dirty = new() { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = Brush("#E05B45"), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock zoom = new() { FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Brush("#475569"),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button undo, redo, zoomOut, zoomIn, save;
    private readonly TextBlock saveText = new();
    private readonly string saveLabel;
    public event Action? ExitRequested;
    public event Action? UndoRequested;
    public event Action? RedoRequested;
    public event Action? FitRequested;
    public event Action<double>? ZoomRequested;
    public event Action? SaveRequested;
    public ContextMenu MoreMenu { get; } = new();
    private double currentZoom = 1;

    public DesignerToolbar(bool instanceMode = false)
    {
        Height = 48; Background = Brushes.White; BorderBrush = Brush("#1A1E293B"); BorderThickness = new Thickness(0, 0, 0, 1);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), Margin = new Thickness(10, 0) };
        grid.ColumnDefinitions[0].MinWidth = 180; grid.ColumnDefinitions[1].MinWidth = 160; grid.ColumnDefinitions[2].MinWidth = 300;
        var leading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        leading.Children.Add(Icon("caret-left", "返回上一页", () => ExitRequested?.Invoke()));
        leading.Children.Add(new Border { Width = 1, Height = 18, Margin = new Thickness(4, 0), Background = Brush("#D9DEE7"), VerticalAlignment = VerticalAlignment.Center });
        undo = Icon("arrow-counter-clockwise", "撤销", () => UndoRequested?.Invoke()); leading.Children.Add(undo);
        redo = Icon("arrow-clockwise", "重做", () => RedoRequested?.Invoke()); leading.Children.Add(redo);
        var more = Icon("dots-three", "更多模板操作", () => { }); more.ContextMenu = MoreMenu;
        more.Click += (_, _) => MoreMenu.Open(more); leading.Children.Add(more); grid.Children.Add(leading);
        var identity = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Margin = new Thickness(14, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        identity.Children.Add(name); identity.Children.Add(dirty); Grid.SetColumn(identity, 1); grid.Children.Add(identity);
        var trailing = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        trailing.Children.Add(Icon("corners-out", "适合窗口", () => FitRequested?.Invoke()));
        var zoomGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("28,48,28") };
        zoomOut = Icon("minus", "缩小", () => ZoomRequested?.Invoke(Math.Round(currentZoom - .1, 2)), 28);
        zoomIn = Icon("plus", "放大", () => ZoomRequested?.Invoke(Math.Round(currentZoom + .1, 2)), 28);
        zoomGrid.Children.Add(zoomOut); Grid.SetColumn(zoom, 1); zoomGrid.Children.Add(zoom); Grid.SetColumn(zoomIn, 2); zoomGrid.Children.Add(zoomIn);
        AutomationProperties.SetName(zoom, "画布缩放比例");
        trailing.Children.Add(new Border { Height = 30, Background = Brush("#F4F6F8"), BorderBrush = Brush("#DFE4EB"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = zoomGrid });
        saveLabel = instanceMode ? "完成" : "保存";
        saveText.Text = saveLabel; saveText.VerticalAlignment = VerticalAlignment.Center; saveText.FontSize = 12; saveText.FontWeight = FontWeight.Bold;
        var saveContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        saveContent.Children.Add(new PhosphorIcon("floppy-disk")); saveContent.Children.Add(saveText);
        save = new Button { Content = saveContent, MinWidth = 106, Height = 32, MinHeight = 32, Padding = new Thickness(13, 0),
            Background = Brush("#1769D2"), Foreground = Brushes.White, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(6),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(save, instanceMode ? "应用到工作台" : "保存");
        save.Click += (_, _) => SaveRequested?.Invoke(); trailing.Children.Add(save);
        Grid.SetColumn(trailing, 2); grid.Children.Add(trailing); Child = grid;
        Present("未命名模板", false, false, false, 1);
    }

    public void Present(string templateName, bool isDirty, bool canUndo, bool canRedo, double scale, bool saving = false)
    {
        name.Text = templateName; ToolTip.SetTip(name, templateName); dirty.IsVisible = isDirty;
        undo.IsEnabled = canUndo; redo.IsEnabled = canRedo; currentZoom = scale;
        zoom.Text = $"{Math.Round(scale * 100):0}%";
        zoomOut.IsEnabled = scale > TemplateCanvas.MinimumZoom; zoomIn.IsEnabled = scale < TemplateCanvas.MaximumZoom;
        save.IsEnabled = !saving;
        saveText.Text = saving ? "保存中" : saveLabel;
    }

    private static Button Icon(string icon, string label, Action action, int size = 32)
    {
        var button = new Button { Content = new PhosphorIcon(icon) { Width = 16, Height = 16 }, Width = size, Height = size,
            MinHeight = size, Padding = new Thickness(0), BorderThickness = new Thickness(0), Classes = { "tool" },
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(button, label); AutomationProperties.SetName(button, label); button.Click += (_, _) => action(); return button;
    }
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}
