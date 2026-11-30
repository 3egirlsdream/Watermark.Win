using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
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

    private sealed record AssetHoverSnapshot(long Generation, WMWorkspaceMedia Media, WMWorkspaceTemplateSelection? Watermark, Control Anchor);

    private bool CanUseAssetCommands(WMWorkspaceState state) => initialized && !closed && !closing && !editingApplied
        && !switchingWorkspace && !leavingWorkspace && !recovering && !appliedSession.IsBusy
        && !appliedLayers.IsBusy && appliedAssetEditor is null && state.Recovery is null
        && state.SessionId is not null && state.Activity != WMWorkspaceActivity.Loading && !state.ExportTool.IsBusy;

    private bool HasUnappliedWatermark(WMWorkspaceState state) => state.HasTransientEdits || appliedSession.HasEdits;

    private bool CanChangeAssetWatermark(WMWorkspaceState state, string id) => CanUseAssetCommands(state)
        && (state.CurrentMediaId != id || !HasUnappliedWatermark(state));

    private IReadOnlyList<MenuItem> CreateAssetCommands(string id)
    {
        var expected = host.Controller.State;
        if (!CanUseAssetCommands(expected) || !expected.Media.Any(item => item.Id == id)) return [];
        var key = (expected.SessionGeneration, id);
        var canChange = CanChangeAssetWatermark(expected, id) && !assetWatermarkChanges.Contains(key);
        var assigned = host.Controller.GetMediaWatermark(id);
        var assignedPackage = templateLibrary.Library.FindPackage(assigned?.TemplateId, assigned?.LibraryFolder);
        var setWatermark = MoreCommand("设置水印", "frame-corners");
        var templates = templateLibrary.Library.Templates.OrderBy(item => item.Canvas.Name, StringComparer.CurrentCulture).ToArray();
        foreach (var template in templates)
        {
            var item = new MenuItem
            {
                Header = string.IsNullOrWhiteSpace(template.Canvas.Name) ? template.ID : template.Canvas.Name,
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = assignedPackage?.Path == template.Path
            };
            item.Click += async (_, _) => await RunAsync(() => SetAssetWatermarkAsync(expected, id, template));
            setWatermark.Items.Add(item);
        }
        if (templates.Length == 0)
            setWatermark.Items.Add(new MenuItem { Header = "还没有水印模板", IsEnabled = false });
        setWatermark.IsEnabled = canChange;
        AutomationProperties.SetAutomationId(setWatermark, "desktop-media-set-watermark");

        var removeWatermark = MoreCommand("移除水印", "x", () => SetAssetWatermarkAsync(expected, id, null));
        removeWatermark.IsEnabled = canChange && assigned is not null;

        var removeAsset = MoreCommand("移除素材", "trash", () => CanRemove() ? host.Controller.RemoveMediaAsync([id]) : Task.CompletedTask);
        removeAsset.IsEnabled = CanRemove();
        var open = MoreCommand("打开图片", "image-square", () => IsWorkspaceContextCurrent(expected) ? SelectWorkspacePhotoAsync(id) : Task.CompletedTask);
        return [open, setWatermark, removeWatermark, removeAsset];

        bool CanRemove()
        {
            var state = host.Controller.State;
            return IsWorkspaceContextCurrent(expected) && CanUseAssetCommands(state) && !HasUnappliedWatermark(state)
                && !assetWatermarkChanges.Contains(key) && state.Media.Any(item => item.Id == id);
        }
    }

    private async Task SetAssetWatermarkAsync(WMWorkspaceState expected, string id, WMTemplateList? template)
    {
        var key = (expected.SessionGeneration, id);
        if (!TargetIsCurrent() || !assetWatermarkChanges.Add(key)) return;
        try
        {
            WMWorkspaceTemplateEdit edit = new(null, null);
            if (template is not null)
            {
                var refreshed = await templateLibrary.Library.RefreshTemplateAsync(template.Path);
                if (!TargetIsCurrent()) return;
                if (refreshed is null || refreshed.ID != template.ID)
                {
                    ShowToast("模板已更换或无法读取，请重新选择。", true);
                    return;
                }
                var folder = Path.GetFileName(Path.GetDirectoryName(refreshed.Path));
                edit = CreateWorkspaceTemplateEdit(refreshed.Canvas, folder, includePhoto: true);
            }
            await host.Controller.CommitTemplateForMediaAsync(edit, id, expected.SessionGeneration);
            var current = host.Controller.State;
            if (!IsWorkspaceContextCurrent(expected) || !current.Media.Any(item => item.Id == id)) return;
            if (current.CurrentMediaId == id && current.Activity == WMWorkspaceActivity.Failed) ThrowWorkspaceError();
            if (host.Controller.GetMediaTemplateId(id) == edit.TemplateId)
                ShowToast(template is null ? "水印已移除" : "水印已应用");
        }
        finally { assetWatermarkChanges.Remove(key); }

        bool TargetIsCurrent()
        {
            var state = host.Controller.State;
            return IsWorkspaceContextCurrent(expected) && CanChangeAssetWatermark(state, id) && state.Media.Any(item => item.Id == id);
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
            Padding = new Thickness(8), Background = StudioTheme.CardSurface, BorderBrush = StudioTheme.BorderStrong,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), BoxShadow = StudioTheme.FloatingShadow,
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

    private bool PositionAssetHover(AssetHoverSnapshot expected)
    {
        const double inset = 12;
        var size = assetHoverLayer.Bounds.Size;
        if (size.Width <= 2 * inset || size.Height <= 2 * inset || expected.Anchor.TranslatePoint(default, assetHoverLayer) is not { } anchor)
            return false;

        var width = Math.Min(size.Width - 2 * inset, 448);
        var height = Math.Min(size.Height - 2 * inset, 0.68 * width + 40);
        assetHoverPanel.Width = width;
        assetHoverPanel.Height = height;
        Canvas.SetLeft(assetHoverPanel, inset);
        var top = anchor.Y + (expected.Anchor.Bounds.Height - height) / 2;
        Canvas.SetTop(assetHoverPanel, Math.Clamp(top, inset, Math.Max(inset, size.Height - height - inset)));
        return true;
    }

    private async Task ShowAssetHoverAsync(string mediaId, Control anchor)
    {
        HideAssetHover();
        var state = host.Controller.State;
        if (!CanUseAssetCommands(state) || state.Media.FirstOrDefault(item => item.Id == mediaId) is not { } media) return;
        var expected = new AssetHoverSnapshot(state.SessionGeneration, media, host.Controller.GetMediaWatermark(mediaId), anchor);
        using var cancellation = new CancellationTokenSource();
        assetHoverCancellation = cancellation;
        assetHoverSnapshot = expected;
        var token = cancellation.Token;
        NativePreviewBitmapCache.Lease? pixels = null;
        try
        {
            await Task.Delay(260, token);
            if (!IsAssetHoverCurrent(expected)) return;
            using var timing = host.Metrics.Measure(WMWorkspaceMetricStage.MediaHoverPreview);
            var current = host.Controller.State;
            var published = current.CurrentMediaId == mediaId && !current.IsComparingOriginal && !current.HasTransientEdits
                           && current.PreviewUrl is { } url && current.Activity == WMWorkspaceActivity.PreviewReady
                ? host.Controller.GetPublishedPreviewArtifact(url, current.PreviewVersion) : null;
            pixels = published is null
                ? await Task.Run(() => host.Controller.ReadMediaPreviewAsync(mediaId, expected.Generation, previewPixels.Acquire, token), token)
                : previewPixels.AcquirePublished(host, current);
            if (pixels is null || token.IsCancellationRequested || !IsAssetHoverCurrent(expected) || !PositionAssetHover(expected)) return;
            assetHoverPixels = pixels;
            pixels = null;
            assetHoverImage.Source = assetHoverPixels.Bitmap;
            assetHoverTitle.Text = media.DisplayName;
            var watermarkName = expected.Watermark?.DisplayName;
            assetHoverWatermark.Text = expected.Watermark is null ? "未设置水印"
                : string.IsNullOrWhiteSpace(watermarkName) ? "已设置水印" : watermarkName;
            assetHoverPanel.IsVisible = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException)
        {
            // An unavailable source has no hover image. The foreground command still reports its own failure.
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
        return ReferenceEquals(assetHoverSnapshot, expected) && CanUseAssetCommands(state) && state.SessionGeneration == expected.Generation
            && state.Media.Any(item => item.Id == expected.Media.Id && ReferenceEquals(item.Artifact, expected.Media.Artifact))
            && host.Controller.GetMediaWatermark(expected.Media.Id) == expected.Watermark;
    }

    private void HideAssetHover()
    {
        assetHoverSnapshot = null;
        assetHoverCancellation?.Cancel();
        assetHoverCancellation = null;
        assetHoverPanel.IsVisible = false;
        assetHoverImage.Source = null;
        assetHoverPixels?.Dispose();
        assetHoverPixels = null;
    }
}
