using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly Image assetHoverImage = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock assetHoverTitle = new()
    {
        FontSize = 12, FontWeight = FontWeight.Medium, Foreground = StudioTheme.InkPrimary,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    private readonly TextBlock assetHoverWatermark = new()
    {
        FontSize = 11, Foreground = StudioTheme.InkSecondary, TextTrimming = TextTrimming.CharacterEllipsis
    };
    private readonly Canvas assetHoverLayer = new() { IsHitTestVisible = false, ClipToBounds = true };
    private readonly Border assetHoverPanel;
    private readonly HashSet<(long Generation, string MediaId)> assetWatermarkChanges = [];
    private NativePreviewBitmapCache.Lease? assetHoverPixels;
    private CancellationTokenSource? assetHoverCancellation;
    private AssetHoverSnapshot? assetHoverSnapshot;

    private sealed record AssetHoverSnapshot(long Generation, string Id, WMWorkspaceMedia? Media,
        Galleries.GalleryFile? File, WMTemplateList Template, Control Anchor);

    private bool CanUseAssetCommands(WMWorkspaceState state) => initialized && !closed && !closing && !editingApplied
        && !recovering && !appliedSession.IsBusy
        && !appliedLayers.IsBusy && appliedAssetEditor is null && state.Recovery is null
        && state.SessionId is not null && state.Activity != WMWorkspaceActivity.Loading && !state.ExportTool.IsBusy;

    private bool HasUnappliedWatermark(WMWorkspaceState state) => state.HasTransientEdits || appliedSession.HasEdits;

    private bool CanChangeAssetWatermark(WMWorkspaceState state, string id) => CanUseAssetCommands(state)
        && (state.CurrentMediaId != id || !HasUnappliedWatermark(state));

    private bool CanStartAssetWatermarkChange(WMWorkspaceState state, string id) =>
        CanChangeAssetWatermark(state, id) && !assetWatermarkChanges.Contains((state.SessionGeneration, id));

    private (string[] Targets, int CheckedCount) WatermarkTargets(string contextId)
    {
        var selected = mediaPane.SelectedVisibleRows.Select(row => row.Id)
            .OrderByDescending(id => id == contextId).ToArray();
        return (selected.Length == 0 ? [contextId] : selected, selected.Length);
    }

    private IReadOnlyList<Control> CreateAssetCommands(string id)
    {
        var expected = host.Controller.State;
        if (!CanUseAssetCommands(expected) || !expected.Media.Any(item => item.Id == id)) return [];
        var (watermarkIds, checkedCount) = WatermarkTargets(id);
        MenuItem? removeWatermark = null;
        if (CanStartAssetWatermarkChange(expected, id) && host.Controller.GetMediaWatermark(id) is not null)
        {
            removeWatermark = MoreCommand("移除水印", "x", () => SetAssetWatermarkAsync(expected, [id], null));
            AutomationProperties.SetAutomationId(removeWatermark, "desktop-media-remove-watermark");
        }
        var setWatermark = BuildWatermarkMenu(expected, watermarkIds[0], watermarkIds, checkedCount,
            template => SetAssetWatermarkAsync(expected, watermarkIds, template), removeWatermark);

        var collagePaths = watermarkIds
            .Select(mid => expected.Media.FirstOrDefault(m => m.Id == mid))
            .Where(m => m is not null)
            .Select(m => OriginalPath(m!) is { } original && File.Exists(original) ? original : m!.Artifact.FilePath)
            .Where(File.Exists)
            .ToArray();
        var applyCollage = BuildCollageMenu(expected, watermarkIds[0], collagePaths, checkedCount,
            template => IsWorkspaceContextCurrent(expected)
                ? OpenCollageDesignerAsync(template, use: true, initialPhotoPaths: collagePaths)
                : Task.CompletedTask);

        var removalIds = RemovalTargets(id);
        var removalSet = removalIds.ToHashSet(StringComparer.Ordinal);
        var members = expected.Media.Where(m => removalSet.Contains(m.Id)).ToArray();
        var removalPaths = members.Select(OriginalPath).ToArray();
        var originals = members.ToLookup(OriginalPath, PhotoGalleryCatalog.Paths);
        Task RemoveFromWorkspace() => CanRemove(removalSet) ? host.Controller.RemoveMediaAsync(removalIds) : Task.CompletedTask;
        var open = MoreCommand("打开图片", "image-square", () => IsWorkspaceContextCurrent(expected) ? SelectWorkspacePhotoAsync(id) : Task.CompletedTask);
        var media = expected.Media.First(m => m.Id == id);
        var comparePhotos = CreatePhotoComparisonCommand(media.IsSelected);
        var targets = expected.Media.Where(m => m.Id == id || media.IsSelected && m.IsSelected && mediaPane.InFilter(m.Id))
            .Select(m => (WorkspaceFile(m), (WMWorkspaceMedia?)m)).ToArray();
        var organize = OrganizationCommands(targets, () => IsWorkspaceContextCurrent(expected) && !ShowingGalleryFiles, id);
        string[] contextPaths = OriginalPath(media) is { } path && File.Exists(path) ? [path] : [];
        var hasQuickActions = contextPaths.Length > 0 || removalIds.Length > 1;
        var commands = new List<Control>();
        if (hasQuickActions)
        {
            commands.Add(FileQuickActions(contextPaths, removalPaths, "从当前工作台移除素材，保留原始文件", RemoveFromWorkspace, CanRemove(removalSet)));
            commands.Add(new Separator());
        }
        commands.AddRange([.. organize, new Separator(), open, setWatermark, applyCollage]);
        if (comparePhotos.IsEnabled) commands.Add(comparePhotos);
        commands.Add(new Separator());
        if (contextPaths.Length > 0)
            commands.AddRange(CreateFileCommands(contextPaths, () => IsWorkspaceContextCurrent(expected) && !ShowingGalleryFiles));
        else
            commands.Add(MoreCommand("详细信息", "info", () => ShowFileMetadataAsync(id)));
        var trash = CreateTrashCommand(removalPaths, original => IsWorkspaceContextCurrent(expected) && !ShowingGalleryFiles
            && members.Length == removalIds.Length && originals[original].Any(m => PhotoGalleryCatalog.Paths.Equals(OriginalPath(m), original)));
        if (trash is not null)
        {
            commands.Add(new Separator());
            commands.Add(trash);
        }
        else if (!hasQuickActions)
        {
            var clicked = new HashSet<string>(StringComparer.Ordinal) { id };
            var removeAsset = MoreCommand("移除素材", new PhosphorIcon("minus-square") { Width = 15, Height = 15 },
                () => CanRemove(clicked) ? host.Controller.RemoveMediaAsync([id]) : Task.CompletedTask);
            removeAsset.Classes.Add("menu-danger");
            removeAsset.IsEnabled = CanRemove(clicked);
            commands.Add(new Separator());
            commands.Add(removeAsset);
        }
        return commands;

        bool CanRemove(HashSet<string> ids)
        {
            var state = host.Controller.State;
            return IsWorkspaceContextCurrent(expected) && !ShowingGalleryFiles && CanUseAssetCommands(state) && !HasUnappliedWatermark(state)
                && !ids.Any(target => assetWatermarkChanges.Contains((expected.SessionGeneration, target)))
                && ids.IsSubsetOf(state.Media.Select(item => item.Id));
        }
    }

    private MenuItem BuildWatermarkMenu(WMWorkspaceState expected, string hoverTarget, string?[] mediaIds,
        int checkedCount, Func<WMTemplateList, Task> apply, MenuItem? removeWatermark = null)
    {
        string? AssignedPackage(string? id) => id is not null && host.Controller.GetMediaWatermark(id) is { } assigned
            ? templateLibrary.Library.FindPackage(assigned.TemplateId, assigned.LibraryFolder)?.Path : null;
        var commonPackage = AssignedPackage(mediaIds[0]);
        if (commonPackage is not null && mediaIds.Skip(1).Any(id => AssignedPackage(id) != commonPackage))
            commonPackage = null;
        var title = checkedCount == 0 ? "设置水印" : $"设置水印（已选 {checkedCount} 张）";
        var setWatermark = MoreCommand(title, "frame-corners");
        setWatermark.IsEnabled = mediaIds.All(id => id is null || CanStartAssetWatermarkChange(expected, id));
        setWatermark.PropertyChanged += (_, args) =>
        {
            if (args.Property == MenuItem.IsSubMenuOpenProperty && !setWatermark.IsSubMenuOpen) HideAssetHover();
        };
        if (removeWatermark is not null)
        {
            setWatermark.Items.Add(removeWatermark);
            setWatermark.Items.Add(new Separator());
        }
        var templates = templateLibrary.Library.Templates.Where(item => item.Canvas.PosterManifest.Kind != WMTemplateKind.Collage).OrderBy(item => item.Canvas.Name, StringComparer.CurrentCulture).ToArray();
        foreach (var template in templates)
        {
            var item = new MenuItem
            {
                Header = string.IsNullOrWhiteSpace(template.Canvas.Name) ? template.ID : template.Canvas.Name,
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = commonPackage == template.Path
            };
            AutomationProperties.SetAutomationId(item, "desktop-media-watermark-option");
            AttachAssetHover(item, expected.SessionGeneration, hoverTarget, template);
            item.Click += async (_, _) =>
            {
                HideAssetHover();
                await RunAsync(() => apply(template));
            };
            setWatermark.Items.Add(item);
        }
        if (templates.Length == 0)
            setWatermark.Items.Add(new MenuItem { Header = "还没有水印模板", IsEnabled = false });
        AutomationProperties.SetAutomationId(setWatermark, "desktop-media-set-watermark");

        return setWatermark;
    }

    private MenuItem BuildCollageMenu(WMWorkspaceState expected, string hoverTarget, string[] photoPaths,
        int checkedCount, Func<WMTemplateList, Task> apply)
    {
        var title = checkedCount == 0 ? "应用拼图" : $"应用拼图（已选 {checkedCount} 张）";
        var applyCollage = MoreCommand(title, "grid-four");
        applyCollage.IsEnabled = CanUseAssetCommands(expected) && photoPaths.Length > 0;
        applyCollage.PropertyChanged += (_, args) =>
        {
            if (args.Property == MenuItem.IsSubMenuOpenProperty && !applyCollage.IsSubMenuOpen) HideAssetHover();
        };
        var templates = templateLibrary.Library.Templates
            .Where(item => item.Canvas.PosterManifest.Kind == WMTemplateKind.Collage)
            .OrderBy(item => item.Canvas.Name, StringComparer.CurrentCulture)
            .ToArray();
        foreach (var template in templates)
        {
            var item = new MenuItem
            {
                Header = string.IsNullOrWhiteSpace(template.Canvas.Name) ? template.ID : template.Canvas.Name
            };
            AutomationProperties.SetAutomationId(item, "desktop-media-collage-option");
            AttachCollageHover(item, expected.SessionGeneration, hoverTarget, photoPaths, template);
            item.Click += async (_, _) =>
            {
                HideAssetHover();
                await RunAsync(() => apply(template));
            };
            applyCollage.Items.Add(item);
        }
        if (templates.Length == 0)
            applyCollage.Items.Add(new MenuItem { Header = "还没有拼图模板", IsEnabled = false });
        AutomationProperties.SetAutomationId(applyCollage, "desktop-media-apply-collage");
        return applyCollage;
    }

    private void AttachCollageHover(MenuItem item, long generation, string id, string[] photoPaths, WMTemplateList template)
    {
        item.PointerEntered += (_, args) => OnCollageItemHover(generation, id, photoPaths, template, item, args);
        item.PointerMoved += (_, args) => OnCollageItemHover(generation, id, photoPaths, template, item, args);
        item.PointerExited += (_, _) => HideAssetHover(item);
        item.DetachedFromVisualTree += (_, _) => HideAssetHover(item);
        item.AddHandler(InputElement.PointerPressedEvent, (_, _) => HideAssetHover(item), RoutingStrategies.Tunnel);
    }

    private void AttachAssetHover(MenuItem item, long generation, string id, WMTemplateList template)
    {
        item.PointerEntered += (_, args) => OnWatermarkItemHover(generation, id, template, item, args);
        item.PointerMoved += (_, args) => OnWatermarkItemHover(generation, id, template, item, args);
        item.PointerExited += (_, _) => HideAssetHover(item);
        item.DetachedFromVisualTree += (_, _) => HideAssetHover(item);
        item.AddHandler(InputElement.PointerPressedEvent, (_, _) => HideAssetHover(item), RoutingStrategies.Tunnel);
    }

    private async Task SetAssetWatermarkAsync(WMWorkspaceState expected, string[] ids, WMTemplateList? template)
    {
        var keys = ids.Select(id => (expected.SessionGeneration, id)).ToArray();
        if (!TargetsAreCurrent() || keys.Any(assetWatermarkChanges.Contains)) return;
        assetWatermarkChanges.UnionWith(keys);
        try
        {
            WMWorkspaceTemplateEdit edit = new(null, null);
            if (template is not null)
            {
                var refreshed = await templateLibrary.Library.RefreshTemplateAsync(template.Path);
                if (!TargetsAreCurrent()) return;
                if (refreshed is null || refreshed.ID != template.ID)
                {
                    ShowToast("模板已更换或无法读取，请重新选择。", true);
                    return;
                }
                var folder = Path.GetFileName(Path.GetDirectoryName(refreshed.Path));
                edit = CreateWorkspaceTemplateEdit(refreshed.Canvas, folder, includePhoto: true);
            }
            await host.Controller.CommitTemplateForMediaAsync(edit, ids, expected.SessionGeneration);
            var current = host.Controller.State;
            if (!IsWorkspaceContextCurrent(expected) || ids.Except(current.Media.Select(item => item.Id)).Any()) return;
            if (current.CurrentMediaId is { } currentId && ids.Contains(currentId) && current.Activity == WMWorkspaceActivity.Failed)
                ThrowWorkspaceError();
            if (ids.All(id => host.Controller.GetMediaTemplateId(id) == edit.TemplateId))
                ShowToast(template is null ? "水印已移除" : ids.Length == 1 ? "水印已应用" : $"已为 {ids.Length} 张照片设置水印");
        }
        finally { assetWatermarkChanges.ExceptWith(keys); }

        bool TargetsAreCurrent()
        {
            var state = host.Controller.State;
            return IsWorkspaceContextCurrent(expected) && ids.All(id => CanChangeAssetWatermark(state, id))
                && !ids.Except(state.Media.Select(item => item.Id)).Any();
        }
    }

    private Border CreateAssetHoverPanel()
    {
        var imageFrame = new Border
        {
            Background = StudioTheme.DesignerStage, CornerRadius = new CornerRadius(5), ClipToBounds = true, Child = assetHoverImage
        };
        var caption = new StackPanel { Spacing = 3, Children = { assetHoverTitle, assetHoverWatermark } };
        Grid.SetRow(caption, 1);
        var content = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 9, Children = { imageFrame, caption } };
        var panel = new Border
        {
            Padding = new Thickness(10), Background = StudioTheme.CardSurface, BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1), CornerRadius = StudioTheme.RadiusLg, BoxShadow = StudioTheme.FloatingShadow,
            IsVisible = false, IsHitTestVisible = false, Child = content
        };
        assetHoverLayer.Children.Add(panel);
        assetHoverLayer.SizeChanged += (_, _) =>
        {
            if (panel.IsVisible && assetHoverSnapshot is { } expected && !PositionAssetHover(expected)) HideAssetHover();
        };
        AutomationProperties.SetAutomationId(panel, "desktop-media-hover-preview");
        return panel;
    }

    private bool TryGetAnchorRectInHoverLayer(Control anchor, out Rect rect)
    {
        if (anchor.Bounds.Width > 0 && anchor.Bounds.Height > 0
            && anchor.TranslatePoint(default, assetHoverLayer) is { } localTopLeft
            && anchor.TranslatePoint(new Point(anchor.Bounds.Width, anchor.Bounds.Height), assetHoverLayer) is { } localBottomRight)
        {
            rect = new Rect(localTopLeft, localBottomRight);
            return true;
        }
        if (anchor.Bounds.Width > 0 && anchor.Bounds.Height > 0
            && anchor.GetVisualRoot() is not null && assetHoverLayer.GetVisualRoot() is not null)
        {
            var topLeft = assetHoverLayer.PointToClient(anchor.PointToScreen(default));
            var bottomRight = assetHoverLayer.PointToClient(anchor.PointToScreen(new Point(anchor.Bounds.Width, anchor.Bounds.Height)));
            rect = new Rect(topLeft, bottomRight);
            return true;
        }
        rect = default;
        return false;
    }

    private bool PositionAssetHover(AssetHoverSnapshot expected)
    {
        const double inset = 12;
        const double menuGap = 18;
        const double maxWidth = 448;
        const double minPreferredSideWidth = 220;
        var size = assetHoverLayer.Bounds.Size;
        if (size.Width <= 2 * inset || size.Height <= 2 * inset || !TryGetAnchorRectInHoverLayer(expected.Anchor, out var anchor))
            return false;

        var rightStart = Math.Max(inset, anchor.Right + menuGap);
        var spaceOnRight = size.Width - inset - rightStart;
        var spaceOnLeft = anchor.Left - menuGap - inset;
        double width;
        double left;
        if (spaceOnRight >= minPreferredSideWidth)
        {
            width = Math.Min(spaceOnRight, maxWidth);
            left = rightStart;
        }
        else if (spaceOnLeft >= minPreferredSideWidth)
        {
            width = Math.Min(spaceOnLeft, maxWidth);
            left = anchor.Left - menuGap - width;
        }
        else
        {
            width = Math.Min(size.Width - 2 * inset, maxWidth);
            left = Math.Clamp(rightStart, inset, Math.Max(inset, size.Width - width - inset));
        }

        var height = Math.Min(size.Height - 2 * inset, 0.68 * width + 40);
        assetHoverPanel.Width = width;
        assetHoverPanel.Height = height;
        Canvas.SetLeft(assetHoverPanel, left);
        var top = anchor.Y + (anchor.Height - height) / 2;
        Canvas.SetTop(assetHoverPanel, Math.Clamp(top, inset, Math.Max(inset, size.Height - height - inset)));
        return true;
    }

    private void OnCollageItemHover(long generation, string mediaId, string[] photoPaths, WMTemplateList template, MenuItem anchor, PointerEventArgs args)
    {
        if (args.Pointer.Type != PointerType.Mouse
            || args.GetCurrentPoint(anchor).Properties.IsLeftButtonPressed
            || !anchor.IsEffectivelyEnabled
            || ReferenceEquals(assetHoverSnapshot?.Anchor, anchor))
            return;
        _ = ShowCollageHoverAsync(generation, mediaId, photoPaths, template, anchor);
    }

    private async Task ShowCollageHoverAsync(long generation, string mediaId, string[] photoPaths, WMTemplateList template, Control anchor)
    {
        HideAssetHover();
        var state = host.Controller.State;
        if (state.SessionGeneration != generation || !CanUseAssetCommands(state))
            return;
        var media = state.Media.FirstOrDefault(item => item.Id == mediaId);
        var file = media is null && ShowingGalleryFiles ? indexedGalleryFiles.GetValueOrDefault(mediaId) : null;
        if (media is null && file is null) return;
        var expected = new AssetHoverSnapshot(generation, mediaId, media, file, template, anchor);
        using var cancellation = new CancellationTokenSource();
        assetHoverCancellation = cancellation;
        assetHoverSnapshot = expected;
        var token = cancellation.Token;
        NativePreviewBitmapCache.Lease? pixels = null;
        try
        {
            await Task.Delay(150, token);
            if (!IsAssetHoverCurrent(expected)) return;
            using var timing = host.Metrics.Measure(WMWorkspaceMetricStage.MediaHoverPreview);
            var refreshed = await templateLibrary.Library.RefreshTemplateAsync(template.Path, token);
            if (refreshed is null || refreshed.ID != template.ID || !IsAssetHoverCurrent(expected)) return;
            var templateTicks = File.Exists(refreshed.Path) ? File.GetLastWriteTimeUtc(refreshed.Path).Ticks : 0L;
            var frameCount = WMCollageTemplate.Frames(refreshed.Canvas).Count;
            var activePhotos = photoPaths.Where(File.Exists).Take(Math.Max(0, frameCount)).ToArray();
            var photoKey = string.Join('|', activePhotos.Select(p =>
            {
                var info = new FileInfo(p);
                return $"{p}:{info.Length}:{info.LastWriteTimeUtc.Ticks}";
            }));
            var cacheKey = $"collage-hover:{refreshed.Path}:{templateTicks}:{photoKey}";
            pixels = await Task.Run(async () =>
            {
                if (token.IsCancellationRequested) return null;
                byte[]? renderedBytes = null;
                return previewPixels.Acquire(cacheKey, () =>
                {
                    if (token.IsCancellationRequested) return null;
                    if (renderedBytes is null)
                    {
                        var clone = Global.ReadConfig(Global.CanvasSerialize(refreshed.Canvas));
                        if (Path.GetDirectoryName(refreshed.Path) is { } dir)
                            WMTemplateDocument.ResolveResourcePaths(clone, dir);
                        var frames = WMCollageTemplate.Frames(clone);
                        for (var i = 0; i < Math.Min(frames.Count, activePhotos.Length); i++)
                            WMCollageTemplate.Assign(clone, frames[i], activePhotos[i]);
                        renderedBytes = host.TemplateRenderer.RenderAsync(
                            new WMTemplateRenderRequest(clone, Format: SkiaSharp.SKEncodedImageFormat.Jpeg, Quality: 78)
                            { MaximumShortSide = 640, UseTemplateDefaultPrimary = false }, token).GetAwaiter().GetResult();
                    }
                    return renderedBytes is { Length: > 0 } ? new MemoryStream(renderedBytes) : null;
                });
            }, token);
            if (pixels is null || token.IsCancellationRequested || !IsAssetHoverCurrent(expected) || !PositionAssetHover(expected)) return;
            assetHoverPixels = pixels;
            pixels = null;
            assetHoverImage.Source = assetHoverPixels.Bitmap;
            var templateName = string.IsNullOrWhiteSpace(refreshed.Canvas.Name) ? refreshed.ID : refreshed.Canvas.Name;
            var aspect = WMCollageTemplate.AspectLabel(refreshed.Canvas.CanvasSizing);
            assetHoverTitle.Text = templateName;
            assetHoverWatermark.Text = $"{frameCount} 个照片框 · {aspect}" + (activePhotos.Length > 0 ? $" · 将填入 {activePhotos.Length} 张照片" : "");
            assetHoverPanel.IsVisible = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException)
        {
            // Unavailable source or template has no hover preview.
        }
        finally
        {
            pixels?.Dispose();
            if (ReferenceEquals(assetHoverCancellation, cancellation)) assetHoverCancellation = null;
        }
    }

    private void OnWatermarkItemHover(long generation, string mediaId, WMTemplateList template, MenuItem anchor, PointerEventArgs args)
    {
        if (args.Pointer.Type != PointerType.Mouse
            || args.GetCurrentPoint(anchor).Properties.IsLeftButtonPressed
            || !anchor.IsEffectivelyEnabled
            || ReferenceEquals(assetHoverSnapshot?.Anchor, anchor))
            return;
        _ = ShowWatermarkHoverAsync(generation, mediaId, template, anchor);
    }

    private async Task ShowWatermarkHoverAsync(long generation, string mediaId, WMTemplateList template, Control anchor)
    {
        HideAssetHover();
        var state = host.Controller.State;
        if (state.SessionGeneration != generation
            || !CanChangeAssetWatermark(state, mediaId)
            || assetWatermarkChanges.Contains((generation, mediaId)))
            return;
        var media = state.Media.FirstOrDefault(item => item.Id == mediaId);
        var file = media is null && ShowingGalleryFiles ? indexedGalleryFiles.GetValueOrDefault(mediaId) : null;
        if (media is null && file is null) return;
        var expected = new AssetHoverSnapshot(generation, mediaId, media, file, template, anchor);
        using var cancellation = new CancellationTokenSource();
        assetHoverCancellation = cancellation;
        assetHoverSnapshot = expected;
        var token = cancellation.Token;
        NativePreviewBitmapCache.Lease? pixels = null;
        try
        {
            await Task.Delay(150, token);
            if (!IsAssetHoverCurrent(expected)) return;
            using var timing = host.Metrics.Measure(WMWorkspaceMetricStage.MediaHoverPreview);
            var refreshed = await templateLibrary.Library.RefreshTemplateAsync(template.Path, token);
            if (refreshed is null || refreshed.ID != template.ID || !IsAssetHoverCurrent(expected)) return;
            var folder = Path.GetFileName(Path.GetDirectoryName(refreshed.Path));
            var edit = CreateWorkspaceTemplateEdit(refreshed.Canvas, folder, includePhoto: true);
            pixels = await Task.Run(
                () => media is null
                    ? host.GalleryPhotos.ReadAsync(mediaId, expected.Generation, edit, previewPixels.Acquire, token)
                    : host.Controller.ReadMediaPreviewAsync(mediaId, expected.Generation, edit, previewPixels.Acquire, token),
                token);
            if (pixels is null || token.IsCancellationRequested || !IsAssetHoverCurrent(expected) || !PositionAssetHover(expected)) return;
            assetHoverPixels = pixels;
            pixels = null;
            assetHoverImage.Source = assetHoverPixels.Bitmap;
            assetHoverTitle.Text = media?.DisplayName ?? Path.GetFileName(mediaId);
            assetHoverWatermark.Text = string.IsNullOrWhiteSpace(refreshed.Canvas.Name) ? refreshed.ID : refreshed.Canvas.Name;
            assetHoverPanel.IsVisible = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException)
        {
            // An unavailable source or template has no hover image. The foreground command still reports its own failure.
        }
        finally
        {
            pixels?.Dispose();
            if (ReferenceEquals(assetHoverCancellation, cancellation)) assetHoverCancellation = null;
        }
    }

    private bool IsAssetHoverCurrent(AssetHoverSnapshot expected)
    {
        var state = host.Controller.State;
        var isCollage = expected.Template.Canvas.PosterManifest.Kind == WMTemplateKind.Collage;
        return ReferenceEquals(assetHoverSnapshot, expected)
            && (isCollage ? CanUseAssetCommands(state) : CanChangeAssetWatermark(state, expected.Id) && !assetWatermarkChanges.Contains((expected.Generation, expected.Id)))
            && state.SessionGeneration == expected.Generation
            && (expected.Media is { } media ? state.Media.Any(item => item.Id == media.Id && ReferenceEquals(item.Artifact, media.Artifact))
                : ShowingGalleryFiles && indexedGalleryFiles.GetValueOrDefault(expected.Id) == expected.File)
            && expected.Anchor.IsEffectivelyVisible
            && expected.Anchor.GetVisualRoot() is not null;
    }

    private void HideAssetHover() => HideAssetHover(anchor: null);

    private void HideAssetHover(Control? anchor)
    {
        if (anchor is not null && !ReferenceEquals(assetHoverSnapshot?.Anchor, anchor)) return;
        assetHoverSnapshot = null;
        assetHoverCancellation?.Cancel();
        assetHoverCancellation = null;
        assetHoverPanel.IsVisible = false;
        assetHoverImage.Source = null;
        assetHoverPixels?.Dispose();
        assetHoverPixels = null;
    }
}
