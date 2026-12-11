using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

/// <summary>
/// Spacebar QuickLook overlay migrated from FKFinder SuperPreviewView (image-only):
/// dimmed backdrop + centered rounded floating shell, step arrows, floating glass action bar,
/// and Space/Esc instant dismiss with focus restoration.
/// </summary>
public sealed class DesktopQuickLookOverlay : UserControl
{
    private readonly Border backdrop;
    private readonly Border shell;
    private readonly TextBlock titleText;
    private readonly TextBlock subtitleText;
    private readonly PhotoPreviewStage stage = new();
    private readonly PhotoPreviewActionBar actionBar = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(14, 0, 14, 14),
        IsVisible = false
    };
    private readonly Border previewCard;

    private IReadOnlyList<DesktopAssetRow> rows = [];
    private int currentIndex = -1;
    private string? currentId;
    private IInputElement? previousFocus;

    public PhotoPreviewStage Stage => stage;
    public PhotoPreviewActionBar ActionBar => actionBar;
    public string? CurrentPhotoId => currentId;

    public Func<DesktopAssetRow, PhotoPreviewHostCapabilities>? GetCapabilities { get; set; }
    public Func<bool>? ReduceMotion
    {
        get => stage.ReduceMotion;
        set => stage.ReduceMotion = value;
    }

    public event Action<string>? CurrentPhotoChanged;
    public event Action<string>? OpenInViewerRequested;
    public event Action<string>? CopyImageRequested;
    public event Action<string>? FavoriteRequested;
    public event Action<string>? TagRequested;
    public event Action<string>? EditWatermarkRequested;
    public event Action<string>? ColorGradeRequested;
    public event Action<string>? DeleteRequested;
    public event Action<string>? RevealRequested;
    public event Action<string>? OpenDefaultRequested;
    public event Action<string>? CopyPathRequested;
    public event Action? Closed;

    public DesktopQuickLookOverlay()
    {
        Focusable = true;
        IsVisible = false;
        ZIndex = 20;

        titleText = new TextBlock
        {
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        subtitleText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = StudioTheme.InkMuted,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var openViewerButton = new Button
        {
            Classes = { "ghost", "icon-action" },
            Content = new PhosphorIcon("corners-out") { Width = 15, Height = 15 }
        };
        AutomationProperties.SetName(openViewerButton, "在内置看图页面中打开");
        AutomationProperties.SetAutomationId(openViewerButton, "quicklook-open-viewer");
        ToolTip.SetTip(openViewerButton, "在内置看图页面中打开");
        openViewerButton.Click += (_, _) =>
        {
            if (currentId is { } id) OpenInViewerRequested?.Invoke(id);
        };

        var closeButton = new Button
        {
            Classes = { "ghost", "icon-action" },
            Content = new PhosphorIcon("x") { Width = 14, Height = 14 }
        };
        AutomationProperties.SetName(closeButton, "关闭快速预览");
        AutomationProperties.SetAutomationId(closeButton, "quicklook-close");
        ToolTip.SetTip(closeButton, "关闭 (Space / Esc)");
        closeButton.Click += (_, _) => Close();

        var headerActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { openViewerButton, closeButton }
        };

        var titleStack = new StackPanel
        {
            Spacing = 1,
            Margin = new Thickness(4, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Children = { titleText, subtitleText }
        };

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(14, 10, 10, 8)
        };
        header.Children.Add(titleStack);
        Grid.SetColumn(headerActions, 1);
        header.Children.Add(headerActions);

        var divider = new Border { Height = 1, Background = StudioTheme.Border };
        Grid.SetRow(divider, 1);

        stage.SetStageMargins(
            new Thickness(16, 12, 16, 68),
            new Thickness(12, 0, 0, 0),
            new Thickness(0, 0, 12, 0));
        stage.PreviousRequested += () => Step(-1);
        stage.NextRequested += () => Step(1);
        stage.StateChanged += SyncPresentation;

        var stageGrid = new Grid();
        stageGrid.Children.Add(stage);
        stageGrid.Children.Add(actionBar);

        previewCard = new Border { ClipToBounds = true, Child = stageGrid };
        previewCard.SizeChanged += (_, _) => actionBar.UpdateAvailableWidth(previewCard.Bounds.Width);
        Grid.SetRow(previewCard, 2);

        var shellGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        shellGrid.Children.Add(header);
        shellGrid.Children.Add(divider);
        shellGrid.Children.Add(previewCard);

        var innerClip = new Border { CornerRadius = new CornerRadius(16), ClipToBounds = true, Child = shellGrid };

        shell = new Border
        {
            Classes = { "super-preview-shell" },
            CornerRadius = new CornerRadius(16),
            MaxWidth = 1400,
            MaxHeight = 900,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ClipToBounds = false,
            Child = innerClip
        };

        backdrop = new Border
        {
            Classes = { "preview-backdrop" },
            Child = shell
        };
        backdrop.PointerPressed += (_, e) =>
        {
            if (e.Source is Visual v && !ReferenceEquals(v, shell) && !v.GetVisualAncestors().Contains(shell))
            {
                Close();
                e.Handled = true;
            }
        };

        Content = backdrop;
        AutomationProperties.SetAutomationId(this, "desktop-quicklook-overlay");
        AutomationProperties.SetName(this, "快速预览");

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
        SelectIndex(index, animateDirection: 0);

        if (!wasVisible)
        {
            UpdateLayout();
            FKViewMotion.AnimateEnter(backdrop, fromOpacity: 0, durationMs: 140, reduceMotion: ReduceMotion);
            FKViewMotion.AnimateEnter(shell, fromY: 10, fromOpacity: 0, durationMs: 170, reduceMotion: ReduceMotion);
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
        rows = [];
        currentIndex = -1;
        currentId = null;
        stage.Clear();
        stage.ResetSessionOverrides();
        var restore = previousFocus;
        previousFocus = null;
        restore?.Focus();
        Closed?.Invoke();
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

        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None)
        {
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
            case Key.Enter when currentId is { } id:
                OpenInViewerRequested?.Invoke(id);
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

        titleText.Text = row.DisplayName;
        var exif = PhotoPreviewMetadataFormatter.BuildExifSubtitle(row, stage.DisplayedPixelSize);
        subtitleText.Text = string.IsNullOrWhiteSpace(exif) ? row.FileType : exif;
        subtitleText.IsVisible = !string.IsNullOrWhiteSpace(subtitleText.Text);

        actionBar.ApplyState(new PhotoPreviewActionBarState
        {
            CounterText = rows.Count > 1 ? $"{currentIndex + 1} / {rows.Count}" : null,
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
            ShowExpandAction = true,
            ExpandActionIcon = "corners-out",
            ExpandActionTip = "在内置看图页面中打开 (Enter)",
            ShowInfoToggle = false,
            ShowDelete = caps.CanDelete,
            ShowReveal = caps.CanReveal,
            ShowOpenDefault = caps.CanOpenDefault,
            ShowCopyPath = caps.CanCopyPath
        });
        actionBar.UpdateAvailableWidth(previewCard.Bounds.Width);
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
        actionBar.ExpandClicked += () => { if (currentId is { } id) OpenInViewerRequested?.Invoke(id); };
        actionBar.DeleteClicked += () => { if (currentId is { } id) DeleteRequested?.Invoke(id); };
        actionBar.RevealClicked += () => { if (currentId is { } id) RevealRequested?.Invoke(id); };
        actionBar.OpenDefaultClicked += () => { if (currentId is { } id) OpenDefaultRequested?.Invoke(id); };
        actionBar.CopyPathClicked += () => { if (currentId is { } id) CopyPathRequested?.Invoke(id); };
    }

    private static int FindIndex(IReadOnlyList<DesktopAssetRow> list, string id)
    {
        for (var i = 0; i < list.Count; i++)
            if (string.Equals(list[i].Id, id, StringComparison.Ordinal))
                return i;
        return -1;
    }
}
