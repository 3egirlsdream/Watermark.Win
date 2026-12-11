using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

/// <summary>
/// Migrated from FKFinder PopupGlass: adds FKFinder's translucent frosted backdrop
/// to ContextMenu, MenuFlyout, ComboBox popups and floating cards without replacing templates.
/// </summary>
public sealed class FKPopupGlass : AvaloniaObject
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<FKPopupGlass, Border, bool>("IsEnabled");

    public static readonly AttachedProperty<bool> IsFloatingProperty =
        AvaloniaProperty.RegisterAttached<FKPopupGlass, Border, bool>("IsFloating");

    public static readonly AttachedProperty<bool> IsBlurSuspendedProperty =
        AvaloniaProperty.RegisterAttached<FKPopupGlass, Border, bool>("IsBlurSuspended");

    public static bool GetIsEnabled(Border border) => border.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(Border border, bool value) => border.SetValue(IsEnabledProperty, value);
    public static bool GetIsFloating(Border border) => border.GetValue(IsFloatingProperty);
    public static void SetIsFloating(Border border, bool value) => border.SetValue(IsFloatingProperty, value);
    public static bool GetIsBlurSuspended(Border border) => border.GetValue(IsBlurSuspendedProperty);
    public static void SetIsBlurSuspended(Border border, bool value) => border.SetValue(IsBlurSuspendedProperty, value);

    static FKPopupGlass()
    {
        IsEnabledProperty.Changed.AddClassHandler<Border>((border, change) =>
        {
            if (change.GetNewValue<bool>())
            {
                border.AttachedToVisualTree += OnAttached;
                if (border.IsAttachedToVisualTree()) Install(border);
            }
            else
            {
                border.AttachedToVisualTree -= OnAttached;
                if (border.Child is GlassPanel panel)
                {
                    var content = panel.ContentHost.Child;
                    panel.ContentHost.Child = null;
                    border.Child = content;
                }
            }
        });
    }

    private static void OnAttached(object? sender, VisualTreeAttachmentEventArgs e) => Install((Border)sender!);

    private static void Install(Border border)
    {
        if (border.Child is GlassPanel) return;
        var content = border.Child;
        border.Child = null;
        border.Child = new GlassPanel(border, content);
    }

    private sealed class GlassPanel : Grid
    {
        public Border ContentHost { get; }

        public GlassPanel(Border owner, Control? content)
        {
            var blur = new DesktopBackdropBlur
            {
                Sigma = 10,
                Radius = Math.Max(0, owner.CornerRadius.TopLeft),
                MirrorEdges = true,
                IsHitTestVisible = false
            };

            var tint = new Border
            {
                IsHitTestVisible = false,
                BorderThickness = new Thickness(1)
            };
            tint.Bind(Border.CornerRadiusProperty, owner.GetObservable(Border.CornerRadiusProperty));
            tint[!Border.BorderBrushProperty] = tint.GetResourceObservable("PopupGlassBorderBrush").ToBinding();

            ContentHost = new Border { Child = content };
            Children.Add(blur);
            Children.Add(tint);
            Children.Add(ContentHost);

            void UpdateMaterial()
            {
                var floating = GetIsFloating(owner);
                var suspended = GetIsBlurSuspended(owner);
                blur.Sigma = floating ? 14 : 10;
                blur.IsVisible = !suspended;
                tint[!Border.BackgroundProperty] = tint.GetResourceObservable(floating ? "FloatingGlassSurfaceBrush" : "PopupGlassSurfaceBrush").ToBinding();
            }

            void UpdatePaddingAndRadius()
            {
                var p = owner.Padding;
                Margin = new Thickness(-p.Left, -p.Top, -p.Right, -p.Bottom);
                ContentHost.Padding = p;
                var maxRadius = owner.Bounds.Height > 0 ? owner.Bounds.Height / 2 : double.PositiveInfinity;
                blur.Radius = Math.Min(Math.Max(0, owner.CornerRadius.TopLeft), maxRadius);
            }

            void OnOwnerChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
            {
                if (e.Property == Border.PaddingProperty || e.Property == Border.CornerRadiusProperty || e.Property == Visual.BoundsProperty)
                    UpdatePaddingAndRadius();
                else if (e.Property == IsFloatingProperty || e.Property == IsBlurSuspendedProperty)
                    UpdateMaterial();
            }

            AttachedToVisualTree += (_, _) =>
            {
                owner.PropertyChanged -= OnOwnerChanged;
                owner.PropertyChanged += OnOwnerChanged;
                UpdateMaterial();
                UpdatePaddingAndRadius();
            };
            DetachedFromVisualTree += (_, _) => owner.PropertyChanged -= OnOwnerChanged;

            owner.PropertyChanged += OnOwnerChanged;
            UpdateMaterial();
            UpdatePaddingAndRadius();
        }
    }
}
