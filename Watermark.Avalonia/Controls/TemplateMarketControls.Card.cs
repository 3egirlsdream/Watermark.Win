using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateMarketControls
{
    private sealed class MarketCard : Border
    {
        private readonly TemplateMarketControls owner;
        private readonly Border preview;
        private readonly Image picture = new() { Stretch = Stretch.Uniform };
        private readonly PhosphorIcon placeholder = Tagged(Icon("image", 34, "#98A2B3"), "market-placeholder");
        private readonly Border recommendedBadge = Badge("star", "#FF6948", HorizontalAlignment.Left, "market-recommended-badge");
        private readonly Border downloadedBadge = Badge("check", "#1769D2", HorizontalAlignment.Right, "market-downloaded-badge");
        private readonly Border seal = new() { Width = 13, Height = 13, Child = Icon("seal-check", 13, "#FF6948") };
        private readonly Button download = OverlayCommand("下载", "market-download", "download-simple");
        private readonly Button recommend = OverlayCommand("加入推荐", "market-recommend", "star");
        private readonly Button favoriteButton;
        private readonly NativeCssTextBlock title = Copy("", 11, "#263244", 760);
        private readonly NativeCssTextBlock creator = Copy("", 9, "#7D899B");
        private readonly NativeCssTextBlock count = Copy("", 9, "#718096");
        private readonly MenuItem favorite = new() { Icon = Icon("heart", 16, "#7D899B") };
        private WMZipedTemplate item;
        private string? requestedUrl;
        private long previewVersion;
        private bool? recommendedState;
        private string? downloadIconState;
        public bool HasPendingPreview { get; private set; }
        public string? RequestedUrl => requestedUrl;

        protected override Type StyleKeyOverride => typeof(Border);

        public MarketCard(TemplateMarketControls owner, WMZipedTemplate item)
        {
            this.owner = owner;
            this.item = item;
            Background = Brush("#FFFFFF");
            BorderThickness = new Thickness(1);
            Padding = new Thickness(6, 6, 6, 4);
            CornerRadius = new CornerRadius(9);
            VerticalAlignment = VerticalAlignment.Top;
            Classes.Add("market-card");
            AutomationProperties.SetAutomationId(this, "market-card");

            var pictureContent = new Grid { Children = { picture, placeholder, recommendedBadge, downloadedBadge, recommend, download } };
            preview = Tagged(new Border { Child = pictureContent, Background = Brush("#EEF1F5"), ClipToBounds = true, CornerRadius = new CornerRadius(9) }, "market-preview");
            recommend.HorizontalAlignment = HorizontalAlignment.Left;
            download.Click += async (_, _) => await owner.DownloadAsync(this.item, download);
            recommend.Click += async (_, _) => await owner.RecommendAsync(this.item);
            download.PropertyChanged += RepaintBackdrop;
            recommend.PropertyChanged += RepaintBackdrop;

            title.HorizontalAlignment = HorizontalAlignment.Stretch;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.LetterSpacing = -.11;
            creator.TextTrimming = TextTrimming.CharacterEllipsis;
            creator.HorizontalAlignment = HorizontalAlignment.Left;
            AutomationProperties.SetAutomationId(title, "market-card-title");
            AutomationProperties.SetAutomationId(creator, "market-card-creator");
            AutomationProperties.SetAutomationId(seal, "market-card-seal");
            ToolTip.SetTip(seal, "认证创作者");
            favoriteButton = new Button
            {
                Width = 22, Height = 22, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
                CornerRadius = new CornerRadius(6),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Classes = { "market-command", "market-favorite" },
                Content = Icon("heart", 13)
            };
            AutomationProperties.SetAutomationId(favoriteButton, "market-card-favorite");
            favoriteButton.Click += async (_, _) => await owner.FavoriteAsync(this.item);
            var titleRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 4 };
            titleRow.Children.Add(title);
            Grid.SetColumn(favoriteButton, 1);
            titleRow.Children.Add(favoriteButton);
            var creatorLine = new DockPanel();
            DockPanel.SetDock(seal, Dock.Right);
            seal.Margin = new Thickness(4, 0, 0, 0);
            seal.HorizontalAlignment = HorizontalAlignment.Left;
            seal.VerticalAlignment = VerticalAlignment.Center;
            // The seal follows the creator's intrinsic width until the text needs to ellipsize.
            creatorLine.HorizontalAlignment = HorizontalAlignment.Left;
            creatorLine.Children.Add(seal);
            creatorLine.Children.Add(creator);

            var downloads = Tagged(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
                Children = { Tagged(LightIcon("download-simple", "#718096"), "market-count-icon"), count } }, "market-card-count");
            var details = new Grid { Height = 17, ColumnDefinitions = new("*,Auto"), ColumnSpacing = 7 };
            details.Children.Add(creatorLine);
            Grid.SetColumn(downloads, 1);
            details.Children.Add(downloads);
            var copy = Tagged(new StackPanel { Spacing = 3, Margin = new Thickness(3, 8, 3, 3), Children = { titleRow, details } }, "market-card-copy");
            Child = new StackPanel { Children = { preview, copy } };

            favorite.Click += async (_, _) => await owner.FavoriteAsync(this.item);
            ContextMenu = new ContextMenu { Items = { favorite } };
        }

        public void Present(WMZipedTemplate current, bool admin)
        {
            item = current;
            if (requestedUrl is not null && !string.Equals(requestedUrl, current.Src, StringComparison.Ordinal)) ReleasePreview();
            placeholder.IsVisible = string.IsNullOrWhiteSpace(current.Src);
            picture.IsVisible = !placeholder.IsVisible;
            title.Text = current.Name ?? current.Desc ?? "未命名模板";
            ToolTip.SetTip(title, current.Name ?? current.Desc);
            var creatorName = string.IsNullOrWhiteSpace(current.UserDisplayName) ? "轻影创作者" : current.UserDisplayName;
            creator.Text = creatorName;
            seal.IsVisible = string.Equals(creatorName, "DFM Official", StringComparison.OrdinalIgnoreCase);
            count.Text = current.DownloadTimes switch
            {
                >= 10000 => $"{current.DownloadTimes / 10000d:0.#}万",
                >= 1000 => $"{current.DownloadTimes / 1000d:0.#}k",
                _ => current.DownloadTimes.ToString()
            };
            if (count.Parent is Control downloads) ToolTip.SetTip(downloads, "下载量 " + current.DownloadTimes);

            var downloaded = owner.IsDownloaded(current.WatermarkId);
            var upgradeRequired = !downloaded && !WMTemplateFeatureLevels.IsSupported(current.RequiredFeatureLevel);
            var downloadLabel = owner.downloading == current.WatermarkId ? "下载中"
                : downloaded ? "已添加"
                : upgradeRequired ? "需升级"
                : "下载";
            var iconName = downloaded ? "check" : upgradeRequired ? "arrow-circle-up" : "download-simple";
            if (downloadIconState != iconName)
            {
                downloadIconState = iconName;
                ((StackPanel)download.Content!).Children[0] = LightIcon(iconName);
            }
            SetOverlayLabel(download, downloadLabel);
            download.Classes.Set("downloaded", downloaded);
            download.IsEnabled = owner.downloading is null && !downloaded;
            Focusable = downloaded && !admin;
            AutomationProperties.SetName(download, (upgradeRequired ? "需升级应用后使用 " : "下载模板 ") + current.Name);
            ToolTip.SetTip(download, upgradeRequired ? "当前版本暂不支持该模板，请升级到最新版后使用。" : null);
            downloadedBadge.IsVisible = downloaded;

            var recommendLabel = current.Recommend ? "下架推荐" : "加入推荐";
            if (recommendedState != current.Recommend)
            {
                recommendedState = current.Recommend;
                ((StackPanel)recommend.Content!).Children[0] = Icon(current.Recommend ? "star-half" : "star", 13);
            }
            SetOverlayLabel(recommend, owner.recommending == current.WatermarkId ? "处理中" : recommendLabel);
            recommend.Classes.Set("recommended", current.Recommend);
            recommend.IsEnabled = owner.recommending is null;
            recommend.IsVisible = admin;
            AutomationProperties.SetName(recommend, recommendLabel);
            ToolTip.SetTip(recommend, recommendLabel);
            recommendedBadge.IsVisible = current.Recommend;

            var isFavorited = owner.favorites.Contains(current.WatermarkId);
            var favoriteLabel = isFavorited ? "取消收藏" : "收藏";
            var favoriteUpdating = owner.favoriteUpdates.Contains(current.WatermarkId);
            favorite.Header = favoriteLabel;
            favorite.IsEnabled = !favoriteUpdating;
            AutomationProperties.SetName(favorite, favoriteLabel + "模板 " + current.Name);
            favoriteButton.Classes.Set("favorited", isFavorited);
            favoriteButton.IsEnabled = !favoriteUpdating;
            ToolTip.SetTip(favoriteButton, favoriteLabel);
            AutomationProperties.SetName(favoriteButton, favoriteLabel + "模板 " + current.Name);
        }

        public void SetPreviewHeight(double height) => preview.Height = height;

        public void ReleasePreview()
        {
            previewVersion++;
            picture.Source = null;
            requestedUrl = null;
            HasPendingPreview = false;
        }

        public async Task LoadPreviewAsync()
        {
            var url = item.Src;
            if (string.IsNullOrWhiteSpace(url) || string.Equals(requestedUrl, url, StringComparison.Ordinal)) return;
            requestedUrl = url;
            var version = ++previewVersion;
            HasPendingPreview = true;
            try
            {
                var bitmap = await owner.images.GetAsync(url, owner.lifetime.Token);
                if (!owner.disposed && version == previewVersion) picture.Source = bitmap;
            }
            catch (OperationCanceledException) { }
            catch
            {
                // A failed preview can be retried on a later refresh. The template remains available.
                if (version == previewVersion) requestedUrl = null;
            }
            finally { if (version == previewVersion) HasPendingPreview = false; }
        }

        private void RepaintBackdrop(object? sender, AvaloniaPropertyChangedEventArgs change)
        {
            // Repaint the existing thumbnail around the filter so partial damage never
            // supplies pixels from the previous button frame to the backdrop sampler.
            if (change.Property == OpacityProperty || change.Property == RenderTransformProperty || change.Property == Button.BackgroundProperty)
                preview.InvalidateVisual();
        }

        private static Button OverlayCommand(string label, string style, string icon)
        {
            var button = Command(label, style, double.NaN, 27, icon, size: 9, weight: 760);
            button.HorizontalAlignment = HorizontalAlignment.Right;
            button.VerticalAlignment = VerticalAlignment.Bottom;
            button.Margin = new Thickness(7);
            button.Padding = new Thickness(8, 0);
            button.BorderThickness = new Thickness(1);
            RenderOptions.SetRequiresFullOpacityHandling(button, true);
            return button;
        }

        private static void SetOverlayLabel(Button button, string text) => ((TextBlock)((StackPanel)button.Content!).Children[1]).Text = text;

        private static PhosphorIcon LightIcon(string icon, string? foreground = null)
        {
            var result = new PhosphorIcon(icon, "light") { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
            if (foreground is not null) TextElement.SetForeground(result, Brush(foreground));
            return result;
        }

        private static Border Badge(string icon, string color, HorizontalAlignment alignment, string id) => Tagged(new Border
        {
            Width = 21, Height = 21, Margin = new Thickness(7), CornerRadius = new CornerRadius(11),
            HorizontalAlignment = alignment, VerticalAlignment = VerticalAlignment.Top,
            BorderThickness = new Thickness(1), BorderBrush = Brush("#EBFFFFFF"), Background = Brush(color),
            Child = Icon(icon, 11, "#FFFFFF"),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 3, Blur = 9, Color = Color.Parse(alignment == HorizontalAlignment.Left ? "#3DFF6948" : "#3D1769D2") })
        }, id);
    }
}
