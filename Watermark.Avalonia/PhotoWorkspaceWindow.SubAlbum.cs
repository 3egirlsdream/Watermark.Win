using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private sealed record SubAlbumSession(
        string GroupId,
        PhotoStackReason Reason,
        string ReasonLabel,
        string PrimaryPath,
        string[] MemberPaths,
        GalleryTab ParentTab,
        DesktopMediaStrip.ScrollPosition ParentScrollPosition,
        string? ParentFocusedRowId,
        bool ParentHadKeyboardFocus);

    private SubAlbumSession? activeSubAlbum;
    private Border subAlbumBar = null!;
    private TextBlock subAlbumTitleText = null!;
    private TextBlock subAlbumSubtitleText = null!;
    private Border subAlbumReadOnlyBadge = null!;
    private Button subAlbumKeepButton = null!;
    private TextBlock subAlbumKeepLabel = null!;

    private bool InSubAlbum => activeSubAlbum is not null;

    private Border CreateSubAlbumHeader()
    {
        var icon = new PhosphorIcon("stack") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(icon, StudioTheme.Accent);

        subAlbumTitleText = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkPrimary,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(subAlbumTitleText, "sub-album-title");

        subAlbumSubtitleText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = StudioTheme.InkMuted,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        subAlbumReadOnlyBadge = new Border
        {
            Background = StudioTheme.WarningSoft,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(7, 1.5),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
            Child = new TextBlock
            {
                Text = "外置只读",
                FontSize = 10.5,
                FontWeight = FontWeight.Medium,
                Foreground = StudioTheme.Warning
            }
        };

        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { icon, subAlbumTitleText, subAlbumReadOnlyBadge, subAlbumSubtitleText }
        };

        subAlbumBar = new Border
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            IsVisible = false,
            Child = left
        };
        AutomationProperties.SetAutomationId(subAlbumBar, "sub-album-bar");
        return subAlbumBar;
    }

    private Button CreateSubAlbumKeepButton()
    {
        subAlbumKeepLabel = new TextBlock
        {
            Text = "保留照片",
            VerticalAlignment = VerticalAlignment.Center
        };
        var keepIcon = new PhosphorIcon("check-circle") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(keepIcon, Brushes.White);
        subAlbumKeepButton = new Button
        {
            Classes = { "primary", "compact" },
            Height = 24,
            MinHeight = 24,
            MinWidth = 64,
            Padding = new Thickness(10, 0),
            CornerRadius = StudioTheme.RadiusInteraction,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            IsEnabled = false,
            IsVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { keepIcon, subAlbumKeepLabel }
            }
        };
        AutomationProperties.SetAutomationId(subAlbumKeepButton, "sub-album-keep");
        AutomationProperties.SetName(subAlbumKeepButton, "保留照片");
        subAlbumKeepButton.Click += async (_, _) => await RunAsync(KeepSelectedInSubAlbumAsync);
        return subAlbumKeepButton;
    }

    private DesktopAssetRow? FindVisibleRow(string idOrPath)
    {
        var visible = mediaPane.VisibleRows;
        for (var i = 0; i < visible.Count; i++)
            if (PhotoGalleryCatalog.Paths.Equals(visible[i].Id, idOrPath))
                return visible[i];
        return null;
    }

    private DesktopAssetRow? FindVisibleRowContainingMember(string path)
    {
        var visible = mediaPane.VisibleRows;
        for (var i = 0; i < visible.Count; i++)
        {
            var row = visible[i];
            if (PhotoGalleryCatalog.Paths.Equals(row.Id, path)) return row;
            if (row.MergeGroup is { MemberPaths.Length: > 0 } group
                && group.MemberPaths.Any(p => PhotoGalleryCatalog.Paths.Equals(p, path)))
                return row;
        }
        return null;
    }

    /// <summary>Expands a row ID (single, RawJpgPair, or SubAlbum) to all underlying file paths.</summary>
    private string[] ExpandRowMemberPaths(string idOrPath)
    {
        if (FindVisibleRow(idOrPath) is { MergeGroup: { MemberPaths.Length: > 0 } group })
            return group.MemberPaths;
        return [idOrPath];
    }

    /// <summary>Expands a path to its merged RAW+JPG pair when merge display is active outside a sub-album.</summary>
    private string[] ExpandSyncedPairPaths(string path)
    {
        if (mediaPane.EffectiveMergePhotos && FindVisibleRowContainingMember(path) is { MergeGroup: { Kind: PhotoMergeKind.RawJpgPair } pair })
            return pair.MemberPaths;
        return [path];
    }

    /// <summary>Returns the primary single file path for editing (prefers JPG in RAW+JPG pair).</summary>
    private string ResolvePrimaryPhotoPath(string idOrPath)
    {
        if (FindVisibleRow(idOrPath) is { MergeGroup: { PrimaryPath: { } primary } })
            return primary;
        return idOrPath;
    }

    private void EnterSubAlbum(PhotoMergeGroup group)
    {
        if (activeTab is not { } tab || !galleryMode || group.Kind != PhotoMergeKind.SubAlbum) return;

        HideAssetHover();
        ClosePhotoOverlays();
        mediaPane.CloseMenus();

        var scrollPos = mediaPane.CaptureScrollPosition(group.GroupId);
        var hadFocus = mediaPane.HasTileKeyboardFocus();

        activeSubAlbum = new SubAlbumSession(
            GroupId: group.GroupId,
            Reason: group.Reason,
            ReasonLabel: group.ReasonLabel,
            PrimaryPath: group.PrimaryPath,
            MemberPaths: group.MemberPaths,
            ParentTab: tab,
            ParentScrollPosition: scrollPos,
            ParentFocusedRowId: group.GroupId,
            ParentHadKeyboardFocus: hadFocus);

        mediaPane.SubAlbumActive = true;
        currentPath = group.MemberPaths.FirstOrDefault(p => indexedGalleryFiles.ContainsKey(p));
        PresentGalleryFiles();
        mediaPane.Scroller.Offset = default;
        UpdateSubAlbumBar();
        UpdateTitleBarNavigation();
    }

    private void ExitSubAlbum(string? preferredFocusPath = null)
    {
        if (activeSubAlbum is not { } session) return;

        HideAssetHover();
        ClosePhotoOverlays();
        mediaPane.CloseMenus();

        activeSubAlbum = null;
        mediaPane.SubAlbumActive = false;
        UpdateSubAlbumBar();

        PresentGalleryFiles();

        // Resolve exact target row to restore both scroll position and focus onto:
        // 1. Original sub-album GroupId if it still exists
        // 2. Otherwise the visible row containing the preferred retained photo (or any surviving member)
        string? targetId = null;
        if (FindVisibleRow(session.GroupId) is not null)
        {
            targetId = session.GroupId;
        }
        else
        {
            if (preferredFocusPath is not null && FindVisibleRowContainingMember(preferredFocusPath) is { } preferredRow)
                targetId = preferredRow.Id;
            if (targetId is null)
            {
                foreach (var member in session.MemberPaths)
                {
                    if (FindVisibleRowContainingMember(member) is { } survivingRow)
                    {
                        targetId = survivingRow.Id;
                        break;
                    }
                }
            }
        }

        if (targetId is not null)
            currentPath = targetId;

        var restorePos = targetId is not null
            ? session.ParentScrollPosition with { PhotoId = targetId }
            : session.ParentScrollPosition;

        PresentGalleryFiles();
        mediaPane.RestoreScrollPosition(restorePos);

        if (targetId is not null)
        {
            var focusTarget = targetId;
            Dispatcher.UIThread.Post(() =>
            {
                if (!closed && !closing && activeSubAlbum is null)
                    mediaPane.FocusItem(focusTarget);
            }, DispatcherPriority.Loaded);
        }

        UpdateTitleBarNavigation();
    }

    private void ClearSubAlbumState()
    {
        if (activeSubAlbum is null) return;
        activeSubAlbum = null;
        mediaPane.SubAlbumActive = false;
        UpdateSubAlbumBar();
    }

    private void UpdateSubAlbumBar()
    {
        if (subAlbumBar is null || subAlbumKeepButton is null) return;
        var visible = activeSubAlbum is not null && galleryMode && !ShowingGalleryOverview && imageTool is null;
        subAlbumBar.IsVisible = visible;
        subAlbumKeepButton.IsVisible = visible;
        if (galleryTabGroup is not null) galleryTabGroup.IsVisible = !visible;
        if (galleryAddFolder is not null) galleryAddFolder.IsVisible = !visible;
        if (saveExternal is not null) saveExternal.IsVisible = !visible && IsExternal;
        if (galleryImport is not null) galleryImport.IsVisible = !visible && !IsExternal;
        if (!visible || activeSubAlbum is not { } session) return;

        var existingMembers = session.MemberPaths.Where(indexedGalleryFiles.ContainsKey).ToArray();
        var total = existingMembers.Length;
        var retainedCount = existingMembers.Count(checkedPaths.Contains);
        var removeCount = total - retainedCount;

        subAlbumTitleText.Text = $"{session.ReasonLabel}子相册 · {total} 个文件";
        subAlbumReadOnlyBadge.IsVisible = IsExternal;
        subAlbumSubtitleText.Text = retainedCount == 0
            ? "勾选需要保留的照片，未勾选的将移出相册"
            : removeCount == 0
                ? "已勾选全部照片，取消不需要的照片后可点击保留"
                : $"已勾选保留 {retainedCount} 张，将移出其余 {removeCount} 张";

        subAlbumKeepLabel.Text = retainedCount > 0 ? $"保留照片 ({retainedCount})" : "保留照片";
        subAlbumKeepButton.IsEnabled = !ExternalOffline && retainedCount > 0 && removeCount > 0;
        ToolTip.SetTip(subAlbumKeepButton, retainedCount == 0
            ? "请先勾选需要保留的照片"
            : removeCount == 0
                ? "已勾选全部照片，没有需要移出的照片"
                : $"保留勾选的 {retainedCount} 张，移出未勾选的 {removeCount} 张");
    }

    private async Task KeepSelectedInSubAlbumAsync()
    {
        if (activeSubAlbum is not { } session || ExternalOffline || openingGalleryPhotos || !CanUseAssetCommands(host.Controller.State))
            return;

        var existingMembers = session.MemberPaths.Where(indexedGalleryFiles.ContainsKey).ToArray();
        var retained = existingMembers.Where(checkedPaths.Contains).ToArray();
        var toRemove = existingMembers.Where(p => !checkedPaths.Contains(p)).ToArray();
        if (retained.Length == 0 || toRemove.Length == 0) return;

        var scopeLabel = activeTab?.Kind switch
        {
            GalleryTabKind.Favorites => "「我的收藏」",
            GalleryTabKind.Tag => $"「{activeTab.Name}」标签",
            _ => "当前图库"
        };

        var allowPhysicalTrash = !IsExternal
            && (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
            && toRemove.All(p => Path.IsPathFullyQualified(p) && !ProtectedFile(p));

        var decision = await NativeDialogs.ShowInHostAsync<SubAlbumKeepDecision?>(
            this,
            ModalOverlayHost,
            applicationContent,
            (owner, bg) => new SubAlbumKeepConfirmDialog(owner, bg, retained.Length, toRemove.Length, IsExternal, allowPhysicalTrash, scopeLabel));

        if (decision is not { Confirmed: true } || closed || closing || activeSubAlbum != session)
            return;

        var physicalTrash = decision.MoveRemovedToTrash && allowPhysicalTrash && !IsExternal;
        if (physicalTrash)
        {
            await TrashOriginalsConfirmedAsync(toRemove, p => ShowingGalleryFiles && Path.IsPathFullyQualified(p) && !ProtectedFile(p));
        }
        else
        {
            await RemoveGalleryFilesAsync(toRemove, allowExternalExclusion: true);
        }

        if (closed || closing) return;

        foreach (var path in toRemove) checkedPaths.Remove(path);
        await RememberChecksAsync();

        var remaining = retained.Where(indexedGalleryFiles.ContainsKey).ToArray();
        var toastMsg = physicalTrash
            ? $"已保留 {remaining.Length} 张，并将 {toRemove.Length} 张移到{GalleryFileActions.TrashName}"
            : IsExternal
                ? $"已保留 {remaining.Length} 张，并从选片视图移出 {toRemove.Length} 张（原盘文件未修改）"
                : $"已保留 {remaining.Length} 张，移出 {toRemove.Length} 张";

        // Determine if remaining photos collapse to <= 1 logical item (e.g. 1 single photo or 1 RAW+JPG pair).
        var remainingRows = remaining
            .Where(indexedGalleryFiles.ContainsKey)
            .Select(p => indexedGalleryFiles[p].Row)
            .ToArray();
        var collapsedCount = PhotoMergeGrouper.Group(remainingRows).Count;

        if (remaining.Length <= 1 || collapsedCount <= 1)
        {
            ShowToast(toastMsg);
            ExitSubAlbum(preferredFocusPath: remaining.FirstOrDefault());
        }
        else
        {
            activeSubAlbum = session with { MemberPaths = remaining };
            if (currentPath is null || !remaining.Contains(currentPath, PhotoGalleryCatalog.Paths))
                currentPath = remaining[0];
            PresentGalleryFiles();
            UpdateSubAlbumBar();
            ShowToast(toastMsg);
        }
    }
}
