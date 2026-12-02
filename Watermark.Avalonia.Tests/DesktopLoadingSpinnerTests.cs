using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopLoadingSpinnerTests
{
    [AvaloniaFact]
    public async Task BusyClock_PausesOnHideContinuesAcrossMediaUpdatesAndRestartsAfterIdleOrDetach()
    {
        using var view = new DesktopPreviewControls(new Image(), new Control { IsVisible = false }, new Control { IsVisible = false });
        view.Present("one", true, "模板预览", true, false, true);
        var parent = new Grid { Children = { view } }; var window = new Window { Content = parent, Width = 660, Height = 650 }; window.Show(); window.UpdateLayout();
        var spinner = view.GetVisualDescendants().OfType<DesktopLoadingSpinner>().Single();
        void Tick() { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); }
        try
        {
            Tick(); await Task.Delay(30); Tick(); Assert.True(spinner.Elapsed > TimeSpan.Zero);
            var elapsed = spinner.Elapsed; view.Present("two", true, "调色预览", true, false, true); Assert.Equal(elapsed, spinner.Elapsed);
            parent.IsVisible = false; Tick(); var paused = spinner.Elapsed; await Task.Delay(80); Tick(); Assert.Equal(paused, spinner.Elapsed);
            parent.IsVisible = true; Assert.Equal(paused, spinner.Elapsed); Tick();
            var resumed = spinner.Elapsed; Assert.InRange(resumed - paused, TimeSpan.Zero, TimeSpan.FromMilliseconds(80));
            await Task.Delay(30); Tick(); Assert.True(spinner.Elapsed > resumed);
            view.Present("two", true, "调色预览", false, false, true); Assert.Equal(TimeSpan.Zero, spinner.Elapsed); Tick(); Assert.Equal(TimeSpan.Zero, spinner.Elapsed);
            view.Present("two", true, "调色预览", true, false, true); Assert.Equal(TimeSpan.Zero, spinner.Elapsed); Tick(); await Task.Delay(30); Tick(); Assert.True(spinner.Elapsed > TimeSpan.Zero);
            parent.Children.Clear(); Assert.Equal(TimeSpan.Zero, spinner.Elapsed); parent.Children.Add(view); Tick(); await Task.Delay(30); Tick(); Assert.True(spinner.Elapsed > TimeSpan.Zero);
            view.Dispose(); parent.Children.Clear(); parent.Children.Add(view); Tick(); await Task.Delay(30); Tick(); Assert.Equal(TimeSpan.Zero, spinner.Elapsed);
        }
        finally { window.Close(); }
    }
}
