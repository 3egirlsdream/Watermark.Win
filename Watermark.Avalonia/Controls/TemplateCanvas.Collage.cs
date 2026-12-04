using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private readonly Dictionary<string, int> collageFrameNumbers = new(StringComparer.Ordinal);

    public bool CollagePhotoPreview { get; set; }
    public event Action<string>? PickCollagePhotoRequested;

    private sealed record PhotoPan(WMPosterAssetSlot Slot, WMCropTransformPlan Plan, Matrix Inverse);
    private PhotoPan? photoPan;
    private bool photoPanMoved;

    private void BeginPhotoPan(WMTemplateEditorState owner, WMContainer frame, WMDesignBounds bounds)
    {
        var slot = WMPosterAssetSlots.Find(owner.Draft, frame);
        if (slot?.Fit != WMPosterAssetFit.Cover || string.IsNullOrEmpty(frame.Path) || bounds.Width <= 0 || bounds.Height <= 0) return;
        using var codec = WMImageBitmap.OpenCodec(frame.Path);
        if (codec is null) return;
        var width = codec.Info.Width;
        var height = codec.Info.Height;
        if ((int)codec.EncodedOrigin >= 5) (width, height) = (height, width);
        var crop = slot.GetCropSettings(width, height);
        var viewport = SkiaSharp.SKRect.Create((float)bounds.Width, (float)bounds.Height);
        var fitted = WMPosterAssetRendering.CalculateGeometry(width, height, viewport, slot.Fit, crop).Destination;
        // Cover may clip a second time after the saved crop. Start at the actual visible rectangle.
        var visible = crop with { AspectPreset = WMCropAspectPreset.Free,
            VisibleWidth = crop.VisibleWidth * viewport.Width / fitted.Width,
            VisibleHeight = crop.VisibleHeight * viewport.Height / fitted.Height };
        photoPanMoved = false;
        photoPan = new(slot, WMCropPlanner.CreatePlan(visible, width, height), (World(bounds) * ViewMatrix()).Invert());
        gestureEditor = owner;
        owner.BeginTransaction("移动照片取景", WMTemplateChangeKind.Paint, [frame.ID]);
    }

    private void UpdatePhotoPan(WMTemplateEditorState owner, WMDesignBounds bounds, Point point)
    {
        var pan = photoPan!;
        if (((Vector)(point - origin)).Length < TapDistance && !photoPanMoved) return;
        var delta = point.Transform(pan.Inverse) - origin.Transform(pan.Inverse);
        var plan = pan.Plan;
        var crop = plan.Settings;
        var dx = -delta.X / bounds.Width * crop.VisibleWidth * plan.PlaneWidth;
        var dy = -delta.Y / bounds.Height * crop.VisibleHeight * plan.PlaneHeight;
        var radians = crop.StraightenDegrees * Math.PI / 180;
        var next = WMCropPlanner.Normalize(crop with
        {
            CenterX = crop.CenterX + (Math.Cos(radians) * dx + Math.Sin(radians) * dy) / plan.PlaneWidth,
            CenterY = crop.CenterY + (-Math.Sin(radians) * dx + Math.Cos(radians) * dy) / plan.PlaneHeight
        }, plan.SourceWidth, plan.SourceHeight);
        if (pan.Slot.GetCropSettings(plan.SourceWidth, plan.SourceHeight) == next) return;
        photoPanMoved = true;
        owner.Mutate("移动照片取景", () => pan.Slot.SetCropSettings(next, plan.SourceWidth, plan.SourceHeight),
            WMTemplateChangeKind.Paint, [bounds.ControlId]);
    }

    private void DrawCollageRulers(DrawingContext context)
    {
        if (!DesktopDesignerViewport || Editor?.Draft.PosterManifest.Kind != WMTemplateKind.Collage || frame is null) return;
        const double band = 20;
        var layout = frame.ContentViewport;
        var origin = new Point(layout.X, layout.Y).Transform(view);
        var scale = zoom * layout.Width / Editor.Draft.CanvasSizing.ReferenceWidth;
        if (!double.IsFinite(scale) || scale <= 0) return;
        var power = Math.Pow(10, Math.Floor(Math.Log10(70 / scale)));
        var major = new[] { 1, 2, 5, 10 }.Select(n => n * power).First(n => n * scale >= 70);
        var minor = major / 5;
        var pen = new Pen(StudioTheme.InkMuted, 1);
        context.FillRectangle(StudioTheme.PanelSurface, new Rect(0, 0, Bounds.Width, band));
        context.FillRectangle(StudioTheme.PanelSurface, new Rect(0, 0, band, Bounds.Height));
        DrawAxis(true, origin.X, Bounds.Width);
        DrawAxis(false, origin.Y, Bounds.Height);

        void DrawAxis(bool horizontal, double offset, double extent)
        {
            var first = (int)Math.Ceiling((band - offset) / (minor * scale));
            var last = (int)Math.Floor((extent - offset) / (minor * scale));
            for (var i = first; i <= last; i++)
            {
                var position = offset + i * minor * scale;
                var large = i % 5 == 0;
                var tick = large ? 7 : 3;
                context.DrawLine(pen, horizontal ? new Point(position, band - tick) : new Point(band - tick, position),
                    horizontal ? new Point(position, band) : new Point(band, position));
                if (!large) continue;
                var label = new FormattedText((i * minor).ToString("0.##", CultureInfo.InvariantCulture),
                    CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(StudioTheme.MonoFont),
                    9, StudioTheme.InkSecondary);
                if (horizontal) context.DrawText(label, new Point(position + 2, 0));
                else
                {
                    using var transform = context.PushTransform(Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(0, position - 2));
                    context.DrawText(label, new Point());
                }
            }
        }
    }
}
