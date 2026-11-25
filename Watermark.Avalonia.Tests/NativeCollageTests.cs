using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeCollageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-native-collage-tests", Guid.NewGuid().ToString("N"));
    [Theory]
    [InlineData(WMCollageDirection.Horizontal, 140, 60)]
    [InlineData(WMCollageDirection.Vertical, 100, 90)]
    public async Task DraftSaveAndGenerate_ReuseSharedArtifactAndKeepHistoryAndSession(WMCollageDirection direction, int width, int height)
    {
        await using var host = await HostAsync();
        var id = host.Controller.State.SessionId!; var initial = host.Controller.State;
        var ids = initial.Media.Select(item => item.Id).Reverse().ToArray();
        var before = host.Metrics.Snapshot();
        await host.Controller.UpdateCollageDraftAsync(new(ids, direction)); await host.Controller.CommitCollageDraftAsync();
        Assert.Equal(initial.History.Count, host.Controller.State.History.Count);
        Assert.Equal(before.Calls, host.Metrics.Snapshot().Calls);
        await host.Controller.ExecuteCollageAsync(); var state = host.Controller.State;
        Assert.Null(state.ErrorMessage); Assert.Equal(initial.History.Count + 1, state.History.Count);
        var derived = state.CurrentMedia!;
        using (var bitmap = SKBitmap.Decode(derived.Artifact.FilePath))
        {
            Assert.Equal(width, bitmap.Width); Assert.Equal(height, bitmap.Height);
            Assert.Equal(SKColors.Blue, bitmap.GetPixel(10, 10));
            Assert.Equal(SKColors.Red, bitmap.GetPixel(direction == WMCollageDirection.Horizontal ? 50 : 10, direction == WMCollageDirection.Vertical ? 40 : 10));
        }
        var rendered = host.Metrics.Snapshot();
        Assert.Equal(2, rendered.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode) - before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
        Assert.Equal(1, rendered.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode) - before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));
        await host.Controller.UndoAsync(); Assert.Equal(2, host.Controller.State.Media.Count);
        await host.Controller.RedoAsync(); Assert.Contains(host.Controller.State.Media, media => media.Id == derived.Id && media.Artifact.Id == derived.Artifact.Id);
        Assert.Equal(derived.Id, host.Controller.State.CurrentMediaId);
        Assert.True(host.Controller.State.CurrentMedia!.IsSelected);
        Assert.True(await host.OpenAsync(id)); Assert.Equal(ids, host.Controller.State.CollageTool.Draft.OrderedMediaIds);
        await host.Controller.ExecuteCollageAsync();
        Assert.Equal(derived.Artifact.FilePath, host.Controller.State.CurrentMedia!.Artifact.FilePath);
        Assert.Equal(rendered.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode), host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
        Assert.Equal(rendered.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode), host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));
    }

    [Fact]
    public async Task CancelAfterPublication_KeepsGeneratedCollageDurable()
    {
        await using var host = await HostAsync();
        using var cancellation = new CancellationTokenSource();
        var sessionId = host.Controller.State.SessionId!;
        await host.Controller.UpdateCollageDraftAsync(new(
            host.Controller.State.Media.Select(media => media.Id).ToArray(), WMCollageDirection.Horizontal));
        void CancelWhenPublished(WMWorkspaceState state)
        {
            if (state.ActiveJob is { Kind: WMWorkspaceJobKind.DerivedMedia, Status: WMWorkspaceJobStatus.Completed })
                cancellation.Cancel();
        }
        host.Controller.Changed += CancelWhenPublished;
        string result;
        try { result = await host.Controller.ExecuteCollageAsync(cancellation.Token); }
        finally { host.Controller.Changed -= CancelWhenPublished; }

        Assert.True(cancellation.IsCancellationRequested);
        Assert.True(await host.OpenAsync(sessionId));
        Assert.Equal(WMWorkspaceJobStatus.Completed, host.Controller.State.ActiveJob.Status);
        Assert.Equal(result, host.Controller.State.CurrentMediaId);
        Assert.True(File.Exists(host.Controller.State.CurrentMedia!.Artifact.FilePath));
    }

    [AvaloniaFact]
    public async Task Controls_ReorderRemoveAndAddSharedDraftWithCenteredPhosphorActions()
    {
        await using var host = await HostAsync();
        var controls = new CollageControls();
        controls.DraftChanged += draft => { host.Controller.UpdateCollageDraftAsync(draft).GetAwaiter().GetResult(); controls.Present(host.Controller.State, _ => null); };
        await host.Controller.UpdateCollageDraftAsync(new(host.Controller.State.Media.Select(item => item.Id).ToArray(), WMCollageDirection.Horizontal));
        controls.Present(host.Controller.State, _ => null);
        var window = new Window { Width = 330, Height = 720, Content = controls }; window.Show();
        try
        {
            Click(controls, "下移 red.png");
            Assert.Equal("blue.png", host.Controller.State.Media.First(item => item.Id == host.Controller.State.CollageTool.Draft.OrderedMediaIds[0]).DisplayName);
            Click(controls, "移除 red.png"); Assert.Single(host.Controller.State.CollageTool.Draft.OrderedMediaIds);
            Assert.False(Button(controls, "生成拼图").IsEnabled);
            Click(controls, "加入 red.png"); Click(controls, "纵向");
            Assert.Equal(WMCollageDirection.Vertical, host.Controller.State.CollageTool.Draft.Direction);
            Assert.True(Button(controls, "生成拼图").IsEnabled);
            Assert.NotEmpty(controls.GetVisualDescendants().OfType<PhosphorIcon>());
            Assert.All(controls.GetVisualDescendants().OfType<Button>(), item => Assert.Equal(VerticalAlignment.Center, item.VerticalContentAlignment));
            controls.Present(host.Controller.State with { CollageTool = host.Controller.State.CollageTool with { IsBusy = true } }, _ => null);
            Assert.False(Button(controls, "横向").IsEnabled); Assert.True(Button(controls, "生成拼图").IsEnabled);
        }
        finally { window.Close(); }
    }
    private static Button Button(Control controls, string label) => Assert.Single(controls.GetVisualDescendants().OfType<Button>(), item => AutomationProperties.GetName(item) == label);
    private static void Click(Control controls, string label) => Button(controls, label).RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    private async Task<WMNativeWorkspaceHost> HostAsync()
    {
        Directory.CreateDirectory(root); var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions")); await host.CreateAsync();
        await host.Controller.ImportMediaAsync([Photo("red.png", 100, 60, SKColors.Red), Photo("blue.png", 40, 30, SKColors.Blue)]);
        await host.Controller.SetModeAsync(WMWorkspaceMode.Collage); return host;
    }
    private IWMPhotoImportSource Photo(string name, int width, int height, SKColor color)
    {
        var path = Path.Combine(root, name); using var bitmap = new SKBitmap(width, height); bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap); using var encoded = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, encoded.ToArray());
        return new WMPhotoImportSource(name, _ => Task.FromResult<Stream>(File.OpenRead(path)));
    }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
