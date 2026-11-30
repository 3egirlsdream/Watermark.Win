using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed class TemplateLayoutOverlay : Grid, IDisposable
{
    private readonly TemplateCanvas canvas;
    private readonly Button trigger, offerButton;
    private readonly TextBlock summary;
    private readonly Border floatingPanel;
    private readonly TemplateLayoutPanel panel = new();
    private readonly Canvas offerLayer = new();
    private WMTemplateEditorState? editor;
    private TemplateAnchorOffer? offer;
    private IPointer? panelPointer;
    private Point dragStart, panelStart;
    private Point panelPosition;
    private bool positionedManually;
    private readonly double topInset;

    public TemplateLayoutOverlay(TemplateCanvas canvas, double topInset = 10)
    {
        this.canvas = canvas;
        this.topInset = topInset;
        panel.GetFrame = () => canvas.CurrentFrame;
        summary = new TextBlock { FontSize = 11, Foreground = StudioTheme.InkSecondary, VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 175, TextTrimming = TextTrimming.CharacterEllipsis };
        trigger = Pill("布局", "layout", summary);
        trigger.HorizontalAlignment = HorizontalAlignment.Center;
        trigger.VerticalAlignment = VerticalAlignment.Top;
        AutomationProperties.SetAutomationId(trigger, "template-layout-toggle");
        trigger.Click += (_, _) => { if (!TryClose()) Open(); };
        Children.Add(new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, topInset, 0, 0),
            CornerRadius = new CornerRadius(999), BoxShadow = StudioTheme.FloatingShadow, Child = trigger
        });

        var title = new Border
        {
            Background = StudioTheme.SubtleSurface, Padding = new Thickness(12, 0, 6, 0), Height = 36,
            CornerRadius = new CornerRadius(9, 9, 0, 0), Cursor = new Cursor(StandardCursorType.SizeAll)
        };
        var close = Pill("关闭布局", "x", iconOnly: true);
        close.Padding = new Thickness(4);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Center;
        close.Click += (_, _) => { TryClose(); trigger.Focus(); };
        title.Child = new Grid
        {
            Children = { new TextBlock { Text = "布局", FontWeight = FontWeight.SemiBold, FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center, Foreground = StudioTheme.InkPrimary }, close }
        };
        title.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(title).Properties.IsLeftButtonPressed || close.IsPointerOver) return;
            panelPointer = e.Pointer;
            dragStart = e.GetPosition(this);
            panelStart = panelPosition;
            e.Pointer.Capture(title);
            e.Handled = true;
        };
        title.PointerMoved += (_, e) =>
        {
            if (!ReferenceEquals(panelPointer, e.Pointer)) return;
            positionedManually = true;
            panelPosition = panelStart + (e.GetPosition(this) - dragStart);
            PlacePanel();
            e.Handled = true;
        };
        title.PointerReleased += (_, e) =>
        {
            if (!ReferenceEquals(panelPointer, e.Pointer)) return;
            panelPointer = null;
            e.Pointer.Capture(null);
            e.Handled = true;
        };
        title.PointerCaptureLost += (_, _) => panelPointer = null;

        var scroll = new ScrollViewer
        {
            Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var content = new DockPanel();
        DockPanel.SetDock(title, Dock.Top);
        content.Children.Add(title);
        content.Children.Add(scroll);
        floatingPanel = new Border
        {
            Child = content, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Background = StudioTheme.PanelSurface, BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), BoxShadow = StudioTheme.FloatingShadow, IsVisible = false
        };
        Children.Add(floatingPanel);
        AutomationProperties.SetAutomationId(floatingPanel, "template-layout-floating");

        offerButton = Pill("贴靠", "link-simple");
        offerButton.IsVisible = false;
        offerButton.Click += (_, _) =>
        {
            var current = offer;
            OnAnchorOfferChanged(null);
            current?.Bind();
        };
        offerLayer.Children.Add(offerButton);
        Children.Add(offerLayer);
        canvas.AnchorOfferChanged += OnAnchorOfferChanged;
        IsVisible = false;
        SizeChanged += (_, _) => { PlacePanel(); PlaceOffer(); };
    }

    public Func<(int Width, int Height)?> PrimarySourceSize { set => panel.PrimarySourceSize = value; }
    public Action<string> ReportError { set => panel.ReportError = value; }
    public bool IsOpen => floatingPanel.IsVisible;

    public void Display(WMTemplateEditorState? state)
    {
        if (ReferenceEquals(editor, state)) return;
        if (editor is not null) editor.DetailedChanged -= OnChanged;
        TryClose();
        panel.Display(null);
        editor = state;
        IsVisible = state is not null;
        OnAnchorOfferChanged(null);
        if (editor is not null) editor.DetailedChanged += OnChanged;
        RefreshSummary();
    }

    public void Open()
    {
        if (editor is null || !IsEffectivelyVisible || !IsEffectivelyEnabled) return;
        canvas.DismissAnchorOffer();
        panel.Display(editor);
        floatingPanel.IsVisible = true;
        PlacePanel();
    }

    public bool TryClose()
    {
        if (!IsOpen) return false;
        panel.CloseEditors();
        panel.Display(null);
        floatingPanel.IsVisible = false;
        return true;
    }

    public bool CommitPendingInputs() => !IsOpen || panel.CommitPendingInputs();

    private void OnChanged(WMTemplateChangeSet change)
    {
        if (change.Phase != WMTemplateChangePhase.Begin) RefreshSummary();
    }

    private void RefreshSummary()
    {
        if (editor is null) return;
        var node = editor.SelectedControlId is { } id ? WMControlTree.Find(editor.Draft, id) : null;
        if (editor.Draft.LayoutSchemaVersion >= WMLayoutMigration.V3SchemaVersion && node?.Style.Constraints is { } constraints)
        {
            var target = constraints.Horizontal.TargetIds.Concat(constraints.Vertical.TargetIds).FirstOrDefault();
            var reference = target is not null && WMControlTree.Find(editor.Draft, target) is { } referenceNode
                ? TemplateLayoutPanel.LayerName(referenceNode) : "画布";
            var chain = editor.Draft.LayoutChains.FirstOrDefault(item => item.MemberIds.Contains(node.ID));
            summary.Text = chain?.Name ?? reference + " · " + TemplateLayoutPanel.DescribeAnchor(constraints);
        }
        else if (editor.Draft.LayoutSchemaVersion < WMLayoutMigration.V3SchemaVersion && node is not null)
            summary.Text = TemplateLayoutPanel.DescribeV2Layout(editor.Draft, node);
        else summary.Text = editor.Draft.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary ? "跟随主图" : "固定画布";
        ToolTip.SetTip(trigger, summary.Text);
    }

    private void PlacePanel()
    {
        var clearWidth = Math.Clamp(Bounds.Width * .22, 16, 108);
        var width = Math.Clamp(Bounds.Width - clearWidth, 0, 340);
        var minimumY = topInset + 38;
        var maxX = Math.Max(8, Bounds.Width - width - 8);
        var maxY = Math.Max(minimumY, Bounds.Height - 124);
        panelPosition = positionedManually
            ? new Point(Math.Clamp(panelPosition.X, 8, maxX), Math.Clamp(panelPosition.Y, minimumY, maxY))
            : new Point(maxX, minimumY);
        floatingPanel.Width = width;
        floatingPanel.MaxHeight = Math.Max(0, Bounds.Height - panelPosition.Y - 8);
        floatingPanel.Margin = new Thickness(panelPosition.X, panelPosition.Y, 0, 0);
    }

    private void OnAnchorOfferChanged(TemplateAnchorOffer? next)
    {
        offer = next;
        offerButton.IsVisible = offer is not null;
        if (offer is null) return;
        var label = $"贴靠到「{offer.TargetName}」";
        ((TextBlock)((StackPanel)offerButton.Content!).Children[1]).Text = label;
        AutomationProperties.SetName(offerButton, label);
        PlaceOffer();
    }

    private void PlaceOffer()
    {
        if (offer is null) return;
        offerButton.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(offerButton, Math.Clamp(offer.Position.X, 4, Math.Max(4, Bounds.Width - offerButton.DesiredSize.Width - 4)));
        Canvas.SetTop(offerButton, Math.Clamp(offer.Position.Y, 4, Math.Max(4, Bounds.Height - offerButton.DesiredSize.Height - 4)));
    }

    private static Button Pill(string label, string icon, TextBlock? detail = null, bool iconOnly = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 6 };
        row.Children.Add(new PhosphorIcon(icon) { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center });
        if (!iconOnly) row.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        if (detail is not null) row.Children.Add(detail);
        var button = new Button
        {
            Content = row, Padding = new Thickness(10, 5), MinHeight = 0, MinWidth = 0,
            Background = StudioTheme.CardSurface, Foreground = StudioTheme.InkPrimary,
            BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
            Classes = { "color-action" }, Cursor = new Cursor(StandardCursorType.Hand)
        };
        AutomationProperties.SetName(button, label);
        return button;
    }

    public void Dispose()
    {
        canvas.AnchorOfferChanged -= OnAnchorOfferChanged;
        Display(null);
        panel.Dispose();
    }
}
