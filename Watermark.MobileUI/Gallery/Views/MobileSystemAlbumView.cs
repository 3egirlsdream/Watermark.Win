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
using Watermark.MobileUI.Serialization;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

/// <summary>Album tab content. Only the leading photos of each system album are decoded for the preview collage.</summary>
public sealed class MobileSystemAlbumView : UserControl
{
    private readonly MobileGalleryShell shell;
    private readonly IMobileSystemPhotoLibrary library;
    private readonly MobileSystemAlbumStore store;
    private readonly MobileSystemAlbumCache cache;
    private readonly MobileThumbnailAndMetadataService imaging;
    private readonly MobileTaskGroup work = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly StackPanel content = new();
    private readonly UniformGrid grid = new() { Columns = 2, ColumnSpacing = 10, RowSpacing = 10 };
    private readonly ScrollViewer scroll;
    private readonly Border stateHost = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Border loadingHost = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ProgressBar loadingBar = new() { Height = 4, Minimum = 0, Maximum = 1, IsIndeterminate = true, Width = 208 };
    private readonly ProgressBar refreshBar = new()
    {
        Height = 3, Minimum = 0, Maximum = 1, IsIndeterminate = true, IsVisible = false,
        VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 2, 12, 0), ZIndex = 10
    };
    private readonly TextBlock loadingDetail = MutedText("正在扫描本机照片…", 12);
    private readonly Progress<MobilePhotoLibraryProgress> progress;
    private readonly List<IDisposable> leases = [];
    private readonly List<(Border Card, Border Collage)> cards = [];
    private IReadOnlyList<MobileSystemAlbum> albums = [];
    private string[] hidden = [];
    private long cachedScannedAtUnixMs;
    private int renderGeneration;
    private bool loading, disposed, hydrated;

    private const long FreshWindowMs = 60_000;
    private const long DeltaWindowMs = 12 * 60 * 60 * 1000L;

    public event Action? Changed;
    public int AlbumCount => albums.Count;
    public int VisibleCount => albums.Count(album => !hidden.Contains(album.Id, StringComparer.Ordinal));
    public int HiddenCount => hidden.Length;
    public bool IsLoading => loading;

    public MobileSystemAlbumView(MobileGalleryShell shell, IMobileSystemPhotoLibrary library,
        MobileSystemAlbumStore store, MobileSystemAlbumCache cache, MobileThumbnailAndMetadataService imaging)
    {
        this.shell = shell; this.library = library; this.store = store; this.cache = cache; this.imaging = imaging;
        grid.Margin = new Thickness(12, 0, 12, 0);
        content.Spacing = 4;
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        scroll = Scroll(content);
        scroll.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        scroll.Padding = new Thickness(0, 4, 0, 104);
        scroll.SizeChanged += (_, _) => UpdateCardWidth();
        progress = new(OnProgress);
        var loadingTitle = Text("正在读取系统相册…", 16, true);
        loadingTitle.HorizontalAlignment = HorizontalAlignment.Center;
        loadingDetail.HorizontalAlignment = HorizontalAlignment.Center;
        loadingDetail.TextAlignment = TextAlignment.Center;
        var loadingBody = Column(10,
            IconBadge("images", AmberSoft, AmberText, size: 54, iconSize: 26, radius: 17),
            loadingTitle, loadingBar, loadingDetail);
        loadingBody.HorizontalAlignment = HorizontalAlignment.Center;
        loadingHost.Child = Card(loadingBody, radius: 20, padding: new Thickness(22, 24), hairline: false);
        loadingHost.Margin = new(24);
        loadingHost.IsVisible = false;
        Content = new Grid { Children = { scroll, stateHost, refreshBar, loadingHost } };
    }

    public Task RefreshAsync(bool force = false) => work.Run(() => LoadAsync(force));

    private void OnProgress(MobilePhotoLibraryProgress value)
    {
        if (disposed) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnProgress(value));
            return;
        }
        if (!loading) return;
        var determinate = value.Total > 0;
        foreach (var bar in new[] { loadingBar, refreshBar })
        {
            bar.IsIndeterminate = !determinate;
            if (determinate) bar.Value = value.Fraction;
        }
        loadingDetail.Text = determinate
            ? $"已扫描 {value.Completed:N0} / {value.Total:N0} 张"
            : $"已扫描 {value.Completed:N0} 张照片";
    }

    private void BeginLoading()
    {
        var hasContent = albums.Count > 0;
        loadingBar.IsIndeterminate = true;
        loadingBar.Value = 0;
        refreshBar.IsIndeterminate = true;
        refreshBar.Value = 0;
        loadingDetail.Text = "正在扫描本机照片…";
        loadingHost.IsVisible = !hasContent;
        refreshBar.IsVisible = hasContent;
        if (hasContent) return;
        scroll.IsVisible = false;
        stateHost.Child = null;
        stateHost.IsVisible = false;
    }

    private void EndLoading()
    {
        loadingHost.IsVisible = false;
        refreshBar.IsVisible = false;
    }

    private async Task LoadAsync(bool force)
    {
        if (disposed || loading) return;
        loading = true;
        try
        {
            var ct = lifetime.Token;
            var access = await library.GetAccessAsync(ct).ConfigureAwait(true);
            if (access == MobilePhotoLibraryAccess.Denied) { ShowPermission(); return; }

            if (!hydrated)
            {
                hydrated = true;
                await HydrateAsync(ct).ConfigureAwait(true);
                if (disposed) return;
            }

            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (!force && cachedScannedAtUnixMs > 0 && nowMs - cachedScannedAtUnixMs < FreshWindowMs) return;

            BeginLoading();
            if (!force && cachedScannedAtUnixMs > 0 && nowMs - cachedScannedAtUnixMs < DeltaWindowMs &&
                await TryApplyDeltaAsync(cachedScannedAtUnixMs, ct).ConfigureAwait(true))
            {
                if (disposed) return;
                await SaveAsync(nowMs, ct).ConfigureAwait(true);
                return;
            }

            await FullScanAsync(ct).ConfigureAwait(true);
            if (disposed) return;
            await SaveAsync(nowMs, ct).ConfigureAwait(true);
            if (disposed) return;
            RenderAlbums();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (UnauthorizedAccessException) { if (!disposed) ShowPermission(); }
        catch (Exception ex)
        {
            if (disposed) return;
            Console.Error.WriteLine("读取系统相册失败 " + ex.GetType().Name);
            ShowState("无法读取系统相册", "请检查相册访问权限后重试。", "重新读取",
                () => _ = shell.RunAsync(() => LoadAsync(force: true)));
        }
        finally { loading = false; EndLoading(); }
    }

    /// <summary>Shows the persisted snapshot immediately so entering the tab never waits on MediaStore.</summary>
    private async Task HydrateAsync(CancellationToken ct)
    {
        MobileSystemAlbumCacheRecord record;
        try { record = await cache.ReadAsync(ct).ConfigureAwait(true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { record = new(0, []); }
        if (disposed) return;
        hidden = await store.ReadHiddenAsync(ct).ConfigureAwait(true);
        if (disposed) return;
        cachedScannedAtUnixMs = record.ScannedAtUnixMs;
        if (record.ScannedAtUnixMs <= 0) return;
        albums = MobileSystemAlbumCache.ToAlbums(record);
        RenderAlbums();
    }

    private async Task<bool> TryApplyDeltaAsync(long sinceUnixMs, CancellationToken ct)
    {
        var changes = await library.GetAlbumChangesAsync(sinceUnixMs, ct).ConfigureAwait(true);
        if (disposed || changes is null) return false;
        var merged = MobileSystemAlbumCache.Apply(albums, changes);
        if (merged is null) return false;
        if (changes.Count > 0)
        {
            albums = merged;
            RenderAlbums();
        }
        return true;
    }

    private async Task FullScanAsync(CancellationToken ct)
    {
        hidden = await store.ReadHiddenAsync(ct).ConfigureAwait(true);
        albums = await library.GetAlbumsAsync(progress, ct).ConfigureAwait(true);
    }

    private async Task SaveAsync(long scannedAtUnixMs, CancellationToken ct)
    {
        cachedScannedAtUnixMs = scannedAtUnixMs;
        try { await cache.WriteAsync(albums, scannedAtUnixMs, ct).ConfigureAwait(true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public Task GrantAccessAsync() => work.Run(async () =>
    {
        var access = await library.RequestAccessAsync(lifetime.Token).ConfigureAwait(true);
        if (disposed) return;
        if (access == MobilePhotoLibraryAccess.Denied)
        {
            ShowState("未获得相册权限", "可前往系统设置允许读取照片，然后返回此页重试。", "重新申请", () => _ = shell.RunAsync(GrantAccessAsync));
            return;
        }
        await LoadAsync(force: true);
    });

    private void RenderAlbums()
    {
        ClearLeases();
        content.Children.Clear();
        cards.Clear();
        grid.Children.Clear();
        var generation = ++renderGeneration;
        var visible = albums.Where(album => !hidden.Contains(album.Id, StringComparer.Ordinal)).ToArray();
        if (visible.Length == 0)
        {
            Action run = hidden.Length > 0
                ? () => _ = shell.RunAsync(() => ShowSettingsAsync())
                : () => _ = shell.RunAsync(() => LoadAsync(force: true));
            ShowState(hidden.Length > 0 ? "所有相册都已隐藏" : "相册里还没有照片",
                hidden.Length > 0 ? "可在相册显示设置中恢复已隐藏的相册。" : "用手机相机拍摄照片后，会自动出现在这里。",
                hidden.Length > 0 ? "管理隐藏相册" : "刷新", run);
            return;
        }

        stateHost.Child = null;
        stateHost.IsVisible = false;
        scroll.IsVisible = true;
        content.Children.Add(SectionLabel($"共 {visible.Length} 个相册", new Thickness(14, 6, 0, 4)));
        content.Children.Add(grid);
        if (hidden.Length > 0)
        {
            var restore = MobileMotion.SurfaceButton(Button("管理隐藏的相册", () => _ = shell.RunAsync(ShowSettingsAsync),
                "eye-slash", $"已隐藏 {hidden.Length} 个相册", ink: null));
            restore.HorizontalAlignment = HorizontalAlignment.Stretch;
            restore.MinHeight = 48;
            restore.Margin = new Thickness(12, 10, 12, 0);
            restore.CornerRadius = new(14);
            Token(restore, TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
            content.Children.Add(restore);
        }
        Changed?.Invoke();
        AddCardBatch(generation, visible, 0);
    }

    /// <summary>Large libraries can expose dozens of albums; fill the grid in frames instead of one long layout pass.</summary>
    private void AddCardBatch(int generation, MobileSystemAlbum[] visible, int start)
    {
        if (disposed || generation != renderGeneration) return;
        var end = Math.Min(visible.Length, start + 8);
        for (var index = start; index < end; index++) grid.Children.Add(CreateAlbumCard(visible[index]));
        UpdateCardWidth();
        if (end < visible.Length)
        {
            Dispatcher.UIThread.Post(() => AddCardBatch(generation, visible, end), DispatcherPriority.Background);
            return;
        }
        Dispatcher.UIThread.Post(UpdateCardWidth, DispatcherPriority.Loaded);
    }

    private Border CreateAlbumCard(MobileSystemAlbum album)
    {
        var collage = new Border
        {
            CornerRadius = new(11),
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        Surface(collage, "SurfaceMutedBrush");
        BuildCollage(collage, album);
        var name = Text(album.Name, 13.5, true);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var detail = MutedText($"{album.PhotoCount} 张", 11.5);
        var labels = new Grid { ColumnDefinitions = new("*,Auto"), Margin = new Thickness(2, 0, 2, 0) };
        Grid.SetColumn(detail, 1);
        labels.Children.Add(name);
        labels.Children.Add(detail);
        var body = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 7 };
        body.Children.Add(collage);
        Grid.SetRow(labels, 1);
        body.Children.Add(labels);

        var moreCircle = new Border
        {
            Width = 28, Height = 28, CornerRadius = new(14),
            Child = Icon("dots-three", 15)
        };
        Surface(moreCircle, "SurfaceBrush");
        BorderLine(moreCircle);
        var more = new Button
        {
            Width = 32, Height = 32, MinWidth = 32, MinHeight = 32, Padding = new(0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new(0, 6, 6, 0), CornerRadius = new(16), Background = Brushes.Transparent,
            Content = moreCircle
        };
        AutomationProperties.SetName(more, album.Name + " 的相册操作");
        more.Tapped += (_, e) => e.Handled = true;
        more.Click += (_, e) => { e.Handled = true; _ = shell.RunAsync(() => ShowAlbumActionsAsync(album)); };

        var card = new Border
        {
            CornerRadius = new(15),
            Padding = new(6),
            ClipToBounds = true
        };
        Surface(card, "SurfaceBrush");
        card.Child = new Grid { Children = { body, more } };
        AutomationProperties.SetName(card, $"{album.Name}，{album.PhotoCount} 张");
        body.Tapped += (_, _) => shell.PushPage(new MobileSystemAlbumPhotosPage(shell, imaging, library, album.Id, album.Name));
        cards.Add((card, collage));
        return card;
    }

    private void BuildCollage(Border collage, MobileSystemAlbum album)
    {
        var previews = album.PreviewEntries.Count > 3 ? album.PreviewEntries.Take(3).ToArray() : album.PreviewEntries.ToArray();
        if (previews.Length == 0)
        {
            var placeholder = new Border { Child = Icon(album.PhotoCount > 0 ? "images" : "image", 28) };
            Surface(placeholder, "SurfaceMutedBrush");
            collage.Child = placeholder;
            return;
        }

        var grid = new Grid { ColumnDefinitions = new("*,*"), RowDefinitions = new("*,*") };
        var targets = new List<(MobilePhotoEntry Entry, Image Image)>();
        if (previews.Length == 1)
        {
            grid.ColumnDefinitions = new("*,*");
            grid.RowDefinitions = new("*");
            grid.Children.Add(CreatePreviewImage(previews[0], targets));
        }
        else if (previews.Length == 2)
        {
            grid.RowDefinitions = new("*");
            for (var i = 0; i < 2; i++)
            {
                var image = CreatePreviewImage(previews[i], targets);
                Grid.SetColumn(image, i);
                grid.Children.Add(image);
            }
        }
        else
        {
            var cover = CreatePreviewImage(previews[0], targets);
            Grid.SetRowSpan(cover, 2);
            grid.Children.Add(cover);
            var second = CreatePreviewImage(previews[1], targets);
            Grid.SetColumn(second, 1);
            grid.Children.Add(second);
            var third = CreatePreviewImage(previews[2], targets);
            Grid.SetColumn(third, 1);
            Grid.SetRow(third, 1);
            grid.Children.Add(third);
        }
        collage.Child = grid;
        foreach (var (entry, image) in targets)
            _ = work.Run(async () =>
            {
                var lease = imaging.TryAcquireCachedThumbnail(entry, 320);
                if (lease is not null && !disposed) { Apply(image, lease); return; }
                var loaded = await imaging.GetThumbnailAsync(entry, 320, lifetime.Token).ConfigureAwait(true);
                if (loaded is null || disposed) { loaded?.Dispose(); return; }
                Apply(image, loaded);
            });
    }

    private void Apply(Image image, NativePreviewBitmapCache.Lease lease)
    {
        image.Source = lease.Bitmap;
        leases.Add(lease);
    }

    private static Image CreatePreviewImage(MobilePhotoEntry entry, List<(MobilePhotoEntry Entry, Image Image)> targets)
    {
        var image = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
        targets.Add((entry, image));
        return image;
    }

    private async Task ShowAlbumActionsAsync(MobileSystemAlbum album)
    {
        var close = CloseCircleButton("关闭相册操作", () => { });
        var title = Text(album.Name, 17, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var header = Bar(new Border { Width = 44 }, title, close, 44);
        MobileDialog<bool>? sheet = null;
        var hide = MobileMotion.RowButton(Button("隐藏此相册", () =>
        {
            sheet?.Close();
            _ = shell.RunAsync(async () =>
            {
                hidden = await store.SetHiddenAsync(album.Id, true, lifetime.Token);
                if (disposed) return;
                RenderAlbums();
                shell.ShowToast($"已隐藏“{album.Name}”");
            });
        }, "eye-slash"));
        hide.MinHeight = 52;
        hide.Width = hide.Height = double.NaN;
        hide.Padding = new Thickness(16, 0);
        hide.CornerRadius = new(0);
        hide.HorizontalAlignment = HorizontalAlignment.Stretch;
        hide.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var labels = Column(1, Text("隐藏此相册", 15, true), MutedText("不再显示在相册页签中，可随时恢复", 12));
        labels.VerticalAlignment = VerticalAlignment.Center;
        var row = new Grid { ColumnDefinitions = new("30,*"), ColumnSpacing = 12, Children = { Icon("eye-slash", 20) } };
        Grid.SetColumn(labels, 1); row.Children.Add(labels);
        hide.Content = row;
        var body = Column(12, header, InsetGroup(0, "SurfaceBrush", hide));
        body.Margin = new Thickness(16, 2, 16, 18);
        sheet = shell.ShowSheet<bool>(body);
        close.Click += (_, _) => sheet.Close();
    }

    public async Task ShowSettingsAsync()
    {
        if (albums.Count == 0) await LoadAsync(force: true);
        if (disposed) return;
        var close = CloseCircleButton("关闭相册显示设置", () => { });
        var title = Text("相册显示设置", 17, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var header = Bar(new Border { Width = 44 }, title, close, 44);
        var rows = new StackPanel { Spacing = 0 };
        MobileDialog<bool>? sheet = null;
        foreach (var album in albums.OrderBy(album => album.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var isHidden = hidden.Contains(album.Id, StringComparer.Ordinal);
            var switchLabel = isHidden ? "显示" : "隐藏";
            var action = isHidden ? "eye" : "eye-slash";
            var toggle = MobileMotion.ChromeButton(Button(switchLabel + album.Name, () => _ = shell.RunAsync(async () =>
            {
                sheet?.Close();
                hidden = await store.SetHiddenAsync(album.Id, !isHidden, lifetime.Token);
                if (disposed) return;
                RenderAlbums();
                await ShowSettingsAsync();
            }), action));
            toggle.Width = toggle.Height = 44;
            toggle.CornerRadius = new(22);
            var copy = Column(2, Text(album.Name, 14.5, true), MutedText($"{album.PhotoCount} 张 · {(isHidden ? "已隐藏" : "显示中")}", 12));
            copy.VerticalAlignment = VerticalAlignment.Center;
            var row = new Grid { ColumnDefinitions = new("*,44"), ColumnSpacing = 8 };
            row.Children.Add(copy);
            Grid.SetColumn(toggle, 1);
            row.Children.Add(toggle);
            rows.Children.Add(Card(row, radius: 13, padding: new Thickness(14, 8)));
        }
        if (albums.Count == 0) rows.Children.Add(MutedText("尚未读取到系统相册。"));
        var body = Column(12, header, Scroll(rows));
        body.Margin = new Thickness(16, 2, 16, 18);
        sheet = shell.ShowSheet<bool>(body);
        close.Click += (_, _) => sheet.Close();
        await sheet.Result;
    }

    private void ShowPermission() => ShowState("需要相册访问权限",
        "允许读取手机相册后，即可在这里按相册浏览照片。", "授权访问", () => _ = shell.RunAsync(GrantAccessAsync));

    private void ShowState(string title, string detail, string action, Action run)
    {
        renderGeneration++;
        ClearLeases();
        EndLoading();
        scroll.IsVisible = false;
        var heading = Text(title, 18, true);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        var explanation = MutedText(detail, 13);
        explanation.TextWrapping = TextWrapping.Wrap;
        explanation.TextAlignment = TextAlignment.Center;
        explanation.MaxWidth = 300;
        var button = Button(action, run, text: action, primary: true);
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.MinWidth = 132;
        button.MinHeight = 44;
        button.CornerRadius = new(12);
        var body = Column(12, IconBadge("images", AmberSoft, AmberText, size: 62, iconSize: 29, radius: 19), heading, explanation, button);
        body.HorizontalAlignment = HorizontalAlignment.Center;
        body.Margin = new Thickness(24);
        var card = Card(body, radius: 22, padding: new Thickness(24, 26), hairline: false);
        card.BoxShadow = AppleCardShadow;
        card.MaxWidth = 340;
        card.MinWidth = 280;
        stateHost.Child = card;
        stateHost.IsVisible = true;
        Changed?.Invoke();
    }

    public void ApplySafeArea(Thickness padding)
    {
        scroll.Padding = new Thickness(0, 4, 0, Math.Max(padding.Bottom, 12) + 92);
        stateHost.Margin = new Thickness(padding.Left + 16, padding.Top, padding.Right + 16, 84 + padding.Bottom);
    }

    private void UpdateCardWidth()
    {
        var available = Bounds.Width - 24;
        if (available <= 0) return;
        var columns = available >= 720 ? 3 : 2;
        grid.Columns = columns;
        var width = Math.Max(142, (available - (columns - 1) * 10) / columns);
        foreach (var (_, collage) in cards) collage.Height = Math.Max(96, width - 14);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (!disposed) UpdateCardWidth();
    }

    private void ClearLeases()
    {
        foreach (var lease in leases) lease.Dispose();
        leases.Clear();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        ClearLeases();
        _ = work.DrainAsync().ContinueWith(task => lifetime.Dispose(), TaskScheduler.Default);
    }
}
