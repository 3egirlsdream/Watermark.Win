using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativePreferencesTests
{
    [AvaloniaFact]
    public async Task Preferences_ClickingTheExifLabelAndThreadTrackChangesTheDraftUntilSaved()
    {
        var settings = new Settings();
        await using var preferences = Preferences(settings: settings);
        var window = new Window { Width = 1280, Height = 850, Content = preferences };
        window.Show();
        try
        {
            await preferences.LoadAsync();
            window.UpdateLayout();
            var checkbox = preferences.GetVisualDescendants().OfType<CheckBox>().Single();
            var label = checkbox.GetVisualDescendants().OfType<TextBlock>().Single(item => item.Text == "增强 EXIF 解析");
            ClickAt(label, new Point(20, 8));
            Assert.False(checkbox.IsChecked);
            Assert.True(checkbox.Focus());
            KeyPress(PhysicalKey.Space);
            Assert.True(checkbox.IsChecked);
            ClickAt(checkbox, new Point(4, 4));
            Assert.False(checkbox.IsChecked);

            var slider = preferences.GetVisualDescendants().OfType<Slider>().Single();
            var number = preferences.GetVisualDescendants().OfType<NumericUpDown>().Single();
            ClickAt(slider, new Point(slider.Bounds.Width - 10, slider.Bounds.Height / 2));
            Assert.Equal(4, slider.Value);
            Assert.Equal(4, number.Value);
            Assert.True(slider.Focus());
            KeyPress(PhysicalKey.ArrowLeft);
            Assert.Equal(3, slider.Value);
            Assert.Equal(3, number.Value);
            Assert.Null(settings.Saved);
            Click(preferences, "保存处理设置");
            await preferences.PendingAction;
            Assert.Equal((false, 3), settings.Saved);
        }
        finally { window.Close(); }

        void ClickAt(Control control, Point localPoint)
        {
            var translated = control.TranslatePoint(localPoint, window)!.Value;
            window.MouseDown(translated, MouseButton.Left);
            window.MouseUp(translated, MouseButton.Left);
        }

        void KeyPress(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
        }
    }
}
