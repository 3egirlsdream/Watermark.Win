using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public enum SmoothProgressPhase
{
    Hidden,
    Active,
    Completing,
    FadingOut
}

/// <summary>
/// Frame-rate-independent progress smoother using exponential decay (1 - exp(-k * dt))
/// so progress motion has identical visual speed at 60Hz, 120Hz, 144Hz, and 240Hz.
/// </summary>
public sealed class SmoothProgressAnimator
{
    public const double MaxFrameDeltaSeconds = 0.05;
    private const double EntranceDurationSeconds = 0.14;
    private const double ExitDurationSeconds = 0.18;
    private const double CompletionHoldSeconds = 0.18;
    private const double EntranceOffsetDip = 10.0;
    private const double ExitOffsetDip = 6.0;
    private const double ActiveChaseRate = 11.0;
    private const double ActiveMinVelocity = 0.09;
    private const double CreepRate = 1.35;
    private const double CompleteChaseRate = 16.0;
    private const double CompleteMinVelocity = 1.4;
    private const double ShimmerCyclesPerSecond = 0.85;
    private const double MaxSoftCeiling = 0.94;

    private object? trackedSource;
    private long trackedSessionGeneration = long.MinValue;
    private long activeOperationId;
    private long lastFinishedOperationId;
    private double softCeiling;
    private double entranceProgress;
    private double exitProgress;
    private double holdElapsed;

    public SmoothProgressPhase Phase { get; private set; } = SmoothProgressPhase.Hidden;
    public double TargetProgress { get; private set; }
    public double DisplayedProgress { get; private set; }
    public double Opacity { get; private set; }
    public double TranslateY { get; private set; }
    public double ShimmerPhase { get; private set; }
    public bool IsVisible => Phase != SmoothProgressPhase.Hidden;
    public bool NeedsAnimationFrame => Phase != SmoothProgressPhase.Hidden;

    public void Update(WMMediaImportState state, long sessionGeneration, object? source = null)
    {
        if (sessionGeneration != trackedSessionGeneration || !ReferenceEquals(source, trackedSource))
        {
            ResetImmediate();
            trackedSource = source;
            trackedSessionGeneration = sessionGeneration;
            lastFinishedOperationId = 0;
            if (!state.IsBusy)
            {
                lastFinishedOperationId = state.OperationId;
                return;
            }
        }

        if (state.IsBusy)
        {
            var normalized = Clamp01(state.Progress / 100d);
            var isNewOperation = state.OperationId != activeOperationId
                || Phase is SmoothProgressPhase.Hidden or SmoothProgressPhase.FadingOut;
            if (isNewOperation)
            {
                activeOperationId = state.OperationId;
                Phase = SmoothProgressPhase.Active;
                DisplayedProgress = 0;
                TargetProgress = normalized;
                softCeiling = ComputeSoftCeiling(normalized, state.TotalCount);
                entranceProgress = 0;
                exitProgress = 0;
                holdElapsed = 0;
                Opacity = 0;
                TranslateY = EntranceOffsetDip;
                ShimmerPhase = 0;
            }
            else
            {
                Phase = SmoothProgressPhase.Active;
                TargetProgress = Math.Max(TargetProgress, normalized);
                softCeiling = Math.Max(softCeiling, ComputeSoftCeiling(TargetProgress, state.TotalCount));
            }
            return;
        }

        if (state.Stage == WMOperationStage.Completed
            && state.OperationId != 0
            && state.OperationId != lastFinishedOperationId)
        {
            if (state.OperationId == activeOperationId && Phase is SmoothProgressPhase.Active or SmoothProgressPhase.Completing)
            {
                TargetProgress = 1.0;
                Phase = SmoothProgressPhase.Completing;
            }
            else if (state.OperationId != activeOperationId)
            {
                // Very fast import completed before the first frame rendered: show a crisp sweep to 100%.
                activeOperationId = state.OperationId;
                Phase = SmoothProgressPhase.Completing;
                DisplayedProgress = 0.12;
                TargetProgress = 1.0;
                softCeiling = 1.0;
                entranceProgress = 0.35;
                exitProgress = 0;
                holdElapsed = 0;
                var eased = EaseOutCubic(entranceProgress);
                Opacity = eased;
                TranslateY = (1.0 - eased) * EntranceOffsetDip;
            }
            return;
        }

        if (Phase == SmoothProgressPhase.Active || state.OperationId == 0)
            ResetImmediate();
    }

    public bool Step(double deltaSeconds)
    {
        if (Phase == SmoothProgressPhase.Hidden) return false;
        var dt = double.IsFinite(deltaSeconds) ? Math.Clamp(deltaSeconds, 0, MaxFrameDeltaSeconds) : 0;
        if (dt <= 0) return true;

        ShimmerPhase = (ShimmerPhase + dt * ShimmerCyclesPerSecond) % 1.0;

        switch (Phase)
        {
            case SmoothProgressPhase.Active:
            {
                AdvanceEntrance(dt);
                if (DisplayedProgress < TargetProgress)
                {
                    var gap = TargetProgress - DisplayedProgress;
                    var alpha = 1.0 - Math.Exp(-ActiveChaseRate * dt);
                    var step = Math.Max(gap * alpha, Math.Min(gap, ActiveMinVelocity * dt));
                    DisplayedProgress = Math.Min(TargetProgress, DisplayedProgress + step);
                }
                else if (DisplayedProgress < softCeiling)
                {
                    var creepGap = softCeiling - DisplayedProgress;
                    var creepAlpha = 1.0 - Math.Exp(-CreepRate * dt);
                    DisplayedProgress = Math.Min(softCeiling, DisplayedProgress + creepGap * creepAlpha);
                }
                break;
            }

            case SmoothProgressPhase.Completing:
            {
                AdvanceEntrance(dt);
                if (DisplayedProgress < 1.0)
                {
                    var gap = 1.0 - DisplayedProgress;
                    var alpha = 1.0 - Math.Exp(-CompleteChaseRate * dt);
                    var step = Math.Max(gap * alpha, Math.Min(gap, CompleteMinVelocity * dt));
                    DisplayedProgress = Math.Min(1.0, DisplayedProgress + step);
                    if (DisplayedProgress >= 0.9995) DisplayedProgress = 1.0;
                }
                else
                {
                    holdElapsed += dt;
                    if (holdElapsed >= CompletionHoldSeconds)
                    {
                        Phase = SmoothProgressPhase.FadingOut;
                        exitProgress = 0;
                        lastFinishedOperationId = activeOperationId;
                    }
                }
                break;
            }

            case SmoothProgressPhase.FadingOut:
            {
                exitProgress = Math.Min(1.0, exitProgress + dt / ExitDurationSeconds);
                var eased = exitProgress * exitProgress;
                Opacity = Math.Max(0.0, 1.0 - eased);
                TranslateY = eased * ExitOffsetDip;
                if (exitProgress >= 1.0) ResetImmediate();
                break;
            }
        }

        return Phase != SmoothProgressPhase.Hidden;
    }

    public void ResetImmediate()
    {
        Phase = SmoothProgressPhase.Hidden;
        TargetProgress = 0;
        DisplayedProgress = 0;
        softCeiling = 0;
        entranceProgress = 0;
        exitProgress = 0;
        holdElapsed = 0;
        Opacity = 0;
        TranslateY = 0;
        ShimmerPhase = 0;
        activeOperationId = 0;
    }

    private void AdvanceEntrance(double dt)
    {
        if (entranceProgress >= 1.0)
        {
            Opacity = 1.0;
            TranslateY = 0;
            return;
        }
        entranceProgress = Math.Min(1.0, entranceProgress + dt / EntranceDurationSeconds);
        var eased = EaseOutCubic(entranceProgress);
        Opacity = eased;
        TranslateY = (1.0 - eased) * EntranceOffsetDip;
    }

    private static double ComputeSoftCeiling(double target, int totalCount)
    {
        var slice = 1.0 / Math.Max(1, totalCount);
        var lookahead = Math.Max(0.06, Math.Min(0.18, slice * 0.65));
        return Math.Min(MaxSoftCeiling, target + lookahead);
    }

    private static double EaseOutCubic(double t) => 1.0 - Math.Pow(1.0 - Math.Clamp(t, 0, 1), 3);
    private static double Clamp01(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
}

/// <summary>
/// Custom Skia-rendered rounded pill progress bar that invalidates render only
/// (zero measure/arrange layout passes per frame) with a subtle VSync shimmer sheen.
/// </summary>
public sealed class SmoothProgressBar : Control
{
    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<SmoothProgressBar, double>(nameof(Progress));

    public static readonly StyledProperty<double> ShimmerPhaseProperty =
        AvaloniaProperty.Register<SmoothProgressBar, double>(nameof(ShimmerPhase));

    public static readonly StyledProperty<bool> ShowShimmerProperty =
        AvaloniaProperty.Register<SmoothProgressBar, bool>(nameof(ShowShimmer), defaultValue: true);

    private static readonly IBrush TrackBrush = StudioTheme.Brush("#E2EAF6");
    private static readonly IBrush FillBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(StudioTheme.AccentColor, 0),
            new GradientStop(Color.Parse("#3B82F6"), 1)
        ]
    };
    private static readonly IBrush CompletedFillBrush = StudioTheme.Success;
    private static readonly IBrush ShimmerBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.Parse("#00FFFFFF"), 0),
            new GradientStop(Color.Parse("#5CFFFFFF"), 0.5),
            new GradientStop(Color.Parse("#00FFFFFF"), 1)
        ]
    };

    static SmoothProgressBar() =>
        AffectsRender<SmoothProgressBar>(ProgressProperty, ShimmerPhaseProperty, ShowShimmerProperty);

    public SmoothProgressBar()
    {
        Height = 6;
        UseLayoutRounding = false;
        IsHitTestVisible = false;
    }

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public double ShimmerPhase
    {
        get => GetValue(ShimmerPhaseProperty);
        set => SetValue(ShimmerPhaseProperty, value);
    }

    public bool ShowShimmer
    {
        get => GetValue(ShowShimmerProperty);
        set => SetValue(ShowShimmerProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 0) return;

        var radius = height * 0.5;
        var trackRect = new Rect(0, 0, width, height);
        var roundedTrack = new RoundedRect(trackRect, radius);

        context.DrawRectangle(TrackBrush, null, trackRect, radius, radius);

        var clamped = double.IsFinite(Progress) ? Math.Clamp(Progress, 0, 1) : 0;
        var fillWidth = width * clamped;
        if (fillWidth <= 0.25) return;

        using var trackClip = context.PushClip(roundedTrack);
        var fillRect = new Rect(0, 0, Math.Max(height * 0.65, fillWidth), height);
        var isCompleted = clamped >= 0.9995 && !ShowShimmer;
        context.DrawRectangle(isCompleted ? CompletedFillBrush : FillBrush, null, fillRect, radius, radius);

        if (ShowShimmer && fillWidth > 18)
        {
            using var fillClip = context.PushClip(new RoundedRect(fillRect, radius));
            var sheenWidth = Math.Clamp(width * 0.28, 36, 96);
            var travel = fillWidth + sheenWidth * 2;
            var offsetX = -sheenWidth + ShimmerPhase * travel;
            var sheenRect = new Rect(0, 0, sheenWidth, height);
            using (context.PushTransform(Matrix.CreateTranslation(offsetX, 0)))
                context.DrawRectangle(ShimmerBrush, null, sheenRect);
        }
    }
}

/// <summary>
/// Non-intrusive floating import progress card driven by TopLevel.RequestAnimationFrame
/// so progress transitions glide smoothly at native display refresh rate.
/// </summary>
public sealed class DesktopImportProgressOverlay : UserControl, IDisposable
{
    private readonly SmoothProgressAnimator animator = new();
    private readonly SmoothProgressBar progressBar = new();
    private readonly Border card;
    private readonly Border badge;
    private readonly PhosphorIcon importIcon;
    private readonly PhosphorIcon completeIcon;
    private readonly TextBlock titleText;
    private readonly TextBlock percentText;
    private readonly TextBlock detailText;
    private readonly TextBlock countText;
    private readonly TranslateTransform cardTransform = new();
    private readonly List<Visual> visibilityAncestors = [];

    private long frameGeneration;
    private bool framePending;
    private TimeSpan? previousFrameTime;
    private long previousTimestamp;
    private int lastDisplayedPercent = -1;
    private bool showingCompleteBadge;
    private bool disposed;

    public SmoothProgressAnimator Animator => animator;
    public SmoothProgressBar ProgressBar => progressBar;

    public DesktopImportProgressOverlay()
    {
        IsVisible = false;
        IsHitTestVisible = false;
        UseLayoutRounding = false;
        ClipToBounds = false;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(20, 0, 20, 24);
        FontFamily = StudioTheme.UiFont;

        importIcon = new PhosphorIcon("images")
        {
            Width = 15,
            Height = 15,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        TextElement.SetForeground(importIcon, StudioTheme.Accent);

        completeIcon = new PhosphorIcon("check")
        {
            Width = 15,
            Height = 15,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        TextElement.SetForeground(completeIcon, StudioTheme.Success);

        badge = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            Background = StudioTheme.AccentSoft,
            VerticalAlignment = VerticalAlignment.Center,
            Child = importIcon
        };

        titleText = new NativeCssTextBlock
        {
            Text = "正在导入图片",
            FontSize = 12.5,
            LineHeight = 18,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        percentText = new NativeCssTextBlock
        {
            Text = "0%",
            FontSize = 12,
            LineHeight = 18,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.Accent,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 36
        };
        var headerRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8
        };
        headerRow.Children.Add(titleText);
        Grid.SetColumn(percentText, 1);
        headerRow.Children.Add(percentText);

        detailText = new NativeCssTextBlock
        {
            Text = "正在准备导入…",
            FontSize = 11,
            LineHeight = 15,
            Foreground = StudioTheme.InkMuted,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        countText = new NativeCssTextBlock
        {
            Text = string.Empty,
            FontSize = 11,
            LineHeight = 15,
            Foreground = StudioTheme.InkSecondary,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        var footerRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8
        };
        footerRow.Children.Add(detailText);
        Grid.SetColumn(countText, 1);
        footerRow.Children.Add(countText);

        var body = new StackPanel
        {
            Spacing = 6,
            Children = { headerRow, progressBar, footerRow }
        };

        var layout = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 11
        };
        layout.Children.Add(badge);
        Grid.SetColumn(body, 1);
        layout.Children.Add(body);

        card = new Border
        {
            Width = 340,
            MaxWidth = 380,
            Padding = new Thickness(14, 11),
            Background = StudioTheme.Brush("#FAFFFFFF"),
            BorderBrush = StudioTheme.Brush("#DCE3EE"),
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusXl,
            BoxShadow = StudioTheme.FloatingShadow,
            RenderTransform = cardTransform,
            Child = layout
        };

        Content = card;

        AutomationProperties.SetAutomationId(this, "desktop-import-progress");
        AutomationProperties.SetName(this, "图片导入进度");
        AutomationProperties.SetAutomationId(progressBar, "desktop-import-progress-bar");
        AutomationProperties.SetAutomationId(percentText, "desktop-import-progress-percent");
        AutomationProperties.SetAutomationId(detailText, "desktop-import-progress-message");

        AttachedToVisualTree += (_, _) =>
        {
            if (disposed) return;
            foreach (var ancestor in this.GetVisualAncestors())
            {
                visibilityAncestors.Add(ancestor);
                ancestor.PropertyChanged += AncestorVisibilityChanged;
            }
            EnsureAnimationLoop();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            StopAnimationLoop();
            UnhookVisibility();
        };
    }

    public void Present(WMMediaImportState state, long sessionGeneration, object? source = null)
    {
        if (disposed) return;

        animator.Update(state, sessionGeneration, source);

        if (animator.IsVisible)
        {
            if (state.IsBusy)
            {
                titleText.Text = state.TotalCount > 1 ? $"正在导入 {state.TotalCount} 张图片" : "正在导入图片";
                detailText.Text = string.IsNullOrWhiteSpace(state.Message) ? "正在准备导入…" : state.Message;
                countText.Text = state.TotalCount > 0 ? $"{Math.Min(state.CompletedCount, state.TotalCount)} / {state.TotalCount} 张" : string.Empty;
            }
            else if (state.Stage == WMOperationStage.Completed)
            {
                titleText.Text = state.TotalCount > 1 ? $"已导入 {state.CompletedCount} 张图片" : "图片导入完成";
                detailText.Text = string.IsNullOrWhiteSpace(state.Message) ? "已完成工作台载入" : state.Message;
                countText.Text = state.TotalCount > 0 ? $"{state.CompletedCount} / {state.TotalCount} 张" : string.Empty;
            }
        }

        ApplyVisualState();
        EnsureAnimationLoop();
    }

    private void ApplyVisualState()
    {
        var visible = animator.IsVisible;
        if (IsVisible != visible) IsVisible = visible;
        if (!visible)
        {
            lastDisplayedPercent = -1;
            StopAnimationLoop();
            return;
        }

        card.Opacity = animator.Opacity;
        cardTransform.Y = animator.TranslateY;

        var displayed = animator.DisplayedProgress;
        progressBar.Progress = displayed;
        progressBar.ShimmerPhase = animator.ShimmerPhase;
        progressBar.ShowShimmer = animator.Phase == SmoothProgressPhase.Active
            || (animator.Phase == SmoothProgressPhase.Completing && displayed < 0.9995);

        var completeVisual = animator.Phase is SmoothProgressPhase.Completing or SmoothProgressPhase.FadingOut && displayed >= 0.9995;
        if (showingCompleteBadge != completeVisual)
        {
            showingCompleteBadge = completeVisual;
            badge.Background = completeVisual ? StudioTheme.SuccessSoft : StudioTheme.AccentSoft;
            badge.Child = completeVisual ? completeIcon : importIcon;
            percentText.Foreground = completeVisual ? StudioTheme.Success : StudioTheme.Accent;
        }

        var roundedPercent = (int)Math.Round(Math.Clamp(displayed, 0, 1) * 100);
        if (animator.Phase == SmoothProgressPhase.Active && roundedPercent >= 100)
            roundedPercent = 99;
        if (roundedPercent != lastDisplayedPercent)
        {
            lastDisplayedPercent = roundedPercent;
            percentText.Text = $"{roundedPercent}%";
        }
    }

    private void EnsureAnimationLoop()
    {
        if (disposed || !animator.NeedsAnimationFrame)
        {
            StopAnimationLoop();
            return;
        }
        if (!IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } top)
        {
            StopAnimationLoop();
            return;
        }
        if (framePending) return;

        var generation = frameGeneration;
        framePending = true;
        top.RequestAnimationFrame(frameTime =>
        {
            if (generation != frameGeneration) return;
            framePending = false;
            if (disposed || !animator.NeedsAnimationFrame || !IsEffectivelyVisible)
            {
                StopAnimationLoop();
                return;
            }

            double dt;
            var nowTicks = Stopwatch.GetTimestamp();
            if (previousFrameTime is { } prev && frameTime > prev)
            {
                dt = (frameTime - prev).TotalSeconds;
            }
            else if (previousTimestamp != 0)
            {
                dt = Stopwatch.GetElapsedTime(previousTimestamp, nowTicks).TotalSeconds;
            }
            else
            {
                dt = 1.0 / 60.0;
            }
            previousFrameTime = frameTime;
            previousTimestamp = nowTicks;

            animator.Step(dt);
            ApplyVisualState();
            EnsureAnimationLoop();
        });
    }

    private void StopAnimationLoop()
    {
        frameGeneration++;
        framePending = false;
        previousFrameTime = null;
        previousTimestamp = 0;
    }

    private void AncestorVisibilityChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == IsVisibleProperty) EnsureAnimationLoop();
    }

    private void UnhookVisibility()
    {
        foreach (var ancestor in visibilityAncestors)
            ancestor.PropertyChanged -= AncestorVisibilityChanged;
        visibilityAncestors.Clear();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        animator.ResetImmediate();
        StopAnimationLoop();
        UnhookVisibility();
        IsVisible = false;
    }
}
