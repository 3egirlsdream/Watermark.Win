using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed class MobilePhotoViewerPage : UserControl, IMobileSafeAreaAware, IMobileAsyncPage, IMobileTransitionAware
{
    private readonly MobileGalleryShell shell;
    private readonly MobileThumbnailAndMetadataService imaging;
    private readonly MobileSystemAlbumPhotosPage? albumPage;
    private readonly IReadOnlyList<MobilePhotoEntry> entries;
    private readonly MobilePhotoGestureCanvas canvas = new();
    private readonly Image image = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private readonly TextBlock status = MutedText("", 13);
    private readonly TextBlock title = Text("", 16.5, true);
    private readonly TextBlock position = MutedText("", 12);
    private readonly Button select, favorite, rating;
    private readonly Border top, bottom;
    private readonly TranslateTransform topTranslate = new();
    private readonly TranslateTransform bottomTranslate = new();
    private readonly MobileTaskGroup work = new();
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? loading;
    private NativePreviewBitmapCache.Lease? pixels;
    private bool chromeVisible = true;
    private bool transitionSettled = !MobileMotion.ShouldAnimatePages;
    private bool disposed;
    public int CurrentIndex { get; private set; }
    public MobilePhotoEntry CurrentEntry => entries[CurrentIndex];
    public Task PendingImage { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;

    public MobilePhotoViewerPage(MobileGalleryShell shell, MobileThumbnailAndMetadataService imaging,
        IReadOnlyList<MobilePhotoEntry> entries, int index, MobileSystemAlbumPhotosPage? albumPage = null)
    {
        if (entries.Count == 0) throw new ArgumentException("看图器需要至少一张照片。", nameof(entries));
        this.shell = shell; this.imaging = imaging; this.albumPage = albumPage; this.entries = entries.ToArray();
        CurrentIndex = Math.Clamp(index, 0, entries.Count - 1);
        Token(this, BackgroundProperty, "ViewerCanvasBrush");
        TopLevel.SetAutoSafeAreaPadding(this, false);
        canvas.AddLayer(image);
        canvas.Swipe += offset => Move(offset);

        // Liquid Glass Top Bar (circular glass back & info buttons, translucent bar over photo)
        var back = ChromeCircleButton("返回图库", "caret-left", () => _ = shell.RunAsync(async () => await shell.PopPageAsync()), scrolled: false);

        title.MaxWidth = 220;
        var titleBlock = Column(1, title, position);
        titleBlock.VerticalAlignment = VerticalAlignment.Center;
        titleBlock.Margin = new Thickness(6, 0, 8, 0);

        select = MobileMotion.CapsuleButton(Button("勾选当前照片", () =>
        {
            if (albumPage is not null)
            {
                albumPage.ToggleSelection(CurrentEntry);
                RefreshNotes();
            }
            else
            {
                _ = shell.RunAsync(() => shell.ToggleSelectionAsync(CurrentEntry));
            }
        }));
        select.Padding = new(0);
        var info = ChromeCircleButton("信息", "info", () => _ = shell.RunAsync(OpenInfoAsync), scrolled: false);

        var topBar = Bar(back, titleBlock, Row(4, select, info), 54);
        topBar.Margin = new Thickness(8, 4, 10, 4);
        top = new Border { Child = topBar, VerticalAlignment = VerticalAlignment.Top };
        ApplyScrollGlassBar(top, scrolled: false, idleSurfaceKey: "ViewerCanvasBrush");

        // Floating Frosted-White Bottom Action Pill Dock (matching reference screenshot 8)
        favorite = MobileMotion.CapsuleButton(Button("收藏", () => _ = shell.RunAsync(() => shell.ToggleFavoriteAsync(CurrentEntry)), "heart"));
        favorite.Width = favorite.Height = double.NaN;
        rating = MobileMotion.CapsuleButton(Button("评分", ShowRatings, "star"));
        rating.Width = rating.Height = double.NaN;
        var exif = ViewerAction("EXIF 与直方图", "chart-bar", () => _ = shell.RunAsync(OpenInfoAsync), displayLabel: "信息");
        var function = ViewerAction("功能菜单", "sliders-horizontal", () =>
        {
            if (albumPage is not null) shell.OpenAlbumActionDrawer(albumPage, [CurrentEntry]);
            else shell.OpenViewerActionDrawer(CurrentEntry);
        }, displayLabel: "编辑");
        var actions = new Grid { ColumnDefinitions = new("*,*,*,*"), Height = 56, Margin = new(4, 0) };
        var buttons = new[] { function, favorite, rating, exif };
        for (var i = 0; i < buttons.Length; i++)
        {
            buttons[i].HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(buttons[i], i); actions.Children.Add(buttons[i]);
        }
        var floatingDock = FloatingDock(actions, radius: 28, margin: new Thickness(16, 0, 16, 6), maxWidth: 420);
        bottom = new Border { Child = floatingDock, Background = Brushes.Transparent, ClipToBounds = false, VerticalAlignment = VerticalAlignment.Bottom };
        top.RenderTransform = topTranslate;
        bottom.RenderTransform = bottomTranslate;
        canvas.TappedPhoto += ToggleChrome;
        status.HorizontalAlignment = HorizontalAlignment.Center;
        status.IsHitTestVisible = false;
        Content = new Grid { Children = { canvas, status, top, bottom } };
        KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right)) return;
            Move(e.Key == Key.Left ? -1 : 1);
            e.Handled = true;
        };
        RefreshPhoto();
    }

    private static Button ViewerAction(string label, string icon, Action action, string? displayLabel = null, IBrush? ink = null)
    {
        var button = MobileMotion.CapsuleButton(Button(label, action));
        button.Width = button.Height = double.NaN;
        button.Content = ActionLabel(icon, displayLabel ?? label, ink);
        button.Padding = new(2, 0);
        return button;
    }

    private static StackPanel ActionLabel(string icon, string label, IBrush? ink = null)
    {
        var caption = Text(label, 10.5, bold: ink is not null, ink: ink);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        return Column(3, Icon(icon, 21, ink), caption);
    }

    private void ToggleChrome()
    {
        chromeVisible = !chromeVisible;
        top.IsHitTestVisible = bottom.IsHitTestVisible = chromeVisible;
        top.Opacity = bottom.Opacity = chromeVisible ? 1 : 0;
        topTranslate.Y = chromeVisible ? 0 : -28;
        bottomTranslate.Y = chromeVisible ? 0 : 28;
    }

    public bool Move(int offset)
    {
        var index = Math.Clamp(CurrentIndex + offset, 0, entries.Count - 1);
        if (disposed || index == CurrentIndex) return false;
        CurrentIndex = index;
        RefreshPhoto(offset);
        return true;
    }

    private void RefreshPhoto(int direction = 0)
    {
        var entry = CurrentEntry;
        var unixMs = entry.CreatedUnixMs > 0 ? entry.CreatedUnixMs : entry.ModifiedUnixMs;
        DateTimeOffset? stamp = MobilePhotoExtensions.IsValidPhotoTimestamp(unixMs)
            ? DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime() : null;
        title.Text = stamp is { } dt ? dt.ToString("yyyy年M月d日") : entry.DisplayName;
        var badge = MobilePhotoExtensions.GetFormatBadge(entry.Extension);
        var timePart = stamp?.ToString("HH:mm");
        var parts = new[] { timePart, $"{CurrentIndex + 1} / {entries.Count}", string.IsNullOrEmpty(badge) ? null : badge }
            .Where(v => !string.IsNullOrWhiteSpace(v));
        position.Text = string.Join(" · ", parts);

        canvas.Reset();
        RefreshNotes();
        loading?.Cancel();
        var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = source.Token;
        loading = source;
        image.Transitions = null;
        image.Opacity = 1;
        var previous = pixels;
        pixels = imaging.TryAcquireAnyCachedThumbnail(entry);
        image.Source = pixels?.Bitmap;
        previous?.Dispose();
        status.Text = pixels is null ? "正在加载…" : null;
        if (!transitionSettled)
        {
            PendingImage = Task.CompletedTask;
            return;
        }
        StartHighResLoad(entry, source);
    }

    public void OnPageTransitionSettled()
    {
        if (disposed || transitionSettled) return;
        transitionSettled = true;
        loading?.Cancel();
        var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        loading = source;
        StartHighResLoad(CurrentEntry, source);
    }

    private void StartHighResLoad(MobilePhotoEntry entry, CancellationTokenSource source)
    {
        var token = source.Token;
        PendingImage = work.Run(async () =>
        {
            try
            {
                await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background, token);
                var result = await imaging.GetThumbnailAsync(entry, 1600, token);
                if (token.IsCancellationRequested) { result?.Dispose(); return; }
                var thumbnail = pixels;
                pixels = result;
                image.Transitions = null;
                image.Opacity = 1;
                image.Source = result?.Bitmap;
                thumbnail?.Dispose();
                status.Text = result is null ? string.IsNullOrEmpty(entry.SourceUriOrPath) ? "外置存储已离线" : "无法加载预览" : null;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally
            {
                if (loading == source) loading = null;
                source.Dispose();
            }
        });
    }

    internal void RefreshNotes()
    {
        var note = shell.GetNote(CurrentEntry);
        var checkedIndex = albumPage is not null ? albumPage.SelectionIndex(CurrentEntry) : shell.SelectionIndex(CurrentEntry);
        select.Content = CheckMark(checkedIndex, lightSurface: true);
        AutomationProperties.SetName(select, checkedIndex > 0 ? "取消勾选当前照片" : "勾选当前照片");
        favorite.Content = ActionLabel("heart", note.Favorite ? "已收藏" : "收藏", note.Favorite ? AppleRed : null);
        AutomationProperties.SetName(favorite, note.Favorite ? "取消收藏" : "收藏");
        rating.Content = ActionLabel("star", note.Rating > 0 ? $"{note.Rating} 星" : "评分", note.Rating > 0 ? AmberText : null);
    }

    private void ShowRatings()
    {
        var entry = CurrentEntry;
        var current = shell.GetNote(entry).Rating;
        var stars = new Grid { ColumnDefinitions = new("*,*,*,*,*"), ColumnSpacing = 8 };
        var titleText = Text("为照片评分", 16.5, true);
        titleText.HorizontalAlignment = HorizontalAlignment.Center;
        var sub = MutedText("轻点星级快速标记精选照片", 12);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        var body = Column(8, titleText, sub, stars);
        body.Margin = new Thickness(16, 0, 16, 16);
        var session = shell.ShowSheet<bool>(body);
        for (var i = 1; i <= 5; i++)
        {
            var value = i;
            var active = value <= current;
            var label = Text($"{i} 星", 11.5, active, active ? AmberText : null);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var card = FrostedSurface(
                Column(4, Icon("star", 21, active ? Amber : null), label),
                new CornerRadius(15),
                tone: active ? FrostedGlassTone.Selected : FrostedGlassTone.Button,
                shadow: active ? FrostedShadowLevel.Selected : FrostedShadowLevel.Button,
                liveBlur: false,
                padding: new Thickness(4, 8));
            card.MinHeight = 60;
            card.HorizontalAlignment = HorizontalAlignment.Stretch;
            var btn = MobileMotion.CapsuleButton(Button($"{i} 星", () => Change(value)));
            btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.MinHeight = 60;
            btn.Padding = new(0);
            btn.ClipToBounds = false;
            btn.Content = card;
            Grid.SetColumn(btn, i - 1);
            stars.Children.Add(btn);
        }
        var clear = MobileMotion.SurfaceButton(Button("清除评分", () => Change(0), text: "清除评分", ink: AppleRed));
        clear.HorizontalAlignment = HorizontalAlignment.Stretch;
        clear.MinHeight = 48;
        clear.CornerRadius = new(15);
        Token(clear, TemplatedControl.BackgroundProperty, "SurfaceBrush");
        body.Children.Add(clear);
        void Change(int value)
        {
            session.Close();
            _ = shell.RunAsync(() => shell.SetRatingAsync(entry, value));
        }
    }

    public Task OpenInfoAsync() => shell.OpenExifDetailsAsync(CurrentEntry, lifetime.Token);

    public void ApplySafeArea(Thickness padding)
    {
        top.Padding = new(padding.Left, padding.Top, padding.Right, 0);
        bottom.Padding = new(padding.Left, 0, padding.Right, padding.Bottom);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        canvas.Stop();
        lifetime.Cancel();
        image.Source = null; pixels?.Dispose(); pixels = null;
        PendingDisposal = DrainAsync();
    }

    private async Task DrainAsync()
    {
        try { await work.DrainAsync(); }
        finally { lifetime.Dispose(); }
    }
}
