using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly Image assetHoverImage = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock assetHoverTitle = new()
    {
        FontSize = 12, FontWeight = FontWeight.Medium, Foreground = StudioTheme.InkPrimary,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    private readonly Border assetHoverPanel;
    private NativePreviewBitmapCache.Lease? assetHoverPixels;
    private CancellationTokenSource? assetHoverCancellation;
    private AssetHoverSnapshot? assetHoverSnapshot;

    private sealed record AssetHoverSnapshot(long Generation, string MediaId, long ForegroundVersion);

    private bool CanUseAssetCommands(WMWorkspaceState state) => initialized && !closed && !closing && !editingApplied
        && !switchingWorkspace && !leavingWorkspace && !recovering && !appliedSession.IsBusy && state.Recovery is null
        && state.SessionId is not null && state.Activity != WMWorkspaceActivity.Loading && !state.ExportTool.IsBusy;

    private bool CanChangeAssetWatermark(WMWorkspaceState state) => CanUseAssetCommands(state) && !state.HasTransientEdits;

    private IReadOnlyList<MenuItem> CreateAssetCommands(string id)
    {
        var expected = host.Controller.State;
        if (!CanUseAssetCommands(expected) || !expected.Media.Any(item => item.Id == id)) return [];
        var canChange = CanChangeAssetWatermark(expected);
        var setWatermark = MoreCommand("设置水印", "frame-corners");
        var templates = templateLibrary.Library.Templates.OrderBy(item => item.Canvas.Name, StringComparer.CurrentCulture).ToArray();
        foreach (var template in templates)
        {
            var item = new MenuItem { Header = string.IsNullOrWhiteSpace(template.Canvas.Name) ? template.ID : template.Canvas.Name };
            item.Click += async (_, _) =>
            {
                if (CanEditTarget()) await RunAsync(() => ApplyTemplateCoreAsync(fromTemplateCard: false, requested: template, targetMediaId: id));
            };
            setWatermark.Items.Add(item);
        }
        if (templates.Length == 0)
            setWatermark.Items.Add(new MenuItem { Header = "还没有水印模板", IsEnabled = false });
        setWatermark.IsEnabled = canChange;
        AutomationProperties.SetAutomationId(setWatermark, "desktop-media-set-watermark");

        var removeWatermark = MoreCommand("移除水印", "x", async () =>
        {
            if (!CanEditTarget()) return;
            await host.Controller.CommitTemplateForMediaAsync(new(null, null), id, expected.SessionGeneration);
            if (IsWorkspaceContextCurrent(expected) && host.Controller.State.Media.Any(item => item.Id == id))
            { ThrowWorkspaceError(); ShowToast("水印已移除"); }
        });
        removeWatermark.IsEnabled = canChange && host.Controller.GetMediaTemplateId(id) is not null;

        var removeAsset = MoreCommand("移除素材", "trash", () => CanEditTarget() ? host.Controller.RemoveMediaAsync([id]) : Task.CompletedTask);
        removeAsset.IsEnabled = canChange;
        var open = MoreCommand("打开图片", "image-square", () => IsWorkspaceContextCurrent(expected) ? SelectWorkspacePhotoAsync(id) : Task.CompletedTask);
        return [open, setWatermark, removeWatermark, removeAsset];

        bool CanEditTarget() => IsWorkspaceContextCurrent(expected) && CanChangeAssetWatermark(host.Controller.State)
            && host.Controller.State.Media.Any(item => item.Id == id);
    }

    private Border CreateAssetHoverPanel()
    {
        var content = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 9, Children = { assetHoverImage, assetHoverTitle } };
        Grid.SetRow(assetHoverTitle, 1);
        var panel = new Border
        {
            Width = 416, Height = 322, Padding = new Thickness(10), Margin = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Background = StudioTheme.PanelSurface, BorderBrush = StudioTheme.BorderStrong,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), BoxShadow = StudioTheme.CardShadow,
            IsVisible = false, IsHitTestVisible = false, Child = content
        };
        AutomationProperties.SetAutomationId(panel, "desktop-media-hover-preview");
        return panel;
    }

    private async Task ShowAssetHoverAsync(string mediaId)
    {
        HideAssetHover();
        var state = host.Controller.State;
        if (!CanUseAssetCommands(state) || state.Media.FirstOrDefault(item => item.Id == mediaId) is not { } media) return;
        var expected = new AssetHoverSnapshot(state.SessionGeneration, mediaId, state.PreviewVersion);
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
            if (pixels is null || token.IsCancellationRequested || !IsAssetHoverCurrent(expected)) return;
            assetHoverPixels = pixels;
            pixels = null;
            assetHoverImage.Source = assetHoverPixels.Bitmap;
            assetHoverTitle.Text = media.DisplayName;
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
        return assetHoverSnapshot == expected && CanUseAssetCommands(state) && state.SessionGeneration == expected.Generation
            && state.PreviewVersion == expected.ForegroundVersion && state.Media.Any(item => item.Id == expected.MediaId);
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
