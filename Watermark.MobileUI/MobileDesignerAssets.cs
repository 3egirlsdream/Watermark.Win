using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

/// <summary>The original four-source asset drawer. The caller owns selection transactions and preview URLs.</summary>
public sealed class MobileDesignerAssets : Grid, IDisposable
{
    private readonly IWMPosterAssetLibrary assets;
    private readonly Func<string, Stream?> openPreview;
    private readonly string templateId;
    private readonly CancellationTokenSource lifetime = new();
    private readonly WrapPanel cards = new() { Orientation = Orientation.Horizontal };
    private readonly TextBox search = new() { Watermark = "搜索素材", MinHeight = 40, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button next, import;
    private readonly TextBlock status = MobileVisuals.Text("", 12, MobileVisuals.Muted);
    private readonly Dictionary<WMPosterAssetSource, Button> tabs = [];
    private readonly Dictionary<string, Bitmap> bitmaps = [];
    private IReadOnlyList<WMPosterAssetReference> items = [];
    private CancellationTokenSource? loading, importing;
    private WMPosterAssetSource source = WMPosterAssetSource.Recent;
    private bool busy, disposed;
    public WMPosterAssetReference? SelectedAsset { get; private set; }
    public bool IsBusy => busy;
    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public Task PendingImport { get; private set; } = Task.CompletedTask;
    public event Action<WMPosterAssetReference>? PreviewRequested;
    public event Action? NextRequested;
    public event Action? CancelRequested;
    public event Action? BusyChanged;
    public event Action<string, bool>? Notice;

    public MobileDesignerAssets(string templateId, string target, IWMPosterAssetLibrary assets, Func<string, Stream?> openPreview)
    {
        this.templateId = templateId; this.assets = assets; this.openPreview = openPreview;
        RowDefinitions = new RowDefinitions("56,Auto,44,*"); Background = Brushes.White;
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("40,*,64"), Margin = new Thickness(8, 0) };
        var back = MobileVisuals.Button("取消替换素材", MobileVisuals.Icon("arrow-left")); back.Click += (_, _) => CancelRequested?.Invoke(); heading.Children.Add(back);
        var title = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center }; title.Children.Add(MobileVisuals.Text("素材资源库", 15, weight: FontWeight.Bold)); title.Children.Add(MobileVisuals.Text("替换 " + target + " · 完成后记入一次撤销", 9, MobileVisuals.Muted)); Grid.SetColumn(title, 1); heading.Children.Add(title);
        next = MobileVisuals.Button("下一步", MobileVisuals.Text("下一步", 12, Brushes.White)); next.Background = MobileVisuals.Primary; next.CornerRadius = new CornerRadius(9); next.MinHeight = next.Height = 34; next.HorizontalContentAlignment = HorizontalAlignment.Center; next.Click += (_, _) => { if (SelectedAsset is not null && !busy) NextRequested?.Invoke(); }; Grid.SetColumn(next, 2); heading.Children.Add(next); Children.Add(heading);
        search.Margin = new Thickness(12, 4); global::Avalonia.Automation.AutomationProperties.SetName(search, "搜索素材"); search.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) BuildCards(); }; Grid.SetRow(search, 1); Children.Add(search);
        var sources = new UniformGrid { Columns = 4, Margin = new Thickness(8, 2) };
        foreach (var (key, label) in new[] { (WMPosterAssetSource.Recent, "最近"), (WMPosterAssetSource.Device, "设备照片"), (WMPosterAssetSource.MyAssets, "我的素材"), (WMPosterAssetSource.Template, "当前模板") })
        { var button = MobileVisuals.Button("素材来源 " + label, MobileVisuals.Text(label, 11)); button.HorizontalContentAlignment = HorizontalAlignment.Center; button.CornerRadius = new CornerRadius(8); button.Click += (_, _) => { if (!busy) PendingLoad = LoadAsync(key); }; sources.Children.Add(button); tabs[key] = button; }
        Grid.SetRow(sources, 2); Children.Add(sources);
        var body = new StackPanel { Margin = new Thickness(12, 8, 12, 14), Spacing = 12 };
        import = MobileVisuals.Button("从设备选择照片", MobileVisuals.Text("从设备选择照片", 12, MobileVisuals.Primary, FontWeight.Bold)); import.MinHeight = 64; import.HorizontalContentAlignment = HorizontalAlignment.Center; import.Background = MobileVisuals.Brush("#EDF4FF"); import.CornerRadius = new CornerRadius(10); import.Click += (_, _) => PendingImport = ImportAsync(); body.Children.Add(import); body.Children.Add(status); body.Children.Add(cards);
        var scroll = MobileScrollPhysics.Attach(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }); Grid.SetRow(scroll, 3); Children.Add(scroll);
        SizeChanged += (_, _) => ResizeCards(); Refresh();
    }
    public Task LoadAsync(WMPosterAssetSource value)
    {
        if (disposed || busy) return Task.CompletedTask;
        loading?.Cancel(); source = value; var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); loading = cancellation;
        PendingLoad = RunAsync(); return PendingLoad;
        async Task RunAsync()
        {
            status.Text = "正在加载素材…"; items = []; BuildCards(); Refresh();
            try { var result = await assets.ListAsync(value, templateId, cancellation.Token); if (disposed || cancellation.IsCancellationRequested || !ReferenceEquals(loading, cancellation)) return; items = result; status.Text = result.Count == 0 ? "暂无素材" : ""; BuildCards(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!disposed && !cancellation.IsCancellationRequested) { status.Text = "素材暂不可用"; Notice?.Invoke(ex.Message, true); } }
            finally { if (ReferenceEquals(loading, cancellation)) loading = null; cancellation.Dispose(); }
        }
    }
    public Task ImportAsync() { PendingImport = ImportCoreAsync(); return PendingImport; }
    private async Task ImportCoreAsync()
    {
        if (disposed || busy) return; loading?.Cancel(); busy = true; var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); importing = cancellation; Refresh(); BusyChanged?.Invoke();
        try
        {
            var result = await assets.ImportFromDeviceAsync(cancellation.Token);
            if (disposed || cancellation.IsCancellationRequested || result.Count == 0) return;
            source = WMPosterAssetSource.Device; items = result.Concat(items).DistinctBy(item => item.Id).ToArray(); status.Text = "";
            SelectCore(result[0]); BuildCards();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!disposed && !cancellation.IsCancellationRequested) Notice?.Invoke(ex.Message, true); }
        finally { busy = false; if (ReferenceEquals(importing, cancellation)) importing = null; cancellation.Dispose(); if (!disposed) { Refresh(); BusyChanged?.Invoke(); } }
    }
    public void Select(WMPosterAssetReference item) { if (!disposed && !busy) SelectCore(item); }
    private void SelectCore(WMPosterAssetReference item)
    {
        try { PreviewRequested?.Invoke(item); SelectedAsset = item; BuildCards(); Refresh(); }
        catch (Exception ex) { Notice?.Invoke(ex.Message, true); }
    }
    private void Refresh()
    { foreach (var pair in tabs) { pair.Value.Background = pair.Key == source ? MobileVisuals.Brush("#E8EFFA") : Brushes.Transparent; pair.Value.IsEnabled = !busy; } import.IsVisible = source == WMPosterAssetSource.Device; import.IsEnabled = !busy; next.IsEnabled = !busy && SelectedAsset is not null; search.IsEnabled = !busy; }
    private void BuildCards()
    {
        if (disposed) return; cards.Children.Clear();
        var visible = items.Where(item => string.IsNullOrWhiteSpace(search.Text) || item.DisplayName.Contains(search.Text, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        foreach (var item in visible)
        {
            Bitmap? image = null;
            if (!string.IsNullOrWhiteSpace(item.PreviewUrl))
            {
                if (!bitmaps.TryGetValue(item.PreviewUrl, out image))
                    try { using var stream = openPreview(item.PreviewUrl); if (stream is not null) { image = Bitmap.DecodeToWidth(stream, 200); bitmaps[item.PreviewUrl] = image; } } catch { }
            }
            var panel = new StackPanel { Spacing = 5 }; panel.Children.Add(new Border { Height = 92, Child = image is null ? MobileVisuals.Icon("image", 26, MobileVisuals.Muted) : new Image { Source = image, Stretch = Stretch.UniformToFill }, ClipToBounds = true, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(2), BorderBrush = SelectedAsset?.Id == item.Id ? MobileVisuals.Primary : Brushes.Transparent, Background = MobileVisuals.Brush("#F1F3F6") });
            var label = MobileVisuals.Text(item.DisplayName, 10, MobileVisuals.Muted); label.TextTrimming = TextTrimming.CharacterEllipsis; panel.Children.Add(label);
            var button = MobileVisuals.Button("选择素材 " + item.DisplayName, panel); button.Margin = new Thickness(0, 0, 8, 12); button.Click += (_, _) => { if (!busy) Select(item); }; cards.Children.Add(button);
        }
        var used = visible.Select(item => item.PreviewUrl).ToHashSet(StringComparer.Ordinal);
        foreach (var key in bitmaps.Keys.Where(key => !used.Contains(key)).Take(Math.Max(0, bitmaps.Count - 96)).ToArray()) { bitmaps[key].Dispose(); bitmaps.Remove(key); }
        ResizeCards();
    }
    private void ResizeCards() { var width = Math.Max(240, Bounds.Width - 24); var columns = width >= 560 ? 4 : 3; foreach (var card in cards.Children) card.Width = Math.Max(64, width / columns - 8); }
    public bool TryHandleBack() { if (!busy) return false; importing?.Cancel(); return true; }
    public void Dispose()
    { if (disposed) return; disposed = true; lifetime.Cancel(); loading?.Cancel(); importing?.Cancel(); cards.Children.Clear(); foreach (var bitmap in bitmaps.Values) bitmap.Dispose(); bitmaps.Clear(); lifetime.Dispose(); }
}
