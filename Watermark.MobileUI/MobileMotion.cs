using Avalonia.Controls;

namespace Watermark.MobileUI;

/// <summary>Focused mobile motion configuration: smooth push/pop page transitions only, zero distracting control jitter.</summary>
public static class MobileMotion
{
    public static bool ReducedMotion { get; set; }
    public static bool PageTransitionsEnabled { get; set; } = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();
    public static bool ShouldAnimatePages => !ReducedMotion && PageTransitionsEnabled;

    public static readonly TimeSpan PageEnter = TimeSpan.FromMilliseconds(230);
    public static readonly TimeSpan PagePop = TimeSpan.FromMilliseconds(200);

    public static T Tactile<T>(T control) where T : Control => SetButtonClass(control, "mobile-press");
    public static Button SurfaceButton(Button button) => SetButtonClass(button, "mobile-surface");
    public static Button RowButton(Button button) => SetButtonClass(button, "mobile-row");
    public static Button ChromeButton(Button button) => SetButtonClass(button, "mobile-chrome");
    public static Button CapsuleButton(Button button) => SetButtonClass(button, "mobile-capsule");
    public static Button TileButton(Button button) => SetButtonClass(button, "mobile-tile");

    private static T SetButtonClass<T>(T control, string styleClass) where T : Control
    {
        control.Classes.Remove("mobile-press");
        control.Classes.Remove("mobile-surface");
        control.Classes.Remove("mobile-row");
        control.Classes.Remove("mobile-chrome");
        control.Classes.Remove("mobile-capsule");
        control.Classes.Remove("mobile-tile");
        control.Classes.Remove("tool");
        control.Classes.Add(styleClass);
        return control;
    }
}
