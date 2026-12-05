using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Watermark.Razor.Components.Compatibility;

namespace Watermark.Avalonia.Controls;

internal sealed partial class FastFileList
{
    private const int TextCacheLimit = 1024;
    private readonly Dictionary<TextKey, TextLayout> textLayouts = [];
    private readonly Queue<TextKey> textOrder = new();
    private bool galleryLoading;
    private readonly record struct TextKey(string Text, int Width, double Size, IBrush Brush, FontWeight Weight);
    internal readonly record struct ListCaption(TextLayout Name, Rect NameBounds, Rect Source, Rect Watermark);
    private static readonly Geometry PhotoIcon = Geometry.Parse(WmPhosphorIconPaths.Get("file-image", "light"));
    private static readonly Geometry DriveIcon = Geometry.Parse(WmPhosphorIconPaths.Get("hard-drive", "light"));
    private static readonly Geometry WatermarkIcon = Geometry.Parse(WmPhosphorIconPaths.Get("frame-corners", "regular"));
    private static readonly Geometry CheckIcon = Geometry.Parse(WmPhosphorIconPaths.Get("check", "regular"));
    private static readonly IBrush TypeBadge = new SolidColorBrush(Color.FromArgb(156, 15, 18, 24));
    private static readonly IBrush GlassTint = new SolidColorBrush(Color.FromArgb(128, 14, 17, 23));
    private static readonly IBrush GlassEdge = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255));
    private static readonly IBrush PhotoCheckFill = new SolidColorBrush(Color.FromArgb(115, 18, 22, 30));
    private static readonly Pen PhotoCheckBorder = new(new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)), 1.5);
    private static readonly Pen CheckedListBorder = new(StudioTheme.Accent);
    private static readonly Pen UncheckedListBorder = new(StudioTheme.Brush("#C5CBD6"));
    private static readonly IBrush UncheckedListFill = StudioTheme.Brush("#F2FFFFFF");
    private static readonly Pen CheckedPhotoBorder = new(Brushes.White, 1.5);
    private static readonly BoxShadows PhotoCheckShadow = BoxShadows.Parse("0 1 4 0 #400F172A");
    private static readonly Pen SelectionBorder = new(StudioTheme.Accent, 2);
    private static readonly Pen HairlineBorder = new(PhotoHairlineBorder);
    private static readonly Pen HoverBorder = new(PhotoHoverBorder, 1.5);
    private static readonly Pen InnerBorder = new(PhotoInnerHighlight);
    private static readonly IBrush NameGradient = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Color.FromArgb(180, 0, 0, 0), 1) }
    };

    private void DrawRows(DrawingContext context)
    {
        if (galleryLoading && items.Count == 0)
        {
            DrawLoadingCards(context);
            return;
        }
        foreach (var (index, title) in headers)
        {
            var section = groups.Sections[index];
            DrawGroupHeader(context, title.Text ?? "", section.Count, section.Top - drawingOffset);
        }

        var (first, end) = groups.Range(drawingOffset, drawingOffset + viewport.Height);
        for (var index = first; index < end; index++)
        {
            var row = items[index];
            if (!realized.TryGetValue(row.Id, out var tile)) continue;
            var bounds = MovingBounds(row.Id, groups.Bounds(index).Translate(new Vector(0, -drawingOffset)));
            if (isListView) DrawListEntry(context, tile, row, bounds);
            else DrawGridEntry(context, tile, row, bounds, drawCaption: !captionBlur.IsVisible);
        }
    }

    internal void SetGalleryLoading(bool loading)
    {
        if (galleryLoading == loading) return;
        galleryLoading = loading;
        if (items.Count == 0) drawing.InvalidateVisual();
    }

    private void DrawLoadingCards(DrawingContext context)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0) return;
        const double gap = 6;
        var height = isListView ? ListRowHeight : Math.Min(Appearance.Size, viewport.Width);
        var columns = isListView ? 1 : Math.Max(1, (int)((viewport.Width + gap) / (height + gap)));
        var width = (viewport.Width - gap * (columns - 1)) / columns;
        for (var y = 0d; y < viewport.Height; y += height + gap)
        for (var column = 0; column < columns; column++)
        {
            var bounds = new Rect(column * (width + gap), y, width, height);
            context.DrawRectangle(StudioTheme.SubtleSurface, null, new RoundedRect(bounds, PhotoRadius));
        }
    }

    private void DrawGroupHeader(DrawingContext context, string title, int count, double y)
    {
        var label = Format(title, Math.Max(1, viewport.Width - 62), 12, StudioTheme.InkPrimary, FontWeight.SemiBold);
        var lineY = y + PhotoGroupLayout.HeaderHeight / 2;
        label.Draw(context, new Point(2, lineY - label.Height / 2));
        var badge = Format(count.ToString(), 56, 11, StudioTheme.InkMuted, FontWeight.Medium);
        var badgeX = 10 + label.Width;
        context.DrawRectangle(StudioTheme.SubtleSurface, null, new RoundedRect(new Rect(badgeX, lineY - 9, badge.Width + 14, 18), 9));
        badge.Draw(context, new Point(badgeX + 7, lineY - badge.Height / 2));
        var ruleX = badgeX + badge.Width + 22;
        if (ruleX < viewport.Width)
            context.DrawRectangle(StudioTheme.Border, null, new Rect(ruleX, lineY, viewport.Width - ruleX, 1));
    }

    private void DrawListEntry(DrawingContext context, Tile tile, DesktopAssetRow row, Rect bounds)
    {
        var selected = tile.Check.IsChecked == true || row.Id == currentId;
        var hovered = ReferenceEquals(this.hovered, tile);
        var fill = selected ? (hovered ? SelectedHoverFill : SelectedFill)
            : hovered ? HoverFill : tile.Index % 2 == 1 ? AlternateRowFill : null;
        var focused = tile.IsFocused && tile.Classes.Contains(":focus-visible");
        if (fill is not null || focused)
            context.DrawRectangle(fill, focused ? FocusOutline : null, new RoundedRect(bounds.Deflate(.5), 8));

        DrawCheck(context, tile, CheckCenter(bounds), grid: false);
        var left = bounds.X + PhotoListColumnLayout.SelectionWidth;
        var thumb = new Rect(left + 4, bounds.Center.Y - 12, 24, 24);
        context.DrawRectangle(StudioTheme.SubtleSurface, null, new RoundedRect(thumb, 4), StudioTheme.ThumbnailShadow);
        using (context.PushClip(new RoundedRect(thumb, 4)))
        {
            if (tile.Pixels is { } pixels) DrawFilledImage(context, pixels, thumb);
            else DrawIcon(context, row.Offline ? DriveIcon : PhotoIcon, thumb.Center, 15, row.Offline ? StudioTheme.Warning : StudioTheme.InkMuted);
        }

        var caption = LayoutListCaption(tile, row, bounds);
        if (caption.NameBounds.Width > 0) caption.Name.Draw(context, caption.NameBounds.Position);
        DrawBadge(context, tile.SourceText, caption.Source, StudioTheme.InputSurface, StudioTheme.InkMuted);
        DrawBadge(context, "水印", caption.Watermark, StudioTheme.AccentSoft, StudioTheme.Accent);

        var widths = EffectiveColumns;
        var metadataX = FileMetadataBounds(bounds).X;
        DrawCell(context, tile.ModifiedText, new Rect(metadataX, bounds.Y, widths.Modified, bounds.Height));
        metadataX += widths.Modified;
        DrawCell(context, tile.SizeText, new Rect(metadataX, bounds.Y, widths.Size, bounds.Height));
        metadataX += widths.Size;
        DrawCell(context, tile.TypeText.Length == 0 ? "—" : tile.TypeText, new Rect(metadataX, bounds.Y, widths.Type, bounds.Height));
    }

    private void DrawCell(DrawingContext context, string value, Rect bounds)
    {
        if (bounds.Width <= 16) return;
        var text = Format(value, bounds.Width - 16, 12, StudioTheme.InkSecondary);
        text.Draw(context, new Point(bounds.X + 8, bounds.Center.Y - text.Height / 2));
    }

    internal ListCaption LayoutListCaption(Tile tile, DesktopAssetRow row, Rect bounds)
    {
        var left = bounds.X + PhotoListColumnLayout.SelectionWidth;
        var width = EffectiveColumns.Name;
        var x = left + Math.Min(width, PhotoListColumnLayout.NameInset);
        var right = left + width - 4;
        var lineWidth = Math.Max(0, right - x);
        var sourceWidth = tile.SourceText.Length == 0 ? 0 : Format(tile.SourceText, lineWidth, 10, StudioTheme.InkMuted, FontWeight.Medium).Width + 10;
        var markWidth = tile.HasWatermark ? Format("水印", lineWidth, 10, StudioTheme.Accent, FontWeight.Medium).Width + 10 : 0;
        var stacked = !ShowFileColumns && (sourceWidth > 0 || markWidth > 0);
        var nameLimit = stacked ? lineWidth : Math.Max(0, lineWidth - Math.Min(Math.Max(0, lineWidth - 36), sourceWidth + markWidth + 9));
        var name = Format(row.DisplayName, nameLimit, 13, StudioTheme.InkPrimary);
        var nameBounds = new Rect(x, bounds.Center.Y - (stacked ? 8 : 0) - name.Height / 2,
            Math.Min(name.Width, nameLimit), name.Height);
        var badgeX = stacked ? x : nameBounds.Right + 6;
        var badgeY = bounds.Center.Y + (stacked ? 1 : -7);
        var sourceAvailable = right - badgeX - (markWidth > 0 ? markWidth + 3 : 0);
        var source = BadgeBounds(badgeX, badgeY, Math.Min(sourceWidth, sourceAvailable));
        if (source.Width > 0) badgeX = source.Right + 3;
        var watermark = BadgeBounds(badgeX, badgeY, Math.Min(markWidth, right - badgeX));
        return new(name, nameBounds, source, watermark);

        static Rect BadgeBounds(double x, double y, double width) => width >= 14 ? new Rect(x, y, width, 15) : default;
    }

    // Like FKFinder's RenderGridEntry, draw the visual state from the row and its geometry in one pass.
    private void DrawGridEntry(DrawingContext context, Tile tile, DesktopAssetRow row, Rect bounds, bool drawCaption)
    {
        var photo = PhotoBounds(bounds);
        var radius = PhotoRadius;
        if (tile.Opacity == 0)
        {
            context.DrawRectangle(StudioTheme.SubtleSurface, null, new RoundedRect(photo, radius));
            return;
        }

        var highlighted = row.Id == currentId || tile.Check.IsChecked == true;
        var hover = ReferenceEquals(hovered, tile);
        var outline = new RoundedRect(photo, radius);
        context.DrawRectangle(StudioTheme.SubtleSurface, null, outline, highlighted ? PhotoSelectedShadow : hover ? PhotoHoverShadow : default);
        using (context.PushClip(outline))
        {
            if (tile.Pixels is { } pixels) DrawFilledImage(context, pixels, photo);
            else if (row.Offline)
            {
                var center = photo.Center;
                context.DrawRectangle(StudioTheme.WarningSoft, null, new RoundedRect(new Rect(center.X - 17, center.Y - 24, 34, 34), 17));
                DrawIcon(context, DriveIcon, new Point(center.X, center.Y - 7), 18, StudioTheme.Warning);
                var offline = Format("未连接", photo.Width, 10.5, StudioTheme.InkMuted, FontWeight.Medium);
                offline.Draw(context, new Point(center.X - offline.Width / 2, center.Y + 14));
            }
            else DrawIcon(context, PhotoIcon, photo.Center, 22, StudioTheme.InkMuted);
            if (tile.Check.IsChecked == true) context.DrawRectangle(PhotoSelectedTint, null, photo);

            var badge = PhotoBadgeOrigin(bounds);
            var badgeX = DrawBadge(context, tile.TypeText, badge.X, badge.Y, photo.Right - badge.X - 7, TypeBadge, Brushes.White);
            if (tile.ShowsSourceBadge(grid: true))
                DrawBadge(context, tile.SourceText, badgeX, badge.Y, photo.Right - badgeX - 7, TypeBadge, Brushes.White);
            if (tile.HasWatermark)
            {
                var mark = new Rect(photo.Right - 47, photo.Y + 7, 18, 18);
                context.DrawRectangle(StudioTheme.Accent, null, new RoundedRect(mark, 9), StudioTheme.ThumbnailShadow);
                DrawIcon(context, WatermarkIcon, mark.Center, 11, Brushes.White);
            }
            if (drawCaption && !Appearance.NameOutside) DrawBandCaption(context, row, photo);
        }
        if (drawCaption) DrawGridForeground(context, tile, row, bounds);
    }

    private void DrawBandCaption(DrawingContext context, DesktopAssetRow row, Rect photo)
    {
        var band = CaptionBand(photo);
        context.DrawRectangle(Appearance.GlassCaption ? GlassTint : NameGradient, null, band);
        if (Appearance.GlassCaption) context.DrawRectangle(GlassEdge, null, new Rect(band.X, band.Y, band.Width, .5));
        var text = Format(row.DisplayName, photo.Width - 16, Appearance.Size <= 96 ? 10.5 : Appearance.Size <= 140 ? 11.5 : 12.5,
            Brushes.White, FontWeight.Medium);
        text.Draw(context, new Point(photo.X + 8, photo.Bottom - text.Height - (Appearance.Size <= 96 ? 4 : 5)));
    }

    private void DrawGridForeground(DrawingContext context, Tile tile, DesktopAssetRow row, Rect bounds)
    {
        var photo = PhotoBounds(bounds);
        var selected = tile.Check.IsChecked == true;
        var highlighted = selected || row.Id == currentId;
        var hover = ReferenceEquals(hovered, tile);
        if (Appearance.NameOutside)
        {
            var caption = PhotoCaptionArea(bounds);
            var text = Format(row.DisplayName, bounds.Width - 6, Appearance.Size <= 96 ? 11 : 12,
                highlighted ? StudioTheme.Accent : StudioTheme.InkPrimary, highlighted ? FontWeight.SemiBold : FontWeight.Medium);
            text.Draw(context, new Point(bounds.X + 3, caption.Y + 4));
        }
        if (highlighted)
        {
            context.DrawRectangle(null, SelectionBorder, new RoundedRect(photo.Deflate(1), PhotoRadius));
            context.DrawRectangle(null, InnerBorder, new RoundedRect(photo.Deflate(2.5), Math.Max(0, PhotoRadius - 2)));
        }
        else if (hover || Appearance.Density != PhotoGridDensity.UltraCompact)
            context.DrawRectangle(null, hover ? HoverBorder : HairlineBorder, new RoundedRect(photo.Deflate(.5), PhotoRadius));
        if (tile.IsFocused && tile.Classes.Contains(":focus-visible"))
            context.DrawRectangle(null, FocusOutline, new RoundedRect(bounds.Deflate(.5), PhotoRadius + 1));
        if (hover || tile.ItemHasPointer || tile.ItemHasFocus || selected)
            DrawCheck(context, tile, CheckCenter(bounds), grid: true);
    }

    private void DrawCheck(DrawingContext context, Tile tile, Point center, bool grid)
    {
        var size = grid ? 18d : 16d;
        var square = new Rect(center.X - size / 2, center.Y - size / 2, size, size);
        var selected = tile.Check.IsChecked == true;
        var radius = grid ? 9 : 4;
        var border = grid ? (selected ? CheckedPhotoBorder : PhotoCheckBorder) : selected ? CheckedListBorder : UncheckedListBorder;
        context.DrawRectangle(selected ? StudioTheme.Accent : grid ? PhotoCheckFill : UncheckedListFill,
            border, new RoundedRect(square, radius), grid ? PhotoCheckShadow : StudioTheme.CardShadow);
        if (selected) DrawIcon(context, CheckIcon, center, grid ? 10 : 11, Brushes.White);
        if (tile.Check.IsFocused && tile.Check.Classes.Contains(":focus-visible"))
            DesktopAccountFocusOutline.DrawRing(context, new Rect(center.X - 9, center.Y - 9, 18, 18), grid ? 11 : StudioTheme.RadiusSm.TopLeft);
    }

    private double DrawBadge(DrawingContext context, string value, double x, double y, double width, IBrush fill, IBrush foreground)
    {
        if (value.Length == 0 || width < 14) return x;
        var text = Format(value, width - 10, 10, foreground, FontWeight.Medium);
        var badge = new Rect(x, y, Math.Min(width, text.Width + 10), 15);
        context.DrawRectangle(fill, null, new RoundedRect(badge, 4));
        text.Draw(context, new Point(x + 5, badge.Center.Y - text.Height / 2));
        return badge.Right + 3;
    }

    private void DrawBadge(DrawingContext context, string value, Rect badge, IBrush fill, IBrush foreground)
    {
        if (badge.Width == 0) return;
        var text = Format(value, badge.Width - 10, 10, foreground, FontWeight.Medium);
        context.DrawRectangle(fill, null, new RoundedRect(badge, 4));
        text.Draw(context, new Point(badge.X + 5, badge.Center.Y - text.Height / 2));
    }

    private static void DrawIcon(DrawingContext context, Geometry icon, Point center, double size, IBrush brush)
    {
        using var transform = context.PushTransform(Matrix.CreateScale(size / 256, size / 256)
            * Matrix.CreateTranslation(center.X - size / 2, center.Y - size / 2));
        context.DrawGeometry(brush, null, icon);
    }

    private static void DrawFilledImage(DrawingContext context, IImage image, Rect frame, Rect? band = null)
    {
        if (frame.Width <= 0 || frame.Height <= 0 || image.Size.Width <= 0 || image.Size.Height <= 0) return;
        var scale = Math.Max(frame.Width / image.Size.Width, frame.Height / image.Size.Height);
        var destination = band ?? frame;
        var x = (image.Size.Width - frame.Width / scale) / 2 + (destination.X - frame.X) / scale;
        var y = (image.Size.Height - frame.Height / scale) / 2 + (destination.Y - frame.Y) / scale;
        context.DrawImage(image, new Rect(x, y, destination.Width / scale, destination.Height / scale), destination);
    }

    internal Rect PhotoBounds(Rect bounds) =>
        new Rect(bounds.X, bounds.Y, bounds.Width, Math.Max(2, bounds.Height - (Appearance.NameOutside ? 22 : 0))).Deflate(1);

    internal Rect FileMetadataBounds(Rect bounds)
    {
        var widths = EffectiveColumns;
        return new Rect(bounds.X + PhotoListColumnLayout.SelectionWidth + widths.Name, bounds.Y,
            widths.Modified + widths.Size + widths.Type, bounds.Height);
    }

    internal Point PhotoBadgeOrigin(Rect bounds) => PhotoBounds(bounds).Position + new Vector(7, 7);

    internal Rect PhotoCaptionArea(Rect bounds)
    {
        var photo = PhotoBounds(bounds);
        return Appearance.NameOutside ? new Rect(bounds.X, photo.Bottom, bounds.Width, 22) : CaptionBand(photo);
    }

    private double PhotoRadius => Appearance.Density == PhotoGridDensity.UltraCompact ? 5 : 8;

    private Rect CaptionBand(Rect frame)
    {
        var height = Math.Min(frame.Height, Appearance.GlassCaption ? (Appearance.Size <= 96 ? 22 : 26) : 34);
        return new Rect(frame.X, frame.Bottom - height, frame.Width, height);
    }

    // Ported from FastFileList: keep shaped TextLayout runs across scroll frames.
    private TextLayout Format(string text, double width, double size, IBrush brush, FontWeight? weight = null)
    {
        var key = new TextKey(text, (int)Math.Max(1, Math.Floor(width)), size, brush, weight ?? FontWeight.Normal);
        if (textLayouts.TryGetValue(key, out var layout)) return layout;
        layout = new TextLayout(key.Text, new Typeface(StudioTheme.UiFont, weight: key.Weight), key.Size, key.Brush,
            textTrimming: TextTrimming.CharacterEllipsis, maxWidth: key.Width, maxLines: 1);
        textLayouts.Add(key, layout);
        textOrder.Enqueue(key);
        if (textLayouts.Count > TextCacheLimit && textLayouts.Remove(textOrder.Dequeue(), out var oldest)) oldest.Dispose();
        return layout;
    }

    private void ClearTextLayouts()
    {
        foreach (var layout in textLayouts.Values) layout.Dispose();
        textLayouts.Clear();
        textOrder.Clear();
    }

    private void InvalidateRows()
    {
        // Keep the compositor's drawing commands while the same rows remain visible.
        drawingOffset = offset;
        drawingTranslation.Y = 0;
        drawing.InvalidateVisual();
        captionBlur.IsVisible = UpdateCaptionBlurClip();
        captions.IsVisible = captionBlur.IsVisible;
        if (captionBlur.IsVisible)
        {
            captionBlur.InvalidateVisual();
            captions.InvalidateVisual();
        }
    }

    private bool UpdateCaptionBlurClip()
    {
        if (isListView || !Appearance.GlassCaption || Appearance.NameOutside || sizing || viewportIdle.IsEnabled || morphStarts is not null)
            return false;
        var (first, end) = VisibleRange();
        GeometryGroup? clip = null;
        for (var index = first; index < end; index++)
        {
            if (!realized.TryGetValue(items[index].Id, out var tile) || tile is not { Opacity: > 0, Pixels: not null }) continue;
            clip ??= new GeometryGroup { FillRule = FillRule.NonZero };
            clip.Children.Add(new RectangleGeometry(CaptionBand(PhotoBounds(TileBounds(index)))));
        }
        captionBlur.Clip = clip;
        return clip is not null;
    }

    private sealed class DrawingLayer(FastFileList fileList) : Control
    {
        public override void Render(DrawingContext context) => fileList.DrawRows(context);
    }

    private sealed class CaptionLayer(FastFileList fileList, bool blur) : Control
    {
        public override void Render(DrawingContext context)
        {
            var (first, end) = fileList.VisibleRange();
            for (var index = first; index < end; index++)
            {
                var row = fileList.items[index];
                if (!fileList.realized.TryGetValue(row.Id, out var tile) || tile.Opacity == 0) continue;
                var bounds = fileList.MovingBounds(row.Id, fileList.TileBounds(index));
                if (blur)
                {
                    if (tile.Pixels is not { } pixels) continue;
                    var photo = fileList.PhotoBounds(bounds);
                    var band = fileList.CaptionBand(photo);
                    using var clip = context.PushClip(new RoundedRect(photo, fileList.PhotoRadius));
                    if (band.Height > 0) DrawFilledImage(context, pixels, photo, band);
                }
                else
                {
                    var photo = fileList.PhotoBounds(bounds);
                    using (context.PushClip(new RoundedRect(photo, fileList.PhotoRadius)))
                        fileList.DrawBandCaption(context, row, photo);
                    fileList.DrawGridForeground(context, tile, row, bounds);
                }
            }
        }
    }
}
