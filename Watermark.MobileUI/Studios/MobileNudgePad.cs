using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Studios;

public sealed class MobileNudgePad : UserControl, IDisposable
{
    private readonly Func<WMTemplateEditorState?> getEditor;
    private readonly Func<WMDesignSceneFrame?> getFrame;
    private readonly IWMHapticFeedback? haptic;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(320) };
    private readonly List<Button> steps = [];
    private readonly List<IDisposable?> stepBackgrounds = [];
    private WMTemplateEditorState? owner;
    private string? target;
    private IPointer? pointer;
    private int dx, dy;

    public MobileNudgePad(Func<WMTemplateEditorState?> getEditor, Func<WMDesignSceneFrame?> getFrame,
        IWMHapticFeedback? haptic = null)
    {
        this.getEditor = getEditor;
        this.getFrame = getFrame;
        this.haptic = haptic;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var value in new[] { 1, 5, 20 })
        {
            var button = Chip($"{value}px", () => SetStep(value), bindBackground: false);
            steps.Add(button);
            stepBackgrounds.Add(null);
            row.Children.Add(button);
        }
        SetStep(1);

        var directions = new Grid { RowDefinitions = new("Auto,Auto"), ColumnDefinitions = new("52,52,52"),
            ColumnSpacing = 6, RowSpacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        Direction("↑", 0, -1, 0, 1);
        Direction("←", -1, 0, 1, 0);
        Direction("↓", 0, 1, 1, 1);
        Direction("→", 1, 0, 1, 2);

        var align = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (label, x, y) in new (string, double?, double?)[]
        {
            ("水平居中", .5, null), ("垂直居中", null, .5), ("左对齐", 0, null), ("右对齐", 1, null),
            ("顶对齐", null, 0), ("底对齐", null, 1)
        }) align.Children.Add(Chip(label, () => Align(x, y)));
        Content = new StackPanel { Margin = new(12, 8), Spacing = 8, Children =
        {
            row, directions, new ScrollViewer { Content = align, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }
        } };
        timer.Tick += (_, _) =>
        {
            timer.Interval = TimeSpan.FromMilliseconds(70);
            Repeat();
        };
        DetachedFromVisualTree += (_, _) => Finish();

        void Direction(string label, int x, int y, int r, int c)
        {
            var button = Chip(label, () => { if (Begin(x, y)) Finish(); });
            button.Width = button.Height = button.MinHeight = 48;
            button.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (e.Pointer.Type != PointerType.Touch && !e.GetCurrentPoint(button).Properties.IsLeftButtonPressed) return;
                if (!Begin(x, y)) return;
                e.PreventGestureRecognition();
                pointer = e.Pointer;
                pointer.Capture(button);
                timer.Interval = TimeSpan.FromMilliseconds(320);
                timer.Start();
                e.Handled = true;
            }, RoutingStrategies.Tunnel);
            button.AddHandler(PointerReleasedEvent, (_, e) =>
            {
                if (!ReferenceEquals(pointer, e.Pointer)) return;
                Finish();
                e.Handled = true;
            }, RoutingStrategies.Tunnel);
            button.PointerCaptureLost += (_, e) => { if (ReferenceEquals(pointer, e.Pointer)) Finish(); };
            Grid.SetRow(button, r);
            Grid.SetColumn(button, c);
            directions.Children.Add(button);
        }
    }

    public int Step { get; private set; }

    public void SetStep(int pixels)
    {
        Step = pixels is 1 or 5 or 20 ? pixels : throw new ArgumentOutOfRangeException(nameof(pixels));
        for (var i = 0; i < steps.Count; i++)
        {
            var active = new[] { 1, 5, 20 }[i] == pixels;
            stepBackgrounds[i]?.Dispose();
            stepBackgrounds[i] = steps[i].Bind(TemplatedControl.BackgroundProperty,
                new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(active ? "AccentSoftBrush" : "SurfaceMutedBrush"));
        }
    }

    public bool Begin(int horizontal, int vertical)
    {
        if (owner is not null || getEditor() is not { IsTransactionActive: false, SelectedControlId: { } id } editor
            || WMControlTree.Find(editor.Draft, id) is not { IsLocked: false }
            || getFrame()?.Layers.FirstOrDefault(layer => layer.NodeId == id)?.Bounds is not { IsLocked: false }) return false;
        owner = editor;
        target = id;
        dx = horizontal;
        dy = vertical;
        editor.BeginTransaction("微调图层", WMTemplateChangeKind.Layout, [id]);
        Repeat();
        haptic?.Perform();
        return true;
    }

    public void Repeat()
    {
        if (owner is not { IsTransactionActive: true } editor || target is not { } id
            || WMControlTree.Find(editor.Draft, id) is not { IsLocked: false } control
            || getFrame() is not { } scene || scene.Layers.FirstOrDefault(layer => layer.NodeId == id)?.Bounds is not { } bounds)
            return;
        Translate(editor, control, scene, bounds, dx * Step, dy * Step);
    }

    public void Finish()
    {
        timer.Stop();
        var contact = pointer;
        pointer = null;
        if (contact?.Captured is not null) contact.Capture(null);
        var editor = owner;
        owner = null;
        target = null;
        if (editor?.IsTransactionActive == true) editor.CommitTransaction();
    }

    private void Align(double? x, double? y)
    {
        if (getEditor() is not { IsTransactionActive: false, SelectedControlId: { } id } editor
            || WMControlTree.Find(editor.Draft, id) is not { IsLocked: false } control
            || getFrame() is not { } scene
            || scene.Layers.FirstOrDefault(layer => layer.NodeId == id)?.Bounds is not { IsLocked: false } bounds) return;
        Translate(editor, control, scene, bounds,
            x is { } a ? (bounds.ParentWidth - bounds.Width) * a - bounds.X - bounds.ParentWidth * bounds.Transform.OffsetXPercent / 100 : 0,
            y is { } b ? (bounds.ParentHeight - bounds.Height) * b - bounds.Y - bounds.ParentHeight * bounds.Transform.OffsetYPercent / 100 : 0);
        haptic?.Perform();
    }

    private static void Translate(WMTemplateEditorState editor, IWMControl control, WMDesignSceneFrame scene,
        WMDesignBounds bounds, double dx, double dy)
    {
        editor.Mutate("微调图层", () =>
        {
            if (control.Style.Position == WMPosition.Absolute)
            {
                var transform = control.Style.Transform;
                transform.OffsetXPercent += 100 * dx / Math.Max(1, bounds.ParentWidth);
                transform.OffsetYPercent += 100 * dy / Math.Max(1, bounds.ParentHeight);
            }
            else
            {
                var shortEdge = Math.Max(1, Math.Min(scene.ContentViewport.Width, scene.ContentViewport.Height));
                var margin = control.Style.Margin;
                control.Style.Margin = new(margin.Left + 100 * dx / shortEdge, margin.Top + 100 * dy / shortEdge, margin.Right, margin.Bottom);
            }
        }, WMTemplateChangeKind.Layout, [control.ID]);
    }

    private static Button Chip(string label, Action action, bool bindBackground = true)
    {
        var button = MobileMotion.SurfaceButton(MobileVisuals.Button(label, MobileVisuals.Text(label, 13.5, MobileVisuals.Primary, FontWeight.SemiBold)));
        button.Padding = new(13, 0);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.CornerRadius = new(12);
        if (bindBackground) MobileVisuals.BindToken(button, TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
        button.Click += (_, _) => action();
        return button;
    }

    public void Dispose()
    {
        Finish();
        foreach (var binding in stepBackgrounds) binding?.Dispose();
        stepBackgrounds.Clear();
    }
}
