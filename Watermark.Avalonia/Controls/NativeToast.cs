using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Watermark.Avalonia.Controls;

/// <summary>The same compact, single bottom notice used by the desktop workspace.</summary>
public sealed class NativeToast : Border, IDisposable
{
    private static readonly Thickness MessagePadding = new(13, 9);
    private static readonly Thickness TrailingGutter = new(0, 0, 5, 0);
    private static readonly IBrush NoticeBackground = DesktopColorTypography.Brush("#263447");
    private static readonly IBrush ErrorBackground = DesktopColorTypography.Brush("#B34434");
    private static readonly IBrush ActionForeground = DesktopColorTypography.Brush("#DCEAFF");
    private static WeakReference<NativeToast>? active;
    private readonly NativeCssTextBlock text = new()
    {
        FontFamily = DesktopColorTypography.Family, Foreground = Brushes.White,
        FontSize = 11, LineHeight = 16, TextWrapping = TextWrapping.Wrap, Margin = MessagePadding
    };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private Action? onAction;
    private long version;

    public NativeToast()
    {
        Child = text;
        IsVisible = false;
        CornerRadius = new CornerRadius(7);
        MinHeight = 34;
        UseLayoutRounding = false;
        Padding = TrailingGutter;
        Margin = new Thickness(16, 0, 16, 18);
        BoxShadow = new BoxShadows(new BoxShadow { Blur = 28, OffsetY = 10, Color = Color.Parse("#331F2937") });
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Bottom;
        timer.Tick += (_, _) => Hide();
    }

    public void Show(string message, bool error = false) => Show(message, error, null, null);

    public void Show(string message, bool error, string? actionLabel, Action? action)
    {
        if (active?.TryGetTarget(out var previous) == true && !ReferenceEquals(previous, this)) previous.Hide();
        active = new WeakReference<NativeToast>(this);
        var requested = ++version;
        onAction = action;
        Child = null;
        if (text.Parent is Grid oldRow) oldRow.Children.Remove(text);
        if (action is not null && !string.IsNullOrWhiteSpace(actionLabel))
        {
            // Masa's button label reserves one additional letter space at the leading edge.
            const double letterSpacing = 11d * 1.25 / 14;
            var label = new NativeCssTextBlock
            {
                Text = actionLabel, FontFamily = DesktopColorTypography.Family,
                FontSize = 11, LineHeight = 14.5, FontWeight = FontWeight.Medium,
                LetterSpacing = letterSpacing, Padding = new Thickness(letterSpacing, 0, 0, 0),
                Foreground = ActionForeground, IsHitTestVisible = false
            };
            var link = new Button
            {
                Content = label, FontSize = label.FontSize, FontWeight = label.FontWeight,
                Foreground = ActionForeground, Background = Brushes.Transparent,
                MinWidth = 0, MinHeight = 0, Height = 28, Padding = new Thickness(8, 0),
                CornerRadius = new CornerRadius(4), BorderThickness = default, FocusAdorner = null,
                VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center, Classes = { "native-toast-action" }
            };
            global::Avalonia.Automation.AutomationProperties.SetName(link, actionLabel);
            link.Click += (_, _) =>
            {
                if (!IsVisible || requested != version) return;
                var invoke = onAction;
                Hide();
                invoke?.Invoke();
            };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(text);
            Grid.SetColumn(link, 1);
            row.Children.Add(link);
            Child = row;
        }
        else
        {
            Child = text;
        }
        text.Text = message;
        Background = error ? ErrorBackground : NoticeBackground;
        IsVisible = true;
        timer.Stop();
        timer.Start();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        // A wrapped message uses the full viewport allowance, even if its longest line ends early.
        return double.IsFinite(availableSize.Width) && text.TextLayout.TextLines.Count > 1
            ? size.WithWidth(availableSize.Width)
            : size;
    }

    private void Hide()
    {
        IsVisible = false;
        timer.Stop();
        onAction = null;
        version++;
    }

    public void Dispose()
    {
        Hide();
        if (active?.TryGetTarget(out var previous) == true && ReferenceEquals(previous, this)) active = null;
    }
}
