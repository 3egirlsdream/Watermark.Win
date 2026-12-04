using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesktopPosterAssetEditor : Grid, IAsyncDisposable
{
    private readonly WMTemplateEditorState editor;
    private readonly bool collageFrame;
    private readonly IWMPosterAssetLibrary library;
    private readonly Func<string, Stream?> openPreview;
    private readonly IAsyncDisposable? ownedLibrary;
    private readonly WMPosterAssetSelectionSession session;
    private readonly CancellationTokenSource lifetime = new();
    private readonly List<Task> pending = [];
    private readonly Dictionary<string, Bitmap?> thumbnails = new(StringComparer.Ordinal);
    private readonly Dictionary<WMPosterAssetSource, (Button Button, NativeCssTextBlock Label, Border Line)> tabs = [];
    private readonly List<(string Id, Border Thumbnail, Border Check)> cards = [];
    private readonly TextBox search = new()
    {
        Watermark = "搜索素材", FontFamily = DesktopColorTypography.Family, FontSize = 12, Height = 18, MinHeight = 0,
        VerticalAlignment = VerticalAlignment.Center, Padding = default, BorderThickness = default,
        Background = Brushes.Transparent, Foreground = Brush("#303137"), VerticalContentAlignment = VerticalAlignment.Center,
        FocusAdorner = null, Classes = { "designer-asset-search" }
    };
    private readonly DesktopLoadingSpinner spinner = new(26, 3) { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly DispatcherTimer loadingClock = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Button next;
    private readonly Button drawerBack;
    private readonly Grid drawer;
    private readonly ScrollViewer results;
    private readonly StackPanel resultsBody = new();
    private readonly Button import;
    private readonly Border loadingStatus;
    private IReadOnlyList<WMPosterAssetReference> items = [];
    private WMPosterAssetSource source = WMPosterAssetSource.Recent;
    private CancellationTokenSource? request;
    private bool loading, importing, closing;

    public CropCanvas CropView { get; } = new() { IsVisible = false, PosterAssetStyle = true };
    public string TargetControlId => session.TargetControlId;
    public event Action<string, bool>? Notice;
    public event Action? CloseRequested;
    public event Action<bool>? CropVisibilityChanged;

    public DesktopPosterAssetEditor(WMTemplateEditorState editor, IWMControl target, IWMPosterAssetLibrary library,
        Func<string, Stream?> openPreview, IAsyncDisposable? ownedLibrary)
    {
        this.editor = editor;
        collageFrame = WMCollageTemplate.IsFrame(editor.Draft, target);
        this.library = library;
        this.openPreview = openPreview;
        this.ownedLibrary = ownedLibrary;
        Background = Brush("#fbfbfc");
        UseLayoutRounding = false;
        ClipToBounds = true;
        AutomationProperties.SetAutomationId(this, "designer-asset-editor");
        var targetName = string.IsNullOrWhiteSpace(target.Name) ? target is WMLogo ? "图片" : "容器" : target.Name;

        drawer = new Grid { RowDefinitions = new("58,53,39,*") };
        next = Command("下一步", BeginCrop, 34, "#ffc400", "#292300", 7, weight: 760, padding: new Thickness(14, 0));
        next.IsEnabled = false;
        drawer.Children.Add(Header("素材资源库", $"替换 {targetName} · 完成后记入一次撤销", "取消替换素材", next, out drawerBack));
        Place(drawer, BuildSearch(), 1);
        Place(drawer, BuildTabs(), 2);
        import = BuildImport();
        loadingStatus = new Border
        {
            Height = 230,
            Child = new StackPanel
            {
                Spacing = 7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Children = { spinner, Copy("正在加载素材", 10, 15, "#8a8a8f") }
            }
        };
        results = BodyScroll(resultsBody);
        resultsBody.Margin = new Thickness(12, 12, 12, 18);
        Place(drawer, results, 3);
        Children.Add(drawer);
        crop = BuildCrop(targetName);
        crop.IsVisible = false;
        Children.Add(crop);
        loadingClock.Tick += (_, _) => spinner.Elapsed += loadingClock.Interval;
        session = WMPosterAssetSelectionSession.Begin(editor, target);
    }

    public void Start()
    {
        if (!collageFrame || WMControlTree.Find(editor.Draft, TargetControlId) is not WMContainer frame || !File.Exists(frame.Path))
        {
            RequestItems(WMPosterAssetSource.Recent);
            return;
        }
        using var codec = WMImageBitmap.OpenCodec(frame.Path);
        if (codec is null) return;
        var swap = (int)codec.EncodedOrigin >= 5;
        session.SelectCurrent(new WMPosterAssetReference(frame.ID, WMPosterAssetSource.Device, "image/*",
            Path.GetFileName(frame.Path), frame.Path, "", new FileInfo(frame.Path).Length,
            swap ? codec.Info.Height : codec.Info.Width, swap ? codec.Info.Width : codec.Info.Height));
        BeginCrop();
    }
    public void FocusEntry() { if (crop.IsVisible) complete.Focus(); else drawerBack.Focus(); }

    public void Back()
    {
        if (closing) return;
        if (collageFrame && crop.IsVisible)
        {
            CloseRequested?.Invoke();
            return;
        }
        if (crop.IsVisible)
        {
            crop.IsVisible = false;
            drawer.IsVisible = true;
            CropVisibilityChanged?.Invoke(false);
            next.Focus();
            return;
        }
        CloseRequested?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        if (closing) return;
        closing = true;
        loadingClock.Stop();
        lifetime.Cancel();
        session.Cancel();
        CropView.Dispose();
        resultsBody.Children.Clear();
        foreach (var bitmap in thumbnails.Values) bitmap?.Dispose();
        await Task.WhenAll(pending);
        lifetime.Dispose();
        if (ownedLibrary is not null) await ownedLibrary.DisposeAsync();
    }

    private void SwitchSource(WMPosterAssetSource value)
    {
        if (closing || importing || (value == source && value != WMPosterAssetSource.Device)) return;
        source = value;
        items = [];
        search.Text = string.Empty;
        results.Offset = default;
        RequestItems(value);
    }

    private void RequestItems(WMPosterAssetSource value)
    {
        if (closing || importing) return;
        request?.Cancel();
        var current = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        request = current;
        importing = value == WMPosterAssetSource.Device;
        loading = !importing;
        if (loading) loadingClock.Start();
        else loadingClock.Stop();
        RebuildResults();
        Track(ReadItemsAsync(value, current));
    }

    private async Task ReadItemsAsync(WMPosterAssetSource value, CancellationTokenSource current)
    {
        try
        {
            var loaded = value == WMPosterAssetSource.Device
                ? await library.ImportFromDeviceAsync(current.Token)
                : await library.ListAsync(value, editor.Draft.ID, current.Token);
            if (current.IsCancellationRequested) return;
            items = loaded;
            if (importing && items.Count > 0) Select(items[0]);
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested || value == WMPosterAssetSource.Device)
        {
        }
        catch (Exception error)
        {
            if (!current.IsCancellationRequested) Notice?.Invoke(error.Message, true);
        }
        finally
        {
            if (ReferenceEquals(request, current))
            {
                request = null;
                loading = importing = false;
                loadingClock.Stop();
                if (!closing) RebuildResults();
            }
            current.Dispose();
        }
    }

    private void Select(WMPosterAssetReference item)
    {
        if (closing || session.SelectedAsset == item) return;
        Report(() => session.Preview(item));
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        next.IsEnabled = !importing && session.CanConfirm;
        next.Opacity = next.IsEnabled ? 1 : .42;
        foreach (var card in cards)
        {
            var selected = session.SelectedAsset?.Id == card.Id;
            card.Thumbnail.BorderBrush = selected ? Brush("#ffc400") : Brushes.Transparent;
            card.Thumbnail.BoxShadow = selected
                ? new BoxShadows(new BoxShadow { Spread = 2, Color = Color.Parse("#2effc400") })
                : default;
            card.Check.IsVisible = selected;
        }
    }

    private void RebuildResults()
    {
        if (closing) return;
        cards.Clear();
        resultsBody.Children.Clear();
        foreach (var (value, tab) in tabs)
        {
            var active = source == value;
            tab.Button.IsEnabled = !importing;
            tab.Line.IsVisible = active;
            tab.Label.Foreground = Brush(active ? "#202126" : "#77777c");
            SetWeight(tab.Label, active ? 760 : 650);
        }
        if (source == WMPosterAssetSource.Device)
        {
            import.IsEnabled = !importing;
            resultsBody.Children.Add(import);
        }
        var query = search.Text?.Trim() ?? string.Empty;
        var visible = items.Where(item => item.DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        if (loading) resultsBody.Children.Add(loadingStatus);
        else if (visible.Length == 0) resultsBody.Children.Add(BuildEmpty(query));
        else
        {
            const int columns = 4;
            var grid = new Grid { ColumnDefinitions = new("*,*,*,*"), ColumnSpacing = 8, RowSpacing = 11 };
            for (var i = 0; i < visible.Length; i++)
            {
                if (i % columns == 0) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                Place(grid, BuildCard(visible[i]), i / columns, i % columns);
            }
            resultsBody.Children.Add(grid);
        }
        RefreshSelection();
    }

    private Border BuildSearch()
    {
        AutomationProperties.SetName(search, "搜索素材");
        search.TextChanged += (_, _) => RebuildResults();
        var icon = Icon("magnifying-glass", "#8c8c91");
        var row = new Grid { ColumnDefinitions = new("24,*"), ColumnSpacing = 7, Children = { icon } };
        Place(row, search, 0, 1);
        var border = new Border
        {
            Child = row, Margin = new Thickness(12, 10, 12, 7), Padding = new Thickness(10, 0),
            CornerRadius = new(8), BorderThickness = new(1), Classes = { "designer-asset-search-field" }
        };
        border.Styles.Add(new Style(s => s.OfType<Border>().Class("designer-asset-search-field"))
        {
            Setters = { new Setter(Border.BackgroundProperty, Brush("#f0f0f1")), new Setter(Border.BorderBrushProperty, Brushes.Transparent) }
        });
        border.Styles.Add(new Style(s => s.OfType<Border>().Class("designer-asset-search-field").Class(":focus-within"))
        {
            Setters = { new Setter(Border.BackgroundProperty, Brushes.White), new Setter(Border.BorderBrushProperty, Brush("#e1b400")) }
        });
        border.PointerPressed += (_, _) => search.Focus();
        return border;
    }

    private Border BuildTabs()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18, Margin = new Thickness(13, 0) };
        foreach (var (value, label) in new (WMPosterAssetSource, string)[]
        {
            (WMPosterAssetSource.Recent, "最近"), (WMPosterAssetSource.Device, "设备照片"),
            (WMPosterAssetSource.MyAssets, "我的素材"), (WMPosterAssetSource.Template, "模板素材")
        })
        {
            var copy = Copy(label, 11, 16.5, "#77777c", 650);
            copy.Margin = new Thickness(0, 0, 0, 8);
            var line = new Border { Height = 3, Background = Brush("#ffc400"), CornerRadius = new(2), VerticalAlignment = VerticalAlignment.Bottom };
            var content = new Grid { Children = { copy, line } };
            var button = Surface(content, label, () => SwitchSource(value), 38, "transparent");
            button.VerticalContentAlignment = VerticalAlignment.Stretch;
            tabs.Add(value, (button, copy, line));
            row.Children.Add(button);
        }
        return Separator(row, "#e6e6e8");
    }

    private Button BuildImport()
    {
        var icon = new Border { Width = 38, Height = 38, CornerRadius = new(8), Background = Brush("#ffc400"), Child = Icon("images-square", "#403707") };
        var labels = new StackPanel { Spacing = 2, Children =
        {
            Copy("从设备选择照片", 12, 18, "#403707", 700), Copy("仅在点击后打开系统照片选择器", 10, 15, "#7b6d27")
        } };
        var row = new Grid { ColumnDefinitions = new("38,*"), ColumnSpacing = 10, Children = { icon } };
        Place(row, labels, 0, 1);
        var button = Surface(row, "从设备选择照片", () => RequestItems(WMPosterAssetSource.Device), 64, "#fff8d9", 10, new Thickness(12, 0));
        button.BorderBrush = Brush("#efd77a");
        button.BorderThickness = new(1);
        button.Margin = new Thickness(0, 0, 0, 12);
        return button;
    }

    private Control BuildEmpty(string query)
    {
        var title = query.Length > 0 ? "没有匹配的素材" : source switch
        {
            WMPosterAssetSource.Recent => "还没有最近使用的素材",
            WMPosterAssetSource.Device => "尚未导入设备照片",
            WMPosterAssetSource.MyAssets => "我的素材为空",
            _ => "当前模板没有图片素材"
        };
        var description = query.Length > 0 ? "尝试缩短关键词或清空搜索。"
            : source == WMPosterAssetSource.Device ? "点击上方入口选择照片。" : "切换其它来源，或从设备导入照片。";
        var heading = Copy(title, 12, 18, "#55565c", 700);
        heading.TextAlignment = TextAlignment.Center;
        var copy = Copy(description, 10, 15, "#8a8a8f");
        copy.TextAlignment = TextAlignment.Center;
        return new Border
        {
            Height = 230,
            Child = new StackPanel
            {
                Spacing = 7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Children = { Icon("image-square", "#8a8a8f", 34), heading, copy }
            }
        };
    }

    private Button BuildCard(WMPosterAssetReference item)
    {
        var frame = new Grid { Children = { Icon("image", "#a1a1a5", 26) } };
        if (Thumbnail(item.PreviewUrl) is { } bitmap)
            frame.Children.Add(new Image { Source = bitmap, Stretch = Stretch.UniformToFill, ClipToBounds = true });
        var check = new Border
        {
            Width = 21, Height = 21, Background = Brush("#ffc400"), BorderBrush = Brushes.White, BorderThickness = new(2),
            CornerRadius = new(12), Margin = new Thickness(0, 0, 5, 5), Child = Icon("check", "#282000", 20),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom
        };
        frame.Children.Add(check);
        frame.SizeChanged += (_, _) => frame.Clip = new RectangleGeometry(new Rect(frame.Bounds.Size), 6, 6);
        var thumbnail = new SquareThumbnail { Background = Brush("#eeeeef"), BorderThickness = new(2), CornerRadius = new(8), ClipToBounds = true, Child = frame };
        var name = Copy(item.DisplayName, 10, 15, "#4d4e54");
        name.Padding = new Thickness(2, 0);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(name, item.DisplayName);
        var content = new Grid { RowDefinitions = new("Auto,15"), RowSpacing = 5, Children = { thumbnail } };
        Place(content, name, 1);
        var button = Surface(content, $"选择素材 {item.DisplayName}", () => { if (!importing) Select(item); }, double.NaN, "transparent");
        button.IsEnabled = !importing;
        cards.Add((item.Id, thumbnail, check));
        return button;
    }

    private Bitmap? Thumbnail(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (thumbnails.TryGetValue(url, out var existing)) return existing;
        Bitmap? bitmap = null;
        try
        {
            using var stream = openPreview(url);
            if (stream is not null) bitmap = new Bitmap(stream);
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException)
        {
        }
        thumbnails.Add(url, bitmap);
        return bitmap;
    }

    private void Track(Task task)
    {
        pending.RemoveAll(item => item.IsCompletedSuccessfully);
        pending.Add(task);
    }

    private void Report(Action action)
    {
        try { action(); }
        catch (Exception error) { Notice?.Invoke(error.Message, true); }
    }

    private sealed class SquareThumbnail : Border
    {
        protected override Size MeasureOverride(Size available)
        {
            var side = double.IsFinite(available.Width) ? available.Width : 128;
            var square = new Size(side, side);
            base.MeasureOverride(square);
            return square;
        }
    }
}
