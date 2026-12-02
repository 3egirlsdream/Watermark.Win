using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

public sealed partial class ResourceLibraryControls
{
    private double desktopViewportWidth;
    private (WMResourceKind Kind, bool Loading, bool Empty)? shownStatus;
    private DispatcherTimer? spinnerTimer;
    private DesktopLoadingSpinner? loadingSpinner;

    public void SetDesktopViewportWidth(double width)
    {
        if (selectionMode || desktopViewportWidth == width) return;
        desktopViewportWidth = width;
        ResizeCards();
    }

    private (Button Import, Button Logos, Button Fonts, Button Refresh) BuildManagementPage()
    {
        UseLayoutRounding = false;
        global::Avalonia.Controls.Documents.TextElement.SetFontFamily(this, StudioTheme.UiFont);
        RowDefinitions = new RowDefinitions("Auto,*");

        var toolbar = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"), ColumnSpacing = 12 };
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        var logoButton = ManagementCommand("个人图标", "image", "个人图标", "resource-tab", () => SelectManagementKindAsync(WMResourceKind.Logo));
        var fontButton = ManagementCommand("字体库", "text-aa", "字体库", "resource-tab", () => SelectManagementKindAsync(WMResourceKind.Font));
        tabs.Children.Add(logoButton); tabs.Children.Add(fontButton);
        var tabFrame = new Border { Child = tabs, Background = StudioTheme.SubtleSurface, CornerRadius = new CornerRadius(8),
            Padding = new Thickness(3), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(tabFrame, "resource-library-tabs"); toolbar.Children.Add(tabFrame);
        summary.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(summary, 1); toolbar.Children.Add(summary);
        var refreshButton = ManagementCommand("刷新资源", "arrows-clockwise", null, "resource-refresh", ReloadAsync);
        refreshButton.Width = 30; refreshButton.Height = 30; Grid.SetColumn(refreshButton, 2); toolbar.Children.Add(refreshButton);
        var importButton = ManagementCommand("导入图标", "file-arrow-down", "导入图标", "resource-import", ImportAsync);
        importButton.Height = 32; importButton.FontWeight = FontWeight.SemiBold; importButton.Padding = new Thickness(12, 0);
        importButton.CornerRadius = new CornerRadius(8); importButton.BorderThickness = new Thickness(1);
        importButton.Background = StudioTheme.Accent; importButton.BorderBrush = StudioTheme.Accent; importButton.Foreground = Brushes.White;
        Grid.SetColumn(importButton, 3); toolbar.Children.Add(importButton);
        var bar = new Border { Child = toolbar, Background = StudioTheme.ChromeSurface, Padding = new Thickness(24, 10),
            BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(0, 0, 0, 1) };
        AutomationProperties.SetAutomationId(bar, "resource-library-toolbar"); Children.Add(bar);

        empty.Margin = new Thickness(0);
        var body = new StackPanel { Margin = new Thickness(24, 18, 24, 28) };
        body.Children.Add(empty); body.Children.Add(cards);
        var scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, AllowAutoHide = false };
        scroll.Classes.Add("resource-library-scroll");
        Grid.SetRow(scroll, 1); Children.Add(scroll);
        DetachedFromVisualTree += (_, _) => spinnerTimer?.Stop();
        return (importButton, logoButton, fontButton, refreshButton);
    }

    private Task SelectManagementKindAsync(WMResourceKind selected) =>
        selected == kind ? Task.CompletedTask : SelectKindAsync(selected);

    private Border CreateManagementCard(WMResourceItem item)
    {
        var isFont = item.Kind == WMResourceKind.Font;
        var picture = CreatePreview(item);
        picture.SizeChanged += (_, e) => picture.Height = e.NewSize.Width / (isFont ? 4 : 1);
        var layout = new Grid { RowDefinitions = new("Auto,Auto") };
        layout.Children.Add(picture);
        var footer = new Grid { ColumnDefinitions = new(isFont ? "*,Auto" : "*,34") };
        footer.Children.Add(ResourceCopy(item));
        var action = item.Installed
            ? ManagementCommand("删除资源 " + item.Name, "trash", null, "resource-delete", () => DeleteAsync(item))
            : ManagementCommand("下载字体 " + item.Name, null, "下载", "resource-download", () => DownloadAsync(item));
        action.FontSize = 10;
        action.HorizontalAlignment = HorizontalAlignment.Right;
        action.Margin = new Thickness(0, 0, item.Installed ? 6 : 8, 0);
        action.MinWidth = item.Installed ? 28 : 52;
        if (!item.Installed) { action.FontWeight = FontWeight.Bold; action.Padding = new Thickness(10, 0); }
        Grid.SetColumn(action, 1); footer.Children.Add(action);
        Grid.SetRow(footer, 1); layout.Children.Add(footer);
        return FrameCard(layout, new Thickness(0));
    }

    private void ArrangeManagementCards(Grid grid)
    {
        var viewport = desktopViewportWidth > 0 ? desktopViewportWidth : Bounds.Width;
        var columns = kind == WMResourceKind.Font ? viewport <= 1200 ? 2 : 3 : viewport <= 920 ? 4 : viewport <= 1200 ? 5 : 6;
        var minimum = kind == WMResourceKind.Font ? viewport <= 1200 ? 210 : 220 : columns == 4 ? 105 : columns == 5 ? 110 : 120;
        if (grid.ColumnDefinitions.Count != columns || grid.ColumnDefinitions[0].MinWidth != minimum)
        {
            var definitions = new ColumnDefinitions();
            for (var i = 0; i < columns; i++) definitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = minimum });
            grid.ColumnDefinitions = definitions;
        }
        var rows = (cards.Children.Count + columns - 1) / columns;
        if (grid.RowDefinitions.Count != rows) grid.RowDefinitions = new RowDefinitions(string.Join(',', Enumerable.Repeat("Auto", rows)));
        for (var i = 0; i < grid.Children.Count; i++)
        {
            Grid.SetColumn(grid.Children[i], i % columns);
            Grid.SetRow(grid.Children[i], i / columns);
        }
    }

    private static readonly DrawingBrush LogoCheckerboard = CreateCheckerboard();

    private static DrawingBrush CreateCheckerboard()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing { Brush = new SolidColorBrush(Color.Parse("#F8FAFC")), Geometry = new RectangleGeometry(new Rect(0, 0, 16, 16)) });
        group.Children.Add(new GeometryDrawing { Brush = new SolidColorBrush(Color.Parse("#E2E8F0")), Geometry = new RectangleGeometry(new Rect(0, 0, 8, 8)) });
        group.Children.Add(new GeometryDrawing { Brush = new SolidColorBrush(Color.Parse("#E2E8F0")), Geometry = new RectangleGeometry(new Rect(8, 8, 8, 8)) });
        return new DrawingBrush { Drawing = group, TileMode = TileMode.Tile, Stretch = Stretch.None, DestinationRect = new RelativeRect(0, 0, 16, 16, RelativeUnit.Absolute) };
    }

    private Border CreatePreview(WMResourceItem item)
    {
        var isLogo = item.Kind == WMResourceKind.Logo;
        var picture = new Border { Background = isLogo ? LogoCheckerboard : StudioTheme.SubtleSurface, ClipToBounds = true };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(picture, Brush("#94A3B8"));
        if (GetBitmap(item) is { } bitmap)
        {
            picture.Child = new Image { Source = bitmap, Stretch = Stretch.Uniform, Margin = isLogo ? new Thickness(8) : default };
        }
        else if (isLogo)
        {
            picture.Child = new PhosphorIcon("image") { Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        else
        {
            var displayName = Path.GetFileNameWithoutExtension(item.Name);
            var specimen = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 6) };
            specimen.Children.Add(new TextBlock
            {
                Text = displayName, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkPrimary,
                HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });
            specimen.Children.Add(new TextBlock
            {
                Text = "Aa Bb 0123 · 下载后可预览真实字形", FontSize = 10, Foreground = StudioTheme.InkMuted,
                HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });
            picture.Child = specimen;
        }
        AutomationProperties.SetAutomationId(picture, "resource-library-preview");
        return picture;
    }

    private StackPanel ResourceCopy(WMResourceItem item)
    {
        var copy = new StackPanel { Spacing = 2, Margin = new Thickness(10, 9) };
        if (selectionMode)
        {
            copy.Children.Add(new TextBlock { Text = Path.GetFileNameWithoutExtension(item.Name), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
            copy.Children.Add(Label(item.Installed ? "本地可用" : "云端字体", 9, "#8B96A5"));
            return copy;
        }
        var name = new NativeCssTextBlock { Text = Path.GetFileNameWithoutExtension(item.Name), FontSize = 11, LineHeight = 16.5,
            FontWeight = FontWeight.Bold, Foreground = Brush("#263244"), TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(name, item.Name); copy.Children.Add(name);
        copy.Children.Add(new NativeCssTextBlock { Text = item.Installed ? "本地可用" : "云端字体", FontSize = 9,
            LineHeight = 13.5, Foreground = Brush("#8B96A5") });
        return copy;
    }

    private static Border FrameCard(Control content, Thickness margin) => new()
    {
        Child = content, Background = Brushes.White, BorderBrush = Brush("#DFE4EA"),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Margin = margin, ClipToBounds = true
    };

    private void UpdateEmptyState()
    {
        var status = (kind, loading, items.Count == 0);
        if (shownStatus == status) return;
        shownStatus = status;
        spinnerTimer?.Stop(); loadingSpinner = null; empty.Children.Clear();
        empty.IsVisible = loading || items.Count == 0;
        if (!empty.IsVisible) return;
        var copy = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (loading && !selectionMode)
        {
            loadingSpinner = new DesktopLoadingSpinner(28, 3, Brush("#8792A2")) { HorizontalAlignment = HorizontalAlignment.Center };
            copy.Children.Add(loadingSpinner);
            spinnerStarted = Stopwatch.GetTimestamp();
            if (spinnerTimer is null)
            {
                spinnerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
                spinnerTimer.Tick += AdvanceSpinner;
            }
            spinnerTimer.Start();
        }
        else
        {
            var symbol = new PhosphorIcon(loading ? "arrows-clockwise" : kind == WMResourceKind.Logo ? "image-square" : "text-aa")
            { Width = loading ? 28 : 44, Height = loading ? 28 : 44, HorizontalAlignment = HorizontalAlignment.Center };
            global::Avalonia.Controls.Documents.TextElement.SetForeground(symbol, Brush("#8792A2")); copy.Children.Add(symbol);
        }
        var title = loading ? "正在加载资源" : kind == WMResourceKind.Logo ? "还没有个人图标" : "还没有可用字体";
        if (selectionMode)
        {
            copy.Children.Add(new TextBlock { Text = title, FontSize = loading ? 11 : 14,
                Foreground = Brush("#526174"), HorizontalAlignment = HorizontalAlignment.Center });
            if (!loading) copy.Children.Add(Label("使用右上角导入按钮添加本地资源。", 11, "#8792A2"));
            empty.Children.Add(copy);
            return;
        }
        copy.Children.Add(new NativeCssTextBlock
        {
            Text = title,
            FontSize = loading ? 16 : 14, LineHeight = loading ? 24 : 21, FontWeight = loading ? FontWeight.Normal : FontWeight.Bold,
            Foreground = Brush(loading ? "#8792A2" : "#526174"), HorizontalAlignment = HorizontalAlignment.Center
        });
        if (!loading) copy.Children.Add(new NativeCssTextBlock { Text = "使用右上角导入按钮添加本地资源。", FontSize = 11,
            LineHeight = 16.5, Foreground = Brush("#8792A2"), HorizontalAlignment = HorizontalAlignment.Center });
        empty.Children.Add(copy);
    }

    private long spinnerStarted;
    private void AdvanceSpinner(object? sender, EventArgs args)
    {
        if (loadingSpinner is not null) loadingSpinner.Elapsed = Stopwatch.GetElapsedTime(spinnerStarted);
    }

    private Button ManagementCommand(string name, string? icon, string? label, string variant, Func<Task> action)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = variant == "resource-import" ? 6 : 5, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null) row.Children.Add(new PhosphorIcon(icon) { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center });
        if (label is not null)
        {
            var caption = new NativeCssTextBlock { Text = label, LineHeight = variant == "resource-download" ? 15 : 16.5,
                VerticalAlignment = VerticalAlignment.Center };
            // Match the direct text baseline of the WebView button at the same line height.
            if (variant == "resource-download") caption.RenderTransform = new TranslateTransform(0, -.75);
            row.Children.Add(caption);
        }
        var button = new Button { Content = row, Height = 28, MinHeight = 0, MinWidth = 0, Padding = new Thickness(variant == "resource-tab" ? 11 : 0, 0),
            BorderThickness = new Thickness(0), FontSize = 11, CornerRadius = new CornerRadius(5), ClipToBounds = false,
            VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center, Classes = { "resource-command", variant } };
        return ConnectCommand(button, name, action);
    }
}
