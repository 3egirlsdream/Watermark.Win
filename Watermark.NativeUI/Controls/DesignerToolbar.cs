using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>Redesigned 50px studio editor toolbar with quick-insert, snap toggle, zoom presets, and visible file/export actions.</summary>
public sealed class DesignerToolbar : Border
{
    private readonly TextBlock name = new()
    {
        Foreground = StudioTheme.InkPrimary, FontFamily = StudioTheme.UiFont, FontSize = 13,
        FontWeight = FontWeight.SemiBold, MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Border dirty = new()
    {
        Width = 7, Height = 7, CornerRadius = new CornerRadius(4),
        Background = StudioTheme.Warning, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock zoomLabel = new()
    {
        FontFamily = StudioTheme.MonoFont, FontSize = 11, FontWeight = FontWeight.SemiBold,
        Foreground = StudioTheme.InkPrimary, TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Button backButton, undo, redo, zoomOut, zoomIn, zoomPresetBtn, snapToggle, save, exportBtn;
    private readonly Button addContainer, addText, addLogo, addLine, addPhotoFrame;
    private readonly TextBlock saveText = new()
    {
        FontFamily = StudioTheme.UiFont, FontSize = 12, FontWeight = FontWeight.SemiBold,
        VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White
    };
    private readonly PhosphorIcon saveIcon = new("floppy-disk") { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid saveSpinner = CreateSpinner();
    private readonly string saveLabel;
    public event Action? ExitRequested;
    public event Action? UndoRequested;
    public event Action? RedoRequested;
    public event Action? FitRequested;
    public event Action<double>? ZoomRequested;
    public event Action? SaveRequested;
    public event Action? ExportRequested;
    public event Action<Type>? QuickAddRequested;
    public event Action<bool>? SnapToggled;
    public ContextMenu MoreMenu { get; } = new();
    private double currentZoom = 1;
    private bool snapEnabled = true;
    private bool attached, isSaving;

    public DesignerToolbar(bool instanceMode = false, string? primaryAction = null)
    {
        Height = 50;
        Background = StudioTheme.ChromeSurface;
        BorderBrush = StudioTheme.Border;
        BorderThickness = new Thickness(0, 0, 0, 1);
        AutomationProperties.SetName(this, "模板编辑工具栏");
        ContextMenu = MoreMenu;
        AutomationProperties.SetHelpText(this, "模板编辑工具栏");
        KeyDown += (_, args) =>
        {
            if (MoreMenu.IsOpen && args.Key == Key.Escape) { MoreMenu.Close(); args.Handled = true; }
            else if (!MoreMenu.IsOpen && IsContextKey(args)) args.Handled = true;
        };
        MoreMenu.AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key == Key.Escape) { MoreMenu.Close(); args.Handled = true; }
        }, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, args) =>
        {
            if (MoreMenu.IsOpen || !IsContextKey(args)) return;
            OpenMoreMenu(args.Source as Control ?? this);
            args.Handled = true;
        }, RoutingStrategies.Tunnel);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), Margin = new Thickness(12, 0) };

        // Left: Back + Template identity + Undo / Redo
        var leading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        backButton = IconBtn("caret-left", "返回上一页", () => ExitRequested?.Invoke());
        leading.Children.Add(backButton);
        var identity = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 4, 0) };
        identity.Children.Add(name);
        identity.Children.Add(dirty);
        leading.Children.Add(identity);
        leading.Children.Add(Divider());
        undo = IconBtn("arrow-counter-clockwise", "撤销 (Ctrl+Z)", () => UndoRequested?.Invoke());
        redo = IconBtn("arrow-clockwise", "重做 (Ctrl+Y)", () => RedoRequested?.Invoke());
        leading.Children.Add(undo);
        leading.Children.Add(redo);
        grid.Children.Add(leading);

        // Center: Quick-Insert Tool Strip + Snap Toggle
        var centerTools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var insertBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        addContainer = QuickAddButton("bounding-box", "容器", StudioTheme.ContainerTint, typeof(WMContainer));
        addText = QuickAddButton("text-t", "文字", StudioTheme.TextTint, typeof(WMText));
        addLogo = QuickAddButton("shapes", "图标", StudioTheme.LogoTint, typeof(WMLogo));
        addLine = QuickAddButton("minus", "分割线", StudioTheme.LineTint, typeof(WMLine));
        insertBar.Children.Add(addContainer);
        insertBar.Children.Add(addText);
        insertBar.Children.Add(addLogo);
        insertBar.Children.Add(addLine);
        addPhotoFrame = QuickAddButton("frame-corners", "照片框", StudioTheme.Accent, typeof(WMCollageTemplate));
        addPhotoFrame.IsVisible = false;
        insertBar.Children.Add(addPhotoFrame);
        var insertGroup = new Border
        {
            Child = insertBar, Background = StudioTheme.SubtleSurface, BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(3)
        };
        centerTools.Children.Add(insertGroup);

        snapToggle = CreateSnapButton();
        centerTools.Children.Add(snapToggle);
        Grid.SetColumn(centerTools, 1);
        grid.Children.Add(centerTools);

        // Right: Zoom controls + Export + More + Save
        var trailing = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        trailing.Children.Add(IconBtn("corners-out", "适合窗口 (Ctrl+0)", () => FitRequested?.Invoke()));

        var zoomGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("26,50,26") };
        zoomOut = IconBtn("minus", "缩小 (Ctrl+-)", () => ZoomRequested?.Invoke(Math.Round(currentZoom - .1, 2)), 26, 14);
        zoomIn = IconBtn("plus", "放大 (Ctrl++)", () => ZoomRequested?.Invoke(Math.Round(currentZoom + .1, 2)), 26, 14);
        zoomPresetBtn = new Button
        {
            Content = zoomLabel, Height = 26, MinHeight = 0, MinWidth = 0, Padding = default,
            Background = Brushes.Transparent, BorderThickness = default, CornerRadius = new CornerRadius(4),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "tool" }
        };
        AutomationProperties.SetName(zoomLabel, "画布缩放比例");
        AutomationProperties.SetName(zoomPresetBtn, "缩放比例预设");
        ToolTip.SetTip(zoomPresetBtn, "点击选择缩放比例");
        var zoomMenu = new ContextMenu();
        foreach (var (label, scale) in new (string, double?)[] { ("适合窗口", null), ("25%", 0.25), ("50%", 0.5), ("75%", 0.75), ("100%", 1.0), ("150%", 1.5), ("200%", 2.0) })
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => { if (scale is null) FitRequested?.Invoke(); else ZoomRequested?.Invoke(scale.Value); };
            zoomMenu.Items.Add(item);
        }
        zoomPresetBtn.ContextMenu = zoomMenu;
        zoomPresetBtn.Click += (_, _) => zoomMenu.Open(zoomPresetBtn);
        zoomGrid.Children.Add(zoomOut);
        Grid.SetColumn(zoomPresetBtn, 1); zoomGrid.Children.Add(zoomPresetBtn);
        Grid.SetColumn(zoomIn, 2); zoomGrid.Children.Add(zoomIn);
        trailing.Children.Add(new Border
        {
            Height = 30, Width = 104, Background = StudioTheme.SubtleSurface, BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Child = zoomGrid
        });

        exportBtn = SecondaryButton("export", "导出", () => ExportRequested?.Invoke());
        ToolTip.SetTip(exportBtn, "导出当前模板预览图");
        trailing.Children.Add(exportBtn);

        var moreButton = IconBtn("dots-three", "更多模板操作");
        moreButton.Click += (_, _) => OpenMoreMenu(moreButton);
        trailing.Children.Add(moreButton);

        saveLabel = primaryAction ?? (instanceMode ? "完成" : "保存");
        saveText.Text = saveLabel;
        var saveContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(saveIcon, Brushes.White);
        saveContent.Children.Add(saveIcon); saveContent.Children.Add(saveSpinner); saveContent.Children.Add(saveText);
        save = new Button
        {
            Content = saveContent, MinWidth = 72, Height = 30, MinHeight = 0, Padding = new Thickness(12, 0),
            Background = StudioTheme.Accent, Foreground = Brushes.White, BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(7), Cursor = new Cursor(StandardCursorType.Hand),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "color-action" }
        };
        save.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover")) { Setters = { new Setter(BackgroundProperty, StudioTheme.AccentHover) } });
        save.Styles.Add(new Style(s => s.OfType<Button>().Class(":pressed")) { Setters = { new Setter(BackgroundProperty, StudioTheme.AccentPressed) } });
        DisabledStyle(save);
        AutomationProperties.SetName(save, primaryAction ?? (instanceMode ? "应用到工作台" : "保存"));
        ToolTip.SetTip(save, instanceMode ? "应用到工作台 (Ctrl+S)" : "保存模板 (Ctrl+S)");
        save.Click += (_, _) => SaveRequested?.Invoke();
        trailing.Children.Add(new Border { Child = save, CornerRadius = new CornerRadius(7), BoxShadow = StudioTheme.PrimaryButtonShadow });

        Grid.SetColumn(trailing, 2);
        grid.Children.Add(trailing);
        Child = grid;
        Present("未命名模板", false, false, false, 1);
    }

    public void ShowCollageComponent(bool collage) => addPhotoFrame.IsVisible = collage;

    public void SetBackButtonVisible(bool visible) => backButton.IsVisible = visible;

    public void Present(string templateName, bool isDirty, bool canUndo, bool canRedo, double scale,
        bool saving = false, bool snapping = true)
    {
        isSaving = saving;
        snapEnabled = snapping;
        name.Text = templateName;
        ToolTip.SetTip(name, isDirty ? $"{templateName}（有未保存更改）" : templateName);
        dirty.IsVisible = isDirty;
        undo.IsEnabled = canUndo;
        redo.IsEnabled = canRedo;
        currentZoom = scale;
        zoomLabel.Text = $"{Math.Round(scale * 100):0}%";
        zoomOut.IsEnabled = scale > TemplateCanvas.MinimumZoom;
        zoomIn.IsEnabled = scale < TemplateCanvas.MaximumZoom;
        addContainer.IsEnabled = addText.IsEnabled = addLogo.IsEnabled = addLine.IsEnabled = addPhotoFrame.IsEnabled = !saving;
        exportBtn.IsEnabled = !saving;
        UpdateSnapAppearance();
        save.IsEnabled = !saving;
        saveText.Text = saving ? "保存中" : saveLabel;
        saveIcon.IsVisible = !saving;
        saveSpinner.IsVisible = saving;
        saveSpinner.Classes.Set("spinning", saving && attached);
    }

    public void PresentInsertTargets(WMContainer? containerTarget, WMContainer? layerTarget)
    {
        SetTip(addContainer, "容器", containerTarget);
        SetTip(addText, "文字", layerTarget);
        SetTip(addLogo, "图标", layerTarget);
        SetTip(addLine, "分割线", layerTarget);

        static void SetTip(Button button, string layer, WMContainer? destination)
        {
            var name = string.IsNullOrWhiteSpace(destination?.Name) ? "容器" : destination.Name;
            ToolTip.SetTip(button, destination is null ? $"添加{layer}到画布" : $"添加{layer}到「{name}」");
        }
    }

    private Button QuickAddButton(string icon, string label, IBrush tint, Type nodeType)
    {
        var glyph = new PhosphorIcon(icon) { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(glyph, tint);
        var text = new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeight.Medium, Foreground = StudioTheme.InkPrimary, VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { glyph, text } };
        var button = new Button
        {
            Content = content, Height = 26, MinHeight = 0, MinWidth = 0, Padding = new Thickness(8, 0),
            Background = Brushes.Transparent, BorderThickness = default, CornerRadius = new CornerRadius(5),
            Cursor = new Cursor(StandardCursorType.Hand), Classes = { "tool" }
        };
        button.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover")) { Setters = { new Setter(BackgroundProperty, StudioTheme.ChromeSurface) } });
        AutomationProperties.SetName(button, "添加" + label);
        ToolTip.SetTip(button, $"添加{label}");
        button.Click += (_, _) => QuickAddRequested?.Invoke(nodeType);
        return button;
    }

    private Button CreateSnapButton()
    {
        var icon = new PhosphorIcon("crosshair") { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
        var text = new TextBlock { Text = "吸附", FontSize = 11, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
        var button = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { icon, text } },
            Height = 30, MinHeight = 0, MinWidth = 0, Padding = new Thickness(8, 0),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
            Cursor = new Cursor(StandardCursorType.Hand), Classes = { "color-action" }
        };
        AutomationProperties.SetName(button, "切换智能对齐吸附");
        ToolTip.SetTip(button, "智能对齐吸附（拖动时按住 Alt 可临时关闭）");
        button.Click += (_, _) =>
        {
            snapEnabled = !snapEnabled;
            UpdateSnapAppearance();
            SnapToggled?.Invoke(snapEnabled);
        };
        return button;
    }

    private void UpdateSnapAppearance()
    {
        snapToggle.Background = snapEnabled ? StudioTheme.AccentSoft : StudioTheme.SubtleSurface;
        snapToggle.BorderBrush = snapEnabled ? StudioTheme.AccentBorder : StudioTheme.Border;
        snapToggle.Foreground = snapEnabled ? StudioTheme.Accent : StudioTheme.InkSecondary;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    { base.OnAttachedToVisualTree(e); attached = true; saveSpinner.Classes.Set("spinning", isSaving); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    { attached = false; saveSpinner.Classes.Remove("spinning"); base.OnDetachedFromVisualTree(e); }

    private static Border Divider() => new()
    {
        Width = 1, Height = 18, Margin = new Thickness(2, 0),
        Background = StudioTheme.Border, VerticalAlignment = VerticalAlignment.Center
    };

    private static Button SecondaryButton(string icon, string label, Action action)
    {
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center,
            Children = { new PhosphorIcon(icon) { Width = 15, Height = 15 }, new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center } }
        };
        var button = new Button
        {
            Content = content, Height = 30, MinHeight = 0, MinWidth = 0, Padding = new Thickness(10, 0),
            Background = StudioTheme.SubtleSurface, Foreground = StudioTheme.InkPrimary,
            BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
            Cursor = new Cursor(StandardCursorType.Hand), Classes = { "color-action" }
        };
        button.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover")) { Setters = { new Setter(BackgroundProperty, StudioTheme.HoverSurface) } });
        DisabledStyle(button);
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    private static Button IconBtn(string icon, string label, Action? action = null, int size = 30, int iconSize = 18)
    {
        var button = new Button
        {
            Content = new PhosphorIcon(icon) { Width = iconSize, Height = iconSize },
            Width = size, Height = size, MinWidth = 0, MinHeight = 0, Padding = default,
            BorderThickness = default, CornerRadius = new CornerRadius(7),
            Background = Brushes.Transparent, Foreground = StudioTheme.InkPrimary,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand), Classes = { "tool" }
        };
        button.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover")) { Setters = { new Setter(BackgroundProperty, StudioTheme.SubtleSurface) } });
        DisabledStyle(button);
        ToolTip.SetTip(button, label);
        AutomationProperties.SetName(button, label);
        if (action is not null) button.Click += (_, _) => action();
        return button;
    }

    private static void DisabledStyle(Button button) => button.Styles.Add(new Style(s => s.OfType<Button>().Class(":disabled")) { Setters = { new Setter(OpacityProperty, .38d) } });
    private void OpenMoreMenu(Control anchor)
    {
        var placement = MoreMenu.Placement;
        var target = MoreMenu.PlacementTarget;
        try
        {
            MoreMenu.Placement = PlacementMode.BottomEdgeAlignedLeft;
            MoreMenu.PlacementTarget = anchor;
            MoreMenu.Open(this);
        }
        finally
        {
            MoreMenu.Placement = placement;
            MoreMenu.PlacementTarget = target;
        }
    }

    private static bool IsContextKey(KeyEventArgs args) => args.Key == Key.Apps || args.Key == Key.F10 && args.KeyModifiers.HasFlag(KeyModifiers.Shift);
    private static Grid CreateSpinner()
    {
        var spinner = new Grid { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, RenderTransform = new RotateTransform(), RenderTransformOrigin = RelativePoint.Center };
        spinner.Children.Add(new global::Avalonia.Controls.Shapes.Ellipse { Width = 13, Height = 13, Stroke = StudioTheme.Brush("#73FFFFFF"), StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        spinner.Children.Add(new global::Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M 2.61,2.61 A 5.5,5.5 0 0 1 10.39,2.61"), Stroke = Brushes.White, StrokeThickness = 2 });
        AutomationProperties.SetName(spinner, "正在保存");
        spinner.Styles.Add(new Style(s => s.OfType<Grid>().Class("spinning")) { Animations = { new Animation { Duration = TimeSpan.FromMilliseconds(700), Easing = new LinearEasing(), IterationCount = IterationCount.Infinite, Children = { new KeyFrame { Cue = new Cue(0), Setters = { new Setter(RotateTransform.AngleProperty, 0d) } }, new KeyFrame { Cue = new Cue(1), Setters = { new Setter(RotateTransform.AngleProperty, 360d) } } } } } });
        return spinner;
    }
}
