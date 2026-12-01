using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Watermark.Avalonia;

public sealed class DesktopInputCaret : Control
{
    public static readonly AttachedProperty<bool> EnabledProperty =
        AvaloniaProperty.RegisterAttached<DesktopInputCaret, TextBox, bool>("Enabled");

    private readonly DispatcherTimer blink = new();
    private TextPresenter? presenter;
    private TextBox? input;
    private TextInputMethodClient? inputClient;
    private ScrollViewer? scroll;
    private IDisposable? nativeCaretOverride;
    private bool visible;
    private bool redrawQueued;

    static DesktopInputCaret()
    {
        EnabledProperty.Changed.AddClassHandler<TextBox>((target, change) =>
            AdornerLayer.SetAdorner(target, change.GetNewValue<bool>() ? new DesktopInputCaret() : null));
    }

    private DesktopInputCaret()
    {
        IsHitTestVisible = false;
        blink.Tick += (_, _) =>
        {
            visible = !visible;
            InvalidateVisual();
        };
    }

    public static bool GetEnabled(TextBox target) => target.GetValue(EnabledProperty);
    public static void SetEnabled(TextBox target, bool value) => target.SetValue(EnabledProperty, value);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        input = AdornerLayer.GetAdornedElement(this) as TextBox;
        if (input is null) return;
        input.TemplateApplied += OnTemplateApplied;
        input.PropertyChanged += OnInputChanged;
        AttachPresenter(input);
    }

    private void OnTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        DetachPresenter();
        if (input is not null) AttachPresenter(input);
    }

    private void AttachPresenter(TextBox field)
    {
        // The input client exposes the presenter's actual insertion rectangle, including bidi and IME affinity.
        var request = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
        field.RaiseEvent(request);
        inputClient = request.Client;
        presenter = inputClient?.TextViewVisual as TextPresenter;
        if (presenter is null) return;

        nativeCaretOverride = presenter.SetValue(TextPresenter.CaretBrushProperty, Brushes.Transparent, BindingPriority.StyleTrigger);
        presenter.CaretBoundsChanged += OnCaretBoundsChanged;
        presenter.PropertyChanged += OnPresenterChanged;
        scroll = presenter.GetVisualAncestors().TakeWhile(ancestor => ancestor != field).OfType<ScrollViewer>().FirstOrDefault();
        if (scroll is not null) scroll.ScrollChanged += OnScrollChanged;
        ResetBlink();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (input is not null)
        {
            input.TemplateApplied -= OnTemplateApplied;
            input.PropertyChanged -= OnInputChanged;
        }
        DetachPresenter();
        input = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void DetachPresenter()
    {
        blink.Stop();
        if (presenter is not null)
        {
            presenter.CaretBoundsChanged -= OnCaretBoundsChanged;
            presenter.PropertyChanged -= OnPresenterChanged;
        }
        if (scroll is not null) scroll.ScrollChanged -= OnScrollChanged;
        nativeCaretOverride?.Dispose();
        nativeCaretOverride = null;
        inputClient = null;
        presenter = null;
        scroll = null;
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e) => InvalidateVisual();

    private void OnCaretBoundsChanged(object? sender, EventArgs e)
    {
        // Text layout may update these bounds during render. Invalidate after that pass.
        if (redrawQueued) return;
        redrawQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            redrawQueued = false;
            if (presenter is not null) ResetBlink();
        }, DispatcherPriority.Background);
    }

    private void OnPresenterChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextPresenter.TextProperty || e.Property == TextPresenter.CaretIndexProperty ||
            e.Property == TextPresenter.SelectionStartProperty || e.Property == TextPresenter.SelectionEndProperty ||
            e.Property == TextPresenter.PreeditTextProperty || e.Property == TextPresenter.PreeditTextCursorPositionProperty ||
            e.Property == TextPresenter.CaretBlinkIntervalProperty)
            ResetBlink();
    }

    private void OnInputChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.IsVisibleProperty || e.Property == InputElement.IsEffectivelyEnabledProperty ||
            e.Property == TextBox.CaretBrushProperty)
            ResetBlink();
    }

    private void ResetBlink()
    {
        blink.Stop();
        visible = input is { IsFocused: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true } &&
            presenter is not null && presenter.SelectionStart == presenter.SelectionEnd;
        if (visible && presenter is { } active && active.CaretBlinkInterval > TimeSpan.Zero)
        {
            blink.Interval = active.CaretBlinkInterval;
            blink.Start();
        }
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (!visible || presenter is null || input is not { IsEffectivelyVisible: true } || inputClient?.TextViewVisual != presenter) return;

        var textHeight = presenter.TextLayout.Height;
        var bounds = inputClient.CursorRectangle;
        if (bounds.Height <= 0) return;
        var verticalOffset = Math.Min(0, presenter.Bounds.Height - textHeight);
        var y = bounds.Y + (presenter.VerticalAlignment switch
        {
            VerticalAlignment.Center => verticalOffset / 2,
            VerticalAlignment.Bottom => verticalOffset,
            _ => 0
        });

        // Paint on the insertion boundary's right side instead of retreating into the final glyph.
        var root = TopLevel.GetTopLevel(input);
        var scaling = root?.RenderScaling ?? 1;
        var pixel = 1 / scaling;
        var origin = root is not null ? input.TranslatePoint(default, root)?.X ?? 0 : 0;
        var x = Math.Ceiling((bounds.X + origin) * scaling) * pixel - origin;
        var caret = new Rect(Math.Min(x, Bounds.Width - pixel), y, pixel, bounds.Height);

        // Use the field as the adorner's anchor so a centered or scrolled text presenter can end at the caret.
        // Allow only the rounded caret width past the viewport edge, into the field's own padding.
        var clip = new Rect(Bounds.Size);
        if (scroll?.Presenter is ScrollContentPresenter content && content.TranslatePoint(default, input) is { } topLeft)
            clip = clip.Intersect(new Rect(topLeft, content.Bounds.Size.WithWidth(content.Bounds.Width + 2 * pixel)));
        using (context.PushClip(clip))
            context.FillRectangle(input.CaretBrush ?? Brushes.Black, caret);
    }
}
