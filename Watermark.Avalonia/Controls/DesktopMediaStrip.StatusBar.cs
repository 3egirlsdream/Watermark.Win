using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesktopMediaStrip
{
    private const double CollapsedStatusWidth = 540;

    private readonly Grid status = new() { ColumnSpacing = 4 };
    private readonly Grid ordering = new() { ColumnDefinitions = new("Auto,Auto"), ColumnSpacing = 4 };
    private readonly Grid previewTools = new() { ColumnDefinitions = new("Auto,Auto,*,Auto"), VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid zoom = new() { ColumnDefinitions = new("Auto,*,Auto,Auto"), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel selectionActions = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly Popup morePopup = new();
    private readonly Border morePreviewSlot = new();
    private readonly Border moreFilterSlot = new();
    private readonly Border moreMergeSlot = new();
    private readonly Border moreSortSlot = new();
    private readonly Border moreGroupSlot = new();
    private readonly Border moreImportSlot = new();
    private readonly Border moreInfoSlot = new();
    private readonly Border moreSelectAllSlot = new();
    private readonly Border moreClearSelectionSlot = new();
    private readonly Border moreRemoveSelectedSlot = new();

    private Border statusBar = null!;
    private Button mergeButton = null!;
    private TextBlock mergeLabel = null!;
    private Button mergePanelAction = null!;
    private CheckBox? moreIgnoreFormatCheck;
    private Button zoomOut = null!;
    private Button zoomIn = null!;
    private Border viewModes = null!;
    private StackPanel fileActions = null!;
    private Button more = null!;
    private Panel moreHost = null!;
    private Border? orderingDivider;
    private Border? actionsDivider;
    private Border morePreviewDivider = null!;
    private StackPanel moreOrderingSection = null!;
    private Border moreActionsDivider = null!;
    private StackPanel moreActionsSection = null!;
    private TextBlock moreActionsHeading = null!;
    private Grid moreFileActionsGrid = null!;
    private (bool Collapsed, bool InlineLayout, bool FullPreview, bool Overflow, bool NarrowPad, bool Steps, bool ShowMerge, PhotoBrowserViewMode Mode)? statusLayout;

    private Border CreateStatusBar(Border modes)
    {
        viewModes = modes;
        CreateFilterButton();
        CreateMergeButton();
        ordering.Children.Add(sortBy);
        Grid.SetColumn(groupBy, 1);
        ordering.Children.Add(groupBy);
        var picker = CreatePhotoViewPicker();
        zoomOut = ZoomStep(-1);
        zoomIn = ZoomStep(1);
        Grid.SetColumn(inlineSize, 1);
        Grid.SetColumn(zoomIn, 2);
        Grid.SetColumn(picker, 3);
        zoom.Children.Add(zoomOut);
        zoom.Children.Add(inlineSize);
        zoom.Children.Add(zoomIn);
        zoom.Children.Add(picker);
        Grid.SetColumn(zoom, 2);
        previewTools.Children.Add(zoom);
        SetAppearance(savedAppearance);
        fileActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { info, importButton } };
        selectionActions.Children.Add(selectAll);
        selectionActions.Children.Add(clearSelection);
        selectionActions.Children.Add(removeSelected);

        orderingDivider = StatusDivider();
        actionsDivider = StatusDivider();

        more = IconActionButton("更多功能", "sliders-horizontal");
        AutomationProperties.SetAutomationId(more, "desktop-media-more");
        ToolTip.SetTip(more, "展开更多功能");
        more.Click += (_, _) =>
        {
            filterPopup.IsOpen = false;
            if (photoViewPopup.IsOpen) photoViewPopup.IsOpen = false;
            morePopup.IsOpen = !morePopup.IsOpen;
        };

        var orderingRow = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 6 };
        orderingRow.Children.Add(moreSortSlot);
        Grid.SetColumn(moreGroupSlot, 1);
        orderingRow.Children.Add(moreGroupSlot);
        moreIgnoreFormatCheck = new CheckBox
        {
            Content = "忽略文件格式（同名不同格式相邻显示）",
            FontSize = 11.5,
            IsChecked = Options.IgnoreFileFormat
        };
        AutomationProperties.SetAutomationId(moreIgnoreFormatCheck, "desktop-media-ignore-format-panel");
        AutomationProperties.SetName(moreIgnoreFormatCheck, "忽略文件格式");
        ToolTip.SetTip(moreIgnoreFormatCheck, "排序与分组时忽略扩展名，将同名不同格式（如 RAW 与 JPG）的照片排列在一起");
        moreIgnoreFormatCheck.IsCheckedChanged += (_, _) =>
        {
            if (!syncingOptions)
                ChooseOptions(Options with { IgnoreFileFormat = moreIgnoreFormatCheck.IsChecked == true });
        };
        moreOrderingSection = new StackPanel
        {
            Spacing = 6,
            Children = { PopupSectionLabel("排序与分组"), orderingRow, moreIgnoreFormatCheck }
        };

        moreFileActionsGrid = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 6 };
        moreFileActionsGrid.Children.Add(moreFilterSlot);
        Grid.SetColumn(moreImportSlot, 1);
        moreFileActionsGrid.Children.Add(moreImportSlot);
        Grid.SetColumn(moreInfoSlot, 2);
        moreFileActionsGrid.Children.Add(moreInfoSlot);

        var selectionGrid = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 6 };
        selectionGrid.Children.Add(moreSelectAllSlot);
        Grid.SetColumn(moreClearSelectionSlot, 1);
        selectionGrid.Children.Add(moreClearSelectionSlot);
        Grid.SetColumn(moreRemoveSelectedSlot, 2);
        selectionGrid.Children.Add(moreRemoveSelectedSlot);

        moreActionsHeading = PopupSectionLabel("素材操作");
        moreActionsSection = new StackPanel
        {
            Spacing = 6,
            Children = { moreActionsHeading, moreMergeSlot, moreFileActionsGrid, selectionGrid }
        };

        morePreviewDivider = new Border { Height = 1, Background = StudioTheme.DialogDivider };
        moreActionsDivider = new Border { Height = 1, Background = StudioTheme.DialogDivider };

        var morePanelSurface = new Border
        {
            Classes = { "context-submenu-surface" },
            Child = new StackPanel
            {
                Width = 272,
                Spacing = 10,
                Margin = new Thickness(8),
                Children =
                {
                    morePreviewSlot,
                    morePreviewDivider,
                    moreOrderingSection,
                    moreActionsDivider,
                    moreActionsSection
                }
            }
        };
        AutomationProperties.SetAutomationId(morePanelSurface, "desktop-media-more-panel");
        AutomationProperties.SetName(morePanelSurface, "更多功能面板");

        morePopup.PlacementTarget = more;
        morePopup.Placement = PlacementMode.TopEdgeAlignedRight;
        morePopup.OverlayInputPassThroughElement = more;
        morePopup.IsLightDismissEnabled = true;
        morePopup.ShouldUseOverlayLayer = true;
        morePopup.OverlayDismissEventPassThrough = true;
        morePopup.WindowManagerAddShadowHint = false;
        morePopup.Child = morePanelSurface;
        morePopup.Opened += (_, _) => UpdateMoreButtonVisual();
        morePopup.Closed += (_, _) =>
        {
            sortBy.ContextMenu?.Close();
            groupBy.IsDropDownOpen = false;
            CommitAppearance();
            UpdateMoreButtonVisual();
        };
        morePanelSurface.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || groupBy.IsDropDownOpen) return;
            morePopup.IsOpen = false;
            more.Focus();
            e.Handled = true;
        };

        moreHost = new Panel { Children = { more, morePopup } };

        foreach (var control in new Control[] { count, filterHost, mergeButton, ordering, orderingDivider, viewModes, previewTools, actionsDivider, fileActions, selectionActions, moreHost })
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            status.Children.Add(control);
        }
        status.Children.Add(filterPopup);
        statusBar = new Border { Classes = { "status-bar" }, Height = double.NaN, Padding = new Thickness(8, 4), Child = status };
        UpdateStatusLayout(0);
        return statusBar;

        static Border StatusDivider() => new()
        {
            Width = 1,
            Height = 16,
            Margin = new Thickness(2, 0),
            Background = StudioTheme.Border,
            IsHitTestVisible = false
        };
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var pad = availableSize.Width < 390 ? 12 : 16;
        UpdateStatusLayout(availableSize.Width - pad); // Exclude the status bar's horizontal padding.
        return base.MeasureOverride(availableSize);
    }

    private bool toolInputs;

    public void UseToolInputs()
    {
        toolInputs = true;
        allowGalleryView = false;
        galleryModeButton.IsVisible = false;
        if (viewMode == PhotoBrowserViewMode.Gallery) SetViewMode(lastNonGalleryMode, notify: false);
        status.ColumnDefinitions = new("*,Auto");
        foreach (var child in status.Children) child.IsVisible = child == count || child == viewModes;
        Grid.SetColumn(count, 0);
        Grid.SetColumn(viewModes, 1);
    }

    private void UpdateStatusLayout(double width)
    {
        if (toolInputs) return;
        var mode = EffectiveViewMode;
        var isGrid = mode == PhotoBrowserViewMode.Grid;
        var narrowPad = width < 390;
        var compactFilter = width < 230;
        filterLabel.IsVisible = !compactFilter;
        filterButton.Padding = new Thickness(compactFilter ? 5 : 8, 0);
        var collapsed = width < CollapsedStatusWidth;
        var showMerge = !subAlbumActive && !toolInputs && allowGalleryView;
        var compactMerge = width < 960;
        mergeLabel.IsVisible = !compactMerge;
        mergeButton.Padding = new Thickness(compactMerge ? 6 : 8, 0);
        var expandedWidth = collapsed ? width : width - (showMerge ? (compactMerge ? 89 : 115) : 57);
        var inlineLayout = !collapsed && isGrid && expandedWidth >= 590;
        var fullPreview = !collapsed && isGrid && expandedWidth >= 805;
        var overflow = collapsed || expandedWidth < (!isGrid ? 620 : 1140);
        var steps = !collapsed && expandedWidth >= 280;
        if (statusLayout == (collapsed, inlineLayout, fullPreview, overflow, narrowPad, steps, showMerge, mode)) return;
        statusLayout = (collapsed, inlineLayout, fullPreview, overflow, narrowPad, steps, showMerge, mode);

        if (photoViewPopup.IsOpen) photoViewPopup.IsOpen = false;
        if (morePopup.IsOpen) morePopup.IsOpen = false;
        if (filterPopup.IsOpen) filterPopup.IsOpen = false;
        statusBar.Padding = narrowPad ? new Thickness(6, 4) : new Thickness(8, 4);

        // Move the same preview choices between the status bar and the popup surface.
        MoveChoice(layoutChoices, inlineLayout, 0, popupLayoutSlot);
        MoveChoice(densityChoices, fullPreview, 1, popupDensitySlot);
        MoveChoice(glassOption, fullPreview, 3, popupGlassSlot);
        popupLayoutGroup.IsVisible = !inlineLayout;
        popupDensityGroup.IsVisible = !fullPreview;
        popupGlassSlot.IsVisible = !fullPreview;
        popupChoices.IsVisible = !fullPreview;

        // In collapsed mode, host the photo view controls directly inside the unified feature panel.
        MovePreviewContent(collapsed);
        var showMorePreview = collapsed && isGrid;
        morePreviewSlot.IsVisible = showMorePreview;
        moreOrderingSection.IsVisible = overflow;
        moreActionsSection.IsVisible = overflow;
        moreFileActionsGrid.IsVisible = collapsed;
        moreActionsHeading.Text = collapsed ? "素材操作" : "选择操作";
        morePreviewDivider.IsVisible = showMorePreview && (moreOrderingSection.IsVisible || moreActionsSection.IsVisible);
        moreActionsDivider.IsVisible = moreOrderingSection.IsVisible && moreActionsSection.IsVisible;

        // Move ordering controls between the inline bar and the feature panel.
        MoveControl(sortBy, !overflow, ordering, moreSortSlot, gridColumn: 0);
        MoveControl(groupBy, !overflow, ordering, moreGroupSlot, gridColumn: 1);
        sortBy.HorizontalAlignment = overflow ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        groupBy.HorizontalAlignment = overflow ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;

        // Move file & selection actions between the inline bar and the feature panel.
        MoveControl(info, !collapsed, fileActions, moreInfoSlot);
        MoveControl(importButton, !collapsed, fileActions, moreImportSlot);
        StyleActionButton(importButton, "plus", "导入", inPanel: collapsed);
        UpdateInfoButtonVisual();

        MoveControl(selectAll, !overflow, selectionActions, moreSelectAllSlot);
        MoveControl(clearSelection, !overflow, selectionActions, moreClearSelectionSlot);
        MoveControl(removeSelected, !overflow, selectionActions, moreRemoveSelectedSlot);
        StyleActionButton(selectAll, "check-square", "全选", inPanel: overflow);
        StyleActionButton(clearSelection, "x", "取消", inPanel: overflow);
        StyleActionButton(removeSelected, "trash", "移除", inPanel: overflow);

        previewTools.ColumnSpacing = inlineLayout ? 6 : 0;
        photoViewButton.Width = steps ? 68 : 46;
        UpdateSizeLabel(steps);
        zoomIn.IsVisible = zoomOut.IsVisible = steps;

        ordering.IsVisible = !collapsed && !overflow;
        mergeButton.IsVisible = !collapsed && showMerge;
        moreMergeSlot.IsVisible = collapsed && showMerge;
        if (orderingDivider is not null) orderingDivider.IsVisible = !collapsed && !overflow;
        if (actionsDivider is not null) actionsDivider.IsVisible = !collapsed;
        previewTools.IsVisible = !collapsed && isGrid;
        fileActions.IsVisible = !collapsed;
        selectionActions.IsVisible = !collapsed && !overflow;
        moreHost.IsVisible = overflow;

        if (collapsed)
        {
            status.ColumnDefinitions = new("*,Auto,Auto,Auto");
            Place(count, 0);
            Place(filterHost, 1);
            Place(viewModes, 2);
            Place(moreHost, 3);
        }
        else
        {
            status.ColumnDefinitions = new("*,Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto");
            Place(count, 0);
            Place(filterHost, 1);
            Place(mergeButton, 2);
            Place(ordering, 3);
            Place(orderingDivider!, 4);
            Place(viewModes, 5);
            Place(previewTools, 6);
            Place(actionsDivider!, 7);
            Place(fileActions, 8);
            Place(selectionActions, 9);
            Place(moreHost, 10);
        }
        zoom.Width = fullPreview ? 202 : 174;
        UpdateViewModeVisuals();
        UpdateMergeButtonVisual();
        UpdateMoreButtonVisual();

        void MoveChoice(Control control, bool inline, int column, Border popupSlot)
        {
            if (inline)
            {
                if (ReferenceEquals(control.Parent, previewTools)) return;
                Detach(control);
                Grid.SetColumn(control, column);
                previewTools.Children.Add(control);
            }
            else
            {
                if (ReferenceEquals(popupSlot.Child, control)) return;
                Detach(control);
                popupSlot.Child = control;
            }
        }

        void MovePreviewContent(bool inMorePanel)
        {
            var target = inMorePanel ? morePreviewSlot : photoViewPopupSurface;
            if (ReferenceEquals(target.Child, photoViewContent)) return;
            Detach(photoViewContent);
            photoViewContent.Width = inMorePanel ? double.NaN : 264;
            photoViewContent.Margin = inMorePanel ? default : new Thickness(8, 8);
            target.Child = photoViewContent;
        }

        static void MoveControl(Control control, bool inline, Panel inlineParent, Border panelSlot, int? gridColumn = null)
        {
            if (inline)
            {
                if (ReferenceEquals(control.Parent, inlineParent)) return;
                Detach(control);
                if (gridColumn is { } col) Grid.SetColumn(control, col);
                inlineParent.Children.Add(control);
            }
            else
            {
                if (ReferenceEquals(panelSlot.Child, control)) return;
                Detach(control);
                panelSlot.Child = control;
            }
        }

        static void Detach(Control control)
        {
            if (control.Parent is Border border && ReferenceEquals(border.Child, control)) border.Child = null;
            else if (control.Parent is Panel panel) panel.Children.Remove(control);
        }

        static void Place(Control control, int column)
        {
            Grid.SetColumn(control, column);
            Grid.SetRow(control, 0);
            Grid.SetColumnSpan(control, 1);
        }
    }

    private void CreateMergeButton()
    {
        mergeLabel = new TextBlock { Text = "合并显示", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        mergeButton = new Button
        {
            Classes = { "secondary", "compact" },
            Height = 28,
            MinHeight = 28,
            MinWidth = 28,
            Padding = new Thickness(8, 0),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new PhosphorIcon("stack") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center },
                    mergeLabel
                }
            }
        };
        AutomationProperties.SetName(mergeButton, "合并显示");
        AutomationProperties.SetAutomationId(mergeButton, "desktop-media-merge");
        mergeButton.Click += (_, _) => SetMergePhotos(!mergePhotos, notify: true);

        mergePanelAction = IconActionButton("合并显示", "stack", () =>
        {
            morePopup.IsOpen = false;
            SetMergePhotos(!mergePhotos, notify: true);
        });
        StyleActionButton(mergePanelAction, "stack", "合并显示", inPanel: true);
        AutomationProperties.SetAutomationId(mergePanelAction, "desktop-media-merge-panel");
        moreMergeSlot.Child = mergePanelAction;
        UpdateMergeButtonVisual();
    }

    private void UpdateMergeButtonVisual()
    {
        if (mergeButton is null) return;
        var active = mergePhotos && !subAlbumActive;
        var tip = active ? "已开启合并显示（点击展开所有照片）" : "合并显示同组 RAW+JPG 及连拍/包围曝光照片";
        ToolTip.SetTip(mergeButton, tip);
        ToolTip.SetTip(mergePanelAction, tip);
        mergeButton.Foreground = active ? StudioTheme.Accent : StudioTheme.InkPrimary;
        if (active) mergeButton.Background = StudioTheme.AccentSoft;
        else mergeButton.ClearValue(BackgroundProperty);

        if (mergePanelAction is not null)
        {
            StyleActionButton(mergePanelAction, "stack", active ? "已开启合并显示" : "合并显示", inPanel: true);
            if (active)
            {
                mergePanelAction.Foreground = StudioTheme.Accent;
                mergePanelAction.Background = StudioTheme.AccentSoft;
            }
            else
            {
                mergePanelAction.ClearValue(Button.ForegroundProperty);
                mergePanelAction.ClearValue(Button.BackgroundProperty);
            }
        }
        UpdateMoreButtonVisual();
    }

    private void UpdateMoreButtonVisual()
    {
        if (more is null) return;
        var open = morePopup.IsOpen;
        var collapsed = statusLayout?.Collapsed ?? false;
        var filterActive = collapsed && Filter != PhotoFilter.All;
        var mergeActive = collapsed && mergePhotos && !subAlbumActive && !toolInputs && allowGalleryView;
        ToolTip.SetTip(more, open ? "收起更多功能" : filterActive || mergeActive ? "展开更多功能（已启用筛选或合并显示）" : "展开更多功能");
        if (open || filterActive || mergeActive)
        {
            more.Foreground = StudioTheme.Accent;
            more.Background = StudioTheme.AccentSoft;
        }
        else
        {
            more.ClearValue(Button.ForegroundProperty);
            more.ClearValue(Button.BackgroundProperty);
        }
    }

    private void UpdateInfoButtonVisual()
    {
        var label = infoVisible ? "收起详情面板" : "展开详情面板";
        AutomationProperties.SetName(info, label);
        ToolTip.SetTip(info, label);
        var inPanel = statusLayout?.Collapsed ?? false;
        StyleActionButton(info, "info", infoVisible ? "收起" : "详情", inPanel);
        if (infoVisible)
        {
            info.Foreground = StudioTheme.Accent;
            info.Background = StudioTheme.AccentSoft;
        }
        else if (inPanel)
        {
            info.ClearValue(Button.ForegroundProperty);
            info.ClearValue(Button.BackgroundProperty);
        }
        else
        {
            info.Foreground = StudioTheme.InkSecondary;
            info.Background = Brushes.Transparent;
        }
    }

    private static void StyleActionButton(Button button, string iconName, string label, bool inPanel)
    {
        button.Classes.Set("icon-action", !inPanel);
        button.Classes.Set("secondary", inPanel);
        if (inPanel)
        {
            button.Width = double.NaN;
            button.MinWidth = 0;
            button.Height = button.MinHeight = 30;
            button.Padding = new Thickness(8, 0);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new PhosphorIcon(iconName) { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = label, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center }
                }
            };
        }
        else
        {
            button.Width = button.MinWidth = 28;
            button.Height = button.MinHeight = 28;
            button.Padding = new Thickness(5);
            button.HorizontalAlignment = HorizontalAlignment.Center;
            button.Content = new PhosphorIcon(iconName) { Width = 15, Height = 15 };
        }
    }
}
