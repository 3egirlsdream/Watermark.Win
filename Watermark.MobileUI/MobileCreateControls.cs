using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>The original mobile creation page; every photo uses the existing workspace launcher.</summary>
public sealed class MobileCreateControls : UserControl, IMobileAsyncPage, IMobileNavigationGuard, IMobileSafeAreaAware
{
    private readonly MobileTaskGroup operations = new();
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    private readonly IWMPhotoPicker photoPicker;
    private readonly IWMWorkspaceLauncher launcher;
    private readonly IWMWorkspaceSessionStore sessions;
    private readonly Func<string, Task> openSession;
    private readonly IWMHapticFeedback? haptic;
    private readonly CancellationTokenSource lifetime = new();
    private readonly StackPanel page = new() { Margin = new Thickness(20, 30, 20, 28), Spacing = 0 };
    private readonly Grid modes = new() { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 10, RowSpacing = 12 };
    private readonly StackPanel recents = new();
    private readonly StackPanel recentHeading;
    private readonly Border recentList;
    private readonly List<Border> pictures = [];
    private readonly List<Bitmap> bitmaps = [];
    private readonly TextBlock primaryLabel;
    private readonly TextBlock pageTitle;
    private CancellationTokenSource? reloading;
    private long reloadVersion;
    private Thickness safeArea;
    private bool disposed;
    public bool IsBusy { get; private set; }
    public event Action<string, bool>? Notice;
    public MobileCreateControls(IWMPhotoPicker photoPicker, IWMWorkspaceLauncher launcher, IWMWorkspaceSessionStore sessions,
        Func<string, Task> openSession, IWMHapticFeedback? haptic = null)
    {
        this.photoPicker = photoPicker; this.launcher = launcher; this.sessions = sessions; this.openSession = openSession; this.haptic = haptic;
        Background = new RadialGradientBrush { Center = new RelativePoint(.92, .02, RelativeUnit.Relative), GradientOrigin = new RelativePoint(.92, .02, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(.3, RelativeUnit.Relative), RadiusY = new RelativeScalar(.3, RelativeUnit.Relative),
            GradientStops = [new(Color.Parse("#1A155FCF"), 0), new(Color.Parse("#00155FCF"), 1)] };
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Margin = new Thickness(2, 0, 2, 26) };
        var introduction = new StackPanel();
        introduction.Children.Add(MobileVisuals.Text("轻影工作台", 11.52, MobileVisuals.Primary, FontWeight.Bold));
        pageTitle = MobileVisuals.Text("让照片保留现场感", 28, weight: FontWeight.Bold); pageTitle.TextWrapping = TextWrapping.Wrap; pageTitle.MaxWidth = 280; pageTitle.Margin = new Thickness(0, 7, 0, 0); pageTitle.HorizontalAlignment = HorizontalAlignment.Left; introduction.Children.Add(pageTitle);
        var summary = MobileVisuals.Text("从一张照片开始，模板、调色与批量导出都在同一个工作台完成。", 13.44, MobileVisuals.Muted);
        summary.TextWrapping = TextWrapping.Wrap; summary.LineHeight = 21.5; summary.MaxWidth = 300; summary.HorizontalAlignment = HorizontalAlignment.Left; summary.Margin = new Thickness(0, 12, 0, 0); introduction.Children.Add(summary); heading.Children.Add(introduction);
        var mark = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Height = 42, Margin = new Thickness(0, 4, 2, 0), VerticalAlignment = VerticalAlignment.Top, RenderTransform = new RotateTransform(8) };
        foreach (var (height, opacity) in new[] { (20d, .35), (31d, .65), (42d, 1d) })
            mark.Children.Add(new Border { Width = 5, Height = height, VerticalAlignment = VerticalAlignment.Bottom, Background = MobileVisuals.Primary, Opacity = opacity, CornerRadius = new CornerRadius(8) });
        Grid.SetColumn(mark, 1); heading.Children.Add(mark); page.Children.Add(heading);
        var primaryBody = new Grid { ColumnDefinitions = new ColumnDefinitions("48,*,24"), ColumnSpacing = 13 };
        primaryBody.Children.Add(new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(14), Background = MobileVisuals.Brush("#26FFFFFF"),
            BorderBrush = MobileVisuals.Brush("#2EFFFFFF"), BorderThickness = new Thickness(1), Child = MobileVisuals.Icon("image-square", 24, Brushes.White) });
        var primaryCopy = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        primaryLabel = MobileVisuals.Text("导入照片开始创作", 16, Brushes.White, FontWeight.Bold); primaryLabel.TextWrapping = TextWrapping.Wrap; primaryCopy.Children.Add(primaryLabel);
        var hint = MobileVisuals.Text("支持多选，导入后可切换模板与调色", 11.2, MobileVisuals.Brush("#B8FFFFFF")); hint.TextWrapping = TextWrapping.Wrap; primaryCopy.Children.Add(hint);
        Grid.SetColumn(primaryCopy, 1); primaryBody.Children.Add(primaryCopy);
        var arrow = MobileVisuals.Icon("arrow-right", 24, Brushes.White); Grid.SetColumn(arrow, 2); primaryBody.Children.Add(arrow);
        var primary = MobileVisuals.Button("导入照片开始创作", primaryBody); primary.MinHeight = 92; primary.Padding = new Thickness(16, 15); primary.CornerRadius = new CornerRadius(18);
        primary.Background = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight,
            GradientStops = [new(Color.Parse("#155FCF"), 0), new(Color.Parse("#0E4FAE"), 1)] };
        primary.Click += async (_, _) => await operations.Run(() => StartAsync(WMWorkspaceMode.Template));
        page.Children.Add(new Border { Child = primary, CornerRadius = new CornerRadius(18),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 14, Blur = 30, Color = Color.Parse("#3D155FCF") }) });
        page.Children.Add(SectionHeading("创作方式", "进入后仍可随时切换", 27));
        var choices = new[] { (WMWorkspaceMode.Template, "套用模板", "水印、边框与 EXIF", "template"),
            (WMWorkspaceMode.ColorGrade, "照片调色", "基础调整与风格预设", "color-grade"),
            (WMWorkspaceMode.MultiFrame, "多帧合成", "星轨、降噪与静态星空", "multi-frame"),
            (WMWorkspaceMode.Collage, "照片拼图", "横向或纵向拼接多张照片", "collage") };
        for (var index = 0; index < choices.Length; index++)
        {
            var choice = choices[index]; var card = ModeCard(choice.Item2, choice.Item3, choice.Item4);
            card.Click += async (_, _) => await operations.Run(() => StartAsync(choice.Item1)); Grid.SetColumn(card, index % 2); Grid.SetRow(card, index / 2); modes.Children.Add(card);
        }
        page.Children.Add(modes); recentHeading = SectionHeading("继续创作", "会话保留 24 小时", 30); recentHeading.IsVisible = false; page.Children.Add(recentHeading);
        recentList = new Border { Child = recents, Background = Brushes.White, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), BorderBrush = MobileVisuals.Divider, ClipToBounds = true, IsVisible = false }; page.Children.Add(recentList);
        Content = new ScrollViewer { Content = page, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        SizeChanged += (_, _) => ResizeCards();
        AttachedToVisualTree += async (_, _) => await ReloadRecentAsync();
    }

    public Task<bool> CanLeaveAsync() => Task.FromResult(!IsBusy);
    private Button ModeCard(string title, string subtitle, string asset)
    {
        using var source = AssetLoader.Open(new Uri($"avares://Watermark.MobileUI/Assets/Create/{asset}.webp"));
        var bitmap = new Bitmap(source); bitmaps.Add(bitmap);
        var card = new Grid { ClipToBounds = true }; var picture = new Border { Height = 110, Child = new Image { Source = bitmap, Stretch = Stretch.UniformToFill } };
        pictures.Add(picture); card.Children.Add(picture);
        var overlay = new Border { Background = new LinearGradientBrush { StartPoint = new RelativePoint(.5, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(.5, 1, RelativeUnit.Relative),
            GradientStops = [new(Color.Parse("#0007101C"), .2), new(Color.Parse("#1407101C"), .45), new(Color.Parse("#E007101C"), 1)] } };
        card.Children.Add(overlay);
        var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 34, 10, 9), Spacing = 3 };
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,16"), ColumnSpacing = 8 };
        line.Children.Add(MobileVisuals.Text(title, 13.12, Brushes.White, FontWeight.Bold)); var arrow = MobileVisuals.Icon("arrow-up-right", 16, MobileVisuals.Brush("#DBFFFFFF")); Grid.SetColumn(arrow, 1); line.Children.Add(arrow); copy.Children.Add(line);
        var detail = MobileVisuals.Text(subtitle, 9.92, MobileVisuals.Brush("#C2FFFFFF")); detail.TextWrapping = TextWrapping.Wrap; copy.Children.Add(detail); card.Children.Add(copy);
        var button = MobileVisuals.Button(title, new Border { Child = card, CornerRadius = new CornerRadius(16), ClipToBounds = true }); button.CornerRadius = new CornerRadius(16); return button;
    }
    private static StackPanel SectionHeading(string title, string subtitle, double top)
    {
        var header = new StackPanel { Spacing = 2, Margin = new Thickness(2, top, 2, 12) };
        header.Children.Add(MobileVisuals.Text(title, 16, weight: FontWeight.Bold)); header.Children.Add(MobileVisuals.Text(subtitle, 11.2, MobileVisuals.Muted)); return header;
    }
    private void ResizeCards()
    {
        var viewport = MobileViewport.Width(this); var wide = viewport >= 720; var columns = wide ? 4 : 2;
        var inset = wide ? Math.Max(32, (viewport - 860) / 2) : 20;
        var left = Math.Max(inset, safeArea.Left); var right = Math.Max(inset, safeArea.Right);
        page.Margin = new Thickness(left, Math.Max(wide ? 48 : 22, safeArea.Top) + 8, right, wide ? 120 : 28);
        pageTitle.FontSize = Math.Clamp(viewport * .07, 28, 37.6); pageTitle.MaxWidth = wide ? 520 : 280;
        modes.ColumnDefinitions = new ColumnDefinitions(string.Join(',', Enumerable.Repeat("*", columns)));
        modes.RowDefinitions = new RowDefinitions(columns == 4 ? "Auto" : "Auto,Auto");
        for (var index = 0; index < modes.Children.Count; index++) { Grid.SetColumn(modes.Children[index], index % columns); Grid.SetRow(modes.Children[index], index / columns); }
        var width = Math.Max(0, (Bounds.Width - left - right - 10 * (columns - 1)) / columns);
        foreach (var picture in pictures) picture.Height = width / 1.5;
    }
    public void ApplySafeArea(Thickness padding) { safeArea = padding; ResizeCards(); }

    private async Task StartAsync(WMWorkspaceMode mode)
    {
        if (IsBusy || disposed) return;
        SetBusy(true);
        var token = lifetime.Token;
        IReadOnlyList<IWMPhotoImportSource> selected = []; var transferred = false;
        try
        {
            haptic?.Perform();
            selected = await photoPicker.PickMultipleAsync(token);
            token.ThrowIfCancellationRequested(); if (selected.Count == 0) return;
            // The canonical launcher owns each source after entry, including failure/cancellation.
            transferred = true;
            var id = await launcher.CreateFromSourcesAsync(mode, selected, null, token);
            if (!disposed && !token.IsCancellationRequested) await openSession(id);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); }
        finally
        {
            if (!transferred) foreach (var source in selected) await source.DisposeAsync();
            if (!disposed) SetBusy(false);
        }
    }
    private void SetBusy(bool busy) { IsBusy = busy; page.IsEnabled = !busy; primaryLabel.Text = busy ? "正在准备照片…" : "导入照片开始创作"; }

    public Task ReloadRecentAsync() => operations.Run(ReloadRecentCoreAsync);
    private async Task ReloadRecentCoreAsync()
    {
        if (disposed) return; reloading?.Cancel(); reloading?.Dispose(); reloading = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = reloading.Token; var version = ++reloadVersion;
        try
        {
            var recent = await sessions.ListRecentEntriesAsync(4, token); token.ThrowIfCancellationRequested();
            if (disposed || version != reloadVersion) return;
            recents.Children.Clear(); recentHeading.IsVisible = recentList.IsVisible = recent.Count > 0;
            foreach (var item in recent)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*,24"), ColumnSpacing = 12, Margin = new Thickness(12, 10) };
                row.Children.Add(new Border { Background = MobileVisuals.Brush("#E9F1FF"), CornerRadius = new CornerRadius(11), Width = 44, Height = 44,
                    Child = MobileVisuals.Icon(item.RequiresRecovery ? "clock-counter-clockwise" : item.Mode switch { WMWorkspaceMode.ColorGrade => "sliders-horizontal", WMWorkspaceMode.MultiFrame => "stack", WMWorkspaceMode.Collage => "columns", _ => "article" }, 22, MobileVisuals.Primary) });
                var copy = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
                var label = item.DisplayName;
                var heading = MobileVisuals.Text(label, 12.8, weight: FontWeight.SemiBold); heading.TextTrimming = TextTrimming.CharacterEllipsis; copy.Children.Add(heading);
                copy.Children.Add(MobileVisuals.Text($"{(item.RequiresRecovery ? "需要恢复" : ModeLabel(item.Mode))} · {item.UpdatedAtUtc.ToLocalTime():MM-dd HH:mm}", 10.72, MobileVisuals.Muted)); Grid.SetColumn(copy, 1); row.Children.Add(copy);
                var arrow = MobileVisuals.Icon("caret-right", 20, MobileVisuals.Muted); Grid.SetColumn(arrow, 2); row.Children.Add(arrow);
                var button = MobileVisuals.Button("继续创作 " + label, row); button.MinHeight = 68;
                button.Click += async (_, _) => await operations.Run(() => OpenRecentAsync(item.Id));
                recents.Children.Add(button);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!disposed && version == reloadVersion) Notice?.Invoke(ex.Message, true); }
    }
    private async Task OpenRecentAsync(string id)
    {
        if (disposed || IsBusy) return; SetBusy(true);
        try { haptic?.Perform(); await openSession(id); }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); }
        finally { if (!disposed) SetBusy(false); }
    }
    private static string ModeLabel(WMWorkspaceMode mode) => mode switch
    { WMWorkspaceMode.ColorGrade => "照片调色", WMWorkspaceMode.MultiFrame => "多帧合成", WMWorkspaceMode.Collage => "照片拼图", WMWorkspaceMode.TemplateDesign => "模板设计", _ => "套用模板" };
    public void Dispose()
    {
        if (disposed) return; disposed = true; reloadVersion++; reloading?.Cancel(); reloading?.Dispose(); lifetime.Cancel();
        foreach (var bitmap in bitmaps) bitmap.Dispose(); bitmaps.Clear(); Content = null;
        PendingDisposal = DrainAsync();
        async Task DrainAsync() { await operations.DrainAsync(); lifetime.Dispose(); }
    }
}
