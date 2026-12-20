using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.MobileUI.Gallery;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI.Studios;

public abstract partial class MobileStudioPage
{
    private readonly TranslateTransform sheetTranslate = new();
    private CancellationTokenSource? sheetMotion;
    private bool panelExpanded, sheetAnimating;
    private double sheetDragHeightOverride = double.NaN;
    private int sheetSnapGen;

    public bool IsPanelExpanded => panelExpanded;
    public bool IsPanelCollapsed => collapsed;

    protected void SetPanelExpanded(bool expanded)
    {
        if (disposing) return;
        CancelSheetMotion();
        sheetDragHeightOverride = double.NaN;
        sheetTranslate.Transitions = null;
        sheetTranslate.Y = 0;
        panelExpanded = expanded;
        if (expanded) collapsed = false;
        ArrangePanel();
    }

    public void ClosePanel()
    {
        if (disposing) return;
        CancelSheetMotion();
        sheetDragHeightOverride = double.NaN;
        sheetTranslate.Transitions = null;
        sheetTranslate.Y = 0;
        CloseInputs();
        CancelAsset();
        CloseText();
        collapsed = true;
        panelExpanded = false;
        nudging = false;
        Panel = WMPosterMobilePanel.None;
        ActiveToolId = null;
        RefreshPanel();
    }

    private void CancelSheetMotion()
    {
        sheetSnapGen++;
        sheetMotion?.Cancel();
        sheetMotion?.Dispose();
        sheetMotion = null;
        sheetAnimating = false;
    }

    private double CompactBodyHeight(double viewportHeight) =>
        PreferredCompactPanelHeight(viewportHeight, appliedFilmstrip?.Height ?? 0);

    private double ExpandedBodyHeight(double viewportHeight)
    {
        var h = viewportHeight > 0 ? viewportHeight : 780;
        var film = appliedFilmstrip?.Height ?? 0;
        var maxAllowed = Math.Max(300, h - safeArea.Top - film - 170);
        return Math.Clamp(h * 0.63, Math.Min(360, maxAllowed), maxAllowed);
    }

    private void CollapsePanelSmoothly()
    {
        if (disposing || wide || collapsed || sheetAnimating) return;
        CloseInputs();
        var travel = Math.Max(140, panelBody.Bounds.Height + 16);
        if (!MobileMotion.ShouldAnimatePages || TopLevel.GetTopLevel(inspectorPanel) is not { } top)
        {
            ClosePanel();
            return;
        }
        CancelSheetMotion();
        sheetAnimating = true;
        var startY = Math.Max(0, sheetTranslate.Y);
        var gen = sheetSnapGen;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        const double durationMs = 190.0;
        void Step(TimeSpan _)
        {
            if (gen != sheetSnapGen || disposing || !inspectorPanel.IsAttachedToVisualTree()) return;
            var t = Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds / durationMs, 0.0, 1.0);
            var eased = 1.0 - Math.Pow(1.0 - t, 3);
            sheetTranslate.Y = startY + (travel - startY) * eased;
            if (t < 1.0)
            {
                top.RequestAnimationFrame(Step);
                return;
            }
            sheetAnimating = false;
            CancelAsset();
            CloseText();
            collapsed = true;
            panelExpanded = false;
            nudging = false;
            sheetDragHeightOverride = double.NaN;
            RefreshPanel();
            // Reset transform after panelBody is hidden so there is zero snap-back flash.
            sheetTranslate.Y = 0;
        }
        top.RequestAnimationFrame(Step);
    }

    private void SnapSheetTranslateBack()
    {
        var startY = sheetTranslate.Y;
        if (Math.Abs(startY) < 0.5 || !MobileMotion.ShouldAnimatePages || TopLevel.GetTopLevel(inspectorPanel) is not { } top)
        {
            sheetTranslate.Y = 0;
            return;
        }
        var gen = ++sheetSnapGen;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        void Step(TimeSpan _)
        {
            if (gen != sheetSnapGen || sheetAnimating || disposing || !inspectorPanel.IsAttachedToVisualTree()) return;
            var t = Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds / 150.0, 0.0, 1.0);
            sheetTranslate.Y = startY * Math.Pow(1.0 - t, 3);
            if (t < 1.0) top.RequestAnimationFrame(Step);
            else sheetTranslate.Y = 0;
        }
        top.RequestAnimationFrame(Step);
    }

    private void AnimateSheetHeightTo(bool expanded, double fromHeight)
    {
        var target = expanded ? ExpandedBodyHeight(Bounds.Height) : CompactBodyHeight(Bounds.Height);
        if (double.IsNaN(target) || Math.Abs(fromHeight - target) < 2 || !MobileMotion.ShouldAnimatePages || TopLevel.GetTopLevel(inspectorPanel) is not { } top)
        {
            sheetDragHeightOverride = double.NaN;
            panelExpanded = expanded;
            collapsed = false;
            ArrangePanel();
            return;
        }
        CancelSheetMotion();
        sheetAnimating = true;
        var gen = sheetSnapGen;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        const double durationMs = 175.0;
        void Step(TimeSpan _)
        {
            if (gen != sheetSnapGen || disposing || !inspectorPanel.IsAttachedToVisualTree()) return;
            var t = Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds / durationMs, 0.0, 1.0);
            var eased = 1.0 - Math.Pow(1.0 - t, 3);
            sheetDragHeightOverride = fromHeight + (target - fromHeight) * eased;
            ArrangePanel();
            if (t < 1.0)
            {
                top.RequestAnimationFrame(Step);
                return;
            }
            sheetAnimating = false;
            sheetDragHeightOverride = double.NaN;
            panelExpanded = expanded;
            collapsed = false;
            ArrangePanel();
        }
        top.RequestAnimationFrame(Step);
    }

    private void WireStageBlankDismiss()
    {
        Point down = default;
        IPointer? pointer = null;
        Stage.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (pointer is not null || wide || collapsed || assetCropActive || !Ready) return;
            if (e.Source is Visual v && (fit.IsVisualAncestorOf(v) || stageAppearance.IsVisualAncestorOf(v) || canvasActions.IsVisualAncestorOf(v)))
                return;
            pointer = e.Pointer;
            down = e.GetPosition(Stage);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        Stage.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (pointer != e.Pointer) return;
            var dist = ((Vector)(e.GetPosition(Stage) - down)).Length;
            pointer = null;
            if (dist >= 10 || wide || collapsed || assetCropActive) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (!disposing && !wide && !collapsed && !assetCropActive && Selected is null && !Canvas.IsInteracting)
                    CollapsePanelSmoothly();
            });
        }, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void WireSheetGrabberDrag(Border grabber)
    {
        IPointer? pointer = null;
        Point start = default;
        double startHeight = 0;
        var dragging = false;
        var mode = 0; // 0 = undecided, 1 = translate down (collapse), 2 = resize height (expand/shrink)
        var scrollScopeActive = false;

        inspectorPanel.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (pointer is not null || wide || sheetAnimating || !Ready || !e.GetCurrentPoint(workspace).Properties.IsLeftButtonPressed) return;
            var onGrabber = ReferenceEquals(e.Source, grabber)
                || (e.Source is Visual v && (grabber.IsVisualAncestorOf(v) || e.GetPosition(inspectorPanel).Y <= 26));
            if (!onGrabber) return;
            CancelSheetMotion();
            pointer = e.Pointer;
            start = e.GetPosition(workspace);
            startHeight = collapsed ? 0 : (panelBody.Bounds.Height > 0 ? panelBody.Bounds.Height : (panelExpanded ? ExpandedBodyHeight(Bounds.Height) : CompactBodyHeight(Bounds.Height)));
            mode = 0;
        }, RoutingStrategies.Tunnel);

        inspectorPanel.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (pointer != e.Pointer) return;
            var current = e.GetPosition(workspace);
            var delta = current - start;
            if (!dragging)
            {
                if (Math.Abs(delta.X) > 12 && Math.Abs(delta.X) > Math.Abs(delta.Y)) { pointer = null; return; }
                if (Math.Abs(delta.Y) < 4) return;
                e.Pointer.Capture(inspectorPanel);
                dragging = true;
                SetScrollScope(true);
                if (delta.Y > 0 && !collapsed && !panelExpanded) mode = 1;
                else mode = 2;
            }
            e.PreventGestureRecognition();
            e.Handled = true;

            var compactH = CompactBodyHeight(Bounds.Height);
            var expandedH = ExpandedBodyHeight(Bounds.Height);
            if (mode == 1)
            {
                sheetTranslate.Transitions = null;
                sheetTranslate.Y = Math.Clamp(delta.Y, 0, Math.Max(160, compactH + 24));
            }
            else
            {
                var nextH = Math.Clamp(startHeight - delta.Y, 0, expandedH + 28);
                sheetDragHeightOverride = nextH;
                if (collapsed && nextH > 8)
                {
                    collapsed = false;
                    RefreshPanel();
                }
                else
                {
                    ArrangePanel();
                }
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        inspectorPanel.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (pointer != e.Pointer) return;
            var wasDragging = dragging;
            var deltaY = e.GetPosition(workspace).Y - start.Y;
            var captured = pointer;
            var activeMode = mode;
            pointer = null;
            dragging = false;
            mode = 0;
            SetScrollScope(false);
            if (captured?.Captured == inspectorPanel) captured.Capture(null);

            if (!wasDragging)
            {
                if (collapsed && Math.Abs(deltaY) < 8)
                {
                    collapsed = false;
                    panelExpanded = false;
                    RefreshPanel();
                }
                return;
            }

            e.PreventGestureRecognition();
            e.Handled = true;

            var currentH = double.IsNaN(sheetDragHeightOverride) ? startHeight : sheetDragHeightOverride;
            var compactH = CompactBodyHeight(Bounds.Height);
            var expandedH = ExpandedBodyHeight(Bounds.Height);

            if (activeMode == 1)
            {
                if (deltaY > 52) CollapsePanelSmoothly();
                else SnapSheetTranslateBack();
            }
            else if (panelExpanded)
            {
                if (deltaY > Math.Max(180, expandedH * 0.55))
                {
                    sheetDragHeightOverride = double.NaN;
                    CollapsePanelSmoothly();
                }
                else if (deltaY > 48 || currentH < (compactH + expandedH) * 0.55)
                {
                    AnimateSheetHeightTo(expanded: false, currentH);
                }
                else
                {
                    AnimateSheetHeightTo(expanded: true, currentH);
                }
            }
            else if (collapsed || startHeight <= 4)
            {
                if (deltaY < -28)
                {
                    collapsed = false;
                    AnimateSheetHeightTo(expanded: deltaY < -(expandedH - compactH) * 0.65, Math.Max(0, currentH));
                }
                else
                {
                    sheetDragHeightOverride = double.NaN;
                    collapsed = true;
                    RefreshPanel();
                }
            }
            else
            {
                if (deltaY < -44 || currentH > (compactH + expandedH) * 0.45)
                {
                    AnimateSheetHeightTo(expanded: true, currentH);
                }
                else if (deltaY > 52 || currentH < compactH * 0.6)
                {
                    sheetDragHeightOverride = double.NaN;
                    CollapsePanelSmoothly();
                }
                else
                {
                    AnimateSheetHeightTo(expanded: false, currentH);
                }
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        inspectorPanel.PointerCaptureLost += (_, e) =>
        {
            if (!dragging || pointer != e.Pointer) return;
            pointer = null;
            dragging = false;
            mode = 0;
            SetScrollScope(false);
            sheetDragHeightOverride = double.NaN;
            SnapSheetTranslateBack();
            ArrangePanel();
        };

        void SetScrollScope(bool active)
        {
            if (scrollScopeActive == active) return;
            scrollScopeActive = active;
            if (active) FrostedGlassBackdrop.BeginScrollActivity();
            else FrostedGlassBackdrop.EndScrollActivity();
        }
    }
}
