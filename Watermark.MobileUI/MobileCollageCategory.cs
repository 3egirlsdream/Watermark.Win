using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>The original mobile collage material, layout and generate tools, over the shared durable controller.</summary>
public sealed class MobileCollageCategory : MobileWorkspaceCategory
{
    private static readonly MobileWorkspaceTool[] specs =
    [
        new(WMMobileEditorTool.CollageMaterial, "素材", "images", WMMobileEditorSpace.Medium),
        new(WMMobileEditorTool.CollageLayout, "布局", "columns", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.CollageGenerate, "生成", "sparkle", WMMobileEditorSpace.Small)
    ];
    private readonly MobileWorkspaceThumbnailCache thumbnails;
    private readonly StackPanel materials = new() { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(2, 2, 22, 5) };
    private readonly TextBlock materialCount = new(), count = new(), description = new();
    private readonly Button horizontal, vertical, run;
    private readonly List<(Button Button, bool Boundary)> materialButtons = [];
    private string? mediaSignature;
    public override WMWorkspaceMode Mode => WMWorkspaceMode.Collage;
    public override IReadOnlyList<MobileWorkspaceTool> Tools => specs;
    protected override bool ControllerJobIsBusy => State.CollageTool.IsBusy;
    protected override WMWorkspaceJobKind JobKind => WMWorkspaceJobKind.DerivedMedia;
    protected override bool CanGenerate => State.CollageTool.Draft.OrderedMediaIds.Count >= 2;

    public MobileCollageCategory(WMNativeWorkspaceHost host, MobileWorkspaceThumbnailCache thumbnails, IWMHapticFeedback? haptic = null) : base(host, haptic)
    {
        if (!thumbnails.IsFor(host)) throw new ArgumentException("缩略图缓存必须属于当前宿主。", nameof(thumbnails)); this.thumbnails = thumbnails;
        var materialPanel = new StackPanel(); materialPanel.Children.Add(MobileDockVisuals.Heading("素材排序", materialCount)); materialPanel.Children.Add(MobileDockVisuals.Rail(materials));
        horizontal = MobileDockVisuals.Choice("横向", "arrows-out-line-horizontal", async () => await SetDirectionAsync(WMCollageDirection.Horizontal));
        vertical = MobileDockVisuals.Choice("纵向", "arrows-out-line-vertical", async () => await SetDirectionAsync(WMCollageDirection.Vertical));
        var choices = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(2, 2, 22, 5) }; choices.Children.Add(horizontal); choices.Children.Add(vertical);
        run = MobileDockVisuals.Run(async () => await RunOrCancelAsync());
        InitializeViews([(WMMobileEditorTool.CollageMaterial, materialPanel), (WMMobileEditorTool.CollageLayout, MobileDockVisuals.Rail(choices)),
            (WMMobileEditorTool.CollageGenerate, MobileDockVisuals.Generate(count, description, run))]); Present(State);
    }
    public Task<bool> SetDirectionAsync(WMCollageDirection direction) => State.CollageTool.Draft.Direction == direction ? Task.FromResult(false)
        : ChangeAsync(token => Host.Controller.UpdateCollageDraftAsync(State.CollageTool.Draft with { Direction = direction }, token));
    public Task<bool> ToggleAsync(string id)
    {
        if (!State.Media.Any(item => item.Id == id)) return Task.FromResult(false);
        return ChangeAsync(token =>
        {
            var order = State.CollageTool.Draft.OrderedMediaIds.ToList(); if (!order.Remove(id)) order.Add(id);
            return Host.Controller.UpdateCollageDraftAsync(State.CollageTool.Draft with { OrderedMediaIds = order }, token);
        });
    }
    public Task<bool> MoveAsync(string id, int offset)
    {
        var order = State.CollageTool.Draft.OrderedMediaIds.ToList(); var index = order.IndexOf(id); var target = index + offset;
        if (index < 0 || target < 0 || target >= order.Count || offset == 0) return Task.FromResult(false);
        (order[index], order[target]) = (order[target], order[index]);
        return ChangeAsync(token => Host.Controller.UpdateCollageDraftAsync(State.CollageTool.Draft with { OrderedMediaIds = order }, token));
    }
    protected override Task CommitAsync(CancellationToken token) => Host.Controller.CommitCollageDraftAsync(token);
    protected override Task ExecuteAsync(CancellationToken token) => Host.Controller.ExecuteCollageAsync(token);
    protected override void PresentCore(WMWorkspaceState state)
    {
        var draft = state.CollageTool.Draft; var busy = IsBusy;
        materialCount.Text = $"{draft.OrderedMediaIds.Count} 张素材"; count.Text = $"{draft.OrderedMediaIds.Count} 张素材";
        description.Text = busy ? $"正在生成 · {state.ActiveJob.Progress:P0}" : $"{(draft.Direction == WMCollageDirection.Horizontal ? "横向拼接" : "纵向拼接")} · 间距 0 · 白色背景";
        MobileDockVisuals.Selected(horizontal, draft.Direction == WMCollageDirection.Horizontal); MobileDockVisuals.Selected(vertical, draft.Direction == WMCollageDirection.Vertical);
        horizontal.IsEnabled = vertical.IsEnabled = CanEdit;
        MobileDockVisuals.PresentRun(run, busy ? "取消生成" : "生成拼图", busy ? "stop-circle" : "columns", busy || CanEdit && CanGenerate);
        var signature = $"{Sidebar}:{Landscape}:" + string.Join('|', draft.OrderedMediaIds) + ":" + string.Join('|', state.Media.Select(item => $"{item.Id}:{item.DisplayName}:{Host.Controller.GetMediaPreviewUrl(item.Id)}"));
        if (signature != mediaSignature) { mediaSignature = signature; BuildMaterials(state); }
        foreach (var (button, boundary) in materialButtons) button.IsEnabled = CanEdit && !boundary;
    }
    private void BuildMaterials(WMWorkspaceState state)
    {
        materials.Children.Clear(); materialButtons.Clear();
        var byId = state.Media.ToDictionary(item => item.Id, StringComparer.Ordinal); var ids = state.CollageTool.Draft.OrderedMediaIds.Where(byId.ContainsKey).ToArray();
        for (var index = 0; index < ids.Length; index++)
        {
            var item = byId[ids[index]]; var grid = CardGrid(); var image = Thumbnail(item); grid.Children.Add(image);
            var label = Label($"{index + 1}. {item.DisplayName}"); Grid.SetRow(label, Landscape ? 0 : 1); if (Landscape) Grid.SetColumn(label, 1); grid.Children.Add(label);
            var actions = new Grid { ColumnDefinitions = new ColumnDefinitions(Sidebar ? "*,*,*" : "*,*"), ColumnSpacing = 2 };
            var previous = MobileDockVisuals.SmallAction("前移 " + item.DisplayName, MobileVisuals.Icon("caret-left", 14, MobileDockVisuals.Ink), async () => await MoveAsync(item.Id, -1));
            materialButtons.Add((previous, index == 0)); actions.Children.Add(previous);
            if (Sidebar)
            {
                var next = MobileDockVisuals.SmallAction("后移 " + item.DisplayName, MobileVisuals.Icon("caret-right", 14, MobileDockVisuals.Ink), async () => await MoveAsync(item.Id, 1));
                materialButtons.Add((next, index == ids.Length - 1)); Grid.SetColumn(next, 1); actions.Children.Add(next);
            }
            var remove = MobileDockVisuals.SmallAction("移除 " + item.DisplayName, MobileVisuals.Icon("x", 14, MobileDockVisuals.Ink), async () => await ToggleAsync(item.Id));
            materialButtons.Add((remove, false)); Grid.SetColumn(remove, Sidebar ? 2 : 1); actions.Children.Add(remove);
            Grid.SetRow(actions, Landscape ? 1 : 2); if (Landscape) Grid.SetColumn(actions, 1); grid.Children.Add(actions); materials.Children.Add(Card(grid));
        }
        var included = ids.ToHashSet(StringComparer.Ordinal);
        foreach (var item in state.Media.Where(item => !included.Contains(item.Id)))
        {
            var grid = CardGrid(); grid.RowDefinitions = new RowDefinitions(Landscape ? "*" : "54,Auto"); grid.Children.Add(Thumbnail(item));
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(MobileVisuals.Icon("plus", 14, MobileDockVisuals.Ink)); label.Children.Add(Label(item.DisplayName)); Grid.SetRow(label, Landscape ? 0 : 1); if (Landscape) Grid.SetColumn(label, 1); grid.Children.Add(label);
            var button = MobileVisuals.Button("加入 " + item.DisplayName, grid); button.Classes.Remove("tool"); button.Classes.Add("color-action"); button.Width = Landscape ? 190 : 118;
            button.Background = MobileVisuals.Brush("#E8E8E8"); button.CornerRadius = new CornerRadius(13); button.Padding = new Thickness(5);
            button.VerticalContentAlignment = VerticalAlignment.Stretch;
            button.Click += async (_, _) => { if (button.IsEffectivelyEnabled) await ToggleAsync(item.Id); }; materialButtons.Add((button, false)); materials.Children.Add(button);
        }
    }
    private Grid CardGrid() => new() { ColumnDefinitions = new ColumnDefinitions(Landscape ? "76,*" : "*"), RowDefinitions = new RowDefinitions(Landscape ? "Auto,28" : "54,Auto,28"), RowSpacing = 4, ColumnSpacing = 4 };
    private Border Thumbnail(WMWorkspaceMedia item)
    {
        Control content = thumbnails.Get(item) is { } bitmap ? new Image { Source = bitmap, Stretch = Stretch.UniformToFill } : MobileVisuals.Icon("image", 21, MobileDockVisuals.Muted);
        var frame = new Border { Child = content, Height = Landscape ? 76 : 54, Background = MobileVisuals.Brush("#DEDEDE"), CornerRadius = new CornerRadius(9), ClipToBounds = true };
        if (Landscape) Grid.SetRowSpan(frame, 2); return frame;
    }
    private Border Card(Control child) => new() { Child = child, Width = Landscape ? 190 : 118, Padding = new Thickness(5), Background = MobileVisuals.Brush("#E8E8E8"), CornerRadius = new CornerRadius(13) };
    private static TextBlock Label(string text) => new() { Text = text, FontSize = 8.8, FontWeight = FontWeight.Bold, Foreground = MobileVisuals.Brush("#4A4A4A"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    public override void Dispose() { materials.Children.Clear(); materialButtons.Clear(); base.Dispose(); }
}
