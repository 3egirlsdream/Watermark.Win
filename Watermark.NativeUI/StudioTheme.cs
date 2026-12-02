using Avalonia;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>Unified design tokens migrated directly from FKFinder ThemeTokens / TypographyTokens.</summary>
public static class StudioTheme
{
    public static readonly FontFamily UiFont = new("System Font, PingFang SC, Apple Color Emoji, Segoe UI, Helvetica Neue, Arial");
    public static readonly FontFamily MonoFont = new("Menlo, Monaco, monospace");

    // FKFinder brand accent
    public static readonly Color AccentColor = Color.Parse("#2463D4");
    public static readonly Color AccentHoverColor = Color.Parse("#1F56BA");
    public static readonly Color AccentPressedColor = Color.Parse("#1B4CA3");
    public static readonly Color AccentSoftColor = Color.Parse("#E5EEFC");
    public static readonly Color AccentSoftHoverColor = Color.Parse("#D8E6FA");
    public static readonly Color AccentBorderColor = Color.Parse("#A4BCF2");

    public static readonly IBrush Accent = new SolidColorBrush(AccentColor);
    public static readonly IBrush AccentHover = new SolidColorBrush(AccentHoverColor);
    public static readonly IBrush AccentPressed = new SolidColorBrush(AccentPressedColor);
    public static readonly IBrush AccentSoft = new SolidColorBrush(AccentSoftColor);
    public static readonly IBrush AccentSoftHover = new SolidColorBrush(AccentSoftHoverColor);
    public static readonly IBrush AccentBorder = new SolidColorBrush(AccentBorderColor);

    // FKFinder surfaces
    public static readonly IBrush WindowBackground = new SolidColorBrush(Color.Parse("#F3F4F6"));
    public static readonly IBrush TitleBarSurface = new SolidColorBrush(Color.Parse("#F7F7F8"));
    public static readonly IBrush ChromeSurface = new SolidColorBrush(Color.Parse("#FFFFFF"));
    public static readonly IBrush PanelSurface = new SolidColorBrush(Color.Parse("#F7F7F8"));
    public static readonly IBrush CardSurface = new SolidColorBrush(Color.Parse("#FFFFFF"));
    public static readonly IBrush SubtleSurface = new SolidColorBrush(Color.Parse("#F3F4F6"));
    public static readonly IBrush AlternateRowSurface = new SolidColorBrush(Color.Parse("#F7F8FA"));
    public static readonly IBrush HoverSurface = new SolidColorBrush(Color.Parse("#ECEEF2"));
    public static readonly IBrush InputSurface = new SolidColorBrush(Color.Parse("#080F172A"));
    public static readonly IBrush DesignerStage = new SolidColorBrush(Color.Parse("#1B1D21"));
    public static readonly IBrush WorkspaceStage = new SolidColorBrush(Color.Parse("#F3F4F6"));
    public static readonly IBrush StatusBarSurface = new SolidColorBrush(Color.Parse("#F7F7F8"));
    public static readonly IBrush DialogGroupSurface = new SolidColorBrush(Color.Parse("#F8F8F8"));
    public static readonly IBrush DialogDivider = new SolidColorBrush(Color.Parse("#EEEEEE"));
    public static readonly IBrush OverlayScrim = new SolidColorBrush(Colors.Black, 0.32);

    // FKFinder borders & dividers
    public static readonly IBrush Border = new SolidColorBrush(Color.Parse("#E1E4E9"));
    public static readonly IBrush WindowBorder = new SolidColorBrush(Color.Parse("#E8E8E8"));
    public static readonly IBrush BorderStrong = new SolidColorBrush(Color.Parse("#7C8491"));

    // FKFinder typography
    public static readonly IBrush InkPrimary = new SolidColorBrush(Color.Parse("#1D1D1F"));
    public static readonly IBrush InkSecondary = new SolidColorBrush(Color.Parse("#4A505A"));
    public static readonly IBrush InkMuted = new SolidColorBrush(Color.Parse("#59606B"));
    public static readonly IBrush InkSubtle = new SolidColorBrush(Color.Parse("#737A86"));

    // FKFinder semantic colors
    public static readonly IBrush Danger = new SolidColorBrush(Color.Parse("#BF3B43"));
    public static readonly IBrush DangerHover = new SolidColorBrush(Color.Parse("#A32E38"));
    public static readonly IBrush DangerSoft = new SolidColorBrush(Color.Parse("#18FF3B4D"));
    public static readonly IBrush Warning = new SolidColorBrush(Color.Parse("#CE7900"));
    public static readonly IBrush WarningSoft = new SolidColorBrush(Color.Parse("#1AF5A623"));
    public static readonly IBrush Success = new SolidColorBrush(Color.Parse("#23784D"));
    public static readonly IBrush SuccessSoft = new SolidColorBrush(Color.Parse("#1920B64B"));
    public static readonly IBrush Info = new SolidColorBrush(Color.Parse("#007AFF"));
    public static readonly IBrush InfoSoft = new SolidColorBrush(Color.Parse("#18007AFF"));

    // Layer type badge tints
    public static readonly IBrush ContainerTint = new SolidColorBrush(Color.Parse("#2463D4"));
    public static readonly IBrush TextTint = new SolidColorBrush(Color.Parse("#23784D"));
    public static readonly IBrush LogoTint = new SolidColorBrush(Color.Parse("#CE7900"));
    public static readonly IBrush LineTint = new SolidColorBrush(Color.Parse("#7C3AED"));

    // FKFinder shadows
    public static readonly BoxShadows CardShadow = BoxShadows.Parse("0 0 2 0 #16000000");
    public static readonly BoxShadows ThumbnailShadow = BoxShadows.Parse("0 0 3 0 #28000000");
    public static readonly BoxShadows FloatingShadow = BoxShadows.Parse("0 8 24 -4 #36000000, 0 2 6 -1 #1E000000");
    public static readonly BoxShadows DialogShadow = BoxShadows.Parse("0 0 34 -10 #30000000");
    public static readonly BoxShadows PrimaryButtonShadow = BoxShadows.Parse("0 2 8 0 #282463D4");

    // FKFinder radii
    public static readonly CornerRadius RadiusSm = new(4);
    public static readonly CornerRadius RadiusMd = new(7);
    public static readonly CornerRadius RadiusInteraction = new(8);
    public static readonly CornerRadius RadiusLg = new(10);
    public static readonly CornerRadius RadiusXl = new(14);

    public static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
}
