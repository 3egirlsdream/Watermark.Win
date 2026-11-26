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
            var apply = Button(fixture.Window, "应用编辑器当前模板");
            var cancel = Button(fixture.Window, "取消任务");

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
            Assert.Equal(initialHistory + 1, controller.State.History.Count);
            Assert.Equal(1, second.Opens);
            Assert.Equal(1, second.Releases);
            using var pixels = SKBitmap.Decode(Assert.Single(controller.State.Media).Artifact.FilePath);
            Assert.Equal(SKColors.Blue, pixels.GetPixel(40, 40));

            void Click(Control target)
            {
                fixture.Window.UpdateLayout();
                var point = Center(target, fixture.Window);
                fixture.Window.MouseDown(point, MouseButton.Left);
                fixture.Window.MouseUp(point, MouseButton.Left);
            }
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
    public async Task RealWorkbench_PosterDragAndReplacementApplyOneOrderedRenderAndCancellationKeepsHistory()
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
        var button = Button(window, "应用编辑器当前模板");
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
        Assert.Equal(history + 1, host.Controller.State.History.Count);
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
            window.UpdateLayout();
            Click(button);
            await Until(() => Field<DesktopPosterPhotoAssignmentDialog?>(window, "posterAssignmentDialog") is { IsOpen: true });
            window.UpdateLayout();
            return Field<DesktopPosterPhotoAssignmentDialog>(window, "posterAssignmentDialog");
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

    [AvaloniaTheory]
    [InlineData("standard", 1280, 850, 3)]
    [InlineData("overflow", 900, 520, 16)]
    [InlineData("breakpoint", 600, 480, 3)]
    [InlineData("above-breakpoint", 601, 480, 3)]
    public async Task PosterAssignment_MatchesOriginalDesktopDialogGeometry(string sample, int width, int height, int slots)
    {
        var sources = Enumerable.Range(0, slots - 1)
            .Select(index => new WMPhotoImportSource(
                index == 1 ? new string('长', 80) + ".jpg" : $"photo-{index + 1}.png",
                _ => throw new InvalidOperationException("Layout only needs the display name.")));
        await using var selection = new WMNativePhotoSelection(sources.ToArray());
        var background = new Border();
        var surface = new Grid { Children = { background } };
        var window = new Window { Width = width, Height = height, Content = surface };
        await using var dialog = new DesktopPosterPhotoAssignmentDialog(window, background, selection, slots);
        surface.Children.Add(dialog);
        window.Show();
        try
        {
            window.UpdateLayout();
            await Task.Delay(40);
            window.UpdateLayout();
            var measurements = new Dictionary<string, double[]>
            {
                ["dialog"] = Measure(Id("desktop-poster-assignment-frame")),
                ["card"] = Measure(Id("poster-assignment-card")),
                ["header"] = Measure(Id("poster-assignment-header")),
                ["title"] = Measure(FindText("确认照片顺序")),
                ["description"] = Measure(FindText("照片会按从上到下的顺序填入海报槽位。")),
                ["close"] = Measure(Id("poster-assignment-close")),
                ["list"] = Measure(Id("poster-assignment-list")),
                ["row"] = Measure(Id("poster-assignment-item-0")),
                ["secondRow"] = Measure(Id("poster-assignment-item-1")),
                ["emptyRow"] = Measure(Id($"poster-assignment-item-{slots - 1}")),
                ["grip"] = Measure(Id("photo-grip-0").GetVisualDescendants().OfType<PhosphorIcon>().Single()),
                ["badge"] = Measure(Id("poster-assignment-index-0")),
                ["slotLabel"] = Measure(FindText("照片槽 1")),
                ["filename"] = Measure(FindText("photo-1.png")),
                ["up"] = Measure(Button(dialog, "上移照片 1")),
                ["down"] = Measure(Button(dialog, "下移照片 1")),
                ["downIcon"] = Measure(Button(dialog, "下移照片 1").GetVisualDescendants().OfType<PhosphorIcon>().Single()),
                ["replace"] = Measure(Button(dialog, "替换照片 1")),
                ["footer"] = Measure(Id("poster-assignment-footer")),
                ["count"] = Measure(Id("poster-assignment-count")),
                ["cancel"] = Measure(Button(dialog, "取消照片顺序")),
                ["confirm"] = Measure(Button(dialog, "生成海报"))
            };
            using var stream = typeof(DesktopPreviewWorkspaceTests).Assembly.GetManifestResourceStream(
                "Watermark.Avalonia.Tests.Fixtures.DesktopPosterAssignmentBrowserBaseline.json");
            using var baseline = JsonDocument.Parse(stream!);
            var expected = baseline.RootElement.GetProperty("samples").GetProperty(sample);
            foreach (var (name, measured) in measurements)
            {
                var rectangle = expected.GetProperty(name);
                for (var axis = 0; axis < measured.Length; axis++)
                {
                    var difference = Math.Abs(measured[axis] - rectangle[axis].GetDouble());
                    Assert.True(difference <= .025, $"{sample}/{name}[{axis}] differs by {difference:F3} DIP.");
                }
            }

            if (sample == "breakpoint")
            {
                var confirm = Button(dialog, "生成海报");
                var outer = Assert.IsType<ScrollViewer>(Assert.IsType<Border>(Id("desktop-poster-assignment-frame")).Child);
                Assert.True(outer.Extent.Height > outer.Viewport.Height);
                confirm.BringIntoView();
                window.UpdateLayout();
                Assert.True(outer.Offset.Y > 0);
                var point = Center(confirm, window);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Assert.True(await dialog.Result);
            }

            Control Id(string id) => dialog.GetVisualDescendants().OfType<Control>()
                .Single(control => AutomationProperties.GetAutomationId(control) == id);
            TextBlock FindText(string value) => dialog.GetVisualDescendants().OfType<TextBlock>().Single(control => control.Text == value);
            double[] Measure(Control control)
            {
                var width = control.Bounds.Width;
                var height = control.Bounds.Height;
                var corners = new Point[] { default, new(width, 0), new(0, height), new(width, height) }
                    .Select(point => control.TranslatePoint(point, surface)!.Value).ToArray();
                var x = corners.Min(point => point.X);
                var y = corners.Min(point => point.Y);
                return [x, y, corners.Max(point => point.X) - x, corners.Max(point => point.Y) - y];
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task RealWorkbench_PosterAssignmentIsPersistentSingleOwnedModalAndOwnerCloseDrainsIt()
    {
        await using var fixture=await Fixture.Open();var window=fixture.Window;var host=fixture.Host;var reads=0;await using var selection=new WMNativePhotoSelection([new WMPhotoImportSource("one",_=>{reads++;throw new InvalidOperationException();}),new WMPhotoImportSource("two",_=>{reads++;throw new InvalidOperationException();})]);
        var trigger=Button(Field<TemplateLibraryControls>(window,"templateSidebar"),"新建模板");trigger.Focus();var before=host.Metrics.Snapshot();var first=Open();await Until(()=>Field<DesktopPosterPhotoAssignmentDialog?>(window,"posterAssignmentDialog")is{IsOpen:true});var dialog=Field<DesktopPosterPhotoAssignmentDialog>(window,"posterAssignmentDialog");window.UpdateLayout();Assert.Empty(window.OwnedWindows);Assert.False(await Open());
        Button(dialog,"关闭照片确认").Focus();window.KeyPressQwerty(PhysicalKey.Z,RawInputModifiers.Control);window.KeyReleaseQwerty(PhysicalKey.Z,RawInputModifiers.Control);window.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});window.MouseDown(new Point(10,10),MouseButton.Left);window.MouseUp(new Point(10,10),MouseButton.Left);Assert.False(first.IsCompleted);Assert.True(dialog.IsOpen);Click(Button(dialog,"取消照片顺序"));Assert.False(await first);await Until(()=>Field<DesktopPosterPhotoAssignmentDialog?>(window,"posterAssignmentDialog")is null);Assert.True(trigger.IsFocused);
        var confirmed=Open();await Until(()=>Field<DesktopPosterPhotoAssignmentDialog?>(window,"posterAssignmentDialog")is{IsOpen:true});window.UpdateLayout();Click(Button(Field<DesktopPosterPhotoAssignmentDialog>(window,"posterAssignmentDialog"),"生成海报"));Assert.True(await confirmed);Assert.Equal(0,reads);Assert.Equal(before.Calls.OrderBy(p=>p.Key),host.Metrics.Snapshot().Calls.OrderBy(p=>p.Key));
        var closing=Open();await Until(()=>Field<DesktopPosterPhotoAssignmentDialog?>(window,"posterAssignmentDialog")is{IsOpen:true});window.Close();Assert.False(await closing);await Until(()=>!window.IsVisible);Assert.Equal(0,reads);
        Task<bool> Open()=>(Task<bool>)typeof(PhotoWorkspaceWindow).GetMethod("ConfirmPosterPhotoOrderAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,[selection,3])!;
        void Click(Control control){var point=Center(control,window);window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);}
    }
}
