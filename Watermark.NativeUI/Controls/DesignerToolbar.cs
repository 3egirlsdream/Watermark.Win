using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Styling;
using Avalonia.Input;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace Watermark.Avalonia.Controls;

/// <summary>The existing 48px editor toolbar; view changes never mutate the template.</summary>
public sealed class DesignerToolbar : Border
{
    private static readonly FontFamily Families = new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    private readonly TextBlock name = new NativeCssTextBlock { KeepCollapsedLineWidth = true, Foreground = Brush("#1F2937"), FontFamily = NativeCssSystemFonts.Resolve(Families, FontWeight.Bold), FontSize = 13, FontWeight = FontWeight.Bold, LineHeight = 19.5, MaxWidth = 280,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border dirty = new() { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = Brush("#E05B45"), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock zoom = new NativeCssTextBlock { FontFamily = NativeCssSystemFonts.Resolve(Families, FontWeight.Bold), FontSize = 11, FontWeight = FontWeight.Bold, LineHeight = 16.5, Foreground = Brush("#475569"),
        TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button undo, redo, zoomOut, zoomIn, save;
    private readonly TextBlock saveText = new NativeCssTextBlock { FontFamily = Families, FontSize = 12, FontWeight = FontWeight.Medium, LineHeight = 16, LetterSpacing = 15d / 14, Padding = new(0, 0, 15d / 14, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White };
    private readonly PhosphorIcon saveIcon = new("floppy-disk") { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid saveSpinner = CreateSpinner();
    private readonly string saveLabel;
    public event Action? ExitRequested;
    public event Action? UndoRequested;
    public event Action? RedoRequested;
    public event Action? FitRequested;
    public event Action<double>? ZoomRequested;
    public event Action? SaveRequested;
    public ContextMenu MoreMenu { get; } = new();
    private double currentZoom = 1;
    private bool attached, isSaving;

    public DesignerToolbar(bool instanceMode = false)
    {
        UseLayoutRounding = false;
        Height = 48; Background = Brush("#F7FFFFFF"); BorderBrush = Brush("#1A1E293B"); BorderThickness = new Thickness(0, 0, 0, 1);
        AutomationProperties.SetName(this, "模板编辑工具栏");
        // Preserve native file/export commands without adding a button to the original toolbar.
        ContextMenu = MoreMenu; AutomationProperties.SetHelpText(this, "右键打开模板操作");
        KeyDown += (_, args) =>
        {
            if (!MoreMenu.IsOpen && IsContextKey(args)) args.Handled = true;
        };
        // Native popup focus changes immediately. Opening on key down would send
        // its matching key up to ContextMenu, whose standard handler closes it.
        AddHandler(KeyUpEvent, (_, args) =>
        {
            if (MoreMenu.IsOpen || !IsContextKey(args)) return;
            var placement = MoreMenu.Placement; var target = MoreMenu.PlacementTarget;
            try { MoreMenu.Placement = PlacementMode.BottomEdgeAlignedLeft; MoreMenu.PlacementTarget = args.Source as Control ?? this; MoreMenu.Open(this); }
            finally { MoreMenu.Placement = placement; MoreMenu.PlacementTarget = target; }
            args.Handled = true;
        }, RoutingStrategies.Tunnel);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), Margin = new Thickness(10, 0) };
        grid.ColumnDefinitions[0].MinWidth = 180; grid.ColumnDefinitions[1].MinWidth = 160; grid.ColumnDefinitions[2].MinWidth = 300;
        var leading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        leading.Children.Add(Icon("caret-left", "返回上一页", () => ExitRequested?.Invoke()));
        leading.Children.Add(new Border { Width = 1, Height = 18, Margin = new Thickness(4, 0), Background = Brush("#D9DEE7"), VerticalAlignment = VerticalAlignment.Center });
        undo = Icon("arrow-counter-clockwise", "撤销", () => UndoRequested?.Invoke()); leading.Children.Add(undo);
        redo = Icon("arrow-clockwise", "重做", () => RedoRequested?.Invoke()); leading.Children.Add(redo);
        grid.Children.Add(leading);
        var identity = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        identity.Children.Add(name); identity.Children.Add(dirty);
        var identityFrame = new Border { Padding = new Thickness(14, 0), Child = identity, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(identityFrame, 1); grid.Children.Add(identityFrame);
        var trailing = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        trailing.Children.Add(Icon("corners-out", "适合窗口", () => FitRequested?.Invoke()));
        var zoomGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("28,48,28") };
        zoomOut = Icon("minus", "缩小", () => ZoomRequested?.Invoke(Math.Round(currentZoom - .1, 2)), 28);
        zoomIn = Icon("plus", "放大", () => ZoomRequested?.Invoke(Math.Round(currentZoom + .1, 2)), 28);
        zoomGrid.Children.Add(zoomOut); Grid.SetColumn(zoom, 1); zoomGrid.Children.Add(zoom); Grid.SetColumn(zoomIn, 2); zoomGrid.Children.Add(zoomIn);
        AutomationProperties.SetName(zoom, "画布缩放比例");
        trailing.Children.Add(new Border { Height = 30, Width = 106, Background = Brush("#F4F6F8"), BorderBrush = Brush("#DFE4EB"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = zoomGrid });
        saveLabel = instanceMode ? "完成" : "保存";
        saveText.Text = saveLabel;
        var saveContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        saveContent.Children.Add(saveIcon); saveContent.Children.Add(saveSpinner); saveContent.Children.Add(saveText);
        save = new Button { Content = saveContent, MinWidth = 50, Height = 28, MinHeight = 0, Padding = new Thickness(112d / 9, 0),
            Background = Brush("#4318FF"), Foreground = Brushes.White, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(4),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { "color-action", "designer-command" } };
        AutomationProperties.SetName(save, instanceMode ? "应用到工作台" : "保存");
        DisabledStyle(save);
        save.Click += (_, _) => SaveRequested?.Invoke(); trailing.Children.Add(save);
        Grid.SetColumn(trailing, 2); grid.Children.Add(trailing); Child = grid;
        Present("未命名模板", false, false, false, 1);
    }

    public void Present(string templateName, bool isDirty, bool canUndo, bool canRedo, double scale, bool saving = false)
    {
        isSaving = saving;
        name.Text = templateName; ToolTip.SetTip(name, templateName); dirty.IsVisible = isDirty;
        undo.IsEnabled = canUndo; redo.IsEnabled = canRedo; currentZoom = scale;
        zoom.Text = $"{Math.Round(scale * 100):0}%";
        zoomOut.IsEnabled = scale > TemplateCanvas.MinimumZoom; zoomIn.IsEnabled = scale < TemplateCanvas.MaximumZoom;
        save.IsEnabled = !saving;
        saveText.Text = saving ? "保存中" : saveLabel;
        saveIcon.IsVisible = !saving; saveSpinner.IsVisible = saving; saveSpinner.Classes.Set("spinning", saving && attached);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    { base.OnAttachedToVisualTree(e); attached = true; saveSpinner.Classes.Set("spinning", isSaving); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    { attached = false; saveSpinner.Classes.Remove("spinning"); base.OnDetachedFromVisualTree(e); }

    private static Button Icon(string icon, string label, Action action, int size = 28)
    {
        var button = new Button { Content = new PhosphorIcon(icon) { Width = 24, Height = 24 }, Width = size, Height = size,
            MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), BorderThickness = new Thickness(0), CornerRadius = new(14), Background = Brushes.Transparent, Foreground = Brush("#1F2937"), Classes = { "color-action", "designer-command" },
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        DisabledStyle(button);
        ToolTip.SetTip(button, label); AutomationProperties.SetName(button, label); button.Click += (_, _) => action(); return button;
    }
    private static void DisabledStyle(Button button) => button.Styles.Add(new Style(s => s.OfType<Button>().Class(":disabled")) { Setters = { new Setter(OpacityProperty, .38d) } });
    private static bool IsContextKey(KeyEventArgs args) => args.Key == Key.Apps || args.Key == Key.F10 && args.KeyModifiers.HasFlag(KeyModifiers.Shift);
    private static Grid CreateSpinner()
    {
        var spinner = new Grid { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, RenderTransform = new RotateTransform(), RenderTransformOrigin = RelativePoint.Center };
        spinner.Children.Add(new global::Avalonia.Controls.Shapes.Ellipse { Width = 13, Height = 13, Stroke = Brush("#73FFFFFF"), StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        spinner.Children.Add(new global::Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M 2.61,2.61 A 5.5,5.5 0 0 1 10.39,2.61"), Stroke = Brushes.White, StrokeThickness = 2 });
        AutomationProperties.SetName(spinner, "正在保存");
        spinner.Styles.Add(new Style(s => s.OfType<Grid>().Class("spinning")) { Animations = { new Animation { Duration = TimeSpan.FromMilliseconds(700), Easing = new LinearEasing(), IterationCount = IterationCount.Infinite, Children = { new KeyFrame { Cue = new Cue(0), Setters = { new Setter(RotateTransform.AngleProperty, 0d) } }, new KeyFrame { Cue = new Cue(1), Setters = { new Setter(RotateTransform.AngleProperty, 360d) } } } } } });
        return spinner;
    }
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}
