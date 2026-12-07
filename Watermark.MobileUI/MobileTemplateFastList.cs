using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Rendering;
using Avalonia.Styling;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Components.Compatibility;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.MobileUI;

public sealed record MobileTemplateCardModel(
    string Id,
    string Title,
    string Subtitle,
    string? ImageUrl,
    bool IsLocal,
    bool Recommended,
    bool Downloaded,
    bool Verified,
    string? CornerTag,
    string? MetaRight,
    bool IsFeatured = false,
    string? FeaturedRibbon = null,
    WMTemplateList? LocalItem = null,
    WMZipedTemplate? CloudItem = null);

/// <summary>Single-component virtualized template card list modeled on FastFileList: one DrawingLayer paints all visible cards while recycled template-less hit targets carry input and accessibility.</summary>
public sealed class MobileTemplateFastList : Panel, ILogicalScrollable
{
    private const int TextCacheLimit = 512;
    private const double CardFooterHeight = 54;
    private const double FeaturedFooterHeight = 62;
    private const double SectionHeaderHeight = 32;
    private const double FooterButtonHeight = 44;

    private static readonly Geometry ImageIcon = Geometry.Parse(WmPhosphorIconPaths.Get("image", "light"));
    private static readonly Geometry SparkleIcon = Geometry.Parse(WmPhosphorIconPaths.Get("sparkle", "regular"));
    private static readonly Geometry CheckIcon = Geometry.Parse(WmPhosphorIconPaths.Get("check", "regular"));
    private static readonly Geometry SealCheckIcon = Geometry.Parse(WmPhosphorIconPaths.Get("seal-check", "regular"));
    private static readonly Geometry DownloadIcon = Geometry.Parse(WmPhosphorIconPaths.Get("download-simple", "regular"));

    // Theme palettes aligned with MobileMotion.axaml tokens
    private static readonly IBrush LightCard = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IBrush DarkCard = new SolidColorBrush(Color.Parse("#1E1E22"));
    private static readonly IBrush LightMatte = new SolidColorBrush(Color.Parse("#EFEFF2"));
    private static readonly IBrush DarkMatte = new SolidColorBrush(Color.Parse("#26262B"));
    private static readonly IBrush LightInk = new SolidColorBrush(Color.Parse("#1A1A1A"));
    private static readonly IBrush DarkInk = new SolidColorBrush(Color.Parse("#F5F5F7"));
    private static readonly IBrush LightMuted = new SolidColorBrush(Color.Parse("#8E8E93"));
    private static readonly IBrush DarkMuted = new SolidColorBrush(Color.Parse("#8A8A94"));
    private static readonly Pen LightBorder = new(new SolidColorBrush(Color.Parse("#12000000")), 0.8);
    private static readonly Pen DarkBorder = new(new SolidColorBrush(Color.Parse("#22FFFFFF")), 0.8);
    private static readonly IBrush Amber = new SolidColorBrush(Color.Parse("#F5B324"));
    private static readonly IBrush AmberDark = new SolidColorBrush(Color.Parse("#F8BD38"));
    private static readonly IBrush AmberSoftLight = new SolidColorBrush(Color.Parse("#26F5B324"));
    private static readonly IBrush AmberSoftDark = new SolidColorBrush(Color.Parse("#38F8BD38"));
    private static readonly IBrush AmberTextLight = new SolidColorBrush(Color.Parse("#B87A00"));
    private static readonly IBrush AmberTextDark = new SolidColorBrush(Color.Parse("#F8BD38"));
    private static readonly IBrush AmberInk = new SolidColorBrush(Color.Parse("#1A1A1A"));
    private static readonly IBrush DarkPillBg = new SolidColorBrush(Color.Parse("#BA18181C"));
    private static readonly BoxShadows LightCardShadow = BoxShadows.Parse("0 2 10 -2 #12000000, 0 1 2 0 #08000000");
    private static readonly BoxShadows DarkCardShadow = BoxShadows.Parse("0 2 10 -2 #32000000");

    private readonly DrawingLayer drawing;
    private readonly Canvas interactionLayer = new();
    private readonly TranslateTransform scrollTranslation = new();
    private readonly TranslateTransform drawingTranslation = new();
    private readonly Dictionary<string, CardHitTarget> realized = new(StringComparer.Ordinal);
    private readonly Stack<CardHitTarget> spareTargets = new();
    private readonly Dictionary<TextKey, TextLayout> textLayouts = [];
    private readonly Queue<TextKey> textOrder = new();
    private readonly Dictionary<string, Bitmap?> loadedBitmaps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NativePreviewBitmapCache.Lease> localLeases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> imageRequests = new(StringComparer.Ordinal);

    private MobileTemplateCardModel? featured;
    private string? sectionTitle;
    private IReadOnlyList<MobileTemplateCardModel> items = [];
    private Control? footerControl;
    private Size viewport;
    private double offset, drawingOffset;
    private double contentHeight, cardWidth, cardHeight, previewHeight, gap;
    private double featuredHeight, featuredPreviewHeight, sectionTop, gridTop, footerTop;
    private int columns = 2;
    private double layoutViewportWidth = -1;
    private (bool Featured, int First, int End) realizedRange;
    private (bool Featured, int First, int End) imageRange;
    private bool imagesDirty = true;

    public event Action<MobileTemplateCardModel>? CardActivated;
    public Func<MobileTemplateCardModel, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? LoadLocalBitmap { get; set; }
    public Func<string, CancellationToken, Task<Bitmap?>>? LoadRemoteBitmap { get; set; }
    public Action<IEnumerable<string>>? VisibleRemoteUrlsChanged { get; set; }
    public Func<bool>? CanLoadImages { get; set; }

    public int Columns => columns;
    public int RealizedTargetCount => realized.Count;

    public MobileTemplateFastList()
    {
        Background = Brushes.Transparent;
        ClipToBounds = true;
        drawing = new DrawingLayer(this)
        {
            IsHitTestVisible = false,
            RenderTransform = drawingTranslation,
            RenderTransformOrigin = RelativePoint.TopLeft
        };
        interactionLayer.RenderTransform = scrollTranslation;
        interactionLayer.RenderTransformOrigin = RelativePoint.TopLeft;
        Children.Add(drawing);
        Children.Add(interactionLayer);
        ActualThemeVariantChanged += (_, _) =>
        {
            ClearTextLayouts();
            InvalidateCanvas();
        };
    }

    public void SetFooter(Control? footer)
    {
        if (ReferenceEquals(footerControl, footer)) return;
        if (footerControl is not null) interactionLayer.Children.Remove(footerControl);
        footerControl = footer;
        if (footerControl is not null) interactionLayer.Children.Add(footerControl);
        ComputeLayout(force: true);
        PositionFooter();
        InvalidateMeasure();
        InvalidateCanvas();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    public void Present(MobileTemplateCardModel? featuredCard, string? heading, IReadOnlyList<MobileTemplateCardModel> cards)
    {
        featured = featuredCard;
        sectionTitle = heading;
        items = cards;
        ClearImageRequests();
        ClearRealizedTargets();
        ComputeLayout(force: true);
        offset = Math.Clamp(offset, 0, Math.Max(0, Extent.Height - viewport.Height));
        scrollTranslation.Y = -offset;
        drawingTranslation.Y = drawingOffset - offset;
        imagesDirty = true;
        RealizeTargets(force: true);
        InvalidateMeasure();
        InvalidateCanvas();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    public void SetLayoutViewportWidth(double width)
    {
        if (Math.Abs(layoutViewportWidth - width) < 0.5) return;
        layoutViewportWidth = width;
        ComputeLayout(force: true);
        RealizeTargets(force: true);
        InvalidateMeasure();
        InvalidateCanvas();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    public void ClearRemoteBitmaps()
    {
        foreach (var key in loadedBitmaps.Keys.Concat(imageRequests.Keys)
                     .Where(key => key.StartsWith("r:", StringComparison.Ordinal)).Distinct().ToArray())
            ReleaseImage(key);

        imagesDirty = true;
        RefreshVisibleImages();
        InvalidateCanvas();
    }

    public void ReleaseAllBitmaps()
    {
        ClearImageRequests();
        VisibleRemoteUrlsChanged?.Invoke([]);
        InvalidateCanvas();
    }

    private void ClearImageRequests()
    {
        var pending = imageRequests.Values.ToArray();
        imageRequests.Clear();
        foreach (var request in pending) request.Cancel();
        loadedBitmaps.Clear();
        foreach (var lease in localLeases.Values) lease.Dispose();
        localLeases.Clear();
        imagesDirty = true;
    }

    private void ReleaseImage(string key)
    {
        if (imageRequests.Remove(key, out var request)) request.Cancel();
        loadedBitmaps.Remove(key);
        if (localLeases.Remove(key, out var lease)) lease.Dispose();
    }

    public void RefreshVisibleImages()
    {
        if (CanLoadImages?.Invoke() == false) return;

        const double overscan = 220;
        var top = offset - overscan;
        var bottom = offset + viewport.Height + overscan;
        if (viewport.Width <= 0 || viewport.Height <= 0) return;
        var (first, end) = GridRange(top, bottom);
        var hasFeatured = featured is not null && featuredHeight > 0 && featuredHeight >= top && bottom >= 0;
        var range = (hasFeatured, first, end);
        if (!imagesDirty && range == imageRange) return;
        imageRange = range;
        imagesDirty = false;

        var visible = new List<MobileTemplateCardModel>(end - first + 1);
        if (hasFeatured) visible.Add(featured!);
        for (var i = first; i < end; i++) visible.Add(items[i]);

        var wantedKeys = visible.Select(CacheKey).ToHashSet(StringComparer.Ordinal);
        foreach (var key in loadedBitmaps.Keys.Concat(imageRequests.Keys)
                     .Where(key => !wantedKeys.Contains(key)).Distinct().ToArray())
            ReleaseImage(key);

        VisibleRemoteUrlsChanged?.Invoke(visible.Where(model => !model.IsLocal && !string.IsNullOrWhiteSpace(model.ImageUrl))
            .Select(model => model.ImageUrl!));

        foreach (var model in visible)
        {
            var key = CacheKey(model);
            if (loadedBitmaps.ContainsKey(key) || imageRequests.ContainsKey(key)) continue;
            if (model.IsLocal ? LoadLocalBitmap is null : LoadRemoteBitmap is null || string.IsNullOrWhiteSpace(model.ImageUrl)) continue;
            var request = new CancellationTokenSource();
            imageRequests.Add(key, request);
            _ = LoadCardAsync(key, model, request);
        }
    }

    private async Task LoadCardAsync(string key, MobileTemplateCardModel model, CancellationTokenSource request)
    {
        NativePreviewBitmapCache.Lease? lease = null;
        try
        {
            Bitmap? bitmap;
            if (model.IsLocal)
            {
                lease = await LoadLocalBitmap!(model, request.Token);
                bitmap = lease?.Bitmap;
            }
            else bitmap = await LoadRemoteBitmap!(model.ImageUrl!, request.Token);

            if (request.IsCancellationRequested || CanLoadImages?.Invoke() == false) return;
            loadedBitmaps[key] = bitmap;
            if (lease is not null)
            {
                localLeases.Add(key, lease);
                lease = null;
            }
            if (bitmap is not null) drawing.InvalidateVisual();
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested) loadedBitmaps[key] = null;
        }
        finally
        {
            if (imageRequests.TryGetValue(key, out var current) && ReferenceEquals(current, request))
                imageRequests.Remove(key);
            lease?.Dispose();
            request.Dispose();
        }
    }

    private static string CacheKey(MobileTemplateCardModel model) =>
        (model.IsLocal ? "l:" : "r:") + (model.IsFeatured ? "f:" : "") + model.Id + "|" + (model.ImageUrl ?? "");

    // ILogicalScrollable implementation
    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public bool IsLogicalScrollEnabled => true;
    public Size Viewport => viewport;
    public Size Extent => new(viewport.Width, contentHeight);
    public Size ScrollSize => new(0, Math.Max(48, (cardHeight + gap) * 0.5));
    public Size PageScrollSize => new(0, Math.Max(80, viewport.Height - 48));
    public event EventHandler? ScrollInvalidated;
    public void RaiseScrollInvalidated(EventArgs e) => ScrollInvalidated?.Invoke(this, e);

    public Vector Offset
    {
        get => new(0, offset);
        set
        {
            var next = double.IsFinite(value.Y) ? Math.Clamp(value.Y, 0, Math.Max(0, Extent.Height - viewport.Height)) : 0;
            if (Math.Abs(offset - next) < 0.001) return;
            var prevVisible = VisibleRange();
            offset = next;
            scrollTranslation.Y = -offset;
            drawingTranslation.Y = drawingOffset - offset;
            var range = ComputeRealizationRange();
            if (range != realizedRange)
            {
                RealizeTargets();
                InvalidateMeasure();
            }
            if (prevVisible != VisibleRange()) InvalidateCanvas();
            RefreshVisibleImages();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
    }

    public bool BringIntoView(Control target, Rect targetRect) => false;
    public Control? GetControlInDirection(NavigationDirection direction, Control? from) => null;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 360;
        var height = double.IsFinite(availableSize.Height) ? availableSize.Height : Math.Min(Math.Max(contentHeight, 240), 700);
        var nextViewport = new Size(width, height);
        if (viewport != nextViewport)
        {
            viewport = nextViewport;
            ComputeLayout(force: true);
            offset = Math.Clamp(offset, 0, Math.Max(0, Extent.Height - viewport.Height));
            scrollTranslation.Y = -offset;
            drawingTranslation.Y = drawingOffset - offset;
            imagesDirty = true;
            RaiseScrollInvalidated(EventArgs.Empty);
        }
        RealizeTargets();
        if (imagesDirty) RefreshVisibleImages();
        drawing.Measure(viewport);
        interactionLayer.Measure(new Size(width, Math.Max(height, contentHeight)));
        return viewport;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (viewport != finalSize)
        {
            viewport = finalSize;
            ComputeLayout(force: true);
            offset = Math.Clamp(offset, 0, Math.Max(0, Extent.Height - viewport.Height));
            scrollTranslation.Y = -offset;
            drawingTranslation.Y = drawingOffset - offset;
            RealizeTargets(force: true);
            RefreshVisibleImages();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
        drawing.Arrange(new Rect(finalSize));
        interactionLayer.Arrange(new Rect(0, 0, finalSize.Width, Math.Max(finalSize.Height, contentHeight)));
        PositionFooter();
        return finalSize;
    }

    private void ComputeLayout(bool force = false)
    {
        var width = Math.Max(150, viewport.Width);
        var refWidth = layoutViewportWidth > 0 ? layoutViewportWidth : width;
        var wide = refWidth >= 720;
        columns = refWidth >= 1024 ? 4 : wide ? 3 : 2;
        gap = wide ? 14 : 10;
        cardWidth = Math.Floor((width - gap * (columns - 1)) / columns);
        previewHeight = Math.Round(cardWidth * 1.12);
        cardHeight = previewHeight + 12 + CardFooterHeight;

        var y = 0.0;
        if (featured is not null)
        {
            featuredPreviewHeight = Math.Clamp(Math.Round((width - 20) / (refWidth >= 1024 ? 3.8 : wide ? 3.0 : 2.15)), 110, 210);
            featuredHeight = featuredPreviewHeight + 18 + FeaturedFooterHeight;
            y += featuredHeight + 16;
        }
        else
        {
            featuredPreviewHeight = 0;
            featuredHeight = 0;
        }

        sectionTop = y;
        if (!string.IsNullOrEmpty(sectionTitle))
            y += SectionHeaderHeight;

        gridTop = y;
        if (items.Count > 0)
        {
            var rows = (items.Count - 1) / columns + 1;
            var rowGap = wide ? 16 : 12;
            y += rows * cardHeight + Math.Max(0, rows - 1) * rowGap;
        }

        footerTop = y + (items.Count > 0 || featured is not null ? 14 : 0);
        if (footerControl is { IsVisible: true })
            y = footerTop + FooterButtonHeight + 12;
        else if (items.Count > 0 || featured is not null)
            y += 16;

        contentHeight = y;
    }

    private double RowStride => cardHeight + ((layoutViewportWidth >= 720) ? 16 : 12);

    private Rect FeaturedBounds() => new(0, 0, Math.Max(150, viewport.Width), featuredHeight);

    private Rect CardBounds(int index)
    {
        var row = index / columns;
        var col = index % columns;
        return new Rect(col * (cardWidth + gap), gridTop + row * RowStride, cardWidth, cardHeight);
    }

    private (int First, int End) GridRange(double top, double bottom)
    {
        if (items.Count == 0 || bottom <= gridTop || RowStride <= 0) return (0, 0);
        var stride = RowStride;
        var totalRows = (items.Count - 1) / columns + 1;
        var firstRow = Math.Clamp((int)Math.Floor((top - gridTop) / stride), 0, totalRows - 1);
        var lastRow = Math.Clamp((int)Math.Floor((bottom - gridTop) / stride), 0, totalRows - 1);
        if (top > gridTop + totalRows * stride) return (0, 0);
        return (firstRow * columns, Math.Min(items.Count, (lastRow + 1) * columns));
    }

    private (bool Featured, int First, int End) VisibleRange()
    {
        var top = offset;
        var bottom = offset + viewport.Height;
        var showFeatured = featured is not null && featuredHeight > 0 && featuredHeight >= top && 0 <= bottom;
        var (first, end) = GridRange(top, bottom);
        return (showFeatured, first, end);
    }

    private (bool Featured, int First, int End) ComputeRealizationRange()
    {
        var overscan = Math.Max(180, RowStride);
        var top = offset - overscan;
        var bottom = offset + viewport.Height + overscan;
        var showFeatured = featured is not null && featuredHeight > 0 && featuredHeight >= top && 0 <= bottom;
        var (first, end) = GridRange(top, bottom);
        return (showFeatured, first, end);
    }

    private void ClearRealizedTargets()
    {
        foreach (var target in realized.Values)
        {
            interactionLayer.Children.Remove(target);
            target.Model = null;
            if (spareTargets.Count < 48) spareTargets.Push(target);
        }
        realized.Clear();
        realizedRange = default;
    }

    private void RealizeTargets(bool force = false)
    {
        var range = ComputeRealizationRange();
        if (!force && range == realizedRange) return;
        realizedRange = range;

        var wanted = new List<(string Key, MobileTemplateCardModel Model, Rect Bounds)>();
        if (range.Featured && featured is not null)
            wanted.Add(("f:" + featured.Id, featured, FeaturedBounds()));
        for (var i = range.First; i < range.End; i++)
            wanted.Add(("c:" + items[i].Id, items[i], CardBounds(i)));

        var wantedKeys = new HashSet<string>(wanted.Count, StringComparer.Ordinal);
        foreach (var entry in wanted) wantedKeys.Add(entry.Key);

        foreach (var key in realized.Keys.Where(k => !wantedKeys.Contains(k)).ToArray())
        {
            var target = realized[key];
            realized.Remove(key);
            interactionLayer.Children.Remove(target);
            target.Model = null;
            if (spareTargets.Count < 48) spareTargets.Push(target);
        }

        foreach (var (key, model, bounds) in wanted)
        {
            if (!realized.TryGetValue(key, out var target))
            {
                if (!spareTargets.TryPop(out target)) target = new CardHitTarget(this);
                realized[key] = target;
                interactionLayer.Children.Add(target);
            }
            target.Bind(model, bounds);
        }
        PositionFooter();
    }

    private void PositionFooter()
    {
        if (footerControl is null) return;
        Canvas.SetLeft(footerControl, 0);
        Canvas.SetTop(footerControl, footerTop);
        footerControl.Width = Math.Max(150, viewport.Width);
    }

    private void InvalidateCanvas()
    {
        drawingOffset = offset;
        drawingTranslation.Y = 0;
        drawing.InvalidateVisual();
    }

    private void DrawAll(DrawingContext context)
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var viewTop = drawingOffset;
        var viewBottom = drawingOffset + viewport.Height;

        if (featured is not null && featuredHeight > 0 && featuredHeight >= viewTop && 0 <= viewBottom)
            DrawFeaturedCard(context, featured, FeaturedBounds().Translate(new Vector(0, -drawingOffset)), dark);

        if (!string.IsNullOrEmpty(sectionTitle) && sectionTop + SectionHeaderHeight >= viewTop && sectionTop <= viewBottom)
        {
            var ink = dark ? DarkInk : LightInk;
            var heading = Format(sectionTitle, Math.Max(40, viewport.Width), 15, ink, FontWeight.SemiBold);
            heading.Draw(context, new Point(2, sectionTop - drawingOffset + 4));
        }

        var (first, end) = GridRange(viewTop, viewBottom);
        for (var i = first; i < end; i++)
            DrawCard(context, items[i], CardBounds(i).Translate(new Vector(0, -drawingOffset)), dark);
    }

    private void DrawFeaturedCard(DrawingContext context, MobileTemplateCardModel model, Rect bounds, bool dark)
    {
        var cardSurface = dark ? DarkCard : LightCard;
        var matte = dark ? DarkMatte : LightMatte;
        var ink = dark ? DarkInk : LightInk;
        var muted = dark ? DarkMuted : LightMuted;
        var border = dark ? DarkBorder : LightBorder;
        var shadow = dark ? DarkCardShadow : LightCardShadow;
        var amber = dark ? AmberDark : Amber;
        var amberSoft = dark ? AmberSoftDark : AmberSoftLight;
        var amberText = dark ? AmberTextDark : AmberTextLight;

        context.DrawRectangle(cardSurface, border, new RoundedRect(bounds, 18), shadow);

        var preview = new Rect(bounds.X + 10, bounds.Y + 10, Math.Max(20, bounds.Width - 20), featuredPreviewHeight);
        var previewShape = new RoundedRect(preview, 13);
        context.DrawRectangle(matte, null, previewShape);
        using (context.PushClip(previewShape))
        {
            if (loadedBitmaps.TryGetValue(CacheKey(model), out var bitmap) && bitmap is not null)
                DrawUniformImage(context, bitmap, preview.Deflate(8));
            else
                DrawIcon(context, ImageIcon, preview.Center, 28, muted);
        }

        // Top-left warm amber featured ribbon pill
        if (!string.IsNullOrEmpty(model.FeaturedRibbon))
        {
            var ribbonText = Format(model.FeaturedRibbon, preview.Width * 0.5, 10.5, amberText, FontWeight.SemiBold);
            var pill = new Rect(preview.X + 9, preview.Y + 9, ribbonText.Width + 28, 22);
            context.DrawRectangle(cardSurface, null, new RoundedRect(pill, 11));
            context.DrawRectangle(amberSoft, null, new RoundedRect(pill, 11));
            DrawIcon(context, SparkleIcon, new Point(pill.X + 12, pill.Center.Y), 11, amberText);
            ribbonText.Draw(context, new Point(pill.X + 21, pill.Center.Y - ribbonText.Height / 2));
        }

        if (model.Downloaded)
        {
            var checkBadge = new Rect(preview.Right - 31, preview.Y + 9, 22, 22);
            context.DrawRectangle(amber, null, new RoundedRect(checkBadge, 11));
            DrawIcon(context, CheckIcon, checkBadge.Center, 12, AmberInk);
        }

        // Bottom footer: title + creator/downloads on left, crisp CTA pill on right
        var footerTopY = preview.Bottom + 8;
        var ctaRect = new Rect(bounds.Right - 72, footerTopY + (FeaturedFooterHeight - 30) / 2, 58, 30);
        var ctaBg = dark ? LightCard : LightInk;
        var ctaFg = dark ? LightInk : Brushes.White;
        context.DrawRectangle(ctaBg, null, new RoundedRect(ctaRect, 15));
        var ctaLabel = Format("查看", 48, 12, ctaFg, FontWeight.SemiBold);
        ctaLabel.Draw(context, new Point(ctaRect.Center.X - ctaLabel.Width / 2, ctaRect.Center.Y - ctaLabel.Height / 2));

        var textX = bounds.X + 14;
        var textWidth = Math.Max(40, ctaRect.X - textX - 10);
        var titleLayout = Format(model.Title, textWidth, 15, ink, FontWeight.SemiBold);
        titleLayout.Draw(context, new Point(textX, footerTopY + 10));

        var subY = footerTopY + 10 + titleLayout.Height + 4;
        var subX = textX;
        if (model.Verified)
        {
            DrawIcon(context, SealCheckIcon, new Point(subX + 6.5, subY + 7), 13, amber);
            subX += 16;
        }
        var subText = string.IsNullOrEmpty(model.MetaRight) ? model.Subtitle : $"{model.Subtitle} · {model.MetaRight} 次下载";
        var subLayout = Format(subText, Math.Max(20, ctaRect.X - subX - 10), 11.5, muted, FontWeight.Normal);
        subLayout.Draw(context, new Point(subX, subY));
    }

    private void DrawCard(DrawingContext context, MobileTemplateCardModel model, Rect bounds, bool dark)
    {
        var cardSurface = dark ? DarkCard : LightCard;
        var matte = dark ? DarkMatte : LightMatte;
        var ink = dark ? DarkInk : LightInk;
        var muted = dark ? DarkMuted : LightMuted;
        var border = dark ? DarkBorder : LightBorder;
        var shadow = dark ? DarkCardShadow : LightCardShadow;
        var amber = dark ? AmberDark : Amber;

        context.DrawRectangle(cardSurface, border, new RoundedRect(bounds, 16), shadow);

        // Inset gallery preview showcase
        var preview = new Rect(bounds.X + 6, bounds.Y + 6, Math.Max(16, bounds.Width - 12), previewHeight);
        var previewShape = new RoundedRect(preview, 12);
        context.DrawRectangle(matte, null, previewShape);
        using (context.PushClip(previewShape))
        {
            if (loadedBitmaps.TryGetValue(CacheKey(model), out var bitmap) && bitmap is not null)
                DrawUniformImage(context, bitmap, preview.Deflate(6));
            else
                DrawIcon(context, ImageIcon, preview.Center, 24, muted);
        }

        // Top-left recommended badge
        if (model.Recommended)
        {
            var pill = new Rect(preview.X + 7, preview.Y + 7, 22, 22);
            context.DrawRectangle(amber, null, new RoundedRect(pill, 11));
            DrawIcon(context, SparkleIcon, pill.Center, 12, AmberInk);
        }

        // Top-right downloaded check badge
        if (model.Downloaded)
        {
            var pill = new Rect(preview.Right - 29, preview.Y + 7, 22, 22);
            context.DrawRectangle(amber, null, new RoundedRect(pill, 11));
            DrawIcon(context, CheckIcon, pill.Center, 12, AmberInk);
        }

        // Bottom-left subtle canvas/slot tag for local templates
        if (!string.IsNullOrEmpty(model.CornerTag))
        {
            var tagText = Format(model.CornerTag, preview.Width - 18, 9.5, Brushes.White, FontWeight.Medium);
            var tagRect = new Rect(preview.X + 6, preview.Bottom - 23, Math.Min(preview.Width - 12, tagText.Width + 12), 17);
            context.DrawRectangle(DarkPillBg, null, new RoundedRect(tagRect, 8.5));
            tagText.Draw(context, new Point(tagRect.X + 6, tagRect.Center.Y - tagText.Height / 2));
        }

        // Footer: title + creator/meta row
        var footerX = bounds.X + 10;
        var footerWidth = Math.Max(20, bounds.Width - 20);
        var titleY = preview.Bottom + 9;
        var titleLayout = Format(model.Title, footerWidth, 13.5, ink, FontWeight.SemiBold);
        titleLayout.Draw(context, new Point(footerX, titleY));

        var metaY = titleY + titleLayout.Height + 4;
        var rightReserved = 0.0;
        if (!string.IsNullOrEmpty(model.MetaRight))
        {
            var rightLayout = Format(model.MetaRight, footerWidth * 0.45, 10.5, muted, FontWeight.Medium);
            var iconWidth = model.IsLocal ? 0 : 12;
            rightReserved = rightLayout.Width + iconWidth + 6;
            var rightX = bounds.Right - 10 - rightLayout.Width;
            if (!model.IsLocal)
                DrawIcon(context, DownloadIcon, new Point(rightX - 7, metaY + rightLayout.Height / 2 + 0.5), 10.5, muted);
            rightLayout.Draw(context, new Point(rightX, metaY));
        }

        var subX = footerX;
        if (model.Verified)
        {
            DrawIcon(context, SealCheckIcon, new Point(subX + 6, metaY + 6.5), 12, amber);
            subX += 15;
        }
        var subAvailable = Math.Max(16, footerWidth - (subX - footerX) - rightReserved);
        var subLayout = Format(model.Subtitle, subAvailable, 11, muted, FontWeight.Normal);
        subLayout.Draw(context, new Point(subX, metaY));
    }

    private static void DrawUniformImage(DrawingContext context, IImage image, Rect frame)
    {
        if (frame.Width <= 0 || frame.Height <= 0 || image.Size.Width <= 0 || image.Size.Height <= 0) return;
        var scale = Math.Min(frame.Width / image.Size.Width, frame.Height / image.Size.Height);
        var drawW = image.Size.Width * scale;
        var drawH = image.Size.Height * scale;
        var dest = new Rect(frame.X + (frame.Width - drawW) / 2, frame.Y + (frame.Height - drawH) / 2, drawW, drawH);
        context.DrawImage(image, new Rect(image.Size), dest);
    }

    private static void DrawIcon(DrawingContext context, Geometry icon, Point center, double size, IBrush brush)
    {
        using var transform = context.PushTransform(Matrix.CreateScale(size / 256, size / 256)
            * Matrix.CreateTranslation(center.X - size / 2, center.Y - size / 2));
        context.DrawGeometry(brush, null, icon);
    }

    private TextLayout Format(string text, double width, double size, IBrush brush, FontWeight weight)
    {
        var key = new TextKey(text, (int)Math.Max(1, Math.Floor(width)), size, brush, weight);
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

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ClearTextLayouts();
        base.OnDetachedFromVisualTree(e);
    }

    private readonly record struct TextKey(string Text, int Width, double Size, IBrush Brush, FontWeight Weight);

    private sealed class DrawingLayer(MobileTemplateFastList owner) : Control
    {
        public override void Render(DrawingContext context) => owner.DrawAll(context);
    }

    // Template-less hit/accessibility target (zero visual children), recycled just like FastFileList.Tile.
    internal sealed class CardHitTarget : Button, ICustomHitTest
    {
        public MobileTemplateCardModel? Model { get; set; }

        public CardHitTarget(MobileTemplateFastList owner)
        {
            Template = null;
            Padding = default;
            MinWidth = MinHeight = 0;
            FocusAdorner = null;
            VerticalContentAlignment = VerticalAlignment.Center;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Click += (_, _) =>
            {
                if (Model is { } model) owner.CardActivated?.Invoke(model);
            };
        }

        public void Bind(MobileTemplateCardModel model, Rect bounds)
        {
            Model = model;
            Canvas.SetLeft(this, bounds.X);
            Canvas.SetTop(this, bounds.Y);
            Width = bounds.Width;
            Height = bounds.Height;
            AutomationProperties.SetName(this, (model.IsFeatured ? "查看精选模板 " : "查看模板 ") + model.Title);
        }

        protected override Type StyleKeyOverride => typeof(Button);
        bool ICustomHitTest.HitTest(Point point) => new Rect(Bounds.Size).Contains(point);
    }
}
