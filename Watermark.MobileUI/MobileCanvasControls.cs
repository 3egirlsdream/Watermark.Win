using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

/// <summary>The five original mobile canvas property groups over the canonical template editor.</summary>
public sealed class MobileCanvasControls : IDisposable
{
    private const WMTemplateChangeKind Changes = WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint;
    private readonly Func<WMTemplateEditorState?> getEditor;
    private readonly Func<bool> canEdit;
    private readonly IWMHapticFeedback? haptic;
    private readonly IWMSystemBackDispatcher? back;
    private readonly Func<(int Width, int Height)>? sourceSize;
    private readonly List<Action<WMCanvas, bool, bool>> presenters = [];
    private readonly List<MobileNumericField> fields = [];
    private readonly List<InspectorColorField> colors = [];
    private readonly List<Control> inputs = [];
    private readonly List<Action> inputCommits = [];
    private readonly List<TextBlock> inputErrors = [];
    private WMTemplateEditorState? presented, transaction;
    private bool syncing, disposed;
    public IReadOnlyDictionary<WMMobileEditorTool, Control> Views { get; }
    public event Action<string, bool>? Notice;
    public event Action? ChoosePrimaryRequested;
    public string? ValidationMessage { get; private set; }

    public MobileCanvasControls(Func<WMTemplateEditorState?> editor, Func<bool> canEdit, IWMHapticFeedback? haptic = null, IWMSystemBackDispatcher? back = null, Func<(int Width, int Height)>? sourceSize = null)
    {
        getEditor = editor; this.canEdit = canEdit; this.haptic = haptic; this.back = back; this.sourceSize = sourceSize;
        var canvas = Section("画布"); var size = Section("尺寸"); var insets = Section("画布边距"); var frame = Section("外框"); var image = Section("图片效果");
        Options(canvas, "尺寸策略", c => c.CanvasSizing.Mode, (c, value) => { c.CanvasSizing.Mode = value; if (value == WMCanvasSizingMode.FollowPrimary) WMPosterAssetSlots.EnsurePrimary(c); WMPosterTemplateMigration.SynchronizeCompatibilityProperties(c); },
            [(WMCanvasSizingMode.FollowPrimary, "跟随主图", "image"), (WMCanvasSizingMode.Fixed, "固定画布", "frame-corners")]);
        Color(canvas, "背景颜色", c => c.BackgroundColor, (c, value) => c.BackgroundColor = value);
        Toggle(canvas, "启用主图", c => c.HasPrimaryImage, (c, value) => { WMPosterAssetSlots.SetPrimaryEnabled(c, value); WMPosterTemplateMigration.SynchronizeCompatibilityProperties(c); }, c => c.CanvasSizing.Mode != WMCanvasSizingMode.FollowPrimary);
        var primary = new StackPanel { Spacing = 10 };
        var resource = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 6 }; var path = MobileVisuals.Text("", 10, MobileVisuals.Muted); path.TextTrimming = TextTrimming.CharacterEllipsis; resource.Children.Add(path);
        var choose = Action("选择默认主图", "选择", () => ChoosePrimaryRequested?.Invoke()); var clear = Action("清除默认主图", "清除", () => Mutate("清除默认图片", c => { c.Path = ""; if (WMPosterAssetSlots.FindPrimary(c) is { } slot) slot.DefaultAssetId = null; }));
        Grid.SetColumn(choose, 1); resource.Children.Add(choose); Grid.SetColumn(clear, 2); resource.Children.Add(clear); primary.Children.Add(resource);
        presenters.Add((c, _, _) => { primary.IsVisible = c.HasPrimaryImage; path.Text = string.IsNullOrWhiteSpace(c.Path) ? "默认主图 · 未选择" : System.IO.Path.GetFileName(c.Path); clear.IsEnabled = canEdit() && !string.IsNullOrWhiteSpace(c.Path); });
        Options(primary, "主图填充", c => WMPosterAssetSlots.FindPrimary(c)?.Fit ?? WMPosterAssetFit.Cover, (c, value) => WMPosterAssetSlots.EnsurePrimary(c).Fit = value,
            [(WMPosterAssetFit.Cover, "覆盖", "crop"), (WMPosterAssetFit.Contain, "包含", "corners-out"), (WMPosterAssetFit.Fill, "拉伸", "resize")]);
        Number(primary, "裁切比例（0 为自由）", ReadPrimaryAspect, SetPrimaryAspect, 0, 10, .01);
        Number(primary, "微调旋转", c => WMPosterAssetSlots.FindPrimary(c)?.Crop.Settings?.StraightenDegrees ?? WMPosterAssetSlots.FindPrimary(c)?.Crop.RotationDegrees ?? 0, SetPrimaryRotation, -30, 30, .1, "°");
        var vpWrap = new StackPanel { Spacing = 8 };
        Toggle(vpWrap, "启用自定义主图视口", c => c.PrimaryViewport is not null, (c, v) => c.PrimaryViewport = v ? (c.PrimaryViewport ?? new WMPrimaryViewport()) : null, c => c.CanvasSizing.Mode == WMCanvasSizingMode.Fixed);
        var vpFields = new StackPanel { Spacing = 6 };
        Number(vpFields, "视口左边距", c => c.PrimaryViewport?.Left ?? 8, (c, v) => { if (c.PrimaryViewport is { } vp) vp.Left = v; }, -50, 150, .5, "%");
        Number(vpFields, "视口顶边距", c => c.PrimaryViewport?.Top ?? 8, (c, v) => { if (c.PrimaryViewport is { } vp) vp.Top = v; }, -50, 150, .5, "%");
        Number(vpFields, "视口宽度", c => c.PrimaryViewport?.Width ?? 84, (c, v) => { if (c.PrimaryViewport is { } vp) vp.Width = v; }, 1, 100, .5, "%");
        Number(vpFields, "视口高度", c => c.PrimaryViewport?.Height ?? 56, (c, v) => { if (c.PrimaryViewport is { } vp) vp.Height = v; }, 1, 100, .5, "%");
        Number(vpFields, "视口圆角", c => c.PrimaryViewport?.CornerRadius ?? 0, (c, v) => { if (c.PrimaryViewport is { } vp) vp.CornerRadius = v; }, 0, 50, .5, "%");
        Number(vpFields, "视口旋转", c => c.PrimaryViewport?.Rotation ?? 0, (c, v) => { if (c.PrimaryViewport is { } vp) vp.Rotation = v; }, -180, 179.9, .5, "°");
        Number(vpFields, "视口层叠", c => c.PrimaryViewport?.ZIndex ?? 0, (c, v) => { if (c.PrimaryViewport is { } vp) vp.ZIndex = (int)v; }, -20, 20, 1);
        vpWrap.Children.Add(vpFields);
        primary.Children.Add(vpWrap);
        presenters.Add((c, _, _) => { vpWrap.IsVisible = c.CanvasSizing.Mode == WMCanvasSizingMode.Fixed; vpFields.IsVisible = c.PrimaryViewport is not null; });
        canvas.Children.Add(primary);
        var sheetWrap = new StackPanel { Spacing = 8 };
        Toggle(sheetWrap, "启用画纸偏转与底衬", c => c.SheetPresentation is not null, (c, v) => c.SheetPresentation = v ? (c.SheetPresentation ?? new WMSheetPresentation()) : null);
        var sheetFields = new StackPanel { Spacing = 6 };
        Color(sheetFields, "衬底颜色", c => c.SheetPresentation?.BackdropColor ?? "#EFEBE3FF", (c, v) => { if (c.SheetPresentation is { } sp) sp.BackdropColor = v; });
        Number(sheetFields, "偏转角度", c => c.SheetPresentation?.Rotation ?? 0, (c, v) => { if (c.SheetPresentation is { } sp) sp.Rotation = v; }, -180, 179.9, .5, "°");
        Number(sheetFields, "画纸缩放", c => c.SheetPresentation?.Scale ?? 0.88, (c, v) => { if (c.SheetPresentation is { } sp) sp.Scale = v; }, 0.5, 1.0, 0.01);
        Number(sheetFields, "画纸圆角", c => c.SheetPresentation?.CornerRadius ?? 0.6, (c, v) => { if (c.SheetPresentation is { } sp) sp.CornerRadius = v; }, 0, 15, 0.1, "%");
        Number(sheetFields, "画纸阴影", c => c.SheetPresentation?.ShadowRange ?? 22, (c, v) => { if (c.SheetPresentation is { } sp) sp.ShadowRange = v; }, 0, 80, 1);
        Color(sheetFields, "阴影颜色", c => c.SheetPresentation?.ShadowColor ?? "#0000002E", (c, v) => { if (c.SheetPresentation is { } sp) sp.ShadowColor = v; });
        Color(sheetFields, "边缘颜色", c => c.SheetPresentation?.EdgeColor ?? "#00000016", (c, v) => { if (c.SheetPresentation is { } sp) sp.EdgeColor = v; });
        Number(sheetFields, "边缘线宽", c => c.SheetPresentation?.EdgeWidth ?? 0.08, (c, v) => { if (c.SheetPresentation is { } sp) sp.EdgeWidth = v; }, 0, 5, 0.02, "%");
        VisualCards(sheetFields, "边缘样式", c => c.SheetPresentation?.EdgeStyle ?? WMBorderStyle.Solid, (c, v) => { if (c.SheetPresentation is { } sp) sp.EdgeStyle = v; },
            [(WMBorderStyle.Solid, "实线"), (WMBorderStyle.Dashed, "虚线"), (WMBorderStyle.Dotted, "点线"), (WMBorderStyle.DashDot, "点划线")],
            InspectorVisualPreviews.BorderStyle);
        sheetWrap.Children.Add(sheetFields);
        canvas.Children.Add(sheetWrap);
        presenters.Add((c, _, _) => sheetFields.IsVisible = c.SheetPresentation is not null);
        var fixedSize = new StackPanel { Spacing = 8 }; Number(fixedSize, "宽度（像素）", c => c.CanvasSizing.ReferenceWidth, (c, value) => c.CanvasSizing.ReferenceWidth = (int)value, 1, 30000, 1);
        Number(fixedSize, "高度（像素）", c => c.CanvasSizing.ReferenceHeight, (c, value) => c.CanvasSizing.ReferenceHeight = (int)value, 1, 30000, 1);
        Ratio(fixedSize, "画布比例", c => $"{c.CanvasSizing.ReferenceWidth}:{c.CanvasSizing.ReferenceHeight}", (c, value) => { var ratio = WMAspectRatio.Parse(value) ?? throw new ArgumentException("画布比例请使用正数，例如 3:2。"); c.CanvasSizing.SetRatio(ratio.Width, ratio.Height); WMPosterTemplateMigration.SynchronizeCompatibilityProperties(c); });
        var follows = Hint("最终尺寸由每张主图决定，并保留现有图片边距扩展。"); size.Children.Add(fixedSize); size.Children.Add(follows); presenters.Add((c, _, _) => { fixedSize.IsVisible = c.CanvasSizing.Mode == WMCanvasSizingMode.Fixed; follows.IsVisible = !fixedSize.IsVisible; });
        foreach (var (id, label) in new[] { ("Top", "上"), ("Right", "右"), ("Bottom", "下"), ("Left", "左") })
            Number(insets, label, c => id switch { "Top" => c.BorderThickness.Top, "Right" => c.BorderThickness.Right, "Bottom" => c.BorderThickness.Bottom, _ => c.BorderThickness.Left }, (c, value) => { switch (id) { case "Top": c.BorderThickness.Top = value; break; case "Right": c.BorderThickness.Right = value; break; case "Bottom": c.BorderThickness.Bottom = value; break; default: c.BorderThickness.Left = value; break; } }, 0, 50, 1, "%");
        insets.Spacing = 4; foreach (var field in insets.Children.OfType<MobileNumericField>()) field.MinHeight = 40;
        var equalBorders = Section("边框等宽");
        var borderSides = new CanvasBorderWidthField(new WMBorderSameWidth(), (label, change) =>
        {
            if (disposed || syncing || !canEdit() || getEditor() is null) return;
            Mutate(label, c => change(c.BorderSameWidth)); haptic?.Perform();
        }, touch: true);
        equalBorders.Children.Add(borderSides); insets.Children.Add(equalBorders); inputs.Add(borderSides);
        presenters.Add((c, _, _) => { equalBorders.IsVisible = c.HasPrimaryImage; borderSides.Present(c.BorderSameWidth); });
        var frameCards = Switches(frame, "外框操作"); var imageCards = Switches(image, "图片操作");
        Toggle(frame, "启用外框", c => c.FrameProperties.Enabled, (c, value) => c.FrameProperties.Enabled = value, cards: frameCards);
        Toggle(frame, "背景透明", c => c.FrameProperties.BeforeBkTransparent, (c, value) => c.FrameProperties.BeforeBkTransparent = value, cards: frameCards);
        Ratio(frame, "外层画幅比例", c => c.FrameProperties.AspectRatio?.ToString() ?? "", (c, value) => { var ratio = WMAspectRatio.Parse(value); if (!string.IsNullOrWhiteSpace(value) && ratio is null) throw new ArgumentException("外框比例请使用正数，例如 3:2。"); c.FrameProperties.AspectRatio = ratio; WMPosterTemplateMigration.SynchronizeCompatibilityProperties(c); }, c => c.FrameProperties.Enabled);
        Number(frame, "外框留白", c => c.FrameProperties.BorderPadding, (c, value) => c.FrameProperties.BorderPadding = (int)value, 0, 50, 1, "%");
        Effects(frame, "外框", new(c => c.FrameProperties.EnableRadius, (c,v) => c.FrameProperties.EnableRadius=v), new(c => c.FrameProperties.CornerRadius, (c,v) => c.FrameProperties.CornerRadius=(int)v), new(c => c.FrameProperties.EnableShadow, (c,v) => c.FrameProperties.EnableShadow=v), new(c => c.FrameProperties.ShadowRange, (c,v) => c.FrameProperties.ShadowRange=(int)v), new(c => c.FrameProperties.ShadowColor, (c,v) => c.FrameProperties.ShadowColor=v), new(c => c.FrameProperties.EnableGaussianBlur, (c,v) => c.FrameProperties.EnableGaussianBlur=v), new(c => c.FrameProperties.GaussianDeep, (c,v) => c.FrameProperties.GaussianDeep=(int)v), frameCards); Toggle(image, "显示图片", c => c.ImageProperties.Show, (c, value) => c.ImageProperties.Show = value, cards: imageCards); Effects(image, "图片", new(c => c.ImageProperties.EnableRadius, (c,v) => c.ImageProperties.EnableRadius=v), new(c => c.ImageProperties.CornerRadius, (c,v) => c.ImageProperties.CornerRadius=(int)v), new(c => c.ImageProperties.EnableShadow, (c,v) => c.ImageProperties.EnableShadow=v), new(c => c.ImageProperties.ShadowRange, (c,v) => c.ImageProperties.ShadowRange=(int)v), new(c => c.ImageProperties.ShadowColor, (c,v) => c.ImageProperties.ShadowColor=v), new(c => c.ImageProperties.EnableGaussianBlur, (c,v) => c.ImageProperties.EnableGaussianBlur=v), new(c => c.ImageProperties.GaussianDeep, (c,v) => c.ImageProperties.GaussianDeep=(int)v), imageCards);
        Views = new Dictionary<WMMobileEditorTool, Control> { [WMMobileEditorTool.TemplateCanvas] = canvas, [WMMobileEditorTool.TemplateCanvasSize] = size, [WMMobileEditorTool.TemplateCanvasInsets] = insets, [WMMobileEditorTool.TemplateCanvasFrame] = frame, [WMMobileEditorTool.TemplateCanvasImage] = image };
    }
    private (int Width, int Height) Dimensions(WMCanvas canvas)
    { var size = sourceSize?.Invoke() ?? (canvas.CanvasSizing.ReferenceWidth, canvas.CanvasSizing.ReferenceHeight); return (Math.Max(1,size.Item1),Math.Max(1,size.Item2)); }
    private double ReadPrimaryAspect(WMCanvas canvas)
    { var crop = WMPosterAssetSlots.FindPrimary(canvas)?.Crop; var size = Dimensions(canvas); return crop is null ? 0 : WMPosterCropEditor.ReadAspect(crop, size.Width, size.Height); }
    private void SetPrimaryAspect(WMCanvas canvas, double value)
    { var size = Dimensions(canvas); WMPosterCropEditor.SetAspect(WMPosterAssetSlots.EnsurePrimary(canvas).Crop, size.Width, size.Height, value); }
    private void SetPrimaryRotation(WMCanvas canvas, double value)
    { var size = Dimensions(canvas); WMPosterCropEditor.SetRotation(WMPosterAssetSlots.EnsurePrimary(canvas).Crop, size.Width, size.Height, value); }
    private static StackPanel Section(string title) { var result = new StackPanel { Spacing = 10 }; result.Children.Add(MobileVisuals.Text(title, 12, MobileVisuals.Ink, FontWeight.Bold)); return result; }
    private static TextBlock Hint(string text) => new() { Text = text, FontSize = 10, Foreground = MobileVisuals.Muted, TextWrapping = TextWrapping.Wrap };
    public void Mutate(string label, Action<WMCanvas> change)
    {
        if (disposed || syncing || !canEdit() || getEditor() is not { } editor) return;
        try { editor.Mutate(label, () => change(editor.Draft), Changes); Present(); }
        catch (Exception ex) { Notice?.Invoke(ex.Message, true); }
    }
    private void Begin(string label)
    {
        if (syncing || disposed || !canEdit() || getEditor() is not { IsTransactionActive: false } editor) return;
        transaction = editor; editor.BeginTransaction(label, Changes);
    }
    private void End(bool cancel = false)
    { var editor = transaction; transaction = null; if (editor?.IsTransactionActive == true) { if (cancel) editor.CancelTransaction(); else editor.CommitTransaction(); } }
    private void Number(StackPanel parent, string label, Func<WMCanvas, double> read, Action<WMCanvas, double> write, double minimum, double maximum, double step, string unit = "")
    {
        var field = new MobileNumericField(haptic, back) { Label = label, Minimum = minimum, Maximum = maximum, Step = step, Unit = unit };
        field.InteractionStarted += () => Begin(label); field.InteractionEnded += () => End(); field.ValueChanged += value => Mutate(label, c => write(c, value)); fields.Add(field); inputs.Add(field); parent.Children.Add(field); presenters.Add((c, _, _) => field.Value = read(c));
    }
    private static InspectorSwitchGrid Switches(StackPanel parent, string name)
    { var cards = new InspectorSwitchGrid(name, mobile: true); parent.Children.Add(cards); return cards; }
    private void Toggle(StackPanel parent, string label, Func<WMCanvas, bool> read, Action<WMCanvas, bool> write, Func<WMCanvas, bool>? enabled = null, InspectorSwitchGrid? cards = null, string? caption = null)
    {
        var row = new InspectorSwitchField(label, false, cards is not null, mobile: true, caption); var toggle = row.Toggle;
        if (cards is null) parent.Children.Add(row); else cards.Add(row); inputs.Add(toggle);
        toggle.IsCheckedChanged += (_, _) =>
        {
            if (disposed || syncing || !toggle.IsEffectivelyEnabled || !canEdit() || getEditor() is not { } owner || !ReferenceEquals(presented, owner)) return;
            var next = toggle.IsChecked == true; if (read(owner.Draft) == next) return;
            Mutate(label, c => write(c, next)); if (read(owner.Draft) == next) haptic?.Perform();
        };
        presenters.Add((c, _, _) => { toggle.IsChecked = read(c); toggle.IsEnabled = canEdit() && (enabled?.Invoke(c) ?? true); });
    }
    private void Options<T>(StackPanel parent, string label, Func<WMCanvas, T> read, Action<WMCanvas, T> write, (T Value, string Label, string Icon)[] options)
    {
        var panel = new StackPanel { Spacing = 5 }; panel.Children.Add(MobileVisuals.Text(label, 10, MobileVisuals.Muted)); var grid = new UniformGrid { Columns = options.Length, Margin = new Thickness(3) }; panel.Children.Add(new Border { Child = grid, CornerRadius = new CornerRadius(13), Background = MobileVisuals.Brush("#EFEFF0") });
        foreach (var option in options)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center }; content.Children.Add(MobileVisuals.Icon(option.Icon, 16)); content.Children.Add(MobileVisuals.Text(option.Label, 11));
            var button = Action(label + " " + option.Label, "", () => { if (!EqualityComparer<T>.Default.Equals(read(getEditor()!.Draft), option.Value)) { Mutate(label, c => write(c, option.Value)); haptic?.Perform(); } }); button.Content = content; button.Margin = new Thickness(1.5, 0); grid.Children.Add(button);
            presenters.Add((c, _, _) => button.Background = EqualityComparer<T>.Default.Equals(read(c), option.Value) ? Brushes.White : Brushes.Transparent);
        }
        parent.Children.Add(panel);
    }
    private void VisualCards<T>(StackPanel parent, string label, Func<WMCanvas, T> read, Action<WMCanvas, T> write, (T Value, string Label)[] options, Func<T, Control> previewFactory)
    {
        var cards = new InspectorVisualCardGroup<T>(label, default!, options, previewFactory,
            next => { if (!disposed && !syncing && canEdit() && getEditor() is not null) { Mutate(label, c => write(c, next)); haptic?.Perform(); } },
            desktopTypography: false);
        inputs.Add(cards);
        parent.Children.Add(cards);
        presenters.Add((c, _, _) => cards.SetValue(read(c)));
    }
    private Button Action(string name, string text, Action action)
    { var button = MobileVisuals.Button(name, MobileVisuals.Text(text, 11)); button.Classes.Add("color-action"); button.MinHeight = 30; button.CornerRadius = new CornerRadius(10); button.Padding = new Thickness(6, 0); button.HorizontalContentAlignment = HorizontalAlignment.Center; button.Click += (_, _) => { if (button.IsEffectivelyEnabled && canEdit()) action(); }; inputs.Add(button); return button; }
    private void Color(StackPanel parent, string label, Func<WMCanvas, string?> read, Action<WMCanvas, string> write)
    {
        var validation = Hint(""); inputErrors.Add(validation); validation.Foreground = MobileVisuals.Brush("#BA3346"); validation.IsVisible = false;
        var field = new InspectorColorField(label, "#FFFFFFFF", value => { Mutate(label, c => write(c, value)); validation.IsVisible = false; }, () => Begin(label), () => End(), () => End(true), error => { validation.Text = error; validation.IsVisible = true; }, useOverlay: true);
        field.Hex.Height = field.Hex.MinHeight = 40; field.Hex.VerticalContentAlignment = VerticalAlignment.Center; field.Hex.HorizontalContentAlignment = HorizontalAlignment.Center; field.Hex.TextAlignment = TextAlignment.Center;
        field.TextValidated += () => validation.IsVisible = false;
        colors.Add(field); inputs.Add(field); parent.Children.Add(field); parent.Children.Add(validation); presenters.Add((c, _, reset) => { field.Present(read(c), reset); if (reset) validation.IsVisible = false; });
    }
    private void Ratio(StackPanel parent, string label, Func<WMCanvas, string> read, Action<WMCanvas, string> write, Func<WMCanvas, bool>? visible = null)
    {
        var panel = new StackPanel { Spacing = 4 }; panel.Children.Add(MobileVisuals.Text(label, 10, MobileVisuals.Muted)); var input = new TextBox { MinHeight = 40, VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center }; AutomationProperties.SetName(input, label); panel.Children.Add(input); var validation = Hint(""); inputErrors.Add(validation); validation.Foreground = MobileVisuals.Brush("#BA3346"); validation.IsVisible = false; panel.Children.Add(validation); inputs.Add(input); parent.Children.Add(panel);
        void Commit()
        {
            if (syncing || disposed || !canEdit() || getEditor() is not { } editor) return;
            if (input.Text == read(editor.Draft)) { validation.IsVisible = false; ValidationMessage = null; return; }
            try { editor.Mutate(label, () => write(editor.Draft, input.Text ?? ""), Changes); validation.IsVisible = false; ValidationMessage = null; Present(); }
            catch (Exception ex) { validation.Text = ValidationMessage = ex.Message; validation.IsVisible = true; }
        }
        inputCommits.Add(Commit);
        input.LostFocus += (_, _) => Commit(); input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
        presenters.Add((c, _, reset) => { panel.IsVisible = visible?.Invoke(c) ?? true; if (reset || !input.IsKeyboardFocusWithin) input.Text = read(c); if (reset) { validation.IsVisible = false; ValidationMessage = null; } });
    }
    private sealed record Property<T>(Func<WMCanvas,T> Read, Action<WMCanvas,T> Write);
    private void Effects(StackPanel parent, string prefix, Property<bool> rounded, Property<double> corner, Property<bool> shadowed, Property<double> range, Property<string> color, Property<bool> blurred, Property<double> strength, InspectorSwitchGrid cards)
    {
        Toggle(parent, prefix + "圆角", rounded.Read, rounded.Write, cards: cards, caption: "圆角");
        Toggle(parent, prefix + "阴影", shadowed.Read, shadowed.Write, cards: cards, caption: "阴影");
        Toggle(parent, prefix + "背景模糊", blurred.Read, blurred.Write, cards: cards, caption: prefix == "图片" ? "高斯模糊" : "背景模糊");
        var radius = new StackPanel(); Number(radius, prefix + "圆角半径", corner.Read, corner.Write, 0, 200, 1, "像素"); parent.Children.Add(radius);
        var radiusHint = new InspectorOperationHint($"在“{prefix}”中开启圆角后可调整半径。"); parent.Children.Add(radiusHint);
        var shadow = new StackPanel { Spacing = 8 }; Number(shadow, prefix + "阴影范围", range.Read, range.Write, 0, 100, 1, "像素"); Color(shadow, prefix + "阴影颜色", color.Read, color.Write); parent.Children.Add(shadow);
        var shadowHint = new InspectorOperationHint($"在“{prefix}”中开启阴影后可调整样式。"); parent.Children.Add(shadowHint);
        var blur = new StackPanel(); Number(blur, prefix + "模糊强度", strength.Read, strength.Write, 0, 60, 1, "像素"); parent.Children.Add(blur);
        var blurHint = new InspectorOperationHint($"在“{prefix}”中开启{(prefix == "图片" ? "高斯模糊" : "背景模糊")}后可调整强度。"); parent.Children.Add(blurHint);
        presenters.Add((c, _, _) => { radius.IsVisible = rounded.Read(c); radiusHint.IsVisible = !radius.IsVisible; shadow.IsVisible = shadowed.Read(c); shadowHint.IsVisible = !shadow.IsVisible; blur.IsVisible = blurred.Read(c); blurHint.IsVisible = !blur.IsVisible; });
    }
    public void Present()
    {
        if (disposed) return; var editor = getEditor(); var reset = !ReferenceEquals(presented, editor); syncing = true;
        try { if (reset) { CloseEditors(); presented = editor; } foreach (var input in inputs) input.IsEnabled = editor is not null && canEdit(); if (editor is not null) foreach (var present in presenters) present(editor.Draft, canEdit(), reset); }
        finally { syncing = false; }
    }
    public bool CommitPendingInputs()
    { foreach (var commit in inputCommits.ToArray()) commit(); foreach (var color in colors) color.CommitPendingText(force: true); return !inputErrors.Any(error => error.IsEffectivelyVisible); }

    public bool TryHandleBack() { foreach (var color in colors) if (color.IsPaletteOpen) { color.ClosePalette(); return true; } foreach (var field in fields) if (field.IsPickerOpen) { field.ClosePicker(true); return true; } return false; }
    public void CloseEditors() { foreach (var field in fields) field.ClosePicker(); foreach (var color in colors) color.ClosePalette(); End(); }
    public void Dispose() { if (disposed) return; CloseEditors(); disposed = true; foreach (var field in fields) field.Dispose(); foreach (var color in colors) color.Dispose(); }
}
