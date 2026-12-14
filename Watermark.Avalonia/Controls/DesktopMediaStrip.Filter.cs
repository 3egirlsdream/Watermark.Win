using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesktopMediaStrip
{
    private static readonly IBrush FilterTrackSurface = StudioTheme.Brush("#ECEEF1");
    private static readonly IBrush FilterSegmentHover = StudioTheme.Brush("#0D0F172A");
    private static readonly IBrush FilterStarActive = StudioTheme.Brush("#E09100");
    private static readonly IBrush FilterStarHover = StudioTheme.Brush("#C77600");
    private static readonly IBrush FilterStarMuted = StudioTheme.Brush("#B2B8C3");
    private static readonly IBrush FilterStarHoverSurface = StudioTheme.Brush("#1AE09100");
    private static readonly IBrush FilterRoseActive = StudioTheme.Brush("#D1344B");
    private static readonly IBrush FilterRoseBorder = StudioTheme.Brush("#ECC0C7");
    private static readonly IBrush FilterAcceptBorder = StudioTheme.Brush("#B9E0C8");
    private static readonly IBrush FilterRejectBorder = StudioTheme.Brush("#ECC1C7");
    private static readonly IBrush FilterTagBorder = StudioTheme.Brush("#C8DCFA");

    private static readonly ControlTheme FilterToggleTheme = CreateFilterButtonTheme(typeof(ToggleButton));
    private static readonly ControlTheme FilterActionTheme = CreateFilterButtonTheme(typeof(Button));

    private readonly Button filterButton = new() { Classes = { "secondary", "compact" }, Height = 28, MinHeight = 28, MinWidth = 28 };
    private readonly TextBlock filterLabel = new() { Text = "筛选", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock filterCountText = new() { FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border filterCountBadge = new()
    {
        Background = StudioTheme.Accent,
        CornerRadius = new CornerRadius(999),
        Padding = new Thickness(5, 0),
        MinWidth = 16,
        Height = 16,
        VerticalAlignment = VerticalAlignment.Center,
        IsVisible = false
    };
    private readonly Popup filterPopup = new();
    private readonly Panel filterHost = new();
    private Action? refreshFilterPanel;

    private void CreateFilterButton()
    {
        filterCountBadge.Child = filterCountText;
        filterButton.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new PhosphorIcon("funnel") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center },
                filterLabel,
                filterCountBadge
            }
        };
        AutomationProperties.SetName(filterButton, "筛选");
        AutomationProperties.SetAutomationId(filterButton, "desktop-media-filter");
        filterPopup.PlacementTarget = filterButton;
        filterPopup.Placement = PlacementMode.TopEdgeAlignedLeft;
        filterPopup.VerticalOffset = -4;
        filterPopup.IsLightDismissEnabled = true;
        filterPopup.ShouldUseOverlayLayer = true;
        filterPopup.OverlayDismissEventPassThrough = true;
        filterPopup.OverlayInputPassThroughElement = filterButton;
        filterPopup.WindowManagerAddShadowHint = false;
        filterPopup.Closed += (_, _) =>
        {
            refreshFilterPanel = null;
            filterPopup.Child = null;
            UpdateFilterButton();
        };
        filterButton.Click += (_, _) => ToggleFilter();
        var panelAction = IconActionButton("筛选", "funnel", ToggleFilter);
        StyleActionButton(panelAction, "funnel", "筛选", inPanel: true);
        moreFilterSlot.Child = panelAction;
        filterHost.Children.Add(filterButton);
        UpdateFilterButton();

        void ToggleFilter()
        {
            if (filterPopup.IsOpen) { filterPopup.IsOpen = false; return; }
            CloseMenus();
            filterPopup.Child = CreateFilterPanel();
            filterPopup.IsOpen = true;
            UpdateFilterButton();
            FilterPanelOpened?.Invoke();
        }
    }

    internal void RefreshOpenFilterPanel()
    {
        if (filterPopup.IsOpen) refreshFilterPanel?.Invoke();
    }

    private void UpdateFilterButton()
    {
        var count = CountActiveCriteria(Filter);
        var active = count > 0;
        filterLabel.Text = "筛选";
        filterCountBadge.IsVisible = active;
        if (active) filterCountText.Text = count.ToString();
        ToolTip.SetTip(filterButton, active ? $"已启用 {count} 项筛选条件，点击调整或清除" : "筛选图片");
        filterButton.Foreground = active || filterPopup.IsOpen ? StudioTheme.Accent : StudioTheme.InkPrimary;
        if (active || filterPopup.IsOpen) filterButton.Background = StudioTheme.AccentSoft;
        else filterButton.ClearValue(BackgroundProperty);
        UpdateMoreButtonVisual();
    }

    private Control CreateFilterPanel()
    {
        var current = Filter;
        bool? selectedFavorite = current.Favorite;
        int? selectedRating = current.Rating;
        PhotoPick? selectedPick = current.Pick;
        WMPhotoColorLabel? selectedColorLabel = current.ColorLabel;
        PhotoShape? selectedShape = current.Shape;
        var selectedTags = new HashSet<string>(current.Tags, StringComparer.OrdinalIgnoreCase);
        var selectedFileTypes = new HashSet<string>(current.FileTypes, StringComparer.OrdinalIgnoreCase);
        var selectedCameras = new HashSet<string>(current.Cameras, StringComparer.OrdinalIgnoreCase);
        Action syncDraft = () => { };

        var headerIcon = new PhosphorIcon("funnel") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        var headerCountText = new TextBlock { FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Accent, VerticalAlignment = VerticalAlignment.Center };
        var headerCountBadge = new Border
        {
            Background = StudioTheme.AccentSoft,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(7, 1.5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = headerCountText
        };
        var matchSummary = new TextBlock
        {
            FontSize = 11,
            Foreground = StudioTheme.InkSubtle,
            VerticalAlignment = VerticalAlignment.Center
        };
        var closeButton = new Button
        {
            Classes = { "icon-action" },
            Width = 24,
            Height = 24,
            MinWidth = 24,
            MinHeight = 24,
            Padding = new Thickness(4),
            Content = new PhosphorIcon("x") { Width = 13, Height = 13 }
        };
        AutomationProperties.SetName(closeButton, "关闭筛选面板");
        ToolTip.SetTip(closeButton, "关闭");
        closeButton.Click += (_, _) => { filterPopup.IsOpen = false; filterButton.Focus(); };

        var headerLeft = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                headerIcon,
                new TextBlock { Text = "筛选图片", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkPrimary, VerticalAlignment = VerticalAlignment.Center },
                headerCountBadge
            }
        };
        var headerRight = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { matchSummary, closeButton }
        };
        var header = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Children = { headerLeft, headerRight } };
        Grid.SetColumn(headerRight, 1);

        var query = new TextBox
        {
            Text = current.Query,
            Watermark = "搜索文件名、标题或描述…",
            Height = 30,
            MinHeight = 30,
            FontSize = 12,
            Padding = new Thickness(28, 0, 26, 0),
            CornerRadius = new CornerRadius(7),
            Background = StudioTheme.CardSurface,
            BorderBrush = StudioTheme.Border
        };
        AutomationProperties.SetName(query, "关键词");
        var searchIcon = new PhosphorIcon("magnifying-glass")
        {
            Width = 13,
            Height = 13,
            Margin = new Thickness(9, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        TextElement.SetForeground(searchIcon, StudioTheme.InkSubtle);
        var queryClear = InlineClearButton("清除关键词", () => { query.Text = ""; query.Focus(); });
        var searchBox = new Grid { Children = { query, searchIcon, queryClear } };

        var favoriteButtons = new List<(ToggleButton Button, bool? Value)>();
        var favoriteTrack = SegmentedTrack(
            FavoriteSegment("全部", null, null, null),
            FavoriteSegment("已收藏", true, "heart", "flt-rose"),
            FavoriteSegment("未收藏", false, null, null));

        var pickButtons = new List<(ToggleButton Button, PhotoPick? Value)>();
        var pickTrack = SegmentedTrack(
            PickSegment("全部", null, null),
            PickSegment("已选", PhotoPick.Accepted, "flt-accept"),
            PickSegment("已排除", PhotoPick.Rejected, "flt-reject"),
            PickSegment("待筛选", PhotoPick.None, null));

        var ratingAllButton = SegmentToggle("评分：全部", new TextBlock { Text = "全部", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center }, "flt-seg");
        var ratingUnratedButton = SegmentToggle("评分：未评分", new TextBlock { Text = "未评分", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center }, "flt-seg");
        ratingAllButton.Click += (_, _) => { selectedRating = null; syncDraft(); };
        ratingUnratedButton.Click += (_, _) => { selectedRating = selectedRating == 0 ? null : 0; syncDraft(); };
        var ratingModeTrack = SegmentedTrack(ratingAllButton, ratingUnratedButton);

        var ratingStarButtons = new List<(ToggleButton Button, int Stars)>();
        var starsStrip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 1; i <= 5; i++)
        {
            var stars = i;
            var starBtn = SegmentToggle($"评分：{stars} 星", new PhosphorIcon("star") { Width = 14, Height = 14 }, "flt-star");
            ToolTip.SetTip(starBtn, $"{stars} 星");
            starBtn.Click += (_, _) => { selectedRating = selectedRating == stars ? null : stars; syncDraft(); };
            ratingStarButtons.Add((starBtn, stars));
            starsStrip.Children.Add(starBtn);
        }
        var ratingReadout = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = FilterStarHover,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var ratingRowBody = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 8 };
        ratingRowBody.Children.Add(ratingModeTrack);
        Grid.SetColumn(starsStrip, 1);
        starsStrip.HorizontalAlignment = HorizontalAlignment.Left;
        ratingRowBody.Children.Add(starsStrip);
        Grid.SetColumn(ratingReadout, 2);
        ratingRowBody.Children.Add(ratingReadout);

        var colorAllButton = SegmentToggle("颜色：全部", new TextBlock { Text = "全部", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center }, "flt-seg");
        var colorNoneButton = SegmentToggle("颜色：无", new TextBlock { Text = "无", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center }, "flt-seg");
        colorAllButton.Click += (_, _) => { selectedColorLabel = null; syncDraft(); };
        colorNoneButton.Click += (_, _) => { selectedColorLabel = selectedColorLabel == WMPhotoColorLabel.None ? null : WMPhotoColorLabel.None; syncDraft(); };
        var colorModeTrack = SegmentedTrack(colorAllButton, colorNoneButton);

        var colorDotButtons = new List<(ToggleButton Button, WMPhotoColorLabel Value)>();
        var colorDotsStrip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (value, label, _, _) in PhotoColorLabelOptions.Choices)
        {
            var colorValue = value;
            var dot = new Border
            {
                Width = 11,
                Height = 11,
                CornerRadius = new CornerRadius(5.5),
                Background = PhotoColorLabelOptions.Brush(colorValue),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var colorBtn = SegmentToggle($"颜色：{label}", dot, "flt-color");
            ToolTip.SetTip(colorBtn, $"{label}标签");
            colorBtn.Click += (_, _) => { selectedColorLabel = selectedColorLabel == colorValue ? null : colorValue; syncDraft(); };
            colorDotButtons.Add((colorBtn, colorValue));
            colorDotsStrip.Children.Add(colorBtn);
        }
        var colorRowBody = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8 };
        colorRowBody.Children.Add(colorModeTrack);
        Grid.SetColumn(colorDotsStrip, 1);
        colorDotsStrip.HorizontalAlignment = HorizontalAlignment.Left;
        colorRowBody.Children.Add(colorDotsStrip);

        var marksCard = FilterCard(
            FilterRow("收藏", favoriteTrack, bottomDivider: true),
            FilterRow("选片", pickTrack, bottomDivider: true),
            FilterRow("评分", ratingRowBody, bottomDivider: true),
            FilterRow("颜色", colorRowBody, bottomDivider: false));

        var tagGroup = new MultiSelectChipGroup(
            "标签",
            iconName: "tag",
            selectedTags,
            () => DistinctSorted((AvailableTags?.Invoke() ?? []).Concat(selectedTags)),
            () => "暂无可用标签",
            () => null,
            () => syncDraft());

        var fileTypeGroup = new MultiSelectChipGroup(
            "图片类型",
            iconName: null,
            selectedFileTypes,
            () => DistinctSorted(files.SourceRows.Select(row => row.FileType).Concat(selectedFileTypes)),
            () => "暂无可用类型",
            () => null,
            () => syncDraft());

        bool CamerasPending() => files.SourceRows.Count > 0 && files.SourceRows.Any(row => row.Facts?.Photo is null);

        var cameraGroup = new MultiSelectChipGroup(
            "相机品牌",
            iconName: "aperture",
            selectedCameras,
            () => DistinctSorted(files.SourceRows.Select(row => PhotoFilter.CameraBrand(row.Facts?.Photo)).OfType<string>().Concat(selectedCameras)),
            () => CamerasPending() ? "正在识别图库相机…" : "未识别到相机信息",
            () => CamerasPending() ? "识别中…" : null,
            () => syncDraft());

        var shapeButtons = new List<(ToggleButton Button, PhotoShape? Value)>();
        var shapeTrack = SegmentedTrack(
            ShapeSegment("全部", null),
            ShapeSegment("横幅", PhotoShape.Landscape),
            ShapeSegment("竖幅", PhotoShape.Portrait),
            ShapeSegment("方形", PhotoShape.Square));

        var attributesCard = FilterCard(
            CardSlot(tagGroup.View, new Thickness(10, 8, 10, 6), bottomDivider: true),
            CardSlot(fileTypeGroup.View, new Thickness(10, 8, 10, 6), bottomDivider: true),
            CardSlot(cameraGroup.View, new Thickness(10, 8, 10, 6), bottomDivider: true),
            FilterRow("画幅", shapeTrack, bottomDivider: false));

        var reset = new Button { Classes = { "ghost", "compact" }, Content = "清除筛选", Foreground = StudioTheme.InkSecondary, Padding = new Thickness(8, 0) };
        var apply = new Button { Classes = { "primary", "compact" }, Content = "应用筛选", Padding = new Thickness(14, 0) };
        var footer = new Grid { ColumnDefinitions = new("Auto,*,Auto") };
        footer.Children.Add(reset);
        Grid.SetColumn(apply, 2);
        footer.Children.Add(apply);

        PhotoFilter BuildFilter() => new(
            (query.Text ?? "").Trim(),
            selectedFavorite,
            selectedRating,
            selectedPick,
            selectedTags.ToArray(),
            selectedFileTypes.ToArray(),
            selectedCameras.ToArray(),
            selectedShape,
            selectedColorLabel);

        void SyncDraftState()
        {
            foreach (var (button, value) in favoriteButtons)
            {
                var on = selectedFavorite == value;
                button.IsChecked = on;
                button.Classes.Set("active", on);
            }
            foreach (var (button, value) in pickButtons)
            {
                var on = selectedPick == value;
                button.IsChecked = on;
                button.Classes.Set("active", on);
            }
            var allRating = selectedRating is null;
            var unrated = selectedRating == 0;
            ratingAllButton.IsChecked = allRating;
            ratingAllButton.Classes.Set("active", allRating);
            ratingUnratedButton.IsChecked = unrated;
            ratingUnratedButton.Classes.Set("active", unrated);
            foreach (var (button, stars) in ratingStarButtons)
            {
                var on = selectedRating is > 0 && selectedRating >= stars;
                button.IsChecked = on;
                button.Classes.Set("active", on);
            }
            ratingReadout.IsVisible = selectedRating is > 0;
            if (selectedRating is > 0) ratingReadout.Text = $"{selectedRating} 星";

            var allColor = selectedColorLabel is null;
            var noColor = selectedColorLabel == WMPhotoColorLabel.None;
            colorAllButton.IsChecked = allColor;
            colorAllButton.Classes.Set("active", allColor);
            colorNoneButton.IsChecked = noColor;
            colorNoneButton.Classes.Set("active", noColor);
            foreach (var (button, value) in colorDotButtons)
            {
                var on = selectedColorLabel == value;
                button.IsChecked = on;
                button.Classes.Set("active", on);
            }

            tagGroup.SyncSelection();
            fileTypeGroup.SyncSelection();
            cameraGroup.SyncSelection();

            foreach (var (button, value) in shapeButtons)
            {
                var on = selectedShape == value;
                button.IsChecked = on;
                button.Classes.Set("active", on);
            }

            queryClear.IsVisible = !string.IsNullOrEmpty(query.Text);

            var draft = BuildFilter();
            var activeCount = CountActiveCriteria(draft);
            headerCountBadge.IsVisible = activeCount > 0;
            if (activeCount > 0) headerCountText.Text = $"{activeCount} 项";
            TextElement.SetForeground(headerIcon, activeCount > 0 ? StudioTheme.Accent : StudioTheme.InkMuted);

            var total = files.SourceRows.Count;
            if (activeCount == 0)
            {
                matchSummary.Text = $"共 {total} 张";
                matchSummary.Foreground = StudioTheme.InkSubtle;
            }
            else if (draft.NeedsMetadata && CamerasPending())
            {
                matchSummary.Text = "应用后统计";
                matchSummary.Foreground = StudioTheme.InkMuted;
            }
            else
            {
                var matched = files.SourceRows.Count(draft.Matches);
                matchSummary.Text = $"匹配 {matched} / {total}";
                matchSummary.Foreground = matched == 0 && total > 0 ? StudioTheme.Danger : StudioTheme.Accent;
            }

            reset.IsEnabled = draft != PhotoFilter.All || Filter != PhotoFilter.All;
        }

        void RefreshDynamicGroups()
        {
            tagGroup.RebuildIfChanged();
            fileTypeGroup.RebuildIfChanged();
            cameraGroup.RebuildIfChanged();
            SyncDraftState();
        }

        void Apply(PhotoFilter next)
        {
            filterPopup.IsOpen = false;
            filterButton.Focus();
            if (Filter == next) return;
            files.SetFilter(next);
            UpdateCounts(files.VisibleRows.Count(files.RowSelected), files.SourceRows.Count);
            UpdateFilterButton();
            FilterChanged?.Invoke();
        }

        void ApplyFields() => Apply(BuildFilter());

        syncDraft = SyncDraftState;
        refreshFilterPanel = RefreshDynamicGroups;
        query.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) syncDraft(); };
        apply.Click += (_, _) => ApplyFields();
        reset.Click += (_, _) => Apply(PhotoFilter.All);

        var bodyStack = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                header,
                searchBox,
                marksCard,
                attributesCard,
                new Border { Height = 1, Background = StudioTheme.DialogDivider },
                footer
            }
        };
        AttachFilterStyles(bodyStack);

        var clientSize = TopLevel.GetTopLevel(this)?.ClientSize;
        var panelWidth = clientSize is { Width: > 0 } size ? Math.Min(364, Math.Max(264, size.Width - 24)) : 364;
        var maxHeight = clientSize is { Height: > 0 } h ? Math.Max(140, h.Height - 68) : 560;
        var panel = new Border
        {
            Classes = { "context-submenu-surface" },
            Width = panelWidth,
            Padding = new Thickness(12),
            Child = new ScrollViewer
            {
                MaxHeight = maxHeight,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = bodyStack
            }
        };
        AutomationProperties.SetName(panel, "筛选面板");
        panel.KeyDown += (_, e) =>
        {
            if (e.Handled) return;
            if (e.Key == Key.Escape) { filterPopup.IsOpen = false; filterButton.Focus(); e.Handled = true; }
            else if (e.Key == Key.Enter && e.Source is TextBox) { ApplyFields(); e.Handled = true; }
        };
        filterPopup.Opened += FocusQuery;
        RefreshDynamicGroups();
        return panel;

        void FocusQuery(object? sender, EventArgs e)
        {
            filterPopup.Opened -= FocusQuery;
            Dispatcher.UIThread.Post(() =>
            {
                if (filterPopup.IsOpen) query.Focus();
            }, DispatcherPriority.Loaded);
        }

        ToggleButton FavoriteSegment(string label, bool? value, string? icon, string? tone)
        {
            Control content = icon is null
                ? new TextBlock { Text = label, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center }
                : new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new PhosphorIcon(icon) { Width = 11.5, Height = 11.5, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = label, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center }
                    }
                };
            var button = tone is null ? SegmentToggle($"收藏：{label}", content, "flt-seg") : SegmentToggle($"收藏：{label}", content, "flt-seg", tone);
            button.Click += (_, _) => { selectedFavorite = value; syncDraft(); };
            favoriteButtons.Add((button, value));
            return button;
        }

        ToggleButton PickSegment(string label, PhotoPick? value, string? tone)
        {
            var content = new TextBlock { Text = label, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            var button = tone is null ? SegmentToggle($"选片：{label}", content, "flt-seg") : SegmentToggle($"选片：{label}", content, "flt-seg", tone);
            button.Click += (_, _) => { selectedPick = value; syncDraft(); };
            pickButtons.Add((button, value));
            return button;
        }

        ToggleButton ShapeSegment(string label, PhotoShape? value)
        {
            var content = new TextBlock { Text = label, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            var button = SegmentToggle($"画幅：{label}", content, "flt-seg");
            button.Click += (_, _) => { selectedShape = value; syncDraft(); };
            shapeButtons.Add((button, value));
            return button;
        }
    }

    private sealed class MultiSelectChipGroup
    {
        private readonly string title;
        private readonly string? iconName;
        private readonly HashSet<string> selected;
        private readonly Func<string[]> getOptions;
        private readonly Func<string> getEmptyHint;
        private readonly Func<string?> getStatusHint;
        private readonly Action onChanged;
        private readonly List<(ToggleButton Button, string Value)> buttons = [];
        private readonly TextBlock countText = new() { FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Accent, VerticalAlignment = VerticalAlignment.Center };
        private readonly Border countBadge = new()
        {
            Background = StudioTheme.AccentSoft,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(6, 1),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false
        };
        private readonly TextBlock statusText = new()
        {
            FontSize = 10.5,
            Foreground = StudioTheme.InkSubtle,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false
        };
        private readonly Button clearLink;
        private readonly Border bodyHost = new();
        private string[]? renderedOptions;
        private string? renderedEmptyHint;

        public StackPanel View { get; }

        public MultiSelectChipGroup(
            string title,
            string? iconName,
            HashSet<string> selected,
            Func<string[]> getOptions,
            Func<string> getEmptyHint,
            Func<string?> getStatusHint,
            Action onChanged)
        {
            this.title = title;
            this.iconName = iconName;
            this.selected = selected;
            this.getOptions = getOptions;
            this.getEmptyHint = getEmptyHint;
            this.getStatusHint = getStatusHint;
            this.onChanged = onChanged;

            countBadge.Child = countText;
            clearLink = new Button
            {
                Classes = { "flt-link" },
                Theme = FilterActionTheme,
                Content = "清除",
                Padding = new Thickness(4, 1),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                IsVisible = false
            };
            AutomationProperties.SetName(clearLink, $"清除{title}筛选");
            clearLink.Click += (_, _) =>
            {
                if (this.selected.Count == 0) return;
                this.selected.Clear();
                this.onChanged();
            };

            var headingLeft = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { RowLabel(title), countBadge, statusText }
            };
            var header = new Grid { ColumnDefinitions = new("*,Auto") };
            header.Children.Add(headingLeft);
            Grid.SetColumn(clearLink, 1);
            header.Children.Add(clearLink);

            View = new StackPanel { Spacing = 6, Children = { header, bodyHost } };
        }

        public void RebuildIfChanged()
        {
            var options = getOptions();
            var emptyHint = options.Length == 0 ? getEmptyHint() : null;
            var status = options.Length > 0 ? getStatusHint() : null;
            statusText.Text = status ?? "";
            statusText.IsVisible = !string.IsNullOrEmpty(status);

            if (renderedOptions is not null
                && renderedOptions.SequenceEqual(options, StringComparer.Ordinal)
                && renderedEmptyHint == emptyHint)
                return;

            renderedOptions = options;
            renderedEmptyHint = emptyHint;
            buttons.Clear();

            if (options.Length == 0)
            {
                bodyHost.Child = new TextBlock { Text = emptyHint ?? "", FontSize = 11, Foreground = StudioTheme.InkSubtle, Margin = new Thickness(0, 0, 0, 2) };
                return;
            }

            var wrap = new WrapPanel();
            foreach (var option in options)
            {
                var value = option;
                Control content;
                if (iconName is not null)
                {
                    content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 4,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new PhosphorIcon(iconName) { Width = 10.5, Height = 10.5, VerticalAlignment = VerticalAlignment.Center },
                            new TextBlock { Text = value, FontSize = 11.5, MaxWidth = 140, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }
                        }
                    };
                }
                else
                {
                    content = new TextBlock { Text = value, FontSize = 11.5, MaxWidth = 140, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                }

                var chip = SegmentToggle($"{title}：{value}", content, "flt-tag");
                chip.Margin = new Thickness(0, 0, 5, 5);
                chip.Click += (_, _) =>
                {
                    if (!selected.Add(value)) selected.Remove(value);
                    onChanged();
                };
                buttons.Add((chip, value));
                wrap.Children.Add(chip);
            }

            bodyHost.Child = new ScrollViewer
            {
                MaxHeight = 62,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = wrap
            };
        }

        public void SyncSelection()
        {
            foreach (var (button, value) in buttons)
            {
                var on = selected.Contains(value);
                button.IsChecked = on;
                button.Classes.Set("active", on);
            }
            var hasSelection = selected.Count > 0;
            clearLink.IsVisible = hasSelection;
            countBadge.IsVisible = hasSelection;
            if (hasSelection) countText.Text = $"已选 {selected.Count}";
        }
    }

    private static string[] DistinctSorted(IEnumerable<string?> values) =>
        values.Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

    private static int CountActiveCriteria(PhotoFilter filter)
    {
        var count = 0;
        if (!string.IsNullOrWhiteSpace(filter.Query)) count++;
        if (filter.Favorite.HasValue) count++;
        if (filter.Rating.HasValue) count++;
        if (filter.Pick.HasValue) count++;
        if (filter.ColorLabel.HasValue) count++;
        if (filter.Tags.Length > 0) count++;
        if (filter.FileTypes.Length > 0) count++;
        if (filter.Cameras.Length > 0) count++;
        if (filter.Shape.HasValue) count++;
        return count;
    }

    private static TextBlock RowLabel(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        FontWeight = FontWeight.Medium,
        Foreground = StudioTheme.InkMuted,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static Border FilterCard(params Control[] rows)
    {
        var stack = new StackPanel();
        foreach (var row in rows) stack.Children.Add(row);
        return new Border
        {
            Background = StudioTheme.DialogGroupSurface,
            BorderBrush = StudioTheme.DialogDivider,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusMd,
            ClipToBounds = true,
            Child = stack
        };
    }

    private static Border CardSlot(Control child, Thickness padding, bool bottomDivider) => new()
    {
        Padding = padding,
        BorderBrush = StudioTheme.DialogDivider,
        BorderThickness = new Thickness(0, 0, 0, bottomDivider ? 1 : 0),
        Child = child
    };

    private static Border FilterRow(string label, Control control, bool bottomDivider)
    {
        var row = new Grid { ColumnDefinitions = new("36,*"), ColumnSpacing = 8 };
        row.Children.Add(RowLabel(label));
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        return CardSlot(row, new Thickness(10, 7), bottomDivider);
    }

    private static Border SegmentedTrack(params ToggleButton[] buttons)
    {
        var grid = new Grid { ColumnSpacing = 2 };
        for (var i = 0; i < buttons.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            buttons[i].HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(buttons[i], i);
            grid.Children.Add(buttons[i]);
        }
        return new Border
        {
            Background = FilterTrackSurface,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(2),
            Height = 28,
            Child = grid
        };
    }

    private static ToggleButton SegmentToggle(string name, Control content, params string[] classes)
    {
        var button = new ToggleButton
        {
            Content = content,
            MinWidth = 0,
            MinHeight = 0,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Transitions = null,
            Theme = FilterToggleTheme
        };
        foreach (var cls in classes) button.Classes.Add(cls);
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static Button InlineClearButton(string label, Action onClick)
    {
        var button = new Button
        {
            Classes = { "flt-clear" },
            Theme = FilterActionTheme,
            Width = 20,
            Height = 20,
            MinWidth = 20,
            MinHeight = 20,
            Padding = default,
            Margin = new Thickness(0, 0, 5, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(999),
            IsVisible = false,
            Content = new PhosphorIcon("x") { Width = 10.5, Height = 10.5 }
        };
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        button.Click += (_, _) => onClick();
        return button;
    }

    private static ControlTheme CreateFilterButtonTheme(Type targetType) => new(targetType)
    {
        Setters =
        {
            new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Button>((parent, scope) =>
            {
                var presenter = new ContentPresenter
                {
                    Name = "PART_ContentPresenter",
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                scope.Register("PART_ContentPresenter", presenter);
                presenter.Bind(ContentPresenter.ContentProperty, parent.GetObservable(ContentControl.ContentProperty));
                presenter.Bind(ContentPresenter.BackgroundProperty, parent.GetObservable(TemplatedControl.BackgroundProperty));
                presenter.Bind(ContentPresenter.BorderBrushProperty, parent.GetObservable(TemplatedControl.BorderBrushProperty));
                presenter.Bind(ContentPresenter.BorderThicknessProperty, parent.GetObservable(TemplatedControl.BorderThicknessProperty));
                presenter.Bind(ContentPresenter.CornerRadiusProperty, parent.GetObservable(TemplatedControl.CornerRadiusProperty));
                presenter.Bind(ContentPresenter.PaddingProperty, parent.GetObservable(TemplatedControl.PaddingProperty));
                presenter.Bind(ContentPresenter.HorizontalContentAlignmentProperty, parent.GetObservable(ContentControl.HorizontalContentAlignmentProperty));
                presenter.Bind(ContentPresenter.VerticalContentAlignmentProperty, parent.GetObservable(ContentControl.VerticalContentAlignmentProperty));
                return presenter;
            }))
        }
    };

    private static void AttachFilterStyles(Control host)
    {
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-seg"))
        {
            Setters =
            {
                new Setter(HeightProperty, 24d),
                new Setter(PaddingProperty, new Thickness(7, 0)),
                new Setter(CornerRadiusProperty, new CornerRadius(5.5)),
                new Setter(BorderThicknessProperty, new Thickness(1)),
                new Setter(BorderBrushProperty, Brushes.Transparent),
                new Setter(BackgroundProperty, Brushes.Transparent),
                new Setter(ForegroundProperty, StudioTheme.InkSecondary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-seg").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, FilterSegmentHover),
                new Setter(ForegroundProperty, StudioTheme.InkPrimary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-seg").Class("active"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.CardSurface),
                new Setter(BorderBrushProperty, StudioTheme.Border),
                new Setter(ForegroundProperty, StudioTheme.InkPrimary),
                new Setter(FontWeightProperty, FontWeight.SemiBold)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-seg").Class("flt-rose").Class("active"))
        {
            Setters =
            {
                new Setter(BorderBrushProperty, FilterRoseBorder),
                new Setter(ForegroundProperty, FilterRoseActive)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-seg").Class("flt-accept").Class("active"))
        {
            Setters =
            {
                new Setter(BorderBrushProperty, FilterAcceptBorder),
                new Setter(ForegroundProperty, StudioTheme.Success)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-seg").Class("flt-reject").Class("active"))
        {
            Setters =
            {
                new Setter(BorderBrushProperty, FilterRejectBorder),
                new Setter(ForegroundProperty, StudioTheme.Danger)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-star"))
        {
            Setters =
            {
                new Setter(WidthProperty, 22d),
                new Setter(HeightProperty, 24d),
                new Setter(PaddingProperty, new Thickness(0)),
                new Setter(CornerRadiusProperty, new CornerRadius(5)),
                new Setter(BackgroundProperty, Brushes.Transparent),
                new Setter(BorderThicknessProperty, new Thickness(0)),
                new Setter(ForegroundProperty, FilterStarMuted)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-star").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, FilterStarHoverSurface),
                new Setter(ForegroundProperty, FilterStarActive)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-star").Class("active"))
        {
            Setters =
            {
                new Setter(ForegroundProperty, FilterStarActive)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-color"))
        {
            Setters =
            {
                new Setter(WidthProperty, 22d),
                new Setter(HeightProperty, 22d),
                new Setter(PaddingProperty, new Thickness(0)),
                new Setter(CornerRadiusProperty, new CornerRadius(11)),
                new Setter(BorderThicknessProperty, new Thickness(1.5)),
                new Setter(BorderBrushProperty, Brushes.Transparent),
                new Setter(BackgroundProperty, Brushes.Transparent)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-color").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, FilterSegmentHover)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-color").Class("active"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.CardSurface),
                new Setter(BorderBrushProperty, StudioTheme.InkPrimary)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-tag"))
        {
            Setters =
            {
                new Setter(HeightProperty, 24d),
                new Setter(PaddingProperty, new Thickness(8, 0)),
                new Setter(CornerRadiusProperty, new CornerRadius(999)),
                new Setter(BorderThicknessProperty, new Thickness(1)),
                new Setter(BackgroundProperty, StudioTheme.CardSurface),
                new Setter(BorderBrushProperty, StudioTheme.Border),
                new Setter(ForegroundProperty, StudioTheme.InkSecondary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-tag").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.HoverSurface),
                new Setter(ForegroundProperty, StudioTheme.InkPrimary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("flt-tag").Class("active"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.AccentSoft),
                new Setter(BorderBrushProperty, FilterTagBorder),
                new Setter(ForegroundProperty, StudioTheme.Accent),
                new Setter(FontWeightProperty, FontWeight.SemiBold)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<Button>().Class("flt-clear"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, Brushes.Transparent),
                new Setter(ForegroundProperty, StudioTheme.InkSubtle)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("flt-clear").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.HoverSurface),
                new Setter(ForegroundProperty, StudioTheme.InkPrimary)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<Button>().Class("flt-link"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, Brushes.Transparent),
                new Setter(ForegroundProperty, StudioTheme.Accent),
                new Setter(CornerRadiusProperty, new CornerRadius(4))
            }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("flt-link").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.AccentSoft)
            }
        });
    }
}
