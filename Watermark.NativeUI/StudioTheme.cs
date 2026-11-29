using Avalonia;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>Unified studio design tokens for the Windows desktop interface.</summary>
public static class StudioTheme
{
    public static readonly FontFamily UiFont = new("Microsoft YaHei UI, Segoe UI, MiSans, PingFang SC, sans-serif");
    public static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, Courier New, monospace");

    // Brand accent (refined studio blue — replaces legacy fragmented purple/blue palette)
    public static readonly Color AccentColor = Color.Parse("#2563EB");
    public static readonly Color AccentHoverColor = Color.Parse("#1D4ED8");
    public static readonly Color AccentPressedColor = Color.Parse("#1E40AF");
    public static readonly Color AccentSoftColor = Color.Parse("#EFF6FF");
    public static readonly Color AccentBorderColor = Color.Parse("#BFDBFE");

    public static readonly IBrush Accent = new SolidColorBrush(AccentColor);
    public static readonly IBrush AccentHover = new SolidColorBrush(AccentHoverColor);
    public static readonly IBrush AccentPressed = new SolidColorBrush(AccentPressedColor);
    public static readonly IBrush AccentSoft = new SolidColorBrush(AccentSoftColor);
    public static readonly IBrush AccentBorder = new SolidColorBrush(AccentBorderColor);

    // Surfaces
    public static readonly IBrush ChromeSurface = new SolidColorBrush(Color.Parse("#FFFFFF"));
    public static readonly IBrush PanelSurface = new SolidColorBrush(Color.Parse("#F8FAFC"));
    public static readonly IBrush CardSurface = new SolidColorBrush(Color.Parse("#FFFFFF"));
    public static readonly IBrush SubtleSurface = new SolidColorBrush(Color.Parse("#F1F5F9"));
    public static readonly IBrush HoverSurface = new SolidColorBrush(Color.Parse("#E2E8F0"));
    public static readonly IBrush DesignerStage = new SolidColorBrush(Color.Parse("#222731"));
    public static readonly IBrush WorkspaceStage = new SolidColorBrush(Color.Parse("#E9EDF3"));
    public static readonly IBrush StatusBarSurface = new SolidColorBrush(Color.Parse("#F8FAFC"));

    // Borders & Dividers
    public static readonly IBrush Border = new SolidColorBrush(Color.Parse("#E2E8F0"));
    public static readonly IBrush BorderStrong = new SolidColorBrush(Color.Parse("#CBD5E1"));

    // Typography
    public static readonly IBrush InkPrimary = new SolidColorBrush(Color.Parse("#0F172A"));
    public static readonly IBrush InkSecondary = new SolidColorBrush(Color.Parse("#475569"));
    public static readonly IBrush InkMuted = new SolidColorBrush(Color.Parse("#94A3B8"));

    // Semantic
    public static readonly IBrush Danger = new SolidColorBrush(Color.Parse("#DC2626"));
    public static readonly IBrush DangerSoft = new SolidColorBrush(Color.Parse("#FEF2F2"));
    public static readonly IBrush Warning = new SolidColorBrush(Color.Parse("#F59E0B"));
    public static readonly IBrush Success = new SolidColorBrush(Color.Parse("#16A34A"));

    // Layer type badge tints
    public static readonly IBrush ContainerTint = new SolidColorBrush(Color.Parse("#2563EB"));
    public static readonly IBrush TextTint = new SolidColorBrush(Color.Parse("#059669"));
    public static readonly IBrush LogoTint = new SolidColorBrush(Color.Parse("#D97706"));
    public static readonly IBrush LineTint = new SolidColorBrush(Color.Parse("#7C3AED"));

    // Shadows
    public static readonly BoxShadows CardShadow = BoxShadows.Parse("0 1 3 0 #120F172A, 0 1 2 0 #0A0F172A");
    public static readonly BoxShadows FloatingShadow = BoxShadows.Parse("0 8 24 0 #240F172A, 0 2 6 0 #120F172A");
    public static readonly BoxShadows PrimaryButtonShadow = BoxShadows.Parse("0 2 8 0 #382563EB");

    public static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
}
