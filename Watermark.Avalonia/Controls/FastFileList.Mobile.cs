using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

internal sealed partial class FastFileList
{
    private const int MobileMinPortraitColumns = 2;
    private const int MobileMaxPortraitColumns = 6;
    private const int MobileMinWideColumns = 3;
    private const int MobileMaxWideColumns = 8;

    private readonly Dictionary<string, MobileSlot> mobileSlots = new(StringComparer.Ordinal);
    private readonly Dictionary<IPointer, Point> mobilePointers = [];
    private TopLevel? mobileTopLevel;
    private ScrollViewer? mobileScrollHost;
    private readonly ScaleTransform pinchScaleTransform = new(1, 1);
    private readonly DispatcherTimer mobileHoldTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private IPointer? mobilePrimaryPointer;
    private Point mobilePressOrigin;
    private Point mobileLastSweepPoint;
    private string? mobilePressMediaId;
    private bool mobileHoldTriggered;
    private bool mobileMoved;
    private bool mobileSweepActive;
    private List<string>? mobileSweptIds;

    private bool pinchActive;
    private bool pinchUsed;
    private bool transferringPinchCapture;
    private double pinchStartDistance;
    private Point pinchFocal;
    private double pinchScale = 1.0;
    private int pinchSnapGeneration;
    private bool mobileRepaintQueued;
    private int? morphAnchorIndex;
    private Point morphFocalOrigin;
    private bool deferColdThumbnails;

    internal void SetDeferColdThumbnails(bool defer)
    {
        if (deferColdThumbnails == defer) return;
        deferColdThumbnails = defer;
        if (!defer && mobileMode && items.Count > 0)
        {
            refreshThumbnails = true;
            SyncMobileSlots(refresh: true);
        }
    }

    internal event Action<int>? MobileColumnsChanged;
    internal event Action? MobileHapticRequested;

    internal int MobileSlotCount => mobileSlots.Count;
    internal double CurrentPinchScale => pinchScale;

    private void ConfigureMobileInput()
    {
        mobileHoldTimer.Tick += (_, _) =>
        {
            mobileHoldTimer.Stop();
            if (!mobileMode || pinchActive || mobilePrimaryPointer is null || mobilePressMediaId is null) return;
            if (!indices.ContainsKey(mobilePressMediaId)) return;
            mobileHoldTriggered = true;
            mobileSweepActive = !isListView;
            mobileLastSweepPoint = mobilePressOrigin;
            if (mobileSweepActive)
            {
                mobilePrimaryPointer.Capture(this);
                mobileSweptIds = [];
            }
            LongPressed?.Invoke(mobilePressMediaId);
        };

        AddHandler(PointerPressedEvent, OnMobilePointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnMobilePointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnMobilePointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerCaptureLostEvent, OnMobilePointerCaptureLost, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerWheelChangedEvent, OnMobilePointerWheelChanged, RoutingStrategies.Tunnel);
    }

    private void AttachMobileInputLifecycle()
    {
        DetachMobileInputLifecycle();
        mobileTopLevel = TopLevel.GetTopLevel(this);
        mobileTopLevel?.AddHandler(PointerReleasedEvent, OnMobileTopLevelPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        mobileScrollHost = this.FindAncestorOfType<ScrollViewer>();
        mobileScrollHost?.AddHandler(PointerCaptureLostEvent, OnMobileScrollHostCaptureLost, RoutingStrategies.Direct, handledEventsToo: true);
        mobileScrollHost?.AddHandler(ScrollGestureEndedEvent, OnMobileScrollGestureEnded, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void DetachMobileInputLifecycle()
    {
        if (mobileTopLevel is not null)
        {
            mobileTopLevel.RemoveHandler(PointerReleasedEvent, OnMobileTopLevelPointerReleased);
            mobileTopLevel = null;
        }
        if (mobileScrollHost is not null)
        {
            mobileScrollHost.RemoveHandler(PointerCaptureLostEvent, OnMobileScrollHostCaptureLost);
            mobileScrollHost.RemoveHandler(ScrollGestureEndedEvent, OnMobileScrollGestureEnded);
            mobileScrollHost = null;
        }
    }

    private void OnMobileScrollGestureEnded(object? sender, ScrollGestureEndedEventArgs e)
    {
        if (!mobileMode || pinchActive || mobilePointers.Count == 0) return;
        // TouchDevice delivers TouchEnd directly to ScrollGestureRecognizer without bubbling PointerReleased,
        // so clear lingering single-finger entries here to prevent false two-finger pinch capture on the next drag.
        mobilePointers.Clear();
        CancelMobilePrimaryGesture(releaseCapture: false);
        pinchUsed = false;
    }

    private void OnMobileTopLevelPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!mobileMode || mobilePointers.Count == 0) return;
        RemoveMobilePointer(e.Pointer);
    }

    private void OnMobileScrollHostCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (!mobileMode || transferringPinchCapture || mobilePointers.Count == 0) return;
        // If ScrollViewer lost capture (e.g., OS ACTION_CANCEL or scroll end) without transferring capture to us,
        // prune the pointer so it can never linger and trigger a false single-finger pinch.
        if (e.Pointer.Captured != this)
            RemoveMobilePointer(e.Pointer);
    }

    private void RemoveMobilePointer(IPointer pointer)
    {
        var removed = mobilePointers.Remove(pointer);
        if (!removed && mobilePointers.Count > 0)
        {
            foreach (var key in mobilePointers.Keys.ToArray())
            {
                if (key.Id == pointer.Id)
                {
                    mobilePointers.Remove(key);
                    removed = true;
                }
            }
        }
        if (!removed) return;
        if (pointer.Captured == this) pointer.Capture(null);
        if (pinchActive && mobilePointers.Count < 2)
            EndMobilePinch();
        if (mobilePrimaryPointer == pointer || (mobilePrimaryPointer is not null && mobilePrimaryPointer.Id == pointer.Id))
            CancelMobilePrimaryGesture();
        if (mobilePointers.Count == 0)
            pinchUsed = false;
    }

    private void PruneStaleMobilePointers(IPointer incoming)
    {
        if (mobilePointers.Count == 0) return;
        List<IPointer>? stale = null;
        foreach (var existing in mobilePointers.Keys)
        {
            if (ReferenceEquals(existing, incoming)) continue;
            var sameId = existing.Id == incoming.Id;
            var duplicatePrimary = incoming.IsPrimary && existing.IsPrimary;
            var differentType = existing.Type != incoming.Type;
            var capturedElsewhere = existing.Captured is not null
                && !ReferenceEquals(existing.Captured, this)
                && !ReferenceEquals(existing.Captured, mobileScrollHost);
            if (sameId || duplicatePrimary || differentType || capturedElsewhere)
            {
                stale ??= [];
                stale.Add(existing);
            }
        }
        if (stale is null) return;
        foreach (var dead in stale)
        {
            mobilePointers.Remove(dead);
            if (dead.Captured == this) dead.Capture(null);
            if (mobilePrimaryPointer == dead) CancelMobilePrimaryGesture();
        }
        if (pinchActive && mobilePointers.Count < 2)
            EndMobilePinch();
        if (mobilePointers.Count == 0)
            pinchUsed = false;
    }

    private void EndMobilePinch()
    {
        if (!pinchActive) return;
        pinchActive = false;
        foreach (var p in mobilePointers.Keys.ToArray())
        {
            if (p.Captured == this) p.Capture(null);
        }
        SetSizing(false);
        SnapPinchBack();
        refreshThumbnails = true;
        SyncMobileSlots(refresh: true);
    }

    private (int Min, int Max) MobileColumnBounds()
    {
        var wide = viewport.Width >= 720 || (viewport.Width >= 470 && viewport.Width > viewport.Height);
        return wide ? (MobileMinWideColumns, MobileMaxWideColumns) : (MobileMinPortraitColumns, MobileMaxPortraitColumns);
    }

    internal void SetMobileColumnsAnimated(int targetColumns, Point? focalViewportPoint = null, bool notify = true)
    {
        if (!mobileMode || isListView) return;
        var (min, max) = MobileColumnBounds();
        var next = Math.Clamp(targetColumns, min, max);
        if (next == mobileColumns) return;

        var focal = focalViewportPoint ?? new Point(viewport.Width / 2, viewport.Height / 2);
        var anchorIndex = FindMobileAnchorIndex(focal);
        var anchorY = anchorIndex >= 0 ? TileBounds(anchorIndex).Y : 0;

        var canAnimate = ReduceMotion?.Invoke() != true && viewport.Width > 1 && viewport.Height > 1 && items.Count > 0;
        Dictionary<string, Rect>? starts = null;
        if (canAnimate)
        {
            starts = new Dictionary<string, Rect>(mobileSlots.Count, StringComparer.Ordinal);
            foreach (var (id, slot) in mobileSlots)
            {
                if (slot.Index >= 0 && slot.Index < items.Count)
                    starts[id] = MovingBounds(id, TileBounds(slot.Index));
            }
        }

        mobileColumns = next;
        ArrangeRows();
        var newOffset = anchorIndex >= 0 && anchorIndex < items.Count
            ? groups.Bounds(anchorIndex).Y - anchorY
            : offset;
        SetOffset(newOffset, trackInput: false);
        SyncMobileSlots(refresh: true);
        RaiseScrollInvalidated(EventArgs.Empty);

        if (starts is { Count: > 0 })
        {
            morphAnchorIndex = anchorIndex;
            morphFocalOrigin = focal;
            StartMorph(starts);
        }
        InvalidateRows();
        if (notify) MobileColumnsChanged?.Invoke(mobileColumns);
    }

    private int FindMobileAnchorIndex(Point viewportPoint)
    {
        if (items.Count == 0) return -1;
        var direct = groups.IndexAt(viewportPoint + new Vector(0, offset));
        if (direct >= 0 && direct < items.Count) return direct;
        var (first, end) = VisibleRange();
        if (first >= end) return -1;
        var best = first;
        var bestDist = double.MaxValue;
        for (var i = first; i < end; i++)
        {
            var delta = TileBounds(i).Center - viewportPoint;
            var dist = delta.X * delta.X + delta.Y * delta.Y;
            if (dist < bestDist) { bestDist = dist; best = i; }
        }
        return best;
    }

    private void OnMobilePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!mobileMode || items.Count == 0) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        PruneStaleMobilePointers(e.Pointer);
        var point = e.GetPosition(this);
        mobilePointers[e.Pointer] = point;

        if (mobilePointers.Count >= 2 && !isListView)
        {
            CancelMobilePrimaryGesture(releaseCapture: false);
            StopPinchSnap();
            var pts = mobilePointers.Values.Take(2).ToArray();
            if (pts.Length < 2) return;
            pinchStartDistance = Math.Max(20, ((Vector)(pts[0] - pts[1])).Length);
            pinchFocal = new Point((pts[0].X + pts[1].X) / 2, (pts[0].Y + pts[1].Y) / 2);
            pinchScale = 1.0;
            pinchActive = true;
            pinchUsed = true;
            SetSizing(true);
            transferringPinchCapture = true;
            try
            {
                foreach (var p in mobilePointers.Keys.ToArray()) p.Capture(this);
            }
            finally
            {
                transferringPinchCapture = false;
            }
            e.PreventGestureRecognition();
            e.Handled = true;
            return;
        }

        if (mobilePointers.Count == 1)
        {
            pinchUsed = false;
            mobilePrimaryPointer = e.Pointer;
            mobilePressOrigin = point;
            mobileMoved = false;
            mobileHoldTriggered = false;
            mobileSweepActive = false;
            mobilePressMediaId = HitTestMediaId(point);
            if (mobilePressMediaId is not null)
            {
                mobileHoldTimer.Stop();
                mobileHoldTimer.Start();
            }
        }
    }

    private void OnMobilePointerMoved(object? sender, PointerEventArgs e)
    {
        if (!mobileMode) return;
        if (!mobilePointers.ContainsKey(e.Pointer)) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            RemoveMobilePointer(e.Pointer);
            return;
        }
        var current = e.GetPosition(this);
        mobilePointers[e.Pointer] = current;

        if (pinchActive && mobilePointers.Count >= 2 && !isListView)
        {
            var pts = mobilePointers.Values.Take(2).ToArray();
            if (pts.Length < 2)
            {
                EndMobilePinch();
                return;
            }
            var distance = Math.Max(10, ((Vector)(pts[0] - pts[1])).Length);
            pinchFocal = new Point((pts[0].X + pts[1].X) / 2, (pts[0].Y + pts[1].Y) / 2);
            var ratio = distance / Math.Max(20, pinchStartDistance);
            var (minCols, maxCols) = MobileColumnBounds();

            if (ratio >= 1.24 && mobileColumns > minCols)
            {
                pinchStartDistance = distance;
                ApplyPinchScale(1.0);
                MobileHapticRequested?.Invoke();
                SetMobileColumnsAnimated(mobileColumns - 1, pinchFocal, notify: true);
            }
            else if (ratio <= 0.80 && mobileColumns < maxCols)
            {
                pinchStartDistance = distance;
                ApplyPinchScale(1.0);
                MobileHapticRequested?.Invoke();
                SetMobileColumnsAnimated(mobileColumns + 1, pinchFocal, notify: true);
            }
            else
            {
                // Apply gentle rubber-band resistance at min/max column bounds.
                var atBound = (ratio > 1 && mobileColumns <= minCols) || (ratio < 1 && mobileColumns >= maxCols);
                var damped = atBound ? 1.0 + (ratio - 1.0) * 0.28 : Math.Clamp(ratio, 0.78, 1.28);
                ApplyPinchScale(damped);
            }
            e.PreventGestureRecognition();
            e.Handled = true;
            return;
        }

        if (mobilePrimaryPointer != e.Pointer) return;

        if (mobileSweepActive && mobileHoldTriggered)
        {
            var delta = (Vector)(current - mobileLastSweepPoint);
            var steps = Math.Max(1, (int)Math.Ceiling(delta.Length / 14));
            for (var i = 1; i <= steps; i++)
            {
                if (HitTestMediaId(mobileLastSweepPoint + delta * (i / (double)steps)) is { } hitId)
                    AddMobileSweepId(hitId);
            }
            mobileLastSweepPoint = current;
            e.PreventGestureRecognition();
            e.Handled = true;
            return;
        }

        if (!mobileMoved && ((Vector)(current - mobilePressOrigin)).Length > 10)
        {
            mobileMoved = true;
            mobileHoldTimer.Stop();
        }
    }

    private void OnMobilePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!mobileMode) return;
        mobilePointers.Remove(e.Pointer);
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);

        if (pinchActive)
        {
            if (mobilePointers.Count < 2)
                EndMobilePinch();
            if (mobilePointers.Count == 0)
                pinchUsed = false;
            e.PreventGestureRecognition();
            e.Handled = true;
            return;
        }

        if (mobilePrimaryPointer != e.Pointer)
        {
            if (mobilePointers.Count == 0) pinchUsed = false;
            return;
        }

        var wasHold = mobileHoldTriggered;
        var wasMoved = mobileMoved;
        var wasSweep = mobileSweepActive;
        var swept = mobileSweptIds?.ToArray();
        var pressId = mobilePressMediaId;
        var releasePoint = e.GetPosition(this);
        CancelMobilePrimaryGesture();

        var wasPinch = pinchUsed;
        if (mobilePointers.Count == 0) pinchUsed = false;
        if (wasPinch) return;

        if (wasHold)
        {
            if (wasSweep && swept is { Length: > 0 })
                SweepSelected?.Invoke(swept);
            e.Handled = true;
            return;
        }

        if (!wasMoved && pressId is not null)
        {
            var hitId = HitTestMediaId(releasePoint);
            if (hitId == pressId && indices.ContainsKey(pressId))
            {
                Selected?.Invoke(pressId);
                e.Handled = true;
            }
        }
    }

    private void OnMobilePointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (!mobileMode || transferringPinchCapture) return;
        RemoveMobilePointer(e.Pointer);
    }

    private void OnMobilePointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (!mobileMode || isListView || !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        if (Math.Abs(e.Delta.Y) < 0.01) return;
        var (minCols, maxCols) = MobileColumnBounds();
        var next = Math.Clamp(mobileColumns + (e.Delta.Y > 0 ? -1 : 1), minCols, maxCols);
        if (next != mobileColumns)
            SetMobileColumnsAnimated(next, e.GetPosition(this), notify: true);
        e.Handled = true;
    }

    private void AddMobileSweepId(string id)
    {
        if (mobileSweptIds is null || (isSelected?.Invoke(id) ?? false) || mobileSweptIds.Contains(id, StringComparer.Ordinal))
            return;
        mobileSweptIds.Add(id);
        SetSweepPreview(mobileSweptIds);
    }

    private void CancelMobilePrimaryGesture(bool releaseCapture = true)
    {
        mobileHoldTimer.Stop();
        var pointer = mobilePrimaryPointer;
        mobilePrimaryPointer = null;
        mobilePressMediaId = null;
        mobileHoldTriggered = false;
        mobileMoved = false;
        mobileSweepActive = false;
        if (releaseCapture && pointer?.Captured == this) pointer.Capture(null);
        if (mobileSweptIds is not null)
        {
            mobileSweptIds = null;
            SetSweepPreview(null);
        }
    }

    private void ApplyPinchScale(double value)
    {
        pinchScale = value;
        if (Math.Abs(value - 1.0) < 0.001)
        {
            drawing.RenderTransform = drawingTranslation;
            return;
        }
        var transformGroup = new TransformGroup();
        transformGroup.Children.Add(drawingTranslation);
        transformGroup.Children.Add(new TranslateTransform(-pinchFocal.X, -pinchFocal.Y));
        pinchScaleTransform.ScaleX = value;
        pinchScaleTransform.ScaleY = value;
        transformGroup.Children.Add(pinchScaleTransform);
        transformGroup.Children.Add(new TranslateTransform(pinchFocal.X, pinchFocal.Y));
        drawing.RenderTransform = transformGroup;
    }

    private void StopPinchSnap() => pinchSnapGeneration++;

    private void SnapPinchBack()
    {
        StopPinchSnap();
        if (Math.Abs(pinchScale - 1.0) < 0.003 || TopLevel.GetTopLevel(this) is not { } top)
        {
            ApplyPinchScale(1.0);
            return;
        }
        var from = pinchScale;
        var start = Stopwatch.GetTimestamp();
        var gen = pinchSnapGeneration;
        top.RequestAnimationFrame(Step);

        void Step(TimeSpan _)
        {
            if (gen != pinchSnapGeneration || !this.IsAttachedToVisualTree()) return;
            var t = Math.Clamp(Stopwatch.GetElapsedTime(start).TotalMilliseconds / 160.0, 0, 1);
            var rem = 1.0 - t;
            var eased = 1.0 - rem * rem * rem;
            ApplyPinchScale(from + (1.0 - from) * eased);
            if (t < 1.0) top.RequestAnimationFrame(Step);
            else ApplyPinchScale(1.0);
        }
    }

    private void ClearMobileSlots()
    {
        CancelMobilePrimaryGesture();
        mobilePointers.Clear();
        pinchActive = false;
        ApplyPinchScale(1.0);
        foreach (var slot in mobileSlots.Values) slot.Dispose();
        mobileSlots.Clear();
        realizedRange = default;
    }

    private void ClearMobileThumbnails()
    {
        foreach (var slot in mobileSlots.Values) slot.ClearThumbnail();
    }

    private void SyncMobileSlots(bool refresh = false)
    {
        var range = RealizationRange();
        refresh |= refreshThumbnails;
        refreshThumbnails = false;
        if (!refresh && realizedRange == range)
        {
            if (!ScrollingThumbnailViewportChanged()) return;
            LoadMobileViewportThumbnails(range.First, range.End);
            return;
        }

        mobileRealizationOffset = MobileRealizationOrigin;
        realizedRange = range;
        var (first, end, _, _) = range;

        // Release slots outside the expanded realization window.
        List<string>? toRemove = null;
        foreach (var (id, slot) in mobileSlots)
        {
            if (indices.TryGetValue(id, out var index) && index >= first && index < end)
            {
                slot.Index = index;
                continue;
            }
            toRemove ??= [];
            toRemove.Add(id);
        }
        if (toRemove is not null)
        {
            foreach (var id in toRemove)
            {
                mobileSlots[id].Dispose();
                mobileSlots.Remove(id);
            }
        }

        for (var index = first; index < end; index++)
        {
            var item = items[index];
            if (mobileSlots.TryGetValue(item.Id, out var slot))
            {
                slot.Index = index;
                if (refresh) slot.BindRow(item);
                continue;
            }
            var created = new MobileSlot(this, item, index);
            mobileSlots.Add(item.Id, created);
        }

        LoadMobileViewportThumbnails(first, end);
        if (!viewportIdle.IsEnabled || refresh)
            InvalidateRows();
    }

    private void LoadMobileViewportThumbnails(int first, int end)
    {
        thumbnailViewport = VisibleRange();
        if (loadThumbnail is not { } load)
        {
            for (var i = first; i < end; i++)
            {
                var item = items[i];
                if (mobileSlots.TryGetValue(item.Id, out var slot))
                {
                    var lease = acquireThumbnail?.Invoke(item);
                    slot.SetStaticThumbnail(lease?.Bitmap ?? thumbnail(item), lease);
                }
            }
            return;
        }

        var (visibleFirst, visibleEnd) = thumbnailViewport;
        visibleFirst = Math.Clamp(visibleFirst, first, end);
        visibleEnd = Math.Clamp(visibleEnd, visibleFirst, end);

        // Prioritize strictly visible tiles first; only prefetch overscan rows when the viewport is settled
        // so active dragging never floods the disk cache and UI thread with 40+ off-screen reads.
        LoadRange(visibleFirst, visibleEnd, visible: true);
        if (!viewportIdle.IsEnabled)
        {
            LoadRange(visibleEnd, end, visible: false);
            LoadRange(first, visibleFirst, visible: false);
        }

        void LoadRange(int from, int to, bool visible)
        {
            for (var i = from; i < to; i++)
            {
                var item = items[i];
                if (mobileSlots.TryGetValue(item.Id, out var slot))
                    slot.LoadThumbnail(item, load, visible);
            }
        }
    }

    private void RequestMobileRepaint()
    {
        if (mobileRepaintQueued) return;
        mobileRepaintQueued = true;
        if (TopLevel.GetTopLevel(this) is { } top)
        {
            top.RequestAnimationFrame(_ =>
            {
                mobileRepaintQueued = false;
                if (this.IsAttachedToVisualTree()) drawing.InvalidateVisual();
            });
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                mobileRepaintQueued = false;
                drawing.InvalidateVisual();
            }, DispatcherPriority.Render);
        }
    }

    internal bool TryGetMobileSlot(string id, out MobileSlot slot) => mobileSlots.TryGetValue(id, out slot!);

    /// <summary>Triggers long-press selection on a visible item (used for accessibility & automated tests).</summary>
    internal void TriggerMobileLongPress(string mediaId) => LongPressed?.Invoke(mediaId);

    /// <summary>Triggers tap on a visible item (used for accessibility & automated tests).</summary>
    internal void TriggerMobileTap(string mediaId) => Selected?.Invoke(mediaId);

    internal Rect MobileItemViewportBounds(string mediaId) =>
        indices.TryGetValue(mediaId, out var index) ? TileBounds(index) : default;

    internal void TriggerMobileSweep(string[] mediaIds) => SweepSelected?.Invoke(mediaIds);

    /// <summary>Lightweight data-only slot backing a single mobile canvas tile or list row without creating visual child controls.</summary>
    internal sealed class MobileSlot : IDisposable
    {
        private readonly FastFileList owner;
        private NativePreviewBitmapCache.Lease? thumbnailLease;
        private string? requestedKey;
        private int requestedPixels;
        private CancellationTokenSource? pending;
        private int cachedRequestPixels;
        private CancellationTokenSource? pendingCached;

        public DesktopAssetRow Row { get; private set; }
        public int Index { get; set; }
        public string SizeText { get; private set; } = "—";
        public string TypeText { get; private set; } = "";
        public string DetailText { get; private set; } = "PHOTO · —";
        public IImage? Pixels { get; private set; }

        public MobileSlot(FastFileList owner, DesktopAssetRow row, int index)
        {
            this.owner = owner;
            Row = row;
            Index = index;
            BindRow(row);
        }

        public void BindRow(DesktopAssetRow row)
        {
            Row = row;
            SizeText = row.Facts?.SizeText ?? "—";
            TypeText = row.MergeGroup switch
            {
                { Kind: PhotoMergeKind.RawJpgPair } => string.Join(" + ", row.TypeBadges),
                { Kind: PhotoMergeKind.SubAlbum } group => $"{group.ReasonLabel} · {group.ShotCount}",
                _ => row.FileType
            };
            DetailText = $"{(string.IsNullOrEmpty(TypeText) ? "PHOTO" : TypeText)} · {SizeText}";
        }

        public void SetStaticThumbnail(IImage? image, NativePreviewBitmapCache.Lease? lease)
        {
            ShowThumbnail(image, lease);
        }

        public void LoadThumbnail(DesktopAssetRow row, Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load, bool visible)
        {
            if (row.Offline)
            {
                if (requestedKey is not null || thumbnailLease is not null) ClearThumbnail();
                return;
            }
            var key = row.ThumbnailKey ?? row.Id;
            var pixels = owner.ThumbnailPixels;
            if (!visible && owner.viewportIdle.IsEnabled) CancelCachedRead();
            if (requestedKey == key && requestedPixels >= pixels) return;
            if (requestedKey != key) ClearThumbnail();
            else pending?.Cancel();

            // Always try immediate synchronous memory-cache hit first so newly entering tiles appear on frame 0.
            if (owner.acquireThumbnail?.Invoke(row) is { } exact)
            {
                CancelCachedRead();
                requestedKey = key;
                requestedPixels = pixels;
                ShowThumbnail(exact.Bitmap, exact);
                return;
            }

            // Fall back to any cached resolution synchronously so zooming/scrolling never flashes blank.
            if (Pixels is null && owner.AcquireMovingThumbnail?.Invoke(row) is { } fallback)
            {
                ShowThumbnail(fallback.Bitmap, fallback);
            }

            // While pinching, morphing, or sliding a page in, serve memory/disk cache immediately without stalling on cold decodes.
            if (owner.sizing || owner.morphStarts is not null || owner.deferColdThumbnails)
            {
                if (visible && Pixels is null && cachedRequestPixels != pixels && owner.loadCachedThumbnail is { } cachedDuringZoom)
                {
                    requestedKey = key;
                    CancelCachedRead();
                    cachedRequestPixels = pixels;
                    LoadCachedAsync(row, pixels, cachedDuringZoom);
                }
                return;
            }

            // During active scroll/drag, only read fast disk cache for strictly visible tiles without blocking on cold decodes.
            if (owner.viewportIdle.IsEnabled && owner.AcquireMovingThumbnail is not null)
            {
                requestedKey = key;
                if (visible && cachedRequestPixels != pixels && owner.loadCachedThumbnail is { } loadCached)
                {
                    CancelCachedRead();
                    cachedRequestPixels = pixels;
                    LoadCachedAsync(row, pixels, loadCached);
                }
                return;
            }

            if (cachedRequestPixels != pixels) CancelCachedRead();
            requestedKey = key;
            requestedPixels = pixels;
            LoadColdAsync(row, load);
        }

        private async void LoadCachedAsync(DesktopAssetRow row, int pixels,
            Func<DesktopAssetRow, int, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load)
        {
            using var request = new CancellationTokenSource();
            pendingCached = request;
            try
            {
                var lease = await load(row, pixels, request.Token);
                if (lease is null) return;
                if (request.IsCancellationRequested || requestedPixels > pixels) lease.Dispose();
                else
                {
                    requestedPixels = pixels;
                    ShowThumbnail(lease.Bitmap, lease);
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally { if (ReferenceEquals(pendingCached, request)) pendingCached = null; }
        }

        private async void LoadColdAsync(DesktopAssetRow row, Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load)
        {
            using var request = new CancellationTokenSource();
            pending = request;
            try
            {
                var lease = await load(row, request.Token);
                if (request.IsCancellationRequested) lease?.Dispose();
                else if (lease is not null || thumbnailLease is null) ShowThumbnail(lease?.Bitmap, lease);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally { if (ReferenceEquals(pending, request)) pending = null; }
        }

        public void ClearThumbnail()
        {
            pending?.Cancel();
            pending = null;
            CancelCachedRead();
            requestedKey = null;
            requestedPixels = 0;
            cachedRequestPixels = 0;
            ShowThumbnail(null, null);
        }

        private void CancelCachedRead()
        {
            if (pendingCached is not { } request) return;
            pendingCached = null;
            cachedRequestPixels = 0;
            request.Cancel();
        }

        private void ShowThumbnail(IImage? image, NativePreviewBitmapCache.Lease? lease)
        {
            if (ReferenceEquals(Pixels, image))
            {
                if (ReferenceEquals(thumbnailLease, lease)) return;
                if (thumbnailLease is not null && lease is not null) { lease.Dispose(); return; }
            }
            var previous = thumbnailLease;
            thumbnailLease = lease;
            Pixels = image;
            owner.RequestMobileRepaint();
            previous?.Dispose();
        }

        public void Dispose() => ClearThumbnail();
    }
}
