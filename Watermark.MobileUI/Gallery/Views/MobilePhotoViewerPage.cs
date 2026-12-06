using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed class MobilePhotoViewerPage : UserControl, IMobileSafeAreaAware, IMobileAsyncPage
{
    private readonly MobileGalleryShell shell;
    private readonly MobileThumbnailAndMetadataService imaging;
    private readonly IReadOnlyList<MobilePhotoEntry> entries;
    private readonly MobilePhotoGestureCanvas canvas = new();
    private readonly Image image = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private readonly TextBlock status = Text("", 13, ink: Brushes.White);
    private readonly TextBlock position = Text("", 14, true, Brushes.White);
    private readonly Button select, favorite, rating;
    private readonly Border top, bottom;
    private readonly TranslateTransform topTranslate = new();
    private readonly TranslateTransform bottomTranslate = new();
    private readonly MobileTaskGroup work = new();
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? loading;
    private NativePreviewBitmapCache.Lease? pixels;
    private bool chromeVisible = true;
    private bool disposed;
    public int CurrentIndex { get; private set; }
    public MobilePhotoEntry CurrentEntry => entries[CurrentIndex];
    public Task PendingImage { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;

    public MobilePhotoViewerPage(MobileGalleryShell shell, MobileThumbnailAndMetadataService imaging,
        IReadOnlyList<MobilePhotoEntry> entries, int index)
    {
        if (entries.Count == 0) throw new ArgumentException("看图器需要至少一张照片。", nameof(entries));
        this.shell = shell; this.imaging = imaging; this.entries = entries.ToArray();
        CurrentIndex = Math.Clamp(index, 0, entries.Count - 1);
        Background = Immersive;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        canvas.AddLayer(image);
        canvas.Swipe += offset => Move(offset);
        position.HorizontalAlignment = HorizontalAlignment.Center;
        select = MobileMotion.CapsuleButton(Button("勾选当前照片", () => _ = shell.RunAsync(() => shell.ToggleSelectionAsync(CurrentEntry)), ink: Brushes.White));
        select.Padding = new(0);
        var info = ViewerTopCircle("信息", "info", () => _ = shell.RunAsync(OpenInfoAsync));
        var back = ViewerTopCircle("返回图库", "caret-left", () => _ = shell.RunAsync(async () => await shell.PopPageAsync()));
        var leading = new Grid { Width = 88, Children = { back } };
        back.HorizontalAlignment = HorizontalAlignment.Left;
        var posPill = new Border
        {
            Background = PhotoGlass, BorderBrush = PhotoGlassRim, BorderThickness = new(0.6),
            CornerRadius = new(999), Padding = new(14, 6),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = position
        };
        var topBar = Bar(leading, posPill, Row(4, select, info), 54);
        topBar.Margin = new Thickness(12, 4, 12, 6);
        top = new Border { Child = topBar, Background = Gradient(top: true), VerticalAlignment = VerticalAlignment.Top };

        favorite = MobileMotion.CapsuleButton(Button("收藏", () => _ = shell.RunAsync(() => shell.ToggleFavoriteAsync(CurrentEntry)), "heart", ink: Brushes.White));
        favorite.Width = favorite.Height = double.NaN;
        rating = MobileMotion.CapsuleButton(Button("评分", ShowRatings, "star", ink: Brushes.White));
        rating.Width = rating.Height = double.NaN;
        var exif = ViewerAction("EXIF 与直方图", "chart-bar", () => _ = shell.RunAsync(OpenInfoAsync), displayLabel: "信息");
        var function = PillButton("功能菜单", () => shell.OpenViewerActionDrawer(CurrentEntry), icon: "magic-wand", text: "创作", primary: true, capsuleHeight: 38);
        function.Margin = new Thickness(4, 0, 2, 0);
        var actions = new Grid { ColumnDefinitions = new("*,*,*,Auto"), Height = 54, Margin = new(8, 2) };
        var buttons = new[] { favorite, rating, exif, function };
        for (var i = 0; i < buttons.Length; i++)
        {
            buttons[i].HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(buttons[i], i); actions.Children.Add(buttons[i]);
        }
        var floatingDock = new Border
        {
            Child = actions, Background = PhotoGlass, BorderBrush = PhotoGlassRim, BorderThickness = new(0.75),
            CornerRadius = new(29), Margin = new(16, 6, 16, 10), MaxWidth = 420,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            BoxShadow = BoxShadows.Parse("0 10 30 -4 #66000000")
        };
        bottom = new Border { Child = floatingDock, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Bottom };
        top.RenderTransform = topTranslate;
        bottom.RenderTransform = bottomTranslate;
        topTranslate.Transitions = MobileMotion.TranslateTransitions(MobileMotion.Fast);
        bottomTranslate.Transitions = MobileMotion.TranslateTransitions(MobileMotion.Fast);
        top.Transitions = MobileMotion.OpacityTransitions(MobileMotion.Fast);
        bottom.Transitions = MobileMotion.OpacityTransitions(MobileMotion.Fast);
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

    private static LinearGradientBrush Gradient(bool top) => new()
    {
        StartPoint = new(0, top ? 0 : 1, RelativeUnit.Relative), EndPoint = new(0, top ? 1 : 0, RelativeUnit.Relative),
        GradientStops = new() { new GradientStop(Color.Parse("#D9101216"), 0), new GradientStop(Colors.Transparent, 1) }
    };

    private static Button ViewerTopCircle(string name, string icon, Action action)
    {
        var pill = new Border
        {
            Width = 36, Height = 36, CornerRadius = new(18), Background = PhotoGlass,
            BorderBrush = PhotoGlassRim, BorderThickness = new(0.6),
            Child = Icon(icon, 18, Brushes.White)
        };
        var button = MobileMotion.CapsuleButton(Button(name, action, ink: Brushes.White));
        button.Padding = new(0);
        button.Content = pill;
        return button;
    }

    private static Button ViewerAction(string label, string icon, Action action, string? displayLabel = null)
    {
        var button = MobileMotion.CapsuleButton(Button(label, action, ink: Brushes.White));
        button.Content = ActionLabel(icon, displayLabel ?? label, Brushes.White);
        button.Padding = new(2, 0);
        return button;
    }

    private static StackPanel ActionLabel(string icon, string label, IBrush ink)
    {
        var caption = Text(label, 11, ink: Brushes.White);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        return Column(4, Icon(icon, 20, ink), caption);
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
        position.Text = $"{CurrentIndex + 1} / {entries.Count}";
        canvas.Reset();
        if (direction != 0) canvas.AnimateSwipeIn(direction);
        RefreshNotes();
        loading?.Cancel();
        var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = source.Token;
        loading = source;
        var entry = CurrentEntry;
        image.Transitions = null;
        image.Opacity = 1;
        image.Source = null;
        pixels?.Dispose(); pixels = null;
        status.Text = "正在加载…";
        PendingImage = work.Run(async () =>
        {
            try
            {
                var task = imaging.GetThumbnailAsync(entry, 1600, token);
                var instant = task.IsCompletedSuccessfully;
                var result = await task;
                if (token.IsCancellationRequested) { result?.Dispose(); return; }
                pixels = result;
                if (result is not null && !instant && !MobileMotion.ReducedMotion)
                {
                    image.Transitions = null;
                    image.Opacity = 0;
                    image.Source = result.Bitmap;
                    MobileMotion.FadeTo(image, 1, MobileMotion.Fast);
                }
                else
                {
                    image.Transitions = null;
                    image.Opacity = 1;
                    image.Source = result?.Bitmap;
                }
                status.Text = result is null ? string.IsNullOrEmpty(entry.SourceUriOrPath) ? "外置存储已离线" : "无法加载预览" : null;
            }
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
        var checkedIndex = shell.SelectionIndex(CurrentEntry);
        select.Content = CheckMark(checkedIndex);
        AutomationProperties.SetName(select, checkedIndex > 0 ? "取消勾选当前照片" : "勾选当前照片");
        favorite.Content = ActionLabel("heart", note.Favorite ? "已收藏" : "收藏", note.Favorite ? AppleRed : Brushes.White);
        AutomationProperties.SetName(favorite, note.Favorite ? "取消收藏" : "收藏");
        rating.Content = ActionLabel("star", note.Rating > 0 ? $"{note.Rating} 星" : "评分", note.Rating > 0 ? AppleOrange : Brushes.White);
    }

    private void ShowRatings()
    {
        var entry = CurrentEntry;
        var current = shell.GetNote(entry).Rating;
        var stars = new Grid { ColumnDefinitions = new("*,*,*,*,*"), ColumnSpacing = 8 };
        var closeBtn = CloseCircleButton("关闭评分", () => { });
        var titleText = Text("为照片评分", 17, true);
        titleText.HorizontalAlignment = HorizontalAlignment.Center;
        var header = Bar(new Border { Width = 44 }, titleText, closeBtn, 44);
        var sub = MutedText("轻点星级快速标记精选照片", 12.5);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        var body = Column(12, header, sub, stars);
        body.Margin = new Thickness(16, 2, 16, 18);
        var session = shell.ShowSheet<bool>(body);
        closeBtn.Click += (_, _) => session.Close();
        for (var i = 1; i <= 5; i++)
        {
            var value = i;
            var active = value <= current;
            var btn = MobileMotion.SurfaceButton(Button($"{i} 星", () => Change(value)));
            btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            btn.MinHeight = 58;
            btn.Padding = new(4, 8);
            btn.CornerRadius = new(14);
            btn.Background = active ? AppleOrangeSoft : Brushes.Transparent;
            if (!active) Token(btn, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "SurfaceBrush");
            var label = Text($"{i} 星", 11.5, active, active ? AppleOrange : null);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            btn.Content = Column(4, Icon("star", 21, active ? AppleOrange : null), label);
            Grid.SetColumn(btn, i - 1);
            stars.Children.Add(btn);
        }
        var clear = MobileMotion.SurfaceButton(Button("清除评分", () => Change(0), text: "清除评分", ink: AppleRed));
        clear.HorizontalAlignment = HorizontalAlignment.Stretch;
        clear.MinHeight = 48;
        clear.CornerRadius = new(14);
        Token(clear, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "SurfaceBrush");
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
