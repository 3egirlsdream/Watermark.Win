using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>
/// Full-stage built-in image viewer page opened on photo double-click:
/// top navigation/action bar, central PhotoPreviewStage, floating liquid-glass PhotoPreviewActionBar,
/// and docked right-side DetailsHost slot for seamless EXIF/organization inspection.
/// </summary>
public sealed class DesktopPhotoViewerOverlay : UserControl
{
    private readonly Grid root;
    private readonly Border headerBar;
    private readonly Border counterPill;
    private readonly TextBlock counterText;
    private readonly TextBlock titleText;
    private readonly TextBlock subtitleText;
    private readonly Button watermarkButton;
    private readonly Button colorGradeButton;
    private readonly ToggleButton infoButton;
    private readonly Grid bodyGrid;
    private readonly Grid stageHost;
    private readonly PhotoPreviewStage stage = new();
    private readonly PhotoPreviewActionBar actionBar = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(14, 0, 14, 14),
        IsVisible = false
    };
    private readonly Grid detailsHost = new() { Width = 335, IsVisible = false };

    private IReadOnlyList<DesktopAssetRow> rows = [];
    private int currentIndex = -1;
    private string? currentId;
    private IInputElement? previousFocus;
    private bool infoVisible;
    private bool syncingHeader;

    public PhotoPreviewStage Stage => stage;
    public PhotoPreviewActionBar ActionBar => actionBar;
    public Grid DetailsHost => detailsHost;
    public string? CurrentPhotoId => currentId;

    public Func<DesktopAssetRow, PhotoPreviewHostCapabilities>? GetCapabilities { get; set; }
    public Func<bool>? ReduceMotion
    {
        get => stage.ReduceMotion;
        set => stage.ReduceMotion = value;
    }

    public event Action<string>? CurrentPhotoChanged;
    public event Action<string>? CopyImageRequested;
    public event Action<string>? FavoriteRequested;
    public event Action<string>? TagRequested;
    public event Action<string>? EditWatermarkRequested;
    public event Action<string>? ColorGradeRequested;
    public event Action? InfoRequested;
    public event Action<string>? DeleteRequested;
    public event Action<string>? RevealRequested;
    public event Action<string>? OpenDefaultRequested;
    public event Action<string>? CopyPathRequested;
    public event Action? Closed;

    public DesktopPhotoViewerOverlay(bool showEmbeddedBackButton = true)
    {
        Focusable = true;
        IsVisible = false;
        ZIndex = 15;

        var backButton = new Button
        {
            Classes = { "ghost", "compact" },
            Height = 28,
            MinHeight = 28,
            Padding = new Thickness(8, 0, 10, 0),
            IsVisible = showEmbeddedBackButton,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new PhosphorIcon("arrow-left") { Width = 14, Height = 14 },
                    new TextBlock { Text = "返回", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        AutomationProperties.SetName(backButton, "退出看图");
        AutomationProperties.SetAutomationId(backButton, "photo-viewer-back");
        ToolTip.SetTip(backButton, "返回 (Esc)");
        backButton.Click += (_, _) => Close();

        counterText = new TextBlock { Classes = { "gallery-counter-text" } };
        counterPill = new Border { Classes = { "gallery-counter-pill" }, IsVisible = false, Child = counterText };

        var leftCluster = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { backButton, counterPill }
        };

        titleText = new TextBlock
        {
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkPrimary,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        subtitleText = new TextBlock
        {
            FontSize = 11,
            Foreground = StudioTheme.InkMuted,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var centerCluster = new StackPanel
        {
            Spacing = 1,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0),
            Children = { titleText, subtitleText }
        };

        watermarkButton = CreateToolbarPill("水印编辑", "magic-wand", primary: true, () =>
        {
            if (currentId is { } id) EditWatermarkRequested?.Invoke(id);
        }, "photo-viewer-edit-watermark");

        colorGradeButton = CreateToolbarPill("照片调色", "sliders-horizontal", primary: false, () =>
        {
            if (currentId is { } id) ColorGradeRequested?.Invoke(id);
        }, "photo-viewer-color-grade");

        infoButton = new ToggleButton
        {
            Classes = { "ghost", "gallery-bar-btn" },
            Content = new PhosphorIcon("info") { Width = 15, Height = 15 }
        };
        AutomationProperties.SetName(infoButton, "详细信息面板");
        AutomationProperties.SetAutomationId(infoButton, "photo-viewer-info");
        ToolTip.SetTip(infoButton, "详细信息面板 (I)");
        infoButton.Click += (_, _) => { if (!syncingHeader) InfoRequested?.Invoke(); };

        var rightCluster = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { colorGradeButton, watermarkButton, infoButton }
        };

        var headerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Margin = new Thickness(12, 6, 12, 6)
        };
        headerGrid.Children.Add(leftCluster);
        Grid.SetColumn(centerCluster, 1);
        headerGrid.Children.Add(centerCluster);
        Grid.SetColumn(rightCluster, 2);
        headerGrid.Children.Add(rightCluster);

        headerBar = new Border
        {
            Background = StudioTheme.TitleBarSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = headerGrid
        };

        stage.SetStageMargins(
            new Thickness(18, 12, 18, 72),
            new Thickness(12, 0, 0, 36),
            new Thickness(0, 0, 12, 36));
        stage.PreviousRequested += () => Step(-1);
        stage.NextRequested += () => Step(1);
        stage.StateChanged += SyncPresentation;

        stageHost = new Grid { ClipToBounds = true };
        stageHost[!Panel.BackgroundProperty] = stageHost.GetResourceObservable("GalleryStageBrush").ToBinding();
        stageHost.Children.Add(stage);
        stageHost.Children.Add(actionBar);
        stageHost.SizeChanged += (_, _) => actionBar.UpdateAvailableWidth(stageHost.Bounds.Width);

        bodyGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        bodyGrid.Children.Add(stageHost);
        Grid.SetColumn(detailsHost, 1);
        bodyGrid.Children.Add(detailsHost);
        Grid.SetRow(bodyGrid, 1);

        root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        root.Children.Add(headerBar);
        root.Children.Add(bodyGrid);

        Content = root;
        AutomationProperties.SetAutomationId(this, "desktop-photo-viewer-overlay");
        AutomationProperties.SetName(this, "内置看图页面");

        ConfigureActionBar();
    }

    public void ConfigureImagePipeline(
        Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? tryAcquireInstant,
        Func<DesktopAssetRow, int, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? loadStage,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>>? loadFullRes,
        Func<DesktopAssetRow, CancellationToken, Task>? prefetch)
    {
        stage.TryAcquireInstant = tryAcquireInstant;
        stage.LoadStageAsync = loadStage;
        stage.LoadFullResolutionAsync = loadFullRes;
        stage.PrefetchAsync = prefetch;
    }

    public void SetInfoVisible(bool visible)
    {
        infoVisible = visible;
        detailsHost.IsVisible = IsVisible && visible;
        SyncPresentation();
    }

    public void Open(IReadOnlyList<DesktopAssetRow> visibleRows, string photoId)
    {
        if (visibleRows.Count == 0) return;
        var index = FindIndex(visibleRows, photoId);
        if (index < 0) index = 0;

        var wasVisible = IsVisible;
        if (!wasVisible)
        {
            previousFocus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            stage.ResetSessionOverrides();
        }

        rows = visibleRows;
        IsVisible = true;
        detailsHost.IsVisible = infoVisible;
        SelectIndex(index, animateDirection: 0);

        if (!wasVisible)
        {
            UpdateLayout();
            FKViewMotion.AnimateEnter(root, fromScale: 0.985, fromOpacity: 0, durationMs: 170, reduceMotion: ReduceMotion);
        }
        Focus();
    }

    public void SyncRows(IReadOnlyList<DesktopAssetRow> visibleRows)
    {
        if (!IsVisible) return;
        rows = visibleRows;
        if (rows.Count == 0)
        {
            Close();
            return;
        }
        var nextIndex = currentId is not null ? FindIndex(rows, currentId) : -1;
        if (nextIndex < 0)
            nextIndex = Math.Clamp(currentIndex, 0, rows.Count - 1);
        SelectIndex(nextIndex, animateDirection: 0);
    }

    public void RefreshState()
    {
        if (IsVisible) SyncPresentation();
    }

    public void Close()
    {
        if (!IsVisible && currentId is null) return;
        actionBar.ClosePopups();
        IsVisible = false;
        detailsHost.IsVisible = false;
        rows = [];
        currentIndex = -1;
        currentId = null;
        stage.Clear();
        stage.ResetSessionOverrides();
        var restore = previousFocus;
        previousFocus = null;
        Closed?.Invoke();
        restore?.Focus();
    }

    public void Step(int delta)
    {
        if (!IsVisible || rows.Count == 0) return;
        var next = Math.Clamp(currentIndex + delta, 0, rows.Count - 1);
        if (next != currentIndex)
            SelectIndex(next, animateDirection: Math.Sign(delta));
    }

    public bool TryHandleKeyDown(KeyEventArgs e)
    {
        if (!IsVisible || e.Handled) return false;

        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            if (actionBar.IsAnyPopupOpen)
            {
                actionBar.ClosePopups();
                return e.Handled = true;
            }
            if (stage.IsZoomed)
            {
                stage.ResetZoom();
                return e.Handled = true;
            }
            Close();
            return e.Handled = true;
        }

        if (e.Key == Key.R && stage.HasImage && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            stage.Rotate(e.KeyModifiers == KeyModifiers.Shift ? -90 : 90);
            return e.Handled = true;
        }

        var command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (command && e.Key is Key.D0 or Key.NumPad0)
        {
            stage.ResetZoom();
            return e.Handled = true;
        }

        if (e.KeyModifiers != KeyModifiers.None) return false;

        switch (e.Key)
        {
            case Key.Left:
                Step(-1);
                return e.Handled = true;
            case Key.Right:
                Step(1);
                return e.Handled = true;
            case Key.Home:
                SelectIndex(0, animateDirection: -1);
                return e.Handled = true;
            case Key.End:
                SelectIndex(rows.Count - 1, animateDirection: 1);
                return e.Handled = true;
            case Key.Z when stage.HasImage:
                stage.ToggleZoom();
                return e.Handled = true;
            case Key.OemPlus or Key.Add when stage.HasImage:
                stage.ZoomIn();
                return e.Handled = true;
            case Key.OemMinus or Key.Subtract when stage.HasImage:
                stage.ZoomOut();
                return e.Handled = true;
            case Key.C when stage.HasImage:
                stage.SetCheckerboardOverride(!stage.ShowCheckerboard);
                SyncPresentation();
                return e.Handled = true;
            case Key.I:
                InfoRequested?.Invoke();
                return e.Handled = true;
            case Key.T when currentId is { } tagId:
                TagRequested?.Invoke(tagId);
                return e.Handled = true;
            default:
                return false;
        }
    }

    private void SelectIndex(int index, int animateDirection)
    {
        index = Math.Clamp(index, 0, rows.Count - 1);
        var row = rows[index];
        var same = currentId == row.Id
            && stage.CurrentRow is { } activeRow
            && string.Equals(activeRow.Id, row.Id, StringComparison.Ordinal)
            && string.Equals(activeRow.ThumbnailKey, row.ThumbnailKey, StringComparison.Ordinal)
            && activeRow.Offline == row.Offline;
        currentIndex = index;
        currentId = row.Id;

        stage.SetNavigationState(rows.Count > 1 && index > 0, rows.Count > 1 && index < rows.Count - 1);
        CurrentPhotoChanged?.Invoke(row.Id);

        if (same)
        {
            stage.UpdateRowMetadata(row);
            SyncPresentation();
            return;
        }

        var prefetchIndex = animateDirection < 0 ? index - 1 : index + 1;
        var prefetchRow = prefetchIndex >= 0 && prefetchIndex < rows.Count ? rows[prefetchIndex] : null;
        actionBar.ClosePopups();
        SyncPresentation();
        _ = stage.ShowAsync(row, debounceMs: 0, stepDirection: animateDirection, prefetchRow: prefetchRow);
    }

    private void SyncPresentation()
    {
        if (currentIndex < 0 || currentIndex >= rows.Count)
        {
            actionBar.IsVisible = false;
            return;
        }

        var row = rows[currentIndex];
        var caps = GetCapabilities?.Invoke(row) ?? new PhotoPreviewHostCapabilities();
        var hasImage = stage.HasImage;
        var notes = row.Facts?.Notes;

        counterText.Text = $"{currentIndex + 1} / {rows.Count}";
        counterPill.IsVisible = rows.Count > 0;
        titleText.Text = row.DisplayName;
        var exif = PhotoPreviewMetadataFormatter.BuildExifSubtitle(row, stage.DisplayedPixelSize);
        subtitleText.Text = string.IsNullOrWhiteSpace(exif) ? row.FileType : exif;
        subtitleText.IsVisible = !string.IsNullOrWhiteSpace(subtitleText.Text);

        syncingHeader = true;
        try
        {
            watermarkButton.IsVisible = caps.CanEditWatermark;
            colorGradeButton.IsVisible = caps.CanColorGrade;
            infoButton.IsChecked = infoVisible;
        }
        finally { syncingHeader = false; }

        actionBar.ApplyState(new PhotoPreviewActionBarState
        {
            CounterText = null,
            FileName = null,
            MetaText = PhotoPreviewMetadataFormatter.BuildBarMeta(row, stage.DisplayedPixelSize, stage.RotationDegrees, stage.ZoomFactor),
            CompactIdentity = true,
            Tags = notes?.Tags,
            ShowZoom = hasImage,
            IsZoomed = hasImage && stage.IsZoomed,
            IsZoomEnabled = hasImage,
            ShowRotate = hasImage,
            ShowCheckerboard = hasImage,
            IsCheckerboardChecked = hasImage && stage.ShowCheckerboard,
            ShowCopyImage = hasImage && caps.CanCopyImage,
            ShowFavorite = caps.CanFavorite,
            IsFavorite = notes?.Favorite == true,
            ShowTag = caps.CanTag,
            ShowEditWatermark = caps.CanEditWatermark,
            ShowColorGrade = caps.CanColorGrade,
            ShowExpandAction = false,
            ShowInfoToggle = true,
            IsInfoVisible = infoVisible,
            ShowDelete = caps.CanDelete,
            ShowReveal = caps.CanReveal,
            ShowOpenDefault = caps.CanOpenDefault,
            ShowCopyPath = caps.CanCopyPath
        });
        actionBar.UpdateAvailableWidth(stageHost.Bounds.Width);
        actionBar.IsVisible = actionBar.HasVisibleContent;
    }

    private void ConfigureActionBar()
    {
        actionBar.ZoomClicked += () => stage.ToggleZoom();
        actionBar.RotateClicked += () => stage.Rotate(90);
        actionBar.CheckerboardToggled += enabled =>
        {
            stage.SetCheckerboardOverride(enabled);
            SyncPresentation();
        };
        actionBar.CopyImageClicked += () => { if (currentId is { } id) CopyImageRequested?.Invoke(id); };
        actionBar.FavoriteClicked += () => { if (currentId is { } id) FavoriteRequested?.Invoke(id); };
        actionBar.TagClicked += () => { if (currentId is { } id) TagRequested?.Invoke(id); };
        actionBar.EditWatermarkClicked += () => { if (currentId is { } id) EditWatermarkRequested?.Invoke(id); };
        actionBar.ColorGradeClicked += () => { if (currentId is { } id) ColorGradeRequested?.Invoke(id); };
        actionBar.InfoClicked += () => InfoRequested?.Invoke();
        actionBar.DeleteClicked += () => { if (currentId is { } id) DeleteRequested?.Invoke(id); };
        actionBar.RevealClicked += () => { if (currentId is { } id) RevealRequested?.Invoke(id); };
        actionBar.OpenDefaultClicked += () => { if (currentId is { } id) OpenDefaultRequested?.Invoke(id); };
        actionBar.CopyPathClicked += () => { if (currentId is { } id) CopyPathRequested?.Invoke(id); };
    }

    private static Button CreateToolbarPill(string label, string iconName, bool primary, Action onClick, string automationId)
    {
        var button = new Button
        {
            Classes = { primary ? "primary" : "secondary", "compact" },
            Height = 28,
            MinHeight = 28,
            Padding = new Thickness(9, 0),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new PhosphorIcon(iconName) { Width = 14, Height = 14 },
                    new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetAutomationId(button, automationId);
        button.Click += (_, _) => onClick();
        return button;
    }

    private static int FindIndex(IReadOnlyList<DesktopAssetRow> list, string id)
    {
        for (var i = 0; i < list.Count; i++)
            if (string.Equals(list[i].Id, id, StringComparison.Ordinal))
                return i;
        return -1;
    }
}
