using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>Crop, color and multi-frame sidebar chrome. Images and operations remain owned by the workbench.</summary>
public sealed class DesktopModeSidebar : UserControl
{
    private static readonly AttachedProperty<bool> ShowFocusOutlineProperty =
        AvaloniaProperty.RegisterAttached<DesktopModeSidebar, Button, bool>("ShowFocusOutline");
    private readonly NativeCssTextBlock kicker = Text("", 11, 16.5, "#7B8492", 760), title = Text("", 16, 19.2, "#182131", 760);
    private readonly NativeCssTextBlock hintTitle = Text("", 12, 18, "#1F2937", 760), hintText = Text("", 11, 15.95, "#6B7280");
    private readonly Border hint, actions, shortcuts;
    private readonly Grid referenceCard;
    private readonly Button choose, reset, reference;
    private readonly Grid referencePicture = new() { Width = 62, Height = 48 };
    private readonly NativeCssTextBlock referenceName = Text("", 11, 15.95, "#6B7280");
    private readonly NativeCssTextBlock presetCount = Text("", 11, 16.5, "#7B8492", 760);
    private readonly StackPanel presetRows = new() { Spacing = 7 }, frameRows = new() { Spacing = 7 };
    private readonly Border presetEmpty;
    private readonly Grid asset;
    private readonly ScrollViewer scroll;
    private readonly Dictionary<string, PresetRow> presets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FrameRow> frames = new(StringComparer.Ordinal);
    private WMWorkspaceMode mode;
    private (string? Id, long Generation) context;
    public event Action? ChooseReferenceRequested, ResetColorRequested;
    public event Action<string>? PresetRequested, FrameToggled;

    public DesktopModeSidebar()
    {
        UseLayoutRounding = false; ClipToBounds = true;
        FontFamily = new FontFamily("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,*") };
        var heading = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Left }; heading.Children.Add(kicker); heading.Children.Add(title);
        var header = new Border { Child = heading, Padding = new Thickness(14, 16, 14, 10) }; root.Children.Add(header);
        hintText.Margin = new Thickness(0, 3, 0, 0); hintText.TextWrapping = TextWrapping.Wrap;
        var hintCopy = new StackPanel { Spacing = 5 }; hintCopy.Children.Add(hintTitle); hintCopy.Children.Add(hintText);
        hint = new Border { Child = hintCopy, Background = Brushes.White, BorderBrush = Brush("#2964748B"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(12, 11), Margin = new Thickness(12, 0, 12, 12) };
        Grid.SetRow(hint, 3); root.Children.Add(hint);
        var keys = new StackPanel { Spacing = 8 };
        foreach (var (key, description) in new[] { ("滚轮", "缩放"), ("方向键", "微调"), ("Shift", "加速"), ("Enter", "应用"), ("Esc", "取消") })
        {
            var keyText = Text(key, 10, 15, "#344054"); keyText.TextAlignment = TextAlignment.Center;
            var keycap = new Border { Child = keyText, MinWidth = 52, Height = 24, Padding = new Thickness(6, 3), BorderBrush = Brush("#DCE2EA"), BorderThickness = new Thickness(1, 1, 1, 2), CornerRadius = new CornerRadius(5), Background = Brushes.White,
                BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 3, Blur = 1, Spread = -2, Color = Color.Parse("#33000000") }, [new BoxShadow { OffsetY = 2, Blur = 2, Color = Color.Parse("#24000000") }, new BoxShadow { OffsetY = 1, Blur = 5, Color = Color.Parse("#1F000000") }]) };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Height = 24 }; row.Children.Add(keycap);
            var copy = Text(description, 11, 16.5, "#687386"); copy.HorizontalAlignment = HorizontalAlignment.Right; copy.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(copy, 1); row.Children.Add(copy); keys.Children.Add(row);
            Id(row, "sidebar-shortcut-row"); Id(keycap, "sidebar-shortcut-key");
        }
        shortcuts = new Border { Child = keys, Padding = new Thickness(12, 2) }; Grid.SetRow(shortcuts, 4); root.Children.Add(shortcuts);
        choose = Action("从参考图生成风格"); reset = Action("新建空白调色");
        choose.Click += (_, _) => { if (CanColor(choose)) ChooseReferenceRequested?.Invoke(); };
        reset.Click += (_, _) => { if (CanColor(reset)) ResetColorRequested?.Invoke(); };
        var commands = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8, Height = 32 }; commands.Children.Add(choose); Grid.SetColumn(reset, 1); commands.Children.Add(reset);
        actions = new Border { Child = commands, Padding = new Thickness(12, 0, 12, 10) }; Grid.SetRow(actions, 1); root.Children.Add(actions);
        referencePicture.Clip = new RectangleGeometry(new Rect(0, 0, 62, 48), 7, 7);
        var referenceCopy = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center }; referenceCopy.Children.Add(Text("参考图", 12, 18, "#1F2937", 760)); referenceCopy.Children.Add(referenceName); referenceName.TextTrimming = TextTrimming.CharacterEllipsis;
        var change = Text("重新选择", 10, 15, "#657184"); change.VerticalAlignment = VerticalAlignment.Center;
        var referenceBody = new Grid { ColumnDefinitions = new ColumnDefinitions("62,*,Auto"), ColumnSpacing = 10 }; referenceBody.Children.Add(referencePicture); Grid.SetColumn(referenceCopy, 1); referenceBody.Children.Add(referenceCopy); Grid.SetColumn(change, 2); referenceBody.Children.Add(change);
        reference = Button("重新选择调色参考图", referenceBody, "desktop-sidebar-card");
        reference.Padding = new Thickness(8); reference.BorderThickness = new Thickness(1); reference.CornerRadius = new CornerRadius(9); reference.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Hover(reference, "#FFFFFF", "#F1F3F6");
        reference.Styles.Add(new Style(selector => selector.OfType<Button>()) { Setters = { new Setter(BorderBrushProperty, Brush("#2964748B")) } });
        reference.Styles.Add(new Style(selector => selector.OfType<Button>().Class(":pointerover")) { Setters = { new Setter(BorderBrushProperty, Brush("#3D475569")) } });
        reference.Click += (_, _) => { if (CanColor(reference)) ChooseReferenceRequested?.Invoke(); };
        referenceCard = new Grid { Margin = new Thickness(12, 0, 12, 12), Children = { reference, FocusOutline(reference, "#101010", 1, 0) } };
        Grid.SetRow(referenceCard, 2); root.Children.Add(referenceCard);
        asset = new Grid { RowDefinitions = new RowDefinitions("18,8,Auto,Auto"), Margin = new Thickness(12, 0, 12, 34), VerticalAlignment = VerticalAlignment.Top };
        var section = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") }; var sectionTitle = Text("调色风格", 12, 18, "#3B4658", 760); sectionTitle.HorizontalAlignment = HorizontalAlignment.Left; section.Children.Add(sectionTitle); presetCount.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(presetCount, 1); section.Children.Add(presetCount); asset.Children.Add(section); Grid.SetRow(presetRows, 2); asset.Children.Add(presetRows);
        var emptyCopy = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        var emptyIcon = new PhosphorIcon("sliders-horizontal") { Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Center };
        TextElement.SetForeground(emptyIcon, StudioTheme.InkMuted);
        var emptyTitle = Text("暂无已保存的调色风格", 12, 16, "#475569", 600); emptyTitle.TextAlignment = TextAlignment.Center;
        var emptyHint = Text("从参考图提取或手工微调后，点击右侧「保存调色风格」即可随时复用。", 11, 16, "#94A3B8"); emptyHint.TextAlignment = TextAlignment.Center; emptyHint.TextWrapping = TextWrapping.Wrap;
        emptyCopy.Children.Add(emptyIcon); emptyCopy.Children.Add(emptyTitle); emptyCopy.Children.Add(emptyHint);
        presetEmpty = new Border { Child = emptyCopy, Background = StudioTheme.ChromeSurface, BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 18), Margin = new Thickness(0, 4, 0, 0), IsVisible = false };
        Grid.SetRow(presetEmpty, 3); asset.Children.Add(presetEmpty);
        frameRows.Margin = new Thickness(12, 0, 12, 16);
        scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top, AllowAutoHide = false };
        scroll.Styles.Add(new Style(s => s.OfType<ScrollBar>()) { Setters = { new Setter(WidthProperty, 10d), new Setter(MinWidthProperty, 0d), new Setter(MaxWidthProperty, 10d) } }); Grid.SetRow(scroll, 5); root.Children.Add(scroll);
        Content = new Border { Child = root, Background = Brush("#F7F8FA"), BorderBrush = Brush("#1A1F2937"), BorderThickness = new Thickness(0, 0, 1, 0) };
        Id(this, "desktop-mode-sidebar"); Id(header, "sidebar-header"); Id(kicker, "sidebar-kicker"); Id(title, "sidebar-title"); Id(hint, "sidebar-hint"); Id(hintTitle, "sidebar-hint-title"); Id(hintText, "sidebar-hint-text"); Id(shortcuts, "sidebar-shortcuts"); Id(actions, "sidebar-actions"); Id(reference, "sidebar-reference"); Id(referencePicture, "sidebar-reference-picture"); Id(referenceCopy, "sidebar-reference-copy"); Id(referenceCopy.Children[0], "sidebar-reference-title"); Id(referenceName, "sidebar-reference-name"); Id(change, "sidebar-reference-change"); Id(scroll, "sidebar-scroll"); Id(asset, "sidebar-asset"); Id(section, "sidebar-section"); Id(section.Children[0], "sidebar-section-title"); Id(presetCount, "sidebar-preset-count");
        Present(new WMWorkspaceState(), null, _ => null, false);
    }

    public void Present(WMWorkspaceState state, IImage? referenceImage, Func<WMWorkspaceMedia, IImage?> thumbnail, bool enabled = true)
    {
        var nextMode = state.TransientEditMode == WMWorkspaceMode.Crop ? WMWorkspaceMode.Crop : state.Mode;
        var nextContext = (state.SessionId, state.SessionGeneration);
        if (nextMode != mode || nextContext != context)
        { presets.Clear(); frames.Clear(); presetRows.Children.Clear(); frameRows.Children.Clear(); scroll.Offset = default; }
        mode = nextMode; context = nextContext;
        kicker.Text = mode switch { WMWorkspaceMode.Crop => "CROP & GEOMETRY", WMWorkspaceMode.ColorGrade => "COLOR STUDIO", WMWorkspaceMode.Collage => "PHOTO COLLAGE", _ => "MULTI-FRAME STACK" };
        title.Text = mode switch { WMWorkspaceMode.Crop => "裁切", WMWorkspaceMode.ColorGrade => "调色", WMWorkspaceMode.Collage => "拼接图片", _ => "多帧合成" };
        var color = mode == WMWorkspaceMode.ColorGrade; var multi = mode == WMWorkspaceMode.MultiFrame; var crop = mode == WMWorkspaceMode.Crop;
        actions.IsVisible = color; referenceCard.IsVisible = color && !string.IsNullOrWhiteSpace(state.ColorGradeTool.Reference.PreviewUrl); hint.IsVisible = crop || multi; shortcuts.IsVisible = crop; scroll.IsVisible = color || multi;
        choose.IsEnabled = reset.IsEnabled = reference.IsEnabled = enabled;
        hintTitle.Text = crop ? "当前照片" : "多帧影像";
        hintText.Text = crop ? "在中央画布拖动图片或裁切框。右侧可精确选择比例、旋转、翻转和拉直角度。" : "勾选连续拍摄照片，用于星轨、降噪或静态星空合成。";
        referenceName.Text = state.ColorGradeTool.Reference.DisplayName ?? ""; Picture(referencePicture, referenceImage);
        if (color)
        {
            if (scroll.Content != asset) scroll.Content = asset;
            presetCount.Text = state.ColorGradeTool.Presets.Count == 0 ? "0 项" : $"{state.ColorGradeTool.Presets.Count} · 点击即预览";
            presetEmpty.IsVisible = state.ColorGradeTool.Presets.Count == 0;
            var ids = state.ColorGradeTool.Presets.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var id in presets.Keys.Where(id => !ids.Contains(id)).ToArray()) { presetRows.Children.Remove(presets[id].Root); presets.Remove(id); }
            for (var i = 0; i < state.ColorGradeTool.Presets.Count; i++)
            {
                var recipe = state.ColorGradeTool.Presets[i];
                if (!presets.TryGetValue(recipe.Id, out var row)) { row = Preset(recipe.Id); presets.Add(recipe.Id, row); }
                row.Name.Text = recipe.Name; AutomationProperties.SetName(row.Button, "应用调色风格 " + recipe.Name); row.Detail.Text = recipe.ReferenceMapping.Enabled ? $"参考 {recipe.ReferenceMapping.Strength:0}%" : "手工"; row.Button.IsEnabled = enabled;
                row.Button.BorderBrush = Brush(recipe.Id == state.ColorGradeTool.SelectedPresetId ? "#BF5090FF" : "#2964748B"); row.Ring.IsVisible = recipe.Id == state.ColorGradeTool.SelectedPresetId;
                Insert(presetRows, row.Root, i);
            }
        }
        else if (multi)
        {
            if (scroll.Content != frameRows) scroll.Content = frameRows;
            var selected = state.Media.Where(item => state.MultiFrameTool.Draft.Roles.GetValueOrDefault(item.Id) is not null).Select(item => item.Id).ToList();
            var ids = state.Media.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var id in frames.Keys.Where(id => !ids.Contains(id)).ToArray()) { frameRows.Children.Remove(frames[id].Root); frames.Remove(id); }
            for (var i = 0; i < state.Media.Count; i++)
            {
                var media = state.Media[i]; if (!frames.TryGetValue(media.Id, out var row)) { row = Frame(media.Id); frames.Add(media.Id, row); }
                var index = selected.IndexOf(media.Id); row.Name.Text = media.DisplayName; row.Button.IsEnabled = enabled; row.Button.Classes.Set("selected", index >= 0);
                row.Button.BorderBrush = Brush(index >= 0 ? "#8C2F81FF" : "#2964748B"); row.Ring.IsVisible = row.Order.IsVisible = index >= 0; row.Number.Text = (index + 1).ToString(); row.Mark.IsVisible = index >= 0; row.Square.Background = index >= 0 ? Brush("#2F81FF") : Brushes.White; row.Square.BorderBrush = index >= 0 ? Brush("#2F81FF") : Brush("#767676");
                AutomationProperties.SetName(row.Button, "合成帧 " + media.DisplayName); AutomationProperties.SetItemStatus(row.Button, index >= 0 ? $"已选择，第 {index + 1} 帧" : "未选择"); Picture(row.Picture, thumbnail(media), true); Insert(frameRows, row.Root, i);
            }
        }
    }
    private bool CanColor(Button button) => mode == WMWorkspaceMode.ColorGrade && button.IsEffectivelyVisible && button.IsEffectivelyEnabled;
    private PresetRow Preset(string id)
    {
        var dot = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), VerticalAlignment = VerticalAlignment.Center, Background = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight, GradientStops = [new(Color.Parse("#A7C7FF"), 0), new(Color.Parse("#F4B266"), 1)] } };
        var name = Text("", 16, double.NaN, "#263247"); name.Padding = new Thickness(10d / 7, 0, 0, 0); name.TextTrimming = TextTrimming.CharacterEllipsis; name.VerticalAlignment = VerticalAlignment.Center;
        var detail = Text("", 11, double.NaN, "#7B8492"); detail.Padding = new Thickness(10d / 7, 0, 0, 0); detail.VerticalAlignment = VerticalAlignment.Center;
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("14,*,Auto"), ColumnSpacing = 9 }; body.Children.Add(dot); Grid.SetColumn(name, 1); body.Children.Add(name); Grid.SetColumn(detail, 2); body.Children.Add(detail);
        var button = Button("应用调色风格", body, "desktop-sidebar-masa"); button.Height = 40; button.Padding = new Thickness(16, 0); button.BorderThickness = new Thickness(1); button.CornerRadius = new CornerRadius(8); button.HorizontalContentAlignment = HorizontalAlignment.Stretch; Hover(button, "#FFFFFF", "#F0F5FF");
        var ring = new Border { BorderBrush = Brush("#2E5090FF"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Margin = new Thickness(1), IsHitTestVisible = false }; var root = new Grid(); root.Children.Add(button); root.Children.Add(ring);
        button.Click += (_, _) => { if (CanColor(button) && presets.TryGetValue(id, out var current) && ReferenceEquals(current.Button, button)) PresetRequested?.Invoke(id); };
        Id(button, "sidebar-preset"); Id(dot, "sidebar-preset-dot"); Id(detail, "sidebar-preset-detail");
        return new PresetRow(root, button, name, detail, ring);
    }
    private FrameRow Frame(string id)
    {
        var picture = new Grid { Width = 46, Height = 38, Background = Brush("#E5EAF1"), Clip = new RectangleGeometry(new Rect(0, 0, 46, 38), 6, 6) };
        var name = Text("", 12, 18, "#1F2937", 680); name.TextTrimming = TextTrimming.CharacterEllipsis; name.VerticalAlignment = VerticalAlignment.Center;
        var square = new Border { Width = 15, Height = 15, CornerRadius = new CornerRadius(2), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var mark = new PhosphorIcon("check") { Width = 12, Height = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; TextElement.SetForeground(mark, Brushes.White);
        var check = new Grid { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false }; check.Children.Add(square); check.Children.Add(mark);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("46,*,24"), ColumnSpacing = 9 }; body.Children.Add(picture); Grid.SetColumn(name, 1); body.Children.Add(name); Grid.SetColumn(check, 2); body.Children.Add(check);
        var button = Button("合成帧", new StackTrack { Child = body }, "desktop-sidebar-card"); button.Height = 50; button.Padding = new Thickness(8, 6); button.BorderThickness = new Thickness(1); button.CornerRadius = new CornerRadius(8); button.HorizontalContentAlignment = HorizontalAlignment.Stretch; Hover(button, "#FFFFFF", "#F0F5FF"); button.Styles.Add(new Style(s => s.OfType<Button>().Class("selected")) { Setters = { new Setter(BackgroundProperty, Brush("#EEF5FF")) } });
        button.Click += (_, _) => { if (mode == WMWorkspaceMode.MultiFrame && button.IsEffectivelyVisible && button.IsEffectivelyEnabled && frames.TryGetValue(id, out var current) && ReferenceEquals(current.Button, button)) FrameToggled?.Invoke(id); };
        var number = Text("", 10, 15, "#FFFFFF", 700); number.TextAlignment = TextAlignment.Center;
        var order = new Border { Child = number, Background = Brush("#1769D2"), BorderBrush = Brushes.White, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(999), MinWidth = 20, MaxWidth = 28, Height = 20, Padding = new Thickness(4, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(44, 4, 0, 0), IsHitTestVisible = false };
        var ring = new Border { BorderBrush = Brush("#2E5090FF"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Margin = new Thickness(1), IsHitTestVisible = false };
        var root = new Grid { Children = { button, ring, order, FocusOutline(button, "#52475569", 2, 1) } };
        Id(button, "sidebar-frame"); Id(picture, "sidebar-frame-picture"); Id(name, "sidebar-frame-name"); Id(check, "sidebar-frame-check"); Id(square, "sidebar-frame-square"); Id(order, "sidebar-frame-order");
        return new FrameRow(root, button, picture, name, order, number, ring, square, mark);
    }
    private static void Picture(Grid target, IImage? image, bool placeholder = false)
    {
        if (image is not null && (target.Children.FirstOrDefault() as Image)?.Source != image) { target.Children.Clear(); target.Children.Add(new Image { Source = image, Stretch = Stretch.UniformToFill }); }
        else if (image is null && target.Children.FirstOrDefault() is not PhosphorIcon)
        { target.Children.Clear(); if (placeholder) target.Children.Add(new PhosphorIcon("image") { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0) }); }
    }
    private static void Insert(Panel panel, Control control, int index) { if (panel.Children.IndexOf(control) != index) { panel.Children.Remove(control); panel.Children.Insert(index, control); } }
    private static Button Action(string text)
    {
        var copy = Text(text, 12, 18, "#263247", 680); copy.Padding = new Thickness(15d / 14, 0, 0, 0); copy.TextAlignment = TextAlignment.Center;
        // The original clips the outer button; a centered label can extend into its padding.
        copy.ClipToBounds = false;
        var result = Button(text, copy, "desktop-sidebar-masa"); result.Height = 32; result.Padding = new Thickness(10, 0); result.CornerRadius = new CornerRadius(7); result.ClipToBounds = true;
        Hover(result, "#EEF1F5", "#F0F5FF"); Id(result, "sidebar-action"); return result;
    }
    private static Button Button(string name, Control content, string style)
    {
        var button = style == "desktop-sidebar-masa" ? new DesktopRippleButton() : new Button();
        button.Content = content;
        button.Foreground = Brush("#263247");
        button.MinWidth = button.MinHeight = 0;
        button.Padding = button.BorderThickness = default;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.Classes.Add(style);
        AutomationProperties.SetName(button, name);
        return button;
    }
    private static Border FocusOutline(Button button, string color, double thickness, double offset)
    {
        var outset = thickness + offset;
        var outline = new Border
        {
            Name = "SidebarFocusOutline", IsHitTestVisible = false,
            BorderBrush = Brush(color), BorderThickness = new Thickness(thickness),
            CornerRadius = new CornerRadius(button.CornerRadius.TopLeft + outset), Margin = new Thickness(-outset)
        };
        // Render beside the button so the stroke can extend beyond it and is still clipped by the sidebar viewport.
        button.Styles.Add(new Style(selector => selector.OfType<Button>().Class(":focus-visible").Not(s => s.Class(":disabled")))
        {
            Setters = { new Setter(ShowFocusOutlineProperty, true) }
        });
        outline.Bind(IsVisibleProperty, button.GetObservable(ShowFocusOutlineProperty));
        return outline;
    }
    private static void Hover(Button button, string normal, string hover) { button.Styles.Add(new Style(s => s.OfType<Button>()) { Setters = { new Setter(BackgroundProperty, Brush(normal)) } }); button.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover")) { Setters = { new Setter(BackgroundProperty, Brush(hover)) } }); }
    private static NativeCssTextBlock Text(string value, double size, double line, string color, int weight = 400) => new() { Text = value, FontSize = size, LineHeight = line, FontWeight = (FontWeight)weight, Foreground = Brush(color) };
    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
    private static void Id(Control control, string id) => AutomationProperties.SetAutomationId(control, id);
    private sealed record PresetRow(Grid Root, Button Button, TextBlock Name, TextBlock Detail, Border Ring);
    private sealed record FrameRow(Grid Root, Button Button, Grid Picture, TextBlock Name, Border Order, TextBlock Number, Border Ring, Border Square, PhosphorIcon Mark);
    // CSS keeps a38px min-content grid row in the50px card's36px content box.
    private sealed class StackTrack : Decorator
    {
        protected override Size MeasureOverride(Size available) { Child!.Measure(new Size(available.Width, double.PositiveInfinity)); return new Size(Child.DesiredSize.Width, 36); }
        protected override Size ArrangeOverride(Size final) { Child!.Arrange(new Rect(0, 0, final.Width, 38)); return final; }
    }
}
