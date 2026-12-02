using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeCropTests
{
    [AvaloniaFact]
    public void PanAtFullCoverage_DoesNotMoveImageOrSelectionPastTheSourceBoundary()
    {
        using var canvas = new CropCanvas(); using var bytes = Photo();
        canvas.SetSource("source", bytes, 600, 400);
        var window = new Window { Width = 800, Height = 600, Content = canvas }; window.Show();
        try
        {
            var before = canvas.SelectionBounds;
            var outside = canvas.TranslatePoint(new Point(20, 20), window)!.Value;
            window.MouseDown(outside, MouseButton.Left);
            window.MouseMove(outside + new Vector(120, 100)); window.MouseUp(outside + new Vector(120, 100), MouseButton.Left);
            Assert.Equal(before, canvas.SelectionBounds);
            Assert.Equal(1, canvas.SourceDecodeCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RotatedFlippedStraightenedCrop_MoveZoomAndPanKeepTheSelectionStable(int quarterTurns)
    {
        using var canvas = new CropCanvas(); using var bytes = Photo();
        canvas.SetSource("source", bytes, 600, 400);
        var draft = new WMCropSettings { QuarterTurns = quarterTurns, FlipHorizontal = true, FlipVertical = true,
            StraightenDegrees = 17, VisibleWidth = .45, VisibleHeight = .45, AspectPreset = WMCropAspectPreset.Free };
        canvas.SetSettings(draft); canvas.SettingsChanged += value => draft = value;
        var window = new Window { Width = 800, Height = 600, Content = canvas }; window.Show();
        try
        {
            var original = canvas.SelectionBounds;
            var center = canvas.TranslatePoint(original.Center, window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseMove(center + new Vector(25, 15)); window.MouseUp(center + new Vector(25, 15), MouseButton.Left);
            var moved = canvas.SelectionBounds;
            Assert.Equal(original.X + 25, moved.X, 5); Assert.Equal(original.Y + 15, moved.Y, 5);
            Assert.Equal(original.Width, moved.Width, 5); Assert.Equal(original.Height, moved.Height, 5);
            window.MouseWheel(canvas.TranslatePoint(moved.Center, window)!.Value, new Vector(0, 2));
            var zoomed = canvas.SelectionBounds;
            Assert.Equal(moved.X, zoomed.X, 5); Assert.Equal(moved.Y, zoomed.Y, 5);
            Assert.Equal(moved.Width, zoomed.Width, 5); Assert.Equal(moved.Height, zoomed.Height, 5);
            var beforePan = draft;
            var outside = canvas.TranslatePoint(new Point(20, 20), window)!.Value;
            window.MouseDown(outside, MouseButton.Left);
            window.MouseMove(outside + new Vector(20, 15)); window.MouseUp(outside + new Vector(20, 15), MouseButton.Left);
            Assert.Equal(zoomed.X, canvas.SelectionBounds.X, 5); Assert.Equal(zoomed.Y, canvas.SelectionBounds.Y, 5);
            Assert.NotEqual(beforePan.CenterX, draft.CenterX);
            Assert.Equal(1, canvas.SourceDecodeCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CropGesture_MovesAndResizesWithoutDecodingAgain_AndUsesExplicitApplyCancel()
    {
        using var canvas = new CropCanvas();
        using var bytes = Photo();
        canvas.SetSource("source", bytes, 600, 400);
        canvas.SetSettings(new WMCropSettings { VisibleWidth = .6, VisibleHeight = .6, AspectPreset = WMCropAspectPreset.Free });
        WMCropSettings? draft = null;
        canvas.SettingsChanged += value => { draft = value; canvas.SetSettings(value); };
        var apply = 0; var cancel = 0;
        canvas.ApplyRequested += () => apply++; canvas.CancelRequested += () => cancel++;
        var window = new Window { Width = 800, Height = 600, Content = canvas }; window.Show();
        try
        {
            var initial = canvas.SelectionBounds;
            var center = canvas.TranslatePoint(initial.Center, window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            for (var i = 1; i <= 20; i++) window.MouseMove(center + new Vector(i * 2, i));
            window.MouseUp(center + new Vector(40, 20), MouseButton.Left);
            Assert.NotNull(draft); Assert.True(draft.CenterX > .5); Assert.True(draft.CenterY > .5);
            Assert.Equal(initial.Width, canvas.SelectionBounds.Width, 5);
            var moved = canvas.SelectionBounds;
            var corner = canvas.TranslatePoint(moved.TopLeft, window)!.Value;
            window.MouseDown(corner, MouseButton.Left);
            window.MouseMove(corner - new Vector(30, 20)); window.MouseUp(corner - new Vector(30, 20), MouseButton.Left);
            Assert.True(canvas.SelectionBounds.Width > moved.Width);
            Assert.Equal(moved.Right, canvas.SelectionBounds.Right, 4);
            Assert.Equal(moved.Bottom, canvas.SelectionBounds.Bottom, 4);
            Assert.Equal(0, apply); Assert.Equal(0, cancel);
            canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Assert.Equal(1, apply); Assert.Equal(1, cancel);
            canvas.SetSource("source", null, 600, 400);
            Assert.Equal(1, canvas.SourceDecodeCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CropControls_UseSharedRotationAspectAndStraighten_AndCenterInputs()
    {
        var controls = new CropControls();
        var settings = new WMCropSettings { VisibleWidth = .7, VisibleHeight = .7, AspectPreset = WMCropAspectPreset.Free };
        controls.Present(settings, 600, 400);
        controls.SettingsChanged += value => settings = value;
        var window = new Window { Width = 320, Height = 600, Content = controls }; window.Show();
        try
        {
            Button Button(string name) => Assert.Single(controls.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name);
            var expected = WMCropPlanner.RotateClockwise(settings, 600, 400);
            Button("旋转").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            Assert.Equal(expected, settings);
            Button("水平翻转").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            Assert.True(settings.FlipHorizontal);
            Button("3:2").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            Button("3:2").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            Assert.True(settings.AspectPortrait);
            var selected = Button("3:2");
            window.MouseMove(selected.TranslatePoint(new Point(selected.Bounds.Width / 2, selected.Bounds.Height / 2), window)!.Value);
            var presenter = Assert.Single(selected.GetVisualDescendants().OfType<ContentPresenter>(), item => item.Name == "PART_ContentPresenter");
            Assert.Equal(selected.Background, presenter.Background); // Hover must preserve the selected blue background.
            Button("拉直").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            var angle = Assert.Single(controls.GetVisualDescendants().OfType<NumericUpDown>());
            angle.Value = 17.2m;
            Assert.Equal(17.2, settings.StraightenDegrees, 6);
            Assert.All(controls.GetVisualDescendants().OfType<Button>(), button => Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment));
            Assert.Equal(VerticalAlignment.Center, angle.VerticalContentAlignment);
            Button("重置").RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            Assert.Equal(WMCropSettings.Identity, settings);
        }
        finally { window.Close(); }
    }

    private static MemoryStream Photo()
    {
        using var bitmap = new SKBitmap(600, 400); bitmap.Erase(SKColors.Coral);
        using var image = SKImage.FromBitmap(bitmap); using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return new MemoryStream(encoded.ToArray());
    }
}
