using SkiaSharp;

namespace Watermark.Avalonia.Controls;

/// <summary>Built-in Skia vector artworks reproducing the 6 demo folders (18 cards) from the design prototype.</summary>
public static class FrostedFolderArtworks
{
    public static IReadOnlyList<FrostedFolderItem> CreateDemoFolders() =>
    [
        new()
        {
            Id = "portfolio",
            Name = "Creative Portfolio",
            Subtitle = "12 项 · 3 预览",
            Code = "01 / PORTFOLIO",
            Cards =
            [
                new() { Title = "Editorial Portrait", VectorRenderer = DrawEditorialPortrait },
                new() { Title = "Bauhaus Study", VectorRenderer = DrawBauhausStudy },
                new() { Title = "Gallery Exhibition", VectorRenderer = DrawGalleryExhibition }
            ]
        },
        new()
        {
            Id = "coastal",
            Name = "Coastal Escapes",
            Subtitle = "24 项 · 3 预览",
            Code = "02 / COASTAL",
            Cards =
            [
                new() { Title = "Turquoise Cove", VectorRenderer = DrawTurquoiseCove },
                new() { Title = "Mediterranean Arch", VectorRenderer = DrawMediterraneanArch },
                new() { Title = "Golden Dunes", VectorRenderer = DrawGoldenDunes }
            ]
        },
        new()
        {
            Id = "alpine",
            Name = "Alpine & Sunset",
            Subtitle = "18 项 · 3 预览",
            Code = "03 / ALPINE",
            Cards =
            [
                new() { Title = "Amber Peaks", VectorRenderer = DrawAmberPeaks },
                new() { Title = "Misty Pine Valley", VectorRenderer = DrawMistyPineValley },
                new() { Title = "Twilight Lake", VectorRenderer = DrawTwilightLake }
            ]
        },
        new()
        {
            Id = "arch",
            Name = "Modernist Arch",
            Subtitle = "15 项 · 3 预览",
            Code = "04 / ARCH",
            Cards =
            [
                new() { Title = "Terracotta Facade", VectorRenderer = DrawTerracottaFacade },
                new() { Title = "Concrete Light", VectorRenderer = DrawConcreteLight },
                new() { Title = "Pastel Courtyard", VectorRenderer = DrawPastelCourtyard }
            ]
        },
        new()
        {
            Id = "branding",
            Name = "Visual Identity",
            Subtitle = "31 项 · 3 预览",
            Code = "05 / BRAND",
            Cards =
            [
                new() { Title = "Swiss Poster", VectorRenderer = DrawSwissPoster },
                new() { Title = "Color System", VectorRenderer = DrawColorSystem },
                new() { Title = "Editorial Grid", VectorRenderer = DrawEditorialGrid }
            ]
        },
        new()
        {
            Id = "botanical",
            Name = "Botanical Print",
            Subtitle = "9 项 · 3 预览",
            Code = "06 / FLORA",
            Cards =
            [
                new() { Title = "Olive Branch", VectorRenderer = DrawOliveBranch },
                new() { Title = "Desert Terracotta", VectorRenderer = DrawDesertTerracotta },
                new() { Title = "Pressed Fern", VectorRenderer = DrawPressedFern }
            ]
        }
    ];

    /// <summary>Maps a 200x260 viewBox with SVG preserveAspectRatio="xMidYMid meet" (or cover) into target rect.</summary>
    private static void DrawInViewBox(SKCanvas canvas, SKRect dest, Action<SKCanvas> draw)
    {
        const float vbW = 200f;
        const float vbH = 260f;
        // Match SVG default preserveAspectRatio="xMidYMid slice" / uniform fill so cards never show side bars
        var scale = Math.Max(dest.Width / vbW, dest.Height / vbH);
        var drawW = vbW * scale;
        var drawH = vbH * scale;
        var dx = dest.Left + (dest.Width - drawW) * 0.5f;
        var dy = dest.Top + (dest.Height - drawH) * 0.5f;

        var save = canvas.Save();
        try
        {
            canvas.ClipRect(dest, antialias: true);
            canvas.Translate(dx, dy);
            canvas.Scale(scale, scale);
            draw(canvas);
        }
        finally
        {
            canvas.RestoreToCount(save);
        }
    }

    private static SKColor Hex(string hex, byte alpha = 255)
    {
        var c = SKColor.Parse(hex);
        return alpha == 255 ? c : c.WithAlpha(alpha);
    }

    private static SKPaint Fill(SKColor color) => new() { Color = color, IsAntialias = true, Style = SKPaintStyle.Fill };

    private static SKPaint Stroke(SKColor color, float width, SKStrokeCap cap = SKStrokeCap.Butt) =>
        new() { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeCap = cap };

    // -------------------------------------------------------------------------
    // Folder 1: Creative Portfolio
    // -------------------------------------------------------------------------
    private static void DrawEditorialPortrait(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using var bg = Fill(Hex("#FAF8F5"));
        c.DrawRect(0, 0, 200, 260, bg);

        using (var p = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new(10, 10), new(132, 155), [Hex("#1D6F8A"), Hex("#0E3B4E")], SKShaderTileMode.Clamp)
        })
            c.DrawRoundRect(new SKRect(10, 10, 132, 155), 4, 4, p);

        using (var p = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new(72, 40), new(72, 112), [Hex("#F29F3D"), Hex("#D9532F")], SKShaderTileMode.Clamp)
        })
            c.DrawCircle(72, 76, 36, p);

        using (var path = new SKPath())
        using (var p = Fill(Hex("#E3643B")))
        {
            path.MoveTo(36, 155);
            path.CubicTo(36, 116, 108, 116, 108, 155);
            path.Close();
            c.DrawPath(path, p);
        }

        using (var p = Fill(Hex("#F4C152", 217))) c.DrawCircle(96, 52, 14, p);
        using (var p = Fill(Hex("#184E68"))) c.DrawRoundRect(new SKRect(138, 10, 190, 82), 4, 4, p);
        using (var p = Fill(Hex("#E87A3E"))) c.DrawCircle(164, 46, 16, p);

        using (var p = Fill(Hex("#E8A23E"))) c.DrawRoundRect(new SKRect(138, 90, 152, 112), 2, 2, p);
        using (var p = Fill(Hex("#D9532F"))) c.DrawRoundRect(new SKRect(157, 90, 171, 112), 2, 2, p);
        using (var p = Fill(Hex("#2A7B9B"))) c.DrawRoundRect(new SKRect(176, 90, 190, 112), 2, 2, p);

        using (var p = Fill(Hex("#E89D3C"))) c.DrawRoundRect(new SKRect(10, 164, 120, 248), 4, 4, p);

        var s = c.Save();
        c.RotateDegrees(-8, 53, 206);
        using (var p = Fill(Hex("#FAF8F5"))) c.DrawRoundRect(new SKRect(26, 180, 80, 232), 3, 3, p);
        using (var p = Fill(Hex("#2A7B9B"))) c.DrawRoundRect(new SKRect(33, 187, 73, 225), 2, 2, p);
        c.RestoreToCount(s);

        using (var p = Fill(Hex("#1F1F1D"))) c.DrawRoundRect(new SKRect(128, 172, 190, 178), 3, 3, p);
        using (var p = Fill(Hex("#7A7770"))) c.DrawRoundRect(new SKRect(128, 184, 174, 189), 2.5f, 2.5f, p);
        using (var p = Fill(Hex("#B5B1A8"))) c.DrawRoundRect(new SKRect(128, 196, 182, 200), 2, 2, p);
    });

    private static void DrawBauhausStudy(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(Hex("#F4F1EA"))) c.DrawRect(0, 0, 200, 260, p);
        using (var p = Fill(Hex("#D94E34"))) c.DrawCircle(72, 84, 52, p);
        using (var p = Fill(Hex("#1F4E79", 230))) c.DrawRect(96, 32, 82, 104, p);
        using (var path = new SKPath())
        using (var p = Fill(Hex("#EBB434")))
        {
            path.MoveTo(20, 156);
            path.LineTo(112, 156);
            path.LineTo(66, 236);
            path.Close();
            c.DrawPath(path, p);
        }
        using (var p = Fill(Hex("#1D1D1B"))) c.DrawCircle(144, 196, 38, p);
        using (var p = Fill(Hex("#F4F1EA"))) c.DrawCircle(144, 196, 16, p);
        using (var p = Fill(Hex("#1D1D1B"))) c.DrawRect(20, 20, 42, 6, p);
    });

    private static void DrawGalleryExhibition(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(Hex("#EAE6DF"))) c.DrawRect(0, 0, 200, 260, p);
        using (var p = Fill(Hex("#D8D2C7"))) c.DrawRect(0, 175, 200, 85, p);

        using (var fill = Fill(SKColors.White))
        using (var stroke = Stroke(Hex("#C5BEB2"), 2))
        {
            c.DrawRect(24, 42, 64, 92, fill);
            c.DrawRect(24, 42, 64, 92, stroke);
            c.DrawRect(112, 54, 64, 80, fill);
            c.DrawRect(112, 54, 64, 80, stroke);
        }
        using (var p = Fill(Hex("#2E5A6B"))) c.DrawCircle(56, 82, 20, p);
        using (var p = Fill(Hex("#D96B43"))) c.DrawRect(38, 106, 36, 14, p);
        using (var path = new SKPath())
        using (var p = Fill(Hex("#1F1F1D")))
        {
            path.MoveTo(122, 122);
            path.QuadTo(144, 68, 166, 122);
            path.Close();
            c.DrawPath(path, p);
        }
        using (var p = Fill(Hex("#B2ABA0"))) c.DrawRoundRect(new SKRect(68, 196, 132, 206), 2, 2, p);
    });

    // -------------------------------------------------------------------------
    // Folder 2: Coastal Escapes
    // -------------------------------------------------------------------------
    private static void DrawTurquoiseCove(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new(0, 0), new(0, 260),
                [Hex("#38BDF8"), Hex("#BAE6FD"), Hex("#0284C7")], [0f, 0.55f, 1f], SKShaderTileMode.Clamp)
        })
            c.DrawRect(0, 0, 200, 260, p);

        using (var p = Fill(Hex("#FEF08A", 230))) c.DrawCircle(148, 54, 22, p);

        using (var path = new SKPath())
        using (var p = Fill(Hex("#0EA5E9")))
        {
            path.MoveTo(0, 132);
            path.QuadTo(60, 120, 120, 136);
            path.QuadTo(180, 152, 200, 128);
            path.LineTo(200, 260);
            path.LineTo(0, 260);
            path.Close();
            c.DrawPath(path, p);
        }
        using (var path = new SKPath())
        using (var p = Fill(Hex("#06B6D4")))
        {
            path.MoveTo(0, 165);
            path.QuadTo(80, 148, 150, 172);
            path.QuadTo(190, 184, 200, 164);
            path.LineTo(200, 260);
            path.LineTo(0, 260);
            path.Close();
            c.DrawPath(path, p);
        }
        using (var path = new SKPath())
        using (var p = Fill(Hex("#FDE68A")))
        {
            path.MoveTo(90, 260);
            path.QuadTo(120, 190, 200, 175);
            path.LineTo(200, 260);
            path.Close();
            c.DrawPath(path, p);
        }
        using (var path = new SKPath())
        using (var p = Fill(Hex("#F5D08A")))
        {
            path.MoveTo(105, 260);
            path.QuadTo(135, 205, 200, 192);
            path.LineTo(200, 260);
            path.Close();
            c.DrawPath(path, p);
        }
    });

    private static void DrawMediterraneanArch(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(Hex("#F7EFE5"))) c.DrawRect(0, 0, 200, 260, p);
        using (var path = new SKPath())
        using (var p = Fill(Hex("#0284C7")))
        {
            path.MoveTo(40, 260);
            path.LineTo(40, 110);
            path.ArcTo(new SKRect(40, 50, 160, 170), 180, 180, false);
            path.LineTo(160, 260);
            path.Close();
            c.DrawPath(path, p);
        }
        using (var p = Fill(Hex("#0369A1"))) c.DrawRect(40, 185, 120, 75, p);
        using (var p = Fill(Hex("#FDE047"))) c.DrawCircle(100, 112, 20, p);
        using (var p = Fill(Hex("#E6D5C3"))) c.DrawRect(0, 220, 200, 40, p);
    });

    private static void DrawGoldenDunes(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new(0, 0), new(0, 260), [Hex("#FDBA74"), Hex("#FB923C")], SKShaderTileMode.Clamp)
        })
            c.DrawRect(0, 0, 200, 260, p);

        using (var path = new SKPath())
        using (var p = Fill(Hex("#D97706")))
        {
            path.MoveTo(0, 160);
            path.QuadTo(70, 115, 140, 155);
            path.QuadTo(175, 175, 200, 140);
            path.LineTo(200, 260);
            path.LineTo(0, 260);
            path.Close();
            c.DrawPath(path, p);
        }
        using (var path = new SKPath())
        using (var p = Fill(Hex("#B45309")))
        {
            path.MoveTo(0, 200);
            path.QuadTo(95, 160, 200, 205);
            path.LineTo(200, 260);
            path.LineTo(0, 260);
            path.Close();
            c.DrawPath(path, p);
        }
    });

    // -------------------------------------------------------------------------
    // Folder 3: Alpine & Sunset
    // -------------------------------------------------------------------------
    private static void DrawAmberPeaks(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new(0, 0), new(0, 260),
                [Hex("#312E81"), Hex("#C084FC"), Hex("#FDBA74")], [0f, 0.5f, 1f], SKShaderTileMode.Clamp)
        })
            c.DrawRect(0, 0, 200, 260, p);

        using (var p = Fill(Hex("#FEF08A"))) c.DrawCircle(100, 126, 28, p);
        DrawTriangle(c, -10, 260, 65, 130, 130, 260, Hex("#4C1D95"));
        DrawTriangle(c, 60, 260, 142, 118, 215, 260, Hex("#3B0764"));
        DrawTriangle(c, 0, 260, 100, 175, 200, 260, Hex("#1E1B4B"));
    });

    private static void DrawMistyPineValley(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(Hex("#DCE7E4"))) c.DrawRect(0, 0, 200, 260, p);
        using (var path = new SKPath())
        using (var p = Fill(Hex("#7FA09B")))
        {
            path.MoveTo(0, 140);
            path.QuadTo(60, 110, 120, 135);
            path.QuadTo(170, 155, 200, 120);
            path.LineTo(200, 260);
            path.LineTo(0, 260);
            path.Close();
            c.DrawPath(path, p);
        }
        using (var path = new SKPath())
        using (var p = Fill(Hex("#466B66")))
        {
            path.MoveTo(0, 180);
            path.QuadTo(80, 155, 150, 185);
            path.QuadTo(185, 198, 200, 170);
            path.LineTo(200, 260);
            path.LineTo(0, 260);
            path.Close();
            c.DrawPath(path, p);
        }
        using (var path = new SKPath())
        using (var p = Fill(Hex("#223D3A")))
        {
            path.MoveTo(0, 218);
            path.QuadTo(90, 196, 200, 220);
            path.LineTo(200, 260);
            path.LineTo(0, 260);
            path.Close();
            c.DrawPath(path, p);
        }
    });

    private static void DrawTwilightLake(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(Hex("#1E293B"))) c.DrawRect(0, 0, 200, 260, p);
        using (var p = Fill(Hex("#0F172A"))) c.DrawRect(0, 140, 200, 120, p);
        using (var p = Fill(Hex("#F43F5E"))) c.DrawCircle(100, 96, 26, p);
        using (var p = Fill(Hex("#F43F5E", 153))) c.DrawRoundRect(new SKRect(74, 148, 126, 152), 2, 2, p);
        using (var p = Fill(Hex("#F43F5E", 102))) c.DrawRoundRect(new SKRect(82, 160, 118, 163), 1.5f, 1.5f, p);
        DrawTriangle(c, 0, 140, 58, 92, 118, 140, Hex("#334155"));
        DrawTriangle(c, 96, 140, 158, 84, 200, 140, Hex("#1E293B"));
    });

    // -------------------------------------------------------------------------
    // Folder 4: Modernist Arch
    // -------------------------------------------------------------------------
    private static void DrawTerracottaFacade(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(Hex("#BAE6FD"))) c.DrawRect(0, 0, 200, 260, p);
        using (var p = Fill(Hex("#D96B43"))) c.DrawRect(0, 70, 128, 190, p);
        using (var p = Fill(Hex("#A84A28"))) c.DrawRect(128, 102, 72, 158, p);
        using (var p = Fill(Hex("#1E293B")))
        {
            c.DrawRect(22, 96, 32, 46, p);
            c.DrawRect(72, 96, 32, 46, p);
            c.DrawRect(22, 164, 32, 46, p);
            c.DrawRect(72, 164, 32, 46, p);
        }
    });

    private static void DrawConcreteLight(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(Hex("#E5E7EB"))) c.DrawRect(0, 0, 200, 260, p);
        DrawQuad(c, 0, 0, 140, 0, 90, 260, 0, 260, Hex("#9CA3AF"));
        DrawQuad(c, 140, 0, 200, 0, 200, 260, 90, 260, Hex("#4B5563"));
        DrawQuad(c, 40, 70, 115, 45, 100, 150, 30, 165, Hex("#F9FAFB"));
    });

    private static void DrawPastelCourtyard(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(Hex("#FDE2E4"))) c.DrawRect(0, 0, 200, 260, p);
        using (var p = Fill(Hex("#FAD2E1"))) c.DrawRect(0, 120, 95, 140, p);
        using (var p = Fill(Hex("#BEE1E6"))) c.DrawRect(95, 88, 105, 172, p);
        using (var p = Fill(Hex("#FFF1E6"))) c.DrawRoundRect(new SKRect(120, 120, 174, 192), 27, 27, p);
    });

    // -------------------------------------------------------------------------
    // Folder 5: Visual Identity
    // -------------------------------------------------------------------------
    private static void DrawSwissPoster(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(Hex("#111111"))) c.DrawRect(0, 0, 200, 260, p);
        using (var p = Fill(Hex("#F43F5E"))) c.DrawCircle(100, 112, 64, p);
        using (var p = Fill(SKColors.White))
        {
            c.DrawRect(24, 192, 152, 10, p);
            c.DrawRect(24, 24, 44, 8, p);
        }
        using (var p = Fill(Hex("#A1A1AA"))) c.DrawRect(24, 212, 96, 8, p);
    });

    private static void DrawColorSystem(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(SKColors.White)) c.DrawRect(0, 0, 200, 260, p);
        using (var p = Fill(Hex("#0F172A"))) c.DrawRoundRect(new SKRect(16, 16, 184, 68), 6, 6, p);
        using (var p = Fill(Hex("#3B82F6"))) c.DrawRoundRect(new SKRect(16, 78, 184, 130), 6, 6, p);
        using (var p = Fill(Hex("#10B981"))) c.DrawRoundRect(new SKRect(16, 140, 184, 192), 6, 6, p);
        using (var p = Fill(Hex("#F59E0B"))) c.DrawRoundRect(new SKRect(16, 202, 184, 244), 6, 6, p);
    });

    private static void DrawEditorialGrid(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(Hex("#F5F3EF"))) c.DrawRect(0, 0, 200, 260, p);
        using (var p = Fill(Hex("#27272A"))) c.DrawRect(16, 16, 78, 106, p);
        using (var p = Fill(Hex("#D97706"))) c.DrawRect(106, 16, 78, 50, p);
        using (var p = Fill(Hex("#E4E4E7"))) c.DrawRect(106, 74, 78, 48, p);
        using (var p = Fill(Hex("#3F6212"))) c.DrawRect(16, 136, 168, 108, p);
    });

    // -------------------------------------------------------------------------
    // Folder 6: Botanical Print
    // -------------------------------------------------------------------------
    private static void DrawOliveBranch(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(Hex("#F4F1EA"))) c.DrawRect(0, 0, 200, 260, p);
        using (var path = new SKPath())
        using (var p = Stroke(Hex("#365314"), 4, SKStrokeCap.Round))
        {
            path.MoveTo(100, 230);
            path.QuadTo(95, 140, 112, 48);
            c.DrawPath(path, p);
        }
        DrawRotatedOval(c, 72, 112, 28, 12, -28, Hex("#4D7C0F"));
        DrawRotatedOval(c, 132, 94, 28, 12, 24, Hex("#65A30D"));
        DrawRotatedOval(c, 70, 162, 30, 13, -22, Hex("#3F6212"));
        DrawRotatedOval(c, 134, 152, 28, 12, 28, Hex("#4D7C0F"));
    });

    private static void DrawDesertTerracotta(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(Hex("#FBECE1"))) c.DrawRect(0, 0, 200, 260, p);
        using (var p = Fill(Hex("#E07A5F"))) c.DrawCircle(100, 95, 46, p);
        using (var p = Fill(Hex("#3D5A45"))) c.DrawRoundRect(new SKRect(88, 106, 112, 210), 12, 12, p);
        using (var path = new SKPath())
        using (var p = Stroke(Hex("#3D5A45"), 14, SKStrokeCap.Round))
        {
            path.MoveTo(88, 158);
            path.LineTo(66, 158);
            path.QuadTo(56, 158, 56, 146);
            path.LineTo(56, 128);
            c.DrawPath(path, p);
        }
        using (var path = new SKPath())
        using (var p = Stroke(Hex("#3D5A45"), 14, SKStrokeCap.Round))
        {
            path.MoveTo(112, 142);
            path.LineTo(134, 142);
            path.QuadTo(144, 142, 144, 130);
            path.LineTo(144, 114);
            c.DrawPath(path, p);
        }
    });

    private static void DrawPressedFern(SKCanvas canvas, SKRect dest) => DrawInViewBox(canvas, dest, c =>
    {
        using (var p = Fill(Hex("#EEF2EB"))) c.DrawRect(0, 0, 200, 260, p);
        using (var p = Fill(Hex("#D4DFCD"))) c.DrawCircle(100, 130, 68, p);
        using (var p = Stroke(Hex("#1E3A2F"), 3)) c.DrawLine(100, 220, 100, 50, p);
        using (var p = Stroke(Hex("#1E3A2F"), 5, SKStrokeCap.Round))
        {
            c.DrawLine(100, 180, 60, 155, p);
            c.DrawLine(100, 155, 62, 132, p);
            c.DrawLine(100, 130, 68, 110, p);
            c.DrawLine(100, 105, 76, 88, p);
            c.DrawLine(100, 180, 140, 155, p);
            c.DrawLine(100, 155, 138, 132, p);
            c.DrawLine(100, 130, 132, 110, p);
            c.DrawLine(100, 105, 124, 88, p);
        }
    });

    private static void DrawTriangle(SKCanvas c, float x1, float y1, float x2, float y2, float x3, float y3, SKColor color)
    {
        using var path = new SKPath();
        using var p = Fill(color);
        path.MoveTo(x1, y1);
        path.LineTo(x2, y2);
        path.LineTo(x3, y3);
        path.Close();
        c.DrawPath(path, p);
    }

    private static void DrawQuad(SKCanvas c, float x1, float y1, float x2, float y2, float x3, float y3, float x4, float y4, SKColor color)
    {
        using var path = new SKPath();
        using var p = Fill(color);
        path.MoveTo(x1, y1);
        path.LineTo(x2, y2);
        path.LineTo(x3, y3);
        path.LineTo(x4, y4);
        path.Close();
        c.DrawPath(path, p);
    }

    private static void DrawRotatedOval(SKCanvas c, float cx, float cy, float rx, float ry, float degrees, SKColor color)
    {
        var s = c.Save();
        c.RotateDegrees(degrees, cx, cy);
        using var p = Fill(color);
        c.DrawOval(cx, cy, rx, ry, p);
        c.RestoreToCount(s);
    }
}
