using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Watermark.Avalonia.Controls;

/// <summary>
/// Shared cool-white translucent frosted surfaces, etched typography helpers,
/// and dashed ghost-folder tile matching <see cref="FrostedFolderControl"/> Light theme.
/// </summary>
public static class FrostedOverviewChrome
{
    public static readonly IBrush StudioBackdrop = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0.25, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#F2F5F9"), 0),
            new GradientStop(Color.Parse("#F7F9FC"), 0.52),
            new GradientStop(Color.Parse("#F3F6FA"), 1)
        }
    };

    public static readonly IBrush CardFill = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#E6FFFFFF"), 0),
            new GradientStop(Color.Parse("#CEF4F7FB"), 0.58),
            new GradientStop(Color.Parse("#BFEBF1F7"), 1)
        }
    };

    public static readonly IBrush CardDropActiveFill = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#F4EFF6FF"), 0),
            new GradientStop(Color.Parse("#E0E5EEFC"), 1)
        }
    };

    public static readonly IBrush CardBorder = StudioTheme.Brush("#180F172A");
    public static readonly IBrush CardDropActiveBorder = StudioTheme.Brush("#702463D4");
    public static readonly IBrush HairlineBorder = StudioTheme.Brush("#110F172A");
    public static readonly IBrush FooterBackground = StudioTheme.Brush("#D4F7F9FC");
    public static readonly IBrush SegmentTrackFill = StudioTheme.Brush("#B8FFFFFF");
    public static readonly IBrush InputFill = StudioTheme.Brush("#CCFFFFFF");
    public static readonly IBrush InkEtchedPrimary = StudioTheme.Brush("#E60F172A");
    public static readonly IBrush InkEtchedSecondary = StudioTheme.Brush("#CC475569");
    public static readonly IBrush InkEtchedMuted = StudioTheme.Brush("#A864748B");

    public static readonly BoxShadows FrostedCardShadow =
        BoxShadows.Parse("0 6 18 -8 #1C0F172A, 0 1 3 0 #100F172A, inset 0 1 0 0 #E6FFFFFF");

    public static readonly BoxShadows FrostedPillShadow =
        BoxShadows.Parse("0 2 6 -2 #140F172A, inset 0 1 0 0 #EBFFFFFF");

    public static TextBlock CreateEtchedText(
        string text,
        double fontSize,
        FontWeight weight,
        IBrush? foreground = null,
        double letterSpacing = 0,
        bool mono = false)
    {
        return new TextBlock
        {
            Text = text,
            FontFamily = mono ? StudioTheme.MonoFont : StudioTheme.UiFont,
            FontSize = fontSize,
            FontWeight = weight,
            Foreground = foreground ?? InkEtchedPrimary,
            LetterSpacing = letterSpacing,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    /// <summary>Zero-offscreen-layer 1px white-bevel etched display title matching frosted acrylic typography.</summary>
    public static Control CreateEtchedDisplayTitle(string text, double fontSize = 23)
    {
        var highlight = new TextBlock
        {
            Text = text,
            FontFamily = StudioTheme.UiFont,
            FontSize = fontSize,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.Brush("#E0FFFFFF"),
            Margin = new Thickness(0, 1, 0, -1),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        var foreground = new TextBlock
        {
            Text = text,
            FontFamily = StudioTheme.UiFont,
            FontSize = fontSize,
            FontWeight = FontWeight.SemiBold,
            Foreground = InkEtchedPrimary,
            VerticalAlignment = VerticalAlignment.Center
        };
        return new Grid { VerticalAlignment = VerticalAlignment.Center, Children = { highlight, foreground } };
    }

    public static TextBlock CreateArchivalCode(string text, double fontSize = 10.5) =>
        CreateEtchedText(text, fontSize, FontWeight.SemiBold, InkEtchedMuted, letterSpacing: 1.05, mono: true);

    public static Border CreateFrostedPill(string text, Color foreground, Color tintBackground, double fontSize = 10.5)
    {
        var label = new TextBlock
        {
            Text = text,
            FontFamily = StudioTheme.UiFont,
            FontSize = fontSize,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(foreground),
            VerticalAlignment = VerticalAlignment.Center
        };
        var tinted = new Border
        {
            Background = new SolidColorBrush(tintBackground),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(8, 2),
            Child = label
        };
        return new Border
        {
            Background = StudioTheme.Brush("#D6FFFFFF"),
            BorderBrush = new SolidColorBrush(Color.FromArgb(46, foreground.R, foreground.G, foreground.B)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(999),
            BoxShadow = FrostedPillShadow,
            VerticalAlignment = VerticalAlignment.Center,
            Child = tinted
        };
    }

    public static Border CreateFrostedCard(Control child, bool dashed = false, Thickness? padding = null)
    {
        Control body = child;
        if (dashed)
        {
            var dashRect = new Rectangle
            {
                Stroke = StudioTheme.Brush("#26475569"),
                StrokeThickness = 1,
                StrokeDashArray = [4, 3.5],
                RadiusX = 8,
                RadiusY = 8,
                Margin = new Thickness(4.5),
                IsHitTestVisible = false
            };
            var padded = new Border
            {
                Padding = padding ?? new Thickness(15, 12),
                Child = child
            };
            body = new Grid { Children = { dashRect, padded } };
        }
        else
        {
            body = new Border
            {
                Padding = padding ?? new Thickness(15, 12),
                Child = child
            };
        }

        return new Border
        {
            Background = CardFill,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            BoxShadow = FrostedCardShadow,
            Child = body
        };
    }

    /// <summary>Lightweight vector preview of two layered V2 camera-frame watermark cards.</summary>
    public static Control CreateTemplateStudioPreview()
    {
        static Border MiniFrame(string topHex, string bottomHex, double angle, double offsetX, double offsetY)
        {
            var photo = new Border
            {
                Height = 12,
                CornerRadius = new CornerRadius(1.5),
                Background = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.Parse(topHex), 0),
                        new GradientStop(Color.Parse(bottomHex), 1)
                    }
                }
            };
            var exifBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Margin = new Thickness(1, 2, 1, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new Border { Width = 8, Height = 1.6, CornerRadius = new CornerRadius(0.8), Background = StudioTheme.Brush("#66475569") },
                    new Border { Width = 4, Height = 1.6, CornerRadius = new CornerRadius(0.8), Background = StudioTheme.Brush("#40475569") }
                }
            };
            return new Border
            {
                Width = 24,
                Height = 22,
                Padding = new Thickness(2, 2, 2, 1.5),
                CornerRadius = new CornerRadius(3.5),
                Background = StudioTheme.Brush("#EEFFFFFF"),
                BorderBrush = StudioTheme.Brush("#220F172A"),
                BorderThickness = new Thickness(0.8),
                BoxShadow = BoxShadows.Parse("0 2 4 -1 #1C0F172A"),
                RenderTransform = new TransformGroup
                {
                    Children =
                    {
                        new RotateTransform(angle),
                        new TranslateTransform(offsetX, offsetY)
                    }
                },
                Child = new StackPanel { Children = { photo, exifBar } }
            };
        }

        return new Grid
        {
            Width = 46,
            Height = 24,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            IsHitTestVisible = false,
            Children =
            {
                MiniFrame("#94A3B8", "#CBD5E1", -7, -5, 0.5),
                MiniFrame("#64748B", "#93C5FD", 6, 7, -0.5)
            }
        };
    }

    public static Button CreateCompactFrostedButton(string label, string? icon, Func<Task> onClick, string? automationName = null, bool primary = false)
    {
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (!string.IsNullOrWhiteSpace(icon))
        {
            var glyph = new PhosphorIcon(icon) { Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(glyph, primary ? Brushes.White : InkEtchedSecondary);
            content.Children.Add(glyph);
        }
        content.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            LineHeight = 16,
            FontWeight = primary ? FontWeight.SemiBold : FontWeight.Medium,
            Foreground = primary ? Brushes.White : InkEtchedPrimary,
            VerticalAlignment = VerticalAlignment.Center
        });
        var button = new Button
        {
            Content = content,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Classes = { primary ? "frosted-primary-btn" : "frosted-pill-btn", "compact-chip" }
        };
        if (primary)
        {
            button.Height = button.MinHeight = 26;
            button.Padding = new Thickness(11, 0);
        }
        if (!string.IsNullOrWhiteSpace(automationName))
            global::Avalonia.Automation.AutomationProperties.SetName(button, automationName);
        button.Click += async (_, _) => await onClick();
        return button;
    }
}

/// <summary>
/// Dashed translucent cool-frosted placeholder folder tile ("+ 新建图库") rendered to match
/// the exact geometry and label rhythm of <see cref="FrostedFolderControl"/> without inflating its visual count.
/// </summary>
public sealed class FrostedGhostFolderControl : Control
{
    private const double StageAspect = 0.82;
    private const double TilePadTop = 20;
    private const double TilePadBottom = 16;
    private const double TilePadHorizontal = 14;
    private const double StageBottomGap = 11;
    private const double LabelBlockHeight = 40;

    private static readonly SKPathEffect DashedOutline = SKPathEffect.CreateDash([4.5f, 3.5f], 0);
    private static readonly Lazy<SKTypeface> TitleFace = new(() =>
        SKTypeface.FromFamilyName("PingFang SC", SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
        ?? SKTypeface.FromFamilyName("Microsoft YaHei", SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
        ?? SKTypeface.Default);
    private static readonly Lazy<SKTypeface> SubFace = new(() =>
        SKTypeface.FromFamilyName("PingFang SC", SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
        ?? SKTypeface.FromFamilyName("Microsoft YaHei", SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
        ?? SKTypeface.Default);

    private bool hovered;

    public double FolderSize { get; set; } = 152;
    public string Title { get; set; } = "新建图库";
    public string Subtitle { get; set; } = "添加文件夹或外置卷";

    public FrostedGhostFolderControl()
    {
        ClipToBounds = false;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        hovered = true;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        hovered = false;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = Math.Clamp(FolderSize, 100, 340);
        var stageH = size * StageAspect;
        var minW = size + TilePadHorizontal * 2 + 28;
        var desiredW = double.IsFinite(availableSize.Width) && availableSize.Width > 0
            ? Math.Max(minW, availableSize.Width)
            : minW;
        var desiredH = TilePadTop + stageH + StageBottomGap + LabelBlockHeight + TilePadBottom;
        return new Size(desiredW, desiredH);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        var folderW = (float)Math.Clamp(FolderSize, 100, 340);
        var folderH = (float)(folderW * StageAspect);
        var stageX = (float)((bounds.Width - folderW) * 0.5);
        var stageY = (float)TilePadTop;
        var stageRect = new SKRect(stageX, stageY, stageX + folderW, stageY + folderH);

        context.Custom(new GhostFolderDrawOp(bounds.Inflate(8), bounds, stageRect, hovered, Title, Subtitle));
    }

    private sealed class GhostFolderDrawOp(
        Rect bounds, Rect tileBounds, SKRect stageRect, bool hovered, string title, string subtitle) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public void Dispose() { }
        public bool Equals(ICustomDrawOperation? other) => false;
        public bool HitTest(Point p) => tileBounds.Contains(p);

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature leaseFeature)
                return;
            using var lease = leaseFeature.Lease();
            var canvas = lease.SkCanvas;
            var save = canvas.Save();
            try
            {
                var w = stageRect.Width;
                var h = stageRect.Height;
                var lift = hovered ? -2.5f : 0f;

                canvas.Save();
                canvas.Translate(stageRect.MidX, stageRect.MidY + lift);
                canvas.RotateDegrees(hovered ? -1.8f : -3.2f);
                canvas.Translate(-w * 0.5f, -h * 0.5f);

                using var path = BuildGhostFolderPath(w, h);

                // Soft cool shadow
                using (var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, hovered ? 9f : 6f))
                using (var shadow = new SKPaint
                {
                    IsAntialias = true,
                    MaskFilter = blur,
                    Color = new SKColor(15, 23, 42, hovered ? (byte)28 : (byte)16)
                })
                {
                    canvas.Save();
                    canvas.Translate(0, hovered ? 7f : 4f);
                    canvas.DrawPath(path, shadow);
                    canvas.Restore();
                }

                // Translucent frosted outline fill
                using (var fill = new SKPaint
                {
                    IsAntialias = true,
                    Style = SKPaintStyle.Fill,
                    Shader = SKShader.CreateLinearGradient(
                        new SKPoint(0, 0),
                        new SKPoint(w, h),
                        [
                            new SKColor(255, 255, 255, hovered ? (byte)185 : (byte)138),
                            new SKColor(238, 243, 250, hovered ? (byte)155 : (byte)108)
                        ],
                        SKShaderTileMode.Clamp)
                })
                    canvas.DrawPath(path, fill);

                // Inner bright glass rim
                using (var rim = new SKPaint
                {
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 1.2f,
                    Color = new SKColor(255, 255, 255, hovered ? (byte)230 : (byte)185)
                })
                    canvas.DrawPath(path, rim);

                // Dashed archival stitch outline
                using (var dash = new SKPaint
                {
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 1.25f,
                    PathEffect = DashedOutline,
                    Color = new SKColor(71, 85, 105, hovered ? (byte)145 : (byte)96)
                })
                    canvas.DrawPath(path, dash);

                // Subtle twin rivet outlines on left spine
                var rivetX = w * 0.085f;
                var rivetR = Math.Clamp(w * 0.022f, 2.4f, 3.4f);
                using (var rivetStroke = new SKPaint
                {
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 1f,
                    Color = new SKColor(100, 116, 139, hovered ? (byte)120 : (byte)78)
                })
                {
                    canvas.DrawCircle(rivetX, h * 0.30f, rivetR, rivetStroke);
                    canvas.DrawCircle(rivetX, h * 0.70f, rivetR, rivetStroke);
                }

                // Centered crisp "+" icon
                var cx = w * 0.52f;
                var cy = h * 0.52f;
                var arm = Math.Clamp(w * 0.082f, 10f, 15f);
                using (var plus = new SKPaint
                {
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 1.85f,
                    StrokeCap = SKStrokeCap.Round,
                    Color = new SKColor(71, 85, 105, hovered ? (byte)205 : (byte)142)
                })
                {
                    canvas.DrawLine(cx - arm, cy, cx + arm, cy, plus);
                    canvas.DrawLine(cx, cy - arm, cx, cy + arm, plus);
                }

                canvas.Restore();

                // Matching etched title & subtitle below
                var centerX = (float)(tileBounds.Width * 0.5);
                var titleTop = stageRect.Bottom + (float)StageBottomGap + 3f;
                using var highlight = new SKPaint { Color = new SKColor(255, 255, 255, 215), IsAntialias = true };

                using (var tFont = new SKFont(TitleFace.Value, 13.2f) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias })
                using (var tPaint = new SKPaint { Color = new SKColor(30, 41, 59, hovered ? (byte)238 : (byte)195), IsAntialias = true })
                {
                    var baseline = titleTop - tFont.Metrics.Ascent;
                    canvas.DrawText(title, centerX, baseline + 0.9f, SKTextAlign.Center, tFont, highlight);
                    canvas.DrawText(title, centerX, baseline, SKTextAlign.Center, tFont, tPaint);
                }

                using (var sFont = new SKFont(SubFace.Value, 11.2f) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias })
                using (var sPaint = new SKPaint { Color = new SKColor(100, 116, 139, 215), IsAntialias = true })
                {
                    var baseline = titleTop + 18.5f - sFont.Metrics.Ascent;
                    canvas.DrawText(subtitle, centerX, baseline + 0.75f, SKTextAlign.Center, sFont, highlight);
                    canvas.DrawText(subtitle, centerX, baseline, SKTextAlign.Center, sFont, sPaint);
                }
            }
            finally
            {
                canvas.RestoreToCount(save);
            }
        }

        private static SKPath BuildGhostFolderPath(float w, float h)
        {
            var r = Math.Clamp(w * 0.075f, 9f, 14f);
            var notchCenter = w * 0.52f;
            var notchHalfW = w * 0.12f;
            var notchDepth = h * 0.085f;

            var path = new SKPath();
            path.MoveTo(r, 0);
            path.LineTo(notchCenter - notchHalfW, 0);
            path.CubicTo(
                notchCenter - notchHalfW * 0.55f, 0,
                notchCenter - notchHalfW * 0.45f, notchDepth,
                notchCenter, notchDepth);
            path.CubicTo(
                notchCenter + notchHalfW * 0.45f, notchDepth,
                notchCenter + notchHalfW * 0.55f, 0,
                notchCenter + notchHalfW, 0);
            path.LineTo(w - r, 0);
            path.QuadTo(w, 0, w, r);
            path.LineTo(w, h - r);
            path.QuadTo(w, h, w - r, h);
            path.LineTo(r, h);
            path.QuadTo(0, h, 0, h - r);
            path.LineTo(0, r);
            path.QuadTo(0, 0, r, 0);
            path.Close();
            return path;
        }
    }
}
