using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Watermark.MobileUI;

/// <summary>Owned modal presentation for Android/iOS single-view lifetimes, without desktop Windows.</summary>
public sealed class MobileOverlayHost : Grid, IDisposable
{
    private readonly List<Entry> entries = [];
    private bool disposed;
    private double bottomSafeArea;
    public int Count => entries.Count;
    internal bool ContainsContent<T>() where T : Control => entries.Any(entry => entry.Frame.Child is T);
    public double BottomSafeArea
    {
        get => bottomSafeArea;
        set { var next=MobileSafeArea.NormalizeInset(value);if(bottomSafeArea==next)return;bottomSafeArea=next;ResizeFrames();SafeAreaChanged?.Invoke(); }
    }
    public event Action? Changed;
    public event Action? SafeAreaChanged;
    public MobileOverlayHost() { IsVisible = false; }

    public MobileDialog<T> Show<T>(Control content, bool bottomSheet = true, Func<bool>? canDismiss = null, MobileOverlayAppearance? appearance = null,Func<bool>? handleBack=null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        var frame = new Border { Child = content, ClipToBounds = true };
        StyleFrame(frame, bottomSheet, appearance);
        var layer = new Grid { Background = MobileVisuals.Brush("#66000000"), Focusable = true };
        layer.Children.Add(frame);
        Entry? entry = null;
        MobileDialog<T> session = null!;
        session = new MobileDialog<T>(value => Close(entry!, value), canDismiss ?? (() => true), (bottom, style) =>
        {
            if (disposed || entry is null || !entries.Contains(entry)) return false;
            entry.BottomSheet = bottom; entry.Fullscreen=style?.Fullscreen==true;entry.MaximumHeightFraction=style?.MaximumHeightFraction??1;StyleFrame(frame, bottom, style); ResizeFrames(); return true;
        });
        entry = new(layer, frame, bottomSheet, session.Dismiss, () => session.Finish(default), focused){Fullscreen=appearance?.Fullscreen==true,MaximumHeightFraction=appearance?.MaximumHeightFraction??1,HandleBack=handleBack};
        foreach (var item in entries) item.Layer.IsEnabled = false;
        entries.Add(entry); Children.Add(layer); ResizeFrames(); IsVisible = true; Changed?.Invoke();
        Dispatcher.UIThread.Post(() =>
        {
            if (!disposed && entries.LastOrDefault() == entry)
                FocusContent(content, layer);
        }, DispatcherPriority.Loaded);
        return session;

        bool Close(Entry target, T? value)
        {
            if (disposed || entries.LastOrDefault() != target || !session.CanDismiss()) return false;
            entries.RemoveAt(entries.Count - 1); Children.Remove(target.Layer);
            target.Frame.Child = null;
            if (entries.LastOrDefault() is { } previous) previous.Layer.IsEnabled = true;
            IsVisible = entries.Count > 0; Changed?.Invoke();
            session.Finish(value);
            if (target.PreviousFocus?.IsEffectivelyEnabled == true) target.PreviousFocus.Focus();
            else if (entries.LastOrDefault() is { } active) FocusContent((Control)active.Frame.Child!, active.Layer);
            return true;
        }
    }

    private static void StyleFrame(Border frame, bool bottomSheet, MobileOverlayAppearance? appearance)
    {
        frame.Background = appearance?.Background ?? Brushes.White;
        if(appearance?.Fullscreen==true){frame.CornerRadius=new(0);frame.HorizontalAlignment=HorizontalAlignment.Stretch;frame.VerticalAlignment=VerticalAlignment.Stretch;frame.MaxWidth=double.PositiveInfinity;frame.Margin=new(0);return;}
        frame.CornerRadius = appearance?.Corners ?? (bottomSheet ? new CornerRadius(18, 18, 0, 0) : new CornerRadius(14));
        frame.HorizontalAlignment = bottomSheet ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        frame.VerticalAlignment = bottomSheet ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        frame.MaxWidth = bottomSheet ? double.PositiveInfinity : appearance?.MaximumWidth ?? 560;
        frame.Margin = new Thickness(bottomSheet ? 0 : 16);
    }

    private static void FocusContent(Control content, Control fallback) =>
        (content.Focusable && content.IsEffectivelyEnabled ? content
            : content.GetVisualDescendants().OfType<Control>().FirstOrDefault(control => control.Focusable && control.IsEffectivelyEnabled) ?? fallback).Focus();

    public bool TryHandleBack()
    {
        if (entries.LastOrDefault() is not { } top) return false;
        if(top.HandleBack?.Invoke()==true)return true;
        top.Dismiss(); return true; // A busy dialog consumes back while it protects its operation.
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText = "确定", CancellationToken cancellationToken = default,
        string cancelText = "取消", bool preferConfirm = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var panel = new StackPanel { Margin = new Thickness(22), Spacing = 18 };
        panel.Children.Add(MobileVisuals.Text(title, 18, weight: FontWeight.SemiBold));
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = MobileVisuals.Muted });
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 10 };
        var no = MobileVisuals.Button(cancelText, MobileVisuals.Text(cancelText, 14));
        var yes = MobileVisuals.Button(confirmText, MobileVisuals.Text(confirmText, 14, Brushes.White));
        no.HorizontalContentAlignment = yes.HorizontalContentAlignment = HorizontalAlignment.Center;
        no.Background = MobileVisuals.Brush("#EEF1F5"); yes.Background = MobileVisuals.Primary;
        no.CornerRadius = yes.CornerRadius = new CornerRadius(10);
        actions.Children.Add(no); Grid.SetColumn(yes, 1); actions.Children.Add(yes); panel.Children.Add(actions);
        var session = Show<bool>(panel);
        if (preferConfirm) Dispatcher.UIThread.Post(() => yes.Focus(), DispatcherPriority.Loaded);
        using var cancellation = cancellationToken.Register(() => global::Avalonia.Threading.Dispatcher.UIThread.Post(() => session.Close(false)));
        no.Click += (_, _) => session.Close(false); yes.Click += (_, _) => session.Close(true);
        var result = await session.Result; cancellationToken.ThrowIfCancellationRequested(); return result;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e) { base.OnSizeChanged(e); ResizeFrames(); }
    private void ResizeFrames()
    {
        foreach (var entry in entries)
        {
            var available = entry.Fullscreen ? Bounds.Height : Bounds.Height - 24 - (entry.BottomSheet ? 0 : bottomSafeArea);
            entry.Frame.MaxHeight = Math.Max(0, Math.Min(available, Bounds.Height * entry.MaximumHeightFraction));
            entry.Frame.Padding = new Thickness(0, 0, 0, !entry.Fullscreen&&entry.BottomSheet ? bottomSafeArea : 0);
        }
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        foreach (var entry in entries) { entry.Frame.Child = null; entry.Abort(); } entries.Clear(); Children.Clear(); IsVisible = false; Changed?.Invoke();
    }
    private sealed class Entry(Grid layer, Border frame, bool bottomSheet, Func<bool> dismiss, Action abort, Control? previousFocus)
    {
        public Grid Layer { get; } = layer;
        public Border Frame { get; } = frame;
        public bool BottomSheet { get; set; } = bottomSheet;
        public bool Fullscreen {get;set;}
        public double MaximumHeightFraction { get; set; } = 1;
        public Func<bool>? HandleBack{get;init;}
        public Func<bool> Dismiss { get; } = dismiss;
        public Action Abort { get; } = abort;
        public Control? PreviousFocus { get; } = previousFocus;
    }
}

public sealed record MobileOverlayAppearance(CornerRadius Corners, IBrush Background, double MaximumWidth = 560,bool Fullscreen=false)
{
    public double MaximumHeightFraction { get; init; } = 1;
}

public sealed class MobileDialog<T>
{
    private readonly TaskCompletionSource<T?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Func<T?, bool> close;
    private readonly Func<bool, MobileOverlayAppearance?, bool> update;
    internal Func<bool> CanDismiss { get; }
    internal MobileDialog(Func<T?, bool> close, Func<bool> canDismiss, Func<bool, MobileOverlayAppearance?, bool> update)
    { this.close = close; CanDismiss = canDismiss; this.update = update; }
    public Task<T?> Result => completion.Task;
    public bool Close(T? result = default) => !completion.Task.IsCompleted && close(result);
    public bool UpdatePresentation(bool bottomSheet, MobileOverlayAppearance? appearance = null) => !completion.Task.IsCompleted && update(bottomSheet, appearance);
    internal bool Dismiss() => Close();
    internal void Finish(T? result) => completion.TrySetResult(result);
}
