using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Razor.Workspace.Components;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

/// <summary>The original eighteen mobile color tools. Drafts, previews, history and exports use the shared controller.</summary>
public sealed class MobileColorCategory : MobileWorkspaceCategory
{
    private static readonly MobileWorkspaceTool[] specs =
    [
        new(WMMobileEditorTool.ColorStyle, "风格", "palette", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorExposure, "曝光", "sun", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorContrast, "对比度", "circle-half", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorHighlights, "高光", "sun", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorShadows, "阴影", "moon", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorWhites, "白色", "circle", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorBlacks, "黑色", "circle", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorTemperature, "色温", "thermometer", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorTint, "色调", "eyedropper", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorVibrance, "自然饱和度", "flower-tulip", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorSaturation, "饱和度", "drop-half", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorHslHue, "HSL 色相", "swatches", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorHslSaturation, "HSL 饱和度", "drop-half", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorHslLuminance, "HSL 明度", "sun-dim", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorPresets, "预设", "grid-nine", WMMobileEditorSpace.Medium),
        new(WMMobileEditorTool.ColorCurve, "曲线", "chart-line-up", WMMobileEditorSpace.Large),
        new(WMMobileEditorTool.ColorReference, "参考图", "file-magnifying-glass", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.ColorScope, "范围", "target", WMMobileEditorSpace.Small)
    ];
    private static readonly (string Label, string Icon, float Exposure, float Contrast, float Temperature, float Vibrance)[] looks =
    [ ("自然", "leaf", 0, 0, 0, 0), ("清透", "sun", .2f, 12, 8, 10), ("电影", "film-strip", -.1f, 18, -10, 8), ("明亮", "sun", .35f, -5, 16, 10) ];
    private readonly IWMPhotoPicker picker;
    private readonly MobileOverlayHost overlays;
    private readonly Dictionary<WMMobileEditorTool, MobileNumericField> numbers = [];
    private readonly List<(WMHslBand Band, Button Button)> bandButtons = [];
    private readonly List<Button> editButtons = [];
    private readonly Dictionary<string, Button> curvePresets = [];
    private readonly StackPanel presetCards = new() { Orientation = Orientation.Horizontal, Spacing = 10 };
    private readonly Grid curveLayout = new() { RowDefinitions = new RowDefinitions("Auto,44,*"), RowSpacing = 10, MinHeight = 270 };
    private readonly StackPanel curveHeading;
    private readonly Border curveOptions;
    private readonly Viewbox graph;
    private readonly Border graphFrame;
    private readonly ColorCurveEditor curve = new() { MobileStyle = true, Width = 320, Height = 240 };
    private readonly Image referenceImage = new() { Width = 58, Height = 48, Stretch = Stretch.UniformToFill };
    private readonly TextBlock referenceName = MobileVisuals.Text("", 10.4, MobileDockVisuals.Ink, FontWeight.Bold);
    private readonly Grid reference = new() { ColumnDefinitions = new ColumnDefinitions("*,66"), ColumnSpacing = 8 };
    private readonly Border referenceFigure;
    private readonly Button chooseReference, clearReference, scopeCurrent, scopeSelected, sidebarApply;
    private Bitmap? referenceBitmap;
    private string? referenceUrl, presetSignature;
    private WMHslBand band = WMHslBand.Red;
    private CancellationTokenSource? operationCancellation;
    private MobileDialog<string>? nameDialog;
    private MobileDialog<bool>? deleteDialog;
    private bool operating, disposed;
    public override WMWorkspaceMode Mode => WMWorkspaceMode.ColorGrade;
    public override IReadOnlyList<MobileWorkspaceTool> Tools => specs;
    public WMHslBand SelectedBand => band;
    public Task<bool> PendingColorOperation { get; private set; } = Task.FromResult(false);
    protected override bool ControllerJobIsBusy => operating || State.ColorGradeTool.IsBusy;
    protected override WMWorkspaceJobKind JobKind => WMWorkspaceJobKind.DerivedMedia;
    protected override bool CanGenerate => false;
    protected override Task CommitAsync(CancellationToken token) => Task.CompletedTask;
    protected override Task ExecuteAsync(CancellationToken token) => Task.CompletedTask;

    public MobileColorCategory(WMNativeWorkspaceHost host, IWMPhotoPicker picker, MobileOverlayHost overlays,
        IWMHapticFeedback? haptic = null, IWMSystemBackDispatcher? systemBack = null) : base(host, haptic)
    {
        this.picker = picker; this.overlays = overlays;
        var views = new List<(WMMobileEditorTool, Control)>();
        var styles = new StackPanel(); var heading = MobileDockVisuals.Heading("快捷风格", new TextBlock { Text = "预览中 · 顶部应用后写入历史" }); heading.MinHeight = 28; heading.Margin = default; styles.Children.Add(heading);
        var styleCards = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var look in looks) styleCards.Children.Add(ActionCard(look.Label, look.Icon, () => ApplyLookAsync(look.Label), compact: true));
        styleCards.Children.Add(ActionCard("重置", "arrow-counter-clockwise", ResetAsync, compact: true)); styles.Children.Add(MobileDockVisuals.Rail(styleCards)); views.Add((WMMobileEditorTool.ColorStyle, styles));
        foreach (var tool in specs.Skip(1).Take(13))
        {
            var exposure = tool.Tool == WMMobileEditorTool.ColorExposure; var hsl = IsHsl(tool.Tool);
            var field = new MobileNumericField(haptic, systemBack) { Label = tool.Label, Minimum = exposure ? -5 : -100, Maximum = exposure ? 5 : 100, Step = exposure ? .05 : 1, Unit = exposure ? "EV" : "" };
            field.ValueChanged += async value => await ChangeNumberAsync(tool.Tool, value); numbers.Add(tool.Tool, field);
            if (!hsl) { views.Add((tool.Tool, field)); continue; }
            var panel = new StackPanel { Spacing = 8 }; var bands = new UniformGrid { Columns = 8 };
            foreach (var color in Enum.GetValues<WMHslBand>())
            {
                var button = Segment(BandName(color) + " HSL", BandName(color), () => { SelectBand(color); return Task.FromResult(true); });
                button.MinHeight = button.Height = 30; button.Padding = new Thickness(1, 0); ((TextBlock)button.Content!).FontSize = 9.6;
                bandButtons.Add((color, button)); bands.Children.Add(button);
            }
            panel.Children.Add(bands); panel.Children.Add(field); views.Add((tool.Tool, panel));
        }
        var presets = new StackPanel(); presets.Children.Add(MobileDockVisuals.Heading("调色预设", new TextBlock { Text = "选择后先预览，不会直接提交" })); presets.Children.Add(MobileDockVisuals.Rail(presetCards)); views.Add((WMMobileEditorTool.ColorPresets, presets));
        curveHeading = MobileDockVisuals.Heading("主曲线", new TextBlock { Text = "拖动节点调整明暗关系" }); curveHeading.Margin = default;
        var reset = Segment("重置主曲线", "", () => SetCurvePresetAsync("linear")); reset.Content = MobileVisuals.Icon("arrow-counter-clockwise", 20, MobileDockVisuals.Ink); reset.Width = reset.Height = reset.MinHeight = 40;
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,40") }; header.Children.Add(curveHeading); Grid.SetColumn(reset, 1); header.Children.Add(reset); curveLayout.Children.Add(header);
        var options = new UniformGrid { Columns = 3, Margin = new Thickness(3) };
        foreach (var (id, label) in new[] { ("linear", "线性"), ("contrast", "增强"), ("soft", "柔和") })
        { var button = Segment(label + "曲线", label, () => SetCurvePresetAsync(id)); button.Margin = new Thickness(2, 0); curvePresets[id] = button; options.Children.Add(button); }
        curveOptions = new Border { Child = options, Background = MobileVisuals.Brush("#E8E8E8"), CornerRadius = new CornerRadius(12) }; Grid.SetRow(curveOptions, 1); curveLayout.Children.Add(curveOptions);
        graph = new Viewbox { Child = curve, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Stretch };
        graphFrame = new Border { Child = graph, Background = MobileVisuals.Brush("#20252D"), CornerRadius = new CornerRadius(12), ClipToBounds = true };
        Grid.SetRow(graphFrame, 2); curveLayout.Children.Add(graphFrame);
        curve.PointsChanged += async points => await ChangeCurveAsync(points); views.Add((WMMobileEditorTool.ColorCurve, curveLayout));
        chooseReference = Segment("选择参考图", "", PickReferenceAsync); chooseReference.Height = chooseReference.MinHeight = 66; chooseReference.CornerRadius = new CornerRadius(12);
        var chooseContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        chooseContent.Children.Add(MobileVisuals.Icon("file-magnifying-glass", 28, MobileDockVisuals.Ink)); var chooseText = new StackPanel { Spacing = 4 }; chooseText.Children.Add(MobileVisuals.Text("选择参考图", 10.88, MobileDockVisuals.Ink, FontWeight.Bold)); chooseText.Children.Add(MobileVisuals.Text("分析色彩后生成预览草稿", 8.64, MobileDockVisuals.Muted)); chooseContent.Children.Add(chooseText); chooseReference.Content = chooseContent;
        var figure = new Grid { ColumnDefinitions = new ColumnDefinitions("58,*"), ColumnSpacing = 8 }; figure.Children.Add(new Border { Child = referenceImage, CornerRadius = new CornerRadius(8), ClipToBounds = true });
        var caption = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center }; referenceName.TextTrimming = TextTrimming.CharacterEllipsis; caption.Children.Add(referenceName); caption.Children.Add(MobileVisuals.Text("已生成调色预览草稿", 8.64, MobileDockVisuals.Muted)); Grid.SetColumn(caption, 1); figure.Children.Add(caption);
        referenceFigure = new Border { Child = figure, Background = MobileVisuals.Brush("#E8E8E8"), CornerRadius = new CornerRadius(12), Padding = new Thickness(8), MinHeight = 66 };
        clearReference = ActionCard("清除参考图", "image-broken", ClearReferenceAsync); clearReference.Width = 66; clearReference.Height = clearReference.MinHeight = 66;
        ((TextBlock)((StackPanel)clearReference.Content!).Children[1]).Text = "清除";
        reference.Children.Add(chooseReference); reference.Children.Add(referenceFigure); Grid.SetColumn(clearReference, 1); reference.Children.Add(clearReference); views.Add((WMMobileEditorTool.ColorReference, reference));
        var scope = new UniformGrid { Columns = 2, Margin = new Thickness(3) }; scopeCurrent = Segment("应用到当前图片", "当前", () => SetScopeAsync(WMApplyScope.Current)); scopeSelected = Segment("应用到已选图片", "已选", () => SetScopeAsync(WMApplyScope.Selected));
        scopeCurrent.Height = scopeCurrent.MinHeight = scopeSelected.Height = scopeSelected.MinHeight = 48; scope.Children.Add(scopeCurrent); scope.Children.Add(scopeSelected);
        var scopePanel = new StackPanel { Spacing = 14 }; scopePanel.Children.Add(new Border { Child = scope, Background = MobileVisuals.Brush("#E8E8E8"), CornerRadius = new CornerRadius(12) });
        sidebarApply = Segment("应用调色设置", "应用到当前照片", ApplyAsync); sidebarApply.Background = MobileVisuals.Primary; ((TextBlock)sidebarApply.Content!).Foreground = Brushes.White;
        scopePanel.Children.Add(sidebarApply); views.Add((WMMobileEditorTool.ColorScope, scopePanel)); InitializeViews(views); Present(State);
    }

    private Button Segment(string name, string label, Func<Task<bool>> action)
    {
        var button = MobileVisuals.Button(name, MobileVisuals.Text(label, 11.2, MobileDockVisuals.Ink, FontWeight.Bold)); button.Classes.Remove("tool"); button.Classes.Add("color-action"); button.Background = MobileVisuals.Brush("#E8E8E8"); button.CornerRadius = new CornerRadius(9); button.MinHeight = 38; button.Padding = new Thickness(6, 0); button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Click += async (_, _) => { if (button.IsEffectivelyEnabled) PendingColorOperation = action(); await PendingColorOperation; }; editButtons.Add(button); return button;
    }
    private Button ActionCard(string name, string icon, Func<Task<bool>> action, bool compact = false)
    {
        var button = Segment(name, name, action); var content = new StackPanel { Spacing = compact ? 2 : 5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(MobileVisuals.Icon(icon, compact ? 19 : 26, MobileDockVisuals.Ink)); content.Children.Add(MobileVisuals.Text(name, compact ? 8.8 : 9.92, MobileDockVisuals.Ink)); button.Content = content;
        button.Width = compact ? 60 : 88; button.Height = button.MinHeight = compact ? 48 : 70; button.Padding = new Thickness(5, 3); button.CornerRadius = new CornerRadius(13); return button;
    }
    private static bool IsHsl(WMMobileEditorTool tool) => tool is WMMobileEditorTool.ColorHslHue or WMMobileEditorTool.ColorHslSaturation or WMMobileEditorTool.ColorHslLuminance;
    private static string BandName(WMHslBand color) => color switch { WMHslBand.Red => "红色", WMHslBand.Orange => "橙色", WMHslBand.Yellow => "黄色", WMHslBand.Green => "绿色", WMHslBand.Aqua => "青色", WMHslBand.Blue => "蓝色", WMHslBand.Purple => "紫色", _ => "洋红" };
    public bool SelectBand(WMHslBand color)
    { if (!CanEdit || !Enum.IsDefined(color) || band == color) return false; CloseNumbers(); band = color; Haptic?.Perform(); Present(State); return true; }
    public override bool SelectTool(WMMobileEditorTool tool) { if (ActiveTool != tool) CloseNumbers(); return base.SelectTool(tool); }
    private void CloseNumbers() { foreach (var field in numbers.Values) field.ClosePicker(); }
    public Task<bool> ApplyLookAsync(string name)
    {
        var look = looks.FirstOrDefault(item => item.Label == name); if (look.Label is null) return Task.FromResult(false);
        return ChangeAsync(token => Host.Controller.UpdateColorDraftAsync(WMWorkspacePanelMutations.QuickLook(look.Label, look.Exposure, look.Contrast, look.Temperature, look.Vibrance), token));
    }
    public Task<bool> ResetAsync() => ChangeAsync(token => Host.Controller.UpdateColorDraftAsync(new WMColorRecipe { Name = "移动端调整" }, token));
    public Task<bool> ChangeNumberAsync(WMMobileEditorTool tool, double value)
    {
        if (!numbers.TryGetValue(tool, out var field) || !double.IsFinite(value)) return Task.FromResult(false);
        value = Math.Clamp(value, field.Minimum, field.Maximum);
        return ChangeAsync(token =>
        {
            var next = WMColorRecipeSnapshot.Copy(State.ColorGradeTool.Draft)!;
            if (IsHsl(tool)) { var hsl = next.Grade.Hsl[band]; if (tool == WMMobileEditorTool.ColorHslHue) hsl.Hue = (float)value; else if (tool == WMMobileEditorTool.ColorHslSaturation) hsl.Saturation = (float)value; else hsl.Luminance = (float)value; next.UserAdjustments = next.Grade; }
            else next = WMWorkspacePanelMutations.SetColorValue(next, tool.ToString()[5..], (float)value);
            return Host.Controller.UpdateColorDraftAsync(next, token);
        }, feedback: false); // MobileNumericField owns step feedback.
    }
    public Task<bool> ChangeCurveAsync(IReadOnlyList<WMCurvePoint> points) => ChangeAsync(token =>
    { var next = WMColorRecipeSnapshot.Copy(State.ColorGradeTool.Draft)!; next.Grade.MasterCurve = WMCurvePoint.Normalize(points); next.UserAdjustments = next.Grade; return Host.Controller.UpdateColorDraftAsync(next, token); }, feedback: false);
    public async Task<bool> SetCurvePresetAsync(string preset)
    { if (preset is not ("linear" or "contrast" or "soft")) return false; var result = await ChangeCurveAsync(WMColorCurvePresets.Points(preset)); if (result) Haptic?.Perform(); return result; }
    public Task<bool> PreviewPresetAsync(string id) => ChangeAsync(token => Host.Controller.PreviewColorPresetAsync(id, token));
    public Task<bool> SetScopeAsync(WMApplyScope scope) => scope == State.ApplyScope || !Enum.IsDefined(scope) ? Task.FromResult(false) : ChangeAsync(_ => { Host.Controller.SetApplyScope(scope); return Task.CompletedTask; });
    public Task<bool> ClearReferenceAsync() => ChangeAsync(token => Host.Controller.ClearColorReferenceDraftAsync(token));
    public Task<bool> ApplyAsync() => !State.HasTransientEdits || State.TransientEditMode != Mode || State.CurrentMediaId is null ? Task.FromResult(false)
        : RunLocalAsync(async token => { await Host.Controller.CommitColorDraftAsync(State.ApplyScope, token); return State.ErrorMessage is null; }, "调色已应用");

    public Task<bool> PickReferenceAsync() => RunLocalAsync(async token =>
    {
        var sources = await picker.PickMultipleAsync(token);
        try
        {
            token.ThrowIfCancellationRequested(); if (!IsCurrent || State.Mode != Mode || sources.Count == 0) return false;
            await Host.Controller.ImportColorReferenceDraftAsync(sources[0], token); return true;
        }
        finally { foreach (var source in sources) await source.DisposeAsync(); }
    }, "参考图已生成预览草稿");
    public Task<bool> SavePresetAsync(string name) => string.IsNullOrWhiteSpace(name) ? Task.FromResult(false)
        : RunLocalAsync(async token => { await Host.Controller.SaveColorPresetAsync(name, token); return true; }, "调色预设已保存");
    public Task<bool> PromptSavePresetAsync() => RunLocalAsync(async token =>
    {
        var panel = new StackPanel { Margin = new Thickness(22), Spacing = 16 }; panel.Children.Add(MobileVisuals.Text("保存调色预设", 18, weight: FontWeight.SemiBold));
        var input = new TextBox { Text = State.ColorGradeTool.Draft.DisplayName, Watermark = "预设名称", Height = 44, VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center }; AutomationProperties.SetName(input, "预设名称"); panel.Children.Add(input);
        var actions = new UniformGrid { Columns = 2 }; var no = MobileVisuals.Button("取消保存预设", MobileVisuals.Text("取消", 14)); var yes = MobileVisuals.Button("确认保存预设", MobileVisuals.Text("保存", 14, Brushes.White)); yes.Background = MobileVisuals.Primary;
        no.HorizontalContentAlignment = yes.HorizontalContentAlignment = HorizontalAlignment.Center; actions.Children.Add(no); actions.Children.Add(yes); panel.Children.Add(actions);
        nameDialog = overlays.Show<string>(panel); var dialog = nameDialog; no.Click += (_, _) => dialog.Close(); yes.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(input.Text)) dialog.Close(input.Text.Trim()); };
        try { var name = await dialog.Result.WaitAsync(token); if (string.IsNullOrWhiteSpace(name)) return false; token.ThrowIfCancellationRequested(); if (!IsCurrent || State.Mode != Mode) return false; await Host.Controller.SaveColorPresetAsync(name, token); return true; }
        finally { dialog.Close(); if (ReferenceEquals(nameDialog, dialog)) nameDialog = null; }
    }, "调色预设已保存");
    public Task<bool> DeleteSelectedPresetAsync() => RunLocalAsync(async token =>
    {
        var id = State.ColorGradeTool.SelectedPresetId; if (string.IsNullOrWhiteSpace(id)) return false;
        var panel = new StackPanel { Margin = new Thickness(22), Spacing = 16 }; panel.Children.Add(MobileVisuals.Text("删除调色预设？", 18, weight: FontWeight.SemiBold));
        var actions = new UniformGrid { Columns = 2 }; var no = MobileVisuals.Button("取消删除预设", MobileVisuals.Text("取消", 14)); var yes = MobileVisuals.Button("确认删除预设", MobileVisuals.Text("删除", 14, Brushes.White)); yes.Background = MobileVisuals.Brush("#C83D4B"); no.HorizontalContentAlignment = yes.HorizontalContentAlignment = HorizontalAlignment.Center; actions.Children.Add(no); actions.Children.Add(yes); panel.Children.Add(actions);
        deleteDialog = overlays.Show<bool>(panel); var dialog = deleteDialog; no.Click += (_, _) => dialog.Close(false); yes.Click += (_, _) => dialog.Close(true);
        try { if (await dialog.Result.WaitAsync(token) != true || !IsCurrent || State.Mode != Mode) return false; await Host.Controller.DeleteColorPresetAsync(id, token); return true; }
        finally { dialog.Close(); if (ReferenceEquals(deleteDialog, dialog)) deleteDialog = null; }
    }, "调色预设已删除");
    private Task<bool> RunLocalAsync(Func<CancellationToken, Task<bool>> command, string success) => Own(() => RunLocalAsyncCore(command, success));
    private async Task<bool> RunLocalAsyncCore(Func<CancellationToken, Task<bool>> command, string success)
    {
        if (!CanEdit) return false;
        operating = true; var cancellation = CancellationTokenSource.CreateLinkedTokenSource(LifetimeToken); operationCancellation = cancellation; var token = cancellation.Token; CloseNumbers(); NotifyChanged();
        try { var result = await command(token); if (!result || token.IsCancellationRequested || !IsCurrent || State.Mode != Mode) return false; Haptic?.Perform(); ShowNotice(success); return true; }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { ShowNotice(ex.Message, true); return false; }
        finally { operating = false; if (ReferenceEquals(operationCancellation, cancellation)) operationCancellation = null; cancellation.Dispose(); NotifyChanged(); }
    }
    protected override void PresentCore(WMWorkspaceState state)
    {
        var recipe = state.ColorGradeTool.Draft; var grade = recipe.Grade; var hsl = grade.Hsl[band];
        foreach (var (tool, field) in numbers)
        {
            field.Value = tool switch { WMMobileEditorTool.ColorExposure => grade.Exposure, WMMobileEditorTool.ColorContrast => grade.Contrast, WMMobileEditorTool.ColorHighlights => grade.Highlights, WMMobileEditorTool.ColorShadows => grade.Shadows, WMMobileEditorTool.ColorWhites => grade.Whites, WMMobileEditorTool.ColorBlacks => grade.Blacks, WMMobileEditorTool.ColorTemperature => grade.Temperature, WMMobileEditorTool.ColorTint => grade.Tint, WMMobileEditorTool.ColorVibrance => grade.Vibrance, WMMobileEditorTool.ColorSaturation => grade.Saturation, WMMobileEditorTool.ColorHslHue => hsl.Hue, WMMobileEditorTool.ColorHslSaturation => hsl.Saturation, _ => hsl.Luminance }; field.IsEnabled = CanEdit;
        }
        foreach (var (_, button) in bandButtons) button.IsEnabled = CanEdit;
        foreach (var (color, button) in bandButtons) MobileDockVisuals.Selected(button, color == band);
        curve.SetPoints(grade.MasterCurve, "RGB"); curve.IsEnabled = CanEdit;
        foreach (var (id, button) in curvePresets) { var preset = WMColorCurvePresets.Points(id); MobileDockVisuals.Selected(button, preset.Count == curve.Points.Count && preset.Zip(curve.Points).All(pair => Math.Abs(pair.First.X - pair.Second.X) < .001 && Math.Abs(pair.First.Y - pair.Second.Y) < .001)); }
        var landscape = Landscape; curveLayout.RowDefinitions = new RowDefinitions(landscape ? "40,*" : "Auto,44,*"); curveLayout.ColumnDefinitions = new ColumnDefinitions(landscape ? "150,*" : "*"); curveLayout.MinHeight = landscape ? 180 : 270;
        curveLayout.Height = !Sidebar && Viewport.Height > 0 ? Math.Max(curveLayout.MinHeight, Viewport.Height) : double.NaN;
        Grid.SetRow(curveOptions, 1); Grid.SetColumn(curveOptions, 0); Grid.SetColumn(graphFrame, landscape ? 1 : 0); Grid.SetRow(graphFrame, landscape ? 0 : 2); Grid.SetRowSpan(graphFrame, landscape ? 2 : 1);
        var signature = state.ColorGradeTool.SelectedPresetId + ":" + string.Join('|', state.ColorGradeTool.Presets.Select(preset => preset.Id + ":" + preset.Name));
        if (signature != presetSignature) { presetSignature = signature; BuildPresets(state); }
        foreach (var button in editButtons) button.IsEnabled = CanEdit;
        sidebarApply.IsVisible = Sidebar; sidebarApply.IsEnabled = CanEdit && state.HasTransientEdits && state.TransientEditMode == Mode && state.CurrentMediaId is not null;
        ((TextBlock)sidebarApply.Content!).Text = state.ApplyScope == WMApplyScope.Current ? "应用到当前照片" : "应用到选中照片";
        ((TextBlock)scopeSelected.Content!).Text = $"已选 {state.Media.Count(item => item.IsSelected)} 张"; MobileDockVisuals.Selected(scopeCurrent, state.ApplyScope == WMApplyScope.Current); MobileDockVisuals.Selected(scopeSelected, state.ApplyScope == WMApplyScope.Selected);
        var url = state.ColorGradeTool.Reference.PreviewUrl; var hasReference = !string.IsNullOrWhiteSpace(url);
        if (referenceUrl != url)
        {
            referenceUrl = url; referenceImage.Source = null; referenceBitmap?.Dispose(); referenceBitmap = null;
            if (hasReference) try { using var stream = Host.Surfaces.OpenRead(url!); if (stream is not null) referenceImage.Source = referenceBitmap = Bitmap.DecodeToWidth(stream, 160); } catch (Exception ex) { ShowNotice(ex.Message, true); }
        }
        referenceName.Text = state.ColorGradeTool.Reference.DisplayName ?? "参考图"; chooseReference.IsVisible = !hasReference; referenceFigure.IsVisible = clearReference.IsVisible = hasReference; Grid.SetColumnSpan(chooseReference, 2);
    }
    private void BuildPresets(WMWorkspaceState state)
    {
        foreach (var card in presetCards.Children.OfType<Button>()) editButtons.Remove(card); presetCards.Children.Clear();
        foreach (var preset in state.ColorGradeTool.Presets)
        {
            var button = ActionCard(preset.Name, "palette", () => PreviewPresetAsync(preset.Id)); AutomationProperties.SetName(button, "预览预设 " + preset.Name); button.Width = 108;
            var content = (StackPanel)button.Content!; var name = (TextBlock)content.Children[1]; name.MaxWidth = 94; name.TextTrimming = TextTrimming.CharacterEllipsis; content.Children.Add(MobileVisuals.Text("预览", 8.8, MobileDockVisuals.Muted)); MobileDockVisuals.Selected(button, state.ColorGradeTool.SelectedPresetId == preset.Id); presetCards.Children.Add(button);
        }
        presetCards.Children.Add(ActionCard("重置", "arrow-counter-clockwise", ResetAsync)); presetCards.Children.Add(ActionCard("保存预设", "floppy-disk", PromptSavePresetAsync));
        if (!string.IsNullOrWhiteSpace(state.ColorGradeTool.SelectedPresetId) && !WMFilmLooks.IsBuiltInPreset(state.ColorGradeTool.SelectedPresetId)) presetCards.Children.Add(ActionCard("删除预设", "trash", DeleteSelectedPresetAsync));
    }
    public override bool TryHandleBack() { foreach (var field in numbers.Values) if (field.IsPickerOpen) { field.ClosePicker(true); return true; } if (operating) { operationCancellation?.Cancel(); return true; } return false; }
    public override void Deactivate() { CloseNumbers(); operationCancellation?.Cancel(); nameDialog?.Close(); deleteDialog?.Close(); base.Deactivate(); }
    public override void Dispose()
    { if (disposed) return; disposed = true; Deactivate(); foreach (var field in numbers.Values) field.Dispose(); curve.Dispose(); referenceImage.Source = null; referenceBitmap?.Dispose(); referenceBitmap = null; base.Dispose(); }
}
