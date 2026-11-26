using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>Native icon/font management; persistence and font preview generation remain shared.</summary>
public sealed partial class ResourceLibraryControls : Grid, IDisposable, IAsyncDisposable
{
    private readonly NativeResourceLibrarySession session;
    private readonly Func<string, string, Task<bool>> confirm;
    private readonly Panel cards;
    private readonly TextBlock summary;
    private readonly Grid empty = new() { MinHeight = 360, Margin = new Thickness(24, 20, 24, 28), VerticalAlignment = VerticalAlignment.Top };
    private readonly Button import;
    private readonly Button logos;
    private readonly Button fonts;
    private readonly Button refresh;
    private readonly Dictionary<string, (string Source, Bitmap Bitmap)> bitmaps = new(StringComparer.Ordinal);
    private IReadOnlyList<WMResourceItem>? presentedItems;
    private IReadOnlyList<WMResourceItem> items => session.Items;
    private WMResourceKind kind => session.Kind;
    private bool busy => session.IsBusy;
    private bool loading => session.IsLoading;
    private bool disposed;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    private readonly bool selectionMode;
    public event Action<WMResourceItem>? Selected;
    public event Action<string, bool>? Notice;
    public event Func<WMResourceKind, Task>? AssetsChanged;

    public ResourceLibraryControls(IWMResourceLibraryService resources, Func<string, string, Task<bool>> confirm, bool selectionMode = false)
    {
        session = new(resources); session.Changed += SessionChanged; session.Notice += Report; session.AssetsChanged += NotifyAssetsChanged; this.confirm = confirm; this.selectionMode = selectionMode;
        summary = selectionMode
            ? new TextBlock { FontSize = 10, Foreground = Brushes.SlateGray, VerticalAlignment = VerticalAlignment.Center }
            : new NativeCssTextBlock { FontSize = 10, LineHeight = 15, Foreground = Brush("#8792A3"), VerticalAlignment = VerticalAlignment.Center };
        cards = selectionMode
            ? new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(17, 13, 17, 21) }
            : new Grid { RowSpacing = 14, ColumnSpacing = 14 };
        Background = Brush("#F7F8FA"); RowDefinitions = new RowDefinitions("Auto,48,*");
        (import, logos, fonts, refresh) = selectionMode ? BuildPicker() : BuildManagementPage();
        SizeChanged += (_, _) => ResizeCards(); Render();
    }

    private (Button Import, Button Logos, Button Fonts, Button Refresh) BuildPicker()
    {
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(26, 22, 26, 18), ColumnSpacing = 16 };
        var copy = new StackPanel { Spacing = 5 }; copy.Children.Add(Label("ASSETS", 9, "#8B96A6")); copy.Children.Add(new TextBlock { Text = "选择图片资源", FontSize = 21, FontWeight = FontWeight.SemiBold }); copy.Children.Add(Label("选择个人图标，或导入本地 PNG、JPEG 图片。", 11, "#778397")); heading.Children.Add(copy);
        var importButton = Command("导入图标", "file-arrow-down", ImportAsync); importButton.Foreground = Brushes.White; importButton.Background = Brush("#1769D2"); importButton.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(importButton, 1); heading.Children.Add(importButton);
        Children.Add(new Border { Child = heading, Background = Brushes.White, BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(0, 0, 0, 1) });
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 14, Margin = new Thickness(24, 0) };
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 }; var logoButton = Command("个人图标", "image", () => SelectKindAsync(WMResourceKind.Logo)); var fontButton = Command("字体库", "text-aa", () => SelectKindAsync(WMResourceKind.Font)); tabs.Children.Add(logoButton); tabs.Children.Add(fontButton);
        toolbar.Children.Add(new Border { Child = tabs, Background = Brush("#EEF1F5"), CornerRadius = new CornerRadius(7), Padding = new Thickness(3), VerticalAlignment = VerticalAlignment.Center });
        fontButton.IsVisible = false;
        Grid.SetColumn(summary, 1); toolbar.Children.Add(summary); var refreshButton = Command("刷新资源", "arrows-clockwise", ReloadAsync); refreshButton.Content = new PhosphorIcon("arrows-clockwise") { Width = 14, Height = 14 }; refreshButton.Width = 28; refreshButton.Padding = new Thickness(0); refreshButton.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(refreshButton, 2); toolbar.Children.Add(refreshButton);
        var bar = new Border { Child = toolbar, Background = Brushes.White, BorderBrush = Brush("#E2E6EC"), BorderThickness = new Thickness(0, 0, 0, 1) }; Grid.SetRow(bar, 1); Children.Add(bar);
        var body = new Grid(); body.Children.Add(new ScrollViewer { Content = cards }); body.Children.Add(empty); Grid.SetRow(body, 2); Children.Add(body);
        return (importButton, logoButton, fontButton, refreshButton);
    }
    public Task SelectKindAsync(WMResourceKind selected) => session.SelectKindAsync(selected);
    public Task ReloadAsync() => session.ReloadAsync();
    public Task ActivateAsync() => session.ActivateAsync();
    public void Deactivate() { spinnerTimer?.Stop(); session.Deactivate(); }
    public void ResetPreviewCache()
    {
        if (disposed) return;
        ReleaseStaleBitmaps(all: true); cards.Children.Clear(); presentedItems = null; session.Reset();
    }
    private Task ImportAsync() => session.ImportAsync((kind, token) => TopLevel.GetTopLevel(this) is { } top ? NativeResourceImport.PickAsync(top, kind, token) : Task.FromResult<NativeResourceImportFile?>(null));
    private Task DeleteAsync(WMResourceItem item) => session.DeleteAsync(item, (title, message, _) => confirm(title, message));
    private Task DownloadAsync(WMResourceItem item) => session.DownloadAsync(item);
    private Task NotifyAssetsChanged() => !disposed && AssetsChanged is { } changed ? changed(kind) : Task.CompletedTask;
    private void SessionChanged()
    {
        if (disposed) return;
        if (!global::Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) { global::Avalonia.Threading.Dispatcher.UIThread.Post(SessionChanged); return; }
        Render();
    }
    private void Render()
    {
        if (disposed) return;
        var importLabel = kind == WMResourceKind.Logo ? "导入图标" : "导入字体";
        if (import.Content is StackPanel importBody && importBody.Children.OfType<TextBlock>().LastOrDefault() is { } importText) importText.Text = importLabel;
        AutomationProperties.SetName(import, importLabel);
        import.IsEnabled = logos.IsEnabled = fonts.IsEnabled = !busy; refresh.IsEnabled = !busy && (!selectionMode || !loading);
        if (selectionMode)
        {
            logos.Background = Brushes.White; logos.Foreground = Brush("#1769D2");
        }
        else
        {
            logos.Classes.Set("selected", kind == WMResourceKind.Logo);
            fonts.Classes.Set("selected", kind == WMResourceKind.Font);
        }
        var installed = items.Count(item => item.Installed); summary.Text = kind == WMResourceKind.Logo ? $"本地 {installed} 个图标 · 支持 PNG、JPEG" : $"本地 {installed} 款 · 云端 {items.Count - installed} 款";
        UpdateEmptyState();
        cards.IsVisible = !loading && items.Count > 0;
        if (presentedItems is null || !presentedItems.SequenceEqual(items))
        {
            ReleaseStaleBitmaps(); cards.Children.Clear();
            foreach (var item in items) cards.Children.Add(selectionMode ? CreatePickerCard(item) : CreateManagementCard(item));
            presentedItems = items.ToArray();
            ResizeCards();
        }
        cards.IsEnabled = !busy;
    }

    private Border CreatePickerCard(WMResourceItem item)
    {
        void Select() { if (!busy && !disposed && items.Contains(item)) Selected?.Invoke(item); }
        var picture = CreatePreview(item);
        var content = new StackPanel();
        var choose = new Button { Content = picture, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Classes = { "tool" } };
        AutomationProperties.SetName(choose, "选择图片 " + item.Name); choose.Click += (_, _) => Select(); content.Children.Add(choose);
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
        var copy = ResourceCopy(item); footer.Children.Add(copy);
        var action = Command("选择资源 " + item.Name, "check", () => { Select(); return Task.CompletedTask; });
        action.Margin = new Thickness(0, 0, 6, 0); action.VerticalAlignment = VerticalAlignment.Center; action.Height = 28; action.MinHeight = 28; action.FontSize = 10;
        action.Content = "选择"; action.Background = Brush("#EDF4FD"); action.Foreground = Brush("#1769D2");
        Grid.SetColumn(action, 1); footer.Children.Add(action); content.Children.Add(footer);
        var card = FrameCard(content, new Thickness(7)); card.Tag = picture;
        return card;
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
            using var stream = new MemoryStream(Convert.FromBase64String(item.PreviewUrl[(comma + 1)..])); var bitmap = Bitmap.DecodeToWidth(stream, item.Kind == WMResourceKind.Logo ? 240 : 360);
            if (bitmaps.Remove(key, out var old)) old.Bitmap.Dispose(); bitmaps[key] = (item.PreviewUrl, bitmap); return bitmap;
        }
        catch { return null; }
    }
    private void ReleaseStaleBitmaps(bool all = false)
    {
        var current = items.ToDictionary(item => item.Kind + ":" + item.Id, item => item.PreviewUrl, StringComparer.Ordinal);
        var retired = bitmaps.Where(pair => all || !current.TryGetValue(pair.Key, out var url) || url != pair.Value.Source).ToArray();
        if (retired.Length == 0) return;
        var images = retired.Select(pair => pair.Value.Bitmap).ToHashSet();
        // The compositor can still read attached previews until their source is detached.
        foreach (var image in cards.GetVisualDescendants().OfType<Image>())
            if (image.Source is Bitmap bitmap && images.Contains(bitmap)) image.Source = null;
        foreach (var (key, value) in retired) { bitmaps.Remove(key); value.Bitmap.Dispose(); }
    }
    private void ResizeCards()
    {
        if (cards is Grid grid) { ArrangeManagementCards(grid); return; }
        var columns = kind == WMResourceKind.Font ? Bounds.Width <= 1200 ? 2 : 3 : Bounds.Width <= 920 ? 4 : Bounds.Width <= 1200 ? 5 : 6;
        var width = Math.Max(kind == WMResourceKind.Font ? 210 : 105, (Bounds.Width - 34) / columns - 14);
        foreach (var card in cards.Children.OfType<Border>()) { card.Width = width; if (card.Tag is Border photo) photo.Height = (width - 2) / (kind == WMResourceKind.Font ? 4 : 1); }
    }
    private Button Command(string label, string icon, Func<Task> action)
    {
        var body = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center }; body.Children.Add(new PhosphorIcon(icon) { Width = 14, Height = 14 }); body.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = body, FontSize = 11, Height = 34, VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, Classes = { "color-action" }, Background = Brushes.Transparent };
        return ConnectCommand(button, label, action);
    }

    private Button ConnectCommand(Button button, string label, Func<Task> action)
    {
        AutomationProperties.SetName(button, label);
        button.Click += async (_, _) =>
        {
            if (disposed) return;
            try { await action(); }
            catch (OperationCanceledException) when (disposed) { }
            catch (Exception ex) { Report(ex.Message, true); }
        };
        return button;
    }
    private void Report(string message, bool error = false) { if (!disposed) Notice?.Invoke(message, error); }
    private static TextBlock Label(string text, double size, string color) => new() { Text = text, FontSize = size, Foreground = Brush(color) };
    private static IBrush Brush(string color) => new SolidColorBrush(global::Avalonia.Media.Color.Parse(color));
    public void Dispose()
    {
        if (disposed) return; disposed = true; session.Changed -= SessionChanged; session.Notice -= Report; session.AssetsChanged -= NotifyAssetsChanged;
        spinnerTimer?.Stop(); ReleaseStaleBitmaps(all: true); cards.Children.Clear(); PendingDisposal = session.DisposeAsync().AsTask();
    }
    public async ValueTask DisposeAsync() { Dispose(); await PendingDisposal; }
}
