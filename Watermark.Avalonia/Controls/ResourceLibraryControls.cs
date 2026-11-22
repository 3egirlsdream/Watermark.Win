using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>Native icon/font management; persistence and font preview generation remain shared.</summary>
public sealed class ResourceLibraryControls : Grid, IDisposable
{
    private readonly IWMResourceLibraryService resources;
    private readonly Func<string, string, Task<bool>> confirm;
    private readonly CancellationTokenSource lifetime = new();
    private readonly WrapPanel cards = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(17, 13, 17, 21) };
    private readonly TextBlock summary = new() { FontSize = 10, Foreground = Brushes.SlateGray, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid empty = new() { MinHeight = 360, Margin = new Thickness(24, 20, 24, 28), VerticalAlignment = VerticalAlignment.Top };
    private readonly Button import;
    private readonly Button logos;
    private readonly Button fonts;
    private readonly Button refresh;
    private readonly Dictionary<string, (string Source, Bitmap Bitmap)> bitmaps = new(StringComparer.Ordinal);
    private IReadOnlyList<WMResourceItem> items = [];
    private CancellationTokenSource? reload;
    private long version;
    private WMResourceKind kind;
    private bool busy;
    private bool loading;
    private bool disposed;
    private readonly bool selectionMode;
    public event Action<WMResourceItem>? Selected;
    public event Action<string, bool>? Notice;
    public event Func<Task>? AssetsChanged;

    public ResourceLibraryControls(IWMResourceLibraryService resources, Func<string, string, Task<bool>> confirm, bool selectionMode = false)
    {
        this.resources = resources; this.confirm = confirm; this.selectionMode = selectionMode;
        Background = Brush("#F7F8FA"); RowDefinitions = new RowDefinitions("Auto,48,*");
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(26, 22, 26, 18), ColumnSpacing = 16 };
        var copy = new StackPanel { Spacing = 5 }; copy.Children.Add(Label("ASSETS", 9, "#8B96A6")); copy.Children.Add(new TextBlock { Text = selectionMode ? "选择图片资源" : "图标与字体", FontSize = 21, FontWeight = FontWeight.SemiBold }); copy.Children.Add(Label(selectionMode ? "选择个人图标，或导入本地 PNG、JPEG 图片。" : "统一管理模板设计器可用的本地图标和字体资源。", 11, "#778397")); heading.Children.Add(copy);
        import = Command("导入图标", "file-arrow-down", ImportAsync); import.Foreground = Brushes.White; import.Background = Brush("#1769D2"); import.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(import, 1); heading.Children.Add(import);
        Children.Add(new Border { Child = heading, Background = Brushes.White, BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(0, 0, 0, 1) });
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 14, Margin = new Thickness(24, 0) };
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 }; logos = Command("个人图标", "image", () => SelectKindAsync(WMResourceKind.Logo)); fonts = Command("字体库", "text-aa", () => SelectKindAsync(WMResourceKind.Font)); tabs.Children.Add(logos); tabs.Children.Add(fonts);
        toolbar.Children.Add(new Border { Child = tabs, Background = Brush("#EEF1F5"), CornerRadius = new CornerRadius(7), Padding = new Thickness(3), VerticalAlignment = VerticalAlignment.Center });
        if (selectionMode) fonts.IsVisible = false;
        Grid.SetColumn(summary, 1); toolbar.Children.Add(summary); refresh = Command("刷新资源", "arrows-clockwise", ReloadAsync); refresh.Content = new PhosphorIcon("arrows-clockwise") { Width = 14, Height = 14 }; refresh.Width = 28; refresh.Padding = new Thickness(0); refresh.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(refresh, 2); toolbar.Children.Add(refresh);
        var bar = new Border { Child = toolbar, Background = Brushes.White, BorderBrush = Brush("#E2E6EC"), BorderThickness = new Thickness(0, 0, 0, 1) }; Grid.SetRow(bar, 1); Children.Add(bar);
        var body = new Grid(); body.Children.Add(new ScrollViewer { Content = cards }); body.Children.Add(empty); Grid.SetRow(body, 2); Children.Add(body);
        SizeChanged += (_, _) => ResizeCards(); Render();
    }
    public async Task SelectKindAsync(WMResourceKind selected)
    {
        if (busy || disposed) return; if (kind != selected) items = []; kind = selected; await ReloadAsync();
    }
    public async Task ReloadAsync()
    {
        if (disposed) return;
        reload?.Cancel(); reload?.Dispose(); reload = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = reload.Token; var loadVersion = ++version; var selected = kind; loading = true; Render();
        try
        {
            var loaded = await resources.ListAsync(selected, token); token.ThrowIfCancellationRequested();
            if (loadVersion != version || disposed) return;
            items = loaded; ClearStaleBitmaps();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!disposed && loadVersion == version) Report(ex.Message, true); }
        finally { if (!disposed && loadVersion == version) { loading = false; Render(); } }
    }
    public void ResetPreviewCache()
    {
        if (disposed) return; version++; reload?.Cancel(); cards.Children.Clear(); items = [];
        foreach (var value in bitmaps.Values) value.Bitmap.Dispose(); bitmaps.Clear();
    }
    private async Task ImportAsync()
    {
        if (busy || disposed || TopLevel.GetTopLevel(this) is not { } top) return;
        var selected = kind;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = selected == WMResourceKind.Logo ? "导入图标" : "导入字体", FileTypeFilter = [new FilePickerFileType(selected == WMResourceKind.Logo ? "PNG / JPEG" : "TTF / OTF") { Patterns = selected == WMResourceKind.Logo ? ["*.png", "*.jpg", "*.jpeg"] : ["*.ttf", "*.otf"] }] });
        if (files.FirstOrDefault() is not { } file || disposed) return;
        busy = true; Render();
        try
        {
            await using var stream = await file.OpenReadAsync();
            if (stream.CanSeek && stream.Length > 32 * 1024 * 1024) { Report("资源文件不能超过 32 MB。", true); return; }
            var result = await resources.ImportAsync(selected, file.Name, stream, lifetime.Token); await CompleteMutationAsync(result);
        }
        finally { busy = false; if (!disposed) Render(); }
    }
    private async Task DeleteAsync(WMResourceItem item)
    {
        if (busy || disposed) return;
        busy = true; Render();
        try
        {
            if (!await confirm("删除资源", $"确定删除“{item.Name}”吗？使用该资源的旧模板可能无法完整显示。") || disposed) return;
            await CompleteMutationAsync(await resources.DeleteAsync(item.Kind, item.Id, lifetime.Token));
        }
        finally { busy = false; if (!disposed) Render(); }
    }
    private async Task DownloadAsync(WMResourceItem item)
    {
        if (busy || disposed) return; busy = true; Render();
        try { await CompleteMutationAsync(await resources.DownloadFontAsync(item.Name, lifetime.Token)); }
        finally { busy = false; if (!disposed) Render(); }
    }
    private async Task CompleteMutationAsync(WMResourceResult result)
    {
        Report(result.Message, !result.Succeeded);
        if (!result.Succeeded || disposed) return;
        await ReloadAsync(); if (AssetsChanged is not null) await AssetsChanged();
    }
    private void Render()
    {
        if (disposed) return; cards.Children.Clear();
        var importLabel = kind == WMResourceKind.Logo ? "导入图标" : "导入字体";
        if (import.Content is StackPanel importBody && importBody.Children.OfType<TextBlock>().LastOrDefault() is { } importText) importText.Text = importLabel;
        AutomationProperties.SetName(import, importLabel);
        import.IsEnabled = logos.IsEnabled = fonts.IsEnabled = !busy; refresh.IsEnabled = !busy && !loading;
        logos.Background = kind == WMResourceKind.Logo ? Brushes.White : Brushes.Transparent; fonts.Background = kind == WMResourceKind.Font ? Brushes.White : Brushes.Transparent;
        logos.Foreground = Brush(kind == WMResourceKind.Logo ? "#1769D2" : "#6F7B8D"); fonts.Foreground = Brush(kind == WMResourceKind.Font ? "#1769D2" : "#6F7B8D");
        var installed = items.Count(item => item.Installed); summary.Text = kind == WMResourceKind.Logo ? $"本地 {installed} 个图标 · 支持 PNG、JPEG" : $"本地 {installed} 款 · 云端 {items.Count - installed} 款";
        empty.IsVisible = loading || items.Count == 0; empty.Children.Clear();
        if (empty.IsVisible)
        {
            var emptyCopy = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var symbol = new PhosphorIcon(loading ? "arrows-clockwise" : kind == WMResourceKind.Logo ? "image-square" : "text-aa") { Width = loading ? 28 : 44, Height = loading ? 28 : 44, HorizontalAlignment = HorizontalAlignment.Center };
            global::Avalonia.Controls.Documents.TextElement.SetForeground(symbol, Brush("#8792A2")); emptyCopy.Children.Add(symbol);
            emptyCopy.Children.Add(new TextBlock { Text = loading ? "正在加载资源" : kind == WMResourceKind.Logo ? "还没有个人图标" : "还没有可用字体", FontSize = loading ? 11 : 14, Foreground = Brush("#526174"), HorizontalAlignment = HorizontalAlignment.Center });
            if (!loading) emptyCopy.Children.Add(Label("使用右上角导入按钮添加本地资源。", 11, "#8792A2")); empty.Children.Add(emptyCopy);
        }
        if (loading) return;
        foreach (var item in items)
        {
            var content = new StackPanel(); var picture = new Border { Background = Brush("#EEF1F5"), ClipToBounds = true };
            global::Avalonia.Controls.Documents.TextElement.SetForeground(picture, Brush("#98A2B3"));
            if (GetBitmap(item) is { } bitmap) picture.Child = new Image { Source = bitmap, Stretch = Stretch.Uniform };
            else picture.Child = new PhosphorIcon(kind == WMResourceKind.Logo ? "image" : "text-aa") { Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (selectionMode)
            {
                var choose = new Button { Content = picture, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, Classes = { "tool" } };
                AutomationProperties.SetName(choose, "选择图片 " + item.Name); choose.Click += (_, _) => { if (!busy && !disposed) Selected?.Invoke(item); }; content.Children.Add(choose);
            }
            else content.Children.Add(picture);
            var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
            var copy = new StackPanel { Spacing = 2, Margin = new Thickness(10, 9) }; copy.Children.Add(new TextBlock { Text = Path.GetFileNameWithoutExtension(item.Name), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis }); copy.Children.Add(Label(item.Installed ? "本地可用" : "云端字体", 9, "#8B96A5")); footer.Children.Add(copy);
            var action = Command(selectionMode ? "选择资源 " + item.Name : item.Installed ? "删除资源 " + item.Name : "下载字体 " + item.Name,
                selectionMode ? "check" : item.Installed ? "trash" : "download-simple", () => { if (selectionMode) { Selected?.Invoke(item); return Task.CompletedTask; } return item.Installed ? DeleteAsync(item) : DownloadAsync(item); }); action.IsEnabled = !busy; action.Margin = new Thickness(0, 0, 6, 0); action.VerticalAlignment = VerticalAlignment.Center; action.Height = 28; action.MinHeight = 28; action.FontSize = 10;
            if (selectionMode) { action.Content = "选择"; action.Background = Brush("#EDF4FD"); action.Foreground = Brush("#1769D2"); }
            else if (item.Installed) { action.Content = new PhosphorIcon("trash") { Width = 14, Height = 14 }; action.Width = 28; action.Padding = new Thickness(0); action.Foreground = Brush("#A84B3D"); }
            else { action.Content = "下载"; action.Background = Brush("#EDF4FD"); action.Foreground = Brush("#1769D2"); }
            Grid.SetColumn(action, 1); footer.Children.Add(action); content.Children.Add(footer);
            cards.Children.Add(new Border { Child = content, Tag = picture, Background = Brushes.White, BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Margin = new Thickness(7), ClipToBounds = true });
        }
        ResizeCards();
    }
    private Bitmap? GetBitmap(WMResourceItem item)
    {
        var key = item.Kind + ":" + item.Id;
        if (string.IsNullOrWhiteSpace(item.PreviewUrl)) return null;
        if (bitmaps.TryGetValue(key, out var existing) && existing.Source == item.PreviewUrl) return existing.Bitmap;
        try
        {
            if (!item.PreviewUrl.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) return null;
            var comma = item.PreviewUrl.IndexOf(','); if (comma < 0) return null;
            using var stream = new MemoryStream(Convert.FromBase64String(item.PreviewUrl[(comma + 1)..])); var bitmap = Bitmap.DecodeToWidth(stream, kind == WMResourceKind.Logo ? 240 : 360);
            if (bitmaps.Remove(key, out var old)) old.Bitmap.Dispose(); bitmaps[key] = (item.PreviewUrl, bitmap); return bitmap;
        }
        catch { return null; }
    }
    private void ClearStaleBitmaps()
    {
        var current = items.ToDictionary(item => item.Kind + ":" + item.Id, item => item.PreviewUrl, StringComparer.Ordinal);
        foreach (var (key, value) in bitmaps.ToArray()) if (!current.TryGetValue(key, out var url) || url != value.Source) { bitmaps.Remove(key); value.Bitmap.Dispose(); }
    }
    private void ResizeCards()
    {
        var columns = kind == WMResourceKind.Font ? Bounds.Width <= 1200 ? 2 : 3 : Bounds.Width <= 920 ? 4 : Bounds.Width <= 1200 ? 5 : 6;
        var width = Math.Max(kind == WMResourceKind.Font ? 210 : 105, (Bounds.Width - 34) / columns - 14);
        foreach (var card in cards.Children.OfType<Border>()) { card.Width = width; if (card.Tag is Border photo) photo.Height = (width - 2) / (kind == WMResourceKind.Font ? 4 : 1); }
    }
    private Button Command(string label, string icon, Func<Task> action)
    {
        var body = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center }; body.Children.Add(new PhosphorIcon(icon) { Width = 14, Height = 14 }); body.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = body, FontSize = 11, Height = 34, VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, Classes = { "color-action" }, Background = Brushes.Transparent }; AutomationProperties.SetName(button, label);
        button.Click += async (_, _) => { if (disposed) return; try { await action(); } catch (OperationCanceledException) when (disposed) { } catch (Exception ex) { Report(ex.Message, true); } }; return button;
    }
    private void Report(string message, bool error = false) { if (!disposed) Notice?.Invoke(message, error); }
    private static TextBlock Label(string text, double size, string color) => new() { Text = text, FontSize = size, Foreground = Brush(color) };
    private static IBrush Brush(string color) => new SolidColorBrush(global::Avalonia.Media.Color.Parse(color));
    public void Dispose()
    {
        if (disposed) return; disposed = true; version++; reload?.Cancel(); reload?.Dispose(); lifetime.Cancel(); lifetime.Dispose();
        cards.Children.Clear(); foreach (var value in bitmaps.Values) value.Bitmap.Dispose(); bitmaps.Clear();
    }
}
