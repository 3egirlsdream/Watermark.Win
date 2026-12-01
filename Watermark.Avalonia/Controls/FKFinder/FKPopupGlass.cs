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

    public static bool GetIsEnabled(Border border) => border.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(Border border, bool value) => border.SetValue(IsEnabledProperty, value);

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
            tint[!Border.BackgroundProperty] = tint.GetResourceObservable("PopupGlassSurfaceBrush").ToBinding();
            tint[!Border.BorderBrushProperty] = tint.GetResourceObservable("PopupGlassBorderBrush").ToBinding();

            ContentHost = new Border { Child = content };
            Children.Add(blur);
            Children.Add(tint);
            Children.Add(ContentHost);

            void UpdatePaddingAndRadius()
            {
                var p = owner.Padding;
                Margin = new Thickness(-p.Left, -p.Top, -p.Right, -p.Bottom);
                ContentHost.Padding = p;
                blur.Radius = Math.Max(0, owner.CornerRadius.TopLeft);
            }

            void OnOwnerChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
            {
                if (e.Property == Border.PaddingProperty || e.Property == Border.CornerRadiusProperty)
                    UpdatePaddingAndRadius();
            }

            AttachedToVisualTree += (_, _) =>
            {
                owner.PropertyChanged -= OnOwnerChanged;
                owner.PropertyChanged += OnOwnerChanged;
                UpdatePaddingAndRadius();
            };
            DetachedFromVisualTree += (_, _) => owner.PropertyChanged -= OnOwnerChanged;

            owner.PropertyChanged += OnOwnerChanged;
            UpdatePaddingAndRadius();
        }
    }
}
