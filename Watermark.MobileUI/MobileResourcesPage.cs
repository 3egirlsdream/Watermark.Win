using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Watermark.Avalonia;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>The original mobile resource manager, sharing commands, storage and bounded preview decoding.</summary>
public sealed class MobileResourcesPage : UserControl, IMobileNavigationGuard, IMobileSafeAreaAware, IMobileAsyncPage
{

    private readonly NativeResourceLibrarySession session;
    private readonly MobilePageNavigator shell;
    private readonly Func<WMResourceKind, CancellationToken, Task<NativeResourceImportFile?>> picker;
    private readonly CancellationTokenSource lifetime = new();
    private readonly NativeMarketImageCache logoImages, fontImages;
    private readonly HashSet<Task> imageTasks = [];
    private readonly List<Preview> previews = [];
    private readonly List<Button> actions = [];
    private readonly Grid page = new() { RowDefinitions = new("Auto,Auto,Auto,*") };
    private readonly Border frame = new() { MaxWidth = 1120, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Grid header = new() { ColumnDefinitions = new("46,*"), ColumnSpacing = 12 };
    private readonly Grid tabs = new() { ColumnDefinitions = new("*,*"), ColumnSpacing = 4 };
    private readonly Grid overview = new() { ColumnDefinitions = new("44,*,Auto"), ColumnSpacing = 12 };
    private readonly Grid body = new() { MinHeight = 300 }, cards = new() { ColumnSpacing = 12, RowSpacing = 12, VerticalAlignment = VerticalAlignment.Top };
    private readonly Border overviewFrame, overviewIcon = new() { Width = 44, Height = 44, CornerRadius = new(12), Background = MobileVisuals.Brush("#EEF4FD") };
    private readonly TextBlock heading = MobileVisuals.Text("图标与字体", 28, weight: FontWeight.Bold), overviewTitle = MobileVisuals.Text("我的图标", 14.72, weight: FontWeight.Bold), summary = MobileVisuals.Text("", 11.52, MobileVisuals.Muted);
    private readonly Button back, logos, fonts, import;
    private readonly ScrollViewer scroll;
    private MobileConfirmation? confirmation;
    private IReadOnlyList<WMResourceItem>? renderedItems;
    private WMResourceKind renderedKind;
    private string? renderedError;
    private Thickness safe;
    private bool disposed, renderedLoading, imagesQueued;
    private long cardVersion;
    public WMResourceKind Kind => session.Kind;
    public bool IsBusy => session.IsBusy;
    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public Task PendingAction { get; private set; } = Task.CompletedTask;
    public Task PendingImages { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public event Action<string, bool>? Notice;
    public event Func<Task>? AssetsChanged;
    private bool Current => !disposed && ReferenceEquals(shell.CurrentPage, this);
    private sealed class Preview(Border owner, Image image, Control fallback, string url)
    { public Border Owner = owner; public Image Image = image; public Control Fallback = fallback; public string Url = url; public bool Requested; public long Version; }

    public MobileResourcesPage(IWMResourceLibraryService resources, MobilePageNavigator shell,
        Func<WMResourceKind, CancellationToken, Task<NativeResourceImportFile?>>? picker = null,
        Func<string, CancellationToken, Task<Bitmap?>>? previewLoader = null)
    {
        this.shell = shell; session = new(resources); this.picker = picker ?? PickAsync; Focusable = true; MobileVisuals.BindToken(this, BackgroundProperty, "WindowBackgroundBrush");
        TopLevel.SetAutoSafeAreaPadding(this, false);
        logoImages = new(previewLoader, NativeResourceImport.MaximumBytes, 240, 96); fontImages = new(previewLoader, NativeResourceImport.MaximumBytes, 520, 96);
        var backCircle = Gallery.MobileGalleryUi.FrostedSurface(
            MobileVisuals.Icon("caret-left", 19),
            new CornerRadius(19),
            Watermark.Avalonia.Controls.FrostedGlassTone.Button,
            Watermark.Avalonia.Controls.FrostedShadowLevel.Button,
            liveBlur: false,
            blurSigma: 14);
        backCircle.Width = 38;
        backCircle.Height = 38;
        back = MobileMotion.CapsuleButton(MobileVisuals.Button("返回上一页", backCircle)); back.Width = back.Height = back.MinHeight = 46; back.Padding = new(0); back.ClipToBounds = false; back.VerticalAlignment = VerticalAlignment.Center; back.Click += async (_, _) => await shell.BackAsync(); header.Children.Add(back);
        var title = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center }; title.Children.Add(MobileVisuals.Text("素材资源", 11.5, MobileVisuals.PrimaryText, FontWeight.SemiBold)); title.Children.Add(heading); Grid.SetColumn(title, 1); header.Children.Add(title); page.Children.Add(header);
        logos = Tab("个人图标", "image", WMResourceKind.Logo); fonts = Tab("字体库", "text-aa", WMResourceKind.Font); tabs.Children.Add(TabSurface(logos)); var fontSurface = TabSurface(fonts); Grid.SetColumn(fontSurface, 1); tabs.Children.Add(fontSurface);
        var tabFrame = new Border { Child = tabs, Padding = new(3), CornerRadius = new(11), Margin = new(0, 0, 0, 14) }; MobileVisuals.BindToken(tabFrame, Border.BackgroundProperty, "SurfaceMutedBrush"); Grid.SetRow(tabFrame, 1); page.Children.Add(tabFrame);
        overview.Children.Add(overviewIcon); var copy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center }; summary.TextWrapping = TextWrapping.Wrap; summary.LineHeight = 17; copy.Children.Add(overviewTitle); copy.Children.Add(summary); Grid.SetColumn(copy, 1); overview.Children.Add(copy);
        import = Action("导入资源", "file-arrow-down", "导入", MobileVisuals.CtaDark, Brushes.White, 13.5); import.VerticalAlignment = VerticalAlignment.Center; import.MinHeight = 44; import.Height = 44; import.MinWidth = 84; import.Padding = new(14, 0); import.CornerRadius = new(22); import.Click += (_, _) => PendingAction = ImportAsync(); Grid.SetColumn(import, 2); overview.Children.Add(import);
        overviewFrame = MobileApplicationForms.Card(overview, 16); overviewFrame.Padding = new(14); overviewFrame.Margin = new(0, 0, 0, 16); Grid.SetRow(overviewFrame, 2); page.Children.Add(overviewFrame);
        Grid.SetRow(body, 3); page.Children.Add(body); frame.Child = page;
        scroll = MobileScrollPhysics.Attach(new ScrollViewer { Content = frame, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden }); Content = scroll;
        scroll.ScrollChanged += (_, _) => QueueImages(); SizeChanged += (_, _) => Resize(); session.Changed += SessionChanged; session.Notice += Report; session.AssetsChanged += NotifyAssetsChanged;
        AttachedToVisualTree += (_, _) => { Resize(); PendingLoad = session.ActivateAsync(); };
        DetachedFromVisualTree += (_, _) => { session.Deactivate(); ClearSources(); logoImages.SetVisibleUrls([]); fontImages.SetVisibleUrls([]); };
        Refresh();
    }
    private Task<NativeResourceImportFile?> PickAsync(WMResourceKind kind, CancellationToken token) => TopLevel.GetTopLevel(this) is { } owner ? NativeResourceImport.PickAsync(owner, kind, token) : Task.FromResult<NativeResourceImportFile?>(null);
    public Task SelectKindAsync(WMResourceKind kind) => Current ? session.SelectKindAsync(kind) : Task.CompletedTask;
    public Task ReloadAsync() => Current ? session.ReloadAsync() : Task.CompletedTask;
    public Task ImportAsync() => Current ? session.ImportAsync(picker) : Task.CompletedTask;
    public Task DownloadAsync(WMResourceItem item) => Current ? session.DownloadAsync(item) : Task.CompletedTask;
    public Task DeleteAsync(WMResourceItem item) => Current ? session.DeleteAsync(item, ConfirmAsync) : Task.CompletedTask;
    public Task<bool> CanLeaveAsync() => Task.FromResult(!IsBusy);
    private async Task<bool> ConfirmAsync(string title, string message, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); using var owned = MobileApplicationForms.Confirm(shell, title, message, "删除"); confirmation = owned;
        using var registration = token.Register(() => Dispatcher.UIThread.Post(owned.Dispose));
        try { return await owned.Result; } finally { if (ReferenceEquals(confirmation, owned)) confirmation = null; }
    }
    private Task NotifyAssetsChanged() => !disposed && AssetsChanged is { } changed ? changed() : Task.CompletedTask;
    private void Report(string message, bool error) { if (!disposed) { shell.ShowToast(message, error); Notice?.Invoke(message, error); } }
    private void SessionChanged()
    {
        if (disposed) return;
        if (Dispatcher.UIThread.CheckAccess()) Refresh(); else Dispatcher.UIThread.Post(() => { if (!disposed) Refresh(); });
    }
    private void Refresh()
    {
        if (disposed) return; back.IsEnabled = logos.IsEnabled = fonts.IsEnabled = import.IsEnabled = !IsBusy; foreach (var action in actions) action.IsEnabled = !IsBusy;
        foreach (var (kind, button) in new[] { (WMResourceKind.Logo, logos), (WMResourceKind.Font, fonts) })
        {
            var active = kind == Kind; var color = active ? MobileVisuals.PrimaryText : MobileVisuals.Muted;
            if (active) MobileVisuals.BindToken(button, TemplatedControl.BackgroundProperty, "SurfaceBrush");
            else button.Background = Brushes.Transparent;
            if (button.Parent is Border surface) surface.BoxShadow = active ? Gallery.MobileGalleryUi.AppleSegmentShadow : default;
            if (button.Content is StackPanel row) foreach (var child in row.Children) { if (child is TextBlock label) label.Foreground = color; else global::Avalonia.Controls.Documents.TextElement.SetForeground(child, color); }
            AutomationProperties.SetHelpText(button, active ? "当前资源类型" : "切换资源类型");
        }
        overviewTitle.Text = Kind == WMResourceKind.Logo ? "我的图标" : "我的字体"; summary.Text = session.Summary; overviewIcon.Child = MobileVisuals.Icon(Kind == WMResourceKind.Logo ? "shapes" : "text-t", 24, MobileVisuals.PrimaryText);
        if (!ReferenceEquals(renderedItems, session.Items) || renderedKind != Kind || renderedLoading != session.IsLoading || renderedError != session.LoadError)
        {
            renderedItems = session.Items; renderedKind = Kind; renderedLoading = session.IsLoading; renderedError = session.LoadError; BuildBody();
        }
        Resize(); MobileApplicationForms.RestoreFocus(this, shell, lifetime.Token);
    }
    private void BuildBody()
    {
        cardVersion++; ClearSources(); previews.Clear(); actions.Clear(); body.Children.Clear(); cards.Children.Clear(); logoImages.SetVisibleUrls([]); fontImages.SetVisibleUrls([]);
        if (session.IsLoading || session.Items.Count == 0)
        {
            var state = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
            if (session.IsLoading)
            {
                state.Children.Add(new global::Avalonia.Controls.Shapes.Path { Width = 30, Height = 30, Data = Geometry.Parse("M 15,1.5 A 13.5,13.5 0 1 1 1.5,15"), Stroke = MobileVisuals.Primary, StrokeThickness = 3, StrokeLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = new RotateTransform(), Classes = { "diagnostic-spinner" } }); state.Children.Add(Copy("正在加载资源…", 14, centered: true));
            }
            else
            {
                state.Children.Add(new Border { Child = MobileVisuals.Icon(Kind == WMResourceKind.Logo ? "image-square" : "text-aa", 34, MobileVisuals.PrimaryText), Width = 72, Height = 72, CornerRadius = new(18), Background = MobileVisuals.PrimarySoft, Margin = new(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Center });
                state.Children.Add(Copy(session.LoadError is null ? Kind == WMResourceKind.Logo ? "还没有个人图标" : "还没有可用字体" : "资源暂不可用", 16, MobileVisuals.Ink, FontWeight.Bold, true));
                var detail = Copy(session.LoadError is null ? Kind == WMResourceKind.Logo ? "导入常用标志，设计模板时可以直接使用。" : "导入本地字体，已下载字体也会自动显示在这里。" : "请重新加载资源，或稍后再试。", 13.12, centered: true); detail.LineHeight = 20.336; detail.MaxWidth = 320; state.Children.Add(detail);
                if (session.LoadError is not null) { var retry = MobileApplicationForms.Action("重新加载资源", "重新加载", foreground: MobileVisuals.PrimaryText); retry.HorizontalAlignment = HorizontalAlignment.Center; retry.Click += (_, _) => PendingLoad = ReloadAsync(); state.Children.Add(retry); }
            }
            body.Children.Add(new Border { Child = state, MinHeight = 280, Padding = new(20, 34, 20, 80) }); return;
        }
        var version = cardVersion;
        foreach (var item in session.Items)
        {
            var font = item.Kind == WMResourceKind.Font; var grid = new Grid { ColumnDefinitions = new(font ? "*,Auto" : "62,*,Auto"), RowDefinitions = new(font ? "82,Auto" : "Auto"), ColumnSpacing = 11, RowSpacing = 11 };
            var fallback = MobileVisuals.Icon(font ? "text-aa" : "image", 32, MobileVisuals.Muted); var image = new Image { Stretch = font ? Stretch.UniformToFill : Stretch.Uniform }; AutomationProperties.SetAutomationId(image, "resource-preview-" + item.Id); var preview = new Grid(); preview.Children.Add(fallback); preview.Children.Add(image);
            var picture = new Border { Child = preview, Height = font ? 82 : 62, Width = font ? double.NaN : 62, ClipToBounds = true, CornerRadius = new(font ? 11 : 12), Background = MobileVisuals.Brush("#F6F7F9"), BorderThickness = new(0) }; if (font) Grid.SetColumnSpan(picture, 2); grid.Children.Add(picture);
            if (!string.IsNullOrWhiteSpace(item.PreviewUrl)) previews.Add(new(picture, image, fallback, item.PreviewUrl));
            var meta = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center }; var name = Copy(Path.GetFileNameWithoutExtension(item.Name), 16, MobileVisuals.Ink, FontWeight.Bold); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis; ToolTip.SetTip(name, item.Name); meta.Children.Add(name); meta.Children.Add(Copy(item.Installed ? "本地可用" : "云端字体", 11.52)); Grid.SetColumn(meta, font ? 0 : 1); Grid.SetRow(meta, font ? 1 : 0); grid.Children.Add(meta);
            var download = font && !item.Installed;
            var action = MobileApplicationForms.Action((download ? "下载字体 " : "删除资源 ") + item.Name, download ? "下载" : "", download ? MobileVisuals.PrimarySoft : MobileVisuals.RedSoft, download ? MobileVisuals.PrimaryText : MobileVisuals.Red);
            if (download) { if (action.Content is TextBlock text) { text.FontSize = 12.16; text.FontWeight = FontWeight.Bold; } } else action.Content = MobileVisuals.Icon("trash", 24, MobileVisuals.Brush("#BD3B3B"));
            action.MinHeight = 44; action.MinWidth = 50; action.Padding = new(download ? 12 : 0, 0); action.CornerRadius = new(11); action.VerticalAlignment = VerticalAlignment.Center; action.IsEnabled = !IsBusy; action.Click += (_, _) => { if (Current && version == cardVersion) PendingAction = download ? DownloadAsync(item) : DeleteAsync(item); }; actions.Add(action); Grid.SetColumn(action, font ? 1 : 2); Grid.SetRow(action, font ? 1 : 0); grid.Children.Add(action);
            cards.Children.Add(new Border { Child = grid, Padding = new(11), Background = Brushes.White, BorderThickness = new(0), CornerRadius = new(16), BoxShadow = Gallery.MobileGalleryUi.AppleCardShadow });
        }
        body.Children.Add(cards); ArrangeCards(); QueueImages();
    }
    private void ClearSources()
    { foreach (var preview in previews) { preview.Image.Source = null; preview.Fallback.IsVisible = true; preview.Requested = false; preview.Version++; } }
    private void QueueImages()
    {
        if (disposed || imagesQueued) return; imagesQueued = true;
        Dispatcher.UIThread.Post(() => { imagesQueued = false; if (!disposed) LoadVisibleImages(); }, DispatcherPriority.Loaded);
    }
    private void LoadVisibleImages()
    {
        var visible = new List<Preview>();
        foreach (var preview in previews)
        {
            var point = preview.Owner.TranslatePoint(default, scroll);
            if (Current && point is { } position && preview.Owner.Bounds.Height > 0 && position.Y + preview.Owner.Bounds.Height >= -80 && position.Y <= scroll.Bounds.Height + 80) visible.Add(preview);
            else { preview.Image.Source = null; preview.Fallback.IsVisible = true; preview.Requested = false; preview.Version++; }
        }
        var cache = Kind == WMResourceKind.Logo ? logoImages : fontImages; cache.SetVisibleUrls(visible.Select(x => x.Url));
        foreach (var preview in visible.Where(x => !x.Requested)) { preview.Requested = true; var request = ++preview.Version; TrackImage(async () => { try { var bitmap = await cache.GetAsync(preview.Url, lifetime.Token); if (!disposed && preview.Requested && preview.Version == request) { preview.Image.Source = bitmap; preview.Fallback.IsVisible = bitmap is null; } } catch (OperationCanceledException) { } catch { } }); }
        PendingImages = Task.WhenAll(imageTasks.ToArray());
    }
    private void TrackImage(Func<Task> work)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); imageTasks.Add(completion.Task); _ = Execute();
        async Task Execute() { try { await work(); completion.TrySetResult(); } catch (Exception ex) { completion.TrySetException(ex); } finally { imageTasks.Remove(completion.Task); } }
    }
    private Button Tab(string label, string icon, WMResourceKind kind)
    { var button = Action(label, icon, label, Brushes.Transparent, MobileVisuals.Muted, 13.76); button.MinHeight = 44; button.Padding = new(12, 0); button.CornerRadius = new(11); button.Click += (_, _) => PendingLoad = SelectKindAsync(kind); return button; }
    private static Border TabSurface(Button button) => new() { Child = button, CornerRadius = new(11) };
    private static Button Action(string name, string icon, string label, IBrush background, IBrush foreground, double size)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = name == "导入资源" ? 5 : 7, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }; row.Children.Add(MobileVisuals.Icon(icon, 24, foreground)); row.Children.Add(MobileVisuals.Text(label, size, foreground, FontWeight.Bold));
        var button = MobileApplicationForms.Action(name, "", background, foreground); global::Avalonia.Controls.Documents.TextElement.SetForeground(row, foreground); button.Content = row; return button;
    }
    private static TextBlock Copy(string text, double size, IBrush? brush = null, FontWeight? weight = null, bool centered = false)
    { var copy = MobileVisuals.Text(text, size, brush ?? MobileVisuals.Muted, weight); copy.TextWrapping = TextWrapping.Wrap; if (centered) { copy.TextAlignment = TextAlignment.Center; copy.HorizontalAlignment = HorizontalAlignment.Center; } return copy; }
    public void ApplySafeArea(Thickness padding) { safe = padding; Resize(); }
    private void Resize()
    {
        var width = MobileViewport.Width(this); var horizontal = Math.Clamp(width * .04, 16, 46); frame.Padding = new(Math.Max(horizontal, safe.Left), Math.Max(width < 720 ? 18 : Math.Clamp(width * .04, 18, 48), safe.Top), Math.Max(horizontal, safe.Right), Math.Max(104, safe.Bottom)); frame.MinHeight = Bounds.Height;
        heading.FontSize = Math.Clamp(width * .04, 24, 34.4); header.Margin = new(0, 0, 0, width < 720 ? 18 : 20);
        var narrow = width <= 390; overview.ColumnDefinitions = new(narrow ? "42,*,76" : "44,*,Auto"); overview.ColumnSpacing = narrow ? 9 : 12; overviewFrame.Padding = new(narrow ? 11 : 13); overviewIcon.Width = overviewIcon.Height = narrow ? 42 : 44; import.MinWidth = narrow ? 76 : 88; import.Padding = new(narrow ? 9 : 13, 0);
        ArrangeCards(); QueueImages();
    }
    private void ArrangeCards()
    { var columns = MobileViewport.Width(this) >= 1024 ? 3 : MobileViewport.Width(this) >= 720 ? 2 : 1; cards.ColumnDefinitions = new(string.Join(',', Enumerable.Repeat("*", columns))); cards.RowDefinitions = new(string.Join(',', Enumerable.Repeat("Auto", Math.Max(1, (cards.Children.Count + columns - 1) / columns)))); for (var i = 0; i < cards.Children.Count; i++) { Grid.SetColumn(cards.Children[i], i % columns); Grid.SetRow(cards.Children[i], i / columns); } }
    public void Dispose()
    {
        if (disposed) return; disposed = true; session.Changed -= SessionChanged; session.Notice -= Report; session.AssetsChanged -= NotifyAssetsChanged; lifetime.Cancel(); confirmation?.Dispose(); ClearSources(); logoImages.Dispose(); fontImages.Dispose(); PendingDisposal = DrainAsync();
        async Task DrainAsync() { try { await session.DisposeAsync(); while (imageTasks.Count > 0) { await Task.WhenAll(imageTasks.ToArray()); await Task.Yield(); } } finally { lifetime.Dispose(); } }
    }
}
