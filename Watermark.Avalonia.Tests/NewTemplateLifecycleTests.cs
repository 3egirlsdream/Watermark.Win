using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
namespace Watermark.Avalonia.Tests;
public sealed class NewTemplateLifecycleTests
{
    [AvaloniaTheory]
    [InlineData("1:1",6000,6000)][InlineData("4:3",6000,4500)][InlineData("3:4",4500,6000)][InlineData("3:2",6000,4000)][InlineData("2:3",4000,6000)][InlineData("16:9",6000,3375)][InlineData("9:16",3375,6000)]
    public async Task EveryOriginalRatio_CreatesCanonicalV2WithoutPrimary(string ratio,int width,int height)
    {
        var root=Path.Combine(Path.GetTempPath(),"wm-new-form-"+Guid.NewGuid().ToString("N"));await using var library=new WMNativeTemplateLibraryHost(root);using var form=new NewTemplateForm(library,new Picker());var window=Show(form);
        try
        {
            Select(form,"画布策略").SelectedIndex=1;Select(form,"画布比例").SelectedItem=ratio;form.GetVisualDescendants().OfType<ToggleSwitch>().Single().IsChecked=false;
            string? created=null;var calls=0;form.Created+=id=>{created=id;calls++;};await form.CreateAsync();Assert.Equal(1,calls);Assert.NotNull(created);
            var saved=await WMTemplateDocument.LoadAsync(library.ConfigPath(created!));Assert.Equal(WMLayoutMigration.CurrentSchemaVersion,saved.LayoutSchemaVersion);Assert.Equal(WMCanvasSizingMode.Fixed,saved.CanvasSizing.Mode);Assert.Equal(width,saved.CanvasSizing.ReferenceWidth);Assert.Equal(height,saved.CanvasSizing.ReferenceHeight);Assert.False(saved.HasPrimaryImage);Assert.Empty(WMPosterAssetSlots.OrderedPhotoSlots(saved));
        }
        finally{form.Dispose();await form.PendingDisposal;window.Close();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [AvaloniaFact]
    public async Task DesktopClose_WaitsForLatePickerAndNeverOpensOrCreatesFromIt()
    {
        var root=Path.Combine(Path.GetTempPath(),"wm-new-window-"+Guid.NewGuid().ToString("N"));await using var library=new WMNativeTemplateLibraryHost(root);var pending=new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously);var picker=new Picker{Run=_=>pending.Task};await using var window=new NewTemplateWindow(library,picker);window.Show();window.UpdateLayout();
        var operation=window.Form.ChooseAsync();window.Close();Assert.False(window.Form.PendingDisposal.IsCompleted);var late=new Source();pending.SetResult([late]);await operation;await window.DisposeAsync();
        Assert.Equal(1,late.Disposals);Assert.Equal(0,late.Opens);Assert.Empty(Directory.Exists(library.TemplatesRoot)?Directory.EnumerateFiles(library.TemplatesRoot,"config.json",SearchOption.AllDirectories):[]);
        if(Directory.Exists(root))Directory.Delete(root,true);
    }
    [AvaloniaFact]
    public async Task Creation_UsesSnapshotAndRejectsLateSuccessAfterCancel()
    {
        WMNewPosterTemplateOptions? captured=null;CancellationToken received=default;var response=new TaskCompletionSource<WMLocalTemplateResult>(TaskCreationOptions.RunContinuationsAsynchronously);var calls=0;
        using var form=new NewTemplateForm((options,token)=>{captured=options;received=token;calls++;return response.Task;},new Picker());var window=Show(form);
        try
        {
            Select(form,"画布策略").SelectedIndex=1;Select(form,"画布比例").SelectedItem="3:4";form.GetVisualDescendants().OfType<ToggleSwitch>().Single().IsChecked=false;var name=form.GetVisualDescendants().OfType<TextBox>().Single();name.Text="初始模板";
            var created=0;var canceled=0;form.Created+=_=>created++;form.Canceled+=()=>canceled++;var task=form.CreateAsync();Assert.Same(task,form.CreateAsync());Assert.Equal(1,calls);
            name.Text="后来输入";Select(form,"画布策略").SelectedIndex=0;Select(form,"画布比例").SelectedItem="16:9";
            Assert.Equal("初始模板",captured!.Name);Assert.Equal(WMCanvasSizingMode.Fixed,captured.CanvasSizing.Mode);Assert.Equal((4500,6000),(captured.CanvasSizing.ReferenceWidth,captured.CanvasSizing.ReferenceHeight));Assert.False(captured.HasPrimaryAsset);
            form.RequestCancel();Assert.True(received.IsCancellationRequested);Assert.False(form.PendingDisposal.IsCompleted);response.SetResult(new(WMTemplateMarketplaceStatus.Succeeded,"late"));await task;await form.PendingDisposal;Assert.Equal(0,created);Assert.Equal(1,canceled);
        }
        finally{form.Dispose();response.TrySetResult(new(WMTemplateMarketplaceStatus.Failed));await form.PendingDisposal;window.Close();}
    }
    [AvaloniaFact]
    public async Task BusyCircle_PausesWithAncestorAndStopsOnDisposeWithoutPhotoReads()
    {
        var response=new TaskCompletionSource<WMLocalTemplateResult>(TaskCreationOptions.RunContinuationsAsynchronously);var picker=new Picker();using var form=new NewTemplateForm((_,_)=>response.Task,picker);var owner=new Border{Child=form};var window=Show(owner);
        try
        {
            Select(form,"画布策略").SelectedIndex=1;var task=form.CreateAsync();var spinner=form.GetVisualDescendants().OfType<DesktopLoadingSpinner>().Single();await TickUntilAsync(()=>spinner.Elapsed>TimeSpan.Zero);Assert.True(spinner.Elapsed>TimeSpan.Zero);Assert.Equal(14,spinner.Width);Assert.Equal(14,spinner.Height);
            owner.IsVisible=false;var paused=spinner.Elapsed;await Tick();await Tick();Assert.Equal(paused,spinner.Elapsed);owner.IsVisible=true;await TickUntilAsync(()=>spinner.Elapsed>paused);Assert.True(spinner.Elapsed>paused);
            form.Dispose();Assert.Equal(TimeSpan.Zero,spinner.Elapsed);await Tick();Assert.Equal(TimeSpan.Zero,spinner.Elapsed);Assert.Equal(0,picker.Calls);response.SetResult(new(WMTemplateMarketplaceStatus.Failed));await task;await form.PendingDisposal;
        }
        finally{form.Dispose();response.TrySetResult(new(WMTemplateMarketplaceStatus.Failed));await form.PendingDisposal;window.Close();}
    }
    [AvaloniaFact]
    public async Task PickerFailure_ReleasesEveryReturnedSourceAndLeavesFormUsable()
    {
        var first=new Source();var failing=new Source{DisposalError=new IOException("释放失败")};var last=new Source();var picker=new Picker{Run=_=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([first,failing,last])};
        using var form=new NewTemplateForm((_,_)=>throw new InvalidOperationException("No creation expected"),picker);var window=Show(form);
        try
        {
            await form.ChooseAsync();Assert.False(form.IsBusy);Assert.Equal(new[]{1,1,1},new[]{first.Disposals,failing.Disposals,last.Disposals});Assert.Equal(0,first.Opens+failing.Opens+last.Opens);
            Assert.Contains(form.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text=="释放失败"&&t.IsEffectivelyVisible);
            Assert.True(form.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="选择默认主图").IsEnabled);
        }
        finally{form.Dispose();await form.PendingDisposal;window.Close();}
        Assert.Equal(new[]{1,1,1},new[]{first.Disposals,failing.Disposals,last.Disposals});
    }
    [AvaloniaFact]
    public async Task ReplacingSelection_ReleasesExtrasAndOldSourceThenFinalSourceOnCloseWithoutReading()
    {
        var first=new Source();var extra=new Source();var replacement=new Source();var picker=new Picker();picker.Run=_=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([first,extra]);
        using var form=new NewTemplateForm((_,_)=>throw new InvalidOperationException("No creation expected"),picker);var window=Show(form);
        try
        {
            await form.ChooseAsync();Assert.Equal(0,first.Disposals);Assert.Equal(1,extra.Disposals);picker.Run=_=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([replacement]);await form.ChooseAsync();Assert.Equal(1,first.Disposals);Assert.Equal(0,replacement.Disposals);
        }
        finally{form.Dispose();await form.PendingDisposal;window.Close();}
        Assert.Equal(new[]{1,1,1},new[]{first.Disposals,extra.Disposals,replacement.Disposals});Assert.Equal(0,first.Opens+extra.Opens+replacement.Opens);
    }
    private static NativeSelect Select(Control form,string name)=>form.GetVisualDescendants().OfType<NativeSelect>().Single(c=>AutomationProperties.GetName(c)==name);
    private static Window Show(Control form){var window=new Window{Content=form,Width=400,Height=760};window.Show();window.UpdateLayout();return window;}
    private static async Task Tick(){await Task.Delay(30);global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();AvaloniaHeadlessPlatform.ForceRenderTimerTick();global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();}
    private static async Task TickUntilAsync(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!ready() && DateTime.UtcNow < deadline) await Tick();
    }
    private sealed class Picker:IWMPhotoPicker
    {
        public int Calls;public Func<CancellationToken,Task<IReadOnlyList<IWMPhotoImportSource>>> Run=_=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([]);
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker){Calls++;return Run(token);}
    }
    private sealed class Source:IWMPhotoImportSource
    {
        public string DisplayName=>"late-photo.jpg";public string? MimeType=>"image/jpeg";public int Opens,Disposals;public Exception? DisposalError;
        public ValueTask<Stream> OpenReadAsync(CancellationToken token=default){Opens++;throw new InvalidOperationException("Late picker result must never be read.");}
        public ValueTask DisposeAsync(){Disposals++;if(DisposalError is{} error)throw error;return ValueTask.CompletedTask;}
    }
}
