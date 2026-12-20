using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.MobileUI.Gallery;

internal static class MobileGalleryUi
{
    // Warm Amber Gold & Neutral Studio Semantic Palette
    public static readonly IBrush Amber = MobileVisuals.Primary;
    public static readonly IBrush AmberText = MobileVisuals.PrimaryText;
    public static readonly IBrush AmberSoft = MobileVisuals.PrimarySoft;
    public static readonly IBrush InkDark = MobileVisuals.Ink;

    // Preserved semantic aliases for cross-file compatibility (remapped to new studio palette)
    public static readonly IBrush AppleBlue = MobileVisuals.Primary;
    public static readonly IBrush AppleBlueSoft = MobileVisuals.PrimarySoft;
    public static readonly IBrush AppleGreen = MobileVisuals.Green;
    public static readonly IBrush AppleGreenSoft = MobileVisuals.GreenSoft;
    public static readonly IBrush AppleOrange = MobileVisuals.Orange;
    public static readonly IBrush AppleOrangeSoft = MobileVisuals.OrangeSoft;
    public static readonly IBrush AppleRed = MobileVisuals.Red;
    public static readonly IBrush AppleRedSoft = MobileVisuals.RedSoft;
    public static readonly IBrush AppleIndigo = MobileVisuals.Indigo;
    public static readonly IBrush AppleIndigoSoft = MobileVisuals.IndigoSoft;
    public static readonly IBrush ApplePurple = MobileVisuals.Purple;
    public static readonly IBrush ApplePurpleSoft = MobileVisuals.PurpleSoft;

    public static readonly IBrush Immersive = StudioTheme.Brush("#0B0B0D");
    public static readonly IBrush PhotoScrim = StudioTheme.Brush("#B80A0A0D");
    public static readonly IBrush PhotoGlass = StudioTheme.Brush("#CC1C1C1E");
    public static readonly IBrush PhotoGlassRim = StudioTheme.Brush("#2BFFFFFF");
    public static readonly IBrush DrawerScrim = StudioTheme.Brush("#5C000000");
    public static readonly IBrush SelectionOverlay = StudioTheme.Brush("#242563EB");

    // Tight, contact-hugging restrained shadows replacing hairline borders across all surfaces
    public static readonly BoxShadows FloatingCircleShadow = BoxShadows.Parse("0 1 3 0 #14000000");
    public static readonly BoxShadows LiquidGlassShadow = BoxShadows.Parse("0 1 3 0 #12000000");
    public static readonly BoxShadows FloatingDockShadow = BoxShadows.Parse("0 2 5 0 #16000000");
    public static readonly BoxShadows ActiveTabPillShadow = BoxShadows.Parse("0 1 2.5 0 #14000000");
    public static readonly BoxShadows SelectedCardGlow = BoxShadows.Parse("0 1 4 0 #262563EB");
    public static readonly BoxShadows AppleCardShadow = BoxShadows.Parse("0 1 3 0 #11000000");
    public static readonly BoxShadows AppleSegmentShadow = BoxShadows.Parse("0 1 2.5 0 #13000000");
    public static readonly BoxShadows AppleSheetShadow = BoxShadows.Parse("0 -1 6 0 #11000000");
    public static readonly BoxShadows AppleDialogShadow = BoxShadows.Parse("0 3 9 0 #1A000000");
    public static readonly BoxShadows ApplePrimaryShadow = BoxShadows.Parse("0 1 4 0 #2014161A");

    /// <summary>Creates a borderless frosted glass container with Skia backdrop blur/grain and convergent shadow.</summary>
    public static Border FrostedSurface(
        Control content,
        CornerRadius cornerRadius,
        FrostedGlassTone tone = FrostedGlassTone.Button,
        FrostedShadowLevel shadow = FrostedShadowLevel.Button,
        bool liveBlur = false,
        double blurSigma = 16,
        Thickness? padding = null,
        bool active = true)
    {
        var glass = new FrostedGlassBackdrop
        {
            CornerRadius = cornerRadius,
            Tone = tone,
            Shadow = shadow,
            LiveBlur = liveBlur,
            BlurSigma = blurSigma,
            Active = active
        };
        var contentHost = new Border
        {
            Padding = padding ?? default,
            Background = Brushes.Transparent,
            BorderThickness = new(0),
            Child = content
        };
        var layers = new Grid { ClipToBounds = false };
        layers.Children.Add(glass);
        layers.Children.Add(contentHost);
        return new Border
        {
            CornerRadius = cornerRadius,
            Background = Brushes.Transparent,
            BorderThickness = new(0),
            Padding = new(0),
            ClipToBounds = false,
            Child = layers
        };
    }

    public static FrostedGlassBackdrop? GetFrostedBackdrop(Border surface) =>
        surface.Child is Grid g && g.Children.Count > 0 ? g.Children[0] as FrostedGlassBackdrop : null;

    public static Border? GetFrostedContentHost(Border surface) =>
        surface.Child is Grid g && g.Children.Count > 1 ? g.Children[1] as Border : null;

    public static void SetFloatingCircleActive(Button button, bool active)
    {
        if (button.Content is not Border circle) return;
        if (GetFrostedBackdrop(circle) is { } glass)
        {
            glass.Tone = active ? FrostedGlassTone.PrimaryCta : FrostedGlassTone.Button;
            glass.Shadow = active ? FrostedShadowLevel.Primary : FrostedShadowLevel.Floating;
            glass.LiveBlur = !active;
        }
        var content = GetFrostedContentHost(circle)?.Child ?? circle.Child;
        if (content is Control icon)
            Token(icon, TextElement.ForegroundProperty, active ? "MobilePrimaryCtaFgBrush" : "TextPrimaryBrush");
    }

    public static void Surface(Border border, string key = "SurfaceBrush") => Token(border, Border.BackgroundProperty, key);
    public static void BorderLine(Border border, string key = "WorkspaceDividerBrush") => Token(border, Border.BorderBrushProperty, key);
    public static void Token<T>(StyledElement owner, StyledProperty<T> property, string key) =>
        owner.Bind(property, new DynamicResourceExtension(key));

    public static IBrush ResolveResource(Control host, string key, IBrush fallback) =>
        host.TryFindResource(key, out var found) && found is IBrush brush ? brush : fallback;

    public static TextBlock Text(string? text, double size = 15, bool bold = false, IBrush? ink = null)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        if (ink is null) Token(label, TextBlock.ForegroundProperty, "TextPrimaryBrush");
        else label.Foreground = ink;
        return label;
    }

    public static TextBlock MutedText(string? text, double size = 13, bool bold = false)
    {
        var label = Text(text, size, bold);
        Token(label, TextBlock.ForegroundProperty, "TextMutedBrush");
        return label;
    }

    public static TextBlock SectionLabel(string value, Thickness? margin = null)
    {
        var label = MutedText(value, 13, bold: false);
        label.Margin = margin ?? new Thickness(6, 12, 0, 6);
        return label;
    }

    public static PhosphorIcon Icon(string icon, double size = 20, IBrush? ink = null, string weight = "regular")
    {
        var value = new PhosphorIcon(icon, weight)
        {
            Width = size,
            Height = size,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        if (ink is null) Token(value, TextElement.ForegroundProperty, "TextPrimaryBrush");
        else TextElement.SetForeground(value, ink);
        return value;
    }

    /// <summary>Soft tinted squircle icon badge (light subtle tint + crisp semantic glyph).</summary>
    public static Border AppleIconTile(string icon, IBrush fill, double size = 34, double iconSize = 18, double radius = 10)
    {
        var solid = Equals(fill, Amber) || Equals(fill, MobileVisuals.Primary);
        return new()
        {
            Width = size,
            Height = size,
            CornerRadius = new(radius),
            Background = fill,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = Icon(icon, iconSize, solid ? MobileVisuals.PrimaryInk : Brushes.White)
        };
    }

    public static Border IconBadge(string icon, IBrush background, IBrush foreground, double size = 36, double iconSize = 18, double radius = 10) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new(radius),
        Background = background,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        Child = Icon(icon, iconSize, foreground)
    };

    /// <summary>Floating circular frosted glass toolbar button (borderless + live blur + convergent shadow).</summary>
    public static Button FloatingCircleButton(string automationName, string icon, Action click, double circleSize = 34, double iconSize = 17, bool active = false)
    {
        var glyph = Icon(icon, iconSize);
        if (active) Token(glyph, TextElement.ForegroundProperty, "MobilePrimaryCtaFgBrush");
        var circle = FrostedSurface(
            glyph,
            new CornerRadius(circleSize / 2),
            tone: active ? FrostedGlassTone.PrimaryCta : FrostedGlassTone.Button,
            shadow: active ? FrostedShadowLevel.Primary : FrostedShadowLevel.Floating,
            liveBlur: !active,
            blurSigma: 14);
        circle.Width = circleSize;
        circle.Height = circleSize;
        circle.HorizontalAlignment = HorizontalAlignment.Center;
        circle.VerticalAlignment = VerticalAlignment.Center;
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.Width = button.Height = button.MinWidth = button.MinHeight = circleSize;
        button.Padding = new(0);
        button.ClipToBounds = false;
        button.Content = circle;
        return button;
    }

    /// <summary>Applies borderless scroll-reactive titlebar styling.</summary>
    public static void ApplyScrollGlassBar(Border bar, bool scrolled, string idleSurfaceKey = "MobileTitlebarBrush")
    {
        bar.BorderBrush = Brushes.Transparent;
        bar.BorderThickness = new(0);
        Surface(bar, scrolled ? "MobileTitlebarScrolledBrush" : idleSurfaceKey);
    }

    /// <summary>Floating frosted capsule pill button (borderless + live blur + convergent shadow).</summary>
    public static Button FloatingPillButton(string automationName, string label, Action click, string? icon = null, double height = 40, bool highlight = false)
    {
        var text = Text(label, 14, bold: true);
        if (highlight) Token(text, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
        Control inner;
        if (icon is not null)
        {
            var glyph = Icon(icon, 16);
            if (highlight) Token(glyph, TextElement.ForegroundProperty, "MobilePrimaryCtaFgBrush");
            inner = Row(5, glyph, text);
            ((StackPanel)inner).HorizontalAlignment = HorizontalAlignment.Center;
        }
        else
        {
            text.HorizontalAlignment = HorizontalAlignment.Center;
            inner = text;
        }
        var capsule = FrostedSurface(
            inner,
            new CornerRadius(height / 2),
            tone: highlight ? FrostedGlassTone.PrimaryCta : FrostedGlassTone.Floating,
            shadow: highlight ? FrostedShadowLevel.Primary : FrostedShadowLevel.Floating,
            liveBlur: !highlight,
            blurSigma: 16,
            padding: new Thickness(18, 0));
        capsule.Height = height;
        capsule.MinWidth = 68;
        capsule.VerticalAlignment = VerticalAlignment.Center;
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.MinHeight = Math.Max(44, height);
        button.Padding = new(0);
        button.ClipToBounds = false;
        button.Content = capsule;
        return button;
    }

    /// <summary>Floating frosted bottom navigation / action pill dock (borderless + GPU backdrop blur + convergent shadow).</summary>
    public static Border FloatingDock(Control child, double radius = 30, Thickness? margin = null, double maxWidth = 440)
    {
        var dock = FrostedSurface(
            child,
            new CornerRadius(radius),
            tone: FrostedGlassTone.Floating,
            shadow: FrostedShadowLevel.Floating,
            liveBlur: true,
            blurSigma: 18);
        dock.Margin = margin ?? new Thickness(16, 16, 16, 12);
        dock.MaxWidth = maxWidth;
        dock.HorizontalAlignment = HorizontalAlignment.Stretch;
        return dock;
    }

    /// <summary>Borderless frosted studio tool card: milky satin when idle, frosted accent halo + top-right dot when selected.</summary>
    public static Button StudioToolCard(string automationName, string label, Control visual, bool selected, Action click, double width = 76, double height = 74)
    {
        var caption = Text(label, 12, bold: selected);
        if (selected) Token(caption, TextBlock.ForegroundProperty, "AccentTextBrush");
        else Token(caption, TextBlock.ForegroundProperty, "TextSecondaryBrush");
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        caption.TextAlignment = TextAlignment.Center;
        caption.MaxWidth = width - 10;
        var body = Column(6, visual, caption);
        body.HorizontalAlignment = HorizontalAlignment.Center;
        body.VerticalAlignment = VerticalAlignment.Center;

        var layers = new Grid { Children = { body } };
        if (selected)
        {
            var dot = new Border
            {
                Width = 6, Height = 6, CornerRadius = new(3),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 1, 0),
                IsHitTestVisible = false
            };
            Token(dot, Border.BackgroundProperty, "AccentBrush");
            layers.Children.Add(dot);
        }

        var card = FrostedSurface(
            layers,
            new CornerRadius(14),
            tone: selected ? FrostedGlassTone.Selected : FrostedGlassTone.Button,
            shadow: selected ? FrostedShadowLevel.Selected : FrostedShadowLevel.Button,
            liveBlur: false,
            padding: new Thickness(6, 7, 6, 6));
        card.Width = width;
        card.Height = height;

        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.MinWidth = width;
        button.MinHeight = height;
        button.Padding = new(0);
        button.ClipToBounds = false;
        button.Content = card;
        return button;
    }

    /// <summary>Clean text-only horizontal sub-tab (bold charcoal active, muted gray inactive).</summary>
    public static Button SubTabButton(string label, bool selected, Action click, bool pillWhenSelected = false)
    {
        var text = Text(label, 13.5, bold: selected);
        if (!selected) Token(text, TextBlock.ForegroundProperty, "TextMutedBrush");
        text.HorizontalAlignment = HorizontalAlignment.Center;
        Control content = text;
        if (pillWhenSelected)
        {
            var pill = new Border
            {
                Height = 30,
                CornerRadius = new(15),
                Padding = new Thickness(14, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = text
            };
            if (selected) Surface(pill, "MobileToolTileBrush");
            else pill.Background = Brushes.Transparent;
            content = pill;
        }
        var button = MobileMotion.CapsuleButton(Button(label, click));
        button.MinHeight = 36;
        button.MinWidth = 44;
        button.Padding = pillWhenSelected ? new Thickness(2, 0) : new Thickness(12, 0);
        button.Content = content;
        return button;
    }

    public static Border Grabber()
    {
        var pill = new Border
        {
            Width = 36,
            Height = 4,
            CornerRadius = new(2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.40,
            IsHitTestVisible = false
        };
        Token(pill, Border.BackgroundProperty, "BorderStrongBrush");
        return new Border
        {
            Height = 16,
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsHitTestVisible = true,
            Child = pill
        };
    }

    public static Border Hairline(Thickness? margin = null)
    {
        var line = new Border { Height = 0.75, Margin = margin ?? default, IsHitTestVisible = false };
        Token(line, Border.BackgroundProperty, "WorkspaceDividerBrush");
        return line;
    }

    public static Border Card(Control child, double radius = 16, Thickness? padding = null, string surfaceKey = "SurfaceBrush", bool hairline = false)
    {
        var border = new Border
        {
            Child = child,
            CornerRadius = new(radius),
            Padding = padding ?? new Thickness(16, 12),
            BorderThickness = new(0),
            BoxShadow = AppleCardShadow,
            ClipToBounds = false
        };
        Surface(border, surfaceKey);
        return border;
    }

    /// <summary>Borderless grouped container with uniform restrained convergent shadow.</summary>
    public static Border InsetGroup(double dividerInset = 56, string surfaceKey = "SurfaceBrush", params Control[] rows)
    {
        var stack = new StackPanel();
        var visibleIndex = 0;
        foreach (var row in rows)
        {
            if (visibleIndex > 0) stack.Children.Add(Hairline(new Thickness(dividerInset, 0, 0, 0)));
            stack.Children.Add(row);
            visibleIndex++;
        }
        var card = new Border
        {
            Child = stack,
            CornerRadius = new(16),
            BorderThickness = new(0),
            BoxShadow = AppleCardShadow,
            ClipToBounds = false
        };
        Surface(card, surfaceKey);
        return card;
    }

    /// <summary>Circular frosted sheet close button (borderless + live blur + convergent shadow).</summary>
    public static Button CloseCircleButton(string automationName, Action click)
    {
        var glyph = Icon("x", 16, weight: "regular");
        Token(glyph, TextElement.ForegroundProperty, "TextSecondaryBrush");
        var circle = FrostedSurface(
            glyph,
            new CornerRadius(18),
            tone: FrostedGlassTone.Button,
            shadow: FrostedShadowLevel.Button,
            liveBlur: false,
            blurSigma: 12);
        circle.Width = 36;
        circle.Height = 36;
        circle.HorizontalAlignment = HorizontalAlignment.Center;
        circle.VerticalAlignment = VerticalAlignment.Center;
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.Width = button.Height = button.MinWidth = button.MinHeight = 44;
        button.Padding = new(0);
        button.ClipToBounds = false;
        button.Content = circle;
        return button;
    }

    /// <summary>Circular frosted titlebar icon button (36px, borderless + frosted blur + convergent shadow).</summary>
    public static Button ChromeCircleButton(string automationName, string icon, Action click, bool active = false, bool scrolled = true)
    {
        var circle = FrostedSurface(
            Icon(icon, 18, active ? AmberText : null),
            new CornerRadius(18),
            tone: active ? FrostedGlassTone.Selected : FrostedGlassTone.Floating,
            shadow: active ? FrostedShadowLevel.Selected : (scrolled ? FrostedShadowLevel.Floating : FrostedShadowLevel.Button),
            liveBlur: scrolled,
            blurSigma: 14);
        circle.Width = 36;
        circle.Height = 36;
        circle.HorizontalAlignment = HorizontalAlignment.Center;
        circle.VerticalAlignment = VerticalAlignment.Center;
        StyleTitlebarIconCircle(circle, scrolled, active);
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.Width = button.Height = button.MinWidth = button.MinHeight = 36;
        button.Padding = new(0);
        button.ClipToBounds = false;
        button.Content = circle;
        return button;
    }

    public static void StyleTitlebarIconCircle(Border circle, bool scrolled, bool active = false)
    {
        if (GetFrostedBackdrop(circle) is { } glass)
        {
            // Keep Tone/Shadow constant across scroll start so the GPU cached surface is reused without a mid-scroll rebake spike.
            glass.Tone = active ? FrostedGlassTone.Selected : FrostedGlassTone.Button;
            glass.Shadow = active ? FrostedShadowLevel.Selected : FrostedShadowLevel.Button;
            glass.LiveBlur = scrolled;
            return;
        }
        circle.BorderThickness = new(0);
        Surface(circle, active ? "MobileGlassSelectedBrush" : "MobileGlassButtonBrush");
        circle.BoxShadow = active ? SelectedCardGlow : (scrolled ? FloatingCircleShadow : LiquidGlassShadow);
    }

    public static Button Button(string name, Action click, string? icon = null, string? text = null, bool primary = false, IBrush? ink = null, bool tactile = true)
    {
        var iconOnly = icon is not null && text is null;
        Control content;
        if (icon is null)
        {
            var tb = Text(text ?? name, 15, primary, primary ? null : ink);
            if (primary) Token(tb, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
            content = tb;
        }
        else if (text is null)
        {
            var ic = Icon(icon, 20, primary ? null : ink);
            if (primary) Token(ic, TextElement.ForegroundProperty, "MobilePrimaryCtaFgBrush");
            content = ic;
        }
        else
        {
            var ic = Icon(icon, 18, primary ? null : ink);
            var tb = Text(text, 15, primary, primary ? null : ink);
            if (primary)
            {
                Token(ic, TextElement.ForegroundProperty, "MobilePrimaryCtaFgBrush");
                Token(tb, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
            }
            content = Row(6, ic, tb);
        }

        var button = new Button
        {
            MinWidth = 44,
            MinHeight = 44,
            Width = iconOnly ? 44 : double.NaN,
            Height = iconOnly ? 44 : double.NaN,
            Padding = new Thickness(iconOnly ? 0 : 16, 0),
            BorderThickness = new(0),
            CornerRadius = new(iconOnly ? 22 : 16),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            Content = content
        };
        if (primary) Token(button, TemplatedControl.BackgroundProperty, "MobilePrimaryCtaBgBrush");
        if (tactile)
        {
            if (primary) MobileMotion.SurfaceButton(button);
            else MobileMotion.ChromeButton(button);
        }
        else MobileMotion.TileButton(button);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    public static Button PillButton(string name, Action click, string? icon = null, string? text = null, bool primary = false,
        string? surfaceKey = null, IBrush? ink = null, double capsuleHeight = 34)
    {
        Control inner;
        if (icon is null)
        {
            var tb = Text(text ?? name, 13.5, primary, primary ? null : ink);
            if (primary) Token(tb, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
            inner = tb;
        }
        else if (text is null)
        {
            var ic = Icon(icon, 17, primary ? null : ink);
            if (primary) Token(ic, TextElement.ForegroundProperty, "MobilePrimaryCtaFgBrush");
            inner = ic;
        }
        else
        {
            var ic = Icon(icon, 15.5, primary ? null : ink);
            var tb = Text(text, 13.5, primary, primary ? null : ink);
            if (primary)
            {
                Token(ic, TextElement.ForegroundProperty, "MobilePrimaryCtaFgBrush");
                Token(tb, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
            }
            inner = Row(5, ic, tb);
        }
        var capsule = FrostedSurface(
            inner,
            new CornerRadius(capsuleHeight / 2),
            tone: primary ? FrostedGlassTone.PrimaryCta : FrostedGlassTone.Button,
            shadow: primary ? FrostedShadowLevel.Primary : FrostedShadowLevel.Button,
            liveBlur: surfaceKey == "MobileTitlebarPillBrush",
            blurSigma: 14,
            padding: new Thickness(text is null ? 10 : 14, 0));
        capsule.Height = capsuleHeight;
        capsule.VerticalAlignment = VerticalAlignment.Center;
        var button = Button(name, click);
        MobileMotion.CapsuleButton(button);
        button.MinHeight = Math.Max(40, capsuleHeight);
        button.Padding = new(0);
        button.ClipToBounds = false;
        button.Background = Brushes.Transparent;
        button.Content = capsule;
        return button;
    }

    /// <summary>Segmented Control container with elevated white active pill.</summary>
    public static Border SegmentedTrack(Grid itemsGrid, double radius = 14)
    {
        var track = new Border
        {
            Child = itemsGrid,
            CornerRadius = new(radius),
            Padding = new(3),
            MinHeight = 38
        };
        Surface(track, "MobileSegmentedTrackBrush");
        return track;
    }

    public static void StyleSegment(Button button, bool selected)
    {
        MobileMotion.SurfaceButton(button);
        button.CornerRadius = new(11);
        button.MinHeight = 32;
        button.BorderThickness = new(0);
        if (selected)
        {
            Token(button, TemplatedControl.BackgroundProperty, "MobileSegmentedThumbBrush");
            if (button.Content is TextBlock tb)
            {
                tb.FontWeight = FontWeight.SemiBold;
                Token(tb, TextBlock.ForegroundProperty, "TextPrimaryBrush");
            }
        }
        else
        {
            button.Background = Brushes.Transparent;
            if (button.Content is TextBlock tb)
            {
                tb.FontWeight = FontWeight.Medium;
                Token(tb, TextBlock.ForegroundProperty, "TextMutedBrush");
            }
        }
    }

    public static Border SearchBar(TextBox input)
    {
        if (!input.Classes.Contains("mobile-search"))
            input.Classes.Add("mobile-search");
        input.BorderThickness = new(0);
        input.Background = Brushes.Transparent;
        input.Padding = new(0);
        input.Margin = new(0);
        input.MinHeight = 40;
        input.FontSize = 15;
        input.VerticalContentAlignment = VerticalAlignment.Center;
        var row = new Grid { ColumnDefinitions = new("20,*"), ColumnSpacing = 8 };
        var glyph = Icon("magnifying-glass", 17);
        Token(glyph, TextElement.ForegroundProperty, "TextMutedBrush");
        row.Children.Add(glyph);
        Grid.SetColumn(input, 1);
        row.Children.Add(input);
        var frame = new Border
        {
            Child = row,
            CornerRadius = new(20),
            Padding = new(14, 1),
            MinHeight = 42,
            BorderThickness = new(0),
            BoxShadow = AppleCardShadow,
            ClipToBounds = false
        };
        Surface(frame, "SurfaceBrush");
        return frame;
    }

    public static StackPanel Row(double spacing, params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        row.Children.AddRange(controls);
        return row;
    }

    public static StackPanel Column(double spacing, params Control[] controls)
    {
        var column = new StackPanel { Spacing = spacing };
        column.Children.AddRange(controls);
        return column;
    }

    public static ScrollViewer Scroll(Control content) => MobileScrollPhysics.Attach(new ScrollViewer
    {
        Content = content,
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    });

    public static Grid Bar(Control left, Control middle, Control right, double height)
    {
        var bar = new Grid { Height = height, ColumnDefinitions = new("Auto,*,Auto") };
        bar.Children.Add(left);
        Grid.SetColumn(middle, 1);
        bar.Children.Add(middle);
        Grid.SetColumn(right, 2);
        bar.Children.Add(right);
        return bar;
    }

    public static NativeSelect Select(string name, IEnumerable<string> values, int index = 0)
    {
        var select = new NativeSelect
        {
            TouchStyle = true,
            Height = 42,
            MinHeight = 42,
            MinWidth = 44,
            ItemsSource = values.ToArray(),
            SelectedIndex = index
        };
        select.ActualThemeVariantChanged += (_, _) => select.Dark = select.ActualThemeVariant == global::Avalonia.Styling.ThemeVariant.Dark;
        AutomationProperties.SetName(select, name);
        return select;
    }

    public static Border Dot(bool online) => new()
    {
        Width = 8,
        Height = 8,
        CornerRadius = new(4),
        VerticalAlignment = VerticalAlignment.Center,
        Background = online ? AppleGreen : StudioTheme.BorderStrong
    };

    public static Border CheckMark(int index, bool selecting = true, bool lightSurface = false)
    {
        var selected = index > 0;
        var mark = new Border
        {
            Width = selected ? 23 : 21,
            Height = selected ? 23 : 21,
            CornerRadius = new(12),
            BorderThickness = new(0),
            Background = selected ? Amber : lightSurface ? StudioTheme.Brush("#1F14161A") : StudioTheme.Brush(selecting ? "#6B000000" : "#38000000"),
            BoxShadow = selected ? BoxShadows.Parse("0 1 5 0 #3D000000") : BoxShadows.Parse("0 1 3 0 #24000000")
        };
        if (selected)
        {
            var label = Text(index.ToString(), 11, true, MobileVisuals.PrimaryInk);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            mark.Child = label;
        }
        return mark;
    }

    public static StackPanel Sheet(string title, params Control[] controls)
    {
        var heading = Text(title, 18, true);
        var panel = Column(12, heading);
        panel.Margin = new Thickness(18, 6, 18, 18);
        panel.Children.AddRange(controls);
        return panel;
    }
}
