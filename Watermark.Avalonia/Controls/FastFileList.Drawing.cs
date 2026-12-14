using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Watermark.Razor.Components.Compatibility;
using WMPhotoColorLabel = Watermark.Shared.Models.WMPhotoColorLabel;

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
    private static readonly Geometry StackIcon = Geometry.Parse(WmPhosphorIconPaths.Get("stack", "regular"));
    private static readonly Geometry DriveIcon = Geometry.Parse(WmPhosphorIconPaths.Get("hard-drive", "light"));
    private static readonly Geometry WatermarkIcon = Geometry.Parse(WmPhosphorIconPaths.Get("frame-corners", "regular"));
    private static readonly Geometry CheckIcon = Geometry.Parse(WmPhosphorIconPaths.Get("check", "regular"));
    private static readonly Geometry HeartIcon = Geometry.Parse(WmPhosphorIconPaths.Get("heart", "regular"));
    private static readonly Geometry StarIcon = Geometry.Parse(WmPhosphorIconPaths.Get("star", "regular"));
    private static readonly IBrush MobileAmber = new SolidColorBrush(Color.Parse("#F5B324"));
    private static readonly IBrush MobileAmberDark = new SolidColorBrush(Color.Parse("#F8BD38"));
    private static readonly IBrush MobileAmberInk = new SolidColorBrush(Color.Parse("#1A1A1A"));
    private static readonly IBrush MobileAmberTint = new SolidColorBrush(Color.Parse("#24F5B324"));
    private static readonly IBrush MobileRed = new SolidColorBrush(Color.Parse("#E5484D"));
    private static readonly IBrush MobileOrange = new SolidColorBrush(Color.Parse("#F59E0B"));
    private static readonly IBrush MobileBadgeBg = new SolidColorBrush(Color.Parse("#CC1C1C1E"));
    private static readonly IBrush MobileLightCard = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IBrush MobileDarkCard = new SolidColorBrush(Color.Parse("#1E1E22"));
    private static readonly IBrush MobileLightMatte = new SolidColorBrush(Color.Parse("#EAEAEA"));
    private static readonly IBrush MobileDarkMatte = new SolidColorBrush(Color.Parse("#26262B"));
    private static readonly IBrush MobileLightInk = new SolidColorBrush(Color.Parse("#1A1A1A"));
    private static readonly IBrush MobileDarkInk = new SolidColorBrush(Color.Parse("#F5F5F7"));
    private static readonly IBrush MobileLightMuted = new SolidColorBrush(Color.Parse("#8E8E93"));
    private static readonly IBrush MobileDarkMuted = new SolidColorBrush(Color.Parse("#82828A"));
    private static readonly IBrush MobileLightDivider = new SolidColorBrush(Color.Parse("#14000000"));
    private static readonly IBrush MobileDarkDivider = new SolidColorBrush(Color.Parse("#24FFFFFF"));
    private static readonly IBrush MobileUnselectedBrowseFill = new SolidColorBrush(Color.Parse("#24000000"));
    private static readonly IBrush MobileUnselectedSelectFill = new SolidColorBrush(Color.Parse("#58000000"));
    private static readonly Pen MobileUnselectedBrowsePen = new(new SolidColorBrush(Color.Parse("#8CFFFFFF")), 1.25);
    private static readonly Pen MobileUnselectedSelectPen = new(new SolidColorBrush(Color.Parse("#E6FFFFFF")), 1.5);
    private static readonly Pen MobileSelectedCheckPen = new(Brushes.White, 1.75);
    private static readonly Pen MobileSelectedOutlinePen = new(MobileAmber, 2.2);
    private static readonly Pen MobileSelectedOutlineDarkPen = new(MobileAmberDark, 2.2);
    private static readonly BoxShadows MobileCheckShadow = BoxShadows.Parse("0 2 6 0 #3D000000");
    private static readonly IBrush TypeBadge = new SolidColorBrush(Color.FromArgb(156, 15, 18, 24));
    private static readonly IBrush GlassTint = new SolidColorBrush(Color.FromArgb(128, 14, 17, 23));
    private static readonly IBrush GlassEdge = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255));
    private static readonly IBrush PhotoCheckFill = new SolidColorBrush(Color.FromArgb(115, 18, 22, 30));
    private static readonly Pen PhotoCheckBorder = new(new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)), 1.5);
    private static readonly Pen CheckedListBorder = new(StudioTheme.Accent);
    private static readonly Pen UncheckedListBorder = new(StudioTheme.Brush("#C5CBD6"));
    private static readonly IBrush UncheckedListFill = StudioTheme.Brush("#F2FFFFFF");
    private static readonly Pen CheckedPhotoBorder = new(Brushes.White, 1.5);
    private static readonly Pen ColorLabelDotBorder = new(new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)), 1.25);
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

        var (first, end) = mobileMode
            ? (realizedRange.First, realizedRange.End)
            : groups.Range(drawingOffset, drawingOffset + viewport.Height);
        for (var index = first; index < end; index++)
        {
            var row = items[index];
            if (!realized.TryGetValue(row.Id, out var tile)) continue;
            var bounds = MovingBounds(row.Id, groups.Bounds(index).Translate(new Vector(0, -drawingOffset)));
            if (mobileMode)
            {
                if (isListView) DrawMobileListEntry(context, tile, row, bounds);
                else DrawMobileGridEntry(context, tile, row, bounds);
            }
            else if (isListView) DrawListEntry(context, tile, row, bounds);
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
        var dark = mobileMode && ActualThemeVariant == global::Avalonia.Styling.ThemeVariant.Dark;
        var padX = mobileMode ? Math.Max(10, groups.HorizontalPadding) : 2;
        var ink = mobileMode ? (dark ? MobileDarkInk : MobileLightInk) : StudioTheme.InkPrimary;
        var muted = mobileMode ? (dark ? MobileDarkMuted : MobileLightMuted) : StudioTheme.InkMuted;
        var pill = mobileMode ? (dark ? MobileDarkMatte : MobileLightMatte) : StudioTheme.SubtleSurface;
        var rule = mobileMode ? (dark ? MobileDarkDivider : MobileLightDivider) : StudioTheme.Border;
        var label = Format(title, Math.Max(1, viewport.Width - padX * 2 - 62), mobileMode ? 13 : 12, ink, FontWeight.SemiBold);
        var lineY = y + PhotoGroupLayout.HeaderHeight / 2;
        label.Draw(context, new Point(padX, lineY - label.Height / 2));
        var badge = Format(count.ToString(), 56, 11, muted, FontWeight.Medium);
        var badgeX = padX + 8 + label.Width;
        context.DrawRectangle(pill, null, new RoundedRect(new Rect(badgeX, lineY - 9, badge.Width + 14, 18), 9));
        badge.Draw(context, new Point(badgeX + 7, lineY - badge.Height / 2));
        var ruleX = badgeX + badge.Width + 20;
        var ruleEnd = viewport.Width - (mobileMode ? padX : 0);
        if (ruleX < ruleEnd)
            context.DrawRectangle(rule, null, new Rect(ruleX, lineY, ruleEnd - ruleX, 0.75));
    }

    private void DrawMobileGridEntry(DrawingContext context, Tile tile, DesktopAssetRow row, Rect bounds)
    {
        var dark = ActualThemeVariant == global::Avalonia.Styling.ThemeVariant.Dark;
        var matte = dark ? MobileDarkMatte : MobileLightMatte;
        var muted = dark ? MobileDarkMuted : MobileLightMuted;
        var amber = dark ? MobileAmberDark : MobileAmber;
        var badges = GetMobileTileBadges?.Invoke(row.Id) ?? default;
        var selectionRank = badges.SelectionIndex > 0 ? badges.SelectionIndex : sweepPreviewRanks.GetValueOrDefault(row.Id);
        var selected = selectionRank > 0;

        var outerRadius = selected ? 9.0 : 5.0;
        var photoRect = selected ? bounds.Deflate(3) : bounds;
        var photoRadius = selected ? 7.0 : 5.0;
        var photoShape = new RoundedRect(photoRect, photoRadius);

        context.DrawRectangle(matte, null, new RoundedRect(bounds, outerRadius));
        using (context.PushClip(photoShape))
        {
            if (tile.Pixels is { } pixels) DrawFilledImage(context, pixels, photoRect);
            else if (row.Offline)
            {
                var center = photoRect.Center;
                DrawIcon(context, DriveIcon, new Point(center.X, center.Y - 6), 20, StudioTheme.Warning);
                var offline = Format("离线", photoRect.Width - 8, 10, muted, FontWeight.Medium);
                offline.Draw(context, new Point(center.X - offline.Width / 2, center.Y + 10));
            }
            else DrawIcon(context, PhotoIcon, photoRect.Center, 22, muted);

            if (selected) context.DrawRectangle(MobileAmberTint, null, photoRect);
        }

        if (selected)
            context.DrawRectangle(null, dark ? MobileSelectedOutlineDarkPen : MobileSelectedOutlinePen, new RoundedRect(bounds.Deflate(1.1), outerRadius));

        // Bottom-left RAW/TIFF/HEIC format pill
        if (!string.IsNullOrEmpty(badges.FormatBadge))
            DrawMobilePill(context, badges.FormatBadge, bounds.X + 5, bounds.Bottom - 22, bounds.Width * 0.55);

        // Bottom-right notes pills (color dot, rating, favorite)
        var rightX = bounds.Right - 5;
        var pillY = bounds.Bottom - 22;
        if (badges.HasColorRecipe)
        {
            var dotPill = new Rect(rightX - 18, pillY, 18, 17);
            context.DrawRectangle(MobileBadgeBg, null, new RoundedRect(dotPill, 8.5));
            context.DrawEllipse(amber, null, dotPill.Center, 3, 3);
            rightX = dotPill.X - 4;
        }
        if (badges.Rating > 0)
        {
            var ratingText = Format(badges.Rating.ToString(), 24, 9.5, Brushes.White, FontWeight.SemiBold);
            var w = ratingText.Width + 21;
            var rect = new Rect(rightX - w, pillY, w, 17);
            context.DrawRectangle(MobileBadgeBg, null, new RoundedRect(rect, 8.5));
            DrawIcon(context, StarIcon, new Point(rect.X + 9.5, rect.Center.Y), 9.5, MobileOrange);
            ratingText.Draw(context, new Point(rect.X + 16, rect.Center.Y - ratingText.Height / 2));
            rightX = rect.X - 4;
        }
        if (badges.Favorite)
        {
            var rect = new Rect(rightX - 20, pillY, 20, 17);
            context.DrawRectangle(MobileBadgeBg, null, new RoundedRect(rect, 8.5));
            DrawIcon(context, HeartIcon, rect.Center, 10.5, MobileRed);
        }

        // Top-right selection circle
        DrawMobileCheck(context, new Point(bounds.Right - 17, bounds.Y + 17), selectionRank, dark);
    }

    private void DrawMobileListEntry(DrawingContext context, Tile tile, DesktopAssetRow row, Rect bounds)
    {
        var dark = ActualThemeVariant == global::Avalonia.Styling.ThemeVariant.Dark;
        var surface = dark ? MobileDarkCard : MobileLightCard;
        var matte = dark ? MobileDarkMatte : MobileLightMatte;
        var ink = dark ? MobileDarkInk : MobileLightInk;
        var muted = dark ? MobileDarkMuted : MobileLightMuted;
        var amber = dark ? MobileAmberDark : MobileAmber;
        var badges = GetMobileTileBadges?.Invoke(row.Id) ?? default;
        var selectionRank = badges.SelectionIndex > 0 ? badges.SelectionIndex : sweepPreviewRanks.GetValueOrDefault(row.Id);
        var selected = selectionRank > 0;

        var cardRect = new RoundedRect(bounds, 14);
        context.DrawRectangle(surface, selected ? (dark ? MobileSelectedOutlineDarkPen : MobileSelectedOutlinePen) : null, cardRect);
        if (selected) context.DrawRectangle(MobileAmberTint, null, cardRect);

        var thumb = new Rect(bounds.X + 9, bounds.Center.Y - 29, 58, 58);
        var thumbShape = new RoundedRect(thumb, 9);
        context.DrawRectangle(matte, null, thumbShape);
        using (context.PushClip(thumbShape))
        {
            if (tile.Pixels is { } pixels) DrawFilledImage(context, pixels, thumb);
            else DrawIcon(context, row.Offline ? DriveIcon : PhotoIcon, thumb.Center, 20, row.Offline ? StudioTheme.Warning : muted);
            if (!string.IsNullOrEmpty(badges.FormatBadge))
                DrawMobilePill(context, badges.FormatBadge, thumb.X + 3, thumb.Bottom - 18, thumb.Width - 6, height: 15, fontSize: 8.5);
        }

        var textX = thumb.Right + 12;
        var textWidth = Math.Max(20, bounds.Right - 52 - textX);
        var hasNotes = badges.Favorite || badges.Rating > 0 || badges.HasColorRecipe;
        var nameLayout = Format(row.DisplayName, textWidth, 14, ink, FontWeight.SemiBold);
        var detailText = $"{(string.IsNullOrEmpty(tile.TypeText) ? "PHOTO" : tile.TypeText)} · {tile.SizeText}";
        var detailLayout = Format(detailText, textWidth, 12, muted, FontWeight.Normal);

        var topY = bounds.Center.Y - (hasNotes ? 27 : 18);
        nameLayout.Draw(context, new Point(textX, topY));
        detailLayout.Draw(context, new Point(textX, topY + nameLayout.Height + 3));

        if (hasNotes)
        {
            var noteX = textX;
            var noteY = topY + nameLayout.Height + detailLayout.Height + 7;
            if (badges.Favorite)
            {
                var rect = new Rect(noteX, noteY, 20, 16);
                context.DrawRectangle(MobileBadgeBg, null, new RoundedRect(rect, 8));
                DrawIcon(context, HeartIcon, rect.Center, 10, MobileRed);
                noteX = rect.Right + 4;
            }
            if (badges.Rating > 0)
            {
                var ratingText = Format(badges.Rating.ToString(), 24, 9.5, Brushes.White, FontWeight.SemiBold);
                var w = ratingText.Width + 20;
                var rect = new Rect(noteX, noteY, w, 16);
                context.DrawRectangle(MobileBadgeBg, null, new RoundedRect(rect, 8));
                DrawIcon(context, StarIcon, new Point(rect.X + 9, rect.Center.Y), 9.5, MobileOrange);
                ratingText.Draw(context, new Point(rect.X + 15.5, rect.Center.Y - ratingText.Height / 2));
                noteX = rect.Right + 4;
            }
            if (badges.HasColorRecipe)
            {
                var rect = new Rect(noteX, noteY, 18, 16);
                context.DrawRectangle(MobileBadgeBg, null, new RoundedRect(rect, 8));
                context.DrawEllipse(amber, null, rect.Center, 3, 3);
            }
        }

        DrawMobileCheck(context, new Point(bounds.Right - 26, bounds.Center.Y), selectionRank, dark);
    }

    private void DrawMobilePill(DrawingContext context, string value, double x, double y, double maxWidth, double height = 17, double fontSize = 9.5)
    {
        if (string.IsNullOrEmpty(value) || maxWidth < 16) return;
        var text = Format(value, Math.Max(8, maxWidth - 10), fontSize, Brushes.White, FontWeight.SemiBold);
        var rect = new Rect(x, y, Math.Min(maxWidth, text.Width + 11), height);
        context.DrawRectangle(MobileBadgeBg, null, new RoundedRect(rect, height / 2));
        text.Draw(context, new Point(rect.X + 5.5, rect.Center.Y - text.Height / 2));
    }

    private void DrawMobileCheck(DrawingContext context, Point center, int rank, bool dark)
    {
        var selected = rank > 0;
        var selecting = IsMobileSelectionMode || sweepPreviewRanks.Count > 0;
        var size = selected ? 23.0 : selecting ? 21.0 : 19.0;
        var rect = new Rect(center.X - size / 2, center.Y - size / 2, size, size);
        var fill = selected ? (dark ? MobileAmberDark : MobileAmber) : (selecting ? MobileUnselectedSelectFill : MobileUnselectedBrowseFill);
        var border = selected ? MobileSelectedCheckPen : (selecting ? MobileUnselectedSelectPen : MobileUnselectedBrowsePen);
        context.DrawRectangle(fill, border, new RoundedRect(rect, size / 2), selected ? MobileCheckShadow : default);
        if (selected)
        {
            var num = Format(rank.ToString(), size - 2, 11, MobileAmberInk, FontWeight.SemiBold);
            num.Draw(context, new Point(center.X - num.Width / 2, center.Y - num.Height / 2));
        }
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
            if (row.IsSubAlbum)
            {
                var cover = tile.CoverPixels[0];
                if (cover is not null) DrawFilledImage(context, cover, thumb);
                else DrawIcon(context, StackIcon, thumb.Center, 14, StudioTheme.Accent);
            }
            else if (tile.Pixels is { } pixels) DrawFilledImage(context, pixels, thumb);
            else DrawIcon(context, row.Offline ? DriveIcon : PhotoIcon, thumb.Center, 15, row.Offline ? StudioTheme.Warning : StudioTheme.InkMuted);
        }

        var caption = LayoutListCaption(tile, row, bounds);
        if (caption.NameBounds.Width > 0) caption.Name.Draw(context, caption.NameBounds.Position);
        if (row.Facts?.Notes?.ColorLabel is { } listColor && listColor != WMPhotoColorLabel.None && PhotoColorLabelOptions.Brush(listColor) is { } listColorBrush)
            context.DrawEllipse(listColorBrush, ColorLabelDotBorder, new Point(thumb.Right - 4, thumb.Bottom - 4), 4, 4);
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
            if (row.IsSubAlbum && row.MergeGroup is { } subAlbum)
            {
                SubAlbumFolderRenderer.DrawStaticFolder(context, photo, tile.CoverPixels, subAlbum, radius);
            }
            else if (tile.Pixels is { } pixels) DrawFilledImage(context, pixels, photo);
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
            var badgeX = badge.X;
            if (row.IsSubAlbum)
            {
                badgeX = DrawBadge(context, tile.TypeText, badgeX, badge.Y, photo.Right - badgeX - 7, TypeBadge, Brushes.White);
            }
            else if (tile.TypeBadges.Count > 0)
            {
                foreach (var badgeText in tile.TypeBadges)
                    badgeX = DrawBadge(context, badgeText, badgeX, badge.Y, photo.Right - badgeX - 7, TypeBadge, Brushes.White);
            }
            else
            {
                badgeX = DrawBadge(context, tile.TypeText, badgeX, badge.Y, photo.Right - badgeX - 7, TypeBadge, Brushes.White);
            }
            if (tile.ShowsSourceBadge(grid: true))
                badgeX = DrawBadge(context, tile.SourceText, badgeX, badge.Y, photo.Right - badgeX - 7, TypeBadge, Brushes.White);
            if (row.Facts?.Notes?.ColorLabel is { } gridColor && gridColor != WMPhotoColorLabel.None && PhotoColorLabelOptions.Brush(gridColor) is { } gridColorBrush)
            {
                var dotCenter = new Point(badgeX + 6, badge.Y + 7.5);
                if (dotCenter.X + 6 <= photo.Right - 7)
                    context.DrawEllipse(gridColorBrush, ColorLabelDotBorder, dotCenter, 4.75, 4.75);
            }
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
        if (mobileMode || isListView || !Appearance.GlassCaption || Appearance.NameOutside || sizing || viewportIdle.IsEnabled || morphStarts is not null)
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
