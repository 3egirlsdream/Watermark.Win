using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

internal sealed class PhotoComparisonWindow : DesktopChromeWindow
{
    private readonly Grid stage = new() { ColumnDefinitions = new("*,*"), Background = StudioTheme.WorkspaceStage, ClipToBounds = true };
    private readonly Image[] photos = [new() { Stretch = Stretch.Uniform }, new() { Stretch = Stretch.Uniform }];
    private readonly Border[] panes = [new(), new()];
    private readonly TextBlock[] names = new TextBlock[2];
    private readonly Border divider = new() { Width = 1, Background = StudioTheme.BorderStrong, IsHitTestVisible = false };
    private readonly Grid handle = new() { Width = 32, Background = Brushes.Transparent, Focusable = true, Cursor = new Cursor(StandardCursorType.SizeWestEast) };
    private readonly Button split = new() { Content = "左右分屏", Classes = { "segment-btn" } };
    private readonly Button wipe = new() { Content = "重叠对比", Classes = { "segment-btn" } };
    private bool overlapping;
    private double fraction = .5;
    private double grabOffset;

    public PhotoComparisonWindow(string first, string second)
    {
        Title = "照片对比";
        Width = 1280;
        Height = 820;
        MinWidth = 520;
        MinHeight = 320;
        CanResize = CanMaximize = true;
        CanMinimize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.Handled) return;
            e.Handled = true;
            Close();
        };

        var toolbar = new Grid { ColumnDefinitions = new("*,Auto,*"), ColumnSpacing = 12, Margin = new Thickness(14, 8) };
        var modes = new Border
        {
            Classes = { "fk-segmented-track" },
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { split, wipe } }
        };
        Grid.SetColumn(modes, 1);
        toolbar.Children.Add(modes);
        for (var i = 0; i < photos.Length; i++)
        {
            var label = $"图 {i + 1} · {(i == 0 ? first : second)}";
            var caption = names[i] = new TextBlock
            {
                Text = label, FontSize = 13, Foreground = StudioTheme.InkPrimary,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = i == 0 ? TextAlignment.Left : TextAlignment.Right
            };
            ToolTip.SetTip(caption, label);
            Grid.SetColumn(caption, 2 * i);
            toolbar.Children.Add(caption);
            AutomationProperties.SetName(photos[i], label);
            panes[i].Child = photos[i];
            stage.Children.Add(panes[i]);
        }
        Grid.SetColumnSpan(divider, 2);
        stage.Children.Add(divider);

        var line = new Border { Width = 3, Background = Brushes.White, BorderBrush = Brushes.Black, BorderThickness = new Thickness(.5, 0) };
        var grip = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = StudioTheme.PanelSurface,
            BorderBrush = StudioTheme.BorderStrong, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center,
            Child = new PhosphorIcon("arrows-out-line-horizontal") { Width = 18, Height = 18 }
        };
        handle.Children.Add(line);
        handle.Children.Add(grip);
        AutomationProperties.SetName(handle, "调整照片对比分界线");
        ToolTip.SetTip(handle, "拖动分界线，或用左右方向键微调");
        var overlay = new Canvas { Children = { handle } };
        Grid.SetColumnSpan(overlay, 2);
        stage.Children.Add(overlay);
        stage.SizeChanged += (_, _) => UpdateBoundary();
        handle.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed) return;
            grabOffset = e.GetPosition(stage).X - stage.Bounds.Width * fraction;
            handle.Focus();
            e.Pointer.Capture(handle);
            e.Handled = true;
        };
        handle.PointerMoved += (_, e) =>
        {
            if (e.Pointer.Captured != handle || stage.Bounds.Width <= 0) return;
            SetFraction((e.GetPosition(stage).X - grabOffset) / stage.Bounds.Width);
            e.Handled = true;
        };
        handle.PointerReleased += (_, e) =>
        {
            if (e.Pointer.Captured != handle) return;
            if (stage.Bounds.Width > 0) SetFraction((e.GetPosition(stage).X - grabOffset) / stage.Bounds.Width);
            e.Pointer.Capture(null);
            e.Handled = true;
        };
        handle.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right)) return;
            SetFraction(fraction + (e.Key == Key.Left ? -.01 : .01));
            e.Handled = true;
        };
        split.Click += (_, _) => SetMode(false);
        wipe.Click += (_, _) => SetMode(true);
        SetMode(false);
        Grid.SetRow(stage, 1);
        Content = new Grid { RowDefinitions = new("Auto,*"), Children = { toolbar, stage } };
    }

    private void SetMode(bool overlap)
    {
        overlapping = overlap;
        split.Classes.Set("active", !overlap);
        wipe.Classes.Set("active", overlap);
        handle.IsVisible = overlap;
        divider.IsVisible = !overlap;
        Grid.SetColumn(panes[1], overlap ? 0 : 1);
        foreach (var pane in panes)
        {
            Grid.SetColumnSpan(pane, overlap ? 2 : 1);
            if (!overlap) pane.Clip = null;
        }
        if (overlap) UpdateBoundary();
    }

    private void SetFraction(double value)
    {
        var next = Math.Clamp(value, 0, 1);
        if (next == fraction) return;
        fraction = next;
        UpdateBoundary();
    }

    private void UpdateBoundary()
    {
        if (!overlapping) return;
        var size = stage.Bounds.Size;
        var x = size.Width * fraction;
        // Assign fresh clips so the compositor receives the new boundary for both retained images.
        panes[0].Clip = new RectangleGeometry(new Rect(0, 0, x, size.Height));
        panes[1].Clip = new RectangleGeometry(new Rect(x, 0, size.Width - x, size.Height));
        handle.Height = size.Height;
        Canvas.SetLeft(handle, x - handle.Width / 2);
    }

    internal async Task ShowForAsync(Window owner, Func<int, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load)
    {
        if ((owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary) is { } screen)
        {
            Width = Math.Min(Width, screen.WorkingArea.Width / screen.Scaling * .94);
            Height = Math.Min(Height, screen.WorkingArea.Height / screen.Scaling * .92);
        }
        using var lifetime = new CancellationTokenSource();
        var leases = new NativePreviewBitmapCache.Lease?[2];
        var presentation = ShowDialog(owner);
        var loading = Task.WhenAll(LoadAsync(0), LoadAsync(1));
        try { await presentation; }
        finally
        {
            lifetime.Cancel();
            try { await loading; }
            finally
            {
                for (var i = 0; i < photos.Length; i++)
                {
                    photos[i].Source = null;
                    leases[i]?.Dispose();
                }
            }
        }

        async Task LoadAsync(int index)
        {
            var caption = names[index];
            var label = caption.Text;
            caption.Text = $"{label} · 正在读取…";
            try
            {
                leases[index] = await load(index, lifetime.Token);
                if (lifetime.IsCancellationRequested) return;
                photos[index].Source = leases[index]?.Bitmap;
                caption.Text = leases[index] is null ? $"{label} · 无法读取" : label;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception error)
            {
                caption.Text = $"{label} · 无法读取";
                ToolTip.SetTip(caption, $"{label}\n{error.Message}");
            }
        }
    }
}
