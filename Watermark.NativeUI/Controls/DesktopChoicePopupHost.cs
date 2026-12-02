using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

/// <summary>Keeps desktop choices in the scroll and keyboard order of their form.</summary>
internal sealed class DesktopChoicePopupHost
{
    private const double PopupGap = 5;
    private readonly ScrollViewer scroll;
    private readonly Action<double?>? setPopupBottom;
    private readonly HashSet<NativeSelect> openChoices = [];

    public DesktopChoicePopupHost(Control owner, ScrollViewer scroll, Action<double?>? setPopupBottom = null)
    {
        this.scroll = scroll;
        this.setPopupBottom = setPopupBottom;
        owner.AddHandler(InputElement.KeyDownEvent, HandleTab, RoutingStrategies.Tunnel);
        scroll.LayoutUpdated += (_, _) => UpdatePopups();
        ConfigureFocusScroll(scroll);
    }

    public void Track(NativeSelect choice)
    {
        var popup = choice.OptionsPopup;
        var surface = popup.Child!;
        popup.PlacementConstraintAdjustment = default;
        popup.OverlayInputPassThroughElement = scroll;
        popup.Opened += (_, _) =>
        {
            if (!popup.IsOpen) return;
            openChoices.Add(choice);
            UpdatePopups();
        };
        popup.Closed += (_, _) =>
        {
            openChoices.Remove(choice);
            popup.PlacementTarget = choice;
            popup.PlacementRect = null;
            popup.HorizontalOffset = 0;
            popup.VerticalOffset = PopupGap;
            surface.Clip = null;
            if (openChoices.Count == 0) setPopupBottom?.Invoke(null);
            else UpdatePopups();
        };

        // The popup scrolls its rows internally. The form reveals the focused row once.
        surface.AddHandler(Control.RequestBringIntoViewEvent, (_, args) => args.Handled = true);
        surface.GotFocus += (_, args) =>
        {
            if (args.Source is Control option && args.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional)
                Dispatcher.UIThread.Post(() => RevealOption(choice, option), DispatcherPriority.Loaded);
        };
    }

    public void CloseAll()
    {
        foreach (var choice in openChoices.ToArray()) choice.IsDropDownOpen = false;
    }

    private void HandleTab(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Tab || (args.KeyModifiers & ~KeyModifiers.Shift) != 0 || args.Source is not Control current)
            return;

        var direction = args.KeyModifiers == KeyModifiers.Shift ? NavigationDirection.Previous : NavigationDirection.Next;
        foreach (var choice in openChoices)
        {
            if (!choice.TryMoveThroughOpenOptions(current, direction)) continue;
            args.Handled = true;
            break;
        }
    }

    private ScrollContentPresenter? Viewport() => scroll.GetVisualDescendants().OfType<ScrollContentPresenter>()
        .FirstOrDefault(presenter => ReferenceEquals(presenter.TemplatedParent, scroll));

    private void UpdatePopups()
    {
        if (openChoices.Count == 0 || Viewport() is not { } viewport) return;

        double? bottom = null;
        foreach (var choice in openChoices)
        {
            var popup = choice.OptionsPopup;
            var surface = popup.Child!;
            if (choice.TranslatePoint(default, viewport) is not { } anchor) continue;
            // Offsets relative to the viewport remain valid while the anchor is scrolled out of view.
            popup.PlacementTarget = viewport;
            popup.PlacementRect = default(Rect);
            popup.HorizontalOffset = anchor.X;
            popup.VerticalOffset = anchor.Y + choice.Bounds.Height + PopupGap;
            if (setPopupBottom is not null && scroll.Content is Control content && choice.TranslatePoint(default, content) is { } inside)
            {
                var choiceBottom = inside.Y + choice.Bounds.Height + PopupGap + surface.Bounds.Height;
                bottom = Math.Max(bottom ?? 0, choiceBottom);
            }
            if (viewport.TranslatePoint(default, surface) is not { } clipOrigin) continue;
            var clip = new Rect(clipOrigin, viewport.Bounds.Size);
            if (surface.Clip is not RectangleGeometry rectangle || rectangle.Rect != clip)
                surface.Clip = new RectangleGeometry(clip);
        }
        setPopupBottom?.Invoke(bottom);
    }

    private void RevealOption(NativeSelect choice, Control option)
    {
        if (!option.IsFocused || !openChoices.Contains(choice) || Viewport() is not { } viewport
            || choice.TranslatePoint(default, viewport) is not { } anchor
            || option.TranslatePoint(default, choice.OptionsPopup.Child!) is not { } inPopup) return;

        var top = anchor.Y + choice.Bounds.Height + PopupGap + inPopup.Y;
        RevealFocus(scroll, top, option.Bounds.Height, viewport.Bounds.Height);
    }

    public static void ConfigureFocusScroll(ScrollViewer scroll)
    {
        scroll.BringIntoViewOnFocusChange = false;
        scroll.GotFocus += (_, args) =>
        {
            if (args.Source is not Control target || target == scroll) return;
            var viewport = target.GetVisualAncestors().OfType<ScrollContentPresenter>()
                .FirstOrDefault(presenter => ReferenceEquals(presenter.TemplatedParent, scroll));
            if (viewport is null) return;
            if (args.NavigationMethod is not (NavigationMethod.Tab or NavigationMethod.Directional))
            {
                target.BringIntoView();
                return;
            }
            if (target.TranslatePoint(default, viewport) is { } position)
                RevealFocus(scroll, position.Y, target.Bounds.Height, viewport.Bounds.Height);
        };
    }

    private static void RevealFocus(ScrollViewer scroll, double top, double height, double viewportHeight)
    {
        var bottom = top + height;
        // Chromium reveals a partially visible row at the nearest edge and centers a wholly hidden row.
        double shift;
        if (top >= viewportHeight || bottom <= 0) shift = (top + bottom - viewportHeight) / 2;
        else if (bottom > viewportHeight) shift = bottom - viewportHeight;
        else shift = Math.Min(top, 0);
        if (shift != 0) scroll.Offset = new Vector(scroll.Offset.X, scroll.Offset.Y + shift);
    }
}
