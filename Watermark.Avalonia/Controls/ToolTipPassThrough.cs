using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

/// <summary>
/// Makes ToolTip popups non-blocking by disabling hit-testing on the ToolTip, its hosting Popup,
/// and the PopupHost (native PopupRoot on macOS/Windows or OverlayPopupHost), and dismisses open
/// tooltips on mouse-wheel scrolling without consuming the scroll event.
/// </summary>
public sealed class ToolTipPassThrough : AvaloniaObject
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ToolTipPassThrough, ToolTip, bool>("IsEnabled");

    private static readonly ConditionalWeakTable<ToolTip, WheelDismissRegistration> WheelRegistrations = new();

    public static bool GetIsEnabled(ToolTip toolTip) => toolTip.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(ToolTip toolTip, bool value) => toolTip.SetValue(IsEnabledProperty, value);

    static ToolTipPassThrough()
    {
        IsEnabledProperty.Changed.AddClassHandler<ToolTip>((toolTip, change) =>
        {
            if (change.GetNewValue<bool>())
            {
                toolTip.AttachedToVisualTree -= OnAttachedToVisualTree;
                toolTip.DetachedFromVisualTree -= OnDetachedFromVisualTree;
                toolTip.AttachedToVisualTree += OnAttachedToVisualTree;
                toolTip.DetachedFromVisualTree += OnDetachedFromVisualTree;

                ApplyPassThrough(toolTip);
                if (toolTip.IsAttachedToVisualTree())
                    AttachWheelDismiss(toolTip);
            }
            else
            {
                toolTip.AttachedToVisualTree -= OnAttachedToVisualTree;
                toolTip.DetachedFromVisualTree -= OnDetachedFromVisualTree;
                DetachWheelDismiss(toolTip);
            }
        });
    }

    private static void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not ToolTip toolTip) return;
        ApplyPassThrough(toolTip);
        AttachWheelDismiss(toolTip);
    }

    private static void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is ToolTip toolTip)
            DetachWheelDismiss(toolTip);
    }

    private static void ApplyPassThrough(ToolTip toolTip)
    {
        toolTip.SetCurrentValue(InputElement.IsHitTestVisibleProperty, false);

        if (toolTip.Parent is Popup popup)
            popup.SetCurrentValue(InputElement.IsHitTestVisibleProperty, false);

        if (FindPopupHost(toolTip) is { } host)
            host.SetCurrentValue(InputElement.IsHitTestVisibleProperty, false);
    }

    private static InputElement? FindPopupHost(ToolTip toolTip)
    {
        foreach (var ancestor in toolTip.GetVisualAncestors())
        {
            if (ancestor is PopupRoot or OverlayPopupHost)
                return (InputElement)ancestor;
        }

        return null;
    }

    private static void AttachWheelDismiss(ToolTip toolTip)
    {
        DetachWheelDismiss(toolTip);

        if (toolTip.Parent is not Popup { PlacementTarget: Control owner }) return;
        if (TopLevel.GetTopLevel(owner) is not { } topLevel) return;

        EventHandler<PointerWheelEventArgs> handler = (_, _) =>
        {
            if (!ToolTip.GetIsOpen(owner)) return;
            owner.ClearValue(ToolTip.IsOpenProperty);
            if (ToolTip.GetIsOpen(owner))
                owner.SetCurrentValue(ToolTip.IsOpenProperty, false);
        };

        topLevel.AddHandler(InputElement.PointerWheelChangedEvent, handler, RoutingStrategies.Tunnel, handledEventsToo: true);
        WheelRegistrations.Add(toolTip, new WheelDismissRegistration(topLevel, handler));
    }

    private static void DetachWheelDismiss(ToolTip toolTip)
    {
        if (WheelRegistrations.TryGetValue(toolTip, out var registration))
        {
            WheelRegistrations.Remove(toolTip);
            registration.Dispose();
        }
    }

    private sealed class WheelDismissRegistration(TopLevel topLevel, EventHandler<PointerWheelEventArgs> handler) : IDisposable
    {
        public void Dispose() => topLevel.RemoveHandler(InputElement.PointerWheelChangedEvent, handler);
    }
}
