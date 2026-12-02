using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class DesktopTemplateDeletionTests
{
    [AvaloniaTheory]
    [InlineData(false)][InlineData(true)]
    public async Task RetiredTemplateAndClosingWindow_ClearEveryImageBorrowerBeforeBitmapRelease(bool hidden)
    {
        await using var fixture=await Fixture.CreateAsync();fixture.Window.UpdateLayout();
        var cache = (NativePreviewBitmapCache)typeof(PhotoWorkspaceWindow).GetField("templateBitmaps", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fixture.Window)!;
        var key = fixture.Host.Library.Templates.Single(item => item.ID == "DELETE-A").Src;
        await UntilAsync(() =>
        {
            using var displayed = cache.Acquire(key, () => null);
            return displayed is not null && fixture.Page.GetVisualDescendants().OfType<Image>()
                .Any(image => ReferenceEquals(image.Source, displayed.Bitmap));
        });
        Bitmap old;
        using (var lease = Assert.IsType<NativePreviewBitmapCache.Lease>(cache.Acquire(key, () => null)))
            old = lease.Bitmap;
        bool Retired()
        {
            using var lease = cache.Acquire(key, () => null);
            return lease is null;
        }

        var borrowers = fixture.Window.GetVisualDescendants().OfType<Image>().Where(image => ReferenceEquals(image.Source, old)).ToArray();
        Assert.NotEmpty(borrowers);
        if(hidden)
        {
            Click(Button(fixture.Window,"返回主界面"));await UntilAsync(()=>!fixture.Page.IsEffectivelyVisible);
            var result=await fixture.Host.Local.DeleteLocalAsync("DELETE-A");Assert.True(result.IsSuccess);await fixture.Host.Library.RefreshChangedAsync();await UntilAsync(Retired);
        }
        else await fixture.DeleteAsync("甲模板");
        Assert.All(borrowers,image=>Assert.Null(image.Source));Assert.True(Retired());
        if (hidden)
        {
            fixture.OpenLibrary();
            await UntilAsync(() => fixture.Page.GetVisualDescendants().OfType<Image>().Any(image => image.Source is Bitmap));
        }
        var closing=fixture.Window.GetVisualDescendants().OfType<Image>().Where(image=>image.Source is Bitmap).ToArray();Assert.NotEmpty(closing);fixture.Window.Close();await UntilAsync(()=>!fixture.Window.IsVisible);Assert.All(closing,image=>Assert.Null(image.Source));
        Dispatcher.UIThread.RunJobs();AvaloniaHeadlessPlatform.ForceRenderTimerTick();Dispatcher.UIThread.RunJobs();
    }
}
