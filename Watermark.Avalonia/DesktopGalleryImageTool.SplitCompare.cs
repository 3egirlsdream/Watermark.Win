using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia;

internal sealed partial class DesktopGalleryImageTool
{
    private readonly Image splitOriginalImage = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private Border? splitOriginalPane, splitBeforeBadge, splitAfterBadge;
    private Grid? splitHandle, splitLayer;
    private NativePreviewBitmapCache.Lease? splitOriginalLease;
    private string? splitOriginalUrl;
    private bool splitComparing;
    private double splitFraction = 0.5;
    private double splitGrabOffset;

    public bool IsSplitComparing => splitComparing;
    public double SplitFraction => splitFraction;

    public void SetSplitComparison(bool active)
    {
        var next = IsColor && active;
        if (splitComparing == next) return;
        splitComparing = next;
        if (!disposed) Present();
    }

    public void SetSplitFraction(double value)
    {
        var next = Math.Clamp(value, 0, 1);
        if (Math.Abs(next - splitFraction) < 0.0001) return;
        splitFraction = next;
        UpdateSplitBoundary();
    }

    private void InitializeSplitCompare()
    {
        splitOriginalPane = new Border
        {
            Child = splitOriginalImage,
            IsHitTestVisible = false,
            ClipToBounds = true
        };

        splitBeforeBadge = SplitBadge("原图");
        splitAfterBadge = SplitBadge("调色后");

        var line = new Border
        {
            Width = 2,
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.Parse("#55000000")),
            BorderThickness = new Thickness(0.5, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            IsHitTestVisible = false,
            BoxShadow = BoxShadows.Parse("0 0 6 0 #55000000")
        };
        var gripIcon = new PhosphorIcon("arrows-out-line-horizontal")
        {
            Width = 16,
            Height = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        TextElement.SetForeground(gripIcon, StudioTheme.InkPrimary);
        var grip = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            Background = new SolidColorBrush(Color.Parse("#F2FFFFFF")),
            BorderBrush = new SolidColorBrush(Color.Parse("#380F172A")),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            BoxShadow = BoxShadows.Parse("0 2 8 0 #38000000"),
            Child = gripIcon
        };
        splitHandle = new Grid
        {
            Width = 32,
            Background = Brushes.Transparent,
            Focusable = true,
            Cursor = new Cursor(StandardCursorType.SizeWestEast),
            Classes = { "split-compare-handle" },
            Children = { line, grip }
        };
        AutomationProperties.SetName(splitHandle, "调整调色分屏对比分界线");
        AutomationProperties.SetAutomationId(splitHandle, "color-split-handle");
        ToolTip.SetTip(splitHandle, "拖动对比原图与调色效果，双击居中，或用左右方向键微调");

        splitHandle.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(splitHandle).Properties.IsLeftButtonPressed) return;
            var rect = FittedPhotoRect();
            splitGrabOffset = e.GetPosition(PreviewSurface).X - (rect.X + rect.Width * splitFraction);
            splitHandle.Focus();
            e.Pointer.Capture(splitHandle);
            e.Handled = true;
        };
        splitHandle.PointerMoved += (_, e) =>
        {
            if (e.Pointer.Captured != splitHandle) return;
            var rect = FittedPhotoRect();
            if (rect.Width > 0) SetSplitFraction((e.GetPosition(PreviewSurface).X - splitGrabOffset - rect.X) / rect.Width);
            e.Handled = true;
        };
        splitHandle.PointerReleased += (_, e) =>
        {
            if (e.Pointer.Captured != splitHandle) return;
            var rect = FittedPhotoRect();
            if (rect.Width > 0) SetSplitFraction((e.GetPosition(PreviewSurface).X - splitGrabOffset - rect.X) / rect.Width);
            e.Pointer.Capture(null);
            e.Handled = true;
        };
        splitHandle.DoubleTapped += (_, e) =>
        {
            SetSplitFraction(0.5);
            e.Handled = true;
        };
        splitHandle.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right)) return;
            var delta = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0.05 : 0.01;
            SetSplitFraction(splitFraction + (e.Key == Key.Left ? -delta : delta));
            e.Handled = true;
        };

        var overlayCanvas = new Canvas { Children = { splitBeforeBadge, splitAfterBadge, splitHandle } };
        splitLayer = new Grid
        {
            IsVisible = false,
            ClipToBounds = true,
            Children = { splitOriginalPane, overlayCanvas }
        };
        AutomationProperties.SetAutomationId(splitLayer, "color-split-layer");
        PreviewSurface.Children.Add(splitLayer);
        PreviewSurface.SizeChanged += (_, _) => UpdateSplitBoundary();
    }

    private void PresentSplitComparison(WMWorkspaceState state)
    {
        if (splitLayer is null) return;
        if (!splitComparing || state.IsComparingOriginal)
        {
            splitLayer.IsVisible = false;
            return;
        }

        var baseUrl = state.PreviewPresentation.BaseUrl
            ?? (state.CurrentMediaId is { } mediaId ? controller.GetMediaPreviewUrl(mediaId) : null);

        if (baseUrl is not null)
        {
            if (baseUrl == displayedUrl && displayed is not null)
            {
                if (splitOriginalLease is not null)
                {
                    splitOriginalLease.Dispose();
                    splitOriginalLease = null;
                    splitOriginalUrl = null;
                }
                splitOriginalImage.Source = displayed.Bitmap;
            }
            else if (baseUrl != splitOriginalUrl)
            {
                var previous = splitOriginalLease;
                splitOriginalLease = pixels.Acquire(baseUrl, () => host.Surfaces.OpenRead(baseUrl));
                splitOriginalUrl = baseUrl;
                splitOriginalImage.Source = splitOriginalLease?.Bitmap ?? displayed?.Bitmap;
                previous?.Dispose();
            }
        }
        else
        {
            splitOriginalImage.Source = displayed?.Bitmap;
        }

        splitLayer.IsVisible = splitOriginalImage.Source is not null;
        UpdateSplitBoundary();
    }

    private Rect FittedPhotoRect()
    {
        var stage = PreviewSurface.Bounds.Size;
        if (stage.Width <= 0 || stage.Height <= 0) return default;
        var sourceSize = splitOriginalImage.Source?.Size ?? image.Source?.Size ?? stage;
        if (sourceSize.Width <= 0 || sourceSize.Height <= 0) return new Rect(stage);
        var scale = Math.Min(stage.Width / sourceSize.Width, stage.Height / sourceSize.Height);
        var w = sourceSize.Width * scale;
        var h = sourceSize.Height * scale;
        return new Rect((stage.Width - w) / 2, (stage.Height - h) / 2, w, h);
    }

    private void UpdateSplitBoundary()
    {
        if (splitLayer is not { IsVisible: true } || splitOriginalPane is null || splitHandle is null) return;
        var stage = PreviewSurface.Bounds.Size;
        if (stage.Width <= 0 || stage.Height <= 0) return;

        var rect = FittedPhotoRect();
        var splitX = rect.X + rect.Width * splitFraction;
        splitOriginalPane.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(0, splitX), stage.Height));
        splitHandle.Height = Math.Max(32, rect.Height);
        Canvas.SetLeft(splitHandle, splitX - splitHandle.Width / 2);
        Canvas.SetTop(splitHandle, rect.Y);

        if (splitBeforeBadge is not null)
        {
            splitBeforeBadge.IsVisible = splitX - rect.X >= 68;
            Canvas.SetLeft(splitBeforeBadge, rect.X + 12);
            Canvas.SetTop(splitBeforeBadge, rect.Y + 12);
        }
        if (splitAfterBadge is not null)
        {
            splitAfterBadge.Measure(Size.Infinity);
            var badgeW = Math.Max(48, splitAfterBadge.DesiredSize.Width);
            splitAfterBadge.IsVisible = rect.Right - splitX >= badgeW + 24;
            Canvas.SetLeft(splitAfterBadge, rect.Right - badgeW - 12);
            Canvas.SetTop(splitAfterBadge, rect.Y + 12);
        }
    }

    private void DisposeSplitCompare()
    {
        splitComparing = false;
        splitOriginalImage.Source = null;
        splitOriginalLease?.Dispose();
        splitOriginalLease = null;
        splitOriginalUrl = null;
    }

    private static Border SplitBadge(string label) => new()
    {
        Child = new TextBlock
        {
            Text = label,
            FontSize = 11,
            FontWeight = FontWeight.Medium,
            Foreground = Brushes.White
        },
        Background = new SolidColorBrush(Color.Parse("#B8181D25")),
        CornerRadius = new CornerRadius(999),
        Padding = new Thickness(9, 3.5),
        IsHitTestVisible = false
    };
}
