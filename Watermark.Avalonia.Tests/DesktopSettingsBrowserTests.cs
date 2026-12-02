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
    [AvaloniaTheory]
    [InlineData("standard", 1280, 850, false)]
    [InlineData("scroll", 1100, 600, false)]
    [InlineData("breakpoint", 980, 850, false)]
    [InlineData("above-breakpoint", 981, 850, false)]
    [InlineData("account-update", 1280, 850, true)]
    public async Task Preferences_MatchesWindowsWebView2Geometry(string scenario, int width, int height, bool signedIn)
    {
        var updates = new Updates();
        if (signedIn) await updates.CheckAsync();
        await using var preferences = new PreferencesControls(new Accounts(signedIn), new Settings(), new Cache(), updates, new External(),
            (_, _) => Task.FromResult(false));
        var shell = new DesktopAuxiliaryShell(() => { }, _ => { });
        shell.Present(DesktopAuxiliarySection.Settings);
        shell.Pages.Children.Add(preferences);
        var window = new Window { Width = width, Height = height, Content = shell };
        window.Show();
        try
        {
            await preferences.LoadAsync();
            window.UpdateLayout();
            var processing = Find("settings-card-processing");
            var cardIcon = processing.GetVisualDescendants().OfType<Border>().Single(border => border.Width == 32);
            var checkbox = preferences.GetVisualDescendants().OfType<CheckBox>().Single();
            var checkboxMark = checkbox.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "mark");
            var save = Button(preferences, "保存处理设置");
            var temp = Button(preferences, "清理临时缓存");
            var controls = new Dictionary<string, Control>
            {
                ["page"] = preferences,
                ["heading"] = Find("settings-heading"),
                ["title"] = Find("settings-heading").GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "设置"),
                ["scroll"] = Find("settings-scroll"),
                ["grid"] = Find("desktop-settings-cards"),
                ["account"] = Find("settings-card-account"),
                ["processing"] = processing,
                ["storage"] = Find("settings-card-storage"),
                ["version"] = Find("settings-card-version"),
                ["cardIcon"] = cardIcon,
                ["cardGlyph"] = Assert.IsType<PhosphorIcon>(cardIcon.Child),
                ["accountAction"] = Button(preferences, signedIn ? "会员与权益" : "登录或注册账号"),
                ["switchRow"] = Find("settings-exif-row"),
                ["checkbox"] = checkboxMark,
                ["rangeRow"] = Find("settings-thread-row"),
                ["slider"] = preferences.GetVisualDescendants().OfType<Slider>().Single(),
                ["save"] = save,
                ["saveIcon"] = save.GetVisualDescendants().OfType<PhosphorIcon>().Single(),
                ["saveLabel"] = save.GetVisualDescendants().OfType<TextBlock>().Single(),
                ["temp"] = temp,
                ["tempSize"] = temp.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "1 KB"),
                ["tempIcon"] = temp.GetVisualDescendants().OfType<PhosphorIcon>().Single(),
                ["versionRow"] = Find("settings-version-row"),
                ["checkUpdate"] = Button(preferences, "检查更新"),
                ["protocol"] = Button(preferences, "用户协议"),
                ["privacy"] = Button(preferences, "撤回本地隐私授权")
            };
            if (signedIn) controls.Add("updateAction", Button(preferences, "获取版本 1.2.27"));
            var measurements = controls.ToDictionary(pair => pair.Key, pair =>
            {
                var control = pair.Value;
                var point = control.TranslatePoint(default, shell)!.Value;
                return new[] { point.X, point.Y, control.Bounds.Width, control.Bounds.Height };
            });
            using var source = typeof(NativePreferencesTests).Assembly.GetManifestResourceStream(
                "Watermark.Avalonia.Tests.Fixtures.DesktopSettingsBrowserBaseline.json");
            using var browser = JsonDocument.Parse(source!);
            var layout = browser.RootElement.GetProperty("samples").GetProperty(scenario);
            foreach (var (name, measured) in measurements)
            {
                var expected = layout.GetProperty(name);
                for (var axis = 0; axis < measured.Length; axis++)
                {
                    var difference = Math.Abs(measured[axis] - expected[axis].GetDouble());
                    Assert.True(difference <= .035, $"{scenario}/{name}[{axis}] differs by {difference:F3} DIP.");
                }
            }
            if (scenario == "standard")
            {
                var saveIcon = controls["saveIcon"];
                var saveLabel = controls["saveLabel"];
                var iconOrigin = saveIcon.TranslatePoint(default, shell);
                var labelOrigin = saveLabel.TranslatePoint(default, shell);
                var bounds = save.Bounds;
                Assert.True(save.Focus(NavigationMethod.Tab));
                window.UpdateLayout();
                var outline = window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "SettingsFocusOutline");
                Assert.Equal(new Thickness(1), outline.BorderThickness);
                Assert.Equal(Color.Parse("#101010"), Assert.IsAssignableFrom<ISolidColorBrush>(outline.BorderBrush).Color);
                Assert.Equal(bounds, save.Bounds);
                Assert.Equal(iconOrigin, saveIcon.TranslatePoint(default, shell));
                Assert.Equal(labelOrigin, saveLabel.TranslatePoint(default, shell));
            }
        }
        finally { window.Close(); }

        Control Find(string id) => preferences.GetVisualDescendants().OfType<Control>()
            .Single(control => AutomationProperties.GetAutomationId(control) == id);
    }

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
