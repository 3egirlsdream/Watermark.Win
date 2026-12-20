using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;

namespace Watermark.MobileUI;

/// <summary>Owned modal presentation for Android/iOS single-view lifetimes, without desktop Windows.</summary>
public sealed class MobileOverlayHost : Grid, IDisposable
{
    private readonly List<Entry> entries = [];
    private bool disposed;
    private double bottomSafeArea;
    public int Count => entries.Count;
    internal bool ContainsContent<T>() where T : Control => entries.Any(entry => entry.Content is T);
    public double BottomSafeArea
    {
        get => bottomSafeArea;
        set { var next = MobileSafeArea.NormalizeInset(value); if (bottomSafeArea == next) return; bottomSafeArea = next; ResizeFrames(); SafeAreaChanged?.Invoke(); }
    }
    public event Action? Changed;
    public event Action? SafeAreaChanged;
    public MobileOverlayHost() { IsVisible = false; }

    public MobileDialog<T> Show<T>(Control content, bool bottomSheet = true, Func<bool>? canDismiss = null, MobileOverlayAppearance? appearance = null, Func<bool>? handleBack = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        var grabberPill = new Border
        {
            Width = 36, Height = 4, CornerRadius = new(2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Opacity = 0.40
        };
        grabberPill.Bind(Border.BackgroundProperty, new DynamicResourceExtension("BorderStrongBrush"));
        var grabber = new Border
        {
            Height = 16,
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsHitTestVisible = true,
            Child = grabberPill
        };
        var contentHost = new Border { Child = content };
        var frameBody = new Grid { RowDefinitions = new("Auto,*") };
        frameBody.Children.Add(grabber);
        Grid.SetRow(contentHost, 1);
        frameBody.Children.Add(contentHost);
        var frameTransform = new TranslateTransform();
        var frame = new Border { Child = frameBody, ClipToBounds = true, RenderTransform = frameTransform };
        StyleFrame(frame, grabber, bottomSheet, appearance);
        var willAnimateEnter = appearance?.Fullscreen != true && MobileMotion.ShouldAnimatePages;
        var scrim = new Border { Background = MobileVisuals.Brush("#66000000"), Opacity = willAnimateEnter ? 0 : 1 };
        if (willAnimateEnter) frame.Opacity = 0;
        var layer = new Grid { Focusable = true };
        layer.Children.Add(scrim);
        layer.Children.Add(frame);
        Entry? entry = null;
        MobileDialog<T> session = null!;
        session = new MobileDialog<T>(value => Close(entry!, value), canDismiss ?? (() => true), (bottom, style) =>
        {
            if (disposed || entry is null || !entries.Contains(entry)) return false;
            entry.BottomSheet = bottom;
            entry.Fullscreen = style?.Fullscreen == true;
            entry.MaximumHeightFraction = style?.MaximumHeightFraction ?? 1;
            StyleFrame(frame, grabber, bottom, style);
            ResizeFrames();
            return true;
        });
        scrim.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(scrim).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            if (entry?.HandleBack?.Invoke() == true) return;
            session.Dismiss();
        };
        WireSheetDrag(layer, frame, scrim, grabber, frameTransform, () => entry is { BottomSheet: true, Fullscreen: false } && session.CanDismiss(), () =>
        {
            if (entry?.HandleBack?.Invoke() == true) return;
            session.Dismiss();
        });
        entry = new(layer, scrim, frame, frameTransform, frameBody, contentHost, content, bottomSheet, session.Dismiss, () => session.Finish(default), focused)
        {
            Fullscreen = appearance?.Fullscreen == true,
            MaximumHeightFraction = appearance?.MaximumHeightFraction ?? 1,
            HandleBack = handleBack
        };
        foreach (var item in entries) item.Layer.IsEnabled = false;
        entries.Add(entry); Children.Add(layer); ResizeFrames(); IsVisible = true; Changed?.Invoke();
        if (!entry.Fullscreen)
        {
            entry.Motion = entry.BottomSheet
                ? MobileMotion.AnimateSheet(this, frame, scrim, new Vector(0, -1), entering: true)
                : MobileMotion.AnimateDialog(this, frame, scrim, entering: true);
        }
        Dispatcher.UIThread.Post(() =>
        {
            if (!disposed && entries.LastOrDefault() == entry)
                FocusContent(content, layer);
        }, DispatcherPriority.Loaded);
        return session;

        bool Close(Entry target, T? value)
        {
            if (disposed || entries.LastOrDefault() != target || !session.CanDismiss()) return false;
            entries.RemoveAt(entries.Count - 1);
            if (entries.LastOrDefault() is { } previous) previous.Layer.IsEnabled = true;
            target.CancelMotion();
            target.Layer.IsHitTestVisible = false;
            Changed?.Invoke();
            session.Finish(value);
            if (target.PreviousFocus?.IsEffectivelyEnabled == true) target.PreviousFocus.Focus();
            else if (entries.LastOrDefault() is { } active) FocusContent(active.Content, active.Layer);

            if (!target.Fullscreen && MobileMotion.ShouldAnimatePages && TopLevel.GetTopLevel(this) is not null)
            {
                if (target.BottomSheet)
                {
                    var travel = Math.Max(260, target.Frame.Bounds.Height + bottomSafeArea + 24);
                    target.Motion = MobileMotion.AnimateSheetDismiss(this, target.Frame, target.Scrim, target.FrameTransform, new Vector(0, -1), travel, () => CleanupEntry(target));
                }
                else
                {
                    target.Motion = MobileMotion.AnimateDialog(this, target.Frame, target.Scrim, entering: false, () => CleanupEntry(target));
                }
            }
            else
            {
                CleanupEntry(target);
            }
            return true;
        }

        void CleanupEntry(Entry target)
        {
            target.CancelMotion();
            Children.Remove(target.Layer);
            target.ContentHost.Child = null;
            target.Body.Children.Clear();
            target.Frame.Child = null;
            IsVisible = entries.Count > 0 || Children.Count > 0;
        }
    }

    private static void WireSheetDrag(Grid layer, Border frame, Border scrim, Border grabber, TranslateTransform translate, Func<bool> canDrag, Action dismiss)
    {
        IPointer? pointer = null;
        Point start = default;
        double dragOriginY = 0;
        var dragging = false;
        var startedOnGrabber = false;
        var scrollScopeActive = false;
        var snapGeneration = 0;

        frame.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (pointer is not null || !canDrag() || !e.GetCurrentPoint(layer).Properties.IsLeftButtonPressed) return;
            var onGrabber = ReferenceEquals(e.Source, grabber)
                || (e.Source is Visual v && (grabber.IsVisualAncestorOf(v) || e.GetPosition(frame).Y <= Math.Max(24, grabber.Bounds.Height + 6)));
            startedOnGrabber = onGrabber;
            if (!onGrabber)
            {
                // Never hijack touches that start inside text inputs/sliders or while any sheet ScrollViewer is scrolled.
                if (IsInteractiveDragExcluded(e.Source as Visual, frame)) return;
                if (HasScrolledDescendant(frame)) return;
            }
            snapGeneration++;
            pointer = e.Pointer;
            start = e.GetPosition(layer);
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);

        frame.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (pointer != e.Pointer) return;
            if (!canDrag()) { End(); return; }
            var current = e.GetPosition(layer);
            var delta = current - start;
            if (!dragging)
            {
                if (!startedOnGrabber)
                {
                    // Abandon sheet drag immediately if the user began scrolling upward/horizontally or if a child ScrollViewer moved.
                    if (delta.Y < -6 || (Math.Abs(delta.X) > 10 && Math.Abs(delta.X) > Math.Abs(delta.Y))) { pointer = null; return; }
                    if (HasScrolledDescendant(frame)) { pointer = null; return; }
                }
                var threshold = startedOnGrabber ? 4 : 16;
                if (delta.Y < threshold || delta.Y < Math.Abs(delta.X) * 1.15) return;
                e.Pointer.Capture(frame);
                dragging = true;
                dragOriginY = current.Y;
                SetScrollScope(true);
            }
            e.PreventGestureRecognition();
            e.Handled = true;
            var travel = Math.Max(260, frame.Bounds.Height);
            var offset = Math.Clamp(current.Y - dragOriginY, 0, travel);
            translate.Transitions = null;
            translate.Y = offset;
            scrim.Transitions = null;
            scrim.Opacity = Math.Clamp(1 - offset / travel, 0, 1);
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

        frame.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (pointer != e.Pointer) return;
            var wasDragging = dragging;
            var distance = e.GetPosition(layer).Y - dragOriginY;
            End();
            if (!wasDragging) return;
            e.PreventGestureRecognition();
            e.Handled = true;
            if (distance > 68) dismiss();
            else SnapBack();
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

        frame.PointerCaptureLost += (_, e) =>
        {
            if (!dragging || pointer != e.Pointer) return;
            End();
            SnapBack();
        };

        void End()
        {
            var p = pointer;
            pointer = null;
            dragging = false;
            SetScrollScope(false);
            if (p?.Captured == frame) p.Capture(null);
        }

        void SetScrollScope(bool active)
        {
            if (scrollScopeActive == active) return;
            scrollScopeActive = active;
            if (active) FrostedGlassBackdrop.BeginScrollActivity();
            else FrostedGlassBackdrop.EndScrollActivity();
        }

        void SnapBack()
        {
            if (frame.RenderTransform is not TranslateTransform translate)
            {
                scrim.Transitions = null;
                scrim.Opacity = 1;
                return;
            }
            var startY = translate.Y;
            var startOpacity = scrim.Opacity;
            if (Math.Abs(startY) < 0.5 || TopLevel.GetTopLevel(frame) is not { } top || !MobileMotion.ShouldAnimatePages)
            {
                translate.Transitions = null;
                translate.Y = 0;
                scrim.Transitions = null;
                scrim.Opacity = 1;
                return;
            }
            var gen = ++snapGeneration;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            const double durationMs = 150.0;
            void Step(TimeSpan _)
            {
                if (gen != snapGeneration || !frame.IsAttachedToVisualTree()) return;
                var t = Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds / durationMs, 0.0, 1.0);
                var ease = 1.0 - Math.Pow(1.0 - t, 3);
                translate.Y = startY * (1.0 - ease);
                scrim.Opacity = startOpacity + (1.0 - startOpacity) * ease;
                if (t < 1.0) top.RequestAnimationFrame(Step);
                else { translate.Y = 0; scrim.Opacity = 1; }
            }
            top.RequestAnimationFrame(Step);
        }

        static bool HasScrolledDescendant(Border root) =>
            root.GetVisualDescendants().OfType<ScrollViewer>().Any(sv => sv.Offset.Y > 0.5);

        static bool IsInteractiveDragExcluded(Visual? source, Visual stop)
        {
            var current = source;
            while (current is not null && !ReferenceEquals(current, stop))
            {
                if (current is TextBox or Slider or Thumb) return true;
                current = current.GetVisualParent();
            }
            return false;
        }
    }

    private static void StyleFrame(Border frame, Border grabber, bool bottomSheet, MobileOverlayAppearance? appearance)
    {
        if (appearance?.Background is { } bg)
            frame.Background = bg;
        else
            frame.Bind(Border.BackgroundProperty, new DynamicResourceExtension(bottomSheet ? "MobileGroupedSheetBrush" : "SurfaceElevatedBrush"));

        var fullscreen = appearance?.Fullscreen == true;
        grabber.IsVisible = bottomSheet && !fullscreen && (appearance?.ShowGrabber ?? true);
        if (fullscreen)
        {
            frame.CornerRadius = new(0);
            frame.HorizontalAlignment = HorizontalAlignment.Stretch;
            frame.VerticalAlignment = VerticalAlignment.Stretch;
            frame.MaxWidth = double.PositiveInfinity;
            frame.Margin = new(0);
            frame.BoxShadow = default;
            return;
        }
        frame.CornerRadius = appearance?.Corners ?? (bottomSheet ? new CornerRadius(28, 28, 0, 0) : new CornerRadius(24));
        frame.HorizontalAlignment = HorizontalAlignment.Stretch;
        frame.VerticalAlignment = bottomSheet ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        frame.MaxWidth = bottomSheet ? double.PositiveInfinity : appearance?.MaximumWidth ?? 320;
        frame.Margin = bottomSheet ? new Thickness(0) : new Thickness(28, 24, 28, 64);
        // Bottom sheets already sit above a dimmed scrim; omitting full-width Border BoxShadow avoids
        // per-frame Gaussian shadow rasterization whenever sheet content scrolls at 120Hz.
        frame.BoxShadow = bottomSheet
            ? default
            : BoxShadows.Parse("0 3 9 0 #1A000000");
    }

    private static void FocusContent(Control content, Control fallback) =>
        (content.Focusable && content.IsEffectivelyEnabled ? content
            : content.GetVisualDescendants().OfType<Control>()
                .FirstOrDefault(control => control.Focusable && control.IsEffectivelyEnabled && control is not TextBox) ?? fallback).Focus();

    public bool TryHandleBack()
    {
        if (entries.LastOrDefault() is not { } top) return false;
        if (top.HandleBack?.Invoke() == true) return true;
        top.Dismiss(); return true; // A busy dialog consumes back while it protects its operation.
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText = "确定", CancellationToken cancellationToken = default,
        string cancelText = "取消", bool preferConfirm = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var destructive = confirmText.Contains("删除", StringComparison.Ordinal) || confirmText.Contains("撤回", StringComparison.Ordinal)
            || confirmText.Contains("移出", StringComparison.Ordinal) || confirmText.Contains("移除", StringComparison.Ordinal);
        var heading = new TextBlock
        {
            Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        heading.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextPrimaryBrush"));
        var body = new TextBlock
        {
            Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 19.5,
            TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
        };
        body.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextSecondaryBrush"));
        var copy = new StackPanel { Margin = new Thickness(20, 22, 20, 18), Spacing = 7, Children = { heading, body } };

        var hDivider = new Border { Height = 0.8, IsHitTestVisible = false };
        hDivider.Bind(Border.BackgroundProperty, new DynamicResourceExtension("WorkspaceDividerBrush"));
        var vDivider = new Border { Width = 0.8, IsHitTestVisible = false };
        vDivider.Bind(Border.BackgroundProperty, new DynamicResourceExtension("WorkspaceDividerBrush"));

        var noLabel = new TextBlock
        {
            Text = cancelText, FontSize = 16, FontWeight = FontWeight.Normal,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        noLabel.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextSecondaryBrush"));
        var no = MobileMotion.RowButton(MobileVisuals.Button(cancelText, noLabel));
        var yesLabel = new TextBlock
        {
            Text = confirmText, FontSize = 16, FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        if (destructive) yesLabel.Foreground = MobileVisuals.Red;
        else yesLabel.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("AccentTextBrush"));
        var yes = MobileMotion.RowButton(MobileVisuals.Button(confirmText, yesLabel));
        no.HorizontalContentAlignment = yes.HorizontalContentAlignment = HorizontalAlignment.Center;
        no.MinHeight = yes.MinHeight = 48;
        no.CornerRadius = yes.CornerRadius = new CornerRadius(0);

        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*") };
        actions.Children.Add(no);
        Grid.SetColumn(vDivider, 1); actions.Children.Add(vDivider);
        Grid.SetColumn(yes, 2); actions.Children.Add(yes);
        var panel = new StackPanel { Children = { copy, hDivider, actions } };

        var surface = this.TryFindResource("SurfaceElevatedBrush", out var found) && found is IBrush bg ? bg : StudioTheme.CardSurface;
        var session = Show<bool>(panel, bottomSheet: false, appearance: new(new(24), surface, MaximumWidth: 304) { ShowGrabber = false });
        if (preferConfirm) Dispatcher.UIThread.Post(() => yes.Focus(), DispatcherPriority.Loaded);
        using var cancellation = cancellationToken.Register(() => global::Avalonia.Threading.Dispatcher.UIThread.Post(() => session.Close(false)));
        no.Click += (_, _) => session.Close(false); yes.Click += (_, _) => session.Close(true);
        var result = await session.Result; cancellationToken.ThrowIfCancellationRequested(); return result;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e) { base.OnSizeChanged(e); ResizeFrames(); }
    private void ResizeFrames()
    {
        foreach (var entry in entries)
        {
            var available = entry.Fullscreen ? Bounds.Height : Bounds.Height - 24 - (entry.BottomSheet ? 0 : bottomSafeArea);
            entry.Frame.MaxHeight = Math.Max(0, Math.Min(available, Bounds.Height * entry.MaximumHeightFraction));
            entry.ContentHost.Padding = new Thickness(0, 0, 0, !entry.Fullscreen && entry.BottomSheet ? bottomSafeArea : 0);
        }
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        foreach (var entry in entries) { entry.CancelMotion(); entry.ContentHost.Child = null; entry.Body.Children.Clear(); entry.Frame.Child = null; entry.Abort(); } entries.Clear(); Children.Clear(); IsVisible = false; Changed?.Invoke();
    }
    private sealed class Entry(Grid layer, Border scrim, Border frame, TranslateTransform frameTransform, Grid body, Border contentHost, Control content, bool bottomSheet, Func<bool> dismiss, Action abort, Control? previousFocus)
    {
        public Grid Layer { get; } = layer;
        public Border Scrim { get; } = scrim;
        public Border Frame { get; } = frame;
        public TranslateTransform FrameTransform { get; } = frameTransform;
        public Grid Body { get; } = body;
        public Border ContentHost { get; } = contentHost;
        public Control Content { get; } = content;
        public bool BottomSheet { get; set; } = bottomSheet;
        public bool Fullscreen { get; set; }
        public double MaximumHeightFraction { get; set; } = 1;
        public Func<bool>? HandleBack { get; init; }
        public Func<bool> Dismiss { get; } = dismiss;
        public Action Abort { get; } = abort;
        public Control? PreviousFocus { get; } = previousFocus;
        public CancellationTokenSource? Motion { get; set; }
        public void CancelMotion() { Motion?.Cancel(); Motion?.Dispose(); Motion = null; }
    }
}

public sealed record MobileOverlayAppearance(CornerRadius Corners, IBrush? Background, double MaximumWidth = 560, bool Fullscreen = false)
{
    public double MaximumHeightFraction { get; init; } = 1;
    public bool ShowGrabber { get; init; } = true;
}

public sealed class MobileDialog<T>
{
    private readonly TaskCompletionSource<T?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Func<T?, bool> close;
    private readonly Func<bool, MobileOverlayAppearance?, bool> update;
    internal Func<bool> CanDismiss { get; }
    internal MobileDialog(Func<T?, bool> close, Func<bool> canDismiss, Func<bool, MobileOverlayAppearance?, bool> update)
    { this.close = close; CanDismiss = canDismiss; this.update = update; }
    public Task<T?> Result => completion.Task;
    public bool Close(T? result = default) => !completion.Task.IsCompleted && close(result);
    public bool UpdatePresentation(bool bottomSheet, MobileOverlayAppearance? appearance = null) => !completion.Task.IsCompleted && update(bottomSheet, appearance);
    internal bool Dismiss() => Close();
    internal void Finish(T? result) => completion.TrySetResult(result);
}
