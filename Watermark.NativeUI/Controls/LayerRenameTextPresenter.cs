using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

public sealed class LayerRenameTextPresenter : TextPresenter
{
    public LayerRenameTextPresenter() => AddHandler(RequestBringIntoViewEvent, RevealCaret);

    protected override Size MeasureOverride(Size availableSize)
    {
        var measured = base.MeasureOverride(availableSize);
        return measured.WithWidth(TextLayout.WidthIncludingTrailingWhitespace);
    }

    private void RevealCaret(object? sender, RequestBringIntoViewEventArgs e)
    {
        if (!ReferenceEquals(e.TargetObject, this)
            || this.FindAncestorOfType<ScrollViewer>() is not { } scroll
            || scroll.Viewport.Width <= 0)
            return;

        // Caret requests can repeat before the content has been arranged at its new offset.
        // The presenter is the scroll content, so its caret position is already absolute within it.
        var position = e.TargetRect.X;
        var offset = scroll.Offset.X;
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var pixel = 1 / scaling;
        var left = position - pixel;
        var right = position + pixel - scroll.Viewport.Width;
        if (position < offset) offset = Math.Floor(left * scaling) / scaling;
        else if (right > offset) offset = Math.Ceiling(right * scaling) / scaling;

        scroll.SetCurrentValue(ScrollViewer.OffsetProperty, new Vector(offset, scroll.Offset.Y));
        this.FindAncestorOfType<DesignerLayerTree>()?.RevealRenameCaret(this, e.TargetRect, scaling);
        e.Handled = true;
    }
}
