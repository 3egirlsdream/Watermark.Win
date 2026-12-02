using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

/// <summary>The mobile light/dark assignments, mode, parameters and full-resolution stack action.</summary>
public sealed class MobileMultiFrameCategory : MobileWorkspaceCategory
{
    private static readonly MobileWorkspaceTool[] specs =
    [
        new(WMMobileEditorTool.MultiFrameMaterial, "素材", "images", WMMobileEditorSpace.Medium),
        new(WMMobileEditorTool.MultiFrameMode, "模式", "grid-four", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.MultiFrameParameters, "参数", "sliders-horizontal", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.MultiFrameGenerate, "生成", "sparkle", WMMobileEditorSpace.Small)
    ];
    private readonly MobileWorkspaceThumbnailCache thumbnails;
    private readonly StackPanel materials = new() { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(2, 2, 22, 5) };
    private readonly Dictionary<(string Id, WMFrameRole? Role), Button> roles = [];
    private readonly TextBlock materialCount = new(), count = new(), description = new();
    private readonly TextBlock unavailable = MobileVisuals.Text("", 9.6, MobileDockVisuals.Muted);
    private readonly Border unavailablePanel;
    private readonly Button star, sky, normalize, repair, crop, run;
    private string? mediaSignature;
    public override WMWorkspaceMode Mode => WMWorkspaceMode.MultiFrame;
    public override IReadOnlyList<MobileWorkspaceTool> Tools => specs;
    protected override bool ControllerJobIsBusy => State.MultiFrameTool.IsBusy;
    protected override WMWorkspaceJobKind JobKind => WMWorkspaceJobKind.MultiFrame;
    protected override bool CanGenerate => State.MultiFrameTool.Capability?.IsAvailable == true && LightCount >= (State.MultiFrameTool.Draft.Mode == WMStackMode.StarTrail ? 2 : 3);
    private int LightCount => State.Media.Count(item => State.MultiFrameTool.Draft.Roles.GetValueOrDefault(item.Id) == WMFrameRole.Light);

    public MobileMultiFrameCategory(WMNativeWorkspaceHost host, MobileWorkspaceThumbnailCache thumbnails, IWMHapticFeedback? haptic = null) : base(host, haptic)
    {
        if (!thumbnails.IsFor(host)) throw new ArgumentException("缩略图缓存必须属于当前宿主。", nameof(thumbnails)); this.thumbnails = thumbnails;
        var materialPanel = new StackPanel(); materialPanel.Children.Add(MobileDockVisuals.Heading("素材排序", materialCount)); materialPanel.Children.Add(MobileDockVisuals.Rail(materials));
        star = MobileDockVisuals.Choice("星轨", "sparkle", async () => await SetModeAsync(WMStackMode.StarTrail));
        sky = MobileDockVisuals.Choice("静态星空 / 降噪", "moon-stars", async () => await SetModeAsync(WMStackMode.StaticSky));
        var modes = Rail(star, sky); unavailable.TextWrapping = TextWrapping.Wrap;
        unavailablePanel = new Border { Child = unavailable, Padding = new Thickness(12), CornerRadius = new CornerRadius(12), Background = MobileVisuals.Brush("#E8E8E8"), Margin = new Thickness(0, 4, 0, 0) };
        var modePanel = new StackPanel { Spacing = 4 }; modePanel.Children.Add(modes); modePanel.Children.Add(unavailablePanel);
        normalize = MobileDockVisuals.Choice("曝光归一", "toggle-left", async () => await SetParameterAsync("normalize", !State.MultiFrameTool.Draft.NormalizeExposure));
        repair = MobileDockVisuals.Choice("坏点修复", "toggle-left", async () => await SetParameterAsync("repair", !State.MultiFrameTool.Draft.RepairHotPixels));
        crop = MobileDockVisuals.Choice("自动裁剪", "toggle-left", async () => await SetParameterAsync("crop", !State.MultiFrameTool.Draft.AutoCrop));
        run = MobileDockVisuals.Run(async () => await RunOrCancelAsync());
        InitializeViews([(WMMobileEditorTool.MultiFrameMaterial, materialPanel), (WMMobileEditorTool.MultiFrameMode, modePanel),
            (WMMobileEditorTool.MultiFrameParameters, Rail(normalize, repair, crop)), (WMMobileEditorTool.MultiFrameGenerate, MobileDockVisuals.Generate(count, description, run))]); Present(State);
    }
    private static ScrollViewer Rail(params Control[] controls)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(2, 2, 22, 5) };
        foreach (var control in controls) panel.Children.Add(control); return MobileDockVisuals.Rail(panel);
    }
    public Task<bool> SetRoleAsync(string id, WMFrameRole? role)
    {
        if (!State.Media.Any(item => item.Id == id) || State.MultiFrameTool.Draft.Roles.GetValueOrDefault(id) == role) return Task.FromResult(false);
        return ChangeAsync(token => Host.Controller.UpdateMultiFrameDraftAsync(State.MultiFrameTool.Draft with
        { Roles = new Dictionary<string, WMFrameRole?>(State.MultiFrameTool.Draft.Roles, StringComparer.Ordinal) { [id] = role } }, token));
    }
    public Task<bool> SetModeAsync(WMStackMode mode)
    {
        if (!Enum.IsDefined(mode) || State.MultiFrameTool.Draft.Mode == mode || !Host.Capabilities.Probe(mode == WMStackMode.StarTrail ? WMImagingFeature.StarTrail : WMImagingFeature.MultiFrame).IsAvailable) return Task.FromResult(false);
        var defaults = WMMultiFrameStackSettings.CreateDefault(mode);
        return ChangeAsync(token => Host.Controller.UpdateMultiFrameDraftAsync(State.MultiFrameTool.Draft with { Mode = mode,
            NormalizeExposure = defaults.NormalizeExposure, RepairHotPixels = defaults.RepairHotPixels, AutoCrop = defaults.AutoCrop,
            Advanced = WMMultiFrameAdvancedDraft.CreateDefault(mode) }, token));
    }
    public Task<bool> SetParameterAsync(string parameter, bool value)
    {
        var draft = State.MultiFrameTool.Draft;
        if (parameter is "normalize" or "crop" && draft.Mode != WMStackMode.StaticSky) return Task.FromResult(false);
        var next = parameter switch { "normalize" => draft with { NormalizeExposure = value }, "repair" => draft with { RepairHotPixels = value }, "crop" => draft with { AutoCrop = value }, _ => draft };
        return next == draft ? Task.FromResult(false) : ChangeAsync(token => Host.Controller.UpdateMultiFrameDraftAsync(next, token));
    }
    protected override Task CommitAsync(CancellationToken token) => Host.Controller.CommitMultiFrameDraftAsync(token);
    protected override Task ExecuteAsync(CancellationToken token) => Host.Controller.ExecuteMultiFrameAsync(token);
    protected override void PresentCore(WMWorkspaceState state)
    {
        var draft = state.MultiFrameTool.Draft; var busy = IsBusy;
        materialCount.Text = $"{state.Media.Count} 张素材"; count.Text = $"{LightCount} 张亮场";
        description.Text = busy ? $"正在合成 · {state.Progress:0}%" : draft.Mode == WMStackMode.StarTrail ? "星轨合成" : "静态星空 / 降噪";
        MobileDockVisuals.Selected(star, draft.Mode == WMStackMode.StarTrail); MobileDockVisuals.Selected(sky, draft.Mode == WMStackMode.StaticSky);
        star.IsEnabled = CanEdit && Host.Capabilities.Probe(WMImagingFeature.StarTrail).IsAvailable; sky.IsEnabled = CanEdit && Host.Capabilities.Probe(WMImagingFeature.MultiFrame).IsAvailable;
        Toggle(normalize, draft.NormalizeExposure, CanEdit && draft.Mode == WMStackMode.StaticSky); Toggle(repair, draft.RepairHotPixels, CanEdit); Toggle(crop, draft.AutoCrop, CanEdit && draft.Mode == WMStackMode.StaticSky);
        unavailablePanel.IsVisible = state.MultiFrameTool.Capability?.IsAvailable != true;
        unavailable.Text = state.MultiFrameTool.Capability?.UnavailableReason ?? "当前设备暂未开放多帧处理";
        MobileDockVisuals.PresentRun(run, busy ? "取消合成" : "生成多帧结果", busy ? "stop-circle" : "stack", busy || CanEdit && CanGenerate);
        if (!busy && !CanGenerate) ToolTip.SetTip(run, state.MultiFrameTool.Capability?.IsAvailable == true ? $"至少选择 {(draft.Mode == WMStackMode.StarTrail ? 2 : 3)} 张亮场" : unavailable.Text);
        var signature = $"{Sidebar}:{Landscape}:" + string.Join('|', state.Media.Select(item => $"{item.Id}:{item.DisplayName}:{Host.Controller.GetMediaPreviewUrl(item.Id)}"));
        if (mediaSignature != signature) { mediaSignature = signature; BuildMaterials(state); }
        foreach (var ((id, role), button) in roles) { MobileDockVisuals.Selected(button, draft.Roles.GetValueOrDefault(id) == role); button.IsEnabled = CanEdit; }
    }
    private static void Toggle(Button button, bool active, bool enabled)
    {
        MobileDockVisuals.Selected(button, active); ((StackPanel)button.Content!).Children[0] = MobileVisuals.Icon(active ? "toggle-right" : "toggle-left", 23, active ? MobileDockVisuals.Ink : MobileVisuals.Brush("#343434")); button.IsEnabled = enabled;
    }
    private void BuildMaterials(WMWorkspaceState state)
    {
        materials.Children.Clear(); roles.Clear();
        foreach (var item in state.Media)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Landscape ? "76,*" : "*"), RowDefinitions = new RowDefinitions(Landscape ? "Auto,28" : "54,Auto,28"), RowSpacing = 4, ColumnSpacing = 4 };
            Control photo = thumbnails.Get(item) is { } bitmap ? new Image { Source = bitmap, Stretch = Stretch.UniformToFill } : MobileVisuals.Icon("image", 21, MobileDockVisuals.Muted);
            var thumbnail = new Border { Child = photo, Height = Landscape ? 76 : 54, Background = MobileVisuals.Brush("#DEDEDE"), CornerRadius = new CornerRadius(9), ClipToBounds = true };
            if (Landscape) Grid.SetRowSpan(thumbnail, 2); grid.Children.Add(thumbnail);
            var name = MobileVisuals.Text(item.DisplayName, 8.8, MobileVisuals.Brush("#4A4A4A"), FontWeight.Bold); name.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetRow(name, Landscape ? 0 : 1); if (Landscape) Grid.SetColumn(name, 1); grid.Children.Add(name);
            var choices = new Grid { ColumnDefinitions = new ColumnDefinitions(Sidebar ? "*,*,*" : "*,*"), ColumnSpacing = 2 };
            var options = Sidebar ? new WMFrameRole?[] { WMFrameRole.Light, WMFrameRole.Dark, null } : [WMFrameRole.Light, WMFrameRole.Dark];
            for (var index = 0; index < options.Length; index++)
            {
                var role = options[index]; var label = role == WMFrameRole.Light ? "亮场" : role == WMFrameRole.Dark ? "暗场" : "排除";
                var button = MobileDockVisuals.SmallAction(item.DisplayName + " " + label, MobileVisuals.Text(label, 8, MobileVisuals.Brush("#555555")), async () => await SetRoleAsync(item.Id, role));
                roles[(item.Id, role)] = button; Grid.SetColumn(button, index); choices.Children.Add(button);
            }
            Grid.SetRow(choices, Landscape ? 1 : 2); if (Landscape) Grid.SetColumn(choices, 1); grid.Children.Add(choices);
            materials.Children.Add(new Border { Child = grid, Width = Landscape ? 190 : 118, Padding = new Thickness(5), Background = MobileVisuals.Brush("#E8E8E8"), CornerRadius = new CornerRadius(13) });
        }
    }
    public override void Dispose() { materials.Children.Clear(); roles.Clear(); base.Dispose(); }
}
