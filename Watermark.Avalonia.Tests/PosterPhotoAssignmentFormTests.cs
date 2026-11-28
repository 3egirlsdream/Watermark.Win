using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class PosterPhotoAssignmentFormTests
{
    [AvaloniaTheory]
    [InlineData(625)]
    [InlineData(365)]
    public async Task Tab_KeepsTheSlotActionFocusedAfterReorderAndChoosingAReplacement(int height)
    {
        var first = new Source("one");
        var second = new Source("two");
        await using var selection = new WMNativePhotoSelection([first, second]);
        var response = new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var form = new PosterPhotoAssignmentForm(selection, 3, new Picker { Pick = _ => response.Task });
        var background = new Button();
        var root = new Grid { Children = { background } };
        var window = new Window { Width = 982, Height = height, Content = root };
        window.Show();
        Assert.True(background.Focus());
        await using var dialog = new DesktopPosterPhotoAssignmentDialog(window, background, form);
        root.Children.Add(dialog);
        try
        {
            Pump(window);
            Press(PhysicalKey.Tab);
            Assert.True(Id(form, "poster-assignment-close").IsFocused);
            Press(PhysicalKey.Tab);
            var down = Button(form, "下移照片 1");
            Assert.True(down.IsFocused);
            var outline = Assert.Single(down.GetVisualDescendants().OfType<DesktopAccountFocusOutline>());
            Assert.True(outline.IsEffectivelyVisible);
            Assert.Equal(down.Bounds.Size.Inflate(new Thickness(2)), outline.Bounds.Size);
            Press(PhysicalKey.Space);
            Assert.Equal(["two", "one"], selection.Sources.Select(source => source.DisplayName));
            Assert.True(Button(form, "下移照片 1").IsFocused);

            Press(PhysicalKey.Tab);
            Assert.True(Button(form, "替换照片 1").IsFocused);
            Press(PhysicalKey.Enter);
            Assert.True(form.IsBusy);
            response.SetResult([]);
            await form.PendingReplacement;
            Pump(window);
            Assert.True(Button(form, "替换照片 1").IsFocused);
            Press(PhysicalKey.Tab);
            Assert.True(Button(form, "上移照片 2").IsFocused);
            Press(PhysicalKey.Tab);
            Assert.True(Button(form, "替换照片 2").IsFocused);
            Press(PhysicalKey.Tab);
            Assert.True(Button(form, "取消照片顺序").IsFocused);
            Press(PhysicalKey.Tab);
            var confirm = Button(form, "生成海报");
            Assert.True(confirm.IsFocused);
            var scroll = Assert.Single(dialog.GetVisualDescendants().OfType<ScrollViewer>(), viewer => ReferenceEquals(viewer.Content, form));
            Assert.InRange(confirm.TranslatePoint(default, scroll)!.Value.Y + confirm.Bounds.Height, 0, scroll.Viewport.Height);
            Press(PhysicalKey.Enter);
            Assert.True(await dialog.Result.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(background.IsFocused);
            Assert.Equal(0, first.Opens + second.Opens);
        }
        finally
        {
            response.TrySetResult([]);
            window.Close();
        }

        void Press(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Pump(window);
        }
    }

    [AvaloniaTheory]
    [InlineData(310,310,true)][InlineData(390,390,true)][InlineData(600,600,true)][InlineData(601,601,false)][InlineData(768,768,false)][InlineData(560,1280,false)]
    public async Task CssResponsiveRows_PreserveTwoLineMobileActionsSlotBadgesAndMasaComponentDefaults(int width,int viewportWidth,bool narrow)
    {
        await using var selection=new WMNativePhotoSelection([new Source("first.png"),new Source(new string('长',80)+".jpg")]);using var form=new PosterPhotoAssignmentForm(selection,3,new Picker());form.ApplyViewport(viewportWidth,850);form.VerticalAlignment=VerticalAlignment.Top;
        var window=new Window{Width=width,Height=1000,Content=form};window.Show();Pump(window);
        try
        {
            var card=Assert.IsType<Border>(Id(form,"poster-assignment-card"));Assert.Equal(new CornerRadius(4),card.CornerRadius);Assert.Equal(default,card.BorderThickness);Assert.Equal(new Thickness(8),Assert.IsType<Border>(Id(form,"poster-assignment-footer")).Padding);
            Assert.Equal(narrow?new Thickness(16,18,16,12):new Thickness(22,22,22,14),Assert.IsType<Border>(Id(form,"poster-assignment-header")).Padding);
            for(var i=0;i<3;i++)
            {
                var row=Assert.IsType<Grid>(Id(form,$"photo-row-{i}"));var frame=Assert.IsType<Border>(Id(form,$"poster-assignment-item-{i}"));Assert.Equal(new CornerRadius(11),frame.CornerRadius);Assert.Equal(i==2?.58:1,frame.Opacity);Assert.InRange(Math.Abs(frame.Bounds.Height-(narrow&&i<2?93.52:62)),0,.02);
                Assert.True(frame.TranslatePoint(new(frame.Bounds.Width,0),form)!.Value.X<=form.Bounds.Width-(narrow?12:18)+.02,$"row {i}: {frame.Bounds}, form {form.Bounds}");
                var badge=Id(form,$"poster-assignment-index-{i}");Assert.Equal(narrow?28:30,badge.Bounds.Width);Assert.Equal(30,badge.Bounds.Height);
                if(i<2)
                {
                    var actions=Id(form,$"poster-assignment-actions-{i}");Assert.Equal(narrow?2:3,Grid.GetColumn(actions));Assert.Equal(narrow?1:0,Grid.GetRow(actions));Assert.Equal(narrow?3:4,row.ColumnDefinitions.Count);
                    Assert.True(actions.TranslatePoint(new(actions.Bounds.Width,actions.Bounds.Height),frame)!.Value.X<=frame.Bounds.Width-10);
                    foreach(var button in actions.GetVisualDescendants().OfType<Button>().Where(b=>b.Content is PhosphorIcon)){Assert.Null(button.ContentTemplate);var rendered=Assert.Single(button.GetVisualDescendants().OfType<PhosphorIcon>());Assert.Equal(new Size(24,24),rendered.Bounds.Size);}
                }
                else Assert.DoesNotContain(row.GetVisualDescendants().OfType<Button>(),_=>true);
            }
            var scroll=Assert.IsType<ScrollViewer>(Id(form,"poster-assignment-list"));Assert.Equal(narrow?ScrollBarVisibility.Disabled:ScrollBarVisibility.Auto,scroll.VerticalScrollBarVisibility);if(narrow)Assert.True(double.IsPositiveInfinity(scroll.MaxHeight));else Assert.Equal(459,scroll.MaxHeight,6);
            Assert.False(Button(form,"上移照片 1").IsEnabled);Assert.Equal(.38,Button(form,"上移照片 1").Opacity);Assert.False(Button(form,"下移照片 2").IsEnabled);Assert.All(form.GetVisualDescendants().OfType<Button>(),button=>{Assert.Equal(HorizontalAlignment.Center,button.HorizontalContentAlignment);Assert.Equal(VerticalAlignment.Center,button.VerticalContentAlignment);});
            var folder=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../artifacts/test-results/poster-assignment-native"));Directory.CreateDirectory(folder);using var raster=new RenderTargetBitmap(new PixelSize(width,(int)Math.Ceiling(form.Bounds.Height)));raster.Render(form);raster.Save(Path.Combine(folder,$"{width}-{viewportWidth}.png"));
        }
        finally{window.Close();await form.PendingDisposal;}
    }

    [AvaloniaFact]
    public async Task RepeatedReplacement_ReturnsTheSameTaskAndCloseWaitsForAllLateSources()
    {
        var original=new Source("original");await using var selection=new WMNativePhotoSelection([original]);var response=new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously);var picker=new Picker{Pick=_=>response.Task};using var form=new PosterPhotoAssignmentForm(selection,2,picker);
        var first=form.ReplaceAsync(0);Assert.Same(first,form.ReplaceAsync(0));Assert.Equal(1,picker.Calls);form.Dispose();Assert.False(form.PendingDisposal.IsCompleted);Assert.True(picker.Token.IsCancellationRequested);
        var late=new Source("late"){DisposeError=new IOException("late release")};var extra=new Source("extra");response.SetResult([late,extra]);await first;await form.PendingDisposal;Assert.Equal(new[]{1,1},new[]{late.Disposals,extra.Disposals});Assert.Equal(0,late.Opens+extra.Opens);Assert.Equal("original",selection.Sources[0].DisplayName);Assert.Equal(0,original.Disposals);
    }

    [AvaloniaFact]
    public async Task ExtraReleaseFailure_ReleasesEveryExtraAndUnacceptedReplacementWithoutChangingOrder()
    {
        var original=new Source("original");await using var selection=new WMNativePhotoSelection([original]);var next=new Source("next");var failing=new Source("bad"){DisposeError=new IOException("释放失败")};var last=new Source("last");var picker=new Picker{Pick=_=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([next,failing,last])};using var form=new PosterPhotoAssignmentForm(selection,2,picker);var notices=new List<string>();form.Notice+=(message,error)=>{Assert.True(error);notices.Add(message);};
        await form.ReplaceAsync(0);Assert.False(form.IsBusy);Assert.Equal("original",selection.Sources[0].DisplayName);Assert.Equal(new[]{1,1,1},new[]{next.Disposals,failing.Disposals,last.Disposals});Assert.Equal(0,next.Opens+failing.Opens+last.Opens);Assert.Equal(["释放失败"],notices);
    }

    [AvaloniaFact]
    public async Task PriorReleaseFailure_LeavesReplacementOwnedAndSelectionDisposalStillReleasesAllOthers()
    {
        var previous=new Source("previous"){DisposeError=new IOException("old")};var other=new Source("other");var next=new Source("next");var selection=new WMNativePhotoSelection([previous,other]);using var form=new PosterPhotoAssignmentForm(selection,2,new Picker{Pick=_=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([next])});var errors=0;form.Notice+=(_,_)=>errors++;
        await form.ReplaceAsync(0);Assert.Equal(1,errors);Assert.Equal("next",selection.Sources[0].DisplayName);Assert.Equal(0,next.Disposals);Assert.Equal(1,previous.Disposals);await selection.DisposeAsync();Assert.Equal(new[]{1,1,1},new[]{previous.Disposals,next.Disposals,other.Disposals});await selection.DisposeAsync();Assert.Equal(1,next.Disposals);
        var bad=new Source("bad"){DisposeError=new IOException("one")};var tail=new Source("tail");var second=new WMNativePhotoSelection([bad,tail]);await Assert.ThrowsAsync<IOException>(()=>second.DisposeAsync().AsTask());Assert.Equal(1,tail.Disposals);Assert.Empty(second.Sources);await second.DisposeAsync();Assert.Equal(1,bad.Disposals);
    }

    [AvaloniaTheory]
    [InlineData(false)][InlineData(true)]
    public async Task RejectedReplacement_ReleasesTransferredSourceWhenSelectionClosedOrIndexInvalid(bool close)
    {
        await using var selection=new WMNativePhotoSelection([new Source("old")]);if(close)await selection.DisposeAsync();var next=new Source("next");if(close)await Assert.ThrowsAsync<ObjectDisposedException>(()=>selection.ReplaceAsync(0,next));else await Assert.ThrowsAsync<ArgumentOutOfRangeException>(()=>selection.ReplaceAsync(2,next));Assert.Equal(1,next.Disposals);Assert.Equal(0,next.Opens);
    }

    [AvaloniaFact]
    public async Task DragFeedbackAndPersistentDesktopModal_EndOnEscapeWithoutReorderAndDrainOnOwnerClose()
    {
        await using var selection=new WMNativePhotoSelection([new Source("one"),new Source("two")]);var response=new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously);var picker=new Picker{Pick=_=>response.Task};using var form=new PosterPhotoAssignmentForm(selection,3,picker);var background=new Button{Content="background"};var root=new Grid{Children={background}};var window=new Window{Width=900,Height=600,Content=root};window.Show();await using var dialog=new DesktopPosterPhotoAssignmentDialog(window,background,form);root.Children.Add(dialog);Pump(window);
        try
        {
            var frame=Id(dialog,"desktop-poster-assignment-frame");Assert.Equal(560,frame.Bounds.Width);Assert.True(frame.Bounds.Height<=540);Assert.False(background.IsHitTestVisible);
            window.MouseDown(new Point(10,10),MouseButton.Left);window.MouseUp(new Point(10,10),MouseButton.Left);Escape();Assert.True(dialog.IsOpen);Assert.False(dialog.Result.IsCompleted);
            var grip=Id(form,"photo-grip-0");var from=grip.TranslatePoint(new Point(10,10),window)!.Value;window.MouseDown(from,MouseButton.Left);window.MouseMove(from+new Vector(0,12));var row=Id(form,"poster-assignment-item-0");Assert.Equal(.56,row.Opacity);Escape();Assert.Equal(1,row.Opacity);Assert.Null(row.RenderTransform);window.MouseUp(from,MouseButton.Left);Assert.Equal("one",selection.Sources[0].DisplayName);Assert.True(dialog.IsOpen);
            var pending=form.ReplaceAsync(0);Assert.All(form.GetVisualDescendants().OfType<Button>().Where(button=>button is not RepeatButton),button=>Assert.False(button.IsEnabled));window.Close();Assert.False(await dialog.Result);var disposal=dialog.DisposeAsync().AsTask();Assert.False(disposal.IsCompleted);var late=new Source("late");response.SetResult([late]);await pending;await disposal;Assert.Equal(1,late.Disposals);Assert.Equal(0,late.Opens);
        }
        finally{response.TrySetResult([]);await dialog.DisposeAsync();window.Close();}
        void Escape(){window.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});Pump(window);}
    }
    [AvaloniaFact]
    public async Task WholeRowMouseDrag_AutoScrollsTheLongListCommitsOnceAndStopsAfterRelease()
    {
        var sources=Enumerable.Range(0,12).Select(i=>new Source(i.ToString())).ToArray();await using var selection=new WMNativePhotoSelection(sources);using var form=new PosterPhotoAssignmentForm(selection,12,new Picker());form.ApplyViewport(1280,600);var window=new Window{Width=560,Height=480,Content=form};window.Show();Pump(window);
        try
        {
            var scroll=Assert.IsType<ScrollViewer>(Id(form,"poster-assignment-list"));Assert.True(scroll.Extent.Height>scroll.Viewport.Height);var from=Id(form,"photo-row-0").TranslatePoint(new(80,20),window)!.Value;var edge=scroll.TranslatePoint(new(100,scroll.Bounds.Height-5),window)!.Value;window.MouseDown(from,MouseButton.Left);window.MouseMove(edge);
            var end=DateTime.UtcNow.AddSeconds(3);while(scroll.Offset.Y<90&&DateTime.UtcNow<end){await Task.Delay(20);Pump(window);}Assert.True(scroll.Offset.Y>=90);
            var top=scroll.TranslatePoint(default,window)!.Value.Y;var bottom=top+scroll.Bounds.Height;var target=Enumerable.Range(1,11).Select(i=>(Index:i,Row:Id(form,$"photo-row-{i}"))).Last(item=>{var p=item.Row.TranslatePoint(default,window)!.Value;return p.Y>top+4&&p.Y+item.Row.Bounds.Height<bottom-4;});var point=target.Row.TranslatePoint(new(80,target.Row.Bounds.Height/2),window)!.Value;window.MouseMove(point);window.MouseUp(point,MouseButton.Left);Pump(window);Assert.Equal("0",selection.Sources[target.Index].DisplayName);
            var offset=scroll.Offset.Y;await Task.Delay(80);Pump(window);Assert.Equal(offset,scroll.Offset.Y);Assert.All(sources,source=>Assert.Equal(0,source.Opens));
        }
        finally{form.Dispose();window.Close();await form.PendingDisposal;}
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesktopDropOutsideTheListDoesNotReorderRowsHiddenBehindTheHeaderOrFooter(bool above)
    {
        var sources = Enumerable.Range(0, 12).Select(index => new Source($"photo-{index}.png")).ToArray();
        await using var selection = new WMNativePhotoSelection(sources);
        var originalOrder = selection.Sources.ToArray();
        using var form = new PosterPhotoAssignmentForm(selection, sources.Length, new Picker());
        var background = new Button();
        var root = new Grid { Children = { background } };
        var window = new Window { Width = 982, Height = 625, Content = root };
        window.Show();
        await using var dialog = new DesktopPosterPhotoAssignmentDialog(window, background, form);
        root.Children.Add(dialog);
        try
        {
            Pump(window);
            var list = Assert.IsType<ScrollViewer>(Id(form, "poster-assignment-list"));
            list.Offset = new Vector(0, 220);
            Pump(window);
            var viewport = BoundsInWindow(list);
            var adjacent = BoundsInWindow(Id(form, above ? "poster-assignment-header" : "poster-assignment-footer"));
            var frames = Enumerable.Range(0, sources.Length).Select(index => Id(form, $"poster-assignment-item-{index}")).ToArray();
            var origin = frames.First(frame => viewport.Deflate(new Thickness(4)).Contains(BoundsInWindow(frame)));
            var hidden = frames.Select(BoundsInWindow).Select(frame => frame.Intersect(adjacent)).First(area => area.Height > 12);
            var from = BoundsInWindow(origin).Center;
            var target = new Point(from.X, hidden.Center.Y);
            Assert.False(viewport.Contains(target));
            Assert.True(adjacent.Contains(target));

            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(from + new Vector(0, 12));
            Assert.Equal(.56, origin.Opacity);
            window.MouseMove(target);
            Pump(window);
            Assert.Contains(frames, frame => !ReferenceEquals(frame, origin) && BoundsInWindow(frame).Contains(target));
            window.MouseUp(target, MouseButton.Left);
            Pump(window);

            Assert.Equal(originalOrder, selection.Sources);
            Assert.True(dialog.IsOpen);
            Assert.Equal(1, origin.Opacity);
            Assert.All(sources, source => Assert.Equal(0, source.Opens));
        }
        finally { window.Close(); }

        Rect BoundsInWindow(Control control) => new(control.TranslatePoint(default, window)!.Value, control.Bounds.Size);
    }

    private static Control Id(Control root,string id)=>root.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)==id);
    private static Button Button(Control root,string name)=>root.GetVisualDescendants().OfType<Button>().Single(c=>AutomationProperties.GetName(c)==name);
    private static void Pump(Window window){Dispatcher.UIThread.RunJobs();window.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
    private sealed class Picker:IWMPhotoPicker
    {
        public int Calls;public CancellationToken Token;public Func<CancellationToken,Task<IReadOnlyList<IWMPhotoImportSource>>> Pick=_=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([]);
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker){Calls++;Token=token;return Pick(token);}
    }
    private sealed class Source(string name):IWMPhotoImportSource
    {
        public string DisplayName=>name;public string? MimeType=>"image/png";public int Opens,Disposals;public Exception? DisposeError;
        public ValueTask<Stream> OpenReadAsync(CancellationToken token){Opens++;throw new InvalidOperationException("Assignment UI must not read photos.");}
        public ValueTask DisposeAsync(){Disposals++;if(DisposeError is{} error)throw error;return ValueTask.CompletedTask;}
    }
}
