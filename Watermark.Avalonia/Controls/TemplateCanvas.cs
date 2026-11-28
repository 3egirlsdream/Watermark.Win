using Color = Avalonia.Media.Color;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Watermark.Editor;
using Watermark.Razor.Components.Mac.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas : Control, IDisposable
{
    public static readonly StyledProperty<double> ViewportInsetProperty = AvaloniaProperty.Register<TemplateCanvas, double>(nameof(ViewportInset), 40);
    public static readonly StyledProperty<IBrush> StageBackgroundProperty = AvaloniaProperty.Register<TemplateCanvas, IBrush>(nameof(StageBackground), new SolidColorBrush(Color.Parse("#E9EDF2")));
    static TemplateCanvas() => AffectsRender<TemplateCanvas>(ViewportInsetProperty, StageBackgroundProperty);
    public double ViewportInset { get => GetValue(ViewportInsetProperty); set => SetValue(ViewportInsetProperty, Math.Max(0, double.IsFinite(value) ? value : 40)); }
    public IBrush StageBackground { get => GetValue(StageBackgroundProperty); set => SetValue(StageBackgroundProperty, value); }
    private Bitmap? bitmap;
    private bool ownsBitmap;
    private WMTemplateLayoutSnapshot? previewLayout;
    private WMDesignSceneFrame? frame;
    private IReadOnlyList<WMDesignSceneLayer> desktopHitOrder = [];
    private WMTemplateEditorState? editor;
    private WMDesignBounds? gestureBounds;
    private Point origin;
    private string? handle;
    private Matrix view;
    private double zoom = 1;
    private Vector pan;
    private bool fitPending;
    private bool panning, applyingGesture, disposed;
    private IPointer? activePointer;
    private WMTemplateEditorState? gestureEditor;
    private string? pendingNestedHit;
    private (Point Position, KeyModifiers Modifiers)? lastDragMove;
    private const double NestedTapDistance = 6, MaximumReleaseTravel = 64;
    private const double DesktopMinimumResizeDip = 8;
    private readonly Dictionary<int, (IPointer Pointer, Point Position)> touches = [];
    private ViewportGesture? pinch;
    public bool IsInteracting => activePointer is not null || touches.Count > 0 || keyboardEditor is not null;
    private double gestureFontSize;
    private double gestureTextInset;
    private Point rotationCenter;
    private double rotationPreviousAngle, rotationDelta;
    public bool MobileStyle { get; init; }
    public bool DesktopDesignerViewport
    {
        get;
        init
        {
            field = value;
            if (value) FocusAdorner = null;
        }
    }
    public bool AllowViewportPan { get; init; } = true;
    private long controlRevision = -1;
    private Dictionary<string, IWMControl> controls = new(StringComparer.Ordinal);

    public TemplateCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public WMTemplateEditorState? Editor
    {
        get => editor;
        set
        {
            if (ReferenceEquals(editor, value) || disposed && value is not null) return;
            CancelGesture();
            ReleaseResizePresentation();
            SetNativePresentation(null);
            if (editor is not null) editor.DetailedChanged -= EditorChanged;
            editor = value;
            if (editor is not null) editor.DetailedChanged += EditorChanged;
            if (DesktopDesignerViewport && editor is not null)
            {
                fitPending = true;
                InvalidateArrange();
            }
            controlRevision = -1; RefreshDesktopCursor(); InvalidateVisual();
        }
    }

    public void Present(WMNativeDesignFrame result, long? editorRevision = null)
    {
        if (disposed) return;
        if (frame is not null && (frame.CanvasWidth != result.Frame.CanvasWidth || frame.CanvasHeight != result.Frame.CanvasHeight)) CancelGesture();
        var surface = result.Surface;
        var next = new Bitmap(surface.ColorType == SkiaSharp.SKColorType.Bgra8888
                ? PixelFormat.Bgra8888 : PixelFormat.Rgba8888,
            surface.AlphaType == SkiaSharp.SKAlphaType.Premul ? AlphaFormat.Premul : AlphaFormat.Unpremul,
            surface.GetPixels(), new PixelSize(surface.Width, surface.Height), new Vector(96, 96), surface.RowBytes);
        if (resizePresentation is { AwaitingFrame: true }) ReleaseResizePresentation();
        if (ownsBitmap && !ReferenceEquals(bitmap, resizePresentation?.Bitmap)) bitmap?.Dispose();
        bitmap = next;
        ownsBitmap = true;
        SetNativePresentation(result.TakePresentation());
        presentedEditorRevision = editorRevision;
        SetFrame(result.Frame);
        previewLayout = null;
        FitInitialViewport(Bounds.Size);
        RefreshSnapGuides();
        RefreshDesktopCursor();
        InvalidateVisual();
    }

    /// <summary>Borrow the workspace's one decoded preview and its matching canonical layout.</summary>
    public void PresentPreview(Bitmap preview, WMTemplateLayoutSnapshot layout, long version)
    {
        if (disposed) return;
        if (frame is not null && (frame.CanvasWidth != layout.CanvasWidth || frame.CanvasHeight != layout.CanvasHeight)) CancelGesture();
        if (!ownsBitmap && ReferenceEquals(bitmap, preview) && ReferenceEquals(previewLayout, layout) && frame?.Revision == version) return;
        if (HoldsWorkspaceGesturePreview) CancelGesture();
        ReleaseResizePresentation();
        if (ownsBitmap) bitmap?.Dispose();
        bitmap = preview; ownsBitmap = false;
        SetNativePresentation(null);
        presentedEditorRevision = null;
        var layers = layout.Bounds.Select((bounds, index) => new WMDesignSceneLayer(
            bounds.ControlId, bounds.ParentId, bounds.ControlId, bounds.ControlType, index, bounds,
            new WMDesignSceneRect(bounds.X, bounds.Y, bounds.Width, bounds.Height), null,
            WMOverflow.Visible, bounds.IsVisible, bounds.IsLocked, WMDesignSceneCompositeMode.Normal,
            0, 0, "", version, null)).ToArray();
        SetFrame(new WMDesignSceneFrame(version, layout.CanvasWidth, layout.CanvasHeight,
            layout.ContentViewport, null, "", version, [], layers, true));
        previewLayout = layout;
        if (fitPending) InvalidateArrange();
        RefreshSnapGuides();
        RefreshDesktopCursor();
        InvalidateVisual();
    }

    public void ClearPreview()
    {
        CancelGesture(); ReleaseResizePresentation();
        SetNativePresentation(null);
        if (ownsBitmap) bitmap?.Dispose();
        bitmap = null; ownsBitmap = false; presentedEditorRevision = null;
        SetFrame(null); previewLayout = null; RefreshDesktopCursor(); InvalidateVisual();
    }

    private void SetFrame(WMDesignSceneFrame? next)
    {
        frame = next;
        desktopHitOrder = [];
        if (!DesktopDesignerViewport || MobileStyle || next is null) return;

        // The original overlays nest under their parents. A child's Z index
        // orders siblings within that branch; it cannot move the branch forward.
        var ids = next.Layers.Select(layer => layer.NodeId).ToHashSet(StringComparer.Ordinal);
        var siblings = next.Layers.Reverse().ToLookup(
            layer => layer.ParentId is { } parent && ids.Contains(parent) ? parent : null,
            StringComparer.Ordinal);
        var ordered = new List<WMDesignSceneLayer>(next.Layers.Count);
        AddBranch(null);
        desktopHitOrder = ordered;

        void AddBranch(string? parentId)
        {
            foreach (var layer in siblings[parentId])
            {
                AddBranch(layer.NodeId);
                ordered.Add(layer);
            }
        }
    }

    public const double MinimumZoom = .1;
    public const double MaximumZoom = 4;
    public double Zoom => zoom;
    public event Action<double>? ZoomChanged;

    public void SetZoom(double value)
    {
        if (disposed || !double.IsFinite(value)) return;
        var next = Math.Clamp(value, MinimumZoom, MaximumZoom);
        if (next.Equals(zoom)) return;
        CommitKeyboardMove(); CancelGesture(); SetZoomCore(next);
    }

    private void SetZoomCore(double value)
    {
        if (zoom.Equals(value)) return;
        zoom = value; RefreshDesktopCursor(); InvalidateVisual(); ZoomChanged?.Invoke(zoom);
    }

    public void Fit()
    {
        if (disposed) return;
        CommitKeyboardMove();
        CancelGesture();
        pan = default;
        if (DesktopDesignerViewport)
        {
            fitPending = true;
            FitInitialViewport(Bounds.Size);
        }
        else SetZoomCore(1);
        RefreshDesktopCursor();
        InvalidateVisual();
    }

    private void FitInitialViewport(Size viewport)
    {
        if (!fitPending || frame is not { CanvasWidth: > 0, CanvasHeight: > 0 } || viewport.Width <= 0 || viewport.Height <= 0) return;
        fitPending = false;
        pan = default;
        // WebView2's client dimensions are integral CSS pixels. The original fit
        // leaves 64 DIP across each axis and presents the result to three decimals.
        var width = Math.Max(1, Math.Floor(viewport.Width + .5) - 64);
        var height = Math.Max(1, Math.Floor(viewport.Height + .5) - 64);
        var scale = Math.Min(width / frame.CanvasWidth, height / frame.CanvasHeight);
        SetZoomCore(Math.Clamp(Math.Round(scale, 3), MinimumZoom, MaximumZoom));
    }

    public WMDesignSceneFrame? CurrentFrame => frame;
    public Matrix ViewTransform => ViewMatrix();

    public void CancelGesture()
    {
        var pointers = touches.Values.Select(item => item.Pointer).Append(activePointer).OfType<IPointer>().Distinct().ToArray();
        touches.Clear(); activePointer = null; pinch = null; panning = false; spacePanning = false; spacePressed = false;
        snapAltPressed = false;
        FinishKeyboardMove(false);
        FinishLayerGesture(false);
        foreach (var pointer in pointers)
            if (ReferenceEquals(pointer.Captured, this)) pointer.Capture(null);
        RefreshDesktopCursor();
        InvalidateVisual();
    }

    private void FinishLayerGesture(bool commit)
    {
        var owner = gestureEditor;
        var rotated = handle == "rotate";
        var preparedTranslation = handle is null
            && resizePresentation is { IsTransformGesture: true, DraftRevision: not null };
        EndSnapping();
        gestureEditor = null; gestureBounds = null; handle = null;
        nestedSideResize = null;
        pendingNestedHit = null; lastDragMove = null;
        if (UsesDesktopSelectionShadow && owner is not null) InvalidateVisual();
        var committed = false;
        if (owner?.IsTransactionActive == true)
        {
            if (commit)
            {
                ApplyDeferredFlowResize(owner);
                committed = owner.CommitTransaction(rotated ? WMTemplateChangeKind.Paint : WMTemplateChangeKind.None,
                    publishUnchangedAsCanceled: preparedTranslation);
            }
            else owner.CancelTransaction();
        }
        if (owner is not null) CompleteResizePresentation(committed, owner.CurrentRevision);
    }

    private void EditorChanged(WMTemplateChangeSet change)
    {
        if (!applyingGesture && keyboardEditor is not null)
        {
            if (change.IsSelectionOnly && Editor?.SelectedControlId != keyboardControlId) CommitKeyboardMove();
            else if (change.Phase is WMTemplateChangePhase.Commit or WMTemplateChangePhase.Cancel) FinishKeyboardMove(false);
        }
        if (!applyingGesture && (gestureEditor is not null || pendingNestedHit is not null)
            && (change.IsSelectionOnly || change.Phase is WMTemplateChangePhase.Commit or WMTemplateChangePhase.Cancel)) CancelGesture();
        RefreshDesktopCursor();
        InvalidateVisual();
    }

    private Matrix ViewMatrix()
    {
        if (frame is null) return Matrix.Identity;
        var scale = DesktopDesignerViewport ? zoom : Math.Max(.01, Math.Min((Bounds.Width - 2 * ViewportInset) / frame.CanvasWidth,
            (Bounds.Height - 2 * ViewportInset) / frame.CanvasHeight)) * zoom;
        return Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(
            (Bounds.Width - frame.CanvasWidth * scale) / 2 + pan.X,
            (Bounds.Height - frame.CanvasHeight * scale) / 2 + pan.Y);
    }

    public override void Render(DrawingContext context)
    {
        var viewport = new Rect(Bounds.Size);
        context.FillRectangle(StageBackground, viewport);
        if (desktopFocusVisible && IsFocused && IsEffectivelyEnabled && viewport.Width > 2 && viewport.Height > 2)
            context.DrawRectangle(null, desktopFocusOutline, viewport.Deflate(1));
        if (frame is null || bitmap is null) return;
        view = ViewMatrix();
        var surface = new Rect(0, 0, frame.CanvasWidth, frame.CanvasHeight);
        if (DesktopDesignerViewport)
            context.DrawRectangle(Brushes.White, null, surface.TransformToAABB(view), 0, 0, desktopPaperShadow);
        var selected = SelectionLayer();
        var showSelection = !HidesDesktopSelection && selected is not null && IsLayerVisible(selected);
        var held = resizePresentation;
        var source = held is null ? nativePresentation : held.LayerPresentation;
        var splitOverlay = UsesDesktopSelectionShadow && source is { HasLayersAboveSelection: true }
            && (showSelection || hoveredDesktopLayer is not null || snapGuides.Count > 0);
        var motion = held?.ArtworkTransform ?? Matrix.Identity;
        // Both steady and held backdrops sample the visible layers at viewport scale.
        var needsLayeredArtwork = splitOverlay || UsesDesktopSelectionShadow
            && source is ({ HasLayersBelowBase: true } or { HasBackdrop: true });
        var artwork = needsLayeredArtwork ? source?.PrepareArtwork() : motion != Matrix.Identity ? held?.Artwork : null;
        if (artwork is not null)
        {
            artwork.Draw(context, surface, view, held?.OriginalLayer.NodeId, motion, splitOverlay ? DrawOverlay : null);
            if (splitOverlay) return;
        }
        else using (context.PushTransform(view)) context.DrawImage(held?.Bitmap ?? bitmap, surface);
        DrawOverlay();

        void DrawOverlay()
        {
            if (UsesDesktopSelectionShadow && showSelection)
            {
                DrawDesktopHoveredLayers(context, selected!.NodeId);
                DrawDesktopSelection(context, selected);
            }
            else
            {
                DrawSnapGuides(context);
                DrawDesktopHoveredLayers(context, selected?.NodeId);
                if (showSelection) DrawSelection(context, selected!);
            }
        }
    }

    private Matrix World(WMDesignBounds b, bool roundOrigins = false, bool useOverlayBounds = false)
    {
        if (useOverlayBounds) b = DesktopOverlayBounds(b);
        // Moveable measures from integer CSS offsets. Tolerate the float error
        // from converting a layout percentage that lands exactly on a half pixel.
        const double midpointTolerance = 1e-9;
        var x = roundOrigins ? Math.Floor(b.X * zoom + .5 + midpointTolerance) / zoom : b.X;
        var y = roundOrigins ? Math.Floor(b.Y * zoom + .5 + midpointTolerance) / zoom : b.Y;
        var local = LayerLocalTransform(b, x, y);
        var scene = useOverlayBounds ? PresentationFrame : frame;
        var parent = scene?.Layers.FirstOrDefault(layer => layer.NodeId == b.ParentId);
        return parent is null ? local : local * World(parent.Bounds, roundOrigins, useOverlayBounds);
    }

    private IEnumerable<(string Name, Point Point)> Handles(WMDesignBounds b, bool includeRotation = true)
    {
        var control = Editor is null ? null : WMControlTree.Find(Editor.Draft, b.ControlId);
        IEnumerable<(string Name, Point Point)> resize = control is WMLine line
            ? line.Orientation == Watermark.Shared.Enums.Orientation.Horizontal
                ? [("w", new Point(0, b.Height / 2)), ("e", new Point(b.Width, b.Height / 2))]
                : [("n", new Point(b.Width / 2, 0)), ("s", new Point(b.Width / 2, b.Height))]
            : [("nw", new Point(0, 0)), ("ne", new Point(b.Width, 0)),
            ("sw", new Point(0, b.Height)), ("se", new Point(b.Width, b.Height)),
            ("w", new Point(0, b.Height / 2)), ("e", new Point(b.Width, b.Height / 2)),
            ("n", new Point(b.Width / 2, 0)), ("s", new Point(b.Width / 2, b.Height))];
        if (control is WMText) resize = resize.Where(point => point.Name is not "n" and not "s");
        return includeRotation && control?.Style.Position == WMPosition.Absolute ? resize.Append(("rotate", RotationPoint(b))) : resize;
    }

    private IWMControl? LiveControl(string id)
    {
        if (Editor is null) return null;
        if (controlRevision != Editor.CurrentRevision)
        {
            controls = WMControlTree.Flatten(Editor.Draft).ToDictionary(node => node.ID, StringComparer.Ordinal);
            controlRevision = Editor.CurrentRevision;
        }
        return controls.GetValueOrDefault(id);
    }
    private bool IsLocked(WMDesignSceneLayer layer)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (visited.Add(layer.NodeId))
        {
            if (LiveControl(layer.NodeId)?.IsLocked ?? layer.IsLocked) return true;
            if (layer.ParentId is not { } parentId || frame?.Layers.FirstOrDefault(parent => parent.NodeId == parentId) is not { } parent) break;
            layer = parent;
        }
        return false;
    }
    private bool IsLayerVisible(WMDesignSceneLayer layer)
    {
        if (!layer.IsVisible || LiveControl(layer.NodeId)?.Enabled == false) return false;
        var parentId = layer.ParentId; var visited = new HashSet<string>(StringComparer.Ordinal);
        while (parentId is not null && visited.Add(parentId))
        {
            if (LiveControl(parentId)?.Enabled == false) return false;
            parentId = frame?.Layers.FirstOrDefault(parent => parent.NodeId == parentId)?.ParentId;
        }
        return true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var inheritFocusOutline = inheritDesktopOutlineOnPress;
        inheritDesktopOutlineOnPress = false;
        base.OnPointerPressed(e);
        if (disposed || !IsEffectivelyEnabled || frame is null || Editor is null || resizePresentation is { AwaitingFrame: true }) return;
        CommitKeyboardMove();
        var point = e.GetPosition(this);
        if (e.Pointer.Type == PointerType.Touch)
        {
            e.PreventGestureRecognition(); e.Handled = true;
            if (touches.ContainsKey(e.Pointer.Id) || touches.Count >= 2 || activePointer is { Type: not PointerType.Touch }
                || Editor.IsTransactionActive && gestureEditor is null) return;
            touches[e.Pointer.Id] = (e.Pointer, point);
            cursorPosition = null;
            RefreshDesktopCursor();
            e.Pointer.Capture(this);
            if (touches.Count == 2)
            {
                // Match the original mobile designer: a second finger switches to
                // viewport manipulation and rolls back the unfinished layer drag.
                var expectedEditor = Editor;
                FinishLayerGesture(false); activePointer = null; panning = false;
                if (disposed || !IsEffectivelyEnabled || touches.Count != 2 || !ReferenceEquals(Editor, expectedEditor)) return;
                var points = touches.Values.Select(item => item.Position).ToArray();
                pinch = new(zoom, pan, Midpoint(points[0], points[1]),
                    Math.Max(1, ((Vector)(points[1] - points[0])).Length));
                return;
            }
        }
        else
        {
            if (activePointer is not null || touches.Count > 0 || Editor.IsTransactionActive) return;
            var properties = e.GetCurrentPoint(this).Properties;
            if (!properties.IsLeftButtonPressed && (!AllowViewportPan || !properties.IsMiddleButtonPressed)) return;
            if (AllowViewportPan && (properties.IsMiddleButtonPressed || spacePressed && properties.IsLeftButtonPressed))
            {
                Focus();
                activePointer = e.Pointer; origin = point; panning = true;
                spacePanning = !properties.IsMiddleButtonPressed;
                e.Pointer.Capture(this); TrackDesktopCursor(e); e.Handled = true; return;
            }
        }
        Focus();
        if (disposed || Editor is null || frame is null) return;
        e.Pointer.Capture(this); StartLayerGesture(e.Pointer, point, inheritFocusOutline); TrackDesktopCursor(e); e.Handled = true;
    }

    private void StartLayerGesture(IPointer pointer, Point point, bool inheritFocusOutline)
    {
        if (Editor is null || frame is null) return;
        var expectedEditor = Editor; var expectedFrame = frame;
        view = ViewMatrix(); origin = point; activePointer = pointer;
        var selected = frame.Layers.FirstOrDefault(layer => layer.NodeId == Editor.SelectedControlId);
        handle = selected is not null && IsLayerVisible(selected) && !IsLocked(selected)
            ? HitHandle(selected.Bounds, point, pointer.Type == PointerType.Touch) : null;
        var hit = handle is not null ? selected : HitLayer(point, pointer.Type == PointerType.Touch);
        // The original layer overlay requests focus before the click's default
        // action. A keyboard-visible focus or the opening dialog's focus carries over.
        if (inheritFocusOutline && handle is null && hit is not null) SetDesktopFocusVisible(true);
        if (DesktopDesignerViewport && handle is null && selected is not null && hit is not null
            && IsLayerVisible(selected) && IsSceneDescendant(hit, selected.NodeId))
        {
            // A child can cover the whole selected container. Keep the parent
            // selected until this becomes a drag or the pointer releases as a tap.
            pendingNestedHit = hit.NodeId;
            return;
        }
        Editor.Select(hit?.NodeId); InvalidateVisual();
        if (disposed || !IsEffectivelyEnabled || !ReferenceEquals(Editor, expectedEditor)
            || !ReferenceEquals(frame, expectedFrame) || !ReferenceEquals(activePointer, pointer)) { CancelGesture(); return; }
        if (hit is null) { panning = pointer.Type == PointerType.Touch; return; }
        BeginLayerGesture(hit);
    }

    private bool IsSceneDescendant(WMDesignSceneLayer layer, string ancestorId)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { layer.NodeId };
        var parentId = layer.ParentId;
        while (parentId is not null && visited.Add(parentId))
        {
            if (parentId == ancestorId) return true;
            parentId = frame?.Layers.FirstOrDefault(parent => parent.NodeId == parentId)?.ParentId;
        }
        return false;
    }

    private void BeginLayerGesture(WMDesignSceneLayer hit)
    {
        if (Editor is not { IsTransactionActive: false } owner || frame is null || IsLocked(hit)) return;
        gestureBounds = hit.Bounds;
        if (UsesDesktopSelectionShadow) InvalidateVisual();
        var control = LiveControl(hit.NodeId);
        var text = control as WMText;
        if (DesktopDesignerViewport && !MobileStyle && activePointer is { Type: not PointerType.Touch } && handle?.Length == 1
            && control is (WMContainer or WMLogo) && control.Style.Position == WMPosition.Absolute
            && hit.Bounds.ParentId is not null)
        {
            var startsOutsideParent = !MacCanvasResize.StartsInsideParent(hit.Bounds);
            nestedSideResize = new NestedSideResize(startsOutsideParent);
        }
        gestureFontSize = text?.FontSize ?? 0;
        gestureTextInset = text is { EnableBorder: true }
            ? 2d * (text.BorderWidth + text.BorderPadding) * frame.CanvasWidth / 1080d : 0;
        gestureEditor = owner; applyingGesture = true;
        try
        {
            BeginSnapping(hit.Bounds);
            BeginGesturePresentation(hit);
            if (handle == "rotate")
            {
                var bounds = DesktopOverlayBounds(hit.Bounds);
                var center = new Point(bounds.Width / 2, bounds.Height / 2);
                var desktopRotation = DesktopDesignerViewport && !MobileStyle;
                var pointer = origin;
                if (desktopRotation)
                    rotationCenter = center.Transform(World(bounds, roundOrigins: true, useOverlayBounds: true) * ViewMatrix());
                else
                {
                    var transform = bounds.Transform;
                    rotationCenter = new Point(bounds.X + center.X + transform.OffsetXPercent * bounds.ParentWidth / 100,
                        bounds.Y + center.Y + transform.OffsetYPercent * bounds.ParentHeight / 100);
                    pointer = pointer.Transform(gestureParentView.Invert());
                }
                var radial = pointer - rotationCenter;
                rotationPreviousAngle = Math.Atan2(radial.Y, radial.X); rotationDelta = 0;
            }
            owner.BeginTransaction(handle is null ? "移动图层" : handle == "rotate" ? "旋转图层" : "调整尺寸",
                handle is null or "rotate" ? WMTemplateChangeKind.Geometry : WMTemplateChangeKind.Layout, [hit.NodeId]);
        }
        finally { applyingGesture = false; }
    }

    private WMDesignSceneLayer? HitLayer(Point point, bool touch) =>
        (DesktopDesignerViewport && !MobileStyle ? resizePresentation?.HitOrder ?? desktopHitOrder : frame?.Layers.Reverse())
        ?.FirstOrDefault(layer => IsLayerVisible(layer) && Hit(layer.Bounds, point, touch));

    private bool Hit(WMDesignBounds bounds, Point point, bool touch)
    {
        bounds = DesktopOverlayBounds(bounds);
        var matrix = World(bounds, useOverlayBounds: true) * view;
        if (!matrix.TryInvert(out var inverse)) return false;
        var line = LiveControl(bounds.ControlId) as WMLine;
        var minimum = touch ? 44 : line is not null ? 20 : 0;
        if (minimum == 0)
        {
            var minimumLength = DesktopDesignerViewport && !MobileStyle ? 0 : 6;
            return new Rect(0, 0, Math.Max(minimumLength, bounds.Width), Math.Max(minimumLength, bounds.Height))
                .Contains(point.Transform(inverse));
        }
        var width = Math.Max(bounds.Width, minimum / Math.Max(.001, new Vector(matrix.M11, matrix.M12).Length));
        var height = Math.Max(bounds.Height, minimum / Math.Max(.001, new Vector(matrix.M21, matrix.M22).Length));
        if (DesktopDesignerViewport && !MobileStyle && !touch && line is not null)
        {
            // The transparent line target is wider across the stroke only.
            if (line.Orientation == Watermark.Shared.Enums.Orientation.Horizontal) width = bounds.Width;
            else height = bounds.Height;
        }
        return new Rect((bounds.Width - width) / 2, (bounds.Height - height) / 2, width, height).Contains(point.Transform(inverse));
    }

    private static Point Midpoint(Point first, Point second) => new((first.X + second.X) / 2, (first.Y + second.Y) / 2);
    private void UpdateViewportGesture()
    {
        if (pinch is not { } initial || touches.Count != 2) return;
        var points = touches.Values.Select(item => item.Position).ToArray();
        var midpoint = Midpoint(points[0], points[1]);
        var next = Math.Clamp(initial.Zoom * Math.Max(1, ((Vector)(points[1] - points[0])).Length) / initial.Distance, MinimumZoom, MaximumZoom);
        var factor = next / initial.Zoom; var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        pan = initial.Pan * factor + (Vector)(center - initial.Midpoint) * (factor - 1) + (Vector)(midpoint - initial.Midpoint);
        SetZoomCore(next); InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (disposed || !IsEffectivelyEnabled) return;
        TrackDesktopCursor(e);
        var point = e.GetPosition(this);
        if (touches.TryGetValue(e.Pointer.Id, out var touch))
        {
            touches[e.Pointer.Id] = (touch.Pointer, point);
            if (pinch is not null) { UpdateViewportGesture(); e.Handled = true; return; }
        }
        if (!ReferenceEquals(activePointer, e.Pointer)) return;
        if (panning)
        {
            pan += point - origin;
            origin = point;
            InvalidateVisual(); e.Handled = true;
            return;
        }
        if (pendingNestedHit is not null)
        {
            e.Handled = true;
            if (gestureEditor is null)
            {
                if (((Vector)(point - origin)).Length < NestedTapDistance
                    || frame?.Layers.FirstOrDefault(layer => layer.NodeId == Editor?.SelectedControlId) is not { } target
                    || !IsLayerVisible(target)) return;
                BeginLayerGesture(target);
            }
        }
        if (gestureBounds is null) return;
        // A move at the press position must leave snapping and constraints idle.
        if (!DesktopDesignerViewport || lastDragMove is not null || point != origin)
        {
            var modifiers = e.KeyModifiers;
            if (DesktopDesignerViewport)
            {
                // Moveable keeps the regular grip shadow once the pointer travels.
                if (lastDragMove is null && hoveredDesktopGrip is not null) InvalidateVisual();
                // Translation uses the Shift state of the last distinct position. Alt can still refresh the guides.
                if (!MobileStyle && e.Pointer.Type != PointerType.Touch && handle is null
                    && lastDragMove is { } last && last.Position == point)
                    modifiers = (modifiers & ~KeyModifiers.Shift) | (last.Modifiers & KeyModifiers.Shift);
                lastDragMove = (point, modifiers);
            }
            UpdateLayerGesture(point, modifiers);
            e.Handled = true;
        }
        if (DesktopDesignerViewport && !MobileStyle && e.Pointer.Type != PointerType.Touch
            && e.GetCurrentPoint(this).Properties is
            {
                IsLeftButtonPressed: false, IsMiddleButtonPressed: false, IsRightButtonPressed: false,
                IsXButton1Pressed: false, IsXButton2Pressed: false, IsBarrelButtonPressed: false
            })
        {
            // Moveable consumes the first unbuttoned move, then settles the gesture.
            FinishActiveLayerPointer(e.Pointer.Type, point, e.KeyModifiers);
            if (ReferenceEquals(e.Pointer.Captured, this)) e.Pointer.Capture(null);
            TrackDesktopCursor(e);
            e.Handled = true;
        }
    }

    private void UpdateLayerGesture(Point point, KeyModifiers modifiers)
    {
        if (gestureBounds is not { } b || Editor is not { } owner) return;
        var control = WMControlTree.Find(owner.Draft, b.ControlId);
        if (control is null) return;
        var move = (point, modifiers, CanSnap);
        if (nestedSideResize?.LastMove == move) return;
        var inverse = gestureParentView.Invert();
        var delta = point.Transform(inverse) - origin.Transform(inverse);
        // A parent dragged through its child follows the original raw pointer displacement.
        if (handle is null && pendingNestedHit is null)
        {
            if (modifiers.HasFlag(KeyModifiers.Shift))
                delta = new Point(Math.Floor(delta.X / 10 + .5) * 10, Math.Floor(delta.Y / 10 + .5) * 10);
            delta = SnapTranslation(b, delta, modifiers.HasFlag(KeyModifiers.Alt));
        }
        var t = b.Transform;
        var rotation = t.Rotation;
        if (handle == "rotate")
        {
            var pointer = DesktopDesignerViewport && !MobileStyle ? point : point.Transform(inverse);
            var radial = pointer - rotationCenter;
            if (((Vector)radial).Length < .000001) return;
            var angle = Math.Atan2(radial.Y, radial.X); var difference = angle - rotationPreviousAngle;
            if (difference > Math.PI) difference -= Math.Tau;
            else if (difference < -Math.PI) difference += Math.Tau;
            rotationDelta += difference * 180 / Math.PI; rotationPreviousAngle = angle;
            rotation += rotationDelta;
            if (modifiers.HasFlag(KeyModifiers.Shift)) rotation = Math.Floor(rotation / 15 + .5) * 15;
        }
        var interaction = new MacCanvasInteraction(b.ControlId, handle is null ? "drag" : handle == "rotate" ? "rotate" : "resize",
            t.OffsetXPercent + delta.X / b.ParentWidth * 100,
            t.OffsetYPercent + delta.Y / b.ParentHeight * 100, t.ScaleX, t.ScaleY, rotation);
        var resizeViewportScale = DesktopDesignerViewport && !MobileStyle && activePointer is { Type: not PointerType.Touch }
            ? zoom : 0;
        if (resizePresentation is { DeferLayout: true } borrowed && handle is { } resizeHandle)
        {
            var (resize, _) = ResolveResize(resizeHandle);
            var resized = PreviewBoxResize(b, resize, inverse, resizeViewportScale, constrainPosition: false, out _);
            UpdateLayerResizePresentation(borrowed, resized);
            borrowed.DeferredResize = resize with { Width = resized.Width, Height = resized.Height,
                CenterDeltaX = resized.X - b.X + (resized.Width - b.Width) / 2,
                CenterDeltaY = resized.Y - b.Y + (resized.Height - b.Height) / 2 };
            ShowSnapGuides(Rectangle(resized, World(resized, useOverlayBounds: true) * view), feedback: true);
            InvalidateVisual();
            return;
        }
        var beforeRevision = owner.CurrentRevision;
        applyingGesture = true;
        try { owner.Mutate(handle is null ? "移动图层" : handle == "rotate" ? "旋转图层" : "调整尺寸", () =>
        {
            if (handle == "rotate")
                MacCanvasTransform.Apply(control, MacCanvasBoundary.ConstrainTransform(b, interaction with
                { OffsetXPercent = t.OffsetXPercent, OffsetYPercent = t.OffsetYPercent }));
            else if (handle is null)
            {
                if (control.Style.Position == WMPosition.Absolute)
                    MacCanvasTransform.Apply(control, MacCanvasBoundary.ConstrainTransform(b, interaction));
                else
                    MacCanvasTransform.ApplyFlow(control, MacCanvasBoundary.ConstrainFlowDrag(b, interaction));
            }
            else
            {
                var (resize, originAdjustment) = ResolveResize(handle);
                // Resolve the layout from pointer-down dimensions and this gesture's measured edge corrections.
                if (control is WMText resizedText) resizedText.FontSize = gestureFontSize;
                double? textCornerInset = DesktopDesignerViewport && control is WMText && handle.Length == 2
                    ? gestureTextInset : null;
                var absolute = control.Style.Position == WMPosition.Absolute;
                WMDesignBounds? boxPreview = null;
                (double X, double Y)? projectedOrigin = null;
                var commitsProjectedOrigin = absolute && b.ParentId is not null;
                var steppedLogo = control is WMLogo && (!resize.KeepAspectRatio || handle.Length == 1);
                if (resizeViewportScale > 0 && (control is WMContainer || steppedLogo)
                    && (resizePresentation is not null || commitsProjectedOrigin))
                {
                    boxPreview = PreviewBoxResize(b, resize, inverse, resizeViewportScale, absolute, out var projected, originAdjustment);
                    if (commitsProjectedOrigin && projected)
                        projectedOrigin = (boxPreview.X, boxPreview.Y);
                    if (nestedSideResize is { } side)
                    {
                        var request = MacCanvasResize.GetSteppedSideRequest(b, resize, resizeViewportScale, DesktopMinimumResizeDip);
                        // The next request uses the difference between Moveable's unprojected drag
                        // origin and the proxy's displayed translation.
                        side.OriginAdjustment += new Vector(request.OriginX - (boxPreview.X - b.X),
                            request.OriginY - (boxPreview.Y - b.Y));
                        side.LastMove = move;
                    }
                }
                // The live box can shrink on both axes when the child starts outside its parent.
                // The handle still writes only its own dimension, using the live box's origin.
                var applied = nestedSideResize is { StartsOutsideParent: true } && boxPreview is { } outsidePreview
                    ? MacCanvasResize.Apply(control, b, resize with
                    {
                        Width = outsidePreview.Width, Height = outsidePreview.Height,
                        CenterDeltaX = outsidePreview.X - b.X + (outsidePreview.Width - b.Width) / 2,
                        CenterDeltaY = outsidePreview.Y - b.Y + (outsidePreview.Height - b.Height) / 2
                    })
                    : MacCanvasResize.Apply(control, b, resize,
                        textCornerInset, normalizeParentLimit: DesktopDesignerViewport, resizeViewportScale, projectedOrigin);
                var resized = b with { X = b.X + applied.CenterDeltaX - (applied.Width - b.Width) / 2,
                    Y = b.Y + applied.CenterDeltaY - (applied.Height - b.Height) / 2, Width = applied.Width, Height = applied.Height, Transform = control.Style.Transform };
                if (resizePresentation is { } leaf && control is WMText or WMLogo or WMLine)
                {
                    if (control is WMLine)
                    {
                        // The viewport proxy follows the handle step while the persisted dimensions
                        // use the control's canonical resize rules.
                        resized = MacCanvasResize.PreviewSteppedResize(b, resize, resizeViewportScale,
                            DesktopMinimumResizeDip, constrainPosition: absolute, stepBothAxes: false);
                    }
                    UpdateLayerResizePresentation(leaf, boxPreview ?? resized);
                    resized = leaf.Selection.Bounds;
                }
                else if (resizePresentation is { } held && boxPreview is { } preview)
                {
                    UpdateLayerResizePresentation(held, preview);
                    resized = preview;
                }
                ShowSnapGuides(Rectangle(resized, World(resized, useOverlayBounds: resizePresentation is not null) * view), feedback: false);
            }
        }, handle is null or "rotate" ? WMTemplateChangeKind.Geometry : WMTemplateChangeKind.Layout, [b.ControlId]); }
        finally { applyingGesture = false; }
        if (resizePresentation is { } presentation && owner.CurrentRevision != beforeRevision)
        {
            presentation.DraftRevision = owner.CurrentRevision;
            if (handle is null or "rotate")
            {
                UpdateLayerTransformPresentation(presentation, b with { Transform = control.Style.Transform });
                InvalidateVisual();
            }
        }
        if (handle is null && pendingNestedHit is null)
            ShowSnapGuides(Rectangle(b with { Transform = control.Style.Transform }, World(b with { Transform = control.Style.Transform }) * view), feedback: true);
        else if (handle != "rotate" && snapGuides.Count > 0) ShowSnapGuides(snapGuides[0].Moving, feedback: true);

        (MacCanvasInteraction Resize, (double X, double Y)? OriginAdjustment) ResolveResize(string direction)
        {
            var directionX = direction.Contains('w') ? -1 : direction.Contains('e') ? 1 : 0;
            var directionY = direction.Contains('n') ? -1 : direction.Contains('s') ? 1 : 0;
            var (width, height, ratio) = ResizeDimensions(b, control, delta, directionX, directionY,
                modifiers.HasFlag(KeyModifiers.Alt), interaction with { Handle = direction }, resizeViewportScale, out var originAdjustment);
            var centerDelta = Matrix.CreateRotation(t.Rotation * Math.PI / 180).Transform(new Point(
                directionX * (width - b.Width) * t.ScaleX / 2,
                directionY * (height - b.Height) * t.ScaleY / 2));
            return (interaction with
            {
                Width = width, Height = height, Handle = direction,
                CenterDeltaX = centerDelta.X, CenterDeltaY = centerDelta.Y,
                KeepAspectRatio = owner.IsLogoAspectRatioLocked(b.ControlId), ResizeRatio = ratio
            }, originAdjustment);
        }
    }

    private (double Width, double Height, double Ratio) ResizeDimensions(
        WMDesignBounds bounds, IWMControl control, Point delta, int directionX, int directionY, bool alt,
        MacCanvasInteraction interaction, double resizeViewportScale, out (double X, double Y)? originAdjustment)
    {
        var sideResize = nestedSideResize;
        originAdjustment = sideResize is null ? null : (sideResize.OriginAdjustment.X, sideResize.OriginAdjustment.Y);
        var snapAfterResize = CanSnap && !alt;
        var corner = directionX != 0 && directionY != 0;
        var textCorner = corner && control is WMText;
        if (DesktopDesignerViewport && textCorner)
        {
            var result = DesktopTextCornerDimensions(bounds, delta, directionX, directionY);
            // Guide proximity can be displayed, but the text ratio follows pointer travel.
            SnapResize(bounds, result.Width, result.Height, default, true, gestureTextInset, snapAfterResize, attract: false);
            return result;
        }

        var transform = bounds.Transform;
        var localDelta = Matrix.CreateRotation(-transform.Rotation * Math.PI / 180).Transform(delta);
        var dx = localDelta.X / Math.Max(.1, transform.ScaleX);
        var dy = localDelta.Y / Math.Max(.1, transform.ScaleY);
        var lockedLogoCorner = corner && control is WMLogo && Editor!.IsLogoAspectRatioLocked(bounds.ControlId);
        var ratioLocked = textCorner || lockedLogoCorner;
        var minimum = DesktopDesignerViewport ? DesktopMinimumResizeDip / zoom : 1;
        var minimumSize = new Size(minimum, minimum);
        if (DesktopDesignerViewport && lockedLogoCorner)
        {
            // A locked corner must keep both layout axes above the viewport minimum.
            var scale = minimum / Math.Max(.01, Math.Min(bounds.Width, bounds.Height));
            minimumSize = new Size(bounds.Width * scale, bounds.Height * scale);
        }
        var includePerpendicularAxis = sideResize is { StartsOutsideParent: true };
        var width = directionX == 0 && !includePerpendicularAxis ? bounds.Width : Math.Max(minimumSize.Width,
            bounds.Width + directionX * dx + (sideResize?.SizeAdjustment.X ?? 0));
        var height = directionY == 0 && !includePerpendicularAxis ? bounds.Height : Math.Max(minimumSize.Height,
            bounds.Height + directionY * dy + (sideResize?.SizeAdjustment.Y ?? 0));
        var inset = control is WMText ? gestureTextInset : 0;
        var contentWidth = Math.Max(.01, bounds.Width - inset);
        var contentHeight = Math.Max(.01, bounds.Height - inset);
        if (ratioLocked)
        {
            var ratio = GreaterResizeRatio(Math.Max(.01, width - inset) / contentWidth, Math.Max(.01, height - inset) / contentHeight);
            width = (bounds.Width - inset) * ratio + inset;
            height = (bounds.Height - inset) * ratio + inset;
        }
        var requestedWidth = width;
        var requestedHeight = height;
        var steppedLine = SnappingEnabled && resizeViewportScale > 0 && control is WMLine;
        var snapLineEndpoint = steppedLine && control.Style.Position == WMPosition.Absolute;
        // Moveable resolves the first request using the previous resize callback's
        // guide setting. The current Alt state applies to layout feedback.
        var snapBeforeResize = sideResize is null ? snapAfterResize : HasSnapContext && !sideResize.PreviousMoveUsedAlt;
        (width, height) = SnapResize(bounds, width, height, minimumSize, ratioLocked, inset, snapBeforeResize, desktopLine: snapLineEndpoint);
        if (sideResize is not null)
        {
            sideResize.PreviousMoveUsedAlt = alt || snapAltPressed;
            if (!snapAfterResize && snapBeforeResize)
            {
                snapStep = null;
                ClearSnapGuides();
            }
        }
        if (steppedLine)
        {
            // The viewport size advances in whole DIPs during both free and
            // guided resize. Cross-axis movement keeps a stationary length.
            if (directionX != 0) width = StepLength(width, bounds.Width);
            if (directionY != 0) height = StepLength(height, bounds.Height);
        }
        if (resizeViewportScale > 0 && corner && bounds.ParentId is not null
            && control is WMContainer { Style.Position: WMPosition.Absolute }
            && MacCanvasResize.FindSteppedCornerCorrection(bounds, interaction with { Width = width, Height = height },
                resizeViewportScale) is { } correction)
        {
            // Feed the layout correction back into the pointer request before
            // reapplying the same guides. Rendering uses only the final sizes.
            (width, height) = SnapResize(bounds, Math.Max(minimumSize.Width, requestedWidth + correction.Width),
                Math.Max(minimumSize.Height, requestedHeight + correction.Height), minimumSize, ratioLocked, inset, snapAfterResize);
        }
        else if (resizeViewportScale > 0 && sideResize is not null
            && MacCanvasResize.FindSteppedSideCorrection(bounds, interaction with { Width = width, Height = height },
                resizeViewportScale, DesktopMinimumResizeDip, includePerpendicularAxis) is { } side)
        {
            (width, height) = SnapResize(bounds, Math.Max(minimumSize.Width, requestedWidth + side.Width),
                Math.Max(minimumSize.Height, requestedHeight + side.Height), minimumSize, ratioLocked, inset, snapAfterResize);
            sideResize.SizeAdjustment += new Vector(side.Width, side.Height);
            sideResize.OriginAdjustment += new Vector(side.OriginX, side.OriginY);
            originAdjustment = (sideResize.OriginAdjustment.X, sideResize.OriginAdjustment.Y);
        }
        return (width, height, GreaterResizeRatio((width - inset) / contentWidth, (height - inset) / contentHeight));

        double StepLength(double length, double initial) => Math.Abs(length - initial) * resizeViewportScale <= .000001
            ? initial
            : Math.Max(minimum, Math.Floor(length * resizeViewportScale + .5 + 1e-9) / resizeViewportScale);
    }

    private (double Width, double Height, double Ratio) DesktopTextCornerDimensions(WMDesignBounds bounds, Point delta, int directionX, int directionY)
    {
        const double epsilon = .000001;
        var inset = Math.Min(Math.Max(0, gestureTextInset), Math.Max(0, Math.Min(bounds.Width, bounds.Height) - epsilon));
        var contentWidth = Math.Max(epsilon, bounds.Width - inset);
        var contentHeight = Math.Max(epsilon, bounds.Height - inset);
        var transform = bounds.Transform;
        var diagonal = Matrix.CreateRotation(transform.Rotation * Math.PI / 180).Transform(new Point(
            directionX * contentWidth * transform.ScaleX, directionY * contentHeight * transform.ScaleY));
        var direction = Math.Sign(delta.X * diagonal.X + delta.Y * diagonal.Y);
        var ratio = 1 + direction * ((Vector)delta).Length / Math.Max(epsilon, ((Vector)diagonal).Length);
        if (gestureFontSize > 0) ratio = Math.Clamp(ratio, .1 / gestureFontSize, 25 / gestureFontSize);
        ratio = Math.Max(epsilon, ratio);
        return (contentWidth * ratio + inset, contentHeight * ratio + inset, ratio);
    }

    private static double GreaterResizeRatio(double x, double y) => Math.Abs(x - 1) > Math.Abs(y - 1) ? x : y;

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var removed = touches.Remove(e.Pointer.Id);
        if (!removed && !ReferenceEquals(activePointer, e.Pointer)) return;
        if (pinch is not null)
        {
            pinch = null;
            // The surviving finger continues panning the viewport; it must never
            // start a fresh object drag or jump when the other finger lifts.
            if (touches.Count == 1)
            {
                var remaining = touches.Values.Single();
                activePointer = remaining.Pointer; origin = remaining.Position; panning = true;
            }
        }
        else if (ReferenceEquals(activePointer, e.Pointer))
            FinishActiveLayerPointer(e.Pointer.Type, e.GetPosition(this), e.KeyModifiers);
        if (ReferenceEquals(e.Pointer.Captured, this)) e.Pointer.Capture(null);
        TrackDesktopCursor(e);
        e.Handled = true;
    }

    private void FinishActiveLayerPointer(PointerType pointerType, Point point, KeyModifiers modifiers)
    {
        activePointer = null; panning = false;
        if (pendingNestedHit is { } child && ((Vector)(point - origin)).Length < NestedTapDistance)
        {
            var owner = Editor;
            FinishLayerGesture(false);
            if (ReferenceEquals(Editor, owner) && frame?.Layers.FirstOrDefault(layer => layer.NodeId == child) is { } layer
                && IsLayerVisible(layer)) owner?.Select(child);
            return;
        }
        if (DesktopDesignerViewport && gestureBounds is not null && handle is null)
        {
            // Only reject a release jump when there is a previously observed move.
            var useRelease = lastDragMove?.Position is { } last
                ? last != point && ((Vector)(point - last)).Length <= MaximumReleaseTravel
                : pointerType != PointerType.Touch && point != origin;
            if (useRelease) UpdateLayerGesture(point, modifiers);
        }
        FinishLayerGesture(true);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!ReferenceEquals(activePointer, e.Pointer) && !touches.ContainsKey(e.Pointer.Id)) return;
        if (!DesktopDesignerViewport || MobileStyle || e.Pointer.Type == PointerType.Touch || disposed
            || !IsEffectivelyEnabled || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } window
            || gestureEditor?.IsTransactionActive != true || lastDragMove?.Position is not { } last)
        {
            CancelGesture();
            return;
        }

        // Avalonia's capture-loss event has no coordinates. WebView2 carries the ending mouse position.
        var point = last;
        var modifiers = KeyModifiers.None;
        if (e.Pointer.Type == PointerType.Mouse
            && window.TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: not 0 }
            && Win32Cursor.TryGetScreenPosition(out var screen))
        {
            modifiers = Win32Cursor.GetDragModifiers();
            var cursor = this.PointToClient(screen);
            if (((Vector)(cursor - last)).Length <= MaximumReleaseTravel) point = cursor;
        }
        // Moveable can process the final resize or rotation move before settling capture loss.
        if (handle is not null && point != last) UpdateLayerGesture(point, modifiers);
        FinishActiveLayerPointer(e.Pointer.Type, point, modifiers);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var arranged = base.ArrangeOverride(finalSize);
        FitInitialViewport(arranged);
        return arranged;
    }
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        CancelGesture();
        base.OnSizeChanged(e);
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SnappingEnabledProperty && !SnappingEnabled) ClearSnapGuides();
        if (change.Property == IsEffectivelyEnabledProperty && !IsEffectivelyEnabled || change.Property == ViewportInsetProperty) CancelGesture();
        if (change.Property == IsEffectivelyEnabledProperty && IsEffectivelyEnabled) RefreshDesktopCursor();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (disposed || !IsEffectivelyEnabled || IsInteracting || e.Delta == default) return;
        if (DesktopDesignerViewport)
        {
            // One Windows wheel notch is 100 CSS pixels in the original host.
            var delta = e.Delta * 100;
            if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
                SetZoom(Math.Round(zoom * Math.Pow(1.0018, delta.Y), 3));
            else if (AllowViewportPan)
            {
                pan += delta;
                TrackDesktopCursor(e);
                InvalidateVisual();
            }
        }
        else if (e.Delta.Y != 0) SetZoom(zoom * (e.Delta.Y > 0 ? 1.1 : 1 / 1.1));
        else return;
        e.Handled = true;
    }

    public void Dispose()
    {
        if (disposed) return; disposed = true;
        ClearPreview(); Editor = null; controls.Clear();
        foreach (var cursor in desktopCursors.Values) cursor.Dispose();
        desktopCursors.Clear();
        desktopHandCursors.Dispose();
    }
    private sealed record ViewportGesture(double Zoom, Vector Pan, Point Midpoint, double Distance);
}
