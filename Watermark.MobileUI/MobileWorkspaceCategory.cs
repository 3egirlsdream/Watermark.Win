using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

public sealed record MobileWorkspaceTool(WMMobileEditorTool Tool, string Label, string Icon, WMMobileEditorSpace Space);

/// <summary>Presentation and lifetime of one original mobile category. All domain commands remain in the controller.</summary>
public abstract class MobileWorkspaceCategory : UserControl, IMobileAsyncPage
{
    private readonly MobileTaskGroup operations = new();
    public virtual Task PendingDisposal { get; protected set; } = Task.CompletedTask;
    protected Task<T> Own<T>(Func<Task<T>> work) => operations.Run(work);
    private readonly string sessionId;
    private readonly long generation;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? jobCancellation;
    private readonly Border viewport = new();
    private readonly StackPanel expanded = new() { Spacing = 14 };
    private readonly Dictionary<WMMobileEditorTool, Control> views = [];
    private bool disposed, running;
    protected WMNativeWorkspaceHost Host { get; }
    protected IWMHapticFeedback? Haptic { get; }
    protected CancellationToken LifetimeToken => lifetime.Token;
    protected WMWorkspaceState State => Host.Controller.State;
    protected bool IsCurrent => !disposed && State.SessionId == sessionId && State.SessionGeneration == generation;
    protected bool CanEdit => IsCurrent && State.Mode == Mode && !IsBusy && !State.ExportTool.IsBusy
        && !State.MultiFrameTool.IsBusy && !State.CollageTool.IsBusy && (!State.HasTransientEdits || State.TransientEditMode == Mode);
    public abstract WMWorkspaceMode Mode { get; }
    public virtual WMNativeAppliedTemplateSession? AppliedTemplateSession => null;
    public abstract IReadOnlyList<MobileWorkspaceTool> Tools { get; }
    public WMMobileEditorTool ActiveTool { get; private set; }
    public WMMobileToolPresentation Presentation => new(Mode, ActiveTool, Tools.First(item => item.Tool == ActiveTool).Space);
    public bool IsBusy => running || IsCurrent && ControllerJobIsBusy;
    protected abstract bool ControllerJobIsBusy { get; }
    protected abstract WMWorkspaceJobKind JobKind { get; }
    public bool Sidebar { get; private set; }
    protected Size Viewport { get; private set; }
    public void SetViewport(Size size) { Viewport = size; Present(State); }
    protected bool Landscape => !Sidebar && TopLevel.GetTopLevel(this)?.ClientSize is { Width: var width, Height: var height } && width > height && height <= 560;
    public Task<bool> PendingOperation { get; private set; } = Task.FromResult(false);
    public event Action? Changed;
    public event Action<string, bool>? Notice;

    protected MobileWorkspaceCategory(WMNativeWorkspaceHost host, IWMHapticFeedback? haptic)
    {
        Host = host; Haptic = haptic; sessionId = host.Controller.State.SessionId ?? throw new InvalidOperationException("请先打开图片会话。");
        generation = host.Controller.State.SessionGeneration; Content = viewport;
    }
    protected void InitializeViews(IEnumerable<(WMMobileEditorTool Tool, Control View)> panels)
    {
        foreach (var (tool, view) in panels) views.Add(tool, view);
        ActiveTool = Tools[0].Tool; ArrangeViews();
    }
    public virtual bool SelectTool(WMMobileEditorTool tool)
    {
        if (!IsCurrent || !views.ContainsKey(tool) || ActiveTool == tool) return false;
        ActiveTool = tool; ArrangeViews(); Haptic?.Perform(); Changed?.Invoke(); return true;
    }
    public void SetLayout(bool sidebar)
    {
        if (disposed) return;
        if (Sidebar != sidebar) { Sidebar = sidebar; ArrangeViews(); }
        Present(State);
    }
    private void ArrangeViews()
    {
        viewport.Child = null; expanded.Children.Clear();
        if (Sidebar) { foreach (var tool in Tools) expanded.Children.Add(views[tool.Tool]); viewport.Child = expanded; }
        else viewport.Child = views[ActiveTool];
    }
    public void Present(WMWorkspaceState state)
    {
        if (disposed) return;
        if (!IsCurrent || state.SessionId != sessionId || state.SessionGeneration != generation)
        { viewport.Child = null; IsEnabled = false; return; }
        IsEnabled = true; PresentCore(state);
    }
    protected abstract void PresentCore(WMWorkspaceState state);
    protected void NotifyChanged() { if (IsCurrent) { Present(State); Changed?.Invoke(); } }
    protected void ShowNotice(string message, bool error = false) { if (IsCurrent) Notice?.Invoke(message, error); }
    protected Task<bool> ChangeAsync(Func<CancellationToken, Task> command, bool feedback = true) => Own(() => ChangeAsyncCore(command, feedback));
    private async Task<bool> ChangeAsyncCore(Func<CancellationToken, Task> command, bool feedback = true)
    {
        if (!CanEdit) return false;
        try { await command(lifetime.Token); if (!IsCurrent) return false; if (feedback) Haptic?.Perform(); Present(State); return true; }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { if (IsCurrent) Notice?.Invoke(ex.Message, true); return false; }
    }
    public Task<bool> RunOrCancelAsync()
    {
        if (!IsCurrent || State.Mode != Mode) return Task.FromResult(false);
        if (IsBusy) return Own(CancelAsync);
        if (!CanEdit || !CanGenerate) return Task.FromResult(false);
        PendingOperation = Own(GenerateAsync); return PendingOperation;
    }
    protected abstract bool CanGenerate { get; }
    protected abstract Task CommitAsync(CancellationToken token);
    protected abstract Task ExecuteAsync(CancellationToken token);
    private async Task<bool> GenerateAsync()
    {
        running = true; jobCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); var token = jobCancellation.Token;
        Present(State); Changed?.Invoke();
        try
        {
            await CommitAsync(token); token.ThrowIfCancellationRequested();
            if (!IsCurrent || State.Mode != Mode) return false;
            await ExecuteAsync(token);
            if (!IsCurrent || token.IsCancellationRequested || State.ErrorMessage is not null) return false;
            Haptic?.Perform(); Notice?.Invoke(Mode == WMWorkspaceMode.Collage ? "拼图已生成" : "多帧合成完成", false); return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { if (IsCurrent) Notice?.Invoke(ex.Message, true); return false; }
        finally
        {
            running = false; jobCancellation.Dispose(); jobCancellation = null;
            if (IsCurrent) { Present(State); Changed?.Invoke(); }
        }
    }
    private async Task<bool> CancelAsync()
    {
        try
        {
            jobCancellation?.Cancel();
            if (State.ActiveJob.Kind == JobKind && ControllerJobIsBusy) await Host.Controller.CancelActiveJobAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (IsCurrent) Notice?.Invoke(ex.Message, true); }
        return false;
    }
    public virtual bool TryHandleBack() => false;
    public virtual void Deactivate() => jobCancellation?.Cancel();
    public virtual void Dispose()
    {
        if (disposed) return; disposed = true; lifetime.Cancel(); jobCancellation?.Cancel();
        viewport.Child = null; expanded.Children.Clear(); views.Clear(); Content = null;
        PendingDisposal = DrainAsync();
        async Task DrainAsync() { await operations.DrainAsync(); lifetime.Dispose(); }
    }
}

internal static class MobileDockVisuals
{
    public static readonly IBrush Ink = MobileVisuals.Brush("#252525"), Muted = MobileVisuals.Brush("#858585"), Accent = MobileVisuals.Brush("#FFC200");
    public static StackPanel Heading(string title, TextBlock detail)
    {
        detail.FontSize = 9.28; detail.Foreground = Muted;
        var panel = new StackPanel { Spacing = 2, MinHeight = 32, Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(MobileVisuals.Text(title, 12.48, Ink, FontWeight.Bold)); panel.Children.Add(detail); return panel;
    }
    public static Button Choice(string label, string icon, Func<Task> action)
    {
        var content = new StackPanel { Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(MobileVisuals.Icon(icon, 23, Ink)); var text = MobileVisuals.Text(label, 9.92, Ink); text.TextAlignment = TextAlignment.Center; content.Children.Add(text);
        var button = MobileVisuals.Button(label, content); button.Classes.Remove("tool"); button.Classes.Add("color-action");
        button.Width = 88; button.Height = button.MinHeight = 70; button.Padding = new Thickness(5, 7); button.CornerRadius = new CornerRadius(13);
        button.HorizontalContentAlignment = HorizontalAlignment.Center; button.Click += async (_, _) => { if (button.IsEffectivelyEnabled) await action(); }; return button;
    }
    public static void Selected(Button button, bool selected)
    {
        button.Background = selected ? Accent : MobileVisuals.Brush("#E8E8E8"); AutomationProperties.SetHelpText(button, selected ? "当前设置" : "调整设置");
        if (button.Content is StackPanel panel) foreach (var child in panel.Children) TextElement.SetForeground(child, selected ? Ink : MobileVisuals.Brush("#343434"));
        else if (button.Content is Control content) TextElement.SetForeground(content, selected ? Ink : MobileVisuals.Brush("#555555"));
    }
    public static ScrollViewer Rail(Control content) => new() { Content = content, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
        VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    public static Button SmallAction(string label, Control content, Func<Task> action)
    {
        var button = MobileVisuals.Button(label, content); button.Classes.Remove("tool"); button.Classes.Add("color-action"); button.MinHeight = button.Height = 28;
        button.CornerRadius = new CornerRadius(7); button.Background = MobileVisuals.Brush("#F7F7F7"); button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Click += async (_, _) => { if (button.IsEffectivelyEnabled) await action(); }; return button;
    }
    public static Grid Generate(TextBlock count, TextBlock description, Button run)
    {
        var summary = new StackPanel { Spacing = 3 }; count.FontSize = 11.2; count.FontWeight = FontWeight.Bold; count.Foreground = Ink;
        description.FontSize = 8.96; description.Foreground = MobileVisuals.Brush("#696969"); description.TextTrimming = TextTrimming.CharacterEllipsis;
        summary.Children.Add(count); summary.Children.Add(description);
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        root.Children.Add(new Border { Child = summary, Padding = new Thickness(12, 10), Background = MobileVisuals.Brush("#E8E8E8"), CornerRadius = new CornerRadius(12) });
        Grid.SetColumn(run, 1); root.Children.Add(run); return root;
    }
    public static Button Run(Func<Task> action)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(MobileVisuals.Icon("sparkle", 20, Ink)); content.Children.Add(MobileVisuals.Text("生成", 10.24, Ink, FontWeight.Bold));
        var button = MobileVisuals.Button("生成", content); button.Classes.Remove("tool"); button.Classes.Add("color-action"); button.Background = Accent;
        button.MinWidth = 150; button.MinHeight = 48; button.Padding = new Thickness(10, 0); button.CornerRadius = new CornerRadius(12); button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Click += async (_, _) => { if (button.IsEffectivelyEnabled) await action(); }; return button;
    }
    public static void PresentRun(Button button, string label, string icon, bool enabled)
    {
        var content = (StackPanel)button.Content!; content.Children[0] = MobileVisuals.Icon(icon, 20, enabled ? Ink : Muted); ((TextBlock)content.Children[1]).Text = label;
        ((TextBlock)content.Children[1]).Foreground = enabled ? Ink : Muted; AutomationProperties.SetName(button, label); ToolTip.SetTip(button, label);
        button.IsEnabled = enabled; button.Background = enabled ? Accent : MobileVisuals.Brush("#D1D1D1");
        if (enabled) button.ClearValue(Visual.OpacityProperty); else button.Opacity = 1;
    }
}
