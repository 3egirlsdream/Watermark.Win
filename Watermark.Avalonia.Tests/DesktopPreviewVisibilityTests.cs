using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Automation;
using Avalonia.VisualTree;
using System.Reflection;
using Avalonia.Media.Imaging;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPreviewVisibilityTests
{
    [AvaloniaFact]
    public void EndingHold_DoesNotReleaseAnotherControlsNewPointerCapture()
    {
        var overlay = new Border { Background = global::Avalonia.Media.Brushes.Transparent };
        using var view = new DesktopPreviewControls(new Image(), new Control { IsVisible = false }, overlay); view.Present("fixture", true, "模板预览", false, false, true);
        var events = new List<bool>(); view.ComparisonRequested += events.Add;
        var window = new Window { Width = 660, Height = 650, Content = view }; window.Show(); window.UpdateLayout();
        try
        {
            var button = view.GetVisualDescendants().OfType<Button>().Single(control => AutomationProperties.GetName(control) == "按住看原图");
            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left); var pointer = (IPointer)typeof(DesktopPreviewControls).GetField("pointer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
            Assert.NotNull(pointer); pointer.Capture(overlay); Assert.Same(overlay, pointer.Captured); Assert.Equal(new[] { true, false }, events);
            pointer.Capture(null); window.MouseUp(point, MouseButton.Left);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void EmptyPresentation_HidesStalePixelsAndKeepsTheCallersBitmapAlive()
    {
        using var source = new SKBitmap(240, 160); source.Erase(SKColors.Coral); using var bytes = source.Encode(SKEncodedImageFormat.Png, 100); using var stream = new MemoryStream(bytes.ToArray()); using var pixels = new Bitmap(stream);
        var image = new Image { Source = pixels };
        using (var view = new DesktopPreviewControls(image, new Control { IsVisible = false }, new Control { IsVisible = false }))
        {
            view.Present("fixture", true, "模板预览", false, false, true); Assert.True(view.ImageViewport.IsVisible);
            view.Present("fixture", false, "模板预览", false, false, false); Assert.False(view.ImageViewport.IsVisible);
            Assert.Same(pixels, image.Source);
        }
        using var saved = new MemoryStream(); pixels.Save(saved); Assert.True(saved.Length > 0);
    }
}
