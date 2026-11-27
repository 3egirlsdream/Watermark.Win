using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

public sealed partial class TextContentEditor
{
    private const double ChoicePopupGap = 5;
    private readonly HashSet<NativeSelect> openDesktopChoices = [];
    private Thickness DesktopComposeMargin => compactDesktop ? new(13, 14, 13, 26) : new(20, 18, 30, 24);

    private ScrollContentPresenter? DesktopChoiceViewport() => composeScroll.GetVisualDescendants()
        .OfType<ScrollContentPresenter>().FirstOrDefault(presenter => ReferenceEquals(presenter.TemplatedParent, composeScroll));

    private void ConfigureDesktopChoicePopup(NativeSelect choice)
    {
        var popup = choice.OptionsPopup;
        var surface = popup.Child!;
        popup.PlacementConstraintAdjustment = default;
        choice.AttachedToVisualTree += (_, _) => popup.OverlayInputPassThroughElement = composeScroll;
        popup.Opened += (_, _) =>
        {
            if (!popup.IsOpen) return;
            openDesktopChoices.Add(choice);
            UpdateDesktopChoicePopups();
        };
        popup.Closed += (_, _) =>
        {
            openDesktopChoices.Remove(choice);
            popup.PlacementTarget = choice;
            popup.PlacementRect = null;
            popup.HorizontalOffset = 0;
            popup.VerticalOffset = ChoicePopupGap;
            surface.Clip = null;
            if (openDesktopChoices.Count == 0 && desktopCompose is { } compose)
                compose.Margin = DesktopComposeMargin;
            else UpdateDesktopChoicePopups();
        };

        // Let the list reveal its rows internally. The form moves its viewport once for each focus change.
        surface.AddHandler(RequestBringIntoViewEvent, (_, args) => args.Handled = true);
        surface.GotFocus += (_, args) =>
        {
            if (args.Source is Control option && args.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional)
                Dispatcher.UIThread.Post(() => RevealDesktopChoiceOption(choice, option), DispatcherPriority.Loaded);
        };
    }

    private void UpdateDesktopChoicePopups()
    {
        if (openDesktopChoices.Count == 0 || desktopCompose is not { } compose || DesktopChoiceViewport() is not { } viewport)
            return;

        var margin = DesktopComposeMargin;
        var bottom = compose.Bounds.Height + margin.Bottom;
        foreach (var choice in openDesktopChoices)
        {
            var popup = choice.OptionsPopup;
            var surface = popup.Child!;
            if (choice.TranslatePoint(default, viewport) is not { } anchor
                || choice.TranslatePoint(default, compose) is not { } insideCompose) continue;
            // Offset from the viewport origin so a scrolled-out anchor is not clamped to its bounds.
            popup.PlacementTarget = viewport;
            popup.PlacementRect = default(Rect);
            popup.HorizontalOffset = anchor.X;
            popup.VerticalOffset = anchor.Y + choice.Bounds.Height + ChoicePopupGap;
            bottom = Math.Max(bottom, insideCompose.Y + choice.Bounds.Height + ChoicePopupGap + surface.Bounds.Height);
            if (viewport.TranslatePoint(default, surface) is not { } clipOrigin) continue;
            var clip = new Rect(clipOrigin, viewport.Bounds.Size);
            if (surface.Clip is not RectangleGeometry rectangle || rectangle.Rect != clip)
                surface.Clip = new RectangleGeometry(clip);
        }
        compose.Margin = new Thickness(margin.Left, margin.Top, margin.Right, bottom - compose.Bounds.Height);
    }

    private void RevealDesktopChoiceOption(NativeSelect choice, Control option)
    {
        if (!option.IsFocused || !openDesktopChoices.Contains(choice) || DesktopChoiceViewport() is not { } viewport)
            return;
        var popup = choice.OptionsPopup;
        if (choice.TranslatePoint(default, viewport) is not { } anchor
            || option.TranslatePoint(default, popup.Child!) is not { } inPopup) return;

        var top = anchor.Y + choice.Bounds.Height + ChoicePopupGap + inPopup.Y;
        RevealDesktopFocus(composeScroll, top, option.Bounds.Height, viewport.Bounds.Height);
    }

    private static void RevealDesktopFocus(ScrollViewer scroll, double top, double elementHeight, double viewportHeight)
    {
        var bottom = top + elementHeight;
        // Chromium reveals a partially visible row at the nearest edge and centers a wholly hidden row.
        double shift;
        if (top >= viewportHeight || bottom <= 0) shift = (top + bottom - viewportHeight) / 2;
        else if (bottom > viewportHeight) shift = bottom - viewportHeight;
        else shift = Math.Min(top, 0);
        if (shift != 0)
            scroll.Offset = new Vector(scroll.Offset.X, scroll.Offset.Y + shift);
    }
}
