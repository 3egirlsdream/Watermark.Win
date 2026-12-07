using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Threading;
using SkiaSharp;
using Watermark.Razor.Components.Compatibility;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private readonly Dictionary<string, int> collageFrameNumbers = new(StringComparer.Ordinal);

    public bool CollagePhotoPreview { get; set; }
    public event Action<string>? PickCollagePhotoRequested;

    private sealed record PhotoPan(WMPosterAssetSlot Slot, WMCropTransformPlan Plan, Matrix Inverse,
        SKRect Viewport, SKRect Fitted, WMContainedPhotoView Contained);
    private PhotoPan? photoPan;
    private bool photoPanMoved, movingFromGrip;
    private readonly DispatcherTimer wheelTimer = new() { Interval = TimeSpan.FromMilliseconds(230) };
    private bool wheelZoom;
    private bool IsCollage => Editor?.Draft.PosterManifest.Kind == WMTemplateKind.Collage;

    private static readonly Geometry moveIcon = StreamGeometry.Parse(WmPhosphorIconPaths.Get("arrows-out-cardinal"));
    private static readonly Geometry emptyFrameIcon = StreamGeometry.Parse(WmPhosphorIconPaths.Get("frame-corners"));
    private static readonly Pen rulerBorderPen = new(StudioTheme.Border, 1);
    private static readonly Pen rulerMajorTickPen = new(new SolidColorBrush(global::Avalonia.Media.Color.Parse("#94A3B8")), 1);
    private static readonly Pen rulerMinorTickPen = new(new SolidColorBrush(global::Avalonia.Media.Color.Parse("#CBD5E1")), 1);
    private static readonly IBrush rulerLabelBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#64748B"));

    private bool ShowsMoveGrip(WMDesignBounds bounds) =>
        IsCollage && !CollagePhotoPreview && Editor is { } owner
        && LiveControl(bounds.ControlId) is WMContainer frame
        && WMCollageTemplate.IsFrame(owner.Draft, frame)
        && !string.IsNullOrEmpty(frame.Path);

    private Rect MoveGrip(WMDesignBounds bounds)
    {
        var corner = new Point(bounds.Width, 0).Transform(SelectionMatrix(bounds));
        return new Rect(Math.Clamp(corner.X - 32, 0, Math.Max(0, Bounds.Width - 28)),
            Math.Clamp(corner.Y + 6, 0, Math.Max(0, Bounds.Height - 28)), 26, 26);
    }

    private void DrawMoveGrip(DrawingContext context, WMDesignBounds bounds)
    {
        var rect = MoveGrip(bounds);
        context.DrawRectangle(StudioTheme.CardSurface, new Pen(StudioTheme.AccentBorder, 1), rect, 7, 7, handleShadow);
        using var transform = context.PushTransform(Matrix.CreateScale(15d / 256, 15d / 256)
            * Matrix.CreateTranslation(rect.X + 5.5, rect.Y + 5.5));
        context.DrawGeometry(StudioTheme.Accent, null, moveIcon);
    }

    private bool BeginPhotoPan(WMTemplateEditorState owner, WMContainer frame, WMDesignBounds bounds)
    {
        var slot = WMPosterAssetSlots.Find(owner.Draft, frame);
        if (slot is null || string.IsNullOrEmpty(frame.Path) || bounds.Width <= 0 || bounds.Height <= 0) return false;
        using var codec = WMImageBitmap.OpenCodec(frame.Path);
        if (codec is null) return false;
        var width = codec.Info.Width;
        var height = codec.Info.Height;
        if ((int)codec.EncodedOrigin >= 5) (width, height) = (height, width);
        photoPanMoved = false;
        photoPan = MakePhotoPan(slot, bounds, width, height);
        gestureEditor = owner;
        gestureBounds = bounds;
        owner.BeginTransaction("调整框内照片", WMTemplateChangeKind.Paint, [frame.ID]);
        return true;
    }

    private PhotoPan MakePhotoPan(WMPosterAssetSlot slot, WMDesignBounds bounds, int width, int height)
    {
        var crop = slot.Fit == WMPosterAssetFit.Contain ? WMCropSettings.Identity : slot.GetCropSettings(width, height);
        var viewport = SKRect.Create((float)bounds.Width, (float)bounds.Height);
        var fitted = WMPosterAssetRendering.CalculateGeometry(width, height, viewport, slot.Fit, crop).Destination;
        if (slot.Fit == WMPosterAssetFit.Cover)
            crop = crop with { AspectPreset = WMCropAspectPreset.Free,
                VisibleWidth = crop.VisibleWidth * viewport.Width / fitted.Width,
                VisibleHeight = crop.VisibleHeight * viewport.Height / fitted.Height };
        return new(slot, WMCropPlanner.CreatePlan(crop, width, height), (World(bounds) * ViewMatrix()).Invert(),
            viewport, fitted, slot.ContainedPhotoView ?? WMContainedPhotoView.Initial);
    }

    private void UpdatePhotoView(Point start, Point end, double scale)
    {
        if (photoPan is not { } photo || gestureBounds is not { } bounds || gestureEditor is not { } owner) return;
        var a = start.Transform(photo.Inverse);
        var b = end.Transform(photo.Inverse);
        if (photo.Slot.Fit == WMPosterAssetFit.Contain)
        {
            var before = WMPosterAssetRendering.PlaceContainedPhoto(photo.Viewport, photo.Fitted, photo.Contained);
            var zoom = WMContainedPhotoView.ClampZoom(photo.Contained.Zoom * scale);
            var width = photo.Fitted.Width * zoom;
            var height = photo.Fitted.Height * zoom;
            double Center(double anchor, double target, double origin, double extent, double nextExtent, double viewport)
            {
                if (nextExtent <= viewport) return .5;
                var offset = Math.Clamp(target - (anchor - origin) * nextExtent / extent, viewport - nextExtent, 0);
                return (viewport / 2 - offset) / nextExtent;
            }
            var next = new WMContainedPhotoView(zoom,
                Center(a.X, b.X, before.Left, before.Width, width, bounds.Width),
                Center(a.Y, b.Y, before.Top, before.Height, height, bounds.Height));
            if (next == (photo.Slot.ContainedPhotoView ?? WMContainedPhotoView.Initial)) return;
            owner.Mutate("调整框内照片", () => photo.Slot.ContainedPhotoView = next == WMContainedPhotoView.Initial ? null : next,
                WMTemplateChangeKind.Paint, [bounds.ControlId]);
            return;
        }

        var plan = photo.Plan;
        var crop = plan.Settings;
        var factor = Math.Min(1 / scale, Math.Min(1 / crop.VisibleWidth, 1 / crop.VisibleHeight));
        var sized = WMCropPlanner.Normalize(crop with { VisibleWidth = crop.VisibleWidth * factor,
            VisibleHeight = crop.VisibleHeight * factor }, plan.SourceWidth, plan.SourceHeight);
        var dx = ((a.X / bounds.Width - .5) * crop.VisibleWidth - (b.X / bounds.Width - .5) * sized.VisibleWidth) * plan.PlaneWidth;
        var dy = ((a.Y / bounds.Height - .5) * crop.VisibleHeight - (b.Y / bounds.Height - .5) * sized.VisibleHeight) * plan.PlaneHeight;
        var radians = crop.StraightenDegrees * Math.PI / 180;
        var nextCrop = WMCropPlanner.Normalize(sized with
        {
            CenterX = crop.CenterX + (Math.Cos(radians) * dx + Math.Sin(radians) * dy) / plan.PlaneWidth,
            CenterY = crop.CenterY + (-Math.Sin(radians) * dx + Math.Cos(radians) * dy) / plan.PlaneHeight
        }, plan.SourceWidth, plan.SourceHeight);
        if (!photoPanMoved && nextCrop == crop || nextCrop == photo.Slot.GetCropSettings(plan.SourceWidth, plan.SourceHeight)) return;
        photoPanMoved = true;
        owner.Mutate("调整框内照片", () => photo.Slot.SetCropSettings(nextCrop, plan.SourceWidth, plan.SourceHeight),
            WMTemplateChangeKind.Paint, [bounds.ControlId]);
    }

    private void RebasePhotoPan()
    {
        if (photoPan is { } photo && gestureBounds is { } bounds)
            photoPan = MakePhotoPan(photo.Slot, bounds, photo.Plan.SourceWidth, photo.Plan.SourceHeight);
    }

    private bool WheelPhoto(PointerWheelEventArgs e)
    {
        if (!IsCollage || e.Delta.Y == 0 || Editor is not { } owner) return false;
        var point = e.GetPosition(this);
        view = ViewMatrix();
        var hit = HitLayer(point, false);
        if (wheelZoom && hit?.NodeId != gestureBounds?.ControlId) FinishWheelZoom();
        if (hit is null || IsLocked(hit) || LiveControl(hit.NodeId) is not WMContainer frame
            || !WMCollageTemplate.IsFrame(owner.Draft, frame) || string.IsNullOrEmpty(frame.Path)) return false;
        if (!wheelZoom)
        {
            if (owner.IsTransactionActive) return false;
            Focus();
            owner.Select(hit.NodeId);
            if (!BeginPhotoPan(owner, frame, hit.Bounds)) return false;
            wheelZoom = true;
        }
        else RebasePhotoPan();
        UpdatePhotoView(point, point, Math.Pow(1.15, Math.Clamp(e.Delta.Y, -10, 10)));
        wheelTimer.Stop();
        wheelTimer.Start();
        return true;
    }

    private void FinishWheelZoom()
    {
        if (wheelZoom) FinishLayerGesture(true);
    }

    private void DrawCollageRulers(DrawingContext context)
    {
        if (!DesktopDesignerViewport || Editor?.Draft.PosterManifest.Kind != WMTemplateKind.Collage || frame is null) return;
        const double band = 20;
        var layout = frame.ContentViewport;
        var origin = new Point(layout.X, layout.Y).Transform(view);
        context.FillRectangle(StudioTheme.PanelSurface, new Rect(0, 0, Bounds.Width, band));
        context.FillRectangle(StudioTheme.PanelSurface, new Rect(0, 0, band, Bounds.Height));
        using (context.PushClip(new Rect(band, 0, Math.Max(0, Bounds.Width - band), band)))
            DrawAxis(true, origin.X, Bounds.Width, zoom * layout.Width / 100);
        using (context.PushClip(new Rect(0, band, band, Math.Max(0, Bounds.Height - band))))
            DrawAxis(false, origin.Y, Bounds.Height, zoom * layout.Height / 100);
        context.DrawLine(rulerBorderPen, new Point(0, band - .5), new Point(Bounds.Width, band - .5));
        context.DrawLine(rulerBorderPen, new Point(band - .5, 0), new Point(band - .5, Bounds.Height));
        // Clean corner cap so ticks never bleed through the top-left intersection.
        context.FillRectangle(StudioTheme.PanelSurface, new Rect(0, 0, band - 1, band - 1));
        var unit = new FormattedText("%", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(StudioTheme.MonoFont), 9, rulerLabelBrush);
        context.DrawText(unit, new Point((band - unit.Width) / 2, (band - unit.Height) / 2));

        void DrawAxis(bool horizontal, double offset, double extent, double scale)
        {
            if (!double.IsFinite(scale) || scale <= 0) return;
            var power = Math.Pow(10, Math.Floor(Math.Log10(70 / scale)));
            var major = new[] { 1, 2, 5, 10 }.Select(n => n * power).First(n => n * scale >= 70);
            var minor = major / 5;
            var first = (int)Math.Ceiling((band - offset) / (minor * scale));
            var last = (int)Math.Floor((extent - offset) / (minor * scale));
            for (var i = first; i <= last; i++)
            {
                var position = offset + i * minor * scale;
                var large = i % 5 == 0;
                var tick = large ? 6 : 3;
                var tickPen = large ? rulerMajorTickPen : rulerMinorTickPen;
                context.DrawLine(tickPen, horizontal ? new Point(position, band - tick - 1) : new Point(band - tick - 1, position),
                    horizontal ? new Point(position, band - 1) : new Point(band - 1, position));
                if (!large) continue;
                var label = new FormattedText((i * minor).ToString("0.##", CultureInfo.InvariantCulture),
                    CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(StudioTheme.MonoFont),
                    9, rulerLabelBrush);
                if (horizontal) context.DrawText(label, new Point(position + 3, 2));
                else
                {
                    using var transform = context.PushTransform(Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(2, position - 3));
                    context.DrawText(label, new Point());
                }
            }
        }
    }
}
