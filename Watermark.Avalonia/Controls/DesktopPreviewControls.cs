using Avalonia;
using Avalonia.Automation;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>Desktop preview chrome. The host retains all pixels, leases and rendering.</summary>
public sealed class DesktopPreviewControls : UserControl, IDisposable
{
    private readonly Grid surface;
    private readonly Grid root, busyLayer;
    private readonly Border ambientGlow, appliedProgress;
    private readonly StackPanel appliedLoading;
    private readonly DesktopBackdropBlur backdrop = new();
    private readonly Grid emptyFrame;
    private readonly Border toolbar, originalBadge, busyFrame;
    private readonly TextBlock mode = Text("模板预览", 12, "#0F172A", 600);
    private readonly Button designTemplate, splitCompare, hold, exif, stageThemeButton;
    private readonly TextBlock designTemplateText, splitCompareText;
    private readonly PhosphorIcon splitCompareIcon;
    private readonly Border toolbarDivider;
    private readonly PhosphorIcon stageThemeIcon;
    private readonly DesktopLoadingSpinner spinner, appliedSpinner;
    private bool darkStage, splitCompareActive;
    private readonly IBrush normalBackground = new LinearGradientBrush
    {
        StartPoint = RelativePoint.TopLeft, EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = [new(Color.Parse("#F4F6F9"), 0), new(Color.Parse("#E6EBF2"), 1)]
    };
    private readonly IBrush appliedBackground = Brush("#E9EDF3");
    private readonly IBrush darkStageBackground = Brush("#222731");
    private IPointer? pointer;
    private Control? captureTarget;
    private Key? heldKey;
    private bool holding, canCompare, disposed;
    private string? mediaIdentity;
    private long frameGeneration;
    private bool framePending;
    private TimeSpan busyElapsed;
    private TimeSpan? previousBusyFrame;
    private readonly List<Visual> visibilityAncestors = [];
    public Button EmptyImportButton { get; }
    public Button DesignTemplateButton => designTemplate;
    public TextBlock EmptyCaption { get; } = Text("导入图片开始编辑", 13, "#6B7280");
    public Control ImageViewport => surface;
    public event Action<bool>? ComparisonRequested;
    public event Action<bool>? SplitComparisonChanged;
    public event Action? ExifRequested;
    public event Action? ImportRequested;
    public event Action? DesignTemplateRequested;

    public DesktopPreviewControls(Image image, Control? gpu, Control appliedCanvas)
    {
        UseLayoutRounding = false; ClipToBounds = true;
        FontFamily = new FontFamily("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
        root = new Grid { Background = normalBackground };
        var glow = new RadialGradientBrush { Center = new RelativePoint(.5, .42, RelativeUnit.Relative), GradientOrigin = new RelativePoint(.5, .42, RelativeUnit.Relative), GradientStops = [new(Color.Parse("#BDFFFFFF"), 0), new(Color.Parse("#00EDF0F4"), 1)] };
        ambientGlow = new Border { Background = glow, IsHitTestVisible = false };
        root.Children.Add(ambientGlow);
        surface = new Grid { Margin = new Thickness(22), Background = Brushes.Transparent, ClipToBounds = true }; image.Margin = new Thickness(0); surface.Children.Add(image);
        if (gpu is not null) { gpu.Margin = new Thickness(0); surface.Children.Add(gpu); }
        root.Children.Add(surface);
        AutomationProperties.SetAutomationId(surface, "desktop-preview-stage");
        root.Children.Add(appliedCanvas);
        appliedSpinner = new DesktopLoadingSpinner(28, 3, Brush("#536174")) { HorizontalAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetAutomationId(appliedSpinner, "applied-loading-spinner");
        var preparingLabel = DesktopColorTypography.Text("正在准备可编辑画面", 12, 18, "#536174");
        AutomationProperties.SetAutomationId(preparingLabel, "applied-loading-label");
        appliedLoading = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 10,
            IsVisible = false, IsHitTestVisible = false, Children = { appliedSpinner, preparingLabel }
        };
        AutomationProperties.SetName(appliedLoading, preparingLabel.Text);
        appliedProgress = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Top, Background = Brush("#1769D2"), IsHitTestVisible = false };
        AutomationProperties.SetAutomationId(appliedProgress, "applied-render-progress");
        AutomationProperties.SetName(appliedProgress, "正在更新模板预览");
        root.Children.Add(appliedProgress);
        var emptyContent = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var imageIcon = new PhosphorIcon("image-square") { Width = 128, Height = 128, HorizontalAlignment = HorizontalAlignment.Center }; TextElement.SetForeground(imageIcon, Brush("#E9E9E9")); emptyContent.Children.Add(imageIcon); emptyContent.Children.Add(EmptyCaption);
        EmptyImportButton = Button("导入照片开始处理", emptyContent); EmptyImportButton.Padding = new Thickness(36, 28); EmptyImportButton.BorderThickness = new Thickness(1); EmptyImportButton.BorderBrush = Brushes.Transparent; EmptyImportButton.CornerRadius = new CornerRadius(10); EmptyImportButton.MinHeight = 188;
        EmptyImportButton.Click += (_, _) => { if (!disposed) ImportRequested?.Invoke(); };
        emptyFrame = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinHeight = 188 };
        EmptyCaption.HorizontalAlignment = HorizontalAlignment.Center;
        emptyFrame.Children.Add(new Rectangle { Fill = Brush("#A8FFFFFF"), Stroke = Brush("#4264748B"), StrokeThickness = 1, StrokeDashArray = new AvaloniaList<double> { 3, 3 }, RadiusX = 10, RadiusY = 10, IsHitTestVisible = false }); emptyFrame.Children.Add(EmptyImportButton); root.Children.Add(emptyFrame);
        AutomationProperties.SetAutomationId(emptyFrame, "desktop-preview-empty");
        mode.Margin = new Thickness(2, 0, 6, 0); mode.VerticalAlignment = VerticalAlignment.Center; mode.TextWrapping = TextWrapping.Wrap;
        var designIcon = new PhosphorIcon("pencil") { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(designIcon, StudioTheme.Accent);
        designTemplateText = Text("设计模板", 11, "#1D4ED8", 600);
        designTemplateText.VerticalAlignment = VerticalAlignment.Center;
        var designContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { designIcon, designTemplateText } };
        designTemplate = Button("设计模板", designContent, "color-action");
        designTemplate.Padding = new Thickness(10, 4);
        designTemplate.BorderThickness = new Thickness(1);
        designTemplate.BorderBrush = StudioTheme.AccentBorder;
        designTemplate.Background = StudioTheme.AccentSoft;
        designTemplate.CornerRadius = new CornerRadius(999);
        designTemplate.Cursor = new Cursor(StandardCursorType.Hand);
        AutomationProperties.SetAutomationId(designTemplate, "preview-design-template");
        ToolTip.SetTip(designTemplate, "基于当前图片在主界面设计或编辑模板");
        designTemplate.Click += (_, _) => { EndComparison(); if (!disposed) DesignTemplateRequested?.Invoke(); };
        splitCompareIcon = new PhosphorIcon("columns") { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(splitCompareIcon, Brush("#465268"));
        splitCompareText = Text("分屏对比", 11, "#465268", 500);
        splitCompareText.VerticalAlignment = VerticalAlignment.Center;
        var splitContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { splitCompareIcon, splitCompareText } };
        splitCompare = Button("分屏对比", splitContent, "preview-compare");
        splitCompare.Padding = new Thickness(9, 4.5);
        splitCompare.BorderThickness = new Thickness(1);
        splitCompare.BorderBrush = Brush("#3864748B");
        splitCompare.Background = Brush("#E6FFFFFF");
        splitCompare.CornerRadius = new CornerRadius(999);
        splitCompare.Cursor = new Cursor(StandardCursorType.Hand);
        splitCompare.IsVisible = false;
        AutomationProperties.SetAutomationId(splitCompare, "preview-split-compare");
        ToolTip.SetTip(splitCompare, "开启/关闭左右分屏卷帘对比原图与调色效果");
        splitCompare.Click += (_, _) =>
        {
            if (disposed || !canCompare) return;
            EndComparison();
            splitCompareActive = !splitCompareActive;
            UpdateSplitCompareChrome();
            SplitComparisonChanged?.Invoke(splitCompareActive);
        };
        var holdText = Text("按住看原图", 11, "#465268"); holdText.TextWrapping = TextWrapping.Wrap; holdText.TextAlignment = TextAlignment.Center;
        hold = Button("按住看原图", holdText, "preview-compare"); hold.Padding = new Thickness(9, 5); hold.BorderThickness = new Thickness(1); hold.BorderBrush = Brush("#3864748B"); hold.Background = Brush("#E6FFFFFF"); hold.CornerRadius = new CornerRadius(999);
        hold.FocusAdorner = new FuncTemplate<Control>(() => new Border
        {
            Name = "PreviewCompareFocusRing", BorderBrush = Brush("#101010"), BorderThickness = new Thickness(2),
            CornerRadius = hold.CornerRadius, IsHitTestVisible = false
        });
        var exifIcon = new PhosphorIcon("info") { Width = 18, Height = 18 }; TextElement.SetForeground(exifIcon, StudioTheme.InkSecondary);
        exif = Button("查看 EXIF", exifIcon, "preview-exif"); exif.Width = exif.Height = 28; exif.CornerRadius = new CornerRadius(999); exif.Click += (_, _) => { EndComparison(); if (!disposed) ExifRequested?.Invoke(); };
        ToolTip.SetTip(exif, "查看照片 EXIF 信息");
        var moonIcon = new PhosphorIcon("moon") { Width = 16, Height = 16 }; TextElement.SetForeground(moonIcon, StudioTheme.InkSecondary);
        var sunIcon = new PhosphorIcon("sun") { Width = 16, Height = 16 }; TextElement.SetForeground(sunIcon, StudioTheme.InkSecondary);
        stageThemeIcon = moonIcon;
        stageThemeButton = Button("切换画布明暗背景", moonIcon, "preview-exif"); stageThemeButton.Width = stageThemeButton.Height = 28; stageThemeButton.CornerRadius = new CornerRadius(999);
        ToolTip.SetTip(stageThemeButton, "切换深色 / 浅色画布背景");
        stageThemeButton.Click += (_, _) =>
        {
            darkStage = !darkStage;
            stageThemeButton.Content = darkStage ? sunIcon : moonIcon;
            root.Background = darkStage ? darkStageBackground : (ambientGlow.IsVisible ? normalBackground : appliedBackground);
            ambientGlow.Opacity = darkStage ? 0 : 1;
        };
        toolbarDivider = new Border { Width = 1, Height = 14, Background = StudioTheme.BorderStrong, Margin = new Thickness(2, 0), VerticalAlignment = VerticalAlignment.Center };
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Children = { mode, designTemplate, splitCompare, hold, toolbarDivider, stageThemeButton, exif } };
        toolbar = new Border { Child = commands, Background = Brush("#F2FFFFFF"), BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999), Padding = new Thickness(12, 4, 6, 4), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 0, 0), BoxShadow = StudioTheme.FloatingShadow }; root.Children.Add(toolbar);
        AutomationProperties.SetAutomationId(toolbar, "desktop-preview-toolbar");
        originalBadge = new Border { Child = Text("原图", 11, "#FFFFFF"), Background = Brush("#C71F2937"), CornerRadius = new CornerRadius(999), Padding = new Thickness(8, 4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 14, 14), IsHitTestVisible = false }; root.Children.Add(originalBadge);
        AutomationProperties.SetAutomationId(originalBadge, "desktop-preview-original");
        spinner = new DesktopLoadingSpinner { HorizontalAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetAutomationId(spinner, "desktop-preview-spinner");
        var progress = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center }; progress.Children.Add(spinner); progress.Children.Add(Text("正在更新", 11, "#64748B"));
        busyFrame = new Border { Child = progress, Background = Brush("#E0FFFFFF"), BorderBrush = Brush("#141F2937"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(13, 10), IsHitTestVisible = false, BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 8, Blur = 24, Color = Color.Parse("#1F1F2937") }) };
        busyLayer = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        busyLayer.Children.Add(backdrop); busyLayer.Children.Add(busyFrame); root.Children.Add(busyLayer);
        AutomationProperties.SetAutomationId(backdrop, "desktop-preview-backdrop");
        AutomationProperties.SetAutomationId(busyFrame, "desktop-preview-busy");
        Content = root; HookPointer(surface); HookPointer(hold);
        SizeChanged += (_, _) =>
        {
            var radius = Math.Sqrt(Math.Pow(Bounds.Width * .5, 2) + Math.Pow(Bounds.Height * .58, 2)) * .34;
            glow.RadiusX = glow.RadiusY = new RelativeScalar(radius, RelativeUnit.Absolute);
            emptyFrame.Width = Math.Max(202, Math.Min(420, Math.Max(0, Bounds.Width - 44) * .7));
            toolbar.MaxWidth = Math.Max(300, Bounds.Width - 32);
        };
        hold.AddHandler(KeyDownEvent, (_, args) => { if (args.Key is Key.Space or Key.Enter && canCompare && heldKey is null) { heldKey = args.Key; BeginComparison(); args.Handled = true; } }, RoutingStrategies.Tunnel);
        hold.AddHandler(KeyUpEvent, (_, args) => { if (args.Key == heldKey) { EndComparison(); args.Handled = true; } }, RoutingStrategies.Tunnel);
        hold.LostFocus += (_, _) => EndComparison();
        AttachedToVisualTree += (_, _) =>
        {
            if (disposed) return;
            foreach (var ancestor in this.GetVisualAncestors())
            { visibilityAncestors.Add(ancestor); ancestor.PropertyChanged += AncestorVisibilityChanged; }
            UpdateBusyAnimation();
        };
        DetachedFromVisualTree += (_, _) => { EndComparison(); StopBusyAnimation(reset: true); UnhookVisibility(); };
        Present(null, false, "模板预览", false, false, false);
    }

    private Control? imageToolContent;

    public void SetImageToolContent(Control? content)
    {
        EndComparison();
        if (imageToolContent is not null) surface.Children.Remove(imageToolContent);
        imageToolContent = content;
        surface.Children[0].IsVisible = content is null;
        if (content is not null) surface.Children.Add(content);
    }

    public void Present(string? identity, bool hasPreview, string label, bool busy, bool original, bool enableCompare,
        bool applyingTemplate = false, bool appliedReady = true, bool updatingApplied = false,
        bool hasAppliedTemplate = false, bool isLibraryTemplateMode = false, bool hasTopRuler = false,
        bool splitCompareAvailable = false, bool splitCompareActive = false)
    {
        if (disposed) return;
        toolbar.Margin = new Thickness(0, hasTopRuler ? 28 : 12, 0, 0);
        if (!string.Equals(mediaIdentity, identity, StringComparison.Ordinal) || !hasPreview || !enableCompare || isLibraryTemplateMode) EndComparison();
        mediaIdentity = identity; canCompare = hasPreview && enableCompare && !isLibraryTemplateMode;
        this.splitCompareActive = splitCompareAvailable && splitCompareActive;
        var showBusy = !isLibraryTemplateMode && hasPreview && busy && !applyingTemplate;
        var showPreparing = applyingTemplate && !appliedReady && !original;
        var showAppliedProgress = !isLibraryTemplateMode && applyingTemplate && updatingApplied;
        if (busyLayer.IsVisible != showBusy || appliedLoading.IsVisible != showPreparing || appliedProgress.IsVisible != showAppliedProgress)
            StopBusyAnimation(reset: true);
        root.Background = darkStage ? darkStageBackground : (applyingTemplate ? appliedBackground : normalBackground);
        ambientGlow.IsVisible = !applyingTemplate;
        ambientGlow.Opacity = darkStage ? 0 : 1;
        mode.Text = isLibraryTemplateMode ? label : (applyingTemplate ? "模板设计" : label);
        surface.IsVisible = !isLibraryTemplateMode && hasPreview && (!applyingTemplate || original);
        emptyFrame.IsVisible = imageToolContent is null && !isLibraryTemplateMode && !hasPreview && !applyingTemplate;
        toolbar.IsVisible = isLibraryTemplateMode || hasPreview;
        designTemplate.IsVisible = imageToolContent is null && !isLibraryTemplateMode && hasPreview && !applyingTemplate;
        designTemplate.IsEnabled = canCompare;
        var designActionLabel = hasAppliedTemplate ? "编辑模板" : "设计模板";
        designTemplateText.Text = designActionLabel;
        AutomationProperties.SetName(designTemplate, designActionLabel);
        ToolTip.SetTip(designTemplate, hasAppliedTemplate ? "在主界面编辑当前图片的模板" : "基于当前图片在主界面开始设计模板");
        splitCompare.IsVisible = !isLibraryTemplateMode && splitCompareAvailable;
        splitCompare.IsEnabled = canCompare && splitCompareAvailable;
        UpdateSplitCompareChrome();
        hold.IsVisible = !isLibraryTemplateMode && (imageToolContent is null || enableCompare);
        exif.IsVisible = !isLibraryTemplateMode && imageToolContent is null;
        toolbarDivider.IsVisible = !isLibraryTemplateMode;
        originalBadge.IsVisible = !isLibraryTemplateMode && hasPreview && original;
        busyLayer.IsVisible = busyFrame.IsVisible = showBusy;
        if (appliedLoading.IsVisible != showPreparing)
        {
            appliedLoading.IsVisible = showPreparing;
            if (showPreparing) root.Children.Insert(root.Children.IndexOf(appliedProgress), appliedLoading);
            else root.Children.Remove(appliedLoading);
        }
        appliedProgress.IsVisible = showAppliedProgress;
        hold.IsEnabled = canCompare; exif.IsEnabled = !isLibraryTemplateMode && hasPreview;
        UpdateBusyAnimation();
    }
    private void StopBusyAnimation(bool reset = false)
    {
        frameGeneration++; framePending = false; previousBusyFrame = null;
        if (reset)
        {
            busyElapsed = spinner.Elapsed = appliedSpinner.Elapsed = TimeSpan.Zero;
            appliedProgress.Opacity = .25;
        }
    }
    private void AncestorVisibilityChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    { if (change.Property == IsVisibleProperty) UpdateBusyAnimation(); }
    private void UnhookVisibility()
    {
        foreach (var ancestor in visibilityAncestors) ancestor.PropertyChanged -= AncestorVisibilityChanged;
        visibilityAncestors.Clear();
    }
    private void UpdateBusyAnimation()
    {
        if (disposed || !HasPreviewAnimation) { StopBusyAnimation(reset: true); return; }
        if (!IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } top)
        { StopBusyAnimation(); return; }
        if (framePending) return;
        var generation = frameGeneration; framePending = true;
        top.RequestAnimationFrame(time =>
        {
            if (generation != frameGeneration) return;
            framePending = false;
            if (disposed || !HasPreviewAnimation || !IsEffectivelyVisible) { StopBusyAnimation(); return; }
            if (previousBusyFrame is { } previous && time > previous) busyElapsed += time - previous;
            previousBusyFrame = time;
            if (busyLayer.IsVisible)
            {
                spinner.Elapsed = busyElapsed;
                // Repaint the existing scene before sampling its backdrop.
                root.InvalidateVisual(); backdrop.InvalidateVisual();
            }
            if (appliedLoading.IsVisible) appliedSpinner.Elapsed = busyElapsed;
            if (appliedProgress.IsVisible)
            {
                var phase = busyElapsed.TotalMilliseconds % 1700 / 850;
                appliedProgress.Opacity = .25 + .65 * (.5 - .5 * Math.Cos(phase * Math.PI));
            }
            UpdateBusyAnimation();
        });
    }
    private bool HasPreviewAnimation => busyLayer.IsVisible || appliedLoading.IsVisible || appliedProgress.IsVisible;
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && busyLayer is not null) UpdateBusyAnimation();
    }
    public void EndComparison()
    {
        heldKey = null; var oldPointer = pointer; var oldTarget = captureTarget; pointer = null; captureTarget = null;
        if (oldPointer is not null && oldTarget is not null && ReferenceEquals(oldPointer.Captured, oldTarget)) oldPointer.Capture(null);
        if (!holding) return; holding = false; ComparisonRequested?.Invoke(false);
    }
    private void BeginComparison() { if (disposed || holding || !canCompare) return; holding = true; ComparisonRequested?.Invoke(true); }
    private void UpdateSplitCompareChrome()
    {
        if (splitCompareActive)
        {
            splitCompare.Background = StudioTheme.AccentSoft;
            splitCompare.BorderBrush = StudioTheme.AccentBorder;
            splitCompareText.Foreground = Brush("#2463D4");
            splitCompareText.FontWeight = FontWeight.SemiBold;
            TextElement.SetForeground(splitCompareIcon, Brush("#2463D4"));
        }
        else
        {
            splitCompare.Background = Brush("#E6FFFFFF");
            splitCompare.BorderBrush = Brush("#3864748B");
            splitCompareText.Foreground = Brush("#465268");
            splitCompareText.FontWeight = FontWeight.Medium;
            TextElement.SetForeground(splitCompareIcon, Brush("#465268"));
        }
    }

    private static bool IsInsideSplitHandle(object? source)
    {
        for (var v = source as Visual; v is not null; v = v.GetVisualParent())
            if (v is Control c && c.Classes.Contains("split-compare-handle")) return true;
        return false;
    }

    private void HookPointer(Control target)
    {
        target.AddHandler(PointerPressedEvent, (_, args) =>
        {
            if (!canCompare || pointer is not null || !args.GetCurrentPoint(target).Properties.IsLeftButtonPressed) return;
            if (ReferenceEquals(target, surface) && IsInsideSplitHandle(args.Source)) return;
            pointer = args.Pointer; captureTarget = target; pointer.Capture(target); BeginComparison(); args.Handled = true;
        }, RoutingStrategies.Tunnel);
        target.AddHandler(PointerReleasedEvent, (_, args) => { if (ReferenceEquals(pointer, args.Pointer)) { EndComparison(); args.Handled = true; } }, RoutingStrategies.Bubble, true);
        target.PointerCaptureLost += (_, _) => { if (ReferenceEquals(captureTarget, target)) EndComparison(); };
        target.PointerMoved += (_, args) =>
        {
            if (ReferenceEquals(captureTarget, target) && !new Rect(target.Bounds.Size).Contains(args.GetPosition(target))) EndComparison();
        };
        target.PointerExited += (_, args) =>
        {
            // Scene invalidation can clear pointer-over while the captured pointer
            // is still inside this stable surface or button (including its text).
            if (ReferenceEquals(captureTarget, target) && !new Rect(target.Bounds.Size).Contains(args.GetPosition(target))) EndComparison();
        };
    }
    public void Dispose() { if (disposed) return; EndComparison(); disposed = true; StopBusyAnimation(reset: true); UnhookVisibility(); busyLayer.IsVisible = false; }
    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
    private static TextBlock Text(string text, double size, string color, int weight = 400) => new NativeCssTextBlock { Text = text, FontSize = size, LineHeight = size * 1.5, FontWeight = (FontWeight)weight, Foreground = Brush(color) };
    private static Button Button(string name, Control content, string styleClass = "color-action") { var button = new Button { Content = content, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { styleClass } }; AutomationProperties.SetName(button, name); return button; }
    private sealed class PreviewToolbarLayout : Panel
    {
        private readonly Control label, hold, exif;
        private double labelWidth, holdWidth;
        public PreviewToolbarLayout(Control label, Control hold, Control exif) { this.label = label; this.hold = hold; this.exif = exif; Children.Add(label); Children.Add(hold); Children.Add(exif); }
        protected override Size MeasureOverride(Size availableSize)
        {
            foreach (var child in Children) child.Measure(Size.Infinity);
            var labelContent = Math.Max(0, label.DesiredSize.Width - 8); var holdContent = Math.Max(0, hold.DesiredSize.Width - 20);
            var deficit = Math.Max(0, label.DesiredSize.Width + hold.DesiredSize.Width + 28 + 8 - availableSize.Width);
            var basis = Math.Max(1, labelContent + holdContent);
            labelWidth = Math.Max(20, label.DesiredSize.Width - deficit * labelContent / basis);
            holdWidth = Math.Max(31, hold.DesiredSize.Width - deficit * holdContent / basis);
            label.Measure(new Size(labelWidth, double.PositiveInfinity)); hold.Measure(new Size(holdWidth, double.PositiveInfinity)); exif.Measure(new Size(28, double.PositiveInfinity));
            return new Size(labelWidth + holdWidth + 36, Children.Max(child => child.DesiredSize.Height));
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            label.Arrange(new Rect(0, 0, labelWidth, finalSize.Height)); hold.Arrange(new Rect(labelWidth + 4, 0, holdWidth, finalSize.Height)); exif.Arrange(new Rect(labelWidth + holdWidth + 8, 0, 28, finalSize.Height)); return finalSize;
        }
    }
}
