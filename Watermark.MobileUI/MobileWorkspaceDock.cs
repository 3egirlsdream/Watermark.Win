using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Razor.Workspace;
using Watermark.Avalonia.Controls;

namespace Watermark.MobileUI;

/// <summary>The mobile category bar and contextual tool rail, retaining each category's selection and view.</summary>
public sealed class MobileWorkspaceDock : UserControl, IMobileWorkspaceTools
{
    private static readonly (WMWorkspaceMode Mode, string Label, string Icon)[] modes =
    [ (WMWorkspaceMode.Crop, "裁切", "crop"), (WMWorkspaceMode.Template, "模板", "grid-four"),
        (WMWorkspaceMode.ColorGrade, "调色", "sliders-horizontal"), (WMWorkspaceMode.MultiFrame, "多帧", "stack"), (WMWorkspaceMode.Collage, "拼图", "columns") ];
    private readonly WMNativeWorkspaceHost host;
    private readonly IReadOnlyDictionary<WMWorkspaceMode, Func<MobileWorkspaceCategory>> factories;
    private readonly Dictionary<WMWorkspaceMode, MobileWorkspaceCategory> categories = [];
    private readonly Dictionary<WMWorkspaceMode, Button> modeButtons = [];
    private readonly Dictionary<WMMobileEditorTool, (Button Button, Border Icon, TextBlock Label)> toolButtons = [];
    private readonly Grid root = new() { RowDefinitions = new RowDefinitions("*,78,Auto") };
    private readonly ScrollViewer content = new();
    private readonly Border contentInset = new();
    private readonly StackPanel rail = new() { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(8, 4, 22, 4) };
    private readonly Border railFrame, modesFrame;
    private readonly StackPanel phoneModes = new() { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(12, 4, 12, 0) };
    private readonly UniformGrid sideModes = new() { Columns = 5, Margin = new Thickness(12, 0) };
    private readonly IWMHapticFeedback? haptic;
    private readonly string sessionId;
    private readonly long generation;
    private readonly CancellationTokenSource lifetime = new();
    private MobileWorkspaceCategory current;
    private bool disposed, changing, sidebar;
    private WMWorkspaceMode? presentedMode;
    private Thickness safeArea;
    public Control View => this;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public bool IsBusy => changing || current.IsBusy;
    public WMMobileToolPresentation Presentation => current.Presentation;
    public MobileWorkspaceCategory CurrentCategory => current;
    public WMNativeAppliedTemplateSession? AppliedTemplateSession => current.AppliedTemplateSession;
    public event Action? PresentationChanged;
    public event Action? CropRequested;
    public event Action? TemplateDesignerRequested;
    private void OpenTemplateDesigner() { if(IsCurrent && !IsBusy) TemplateDesignerRequested?.Invoke(); }
    public Task<MobileTemplateDesignerPage?> CreateTemplateDesignerAsync(MobileShell shell,NativePreviewBitmapCache cache) => IsCurrent && current is MobileTemplateCategory template ? template.CreateInstanceDesignerAsync(shell,cache) : Task.FromResult<MobileTemplateDesignerPage?>(null);
    public event Action<string, bool>? Notice;
    private bool IsCurrent => !disposed && host.Controller.State.SessionId == sessionId && host.Controller.State.SessionGeneration == generation;

    public MobileWorkspaceDock(WMNativeWorkspaceHost host, IReadOnlyDictionary<WMWorkspaceMode, Func<MobileWorkspaceCategory>> factories, IWMHapticFeedback? haptic = null)
    {
        this.host = host; this.factories = factories; this.haptic = haptic;
        foreach (var mode in modes.Where(item => item.Mode != WMWorkspaceMode.Crop))
            if (!factories.ContainsKey(mode.Mode)) throw new ArgumentException($"缺少 {mode.Label} 分类面板。", nameof(factories));
        sessionId = host.Controller.State.SessionId ?? throw new InvalidOperationException("请先打开图片会话。"); generation = host.Controller.State.SessionGeneration;
        Background = MobileVisuals.Brush("#F4F4F4");
        content.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled; content.Content = contentInset; root.Children.Add(content);
        railFrame = new Border { Child = MobileDockVisuals.Rail(rail), Background = MobileVisuals.Brush("#FAFAFB"), BorderBrush = MobileVisuals.Brush("#14252525"), BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(railFrame, 1); root.Children.Add(railFrame);
        foreach (var (mode, label, _) in modes)
        {
            var button = MobileVisuals.Button(label, new Border()); button.Classes.Add("color-action"); button.Width = 78; button.Height = button.MinHeight = 40; button.CornerRadius = new CornerRadius(11);
            button.Click += async (_, _) => await SwitchModeAsync(mode); modeButtons[mode] = button; phoneModes.Children.Add(button);
        }
        modesFrame = new Border { Child = MobileDockVisuals.Rail(phoneModes), BorderBrush = MobileVisuals.Brush("#14252525"), BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(modesFrame, 2); root.Children.Add(modesFrame); Content = root;
        current = GetCategory(host.Controller.State.Mode is WMWorkspaceMode.Crop or WMWorkspaceMode.TemplateDesign ? WMWorkspaceMode.Template : host.Controller.State.Mode);
        contentInset.Child = current; BuildRail(); SizeChanged += (_, _) => { ResizeRail(); ResizeViewport(); }; Present(host.Controller.State);
    }
    private MobileWorkspaceCategory GetCategory(WMWorkspaceMode mode)
    {
        if (categories.TryGetValue(mode, out var existing)) return existing;
        var category = factories[mode]();
        if (category.Mode != mode) { category.Dispose(); throw new ArgumentException("分类工厂返回了不同类型的面板。", nameof(factories)); }
        if(category is MobileTemplateCategory template) template.FullEditorRequested += OpenTemplateDesigner;
        category.Changed += CategoryChanged; category.Notice += ForwardNotice; categories.Add(mode, category); return category;
    }
    private void ForwardNotice(string message, bool error) { if (IsCurrent) Notice?.Invoke(message, error); }
    private void CategoryChanged()
    {
        if (!IsCurrent) return;
        Present(host.Controller.State); PresentationChanged?.Invoke();
        if (toolButtons.TryGetValue(current.ActiveTool, out var selected)) Dispatcher.UIThread.Post(() => { if (!disposed) selected.Button.BringIntoView(); });
    }
    public async Task<bool> SwitchModeAsync(WMWorkspaceMode mode)
    {
        if (!IsCurrent || !modeButtons.ContainsKey(mode) || ModeDisabled(mode) || host.Controller.State.Mode == mode) return false;
        if (mode == WMWorkspaceMode.Crop) { haptic?.Perform(); CropRequested?.Invoke(); return true; }
        changing = true; Present(host.Controller.State); PresentationChanged?.Invoke();
        try
        {
            GetCategory(mode); await host.Controller.SetModeAsync(mode, lifetime.Token);
            if (!IsCurrent || host.Controller.State.Mode != mode) return false;
            Present(host.Controller.State); haptic?.Perform(); return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { ForwardNotice(ex.Message, true); return false; }
        finally { changing = false; if (IsCurrent) { Present(host.Controller.State); PresentationChanged?.Invoke(); } }
    }
    private bool ModeDisabled(WMWorkspaceMode mode)
    {
        var state = host.Controller.State;
        return state.Mode != mode && (IsBusy || state.HasTransientEdits || AppliedTemplateSession?.HasEdits == true || state.ExportTool.IsBusy || state.MultiFrameTool.IsBusy || state.CollageTool.IsBusy
            || state.Mode is WMWorkspaceMode.Crop or WMWorkspaceMode.TemplateDesign || mode == WMWorkspaceMode.ColorGrade && !host.ColorEngine.Capability.IsAvailable);
    }
    public void Present(WMWorkspaceState state)
    {
        if (disposed) return;
        if (!IsCurrent || state.SessionId != sessionId || state.SessionGeneration != generation) { current.Deactivate(); contentInset.Child = null; IsEnabled = false; return; }
        IsEnabled = true;
        if (factories.ContainsKey(state.Mode) && current.Mode != state.Mode)
        {
            current.Deactivate(); current = GetCategory(state.Mode); contentInset.Child = null; current.SetLayout(sidebar); contentInset.Child = current; content.Offset = new Vector(); ResizeViewport(); BuildRail(); PresentationChanged?.Invoke();
        }
        current.Present(state);
        content.IsEnabled = railFrame.IsEnabled = !changing;
        if (presentedMode != state.Mode)
        {
            presentedMode = state.Mode;
            if (modeButtons.TryGetValue(state.Mode, out var selected)) Dispatcher.UIThread.Post(() => { if (IsCurrent && !sidebar) selected.BringIntoView(); }, DispatcherPriority.Loaded);
        }
        var small = !sidebar && current.Presentation.Space == WMMobileEditorSpace.Small;
        content.VerticalScrollBarVisibility = small ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden;
        content.VerticalContentAlignment = small ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
        current.VerticalAlignment = small ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
        foreach (var (mode, button) in modeButtons)
        {
            var active = state.Mode == mode; var (_, label, icon) = modes.Single(item => item.Mode == mode);
            var color = sidebar ? active ? MobileVisuals.Primary : MobileVisuals.Brush("#7A8698") : active ? MobileDockVisuals.Ink : MobileVisuals.Brush("#888888");
            var text = MobileVisuals.Text(label, sidebar ? 11.2 : 10.56, color, active ? FontWeight.Bold : FontWeight.Normal);
            var inline = new StackPanel { Orientation = Orientation.Horizontal, Spacing = sidebar ? 5 : 3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            inline.Children.Add(MobileVisuals.Icon(icon, 19, color, active ? "regular" : "light")); inline.Children.Add(text);
            var layer = new Grid(); layer.Children.Add(inline);
            if (active && !sidebar) layer.Children.Add(new Border { Height = 3, Width = 40.56, Background = MobileDockVisuals.Accent, CornerRadius = new CornerRadius(999), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) });
            if (!active && state.HasTransientEdits) { var locked = MobileVisuals.Icon("lock", 10, color); locked.HorizontalAlignment = HorizontalAlignment.Right; locked.VerticalAlignment = VerticalAlignment.Top; locked.Margin = new Thickness(0, 5, 4, 0); layer.Children.Add(locked); }
            button.Content = layer; button.IsEnabled = !ModeDisabled(mode); button.BorderBrush = active && sidebar ? MobileVisuals.Primary : Brushes.Transparent;
            button.BorderThickness = new Thickness(0, 0, 0, sidebar ? 2 : 0); AutomationProperties.SetHelpText(button, active ? "当前分类" : button.IsEnabled ? "切换分类" : "先完成当前编辑或任务");
        }
        foreach (var (tool, controls) in toolButtons)
        {
            var active = current.ActiveTool == tool; controls.Icon.Background = active ? MobileDockVisuals.Accent : Brushes.Transparent;
            TextElement.SetForeground((Control)controls.Icon.Child!, active ? MobileDockVisuals.Ink : MobileVisuals.Brush("#767676"));
            controls.Label.Foreground = active ? MobileDockVisuals.Ink : MobileVisuals.Brush("#767676"); controls.Label.FontWeight = active ? FontWeight.Bold : FontWeight.SemiBold;
            AutomationProperties.SetHelpText(controls.Button, active ? "当前工具" : "选择工具");
        }
    }
    private void BuildRail()
    {
        rail.Children.Clear(); toolButtons.Clear();
        foreach (var spec in current.Tools)
        {
            var copy = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var icon = new Border { Child = MobileVisuals.Icon(spec.Icon, 24, MobileDockVisuals.Ink), Width = 42, Height = 28, CornerRadius = new CornerRadius(11) }; copy.Children.Add(icon);
            var label = MobileVisuals.Text(spec.Label, 10, weight: FontWeight.SemiBold); label.TextTrimming = TextTrimming.CharacterEllipsis; label.HorizontalAlignment = HorizontalAlignment.Center; copy.Children.Add(label);
            var button = MobileVisuals.Button(spec.Label + "工具", copy); button.Classes.Add("color-action"); button.MinWidth = 48; button.Height = button.MinHeight = 70; button.Padding = new Thickness(2, 4);
            button.Click += (_, _) => { if (!IsCurrent) return; current.SelectTool(spec.Tool); content.Offset = new Vector(); };
            toolButtons[spec.Tool] = (button, icon, label); rail.Children.Add(button);
        }
        ResizeRail();
    }
    private void ResizeRail()
    {
        if (disposed || toolButtons.Count == 0) return;
        var width = Math.Max(48, (Bounds.Width - safeArea.Left - safeArea.Right - 30 - 2 * (toolButtons.Count - 1)) / toolButtons.Count);
        foreach (var (button, _, _) in toolButtons.Values) button.Width = width;
    }
    private void ResizeViewport()
    {
        if (disposed || current is null) return;
        current.SetViewport(new Size(Math.Max(0, Bounds.Width - contentInset.Padding.Left - contentInset.Padding.Right),
            Math.Max(0, Bounds.Height - (sidebar ? 54 : 130 + safeArea.Bottom) - contentInset.Padding.Top - contentInset.Padding.Bottom)));
    }
    public void SetLayout(bool sidebar, Thickness safeArea)
    {
        if (disposed) return;
        var changed = this.sidebar != sidebar; this.sidebar = sidebar; this.safeArea = safeArea;
        if (changed)
        {
            modesFrame.Child = null; phoneModes.Children.Clear(); sideModes.Children.Clear();
            foreach (var button in modeButtons.Values)
            {
                button.Width = sidebar ? double.NaN : 78; button.Height = button.MinHeight = sidebar ? 52 : 40; button.CornerRadius = new CornerRadius(sidebar ? 0 : 11);
                if (sidebar) sideModes.Children.Add(button); else phoneModes.Children.Add(button);
            }
            modesFrame.Child = sidebar ? sideModes : MobileDockVisuals.Rail(phoneModes);
        }
        root.RowDefinitions = new RowDefinitions(sidebar ? "54,*" : "*,78,Auto"); Grid.SetRow(modesFrame, sidebar ? 0 : 2); Grid.SetRow(content, sidebar ? 1 : 0);
        railFrame.IsVisible = !sidebar; modesFrame.Height = sidebar ? 54 : 52 + safeArea.Bottom;
        modesFrame.Padding = new Thickness(0, 0, 0, sidebar ? 0 : safeArea.Bottom); modesFrame.BorderThickness = new Thickness(0, sidebar ? 0 : 1, 0, sidebar ? 1 : 0);
        Background = modesFrame.Background = sidebar ? Brushes.White : MobileVisuals.Brush("#F4F4F4");
        var landscape = !sidebar && TopLevel.GetTopLevel(this)?.ClientSize is { Width: var width, Height: var height } && width > height && height <= 560;
        phoneModes.Margin = new Thickness(12 + safeArea.Left, 4, 12 + safeArea.Right, 0); rail.Margin = new Thickness(8 + safeArea.Left, 4, 22 + safeArea.Right, 4);
        sideModes.Margin = new Thickness(12, 0, 12 + safeArea.Right, 0);
        contentInset.Padding = sidebar ? new Thickness(14, 15, 14 + safeArea.Right, 20 + safeArea.Bottom) : new Thickness(14 + safeArea.Left, landscape ? 6 : 10, 14 + safeArea.Right, landscape ? 6 : 8);
        current.SetLayout(sidebar); ResizeViewport(); Present(host.Controller.State);
    }
    public bool TryHandleBack() => IsCurrent && current.TryHandleBack();
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { current.Deactivate(); base.OnDetachedFromVisualTree(e); }
    public void Dispose()
    {
        if (disposed) return; disposed = true; lifetime.Cancel(); contentInset.Child = null; content.Content = null;
        foreach (var category in categories.Values) { if(category is MobileTemplateCategory template) template.FullEditorRequested -= OpenTemplateDesigner; category.Changed -= CategoryChanged; category.Notice -= ForwardNotice; category.Dispose(); }
        PendingDisposal = Task.WhenAll(categories.Values.Select(category => category.PendingDisposal));
        categories.Clear(); rail.Children.Clear(); toolButtons.Clear(); lifetime.Dispose(); Content = null;
    }
}
