using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Automation;
using Avalonia.VisualTree;
using System.Text.Json;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class DesktopPreviewWorkspaceTests
{
    [AvaloniaFact]
    public async Task RealWorkbench_PosterCancelAndWindowCloseSettleAJobBeforeReopening()
    {
        foreach (var closeWindow in new[] { false, true })
        {
            var canvas = new WMCanvas
            {
                LayoutSchemaVersion = 2,
                CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 80, ReferenceHeight = 80 },
                ImageProperties = new() { Show = false }
            };
            var node = new WMContainer { Style = new() { Position = WMPosition.Absolute,
                Width = WMStyleLength.Percent(100), Height = WMStyleLength.Percent(100) } };
            canvas.Children.Add(node);
            WMPosterAssetSlots.Ensure(canvas, node).Purpose = WMPosterAssetPurpose.Photo;
            var first = new PosterSource("first", SKColors.Red);
            var second = new PosterSource("retry", SKColors.Blue);
            var photos = new Queue<PosterSource>([first, second]);
            await using var fixture = await Fixture.Open(emptyWorkspaceTemplate: canvas,
                photoPickerFactory: (_, _) => new AssignmentPicker(() => [photos.Dequeue()]));
            var host = fixture.Host;
            var controller = host.Controller;
            var sessionId = controller.State.SessionId!;
            var initialHistory = controller.State.History.Count;
            var field = typeof(WMWorkspaceController).GetField("posterApplicationProcessor", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var processor = new HeldPosterProcessor((IWMPosterApplicationProcessor)field.GetValue(controller)!);
            field.SetValue(controller, processor);
            var apply = Button(fixture.Window, "应用编辑器模板");
            var cancel = Button(fixture.Window, "取消任务");

            await Until(() => apply.IsEffectivelyVisible && apply.IsEffectivelyEnabled);
            Click(apply);
            var token = await processor.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            try
            {
                await Until(() => cancel.IsEffectivelyVisible && cancel.IsEnabled);
                if (closeWindow) fixture.Window.Close();
                else
                {
                    Click(cancel);
                    Click(apply);
                    Assert.Same(second, Assert.Single(photos));
                }
                Assert.True(token.IsCancellationRequested);
                Assert.True(fixture.Window.IsVisible);
            }
            finally { processor.Release.TrySetResult(); }

            Assert.False(await Field<Task<bool>>(fixture.Window, "posterRun").WaitAsync(TimeSpan.FromSeconds(10)));
            if (closeWindow) await Until(() => !fixture.Window.IsVisible);
            else await Until(() => !cancel.IsVisible);
            var reopened = await host.Sessions.OpenAsync(sessionId);
            Assert.True(reopened.IsOpened);
            Assert.Equal(WMWorkspaceJobStatus.Canceled, reopened.Session!.ActiveJobCheckpoint!.Status);
            Assert.Equal(initialHistory, reopened.Session.Transactions.Count);
            Assert.Empty(reopened.Session.Artifacts);
            Assert.Empty(Directory.EnumerateFiles(Path.Combine(host.Sessions.GetSessionDirectory(sessionId), "sources")));
            Assert.Equal(1, first.Opens);
            Assert.Equal(1, first.Releases);

            if (closeWindow) continue;
            Click(apply);
            await Until(() => controller.State.ActiveJob.Status == WMWorkspaceJobStatus.Completed && controller.State.PreviewUrl is not null);
            Assert.Empty(controller.State.History);
            Assert.Equal(1, second.Opens);
            Assert.Equal(1, second.Releases);
            using var pixels = SKBitmap.Decode(Assert.Single(controller.State.Media).Artifact.FilePath);
            Assert.Equal(SKColors.Blue, pixels.GetPixel(40, 40));

            static void Click(Button target) =>
                target.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        }
    }

    private sealed class HeldPosterProcessor(IWMPosterApplicationProcessor inner) : IWMPosterApplicationProcessor
    {
        public TaskCompletionSource<CancellationToken> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyList<WMDerivedMediaOutput>> ExecuteAsync(WMPosterApplicationPlan plan,
            IReadOnlyDictionary<string, WMImageArtifact> artifacts, string sessionDirectory, CancellationToken token)
        {
            var result = await inner.ExecuteAsync(plan, artifacts, sessionDirectory, token);
            if (Entered.TrySetResult(token)) await Release.Task;
            return result;
        }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_PosterDragAndReplacementApplyOneOrderedRender()
    {
        var canvas = new WMCanvas
        {
            ID = Guid.NewGuid().ToString("N").ToUpperInvariant(),
            Name = "照片槽验证",
            LayoutSchemaVersion = 2,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 240, ReferenceHeight = 80 },
            ImageProperties = new() { Show = false },
            BackgroundColor = "#FFFFFFFF"
        };
        for (var index = 0; index < 3; index++)
        {
            var node = new WMContainer
            {
                ID = Guid.NewGuid().ToString("N").ToUpperInvariant(),
                PNode = new(index, "0"),
                Style = new()
                {
                    Position = WMPosition.Absolute,
                    Left = WMStyleLength.Percent(index * 100d / 3),
                    Top = WMStyleLength.Percent(0),
                    Width = WMStyleLength.Percent(100d / 3),
                    Height = WMStyleLength.Percent(100)
                }
            };
            canvas.Children.Add(node);
            WMPosterAssetSlots.Ensure(canvas, node).Purpose = WMPosterAssetPurpose.Photo;
        }

        var cancelled = new[] { new PosterSource("cancel-red", SKColors.Red), new PosterSource("cancel-blue", SKColors.Blue) };
        var confirmed = new[] { new PosterSource("red", SKColors.Red), new PosterSource("blue", SKColors.Blue) };
        var replacement = new PosterSource("lime", SKColors.Lime);
        var sourceBatches = new Queue<IWMPhotoImportSource[]>([cancelled, confirmed]);
        await using var fixture = await Fixture.Open(emptyWorkspaceTemplate: canvas, photoPickerFactory: (_, multiple) =>
            new AssignmentPicker(() => multiple ? sourceBatches.Dequeue() : [replacement]));
        var window = fixture.Window;
        var host = fixture.Host;
        var button = Button(window, "应用编辑器模板");
        // Initialization creates the session before it switches from the gallery into the workbench.
        await Until(() => !Field<bool>(window, "galleryMode") && button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
        var before = host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).ToArray();
        var history = host.Controller.State.History.Count;

        var dialog = await Open();
        DragFirstRowToSecond(dialog);
        Click(Button(dialog, "取消照片顺序"));
        await Until(() => Field<DesktopPosterPhotoAssignmentDialog?>(window, "posterAssignmentDialog") is null
                          && cancelled.All(source => source.Releases == 1));
        Assert.All(cancelled, source => Assert.Equal(0, source.Opens));
        Assert.Empty(host.Controller.State.Media);
        Assert.Null(host.Controller.State.PreviewUrl);
        Assert.Equal(history, host.Controller.State.History.Count);
        Assert.Equal(before, host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));

        dialog = await Open();
        DragFirstRowToSecond(dialog);
        Click(Button(dialog, "替换照片 2"));
        await Until(() => !dialog.Form.IsBusy && confirmed[0].Releases == 1);
        Assert.All(confirmed.Append(replacement), source => Assert.Equal(0, source.Opens));
        Assert.Equal(before, host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
        Click(Button(dialog, "生成海报"));
        await Until(() => host.Controller.State.Media.Count == 1 && host.Controller.State.PreviewUrl is not null);
        Assert.Equal(history, host.Controller.State.History.Count);
        Assert.Equal(new[] { 0, 1, 1 }, confirmed.Append(replacement).Select(source => source.Opens));
        Assert.All(confirmed.Append(replacement), source => Assert.Equal(1, source.Releases));
        var callsBefore = before.ToDictionary(pair => pair.Key, pair => pair.Value);
        Assert.Equal(callsBefore.GetValueOrDefault(WMWorkspaceMetricStage.Replay) + 1,
            host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay));
        var generated = Assert.Single(host.Controller.State.Media);
        using var pixels = SKBitmap.Decode(generated.Artifact.FilePath);
        Assert.Equal(SKColors.Blue, pixels.GetPixel(40, 40));
        Assert.Equal(SKColors.Lime, pixels.GetPixel(120, 40));
        Assert.Equal(SKColors.White, pixels.GetPixel(200, 40));

        async Task<DesktopPosterPhotoAssignmentDialog> Open()
        {
            await Until(() => button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
            var overlay = window.GetModalOverlayHost(Field<Grid>(window, "overlayRoot"));
            var opened = new TaskCompletionSource<DesktopPosterPhotoAssignmentDialog>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnChildrenChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
            {
                if (args.NewItems?.OfType<DesktopPosterPhotoAssignmentDialog>().SingleOrDefault() is { } dialog)
                    opened.TrySetResult(dialog);
            }
            overlay.Children.CollectionChanged += OnChildrenChanged;
            try
            {
                button.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
                var dialog = await opened.Task.WaitAsync(TimeSpan.FromSeconds(15));
                window.UpdateLayout();
                Assert.True(dialog.IsOpen);
                return dialog;
            }
            finally { overlay.Children.CollectionChanged -= OnChildrenChanged; }
        }

        void DragFirstRowToSecond(DesktopPosterPhotoAssignmentDialog modal)
        {
            var frames = modal.GetVisualDescendants().OfType<Border>().Where(border =>
                AutomationProperties.GetAutomationId(border)?.StartsWith("poster-assignment-item-", StringComparison.Ordinal) == true).ToArray();
            var from = frames[0].TranslatePoint(new Point(105, 31), window)!.Value;
            var to = frames[1].TranslatePoint(new Point(105, 31), window)!.Value;
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to);
            window.MouseUp(to, MouseButton.Left);
            window.UpdateLayout();
        }

        void Click(Control control)
        {
            var point = Center(control, window);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
        }
    }

    private sealed class PosterSource(string name, SKColor color) : IWMPhotoImportSource
    {
        public string DisplayName => name + ".png";
        public string MimeType => "image/png";
        public int Opens { get; private set; }
        public int Releases { get; private set; }

        public ValueTask<Stream> OpenReadAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Opens++;
            using var bitmap = new SKBitmap(80, 80);
            bitmap.Erase(color);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return ValueTask.FromResult<Stream>(new MemoryStream(png.ToArray(), writable: false));
        }

        public ValueTask DisposeAsync()
        {
            Releases++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class AssignmentPicker(Func<IReadOnlyList<IWMPhotoImportSource>> pick) : IWMPhotoPicker
    {
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token = default,
            WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(pick());
        }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_PosterAssignmentIsPersistentSingleOwnedModalAndOwnerCloseDrainsIt()
    {
        await using var fixture=await Fixture.Open();var window=fixture.Window;var host=fixture.Host;var reads=0;await using var selection=new WMNativePhotoSelection([new WMPhotoImportSource("one",_=>{reads++;throw new InvalidOperationException();}),new WMPhotoImportSource("two",_=>{reads++;throw new InvalidOperationException();})]);
        var trigger=Field<DesktopPreviewControls>(window,"previewPane").DesignTemplateButton;Assert.True(trigger.Focus());var before=host.Metrics.Snapshot();var first=Open();await Until(()=>Field<DesktopPosterPhotoAssignmentDialog?>(window,"posterAssignmentDialog")is{IsOpen:true});var dialog=Field<DesktopPosterPhotoAssignmentDialog>(window,"posterAssignmentDialog");window.UpdateLayout();Assert.Empty(window.OwnedWindows);Assert.False(await Open());
        Button(dialog,"关闭照片确认").Focus();window.KeyPressQwerty(PhysicalKey.Z,RawInputModifiers.Control);window.KeyReleaseQwerty(PhysicalKey.Z,RawInputModifiers.Control);window.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});window.MouseDown(new Point(10,10),MouseButton.Left);window.MouseUp(new Point(10,10),MouseButton.Left);Assert.False(first.IsCompleted);Assert.True(dialog.IsOpen);Click(Button(dialog,"取消照片顺序"));Assert.False(await first);await Until(()=>Field<DesktopPosterPhotoAssignmentDialog?>(window,"posterAssignmentDialog")is null);Assert.True(trigger.IsFocused);
        var confirmed=Open();await Until(()=>Field<DesktopPosterPhotoAssignmentDialog?>(window,"posterAssignmentDialog")is{IsOpen:true});window.UpdateLayout();Click(Button(Field<DesktopPosterPhotoAssignmentDialog>(window,"posterAssignmentDialog"),"生成海报"));Assert.True(await confirmed);Assert.Equal(0,reads);Assert.Equal(before.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));
        var closing=Open();await Until(()=>Field<DesktopPosterPhotoAssignmentDialog?>(window,"posterAssignmentDialog")is{IsOpen:true});window.Close();Assert.False(await closing);await Until(()=>!window.IsVisible);Assert.Equal(0,reads);
        Task<bool> Open()=>(Task<bool>)typeof(PhotoWorkspaceWindow).GetMethod("ConfirmPosterPhotoOrderAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,[selection,3])!;
        void Click(Control control){var point=Center(control,window);window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);}
    }
}
