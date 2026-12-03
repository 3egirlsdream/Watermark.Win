using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

public enum DesktopTourMode
{
    None,
    Spotlight,
    Coachmark
}

public sealed record DesktopTourStep(
    string Id,
    string ShortLabel,
    string Title,
    string Description,
    Func<Control?> ResolveTarget,
    string PrimaryActionText,
    Func<Task>? PrimaryAction = null,
    bool PrimaryActionEnabled = true,
    double CutoutPadding = 6,
    double CutoutRadius = 10);

/// <summary>
/// Spotlight Tour and non-blocking Coachmark overlay for guiding workspace workflows.
/// In Spotlight mode, a dimmed scrim highlights the active target with a true click-through cutout.
/// In Coachmark mode, only an accent ring and floating popover card appear without blocking interaction.
/// </summary>
public sealed class DesktopTourOverlay : Grid
{
    private const double CardGap = 14;
    private const double ViewportMargin = 14;

    private readonly SpotlightBackdrop backdrop;
    private readonly Border blockerTop, blockerBottom, blockerLeft, blockerRight;
    private readonly Canvas cardLayer;
    private readonly Border card;
    private readonly TextBlock badgeText;
    private readonly StackPanel progressRow;
    private readonly TextBlock titleText;
    private readonly TextBlock descriptionText;
    private readonly Button closeButton;
    private readonly Button skipButton;
    private readonly Button primaryButton;
    private readonly TextBlock primaryButtonText;

    private IReadOnlyList<DesktopTourStep> steps = [];
    private int currentIndex = -1;
    private DesktopTourMode mode = DesktopTourMode.None;
    private string tourTitle = "新建模板引导";
    private Rect lastTargetRect;
    private Size lastBounds;
    private bool executingPrimary;

    public DesktopTourMode Mode => mode;
    public bool IsActive => mode != DesktopTourMode.None && IsVisible;
    public int CurrentStepIndex => currentIndex;
    public string? CurrentStepId => currentIndex >= 0 && currentIndex < steps.Count ? steps[currentIndex].Id : null;

    public event Action? Dismissed;
    public event Action<int, string>? StepChanged;

    public DesktopTourOverlay()
    {
        IsVisible = false;
        ClipToBounds = true;
        ZIndex = 60;
        TextElement.SetFontFamily(this, StudioTheme.UiFont);
        AutomationProperties.SetAutomationId(this, "desktop-tour-overlay");
        AutomationProperties.SetName(this, "新建模板引导");

        backdrop = new SpotlightBackdrop { IsHitTestVisible = false };
        Children.Add(backdrop);

        blockerTop = CreateBlocker();
        blockerBottom = CreateBlocker();
        blockerLeft = CreateBlocker();
        blockerRight = CreateBlocker();
        var blockers = new Canvas { Background = null };
        blockers.Children.Add(blockerTop);
        blockers.Children.Add(blockerBottom);
        blockers.Children.Add(blockerLeft);
        blockers.Children.Add(blockerRight);
        Children.Add(blockers);

        badgeText = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.Accent,
            VerticalAlignment = VerticalAlignment.Center
        };
        var badge = new Border
        {
            Background = StudioTheme.AccentSoft,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(8, 3),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Child = badgeText
        };
        AutomationProperties.SetAutomationId(badgeText, "tour-step-badge");

        var closeIcon = new PhosphorIcon("x") { Width = 14, Height = 14 };
        TextElement.SetForeground(closeIcon, StudioTheme.InkMuted);
        closeButton = new Button
        {
            Content = closeIcon,
            Width = 24,
            Height = 24,
            MinWidth = 24,
            MinHeight = 24,
            Padding = default,
            CornerRadius = new CornerRadius(6),
            Classes = { "ghost" },
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        AutomationProperties.SetAutomationId(closeButton, "tour-close");
        AutomationProperties.SetName(closeButton, "关闭引导");
        ToolTip.SetTip(closeButton, "关闭引导 (Esc)");
        closeButton.Click += (_, _) => Dismiss();

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        header.Children.Add(badge);
        Grid.SetColumn(closeButton, 1);
        header.Children.Add(closeButton);

        progressRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            IsVisible = false
        };
        AutomationProperties.SetAutomationId(progressRow, "tour-stepper");

        titleText = new TextBlock
        {
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkPrimary,
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(titleText, "tour-title");

        descriptionText = new TextBlock
        {
            FontSize = 12,
            LineHeight = 18,
            Foreground = StudioTheme.InkSecondary,
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(descriptionText, "tour-description");

        skipButton = new Button
        {
            Content = new TextBlock { Text = "跳过引导", FontSize = 12, VerticalAlignment = VerticalAlignment.Center },
            Height = 30,
            MinHeight = 30,
            Padding = new Thickness(10, 0),
            CornerRadius = StudioTheme.RadiusInteraction,
            Classes = { "ghost" },
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        AutomationProperties.SetAutomationId(skipButton, "tour-skip");
        AutomationProperties.SetName(skipButton, "跳过引导");
        skipButton.Click += (_, _) => Dismiss();

        primaryButtonText = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        };
        primaryButton = new Button
        {
            Content = primaryButtonText,
            Height = 30,
            MinHeight = 30,
            MinWidth = 84,
            Padding = new Thickness(14, 0),
            CornerRadius = StudioTheme.RadiusInteraction,
            Background = StudioTheme.Accent,
            Foreground = Brushes.White,
            BorderThickness = default,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Classes = { "primary" }
        };
        AutomationProperties.SetAutomationId(primaryButton, "tour-primary-action");
        primaryButton.Click += async (_, _) => await InvokePrimaryActionAsync();

        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 4, 0, 0) };
        footer.Children.Add(skipButton);
        Grid.SetColumn(primaryButton, 2);
        footer.Children.Add(primaryButton);

        var body = new StackPanel
        {
            Spacing = 10,
            Children = { header, progressRow, titleText, descriptionText, footer }
        };

        card = new Border
        {
            Width = 324,
            Padding = new Thickness(14, 12, 14, 12),
            Background = StudioTheme.CardSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusLg,
            BoxShadow = StudioTheme.FloatingShadow,
            Child = body
        };
        AutomationProperties.SetAutomationId(card, "tour-card");

        cardLayer = new Canvas { Background = null };
        cardLayer.Children.Add(card);
        Children.Add(cardLayer);

        LayoutUpdated += (_, _) =>
        {
            if (IsActive) UpdateGeometry(force: false);
        };
        SizeChanged += (_, _) =>
        {
            if (IsActive) UpdateGeometry(force: true);
        };
    }

    public void ShowTour(IReadOnlyList<DesktopTourStep> tourSteps, int initialStep = 0, string title = "新建模板引导")
    {
        ArgumentNullException.ThrowIfNull(tourSteps);
        if (tourSteps.Count == 0) { Dismiss(); return; }
        steps = tourSteps;
        tourTitle = title;
        AutomationProperties.SetName(this, title);
        mode = DesktopTourMode.Spotlight;
        IsVisible = true;
        SetStep(Math.Clamp(initialStep, 0, steps.Count - 1));
    }

    public void ShowCoachmark(DesktopTourStep hint)
    {
        ArgumentNullException.ThrowIfNull(hint);
        steps = [hint];
        AutomationProperties.SetName(this, "模板设计提示");
        mode = DesktopTourMode.Coachmark;
        IsVisible = true;
        SetStep(0);
    }

    public void SetStep(int index)
    {
        if (mode == DesktopTourMode.None || index < 0 || index >= steps.Count) return;
        currentIndex = index;
        ApplyCurrentStepContent();
        UpdateGeometry(force: true);
        StepChanged?.Invoke(currentIndex, steps[currentIndex].Id);
    }

    public void UpdateSteps(IReadOnlyList<DesktopTourStep> updatedSteps, int activeIndex)
    {
        if (mode == DesktopTourMode.None || updatedSteps.Count == 0) return;
        var nextIndex = Math.Clamp(activeIndex, 0, updatedSteps.Count - 1);
        var changed = currentIndex != nextIndex || steps[currentIndex].Id != updatedSteps[nextIndex].Id;
        var rebuildStepper = changed || !steps.Select(step => step.ShortLabel).SequenceEqual(updatedSteps.Select(step => step.ShortLabel));
        steps = updatedSteps;
        currentIndex = nextIndex;
        ApplyCurrentStepContent(rebuildStepper);
        UpdateGeometry(force: true);
        if (changed) StepChanged?.Invoke(currentIndex, steps[currentIndex].Id);
    }

    public void RefreshLayout()
    {
        if (IsActive) UpdateGeometry(force: true);
    }

    public void Dismiss()
    {
        if (mode == DesktopTourMode.None && !IsVisible) return;
        mode = DesktopTourMode.None;
        currentIndex = -1;
        steps = [];
        lastTargetRect = default;
        IsVisible = false;
        SetBlockersVisible(false);
        backdrop.Update(default, 0, scrim: false, targetVisible: false);
        Dismissed?.Invoke();
    }

    private void ApplyCurrentStepContent(bool rebuildStepper = true)
    {
        var step = steps[currentIndex];
        var isSpotlight = mode == DesktopTourMode.Spotlight;
        card.Width = isSpotlight ? 332 : 288;
        badgeText.Text = isSpotlight
            ? $"{tourTitle} · {currentIndex + 1}/{steps.Count}"
            : "模板设计提示";
        titleText.Text = step.Title;
        descriptionText.Text = step.Description;
        primaryButtonText.Text = step.PrimaryActionText;
        primaryButton.IsEnabled = step.PrimaryActionEnabled && !executingPrimary;
        AutomationProperties.SetName(primaryButton, step.PrimaryActionText);
        skipButton.IsVisible = isSpotlight;
        progressRow.IsVisible = isSpotlight && steps.Count > 1;
        if (progressRow.IsVisible && rebuildStepper) RebuildStepper();
    }

    private void RebuildStepper()
    {
        progressRow.Children.Clear();
        for (var i = 0; i < steps.Count; i++)
        {
            var isDone = i < currentIndex;
            var isCurrent = i == currentIndex;
            var dotColor = isDone ? StudioTheme.Success : isCurrent ? StudioTheme.Accent : StudioTheme.BorderStrong;
            var textColor = isCurrent ? StudioTheme.Accent : isDone ? StudioTheme.InkSecondary : StudioTheme.InkSubtle;

            var item = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center
            };
            var dot = new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(7),
                Background = isDone || isCurrent ? dotColor : StudioTheme.SubtleSurface,
                BorderBrush = dotColor,
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = isDone ? "✓" : (i + 1).ToString(),
                    FontSize = 9,
                    FontWeight = FontWeight.Bold,
                    Foreground = isDone || isCurrent ? Brushes.White : StudioTheme.InkMuted,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            var label = new TextBlock
            {
                Text = steps[i].ShortLabel,
                FontSize = 11,
                FontWeight = isCurrent ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = textColor,
                VerticalAlignment = VerticalAlignment.Center
            };
            item.Children.Add(dot);
            if (steps.Count <= 4 || isCurrent) item.Children.Add(label);
            progressRow.Children.Add(item);

            if (i < steps.Count - 1)
            {
                progressRow.Children.Add(new TextBlock
                {
                    Text = "›",
                    FontSize = 11,
                    Foreground = StudioTheme.InkSubtle,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
        }
    }

    private async Task InvokePrimaryActionAsync()
    {
        if (!IsActive || executingPrimary || currentIndex < 0 || currentIndex >= steps.Count) return;
        var action = steps[currentIndex].PrimaryAction;
        if (action is null)
        {
            Dismiss();
            return;
        }
        executingPrimary = true;
        primaryButton.IsEnabled = false;
        try { await action(); }
        finally
        {
            executingPrimary = false;
            if (IsActive && currentIndex >= 0 && currentIndex < steps.Count)
                primaryButton.IsEnabled = steps[currentIndex].PrimaryActionEnabled;
        }
    }

    private void UpdateGeometry(bool force)
    {
        if (!IsActive || currentIndex < 0 || currentIndex >= steps.Count) return;
        var bounds = Bounds.Size;
        if (bounds.Width <= 1 || bounds.Height <= 1) return;

        var step = steps[currentIndex];
        var target = step.ResolveTarget();
        Rect targetRect = default;
        var hasTarget = false;
        if (target is { IsEffectivelyVisible: true } && target.Bounds.Width > 0 && target.Bounds.Height > 0
            && target.TranslatePoint(default, this) is { } origin)
        {
            var pad = step.CutoutPadding;
            var left = Math.Max(0, origin.X - pad);
            var top = Math.Max(0, origin.Y - pad);
            var right = Math.Min(bounds.Width, origin.X + target.Bounds.Width + pad);
            var bottom = Math.Min(bounds.Height, origin.Y + target.Bounds.Height + pad);
            if (right > left && bottom > top)
            {
                targetRect = new Rect(left, top, right - left, bottom - top);
                hasTarget = true;
            }
        }

        if (!force && bounds == lastBounds && targetRect == lastTargetRect) return;
        lastBounds = bounds;
        lastTargetRect = targetRect;

        var drawScrim = mode == DesktopTourMode.Spotlight;
        backdrop.Update(targetRect, step.CutoutRadius, drawScrim, hasTarget);
        UpdateBlockers(bounds, targetRect, drawScrim, hasTarget);
        PositionCard(bounds, targetRect, hasTarget);
    }

    private void UpdateBlockers(Size bounds, Rect cutout, bool drawScrim, bool hasTarget)
    {
        if (!drawScrim)
        {
            SetBlockersVisible(false);
            return;
        }
        SetBlockersVisible(true);
        if (!hasTarget)
        {
            Place(blockerTop, 0, 0, bounds.Width, bounds.Height);
            Place(blockerBottom, 0, 0, 0, 0);
            Place(blockerLeft, 0, 0, 0, 0);
            Place(blockerRight, 0, 0, 0, 0);
            return;
        }
        Place(blockerTop, 0, 0, bounds.Width, Math.Max(0, cutout.Top));
        Place(blockerBottom, 0, cutout.Bottom, bounds.Width, Math.Max(0, bounds.Height - cutout.Bottom));
        Place(blockerLeft, 0, cutout.Top, Math.Max(0, cutout.Left), Math.Max(0, cutout.Height));
        Place(blockerRight, cutout.Right, cutout.Top, Math.Max(0, bounds.Width - cutout.Right), Math.Max(0, cutout.Height));
    }

    private void PositionCard(Size bounds, Rect cutout, bool hasTarget)
    {
        card.Measure(new Size(card.Width, double.PositiveInfinity));
        var cardWidth = card.Width;
        var cardHeight = Math.Max(110, card.DesiredSize.Height);

        double x;
        double y;
        if (!hasTarget)
        {
            x = (bounds.Width - cardWidth) / 2;
            y = (bounds.Height - cardHeight) / 2;
        }
        else if (cutout.Right + CardGap + cardWidth + ViewportMargin <= bounds.Width)
        {
            // Prefer right of target
            x = cutout.Right + CardGap;
            y = cutout.Top + Math.Min(24, Math.Max(0, (cutout.Height - cardHeight) / 2));
        }
        else if (cutout.Bottom + CardGap + cardHeight + ViewportMargin <= bounds.Height)
        {
            // Below target
            x = cutout.Center.X - cardWidth / 2;
            y = cutout.Bottom + CardGap;
        }
        else if (cutout.Left - CardGap - cardWidth >= ViewportMargin)
        {
            // Left of target
            x = cutout.Left - CardGap - cardWidth;
            y = cutout.Top + Math.Min(24, Math.Max(0, (cutout.Height - cardHeight) / 2));
        }
        else if (cutout.Top - CardGap - cardHeight >= ViewportMargin)
        {
            // Above target
            x = cutout.Center.X - cardWidth / 2;
            y = cutout.Top - CardGap - cardHeight;
        }
        else
        {
            x = (bounds.Width - cardWidth) / 2;
            y = bounds.Height - cardHeight - ViewportMargin;
        }

        x = Math.Clamp(x, ViewportMargin, Math.Max(ViewportMargin, bounds.Width - cardWidth - ViewportMargin));
        y = Math.Clamp(y, ViewportMargin, Math.Max(ViewportMargin, bounds.Height - cardHeight - ViewportMargin));
        Canvas.SetLeft(card, Math.Round(x));
        Canvas.SetTop(card, Math.Round(y));
    }

    private void SetBlockersVisible(bool visible)
    {
        blockerTop.IsVisible = blockerBottom.IsVisible = blockerLeft.IsVisible = blockerRight.IsVisible = visible;
    }

    private static void Place(Control control, double left, double top, double width, double height)
    {
        Canvas.SetLeft(control, left);
        Canvas.SetTop(control, top);
        control.Width = width;
        control.Height = height;
    }

    private static Border CreateBlocker()
    {
        var border = new Border { Background = Brushes.Transparent, IsVisible = false };
        border.PointerPressed += (_, e) => e.Handled = true;
        return border;
    }

    private sealed class SpotlightBackdrop : Control
    {
        private static readonly IBrush ScrimBrush = new SolidColorBrush(Color.Parse("#660F172A"));
        private static readonly Pen OuterHaloPen = new(new SolidColorBrush(Color.Parse("#402463D4")), 6);
        private static readonly Pen AccentRingPen = new(StudioTheme.Accent, 2);

        private Rect cutout;
        private double radius;
        private bool drawScrim;
        private bool hasTarget;

        public void Update(Rect targetCutout, double cornerRadius, bool scrim, bool targetVisible)
        {
            cutout = targetCutout;
            radius = cornerRadius;
            drawScrim = scrim;
            hasTarget = targetVisible;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            var full = new Rect(Bounds.Size);
            if (full.Width <= 0 || full.Height <= 0) return;

            var hasCutout = hasTarget && cutout.Width > 0 && cutout.Height > 0;
            var clampedRadius = hasCutout
                ? Math.Clamp(radius, 0, Math.Min(cutout.Width, cutout.Height) / 2)
                : 0;

            if (drawScrim)
            {
                if (hasCutout)
                {
                    var scrim = new GeometryGroup { FillRule = FillRule.EvenOdd };
                    scrim.Children.Add(new RectangleGeometry(full));
                    scrim.Children.Add(new RectangleGeometry(cutout, clampedRadius, clampedRadius));
                    context.DrawGeometry(ScrimBrush, null, scrim);
                }
                else
                {
                    context.FillRectangle(ScrimBrush, full);
                }
            }

            if (hasCutout)
            {
                var ring = new RoundedRect(cutout, clampedRadius);
                context.DrawRectangle(null, OuterHaloPen, ring);
                context.DrawRectangle(null, AccentRingPen, ring);
            }
        }
    }
}
