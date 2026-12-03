using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

/// <summary>Bottom-centered single toast styled with FKFinder's frosted glass notification card.</summary>
public sealed class NativeToast : Border, IDisposable
{
    private static readonly IBrush SurfaceBrush = StudioTheme.Brush("#ECFAFCFF");
    private static readonly IBrush BorderColor = StudioTheme.Brush("#D8E1E8F0");
    private static readonly IBrush InfoBadgeBg = StudioTheme.Brush("#18007AFF");
    private static readonly IBrush InfoIconInk = StudioTheme.Brush("#007AFF");
    private static readonly IBrush ErrorBadgeBg = StudioTheme.Brush("#18FF3B4D");
    private static readonly IBrush ErrorIconInk = StudioTheme.Brush("#E52636");
    private static readonly BoxShadows CardShadow = BoxShadows.Parse("0 6 22 -4 #2C0F233F, 0 2 6 0 #160F233F");

    private static WeakReference<NativeToast>? active;
    private readonly NativeCssTextBlock text = new()
    {
        FontFamily = StudioTheme.UiFont,
        Foreground = StudioTheme.InkPrimary,
        FontSize = 13,
        LineHeight = 19,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Border badge = new()
    {
        Width = 28,
        Height = 28,
        CornerRadius = new CornerRadius(14),
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Grid contentRow = new()
    {
        ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
        ColumnSpacing = 10
    };
    private readonly DesktopBackdropBlur blur = new()
    {
        Sigma = 12,
        Radius = 14,
        MirrorEdges = true,
        IsHitTestVisible = false
    };
    private static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(5);
    private readonly DispatcherTimer timer = new();
    private Action? onAction;
    private bool invokeFromBody;
    private long version;

    public NativeToast()
    {
        IsVisible = false;
        CornerRadius = StudioTheme.RadiusXl;
        MinHeight = 44;
        MaxWidth = 480;
        UseLayoutRounding = false;
        Background = SurfaceBrush;
        BorderBrush = BorderColor;
        BorderThickness = new Thickness(1);
        Margin = new Thickness(16, 0, 16, 20);
        BoxShadow = CardShadow;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Bottom;

        Grid.SetColumn(badge, 0);
        Grid.SetColumn(text, 1);
        contentRow.Children.Add(badge);
        contentRow.Children.Add(text);

        var padded = new Border { Padding = new Thickness(12, 8, 14, 8), Child = contentRow };
        Child = new Grid { Children = { blur, padded } };
        timer.Tick += (_, _) => Hide();
        Tapped += (_, e) =>
        {
            if (!invokeFromBody || e.Source is not Visual origin
                || origin.GetSelfAndVisualAncestors().OfType<Button>().Any()) return;
            InvokeAction();
            e.Handled = true;
        };
    }

    public void Show(string message, bool error = false) => Show(message, error, null, null);

    public void Show(string message, bool error, string? actionLabel, Action? action, bool dismissible = false,
        TimeSpan? duration = null, bool clickBody = false)
    {
        if (active?.TryGetTarget(out var previous) == true && !ReferenceEquals(previous, this)) previous.Hide();
        active = new WeakReference<NativeToast>(this);
        var requested = ++version;
        onAction = action;
        invokeFromBody = clickBody && action is not null;
        Cursor = invokeFromBody ? new Cursor(StandardCursorType.Hand) : null;

        while (contentRow.Children.Count > 2) contentRow.Children.RemoveAt(2);

        var icon = new PhosphorIcon(error ? "warning-circle" : "info")
        {
            Width = 16,
            Height = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        TextElement.SetForeground(icon, error ? ErrorIconInk : InfoIconInk);
        badge.Background = error ? ErrorBadgeBg : InfoBadgeBg;
        badge.Child = icon;

        if (action is not null && !string.IsNullOrWhiteSpace(actionLabel))
        {
            var link = new Button
            {
                Content = actionLabel,
                Height = 28,
                MinHeight = 28,
                MinWidth = 0,
                Padding = new Thickness(10, 0),
                CornerRadius = StudioTheme.RadiusInteraction,
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                Foreground = StudioTheme.Accent,
                Background = StudioTheme.AccentSoft,
                BorderThickness = default,
                VerticalAlignment = VerticalAlignment.Center,
                Classes = { "native-toast-action" }
            };
            global::Avalonia.Automation.AutomationProperties.SetName(link, actionLabel);
            link.Click += (_, _) =>
            {
                if (!IsVisible || requested != version) return;
                InvokeAction();
            };
            Grid.SetColumn(link, 2);
            contentRow.Children.Add(link);
        }

        contentRow.ColumnDefinitions = new(dismissible ? "Auto,*,Auto,Auto" : "Auto,*,Auto");
        if (dismissible)
        {
            var closeIcon = new PhosphorIcon("x") { Width = 12, Height = 12 };
            TextElement.SetForeground(closeIcon, StudioTheme.InkMuted);
            var dismiss = new Button
            {
                Content = closeIcon,
                Classes = { "icon-action" },
                Width = 24,
                Height = 24,
                MinWidth = 24,
                MinHeight = 24,
                Padding = default,
                CornerRadius = new CornerRadius(12),
                VerticalAlignment = VerticalAlignment.Center
            };
            global::Avalonia.Automation.AutomationProperties.SetName(dismiss, "忽略");
            ToolTip.SetTip(dismiss, "忽略");
            dismiss.Click += (_, _) => Hide();
            Grid.SetColumn(dismiss, 3);
            contentRow.Children.Add(dismiss);
        }
        text.Text = message;
        IsVisible = true;
        timer.Stop();
        timer.Interval = duration ?? DefaultDuration;
        timer.Start();
    }

    private void InvokeAction()
    {
        var invoke = onAction;
        Hide();
        invoke?.Invoke();
    }

    private void Hide()
    {
        IsVisible = false;
        timer.Stop();
        onAction = null;
        invokeFromBody = false;
        version++;
    }

    public void Dispose()
    {
        Hide();
        if (active?.TryGetTarget(out var previous) == true && ReferenceEquals(previous, this)) active = null;
    }
}
