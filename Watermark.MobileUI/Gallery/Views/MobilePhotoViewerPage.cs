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
    private readonly MobileTaskGroup work = new();
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? loading;
    private NativePreviewBitmapCache.Lease? pixels;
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
        select = Button("勾选当前照片", () => _ = shell.RunAsync(() => shell.ToggleSelectionAsync(CurrentEntry)), ink: Brushes.White);
        select.Padding = new(0);
        var info = Button("信息", () => _ = shell.RunAsync(OpenInfoAsync), "info", ink: Brushes.White);
        var back = Button("返回图库", () => _ = shell.RunAsync(async () => await shell.PopPageAsync()), "arrow-left", ink: Brushes.White);
        var leading = new Grid { Width = 88, Children = { back } };
        back.HorizontalAlignment = HorizontalAlignment.Left;
        top = new Border { Child = Bar(leading, position, Row(0, select, info), 52), Background = Gradient(top: true),
            VerticalAlignment = VerticalAlignment.Top };
        favorite = Button("收藏", () => _ = shell.RunAsync(() => shell.ToggleFavoriteAsync(CurrentEntry)), "heart", ink: Brushes.White);
        rating = Button("评分", ShowRatings, "star", ink: Brushes.White);
        var exif = ViewerAction("EXIF 与直方图", "chart-bar", () => _ = shell.RunAsync(OpenInfoAsync));
        var function = Button("功能菜单", () => shell.OpenViewerActionDrawer(CurrentEntry), primary: true);
        var actions = new Grid { ColumnDefinitions = new("*,*,*,Auto"), Margin = new(6, 0), Height = 60 };
        var buttons = new[] { favorite, rating, exif, function };
        for (var i = 0; i < buttons.Length; i++)
        {
            buttons[i].HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(buttons[i], i); actions.Children.Add(buttons[i]);
        }
        bottom = new Border { Child = actions, Background = Gradient(top: false), VerticalAlignment = VerticalAlignment.Bottom };
        canvas.TappedPhoto += () => top.IsVisible = bottom.IsVisible = !top.IsVisible;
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

    private static Button ViewerAction(string label, string icon, Action action)
    {
        var button = Button(label, action, ink: Brushes.White);
        button.Content = ActionLabel(icon, label, Brushes.White);
        button.Padding = new(1, 0);
        return button;
    }

    private static StackPanel ActionLabel(string icon, string label, IBrush ink)
    {
        var caption = Text(label, 11, ink: Brushes.White);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        return Column(3, Icon(icon, 18, ink), caption);
    }

    public bool Move(int offset)
    {
        var index = Math.Clamp(CurrentIndex + offset, 0, entries.Count - 1);
        if (disposed || index == CurrentIndex) return false;
        CurrentIndex = index;
        RefreshPhoto();
        return true;
    }

    private void RefreshPhoto()
    {
        position.Text = $"{CurrentIndex + 1} / {entries.Count}";
        canvas.Reset();
        RefreshNotes();
        loading?.Cancel();
        var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = source.Token;
        loading = source;
        var entry = CurrentEntry;
        image.Source = null;
        pixels?.Dispose(); pixels = null;
        status.Text = "正在加载…";
        PendingImage = work.Run(async () =>
        {
            try
            {
                var result = await imaging.GetThumbnailAsync(entry, 1600, token);
                if (token.IsCancellationRequested) { result?.Dispose(); return; }
                pixels = result;
                image.Source = result?.Bitmap;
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
        favorite.Content = ActionLabel("heart", note.Favorite ? "已收藏" : "收藏", note.Favorite ? StudioTheme.Danger : Brushes.White);
        AutomationProperties.SetName(favorite, note.Favorite ? "取消收藏" : "收藏");
        rating.Content = ActionLabel("star", note.Rating > 0 ? $"{note.Rating} 星" : "评分", note.Rating > 0 ? StudioTheme.Warning : Brushes.White);
    }

    private void ShowRatings()
    {
        var entry = CurrentEntry;
        var stars = Row(3);
        var body = Sheet("评分", stars);
        var session = shell.ShowSheet<bool>(body);
        for (var i = 1; i <= 5; i++)
        {
            var value = i;
            stars.Children.Add(Button($"{i} 星", () => Change(value), primary: shell.GetNote(entry).Rating == value));
        }
        body.Children.Add(Button("清除评分", () => Change(0)));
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
