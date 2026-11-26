using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateMarketControls
{
    private const double CompactWidth = 1040;
    private const double CardGap = 13;
    private readonly TextBox search = new() { Classes = { "template-library-search", "market-input" } };
    private readonly Grid header = new() { Margin = new Thickness(20, 11), ColumnSpacing = 12, RowSpacing = 12 };
    private readonly Border tabs = new() { Background = Brush("#EEF1F5"), Padding = new Thickness(3), CornerRadius = new CornerRadius(7) };
    private readonly Border searchField = new() { Background = Brush("#F6F7F9"), BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(1), Padding = new Thickness(10, 0, 7, 0), CornerRadius = new CornerRadius(7) };
    private readonly StackPanel commands = new() { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid cards = new() { ColumnSpacing = CardGap, RowSpacing = 16 };
    private readonly StackPanel results = new() { Margin = new Thickness(20, 18, 20, 26) };
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Visible, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, AllowAutoHide = false, Classes = { "market-scroll" } };
    private readonly Grid empty = new() { Height = 340 };
    private readonly StackPanel emptyCopy = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 8 };
    private readonly DesktopLoadingSpinner loadingSpinner = new(28, 3, Brush("#8792A2")) { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly RotateTransform refreshRotation = new();
    private readonly Grid finish = new() { ColumnDefinitions = new("*,Auto,*"), ColumnSpacing = 10, Margin = new Thickness(0, 20, 0, 0) };
    private readonly Dictionary<WMTemplateMarketCategory, Button> categories = [];
    private readonly Dictionary<string, MarketCard> marketCards = new(StringComparer.OrdinalIgnoreCase);
    private Button clearSearch = null!, submit = null!, refresh = null!, more = null!;
    private DispatcherTimer? loadingClock;
    private long loadingStarted;
    private double desktopViewportWidth;
    private bool? compact;
    private bool? emptyShowsLoading;

    public void SetDesktopViewportWidth(double width)
    {
        if (desktopViewportWidth == width) return;
        desktopViewportWidth = width;
        ArrangeResponsiveContent();
    }

    private void BuildPage()
    {
        UseLayoutRounding = false;
        TextElement.SetFontFamily(this, new FontFamily("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif"));
        Background = Brush("#F7F8FA");
        RowDefinitions = new("Auto,*");

        var categoriesPanel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (value, label) in new[] { (WMTemplateMarketCategory.Recommended, "推荐"), (WMTemplateMarketCategory.Popular, "热门"), (WMTemplateMarketCategory.Latest, "最新"), (WMTemplateMarketCategory.Collage, "拼图") })
        {
            var tab = Command(label, "market-tab", 48, 29, weight: 650);
            tab.Click += async (_, _) =>
            {
                if (favoritesOnly || value != feeds.SelectedCategory) await ActivateAsync(value, search.Text ?? "");
            };
            categories[value] = tab;
            categoriesPanel.Children.Add(tab);
        }
        var favoritesItem = new MenuItem { Header = "收藏", Icon = Icon("heart", 16, "#526174") };
        favoritesItem.Click += async (_, _) => await ShowFavoritesAsync();
        tabs.ContextMenu = new ContextMenu { Items = { favoritesItem } };
        tabs.Child = categoriesPanel;
        tabs.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(tabs, "模板分类");
        AutomationProperties.SetAutomationId(tabs, "market-tabs");
        header.Children.Add(tabs);

        var fieldContents = new Grid { ColumnDefinitions = new("16,7,*,Auto") };
        fieldContents.Children.Add(Tagged(Icon("magnifying-glass", 16, "#7B8798"), "market-search-icon"));
        search.Watermark = "搜索模板";
        search.MinHeight = search.MinWidth = 0;
        search.Height = 32;
        search.FontSize = 11;
        search.LineHeight = 16.5;
        search.FontFamily = TextElement.GetFontFamily(this);
        search.Padding = new Thickness(0);
        search.BorderThickness = new Thickness(0);
        search.Background = Brushes.Transparent;
        search.Foreground = Brush("#344054");
        search.VerticalContentAlignment = VerticalAlignment.Center;
        search.FocusAdorner = null;
        AutomationProperties.SetName(search, "搜索市场模板");
        AutomationProperties.SetAutomationId(search, "market-input");
        Grid.SetColumn(search, 2);
        fieldContents.Children.Add(search);
        clearSearch = Command("清除搜索", "market-clear", 24, 24);
        clearSearch.Content = Tagged(Icon("x-circle", 16, "#9AA4B2"), "market-clear-icon");
        clearSearch.IsVisible = false;
        clearSearch.Margin = new Thickness(7, 0, 0, 0);
        clearSearch.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(search.Text)) return;
            search.Focus();
            await ActivateAsync(feeds.SelectedCategory, "", true);
        };
        AutomationProperties.SetAutomationId(clearSearch, "market-clear");
        Grid.SetColumn(clearSearch, 3);
        fieldContents.Children.Add(clearSearch);
        search.PropertyChanged += (_, change) =>
        {
            if (change.Property == TextBox.TextProperty)
                clearSearch.IsVisible = !string.IsNullOrWhiteSpace(search.Text);
        };
        search.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await ActivateAsync(feeds.SelectedCategory, search.Text ?? "", true);
        };
        searchField.SizeChanged += (_, e) =>
        {
            // The browser shrinks the 24px clear button and the 100%-wide input together.
            var width = e.NewSize.Width;
            clearSearch.Width = Math.Clamp(24 * (width - 49) / (width + 5), 16, 24);
        };
        searchField.Child = fieldContents;
        searchField.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(searchField, "market-field");
        header.Children.Add(searchField);

        submit = Command("搜索", "market-submit", 48, 32);
        submit.Click += async (_, _) => await ActivateAsync(feeds.SelectedCategory, search.Text ?? "", true);
        refresh = Command("刷新", "market-refresh", 66, 32, "arrows-clockwise");
        var refreshIcon = ((StackPanel)refresh.Content!).Children[0];
        refreshIcon.RenderTransform = refreshRotation;
        AutomationProperties.SetAutomationId(refreshIcon, "market-refresh-icon");
        AutomationProperties.SetAutomationId(((StackPanel)refresh.Content).Children[1], "market-refresh-copy");
        refresh.Click += async (_, _) => await RefreshFeedAsync();
        AutomationProperties.SetName(refresh, "刷新市场模板");
        commands.Children.Add(submit);
        commands.Children.Add(refresh);
        header.Children.Add(commands);
        Children.Add(Tagged(new Border { Child = header, Background = Brushes.White, BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(0, 0, 0, 1) }, "market-toolbar"));

        empty.Children.Add(emptyCopy);
        AutomationProperties.SetAutomationId(empty, "market-empty");
        results.Children.Add(empty);
        results.Children.Add(cards);
        more = Command("继续浏览", "market-more", double.NaN, 64, weight: 400);
        more.Margin = new Thickness(0, 16, 0, 0);
        more.Click += async (_, _) => await LoadMoreAsync();
        results.Children.Add(more);
        finish.Children.Add(new Border { Background = Brush("#E2E6EC"), Height = 1, VerticalAlignment = VerticalAlignment.Center });
        var finishedCopy = Copy("已显示全部模板", 7.5, "#9AA4B2", lineHeight: 10.8);
        Grid.SetColumn(finishedCopy, 1);
        finish.Children.Add(finishedCopy);
        var line = new Border { Background = Brush("#E2E6EC"), Height = 1, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(line, 2);
        finish.Children.Add(line);
        results.Children.Add(Tagged(finish, "market-finish"));
        scroll.Content = results;
        Grid.SetRow(scroll, 1);
        Children.Add(Tagged(scroll, "market-results"));

        scroll.ScrollChanged += async (_, e) =>
        {
            scroll.Classes.Set("has-overflow", scroll.Extent.Height > scroll.Viewport.Height);
            if (deactivated) return;
            if (active is not null && !favoritesOnly) active.ScrollTop = scroll.Offset.Y;
            if (e.OffsetDelta.Y > 0 && active?.ErrorMessage is null && scroll.Extent.Height - scroll.Offset.Y - scroll.Viewport.Height < 520)
                await LoadMoreAsync();
        };
        SizeChanged += (_, _) => ArrangeResponsiveContent();
        results.SizeChanged += (_, _) => ArrangeCards();
        AttachedToVisualTree += (_, _) => UpdateAnimation();
        DetachedFromVisualTree += (_, _) => loadingClock?.Stop();
        ArrangeResponsiveContent();
    }

    private async Task RefreshFeedAsync()
    {
        if (favoritesOnly)
        {
            await ShowFavoritesAsync();
            return;
        }
        var reload = ActivateAsync(feeds.SelectedCategory, search.Text ?? "", true);
        var state = active;
        var request = context;
        await reload;
        if (!disposed && ReferenceEquals(request, context) && state is { Initialized: true, IsLoading: false, ErrorMessage: null })
            Notice?.Invoke("市场内容已刷新。", false);
    }

    private void ArrangeResponsiveContent()
    {
        var narrow = (desktopViewportWidth > 0 ? desktopViewportWidth : Bounds.Width) <= CompactWidth;
        if (compact != narrow)
        {
            compact = narrow;
            header.ColumnDefinitions = new(narrow ? "*,Auto" : "Auto,*,Auto");
            header.RowDefinitions = new(narrow ? "Auto,Auto" : "Auto");
            Grid.SetColumnSpan(tabs, narrow ? 2 : 1);
            Grid.SetRow(searchField, narrow ? 1 : 0);
            Grid.SetColumn(searchField, narrow ? 0 : 1);
            searchField.HorizontalAlignment = narrow ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
            searchField.Width = narrow ? double.NaN : 320;
            Grid.SetRow(commands, narrow ? 1 : 0);
            Grid.SetColumn(commands, narrow ? 1 : 2);
        }
        ArrangeCards();
    }

    private void ArrangeCards()
    {
        var available = results.Bounds.Width;
        if (available <= 0) return;
        var minimum = compact == true ? 150 : 168;
        var columns = Math.Max(1, (int)Math.Floor((available + CardGap) / (minimum + CardGap)));
        if (cards.ColumnDefinitions.Count != columns)
            cards.ColumnDefinitions = new(string.Join(',', Enumerable.Repeat("*", columns)));
        var rows = (cards.Children.Count + columns - 1) / columns;
        if (cards.RowDefinitions.Count != rows)
            cards.RowDefinitions = new(string.Join(',', Enumerable.Repeat("Auto", rows)));
        var previewHeight = Math.Max(0, (available - CardGap * (columns - 1)) / columns - 14) * .75;
        for (var i = 0; i < cards.Children.Count; i++)
        {
            var card = (MarketCard)cards.Children[i];
            Grid.SetColumn(card, i % columns);
            Grid.SetRow(card, i / columns);
            card.SetPreviewHeight(previewHeight);
        }
    }

    private void Refresh()
    {
        if (disposed || deactivated) return;
        var loading = active?.IsLoading == true;
        foreach (var (value, button) in categories)
        {
            var selected = !favoritesOnly && feeds.SelectedCategory == value;
            button.Classes.Set("selected", selected);
            button.IsEnabled = !loading;
            var label = (TextBlock)button.Content!;
            label.FontWeight = selected ? (FontWeight)760 : (FontWeight)650;
            label.Foreground = Brush(selected ? "#1769D2" : "#667386");
        }
        submit.IsEnabled = refresh.IsEnabled = !loading;

        var items = active?.Items ?? [];
        empty.IsVisible = items.Count == 0;
        cards.IsVisible = items.Count > 0;
        if (empty.IsVisible && emptyShowsLoading != loading)
        {
            emptyShowsLoading = loading;
            emptyCopy.Children.Clear();
            if (loading)
            {
                emptyCopy.Children.Add(loadingSpinner);
                emptyCopy.Children.Add(Copy("正在加载模板", 11, "#8792A2"));
            }
            else
            {
                emptyCopy.Children.Add(Tagged(Icon("storefront", 42, "#8792A2"), "market-empty-icon"));
                emptyCopy.Children.Add(Tagged(Copy("暂时没有匹配的模板", 14, "#526174", weight: 700), "market-empty-title"));
                emptyCopy.Children.Add(Tagged(Copy("换一个分类或搜索词试试。", 11, "#8792A2"), "market-empty-copy"));
            }
        }
        more.IsVisible = items.Count > 0 && !favoritesOnly && active?.HasMore == true;
        more.IsEnabled = !loading;
        ((TextBlock)more.Content!).Text = loading ? "正在准备更多模板…" : active?.ErrorMessage is not null ? "加载失败，点击重试" : "继续浏览";
        finish.IsVisible = items.Count > 0 && active?.HasMore == false;

        if (loading && items.Count == 0)
        {
            foreach (var card in marketCards.Values.Where(card => card.HasPendingPreview)) card.ReleasePreview();
            images.SetVisibleUrls(marketCards.Values.Select(card => card.RequestedUrl).OfType<string>());
            UpdateAnimation();
            return;
        }

        var remaining = items.Select(item => item.WatermarkId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var key in marketCards.Keys.Where(key => !remaining.Contains(key)).ToArray())
        {
            var card = marketCards[key];
            card.ReleasePreview();
            cards.Children.Remove(card);
            marketCards.Remove(key);
        }
        var admin = isAdmin();
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (!marketCards.TryGetValue(item.WatermarkId, out var card))
            {
                card = new MarketCard(this, item);
                marketCards.Add(item.WatermarkId, card);
                cards.Children.Insert(i, card);
            }
            else if (!ReferenceEquals(cards.Children[i], card)) cards.Children.Move(cards.Children.IndexOf(card), i);
            card.Present(item, admin);
        }
        // Detach all retiring preview sources before their cache entries can be released.
        images.SetVisibleUrls(items.Select(item => item.Src).Where(url => !string.IsNullOrWhiteSpace(url)));
        foreach (var card in marketCards.Values) _ = card.LoadPreviewAsync();
        ArrangeCards();
        UpdateAnimation();
    }

    private void ClearCards()
    {
        foreach (var card in marketCards.Values) card.ReleasePreview();
        marketCards.Clear();
        cards.Children.Clear();
        images.SetVisibleUrls([]);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty) UpdateAnimation();
    }

    private void UpdateAnimation()
    {
        if (disposed || active?.IsLoading != true || !IsEffectivelyVisible || !this.IsAttachedToVisualTree())
        {
            loadingClock?.Stop();
            if (refreshRotation is not null) refreshRotation.Angle = 0;
            return;
        }
        loadingClock ??= new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) =>
        {
            var elapsed = Stopwatch.GetElapsedTime(loadingStarted);
            loadingSpinner.Elapsed = elapsed;
            refreshRotation.Angle = elapsed.TotalMilliseconds % 750 * 360 / 750;
        });
        if (loadingClock.IsEnabled) return;
        loadingStarted = Stopwatch.GetTimestamp();
        loadingClock.Start();
    }

    private static T Tagged<T>(T control, string id) where T : Control
    {
        AutomationProperties.SetAutomationId(control, id);
        return control;
    }

    private static Button Command(string label, string style, double width, double height, string? icon = null, int size = 11, int weight = 720)
    {
        var copy = Copy(label, size, null, weight: weight);
        Control content = icon is null ? copy : new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4, Children = { Icon(icon, size == 9 ? 13 : 14), copy }
        };
        var button = new Button
        {
            Width = width, Height = height, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Classes = { "market-command", style }, Content = content
        };
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetAutomationId(button, style);
        return button;
    }

    private static NativeCssTextBlock Copy(string text, double size, string? foreground, int weight = 400, double? lineHeight = null)
    {
        var label = new NativeCssTextBlock { Text = text, FontSize = size, FontWeight = (FontWeight)weight,
            LineHeight = lineHeight ?? size * 1.5, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        if (foreground is not null) label.Foreground = Brush(foreground);
        return label;
    }

    private static PhosphorIcon Icon(string name, double size, string? foreground = null)
    {
        var icon = new PhosphorIcon(name) { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        if (foreground is not null) TextElement.SetForeground(icon, Brush(foreground));
        return icon;
    }

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
}
