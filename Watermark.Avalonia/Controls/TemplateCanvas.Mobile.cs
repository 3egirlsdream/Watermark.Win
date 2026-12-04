using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    public event Action<string>? MobileCollageFrameTapped;
    public event Action<string, string>? MobileCollageFrameSwapped;

    private DispatcherTimer? mobileHold;
    private string? mobileFrame, mobileTarget;
    private bool mobileDragging, mobileMoved, mobileBlank;
    private Point mobileStart;
    private (long Time, Point Position)? lastMobileBlankTap;

    private bool BeginMobilePress(Point point, WMDesignSceneLayer? hit, PointerType pointerType)
    {
        mobileStart = point;
        mobileBlank = hit is null;
        mobileMoved = false;
        if (!mobileBlank) lastMobileBlankTap = null;
        if (!IsCollage || handle is not null || hit is null || Editor is not { } editor
            || LiveControl(hit.NodeId) is not WMContainer slot || !WMCollageTemplate.IsFrame(editor.Draft, slot))
            return false;

        mobileFrame = slot.ID;
        editor.Select(slot.ID);
        InvalidateVisual();
        if (pointerType == PointerType.Touch && !IsLocked(hit) && !string.IsNullOrEmpty(slot.Path))
        {
            if (mobileHold is null)
            {
                mobileHold = new() { Interval = TimeSpan.FromMilliseconds(350) };
                mobileHold.Tick += (_, _) =>
                {
                    mobileHold.Stop();
                    if (mobileFrame is null || mobileMoved) return;
                    mobileDragging = true;
                    Snapped?.Invoke();
                    InvalidateVisual();
                };
            }
            mobileHold.Start();
        }
        return true;
    }

    private bool MoveMobilePress(Point point)
    {
        if (((Vector)(point - mobileStart)).Length >= TapDistance)
        {
            mobileMoved = true;
            lastMobileBlankTap = null;
            mobileHold?.Stop();
        }
        if (mobileFrame is null) return false;
        if (mobileDragging)
        {
            var target = HitLayer(point, false);
            mobileTarget = target is not null && target.NodeId != mobileFrame && !IsLocked(target)
                && collageFrameNumbers.ContainsKey(target.NodeId) ? target.NodeId : null;
            InvalidateVisual();
        }
        return true;
    }

    private bool FinishMobilePress(Point point)
    {
        if (mobileFrame is { } source)
        {
            MoveMobilePress(point);
            var target = mobileTarget;
            var tapped = !mobileDragging && !mobileMoved;
            ResetMobilePress();
            activePointer = null;
            if (target is not null) MobileCollageFrameSwapped?.Invoke(source, target);
            else if (tapped) MobileCollageFrameTapped?.Invoke(source);
            return true;
        }
        var blankTap = mobileBlank && !mobileMoved && ((Vector)(point - mobileStart)).Length < TapDistance;
        mobileBlank = false;
        if (!blankTap) return false;
        var now = Environment.TickCount64;
        if (lastMobileBlankTap is { } previous && now - previous.Time < 300
            && ((Vector)(point - previous.Position)).Length < 16)
        {
            lastMobileBlankTap = null;
            Fit();
            Snapped?.Invoke();
            InvalidateVisual();
            return true;
        }
        lastMobileBlankTap = (now, point);
        return false;
    }

    private void ResetMobilePress()
    {
        mobileHold?.Stop();
        mobileFrame = mobileTarget = null;
        mobileDragging = mobileMoved = mobileBlank = false;
        lastMobileBlankTap = null;
        InvalidateVisual();
    }

    private void DrawMobileSwapTarget(DrawingContext context)
    {
        if (mobileTarget is null || frame?.Layers.FirstOrDefault(l => l.NodeId == mobileTarget) is not { } target) return;
        var bounds = target.Bounds;
        using var transform = context.PushTransform(SelectionMatrix(bounds));
        var outline = new SolidColorBrush(StudioTheme.AccentColor, .26);
        context.DrawRectangle(outline, new Pen(selectionBrush, 3 / Zoom), new Rect(0, 0, bounds.Width, bounds.Height), 3, 3);
    }
}
