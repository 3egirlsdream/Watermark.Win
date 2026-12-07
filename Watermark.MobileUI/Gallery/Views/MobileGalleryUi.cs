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
    public static readonly IBrush SelectionOverlay = StudioTheme.Brush("#24F5B324");

    // Soft Diffused Floating Elevation Shadows (tuned to stay cleanly inside container padding)
    public static readonly BoxShadows FloatingCircleShadow = BoxShadows.Parse("0 3 10 -1 #16000000, 0 1 3 0 #0A000000");
    public static readonly BoxShadows FloatingDockShadow = BoxShadows.Parse("0 4 16 -2 #1C000000, 0 1 4 0 #0D000000");
    public static readonly BoxShadows ActiveTabPillShadow = BoxShadows.Parse("0 2 8 -1 #14000000");
    public static readonly BoxShadows AppleCardShadow = BoxShadows.Parse("0 2 10 -2 #10000000");
    public static readonly BoxShadows AppleSegmentShadow = BoxShadows.Parse("0 1 4 0 #14000000");
    public static readonly BoxShadows AppleSheetShadow = BoxShadows.Parse("0 -8 30 -6 #22000000");
    public static readonly BoxShadows AppleDialogShadow = BoxShadows.Parse("0 14 40 -8 #2A000000");
    public static readonly BoxShadows ApplePrimaryShadow = BoxShadows.Parse("0 3 12 -2 #261A1A1A");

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

    /// <summary>Floating circular frosted-white toolbar button (40px circle inside 44px touch target).</summary>
    public static Button FloatingCircleButton(string automationName, string icon, Action click, double circleSize = 40, double iconSize = 19, bool active = false)
    {
        var glyph = Icon(icon, iconSize, active ? AmberText : null);
        var circle = new Border
        {
            Width = circleSize,
            Height = circleSize,
            CornerRadius = new(circleSize / 2),
            BorderThickness = new(active ? 1.8 : 0.75),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            BoxShadow = FloatingCircleShadow,
            Child = glyph
        };
        Surface(circle, "MobileFloatingPillBrush");
        if (active) circle.BorderBrush = Amber;
        else BorderLine(circle, "MobileFloatingRimBrush");
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.Width = button.Height = button.MinWidth = button.MinHeight = Math.Max(44, circleSize + 4);
        button.Padding = new(0);
        button.ClipToBounds = false;
        button.Content = circle;
        return button;
    }

    /// <summary>Floating frosted-white capsule pill button (like editor "保存" / "导出").</summary>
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
        var capsule = new Border
        {
            Height = height,
            MinWidth = 68,
            CornerRadius = new(height / 2),
            Padding = new Thickness(18, 0),
            BorderThickness = new(highlight ? 0 : 0.75),
            BoxShadow = FloatingCircleShadow,
            VerticalAlignment = VerticalAlignment.Center,
            Child = inner
        };
        if (highlight) Surface(capsule, "MobilePrimaryCtaBgBrush");
        else
        {
            Surface(capsule, "MobileFloatingPillBrush");
            BorderLine(capsule, "MobileFloatingRimBrush");
        }
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.MinHeight = Math.Max(44, height);
        button.Padding = new(0);
        button.ClipToBounds = false;
        button.Content = capsule;
        return button;
    }

    /// <summary>Floating frosted-white bottom navigation / action pill dock.</summary>
    public static Border FloatingDock(Control child, double radius = 30, Thickness? margin = null, double maxWidth = 440)
    {
        var dock = new Border
        {
            Child = child,
            CornerRadius = new(radius),
            BorderThickness = new(0.8),
            BoxShadow = FloatingDockShadow,
            ClipToBounds = false,
            Margin = margin ?? new Thickness(16, 16, 16, 12),
            MaxWidth = maxWidth,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        Surface(dock, "MobileFloatingPillBrush");
        BorderLine(dock, "MobileFloatingRimBrush");
        return dock;
    }

    /// <summary>Rounded square studio tool card (#EAEAEA tile, 2.2px warm amber border when selected).</summary>
    public static Button StudioToolCard(string automationName, string label, Control visual, bool selected, Action click, double width = 72, double height = 72)
    {
        var caption = Text(label, 11.5, bold: selected);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        caption.TextAlignment = TextAlignment.Center;
        caption.MaxWidth = width - 10;
        var body = Column(6, visual, caption);
        body.HorizontalAlignment = HorizontalAlignment.Center;
        body.VerticalAlignment = VerticalAlignment.Center;

        var card = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new(15),
            Padding = new Thickness(5, 8, 5, 6),
            BorderThickness = new(selected ? 2.2 : 0),
            BorderBrush = selected ? Amber : Brushes.Transparent,
            Child = body
        };
        Surface(card, selected ? "MobileToolTileSelectedBrush" : "MobileToolTileBrush");

        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.MinWidth = width;
        button.MinHeight = height;
        button.Padding = new(0);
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
        var bar = new Border
        {
            Width = 36,
            Height = 4.5,
            CornerRadius = new(2.25),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 4),
            Opacity = 0.36,
            IsHitTestVisible = false
        };
        Token(bar, Border.BackgroundProperty, "BorderStrongBrush");
        return bar;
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
            BorderThickness = new(hairline ? 0.8 : 0)
        };
        Surface(border, surfaceKey);
        if (hairline) BorderLine(border);
        return border;
    }

    /// <summary>Grouped container (rounded white card with subtle inset hairlines between rows).</summary>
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
            ClipToBounds = true
        };
        Surface(card, surfaceKey);
        return card;
    }

    /// <summary>Circular muted-fill sheet close button (32px circle inside 44px touch target).</summary>
    public static Button CloseCircleButton(string automationName, Action click)
    {
        var glyph = Icon("x", 15, weight: "regular");
        Token(glyph, TextElement.ForegroundProperty, "TextSecondaryBrush");
        var circle = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new(16),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = glyph
        };
        Surface(circle, "SurfaceMutedBrush");
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.Width = button.Height = button.MinWidth = button.MinHeight = 44;
        button.Padding = new(0);
        button.Content = circle;
        return button;
    }

    /// <summary>Minimal toolbar icon button (clean unboxed glyph, soft warm pill when active).</summary>
    public static Button ChromeCircleButton(string automationName, string icon, Action click, bool active = false)
    {
        var circle = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new(18),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = new(active ? 1.5 : 0),
            BorderBrush = active ? Amber : Brushes.Transparent,
            Child = Icon(icon, 20, active ? AmberText : null)
        };
        if (active) circle.Background = AmberSoft;
        else circle.Background = Brushes.Transparent;
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.Width = button.Height = button.MinWidth = button.MinHeight = 44;
        button.Padding = new(0);
        button.Content = circle;
        return button;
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
        var capsule = new Border
        {
            Height = capsuleHeight,
            CornerRadius = new(capsuleHeight / 2),
            Padding = new Thickness(text is null ? 10 : 14, 0),
            Child = inner,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (primary) Surface(capsule, "MobilePrimaryCtaBgBrush");
        else if (surfaceKey is not null) Surface(capsule, surfaceKey);
        var button = Button(name, click);
        MobileMotion.CapsuleButton(button);
        button.MinHeight = Math.Max(40, capsuleHeight);
        button.Padding = new(0);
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
            BorderThickness = new(0)
        };
        Surface(frame, "SurfaceMutedBrush");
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

    public static ScrollViewer Scroll(Control content) => new()
    {
        Content = content,
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };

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
            BorderThickness = new(selected ? 1.75 : lightSurface ? 1.6 : 1.4),
            BorderBrush = selected ? Brushes.White : lightSurface ? StudioTheme.Brush("#9E9EA6") : StudioTheme.Brush(selecting ? "#D9FFFFFF" : "#80FFFFFF"),
            Background = selected ? Amber : lightSurface ? Brushes.Transparent : StudioTheme.Brush(selecting ? "#58000000" : "#26000000"),
            BoxShadow = selected ? BoxShadows.Parse("0 2 6 0 #3D000000") : default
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
