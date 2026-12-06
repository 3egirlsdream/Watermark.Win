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

    public static readonly IBrush Immersive = StudioTheme.Brush("#000000");
    public static readonly IBrush PhotoScrim = StudioTheme.Brush("#B80A0A0D");
    public static readonly IBrush PhotoGlass = StudioTheme.Brush("#CC1C1C1E");
    public static readonly IBrush PhotoGlassRim = StudioTheme.Brush("#2BFFFFFF");
    public static readonly IBrush DrawerScrim = StudioTheme.Brush("#66000000");
    public static readonly IBrush SelectionOverlay = StudioTheme.Brush("#1F007AFF");
    public static readonly BoxShadows AppleCardShadow = BoxShadows.Parse("0 2 10 -2 #12000000");
    public static readonly BoxShadows AppleSegmentShadow = BoxShadows.Parse("0 1 3 0 #20000000, 0 1 1 0 #0F000000");
    public static readonly BoxShadows AppleSheetShadow = BoxShadows.Parse("0 -10 34 -6 #2E000000");
    public static readonly BoxShadows AppleDialogShadow = BoxShadows.Parse("0 16 44 -8 #38000000");
    public static readonly BoxShadows ApplePrimaryShadow = BoxShadows.Parse("0 4 14 -2 #44007AFF");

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
        var label = MutedText(value, 12.5, bold: true);
        label.Margin = margin ?? new Thickness(14, 10, 0, 4);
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

    /// <summary>Apple iOS Settings-style squircle icon badge (solid vibrant tint + crisp white glyph).</summary>
    public static Border AppleIconTile(string icon, IBrush fill, double size = 32, double iconSize = 17, double radius = 8) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new(radius),
        Background = fill,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        Child = Icon(icon, iconSize, Brushes.White)
    };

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

    public static Border Grabber()
    {
        var bar = new Border
        {
            Width = 36,
            Height = 5,
            CornerRadius = new(2.5),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 4),
            Opacity = 0.42,
            IsHitTestVisible = false
        };
        Token(bar, Border.BackgroundProperty, "BorderStrongBrush");
        return bar;
    }

    public static Border Hairline(Thickness? margin = null)
    {
        var line = new Border { Height = 0.8, Margin = margin ?? default, IsHitTestVisible = false };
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

    /// <summary>Apple iOS Inset Grouped container (rounded surface with inset hairlines between rows).</summary>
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
            CornerRadius = new(14),
            ClipToBounds = true
        };
        Surface(card, surfaceKey);
        return card;
    }

    /// <summary>Apple iOS 17/18 circular muted-fill sheet close button (30px circle inside 44px touch target).</summary>
    public static Button CloseCircleButton(string automationName, Action click)
    {
        var glyph = Icon("x", 14, weight: "regular");
        Token(glyph, TextElement.ForegroundProperty, "TextSecondaryBrush");
        var circle = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new(15),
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

    /// <summary>Apple iOS circular toolbar icon button (34px muted circle inside 44px touch target).</summary>
    public static Button ChromeCircleButton(string automationName, string icon, Action click, bool active = false)
    {
        var circle = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new(17),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = Icon(icon, 18, active ? AppleBlue : null)
        };
        if (active) circle.Background = AppleBlueSoft;
        else Surface(circle, "SurfaceMutedBrush");
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.Width = button.Height = button.MinWidth = button.MinHeight = 44;
        button.Padding = new(0);
        button.Content = circle;
        return button;
    }

    public static Button Button(string name, Action click, string? icon = null, string? text = null, bool primary = false, IBrush? ink = null, bool tactile = true)
    {
        var color = primary ? Brushes.White : ink;
        var iconOnly = icon is not null && text is null;
        var button = new Button
        {
            MinWidth = 44,
            MinHeight = 44,
            Width = iconOnly ? 44 : double.NaN,
            Height = iconOnly ? 44 : double.NaN,
            Padding = new Thickness(iconOnly ? 0 : 14, 0),
            BorderThickness = new(0),
            CornerRadius = new(iconOnly ? 22 : 14),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = primary ? AppleBlue : Brushes.Transparent,
            Content = icon is null ? Text(text ?? name, 15, primary, color) :
                text is null ? Icon(icon, 20, color) : Row(6, Icon(icon, 18, color), Text(text, 15, primary, color))
        };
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
        var color = primary ? Brushes.White : ink;
        Control inner = icon is null ? Text(text ?? name, 13.5, primary, color) :
            text is null ? Icon(icon, 17, color) : Row(5, Icon(icon, 15, color), Text(text, 13.5, primary, color));
        var capsule = new Border
        {
            Height = capsuleHeight,
            CornerRadius = new(capsuleHeight / 2),
            Padding = new Thickness(text is null ? 10 : 14, 0),
            Child = inner,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (primary) capsule.Background = AppleBlue;
        else if (surfaceKey is not null) Surface(capsule, surfaceKey);
        var button = Button(name, click);
        MobileMotion.CapsuleButton(button);
        button.MinHeight = Math.Max(40, capsuleHeight);
        button.Padding = new(0);
        button.Background = Brushes.Transparent;
        button.Content = capsule;
        return button;
    }

    /// <summary>Apple iOS Segmented Control container with elevated white active pill.</summary>
    public static Border SegmentedTrack(Grid itemsGrid, double radius = 10)
    {
        var track = new Border
        {
            Child = itemsGrid,
            CornerRadius = new(radius),
            Padding = new(2.5),
            MinHeight = 38
        };
        Surface(track, "SurfaceMutedBrush");
        return track;
    }

    public static void StyleSegment(Button button, bool selected)
    {
        MobileMotion.SurfaceButton(button);
        button.CornerRadius = new(8);
        button.MinHeight = 34;
        button.BorderThickness = new(0);
        if (selected)
        {
            Token(button, TemplatedControl.BackgroundProperty, "SurfaceBrush");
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
                Token(tb, TextBlock.ForegroundProperty, "TextSecondaryBrush");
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
        input.MinHeight = 38;
        input.FontSize = 15;
        input.VerticalContentAlignment = VerticalAlignment.Center;
        var row = new Grid { ColumnDefinitions = new("20,*"), ColumnSpacing = 8 };
        var glyph = Icon("magnifying-glass", 16);
        Token(glyph, TextElement.ForegroundProperty, "TextMutedBrush");
        row.Children.Add(glyph);
        Grid.SetColumn(input, 1);
        row.Children.Add(input);
        var frame = new Border
        {
            Child = row,
            CornerRadius = new(11),
            Padding = new(12, 1),
            MinHeight = 40,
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

    public static Border CheckMark(int index, bool selecting = true)
    {
        var selected = index > 0;
        var mark = new Border
        {
            Width = selected ? 23 : 21,
            Height = selected ? 23 : 21,
            CornerRadius = new(12),
            BorderThickness = new(selected ? 1.75 : 1.4),
            BorderBrush = selected ? Brushes.White : StudioTheme.Brush(selecting ? "#D9FFFFFF" : "#80FFFFFF"),
            Background = selected ? AppleBlue : StudioTheme.Brush(selecting ? "#58000000" : "#26000000"),
            BoxShadow = selected ? BoxShadows.Parse("0 2 6 0 #3D000000") : default
        };
        if (selected)
        {
            var label = Text(index.ToString(), 11, true, Brushes.White);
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
