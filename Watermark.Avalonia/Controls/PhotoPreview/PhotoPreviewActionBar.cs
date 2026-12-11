using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

public sealed record PhotoPreviewActionBarState
{
    public string? CounterText { get; init; }
    public string? FileName { get; init; }
    public string? MetaText { get; init; }
    public bool CompactIdentity { get; init; }
    public IReadOnlyList<string>? Tags { get; init; }
    public bool ShowZoom { get; init; }
    public bool IsZoomed { get; init; }
    public bool IsZoomEnabled { get; init; } = true;
    public bool ShowRotate { get; init; }
    public bool ShowCheckerboard { get; init; }
    public bool IsCheckerboardChecked { get; init; }
    public bool ShowCopyImage { get; init; }
    public bool ShowFavorite { get; init; }
    public bool IsFavorite { get; init; }
    public bool ShowTag { get; init; }
    public bool ShowEditWatermark { get; init; }
    public bool ShowColorGrade { get; init; }
    public bool ShowExpandAction { get; init; }
    public string ExpandActionIcon { get; init; } = "corners-out";
    public string ExpandActionTip { get; init; } = "打开看图页面";
    public bool ShowInfoToggle { get; init; }
    public bool IsInfoVisible { get; init; }
    public bool ShowDelete { get; init; }
    public bool ShowReveal { get; init; }
    public bool ShowOpenDefault { get; init; }
    public bool ShowCopyPath { get; init; }
}

/// <summary>
/// Unified floating liquid-glass pill action bar migrated from FKFinder PreviewActionBar,
/// styled with Phosphor Icons and Watermark photo actions.
/// </summary>
public sealed class PhotoPreviewActionBar : UserControl
{
    private static readonly IBrush[] TagDotBrushes =
    [
        StudioTheme.Brush("#2463D4"),
        StudioTheme.Brush("#23784D"),
        StudioTheme.Brush("#E09100"),
        StudioTheme.Brush("#D1344B"),
        StudioTheme.Brush("#7B52D1")
    ];

    private readonly Border barSurface;
    private readonly StackPanel contextCluster;
    private readonly Border counterPill;
    private readonly TextBlock counterText;
    private readonly StackPanel identityStack;
    private readonly TextBlock nameText;
    private readonly TextBlock metaText;
    private readonly StackPanel tagDotsPanel;
    private readonly Border contextDivider;
    private readonly StackPanel actionButtons;

    private readonly ToggleButton zoomButton;
    private bool zoomIconIsZoomed;
    private readonly Button rotateButton;
    private readonly ToggleButton checkerButton;
    private readonly Button copyImageButton;
    private readonly ToggleButton favoriteButton;
    private readonly Button tagButton;
    private readonly Button editWatermarkButton;
    private readonly Button colorGradeButton;
    private readonly Button expandButton;
    private string expandIconName = "corners-out";
    private readonly ToggleButton infoButton;
    private readonly Button deleteButton;
    private readonly Button moreButton;
    private readonly ContextMenu moreMenu;

    private bool syncing;
    private double availableWidth = double.PositiveInfinity;
    private PhotoPreviewActionBarState state = new();

    public bool HasVisibleContent { get; private set; }
    public bool IsAnyPopupOpen => moreMenu.IsOpen;

    public event Action? ZoomClicked;
    public event Action? RotateClicked;
    public event Action<bool>? CheckerboardToggled;
    public event Action? CopyImageClicked;
    public event Action? FavoriteClicked;
    public event Action? TagClicked;
    public event Action? EditWatermarkClicked;
    public event Action? ColorGradeClicked;
    public event Action? ExpandClicked;
    public event Action? InfoClicked;
    public event Action? DeleteClicked;
    public event Action? RevealClicked;
    public event Action? OpenDefaultClicked;
    public event Action? CopyPathClicked;

    public PhotoPreviewActionBar()
    {
        ClipToBounds = false;

        counterText = new TextBlock { Classes = { "gallery-counter-text" } };
        counterPill = new Border { Classes = { "gallery-counter-pill" }, IsVisible = false, Child = counterText };

        nameText = new TextBlock
        {
            Classes = { "gallery-bar-name" },
            MaxWidth = 190,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        metaText = new TextBlock
        {
            Classes = { "gallery-bar-meta" },
            MaxWidth = 240,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        identityStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { nameText, metaText }
        };

        tagDotsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false
        };

        contextCluster = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { counterPill, identityStack, tagDotsPanel }
        };

        contextDivider = new Border { Classes = { "gallery-bar-divider" }, IsVisible = false };

        zoomButton = CreateToggle("缩放图片 (Z)", new PhosphorIcon("corners-out") { Width = 15, Height = 15 },
            () => { if (!syncing) ZoomClicked?.Invoke(); }, "preview-bar-zoom");
        rotateButton = CreateAction("顺时针旋转 90° (R)", "arrow-clockwise", () => RotateClicked?.Invoke(), "preview-bar-rotate");
        checkerButton = CreateToggle("透明棋盘背景 (C)", new PhosphorIcon("grid-nine") { Width = 15, Height = 15 },
            () => { if (!syncing) CheckerboardToggled?.Invoke(checkerButton?.IsChecked == true); }, "preview-bar-checker");
        copyImageButton = CreateAction("复制图片", "copy", () => CopyImageClicked?.Invoke(), "preview-bar-copy");
        favoriteButton = CreateToggle("收藏 (F)", new PhosphorIcon("heart") { Width = 15, Height = 15 },
            () => { if (!syncing) FavoriteClicked?.Invoke(); }, "preview-bar-favorite");
        favoriteButton.Classes.Add("favorite-active");
        tagButton = CreateAction("标签 (T)", "tag", () => TagClicked?.Invoke(), "preview-bar-tag");
        editWatermarkButton = CreateAction("水印编辑 (Enter)", "magic-wand", () => EditWatermarkClicked?.Invoke(), "preview-bar-watermark");
        colorGradeButton = CreateAction("照片调色", "sliders-horizontal", () => ColorGradeClicked?.Invoke(), "preview-bar-color");

        expandButton = new Button
        {
            Classes = { "ghost", "gallery-bar-btn" },
            Content = new PhosphorIcon(expandIconName) { Width = 15, Height = 15 },
            IsVisible = false
        };
        AutomationProperties.SetAutomationId(expandButton, "preview-bar-expand");
        expandButton.Click += (_, _) => ExpandClicked?.Invoke();

        infoButton = CreateToggle("详细信息面板 (I)", new PhosphorIcon("info") { Width = 15, Height = 15 },
            () => { if (!syncing) InfoClicked?.Invoke(); }, "preview-bar-info");
        deleteButton = CreateAction("移到废纸篓 / 移除", "trash", () => DeleteClicked?.Invoke(), "preview-bar-delete");
        deleteButton.Classes.Add("danger-action");

        moreMenu = new ContextMenu { Placement = PlacementMode.TopEdgeAlignedRight };
        moreButton = CreateAction("更多操作", "dots-three", () =>
        {
            if (moreMenu.IsOpen) { moreMenu.Close(); return; }
            RebuildMoreMenu();
            moreMenu.Open(moreButton);
        }, "preview-bar-more");
        moreMenu.Opened += (_, _) => moreButton.Classes.Set("dropdown-open", true);
        moreMenu.Closed += (_, _) => moreButton.Classes.Set("dropdown-open", false);

        actionButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                zoomButton, rotateButton, checkerButton, copyImageButton,
                favoriteButton, tagButton, editWatermarkButton, colorGradeButton,
                expandButton, infoButton, deleteButton, moreButton
            }
        };

        barSurface = new Border
        {
            Classes = { "gallery-floating-bar" },
            ClipToBounds = false,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { contextCluster, contextDivider, actionButtons }
            }
        };

        Content = barSurface;
    }

    public void ApplyState(PhotoPreviewActionBarState next)
    {
        state = next;
        syncing = true;
        try
        {
            counterText.Text = next.CounterText ?? string.Empty;
            counterPill.IsVisible = !string.IsNullOrWhiteSpace(next.CounterText);

            nameText.Text = next.FileName ?? string.Empty;
            ToolTip.SetTip(nameText, next.FileName);
            metaText.Text = next.MetaText ?? string.Empty;

            UpdateTagDots(next.Tags);

            zoomButton.IsVisible = next.ShowZoom;
            zoomButton.IsEnabled = next.IsZoomEnabled;
            zoomButton.IsChecked = next.ShowZoom && next.IsZoomed;
            if (zoomIconIsZoomed != next.IsZoomed)
            {
                zoomIconIsZoomed = next.IsZoomed;
                zoomButton.Content = new PhosphorIcon(next.IsZoomed ? "corners-in" : "corners-out") { Width = 15, Height = 15 };
            }
            ToolTip.SetTip(zoomButton, next.IsZoomed ? "适应窗口 (Z)" : "放大查看 (Z)");

            rotateButton.IsVisible = next.ShowRotate;
            checkerButton.IsVisible = next.ShowCheckerboard;
            checkerButton.IsChecked = next.ShowCheckerboard && next.IsCheckerboardChecked;
            copyImageButton.IsVisible = next.ShowCopyImage;

            favoriteButton.IsVisible = next.ShowFavorite;
            favoriteButton.IsChecked = next.ShowFavorite && next.IsFavorite;
            ToolTip.SetTip(favoriteButton, next.IsFavorite ? "取消收藏 (F)" : "收藏 (F)");

            tagButton.IsVisible = next.ShowTag;
            editWatermarkButton.IsVisible = next.ShowEditWatermark;
            colorGradeButton.IsVisible = next.ShowColorGrade;

            expandButton.IsVisible = next.ShowExpandAction;
            if (next.ShowExpandAction)
            {
                if (!string.Equals(expandIconName, next.ExpandActionIcon, StringComparison.Ordinal))
                {
                    expandIconName = next.ExpandActionIcon;
                    expandButton.Content = new PhosphorIcon(expandIconName) { Width = 15, Height = 15 };
                }
                AutomationProperties.SetName(expandButton, next.ExpandActionTip);
                ToolTip.SetTip(expandButton, next.ExpandActionTip);
            }

            infoButton.IsVisible = next.ShowInfoToggle;
            infoButton.IsChecked = next.ShowInfoToggle && next.IsInfoVisible;
            deleteButton.IsVisible = next.ShowDelete;
            moreButton.IsVisible = next.ShowReveal || next.ShowOpenDefault || next.ShowCopyPath;
        }
        finally
        {
            syncing = false;
        }

        UpdateResponsiveLayout();
    }

    public void UpdateAvailableWidth(double width)
    {
        var next = width > 0 ? width : double.PositiveInfinity;
        if (Math.Abs(availableWidth - next) < 0.5 || (double.IsPositiveInfinity(availableWidth) && double.IsPositiveInfinity(next)))
            return;
        availableWidth = next;
        UpdateResponsiveLayout();
    }

    public void SetInteracting(bool interacting)
    {
        FKPopupGlass.SetIsBlurSuspended(barSurface, interacting);
    }

    public void ClosePopups()
    {
        if (moreMenu.IsOpen) moreMenu.Close();
    }

    private void UpdateTagDots(IReadOnlyList<string>? tags)
    {
        tagDotsPanel.Children.Clear();
        if (tags is null || tags.Count == 0)
        {
            tagDotsPanel.IsVisible = false;
            return;
        }
        var shown = Math.Min(tags.Count, 5);
        for (var i = 0; i < shown; i++)
        {
            var hash = (uint)StringComparer.OrdinalIgnoreCase.GetHashCode(tags[i]);
            tagDotsPanel.Children.Add(new Border
            {
                Classes = { "gallery-tag-dot" },
                Background = TagDotBrushes[hash % TagDotBrushes.Length]
            });
        }
        ToolTip.SetTip(tagDotsPanel, string.Join(" · ", tags));
        tagDotsPanel.IsVisible = true;
    }

    private void UpdateResponsiveLayout()
    {
        var compact = state.CompactIdentity;
        var showName = !compact && availableWidth >= 560 && !string.IsNullOrWhiteSpace(state.FileName);
        var showMeta = !compact && availableWidth >= 740 && !string.IsNullOrWhiteSpace(state.MetaText);
        if (compact && string.IsNullOrWhiteSpace(state.FileName) && availableWidth >= 560 && !string.IsNullOrWhiteSpace(state.MetaText))
            showMeta = true;

        nameText.IsVisible = showName;
        metaText.IsVisible = showMeta;
        identityStack.IsVisible = showName || showMeta;

        var hasContext = counterPill.IsVisible || identityStack.IsVisible || tagDotsPanel.IsVisible;
        contextCluster.IsVisible = hasContext;

        var hasActions = actionButtons.Children.Any(c => c.IsVisible);
        contextDivider.IsVisible = hasContext && hasActions;
        HasVisibleContent = hasContext || hasActions;
    }

    private void RebuildMoreMenu()
    {
        var items = new List<Control>();
        if (state.ShowReveal)
            items.Add(CreateMenuItem(OperatingSystem.IsMacOS() ? "在访达中显示" : "在文件资源管理器中显示", "folder-open", () => RevealClicked?.Invoke()));
        if (state.ShowOpenDefault)
            items.Add(CreateMenuItem("用默认应用打开", "arrow-square-out", () => OpenDefaultClicked?.Invoke()));
        if (state.ShowCopyPath)
            items.Add(CreateMenuItem("复制文件路径", "paperclip", () => CopyPathClicked?.Invoke()));
        moreMenu.ItemsSource = items;
    }

    private static MenuItem CreateMenuItem(string header, string icon, Action action)
    {
        var item = new MenuItem
        {
            Header = header,
            Icon = new PhosphorIcon(icon) { Width = 15, Height = 15 }
        };
        item.Click += (_, _) => action();
        return item;
    }

    private static Button CreateAction(string label, string iconName, Action onClick, string automationId)
    {
        var button = new Button
        {
            Classes = { "ghost", "gallery-bar-btn" },
            Content = new PhosphorIcon(iconName) { Width = 15, Height = 15 },
            IsVisible = false
        };
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetAutomationId(button, automationId);
        ToolTip.SetTip(button, label);
        button.Click += (_, _) => onClick();
        return button;
    }

    private static ToggleButton CreateToggle(string label, Control icon, Action onClick, string automationId)
    {
        var button = new ToggleButton
        {
            Classes = { "ghost", "gallery-bar-btn" },
            Content = icon,
            IsVisible = false
        };
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetAutomationId(button, automationId);
        ToolTip.SetTip(button, label);
        button.Click += (_, _) => onClick();
        return button;
    }
}
